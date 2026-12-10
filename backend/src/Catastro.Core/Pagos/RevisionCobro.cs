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

    private static string Medida(decimal m2) => m2.ToString("#,##0.##", Mx);

    /// <summary>
    /// #490: por qué se le cobra la diferencia al solicitante. La misma frase va en su orden de pago y en el correo.
    /// Null si los datos no alcanzan para explicarla.
    /// </summary>
    public static string? Explicacion(DiferenciaSuperficie? d) =>
        d is { MedidaM2: > 0, BaseM2: > 0, BloqueM2: > 0, Bloques: > 0 }
            ? (d.DeclaradaM2 is > 0 and { } declarada
                ? $"Catastro midió tu terreno y tiene {Medida(d.MedidaM2)} m²; tu escritura dice {Medida(declarada)} m². "
                : $"Catastro midió tu terreno y tiene {Medida(d.MedidaM2)} m². ")
              + $"El plano catastral incluye hasta {Medida(d.BaseM2)} m² y cada {Medida(d.BloqueM2)} m² de más se cobran aparte: "
              + (d.Bloques == 1
                ? "por eso se cobra 1 bloque más, que no estaba en tu primer pago. "
                : $"por eso se cobran {d.Bloques} bloques más, que no estaban en tu primer pago. ")
              + "Cuando lo pagues, la Dirección de Catastro podrá autorizar tu alta. "
              + $"Tienes {Tramites.PlazosExpediente.PlazoDiferencia} días hábiles para pagarlo; si no, tu trámite vence y lo que ya pagaste no se devuelve."
            : null;
}

/// <summary>Datos con que se explica el cobro de la diferencia de un alta (RF-MOV-08).</summary>
/// <param name="DeclaradaM2">Superficie de la escritura.</param>
/// <param name="MedidaM2">Superficie del lote que trazó el Gestor.</param>
/// <param name="BaseM2">Lo que incluye el plano catastral.</param>
/// <param name="BloqueM2">Tamaño de cada bloque adicional.</param>
/// <param name="Bloques">Bloques que trae la orden de la diferencia.</param>
public sealed record DiferenciaSuperficie(decimal? DeclaradaM2, decimal MedidaM2, decimal BaseM2, decimal BloqueM2, int Bloques);
