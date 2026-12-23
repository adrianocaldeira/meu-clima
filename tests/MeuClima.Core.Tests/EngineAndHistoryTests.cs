using MeuClima.Core.Devices;
using MeuClima.Core.History;
using MeuClima.Core.Rules;
using MeuClima.Core.Weather;
using static MeuClima.Core.Devices.DeviceCommand;
using static MeuClima.Core.Tests.TestKit;

namespace MeuClima.Core.Tests;

public class RuleEngineTests
{
    private static FakeHistory JanelaAbertaHistorico() =>
        new([.. new[] { (0, 23), (10, 23), (20, 24), (22, 25), (25, 25) }
            .Select(p => new HistorySample(At(14).AddMinutes(p.Item1), true, true, AcMode.Cool, p.Item2, 23))]);

    [Fact]
    public void Envio_que_termina_depois_de_um_clique_novo_nao_traz_o_valor_velho_de_volta()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new SetTarget(22)], At(14));
        var antes = engine.Pendentes(Dev);
        engine.RecordSent(Dev, [new SetTarget(25)], At(14));

        engine.RecordSent(Dev, [new SetTarget(22), new SetFan(FanSpeed.High)], At(14), antes);

        var esperado = engine.Expected(Snap(), At(14));
        Assert.Equal(25, esperado.TargetC);
        Assert.Equal(FanSpeed.High, esperado.Fan);
    }

    [Fact]
    public void Pedido_antigo_ainda_pendente_nao_vence_o_que_a_regra_enviou_depois_dele()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new SetTarget(26)], At(14));
        var antes = engine.Pendentes(Dev);
        engine.RecordSent(Dev, [new SetFan(FanSpeed.High)], At(14));

        engine.RecordSent(Dev, [new SetFan(FanSpeed.Auto), new SetTarget(24)], At(14), antes);

        Assert.Equal((FanSpeed.High, (int?)24), (engine.Expected(Snap(), At(14)).Fan, engine.Expected(Snap(), At(14)).TargetC));
        Assert.False(engine.ObserveReading(Snap(target: 26, fan: FanSpeed.High) with { ReadAt = At(14) },
            Snap(target: 24, fan: FanSpeed.High) with { ReadAt = At(14, 1) }, At(14, 1)));
    }

    [Fact]
    public void Prioridade_maior_fica_com_o_aparelho()
    {
        var engine = new RuleEngine([
            new ConfortoRule(new ConfortoConfig(Dev)),
            new JanelaAbertaRule(new JanelaAbertaConfig(Dev)),
        ]);

        var r = engine.Evaluate(Ctx(At(14, 25), 31, Snap(ambient: 25), history: JanelaAbertaHistorico()));

        var plan = Assert.Single(r.Commands);
        Assert.Equal("Janela aberta", plan.RuleName);
        Assert.Equal([new Power(false)], plan.Commands);
        Assert.Contains(r.Active, a => a.Status.Title == "Conforto" && a.BlockedBy == "Janela aberta");
    }

    [Fact]
    public void Ajuste_manual_pausa_por_60_min_e_depois_volta()
    {
        var engine = new RuleEngine([new ConfortoRule(new ConfortoConfig(Dev))]);
        engine.Pause(Dev, At(14) + RuleEngine.ManualPause);

        var pausado = engine.Evaluate(Ctx(At(14, 30), 31, Snap(ambient: 25)));
        Assert.Empty(pausado.Commands);
        Assert.Contains(pausado.Active, a => a.BlockedBy!.StartsWith("ajuste manual · volta às 15:00"));

        var depois = engine.Evaluate(Ctx(At(15, 1), 31, Snap(ambient: 25)));
        Assert.NotEmpty(depois.Commands);
    }

    [Fact]
    public void Mudanca_sem_comando_recente_conta_como_manual()
    {
        var engine = new RuleEngine([]);

        Assert.True(engine.ObserveReading(Snap(target: 23), Snap(target: 20), At(14)));
        Assert.NotNull(engine.PausedUntil(Dev, At(14, 59)));
        Assert.Null(engine.PausedUntil(Dev, At(15, 1)));
    }

    [Fact]
    public void Ajuste_manual_cancela_o_disparo_da_janela_aberta()
    {
        var janela = new JanelaAbertaRule(new JanelaAbertaConfig(Dev));
        var engine = new RuleEngine([janela]);
        engine.Evaluate(Ctx(At(14, 25), 31, Snap(ambient: 25), history: JanelaAbertaHistorico()));
        Assert.NotNull(janela.State.DisparouEm);

        Assert.True(engine.ObserveReading(Snap(target: 24), Snap(target: 22), At(14, 30)));

        Assert.Null(janela.State.DisparouEm);
    }

    [Fact]
    public void Ligar_no_controle_avisa_as_regras_sem_pausar()
    {
        var janela = new JanelaAbertaRule(new JanelaAbertaConfig(Dev));
        var engine = new RuleEngine([janela]);
        engine.Evaluate(Ctx(At(14, 25), 31, Snap(ambient: 25), history: JanelaAbertaHistorico()));

        Assert.False(engine.ObserveReading(Snap(on: false), Snap(on: true), At(14, 30)));

        Assert.Null(engine.PausedUntil(Dev, At(14, 31)));
        Assert.Null(janela.State.DisparouEm);
    }

    [Fact]
    public void Ligar_no_controle_com_outro_alvo_pausa()
    {
        var engine = new RuleEngine([]);

        Assert.True(engine.ObserveReading(Snap(on: false, target: 24), Snap(on: true, target: 22), At(14)));
        Assert.NotNull(engine.PausedUntil(Dev, At(14, 30)));
    }

    [Fact]
    public void Religar_depois_de_desligar_no_controle_solta_a_pausa()
    {
        var engine = new RuleEngine([]);
        Assert.True(engine.ObserveReading(Snap(on: true), Snap(on: false), At(14)));
        Assert.NotNull(engine.PausedUntil(Dev, At(14, 10)));

        Assert.False(engine.ObserveReading(Snap(on: false), Snap(on: true), At(14, 10)));

        Assert.Null(engine.PausedUntil(Dev, At(14, 11)));
    }

    [Fact]
    public void Religar_no_controle_logo_apos_o_app_desligar_descarta_o_desligar_pendente()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new Power(false)], At(14));
        Assert.False(engine.ObserveReading(Snap(on: true), Snap(on: false), At(14, 0).AddSeconds(30)));

        Assert.False(engine.ObserveReading(Snap(on: false), Snap(on: true), At(14, 1)));

        Assert.True(engine.Expected(Snap(on: true), At(14, 2)).On);
    }

    [Fact]
    public void App_reiniciado_logo_apos_ligar_no_controle_nao_pausa_pelo_reajuste_da_ventilacao()
    {
        var antigo = new RuleEngine([]);
        Assert.False(antigo.ObserveReading(Snap(on: false), Snap(on: true, fan: FanSpeed.Low), At(14)));
        var engine = new RuleEngine([]);
        engine.LoadPauses(antigo.SavePauses());

        Assert.False(engine.ObserveReading(Snap(on: true, fan: FanSpeed.Low), Snap(on: true, fan: FanSpeed.Auto), At(14, 1)));
        Assert.Null(engine.PausedUntil(Dev, At(14, 2)));
    }

    [Fact]
    public void Religar_nao_solta_a_pausa_de_um_ajuste()
    {
        var engine = new RuleEngine([]);
        engine.ObserveReading(Snap(target: 24), Snap(target: 22), At(14));
        engine.ObserveReading(Snap(target: 22), Snap(on: false, target: 22), At(14, 2));

        engine.ObserveReading(Snap(on: false, target: 22), Snap(target: 22), At(14, 4));

        Assert.NotNull(engine.PausedUntil(Dev, At(14, 30)));
    }

    [Fact]
    public void Ajuste_de_alvo_logo_depois_de_ligar_no_controle_pausa()
    {
        var engine = new RuleEngine([]);
        engine.ObserveReading(Snap(on: false, target: 23), Snap(target: 23), At(14));

        Assert.True(engine.ObserveReading(Snap(target: 23), Snap(target: 18), At(14, 2)));
    }

    [Fact]
    public void Troca_de_modo_logo_depois_de_ligar_no_controle_pausa()
    {
        var engine = new RuleEngine([]);
        engine.ObserveReading(Snap(on: false), Snap(), At(14));

        Assert.True(engine.ObserveReading(Snap(), Snap(mode: AcMode.Heat), At(14, 2)));
    }

    [Fact]
    public void Religar_nao_solta_o_ajuste_feito_pela_tela_depois_de_desligar()
    {
        var engine = new RuleEngine([]);
        engine.ObserveReading(Snap(), Snap(on: false), At(14));
        engine.ManualChange(Dev, At(14, 5));

        engine.ObserveReading(Snap(on: false), Snap(), At(14, 10));

        Assert.NotNull(engine.PausedUntil(Dev, At(14, 30)));
    }

    [Fact]
    public void Religar_nao_solta_a_pausa_pedida_na_tela()
    {
        var engine = new RuleEngine([]);
        engine.ObserveReading(Snap(), Snap(on: false), At(14));
        engine.Pause(Dev, At(17));

        engine.ObserveReading(Snap(on: false), Snap(), At(14, 10));

        Assert.NotNull(engine.PausedUntil(Dev, At(16)));
    }

    [Fact]
    public void Motor_recriado_ainda_solta_a_pausa_do_desligar_ao_religar()
    {
        var antigo = new RuleEngine([]);
        antigo.ObserveReading(Snap(), Snap(on: false), At(14));
        var novo = new RuleEngine([]);
        novo.CopyRuntimeFrom(antigo);

        novo.ObserveReading(Snap(on: false), Snap(), At(14, 10));

        Assert.Null(novo.PausedUntil(Dev, At(14, 11)));
    }

    [Fact]
    public void App_reiniciado_ainda_solta_a_pausa_do_desligar_ao_religar()
    {
        var antes = new RuleEngine([]);
        antes.ObserveReading(Snap(), Snap(on: false), At(14));
        var depois = new RuleEngine([]);
        depois.LoadPauses(antes.SavePauses());
        Assert.NotNull(depois.PausedUntil(Dev, At(14, 5)));

        depois.ObserveReading(Snap(on: false), Snap(), At(14, 10));

        Assert.Null(depois.PausedUntil(Dev, At(14, 11)));
    }

    [Fact]
    public void Pausas_gravadas_pela_versao_anterior_ainda_carregam()
    {
        var engine = new RuleEngine([]);

        engine.LoadPauses($$"""{"{{Dev}}":"{{At(15):O}}"}""");

        Assert.NotNull(engine.PausedUntil(Dev, At(14, 59)));
    }

    [Fact]
    public void Reajuste_do_aparelho_depois_de_ligar_no_controle_nao_pausa()
    {
        var engine = new RuleEngine([]);
        engine.ObserveReading(Snap(on: false, fan: FanSpeed.Low), Snap(fan: FanSpeed.Low), At(14));

        Assert.False(engine.ObserveReading(Snap(fan: FanSpeed.Low), Snap(fan: FanSpeed.Auto), At(14, 1)));
        Assert.Null(engine.PausedUntil(Dev, At(14, 2)));
    }

    [Fact]
    public void Mudanca_logo_apos_comando_do_app_nao_conta_como_manual()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new SetTarget(20)], At(14));

        Assert.False(engine.ObserveReading(Snap(target: 23), Snap(target: 20), At(14, 1)));
        Assert.Null(engine.PausedUntil(Dev, At(14, 2)));
    }

    [Fact]
    public void Ajuste_diferente_do_pedido_dentro_da_janela_conta_como_manual()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new SetTarget(22)], At(14));

        Assert.True(engine.ObserveReading(Snap(target: 24), Snap(target: 26), At(14, 1)));
        Assert.NotNull(engine.PausedUntil(Dev, At(14, 30)));
    }

    [Fact]
    public void Desligar_no_controle_logo_apos_comando_conta_como_manual()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new SetTarget(22)], At(14));

        Assert.True(engine.ObserveReading(Snap(on: true, target: 24), Snap(on: false, target: 24), At(14, 1)));
    }

    private static DeviceSnapshot Lida(bool on, DateTimeOffset em) => Snap(on: on, target: 25) with { ReadAt = em };

    [Fact]
    public void Desligar_do_app_que_aparece_5_min_depois_nao_conta_como_manual()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new Power(false)], At(17, 1));
        engine.RecordSent(Dev, [new SetEnergySaving(false), new SetTarget(25)], At(17, 5));

        Assert.False(engine.ObserveReading(Lida(true, At(17, 5)), Lida(false, At(17, 6)), At(17, 6)));
        Assert.Null(engine.PausedUntil(Dev, At(17, 7)));
        Assert.True(engine.ObserveReading(Lida(true, At(17, 7)), Lida(false, At(17, 8)), At(17, 8)));
    }

    [Fact]
    public void Desligar_do_app_segue_valendo_ate_o_aparelho_mostrar()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new Power(false)], At(14));

        Assert.False(engine.Expected(Snap(), At(14, 7)).On);
        Assert.True(engine.Expected(Snap(), At(14, 9)).On);
        Assert.True(engine.ObserveReading(Lida(true, At(14, 8)), Lida(false, At(14, 9)), At(14, 9)));
    }

    [Fact]
    public void Religar_pelo_app_antes_de_o_desligar_aparecer_vence_e_nao_pausa()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new Power(false)], At(14));
        engine.RecordSent(Dev, [new Power(true)], At(14, 2));

        Assert.True(engine.Expected(Snap(), At(14, 6)).On);
        Assert.False(engine.ObserveReading(Lida(true, At(14, 5)), Lida(false, At(14, 6)), At(14, 6)));
    }

    [Fact]
    public void Desligar_recusado_nao_fica_valendo()
    {
        var engine = new RuleEngine([]);
        var clique = engine.Clicar(Dev, [new Power(false)], At(14));
        engine.CliqueTerminou(clique, [], null);

        Assert.True(engine.Expected(Snap(), At(14, 5)).On);
        Assert.True(engine.ObserveReading(Snap(), Snap(on: false), At(14, 5)));
    }

    [Fact]
    public void Desligar_e_ligar_recusados_deixam_a_tela_na_leitura()
    {
        var engine = new RuleEngine([]);
        var desligar = engine.Clicar(Dev, [new Power(false)], At(14));
        var ligar = engine.Clicar(Dev, [new Power(true)], At(14));
        engine.CliqueTerminou(desligar, [], null);
        engine.CliqueTerminou(ligar, [], null);

        Assert.True(engine.Expected(Snap(), At(14, 1)).On);
        Assert.True(engine.Expected(Snap(), At(14, 5)).On);
    }

    [Fact]
    public void Ligar_ainda_sem_resposta_vence_o_desligar_que_nao_apareceu()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new Power(false)], At(14));
        var ligar = engine.Clicar(Dev, [new Power(true)], At(14, 4));
        Assert.True(engine.Expected(Snap(), At(14, 4)).On);

        engine.CliqueTerminou(ligar, [], null);

        Assert.False(engine.Expected(Snap(), At(14, 5)).On);
    }

    [Fact]
    public void Ajuste_no_controle_enquanto_desliga_volta_a_mostrar_a_leitura()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new Power(false)], At(14));

        Assert.True(engine.ObserveReading(Snap(target: 24), Snap(target: 20), At(14, 2)));

        Assert.True(engine.Expected(Snap(target: 20), At(14, 3)).On);
    }

    [Fact]
    public void Desligar_sem_resposta_pode_ser_tentado_de_novo_mas_nao_vira_manual()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new Power(false)], At(14), incerto: new Power(false));

        Assert.True(engine.Expected(Snap(), At(14, 4)).On);
        Assert.False(engine.ObserveReading(Lida(true, At(14, 5)), Lida(false, At(14, 6)), At(14, 6)));
    }

    [Theory]
    [InlineData(24, false)]
    [InlineData(20, true)]
    public void Desligado_que_aparece_junto_com_o_alvo_so_pausa_se_o_alvo_nao_for_o_pedido(int alvo, bool manual)
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new Power(false)], At(17, 1));
        engine.RecordSent(Dev, [new SetTarget(24)], At(17, 5));

        Assert.Equal(manual, engine.ObserveReading(Lida(true, At(17, 5)), Lida(false, At(17, 6)) with { TargetC = alvo }, At(17, 6)));
    }

    [Fact]
    public void Ligar_no_controle_logo_depois_de_reabrir_o_app_mostra_ligado()
    {
        var antes = new RuleEngine([]);
        antes.RecordSent(Dev, [new Power(false)], At(17));
        var depois = new RuleEngine([]);
        depois.LoadPauses(antes.SavePauses());

        Assert.False(depois.ObserveReading(Lida(false, At(17, 5)), Lida(true, At(17, 6)), At(17, 6)));

        Assert.True(depois.Expected(Lida(true, At(17, 6)), At(17, 6)).On);
    }

    [Fact]
    public void App_reiniciado_ainda_reconhece_o_proprio_desligar()
    {
        var antes = new RuleEngine([]);
        antes.RecordSent(Dev, [new Power(false)], At(17, 1));
        var depois = new RuleEngine([]);
        depois.LoadPauses(antes.SavePauses());

        Assert.False(depois.Expected(Snap(), At(17, 5)).On);
        Assert.False(depois.ObserveReading(Lida(true, At(17, 5)), Lida(false, At(17, 6)), At(17, 6)));
    }

    [Fact]
    public void Ajuste_de_alvo_enquanto_o_desligar_nao_aparece_ainda_conta_como_manual()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new Power(false)], At(14));

        Assert.True(engine.ObserveReading(Snap(target: 24), Snap(target: 20), At(14, 5)));
    }

    [Fact]
    public void Voltou_antes_de_o_desligar_aparecer_o_conforto_religa_sem_pausa()
    {
        var historico = new FakeHistory();
        var engine = new RuleEngine([new SaiDoPcRule(new SaiDoPcConfig(Dev)), new ConfortoRule(new ConfortoConfig(Dev))]);
        engine.RecordSent(Dev, [new Power(false)], At(17, 1));
        DeviceSnapshot? anterior = null;
        DateTimeOffset? religou = null;
        for (var t = At(17, 2); t <= At(17, 20) && religou is null; t = t.AddMinutes(1))
        {
            var lida = Snap(on: t < At(17, 6), ambient: 28) with { ReadAt = t };
            if (anterior is { } a) Assert.False(engine.ObserveReading(a, lida, t));
            anterior = lida;
            historico.All.Add(new HistorySample(t, true, lida.On, lida.Mode, lida.AmbientC, lida.TargetC));
            foreach (var p in engine.Evaluate(Ctx(t, 31, lida, history: historico)).Commands)
            {
                engine.RecordSent(Dev, p.Commands, t);
                if (p.Commands.Contains(new Power(true))) religou = t;
            }
        }

        Assert.InRange(religou!.Value, At(17, 6), At(17, 12));
    }

    [Fact]
    public void Efeito_colateral_depois_da_confirmacao_nao_conta_como_manual()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new SetMode(AcMode.Auto), new SetTarget(26)], At(14));
        var confirmado = Snap(mode: AcMode.Auto, fan: FanSpeed.Low, target: 26);
        Assert.False(engine.ObserveReading(Snap(target: 23), confirmado, At(14, 1)));
        engine.Expected(confirmado, At(14, 1).AddSeconds(30));

        Assert.False(engine.ObserveReading(confirmado, confirmado with { Fan = FanSpeed.Auto }, At(14, 2)));
    }

    [Fact]
    public void Trocar_o_modo_depois_de_um_ajuste_de_temperatura_conta_como_manual()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new SetTarget(22)], At(14));
        var confirmado = Snap(mode: AcMode.Cool, target: 22);
        Assert.False(engine.ObserveReading(Snap(target: 24), confirmado, At(14, 1)));

        Assert.True(engine.ObserveReading(confirmado, confirmado with { Mode = AcMode.Heat }, At(14, 2)));
    }

    [Fact]
    public void Comando_recusado_sai_do_estado_otimista()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new SetFan(FanSpeed.High), new SetTarget(22)], At(14));

        engine.DiscardPending(Dev, [new SetTarget(22)]);

        var leitura = Snap(target: 24);
        Assert.Equal(24, engine.Expected(leitura, At(14)).TargetC);
        Assert.Equal(FanSpeed.High, engine.Expected(leitura, At(14)).Fan);
    }

    [Fact]
    public void Ajuste_manual_descarta_o_pedido_pendente_do_app()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new SetTarget(22)], At(14));
        var doUsuario = Snap(target: 26);
        Assert.True(engine.ObserveReading(Snap(target: 24), doUsuario, At(14, 1)));

        Assert.Equal(26, engine.Expected(doUsuario, At(14, 1)).TargetC);
    }

    [Fact]
    public void Regra_com_erro_avisa_uma_vez()
    {
        var engine = new RuleEngine([new ConfortoRule(new ConfortoConfig(null!))]);

        var primeiro = engine.Evaluate(Ctx(At(14), 31, Snap(ambient: 25)));
        var segundo = engine.Evaluate(Ctx(At(14, 1), 31, Snap(ambient: 25)));

        Assert.Single(primeiro.Notifications);
        Assert.Empty(segundo.Notifications);
    }

    [Fact]
    public void Comando_novo_substitui_o_pendente_do_mesmo_tipo()
    {
        var engine = new RuleEngine([]);
        engine.RecordSent(Dev, [new SetMode(AcMode.Cool)], At(14));
        engine.RecordSent(Dev, [new SetMode(AcMode.Auto)], At(14, 1));
        var leitura = Snap(mode: AcMode.Auto);

        Assert.Same(leitura, engine.Expected(leitura, At(14, 2)));
    }

    [Fact]
    public void Motor_recriado_mantem_envio_recente()
    {
        var antigo = new RuleEngine([]);
        antigo.RecordSent(Dev, [new SetTarget(20)], At(14));
        var novo = new RuleEngine([]);
        novo.CopyRuntimeFrom(antigo);

        Assert.False(novo.ObserveReading(Snap(target: 23), Snap(target: 20), At(14, 1)));
    }

    [Fact]
    public void Janela_de_confirmacao_maior_cobre_leitura_a_cada_5_min()
    {
        var engine = new RuleEngine([]) { ConfirmationWindow = TimeSpan.FromMinutes(6) };
        engine.RecordSent(Dev, [new SetTarget(20)], At(14));

        Assert.False(engine.ObserveReading(Snap(target: 23), Snap(target: 20), At(14, 5)));
    }

    [Fact]
    public void Comando_aguardando_confirmacao_nao_e_reenviado()
    {
        var engine = new RuleEngine([new ConfortoRule(new ConfortoConfig(Dev))]);
        var primeiro = engine.Evaluate(Ctx(At(14), 31, Snap(ambient: 25)));
        var enviados = Assert.Single(primeiro.Commands).Commands;
        engine.RecordSent(Dev, enviados, At(14));

        var segundo = engine.Evaluate(Ctx(At(14, 1), 31, Snap(ambient: 25)));

        Assert.Empty(segundo.Commands);
    }

    [Fact]
    public void Aparelho_sem_conexao_nao_recebe_comando()
    {
        var engine = new RuleEngine([new ConfortoRule(new ConfortoConfig(Dev))]);

        var r = engine.Evaluate(Ctx(At(14), 31, Snap(ambient: 25, connected: false)));

        Assert.Empty(r.Commands);
        Assert.Contains(r.Active, a => a.BlockedBy == "aparelho sem conexão");
    }

    [Fact]
    public void Leitura_velha_nao_gera_comando()
    {
        var engine = new RuleEngine([new ConfortoRule(new ConfortoConfig(Dev))]);

        var r = engine.Evaluate(Ctx(At(14, 10), 31, Snap(ambient: 25), readAt: At(14, 6)));

        Assert.Empty(r.Commands);
        Assert.Contains(r.Active, a => a.BlockedBy == "sem leitura nova desde 14:06");
    }

    [Fact]
    public void Pausa_manual_sobrevive_a_reinicio_do_app()
    {
        var antes = new RuleEngine([]);
        antes.ManualChange(Dev, At(14));

        var depois = new RuleEngine([new ConfortoRule(new ConfortoConfig(Dev))]);
        depois.LoadPauses(antes.SavePauses());

        Assert.Equal(At(15), depois.PausedUntil(Dev, At(14, 20)));
        Assert.Empty(depois.Evaluate(Ctx(At(14, 20), 31, Snap(ambient: 25))).Commands);
    }

    private static RuleEngine ComAusente(SaiDoPcConfig? cfg = null, ModoNoiteRule? noite = null) =>
        new([new SaiDoPcRule(cfg ?? new SaiDoPcConfig(Dev)), noite ?? new ModoNoiteRule(new ModoNoiteConfig(Dev))]);

    private static readonly TimeSpan Velha = TimeSpan.FromMinutes(3);

    private static Dictionary<string, DeviceSnapshot> Lido(bool on) => new() { [Dev] = Snap(on: on) with { ReadAt = At(22) } };

    [Fact]
    public void Pc_desligando_desliga_o_ar_ligado_do_ausente()
    {
        var d = Assert.Single(ShutdownPlan.Decide(ComAusente(), Lido(on: true), At(22), Velha));

        Assert.True(d.TurnOff);
    }

    [Fact]
    public void Pc_desligando_respeita_ajuste_manual_modo_noite_ar_desligado_e_a_opcao()
    {
        var pausado = ComAusente();
        pausado.ManualChange(Dev, At(21, 30));
        Assert.False(Assert.Single(ShutdownPlan.Decide(pausado, Lido(on: true), At(22), Velha)).TurnOff);

        var noite = new ModoNoiteRule(new ModoNoiteConfig(Dev));
        noite.Activate(At(21), 24);
        Assert.False(Assert.Single(ShutdownPlan.Decide(ComAusente(noite: noite), Lido(on: true), At(22), Velha)).TurnOff);

        Assert.False(Assert.Single(ShutdownPlan.Decide(ComAusente(), Lido(on: false), At(22), Velha)).TurnOff);
        Assert.Empty(ShutdownPlan.Decide(ComAusente(new SaiDoPcConfig(Dev, OffOnShutdown: false)), Lido(on: true), At(22), Velha));
        Assert.False(Assert.Single(ShutdownPlan.Decide(ComAusente(), Lido(on: true), At(22, 5), Velha)).TurnOff);
    }

    [Fact]
    public void Mudanca_vista_depois_de_lacuna_nao_conta_como_ajuste_manual()
    {
        // O app desligou o ar ao suspender; na volta, a leitura "desligado" não pode pausar as regras.
        var engine = new RuleEngine([]);

        Assert.False(engine.ObserveReading(Snap(on: true) with { ReadAt = At(22) }, Snap(on: false) with { ReadAt = At(7, day: 15) }, At(7, day: 15)));
        Assert.Null(engine.PausedUntil(Dev, At(7, day: 15)));
        Assert.True(engine.ObserveReading(Snap(on: true) with { ReadAt = At(22) }, Snap(on: false) with { ReadAt = At(22, 1) }, At(22, 1)));
    }

    [Fact]
    public void Regra_de_olho_aparece_sem_comandar_nem_bloquear()
    {
        var engine = new RuleEngine([new ConfortoRule(new ConfortoConfig(Dev))]);

        var r = engine.Evaluate(Ctx(At(14), 30, Snap(on: false, ambient: 24)));

        Assert.Empty(r.Commands);
        var a = Assert.Single(r.Active);
        Assert.Equal(ActiveKind.Watching, a.Kind);
        Assert.Null(a.BlockedBy);
    }
}

