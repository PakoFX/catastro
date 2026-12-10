using System.Globalization;

namespace Catastro.Core.Pagos;

/// <summary>Algo que no cuadra en un cobro. Solo se sugiere revisarlo: no impide autorizar ni rechazar (#490).</summary>
/// <param name="Clave"><c>superficie</c> o <c>bloques</c>.</param>
public sealed record AvisoCobro(string Clave, string Mensaje);

/// <summary>
/// #490: detector de discrepancias del cobro de un alta. Compara lo que se va a cobrar con lo que dicen la escritura y
/// el trazo actual, para que el Director decida con los datos a la vista. Reglas puras, sin IO.
/// </summary>
public static class RevisionCobro
{
    /// <summary>Diferencia relativa entre el trazo y la escritura a partir de la cual se avisa.</summary>
    public const decimal ToleranciaSuperficie = 0.25m;

    // Mismo formato que Dinero: coma de miles y punto decimal.
    private static readonly CultureInfo Mx = CultureInfo.InvariantCulture;

    private static string M2(decimal m2) => m2.ToString("#,##0.00", Mx);

    /// <param name="SuperficieDeclaradaM2">La de la escritura que declaró el ciudadano.</param>
    /// <param name="AreaTrazadaM2">El lote que trazó el Gestor (null si aún no hay trazo).</param>
    /// <param name="BloquesPropuestos">Bloques de superficie adicional que trae el cobro por autorizar.</param>
    /// <param name="BloquesSegunTrazo">Los que tocarían con el trazo actual, descontando los ya pagados.</param>
    public static IReadOnlyList<AvisoCobro> Avisos(decimal? SuperficieDeclaradaM2, decimal? AreaTrazadaM2, int? BloquesPropuestos, int? BloquesSegunTrazo)
    {
        var lista = new List<AvisoCobro>();
        if (SuperficieDeclaradaM2 is > 0 and { } declarada && AreaTrazadaM2 is > 0 and { } trazada
            && Math.Abs(trazada - declarada) / declarada > ToleranciaSuperficie)
        {
            var veces = trazada / declarada;
            var comparacion = veces >= 2
                ? $"{veces.ToString("0.#", Mx)} veces"
                : trazada > declarada
                    ? $"{((veces - 1) * 100).ToString("0", Mx)} % más que"
                    : $"{((1 - veces) * 100).ToString("0", Mx)} % menos que";
            lista.Add(new AvisoCobro(
                "superficie",
                $"El lote trazado mide {M2(trazada)} m², {comparacion} los {M2(declarada)} m² de la escritura. Revisa el trazo antes de autorizar."));
        }
        if (BloquesPropuestos is { } propuestos && BloquesSegunTrazo is { } segun && propuestos != segun)
        {
            lista.Add(new AvisoCobro(
                "bloques",
                $"El cobro trae {propuestos} {Bloques(propuestos)} de superficie adicional, pero con el trazo actual serían {segun}. Puede que se haya calculado con otro trazo."));
        }
        return lista;
    }

    private static string Bloques(int n) => n == 1 ? "bloque" : "bloques";
}
