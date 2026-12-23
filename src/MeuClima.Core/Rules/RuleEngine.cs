using MeuClima.Core.Devices;

namespace MeuClima.Core.Rules;

public sealed record PlannedCommands(string DeviceId, string RuleName, IReadOnlyList<DeviceCommand> Commands)
{
    /// <summary>Avisos da regra sobre este aparelho: saem só quando o envio for aceito.</summary>
    public IReadOnlyList<Notification> Notifications { get; init; } = [];
}

public enum ActiveKind { Acting, Watching, Waiting }

public sealed record ActiveRule(string RuleId, string DeviceId, RuleStatus Status, string? BlockedBy, ActiveKind Kind = ActiveKind.Acting);

public sealed record RuleTrace(string RuleName, string DeviceId, string Text);

public sealed record EngineResult(
    IReadOnlyList<PlannedCommands> Commands,
    IReadOnlyList<Notification> Notifications,
    IReadOnlyList<ActiveRule> Active)
{
    public IReadOnlyList<RuleTrace> Traces { get; init; } = [];
}

/// <summary>Avalia as regras, decide quem controla cada aparelho e planeja o que enviar.</summary>
/// <remarks>
/// Ajuste manual pausa as automações do aparelho. Mudança no estado reportado que o Meu Clima não
/// comandou na janela de confirmação conta como manual: controle remoto ou app do celular. Desligar tem
/// janela própria: o aparelho leva de 5 a 7 min para aparecer desligado.
/// </remarks>
public sealed class RuleEngine(IEnumerable<IRule> rules)
{
    public static readonly TimeSpan ManualPause = TimeSpan.FromMinutes(60);
    public static readonly TimeSpan DefaultConfirmationWindow = TimeSpan.FromMinutes(3);
    /// <summary>Somado à janela de confirmação quando o comando é desligar.</summary>
    private static readonly TimeSpan DemoraDoDesligar = TimeSpan.FromMinutes(5);

    /// <summary>Precisa cobrir o intervalo de leitura; senão o próprio comando volta como "manual".</summary>
    public TimeSpan ConfirmationWindow { get; set; } = DefaultConfirmationWindow;

    /// <summary>Entre leituras mais distantes que isto (suspensão, rede fora), não dá para saber quem mudou o aparelho.</summary>
    public TimeSpan MaxObservationGap { get; set; } = RuleContext.DefaultMaxReadingAge;

    /// <summary>O que cada aparelho declara aceitar; o plano é ajustado antes de comparar com o estado esperado.</summary>
    public Func<string, DeviceCapabilities?> Capabilities { get; set; } = _ => null;

    private readonly Dictionary<(string, string), string> _foraRegistrado = [];
    private readonly List<IRule> _rules = [.. rules.OrderByDescending(r => r.Priority)];
    private readonly Dictionary<string, DateTimeOffset> _pausedUntil = [];
    private readonly Dictionary<string, DateTimeOffset> _lastSent = [];
    /// <summary>Fim da pausa criada só por desligar no controle; religar solta se a pausa ainda for essa.</summary>
    private readonly Dictionary<string, DateTimeOffset> _pausaDoDesligar = [];
    /// <summary>Quando o aparelho foi ligado no controle sem ajuste; a ventilação que ele reajusta depois não pausa.</summary>
    private readonly Dictionary<string, DateTimeOffset> _ligouNoControle = [];
    private readonly Dictionary<string, (DateTimeOffset At, List<DeviceCommand> Cmds)> _pending = [];
    private readonly Dictionary<string, DesligarEnviado> _desligando = [];
    private readonly HashSet<string> _failingRules = [];
    private readonly Dictionary<string, AjusteDoConforto> _ajustes = [];
    /// <summary>Pendente que o clique ainda sem resposta substituiu, por aparelho e tipo de comando.</summary>
    private readonly Dictionary<(string Device, Type Tipo), (int Clique, DeviceCommand? Coberto)> _cobertoPorClique = [];
    private int _cliques;

    public IReadOnlyList<IRule> Rules => _rules;

