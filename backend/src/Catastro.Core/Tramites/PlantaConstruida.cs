using System.Globalization;

namespace Catastro.Core.Tramites;

/// <summary>
/// RF-TRA-11: las construcciones caben en el terreno. Cada una ocupa de planta su área entre sus niveles; la suma no puede
/// pasar la superficie del terreno. Sin este tope, un área de 99,999 m² en un lote de 50 m² multiplicaba el avalúo.
/// </summary>
public static class PlantaConstruida
{
    /// <summary>Margen para el redondeo de áreas y superficies: 1 %.</summary>
    public const decimal Tolerancia = 1.01m;

    /// <summary>Planta total: la suma de área entre niveles, a dos decimales.</summary>
    public static decimal Planta(IEnumerable<(decimal AreaM2, short Niveles)> construcciones)
    {
        ArgumentNullException.ThrowIfNull(construcciones);
        return decimal.Round(construcciones.Where(c => c.Niveles > 0).Sum(c => c.AreaM2 / c.Niveles), 2);
    }

    private static string M2(decimal m2) => m2.ToString("#,##0.00", CultureInfo.InvariantCulture);

    /// <summary>Por qué no caben, o <c>null</c> si caben (o si no se sabe la superficie).</summary>
    public static string? PorQueNoCabe(decimal superficieM2, IEnumerable<(decimal AreaM2, short Niveles)> construcciones)
    {
        var planta = Planta(construcciones);
        if (superficieM2 <= 0 || planta <= superficieM2 * Tolerancia)
        {
            return null;
        }
        return $"Las construcciones ocupan {M2(planta)} m² de planta (área entre niveles) y el terreno mide {M2(superficieM2)} m². Revisa el área y los niveles";
    }
}
