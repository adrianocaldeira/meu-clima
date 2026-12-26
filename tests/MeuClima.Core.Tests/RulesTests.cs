using MeuClima.Core.Devices;
using MeuClima.Core.Rules;
using static MeuClima.Core.Devices.DeviceCommand;
using MeuClima.Core.Sensors;
using MeuClima.Core.Weather;
using static MeuClima.Core.Tests.TestKit;

namespace MeuClima.Core.Tests;

public class CommandPlannerTests
{
    [Fact]
    public void Turbo_com_economico_ligado_desliga_o_economico_antes()
    {
        var plan = CommandPlanner.Plan(Snap(eco: true, fan: FanSpeed.Low), [new SetFan(FanSpeed.Turbo)]);

        Assert.Equal([new SetEnergySaving(false), new SetFan(FanSpeed.Turbo)], plan);
    }

    [Fact]
    public void Em_ventilar_nao_envia_temperatura()
    {
        var plan = CommandPlanner.Plan(Snap(), [new SetMode(AcMode.FanOnly), new SetTarget(20)]);

        Assert.Equal([new SetMode(AcMode.FanOnly)], plan);
    }

    [Fact]
    public void Descarta_o_que_ja_esta_vigente()
    {
        var plan = CommandPlanner.Plan(Snap(on: true, mode: AcMode.Cool, target: 23),
            [new Power(true), new SetMode(AcMode.Cool), new SetTarget(22)]);

        Assert.Equal([new SetTarget(22)], plan);
    }

    [Fact]
    public void Desligar_ignora_os_demais_ajustes()
    {
        var plan = CommandPlanner.Plan(Snap(on: true), [new SetTarget(20), new Power(false)]);

        Assert.Equal([new Power(false)], plan);
    }

    [Fact]
    public void Liga_antes_de_ajustar()
    {
        var plan = CommandPlanner.Plan(Snap(on: false, target: 25), [new SetTarget(22), new Power(true)]);

        Assert.Equal([new Power(true), new SetTarget(22)], plan);
    }
}

public class ConfortoTests
{
    private static ConfortoRule Rule(ConfortoConfig? cfg = null) => new(cfg ?? new ConfortoConfig(Dev));

    private static readonly DeviceCommand[] Manter =
        [new Power(true), new SetMode(AcMode.Cool), new SetFan(FanSpeed.Auto), new SetEnergySaving(true), new SetTarget(24)];

