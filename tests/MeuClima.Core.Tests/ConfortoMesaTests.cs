using MeuClima.Core.Devices;
using MeuClima.Core.Rules;
using MeuClima.Core.Sensors;
using static MeuClima.Core.Devices.DeviceCommand;
using static MeuClima.Core.Tests.TestKit;

namespace MeuClima.Core.Tests;

public class SensacaoTests
{
    [Theory]
    [InlineData(24, 50, 24)]
    [InlineData(24, 60, 24.3)]
    [InlineData(24, 40, 23.7)]
    [InlineData(27, 70, 27.6)]
    [InlineData(24, 100, 25.5)]
    public void Dez_pontos_de_umidade_valem_3_decimos_de_grau(double temp, double umidade, double esperada) =>
        Assert.Equal(esperada, Sensacao.Calcular(temp, umidade), 0.05);
}

public class ConfortoMesaTests
{
    private static DeviceSnapshot Mesa(double temp, double umidade = 50, bool on = false, AcMode mode = AcMode.Cool, int? target = 24,
        FanSpeed fan = FanSpeed.Auto, bool? eco = true) =>
        Snap(on: on, mode: mode, target: target, fan: fan, eco: eco) with { AmbientC = temp, Room = new RoomReading(temp, umidade, 100, At(12)) };

    private static DeviceSnapshot SemMesa(RoomFalta falta, int ar, bool on, AcMode mode = AcMode.Cool, FanSpeed fan = FanSpeed.Auto) =>
        Snap(on: on, mode: mode, ambient: ar, fan: fan) with { RoomFalta = falta };

    private static ConfortoRule Regra(ConfortoConfig? cfg = null) => new(cfg ?? new ConfortoConfig(Dev));

    private static RuleOutput Rodar(ConfortoRule r, int deMin, int ateMin, DeviceSnapshot dev, double? fora = 30, PresenceState? presenca = null)
    {
        RuleOutput o = new();
        for (var m = deMin; m <= ateMin; m++) o = r.Evaluate(Ctx(At(14).AddMinutes(m), fora, dev, presenca));
        return o;
    }

    [Fact]
    public void Mesma_temperatura_liga_com_ar_umido_e_nao_liga_com_ar_seco()
    {
        Assert.Empty(Rodar(Regra(), 0, 10, Mesa(24, 50)).Claims);

        var umido = Rodar(Regra(), 0, 5, Mesa(24, 60));

        Assert.Contains(new Power(true), umido.Claims[Dev]);
        Assert.StartsWith("Sensação de 24,3 °C (24 °C com 60%)", umido.Status!.Detail);
        Assert.Contains("com sensação de 24,3 °C", Assert.Single(umido.Notifications).Body);
    }

    [Fact]
    public void Chegando_na_sala_abafada_o_turbo_entra_na_segunda_leitura()
    {
        var r = Regra();
        Assert.Empty(r.Evaluate(Ctx(At(14), 36, Mesa(27, 75))).Claims);

        var o = r.Evaluate(Ctx(At(14, 1), 36, Mesa(27, 75)));

        Assert.Contains(new SetFan(FanSpeed.Turbo), o.Claims[Dev]);
    }

    [Theory]
    [InlineData(50, 24)]
    [InlineData(60, 24)]
    [InlineData(75, 23)]
    [InlineData(100, 23)]
    public void Alvo_do_ar_desconta_a_umidade(double umidade, int alvo) =>
        Assert.Contains(new SetTarget(alvo), Rodar(Regra(), 0, 1, Mesa(23.9, umidade, on: true)).Claims[Dev]);

    [Fact]
    public void Umidade_oscilando_nao_fica_trocando_o_alvo()
    {
        var r = Regra();
        var alvos = new List<int>();
        for (var m = 0; m < 60; m++)
            alvos.Add(r.Evaluate(Ctx(At(14, m), 30, Mesa(24.4, m % 2 == 0 ? 52 : 58, on: true))).Claims[Dev].OfType<SetTarget>().Single().TargetC);

        // O reforço pode baixar o alvo; subir de volta sem sair do frio seria oscilação.
        Assert.Equal(alvos.OrderByDescending(a => a), alvos);
    }

