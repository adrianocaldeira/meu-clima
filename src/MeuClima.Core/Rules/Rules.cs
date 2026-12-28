using System.Globalization;
using System.Text.Json;
using MeuClima.Core.Devices;
using MeuClima.Core.Sensors;
using MeuClima.Core.Weather;
using static MeuClima.Core.Devices.DeviceCommand;

namespace MeuClima.Core.Rules;

public interface IRule
{
    RuleConfig Config { get; }
    string Name { get; }
    int Priority { get; }
    RuleOutput Evaluate(RuleContext ctx);
    string SaveState();
    void LoadState(string json);

    /// <summary>O usuário mexeu no aparelho (controle, app do celular ou bandeja).</summary>
    void OnManualChange(string deviceId);
}

/// <summary>Regra com estado tipado, persistido em JSON para sobreviver a reinício do app.</summary>
public abstract class Rule<TConfig, TState>(TConfig config) : IRule
    where TConfig : RuleConfig
    where TState : class, new()
{
    public TConfig Cfg { get; } = config;
    public RuleConfig Config => Cfg;
    public TState State { get; protected set; } = new();
    public abstract string Name { get; }
    public abstract int Priority { get; }
    public abstract RuleOutput Evaluate(RuleContext ctx);
    public string SaveState() => JsonSerializer.Serialize(State);
    public void LoadState(string json) => State = JsonSerializer.Deserialize<TState>(json) ?? new();
    public virtual void OnManualChange(string deviceId) { }

    protected static string Hm(RuleContext ctx, DateTimeOffset t) =>
        TimeZoneInfo.ConvertTime(t, ctx.TimeZone).ToString("HH:mm", CultureInfo.InvariantCulture);

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Temperatura para texto: "24", "23,6", em pt-BR mesmo num Windows em outro idioma.</summary>
    protected static string C(double? v) => v?.ToString("0.#", PtBr) ?? "-";
}

public static class RulePriority
{
    public const int JanelaAberta = 50, ModoNoite = 40, SaiDoPc = 30, Conforto = 20;
}

public enum ConfortoFase { Parado, Turbo, Manter, Ventilar, Aquecer, Secar }

/// <summary>Trecho de turbo; o teto vale pela soma numa janela de <see cref="ConfortoRule.JanelaTurbo"/>.</summary>
public sealed record TurboUso(DateTimeOffset Inicio, DateTimeOffset Fim);

/// <summary>Desde quando uma condição vale. Depois de duas leituras do mesmo lado, uma leitura isolada do outro lado
/// não zera a contagem (o sensor oscila 1 °C); duas seguidas zeram.</summary>
public sealed class Marca
{
    public DateTimeOffset? Desde { get; set; }
    public int Lado { get; set; }
    public int Contra { get; set; }

    public void Ler(bool vale, DateTimeOffset leitura)
    {
        if (vale)
        {
            Desde ??= leitura;
            Lado++;
            Contra = 0;
            return;
        }
        if (Desde is null) return;
        if (Lado >= 2 && ++Contra < ConfortoRule.LeiturasContra) return;
        (Desde, Lado, Contra) = (null, 0, 0);
    }
}

public sealed class ConfortoState
{
    public ConfortoFase Fase { get; set; }
    public DateTimeOffset? TurboDesde { get; set; }
    /// <summary>Turbo bateu o teto sem chegar à máxima: só volta com dentro na faixa ou <see cref="ConfortoRule.JanelaTurbo"/> depois.</summary>
    public bool TurboEsgotado { get; set; }
    /// <summary>Leitura de dentro quando o turbo começou.</summary>
    public double? TurboInicioC { get; set; }
    /// <summary>Turbo inteiro sem baixar 1 °C: leitura que o sensor travou. Some quando a leitura muda.</summary>
    public double? SensorParadoEm { get; set; }
    /// <summary>Leitura no primeiro turbo da janela: turbos picados por ausência contam como um só.</summary>
    public double? TurboSerieC { get; set; }
    public List<TurboUso> Turbos { get; set; } = [];
    /// <summary>O último turbo da regra ainda pode estar no aparelho: some quando a leitura mostra outra ventilação.</summary>
    public bool TurboNoAr { get; set; }
    public Marca Acima { get; set; } = new();
    public Marca Quente { get; set; } = new();
    public Marca NoPiso { get; set; } = new();
    public Marca Abaixo { get; set; } = new();
    /// <summary>Dentro acima da mínima: tira do aquecimento.</summary>
    public Marca Morno { get; set; } = new();
    /// <summary>Dentro chegou a 2 °C acima da máxima: esfria sem o econômico até voltar à máxima.</summary>
    public bool LongeDoAlvo { get; set; }
    /// <summary>Graus a menos no alvo enquanto a sala está longe da máxima: 2, depois 1 quando faltar 1 °C.</summary>
    public int Arranque { get; set; }
    public double? UltimaAmb { get; set; }
    /// <summary>Subida de 3 °C ou mais de uma leitura para a outra: pede a confirmação normal, não a curta.</summary>
    public DateTimeOffset? SaltoEm { get; set; }
    public DateTimeOffset? UltimoAvisoFora { get; set; }
    /// <summary>Compressor mudou há pouco: a troca pedida espera até aqui.</summary>
    public DateTimeOffset? ProtegeAte { get; set; }
    public bool AvisouLigar { get; set; }
    public bool AvisouTurbo { get; set; }
    /// <summary>Hora da última leitura avaliada; uma lacuna maior que <see cref="ConfortoRule.Lacuna"/> recomeça as fases.</summary>
    public DateTimeOffset? UltimaLeitura { get; set; }
    /// <summary>Dentro vinha do termômetro da mesa; null antes da primeira leitura.</summary>
    public bool? DaMesa { get; set; }
    /// <summary>Termômetro sem sinal: o termostato do ar se regula, sem turbo, ventilar nem desligar pela leitura.</summary>
    public bool Termostato { get; set; }
    /// <summary>Umidade da mesa suavizada: só ventilar já a sobe 10 pontos em 10 min, e a fase ficaria indo e voltando.</summary>
    public double? Umidade { get; set; }
    public DateTimeOffset? UmidadeEm { get; set; }
    /// <summary>Alvo do ar já descontada a umidade, e a temperatura da faixa que o originou.</summary>
    public int? AlvoBase { get; set; }
    public int? AlvoFaixa { get; set; }
    /// <summary>Graus a menos no alvo quando o ar para antes de a mesa chegar à máxima.</summary>
    public int Reforco { get; set; }
    public DateTimeOffset? ReforcoEm { get; set; }
    public double? ReforcoC { get; set; }
    /// <summary>Dentro com folga abaixo da máxima: devolve o alvo que o reforço baixou.</summary>
    public Marca Folga { get; set; } = new();
    public DateTimeOffset? UmidoDesde { get; set; }
    public bool AlertaUmido { get; set; }
    public DateTimeOffset? UltimoAvisoUmido { get; set; }
    /// <summary>"Agora não": o alerta de umidade fica quieto até aqui.</summary>
    public DateTimeOffset? UmidoSilencioAte { get; set; }
    public DateTimeOffset? SecandoDesde { get; set; }
    public double? SecarInicioPct { get; set; }
    /// <summary>Saída curta no meio da secagem: devolve tudo, não só a ventilação.</summary>
    public bool DevolveTudo { get; set; }
}

/// <summary>Mantém dentro entre a mínima e a máxima com o menor gasto: frio econômico, ventilar e turbo só no calor forte.</summary>
/// <remarks>
/// Com o termômetro da mesa, a faixa vale para a sensação (<see cref="Sensacao"/>). Sem ele, o sensor do ar mede graus
/// inteiros, salta e trava: é para ele que existem o salto, o sensor parado e as confirmações mais longas.
/// Nunca usa o modo Auto, que aquece sozinho quando dentro fica abaixo do alvo.
/// </remarks>
public sealed class ConfortoRule(ConfortoConfig cfg) : Rule<ConfortoConfig, ConfortoState>(cfg)
{
    public static readonly TimeSpan Confirmacao = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan ConfirmacaoPiso = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan ConfirmacaoForte = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan AvisoForaCarencia = TimeSpan.FromHours(3);
    /// <summary>Sem leitura por mais que isto (PC desligado, suspenso, app fechado), nada do que se via antes vale.</summary>
    public static readonly TimeSpan Lacuna = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan JanelaTurbo = TimeSpan.FromHours(2);
    /// <summary>Tempo sem usar o PC (inclui os 5 min até contar como ausente) em que a fase fica guardada.</summary>
    public static readonly TimeSpan SaidaCurta = TimeSpan.FromMinutes(15);
    /// <summary>Turbo com menos que isto de saldo não começa: um turbo curto só gastaria o saldo.</summary>
    public static readonly TimeSpan TurboMinimo = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan CicloMinimo = TimeSpan.FromMinutes(5);
    /// <summary>Em frio por este tempo sem a mesa baixar <see cref="ReforcoQuedaC"/>, o alvo desce 1 °C.</summary>
    public static readonly TimeSpan ReforcoEspera = TimeSpan.FromMinutes(15);
    public const double ReforcoQuedaC = 0.3;
    public const int ReforcoMaxC = 2;
    /// <summary>Folga abaixo da máxima que, por <see cref="ReforcoEspera"/>, devolve 1 °C do reforço.</summary>
    public const double ReforcoFolgaC = 0.5;
    /// <summary>Com o alvo perto da temperatura da sala, o ar modula fraco e ela fica parada no calor.</summary>
    public const int ArranqueC = 2;
    /// <summary>O alvo só acompanha a umidade quando a diferença passa disto: cada troca apita no aparelho.</summary>
    public const double AlvoHisterese = 0.75;
    public const int AlvoMinC = 17;
    public static readonly TimeSpan UmidadeMedia = TimeSpan.FromMinutes(10);
    public const double UmidoPct = 70;
    /// <summary>Abaixo disto o ar deixa de contar como úmido.</summary>
    public const double UmidoFimPct = 65;
    public static readonly TimeSpan UmidoEspera = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan UmidoCarencia = TimeSpan.FromHours(3);
    public const double SecarAtePct = 55;
    public static readonly TimeSpan SecarMax = TimeSpan.FromMinutes(45);
    /// <summary>Graus abaixo da mínima em que a secagem para, para não gelar a sala.</summary>
    public const int SecarFolgaC = 2;
    public const int LeiturasContra = 2;
    public const int SaltoC = 3;
    /// <summary>Ar de fora mais úmido que isto não refresca, mesmo mais frio.</summary>
    public const double OrvalhoMaxC = 18;

