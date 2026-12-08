using MeuClima.Core.Devices;
using MeuClima.Core.History;
using MeuClima.Core.Rules;
using MeuClima.Core.Sensors;
using Microsoft.Data.Sqlite;
using static MeuClima.Core.Devices.DeviceCommand;
using static MeuClima.Core.Tests.TestKit;

namespace MeuClima.Core.Tests;

public class GoveeH5075Tests
{
    [Fact]
    public void Decodifica_temperatura_umidade_e_bateria()
    {
        // 24,1 °C e 54,4 %: 241544 = 0x03AF88; bateria 100.
        var r = GoveeH5075.Decode(0xEC88, [0x00, 0x03, 0xAF, 0x88, 0x64], At(14));

        Assert.Equal(new RoomReading(24.1, 54.4, 100, At(14)), r);
    }

    [Fact]
    public void Bit_alto_marca_temperatura_negativa()
    {
        // -5,2 °C e 40 %: 52400 = 0x00CCB0, com o bit 0x800000.
        var r = GoveeH5075.Decode(0xEC88, [0x00, 0x80, 0xCC, 0xB0, 0x50], At(14));

        Assert.Equal(-5.2, r!.TempC);
        Assert.Equal(40.0, r.HumidityPct);
    }

    [Theory]
    [InlineData((ushort)0x004C, new byte[] { 0x00, 0x03, 0xAF, 0x88, 0x64 })]
    [InlineData((ushort)0xEC88, new byte[] { 0x00, 0x03, 0xAF, 0x88 })]
    [InlineData((ushort)0xEC88, new byte[] { 0x00, 0x03, 0xAF, 0x88, 0xC8 })]
    public void Outro_fabricante_anuncio_curto_ou_bateria_impossivel_nao_vale(ushort fabricante, byte[] dados) =>
        Assert.Null(GoveeH5075.Decode(fabricante, dados, At(14)));
}

public class RoomSensorTrackerTests
{
    private static RoomReading L(double temp, int min) => new(temp, 55, 100, At(14, min));

    [Theory]
    [InlineData(4.9)]
    [InlineData(45.1)]
    public void Temperatura_fora_da_faixa_e_descartada(double temp)
    {
        var t = new RoomSensorTracker();

        Assert.False(t.Offer(L(temp, 0)));
        Assert.Null(t.Ultima);
    }

    [Fact]
    public void Salto_isolado_e_descartado_e_o_repetido_vale()
    {
        var t = new RoomSensorTracker();
        t.Offer(L(24.0, 0));

        Assert.False(t.Offer(L(30.0, 1)));
        Assert.Equal(24.0, t.Ultima!.TempC);
        Assert.True(t.Offer(L(24.1, 2)));

        Assert.False(t.Offer(L(27.0, 3)));
        Assert.True(t.Offer(L(27.2, 4)));
        Assert.Equal(27.2, t.Ultima!.TempC);
    }

    [Fact]
    public void Depois_de_10_min_sem_sinal_a_leitura_vence_e_um_salto_vale_direto()
    {
        var t = new RoomSensorTracker();
        t.Offer(L(24.0, 0));

        Assert.NotNull(t.Atual(At(14, 10)));
        Assert.Null(t.Atual(At(14, 11)));
        Assert.True(t.Offer(L(28.0, 11)));
    }

    [Fact]
    public void Aplicar_troca_a_leitura_do_aparelho_pela_da_mesa_e_sem_mesa_mantem_a_do_aparelho()
    {
        var ar = Snap(ambient: 27);

        var comMesa = RoomSensorTracker.Aplicar(ar, new RoomReading(23.64, 54, 100, At(12)));
        var semMesa = RoomSensorTracker.Aplicar(ar, null);

        Assert.Equal(23.6, comMesa.AmbientC);
        Assert.NotNull(comMesa.Room);
        Assert.Equal(27, semMesa.AmbientC);
        Assert.Null(semMesa.Room);
    }
}

public class HistoricoMesmaFonteTests
{
    private static HistorySample S(int min, double amb, bool mesa) => new(At(14, min), true, true, AcMode.Cool, amb, 24, mesa);

    [Fact]
    public void Volta_ao_sensor_do_aparelho_esconde_a_leitura_da_mesa_anterior()
    {
        var h = new HistoricoMesmaFonte(new FakeHistory(S(0, 23.5, true), S(5, 23.6, true), S(10, 27, false), S(11, 27, false)));

        var s = h.Samples(Dev, At(13));

        Assert.Equal([null, null, 27, 27], s.Select(x => x.AmbientC));
    }

    [Fact]
    public void Sem_troca_de_fonte_nada_muda()
    {
        var h = new HistoricoMesmaFonte(new FakeHistory(S(0, 23.5, true), S(5, 23.6, true)));

        Assert.Equal([23.5, 23.6], h.Samples(Dev, At(13)).Select(x => x.AmbientC));
    }

