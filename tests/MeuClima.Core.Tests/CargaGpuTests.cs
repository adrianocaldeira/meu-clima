using MeuClima.Core.Sensors;
using static MeuClima.Core.Tests.TestKit;

namespace MeuClima.Core.Tests;

public class CargaGpuTests
{
    private static CargaGpu Com(params (int De, int Ate, double Uso)[] trechos)
    {
        var g = new CargaGpu();
        foreach (var (de, ate, uso) in trechos)
            for (var m = de; m <= ate; m++) g.Ler(At(14).AddMinutes(m), uso);
        return g;
    }

    [Fact]
    public void Antes_de_5_min_nao_sabe()
    {
        Assert.Null(new CargaGpu().EmCarga(At(14)));
        Assert.Null(Com((0, 4, 95)).EmCarga(At(14, 4)));
        Assert.True(Com((0, 5, 95)).EmCarga(At(14, 5)));
        Assert.False(Com((0, 5, 3)).EmCarga(At(14, 5)));
    }

    [Fact]
    public void Pico_de_1_min_nao_conta_como_carga() =>
        Assert.False(Com((0, 10, 5), (11, 11, 100), (12, 12, 5)).EmCarga(At(14, 12)));

    [Fact]
    public void Pausa_de_2_min_nao_tira_da_carga_e_ociosa_de_verdade_tira()
    {
        Assert.True(Com((0, 10, 95), (11, 12, 0)).EmCarga(At(14, 12)));
        Assert.False(Com((0, 10, 95), (11, 25, 0)).EmCarga(At(14, 25)));
    }

    [Fact]
    public void Uso_entre_os_limites_mantem_o_estado()
    {
        Assert.True(Com((0, 10, 95), (11, 60, 30)).EmCarga(At(15)));
        Assert.False(Com((0, 60, 30)).EmCarga(At(15)));
    }

    [Fact]
    public void Leitura_parada_ou_lacuna_volta_a_nao_saber()
    {
        var g = Com((0, 10, 95));
        Assert.Null(g.EmCarga(At(14, 21)));

        g.Ler(At(16), 95);
        Assert.Null(g.EmCarga(At(16)));
    }
}
