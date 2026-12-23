using MeuClima.Core.Devices;
using MeuClima.Core.Rules;
using MeuClima.Core.Sensors;
using static MeuClima.Core.Devices.DeviceCommand;
using static MeuClima.Core.Tests.TestKit;

namespace MeuClima.Core.Tests;

/// <summary>Quando o Conforto deixa de cuidar do ar, secagem, turbo e alvo baixo não ficam para trás.</summary>
public class DevolucaoTests
{
    private sealed class Casa
    {
        private readonly FakeHistory _historico = new();
        private DeviceSnapshot? _anterior;
        public DeviceSnapshot Ar = Snap(on: false, target: 24, fan: FanSpeed.Auto, eco: true);
        public double Temp = 23, Umidade = 74;
        public PresenceState Presenca = PresenceState.Present;
        public bool LeituraVelha;
        /// <summary>A nuvem aceita e o ar não aplica.</summary>
        public bool Perde;
        public Func<DeviceCommand, bool> Recusa = _ => false;
        public List<DeviceCommand> Enviados { get; } = [];
        public ConfortoRule Conforto { get; private set; }
        public RuleEngine Motor { get; private set; }

        public Casa(ConfortoConfig? cfg = null, params IRule[] outras)
        {
            Conforto = new ConfortoRule(cfg ?? new ConfortoConfig(Dev));
            Motor = new RuleEngine([Conforto, .. outras]);
        }

        public DeviceSnapshot Leitura(DateTimeOffset t) =>
            Ar with { AmbientC = Temp, Room = new RoomReading(Temp, Umidade, 100, t), ReadAt = LeituraVelha ? t.AddMinutes(-4) : t };

        public void Rodar(int de, int ate, Action<int>? antes = null)
        {
            for (var m = de; m <= ate; m++)
            {
                antes?.Invoke(m);
                var t = Min(m);
                var lida = Leitura(t);
                if (_anterior is { } a) Motor.ObserveReading(a, lida, t);
                _anterior = lida;
                _historico.All.Add(new HistorySample(t, true, Ar.On, Ar.Mode, Temp, Ar.TargetC));
                foreach (var p in Motor.Evaluate(new RuleContext(t, Brt, Clima(30), new Dictionary<string, DeviceSnapshot> { [Dev] = lida }, Presenca, _historico)).Commands)
                {
                    var marcas = Motor.Enviando(p, Motor.Expected(lida, t), t);
                    var aceitos = p.Commands.TakeWhile(c => !Recusa(c)).ToList();
                    Motor.Enviado(Dev, marcas, [.. p.Commands.Skip(aceitos.Count)]);
                    if (aceitos.Count == 0) continue;
                    Motor.RecordSent(Dev, aceitos, t);
                    Enviados.AddRange(aceitos);
                    if (!Perde) Ar = aceitos.Aggregate(Ar, (s, c) => c.ApplyTo(s));
                }
            }
        }

        public void SairDoPc(int de, int ate) => Rodar(de, ate, m => Presenca = new PresenceState(true, TimeSpan.FromMinutes(m - de + 1), true));

        /// <summary>Como o ClimateService: avisa o motor, recria com o estado salvo e copia o que estava em andamento.</summary>
        public void TrocarRegra(ConfortoConfig? nova)
        {
            Motor.RuleChanging(Conforto.Cfg.Id, nova);
            var estado = Conforto.SaveState();
            var anterior = Motor;
            Conforto = new ConfortoRule(nova ?? Conforto.Cfg);
            Conforto.LoadState(estado);
            Motor = new RuleEngine(nova is null ? [] : [Conforto]);
            Motor.CopyRuntimeFrom(anterior);
        }

        public void ReiniciarApp()
        {
            var salvo = Motor.SavePauses();
            Motor = new RuleEngine(Motor.Rules);
            Motor.LoadPauses(salvo);
            _anterior = null;
        }