    public DateTimeOffset? PausedUntil(string deviceId, DateTimeOffset now) =>
        _pausedUntil.TryGetValue(deviceId, out var u) && u > now ? u : null;

    public void Pause(string deviceId, DateTimeOffset until) => _pausedUntil[deviceId] = until;

    public void Resume(string deviceId) => _pausedUntil.Remove(deviceId);

    /// <summary>Pausas manuais em JSON, para sobreviver a reinício do app (atualização, PC desligado).</summary>
    public string SavePauses() => System.Text.Json.JsonSerializer.Serialize(new PausasSalvas(_pausedUntil, _pausaDoDesligar, _ligouNoControle, _ajustes, _desligando));

    public void LoadPauses(string json)
    {
        try
        {
            // Versões até a 0.4.0 gravavam só o dicionário de pausas.
            var salvas = json.Contains("\"pausas\"")
                ? System.Text.Json.JsonSerializer.Deserialize<PausasSalvas>(json)
                : new PausasSalvas(System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset>>(json) ?? [], [], [], [], []);
            foreach (var (id, ate) in salvas?.pausas ?? []) _pausedUntil[id] = ate;
            foreach (var (id, ate) in salvas?.doDesligar ?? []) _pausaDoDesligar[id] = ate;
            foreach (var (id, em) in salvas?.ligouNoControle ?? []) _ligouNoControle[id] = em;
            foreach (var (id, d) in salvas?.desligando ?? []) _desligando[id] = d;
            foreach (var (id, a) in salvas?.ajustes ?? [])
            {
                a.Carregado();
                _ajustes[id] = a;
            }
        }
        catch (System.Text.Json.JsonException) { }
    }

    private sealed record PausasSalvas(Dictionary<string, DateTimeOffset> pausas, Dictionary<string, DateTimeOffset>? doDesligar,
        Dictionary<string, DateTimeOffset>? ligouNoControle, Dictionary<string, AjusteDoConforto>? ajustes,
        Dictionary<string, DesligarEnviado>? desligando);

    /// <summary>Desligar que a leitura ainda não mostrou.</summary>
    /// <param name="Esperado">Falso se um ligar saiu depois, se ficou sem resposta ou se você mexeu no ar: aí só evita contar como manual.</param>
    private sealed record DesligarEnviado(DateTimeOffset At, bool Esperado);

    private IEnumerable<ConfortoRule> Confortos(string deviceId) =>
        _rules.OfType<ConfortoRule>().Where(c => c.Cfg.Enabled && c.Cfg.DeviceId == deviceId);

    /// <summary>O que falta para o ar voltar ao normal, se o Conforto soltasse o aparelho agora.</summary>
    public IReadOnlyList<DeviceCommand> Devolucao(DeviceSnapshot dev) => _ajustes.GetValueOrDefault(dev.Id)?.Devolucao(dev) ?? [];

    private AjusteDoConforto AjusteDe(ConfortoRule regra)
    {
        var id = regra.Cfg.DeviceId;
        if (!_ajustes.TryGetValue(id, out var a)) a = _ajustes[id] = new AjusteDoConforto();
        a.NormalC = regra.Cfg.MaxC;
        return a;
    }

    /// <summary>Chamar quando o envio de um plano começa; o retorno volta em <see cref="Enviado"/>.</summary>
    public IReadOnlyList<AjusteDoConforto.Marca> Enviando(PlannedCommands plano, DeviceSnapshot dev, DateTimeOffset now) =>
        _rules.OfType<ConfortoRule>().FirstOrDefault(r => r.Cfg.Enabled && r.Cfg.DeviceId == plano.DeviceId && r.Name == plano.RuleName) is { } regra
            ? AjusteDe(regra).Enviando(plano.Commands, dev, now) : [];

    public void Enviado(string deviceId, IReadOnlyList<AjusteDoConforto.Marca> marcas, IReadOnlyList<DeviceCommand> naoSairam) =>
        _ajustes.GetValueOrDefault(deviceId)?.Enviado(marcas, naoSairam);

