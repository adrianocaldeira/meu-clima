using MeuClima.Core.Devices;

namespace MeuClima.Core.Rules;

/// <param name="EmVoo">Comando saindo agora: a nuvem pode já ter aplicado.</param>
/// <param name="Toque">Clique seu neste campo que a nuvem ainda não respondeu: se falhar, o campo volta a ser do Conforto.</param>
public sealed record CampoAjustado(int Valor, DateTimeOffset Em, bool Visto = false, bool EmVoo = false, int? Toque = null);

/// <summary>O que o Conforto pôs num aparelho fora do normal: turbo ou ventilação baixa, sem econômico, alvo baixo.</summary>
/// <remarks>
/// Marcado quando o comando sai, não quando a regra decide. Só a leitura do aparelho ou uma escolha sua solta um
/// campo: comando aceito pode não ser aplicado. Vai para o disco, porque vale sem a regra e depois de reiniciar.
/// </remarks>
public sealed class AjusteDoConforto
{
    private const string Vent = "vent", Eco = "eco", Alvo = "alvo";

    /// <summary>Alvo do normal: a máxima da faixa.</summary>
    public int NormalC { get; set; }
    public Dictionary<string, CampoAjustado> Campos { get; set; } = [];
    /// <summary>Saiu da secagem ou do turbo sem o Conforto no comando: segue devolvendo até o fim.</summary>
    public bool Devolvendo { get; set; }

    /// <summary>O alvo está mais baixo só para esfriar rápido uma sala quente.</summary>
    public bool Arrancando { get; set; }

    /// <summary>Secando, em turbo ou arrancando: não pode ficar assim sem ninguém cuidando da hora de parar.</summary>
    public bool Especial => Campos.ContainsKey(Vent) || Arrancando;

    private static (string Nome, int Valor)? Campo(DeviceCommand c) => c switch
    {
        DeviceCommand.SetFan f => (Vent, (int)f.Fan),
        DeviceCommand.SetEnergySaving e => (Eco, e.On ? 1 : 0),
        DeviceCommand.SetTarget t => (Alvo, t.TargetC),
        _ => null,
    };

    private static int? Lido(DeviceSnapshot dev, string nome) => nome switch
    {
        Vent => (int)dev.Fan,
        Eco => dev.EnergySaving is { } e ? (e ? 1 : 0) : null,
        _ => dev.TargetC,
    };

    private bool Fora(string nome, int valor) => valor != nome switch { Vent => (int)FanSpeed.Auto, Eco => 1, _ => NormalC };

    /// <summary>Leitura mais nova que a marca e que já deveria mostrá-la: se diz outra coisa, o campo não é mais nosso.</summary>
    private static bool PodeSoltar(CampoAjustado c, DeviceSnapshot lida, TimeSpan confirmacao) =>
        !c.EmVoo && lida.ReadAt > c.Em && (c.Visto || lida.ReadAt - c.Em > confirmacao);

    public void Ler(DeviceSnapshot lida, TimeSpan confirmacao)
    {
        if (lida is not { Connected: true, On: true, Mode: AcMode.Cool }) return;
        foreach (var (nome, c) in Campos.ToList())
        {
            if (Lido(lida, nome) is not { } valor) continue;
            if (valor != c.Valor) { if (PodeSoltar(c, lida, confirmacao)) Campos.Remove(nome); }
            else if (lida.ReadAt >= c.Em) Campos[nome] = c with { Visto = true };
        }
    }

    /// <summary>O Conforto está no comando e o ar já está como ele quer: passa a responder por esses valores.</summary>
    public void Assumir(IReadOnlyList<DeviceCommand> quer, DeviceSnapshot lida, TimeSpan confirmacao)
    {
        var modo = quer.OfType<DeviceCommand.SetMode>().LastOrDefault()?.Mode ?? lida.Mode;
        if (!lida.On || lida.Mode != modo) return;
        bool Marca(string nome) => modo == AcMode.Cool || (modo == AcMode.FanOnly && nome == Vent);
        if (quer.Contains(new DeviceCommand.SetFan(FanSpeed.Turbo))) quer = [.. quer, new DeviceCommand.SetEnergySaving(false)];
        foreach (var c in quer)
        {
            if (Campo(c) is not var (nome, valor) || Lido(lida, nome) != valor) continue;
            var atual = Campos.GetValueOrDefault(nome);
            if (Marca(nome) && Fora(nome, valor))
            {
                Devolvendo = false;
                if (atual?.Valor != valor) Campos[nome] = new CampoAjustado(valor, lida.ReadAt, Visto: true);
            }
            else if (atual is not null && PodeSoltar(atual, lida, confirmacao)) Campos.Remove(nome);
        }
    }