    [Fact]
    public void Desligado_e_acima_da_maxima_por_5_min_liga_em_frio_economico_no_topo_da_faixa()
    {
        var r = Rule();
        Assert.Empty(r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 25))).Claims);

        var o = r.Evaluate(Ctx(At(14, 5), 30, Snap(on: false, ambient: 25)));

        Assert.Equal(Manter, o.Claims[Dev]);
        Assert.Equal("Conforto ligou o ar", Assert.Single(o.Notifications).Title);
    }

    [Fact]
    public void Longe_do_alvo_esfria_sem_economico_e_so_liga_o_economico_ao_chegar_na_maxima()
    {
        var r = Rule(new ConfortoConfig(Dev) { TurboFromC = 30 });
        r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 27)));

        var o = r.Evaluate(Ctx(At(14, 2), 30, Snap(on: false, ambient: 27)));
        Assert.Contains(new SetEnergySaving(false), o.Claims[Dev]);

        foreach (var (min, amb) in new[] { (10, 26), (20, 25), (30, 25) })
        {
            o = r.Evaluate(Ctx(At(14, min), 30, Snap(ambient: amb)));
            Assert.Contains(new SetEnergySaving(false), o.Claims[Dev]);
        }

        o = r.Evaluate(Ctx(At(14, 35), 30, Snap(ambient: 24)));
        Assert.Equal(Manter, o.Claims[Dev]);
        o = r.Evaluate(Ctx(At(14, 40), 30, Snap(ambient: 25)));
        Assert.Contains(new SetEnergySaving(true), o.Claims[Dev]);
    }

    [Fact]
    public void Entra_sem_economico_a_2_graus_acima_da_maxima_e_volta_a_entrar_depois_de_sair()
    {
        var r = Rule(new ConfortoConfig(Dev) { TurboFromC = 30 });
        var o = r.Evaluate(Ctx(At(14), 30, Snap(ambient: 25)));
        Assert.Contains(new SetEnergySaving(true), o.Claims[Dev]);

        o = r.Evaluate(Ctx(At(14, 5), 30, Snap(ambient: 26)));
        Assert.Contains(new SetEnergySaving(false), o.Claims[Dev]);

        r.Evaluate(Ctx(At(14, 10), 30, Snap(ambient: 24, eco: false)));
        r.Evaluate(Ctx(At(14, 15), 30, Snap(ambient: 25)));
        o = r.Evaluate(Ctx(At(14, 20), 30, Snap(ambient: 26)));
        Assert.Contains(new SetEnergySaving(false), o.Claims[Dev]);
    }

    [Theory]
    [InlineData("ajuste manual")]
    [InlineData("lacuna")]
    public void Recomecar_com_o_aparelho_sem_economico_e_acima_da_maxima_nao_religa_o_economico(string como)
    {
        var r = Rule(new ConfortoConfig(Dev) { TurboFromC = 30 });
        r.Evaluate(Ctx(At(14), 30, Snap(ambient: 27)));
        r.Evaluate(Ctx(At(14, 5), 30, Snap(ambient: 26, eco: false)));
        var depois = At(14, 10);
        if (como == "ajuste manual") r.OnManualChange(Dev);
        else depois = At(14, 30);

        var o = r.Evaluate(Ctx(depois, 30, Snap(ambient: 25, eco: false)));

        Assert.Contains(new SetEnergySaving(false), o.Claims[Dev]);
    }

    [Fact]
    public void Sensor_travado_mantem_o_economico_mesmo_longe_do_alvo()
    {
        var r = Rule(new ConfortoConfig(Dev) { TurboFromC = 30 });
        r.Evaluate(Ctx(At(14), 30, Snap(ambient: 27)));
        r.State.SensorParadoEm = 27;

        var o = r.Evaluate(Ctx(At(14, 5), 30, Snap(ambient: 27)));

        Assert.Contains(new SetEnergySaving(true), o.Claims[Dev]);
    }

    [Fact]
    public void Aviso_de_ligar_longe_do_alvo_nao_fala_em_economico()
    {
        var r = Rule(new ConfortoConfig(Dev) { TurboFromC = 30 });
        r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 26)));

        var o = r.Evaluate(Ctx(At(14, 2), 30, Snap(on: false, ambient: 26)));

        Assert.Contains(new SetEnergySaving(false), o.Claims[Dev]);
        Assert.DoesNotContain("econômico em", Assert.Single(o.Notifications).Body);
    }

    [Fact]
    public void Leitura_isolada_acima_da_maxima_nao_liga()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 25)));
        r.Evaluate(Ctx(At(14, 1), 30, Snap(on: false, ambient: 24)));

        Assert.Empty(r.Evaluate(Ctx(At(14, 6), 30, Snap(on: false, ambient: 25))).Claims);
    }

    [Fact]
    public void Dentro_da_faixa_e_desligado_nao_mexe()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 24)));

        Assert.Empty(r.Evaluate(Ctx(At(14, 10), 30, Snap(on: false, ambient: 24))).Claims);
    }

    [Fact]
    public void Aparelho_ja_ligado_e_assumido_na_hora_sem_modo_auto()
    {
        var o = Rule().Evaluate(Ctx(At(14), 30, Snap(on: true, mode: AcMode.Auto, ambient: 24)));

        Assert.Equal(Manter, o.Claims[Dev]);
        Assert.Equal("Conforto", o.Status!.Title);
    }

    [Fact]
    public void Turbo_so_com_calor_forte_sustentado_e_volta_a_manter_na_maxima()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 26)));

        var turbo = r.Evaluate(Ctx(At(14, 5), 30, Snap(on: false, ambient: 26)));
        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);
        Assert.Contains(new SetFan(FanSpeed.Turbo), turbo.Claims[Dev]);
        Assert.Contains(new SetTarget(23), turbo.Claims[Dev]);
        Assert.Equal("Conforto: turbo", Assert.Single(turbo.Notifications).Title);

        var chegou = r.Evaluate(Ctx(At(14, 12), 30, Snap(fan: FanSpeed.Turbo, ambient: 24)));
        Assert.Equal(Manter, chegou.Claims[Dev]);
    }

    [Fact]
    public void Turbo_tem_teto_e_so_volta_depois_de_dentro_entrar_na_faixa()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 27)));
        r.Evaluate(Ctx(At(14, 5), 30, Snap(on: false, ambient: 27)));
        for (var m = 10; m <= 30; m += 5) r.Evaluate(Ctx(At(14, m), 30, Snap(fan: FanSpeed.Turbo, ambient: 26)));
        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);

        r.Evaluate(Ctx(At(14, 36), 30, Snap(fan: FanSpeed.Turbo, ambient: 26)));
        Assert.Equal(ConfortoFase.Manter, r.State.Fase);
        for (var m = 40; m <= 50; m += 5) r.Evaluate(Ctx(At(14, m), 30, Snap(ambient: 26)));
        Assert.Equal(ConfortoFase.Manter, r.State.Fase);

        // Dentro entrou na faixa, mas os 30 min de turbo (14:05 a 14:36) valem por 2 h: novo turbo só com
        // 10 min de saldo, a partir de 16:16.
        r.Evaluate(Ctx(At(15), 30, Snap(ambient: 24)));
        for (var m = 10; m <= 55; m += 5) r.Evaluate(Ctx(At(15, m), 30, Snap(ambient: 26)));
        for (var m = 0; m <= 15; m += 5) r.Evaluate(Ctx(At(16, m), 30, Snap(ambient: 26)));
        Assert.Equal(ConfortoFase.Manter, r.State.Fase);
        Assert.Equal(31, r.TurboUsado(At(14, 40)).TotalMinutes, 0);

        r.Evaluate(Ctx(At(16, 20), 30, Snap(ambient: 26)));
        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);
    }

    private static ConfortoRule TurboSemBaixar()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(16), 30, Snap(on: false, ambient: 26)));
        r.Evaluate(Ctx(At(16, 2), 30, Snap(on: false, ambient: 26)));
        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);
        for (var m = 7; m <= 27; m += 5) r.Evaluate(Ctx(At(16, m), 30, Snap(fan: FanSpeed.Turbo, ambient: 26)));
        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);
        r.Evaluate(Ctx(At(16, 33), 30, Snap(fan: FanSpeed.Turbo, ambient: 26)));
        return r;
    }

    [Fact]
    public void Turbo_inteiro_sem_baixar_marca_o_sensor_e_nao_repete_o_turbo()
    {
        var r = TurboSemBaixar();
        Assert.Equal(ConfortoFase.Manter, r.State.Fase);

        var o = r.Evaluate(Ctx(At(16, 40), 30, Snap(ambient: 26)));
        Assert.Equal(ConfortoFase.Manter, r.State.Fase);
        Assert.StartsWith("O sensor do aparelho marca 26 °C mesmo após 30 min de turbo", o.Status!.Detail);
    }

    [Fact]
    public void Sair_e_voltar_ao_pc_nao_libera_outro_turbo()
    {
        var r = TurboSemBaixar();
        r.Evaluate(Ctx(At(16, 40), 30, Snap(ambient: 26), new PresenceState(true, TimeSpan.FromMinutes(10), Locked: true)));

        r.Evaluate(Ctx(At(16, 45), 30, Snap(ambient: 26)));
        r.Evaluate(Ctx(At(16, 50), 30, Snap(ambient: 26)));

        Assert.NotEqual(ConfortoFase.Turbo, r.State.Fase);
    }

    [Fact]
    public void Ausente_no_comando_nao_libera_outro_turbo()
    {
        // Longe do PC, o Ausente (prioridade maior) comanda: o Conforto vê o aparelho bloqueado, não chega a sair.
        var r = TurboSemBaixar();
        r.Evaluate(Ctx(At(16, 40), 30, Snap(ambient: 26)) with { Blocked = _ => true });

        r.Evaluate(Ctx(At(16, 45), 30, Snap(ambient: 26)));
        r.Evaluate(Ctx(At(16, 50), 30, Snap(ambient: 26)));

        Assert.NotEqual(ConfortoFase.Turbo, r.State.Fase);
        Assert.Equal(26, r.State.SensorParadoEm);
    }

    private static ConfortoRule TurboQueTerminouAcimaDaMaxima()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 27)));
        r.Evaluate(Ctx(At(14, 2), 30, Snap(on: false, ambient: 27)));
        for (var m = 7; m <= 33; m++) r.Evaluate(Ctx(At(14, m), 30, Snap(fan: FanSpeed.Turbo, ambient: 26)));
        Assert.Equal(ConfortoFase.Manter, r.State.Fase);
        Assert.True(r.State.TurboEsgotado);
        Assert.Null(r.State.SensorParadoEm);
        return r;
    }

    [Fact]
    public void Turbo_volta_2_h_depois_mesmo_sem_dentro_chegar_a_maxima()
    {
        var r = TurboQueTerminouAcimaDaMaxima();
        for (var m = 34; m <= 151; m++)
        {
            r.Evaluate(Ctx(At(14).AddMinutes(m), 30, Snap(ambient: 26)));
            Assert.NotEqual(ConfortoFase.Turbo, r.State.Fase);
        }

        for (var m = 152; m <= 156; m++) r.Evaluate(Ctx(At(14).AddMinutes(m), 30, Snap(ambient: 26)));

        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);
    }

    [Fact]
    public void Trava_do_turbo_salva_em_disco_ha_dias_se_solta_no_primeiro_calor()
    {
        var r = Rule();
        r.State.TurboEsgotado = true;
        for (var m = 0; m <= 5; m++) r.Evaluate(Ctx(At(14, m), 30, Snap(ambient: 27)));

        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);
    }

    [Fact]
    public void Sensor_travado_nao_repete_o_turbo_depois_de_2_h()
    {
        var r = TurboSemBaixar();
        for (var m = 34; m <= 240; m++)
        {
            r.Evaluate(Ctx(At(16).AddMinutes(m), 30, Snap(ambient: 26)));
            Assert.NotEqual(ConfortoFase.Turbo, r.State.Fase);
        }
    }

    /// <summary>Turbo desde 14:02, com o aparelho já em turbo na leitura de 14:03 em diante.</summary>
    private static ConfortoRule EmTurboAte(int minuto, ConfortoConfig? cfg = null)
    {
        var r = new ConfortoRule(cfg ?? new ConfortoConfig(Dev));
        r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 27)));
        r.Evaluate(Ctx(At(14, 2), 30, Snap(on: false, ambient: 27)));
        for (var m = 3; m <= minuto; m++) r.Evaluate(Ctx(At(14, m), 30, Snap(fan: FanSpeed.Turbo, ambient: 27)));
        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);
        return r;
    }

    private static ConfortoRule Reaberto(ConfortoRule antes)
    {
        var r = new ConfortoRule(antes.Cfg);
        r.LoadState(antes.SaveState());
        return r;
    }

    [Fact]
    public void Sem_leitura_de_dentro_o_turbo_respeita_o_limite()
    {
        var r = EmTurboAte(10);
        RuleOutput o = new();
        for (var m = 11; m <= 31; m++) o = r.Evaluate(Ctx(At(14, m), 30, Snap(fan: FanSpeed.Turbo, ambient: null)));
        Assert.Contains(new SetFan(FanSpeed.Turbo), o.Claims[Dev]);

        for (var m = 32; m <= 110; m++)
        {
            o = r.Evaluate(Ctx(At(14).AddMinutes(m), 30, Snap(fan: m < 34 ? FanSpeed.Turbo : FanSpeed.Auto, ambient: null)));
            Assert.Contains(new SetFan(FanSpeed.Auto), o.Claims[Dev]);
        }
        Assert.True(r.State.TurboEsgotado);
    }

    [Fact]
    public void Sem_rede_e_depois_sem_leitura_de_dentro_o_turbo_respeita_o_limite()
    {
        var r = EmTurboAte(10);
        for (var m = 14; m <= 18; m++) r.Evaluate(Ctx(At(14, m), 30, Snap(fan: FanSpeed.Turbo, ambient: 27), readAt: At(14, 10)) with { Blocked = _ => true });

        for (var m = 19; m <= 31; m++) Assert.Empty(r.Evaluate(Ctx(At(14, m), 30, Snap(fan: FanSpeed.Turbo, ambient: null))).Claims);

        Assert.Equal([new SetFan(FanSpeed.Auto)], r.Evaluate(Ctx(At(14, 32), 30, Snap(fan: FanSpeed.Turbo, ambient: null))).Claims[Dev]);
    }

    [Fact]
    public void Estado_antigo_com_turbo_aberto_nao_conta_as_horas_fechado()
    {
        var antes = EmTurboAte(12);
        antes.State.TurboNoAr = false;
        var r = Reaberto(antes);

        r.Evaluate(Ctx(At(17), 30, Snap(fan: FanSpeed.Auto, ambient: null)));

        Assert.Equal(0, r.TurboUsado(At(17)).TotalMinutes, 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Turbo_seu_depois_da_devolucao_nao_conta_nem_e_desfeito_procurando_o_termometro(bool devolvido)
    {
        var antes = EmTurboAte(12);
        if (devolvido) new RuleEngine([antes]).RecordSent(Dev, [new SetFan(FanSpeed.Auto)], At(14, 12));
        var r = Reaberto(antes);

        var o = r.Evaluate(Ctx(At(15), 30, Snap(fan: FanSpeed.Turbo, ambient: 27) with { RoomFalta = RoomFalta.Procurando }));

        Assert.Equal(devolvido ? 10 : 58, r.TurboUsado(At(15)).TotalMinutes, 0);
        Assert.Equal(!devolvido, o.Claims.ContainsKey(Dev));
    }

    [Fact]
    public void App_que_caiu_no_turbo_conta_o_tempo_em_que_ficou_fechado()
    {
        var r = Reaberto(EmTurboAte(20));

        r.Evaluate(Ctx(At(14, 50), 30, Snap(fan: FanSpeed.Turbo, ambient: 27)));

        Assert.Equal(48, r.TurboUsado(At(14, 50)).TotalMinutes, 0);
        for (var m = 51; m <= 165; m++)
        {
            r.Evaluate(Ctx(At(14).AddMinutes(m), 30, Snap(fan: FanSpeed.Auto, ambient: 27)));
            Assert.True(r.State.Fase != ConfortoFase.Turbo || m >= 150, $"turbo no minuto {m}");
        }
    }

    [Fact]
    public void App_que_caiu_no_turbo_conta_o_tempo_mesmo_se_a_primeira_leitura_vier_bloqueada()
    {
        var r = Reaberto(EmTurboAte(20));
        r.Evaluate(Ctx(At(14, 49), 30, Snap(fan: FanSpeed.Turbo, ambient: 27), readAt: At(14, 20)) with { Blocked = _ => true });

        r.Evaluate(Ctx(At(14, 50), 30, Snap(fan: FanSpeed.Turbo, ambient: 27)));

        Assert.Equal(48, r.TurboUsado(At(14, 50)).TotalMinutes, 0);
    }

    [Fact]
    public void App_fechado_com_o_turbo_desfeito_nao_conta_o_tempo_fechado()
    {
        var r = Reaberto(EmTurboAte(12));

        r.Evaluate(Ctx(At(15), 30, Snap(fan: FanSpeed.Auto, ambient: 27) with { RoomFalta = RoomFalta.Procurando }));
        r.Evaluate(Ctx(At(15, 1), 30, Snap(fan: FanSpeed.Auto, ambient: 27)));

        Assert.Equal(10, r.TurboUsado(At(15, 1)).TotalMinutes, 0);
    }

    [Fact]
    public void App_reaberto_com_voce_longe_e_o_turbo_desfeito_nao_conta_o_tempo_fechado()
    {
        var r = Reaberto(EmTurboAte(12));

        r.Evaluate(Ctx(At(15), 30, Snap(fan: FanSpeed.Auto, ambient: 27), TelaBloqueada));

        Assert.Equal(10, r.TurboUsado(At(15)).TotalMinutes, 0);
    }

    [Fact]
    public void Turbo_posto_por_voce_depois_nao_entra_na_conta_da_regra()
    {
        var r = EmTurboAte(12);
        r.Evaluate(Ctx(At(14, 13), 30, Snap(fan: FanSpeed.Turbo, ambient: 24)));
        r.Evaluate(Ctx(At(14, 14), 30, Snap(ambient: 24)));

        r.Evaluate(Ctx(At(14, 50), 30, Snap(fan: FanSpeed.Turbo, ambient: 24)) with { Blocked = _ => true });

        Assert.Equal(11, r.TurboUsado(At(14, 50)).TotalMinutes, 0);
    }

    [Fact]
    public void Procurando_o_termometro_o_turbo_respeita_o_limite()
    {
        var r = Reaberto(EmTurboAte(28));
        var procurando = Snap(fan: FanSpeed.Turbo, ambient: 27) with { RoomFalta = RoomFalta.Procurando };
        for (var m = 29; m <= 31; m++) Assert.Empty(r.Evaluate(Ctx(At(14, m), 30, procurando)).Claims);

        var o = r.Evaluate(Ctx(At(14, 32), 30, procurando));

        Assert.Equal([new SetFan(FanSpeed.Auto)], o.Claims[Dev]);
        Assert.Empty(r.Evaluate(Ctx(At(14, 34), 30, procurando with { Fan = FanSpeed.Auto })).Claims);
    }

    [Fact]
    public void Limite_de_5_min_tambem_liga_o_turbo_e_por_5_min()
    {
        var r = EmTurboAte(6, new ConfortoConfig(Dev, MaxTurboMin: 5));

        r.Evaluate(Ctx(At(14, 7), 30, Snap(fan: FanSpeed.Turbo, ambient: 27)));

        Assert.Equal(ConfortoFase.Manter, r.State.Fase);
    }

    [Fact]
    public void Leitura_que_muda_tira_a_suspeita_do_sensor()
    {
        var r = TurboSemBaixar();

        r.Evaluate(Ctx(At(16, 40), 30, Snap(ambient: 25)));

        Assert.Null(r.State.SensorParadoEm);
    }

    private static readonly PresenceState TelaBloqueada = new(true, TimeSpan.FromMinutes(5), Locked: true);

    /// <summary>Turbo desde 16:02 e a tela bloqueada de 16:08 a 16:09.</summary>
    private static ConfortoRule TurboComSaidaCurta()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(16), 30, Snap(on: false, ambient: 26)));
        r.Evaluate(Ctx(At(16, 2), 30, Snap(on: false, ambient: 26)));
        r.Evaluate(Ctx(At(16, 5), 30, Snap(fan: FanSpeed.Turbo, ambient: 26)));
        Assert.Contains(new SetFan(FanSpeed.Auto), r.Evaluate(Ctx(At(16, 8), 30, Snap(fan: FanSpeed.Turbo, ambient: 26), TelaBloqueada)).Claims[Dev]);
        r.Evaluate(Ctx(At(16, 9), 30, Snap(ambient: 26), TelaBloqueada));
        return r;
    }

    [Fact]
    public void Volta_rapida_ao_pc_retoma_o_turbo_sem_refazer_o_economico()
    {
        var r = TurboComSaidaCurta();

        var o = r.Evaluate(Ctx(At(16, 10), 30, Snap(ambient: 26)));

        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);
        Assert.Contains(new SetFan(FanSpeed.Turbo), o.Claims[Dev]);
        Assert.DoesNotContain(new SetEnergySaving(true), o.Claims[Dev]);
    }

    [Fact]
    public void Leitura_velha_durante_a_saida_curta_nao_perde_a_fase()
    {
        var r = TurboComSaidaCurta();
        r.Evaluate(Ctx(At(16, 9).AddSeconds(30), 30, Snap(ambient: 26), TelaBloqueada) with { Blocked = _ => true });

        var o = r.Evaluate(Ctx(At(16, 10), 30, Snap(ambient: 26)));

        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);
        Assert.DoesNotContain(new SetEnergySaving(true), o.Claims[Dev]);
    }

    [Fact]
    public void Leituras_durante_o_bloqueio_na_saida_curta_contam_ao_voltar()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(16), 30, Snap(on: false, ambient: 25)));
        for (var m = 1; m <= 3; m++) r.Evaluate(Ctx(At(16, m), 30, Snap(on: false, ambient: 25), TelaBloqueada));
        for (var m = 4; m <= 7; m++) r.Evaluate(Ctx(At(16, m), 30, Snap(on: false, ambient: 23), TelaBloqueada) with { Blocked = _ => true });

        var o = r.Evaluate(Ctx(At(16, 8), 30, Snap(on: false, ambient: 25)));

        Assert.False(o.Claims.TryGetValue(Dev, out var c) && c.Contains(new Power(true)));
    }

    [Fact]
    public void Bloqueio_com_voce_no_pc_continua_recomecando_as_fases()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(16), 30, Snap(on: false, ambient: 26)));
        r.Evaluate(Ctx(At(16, 2), 30, Snap(on: false, ambient: 26)));
        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);

        r.Evaluate(Ctx(At(16, 3), 30, Snap(fan: FanSpeed.Turbo, ambient: 26)) with { Blocked = _ => true });

        Assert.Equal(ConfortoFase.Parado, r.State.Fase);
    }

    [Fact]
    public void Turbo_picado_por_saidas_curtas_tambem_marca_o_sensor_parado()
    {
        var r = TurboComSaidaCurta();
        for (var m = 10; m <= 40; m += 5) r.Evaluate(Ctx(At(16, m), 30, Snap(fan: FanSpeed.Turbo, ambient: 26)));

        Assert.Equal(26, r.State.SensorParadoEm);
        Assert.True(r.State.TurboEsgotado);
        Assert.NotEqual(ConfortoFase.Turbo, r.State.Fase);
    }

    [Fact]
    public void Saida_longa_do_pc_recomeca_as_fases()
    {
        var r = TurboComSaidaCurta();
        for (var m = 12; m <= 24; m += 3) r.Evaluate(Ctx(At(16, m), 30, Snap(ambient: 26), TelaBloqueada with { AwayFor = TimeSpan.FromMinutes(m - 3) }));

        r.Evaluate(Ctx(At(16, 25), 30, Snap(ambient: 26)));

        Assert.NotEqual(ConfortoFase.Turbo, r.State.Fase);
    }

    [Fact]
    public void Calor_que_sobe_durante_a_saida_curta_conta_ao_voltar()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(14), 30, Snap(ambient: 24)));
        Assert.Equal(ConfortoFase.Manter, r.State.Fase);
        for (var m = 1; m <= 8; m++) r.Evaluate(Ctx(At(14, m), 30, Snap(ambient: 26), TelaBloqueada));

        r.Evaluate(Ctx(At(14, 9), 30, Snap(ambient: 26)));

        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);
    }

    [Fact]
    public void Leitura_que_caiu_entre_turbos_separados_nao_marca_o_sensor()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(16), 30, Snap(on: false, ambient: 27)));
        r.Evaluate(Ctx(At(16, 2), 30, Snap(on: false, ambient: 27)));
        r.Evaluate(Ctx(At(16, 7), 30, Snap(fan: FanSpeed.Turbo, ambient: 27)));
        for (var m = 8; m <= 26; m += 3) r.Evaluate(Ctx(At(16, m), 30, Snap(ambient: 26), TelaBloqueada with { AwayFor = TimeSpan.FromMinutes(m - 3) }));
        for (var m = 27; m <= 70; m += 3) r.Evaluate(Ctx(At(16).AddMinutes(m), 30, Snap(fan: FanSpeed.Turbo, ambient: 26)));

        Assert.Null(r.State.SensorParadoEm);
    }

    private static ConfortoRule Ventilando()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(14), 30, Snap(ambient: 24)));
        r.Evaluate(Ctx(At(14, 1), 30, Snap(ambient: 23)));
        r.Evaluate(Ctx(At(14, 11), 30, Snap(ambient: 23)));
        Assert.Equal(ConfortoFase.Ventilar, r.State.Fase);
        return r;
    }

    [Fact]
    public void Dois_graus_acima_da_maxima_volta_ao_frio_em_2_min_e_diz_ate_quando_espera()
    {
        var r = Ventilando();
        r.Evaluate(Ctx(At(14, 15), 30, Snap(mode: AcMode.FanOnly, ambient: 26)));

        var esperando = r.Evaluate(Ctx(At(14, 16), 30, Snap(mode: AcMode.FanOnly, ambient: 26)));
        Assert.Equal(ConfortoFase.Ventilar, r.State.Fase);
        Assert.Equal("Dentro está 26 °C, acima de 24 °C desde 14:15. Se continuar até 14:17, volta a esfriar.", esperando.Status!.Detail);

        var frio = r.Evaluate(Ctx(At(14, 17), 30, Snap(mode: AcMode.FanOnly, ambient: 26)));
        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);
        Assert.Contains(new SetMode(AcMode.Cool), frio.Claims[Dev]);
    }

    [Fact]
    public void Um_grau_acima_da_maxima_ainda_espera_5_min()
    {
        var r = Ventilando();
        r.Evaluate(Ctx(At(14, 15), 30, Snap(mode: AcMode.FanOnly, ambient: 25)));

        r.Evaluate(Ctx(At(14, 17), 30, Snap(mode: AcMode.FanOnly, ambient: 25)));
        Assert.Equal(ConfortoFase.Ventilar, r.State.Fase);
        r.Evaluate(Ctx(At(14, 20), 30, Snap(mode: AcMode.FanOnly, ambient: 25)));
        Assert.Equal(ConfortoFase.Manter, r.State.Fase);
    }

    [Fact]
    public void Na_minima_por_10_min_so_ventila_e_volta_ao_frio_acima_da_maxima()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(14), 30, Snap(ambient: 24)));
        r.Evaluate(Ctx(At(14, 1), 30, Snap(ambient: 23)));
        Assert.Equal(ConfortoFase.Manter, r.State.Fase);

        var ventilar = r.Evaluate(Ctx(At(14, 11), 30, Snap(ambient: 23)));
        Assert.Equal([new Power(true), new SetMode(AcMode.FanOnly), new SetFan(FanSpeed.Low)], ventilar.Claims[Dev]);

        r.Evaluate(Ctx(At(14, 20), 30, Snap(mode: AcMode.FanOnly, ambient: 24)));
        Assert.Equal(ConfortoFase.Ventilar, r.State.Fase);
        r.Evaluate(Ctx(At(14, 28), 30, Snap(mode: AcMode.FanOnly, ambient: 25)));
        var frio = r.Evaluate(Ctx(At(14, 33), 30, Snap(mode: AcMode.FanOnly, ambient: 25)));
        Assert.Equal(Manter, frio.Claims[Dev]);
    }

    [Fact]
    public void Sem_ventilar_desliga_quando_dentro_ja_esta_na_minima()
    {
        var o = Rule(new ConfortoConfig(Dev, FanAtMin: false)).Evaluate(Ctx(At(14), 30, Snap(on: true, ambient: 23)));

        Assert.Equal([new Power(false)], o.Claims[Dev]);
    }

    [Fact]
    public void Nunca_aquece_por_padrao()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(7), 15, Snap(on: false, ambient: 21)));

        Assert.Empty(r.Evaluate(Ctx(At(7, 10), 15, Snap(on: false, ambient: 21))).Claims);
    }

    [Fact]
    public void Com_aquecer_ligado_aquece_ate_a_minima()
    {
        var r = Rule(new ConfortoConfig(Dev, AllowHeat: true));
        r.Evaluate(Ctx(At(7), 15, Snap(on: false, ambient: 21)));

        var o = r.Evaluate(Ctx(At(7, 5), 15, Snap(on: false, ambient: 21)));

        Assert.Contains(new SetMode(AcMode.Heat), o.Claims[Dev]);
        Assert.Contains(new SetTarget(23), o.Claims[Dev]);
    }

    [Fact]
    public void Previsao_de_calor_nao_liga_o_ar_com_dentro_na_faixa()
    {
        var clima = new WeatherSnapshot(34, 39, 60, [new HourlyPoint(At(15), 36, 41)], At(12));
        var r = Rule();
        for (var m = 0; m < 60; m += 5)
            Assert.Empty(r.Evaluate(Ctx(At(14, m), null, Snap(on: false, ambient: 24), weather: clima)).Claims);
    }

    [Fact]
    public void Com_ninguem_no_pc_nao_liga_e_recomeca_na_volta()
    {
        var r = Rule();
        var longe = new PresenceState(true, TimeSpan.FromMinutes(10), Locked: true);

        Assert.Empty(r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 27), longe)).Claims);
        Assert.Empty(r.Evaluate(Ctx(At(14, 10), 30, Snap(on: false, ambient: 27), longe)).Claims);
        Assert.Equal(ConfortoFase.Parado, r.State.Fase);
    }

    [Fact]
    public void Avisa_quando_a_sensacao_la_fora_esta_mais_fresca_com_carencia()
    {
        var r = Rule();

        var avisos = new List<DateTimeOffset>();
        for (var t = At(18); t <= At(21); t = t.AddMinutes(5))
            if (r.Evaluate(Ctx(t, 20, Snap(ambient: 25))).Notifications.Count > 0) avisos.Add(t);

        Assert.Equal([At(18), At(21)], avisos);
    }

    [Fact]
    public void Ajuste_manual_recomeca_a_avaliacao()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 27)));
        r.Evaluate(Ctx(At(14, 5), 30, Snap(on: false, ambient: 27)));
        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);

        r.OnManualChange(Dev);

        Assert.Equal(ConfortoFase.Parado, r.State.Fase);
    }

    [Fact]
    public void Estado_sobrevive_a_reinicio()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(14), 30, Snap(ambient: 24)));
        var novo = Rule();
        novo.LoadState(r.SaveState());

        Assert.Equal(ConfortoFase.Manter, novo.State.Fase);
    }

    [Fact]
    public void Leitura_parada_nao_confirma_a_subida()
    {
        // Leitura a cada 5 min ou leitura que falhou: o mesmo 25 °C não pode valer como 5 min acima.
        var r = Rule();
        r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 25), readAt: At(14)));

        Assert.Empty(r.Evaluate(Ctx(At(14, 6), 30, Snap(on: false, ambient: 25), readAt: At(14))).Claims);
        Assert.Equal(Manter, r.Evaluate(Ctx(At(14, 7), 30, Snap(on: false, ambient: 25))).Claims[Dev]);
    }

    private static PresenceState SemUso(int min) => new(true, TimeSpan.FromMinutes(min));

    /// <summary>Turbo no ar desde 14:05.</summary>
    private static ConfortoRule EmTurbo()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 26)));
        r.Evaluate(Ctx(At(14, 5), 30, Snap(on: false, ambient: 26)));
        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);
        return r;
    }

    [Fact]
    public void Sem_uso_do_pc_o_turbo_segue_ate_15_min_e_depois_devolve_o_ar()
    {
        var r = EmTurbo();
        for (var semUso = 5; semUso <= 15; semUso++)
            Assert.Contains(new SetFan(FanSpeed.Turbo),
                r.Evaluate(Ctx(At(14, semUso + 5), 30, Snap(fan: FanSpeed.Turbo, ambient: 26), SemUso(semUso))).Claims[Dev]);

        var o = r.Evaluate(Ctx(At(14, 21), 30, Snap(fan: FanSpeed.Turbo, ambient: 26), SemUso(16)));

        Assert.Contains(new SetFan(FanSpeed.Auto), o.Claims[Dev]);
        Assert.InRange(r.TurboUsado(At(14, 21)).TotalMinutes, 15, 17);
    }

    [Fact]
    public void Sem_uso_do_pc_o_turbo_ainda_para_na_maxima()
    {
        var r = EmTurbo();

        var o = r.Evaluate(Ctx(At(14, 12), 30, Snap(fan: FanSpeed.Turbo, ambient: 24), SemUso(7)));
        Assert.Contains(new SetFan(FanSpeed.Auto), o.Claims[Dev]);

        r.Evaluate(Ctx(At(14, 13), 30, Snap(fan: FanSpeed.Auto, ambient: 26), SemUso(8)));
        Assert.NotEqual(ConfortoFase.Turbo, r.State.Fase);
    }

    [Fact]
    public void Sem_uso_do_pc_o_turbo_respeita_o_limite_de_tempo()
    {
        var r = Rule(new ConfortoConfig(Dev) { MaxTurboMin = 10 });
        r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 26)));
        r.Evaluate(Ctx(At(14, 5), 30, Snap(on: false, ambient: 26)));
        r.Evaluate(Ctx(At(14, 10), 30, Snap(fan: FanSpeed.Turbo, ambient: 26), SemUso(5)));

        var o = r.Evaluate(Ctx(At(14, 16), 30, Snap(fan: FanSpeed.Turbo, ambient: 26), SemUso(11)));

        Assert.Contains(new SetFan(FanSpeed.Auto), o.Claims[Dev]);
        Assert.True(r.State.TurboEsgotado);
    }

    [Fact]
    public void Sem_uso_do_pc_o_turbo_nao_religa_o_ar_desligado()
    {
        var r = EmTurbo();

        Assert.Empty(r.Evaluate(Ctx(At(14, 10), 30, Snap(on: false, ambient: 26), SemUso(5))).Claims);
    }

    [Fact]
    public void Sem_uso_do_pc_o_turbo_nao_comeca()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(14), 30, Snap(ambient: 24)));
        for (var m = 1; m <= 10; m++)
            Assert.Empty(r.Evaluate(Ctx(At(14, m), 30, Snap(fan: FanSpeed.Auto, target: 24, ambient: 27), SemUso(m + 4))).Claims);
    }

    [Fact]
    public void Turbo_de_antes_do_app_fechar_nao_segue_nem_recomeca_sem_uso_do_pc()
    {
        var r = Reaberto(EmTurbo());

        for (var s = 0; s <= 60; s += 5)
        {
            var o = r.Evaluate(Ctx(At(14, 17).AddSeconds(s), 30, Snap(fan: FanSpeed.Turbo, ambient: 26), SemUso(6)));
            Assert.Contains(new SetFan(FanSpeed.Auto), o.Claims[Dev]);
            Assert.DoesNotContain(new SetMode(AcMode.Cool), o.Claims[Dev]);
        }
    }

    [Fact]
    public void Ar_passado_para_ventilar_em_turbo_nao_volta_ao_frio_sem_uso_do_pc()
    {
        var r = EmTurbo();

        var o = r.Evaluate(Ctx(At(14, 10), 30, Snap(mode: AcMode.FanOnly, fan: FanSpeed.Turbo, ambient: 26), SemUso(5)));

        Assert.DoesNotContain(new SetMode(AcMode.Cool), o.Claims[Dev]);
    }

    [Fact]
    public void Turbo_ja_devolvido_nao_recomeca_sem_uso_do_pc()
    {
        var r = EmTurbo();
        r.Evaluate(Ctx(At(14, 10), 30, Snap(fan: FanSpeed.Turbo, ambient: 26), TelaBloqueada));
        r.TurboDevolvido(At(14, 10));

        foreach (var fan in new[] { FanSpeed.Turbo, FanSpeed.Auto, FanSpeed.Auto })
        {
            var o = r.Evaluate(Ctx(At(14, 11), 30, Snap(fan: fan, ambient: 26), SemUso(6)));
            Assert.False(o.Claims.TryGetValue(Dev, out var c) && c.Contains(new SetFan(FanSpeed.Turbo)));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Sem_uso_do_pc_o_fim_do_turbo_nao_aquece_nem_so_ventila(bool aquecer)
    {
        var r = Rule(new ConfortoConfig(Dev) { AllowHeat = aquecer });
        r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 26)));
        r.Evaluate(Ctx(At(14, 5), 30, Snap(on: false, ambient: 26)));

        var o = r.Evaluate(Ctx(At(14, 12), 30, Snap(fan: FanSpeed.Turbo, ambient: 22), SemUso(7)));

        Assert.Contains(new SetMode(AcMode.Cool), o.Claims[Dev]);
        Assert.Contains(new SetFan(FanSpeed.Auto), o.Claims[Dev]);
    }

    [Fact]
    public void Leitura_velha_sem_uso_do_pc_nao_encerra_o_turbo()
    {
        var r = EmTurbo();
        r.Evaluate(Ctx(At(14, 10), 30, Snap(fan: FanSpeed.Turbo, ambient: 26), SemUso(5)));
        r.Evaluate(Ctx(At(14, 14), 30, Snap(fan: FanSpeed.Turbo, ambient: 26), SemUso(9), readAt: At(14, 10)) with { Blocked = _ => true });

        var o = r.Evaluate(Ctx(At(14, 15), 30, Snap(fan: FanSpeed.Turbo, ambient: 26), SemUso(10)));

        Assert.Contains(new SetFan(FanSpeed.Turbo), o.Claims[Dev]);
        Assert.InRange(r.TurboUsado(At(14, 15)).TotalMinutes, 9, 10);
    }

    [Fact]
    public void Turbo_a_espera_do_compressor_nao_comeca_sem_uso_do_pc()
    {
        var r = EmTurbo();
        r.State.ProtegeAte = At(14, 11);

        var o = r.Evaluate(Ctx(At(14, 10), 30, Snap(mode: AcMode.FanOnly, ambient: 26), SemUso(5)));

        Assert.False(o.Claims.TryGetValue(Dev, out var c) && c.Contains(new SetFan(FanSpeed.Turbo)));
    }

    [Fact]
    public void Tela_bloqueada_no_turbo_tira_a_ventilacao_do_turbo()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 26)));
        r.Evaluate(Ctx(At(14, 5), 30, Snap(on: false, ambient: 26)));
        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);

        var longe = new PresenceState(true, TimeSpan.FromMinutes(5), Locked: true);
        var saindo = r.Evaluate(Ctx(At(14, 10), 30, Snap(fan: FanSpeed.Turbo, ambient: 25), longe));
        Assert.Equal([new SetFan(FanSpeed.Auto)], saindo.Claims[Dev]);

        Assert.Empty(r.Evaluate(Ctx(At(14, 11), 30, Snap(fan: FanSpeed.Auto, ambient: 25), longe)).Claims);
    }

    [Fact]
    public void Nao_troca_o_aquecimento_que_voce_ligou()
    {
        var r = Rule();

        Assert.Empty(r.Evaluate(Ctx(At(7), 15, Snap(mode: AcMode.Heat, ambient: 21))).Claims);
        Assert.Empty(r.Evaluate(Ctx(At(7, 20), 15, Snap(mode: AcMode.Heat, ambient: 25))).Claims);
    }

    [Fact]
    public void Bloqueado_nao_avanca_nem_avisa()
    {
        var r = Rule();
        RuleContext Pausado(DateTimeOffset t) => Ctx(t, 30, Snap(on: false, ambient: 25)) with { Blocked = _ => true };

        Assert.Empty(r.Evaluate(Pausado(At(14))).Notifications);
        Assert.Empty(r.Evaluate(Pausado(At(14, 10))).Notifications);
        Assert.Equal(ConfortoFase.Parado, r.State.Fase);

        // Fim do bloqueio: recomeça a confirmação em vez de ligar na hora.
        Assert.Empty(r.Evaluate(Ctx(At(14, 11), 30, Snap(on: false, ambient: 25))).Claims);
    }

    [Fact]
    public void Parado_fica_de_olho_sem_comandar()
    {
        var o = Rule().Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 24)));

        Assert.Empty(o.Claims);
        var (st, espera) = o.Observed[Dev];
        Assert.False(espera);
        Assert.Equal("Conforto de olho", st.Title);
        Assert.Equal("Dentro está 24 °C, na faixa. Liga se passar de 24 °C por 5 min.", st.Detail);
    }

    [Fact]
    public void Ausente_ou_aquecendo_fica_em_espera()
    {
        var longe = Rule().Evaluate(Ctx(At(14), 30, Snap(on: false), new PresenceState(true, TimeSpan.FromMinutes(6))));
        Assert.True(longe.Observed[Dev].Waiting);
        Assert.Equal("Você está longe do PC. Volta a agir quando você voltar.", longe.Observed[Dev].Status.Detail);

        var quente = Rule().Evaluate(Ctx(At(7), 15, Snap(mode: AcMode.Heat, ambient: 21)));
        Assert.True(quente.Observed[Dev].Waiting);
    }

    [Fact]
    public void Fase_salva_com_o_ar_desligado_nao_religa_o_ar()
    {
        // 16/10 08:42: a fase "manter" de ontem voltou do disco com o ar desligado e dentro a 22 °C.
        var r = Rule();
        r.LoadState(System.Text.Json.JsonSerializer.Serialize(new ConfortoState { Fase = ConfortoFase.Manter, UltimaLeitura = At(8, 41, day: 16) }));

        var o = r.Evaluate(Ctx(At(8, 42, day: 16), 20, Snap(on: false, ambient: 22)));

        Assert.Empty(o.Claims);
        Assert.Equal(ConfortoFase.Parado, r.State.Fase);
    }

    [Fact]
    public void Lacuna_sem_leitura_recomeca_e_exige_nova_confirmacao()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(18), 30, Snap(on: false, ambient: 25)));
        r.Evaluate(Ctx(At(18, 4), 30, Snap(on: false, ambient: 25)));

        var manha = r.Evaluate(Ctx(At(6, day: 15), 30, Snap(on: false, ambient: 25)));
        Assert.Empty(manha.Claims);
        Assert.Contains(manha.Traces, t => t.Text.StartsWith("recomeça:"));

        Assert.Equal(Manter, r.Evaluate(Ctx(At(6, 5, day: 15), 30, Snap(on: false, ambient: 25))).Claims[Dev]);
    }

    [Fact]
    public void Turbo_que_termina_com_dentro_na_minima_vai_para_o_piso()
    {
        var r = Rule();
        r.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 26)));
        r.Evaluate(Ctx(At(14, 2), 30, Snap(on: false, ambient: 26)));
        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);

        var o = r.Evaluate(Ctx(At(14, 9), 30, Snap(fan: FanSpeed.Turbo, ambient: 23)));

        Assert.Equal(ConfortoFase.Ventilar, r.State.Fase);
        Assert.Contains(new SetMode(AcMode.FanOnly), o.Claims[Dev]);
    }

    [Fact]
    public void Ja_ventilando_na_faixa_segue_ventilando_ao_assumir()
    {
        var o = Rule().Evaluate(Ctx(At(9), 20, Snap(mode: AcMode.FanOnly, ambient: 24)));

        Assert.DoesNotContain(new SetMode(AcMode.Cool), o.Claims[Dev]);
        Assert.Contains(new SetMode(AcMode.FanOnly), o.Claims[Dev]);
    }
}