    public override string Name => "Conforto";
    public override int Priority => RulePriority.Conforto;

    public override void OnManualChange(string deviceId)
    {
        if (deviceId != Cfg.DeviceId) return;
        Reiniciar();
        State.SecandoDesde = null;
    }

    /// <summary>Você aceitou secar: frio com ventilação baixa até <see cref="SecarAtePct"/> ou <see cref="SecarMax"/>.</summary>
    public void Secar(DateTimeOffset now) => (State.SecandoDesde, State.SecarInicioPct, State.AlertaUmido) = (now, null, false);

    /// <summary>"Agora não" ou "Parar": volta à regra normal e não oferece de novo durante a carência.</summary>
    public void NaoSecar(DateTimeOffset now)
    {
        EncerrarSecagem(now);
        (State.AlertaUmido, State.UmidoSilencioAte) = (false, now + UmidoCarencia);
    }

    /// <summary>A regra passou a cuidar de outro aparelho: nada do que se via vale para ele.</summary>
    public void Zerar() => State = new();

    private void EncerrarSecagem(DateTimeOffset now)
    {
        if (State.SecandoDesde is not null) (State.UltimoAvisoUmido, State.UmidoDesde) = (now, null);
        (State.SecandoDesde, State.SecarInicioPct) = (null, null);
        if (State.Fase == ConfortoFase.Secar) State.Fase = ConfortoFase.Parado;
    }

    private void Reiniciar() => State = Recomeco(State);

    /// <summary>Recomeça as fases, mas guarda o que vale por dia e as travas do turbo, que só somem com o tempo ou
    /// quando dentro baixa: pausa, ausência ou outra regra no comando não podem liberar outro turbo.</summary>
    private static ConfortoState Recomeco(ConfortoState s) => new()
    {
        UltimoAvisoFora = s.UltimoAvisoFora,
        TurboEsgotado = s.TurboEsgotado,
        SensorParadoEm = s.SensorParadoEm,
        TurboSerieC = s.TurboSerieC,
        Turbos = [.. s.Turbos],
        TurboNoAr = s.TurboNoAr,
        DaMesa = s.DaMesa,
        Umidade = s.Umidade,
        UmidadeEm = s.UmidadeEm,
        UmidoDesde = s.UmidoDesde,
        UltimoAvisoUmido = s.UltimoAvisoUmido,
        UmidoSilencioAte = s.UmidoSilencioAte,
        SecandoDesde = s.SecandoDesde,
        SecarInicioPct = s.SecarInicioPct,
        DevolveTudo = s.DevolveTudo,
        AlvoBase = s.AlvoBase,
        AlvoFaixa = s.AlvoFaixa,
        Reforco = s.Reforco,
        ReforcoEm = s.ReforcoEm,
        ReforcoC = s.ReforcoC,
    };

    public override RuleOutput Evaluate(RuleContext ctx)
    {
        var o = new RuleOutput();
        State.AlertaUmido = false;
        // Noutra regra ou em pausa o Secando não roda, e o prazo venceria sem ninguém ver.
        if (State.SecandoDesde is { } s && ctx.Now - s >= SecarMax + Lacuna) EncerrarSecagem(ctx.Now);
        if (!ctx.Devices.TryGetValue(Cfg.DeviceId, out var dev)) return o;
        AcompanharTurboNoAr(dev);
        // Aquecimento ligado por você, com "Aquecer" desligado na regra, não é trocado por frio ou ventilar.
        if (dev.On && dev.Mode == AcMode.Heat && !Cfg.AllowHeat)
        {
            Reiniciar();
            return o.Observe(Cfg.DeviceId, new RuleStatus($"{Name} em espera", "Você ligou em Quente. O Conforto não mexe no aquecimento.", null), waiting: true);
        }
        if (ctx.IsBlocked(Cfg.DeviceId))
        {
            // Bloqueado, a fase avançaria sem comando (aviso falso, turbo gasto à toa).
            // Avalia do zero só para mostrar o que faria, e descarta o estado, os avisos e o rastro
            // (a prévia sempre parte de Parado e logaria a mesma troca de fase a cada ciclo).
            // Na saída curta do PC, guarda tudo: um ciclo de leitura velha não pode fazer a volta reenviar comandos.
            var saidaCurta = Cfg.RequirePresence && ctx.Presence.Away && ctx.Presence.AwayFor <= SaidaCurta;
            var inteiro = saidaCurta ? SaveState() : null;
            var guardado = Recomeco(State);
            Reiniciar();
            var previa = Avaliar(o, ctx, dev);
            previa.Notifications.Clear();
            previa.Observed.Clear();
            previa.Traces.Clear();
            if (inteiro is null) State = guardado;
            else
            {
                LoadState(inteiro);
                AcompanharLonge(ctx, dev);
            }
            return previa;
        }
        return Avaliar(o, ctx, dev);
    }

    private RuleOutput Avaliar(RuleOutput o, RuleContext ctx, DeviceSnapshot dev)
    {
        var naAgenda = (Cfg.Schedule ?? Schedule.Always).Contains(ctx.LocalNow);
        if (!naAgenda || (SemNinguem(ctx) && !SegueSemUso(o, ctx, dev)))
            return Sair(o, ctx, dev, naAgenda ? "ninguém no PC" : "fora da agenda");
        State.DevolveTudo = false;
        // O termômetro costuma reaparecer em segundos: decidir pelo sensor do ar nesse meio-tempo só trocaria de fase à toa.
        if (dev.Room is null && dev.RoomFalta == RoomFalta.Procurando)
        {
            if (TurboVencido(ctx, dev)) return TirarDoTurbo(o, ctx);
            return o.Observe(Cfg.DeviceId, new RuleStatus($"{Name} de olho",
                "Procurando o termômetro da mesa. Se ele não aparecer em 10 min, o ar se regula sozinho.", null));
        }
        SuavizarUmidade(dev);
        if (Dentro(dev) is not { } amb)
        {
            if (State.Fase == ConfortoFase.Turbo)
            {
                ContarTurbo(ctx.Now, State.UltimaAmb ?? Cfg.TurboFromC, segue: State.ProtegeAte is null);
                if (TurboRestante(ctx.Now) <= TimeSpan.Zero) EsgotarTurbo(ctx.Now);
            }
            else if (State.Fase == ConfortoFase.Parado && TurboVencido(ctx, dev)) return TirarDoTurbo(o, ctx);
            return Reivindicar(o, ctx, dev, null);
        }

        var lacuna = Lacuna > ctx.MaxReadingAge * 2 ? Lacuna : ctx.MaxReadingAge * 2;
        if (State.UltimaLeitura is not { } ultima || dev.ReadAt - ultima > lacuna)
        {
            if (State.Fase != ConfortoFase.Parado || State.Acima.Desde is not null || State.NoPiso.Desde is not null)
                o.Trace(Cfg.DeviceId, State.UltimaLeitura is { } u
                    ? $"recomeça: {(dev.ReadAt - u).TotalMinutes:0} min sem leitura (fase {State.Fase})"
                    : $"recomeça: estado sem hora da última leitura (fase {State.Fase})");
            Reiniciar();
            State.UmidoDesde = null;
            // Sala já fresca na volta: retomar o reforço baixaria o alvo de novo só para devolvê-lo depois.
            if (State.ReforcoEm is not { } r || dev.ReadAt - r > ReforcoEspera + Lacuna || amb <= Cfg.MaxC - ReforcoFolgaC)
                (State.Reforco, State.ReforcoEm, State.ReforcoC) = (0, null, null);
        }
        var daMesa = dev.Room is not null;
        if (State.DaMesa is { } antesDaMesa && antesDaMesa != daMesa)
        {
            // São dois lugares do cômodo e duas escalas: nada do que se via vale, e o pulo pede a confirmação
            // normal, não a curta de quem está longe do alvo.
            o.Trace(Cfg.DeviceId, $"recomeça: dentro passou a vir {(daMesa ? "do termômetro da mesa" : "do sensor do aparelho")}");
            Reiniciar();
            (State.SensorParadoEm, State.TurboSerieC, State.SaltoEm) = (null, null, dev.ReadAt);
            (State.AlvoBase, State.Reforco, State.ReforcoEm, State.ReforcoC) = (null, 0, null, null);
        }
        State.DaMesa = daMesa;
        State.Termostato = !daMesa && dev.RoomFalta == RoomFalta.SemSinal;
        // O ciclo roda a cada poucos segundos com a mesma leitura: só leitura nova conta como "do outro lado".
        var recomecou = State.UltimaAmb is null;
        if (State.UltimaLeitura != dev.ReadAt) Acompanhar(dev.ReadAt, amb);
        State.UltimaLeitura = dev.ReadAt;
        // Estado recomeçado no meio da descida: o aparelho já sem o econômico diz de onde vinha, e religá-lo apitaria à toa.
        if (recomecou && amb > Cfg.MaxC && dev.On && dev.Mode == AcMode.Cool && dev.EnergySaving == false)
            (State.LongeDoAlvo, State.Arranque) = (true, Math.Max(State.Arranque, 1));

        var antes = State.Fase;
        State.Fase = Secando(o, ctx, dev) ? ConfortoFase.Secar
            : State.Termostato ? ProximaTermostato(ctx, dev)
            : Proxima(ctx, dev, amb);
        if (State.Fase != antes) o.Trace(Cfg.DeviceId, $"fase {antes} → {State.Fase}: {Leitura(dev, amb)}, {(dev.On ? "ligado" : "desligado")} em {dev.Mode}");
        Proteger(o, ctx, dev, amb);
        Reforcar(o, ctx, dev, amb);
        VigiarUmidade(o, ctx, dev, comecouAEsfriar: State.Fase != antes && State.Fase is ConfortoFase.Manter or ConfortoFase.Turbo);

        ContarTurbo(ctx.Now, amb, State.Fase == ConfortoFase.Turbo && State.ProtegeAte is null);
        if (State.Fase != ConfortoFase.Turbo) State.AvisouTurbo = false;
        if (State.Fase is ConfortoFase.Parado or ConfortoFase.Ventilar) State.AvisouLigar = false;

        if (State.ProtegeAte is null)
        {
            var onde = daMesa ? $"com sensação de {C(amb)} °C" : $"em {C(amb)} °C";
            if (State.Fase == ConfortoFase.Turbo && !State.AvisouTurbo)
            {
                State.AvisouTurbo = true;
                o.Notify("Conforto: turbo", $"{dev.Name} {onde}. Turbo até {Cfg.MaxC} °C, por no máximo {TurboRestante(ctx.Now).TotalMinutes:0} min.", Cfg.DeviceId);
            }
            else if (State.Fase == ConfortoFase.Manter && !dev.On && !State.AvisouLigar)
            {
                State.AvisouLigar = true;
                // O aviso só sai quando a nuvem aceita, e até lá o alvo e o econômico podem mudar.
                o.Notify("Conforto ligou o ar", $"{dev.Name} {onde}, acima de {Cfg.MaxC} °C.", Cfg.DeviceId);
            }
        }
        AvisarForaMaisFresco(o, ctx, dev);
        return Reivindicar(o, ctx, dev, amb);
    }

