using System.Globalization;

namespace Catastro.Core.Valores;

/// <summary>#623: reglas de los nombres y la razón social que escribe la persona al registrarse.</summary>
public static class Nombre
{
    public const int MaximoPersona = 100;
    public const int MaximoRazonSocial = 200;

    // Se ven como un espacio en blanco, pero Unicode los cuenta como letras o símbolos.
    private const string Blancos = "\u115F\u1160\u2800\u3164\uFFA0";

    /// <summary>Sin espacios de más y en mayúsculas. Lanza <see cref="ErrorValor"/> si no se puede guardar.</summary>
    public static string Limpio(string? texto, int maximo)
    {
        var t = (texto ?? "").Trim();
        if (t.Any(c => Blancos.Contains(c, StringComparison.Ordinal) || char.GetUnicodeCategory(c)
            is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
            or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned))
        {
            throw new ErrorValor("Hay caracteres no válidos: escríbelo en un solo renglón y sin símbolos ocultos");
        }
        t = string.Join(' ', t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (t.Length > maximo)
        {
            throw new ErrorValor($"Admite hasta {maximo} caracteres");
        }
        if (t.Length > 0 && !t.Any(char.IsLetterOrDigit))
        {
            throw new ErrorValor("Escribe al menos una letra");
        }
        return t.ToUpperInvariant();
    }
}
