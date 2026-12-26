using MeuClima.Core.Devices;
using MeuClima.Core.Rules;
using MeuClima.Core.Weather;

namespace MeuClima.Core.Tests;

internal static class TestKit
{
    public const string Dev = "dev-escritorio";
    public static readonly TimeZoneInfo Brt = TimeZoneInfo.CreateCustomTimeZone("BRT", TimeSpan.FromHours(-3), "BRT", "BRT");

    /// <summary>Instante a partir de hora local BRT.</summary>
    public static DateTimeOffset At(int hour, int minute = 0, int day = 14) =>
        new(2026, 10, day, hour, minute, 0, TimeSpan.FromHours(-3));

    public static DeviceSnapshot Snap(bool on = true, AcMode mode = AcMode.Cool, FanSpeed fan = FanSpeed.Low,
        int? target = 23, int? ambient = 25, bool? eco = true, bool connected = true, string id = Dev) =>
        new(id, "Escritório", connected, on, mode, fan, target, ambient, false, eco, 0, "GOOD", [], At(12));

    public static WeatherSnapshot Clima(double temp, params (DateTimeOffset Time, double Temp)[] hourly) =>
        new(temp, temp, 60, hourly.Select(h => new HourlyPoint(h.Time, h.Temp)).ToList(), At(12));

    public static RuleContext Ctx(DateTimeOffset now, double? outside, DeviceSnapshot? dev = null,
        PresenceState? presence = null, IHistoryReader? history = null, WeatherSnapshot? weather = null,
        DateTimeOffset? readAt = null, bool? gpu = null) =>
        new(now, Brt, weather ?? (outside is { } o ? Clima(o) : null),
            // Sem readAt, cada avaliação simula uma leitura nova do aparelho.
            dev is null ? new Dictionary<string, DeviceSnapshot>() : new Dictionary<string, DeviceSnapshot> { [dev.Id] = dev with { ReadAt = readAt ?? now } },
            presence ?? PresenceState.Present, history ?? new FakeHistory()) { Devolucao = presence is { Away: true } ? TudoDoConforto : _ => [], GpuEmCarga = gpu };

    /// <summary>Ausência avaliada sem o motor: tudo o que está fora do normal conta como posto pelo Conforto.</summary>
    private static IReadOnlyList<DeviceCommand> TudoDoConforto(DeviceSnapshot dev)
    {
        var ajuste = new AjusteDoConforto { NormalC = 24 };
        ajuste.Assumir([new DeviceCommand.SetFan(dev.Fan), new DeviceCommand.SetEnergySaving(dev.EnergySaving != false),
            new DeviceCommand.SetTarget(dev.TargetC ?? 24)], dev, TimeSpan.Zero);
        return ajuste.Devolucao(dev);
    }

    public static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}

internal sealed class FakeHistory(params HistorySample[] samples) : IHistoryReader
{
    public List<HistorySample> All { get; } = [.. samples];

    public IReadOnlyList<HistorySample> Samples(string deviceId, DateTimeOffset since) =>
        All.Where(s => s.Time >= since).OrderBy(s => s.Time).ToList();
}
