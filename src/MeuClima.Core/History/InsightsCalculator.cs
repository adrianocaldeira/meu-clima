using MeuClima.Core.Devices;
using MeuClima.Core.Rules;

namespace MeuClima.Core.History;

/// <summary>Cálculos dos insights a partir do histórico. Funções puras, testáveis sem banco.</summary>
public static class InsightsCalculator
{
    /// <summary>Intervalo maior que isso entre leituras é tratado como lacuna (app fechado, PC desligado).</summary>
    public static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(5);

    /// <summary>Consumo típico só do ventilador (sem compressor), em watts; ordem de grandeza, não medição.</summary>
    public const double FanOnlyWatts = 40;

    public static TimeSpan Runtime(IReadOnlyList<HistorySample> samples, DateTimeOffset from, DateTimeOffset to,
        Func<HistorySample, bool>? filter = null)
    {
        var total = TimeSpan.Zero;
        for (var i = 0; i < samples.Count - 1; i++)
        {
            var a = samples[i];
            if (!a.On || a.Time >= to || (filter is not null && !filter(a))) continue;
            var ini = a.Time < from ? from : a.Time;
            var fim = samples[i + 1].Time > to ? to : samples[i + 1].Time;
            if (fim <= ini || samples[i + 1].Time - a.Time > MaxGap) continue;
            total += fim - ini;
        }
        return total;
    }

    public static double EnergyKwh(TimeSpan runtime, double averageWatts) => runtime.TotalHours * averageWatts / 1000.0;

    /// <summary>Energia estimada no período: horas com compressor × potência média + horas só ventilando × <see cref="FanOnlyWatts"/>.</summary>
    public static double EnergyKwh(IReadOnlyList<HistorySample> samples, DateTimeOffset from, DateTimeOffset to, double averageWatts) =>
        EnergyKwh(Runtime(samples, from, to, s => s.Mode != AcMode.FanOnly), averageWatts)
        + EnergyKwh(Runtime(samples, from, to, s => s.Mode == AcMode.FanOnly), FanOnlyWatts);

    /// <summary>Minutos médios para o ambiente cair 1 °C com o ar ligado em Frio.</summary>
    /// <remarks>Mede o tempo entre degraus inteiros consecutivos de queda dentro da mesma sessão; o termômetro decimal é arredondado.</remarks>
    public static double? MinutesPerDegree(IReadOnlyList<HistorySample> samples)
    {
        var duracoes = new List<double>();
        DateTimeOffset? ultimoDegrau = null;
        int? ultimoValor = null;
        HistorySample? anterior = null;
        foreach (var s in samples)
        {
            var esfriando = s.On && s.Mode == AcMode.Cool && s.AmbientC is not null;
            var quebra = anterior is null || s.Time - anterior.Time > MaxGap || !esfriando || s.FromRoom != anterior.FromRoom;
            var valor = s.AmbientC is { } a ? (int)Math.Round(a, MidpointRounding.AwayFromZero) : (int?)null;
            if (quebra)
            {
                ultimoDegrau = null;
                ultimoValor = esfriando ? valor : null;
                anterior = s;
                continue;
            }
            if (valor < ultimoValor)
            {
                if (ultimoDegrau is { } d && ultimoValor - valor == 1) duracoes.Add((s.Time - d).TotalMinutes);
                ultimoDegrau = s.Time;
            }
            else if (valor > ultimoValor)
            {
                ultimoDegrau = null;
            }
            ultimoValor = valor;
            anterior = s;
        }
        return duracoes.Count == 0 ? null : duracoes.Average();
    }

    public static int Disconnections(IReadOnlyList<HistorySample> samples)
    {
        var n = 0;
        for (var i = 1; i < samples.Count; i++)
            if (samples[i - 1].Connected && !samples[i].Connected) n++;
        return n;
    }

    public static DateTimeOffset? DisconnectedSince(IReadOnlyList<HistorySample> samples)
    {
        DateTimeOffset? desde = null;
        foreach (var s in samples) desde = s.Connected ? null : desde ?? s.Time;
        return desde;
    }

    /// <summary>Tempo em que a regra "Ausente" manteve o aparelho desligado (pares desligou → voltou).</summary>
    public static TimeSpan AwayOffTime(IReadOnlyList<EventRecord> events, DateTimeOffset now)
    {
        var total = TimeSpan.Zero;
        DateTimeOffset? desligou = null;
        foreach (var e in events.Where(e => e.Kind.StartsWith("sai-do-pc", StringComparison.Ordinal)))
        {
            if (e.Kind == "sai-do-pc:desligou") desligou ??= e.Time;
            else if (e.Kind == "sai-do-pc:voltou" && desligou is { } d)
            {
                total += e.Time - d;
                desligou = null;
            }
        }
        if (desligou is { } aberto) total += now - aberto;
        return total;
    }
}