public class AusenteTests
{
    private static PresenceState Longe(int min) => new(true, TimeSpan.FromMinutes(min));
    private static PresenceState Bloqueado(int min) => new(true, TimeSpan.FromMinutes(min), Locked: true);
    private static SaiDoPcRule Restaurando() => new(new SaiDoPcConfig(Dev, RestoreOnReturn: true));

    [Fact]
    public void Ausencia_curta_sem_bloqueio_nao_mexe()
    {
        var r = new SaiDoPcRule(new SaiDoPcConfig(Dev));
        Assert.Empty(r.Evaluate(Ctx(At(14), 30, Snap(), Longe(19))).Claims);
    }

    [Fact]
    public void Tela_bloqueada_desliga_na_hora()
    {
        var r = new SaiDoPcRule(new SaiDoPcConfig(Dev));

        var o = r.Evaluate(Ctx(At(14), 30, Snap(), Bloqueado(0)));

        Assert.Equal([new Power(false)], o.Claims[Dev]);
        Assert.Equal("Tela bloqueada: ar desligado. Quando você voltar, as regras ativas decidem se ele liga.", o.Status!.Detail);
    }

    [Fact]
    public void Tela_bloqueada_com_carencia_espera_antes_de_desligar()
    {
        var r = new SaiDoPcRule(new SaiDoPcConfig(Dev, OffOnLockMin: 3));

        Assert.Empty(r.Evaluate(Ctx(At(14), 30, Snap(), Bloqueado(2))).Claims);
        Assert.Equal([new Power(false)], r.Evaluate(Ctx(At(14, 1), 30, Snap(), Bloqueado(3))).Claims[Dev]);
    }