    [Fact]
    public void Mesa_parada_acima_da_maxima_baixa_o_alvo_ate_2_graus()
    {
        var r = Regra();
        int Alvo(int de, int ate) => Rodar(r, de, ate, Mesa(24.8, 50, on: true)).Claims[Dev].OfType<SetTarget>().Single().TargetC;

        Assert.Equal(24, Alvo(0, 14));
        Assert.Equal(23, Alvo(15, 16));
        Assert.Equal(22, Alvo(17, 31));
        Assert.Equal(22, Alvo(32, 90));
    }

    /// <summary>28/12/2026: o alvo desceu para 23 às 14:15 e ficou lá a tarde toda, com a mesa já em 23,5.</summary>
    [Fact]
    public void Mesa_fresca_por_15_min_devolve_o_alvo_1_grau_por_vez()
    {
        var r = Regra();
        int Alvo(int de, int ate, double mesa) => Rodar(r, de, ate, Mesa(mesa, 50, on: true)).Claims[Dev].OfType<SetTarget>().Single().TargetC;
        Assert.Equal(22, Alvo(0, 31, 24.8));

        Assert.Equal(22, Alvo(32, 46, 23.4));
        Assert.Equal(23, Alvo(47, 61, 23.4));
        Assert.Equal(24, Alvo(62, 90, 23.4));
    }

    [Fact]
    public void Mesa_encostada_na_maxima_mantem_o_alvo_mais_baixo()
    {
        var r = Regra();
        Rodar(r, 0, 16, Mesa(24.8, 50, on: true));

        Assert.Contains(new SetTarget(23), Rodar(r, 17, 90, Mesa(23.8, 50, on: true)).Claims[Dev]);
    }

    [Fact]
    public void Dentro_da_faixa_o_texto_mostra_o_alvo_que_o_ar_recebeu()
    {
        var r = Regra();
        Rodar(r, 0, 16, Mesa(24.8, 50, on: true));

        var o = Rodar(r, 17, 20, Mesa(23.4, 50, on: true));

        Assert.Contains(new SetTarget(23), o.Claims[Dev]);
        Assert.EndsWith("Mantendo 24 °C no modo econômico; ao chegar a 23 °C, só ventila. O ar fica em 23 °C para manter essa sensação.", o.Status!.Detail);
        Assert.DoesNotContain("O ar fica", Rodar(r, 21, 60, Mesa(23.4, 50, on: true)).Status!.Detail);
    }

    [Theory]
    [InlineData(23.4, 24)]
    [InlineData(23.8, 22)]
    public void Volta_da_ausencia_com_a_sala_fresca_nao_baixa_o_alvo_de_novo(double mesa, int alvo)
    {
        var r = Regra();
        Rodar(r, 0, 31, Mesa(24.8, 50, on: true));
        for (var m = 32; m < 48; m++)
            r.Evaluate(Ctx(At(14, m), 30, Mesa(mesa, 50, on: true), new PresenceState(true, TimeSpan.FromMinutes(m - 27))));

        Assert.Contains(new SetTarget(alvo), Rodar(r, 48, 48, Mesa(mesa, 50, on: true)).Claims[Dev]);
    }

    [Fact]
    public void Bloqueado_o_texto_nao_afirma_um_alvo_que_o_ar_nao_recebeu()
    {
        var r = Regra();
        Rodar(r, 0, 16, Mesa(24.8, 50, on: true));

        var o = r.Evaluate(Ctx(At(14, 17), 30, Mesa(23.8, 50, on: true, target: 26)) with { Blocked = _ => true });

        Assert.Contains("Mantendo 24 °C", o.Status!.Detail);
        Assert.DoesNotContain("O ar fica", o.Status!.Detail);
    }

    [Fact]
    public void Mesa_baixando_nao_baixa_o_alvo()
    {
        var r = Regra();
        for (var m = 0; m < 45; m++)
            Assert.Contains(new SetTarget(24), r.Evaluate(Ctx(At(14, m), 30, Mesa(25.9 - m * 0.04, 50, on: true))).Claims[Dev]);
    }

    [Fact]
    public void Longe_da_maxima_o_alvo_comeca_2_graus_abaixo_e_sobe_ao_chegar_perto()
    {
        var r = Regra(new ConfortoConfig(Dev) { TurboFromC = 30 });
        var alvos = new List<int>();
        double[] mesa = [26.5, 26.2, 25.8, 26.1, 25.4, 25, 25.3, 25.1, 24.6, 24.2, 24, 24.3];
        for (var m = 0; m < mesa.Length; m++)
            alvos.Add(r.Evaluate(Ctx(At(14, m), 34, Mesa(mesa[m], 50, on: true))).Claims[Dev].OfType<SetTarget>().Single().TargetC);

        Assert.Equal([22, 22, 22, 22, 22, 23, 23, 23, 23, 23, 24, 24], alvos);
    }