    /// <summary>Pausa pedida por você: devolve o ar ao normal, porque ninguém cuida dele até a pausa acabar.</summary>
    public void PauseByUser(string deviceId, DateTimeOffset until)
    {
        if (_ajustes.GetValueOrDefault(deviceId) is { } a) a.Devolvendo = true;
        foreach (var c in Confortos(deviceId)) c.OnManualChange(deviceId);
        Pause(deviceId, until);
    }

    /// <summary>Chamar antes de trocar a regra: o que o Conforto fazia não segue para outro aparelho nem volta ao religar a regra.</summary>
    public void RuleChanging(string ruleId, RuleConfig? nova)
    {
        if (_rules.FirstOrDefault(r => r.Config.Id == ruleId) is not ConfortoRule c) return;
        if (nova is ConfortoConfig n && n.DeviceId != c.Cfg.DeviceId) c.Zerar();
        else if (nova is not ConfortoConfig { Enabled: true }) c.OnManualChange(c.Cfg.DeviceId);
    }

    public sealed record Clique(string DeviceId, int Numero, IReadOnlyList<DeviceCommand> Comandos);

    /// <summary>Seu clique, antes do envio: a tela já conta com ele e as automações pausam.</summary>
    /// <returns>Devolver em <see cref="CliqueTerminou"/> quando a nuvem responder.</returns>
    public Clique Clicar(string deviceId, IReadOnlyList<DeviceCommand> cmds, DateTimeOffset now)
    {
        var clique = new Clique(deviceId, ++_cliques, cmds);
        var pendentes = _pending.TryGetValue(deviceId, out var p) && now - p.At <= ConfirmationWindow ? p.Cmds : [];
        foreach (var tipo in cmds.Select(c => c.GetType()))
            _cobertoPorClique[(deviceId, tipo)] = _cobertoPorClique.TryGetValue((deviceId, tipo), out var x)
                ? (clique.Numero, x.Coberto) : (clique.Numero, pendentes.LastOrDefault(c => c.GetType() == tipo));
        Pendurar(deviceId, cmds, now, null);
        _ajustes.GetValueOrDefault(deviceId)?.Tocar(cmds, clique.Numero);
        ManualChange(deviceId, now);
        return clique;
    }

    /// <summary>Resposta da nuvem ao clique: o que falhou devolve o lugar ao que estava pendente e ao que era do Conforto.</summary>
    /// <param name="incerto">Sem resposta: segue pendente, e a leitura decide de quem é o campo.</param>
    public void CliqueTerminou(Clique clique, IReadOnlyList<DeviceCommand> aceitos, DeviceCommand? incerto)
    {
        var id = clique.DeviceId;
        foreach (var c in clique.Comandos)
        {
            var aceito = aceitos.Contains(c);
            _ajustes.GetValueOrDefault(id)?.TerminarToque(c, clique.Numero, aceito);
            var chave = (id, c.GetType());
            if (!_cobertoPorClique.TryGetValue(chave, out var x)) continue;
            var valeu = aceito || c == incerto;
            if (x.Clique != clique.Numero)
            {
                if (valeu) _cobertoPorClique[chave] = (x.Clique, c);
                continue;
            }
            _cobertoPorClique.Remove(chave);
            if (valeu) continue;
            DiscardPending(id, [c]);
            if (x.Coberto is not { } antes) continue;
            if (!_pending.TryGetValue(id, out var p)) p = _pending[id] = (_lastSent[id], []);
            p.Cmds.Add(antes);
        }
    }

    /// <summary>Ajuste do usuário: pausa as automações do aparelho e avisa as regras (ex.: cancela a "Janela aberta").</summary>
    public void ManualChange(string deviceId, DateTimeOffset now)
    {
        Pause(deviceId, now + ManualPause);
        foreach (var r in _rules) r.OnManualChange(deviceId);
    }