    [Fact]
    public void Bloqueio_desativado_segue_o_tempo_de_inatividade()
    {
        var r = new SaiDoPcRule(new SaiDoPcConfig(Dev, OffOnLock: false));

        Assert.Empty(r.Evaluate(Ctx(At(14), 30, Snap(), Bloqueado(5))).Claims);
    }

    [Fact]
    public void Na_volta_sem_restaurar_solta_o_aparelho_para_as_regras()
    {
        var r = new SaiDoPcRule(new SaiDoPcConfig(Dev));
        r.Evaluate(Ctx(At(14), 30, Snap(), Bloqueado(0)));

        var volta = r.Evaluate(Ctx(At(15), 30, Snap(on: false)));

        Assert.Empty(volta.Claims);
        Assert.Equal(SaidaEstagio.Presente, r.State.Estagio);
    }

    [Fact]
    public void Economia_em_frio_com_20_min_desliga_com_60_e_restaura_na_volta()
    {
        var r = Restaurando();
        var original = Snap(on: true, mode: AcMode.Cool, fan: FanSpeed.Low, target: 22);

        var eco = r.Evaluate(Ctx(At(14, 20), 30, original, Longe(20)) with { Devolucao = _ => [] });
        Assert.Equal([new Power(true), new SetMode(AcMode.Cool), new SetTarget(26)], eco.Claims[Dev]);

        var off = r.Evaluate(Ctx(At(15), 30, Snap(on: true, mode: AcMode.Cool, target: 26), Longe(60)));
        Assert.Equal([new Power(false)], off.Claims[Dev]);

        var volta = r.Evaluate(Ctx(At(15, 30), 30, Snap(on: false, mode: AcMode.Cool, target: 26)));
        Assert.Equal([new Power(true), new SetMode(AcMode.Cool), new SetFan(FanSpeed.Low), new SetTarget(22)], volta.Claims[Dev]);

        var restaurado = r.Evaluate(Ctx(At(15, 31), 30, original));
        Assert.Empty(restaurado.Claims);
        Assert.Single(restaurado.Notifications);
        Assert.Equal(SaidaEstagio.Presente, r.State.Estagio);
    }