    /// <summary>Lendo na tela sem tocar no mouse: a secagem ou o turbo em andamento segue; com a tela bloqueada, não.</summary>
    /// <remarks>
    /// Vale o turbo que está no ar, não a fase: a saída curta guarda a fase depois de devolver a ventilação.
    /// Secagem que acabou aqui sai pela devolução; seguir adiante começaria frio, turbo ou Quente sem ninguém.
    /// </remarks>
    private bool SegueSemUso(RuleOutput o, RuleContext ctx, DeviceSnapshot dev)
    {
        if (ctx.Presence.Locked || ctx.Presence.AwayFor > SaidaCurta) return false;
        if (State.SecandoDesde is not null)
            return (dev.Room is null && dev.RoomFalta == RoomFalta.Procurando) || Secando(o, ctx, dev);
        return State.Fase == ConfortoFase.Turbo && State.TurboNoAr && EmTurbo(dev) && dev.Mode == AcMode.Cool && !VoltouDeLacuna(dev);
    }

    private bool VoltouDeLacuna(DeviceSnapshot dev) => dev.ReadAt - State.UltimaLeitura > Lacuna;

    private bool SemNinguem(RuleContext ctx) => Cfg.RequirePresence && ctx.Presence.Away;

    private void SuavizarUmidade(DeviceSnapshot dev)
    {
        if (dev.Room is not { } mesa)
        {
            (State.Umidade, State.UmidadeEm) = (null, null);
            return;
        }
        if (State.UmidadeEm == dev.ReadAt) return;
        var dt = dev.ReadAt - (State.UmidadeEm ?? DateTimeOffset.MinValue);
        State.Umidade = State.Umidade is { } u && dt > TimeSpan.Zero && dt <= Lacuna
            ? u + (mesa.HumidityPct - u) * Math.Min(1, dt / UmidadeMedia)
            : mesa.HumidityPct;
        State.UmidadeEm = dev.ReadAt;
    }

    /// <summary>O que a faixa controla: a sensação na mesa, ou a leitura do aparelho quando não há termômetro.</summary>
    private double? Dentro(DeviceSnapshot dev) =>
        dev is { Room: not null, AmbientC: { } t } && State.Umidade is { } u ? Sensacao.Calcular(t, u) : dev.AmbientC;

    private string Leitura(DeviceSnapshot dev, double? amb) =>
        amb is not { } a ? "Sem leitura de dentro"
        : dev.Room is { } mesa ? $"Sensação de {C(a)} °C ({C(dev.AmbientC)} °C com {mesa.HumidityPct:0}%)"
        : State.Termostato ? $"Sem o termômetro da mesa; o ar marca {C(a)} °C"
        : $"Dentro está {C(a)} °C";

    /// <summary>Marca desde quando cada condição vale, pelo horário da leitura que a mostrou.</summary>
    private void Acompanhar(DateTimeOffset leitura, double amb)
    {
        State.Acima.Ler(amb > Cfg.MaxC, leitura);
        State.Quente.Ler(amb >= Cfg.TurboFromC, leitura);
        State.NoPiso.Ler(amb <= Cfg.MinC, leitura);
        State.Abaixo.Ler(amb < Cfg.MinC, leitura);
        State.Morno.Ler(amb > Cfg.MinC, leitura);
        State.Folga.Ler(amb <= Cfg.MaxC - ReforcoFolgaC, leitura);
        if (State.DaMesa != true && State.UltimaAmb is { } u && amb - u >= SaltoC && State.UltimaLeitura is { } t && leitura - t <= TimeSpan.FromMinutes(2))
            State.SaltoEm = leitura;
        State.UltimaAmb = amb;
        // Histerese: entra a 2 °C acima e só sai na máxima, para o econômico não alternar a cada leitura.
        if (amb >= Cfg.MaxC + 2) (State.LongeDoAlvo, State.Arranque) = (true, ArranqueC);
        else if (amb <= Cfg.MaxC) (State.LongeDoAlvo, State.Arranque) = (false, 0);
        else if (amb <= Cfg.MaxC + 1) State.Arranque = Math.Min(State.Arranque, 1);
        if (State.Acima.Desde is null) State.SaltoEm = null;
        if (amb <= Cfg.MaxC) (State.TurboEsgotado, State.TurboSerieC) = (false, null);
        if (State.SensorParadoEm is { } p && p != amb) State.SensorParadoEm = null;
    }

    /// <summary>Ausência ou fim da agenda: solta o aparelho, mas não o deixa em turbo sem prazo.</summary>
    /// <remarks>
    /// Saída curta guarda a fase e segue acompanhando as leituras: quem volta continua de onde parou, sem refazer
    /// os comandos (cada um apita no aparelho). Ausência mais longa recomeça a cada ciclo.
    /// </remarks>
    private RuleOutput Sair(RuleOutput o, RuleContext ctx, DeviceSnapshot dev, string motivo)
    {
        EncerrarSecagem(ctx.Now);
        var curta = motivo == "ninguém no PC" && ctx.Presence.AwayFor <= SaidaCurta && !VoltouDeLacuna(dev);
        if (curta) AcompanharLonge(ctx, dev);
        else Reiniciar();
        var devolver = ctx.Devolucao(dev);
        // Só a secagem usa ventilação baixa no frio.
        State.DevolveTudo |= dev.Fan == FanSpeed.Low && devolver.OfType<SetFan>().Any();
        var (secava, turbo) = (State.DevolveTudo, dev.Fan == FanSpeed.Turbo);
        if (curta && !secava) devolver = [.. devolver.OfType<SetFan>()];
        var saida = motivo == "ninguém no PC" ? "Você saiu do PC" : "Fim do horário da regra";
        if (devolver.Count > 0)
        {
            o.Claim(Cfg.DeviceId, [.. devolver]);
            o.Status = new RuleStatus(Name, $"{saida}: {(secava ? "parando de secar" : turbo ? "tirando a ventilação do turbo" : $"deixando o ar em {Cfg.MaxC} °C, no modo econômico")}.", null);
        }
        else
            o.Observe(Cfg.DeviceId, new RuleStatus($"{Name} em espera",
                motivo == "ninguém no PC" ? "Você está longe do PC. Volta a agir quando você voltar." : "Fora do horário definido na regra.", null),
                waiting: true);
        return o;
    }

    /// <summary>Saída curta: fecha o turbo e segue marcando as leituras, sem trocar de fase.</summary>
    private void AcompanharLonge(RuleContext ctx, DeviceSnapshot dev)
    {
        ContarTurbo(ctx.Now, 0, segue: false);
        // Procurando o termômetro, ou já em outra fonte: a leitura é de outra escala e quem recomeça é o Avaliar.
        if (dev.Room is null && (State.DaMesa == true || dev.RoomFalta == RoomFalta.Procurando)) return;
        SuavizarUmidade(dev);
        if (Dentro(dev) is { } amb && State.UltimaLeitura != dev.ReadAt) Acompanhar(dev.ReadAt, amb);
        State.UltimaLeitura = dev.ReadAt;
    }

    /// <summary>Exige uma leitura posterior à que começou a contar e a leitura atual do mesmo lado.</summary>
    private static bool Por(RuleContext ctx, DeviceSnapshot dev, Marca m, TimeSpan t) =>
        m.Desde is { } d && m.Contra == 0 && ctx.Now - d >= t && dev.ReadAt > d;

