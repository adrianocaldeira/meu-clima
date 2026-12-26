using System.IO;
using System.Net.Http;
using System.Text.Json;
using MeuClima.Core.Devices;
using MeuClima.Core.Electrolux;
using MeuClima.Core.History;
using MeuClima.Core.Rules;
using MeuClima.Core.Sensors;
using MeuClima.Core.Weather;

namespace MeuClima.Host;

/// <summary>Laço do app: lê aparelhos e clima, grava histórico, roda regras, envia comandos e publica o estado.</summary>
public sealed class ClimateService : IDisposable
{
    public static readonly TimeSpan RuleCommandGap = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan RuleRetryAfterFailure = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan RuleRetryAfterReject = TimeSpan.FromMinutes(10);
    /// <summary>Aviso de ação que não chegou ao aparelho até aqui é descartado.</summary>
    public const int MaxSensorOffsetC = 3;

    private static TimeSpan ConfirmationFor(AppSettings s) =>
        TimeSpan.FromMinutes(Math.Max(RuleEngine.DefaultConfirmationWindow.TotalMinutes, Math.Max(1, s.DeviceIntervalMin) + 1));

    private static TimeSpan MaxReadingAgeFor(AppSettings s) =>
        TimeSpan.FromMinutes(Math.Max(RuleContext.DefaultMaxReadingAge.TotalMinutes, 2 * Math.Max(1, s.DeviceIntervalMin) + 1));

    private const string PausasKey = "$pausas";

    private readonly SettingsStore _settings;
    private readonly ITokenStore _tokens;
    private readonly ElectroluxClient _electrolux;
    private readonly OpenMeteoClient _weather;
    private readonly HistoryStore _history;
    private readonly PresenceMonitor _presence;
    private readonly RoomSensorService _mesa;
    private DateTimeOffset _inicio;
    private MesaFase _mesaFase = MesaFase.Procurando;
    private DateTimeOffset? _mesaGravada;
    private readonly GpuMonitor _gpu;
    private bool _avisouBateria;
    private DateTimeOffset? _mesaUsadaEm;
    private readonly TimeProvider _clock = TimeProvider.System;
    /// <summary>Estado em memória. Nunca segurar durante chamada de rede: os cliques da tela esperam por ela.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);
    /// <summary>Leituras da Electrolux. Ordem para pegar mais de uma trava: leitura, envio, estado.</summary>
    private readonly SemaphoreSlim _leitura = new(1, 1);
    /// <summary>Envios à Electrolux, um por vez, na ordem dos pedidos.</summary>
    private readonly SemaphoreSlim _envio = new(1, 1);
    /// <summary>Sobe a cada comando no aparelho: leitura buscada antes do comando mostra o estado velho.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _comandos = [];
    /// <summary>Comandos da pessoa ainda não respondidos: a leitura mostraria o valor de um clique anterior.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _naFila = [];
    /// <summary>Sobe a cada ação da pessoa: plano de regra feito antes dela não vale mais.</summary>
    private int _acoes;
    private string? _estadoGravado;
    private readonly SemaphoreSlim _kick = new(0, int.MaxValue);

    private RuleEngine _engine = new([]);
    private List<DeviceInfo> _devices = [];
    private readonly Dictionary<string, DeviceCapabilities> _caps = [];
    private readonly Dictionary<string, DeviceSnapshot> _readings = [];
    private readonly Dictionary<string, DateTimeOffset> _lastRuleSend = [];
    private readonly Dictionary<(string Device, string Rule), DateTimeOffset> _ruleRetryAt = [];
    private readonly HashSet<(string Device, string Origem)> _rejectNotified = [];
    private readonly AvisosPendentes _avisosPendentes = new();
    private readonly Dictionary<string, SaidaEstagio> _saidaEstagio = [];
    private readonly Dictionary<(string Rule, string Device), string> _logAtivas = [];
    private readonly Dictionary<string, string> _temperaturasLidas = [];
    private volatile IReadOnlyList<ShutdownDecision> _planoDesligamento = [];
    /// <summary>App saindo ou PC suspendendo: até aqui nenhuma regra envia, para não refazer o que acabou de ser devolvido.</summary>
    private DateTimeOffset _regrasParadasAte;
    private WeatherSnapshot? _weatherNow;
    private DateTimeOffset _nextDevicePoll = DateTimeOffset.MinValue;
    private DateTimeOffset _nextWeatherPoll = DateTimeOffset.MinValue;
    private DateTimeOffset _nextPrune = DateTimeOffset.MinValue;
    private EngineResult? _lastResult;
    private string? _accountError;
    private DateTimeOffset? _updatedAt;
    private volatile StateMessage _lastState;
    private long _stateVersion;