    public sealed record Marca(DeviceCommand Comando, CampoAjustado Nova, CampoAjustado? Antes);

    public IReadOnlyList<Marca> Enviando(IReadOnlyList<DeviceCommand> plano, DeviceSnapshot dev, DateTimeOffset now)
    {
        var modo = plano.OfType<DeviceCommand.SetMode>().LastOrDefault()?.Mode ?? dev.Mode;
        if (modo is not (AcMode.Cool or AcMode.FanOnly)) return [];
        var marcas = new List<Marca>();
        foreach (var c in plano)
        {
            if (Campo(c) is not var (nome, valor) || !Fora(nome, valor) || (modo == AcMode.FanOnly && nome != Vent)) continue;
            var nova = new CampoAjustado(valor, now, EmVoo: true);
            marcas.Add(new Marca(c, nova, Campos.GetValueOrDefault(nome)));
            Campos[nome] = nova;
        }
        return marcas;
    }

    /// <summary>Comando que não saiu volta à marca anterior; o que você tocou durante o envio segue com você.</summary>
    public void Enviado(IReadOnlyList<Marca> marcas, IReadOnlyList<DeviceCommand> naoSairam)
    {
        foreach (var m in marcas)
        {
            var nome = Campo(m.Comando)!.Value.Nome;
            if (Campos.GetValueOrDefault(nome) is not { } atual || atual with { Toque = null } != m.Nova) continue;
            if (!naoSairam.Contains(m.Comando)) Campos[nome] = atual with { EmVoo = false };
            else if (m.Antes is { } antes) Campos[nome] = antes with { Toque = atual.Toque };
            else Campos.Remove(nome);
        }
    }

    /// <summary>Você mexeu no aparelho: os campos tocados são seus; secagem ou turbo em andamento passa a ser devolvido.</summary>
    /// <param name="clique">Pedido pelo app, ainda sem resposta da nuvem: o campo só muda de dono em <see cref="TerminarToque"/>.</param>
    public void Tocar(IReadOnlyList<DeviceCommand> tocados, int? clique = null)
    {
        // Alvo escolhido por você, mesmo sem resposta da nuvem: religar o econômico atrapalharia a escolha.
        if (tocados.Any(c => c is DeviceCommand.SetTarget)) Arrancando = false;
        Devolvendo |= Especial;
        foreach (var c in tocados)
        {
            if (Campo(c) is not var (nome, _) || Campos.GetValueOrDefault(nome) is not { } atual) continue;
            if (clique is null) Campos.Remove(nome);
            else Campos[nome] = atual with { Toque = clique };
        }
    }

    public void TerminarToque(DeviceCommand c, int clique, bool aceito)
    {
        if (Campo(c) is not var (nome, _) || Campos.GetValueOrDefault(nome) is not { Toque: { } toque } atual) return;
        if (aceito) Campos.Remove(nome);
        else if (toque == clique) Campos[nome] = atual with { Toque = null };
    }

    /// <summary>Comandos que levam o ar ao normal: só os campos que ainda estão como o Conforto deixou.</summary>
    /// <remarks>
    /// Ventilação primeiro: o ar recusa o econômico em Turbo. Alvo e econômico só existem no Frio. Ventilar em baixa é
    /// normal; a marca fica porque o ar guarda a ventilação e voltaria ao Frio com ela.
    /// </remarks>
    public IReadOnlyList<DeviceCommand> Devolucao(DeviceSnapshot dev)
    {
        if (!dev.On) return [];
        bool Nosso(string nome) => Campos.TryGetValue(nome, out var c) && c.Toque is null && (c.EmVoo || Lido(dev, nome) == c.Valor);
        var cmds = new List<DeviceCommand>();
        if (Nosso(Vent) && (dev.Mode != AcMode.FanOnly || dev.Fan == FanSpeed.Turbo)) cmds.Add(new DeviceCommand.SetFan(FanSpeed.Auto));
        if (dev.Mode != AcMode.Cool) return cmds;
        if (Nosso(Eco) && (cmds.Count > 0 || dev.Fan != FanSpeed.Turbo)) cmds.Add(new DeviceCommand.SetEnergySaving(true));
        if (Nosso(Alvo)) cmds.Add(new DeviceCommand.SetTarget(NormalC));
        return cmds;
    }

    public void Carregado()
    {
        foreach (var (nome, c) in Campos.ToList()) Campos[nome] = c with { EmVoo = false, Toque = null };
    }
}