    /// <summary>Termômetro sem sinal: ligado, o próprio ar cuida; desligado, só liga com o sensor dele acima da máxima.</summary>
    private ConfortoFase ProximaTermostato(RuleContext ctx, DeviceSnapshot dev) =>
        dev.On ? dev.Mode == AcMode.Heat ? ConfortoFase.Aquecer : ConfortoFase.Manter
        : Por(ctx, dev, State.Acima, Confirmacao) ? ConfortoFase.Manter : ConfortoFase.Parado;

    /// <summary>Secagem aceita e ainda em andamento; encerra na umidade alvo, no prazo ou com a sala fria.</summary>
    private bool Secando(RuleOutput o, RuleContext ctx, DeviceSnapshot dev)
    {
        if (State.SecandoDesde is not { } desde) return false;
        var fim = dev.Room is not { } mesa ? "sem o termômetro"
            : mesa.HumidityPct <= SecarAtePct ? $"umidade em {mesa.HumidityPct:0}%"
            : ctx.Now - desde >= SecarMax ? $"{SecarMax.TotalMinutes:0} min"
            : dev.AmbientC <= Cfg.MinC - SecarFolgaC ? $"sala em {C(dev.AmbientC)} °C"
            : null;
        if (fim is null)
        {
            State.SecarInicioPct ??= dev.Room!.HumidityPct;
            return true;
        }
        o.Trace(Cfg.DeviceId, $"fim da secagem: {fim}");
        EncerrarSecagem(ctx.Now);
        return false;
    }

    /// <summary>Oferece secar quando o ar passa de <see cref="UmidoPct"/> e o Conforto não está dando conta sozinho.</summary>
    private void VigiarUmidade(RuleOutput o, RuleContext ctx, DeviceSnapshot dev, bool comecouAEsfriar)
    {
        if (dev.Room is not { HumidityPct: var umidade })
        {
            State.UmidoDesde = null;
            return;
        }
        // Esfriar já seca: o prazo recomeça para o frio ter a chance dele antes do alerta.
        if (umidade < UmidoFimPct || comecouAEsfriar) State.UmidoDesde = null;
        if (umidade >= UmidoPct) State.UmidoDesde ??= dev.ReadAt;
        State.AlertaUmido = State.UmidoDesde is { } desde && ctx.Now - desde >= UmidoEspera
            && State.Fase is ConfortoFase.Parado or ConfortoFase.Ventilar or ConfortoFase.Manter
            && dev.AmbientC <= Cfg.MaxC + 1 && dev.AmbientC >= Cfg.MinC - SecarFolgaC + 1
            && !(State.UmidoSilencioAte > ctx.Now);
        if (!State.AlertaUmido || ctx.Now - State.UltimoAvisoUmido < UmidoCarencia) return;
        State.UltimoAvisoUmido = ctx.Now;
        o.Notify($"Ar úmido: {dev.Name}", $"Umidade em {umidade:0}%. Clique para decidir se quer secar o ar.");
    }

    /// <summary>O ar mede perto do teto e para antes de a mesa chegar à máxima: baixa o alvo 1 °C por vez, e devolve
    /// 1 °C por vez quando a mesa passa <see cref="ReforcoEspera"/> com folga.</summary>
    private void Reforcar(RuleOutput o, RuleContext ctx, DeviceSnapshot dev, double amb)
    {
        if (State.Fase != ConfortoFase.Manter || dev.Room is null || !dev.On || State.ProtegeAte is not null)
        {
            (State.Reforco, State.ReforcoEm, State.ReforcoC) = (0, null, null);
            return;
        }
        if (State.Reforco > 0 && Por(ctx, dev, State.Folga, ReforcoEspera))
        {
            State.Reforco--;
            State.Folga.Desde = dev.ReadAt;
            o.Trace(Cfg.DeviceId, $"alvo volta 1 °C: {ReforcoEspera.TotalMinutes:0} min com folga abaixo de {Cfg.MaxC} °C, em {C(amb)} °C");
        }
        if (amb <= Cfg.MaxC || State.ReforcoEm is not { } em || State.ReforcoC is not { } de || de - amb >= ReforcoQuedaC)
        {
            (State.ReforcoEm, State.ReforcoC) = (dev.ReadAt, amb);
            return;
        }
        if (State.Reforco >= ReforcoMaxC)
        {
            // Hora em dia: parada, uma leitura perdida pareceria lacuna longa e zeraria o reforço.
            State.ReforcoEm = dev.ReadAt;
            return;
        }
        if (dev.ReadAt - em < ReforcoEspera) return;
        State.Reforco++;
        (State.ReforcoEm, State.ReforcoC) = (dev.ReadAt, amb);
        o.Trace(Cfg.DeviceId, $"alvo {State.Reforco} °C abaixo: {ReforcoEspera.TotalMinutes:0} min em {C(amb)} °C sem baixar");
    }

    /// <summary>Alvo do ar, que regula por temperatura, para a sensação na mesa chegar a <paramref name="faixa"/>.</summary>
    private int Alvo(DeviceSnapshot dev, int faixa, int reforco = 0)
    {
        if (dev is not { Room: not null, AmbientC: not null } || State.Umidade is not { } u) return faixa;
        var ideal = faixa - Sensacao.Ajuste(u);
        if (State.AlvoFaixa != faixa || State.AlvoBase is not { } atual || Math.Abs(ideal - atual) >= AlvoHisterese)
            (State.AlvoFaixa, State.AlvoBase) = (faixa, (int)Math.Round(ideal, MidpointRounding.AwayFromZero));
        return Math.Max(AlvoMinC, State.AlvoBase!.Value - reforco);
    }

    private ConfortoFase Proxima(RuleContext ctx, DeviceSnapshot dev, double amb)
    {
        var now = ctx.Now;
        bool Por(Marca m, TimeSpan t) => ConfortoRule.Por(ctx, dev, m, t);
        // Ligar só pela passagem a partir de Parado: fase de ar ligado com o ar desligado não religa sozinha.
        var fase = dev.On ? State.Fase : ConfortoFase.Parado;

        if (fase == ConfortoFase.Turbo)
        {
            var noTeto = TurboRestante(now) <= TimeSpan.Zero;
            if (amb > Cfg.MaxC && !noTeto) return ConfortoFase.Turbo;
            State.TurboEsgotado = amb > Cfg.MaxC;
            if (noTeto && State.DaMesa != true && State.TurboSerieC is { } inicio && amb >= inicio) State.SensorParadoEm = amb;
            return amb <= Cfg.MinC && !SemNinguem(ctx) ? Piso(amb) : ConfortoFase.Manter;
        }
        // Aquecendo (só com "Aquecer" ligado): sai para ventilar ou desligar, nunca direto para o frio.
        if (dev.On && dev.Mode == AcMode.Heat)
        {
            if (fase != ConfortoFase.Aquecer) return amb <= Cfg.MinC ? ConfortoFase.Aquecer : SemAquecer();
            return Por(State.Morno, Confirmacao) ? SemAquecer() : ConfortoFase.Aquecer;
        }
        if (!State.TurboEsgotado && TurboRestante(now) >= SaldoParaComecar && Por(State.Quente, EsperaAcima(amb)))
            return ConfortoFase.Turbo;
        if (Por(State.Acima, EsperaAcima(amb))) return ConfortoFase.Manter;
        // Aparelho já ligado (por você ou antes do app abrir): assume sem esperar a confirmação.
        // Já ventilando dentro da faixa, segue ventilando: não liga o compressor sem estar acima da máxima.
        if (fase == ConfortoFase.Parado && dev.On)
            return amb <= Cfg.MinC || (amb <= Cfg.MaxC && dev.Mode == AcMode.FanOnly && Cfg.FanAtMin) ? Piso(amb) : ConfortoFase.Manter;
        if (fase == ConfortoFase.Manter && Por(State.NoPiso, ConfirmacaoPiso)) return Piso(amb);
        if (fase is ConfortoFase.Ventilar or ConfortoFase.Parado && Cfg.AllowHeat && Por(State.Abaixo, Confirmacao))
            return ConfortoFase.Aquecer;
        return fase;
    }

    /// <summary>Longe da máxima, sem o econômico; com o sensor travado a leitura não chega à máxima, então mantém.</summary>
    private bool SemEconomico => State.LongeDoAlvo && State.SensorParadoEm is null && !State.Termostato;

    /// <summary>Esfriando com o alvo mais baixo porque a sala ainda está longe da máxima.</summary>
    public bool Arrancando => State.Fase == ConfortoFase.Manter && State.DaMesa == true && SemEconomico && State.Arranque > 0;

    private TimeSpan EsperaAcima(double amb) =>
        amb < Cfg.MaxC + 2 || (State.SaltoEm is { } s && State.Acima.Desde is { } d && s >= d) ? Confirmacao
        // O termômetro já descarta leitura isolada: a segunda leitura basta para quem chega numa sala quente.
        : State.DaMesa == true ? TimeSpan.Zero : ConfirmacaoForte;

    /// <summary>"acima de 24 °C desde 15:59. Se continuar até 16:01," enquanto a subida não confirmou.</summary>
    private string? AcimaAte(RuleContext ctx, double? amb) =>
        amb is { } a && a > Cfg.MaxC && State.Acima.Desde is { } d
            ? $"acima de {Cfg.MaxC} °C desde {Hm(ctx, d)}. Se continuar até {Hm(ctx, d + EsperaAcima(a))},"
            : null;

    private ConfortoFase Piso(double amb) =>
        Cfg.AllowHeat && amb < Cfg.MinC ? ConfortoFase.Aquecer : SemAquecer();

    private ConfortoFase SemAquecer() => Cfg.FanAtMin ? ConfortoFase.Ventilar : ConfortoFase.Parado;

    /// <summary>Parado com o ar ligado na mínima, ou aquecendo acima dela: desliga.</summary>
    private bool DesligaParado(DeviceSnapshot dev, double? amb) =>
        dev.On && amb is { } a && (a <= Cfg.MinC || dev.Mode == AcMode.Heat);