    /// <summary>Leva pausas, envios e pendências para um motor recriado (regra salva ou excluída).</summary>
    public void CopyRuntimeFrom(RuleEngine other)
    {
        ConfirmationWindow = other.ConfirmationWindow;
        MaxObservationGap = other.MaxObservationGap;
        foreach (var (k, v) in other._pausedUntil) _pausedUntil[k] = v;
        foreach (var (k, v) in other._pausaDoDesligar) _pausaDoDesligar[k] = v;
        foreach (var (k, v) in other._ligouNoControle) _ligouNoControle[k] = v;
        foreach (var (k, v) in other._lastSent) _lastSent[k] = v;
        foreach (var (k, v) in other._pending) _pending[k] = (v.At, [.. v.Cmds]);
        foreach (var (k, v) in other._desligando) _desligando[k] = v;
        _failingRules.UnionWith(other._failingRules);
        foreach (var (k, v) in other._ajustes) _ajustes[k] = v;
        foreach (var (k, v) in other._cobertoPorClique) _cobertoPorClique[k] = v;
        _cliques = other._cliques;
    }

    /// <summary>Tira do estado otimista comandos que não chegaram ao aparelho.</summary>
    public void DiscardPending(string deviceId, IEnumerable<DeviceCommand> cmds)
    {
        if (!_pending.TryGetValue(deviceId, out var p)) return;
        foreach (var c in cmds) p.Cmds.Remove(c);
        if (p.Cmds.Count == 0) _pending.Remove(deviceId);
    }

    public IReadOnlyList<DeviceCommand> Pendentes(string deviceId) =>
        _pending.TryGetValue(deviceId, out var p) ? [.. p.Cmds] : [];

    /// <summary>Registra comando enviado (por regra ou pelo usuário) para o estado otimista e a detecção de manual.</summary>
    /// <param name="pendentesAntes">O que estava pendente quando o envio começou: o que entrou depois (clique dado
    /// enquanto ele saía) é mais novo e fica.</param>
    /// <param name="incerto">O que saiu sem resposta da nuvem.</param>
    public void RecordSent(string deviceId, IReadOnlyList<DeviceCommand> cmds, DateTimeOffset now,
        IReadOnlyList<DeviceCommand>? pendentesAntes = null, DeviceCommand? incerto = null)
    {
        Pendurar(deviceId, cmds, now, pendentesAntes);
        if (cmds.Any(c => c != incerto && c is DeviceCommand.Power { On: false } or DeviceCommand.SetFan { Fan: not FanSpeed.Turbo }))
            foreach (var r in _rules.OfType<ConfortoRule>().Where(r => r.Cfg.DeviceId == deviceId)) r.TurboDevolvido(now);
        if (cmds.OfType<DeviceCommand.Power>().LastOrDefault() is not { } power) return;
        if (!power.On) _desligando[deviceId] = new(now, power != incerto);
        else if (_desligando.TryGetValue(deviceId, out var d)) _desligando[deviceId] = d with { Esperado = false };
    }

    private void Pendurar(string deviceId, IReadOnlyList<DeviceCommand> cmds, DateTimeOffset now, IReadOnlyList<DeviceCommand>? pendentesAntes)
    {
        _lastSent[deviceId] = now;
        if (!_pending.TryGetValue(deviceId, out var p) || now - p.At > ConfirmationWindow) p = (now, []);
        bool Entrou(DeviceCommand x) => pendentesAntes is not null && !pendentesAntes.Contains(x, ReferenceEqualityComparer.Instance);
        var novos = cmds.Where(c => !p.Cmds.Any(x => x.GetType() == c.GetType() && Entrou(x))).ToList();
        if (pendentesAntes is not null)
            foreach (var c in cmds.Except(novos))
                if (_cobertoPorClique.TryGetValue((deviceId, c.GetType()), out var x)) _cobertoPorClique[(deviceId, c.GetType())] = (x.Clique, c);
        // Comando novo substitui o pendente do mesmo tipo; senão o "Frio" antigo nunca se confirma depois do "Auto".
        p.Cmds.RemoveAll(antigo => novos.Any(n => n.GetType() == antigo.GetType()));
        p.Cmds.AddRange(novos);
        _pending[deviceId] = (now, p.Cmds);
    }

    private DesligarEnviado? Desligando(string deviceId, DateTimeOffset now) =>
        _desligando.TryGetValue(deviceId, out var d) && now - d.At <= ConfirmationWindow + DemoraDoDesligar ? d : null;