    /// <summary>26/12/2026: 25,1 °C com 74% depois de ventilar contava 27,1 e religava o ar com alvo 21, sem o econômico.</summary>
    [Fact]
    public void Umidade_que_sobe_ao_ventilar_nao_vira_calor_forte()
    {
        var o = Rodar(Regra(), 0, 6, Mesa(25.1, 74, on: true));

        Assert.Contains(new SetEnergySaving(true), o.Claims[Dev]);
        Assert.Contains(new SetTarget(23), o.Claims[Dev]);
    }

    [Fact]
    public void Ar_seco_e_sala_quente_nao_ficam_em_25()
    {
        var o = Rodar(Regra(new ConfortoConfig(Dev) { TurboFromC = 30 }), 0, 2, Mesa(27.6, 38, on: true));

        Assert.Contains(new SetTarget(22), o.Claims[Dev]);
        Assert.Contains("O ar fica em 22 °C para esfriar mais rápido.", o.Status!.Detail);
    }

    [Fact]
    public void Parada_no_calor_forte_soma_o_reforco_ao_arranque()
    {
        var r = Regra(new ConfortoConfig(Dev) { TurboFromC = 30 });

        Assert.Contains(new SetTarget(20), Rodar(r, 0, 90, Mesa(27, 50, on: true)).Claims[Dev]);
    }

    [Fact]
    public void Sem_termometro_o_alvo_nao_desce()
    {
        var o = Rodar(Regra(new ConfortoConfig(Dev) { TurboFromC = 30 }), 0, 3, Snap(ambient: 28, fan: FanSpeed.Auto));

        Assert.Contains(new SetTarget(24), o.Claims[Dev]);
    }

    [Fact]
    public void Fora_mais_fresco_avisa_sem_adiar_o_ligar()
    {
        var r = Regra();
        Rodar(r, 0, 4, Mesa(25, 50), fora: 18);

        var o = r.Evaluate(Ctx(At(14, 5), 18, Mesa(25, 50)));

        Assert.Contains(new Power(true), o.Claims[Dev]);
        Assert.Contains(o.Notifications, n => n.Title == "Lá fora está mais fresco");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Procurando_o_termometro_so_observa(bool on)
    {
        var o = Rodar(Regra(), 0, 9, SemMesa(RoomFalta.Procurando, 28, on));

        Assert.Empty(o.Claims);
        Assert.Contains("Procurando o termômetro", o.Observed[Dev].Status.Detail);
    }

    [Theory]
    [InlineData(21, AcMode.Cool)]
    [InlineData(29, AcMode.Cool)]
    [InlineData(21, AcMode.FanOnly)]
    public void Termometro_sem_sinal_deixa_o_termostato_do_ar_cuidar(int marcaDoAr, AcMode modo)
    {
        var o = Rodar(Regra(), 0, 60, SemMesa(RoomFalta.SemSinal, marcaDoAr, on: true, modo, FanSpeed.Turbo));

        Assert.Equal([new Power(true), new SetMode(AcMode.Cool), new SetFan(FanSpeed.Auto), new SetEnergySaving(true), new SetTarget(24)], o.Claims[Dev]);
    }

    [Fact]
    public void Termometro_sem_sinal_e_ar_desligado_so_liga_com_o_sensor_do_ar_acima_da_maxima()
    {
        Assert.Empty(Rodar(Regra(), 0, 30, SemMesa(RoomFalta.SemSinal, 24, on: false)).Claims);

        var r = Regra();
        Assert.Empty(Rodar(r, 0, 4, SemMesa(RoomFalta.SemSinal, 29, on: false)).Claims);
        var o = Rodar(r, 5, 5, SemMesa(RoomFalta.SemSinal, 29, on: false));
        Assert.Contains(new Power(true), o.Claims[Dev]);
        Assert.DoesNotContain(new SetFan(FanSpeed.Turbo), o.Claims[Dev]);
    }

    [Fact]
    public void Termometro_que_some_no_turbo_tira_o_turbo()
    {
        var r = Regra();
        Rodar(r, 0, 1, Mesa(28, 60));
        Assert.Equal(ConfortoFase.Turbo, r.State.Fase);

        var o = Rodar(r, 2, 2, SemMesa(RoomFalta.SemSinal, 28, on: true, fan: FanSpeed.Turbo));

        Assert.Contains(new SetFan(FanSpeed.Auto), o.Claims[Dev]);
    }

    [Fact]
    public void Comodo_sem_termometro_continua_com_turbo_e_faixa_pelo_sensor_do_ar()
    {
        var o = Rodar(Regra(), 0, 2, SemMesa(RoomFalta.SemTermometro, 27, on: false));

        Assert.Contains(new SetFan(FanSpeed.Turbo), o.Claims[Dev]);
        Assert.StartsWith("Dentro está 27 °C", o.Status!.Detail);
    }
}

public class ConfortoSecarTests
{
    private static DeviceSnapshot Mesa(double temp, double umidade, bool on = false, FanSpeed fan = FanSpeed.Auto, int target = 24) =>
        Snap(on: on, target: target, fan: fan, eco: !on) with { AmbientC = temp, Room = new RoomReading(temp, umidade, 100, At(12)) };