    public TimeSpan TurboUsado(DateTimeOffset now)
    {
        var soma = TimeSpan.Zero;
        foreach (var u in State.Turbos)
        {
            var ini = u.Inicio > now - JanelaTurbo ? u.Inicio : now - JanelaTurbo;
            // O trecho em andamento vai até agora, não até a última avaliação.
            var fim = u.Inicio == State.TurboDesde || u.Fim > now ? now : u.Fim;
            if (fim > ini) soma += fim - ini;
        }
        return soma;
    }

    private TimeSpan TurboRestante(DateTimeOffset now) => TimeSpan.FromMinutes(Cfg.MaxTurboMin) - TurboUsado(now);

    /// <summary>Limite escolhido menor que <see cref="TurboMinimo"/>: basta o saldo inteiro.</summary>
    private TimeSpan SaldoParaComecar => TimeSpan.FromMinutes(Math.Min(Cfg.MaxTurboMin, TurboMinimo.TotalMinutes));

    private static bool EmTurbo(DeviceSnapshot dev) => dev.On && dev.Fan == FanSpeed.Turbo;

    /// <summary>Conta o turbo pelo que o aparelho mostra, para valer também o tempo em que o app ficou fechado.</summary>
    private void AcompanharTurboNoAr(DeviceSnapshot dev)
    {
        if (State.Turbos.Count == 0 || !dev.Connected) return;
        var ultimo = State.Turbos[^1];
        if (State.TurboNoAr && EmTurbo(dev))
        {
            if (dev.ReadAt > ultimo.Fim) State.Turbos[^1] = ultimo with { Fim = dev.ReadAt };
            return;
        }
        // Recém-pedido, o turbo demora a aparecer na leitura; parado há mais que a lacuna, o app esteve fechado.
        if (dev.ReadAt - ultimo.Fim > Lacuna) (State.TurboDesde, State.TurboInicioC) = (null, null);
        if (State.TurboDesde is null && dev.ReadAt > ultimo.Fim) State.TurboNoAr = false;
    }

    /// <summary>A nuvem aceitou tirar o ar do turbo: o que aparecer em Turbo depois disso é escolha sua.</summary>
    public void TurboDevolvido(DateTimeOffset now)
    {
        if (!State.TurboNoAr) return;
        ContarTurbo(now, 0, segue: false);
        State.TurboNoAr = false;
    }

    private bool TurboVencido(RuleContext ctx, DeviceSnapshot dev) =>
        State.TurboNoAr && EmTurbo(dev) && TurboRestante(ctx.Now) <= TimeSpan.Zero;

    private RuleOutput TirarDoTurbo(RuleOutput o, RuleContext ctx)
    {
        EsgotarTurbo(ctx.Now);
        o.Claim(Cfg.DeviceId, new SetFan(FanSpeed.Auto));
        o.Status = new RuleStatus(Name, "Fim do tempo de turbo: voltando a ventilação para Auto.", null);
        return o;
    }

    private void EsgotarTurbo(DateTimeOffset now)
    {
        if (State.Fase == ConfortoFase.Turbo) State.Fase = ConfortoFase.Manter;
        ContarTurbo(now, 0, segue: false);
        State.TurboEsgotado = true;
    }

    /// <summary>Estende o trecho de turbo aberto até agora; fecha ao sair, abre ao entrar.</summary>
    private void ContarTurbo(DateTimeOffset now, double amb, bool segue)
    {
        if (State.TurboDesde is { } aberto && State.Turbos.Count > 0 && State.Turbos[^1].Inicio == aberto)
            State.Turbos[^1] = State.Turbos[^1] with { Fim = now };
        State.Turbos.RemoveAll(u => u.Fim < now - JanelaTurbo);
        if (State.Turbos.Count == 0)
        {
            State.TurboSerieC = null;
            // Sensor travado não mostra se o turbo adiantou: continua sem repetir até a leitura mudar.
            if (State.SensorParadoEm is null) State.TurboEsgotado = false;
        }
        if (!segue)
        {
            (State.TurboDesde, State.TurboInicioC) = (null, null);
            return;
        }
        if (State.TurboDesde is not null) return;
        (State.TurboDesde, State.TurboInicioC) = (now, amb);
        State.TurboSerieC ??= amb;
        State.Turbos.Add(new TurboUso(now, now));
        State.TurboNoAr = true;
    }

    private static bool CompressorLigado(bool on, AcMode mode) => on && mode is AcMode.Cool or AcMode.Heat or AcMode.Auto or AcMode.Dry;

    /// <summary>Fim do <see cref="CicloMinimo"/> desde a última troca do compressor; null se já passou.</summary>
    internal static DateTimeOffset? DescansoAte(RuleContext ctx, DeviceSnapshot dev, bool agora)
    {
        // Atrás até a lacuna: com o aparelho sem conexão, a troca conta a partir da primeira leitura que a mostrou.
        var amostras = ctx.History.Samples(dev.Id, ctx.Now - CicloMinimo - Lacuna).Where(s => s.Connected).ToList();
        if (amostras.LastOrDefault(s => CompressorLigado(s.On, s.Mode) != agora) is not { } oposta) return null;
        var mudou = amostras.FirstOrDefault(s => s.Time > oposta.Time)?.Time ?? dev.ReadAt;
        return ctx.Now < mudou + CicloMinimo ? mudou + CicloMinimo : null;
    }

    /// <summary>Segura a troca do compressor (ligar ou desligar) até <see cref="CicloMinimo"/> depois da última.</summary>
    private void Proteger(RuleOutput o, RuleContext ctx, DeviceSnapshot dev, double amb)
    {
        bool? pedido = State.Fase switch
        {
            ConfortoFase.Turbo or ConfortoFase.Manter or ConfortoFase.Aquecer or ConfortoFase.Secar => true,
            ConfortoFase.Ventilar => false,
            _ => DesligaParado(dev, amb) ? false : null,
        };
        var agora = CompressorLigado(dev.On, dev.Mode);
        var ate = pedido is { } p && p != agora ? DescansoAte(ctx, dev, agora) : null;
        if (ate is { } a && State.ProtegeAte is null)
            o.Trace(Cfg.DeviceId, $"compressor {(agora ? "ligado" : "desligado")} há pouco: {(agora ? "desligar" : "ligar")} espera até {Hm(ctx, a)}");
        State.ProtegeAte = ate;
    }

    /// <summary>Ar de fora mais frio pela diferença configurada e seco o bastante para refrescar; das 7h às 22h.</summary>
    private bool ForaMaisFresco(RuleContext ctx, double temp, out WeatherSnapshot clima)
    {
        clima = ctx.Weather!;
        if (ctx.Weather is not { } w) return false;
        var hora = ctx.LocalNow.Hour;
        return hora is >= 7 and < 22 && w.TempC <= temp - Cfg.CoolerOutsideC && (w.DewPointC is not { } orvalho || orvalho <= OrvalhoMaxC);
    }

    /// <summary>Só avisa: quem decide abrir a janela é você, e o ar segue pela mesa.</summary>
    private void AvisarForaMaisFresco(RuleOutput o, RuleContext ctx, DeviceSnapshot dev)
    {
        if (State.Fase is not (ConfortoFase.Manter or ConfortoFase.Turbo) || dev.AmbientC is not { } temp || !ForaMaisFresco(ctx, temp, out var w)) return;
        if (State.UltimoAvisoFora is { } u && ctx.Now - u < AvisoForaCarencia) return;
        State.UltimoAvisoFora = ctx.Now;
        o.Notify("Lá fora está mais fresco",
            $"Lá fora {C(w.TempC)} °C, {dev.Name} em {C(temp)} °C. Abrir a janela e desligar o ar resfria sem gastar energia.");
    }