public class InsightsCalculatorTests
{
    private static HistorySample S(int min, bool on, int amb, bool conn = true) =>
        new(At(14).AddMinutes(min), conn, on, AcMode.Cool, amb, 22);

    [Fact]
    public void Runtime_soma_trechos_ligados_e_ignora_lacunas()
    {
        HistorySample[] s = [S(0, true, 25), S(1, true, 25), S(2, false, 25), S(3, true, 25), S(60, true, 25), S(61, false, 25)];

        var t = InsightsCalculator.Runtime(s, At(14), At(15, 30));

        Assert.Equal(TimeSpan.FromMinutes(3), t);
    }

    [Fact]
    public void Energia_conta_so_o_ventilador_quando_esta_em_ventilar()
    {
        HistorySample[] s =
        [
            new(At(14), true, true, AcMode.Cool, 25, 24), new(At(14, 5), true, true, AcMode.Cool, 25, 24),
            new(At(14, 10), true, true, AcMode.FanOnly, 23, 24), new(At(14, 15), true, true, AcMode.FanOnly, 23, 24),
            new(At(14, 20), true, false, AcMode.FanOnly, 23, 24),
        ];

        var kwh = InsightsCalculator.EnergyKwh(s, At(14), At(15), averageWatts: 1200);

        // 10 min a 1200 W + 10 min a 40 W.
        Assert.Equal(0.2 + 40 / 6000.0, kwh, 6);
    }