    private static ConfortoRule Regra() => new(new ConfortoConfig(Dev));

    private static (RuleOutput O, int Avisos) Rodar(ConfortoRule r, int de, int ate, DeviceSnapshot dev, PresenceState? p = null)
    {
        RuleOutput o = new();
        var avisos = 0;
        for (var m = de; m <= ate; m++)
        {
            o = r.Evaluate(Ctx(At(14).AddMinutes(m), 30, dev, p));
            avisos += o.Notifications.Count(n => n.Title.StartsWith("Ar úmido"));
        }
        return (o, avisos);
    }

    [Fact]
    public void Umidade_alta_por_15_min_alerta_uma_vez_e_nao_mexe_no_ar_sem_aceite()
    {
        var r = Regra();
        Assert.Equal(0, Rodar(r, 0, 14, Mesa(22, 72)).Avisos);
        Assert.False(r.State.AlertaUmido);

        var (o, avisos) = Rodar(r, 15, 120, Mesa(22, 72));

        Assert.Equal(1, avisos);
        Assert.True(r.State.AlertaUmido);
        Assert.Empty(o.Claims);
    }

    [Fact]
    public void Alerta_some_abaixo_de_65_e_nao_aparece_com_voce_longe()
    {
        var r = Regra();
        Rodar(r, 0, 20, Mesa(22, 72));
        Rodar(r, 21, 21, Mesa(22, 67));
        Assert.True(r.State.AlertaUmido);
        Rodar(r, 22, 22, Mesa(22, 64));
        Assert.False(r.State.AlertaUmido);

        var longe = Regra();
        Assert.Equal(0, Rodar(longe, 0, 60, Mesa(22, 80), new PresenceState(true, TimeSpan.FromMinutes(30))).Avisos);
        Assert.False(longe.State.AlertaUmido);
    }

    [Fact]
    public void Agora_nao_cala_por_3_horas()
    {
        var r = Regra();
        Rodar(r, 0, 15, Mesa(22, 72));
        r.NaoSecar(At(14, 15));

        Assert.Equal(0, Rodar(r, 16, 194, Mesa(22, 72)).Avisos);
        Assert.False(r.State.AlertaUmido);
        Rodar(r, 195, 196, Mesa(22, 72));
        Assert.True(r.State.AlertaUmido);
    }

    private static ConfortoRule Secando(out RuleOutput o)
    {
        var r = Regra();
        Rodar(r, 0, 15, Mesa(23, 74));
        r.Secar(At(14, 15));
        o = Rodar(r, 16, 16, Mesa(23, 74)).O;
        return r;
    }

    [Fact]
    public void Aceitar_seca_com_frio_e_ventilacao_baixa_e_mostra_o_andamento()
    {
        var r = Secando(out var o);

        Assert.Equal([new Power(true), new SetMode(AcMode.Cool), new SetFan(FanSpeed.Low), new SetEnergySaving(false), new SetTarget(21)], o.Claims[Dev]);
        Assert.Equal("Umidade em 74%, indo até 55%. No máximo até 15:00; depois o Conforto volta.", o.Status!.Detail);
        Assert.Equal(0.5, Rodar(r, 17, 17, Mesa(23, 64.5, on: true, FanSpeed.Low, 21)).O.Status!.Progress!.Value, 0.01);
    }