    private RuleOutput Reivindicar(RuleOutput o, RuleContext ctx, DeviceSnapshot dev, double? amb)
    {
        var dentro = Leitura(dev, amb);
        if (State.ProtegeAte is { } protege)
        {
            var acao = CompressorLigado(dev.On, dev.Mode) ? "desliga o compressor" : "liga o compressor";
            return o.Observe(Cfg.DeviceId, new RuleStatus($"{Name} de olho",
                $"{dentro}. O compressor mudou há pouco: {acao} às {Hm(ctx, protege)}, para poupar o aparelho.", null));
        }
        switch (State.Fase)
        {
            case ConfortoFase.Turbo:
                var alvoTurbo = Alvo(dev, Cfg.MinC);
                o.Claim(Cfg.DeviceId, new Power(true), new SetMode(AcMode.Cool), new SetFan(FanSpeed.Turbo), new SetTarget(alvoTurbo));
                o.Status = new RuleStatus($"{Name} · turbo",
                    $"{dentro}, calor forte. Turbo até chegar a {Cfg.MaxC} °C, no máximo até {Hm(ctx, ctx.Now + TurboRestante(ctx.Now))}.", null);
                break;
            case ConfortoFase.Secar when State.SecandoDesde is { } secando && dev.Room is { } mesa:
                var alvoSecar = Math.Max(AlvoMinC, Cfg.MinC - SecarFolgaC);
                o.Claim(Cfg.DeviceId, new Power(true), new SetMode(AcMode.Cool), new SetFan(FanSpeed.Low),
                    new SetEnergySaving(false), new SetTarget(alvoSecar));
                var inicio = Math.Max(State.SecarInicioPct ?? mesa.HumidityPct, SecarAtePct + 1);
                o.Status = new RuleStatus("Secando o ar",
                    $"Umidade em {mesa.HumidityPct:0}%, indo até {SecarAtePct:0}%. No máximo até {Hm(ctx, secando + SecarMax)}; depois o Conforto volta.",
                    Math.Clamp((inicio - mesa.HumidityPct) / (inicio - SecarAtePct), 0, 1));
                break;
            case ConfortoFase.Manter when State.Termostato:
                o.Claim(Cfg.DeviceId, new Power(true), new SetMode(AcMode.Cool), new SetFan(FanSpeed.Auto),
                    new SetEnergySaving(true), new SetTarget(Cfg.MaxC));
                o.Status = new RuleStatus(Name, $"Sem o termômetro da mesa: o ar se regula sozinho em {Cfg.MaxC} °C, no modo econômico.", null);
                break;
            case ConfortoFase.Manter:
                var arranque = Arrancando ? State.Arranque : 0;
                var alvo = Alvo(dev, Cfg.MaxC, State.Reforco + arranque);
                // Bloqueada, isto é só a prévia: o aparelho está com o alvo de quem o comanda.
                var porque = alvo == Cfg.MaxC || ctx.IsBlocked(Cfg.DeviceId) ? "" : $" O ar fica em {alvo} °C para {(arranque > 0 ? "esfriar mais rápido" : amb > Cfg.MaxC ? "a sensação chegar lá" : "manter essa sensação")}.";
                o.Claim(Cfg.DeviceId, new Power(true), new SetMode(AcMode.Cool), new SetFan(FanSpeed.Auto),
                    new SetEnergySaving(!SemEconomico), new SetTarget(alvo));
                var piso = Cfg.FanAtMin ? "só ventila" : "desliga";
                o.Status = new RuleStatus(Name, State.SensorParadoEm is { } travado
                    ? $"O sensor do aparelho marca {travado} °C mesmo após {Cfg.MaxTurboMin} min de turbo; pode estar medindo perto do teto. Mantendo o modo econômico em {Cfg.MaxC} °C, sem novo turbo."
                    : SemEconomico
                    ? $"{dentro}, longe de {Cfg.MaxC} °C. Esfriando sem o modo econômico; ele volta ao chegar a {Cfg.MaxC} °C.{porque}"
                    : amb > Cfg.MaxC
                    ? $"{dentro}, acima de {Cfg.MaxC} °C. Esfriando no modo econômico até {Cfg.MaxC} °C.{porque}"
                    : $"{dentro}. Mantendo {Cfg.MaxC} °C no modo econômico; ao chegar a {Cfg.MinC} °C, {piso}.{porque}", null);
                break;
            case ConfortoFase.Ventilar:
                o.Claim(Cfg.DeviceId, new Power(true), new SetMode(AcMode.FanOnly), new SetFan(FanSpeed.Low));
                o.Status = new RuleStatus(Name, AcimaAte(ctx, amb) is { } subiu
                    ? $"{dentro}, {subiu} volta a esfriar."
                    : $"{dentro}. Compressor desligado, só ventilando para economizar; volta a esfriar acima de {Cfg.MaxC} °C.", null);
                break;
            case ConfortoFase.Aquecer:
                o.Claim(Cfg.DeviceId, new Power(true), new SetMode(AcMode.Heat), new SetFan(FanSpeed.Auto), new SetTarget(Cfg.MinC));
                o.Status = new RuleStatus(Name, $"{dentro}, abaixo de {Cfg.MinC} °C. Aquecendo até {Cfg.MinC} °C.", null);
                break;
            case ConfortoFase.Parado when DesligaParado(dev, amb):
                o.Claim(Cfg.DeviceId, new Power(false));
                o.Status = new RuleStatus(Name, dev.Mode == AcMode.Heat && amb > Cfg.MinC
                    ? $"{dentro}, acima de {Cfg.MinC} °C. Desligando o aquecimento."
                    : $"{dentro}, na mínima. Desligando o ar para economizar.", null);
                break;
            case ConfortoFase.Parado when amb is { } a:
                var espera = $"{Confirmacao.TotalMinutes:0} min";
                var onde = a > Cfg.MaxC ? $"acima de {Cfg.MaxC} °C" : a >= Cfg.MinC ? "na faixa" : "abaixo da faixa";
                o.Observe(Cfg.DeviceId, new RuleStatus($"{Name} de olho", AcimaAte(ctx, a) is { } subiuAte
                    ? $"{dentro}, {subiuAte} liga no modo econômico."
                    : $"{dentro}, {onde}. Liga se passar de {Cfg.MaxC} °C por {espera}.", null));
                break;
        }
        return o;
    }
}

/// <remarks>Gravado como número no estado: valor novo só no fim.</remarks>
public enum SaidaEstagio { Presente, Economia, Desligado, Esfriando }

public sealed class SaiDoPcState
{
    public SaidaEstagio Estagio { get; set; }
    public bool? EstavaLigado { get; set; }
    public AcMode? Modo { get; set; }
    public FanSpeed? Ventilacao { get; set; }
    public int? Alvo { get; set; }
    public DateTimeOffset? VoltouEm { get; set; }
    public bool Ausente { get; set; }
    /// <summary>Você mexeu no ar durante a ausência: o Ausente não age até você voltar.</summary>
    public bool Liberado { get; set; }
    /// <summary>Desde quando dentro passa do teto na ausência.</summary>
    public Marca Quente { get; set; } = new();
    /// <summary>Desde quando dentro está no alvo do teto, ou abaixo dele.</summary>
    public Marca Fresco { get; set; } = new();
    /// <summary>Teto que ligou o ar; o atual pode ser outro se a GPU mudou no meio.</summary>
    public int? LigouAcimaDeC { get; set; }
    /// <summary>Esfriando pelo teto e já abaixo dele, sem chegar ao alvo.</summary>
    public DateTimeOffset? QuaseLaDesde { get; set; }
}

/// <summary>Longe do PC: tela bloqueada desliga (na hora ou após N min); sem uso, alivia e depois desliga.</summary>
/// <remarks>
/// Na volta, restaura o ajuste anterior só se configurado; senão as outras regras (Conforto) decidem.
/// Com o teto ativado, a sala que passa dele é esfriada até o alvo mesmo sem ninguém, e o ar desliga de novo.
/// </remarks>
public sealed class SaiDoPcRule(SaiDoPcConfig cfg) : Rule<SaiDoPcConfig, SaiDoPcState>(cfg)
{
    public static readonly TimeSpan RestoreTimeout = TimeSpan.FromMinutes(15);
    /// <summary>Tempo acima do teto antes de ligar: uma leitura isolada não liga o ar.</summary>
    public static readonly TimeSpan ConfirmacaoTeto = TimeSpan.FromMinutes(3);
    /// <summary>App recém-aberto ou PC acordando: a média da GPU leva uns 6 min, e antes dela o ar ligaria à toa.</summary>
    public static readonly TimeSpan EsperaGpu = TimeSpan.FromMinutes(8);
    /// <summary>O ar mede mais frio que a mesa: sem descontar, ele pararia antes de a mesa chegar ao alvo.</summary>
    private const int FolgaDaMesaC = 2;
    private static readonly TimeSpan ConfirmacaoFresco = TimeSpan.FromMinutes(2);
    /// <summary>Sala parada entre o alvo e o teto: baixa o alvo 1 °C a cada passo e desiste no prazo, para não ficar ligado sem fim.</summary>
    private static readonly TimeSpan PassoQuaseLa = TimeSpan.FromMinutes(30), PrazoQuaseLa = TimeSpan.FromHours(2);

    private (int LigaC, int AlvoC, string Gpu) _teto;
    private DateTimeOffset? _semGpuDesde;

    /// <summary>Com a GPU ociosa a sala pode esquentar mais; sem saber da GPU, vale o limite dela em carga.</summary>
    private (int, int, string) TetoDe(RuleContext ctx) => !Cfg.HotByGpu ? (Cfg.HotFromC, Cfg.HotTargetC, "") : ctx.GpuEmCarga switch
    {
        false => (Cfg.HotIdleFromC, Cfg.HotIdleTargetC, ", com a GPU ociosa"),
        true => (Cfg.HotFromC, Cfg.HotTargetC, ", com a GPU em carga"),
        null => (Cfg.HotFromC, Cfg.HotTargetC, ""),
    };

    public override string Name => "Ausente";
    public override int Priority => RulePriority.SaiDoPc;

    public override void OnManualChange(string deviceId)
    {
        if (deviceId == Cfg.DeviceId && (State.Ausente || State.Estagio != SaidaEstagio.Presente)) State.Liberado = true;
    }