    public ClimateService(SettingsStore settings, ITokenStore tokens, PresenceMonitor presence, RoomSensorService mesa)
    {
        _settings = settings;
        _tokens = tokens;
        _presence = presence;
        _mesa = mesa;
        _gpu = new GpuMonitor(_clock);
        _inicio = _clock.GetUtcNow();
        _mesa.Configure(settings.Current.Mesa);
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"MeuClima/{VersionLabel}");
        _electrolux = new ElectroluxClient(http, tokens, _clock);
        _electrolux.StateRead += (id, temperaturas) =>
        {
            if (_temperaturasLidas.GetValueOrDefault(id) == temperaturas) return;
            _temperaturasLidas[id] = temperaturas;
            Log.Write($"Electrolux {NameOf(id)}: {temperaturas}");
        };
        _electrolux.SaveFailed += ex => Log.Write($"Token renovado não foi gravado em disco (segue em memória): {ex.GetType().Name}");
        _weather = new OpenMeteoClient(http, _clock);
        _history = new HistoryStore(AppPaths.History);
        _presence.Changed += Kick;
        if (RuleMigration.Migrate(settings.Current.Rules) is { } migradas)
        {
            settings.Update(s => s with { Rules = migradas });
            Log.Write("Regras Esfriar rápido, Antes do pico e Fora mais fresco convertidas em Conforto.");
        }
        RebuildEngine();
        if (LoadRuleStates().TryGetValue(PausasKey, out var pausas)) _engine.LoadPauses(pausas);
        Log.Write($"Início do Meu Clima {VersionLabel}.");
        _lastState = Snapshot();
    }

    public event Action<StateMessage>? StateChanged;
    public event Action<string, string>? Notify;

    public static string VersionLabel => VersionInfo.Current;

    public AppSettings Settings => _settings.Current;

    public void Kick() => _kick.Release();

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await CycleAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                Log.Write($"Ciclo falhou: {ex}");
            }
            await _kick.WaitAsync(TimeSpan.FromSeconds(5), ct).ContinueWith(_ => { }, CancellationToken.None);
        }
    }

    private async Task ComTravaAsync(Action acao, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { acao(); }
        finally { _gate.Release(); }
    }

    private async Task CycleAsync(CancellationToken ct)
    {
        var changed = await PollWeatherAsync(ct);

        await _leitura.WaitAsync(ct);
        try
        {
            if (_tokens.Load() is not null && _clock.GetUtcNow() >= _nextDevicePoll) changed |= await PollDevicesAsync(ct);
        }
        finally { _leitura.Release(); }

        IReadOnlyList<PlannedCommands> planos = [];
        var acoes = 0;
        await ComTravaAsync(() =>
        {
            var now = _clock.GetUtcNow();
            // Saindo ou suspendendo, o ar já foi devolvido: avaliar de novo marcaria como da regra o que não é mais dela.
            if (_readings.Count > 0 && now >= _regrasParadasAte)
            {
                planos = Evaluate(now);
                acoes = _acoes;
                changed = true;
            }
            if (now >= _nextPrune)
            {
                _nextPrune = now.AddHours(12);
                _history.Prune(now.AddDays(-90));
            }
            if (changed) Publish();
        }, ct);

        foreach (var plano in planos) await EnviarPlanoAsync(plano, acoes, ct);
    }

    private async Task<bool> PollWeatherAsync(CancellationToken ct)
    {
        Place? city = null;
        await ComTravaAsync(() =>
        {
            var now = _clock.GetUtcNow();
            if (_settings.Current.City is not { } c || now < _nextWeatherPoll) return;
            city = c;
            _nextWeatherPoll = now.AddMinutes(Math.Max(5, _settings.Current.WeatherIntervalMin));
        }, ct);
        if (city is null) return false;

        WeatherSnapshot? lido = null;
        try { lido = await _weather.GetAsync(city.Latitude, city.Longitude, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            Log.Write($"Clima falhou: {ex.Message}");
        }
        await ComTravaAsync(() =>
        {
            // Cidade trocada durante a busca: a próxima volta do laço lê a nova.
            if (_settings.Current.City != city) return;
            var now = _clock.GetUtcNow();
            if (lido is null) { _nextWeatherPoll = now.AddMinutes(2); return; }
            _weatherNow = lido;
            _history.RecordOutside(now, lido.TempC);
            // Publica já: a leitura dos aparelhos pode levar dezenas de segundos.
            Publish();
        }, ct);
        return lido is not null;
    }

    /// <summary>Busca sem a trava do estado e aplica cada aparelho sob ela. Chamar só com a trava de leitura.</summary>
    private async Task<bool> PollDevicesAsync(CancellationToken ct)
    {
        await ComTravaAsync(() => _nextDevicePoll = _clock.GetUtcNow().AddMinutes(Math.Max(1, _settings.Current.DeviceIntervalMin)), ct);
        try
        {
            if (_devices.Count == 0)
            {
                var lista = await _electrolux.ListDevicesAsync(ct);
                await ComTravaAsync(() => _devices = [.. lista], ct);
            }
            foreach (var d in _devices)
            {
                if (!_caps.ContainsKey(d.Id))
                {
                    try
                    {
                        var caps = await _electrolux.GetCapabilitiesAsync(d.Id, ct);
                        await ComTravaAsync(() => _caps[d.Id] = caps, ct);
                    }
                    catch (HttpRequestException ex) { Log.Write($"Capabilities de {d.Name} falhou: {ex.Message}"); }
                }
                var comandos = _comandos.GetValueOrDefault(d.Id);
                var naFila = _naFila.GetValueOrDefault(d.Id) > 0;
                var lida = await _electrolux.GetStateAsync(d.Id, ct);
                await ComTravaAsync(() =>
                {
                    var now = _clock.GetUtcNow();
                    if (!naFila && _comandos.GetValueOrDefault(d.Id) == comandos) AplicarLeitura(d, lida, now);
                    else _nextDevicePoll = now.AddSeconds(5);
                }, ct);
            }
            await ComTravaAsync(() =>
            {
                _accountError = null;
                _updatedAt = _clock.GetUtcNow();
                EnsureDefaultRules();
            }, ct);
            return true;
        }
        catch (ElectroluxAuthException ex)
        {
            Log.Write($"Conta Electrolux: {ex.Message}");
            await ComTravaAsync(() => _accountError = ex.Message, ct);
            return true;
        }
        catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized)
        {
            // 403 vem tanto de chave inválida quanto de limite de chamadas: o corpo diz qual, por isso vai para o log.
            Log.Write($"Leitura dos aparelhos recusada: {ex.Message}");
            await ComTravaAsync(() =>
            {
                _accountError = $"A Electrolux recusou a leitura (HTTP {(int)ex.StatusCode!}). Pode ser a API key ou o limite de chamadas; tento de novo em 5 min.";
                _nextDevicePoll = _clock.GetUtcNow().AddMinutes(5);
            }, ct);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidDataException)
        {
            Log.Write($"Leitura dos aparelhos falhou: {ex.Message}");
            await ComTravaAsync(() => _nextDevicePoll = _clock.GetUtcNow().AddSeconds(30), ct);
            return false;
        }
    }

    private void AplicarLeitura(DeviceInfo d, DeviceSnapshot lida, DateTimeOffset now)
    {
        var snap = lida with { Name = d.Name };
        var offset = SensorOffset(d.Id);
        if (offset != 0 && snap.AmbientC is { } bruto) snap = snap with { AmbientC = bruto + offset };
        if (d.Id == MesaAparelho()) snap = UsarMesa(d, snap, now);
        _readings.TryGetValue(d.Id, out var anterior);
        if (anterior is null || Descrever(anterior) != Descrever(snap))
            Log.Write($"Leitura {d.Name}: {Descrever(snap)}{(offset != 0 ? $" (sensor {offset:+0;-0} °C)" : "")}");
        if (anterior is { } prev && _engine.ObserveReading(prev, snap, now))
        {
            _history.RecordEvent(now, d.Id, "manual", "mudança feita fora do Meu Clima");
            Raise("Automações pausadas", $"{d.Name} foi ajustado fora do Meu Clima. As regras voltam em 1 hora.");
        }
        _readings[d.Id] = snap;
        _history.Record(snap);
    }

    /// <summary>Roda as regras e devolve os planos a enviar. Chamar só com a trava.</summary>
    private IReadOnlyList<PlannedCommands> Evaluate(DateTimeOffset now)
    {
        _engine.ConfirmationWindow = ConfirmationFor(_settings.Current);
        _engine.MaxObservationGap = MaxReadingAgeFor(_settings.Current);
        _engine.Capabilities = id => _caps.GetValueOrDefault(id);
        _gpu.Usar(_settings.Current.Rules.Any(r => r is SaiDoPcConfig { Enabled: true, CoolWhenHot: true, HotByGpu: true }));
        var ctx = new RuleContext(now, TimeZoneInfo.Local, _weatherNow, _readings, _presence.Current(now),
            new HistoricoMesmaFonte(new HistoricoDesdeCorrecao(_history, _settings.Current.SensorOffsetsDesde)))
        {
            MaxReadingAge = MaxReadingAgeFor(_settings.Current),
            GpuEmCarga = _gpu.EmCarga(now),
        };
        var result = _engine.Evaluate(ctx);
        _lastResult = result;
        foreach (var t in result.Traces) Log.Write($"Decisão {t.RuleName} em {NameOf(t.DeviceId)}: {t.Text}");
        LogRegrasAtivas(result);
        TrackSaidaEvents(now);
        SaveRuleState();

        foreach (var n in result.Notifications) Raise(n.Title, n.Body);
        _rejectNotified.RemoveWhere(k => !result.Commands.Any(p => p.DeviceId == k.Device && p.RuleName == k.Origem));
        _avisosPendentes.Expirar(now);
        foreach (var plan in result.Commands) _avisosPendentes.Guardar(plan, now);
        AtualizarPlanoDesligamento(now);
        return [.. result.Commands.Where(p =>
            !(_lastRuleSend.TryGetValue(p.DeviceId, out var last) && now - last < RuleCommandGap)
            && !(_ruleRetryAt.TryGetValue((p.DeviceId, p.RuleName), out var retry) && now < retry))];
    }

    private async Task EnviarPlanoAsync(PlannedCommands plan, int acoes, CancellationToken ct)
    {
        await _envio.WaitAsync(ct);
        try
        {
            var vale = false;
            var comandos = 0;
            IReadOnlyList<DeviceCommand> pendentes = [];
            IReadOnlyList<AjusteDoConforto.Marca> marcas = [];
            await ComTravaAsync(() =>
            {
                // A pessoa mexeu depois da avaliação: o próximo ciclo decide de novo com o que ela pediu.
                var now = _clock.GetUtcNow();
                vale = _acoes == acoes && now >= _regrasParadasAte && _readings.ContainsKey(plan.DeviceId);
                comandos = _comandos.GetValueOrDefault(plan.DeviceId);
                pendentes = _engine.Pendentes(plan.DeviceId);
                if (!vale) return;
                _lastRuleSend[plan.DeviceId] = now;
                marcas = _engine.Enviando(plan, _engine.Expected(_readings[plan.DeviceId], now), now);
                // Já em disco: se o app morrer no meio do envio, a próxima abertura ainda sabe o que devolver.
                SaveRuleState();
            }, ct);
            if (!vale) return;
            var envio = await SendAsync(plan.DeviceId, plan.Commands, plan.RuleName, comandos, pendentes, ct, acoes);
            await ComTravaAsync(() =>
            {
                var now = _clock.GetUtcNow();
                Concluir(envio, now);
                // Cancelado pela saída do app: a nuvem pode ter aplicado, então a marca fica.
                if (!ct.IsCancellationRequested)
                    _engine.Enviado(plan.DeviceId, marcas, [.. envio.Pedidos.Skip(envio.Aceitos.Count + (envio.Incerto is null ? 0 : 1))]);
                SaveRuleState();
                foreach (var a in _avisosPendentes.Concluir(plan.DeviceId, plan.RuleName, envio.Aceitos, envio.Resultado)) Raise(a.Title, a.Body);
                // A regra planejaria o mesmo comando a cada ciclo: recusa espera mais que falha de rede.
                var chave = (plan.DeviceId, plan.RuleName);
                if (envio.Resultado == ResultadoEnvio.Ok || _acoes != acoes) _ruleRetryAt.Remove(chave);
                else _ruleRetryAt[chave] = now + (envio.Resultado == ResultadoEnvio.Rejected ? RuleRetryAfterReject : RuleRetryAfterFailure);
                AtualizarPlanoDesligamento(now);
                Publish();
            }, CancellationToken.None);
        }
        finally { _envio.Release(); }
    }

    private string? MesaAparelho() => _settings.Current.Mesa is { } m ? m.AparelhoId ?? _settings.Current.PcDeviceId : null;

    /// <summary>Troca a leitura de dentro pela do termômetro; sem sinal por 10 min, fica a do aparelho e avisa.</summary>
    private DeviceSnapshot UsarMesa(DeviceInfo d, DeviceSnapshot snap, DateTimeOffset now)
    {
        // Voltando de suspensão ou de leitura parada: o termômetro ganha o mesmo prazo do início para reaparecer.
        if (_mesaUsadaEm is not { } usada || now - usada > RoomSensorTracker.SemSinal) RecomecarMesa(now);
        _mesaUsadaEm = now;
        var mesa = _mesa.Tracker.Atual(now);
        if (mesa is not null && mesa.At != _mesaGravada)
        {
            _history.RecordRoom(d.Id, mesa, snap.AmbientC);
            _mesaGravada = mesa.At;
        }
        var fase = mesa is not null ? MesaFase.Ok
            : _mesaFase == MesaFase.Procurando && now - _inicio < RoomSensorTracker.SemSinal ? MesaFase.Procurando
            : MesaFase.SemSinal;
        if (fase != _mesaFase)
        {
            if (fase == MesaFase.SemSinal)
                Raise("Termômetro da mesa sem sinal", $"Nenhuma leitura do termômetro há 10 min. Até ele voltar, o Conforto deixa o ar se regular sozinho.");
            else if (fase == MesaFase.Ok)
                Log.Write(_mesaFase == MesaFase.SemSinal ? "Termômetro da mesa voltou." : "Termômetro da mesa encontrado.");
            _mesaFase = fase;
        }
        if (mesa is { BatteryPct: var bateria })
        {
            if (bateria <= RoomSensorTracker.BateriaFracaPct && !_avisouBateria)
            {
                Raise("Pilha do termômetro fraca", $"O termômetro da mesa está com {bateria}% de bateria. Troque as pilhas para não perder a leitura.");
                _avisouBateria = true;
            }
            else if (bateria > RoomSensorTracker.BateriaFracaPct + 10) _avisouBateria = false;
        }
        return RoomSensorTracker.Aplicar(snap, mesa) with
        {
            RoomFalta = fase == MesaFase.Procurando ? RoomFalta.Procurando : RoomFalta.SemSinal,
        };
    }

    private void RecomecarMesa(DateTimeOffset now) =>
        (_mesaFase, _inicio, _mesaGravada) = (MesaFase.Procurando, now, null);

    private int SensorOffset(string deviceId) =>
        Math.Clamp(_settings.Current.SensorOffsets.GetValueOrDefault(deviceId), -MaxSensorOffsetC, MaxSensorOffsetC);

    /// <summary>Chamar só com a trava: pausa, Modo noite e regras mudam o que fazer se o PC desligar agora.</summary>
    private void AtualizarPlanoDesligamento(DateTimeOffset now) =>
        _planoDesligamento = ShutdownPlan.Decide(_engine, _readings, now, MaxReadingAgeFor(_settings.Current));

    /// <summary>Saindo do app: sem ele não há quem encerre a secagem, o turbo ou o alvo baixo.</summary>
    /// <remarks>Fica com as travas de envio e leitura no fim: nada mais sai para a Electrolux.</remarks>
    public async Task ReturnToNormalAsync(string motivo, TimeSpan prazo)
    {
        var fim = _clock.GetUtcNow() + prazo;
        var renovacao = PararRenovacaoAsync(prazo);
        TimeSpan Resta() => fim - _clock.GetUtcNow() is { Ticks: > 0 } r ? r : TimeSpan.Zero;
        // O envio que segurava a vez pode ter renovado o token ou aplicado mais um comando: devolve o que faltar.
        if (!await DevolverAsync(motivo, DateTimeOffset.MaxValue, new HashSet<string>(), prazo) && await _envio.WaitAsync(Resta()))
        {
            _envio.Release();
            await DevolverAsync(motivo, DateTimeOffset.MaxValue, new HashSet<string>(), Resta());
        }
        await _envio.WaitAsync(Resta());
        await _leitura.WaitAsync(Resta());
        await renovacao;
    }

    /// <summary>Antes de encerrar o processo: nenhuma renovação do token começa nem é cortada antes de gravar.</summary>
    public Task PararRenovacaoAsync(TimeSpan prazo) => _electrolux.PararRenovacaoAsync(DateTimeOffset.MaxValue, prazo);

    /// <summary>Para as regras, espera o comando que já saiu e devolve o que o Conforto pôs no ar.</summary>
    /// <returns>Se não havia outro envio em andamento.</returns>
    private async Task<bool> DevolverAsync(string motivo, DateTimeOffset pararAte, IReadOnlySet<string> menos, TimeSpan prazo)
    {
        var fim = _clock.GetUtcNow() + prazo;
        await ComTravaAsync(() =>
        {
            _acoes++;
            _regrasParadasAte = pararAte;
        });
        // Nuvem lenta: depois de metade do prazo, devolve assim mesmo.
        var minhaVez = await _envio.WaitAsync(prazo / 2);
        try
        {
            List<PlannedCommands> planos = [];
            await ComTravaAsync(() =>
            {
                var now = _clock.GetUtcNow();
                planos = [.. _readings.Values
                    .Where(r => r.Connected && !menos.Contains(r.Id) && now - r.ReadAt <= MaxReadingAgeFor(_settings.Current))
                    .Select(r => new PlannedCommands(r.Id, "Conforto", _engine.Devolucao(_engine.Expected(r, now))))
                    .Where(p => p.Commands.Count > 0)];
            });
            await Task.WhenAll(planos.Select(p => DevolverUmAsync(motivo, p, fim)));
        }
        finally { if (minhaVez) _envio.Release(); }
        return minhaVez;
    }

    private async Task DevolverUmAsync(string motivo, PlannedCommands plano, DateTimeOffset fim)
    {
        var aceitos = new List<DeviceCommand>();
        try
        {
            foreach (var c in plano.Commands)
            {
                var resta = fim - _clock.GetUtcNow();
                if (resta <= TimeSpan.Zero || await _electrolux.SendWithoutRefreshAsync(plano.DeviceId, c, resta) is not { } r) break;
                if (r.Ok) aceitos.Add(c);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
        Log.Write($"{motivo}: {NameOf(plano.DeviceId)} ao normal: {aceitos.Count} de {plano.Commands.Count} comandos aceitos");
        // Suspensão curta: sem o registro, a leitura da volta pareceria ajuste manual.
        if (aceitos.Count > 0) await ComTravaAsync(() =>
        {
            _engine.RecordSent(plano.DeviceId, aceitos, _clock.GetUtcNow());
            SaveRuleState();
        });
    }

    /// <summary>PC desligando, saindo da sessão ou suspendendo: desliga o ar do Ausente com o plano do último ciclo.</summary>
    /// <remarks>Desligar sai fora das travas: um envio em andamento pode segurar a de envio por 30 s.</remarks>
    public async Task TurnOffForShutdownAsync(string motivo, TimeSpan prazo)
    {
        var plano = _planoDesligamento;
        Log.Write($"{motivo}: {(plano.Count == 0 ? "nenhum aparelho com o Ausente" : string.Join("; ", plano.Select(d => $"{NameOf(d.DeviceId)} {(d.TurnOff ? "desligar" : "manter")} ({d.Reason})")))}");
        var desligar = plano.Where(d => d.TurnOff).Select(d => d.DeviceId).ToHashSet();
        var ate = _clock.GetUtcNow().AddSeconds(30);
        var renovacao = _electrolux.PararRenovacaoAsync(ate, prazo);
        var devolver = DevolverAsync(motivo, ate, desligar, prazo);
        await Task.WhenAll(plano.Where(d => d.TurnOff).Select(async d =>
        {
            try
            {
                var r = await _electrolux.SendWithoutRefreshAsync(d.DeviceId, new DeviceCommand.Power(false), prazo);
                Log.Write(r is null
                    ? $"{motivo}: {NameOf(d.DeviceId)} não desligado, sem token válido em cache"
                    : $"{motivo}: {NameOf(d.DeviceId)} desligar → {r.Outcome} {r.Detail}");
                if (r is { Ok: true }) await ComTravaAsync(() =>
                {
                    _engine.RecordSent(d.DeviceId, [new DeviceCommand.Power(false)], _clock.GetUtcNow());
                    SaveRuleState();
                });
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                Log.Write($"{motivo}: {NameOf(d.DeviceId)} não desligado: {ex.GetType().Name}");
            }
        }));
        await devolver;
        if (!await renovacao) Log.Write($"{motivo}: a renovação do token não terminou a tempo");
    }

    private static string Descrever(DeviceSnapshot s) => !s.Connected ? "sem conexão"
        : $"{(s.On ? "ligado" : "desligado")} {s.Mode} {s.Fan} alvo {s.TargetC?.ToString() ?? "-"} dentro {s.AmbientC?.ToString() ?? "-"}{(s.EnergySaving == true ? " eco" : "")}{(s.Room is not null ? " (mesa)" : "")}{(s.EnergyUsePercent is { } e ? $" energia {e}%" : "")}";

    /// <summary>Registra no log quando uma regra muda o que diz sobre um aparelho, para reconstruir decisões.</summary>
    private void LogRegrasAtivas(EngineResult result)
    {
        var agora = result.Active.GroupBy(a => (Rule: a.RuleId, Device: a.DeviceId)).ToDictionary(g => g.Key,
            g => g.Last() is var a ? $"[{a.Kind}] {a.Status.Title}: {a.Status.Detail}{(a.BlockedBy is { } b ? $" (bloqueada: {b})" : "")}" : "");
        // Sem os números: contadores ("desliga em 3:59", "20 min sem uso") e a temperatura (já logada na leitura)
        // mudam a cada minuto sem decisão nova.
        static string SemNumeros(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\d", "");
        foreach (var (chave, texto) in agora)
            if (!_logAtivas.TryGetValue(chave, out var antes) || SemNumeros(antes) != SemNumeros(texto))
                Log.Write($"Regra em {NameOf(chave.Device)} {texto}");
        foreach (var chave in _logAtivas.Keys.Except(agora.Keys))
            Log.Write($"Regra em {NameOf(chave.Device)} parou: {_logAtivas[chave].Split(':')[0]}");
        _logAtivas.Clear();
        foreach (var (k, v) in agora) _logAtivas[k] = v;
    }

    private const string UserOrigin = "você";

    /// <summary>O que aconteceu com um lote de comandos, para aplicar ao estado depois do envio.</summary>
    /// <param name="Incerto">Sem resposta: a nuvem pode aplicar depois.</param>
    /// <param name="Comandos">Contador do aparelho antes do envio: se subiu, a pessoa mexeu durante ele.</param>
    /// <param name="PendentesAntes">Pendentes do aparelho quando o envio começou.</param>
    private sealed record Envio(string DeviceId, string Origem, IReadOnlyList<DeviceCommand> Pedidos, IReadOnlyList<DeviceCommand> Aceitos,
        ResultadoEnvio Resultado, DeviceCommand? Incerto, bool SemRede, int Comandos, IReadOnlyList<DeviceCommand> PendentesAntes);

    /// <summary>Só a rede: chamar com a trava de envio e sem a do estado; depois, <see cref="Concluir"/>.</summary>
    private async Task<Envio> SendAsync(string deviceId, IReadOnlyList<DeviceCommand> cmds, string origem, int comandos, IReadOnlyList<DeviceCommand> pendentes, CancellationToken ct, int? acoes = null)
    {
        var enviados = new List<DeviceCommand>();
        var resultado = ResultadoEnvio.Ok;
        DeviceCommand? incerto = null;
        var semRede = false;
        bool Superado() => origem != UserOrigin && (_comandos.GetValueOrDefault(deviceId) != comandos || (acoes is { } a && Volatile.Read(ref _acoes) != a));
        try
        {
            foreach (var c in cmds)
            {
                if (Superado())
                {
                    resultado = ResultadoEnvio.Deferred;
                    break;
                }
                incerto = c;
                var r = await _electrolux.SendAsync(deviceId, c, ct);
                incerto = null;
                // Logo após um ajuste aceito no mesmo lote, a nuvem ainda vê o estado antigo e recusa o que depende
                // dele (alvo em Ventilar, econômico em Turbo, Turbo com econômico).
                if (!r.Ok && r.Outcome == CommandOutcome.Rejected && origem != UserOrigin && enviados.Count > 0)
                {
                    Log.Write($"{origem}: {c} adiado em {NameOf(deviceId)}, aparelho ainda trocando de modo: {r.Detail}");
                    resultado = ResultadoEnvio.Deferred;
                    break;
                }
                if (!r.Ok)
                {
                    Log.Write($"{origem}: comando {c} não aplicado em {deviceId}: {r.Outcome} {r.Detail}");
                    resultado = r.Outcome == CommandOutcome.Rejected ? ResultadoEnvio.Rejected : ResultadoEnvio.Failed;
                    break;
                }
                enviados.Add(c);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ElectroluxAuthException)
        {
            // Sem resposta (timeout), a nuvem pode aplicar depois: vira pendente para não contar como ajuste manual.
            if (ex is not TaskCanceledException || ct.IsCancellationRequested) incerto = null;
            Log.Write($"{origem}: envio para {deviceId} falhou: {ex.Message}{(incerto is null ? "" : $"; {incerto} fica como pendente")}");
            semRede = true;
            resultado = ResultadoEnvio.Failed;
        }
        return new Envio(deviceId, origem, cmds, enviados, resultado, incerto, semRede, comandos, pendentes);
    }

    /// <summary>Leva o resultado do envio ao estado otimista, ao histórico e aos avisos. Chamar só com a trava.</summary>
    private void Concluir(Envio e, DateTimeOffset now)
    {
        var daPessoa = e.Origem == UserOrigin;
        // Só aqui, sob a trava: um clique pode ter entrado entre o fim do envio e este ponto.
        var superado = !daPessoa && _comandos.GetValueOrDefault(e.DeviceId) != e.Comandos;
        _comandos.AddOrUpdate(e.DeviceId, 1, (_, n) => n + 1);
        if (e.Resultado == ResultadoEnvio.Ok) _rejectNotified.Remove((e.DeviceId, e.Origem));
        // O do usuário sai do estado otimista em CliqueTerminou.
        else if (!daPessoa && !superado) _engine.DiscardPending(e.DeviceId, e.Pedidos.Skip(e.Aceitos.Count + (e.Incerto is null ? 0 : 1)));

        if (e.SemRede)
        {
            if (daPessoa) Raise("Comando não aplicado", "Não deu para falar com a Electrolux agora. Tente de novo.");
        }
        else if (e.Resultado is ResultadoEnvio.Rejected or ResultadoEnvio.Failed)
        {
            var recusa = e.Resultado == ResultadoEnvio.Rejected;
            // Regra: um aviso por sequência de recusas. Comando do usuário: sempre avisa.
            if (daPessoa || (recusa && _rejectNotified.Add((e.DeviceId, e.Origem))))
                Raise("Comando não aplicado", recusa
                    ? $"{NameOf(e.DeviceId)} recusou um ajuste de {e.Origem}."
                    : $"A Electrolux não respondeu ao ajuste de {e.Origem} em {NameOf(e.DeviceId)}. Tente de novo.");
        }

        List<DeviceCommand> registrar = [.. e.Aceitos];
        if (e.Incerto is { } i) registrar.Add(i);
        if (registrar.Count > 0) _engine.RecordSent(e.DeviceId, registrar, now, e.PendentesAntes, e.Incerto);
        if (e.Aceitos.Count == 0) return;
        _history.RecordEvent(now, e.DeviceId, "comando", $"{e.Origem}: {string.Join(", ", e.Aceitos)}");
        Log.Write($"{e.Origem} → {NameOf(e.DeviceId)}: {string.Join(", ", e.Aceitos)}");
    }

    // ---- ações vindas da tela ----

    public async Task UserCommandAsync(string deviceId, DeviceCommand command)
    {
        IReadOnlyList<DeviceCommand> plan = [], pendentes = [];
        Task vez = Task.CompletedTask;
        RuleEngine.Clique? clique = null;
        await ComTravaAsync(() =>
        {
            var now = _clock.GetUtcNow();
            if (_readings.TryGetValue(deviceId, out var reading)) plan = CommandPlanner.Plan(_engine.Expected(reading, now), [command]);
            if (plan.Count > 0)
            {
                _acoes++;
                _comandos.AddOrUpdate(deviceId, 1, (_, n) => n + 1);
                clique = _engine.Clicar(deviceId, plan, now);
                pendentes = _engine.Pendentes(deviceId);
                if (command is DeviceCommand.SetStopTimer)
                    foreach (var noite in _engine.Rules.OfType<ModoNoiteRule>().Where(r => r.Cfg.DeviceId == deviceId)) noite.TimerDoUsuario();
                AtualizarPlanoDesligamento(now);
            }
            // Sem nada a enviar também publica: a tela já mostra o clique e precisa voltar ao estado real.
            Publish();
            // Entra na fila ainda sob a trava: dois cliques seguidos saem na ordem em que foram dados.
            if (plan.Count == 0) return;
            _naFila.AddOrUpdate(deviceId, 1, (_, n) => n + 1);
            vez = _envio.WaitAsync();
        });
        if (clique is null) return;
        await vez;
        try
        {
            var envio = await SendAsync(deviceId, plan, UserOrigin, 0, pendentes, CancellationToken.None);
            await ComTravaAsync(() =>
            {
                var now = _clock.GetUtcNow();
                Concluir(envio, now);
                _engine.CliqueTerminou(clique, envio.Aceitos, envio.Incerto);
                // Plano feito contando com o clique que falhou não vale mais.
                if (envio.Resultado != ResultadoEnvio.Ok) _acoes++;
                AtualizarPlanoDesligamento(now);
                Publish();
            });
        }
        finally
        {
            _naFila.AddOrUpdate(deviceId, 0, (_, n) => n - 1);
            _envio.Release();
        }
        Kick();
    }

    /// <summary>Executa a ação sob a mesma trava do ciclo, depois publica e acorda o laço.</summary>
    private async Task WithGateAsync(Action action)
    {
        await ComTravaAsync(() =>
        {
            _acoes++;
            action();
            AtualizarPlanoDesligamento(_clock.GetUtcNow());
            Publish();
        });
        Kick();
    }

    public Task PauseDeviceAsync(string deviceId, int minutes) =>
        WithGateAsync(() => _engine.PauseByUser(deviceId, _clock.GetUtcNow().AddMinutes(minutes)));

    public Task ResumeDeviceAsync(string deviceId) => WithGateAsync(() => _engine.Resume(deviceId));

    /// <summary>Resposta ao alerta de umidade: seca agora, ou para e não oferece de novo por algumas horas.</summary>
    public Task SetDryingAsync(string deviceId, bool on) => WithGateAsync(() =>
    {
        var now = _clock.GetUtcNow();
        if (_engine.Rules.OfType<ConfortoRule>().FirstOrDefault(r => r.Cfg.DeviceId == deviceId && r.Cfg.Enabled) is not { } conforto) return;
        if (on)
        {
            conforto.Secar(now);
            _engine.Resume(deviceId);
        }
        else conforto.NaoSecar(now);
        Log.Write($"você → {NameOf(deviceId)}: {(on ? "secar o ar" : "não secar o ar")}");
        SaveRuleState();
    });

    /// <summary>Passa a usar um termômetro achado na busca; null volta ao sensor do ar.</summary>
    public async Task<bool> SetThermometerAsync(string? achadoId)
    {
        var endereco = achadoId is null ? null : _mesa.EnderecoDoAchado(achadoId);
        if (achadoId is not null && endereco is null) return false;
        await UpdateSettingsAsync(s => s with { Mesa = endereco is null ? null : new MesaSettings { Endereco = endereco, AparelhoId = s.Mesa?.AparelhoId } });
        return true;
    }

    public async Task SetNightModeAsync(string deviceId, bool on)
    {
        var zerarTimer = false;
        await WithGateAsync(() =>
        {
            if (!on)
            {
                foreach (var ativa in _engine.Rules.OfType<ModoNoiteRule>().Where(r => r.Cfg.DeviceId == deviceId && r.Active))
                {
                    zerarTimer |= ativa.State.TimerDoModoNoite;
                    ativa.Cancel();
                }
                SaveRuleState();
                return;
            }
            var existente = _engine.Rules.OfType<ModoNoiteRule>().FirstOrDefault(r => r.Cfg.DeviceId == deviceId && r.Cfg.Enabled)
                            ?? _engine.Rules.OfType<ModoNoiteRule>().FirstOrDefault(r => r.Cfg.DeviceId == deviceId);
            if (existente is null) SaveRuleUnlocked(new ModoNoiteConfig(deviceId));
            else if (!existente.Cfg.Enabled) SaveRuleUnlocked(existente.Cfg with { Enabled = true });
            var rule = _engine.Rules.OfType<ModoNoiteRule>().First(r => r.Cfg.DeviceId == deviceId && r.Cfg.Enabled);
            rule.Activate(_clock.GetUtcNow(), null);
            _engine.Resume(deviceId);
            SaveRuleState();
        });
        if (!zerarTimer) return;
        // Zera só o timer que o modo noite programou, sem pausar as automações (não é ajuste do usuário).
        await _envio.WaitAsync();
        try
        {
            IReadOnlyList<DeviceCommand> pendentes = [];
            await ComTravaAsync(() => pendentes = _engine.Pendentes(deviceId));
            var envio = await SendAsync(deviceId, [new DeviceCommand.SetStopTimer(0)], "Modo noite", _comandos.GetValueOrDefault(deviceId), pendentes, CancellationToken.None);
            await ComTravaAsync(() =>
            {
                Concluir(envio, _clock.GetUtcNow());
                Publish();
            });
        }
        finally { _envio.Release(); }
    }

    public Task SaveRuleAsync(RuleConfig config) => WithGateAsync(() => SaveRuleUnlocked(config));

    private void SaveRuleUnlocked(RuleConfig config)
    {
        _engine.RuleChanging(config.Id, config);
        _settings.Update(s =>
        {
            var list = s.Rules.Where(r => r.Id != config.Id).ToList();
            var idx = s.Rules.FindIndex(r => r.Id == config.Id);
            list.Insert(idx < 0 ? list.Count : idx, config);
            return s with { Rules = list };
        });
        RebuildEngine();
    }

    public Task DeleteRuleAsync(string id) => WithGateAsync(() =>
    {
        _engine.RuleChanging(id, null);
        _settings.Update(s => s with { Rules = s.Rules.Where(r => r.Id != id).ToList() });
        RebuildEngine();
    });

    public Task ToggleRuleAsync(string id, bool enabled) => WithGateAsync(() =>
    {
        var cfg = _settings.Current.Rules.FirstOrDefault(r => r.Id == id);
        if (cfg is not null) SaveRuleUnlocked(cfg with { Enabled = enabled });
    });

    public Task UpdateSettingsAsync(Func<AppSettings, AppSettings> change) => WithGateAsync(() =>
    {
        var before = _settings.Current;
        var after = _settings.Update(change);
        if (after.StartWithWindows != before.StartWithWindows) Autostart.Set(after.StartWithWindows);
        if (after.City != before.City || after.WeatherIntervalMin != before.WeatherIntervalMin) _nextWeatherPoll = DateTimeOffset.MinValue;
        if (after.DeviceIntervalMin != before.DeviceIntervalMin || !after.SensorOffsets.SequenceEqual(before.SensorOffsets))
            _nextDevicePoll = DateTimeOffset.MinValue;
        var mudaram = after.SensorOffsets.Keys.Union(before.SensorOffsets.Keys)
            .Where(id => after.SensorOffsets.GetValueOrDefault(id) != before.SensorOffsets.GetValueOrDefault(id)).ToList();
        if (mudaram.Count > 0)
        {
            var agora = _clock.GetUtcNow();
            _settings.Update(s => s with
            {
                SensorOffsetsDesde = new(s.SensorOffsetsDesde.Concat(mudaram.Select(id => KeyValuePair.Create(id, agora)))
                    .GroupBy(kv => kv.Key).Select(g => g.Last())),
            });
        }
        if (after.PcDeviceId != before.PcDeviceId) EnsureDefaultRules();
        if (after.Mesa != before.Mesa)
        {
            _mesa.Configure(after.Mesa);
            RecomecarMesa(_clock.GetUtcNow());
            _avisouBateria = false;
            _nextDevicePoll = DateTimeOffset.MinValue;
        }
        if (after.Theme != before.Theme) ThemeChanged?.Invoke(after.Theme);
    });

    public event Action<string>? ThemeChanged;

    public Task<IReadOnlyList<Place>> SearchCityAsync(string query) => _weather.SearchAsync(query);

    /// <summary>Valida as credenciais listando os aparelhos antes de gravar.</summary>
    /// <remarks>
    /// Sem leitura nem envio em paralelo: uma renovação do cliente principal gravaria por cima.
    /// Refresh token em branco reaproveita o guardado (corrigir só a API key depois de uma recusa).
    /// </remarks>
    public async Task<(bool Ok, string Message)> SetCredentialsAsync(string apiKey, string refreshToken)
    {
        await _leitura.WaitAsync();
        try
        {
            await _envio.WaitAsync();
            try { return await SetCredentialsUnlocked(apiKey.Trim(), refreshToken.Trim()); }
            finally { _envio.Release(); }
        }
        finally { _leitura.Release(); }
    }

    private async Task<(bool Ok, string Message)> SetCredentialsUnlocked(string apiKey, string refreshToken)
    {
        var guardado = _electrolux.CurrentCredentials;
        if (refreshToken.Length == 0)
        {
            if (guardado is null) return (false, "Cole o refresh token gerado no portal da Electrolux.");
            refreshToken = guardado.RefreshToken;
        }
        if (apiKey.Length == 0) return (false, "Cole a API key gerada no portal da Electrolux.");

        var colado = new ElectroluxCredentials(apiKey, refreshToken);
        var probeStore = new MemoryTokenStore(colado);
        var probe = new ElectroluxClient(new HttpClient { Timeout = TimeSpan.FromSeconds(30) }, probeStore, _clock);
        // A Electrolux girou o token assim que o teste renovou: o novo é gravado mesmo se a API key falhar depois,
        // com a key que já funcionava (se havia uma) para não derrubar a conta por causa da key colada errada.
        // Token novo colado com conta já guardada: o guardado não foi consumido, então fica como está.
        var substituiGuardado = guardado is null || guardado.RefreshToken == colado.RefreshToken;
        void GuardarSeGirou()
        {
            if (!substituiGuardado || probeStore.Current is not { } atual || atual.RefreshToken == colado.RefreshToken) return;
            _electrolux.Adopt(guardado is null ? atual : atual with { ApiKey = guardado.ApiKey });
        }
        try
        {
            var devices = await probe.ListDevicesAsync();
            var gravou = _electrolux.Adopt(probeStore.Current!);
            await ComTravaAsync(() =>
            {
                _acoes++;
                _devices = [];
                _caps.Clear();
                _readings.Clear();
                _nextDevicePoll = DateTimeOffset.MinValue;
                _accountError = null;
                Publish();
            });
            Kick();
            if (!gravou)
                return (true, "Conta conectada, mas o Windows não deixou gravar as credenciais neste PC. Elas valem até fechar o app; depois será preciso conectar de novo.");
            return (true, devices.Count == 0
                ? "Conta conectada, mas nenhum aparelho apareceu. Confira se o ar está cadastrado no app Electrolux."
                : $"Conta conectada: {devices.Count} aparelho(s) encontrado(s).");
        }
        catch (ElectroluxAuthException)
        {
            GuardarSeGirou();
            return (false, "A Electrolux recusou o refresh token. Gere um novo no portal e cole de novo.");
        }
        catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized)
        {
            GuardarSeGirou();
            return (false, guardado is null
                ? "A Electrolux recusou a API key. Corrija a chave e conecte de novo deixando o refresh token em branco: o token já ficou guardado."
                : substituiGuardado
                    ? "A Electrolux recusou a API key nova. A conta segue com a chave anterior; corrija a chave e tente de novo."
                    : "A Electrolux recusou a API key nova. Nada mudou: a conta segue com as credenciais anteriores. O token colado foi consumido; gere outro no portal para tentar de novo.");
        }
        catch (Exception ex)
        {
            GuardarSeGirou();
            Log.Write($"Teste das credenciais falhou: {ex.GetType().Name}: {ex.Message}");
            return (false, ex is HttpRequestException or TaskCanceledException
                ? $"Não foi possível falar com a Electrolux: {ex.Message}"
                : "A conexão com a Electrolux falhou de um jeito inesperado. Veja o log e tente de novo.");
        }
    }

    // ---- regras ----

    private void RebuildEngine()
    {
        var states = LoadRuleStates();
        foreach (var r in _engine.Rules) states[r.Config.Id] = r.SaveState();
        var rules = _settings.Current.Rules.Select(RuleFactory.Create).ToList();
        foreach (var r in rules)
            if (states.TryGetValue(r.Config.Id, out var json))
                try { r.LoadState(json); } catch (JsonException) { }
        var engine = new RuleEngine(rules);
        engine.CopyRuntimeFrom(_engine);
        _engine = engine;
    }

    private static Dictionary<string, string> LoadRuleStates()
    {
        try
        {
            return File.Exists(AppPaths.RuleState)
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(AppPaths.RuleState)) ?? []
                : [];
        }
        catch (JsonException) { return []; }
    }

    private void SaveRuleState()
    {
        // Ajustes de versão mais nova: o motor está vazio e gravaria por cima do estado das regras dela.
        if (_settings.ReadOnly) return;
        var states = _engine.Rules.ToDictionary(r => r.Config.Id, r => r.SaveState());
        states[PausasKey] = _engine.SavePauses();
        var json = JsonSerializer.Serialize(states);
        if (json == _estadoGravado) return;
        try
        {
            File.WriteAllText(AppPaths.RuleState, json);
            _estadoGravado = json;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Estado das regras não gravado: {ex.GetType().Name}");
        }
    }

    private void EnsureDefaultRules()
    {
        var s = _settings.Current;
        if (s.DefaultRulesCreated || s.PcDeviceId is not { } pc || _devices.Count == 0) return;
        var rules = new List<RuleConfig> { new ConfortoConfig(pc), new SaiDoPcConfig(pc) };
        rules.AddRange(_devices.Select(d => new JanelaAbertaConfig(d.Id)));
        rules.AddRange(_devices.Select(d => new ModoNoiteConfig(d.Id)));
        _settings.Update(x => x with { Rules = [.. x.Rules, .. rules], DefaultRulesCreated = true });
        RebuildEngine();
    }

    private void TrackSaidaEvents(DateTimeOffset now)
    {
        foreach (var r in _engine.Rules.OfType<SaiDoPcRule>())
        {
            var atual = r.State.Estagio;
            var antes = _saidaEstagio.GetValueOrDefault(r.Cfg.Id, SaidaEstagio.Presente);
            if (atual == antes) continue;
            if (atual == SaidaEstagio.Desligado) _history.RecordEvent(now, r.Cfg.DeviceId, "sai-do-pc:desligou", "");
            // Voltar a esfriar pelo teto também encerra o tempo desligado que os insights contam.
            else if (antes == SaidaEstagio.Desligado)
                _history.RecordEvent(now, r.Cfg.DeviceId, "sai-do-pc:voltou", "");
            _saidaEstagio[r.Cfg.Id] = atual;
        }
    }

    // ---- publicação ----

    private void Raise(string title, string body)
    {
        Log.Write($"Aviso: {title} — {body}");
        if (_settings.Current.Notifications) Notify?.Invoke(title, body);
    }

    private string NameOf(string deviceId) => _devices.FirstOrDefault(d => d.Id == deviceId)?.Name ?? deviceId;

    /// <summary>Chamar só com a trava do ciclo adquirida.</summary>
    private void Publish()
    {
        _lastState = Snapshot();
        StateChanged?.Invoke(_lastState);
    }

    private StateMessage Snapshot() => new(Interlocked.Increment(ref _stateVersion), BuildState());

    public Task RepublishAsync() => ComTravaAsync(Publish);

    /// <summary>Estado para uma janela que acabou de abrir; com a trava ocupada, o último publicado.</summary>
    public async Task<StateMessage> CurrentStateAsync()
    {
        if (!await _gate.WaitAsync(0)) return _lastState;
        try { return _lastState = Snapshot(); }
        finally { _gate.Release(); }
    }

    /// <remarks>Fora da trava e da thread da tela: 30 dias de histórico levam mais de 100 ms.</remarks>
    public async Task<string> BuildInsightsAsync(int days)
    {
        Func<string> montar = () => "";
        await ComTravaAsync(() =>
        {
            var (ajustes, aparelhos, leituras, clima, motor) =
                (_settings.Current, _devices, new Dictionary<string, DeviceSnapshot>(_readings), _weatherNow, _engine);
            montar = () => InsightsBuilder.Build(ajustes, aparelhos, leituras, _history, clima, motor, _clock.GetUtcNow(), days);
        });
        return await Task.Run(montar);
    }

    private string BuildState() =>
        ViewStateBuilder.Build(new ViewInputs(
            _settings.Current, _tokens.Load() is not null, _accountError, _updatedAt, _weatherNow,
            _devices, _readings, _caps, _engine, _lastResult, _history, _clock.GetUtcNow(),
            MesaAparelho() is { } aparelho ? new MesaStatus(_mesaFase, aparelho, _mesa.Tracker.Ultima, _settings.Current.Mesa?.Final) : null));

    public void Dispose()
    {
        _presence.Changed -= Kick;
        _gpu.Dispose();
        _history.Dispose();
    }

    private sealed class MemoryTokenStore(ElectroluxCredentials initial) : ITokenStore
    {
        public ElectroluxCredentials? Current { get; private set; } = initial;
        public ElectroluxCredentials? Load() => Current;
        public void Save(ElectroluxCredentials credentials) => Current = credentials;
    }
}

public enum MesaFase { Procurando, Ok, SemSinal }

public sealed record MesaStatus(MesaFase Fase, string AparelhoId, RoomReading? Ultima, string? Final);

public static class RuleFactory
{
    public static IRule Create(RuleConfig c) => c switch
    {
        ConfortoConfig x => new ConfortoRule(x),
        SaiDoPcConfig x => new SaiDoPcRule(x),
        JanelaAbertaConfig x => new JanelaAbertaRule(x),
        ModoNoiteConfig x => new ModoNoiteRule(x),
        _ => throw new NotSupportedException(c.GetType().Name),
    };
}