    /// <summary>Compara leituras consecutivas; mudança sem comando recente pausa as automações do aparelho.</summary>
    public bool ObserveReading(DeviceSnapshot previous, DeviceSnapshot current, DateTimeOffset now)
    {
        var desligando = Desligando(current.Id, now) is not null;
        if (current.Connected && !current.On) _desligando.Remove(current.Id);
        if (!previous.Connected || !current.Connected || current.ReadAt - previous.ReadAt > MaxObservationGap) return false;
        var mudou = previous.On != current.On || previous.Mode != current.Mode || previous.Fan != current.Fan
                    || previous.TargetC != current.TargetC;
        if (!mudou) return false;
        // Primeira leitura depois do envio, mesmo tarde (PC suspenso): ainda é ela que mostra o comando.
        var pendentes = _lastSent.TryGetValue(current.Id, out var t) && (now - t <= ConfirmationWindow || t >= previous.ReadAt)
            && _pending.TryGetValue(current.Id, out var p) ? p.Cmds : null;
        if (pendentes is not null && !Contradicts(previous, current, pendentes)) return false;
        if (desligando && previous.On && !current.On && !Contradicts(previous with { On = false }, current, pendentes ?? [])) return false;
        if (!previous.On && current.On && previous.Mode == current.Mode && previous.TargetC == current.TargetC)
            return LigouNoControle(current.Id, now);
        if (_ligouNoControle.TryGetValue(current.Id, out var ligou) && now - ligou <= ConfirmationWindow
            && previous.On == current.On && previous.Mode == current.Mode && previous.TargetC == current.TargetC)
            return false;
        var soDesligou = previous.On && !current.On && PausedUntil(current.Id, now) is null;
        var tocados = new List<DeviceCommand>();
        if (previous.Fan != current.Fan) tocados.Add(new DeviceCommand.SetFan(current.Fan));
        if (previous.TargetC != current.TargetC) tocados.Add(new DeviceCommand.SetTarget(current.TargetC ?? 0));
        _ajustes.GetValueOrDefault(current.Id)?.Tocar(tocados);
        ManualChange(current.Id, now);
        if (soDesligou) _pausaDoDesligar[current.Id] = _pausedUntil[current.Id];
        // Sem isso, Expected reaplicaria o pedido do app por cima do ajuste do usuário até a janela fechar.
        _pending.Remove(current.Id);
        if (_desligando.TryGetValue(current.Id, out var d)) _desligando[current.Id] = d with { Esperado = false };
        return true;
    }

    /// <summary>Ligar sem mudar modo nem alvo: as regras assumem na hora, sem a pausa de ajuste manual.</summary>
    private bool LigouNoControle(string deviceId, DateTimeOffset now)
    {
        foreach (var r in _rules) r.OnManualChange(deviceId);
        // Ajuste ou pausa pedida depois do desligar trocam o fim da pausa: aí ela fica.
        if (_pausaDoDesligar.Remove(deviceId, out var ate) && _pausedUntil.TryGetValue(deviceId, out var atual) && atual == ate)
            Resume(deviceId);
        _ligouNoControle[deviceId] = now;
        _desligando.Remove(deviceId);
        _pending.Remove(deviceId);
        return false;
    }

    /// <summary>Mudança que diverge do que foi pedido (ex.: pedi 22 °C, apareceu 26 °C) é do usuário.</summary>
    /// <remarks>
    /// Campo sem comando pendente só pode mudar sozinho depois de ligar ou trocar o modo (o aparelho reajusta
    /// ventilação e alvo até três leituras depois, medido em 14/10); fora disso, mudança sem pedido é do usuário.
    /// A energia nunca muda sozinha.
    /// </remarks>
    private static bool Contradicts(DeviceSnapshot prev, DeviceSnapshot cur, List<DeviceCommand> cmds)
    {
        if (prev.On != cur.On && !cmds.OfType<DeviceCommand.Power>().Any(c => c.On == cur.On)) return true;
        var colateral = cmds.Any(c => c is DeviceCommand.SetMode or DeviceCommand.Power { On: true });
        bool Diverge<T>(Func<T, bool> pede, bool mudou) =>
            mudou && (cmds.OfType<T>().Any() ? !cmds.OfType<T>().Any(pede) : !colateral);
        return Diverge<DeviceCommand.SetTarget>(c => c.TargetC == cur.TargetC, prev.TargetC != cur.TargetC)
               || Diverge<DeviceCommand.SetMode>(c => c.Mode == cur.Mode, prev.Mode != cur.Mode)
               || Diverge<DeviceCommand.SetFan>(c => c.Fan == cur.Fan, prev.Fan != cur.Fan);
    }

