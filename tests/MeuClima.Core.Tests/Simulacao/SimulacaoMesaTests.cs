using MeuClima.Core.Devices;
using MeuClima.Core.Rules;
using MeuClima.Core.Sensors;
using static MeuClima.Core.Tests.TestKit;

namespace MeuClima.Core.Tests.Simulacao;

/// <summary>Verão quente e úmido com o termômetro na mesa: o ar para pelo próprio sensor, a mesa fica mais quente que ele.</summary>
public class SimulacaoMesaTests
{
    private sealed class Dia
    {
        public List<double> Sensacoes { get; } = [];
        public List<DateTimeOffset> Trocas { get; } = [];
        public int Comandos { get; set; }
        public int TurboMaxEm2h { get; set; }
        public int MinutosFrio { get; set; }
    }

    private static Dia Simular(int semente, double foraC)
    {
        var rng = new Random(semente);
        double real = 28, umid = 72;
        var ar = Snap(on: false, target: 24, ambient: null, eco: false, fan: FanSpeed.Auto);
        var motor = new RuleEngine([new ConfortoRule(new ConfortoConfig(Dev))]);
        var hist = new FakeHistory();
        var dia = new Dia();
        var turbo = new Queue<DateTimeOffset>();
        var compressor = false;
        var pausas = 0;
        for (var t = At(9); t < At(18); t = t.AddMinutes(1))
        {
            // O sensor do ar marca 0,8 °C a menos que a mesa e corta o compressor ali.
            var esfria = ar is { On: true, Mode: AcMode.Cool } && real - 0.8 > ar.TargetC - 0.5;
            real += (foraC - real) * 0.006 - (esfria ? ar.Fan == FanSpeed.Turbo ? 0.16 : 0.1 : 0);
            umid += esfria ? (48 - umid) * 0.04 : ar.On ? (76 - umid) * 0.05 : (72 - umid) * 0.02;
            if (esfria) dia.MinutosFrio++;

            var mesa = new RoomReading(Math.Round(real + (rng.NextDouble() - 0.5) * 0.2, 1), umid + rng.NextDouble() - 0.5, 100, t);
            var leitura = RoomSensorTracker.Aplicar(ar with { AmbientC = Math.Round(real - 0.8), ReadAt = t }, mesa);
            hist.All.Add(new HistorySample(t, true, ar.On, ar.Mode, leitura.AmbientC, ar.TargetC, true));
            var r = motor.Evaluate(new RuleContext(t, Brt, Clima(foraC), new Dictionary<string, DeviceSnapshot> { [Dev] = leitura }, PresenceState.Present, hist));
            foreach (var p in r.Commands)
            {
                motor.RecordSent(Dev, p.Commands, t);
                foreach (var c in p.Commands) ar = c.ApplyTo(ar);
                dia.Comandos += p.Commands.Count;
            }
            var ligado = ar is { On: true, Mode: AcMode.Cool };
            if (ligado != compressor) dia.Trocas.Add(t);
            compressor = ligado;
            if (ar.On && ar.Fan == FanSpeed.Turbo) turbo.Enqueue(t);
            while (turbo.Count > 0 && t - turbo.Peek() > TimeSpan.FromHours(2)) turbo.Dequeue();
            dia.TurboMaxEm2h = Math.Max(dia.TurboMaxEm2h, turbo.Count);
            if (t >= At(10, 30)) dia.Sensacoes.Add(Sensacao.Calcular(real, umid));
            pausas += motor.PausedUntil(Dev, t) is null ? 0 : 1;
        }
        Assert.Equal(0, pausas);
        return dia;
    }

    [Theory]
    [InlineData(30)]
    [InlineData(36)]
    public void Dia_quente_e_umido_fica_perto_da_faixa_sem_ciclar(double fora)
    {
        for (var semente = 1; semente <= 10; semente++)
        {
            var d = Simular(semente, fora);
            var s = d.Sensacoes.Order().ToList();
            var resumo = $"semente {semente}, fora {fora}: sensação p10 {s[s.Count / 10]}, p50 {s[s.Count / 2]}, p90 {s[s.Count * 9 / 10]}; "
                         + $"{d.Trocas.Count} trocas, {d.Comandos} comandos, turbo {d.TurboMaxEm2h} min, frio {d.MinutosFrio} min";
            Assert.True(s[s.Count / 2] is >= 22.5 and <= 24.5, resumo);
            Assert.True(s[s.Count * 9 / 10] <= 25.5, resumo);
            Assert.True(d.TurboMaxEm2h <= 32, resumo);
            Assert.True(d.Trocas.Count <= 18, resumo);
            Assert.True(d.Comandos <= 60, resumo);
            Assert.DoesNotContain(d.Trocas.Zip(d.Trocas.Skip(1)), p => p.Second - p.First < ConfortoRule.CicloMinimo);
            if (semente == 1) Console.WriteLine(resumo);
        }
    }
}