    [Fact]
    public void Aquecendo_nao_alivia_e_desliga_no_tempo()
    {
        var r = new SaiDoPcRule(new SaiDoPcConfig(Dev));
        var quente = Snap(mode: AcMode.Heat, target: 23);

        Assert.Empty(r.Evaluate(Ctx(At(7, 20), 15, quente, Longe(20))).Claims);
        Assert.Equal([new Power(false)], r.Evaluate(Ctx(At(8), 15, quente, Longe(60))).Claims[Dev]);
    }

    [Fact]
    public void Restauracao_bloqueada_continua_pedida_ate_o_aparelho_voltar()
    {
        var r = Restaurando();
        r.Evaluate(Ctx(At(14, 20), 30, Snap(on: true, mode: AcMode.Cool, target: 22), Longe(20)));
        r.Evaluate(Ctx(At(15), 30, Snap(on: true, mode: AcMode.Cool, target: 26), Longe(60)));

        // Primeiro ciclo de volta: o motor pode ter bloqueado o pedido (pausa, outra regra, intervalo de 20 s).
        r.Evaluate(Ctx(At(15, 30), 30, Snap(on: false, mode: AcMode.Cool, target: 26)));
        var segundo = r.Evaluate(Ctx(At(15, 32), 30, Snap(on: false, mode: AcMode.Cool, target: 26)));
        Assert.Contains(new Power(true), segundo.Claims[Dev]);

        var desistiu = r.Evaluate(Ctx(At(15, 46), 30, Snap(on: false, mode: AcMode.Cool, target: 26)));
        Assert.Empty(desistiu.Claims);
        Assert.Equal(SaidaEstagio.Presente, r.State.Estagio);
    }