    [Theory]
    [InlineData(23.0, 55.0, 20)]
    [InlineData(21.0, 66.0, 20)]
    [InlineData(23.0, 66.0, 60)]
    public void Termina_na_umidade_no_frio_ou_no_prazo_e_devolve_a_regra_normal(double temp, double umidade, int minuto)
    {
        var r = Secando(out _);
        var (o, _) = Rodar(r, 17, minuto, Mesa(temp, umidade, on: true, FanSpeed.Low, 21));

        Assert.Null(r.State.SecandoDesde);
        Assert.NotEqual(ConfortoFase.Secar, r.State.Fase);
        Assert.DoesNotContain(new SetTarget(21), o.Claims[Dev]);
    }

    [Fact]
    public void Um_minuto_antes_do_prazo_ainda_seca()
    {
        var r = Secando(out _);
        Rodar(r, 17, 59, Mesa(23, 66, on: true, FanSpeed.Low, 21));

        Assert.Equal(ConfortoFase.Secar, r.State.Fase);
    }

    [Fact]
    public void Ajuste_manual_ou_parar_encerra()
    {
        var manual = Secando(out _);
        manual.OnManualChange(Dev);
        Assert.Null(manual.State.SecandoDesde);

        var parar = Secando(out _);
        parar.NaoSecar(At(14, 17));
        Assert.Equal(ConfortoFase.Parado, parar.State.Fase);
        Assert.Null(parar.State.SecandoDesde);
    }

    [Fact]
    public void Lendo_sem_mexer_no_pc_continua_secando_e_bloquear_devolve_o_alvo()
    {
        var r = Secando(out _);
        var dev = Mesa(23, 66, on: true, FanSpeed.Low, 21);
        Assert.Contains(new SetFan(FanSpeed.Low), Rodar(r, 17, 17, dev, new PresenceState(true, TimeSpan.FromMinutes(6))).O.Claims[Dev]);

        var o = Rodar(r, 18, 18, dev, new PresenceState(true, TimeSpan.Zero, Locked: true)).O;

        Assert.Equal([new SetFan(FanSpeed.Auto), new SetEnergySaving(true), new SetTarget(24)], o.Claims[Dev]);
        Assert.Null(r.State.SecandoDesde);
    }

    [Theory]
    [InlineData(28.0, 54.0)]
    [InlineData(20.5, 66.0)]
    public void Secagem_que_termina_sem_uso_do_pc_so_devolve_o_ar(double temp, double umidade)
    {
        var r = new ConfortoRule(new ConfortoConfig(Dev) { AllowHeat = true });
        r.Secar(At(14, 15));
        Rodar(r, 16, 20, Mesa(temp, 70, on: true, FanSpeed.Low, 21) with { AmbientC = 24 });
        var semUso = new PresenceState(true, TimeSpan.FromMinutes(6));
        Rodar(r, 21, 22, Mesa(temp > 24 ? temp : 24, 66, on: true, FanSpeed.Low, 21), semUso);
        Assert.Equal(ConfortoFase.Secar, r.State.Fase);

        var o = Rodar(r, 23, 23, Mesa(temp, umidade, on: true, FanSpeed.Low, 21), semUso).O;

        Assert.Equal([new SetFan(FanSpeed.Auto), new SetEnergySaving(true), new SetTarget(24)], o.Claims[Dev]);
        Assert.Null(r.State.SecandoDesde);
    }

    [Fact]
    public void Procurando_o_termometro_sem_uso_do_pc_nao_encerra_a_secagem()
    {
        var r = Secando(out _);

        Rodar(r, 17, 17, Mesa(23, 66, on: true, FanSpeed.Low, 21) with { Room = null, RoomFalta = RoomFalta.Procurando }, new PresenceState(true, TimeSpan.FromMinutes(6)));

        Assert.NotNull(r.State.SecandoDesde);
    }

    [Fact]
    public void Leitura_velha_nao_perde_a_secagem()
    {
        var r = Secando(out _);
        r.Evaluate(Ctx(At(14, 18), 30, Mesa(23, 66, on: true)) with { Blocked = _ => true });

        Rodar(r, 19, 19, Mesa(23, 66, on: true));

        Assert.Equal(ConfortoFase.Secar, r.State.Fase);
    }

    [Fact]
    public void Secagem_sobrevive_a_reinicio_do_app()
    {
        var r = Secando(out _);
        var novo = Regra();
        novo.LoadState(r.SaveState());

        Rodar(novo, 17, 17, Mesa(23, 66, on: true));

        Assert.Equal(ConfortoFase.Secar, novo.State.Fase);
    }
}
