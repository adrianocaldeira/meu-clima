namespace MeuClima.Core.Sensors;

/// <summary>Diz se a placa de vídeo está trabalhando de verdade, pela média de uso, e não por um pico isolado.</summary>
public sealed class CargaGpu
{
    public static readonly TimeSpan Media = TimeSpan.FromMinutes(5);
    /// <summary>Sem leitura por mais que isto (PC suspenso, driver fora), a média antiga não vale.</summary>
    public static readonly TimeSpan Lacuna = TimeSpan.FromMinutes(10);
    public const double EntraPct = 40, SaiPct = 20;

    private DateTimeOffset? _desde, _ultima;
    private double _media;
    private bool _emCarga;

    public void Ler(DateTimeOffset em, double usoPct)
    {
        var dt = em - (_ultima ?? DateTimeOffset.MinValue);
        if (_ultima is null || dt > Lacuna || dt < TimeSpan.Zero) (_desde, _media, _emCarga) = (em, usoPct, false);
        else _media += (usoPct - _media) * Math.Min(1, dt / Media);
        _ultima = em;
        // Entra e sai em valores diferentes, para o limite da sala não alternar a cada leitura.
        _emCarga = _media >= (_emCarga ? SaiPct : EntraPct);
    }

    /// <summary>null enquanto não há leitura recente cobrindo o tempo da média.</summary>
    public bool? EmCarga(DateTimeOffset agora) =>
        _ultima is { } u && _desde is { } d && agora - u <= Lacuna && u - d >= Media ? _emCarga : null;
}