    /// <summary>Estado esperado: leitura da nuvem com os comandos ainda não confirmados aplicados por cima.</summary>
    public DeviceSnapshot Expected(DeviceSnapshot reading, DateTimeOffset now)
    {
        var esperado = ComPendentes(reading, now);
        var ligando = _pending.TryGetValue(reading.Id, out var p) && now - p.At <= ConfirmationWindow && p.Cmds.Contains(new DeviceCommand.Power(true));
        return esperado.On && !ligando && Desligando(reading.Id, now) is { Esperado: true } ? esperado with { On = false } : esperado;
    }

    private DeviceSnapshot ComPendentes(DeviceSnapshot reading, DateTimeOffset now)
    {
        if (!_pending.TryGetValue(reading.Id, out var p)) return reading;
        if (now - p.At > ConfirmationWindow) return reading;
        // Confirmado: o pendente segue até o fim da janela para ObserveReading separar efeito colateral de ajuste manual.
        if (p.Cmds.All(c => c.IsSatisfiedBy(reading))) return reading;
        return p.Cmds.Aggregate(reading, (s, c) => c.ApplyTo(s));
    }

    /// <summary>Aparelhos que o Conforto soltou: sem regra, volta tudo ao normal; em pausa, só a secagem, o turbo e o arranque.</summary>
    private IEnumerable<PlannedCommands> DevolverSoltos(RuleContext ctx, Dictionary<string, DeviceSnapshot> expected, Func<string, bool> ocupado)
    {
        foreach (var (id, a) in _ajustes.ToList())
        {
            if (a.Campos.Count == 0)
            {
                _ajustes.Remove(id);
                continue;
            }
            if (ocupado(id) || !expected.TryGetValue(id, out var dev) || !dev.Connected) continue;
            if (Confortos(id).FirstOrDefault() is { } regra)
            {
                // Em Quente posto por você, o Conforto espera e não cuida de nada.
                var solto = PausedUntil(id, ctx.Now) is not null || (dev.Mode == AcMode.Heat && !regra.Cfg.AllowHeat);
                a.Devolvendo |= solto && a.Especial;
                if (!solto || !a.Devolvendo) continue;
            }
            var plano = CommandPlanner.Plan(dev, a.Devolucao(dev));
            if (plano.Count > 0) yield return new PlannedCommands(id, "Conforto", plano);
        }
    }

    private static string NomeDoModo(AcMode m) => m switch
    {
        AcMode.Cool => "Frio", AcMode.Heat => "Quente", AcMode.FanOnly => "Ventilar", AcMode.Dry => "Desumidificar", _ => "Auto",
    };