        /// <param name="falha">A nuvem não aceita o clique.</param>
        public void Clicar(int minuto, DeviceCommand cmd, bool falha = false)
        {
            var plano = CommandPlanner.Plan(Motor.Expected(Leitura(Min(minuto)), Min(minuto)), [cmd]);
            Assert.NotEmpty(plano);
            var clique = Motor.Clicar(Dev, plano, Min(minuto));
            Motor.CliqueTerminou(clique, falha ? [] : plano, null);
            if (!falha) Ar = plano.Aggregate(Ar, (s, c) => c.ApplyTo(s));
        }

        public IReadOnlyList<DeviceCommand> AoSairDoApp(int minuto) => Motor.Devolucao(Motor.Expected(Leitura(Min(minuto)), Min(minuto)));

        public (FanSpeed, int?, bool?) Ajuste => (Ar.Fan, Ar.TargetC, Ar.EnergySaving);
    }

    private static readonly (FanSpeed, int?, bool?) Normal = (FanSpeed.Auto, 24, true);

    private static DateTimeOffset Min(int m) => At(14).AddMinutes(m);

    private static Casa Secando(ConfortoConfig? cfg = null, params IRule[] outras)
    {
        var c = new Casa(cfg, outras);
        c.Rodar(0, 15);
        c.Conforto.Secar(Min(15));
        c.Rodar(16, 20);
        c.Umidade = 66;
        Assert.Equal((FanSpeed.Low, (int?)21, (bool?)false), c.Ajuste);
        return c;
    }