    [Fact]
    public void Minutos_por_grau_mede_entre_degraus_de_queda()
    {
        HistorySample[] s = [S(0, true, 26), S(2, true, 25), S(5, true, 25), S(8, true, 24), S(10, true, 24), S(13, true, 24), S(16, true, 23)];

        Assert.Equal(7, InsightsCalculator.MinutesPerDegree(s));
    }

    [Fact]
    public void Conta_quedas_de_conexao()
    {
        HistorySample[] s = [S(0, true, 25), S(1, true, 25, false), S(2, true, 25), S(3, true, 25, false), S(4, true, 25, false)];

        Assert.Equal(2, InsightsCalculator.Disconnections(s));
    }

    [Fact]
    public void Tempo_desligado_pelo_sai_do_pc()
    {
        EventRecord[] e =
        [
            new(At(10), Dev, "sai-do-pc:desligou", ""), new(At(11), Dev, "sai-do-pc:voltou", ""),
            new(At(13), Dev, "sai-do-pc:desligou", ""),
        ];

        Assert.Equal(TimeSpan.FromMinutes(90), InsightsCalculator.AwayOffTime(e, At(13, 30)));
    }
}

public class HistoryStoreTests
{
    [Fact]
    public void Sem_conexao_desde_a_queda_mesmo_semanas_depois()
    {
        var path = Path.Combine(Path.GetTempPath(), $"meuclima-test-{Guid.NewGuid():N}.db");
        try
        {
            using var store = new HistoryStore(path);
            void Ler(DateTimeOffset em, bool conectado, string id = Dev) => store.Record(Snap(connected: conectado) with { Id = id, ReadAt = em });
            Assert.Null(store.DisconnectedSince(Dev));
            Ler(At(13), false);
            Assert.Null(store.DisconnectedSince(Dev));
            Ler(At(14), true);
            Assert.Null(store.DisconnectedSince(Dev));
            for (var d = 0; d < 30; d++) Ler(At(14, 5).AddDays(d), false);
            Ler(At(15), true, "outro");

            Assert.Equal(At(14, 5), store.DisconnectedSince(Dev));
            Assert.Null(store.DisconnectedSince("outro"));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Fact]
    public void Grava_e_le_leituras_clima_e_eventos()
    {
        var path = Path.Combine(Path.GetTempPath(), $"meuclima-test-{Guid.NewGuid():N}.db");
        try
        {
            using (var store = new HistoryStore(path))
            {
                store.Record(Snap(ambient: 25) with { ReadAt = At(14) });
                store.Record(Snap(ambient: 24, on: false) with { ReadAt = At(14, 1) });
                store.RecordOutside(At(14), 31.5);
                store.RecordEvent(At(14), Dev, "sai-do-pc:desligou", "x");

                var s = store.Samples(Dev, At(13));
                Assert.Equal(2, s.Count);
                Assert.Equal(25, s[0].AmbientC);
                Assert.False(s[1].On);
                Assert.Equal(31.5, Assert.Single(store.Outside(At(13))).TempC);
                Assert.Single(store.Events(At(13)));

                store.Prune(At(14, 1));
                Assert.Single(store.Samples(Dev, At(13)));
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }
}

public class OpenMeteoTests
{
    [Fact]
    public void Previsao_horaria_traz_a_sensacao_termica()
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse("""
            {"current":{"temperature_2m":28.1,"apparent_temperature":30.4,"relative_humidity_2m":61},
             "hourly":{"time":["2026-10-14T17:00","2026-10-14T18:00"],"temperature_2m":[29.0,30.2],"apparent_temperature":[31.5,null]}}
            """)!;

        var w = OpenMeteoClient.Parse(json, At(14));

        Assert.Equal(30.4, w.ApparentC);
        Assert.Equal(31.5, w.Hourly[0].ApparentC);
        Assert.Null(w.Hourly[1].ApparentC);
        Assert.Equal(new DateTimeOffset(2026, 10, 14, 17, 0, 0, TimeSpan.Zero), w.Hourly[0].Time);
        Assert.Null(w.DewPointC);
    }

    [Fact]
    public void Leitura_atual_traz_o_ponto_de_orvalho()
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse("""
            {"current":{"temperature_2m":21.0,"apparent_temperature":20.5,"relative_humidity_2m":80,"dew_point_2m":17.4},
             "hourly":{"time":[],"temperature_2m":[],"apparent_temperature":[]}}
            """)!;

        Assert.Equal(17.4, OpenMeteoClient.Parse(json, At(14)).DewPointC);
    }
}