    public EngineResult Evaluate(RuleContext ctx)
    {
        var expected = ctx.Devices.ToDictionary(kv => kv.Key, kv => Expected(kv.Value, ctx.Now));
        var owner = new Dictionary<string, IRule>();
        bool Velha(string id) => ctx.Devices.TryGetValue(id, out var d) && ctx.Now - d.ReadAt > ctx.MaxReadingAge;
        var ctxExp = ctx with
        {
            Devices = expected,
            Blocked = id => owner.ContainsKey(id) || PausedUntil(id, ctx.Now) is not null || Velha(id),
        };
        ctxExp = ctxExp with { Devolucao = Devolucao };
        foreach (var (id, a) in _ajustes)
            if (ctx.Devices.TryGetValue(id, out var lida)) a.Ler(lida, ConfirmationWindow);
        var commands = new List<PlannedCommands>();
        var notes = new List<Notification>();
        var active = new List<ActiveRule>();
        var traces = new List<RuleTrace>();

        foreach (var rule in _rules.Where(r => r.Config.Enabled))
        {
            RuleOutput output;
            try { output = rule.Evaluate(ctxExp); }
            catch (Exception ex)
            {
                // Avisa uma vez por sequência de erros; o ciclo roda a cada poucos segundos.
                if (_failingRules.Add(rule.Config.Id)) notes.Add(new Notification($"Erro na regra {rule.Name}", ex.Message));
                continue;
            }
            _failingRules.Remove(rule.Config.Id);
            notes.AddRange(output.Notifications.Where(n => n.DeviceId is null).Select(n => n with { RuleName = rule.Name }));
            traces.AddRange(output.Traces.Select(t => new RuleTrace(rule.Name, t.DeviceId, t.Text)));

            foreach (var (deviceId, desired) in output.Claims)
            {
                string? bloqueio = null;
                if (owner.TryGetValue(deviceId, out var dono)) bloqueio = dono.Name;
                else if (PausedUntil(deviceId, ctx.Now) is { } ate) bloqueio = $"ajuste manual · volta às {ate.ToOffset(ctx.TimeZone.GetUtcOffset(ate)):HH\\:mm}";
                else if (!expected.TryGetValue(deviceId, out var dev) || !dev.Connected) bloqueio = "aparelho sem conexão";
                else if (Velha(deviceId)) bloqueio = $"sem leitura nova desde {dev.ReadAt.ToOffset(ctx.TimeZone.GetUtcOffset(dev.ReadAt)):HH\\:mm}";

                // Ajustar antes do Plan: alvo limitado à faixa vira o esperado e não reenvia a cada ciclo.
                IReadOnlyList<DeviceCommand> cabe = [];
                if (bloqueio is null)
                {
                    cabe = CommandPlanner.Fit([.. desired], Capabilities(deviceId), out var fora);
                    var foraTexto = string.Join(", ", fora);
                    if (_foraRegistrado.GetValueOrDefault((deviceId, rule.Name), "") != foraTexto)
                    {
                        _foraRegistrado[(deviceId, rule.Name)] = foraTexto;
                        if (fora.Count > 0)
                            traces.Add(new RuleTrace(rule.Name, deviceId, $"fora do que o aparelho aceita: {foraTexto}{(cabe.Count == 0 ? "; nada enviado" : "")}"));
                    }
                    if (fora.OfType<DeviceCommand.SetMode>().FirstOrDefault() is { } modo)
                        bloqueio = $"o aparelho não aceita o modo {NomeDoModo(modo.Mode)}";
                }

                if (output.Status is { } st) active.Add(new ActiveRule(rule.Config.Id, deviceId, st, bloqueio));
                if (bloqueio is not null) continue;

                owner[deviceId] = rule;
                if (rule is ConfortoRule conforto)
                {
                    var ajuste = AjusteDe(conforto);
                    ajuste.Arrancando = conforto.Arrancando;
                    ajuste.Assumir(cabe, ctx.Devices[deviceId], ConfirmationWindow);
                }
                var plan = CommandPlanner.Plan(expected[deviceId], cabe);
                if (plan.Count > 0)
                    commands.Add(new PlannedCommands(deviceId, rule.Name, plan)
                    {
                        Notifications = [.. output.Notifications.Where(n => n.DeviceId == deviceId).Select(n => n with { RuleName = rule.Name })],
                    });
            }
            foreach (var (deviceId, (st, waiting)) in output.Observed)
                if (!output.Claims.ContainsKey(deviceId))
                    active.Add(new ActiveRule(rule.Config.Id, deviceId, st, null, waiting ? ActiveKind.Waiting : ActiveKind.Watching));
        }
        commands.AddRange(DevolverSoltos(ctx, expected, id => owner.ContainsKey(id) || Velha(id)));
        return new EngineResult(commands, notes, active) { Traces = traces };
    }
}