    private static Casa EmTurbo(params IRule[] outras)
    {
        var c = new Casa(null, outras) { Temp = 28, Umidade = 75 };
        c.Rodar(0, 5);
        Assert.Equal(FanSpeed.Turbo, c.Ar.Fan);
        return c;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Regra_desligada_ou_excluida_no_meio_da_secagem_devolve_o_ar(bool desligada)
    {
        var c = Secando();
        c.TrocarRegra(desligada ? c.Conforto.Cfg with { Enabled = false } : null);
        c.Rodar(21, 25);
        Assert.Equal(Normal, c.Ajuste);
        Assert.True(c.Ar.On);
    }

    [Fact]
    public void Regra_desligada_no_turbo_devolve_o_ar()
    {
        var c = EmTurbo();
        c.TrocarRegra(c.Conforto.Cfg with { Enabled = false });
        c.Rodar(6, 10);
        Assert.Equal(Normal, c.Ajuste);
    }

    [Fact]
    public void Regra_que_passa_para_outro_aparelho_devolve_o_antigo_e_comeca_do_zero()
    {
        var c = Secando();
        c.TrocarRegra(c.Conforto.Cfg with { DeviceId = "dev-quarto" });
        c.Rodar(21, 25);
        Assert.Equal(Normal, c.Ajuste);
        Assert.Null(c.Conforto.State.SecandoDesde);
    }

    [Fact]
    public void Editar_a_regra_sem_desligar_nao_interrompe_a_secagem()
    {
        var c = Secando();
        c.TrocarRegra(c.Conforto.Cfg with { MaxTurboMin = 20 });
        c.Rodar(21, 25);
        Assert.Equal(FanSpeed.Low, c.Ar.Fan);
    }

    [Fact]
    public void Pausa_durante_a_secagem_devolve_o_ar_e_depois_nao_mexe_mais()
    {
        var c = Secando();
        c.Motor.PauseByUser(Dev, Min(260));
        c.Rodar(21, 23);
        Assert.Equal(Normal, c.Ajuste);
        c.Enviados.Clear();
        c.Rodar(24, 200);
        Assert.Empty(c.Enviados);
    }

    [Fact]
    public void Clique_durante_a_secagem_devolve_so_o_que_voce_nao_escolheu()
    {
        var c = Secando();
        c.Clicar(20, new SetTarget(20));
        c.Rodar(21, 79);
        Assert.Equal((FanSpeed.Auto, (int?)20, (bool?)true), c.Ajuste);
    }

    [Fact]
    public void Ajuste_no_controle_enquanto_a_nuvem_recusa_a_devolucao_vale_mais_que_ela()
    {
        var c = Secando();
        c.Recusa = _ => true;
        c.Ar = c.Ar with { Fan = FanSpeed.High };
        c.Rodar(21, 23);
        c.Ar = c.Ar with { TargetC = 19 };
        c.Recusa = _ => false;
        c.Rodar(24, 70);
        Assert.Equal((FanSpeed.High, (int?)19, (bool?)true), c.Ajuste);
    }

    [Fact]
    public void Clique_enquanto_a_nuvem_recusa_a_devolucao_vale_mais_que_ela()
    {
        var c = Secando();
        c.Clicar(20, new SetFan(FanSpeed.High));
        c.Recusa = _ => true;
        c.Rodar(21, 23);
        c.Clicar(24, new SetTarget(19));
        c.Recusa = _ => false;
        c.Rodar(24, 70);
        Assert.Equal((FanSpeed.High, (int?)19, (bool?)true), c.Ajuste);
    }

    [Fact]
    public void Desligar_na_secagem_e_religar_nao_traz_o_alvo_gelado_de_volta()
    {
        var c = Secando();
        c.Clicar(20, new Power(false));
        c.Rodar(21, 30);
        c.Clicar(31, new Power(true));
        c.Rodar(31, 40);
        Assert.Equal(Normal, c.Ajuste);
    }

    [Fact]
    public void Leitura_velha_antes_de_bloquear_a_tela_nao_esquece_a_devolucao()
    {
        var c = Secando();
        c.LeituraVelha = true;
        c.Rodar(21, 22);
        c.LeituraVelha = false;
        c.SairDoPc(23, 60);
        Assert.Equal(Normal, c.Ajuste);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Modo_noite_parte_do_alvo_normal_e_nao_do_alvo_da_secagem_ou_do_turbo(bool secando)
    {
        var noite = new ModoNoiteRule(new ModoNoiteConfig(Dev));
        var c = secando ? Secando(null, noite) : EmTurbo(noite);
        var agora = secando ? 20 : 5;
        noite.Activate(Min(agora), null);
        c.Rodar(agora + 1, agora + 3);
        Assert.True(c.Ar.TargetC >= 24, $"alvo {c.Ar.TargetC}");
        Assert.Equal((FanSpeed.Auto, (bool?)true), (c.Ar.Fan, c.Ar.EnergySaving));
    }

    [Fact]
    public void Ausencia_longa_no_turbo_termina_no_economico_e_na_maxima()
    {
        var c = EmTurbo();
        c.SairDoPc(6, 8);
        Assert.Equal(FanSpeed.Auto, c.Ar.Fan);
        c.Rodar(9, 60, m => c.Presenca = new PresenceState(true, TimeSpan.FromMinutes(m - 5), true));
        Assert.Equal(Normal, c.Ajuste);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Alvo_baixado_pela_umidade_volta_a_maxima_na_ausencia_longa_e_no_fim_da_agenda(bool agenda)
    {
        var c = new Casa(agenda ? new ConfortoConfig(Dev, Schedule: new(Enum.GetValues<DayOfWeek>(), new(8, 0), new(14, 45))) : null) { Temp = 25.5, Umidade = 70 };
        c.Rodar(0, 44);
        Assert.True(c.Ar.TargetC < 24);
        if (agenda) c.Rodar(45, 60);
        else c.SairDoPc(45, 80);
        Assert.Equal(Normal, c.Ajuste);
    }

    [Fact]
    public void Uma_leitura_velha_nao_gera_comando_nenhum()
    {
        var c = new Casa { Temp = 25, Umidade = 65 };
        // Até o alvo parar de descer: dali em diante, qualquer comando é efeito da leitura velha.
        c.Rodar(0, 100);
        c.Enviados.Clear();
        c.LeituraVelha = true;
        c.Rodar(101, 101);
        c.LeituraVelha = false;
        c.Rodar(102, 130);
        Assert.Empty(c.Enviados);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Turbo_que_voce_escolheu_fica_mesmo_que_a_regra_quisesse_turbo_e_a_nuvem_recusasse(bool peloControle)
    {
        var c = new Casa { Temp = 28, Umidade = 75, Recusa = _ => true };
        c.Ar = c.Ar with { On = true };
        c.Rodar(0, 5);
        c.Recusa = _ => false;
        if (peloControle) c.Ar = c.Ar with { Fan = FanSpeed.Turbo, EnergySaving = false };
        else c.Clicar(6, new SetFan(FanSpeed.Turbo));
        c.Rodar(6, 40);
        Assert.Equal(FanSpeed.Turbo, c.Ar.Fan);
        Assert.DoesNotContain(c.AoSairDoApp(40), x => x is SetFan);
    }

    [Fact]
    public void Trocar_de_turbo_para_alta_e_de_volta_faz_o_turbo_ser_seu()
    {
        var c = EmTurbo();
        c.Clicar(6, new SetFan(FanSpeed.High));
        c.Clicar(6, new SetFan(FanSpeed.Turbo));
        c.Rodar(6, 10);
        Assert.Equal(FanSpeed.Turbo, c.Ar.Fan);
        Assert.DoesNotContain(c.AoSairDoApp(10), x => x is SetFan);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Devolucao_aceita_que_o_ar_nao_aplicou_e_refeita(bool pausa)
    {
        var c = EmTurbo();
        if (pausa) c.Motor.PauseByUser(Dev, Min(245));
        void Fora(int m) => c.Presenca = pausa ? PresenceState.Present : new PresenceState(true, TimeSpan.FromMinutes(m - 5), true);
        c.Perde = true;
        c.Rodar(6, 6, Fora);
        c.Perde = false;
        c.Rodar(7, 60, Fora);
        Assert.Equal(Normal, c.Ajuste);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pausa_depois_de_a_fase_mudar_ainda_tira_o_ar_do_turbo(bool leituraVelha)
    {
        var c = EmTurbo();
        if (leituraVelha) c.LeituraVelha = true;
        else (c.Temp, c.Umidade, c.Recusa) = (21.5, 50, _ => true);
        c.Rodar(6, 7);
        (c.LeituraVelha, c.Recusa) = (false, _ => false);
        c.Motor.PauseByUser(Dev, Min(247));
        c.Rodar(8, 60);
        Assert.Equal(Normal, c.Ajuste);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Trocar_para_quente_no_turbo_tira_a_ventilacao_do_turbo(bool clique)
    {
        var c = EmTurbo();
        if (clique) c.Clicar(6, new SetMode(AcMode.Heat));
        else c.Ar = c.Ar with { Mode = AcMode.Heat };
        c.Rodar(7, 60);
        Assert.Equal((AcMode.Heat, FanSpeed.Auto), (c.Ar.Mode, c.Ar.Fan));
    }

    [Fact]
    public void Ventilar_e_voltar_ao_frio_pelo_controle_no_turbo_volta_ao_normal()
    {
        var c = EmTurbo();
        c.Ar = c.Ar with { Mode = AcMode.FanOnly };
        c.Rodar(6, 10);
        c.Ar = c.Ar with { Mode = AcMode.Cool };
        c.Rodar(11, 30);
        Assert.Equal(Normal, c.Ajuste);
    }

    [Fact]
    public void Secagem_desligada_pelo_bloqueio_nao_volta_gelada_ao_religar_no_controle_durante_a_pausa()
    {
        var c = Secando(null, new SaiDoPcRule(new SaiDoPcConfig(Dev)));
        c.SairDoPc(21, 25);
        Assert.False(c.Ar.On);
        c.Presenca = PresenceState.Present;
        c.Motor.PauseByUser(Dev, Min(266));
        c.Ar = c.Ar with { On = true };
        c.Rodar(27, 60);
        Assert.Equal(Normal, c.Ajuste);
    }

    [Fact]
    public void Regra_desligada_com_o_ar_desligado_devolve_quando_ele_for_religado()
    {
        var c = Secando();
        c.Clicar(20, new Power(false));
        c.Rodar(21, 22);
        c.TrocarRegra(c.Conforto.Cfg with { Enabled = false });
        c.Clicar(24, new Power(true));
        c.Rodar(24, 40);
        Assert.Equal(Normal, c.Ajuste);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Regra_desligada_e_app_fechado_antes_da_devolucao_ainda_devolve(bool reabre)
    {
        var c = EmTurbo();
        c.TrocarRegra(c.Conforto.Cfg with { Enabled = false });
        if (!reabre)
        {
            Assert.Contains(new SetFan(FanSpeed.Auto), c.AoSairDoApp(6));
            return;
        }
        c.ReiniciarApp();
        c.Rodar(7, 30);
        Assert.Equal(Normal, c.Ajuste);
    }

    [Fact]
    public void Nuvem_fora_por_mais_de_meia_hora_na_pausa_nao_faz_desistir_da_devolucao()
    {
        var c = EmTurbo();
        c.Motor.PauseByUser(Dev, Min(246));
        c.Recusa = _ => true;
        c.Rodar(6, 60);
        c.Recusa = _ => false;
        c.Rodar(61, 70);
        Assert.Equal(Normal, c.Ajuste);
    }

    [Fact]
    public void Turbo_seu_nao_impede_o_alvo_de_voltar_a_maxima_na_ausencia_longa()
    {
        var c = new Casa { Temp = 25.5, Umidade = 70 };
        c.Rodar(0, 44);
        c.Clicar(45, new SetFan(FanSpeed.Turbo));
        c.Recusa = x => x is SetEnergySaving { On: true } && c.Ar.Fan == FanSpeed.Turbo;
        c.Rodar(46, 200, m => c.Presenca = new PresenceState(true, TimeSpan.FromMinutes(m - 45), true));
        Assert.Equal(24, c.Ar.TargetC);
    }

    [Fact]
    public void Clique_e_saida_no_meio_do_envio_contam_com_o_comando_que_ja_saiu()
    {
        var motor = new RuleEngine([new ConfortoRule(new ConfortoConfig(Dev))]);
        var ar = Snap(on: true, target: 24, fan: FanSpeed.Auto, eco: true) with { ReadAt = At(14) };
        IReadOnlyList<DeviceCommand> plano = [new SetFan(FanSpeed.Low), new SetEnergySaving(false), new SetTarget(21)];

        var marcas = motor.Enviando(new PlannedCommands(Dev, "Conforto", plano), ar, At(14));
        Assert.Equal([new SetFan(FanSpeed.Auto), new SetEnergySaving(true), new SetTarget(24)], motor.Devolucao(ar));

        motor.Clicar(Dev, [new SetTarget(21)], At(14));
        motor.Enviado(Dev, marcas, []);
        Assert.Equal([new SetFan(FanSpeed.Auto), new SetEnergySaving(true)],
            motor.Devolucao(ar with { Fan = FanSpeed.Low, EnergySaving = false, TargetC = 21 }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Clique_que_a_nuvem_recusa_nao_deixa_o_turbo_sem_dono_nem_conta_como_ajuste_no_controle(bool pausa)
    {
        var c = EmTurbo();
        c.Clicar(6, new SetFan(FanSpeed.High), falha: true);
        var ate = c.Motor.PausedUntil(Dev, Min(6));
        if (pausa) c.Motor.PauseByUser(Dev, (ate = Min(246)).Value);
        Assert.Contains(new SetFan(FanSpeed.Auto), c.AoSairDoApp(6));
        c.Rodar(7, 60);
        Assert.Equal(Normal, c.Ajuste);
        Assert.Equal(ate, c.Motor.PausedUntil(Dev, Min(60)));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    public void Dois_cliques_seguidos_na_ventilacao_so_devolvem_se_os_dois_falharem(bool primeiro, bool segundo, bool devolve)
    {
        var motor = MotorQueEnviouBaixa();
        var a = motor.Clicar(Dev, [new SetFan(FanSpeed.High)], At(14, 1));
        var b = motor.Clicar(Dev, [new SetFan(FanSpeed.Middle)], At(14, 1));
        var baixa = NoFrio with { Fan = FanSpeed.Low };
        Assert.DoesNotContain(motor.Devolucao(baixa), x => x is SetFan);
        motor.CliqueTerminou(a, primeiro ? a.Comandos : [], null);
        Assert.DoesNotContain(motor.Devolucao(baixa), x => x is SetFan);
        motor.CliqueTerminou(b, segundo ? b.Comandos : [], null);
        Assert.Equal(devolve, motor.Devolucao(baixa).Contains(new SetFan(FanSpeed.Auto)));
        var esperada = segundo ? FanSpeed.Middle : primeiro ? FanSpeed.High : FanSpeed.Low;
        Assert.Equal(esperada, motor.Expected(NoFrio with { ReadAt = At(14, 1) }, At(14, 1)).Fan);
    }

    [Fact]
    public void Clique_sem_resposta_da_nuvem_deixa_a_leitura_decidir()
    {
        var motor = MotorQueEnviouBaixa();
        var clique = motor.Clicar(Dev, [new SetFan(FanSpeed.High)], At(14, 1));
        motor.CliqueTerminou(clique, [], clique.Comandos[0]);
        Assert.Equal(FanSpeed.High, motor.Expected(NoFrio with { Fan = FanSpeed.Low }, At(14, 2)).Fan);
        Assert.Contains(new SetFan(FanSpeed.Auto), motor.Devolucao(NoFrio with { Fan = FanSpeed.Low }));
        Ler(motor, At(14, 5), NoFrio with { Fan = FanSpeed.High });
        Assert.DoesNotContain(motor.Devolucao(NoFrio with { Fan = FanSpeed.Low }), x => x is SetFan);
    }

    [Fact]
    public void Clique_que_falha_enquanto_a_regra_envia_nao_vira_ajuste_no_controle()
    {
        var motor = new RuleEngine([new ConfortoRule(new ConfortoConfig(Dev))]);
        var ar = NoFrio with { ReadAt = At(14) };
        IReadOnlyList<DeviceCommand> plano = [new SetFan(FanSpeed.Turbo)];
        var antes = motor.Pendentes(Dev);
        var marcas = motor.Enviando(new PlannedCommands(Dev, "Conforto", plano), ar, At(14));
        var clique = motor.Clicar(Dev, [new SetFan(FanSpeed.High)], At(14));
        motor.RecordSent(Dev, plano, At(14), antes);
        motor.Enviado(Dev, marcas, []);
        motor.CliqueTerminou(clique, [], null);

        var turbo = ar with { Fan = FanSpeed.Turbo, ReadAt = At(14, 1) };
        Assert.False(motor.ObserveReading(ar, turbo, At(14, 1)));
        Assert.Contains(new SetFan(FanSpeed.Auto), motor.Devolucao(turbo));
        Assert.DoesNotContain(motor.Devolucao(turbo with { Fan = FanSpeed.High }), x => x is SetFan);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Frio_escolhido_depois_que_a_secagem_terminou_ventilando_volta_ao_normal(bool pausaLonga)
    {
        var c = Secando();
        (c.Umidade, c.Temp) = (54, 21.2);
        c.Rodar(21, 60);
        Assert.Equal(AcMode.FanOnly, c.Ar.Mode);
        c.Enviados.Clear();
        c.Motor.PauseByUser(Dev, Min(62));
        c.Rodar(61, 61);
        Assert.Empty(c.Enviados);
        c.Clicar(62, new SetMode(AcMode.Cool));
        if (pausaLonga) c.Motor.PauseByUser(Dev, Min(300));
        c.Rodar(62, 110);
        Assert.Equal(Normal, c.Ajuste);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ausente_que_devolve_o_ajuste_anterior_nao_traz_o_turbo_do_conforto(bool turboSeu)
    {
        var c = new Casa(new ConfortoConfig(Dev, RequirePresence: false, Schedule: new(Enum.GetValues<DayOfWeek>(), new(8, 0), new(15, 0))),
            new SaiDoPcRule(new SaiDoPcConfig(Dev, RestoreOnReturn: true))) { Temp = 28, Umidade = 75 };
        c.Rodar(0, 5);
        Assert.Equal(FanSpeed.Turbo, c.Ar.Fan);
        if (turboSeu)
        {
            c.Clicar(6, new SetFan(FanSpeed.High));
            c.Clicar(6, new SetFan(FanSpeed.Turbo));
            c.Motor.Resume(Dev);
        }
        c.Rodar(7, 90, m => c.Presenca = new PresenceState(true, TimeSpan.FromMinutes(m + 15)));
        Assert.False(c.Ar.On);
        c.Presenca = PresenceState.Present;
        c.Rodar(91, 150);
        Assert.True(c.Ar.On);
        if (turboSeu) Assert.Equal(FanSpeed.Turbo, c.Ar.Fan);
        else Assert.Equal((FanSpeed.Auto, (int?)24), (c.Ar.Fan, c.Ar.TargetC));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Mexer_na_ventilacao_com_a_sala_quente_nao_prende_o_alvo_baixo(bool peloApp)
    {
        var c = new Casa(new ConfortoConfig(Dev) { TurboFromC = 30 }) { Temp = 28, Umidade = 50 };
        c.Rodar(0, 14);
        Assert.Equal(((int?)22, (bool?)false), (c.Ar.TargetC, c.Ar.EnergySaving));

        if (peloApp)
        {
            var clique = c.Motor.Clicar(Dev, [new SetFan(FanSpeed.High)], Min(14));
            c.Motor.CliqueTerminou(clique, clique.Comandos, null);
        }
        c.Ar = c.Ar with { Fan = FanSpeed.High };
        c.Rodar(15, 20);

        Assert.NotNull(c.Motor.PausedUntil(Dev, Min(20)));
        Assert.Equal((FanSpeed.High, (int?)24, (bool?)true), (c.Ar.Fan, c.Ar.TargetC, c.Ar.EnergySaving));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Alvo_escolhido_por_voce_com_a_sala_quente_fica_e_sem_o_economico(bool peloApp)
    {
        var c = new Casa(new ConfortoConfig(Dev) { TurboFromC = 30 }) { Temp = 28, Umidade = 50 };
        c.Rodar(0, 14);

        if (peloApp)
        {
            var clique = c.Motor.Clicar(Dev, [new SetTarget(21)], Min(14));
            c.Motor.CliqueTerminou(clique, clique.Comandos, null);
        }
        c.Ar = c.Ar with { TargetC = 21 };
        c.Rodar(15, 40);

        Assert.Equal(((int?)21, (bool?)false), (c.Ar.TargetC, c.Ar.EnergySaving));
    }

    [Fact]
    public void Alvo_escolhido_por_clique_sem_resposta_nao_religa_o_economico()
    {
        var c = new Casa(new ConfortoConfig(Dev) { TurboFromC = 30 }) { Temp = 28, Umidade = 50 };
        c.Rodar(0, 14);

        var clique = c.Motor.Clicar(Dev, [new SetTarget(19)], Min(14));
        c.Motor.RecordSent(Dev, clique.Comandos, Min(14), incerto: clique.Comandos[0]);
        c.Motor.CliqueTerminou(clique, [], clique.Comandos[0]);
        c.Rodar(15, 15);
        c.Ar = c.Ar with { TargetC = 19 };
        c.Rodar(16, 40);

        Assert.Equal(((int?)19, (bool?)false), (c.Ar.TargetC, c.Ar.EnergySaving));
    }

    [Fact]
    public void Reabrir_o_app_na_pausa_ainda_devolve_o_alvo_baixo_do_arranque()
    {
        var c = new Casa(new ConfortoConfig(Dev) { TurboFromC = 30 }) { Temp = 28, Umidade = 50 };
        c.Rodar(0, 14);
        c.Motor.Clicar(Dev, [new SetFan(FanSpeed.High)], Min(14));
        c.Ar = c.Ar with { Fan = FanSpeed.High };

        c.ReiniciarApp();
        c.Rodar(15, 20);

        Assert.Equal((FanSpeed.High, (int?)24, (bool?)true), (c.Ar.Fan, c.Ar.TargetC, c.Ar.EnergySaving));
    }

    [Fact]
    public void Pausa_sua_com_o_alvo_baixado_pela_umidade_volta_a_maxima()
    {
        var c = new Casa { Temp = 25.5, Umidade = 70 };
        c.Rodar(0, 44);
        Assert.True(c.Ar.TargetC < 24);
        c.Motor.PauseByUser(Dev, Min(290));
        c.Rodar(45, 50);
        Assert.Equal(Normal, c.Ajuste);
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(2, 4)]
    [InlineData(5, 10)]
    public void Devolucao_ao_suspender_nao_vira_ajuste_no_controle_na_volta(int intervaloMin, int suspensoMin)
    {
        var motor = MotorQueEnviouBaixa();
        motor.ConfirmationWindow = TimeSpan.FromMinutes(Math.Max(3, intervaloMin + 1));
        motor.MaxObservationGap = TimeSpan.FromMinutes(Math.Max(3, 2 * intervaloMin + 1));
        var antes = NoFrio with { Fan = FanSpeed.Low, EnergySaving = false, ReadAt = At(14, 1) };
        motor.RecordSent(Dev, motor.Devolucao(antes), At(14, 1).AddSeconds(5));
        var volta = At(14, 1).AddMinutes(suspensoMin);
        motor.Expected(antes, volta);
        Assert.False(motor.ObserveReading(antes, NoFrio with { ReadAt = volta }, volta));
        // Diferente do pedido, ou numa leitura seguinte, continua sendo você.
        var depois = volta.AddMinutes(intervaloMin);
        Assert.True(motor.ObserveReading(NoFrio with { ReadAt = volta }, NoFrio with { TargetC = 20, ReadAt = depois }, depois));
    }

    private static readonly DeviceSnapshot NoFrio = Snap(on: true, target: 24, fan: FanSpeed.Auto, eco: true);

    /// <summary>Motor que acabou de enviar a ventilação baixa, sem econômico, às 14h.</summary>
    private static RuleEngine MotorQueEnviouBaixa()
    {
        var motor = new RuleEngine([new ConfortoRule(new ConfortoConfig(Dev) { RequirePresence = false })]);
        IReadOnlyList<DeviceCommand> plano = [new SetFan(FanSpeed.Low), new SetEnergySaving(false)];
        motor.Enviado(Dev, motor.Enviando(new PlannedCommands(Dev, "Conforto", plano), NoFrio with { ReadAt = At(14) }, At(14)), []);
        motor.RecordSent(Dev, plano, At(14));
        motor.Pause(Dev, At(18));
        return motor;
    }

    private static void Ler(RuleEngine motor, DateTimeOffset t, DeviceSnapshot lida) =>
        motor.Evaluate(Ctx(t, 30, lida, readAt: t));

    [Fact]
    public void Leitura_atrasada_nao_faz_esquecer_o_que_acabou_de_ser_enviado()
    {
        var motor = MotorQueEnviouBaixa();
        Ler(motor, At(14, 1), NoFrio);
        Assert.Contains(new SetFan(FanSpeed.Auto), motor.Devolucao(NoFrio with { Fan = FanSpeed.Low }));
    }

    [Fact]
    public void Campo_que_a_leitura_mostrou_diferente_deixa_de_ser_do_conforto()
    {
        var motor = MotorQueEnviouBaixa();
        Ler(motor, At(14, 1), NoFrio with { Fan = FanSpeed.Low, EnergySaving = false });
        // Econômico religado e desligado por você no controle: não conta como ajuste manual, só a leitura mostra.
        Ler(motor, At(14, 2), NoFrio with { Fan = FanSpeed.Low });
        Assert.Equal([new SetFan(FanSpeed.Auto)], motor.Devolucao(NoFrio with { Fan = FanSpeed.Low, EnergySaving = false }));
    }

    [Fact]
    public void Ventilacao_mudada_no_controle_antes_de_a_leitura_confirmar_a_da_regra_passa_a_ser_sua()
    {
        var motor = MotorQueEnviouBaixa();
        var alta = NoFrio with { Fan = FanSpeed.High, ReadAt = At(14, 1) };
        Assert.True(motor.ObserveReading(NoFrio with { ReadAt = At(14) }, alta, At(14, 1)));
        Assert.DoesNotContain(motor.Devolucao(NoFrio with { Fan = FanSpeed.Low }), c => c is SetFan);
    }
}