    [Fact]
    public void Restaurar_ventilar_nao_pede_temperatura_e_confirma()
    {
        var r = Restaurando();
        var ventilar = Snap(on: true, mode: AcMode.FanOnly, fan: FanSpeed.High, target: 22);
        r.Evaluate(Ctx(At(14, 20), 30, ventilar, Longe(20)));

        var volta = r.Evaluate(Ctx(At(15), 30, ventilar with { TargetC = 26 }));

        Assert.Empty(volta.Claims);
        Assert.Single(volta.Notifications);
    }

    [Fact]
    public void Aparelho_desligado_ao_sair_continua_desligado_na_volta()
    {
        var r = Restaurando();
        r.Evaluate(Ctx(At(14, 20), 30, Snap(on: false), Bloqueado(30)));

        var volta = r.Evaluate(Ctx(At(15), 30, Snap(on: false)));

        Assert.Empty(volta.Claims);
    }

    [Fact]
    public void Alivio_tira_do_turbo()
    {
        var r = new SaiDoPcRule(new SaiDoPcConfig(Dev));

        var o = r.Evaluate(Ctx(At(14), 30, Snap(fan: FanSpeed.Turbo), Longe(20)));

        Assert.Contains(new SetFan(FanSpeed.Auto), o.Claims[Dev]);
    }
}

public class TetoNaAusenciaTests
{
    private static PresenceState Longe(int min) => new(true, TimeSpan.FromMinutes(min));
    private static PresenceState Bloqueado(int min) => new(true, TimeSpan.FromMinutes(min), Locked: true);
    private static SaiDoPcRule Teto(bool restaura = false) => new(new SaiDoPcConfig(Dev, CoolWhenHot: true, RestoreOnReturn: restaura));
    private static DeviceSnapshot Parado(int dentro) => Snap(on: false, ambient: dentro);
    private static readonly DeviceCommand[] Esfriar =
        [new Power(true), new SetMode(AcMode.Cool), new SetFan(FanSpeed.Auto), new SetEnergySaving(false), new SetTarget(24)];

    /// <summary>Uma leitura por minuto, das 14:00 até <paramref name="min"/>; devolve a última avaliação.</summary>
    private static RuleOutput Minutos(SaiDoPcRule r, int min, DeviceSnapshot dev, IHistoryReader? historico = null)
    {
        var o = new RuleOutput();
        for (var m = 0; m <= min; m++) o = r.Evaluate(Ctx(At(14, m), 30, dev, Bloqueado(30 + m), historico));
        return o;
    }

    [Fact]
    public void Sala_acima_do_teto_com_tela_bloqueada_liga_em_frio_sem_o_economico()
    {
        var o = Minutos(Teto(), 3, Parado(28));

        Assert.Equal(Esfriar, o.Claims[Dev]);
        Assert.Single(o.Notifications);
    }

    private static SaiDoPcRule PorGpu() => new(new SaiDoPcConfig(Dev, CoolWhenHot: true, HotTargetC: 25, HotByGpu: true));

    private static RuleOutput ComGpu(SaiDoPcRule r, int de, int ate, DeviceSnapshot dev, bool? gpu)
    {
        var o = new RuleOutput();
        for (var m = de; m <= ate; m++) o = r.Evaluate(Ctx(At(14).AddMinutes(m), 30, dev, Bloqueado(30 + m), gpu: gpu));
        return o;
    }

    [Theory]
    [InlineData(true, 28, 25)]
    [InlineData(null, 28, 25)]
    [InlineData(false, 28, null)]
    [InlineData(false, 29, null)]
    [InlineData(false, 30, 27)]
    public void Teto_por_gpu_so_afrouxa_com_ela_ociosa(bool? gpu, int dentro, int? alvo)
    {
        var o = ComGpu(PorGpu(), 0, 9, Parado(dentro), gpu);

        if (alvo is { } a) Assert.Contains(new SetTarget(a), o.Claims[Dev]);
        else Assert.Empty(o.Claims);
    }

    [Fact]
    public void Sem_a_opcao_a_gpu_ociosa_nao_muda_o_teto() =>
        Assert.Contains(new SetTarget(24), ComGpu(Teto(), 0, 3, Parado(28), false).Claims[Dev]);

    [Fact]
    public void Gpu_que_entra_em_carga_espera_3_min_e_liga()
    {
        var r = PorGpu();
        Assert.Empty(ComGpu(r, 0, 20, Parado(28), false).Claims);

        Assert.Empty(ComGpu(r, 21, 23, Parado(28), true).Claims);
        var o = ComGpu(r, 24, 24, Parado(28), true);

        Assert.Contains(new Power(true), o.Claims[Dev]);
        Assert.Contains("passou de 27 °C, com a GPU em carga", o.Status!.Detail);
    }

    [Fact]
    public void Gpu_que_fica_ociosa_no_meio_encerra_no_alvo_mais_alto()
    {
        var r = PorGpu();
        ComGpu(r, 0, 3, Parado(28), true);
        Assert.Contains(new Power(true), ComGpu(r, 4, 20, Snap(ambient: 26), true).Claims[Dev]);

        Assert.Equal([new Power(false)], ComGpu(r, 21, 24, Snap(ambient: 26), false).Claims[Dev]);
    }

    [Fact]
    public void Gpu_que_fica_ociosa_no_meio_nao_muda_o_motivo_de_ter_ligado()
    {
        var r = PorGpu();
        ComGpu(r, 0, 3, Parado(28), true);

        var detalhe = ComGpu(r, 4, 6, Snap(ambient: 28), false).Status!.Detail;

        Assert.Contains("passou de 27 °C. Dentro está 28 °C; esfriando até 27 °C", detalhe);
    }

    [Fact]
    public void Acordar_sem_saber_da_gpu_espera_a_media_antes_de_ligar()
    {
        var r = PorGpu();
        // Sala quente desde antes de o PC suspender: a contagem do teto já estava cumprida.
        ComGpu(r, 0, 10, Parado(28), false);

        Assert.Empty(ComGpu(r, 11, 17, Parado(28), null).Claims);
        Assert.Empty(ComGpu(r, 18, 40, Parado(28), false).Claims);
        Assert.Empty(ComGpu(r, 41, 48, Parado(28), null).Claims);
        Assert.Contains(new Power(true), ComGpu(r, 49, 49, Parado(28), null).Claims[Dev]);
    }

    [Fact]
    public void Bloquear_com_a_gpu_ociosa_desliga_ate_o_teto_mais_alto()
    {
        Assert.Equal([new Power(false)], ComGpu(PorGpu(), 0, 0, Snap(ambient: 28), false).Claims[Dev]);
        Assert.Contains(new Power(true), ComGpu(PorGpu(), 0, 0, Snap(ambient: 28), true).Claims[Dev]);
    }

    [Fact]
    public void Configuracao_antiga_sem_os_campos_da_gpu_segue_igual()
    {
        var c = System.Text.Json.JsonSerializer.Deserialize<SaiDoPcConfig>("""{"DeviceId":"x","CoolWhenHot":true,"HotFromC":28,"HotTargetC":25}""")!;

        Assert.Equal((false, 28, 25, 29, 27), (c.HotByGpu, c.HotFromC, c.HotTargetC, c.HotIdleFromC, c.HotIdleTargetC));
    }

    [Fact]
    public void Acima_do_teto_por_menos_de_3_min_nao_liga() => Assert.Empty(Minutos(Teto(), 2, Parado(28)).Claims);

    [Fact]
    public void No_teto_exato_nao_liga() => Assert.Empty(Minutos(Teto(), 10, Parado(27)).Claims);

    [Fact]
    public void Desativado_por_padrao_nao_liga() =>
        Assert.Empty(Minutos(new SaiDoPcRule(new SaiDoPcConfig(Dev)), 10, Parado(34)).Claims);

    [Fact]
    public void Segue_esfriando_abaixo_do_teto_e_desliga_ao_chegar_ao_alvo()
    {
        var r = Teto();
        Minutos(r, 3, Parado(28));

        Assert.Equal(Esfriar, r.Evaluate(Ctx(At(15), 30, Snap(ambient: 25), Bloqueado(90))).Claims[Dev]);
        Assert.Equal([new Power(false)], Chegar(r, At(15, 30)).Claims[Dev]);
    }

    /// <summary>Três leituras no alvo, a partir de <paramref name="t"/>.</summary>
    private static RuleOutput Chegar(SaiDoPcRule r, DateTimeOffset t)
    {
        var o = new RuleOutput();
        for (var m = 0; m <= 2; m++) o = r.Evaluate(Ctx(t.AddMinutes(m), 30, Snap(ambient: 24), Bloqueado(120 + m)));
        return o;
    }

    [Fact]
    public void Leitura_isolada_no_alvo_nao_encerra_o_ciclo()
    {
        var r = Teto();
        Minutos(r, 3, Parado(28));
        r.Evaluate(Ctx(At(15), 30, Snap(ambient: 24), Bloqueado(90)));

        Assert.Equal(Esfriar, r.Evaluate(Ctx(At(15, 1), 30, Snap(ambient: 26), Bloqueado(91))).Claims[Dev]);
    }

    [Fact]
    public void Desligado_por_fora_abaixo_do_teto_so_religa_se_passar_dele()
    {
        // Janela aberta ou suspensão do PC desligam no meio do ciclo.
        var r = Teto();
        Minutos(r, 3, Parado(28));

        Assert.DoesNotContain(new Power(true), r.Evaluate(Ctx(At(15), 30, Parado(26), Bloqueado(90))).Claims[Dev]);
    }

    [Fact]
    public void Desligado_por_fora_acima_do_teto_espera_o_compressor()
    {
        var historico = new FakeHistory(new HistorySample(At(14, 10), true, true, AcMode.Cool, 28, 24),
            new HistorySample(At(14, 11), true, false, AcMode.Cool, 28, 24));
        var r = Teto();
        Minutos(r, 3, Parado(28));

        Assert.DoesNotContain(new Power(true), r.Evaluate(Ctx(At(14, 15), 30, Parado(28), Bloqueado(45), historico)).Claims[Dev]);
        Assert.Contains(new Power(true), r.Evaluate(Ctx(At(14, 16), 30, Parado(28), Bloqueado(46), historico)).Claims[Dev]);
    }