    public override RuleOutput Evaluate(RuleContext ctx)
    {
        var o = new RuleOutput();
        if (!ctx.Devices.TryGetValue(Cfg.DeviceId, out var dev)) return o;
        var p = ctx.Presence;
        var ausente = p.Away ? p.AwayFor : TimeSpan.Zero;
        State.Ausente = p.Away;

        if (!p.Away)
        {
            (State.Quente, State.Fresco, State.QuaseLaDesde) = (new(), new(), null);
            _semGpuDesde = null;
            if (State.Estagio == SaidaEstagio.Presente && !State.Liberado) return o;
            if (State.EstavaLigado != true || !Cfg.RestoreOnReturn || State.Liberado) { State = new(); return o; }
            // Mantém o pedido até o aparelho bater com o ajuste salvo: um ciclo bloqueado não pode perder a restauração.
            State.VoltouEm ??= ctx.Now;
            var restaurar = Restaurar(State);
            if (restaurar.All(c => c.IsSatisfiedBy(dev)))
            {
                State = new();
                o.Notify("Bem-vindo de volta", $"{dev.Name} voltou ao ajuste anterior.");
                return o;
            }
            if (ctx.Now - State.VoltouEm.Value > RestoreTimeout) { State = new(); return o; }
            o.Claim(Cfg.DeviceId, restaurar);
            o.Status = new RuleStatus(Name, "Você voltou. Devolvendo o ajuste que estava antes.", null);
            return o;
        }

        State.VoltouEm = null;
        if (State.Liberado)
            return o.Observe(Cfg.DeviceId, new RuleStatus($"{Name} em espera",
                "Você ajustou o ar durante a ausência. O Ausente volta a agir depois que você voltar ao PC.", null), waiting: true);
        var procurando = Procurando(dev);
        _teto = TetoDe(ctx);
        _semGpuDesde = Cfg.HotByGpu && ctx.GpuEmCarga is null ? _semGpuDesde ?? ctx.Now : null;
        if (!procurando) AcompanharTeto(dev);
        if (State.Estagio == SaidaEstagio.Esfriando && FimDoTeto(ctx, dev)) State.Estagio = SaidaEstagio.Desligado;
        if (State.Estagio != SaidaEstagio.Esfriando && !dev.On && PassouDoTeto(ctx, dev))
        {
            (State.Estagio, State.LigouAcimaDeC) = (SaidaEstagio.Esfriando, _teto.LigaC);
            o.Notify("Sala quente", $"{dev.Name} passou de {_teto.LigaC} °C sem ninguém no PC{_teto.Gpu}. Esfriando até {_teto.AlvoC} °C.", Cfg.DeviceId);
        }

        var bloqueou = p.Locked && Cfg.OffOnLock && ausente >= TimeSpan.FromMinutes(Cfg.OffOnLockMin);
        if (State.Estagio == SaidaEstagio.Presente)
        {
            if (!dev.On || (!bloqueou && ausente < TimeSpan.FromMinutes(Cfg.EcoAfterMin))) return o;
            // Turbo e alvo baixo do Conforto não são ajuste seu: na volta não haveria quem os encerrasse.
            var seu = ctx.Devolucao(dev).Aggregate(dev, (s, c) => c.ApplyTo(s));
            State = new SaiDoPcState
            {
                Estagio = SaidaEstagio.Economia, EstavaLigado = true,
                Modo = seu.Mode, Ventilacao = seu.Fan, Alvo = seu.TargetC,
            };
        }
        // Já ligado numa sala acima do teto: segue esfriando em vez de desligar para religar minutos depois.
        if (State.Estagio == SaidaEstagio.Economia && Cfg.CoolWhenHot && !procurando && dev.On && dev.Mode != AcMode.Heat && dev.AmbientC > _teto.LigaC)
            (State.Estagio, State.LigouAcimaDeC) = (SaidaEstagio.Esfriando, _teto.LigaC);
        if (State.Estagio == SaidaEstagio.Economia && (bloqueou || ausente >= TimeSpan.FromMinutes(Cfg.OffAfterMin)))
            State.Estagio = SaidaEstagio.Desligado;

        var motivo = p.Locked ? "Tela bloqueada" : $"{(int)ausente.TotalMinutes} min sem uso do PC";
        if (State.Estagio == SaidaEstagio.Esfriando)
        {
            var passos = State.QuaseLaDesde is { } desde ? (int)((dev.ReadAt - desde) / PassoQuaseLa) : 0;
            var alvo = Math.Max(ConfortoRule.AlvoMinC, _teto.AlvoC - (dev.Room is null ? 0 : FolgaDaMesaC) - passos);
            // Sem econômico: medido em 24/12/2026, com ele a sala levou 4 vezes mais para cair 2 °C e o prazo venceu antes do alvo.
            DeviceCommand[] esfriar = [new Power(true), new SetMode(AcMode.Cool), new SetFan(FanSpeed.Auto), new SetEnergySaving(false)];
            o.Claim(Cfg.DeviceId, procurando ? esfriar : [.. esfriar, new SetTarget(alvo)]);
            var ligouC = State.LigouAcimaDeC ?? _teto.LigaC;
            o.Status = new RuleStatus(Name,
                $"{motivo}, mas a sala passou de {ligouC} °C{(ligouC == _teto.LigaC ? _teto.Gpu : "")}. Dentro está {C(dev.AmbientC)} °C; esfriando até {_teto.AlvoC} °C e depois desliga.", null);
        }
        else if (State.Estagio == SaidaEstagio.Desligado)
        {
            o.Claim(Cfg.DeviceId, new Power(false));
            var volta = Cfg.RestoreOnReturn ? "ele volta como estava" : "as regras ativas decidem se ele liga";
            o.Status = new RuleStatus(Name, $"{motivo}: ar desligado. Quando você voltar, {volta}.", null);
        }
        // Aliviar subindo o alvo só serve esfriando; aquecendo ou só ventilando (trocar por Frio ligaria o
        // compressor), espera a hora de desligar.
        else if (State.Modo is AcMode.Heat or AcMode.FanOnly)
            o.Observe(Cfg.DeviceId, new RuleStatus(Name, $"{motivo}: desliga com {Cfg.OffAfterMin} min sem uso.", null));
        else
        {
            DeviceCommand[] aliviar = dev.Fan == FanSpeed.Turbo
                ? [new Power(true), new SetMode(AcMode.Cool), new SetTarget(Cfg.EcoTargetC), new SetFan(FanSpeed.Auto)]
                : [new Power(true), new SetMode(AcMode.Cool), new SetTarget(Cfg.EcoTargetC)];
            o.Claim(Cfg.DeviceId, aliviar);
            o.Status = new RuleStatus(Name,
                $"{motivo}: alvo em {Cfg.EcoTargetC} °C para economizar. Desliga com {Cfg.OffAfterMin} min sem uso.", null);
        }
        return o;
    }

    /// <summary>Acima do teto pelo tempo de confirmação, com o compressor parado há pelo menos <see cref="ConfortoRule.CicloMinimo"/>.</summary>
    private bool PassouDoTeto(RuleContext ctx, DeviceSnapshot dev) =>
        Cfg.CoolWhenHot && !Procurando(dev) && !(ctx.Now - _semGpuDesde < EsperaGpu) && State.Quente is { Desde: { } desde, Contra: 0 } && dev.ReadAt - desde >= ConfirmacaoTeto
        && ConfortoRule.DescansoAte(ctx, dev, agora: false) is null;

    /// <summary>O sensor do ar tem outra escala: enquanto o termômetro não aparece, não liga nem encerra por ele.</summary>
    private static bool Procurando(DeviceSnapshot dev) => dev.Room is null && dev.RoomFalta == RoomFalta.Procurando;

    private void AcompanharTeto(DeviceSnapshot dev)
    {
        if (!Cfg.CoolWhenHot || dev is not { Connected: true, AmbientC: { } dentro }) return;
        State.Quente.Ler(dentro > _teto.LigaC, dev.ReadAt);
        State.Fresco.Ler(dentro <= _teto.AlvoC, dev.ReadAt);
        if (State.Estagio != SaidaEstagio.Esfriando || dentro > _teto.LigaC) State.QuaseLaDesde = null;
        else State.QuaseLaDesde ??= dev.ReadAt;
    }

    /// <summary>Chegou ao alvo, passou do prazo, ou alguém desligou o ar (PC suspenso, Janela aberta): religar exige passar do teto de novo.</summary>
    private bool FimDoTeto(RuleContext ctx, DeviceSnapshot dev) =>
        !Cfg.CoolWhenHot
        || State.Fresco is { Desde: { } fresco, Contra: 0 } && dev.ReadAt - fresco >= ConfirmacaoFresco
        || State.QuaseLaDesde is { } quase && dev.ReadAt - quase >= PrazoQuaseLa
        || dev is { Connected: true, On: false } && !PassouDoTeto(ctx, dev);

    private static DeviceCommand[] Restaurar(SaiDoPcState s)
    {
        var cmds = new List<DeviceCommand> { new Power(true) };
        if (s.Modo is { } m and not AcMode.Unknown) cmds.Add(new SetMode(m));
        if (s.Ventilacao is { } f and not FanSpeed.Unknown) cmds.Add(new SetFan(f));
        if (s.Alvo is { } t && s.Modo != AcMode.FanOnly) cmds.Add(new SetTarget(t));
        return [.. cmds];
    }
}

public sealed class JanelaAbertaState
{
    public DateTimeOffset? DisparouEm { get; set; }
    public double? De { get; set; }
    public double? Para { get; set; }
}

/// <summary>Em Frio, dentro subindo rápido e sem voltar indica janela/porta aberta: desliga e avisa.</summary>
/// <remarks>
/// O sensor salta um grau ou dois numa leitura isolada: a subida precisa durar <see cref="Sustentacao"/>.
/// Ajuste manual, ou dentro voltando a cair com o ar ainda ligado, cancela o disparo.
/// </remarks>
public sealed class JanelaAbertaRule(JanelaAbertaConfig cfg) : Rule<JanelaAbertaConfig, JanelaAbertaState>(cfg)
{
    public static readonly TimeSpan Sustentacao = TimeSpan.FromMinutes(3);

    public override string Name => "Janela aberta";
    public override int Priority => RulePriority.JanelaAberta;

    public override void OnManualChange(string deviceId)
    {
        if (deviceId == Cfg.DeviceId) State = new();
    }

