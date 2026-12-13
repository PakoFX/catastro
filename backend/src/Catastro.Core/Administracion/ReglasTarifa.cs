using System.Globalization;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;

namespace Catastro.Core.Administracion;

/// <summary>
/// #860: un concepto de tarifa con sus versiones. <see cref="Ultima"/> es la que empieza más tarde; si tiene fin, después
/// de ese día el concepto se queda sin precio.
/// </summary>
public sealed record ConceptoTarifa(TipoTramite TipoTramite, string Concepto, Tarifa? Vigente, Tarifa? Programada, Tarifa Ultima, int Versiones)
{
    /// <summary>Un concepto por renglón: la versión que rige hoy y la siguiente programada.</summary>
    public static IReadOnlyList<ConceptoTarifa> Agrupar(IEnumerable<Tarifa> tarifas, DateOnly hoy)
    {
        ArgumentNullException.ThrowIfNull(tarifas);
        return [.. tarifas
            .GroupBy(t => (t.TipoTramite, t.Concepto))
            .Select(g =>
            {
                var v = g.OrderBy(t => t.Desde).ToList();
                return new ConceptoTarifa(g.Key.TipoTramite, g.Key.Concepto, v.Find(t => t.Vigente(hoy)), v.Find(t => t.Desde > hoy), v[^1], v.Count);
            })
            .OrderBy(c => c.TipoTramite)
            .ThenBy(c => c.Concepto, StringComparer.Ordinal)];
    }
}

/// <summary>#860: qué se puede corregir de una versión de tarifa.</summary>
public static class ReglasTarifa
{
    private static string Dia(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>
    /// Una versión programada se corrige en su lugar: el monto y el primer día. El primer día queda de hoy en adelante
    /// (de mañana si ya hay una versión anterior: hoy ya se cobra con su precio), después del inicio de la versión
    /// anterior y antes del de la siguiente.
    /// </summary>
    public static void ValidarEdicion(Tarifa t, Tarifa? anterior, Dinero monto, DateOnly desde, DateOnly hoy)
    {
        ArgumentNullException.ThrowIfNull(t);
        if (t.Desde <= hoy)
        {
            throw new Conflicto("Esta versión ya entró en vigor y no se edita; para cambiar el precio, publica una versión nueva");
        }
        NuevaTarifa.ValidarMonto(monto);
        NuevaTarifa.ValidarInicio(desde, hoy);
        if (anterior is not null && desde <= hoy)
        {
            throw new Validacion("vigente_desde", "Tiene que empezar a partir de mañana: hoy ya se cobra con el precio de la versión anterior");
        }
        if (anterior is not null && desde <= anterior.Desde)
        {
            throw new Validacion("vigente_desde", $"Tiene que empezar después del {Dia(anterior.Desde)}, cuando empezó la versión anterior");
        }
        if (t.Hasta is { } siguiente && desde >= siguiente)
        {
            throw new Validacion("vigente_desde", $"Tiene que empezar antes del {Dia(siguiente)}, cuando empieza la versión siguiente");
        }
    }

    /// <summary>
    /// Ponerle fin a una versión sin fin deja al concepto sin precio (es la última). Solo con la confirmación de que el
    /// concepto se retira; para cambiar el precio se publica una versión nueva.
    /// </summary>
    public static void ValidarFin(Tarifa t, DateOnly ultimoDia, bool retirar)
    {
        ArgumentNullException.ThrowIfNull(t);
        if (!retirar)
        {
            throw new Validacion("retirar", $"Desde el {Dia(ultimoDia.AddDays(1))} «{t.Concepto}» se queda sin precio y nadie podrá pagarlo. Para cambiar el precio usa «Cambiar precio»; si el concepto se retira, confírmalo");
        }
    }
}