    [Fact]
    public void Sala_que_estaciona_acima_do_alvo_recebe_alvo_menor_e_desliga_em_2_h()
    {
        var r = Teto();
        Minutos(r, 3, Parado(28));
        RuleOutput Aos(int min) => r.Evaluate(Ctx(At(15).AddMinutes(min), 30, Snap(ambient: 25), Bloqueado(90 + min)));

        Assert.Contains(new SetTarget(24), Aos(0).Claims[Dev]);
        Assert.Contains(new SetTarget(23), Aos(30).Claims[Dev]);
        Assert.Contains(new SetTarget(21), Aos(119).Claims[Dev]);
        Assert.Equal([new Power(false)], Aos(120).Claims[Dev]);
    }

    [Fact]
    public void Suspenso_no_meio_e_ainda_sem_termometro_nao_religa_pela_medicao_antiga()
    {
        var r = Teto();
        Minutos(r, 3, Parado(28));

        var o = r.Evaluate(Ctx(At(20), 30, Parado(23) with { RoomFalta = RoomFalta.Procurando }, Bloqueado(400)));

        Assert.DoesNotContain(new Power(true), o.Claims[Dev]);
    }

    [Fact]
    public void Queda_de_conexao_nao_encerra_o_ciclo()
    {
        var r = Teto();
        Minutos(r, 3, Parado(28));
        for (var m = 0; m <= 2; m++) r.Evaluate(Ctx(At(14, 57 + m), 30, Snap(ambient: 26), Bloqueado(87 + m)));
        r.Evaluate(Ctx(At(15), 30, Snap(on: false, ambient: 26, connected: false), Bloqueado(90)));

        Assert.Equal(Esfriar, r.Evaluate(Ctx(At(15, 2), 30, Snap(ambient: 26), Bloqueado(92))).Claims[Dev]);
    }

    [Fact]
    public void Sala_ainda_acima_do_teto_nao_tem_prazo()
    {
        var r = Teto();
        Minutos(r, 3, Parado(34));

        Assert.Equal(Esfriar, r.Evaluate(Ctx(At(20), 30, Snap(ambient: 29), Bloqueado(400))).Claims[Dev]);
    }

    [Fact]
    public void Procurando_o_termometro_nao_liga_nem_encerra_pelo_sensor_do_ar()
    {
        var r = Teto();
        Assert.Empty(Minutos(r, 10, Parado(33) with { RoomFalta = RoomFalta.Procurando }).Claims);

        Minutos(r, 3, Parado(28));
        RuleOutput o = new();
        for (var m = 0; m <= 5; m++) o = r.Evaluate(Ctx(At(15, m), 30, Snap(ambient: 23) with { RoomFalta = RoomFalta.Procurando }, Bloqueado(90 + m)));
        Assert.Contains(new Power(true), o.Claims[Dev]);
        Assert.Empty(o.Claims[Dev].OfType<SetTarget>());
    }

    [Fact]
    public void Volta_a_ligar_se_a_sala_esquentar_de_novo()
    {
        var r = Teto();
        Minutos(r, 3, Parado(28));
        Chegar(r, At(15));

        RuleOutput o = new();
        for (var m = 0; m <= 3; m++) o = r.Evaluate(Ctx(At(16, m), 30, Parado(28), Bloqueado(150 + m)));

        Assert.Equal(Esfriar, o.Claims[Dev]);
    }

    [Fact]
    public void Compressor_desligado_ha_menos_de_5_min_espera()
    {
        // O aparelho leva minutos para aparecer desligado: a leitura das 14:01 ainda o mostrava ligado.
        var historico = new FakeHistory(new HistorySample(At(14, 1), true, true, AcMode.Cool, 28, 24),
            new HistorySample(At(14, 2), true, false, AcMode.Cool, 28, 24));
        var r = Teto();

        Assert.Empty(Minutos(r, 5, Parado(28), historico).Claims);
        Assert.Equal(Esfriar, r.Evaluate(Ctx(At(14, 7), 30, Parado(28), Bloqueado(37), historico)).Claims[Dev]);
    }

    [Fact]
    public void Bloquear_a_tela_com_a_sala_quente_nao_desliga_o_ar()
    {
        var o = Teto().Evaluate(Ctx(At(13, 6), 30, Snap(fan: FanSpeed.Turbo, target: 22, ambient: 31), Bloqueado(0)));

        Assert.Equal(Esfriar, o.Claims[Dev]);
    }

    [Fact]
    public void Bloquear_a_tela_abaixo_do_teto_desliga_como_antes() =>
        Assert.Equal([new Power(false)], Teto().Evaluate(Ctx(At(14), 30, Snap(ambient: 26), Bloqueado(0))).Claims[Dev]);

    [Fact]
    public void Ligado_e_parado_ha_pouco_no_PC_fica_com_o_Conforto() =>
        Assert.Empty(Teto().Evaluate(Ctx(At(14), 30, Snap(fan: FanSpeed.Turbo, ambient: 31), Longe(6))).Claims);

    [Fact]
    public void Ajuste_seu_durante_a_ausencia_vale_mais_que_o_teto()
    {
        var r = Teto();
        r.Evaluate(Ctx(At(13, 59), 30, Parado(28), Bloqueado(29)));
        r.OnManualChange(Dev);

        Assert.Empty(Minutos(r, 10, Parado(34)).Claims);
    }

    [Fact]
    public void Na_volta_solta_o_aparelho_para_o_Conforto()
    {
        var r = Teto();
        Minutos(r, 3, Parado(28));

        Assert.Empty(r.Evaluate(Ctx(At(15), 30, Snap(ambient: 26))).Claims);
        Assert.Equal(SaidaEstagio.Presente, r.State.Estagio);
    }

    [Fact]
    public void Com_restaurar_ligado_a_volta_devolve_o_ajuste_de_antes_da_saida()
    {
        var r = Teto(restaura: true);
        r.Evaluate(Ctx(At(14), 30, Snap(fan: FanSpeed.Low, target: 23, ambient: 31), Bloqueado(0)) with { Devolucao = _ => [] });

        var volta = r.Evaluate(Ctx(At(15), 30, Snap(fan: FanSpeed.Auto, target: 24, ambient: 26)));

        Assert.Contains(new SetTarget(23), volta.Claims[Dev]);
        Assert.Contains(new SetFan(FanSpeed.Low), volta.Claims[Dev]);
    }

    [Fact]
    public void Desativar_a_opcao_no_meio_desliga_o_ar()
    {
        var r = Teto();
        Minutos(r, 3, Parado(28));
        var sem = new SaiDoPcRule(new SaiDoPcConfig(Dev));
        sem.LoadState(r.SaveState());

        Assert.Equal([new Power(false)], sem.Evaluate(Ctx(At(14, 10), 30, Snap(ambient: 27), Bloqueado(40))).Claims[Dev]);
    }

    [Fact]
    public void Com_termometro_na_mesa_o_alvo_do_ar_fica_2_graus_abaixo()
    {
        // O ar mede mais frio que a mesa: com 24 °C nele, a mesa não chegaria a 24 °C e ele não desligaria.
        var mesa = Parado(28) with { Room = new(28, 55, 100, At(14)) };

        Assert.Contains(new SetTarget(22), Minutos(Teto(), 3, mesa).Claims[Dev]);
    }
}

public class JanelaAbertaTests
{
    private static FakeHistory Historico(params (int Min, int Amb)[] pontos) =>
        new([.. pontos.Select(p => new HistorySample(At(14).AddMinutes(p.Min), true, true, AcMode.Cool, p.Amb, 23))]);

    private static FakeHistory Subindo() => Historico((0, 23), (5, 23), (10, 23), (15, 23), (20, 24), (22, 25), (23, 25), (24, 25), (25, 25));

    [Fact]
    public void Dentro_subindo_2_graus_e_ficando_la_desliga_avisa_e_explica()
    {
        var r = new JanelaAbertaRule(new JanelaAbertaConfig(Dev));

        var o = r.Evaluate(Ctx(At(14, 25), 30, Snap(ambient: 25), history: Subindo()));

        Assert.Equal([new Power(false)], o.Claims[Dev]);
        Assert.Single(o.Notifications);
        Assert.Equal("Dentro subiu de 23 para 25 °C com o ar no frio: janela ou porta aberta? Ar desligado até 15:25 ou até você religar.", o.Status!.Detail);
    }

    [Fact]
    public void Salto_numa_leitura_so_nao_dispara()
    {
        // Caso real: 22 °C estável, uma leitura de 24 °C e volta a 23 °C no minuto seguinte.
        var h = Historico((0, 22), (10, 22), (20, 22), (24, 24));
        var r = new JanelaAbertaRule(new JanelaAbertaConfig(Dev));

        Assert.Empty(r.Evaluate(Ctx(At(14, 24), 30, Snap(ambient: 24), history: h)).Claims);
    }

    [Fact]
    public void Subida_de_1_grau_nao_dispara()
    {
        var h = Historico((0, 23), (10, 23), (20, 24), (25, 24));
        var r = new JanelaAbertaRule(new JanelaAbertaConfig(Dev));

        Assert.Empty(r.Evaluate(Ctx(At(14, 25), 30, Snap(ambient: 24), history: h)).Claims);
    }

    [Fact]
    public void Recem_ligado_nao_dispara()
    {
        var h = Historico((15, 23), (20, 24), (21, 25), (25, 25));
        var r = new JanelaAbertaRule(new JanelaAbertaConfig(Dev));

        Assert.Empty(r.Evaluate(Ctx(At(14, 25), 30, Snap(ambient: 25), history: h)).Claims);
    }

    [Fact]
    public void Mantem_desligado_durante_a_carencia_e_depois_solta()
    {
        var r = new JanelaAbertaRule(new JanelaAbertaConfig(Dev));
        r.Evaluate(Ctx(At(14, 25), 30, Snap(ambient: 25), history: Subindo()));

        Assert.NotEmpty(r.Evaluate(Ctx(At(15, 0), 30, Snap(on: false), history: Subindo())).Claims);
        Assert.Empty(r.Evaluate(Ctx(At(15, 30), 30, Snap(on: false), history: Subindo())).Claims);
    }

    [Fact]
    public void Ajuste_manual_cancela_o_disparo()
    {
        var r = new JanelaAbertaRule(new JanelaAbertaConfig(Dev));
        r.Evaluate(Ctx(At(14, 25), 30, Snap(ambient: 25), history: Subindo()));

        r.OnManualChange(Dev);

        Assert.Empty(r.Evaluate(Ctx(At(14, 50), 30, Snap(ambient: 25), history: Subindo())).Claims);
    }

