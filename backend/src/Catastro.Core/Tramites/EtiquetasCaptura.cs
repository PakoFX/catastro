
namespace Catastro.Core.Tramites;

/// <summary>Un código de la captura y cómo se lee (<c>obra_negra</c> → «Obra negra»).</summary>
public sealed record OpcionCaptura(string Clave, string Nombre);

/// <summary>
/// RF-TRA-11: nombres legibles de los códigos que guarda la captura de la cédula. La base guarda códigos
/// (<c>bueno</c>, <c>obra_negra</c>, <c>topografia</c>) y todavía no hay catálogo de conservación ni de terminación
/// (0001: «catálogo pendiente»), así que el nombre sale de aquí: la API lo manda y la web y el PDF solo lo muestran.
/// </summary>
public static class EtiquetasCaptura
{
    /// <summary>Estado de conservación de una construcción, del mejor al peor.</summary>
    public static IReadOnlyList<OpcionCaptura> Conservaciones { get; } =
        [new("bueno", "Bueno"), new("regular", "Regular"), new("malo", "Malo")];

    /// <summary>Terminación de la obra.</summary>
    public static IReadOnlyList<OpcionCaptura> Terminaciones { get; } =
        [new("terminada", "Terminada"), new("obra_negra", "Obra negra")];

    // Causas de méritos y deméritos (catalogo.coeficiente.causa).
    private static readonly Dictionary<string, string> Causas = new(StringComparer.OrdinalIgnoreCase)
    {
        ["conservacion"] = "Conservación",
        ["esquina"] = "Esquina",
        ["forma"] = "Forma",
        ["frente"] = "Frente",
        ["profundidad"] = "Profundidad",
        ["topografia"] = "Topografía",
        ["ubicacion"] = "Ubicación",
    };

    public static string Conservacion(string clave) => Buscar(Conservaciones, clave);

    public static string Terminacion(string clave) => Buscar(Terminaciones, clave);

    public static string Causa(string causa)
    {
        ArgumentNullException.ThrowIfNull(causa);
        return Causas.TryGetValue(causa.Trim(), out var n) ? n : Legible(causa);
    }

    /// <summary>Un mérito o demérito: «Topografía: pendiente fuerte». La clave del catálogo ya viene en texto.</summary>
    public static string Coeficiente(string causa, string clave)
    {
        ArgumentNullException.ThrowIfNull(clave);
        return $"{Causa(causa)}: {clave.Trim()}";
    }

    /// <summary>
    /// Las opciones conocidas y, al final, los valores capturados que no están en la lista (datos viejos),
    /// para que el valor de una construcción siempre aparezca entre las opciones.
    /// </summary>
    public static IReadOnlyList<OpcionCaptura> ConCapturados(IReadOnlyList<OpcionCaptura> conocidas, IEnumerable<string> capturados)
    {
        ArgumentNullException.ThrowIfNull(conocidas);
        ArgumentNullException.ThrowIfNull(capturados);
        var extra = capturados
            .Where(v => !string.IsNullOrWhiteSpace(v) && !conocidas.Any(o => string.Equals(o.Clave, v, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.Ordinal)
            .Select(v => new OpcionCaptura(v, Legible(v)));
        return [.. conocidas, .. extra];
    }

    /// <summary>Para un código que no está en ninguna lista: sin guiones bajos y con mayúscula inicial.</summary>
    public static string Legible(string codigo)
    {
        ArgumentNullException.ThrowIfNull(codigo);
        var t = codigo.Trim().Replace('_', ' ');
        return t.Length == 0 ? t : char.ToUpperInvariant(t[0]) + t[1..];
    }

    private static string Buscar(IReadOnlyList<OpcionCaptura> opciones, string clave)
    {
        ArgumentNullException.ThrowIfNull(clave);
        foreach (var o in opciones)
        {
            if (string.Equals(o.Clave, clave.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return o.Nombre;
            }
        }
        return Legible(clave);
    }
}