    public override RuleOutput Evaluate(RuleContext ctx)
    {
        var o = new RuleOutput();
        if (!ctx.Devices.TryGetValue(Cfg.DeviceId, out var dev)) return o;

        if (State.DisparouEm is { } quando)
        {
            var esfriouDeNovo = dev.On && dev.AmbientC is { } a && State.Para is { } para && a < para;
            if (ctx.Now - quando < TimeSpan.FromMinutes(Cfg.CooldownMin) && !esfriouDeNovo)
                return Desligar(o, ctx, quando);
            State = new();
        }

        // Em pausa manual não dispara: o desligamento sairia só no fim da pausa, com a janela talvez já fechada.
        if (!dev.On || dev.Mode != AcMode.Cool || dev.AmbientC is not { } agora || ctx.IsBlocked(Cfg.DeviceId)) return o;
        // Alvo no nível de dentro ou acima (alívio do Ausente, Modo noite) deixa dentro subir sem janela aberta.
        if (dev.TargetC is { } alvo && alvo >= agora) return o;
        var amostras = ctx.History.Samples(Cfg.DeviceId, ctx.Now.AddMinutes(-Math.Max(Cfg.WindowMin, Cfg.MinOnMin) - 10));
        var ligadoDesde = amostras.Reverse().TakeWhile(s => s.On && s.Mode == AcMode.Cool).LastOrDefault()?.Time;
        if (ligadoDesde is null || ctx.Now - ligadoDesde < TimeSpan.FromMinutes(Cfg.MinOnMin)) return o;

        var janela = amostras.Where(s => s.Time >= ctx.Now.AddMinutes(-Cfg.WindowMin) && s.AmbientC is not null).ToList();
        if (janela.Count == 0 || janela.Any(s => s.TargetC != dev.TargetC)) return o;
        var minimo = janela.Min(s => s.AmbientC!.Value);
        if (agora - minimo < Cfg.RiseC) return o;
        // Pelo menos duas leituras altas: com leitura a cada 5 min, uma só ficaria "sustentada" pelo relógio.
        var alta = janela.AsEnumerable().Reverse().TakeWhile(s => s.AmbientC - minimo >= Cfg.RiseC).ToList();
        if (alta.Count < 2 || ctx.Now - alta[^1].Time < Sustentacao) return o;

        State = new JanelaAbertaState { DisparouEm = ctx.Now, De = minimo, Para = agora };
        o.Notify("Janela aberta?", $"{dev.Name} subiu de {C(minimo)} para {C(agora)} °C em até {Cfg.WindowMin} min com o ar no frio. Desliguei.", Cfg.DeviceId);
        return Desligar(o, ctx, ctx.Now);
    }

    private RuleOutput Desligar(RuleOutput o, RuleContext ctx, DateTimeOffset quando)
    {
        o.Claim(Cfg.DeviceId, new Power(false));
        var ate = Hm(ctx, quando.AddMinutes(Cfg.CooldownMin));
        o.Status = new RuleStatus(Name, $"Dentro subiu de {C(State.De)} para {C(State.Para)} °C com o ar no frio: janela ou porta aberta? Ar desligado até {ate} ou até você religar.", null);
        return o;
    }
}

public sealed class ModoNoiteState
{
    public DateTimeOffset? Inicio { get; set; }
    public int? AlvoBase { get; set; }
    public bool TimerEnviado { get; set; }
    /// <summary>O timer no aparelho bate com o fim do modo noite; só esse é zerado ao cancelar.</summary>
    public bool TimerDoModoNoite { get; set; }
    /// <summary>Timer (s) da avaliação anterior e a hora da leitura que o mostrou: base para ver mudança feita fora do app.</summary>
    public int? TimerVisto { get; set; }
    public DateTimeOffset? TimerVistoEm { get; set; }
    public DateOnly? UltimoDiaAgendado { get; set; }
}

/// <summary>Programa o timer do aparelho e sobe a temperatura aos poucos durante a noite.</summary>
public sealed class ModoNoiteRule(ModoNoiteConfig cfg) : Rule<ModoNoiteConfig, ModoNoiteState>(cfg)
{
    public override string Name => "Modo noite";
    public override int Priority => RulePriority.ModoNoite;

    public bool Active => State.Inicio is not null;

    public void Activate(DateTimeOffset now, int? alvoAtual) =>
        State = new ModoNoiteState { Inicio = now, AlvoBase = alvoAtual, UltimoDiaAgendado = State.UltimoDiaAgendado };

    public void Cancel() => State = new ModoNoiteState { UltimoDiaAgendado = State.UltimoDiaAgendado };

    /// <summary>Você mexeu no timer: vale até a próxima noite, o modo noite não programa outro.</summary>
    public void TimerDoUsuario()
    {
        if (!Active) return;
        State.TimerEnviado = true;
        State.TimerDoModoNoite = false;
    }

    /// <summary>Timer do modo noite mudado pelo controle ou pelo celular: passa a ser do usuário.</summary>
    /// <remarks>
    /// Não se sabe se o stopTime da API conta para baixo ou fica no valor programado: aceita os dois. Zerado
    /// longe do fim, ou longe dos dois valores esperados, foi mudança de fora.
    /// </remarks>
    private void ConferirTimer(RuleOutput o, DeviceSnapshot dev, TimeSpan restanteAteFim)
    {
        if (!dev.Connected) return;
        var st = dev.StopTimeSeconds ?? 0;
        if (State.TimerDoModoNoite && State.TimerVisto is { } antes && State.TimerVistoEm is { } em && dev.ReadAt > em)
        {
            var passou = (int)(dev.ReadAt - em).TotalSeconds;
            bool Perto(int esperado) => Math.Abs(st - esperado) <= 120;
            if (st == 0 ? restanteAteFim > TimeSpan.FromMinutes(5) : !Perto(antes) && !Perto(antes - passou))
            {
                o.Trace(Cfg.DeviceId, $"timer mudado fora do app: {antes / 60} → {st / 60} min; o modo noite não reprograma");
                TimerDoUsuario();
            }
        }
        // Valor repetido (timer fixo ou o otimista do envio, que dura minutos) não move a base da contagem.
        if (st != State.TimerVisto) (State.TimerVisto, State.TimerVistoEm) = (st, dev.ReadAt);
    }

    public override RuleOutput Evaluate(RuleContext ctx)
    {
        var o = new RuleOutput();
        if (!ctx.Devices.TryGetValue(Cfg.DeviceId, out var dev)) return o;

        var hoje = DateOnly.FromDateTime(ctx.LocalNow);
        if (!Active && Cfg.DailyStart is { } h && State.UltimoDiaAgendado != hoje
            && TimeOnly.FromDateTime(ctx.LocalNow) is var t && t >= h && t < h.AddMinutes(30))
        {
            State.UltimoDiaAgendado = hoje;
            if (dev.On) Activate(ctx.Now, null);
        }
        if (!Active) return o;

        var decorrido = ctx.Now - State.Inicio!.Value;
        // Conta como enviado quando o estado (otimista ou lido) mostra um timer que termina até 1 h depois do fim;
        // um timer mais longo, do próprio usuário, não desliga a tempo.
        var restanteAteFim = TimeSpan.FromHours(Cfg.DurationHours) - decorrido;
        if (dev.StopTimeSeconds is > 0 and var st && TimeSpan.FromSeconds(st) <= restanteAteFim + TimeSpan.FromHours(1))
        {
            State.TimerEnviado = true;
            // O pedido é o restante arredondado para cima em horas; um timer bem mais curto foi o usuário que pôs.
            State.TimerDoModoNoite |= TimeSpan.FromSeconds(st) >= restanteAteFim - TimeSpan.FromMinutes(15);
        }
        ConferirTimer(o, dev, restanteAteFim);

        if (decorrido >= TimeSpan.FromHours(Cfg.DurationHours))
        {
            // Timer nunca chegou ao aparelho (bloqueado ou recusado): desliga por aqui, com 30 min de tolerância.
            if (!State.TimerEnviado && dev.On && decorrido < TimeSpan.FromHours(Cfg.DurationHours) + TimeSpan.FromMinutes(30))
            {
                o.Claim(Cfg.DeviceId, new Power(false));
                o.Status = new RuleStatus(Name, "Fim do modo noite: desligando o ar.", 1);
                return o;
            }
            Cancel();
            return o;
        }
        // O alvo que o Conforto baixou para secar, para o turbo ou pela umidade não serve de base para a noite.
        var devolver = ctx.Devolucao(dev);
        State.AlvoBase ??= devolver.OfType<SetTarget>().FirstOrDefault()?.TargetC ?? dev.TargetC ?? 24;
        var degraus = (int)(decorrido.TotalMinutes / Cfg.StepEveryMin);
        // Aquecendo, subir o alvo esquentaria o quarto a noite toda.
        var alvo = dev.Mode == AcMode.Heat ? State.AlvoBase.Value : Math.Min(Cfg.MaxTargetC, State.AlvoBase.Value + degraus * Cfg.StepC);

        var cmds = new List<DeviceCommand>(devolver.Where(c => c is not SetTarget)) { new SetTarget(alvo) };
        if (!State.TimerEnviado)
        {
            // Timer do próprio aparelho: desliga mesmo se o PC for desligado. Restante, não a duração cheia.
            var restanteH = (int)Math.Ceiling((TimeSpan.FromHours(Cfg.DurationHours) - decorrido).TotalHours);
            cmds.Add(new SetStopTimer(Math.Clamp(restanteH, 1, 24) * 3600));
        }
        o.Claim(Cfg.DeviceId, [.. cmds]);
        var restante = TimeSpan.FromHours(Cfg.DurationHours) - decorrido;
        var cada = Cfg.StepEveryMin == 60 ? "hora" : $"{Cfg.StepEveryMin} min";
        // Timer mexido por você: o Modo noite não desliga o ar, então não promete horário.
        var desliga = !State.TimerEnviado || State.TimerDoModoNoite ? $"Desliga em {restante:h\\:mm}."
            : dev.StopTimeSeconds is > 0 ? "Desliga pelo timer que você programou."
            : "Você zerou o timer: o ar não desliga sozinho.";
        o.Status = new RuleStatus(Name, dev.Mode switch
            {
                AcMode.Heat => $"Aquecendo em {alvo} °C, sem subir o alvo. {desliga}",
                AcMode.FanOnly => $"Só ventilando: sem alvo para subir. {desliga}",
                _ => $"Em {alvo} °C, subindo {Cfg.StepC} °C a cada {cada} para você não sentir frio. {desliga}",
            },
            decorrido.TotalHours / Cfg.DurationHours);
        return o;
    }
}