    [Fact]
    public void Dentro_voltando_a_cair_com_o_ar_ligado_cancela_o_disparo()
    {
        var r = new JanelaAbertaRule(new JanelaAbertaConfig(Dev));
        r.Evaluate(Ctx(At(14, 25), 30, Snap(ambient: 25), history: Subindo()));

        // O desligamento ficou bloqueado (pausa manual) e o ar seguiu esfriando: não era janela.
        var o = r.Evaluate(Ctx(At(14, 45), 30, Snap(ambient: 24), history: Subindo()));

        Assert.Empty(o.Claims);
        Assert.Null(r.State.DisparouEm);
    }

    [Fact]
    public void Leitura_alta_isolada_que_fica_parada_nao_dispara()
    {
        // Leitura a cada 5 min: o 24 °C isolado fica como última leitura; o relógio sozinho não confirma.
        var h = Historico((0, 22), (10, 22), (20, 22), (24, 24));
        var r = new JanelaAbertaRule(new JanelaAbertaConfig(Dev));

        Assert.Empty(r.Evaluate(Ctx(At(14, 28), 30, Snap(ambient: 24), history: h)).Claims);
    }

    [Fact]
    public void Duas_leituras_altas_espacadas_disparam()
    {
        var h = Historico((0, 22), (10, 22), (20, 22), (24, 24), (29, 24));
        var r = new JanelaAbertaRule(new JanelaAbertaConfig(Dev));

        Assert.Equal([new Power(false)], r.Evaluate(Ctx(At(14, 29), 30, Snap(ambient: 24), history: h)).Claims[Dev]);
    }
}

public class RuleMigrationTests
{
    [Fact]
    public void Herda_presenca_do_antes_do_pico_e_limiar_do_fora_mais_fresco()
    {
        RuleConfig[] antigas = [new AntesDoPicoConfig(Dev, RequirePresence: false), new ForaMaisFrescoConfig(DeltaC: 4)];

        var conforto = Assert.IsType<ConfortoConfig>(Assert.Single(RuleMigration.Migrate(antigas)!));

        Assert.False(conforto.RequirePresence);
        Assert.Equal(4, conforto.CoolerOutsideC);
    }

    [Fact]
    public void Converte_as_regras_antigas_num_conforto_por_aparelho()
    {
        var agenda = new Schedule([DayOfWeek.Monday], new TimeOnly(8, 0), new TimeOnly(18, 0));
        RuleConfig[] antigas =
        [
            new EsfriarRapidoConfig(Dev, RequirePresence: false, Schedule: agenda),
            new SaiDoPcConfig(Dev),
            new AntesDoPicoConfig(Dev),
            new AntesDoPicoConfig("dev-sala") { Enabled = false },
            new ForaMaisFrescoConfig(),
            new JanelaAbertaConfig(Dev),
        ];

        var novas = RuleMigration.Migrate(antigas)!;

        Assert.Equal(4, novas.Count);
        var escritorio = Assert.IsType<ConfortoConfig>(novas[0]);
        Assert.Equal(Dev, escritorio.DeviceId);
        Assert.False(escritorio.RequirePresence);
        Assert.Equal(agenda, escritorio.Schedule);
        Assert.IsType<SaiDoPcConfig>(novas[1]);
        var sala = Assert.IsType<ConfortoConfig>(novas[2]);
        Assert.False(sala.Enabled);
        Assert.IsType<JanelaAbertaConfig>(novas[3]);
        Assert.DoesNotContain(novas, RuleMigration.IsLegacy);
    }

    [Fact]
    public void Settings_da_v0_1_desserializa_e_converte()
    {
        const string json = """
            [
              {"tipo":"esfriar-rapido","deviceId":"dev-a","triggerOutsideC":24,"stopOutsideC":23,"stopAfterMin":30,"phase1TargetC":22,
               "phase2TargetC":24,"phase2Mode":"Auto","phase2EnergySaving":true,"maxBoostMin":60,"requirePresence":true,"schedule":null,"id":"a1","enabled":true},
              {"tipo":"sai-do-pc","deviceId":"dev-a","ecoAfterMin":20,"ecoTargetC":26,"offAfterMin":60,"id":"a2","enabled":true},
              {"tipo":"antes-do-pico","deviceId":"dev-a","forecastThresholdC":32,"leadMin":30,"targetC":24,"mode":"Auto","requirePresence":true,"id":"a3","enabled":true},
              {"tipo":"fora-mais-fresco","deltaC":3,"cooldownMin":180,"from":"07:00:00","to":"22:00:00","fromOrDefault":"07:00:00","toOrDefault":"22:00:00","id":"a4","enabled":true}
            ]
            """;
        var o = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web) { AllowOutOfOrderMetadataProperties = true };
        o.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter<AcMode>());
        var antigas = System.Text.Json.JsonSerializer.Deserialize<List<RuleConfig>>(json, o)!;

        var novas = RuleMigration.Migrate(antigas)!;

        Assert.Collection(novas,
            c => Assert.Equal("dev-a", Assert.IsType<ConfortoConfig>(c).DeviceId),
            c => Assert.True(Assert.IsType<SaiDoPcConfig>(c) is { OffOnLock: true, OffOnLockMin: 0, RestoreOnReturn: false }));
    }

    [Fact]
    public void Herda_a_faixa_do_alvo_de_manutencao_do_esfriar_rapido()
    {
        var conforto = Assert.IsType<ConfortoConfig>(Assert.Single(RuleMigration.Migrate([new EsfriarRapidoConfig(Dev, Phase2TargetC: 26)])!));

        Assert.Equal((25, 26, 28), (conforto.MinC, conforto.MaxC, conforto.TurboFromC));
    }

    [Fact]
    public void Esfriar_rapido_desligado_deixa_o_conforto_desligado()
    {
        RuleConfig[] antigas = [new EsfriarRapidoConfig(Dev) { Enabled = false }, new AntesDoPicoConfig(Dev)];

        Assert.False(Assert.IsType<ConfortoConfig>(Assert.Single(RuleMigration.Migrate(antigas)!)).Enabled);
    }

    [Fact]
    public void Fora_mais_fresco_desligado_cala_o_aviso()
    {
        RuleConfig[] antigas = [new EsfriarRapidoConfig(Dev), new ForaMaisFrescoConfig(DeltaC: 4) { Enabled = false }];

        Assert.Equal(15, Assert.IsType<ConfortoConfig>(Assert.Single(RuleMigration.Migrate(antigas)!)).CoolerOutsideC);
    }

    [Fact]
    public void Sem_regra_antiga_nao_converte()
    {
        Assert.Null(RuleMigration.Migrate([new ConfortoConfig(Dev), new SaiDoPcConfig(Dev)]));
    }

    [Fact]
    public void Conforto_existente_nao_e_duplicado()
    {
        var novas = RuleMigration.Migrate([new ConfortoConfig(Dev), new EsfriarRapidoConfig(Dev)])!;

        Assert.Single(novas);
    }
}

public class ModoNoiteTests
{
    [Fact]
    public void Programa_timer_uma_vez_e_sobe_1_grau_por_hora_ate_o_fim()
    {
        var r = new ModoNoiteRule(new ModoNoiteConfig(Dev));
        r.Activate(At(22), 23);

        var inicio = r.Evaluate(Ctx(At(22), 25, Snap(target: 23)));
        Assert.Equal([new SetTarget(23), new SetStopTimer(4 * 3600)], inicio.Claims[Dev]);

        var umaHora = r.Evaluate(Ctx(At(23, 1), 25, Snap(target: 23) with { StopTimeSeconds = 3 * 3600 }));
        Assert.Equal([new SetTarget(24)], umaHora.Claims[Dev]);

        var fim = r.Evaluate(Ctx(At(2, 0, day: 15), 25, Snap(target: 26)));
        Assert.Empty(fim.Claims);
        Assert.False(r.Active);
    }

    [Fact]
    public void Timer_que_nao_chegou_ao_aparelho_e_pedido_de_novo_e_o_fim_desliga()
    {
        var r = new ModoNoiteRule(new ModoNoiteConfig(Dev));
        r.Activate(At(22), 23);
        r.Evaluate(Ctx(At(22), 25, Snap(target: 23)));

        // Pedido bloqueado (ajuste manual, intervalo): o aparelho segue sem timer.
        var depois = r.Evaluate(Ctx(At(23, 30), 25, Snap(target: 24)));
        Assert.Contains(new SetStopTimer(3 * 3600), depois.Claims[Dev]);

        var fim = r.Evaluate(Ctx(At(2, 5, day: 15), 25, Snap(on: true, target: 26)));
        Assert.Equal([new Power(false)], fim.Claims[Dev]);

        var desligado = r.Evaluate(Ctx(At(2, 6, day: 15), 25, Snap(on: false, target: 26)));
        Assert.Empty(desligado.Claims);
        Assert.False(r.Active);
    }

    [Fact]
    public void Timer_longo_do_usuario_e_trocado_pelo_do_modo_noite()
    {
        var r = new ModoNoiteRule(new ModoNoiteConfig(Dev));
        r.Activate(At(22), 23);

        var o = r.Evaluate(Ctx(At(22), 25, Snap(target: 23) with { StopTimeSeconds = 8 * 3600 }));

        Assert.Contains(new SetStopTimer(4 * 3600), o.Claims[Dev]);
    }

    [Theory]
    [InlineData(4 * 3600, true)]   // o que o modo noite pediu
    [InlineData(1 * 3600, false)]  // o usuário pôs 1 h no controle
    public void So_o_timer_do_modo_noite_e_zerado_ao_cancelar(int segundos, bool doModoNoite)
    {
        var r = new ModoNoiteRule(new ModoNoiteConfig(Dev));
        r.Activate(At(22), 23);

        r.Evaluate(Ctx(At(22, 1), 25, Snap(target: 23) with { StopTimeSeconds = segundos }));

        Assert.True(r.State.TimerEnviado);
        Assert.Equal(doModoNoite, r.State.TimerDoModoNoite);
    }

    [Fact]
    public void Respeita_o_teto_de_temperatura()
    {
        var r = new ModoNoiteRule(new ModoNoiteConfig(Dev, MaxTargetC: 25));
        r.Activate(At(22), 24);

        var o = r.Evaluate(Ctx(At(1, 30, day: 15), 25, Snap(target: 25)));

        Assert.Contains(new SetTarget(25), o.Claims[Dev]);
    }

    [Fact]
    public void Horario_diario_ativa_se_o_aparelho_estiver_ligado()
    {
        var r = new ModoNoiteRule(new ModoNoiteConfig(Dev, DailyStart: new TimeOnly(22, 0)));

        r.Evaluate(Ctx(At(22, 5), 25, Snap(on: true, target: 23)));

        Assert.True(r.Active);
    }
}
