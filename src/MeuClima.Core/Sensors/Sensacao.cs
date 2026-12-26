namespace MeuClima.Core.Sensors;

/// <summary>Sensação dentro de casa: a temperatura corrigida pela umidade, igual a ela em 50%.</summary>
/// <remarks>
/// Sentado, perto de 25 °C, 10 pontos de umidade equivalem a cerca de 0,3 °C (Nevins, 1966; o PMV da ISO 7730 dá 0,22
/// a 0,25). A temperatura aparente de Steadman, usada até a 0.7.1, dava quase 1 °C e fazia o ar esfriar demais em dia úmido.
/// </remarks>
public static class Sensacao
{
    public const double GrausPorPonto = 0.03;

    public static double Ajuste(double umidadePct) => GrausPorPonto * (umidadePct - 50);

    public static double Calcular(double tempC, double umidadePct) => Math.Round(tempC + Ajuste(umidadePct), 1);
}