    [Fact]
    public void Janela_aberta_nao_dispara_quando_a_mesa_some_e_o_aparelho_marca_mais_alto()
    {
        // Mesa a 23,5 o tempo todo; o termômetro some e o sensor do aparelho, 3 °C acima, assume.
        var bruto = new FakeHistory([
            .. Enumerable.Range(0, 20).Select(m => S(m, 23.5, true)),
            .. Enumerable.Range(20, 6).Select(m => S(m, 27, false))]);
        var r = new JanelaAbertaRule(new JanelaAbertaConfig(Dev));

        var o = r.Evaluate(Ctx(At(14, 25), 30, Snap(ambient: 27, target: 24), history: new HistoricoMesmaFonte(bruto)));

        Assert.Empty(o.Claims);
    }
}

public class ConfortoDecimalTests
{
    [Fact]
    public void Mesa_a_24_vírgula_3_por_5_min_liga_e_a_24_nao()
    {
        var naMaxima = new ConfortoRule(new ConfortoConfig(Dev));
        naMaxima.Evaluate(Ctx(At(14), 30, Snap(on: false) with { AmbientC = 24.0 }));
        Assert.Empty(naMaxima.Evaluate(Ctx(At(14, 6), 30, Snap(on: false) with { AmbientC = 24.0 })).Claims);

        var acima = new ConfortoRule(new ConfortoConfig(Dev));
        acima.Evaluate(Ctx(At(14), 30, Snap(on: false) with { AmbientC = 24.3 }));
        var o = acima.Evaluate(Ctx(At(14, 5), 30, Snap(on: false) with { AmbientC = 24.3 }));

        Assert.Contains(new Power(true), o.Claims[Dev]);
        Assert.Contains("24,3 °C", Assert.Single(o.Notifications).Body);
    }
}

public class ConfortoTrocaDeFonteTests
{
    private static DeviceSnapshot Mesa(double temp, bool on = false) =>
        Snap(on: on) with { AmbientC = temp, Room = new RoomReading(temp, 55, 100, At(12)) };

    [Fact]
    public void Termometro_some_e_o_aparelho_marcando_2_graus_a_mais_nao_liga_o_turbo_em_2_min()
    {
        var r = new ConfortoRule(new ConfortoConfig(Dev));
        for (var m = 0; m <= 30; m += 5) r.Evaluate(Ctx(At(14, m), 30, Mesa(23.6)));

        // Reserva: o sensor do aparelho, 2,4 °C acima, assume. A confirmação é a normal (5 min), e o estado recomeça.
        for (var m = 31; m <= 34; m++)
            Assert.Empty(r.Evaluate(Ctx(At(14, m), 30, Snap(on: false, ambient: 26))).Claims);
    }

    [Fact]
    public void Turbo_comecado_com_a_mesa_nao_vira_sensor_parado_quando_o_aparelho_assume()
    {
        var r = new ConfortoRule(new ConfortoConfig(Dev) { TurboFromC = 25 });
        for (var m = 0; m <= 10; m++) r.Evaluate(Ctx(At(14, m), 30, Mesa(25.5, on: m > 2)));

        r.Evaluate(Ctx(At(14, 11), 30, Snap(ambient: 27)));

        Assert.Null(r.State.SensorParadoEm);
        Assert.Null(r.State.TurboSerieC);
        Assert.False(r.State.DaMesa);
    }
}

public class HistoryStoreMesaTests
{
    [Fact]
    public void Banco_antigo_ganha_a_coluna_fonte_e_guarda_decimal_e_a_mesa()
    {
        var path = Path.Combine(Path.GetTempPath(), $"meuclima-test-{Guid.NewGuid():N}.db");
        try
        {
            using (var antigo = new SqliteConnection($"Data Source={path}"))
            {
                antigo.Open();
                using var cmd = antigo.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE leitura (ts INTEGER NOT NULL, aparelho TEXT NOT NULL, conectado INTEGER NOT NULL, ligado INTEGER NOT NULL,
                      modo TEXT NOT NULL, ventilacao TEXT NOT NULL, alvo INTEGER, ambiente INTEGER);
                    INSERT INTO leitura VALUES (1790000000, 'dev-escritorio', 1, 1, 'Cool', 'Low', 24, 26);
                    """;
                cmd.ExecuteNonQuery();
            }
            SqliteConnection.ClearAllPools();

            using (var store = new HistoryStore(path))
            {
                var mesa = new RoomReading(23.6, 54.2, 100, At(14));
                store.Record(RoomSensorTracker.Aplicar(Snap(ambient: 27) with { ReadAt = At(14) }, mesa));
                store.RecordRoom(Dev, mesa, 27);

                var s = store.Samples(Dev, DateTimeOffset.FromUnixTimeSeconds(0));
                Assert.Equal([26.0, 23.6], s.Select(x => x.AmbientC));
                Assert.Equal([false, true], s.Select(x => x.FromRoom));
                store.Record(Snap() with { ReadAt = At(14, 1), EnergyUsePercent = 37 });
                using (var leitura = new SqliteConnection($"Data Source={path}"))
                {
                    leitura.Open();
                    using var q = leitura.CreateCommand();
                    q.CommandText = "SELECT energia FROM leitura ORDER BY ts DESC LIMIT 1";
                    Assert.Equal(37L, q.ExecuteScalar());
                }

                store.Prune(At(15));
                Assert.Empty(store.Samples(Dev, DateTimeOffset.FromUnixTimeSeconds(0)));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }
}
