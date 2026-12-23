using MeuClima.Core.Devices;

namespace MeuClima.Core.Sensors;

/// <summary>Leitura do termômetro de ambiente (na mesa do PC).</summary>
public sealed record RoomReading(double TempC, double HumidityPct, int BatteryPct, DateTimeOffset At);

/// <summary>Motivo de o cômodo estar sem leitura de termômetro.</summary>
public enum RoomFalta
{
    /// <summary>Cômodo sem termômetro configurado.</summary>
    SemTermometro,
    /// <summary>Configurado, dentro do prazo para aparecer depois de abrir o app ou voltar da suspensão.</summary>
    Procurando,
    /// <summary>Configurado e sem sinal.</summary>
    SemSinal,
}

/// <summary>Anúncio BLE do Govee H5075: temperatura, umidade e bateria vão abertos nos dados de fabricante.</summary>
public static class GoveeH5075
{
    public const ushort CompanyId = 0xEC88;

    /// <summary>Null quando o anúncio não é de um H5075 ou vem incompleto.</summary>
    public static RoomReading? Decode(ushort companyId, ReadOnlySpan<byte> data, DateTimeOffset at)
    {
        if (companyId != CompanyId || data.Length < 5 || data[4] > 100) return null;
        // 3 bytes big-endian = temperatura × 10000 + umidade × 10; o bit alto marca temperatura negativa.
        var bruto = (data[1] << 16) | (data[2] << 8) | data[3];
        var negativa = (bruto & 0x800000) != 0;
        bruto &= 0x7FFFFF;
        var temp = bruto / 1000 / 10.0;
        return new RoomReading(negativa ? -temp : temp, bruto % 1000 / 10.0, data[4], at);
    }
}

/// <summary>Guarda a última leitura confiável do termômetro e decide se ela substitui a do aparelho.</summary>
/// <remarks>
/// Descarta valor fora de <see cref="MinC"/>..<see cref="MaxC"/> e salto de <see cref="SaltoC"/> que não se repete
/// na leitura seguinte: um anúncio falso ou corrompido não muda a decisão das regras sozinho.
/// </remarks>
public sealed class RoomSensorTracker
{
    public const double MinC = 5;
    public const double MaxC = 45;
    public const double SaltoC = 2;
    public const int BateriaFracaPct = 20;
    /// <summary>Sem leitura por mais que isto, as regras voltam ao sensor do aparelho.</summary>
    public static readonly TimeSpan SemSinal = TimeSpan.FromMinutes(10);

    private readonly Lock _lock = new();
    private RoomReading? _ultima;
    private RoomReading? _candidata;

    public RoomReading? Ultima
    {
        get { lock (_lock) return _ultima; }
    }

    /// <summary>True quando a leitura foi aceita.</summary>
    public bool Offer(RoomReading r)
    {
        lock (_lock)
        {
            if (r.TempC is < MinC or > MaxC || r.HumidityPct is < 0 or > 100) return false;
            if (_ultima is { } u && r.At - u.At < SemSinal && Math.Abs(r.TempC - u.TempC) >= SaltoC
                && !(_candidata is { } c && Math.Abs(r.TempC - c.TempC) < 1 && r.At - c.At < SemSinal))
            {
                _candidata = r;
                return false;
            }
            (_ultima, _candidata) = (r, null);
            return true;
        }
    }

    /// <summary>Leitura com menos de <see cref="SemSinal"/>, ou null.</summary>
    public RoomReading? Atual(DateTimeOffset now) => Ultima is { } u && now - u.At <= SemSinal ? u : null;

    /// <summary>Troca a leitura de dentro do aparelho pela do termômetro, quando ela está em dia.</summary>
    public static DeviceSnapshot Aplicar(DeviceSnapshot snap, RoomReading? mesa) =>
        mesa is null ? snap with { Room = null } : snap with { AmbientC = Math.Round(mesa.TempC, 1), Room = mesa };
}
