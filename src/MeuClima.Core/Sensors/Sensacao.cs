namespace MeuClima.Core.Sensors;

/// <summary>Sensação dentro de casa: a temperatura corrigida pela umidade, igual a ela em 50%.</summary>
/// <remarks>
/// Fórmula da temperatura aparente (Steadman, sem vento), deslocada para a referência de 50%. Por volta de 24 °C,
/// 10 pontos de umidade mudam a sensação em cerca de 1 °C. O limite evita que a umidade sozinha comande o ar.
/// </remarks>
public static class Sensacao
{
    public const double AjusteMinC = -1;
    public const double AjusteMaxC = 2;

    public static double Ajuste(double tempC, double umidadePct)
    {
        var saturacao = 6.105 * Math.Exp(17.27 * tempC / (237.7 + tempC));
        return Math.Clamp(0.33 * saturacao * (umidadePct - 50) / 100, AjusteMinC, AjusteMaxC);
    }

    public static double Calcular(double tempC, double umidadePct) => Math.Round(tempC + Ajuste(tempC, umidadePct), 1);
}
