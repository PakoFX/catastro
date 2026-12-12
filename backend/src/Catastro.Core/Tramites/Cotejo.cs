using System.Text;

namespace Catastro.Core.Tramites;

// RF-DOC-06: el titular que aparece en el documento de propiedad debe ser el titular del trámite.
// Ventanilla escribe el nombre tal como viene en la escritura y el sistema lo compara; si no coincide, no se aprueba.

public static class CotejoTitular
{
    /// <summary>Clave del documento de propiedad en <c>catalogo.tipo_documento</c>.</summary>
    public const string DocumentoPropiedad = "ESCRITURA";

    /// <summary>
    /// La cédula y la constancia piden el cotejo. En los movimientos (alta, cambio de propietario...) la escritura
    /// puede nombrar a otra persona a propósito, y su revisión tiene reglas propias.
    /// </summary>
    public static bool SePide(TipoTramite tipo, string clave) =>
        clave == DocumentoPropiedad && tipo is TipoTramite.Cedula or TipoTramite.NoAdeudo;

    /// <summary>
    /// Mayúsculas, sin acentos ni signos y con un solo espacio entre palabras. Los puntos de las abreviaturas
    /// se quitan («S.A. de C.V.» → «SA DE CV»). La tabla es explícita porque el proyecto corre con
    /// <c>InvariantGlobalization</c>, donde <c>Normalize</c> no separa los acentos.
    /// </summary>
    public static string Normalizar(string nombre)
    {
        ArgumentNullException.ThrowIfNull(nombre);
        var sb = new StringBuilder(nombre.Length);
        foreach (var c in nombre.ToUpperInvariant())
        {
            var limpio = c switch
            {
                'Á' or 'À' or 'Â' or 'Ä' => 'A',
                'É' or 'È' or 'Ê' or 'Ë' => 'E',
                'Í' or 'Ì' or 'Î' or 'Ï' => 'I',
                'Ó' or 'Ò' or 'Ô' or 'Ö' => 'O',
                'Ú' or 'Ù' or 'Û' or 'Ü' => 'U',
                'Ñ' => 'N',
                '.' => '\0',
                _ when char.IsLetterOrDigit(c) => c,
                _ => ' ',
            };
            if (limpio != '\0')
            {
                sb.Append(limpio);
            }
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Las mismas palabras, en cualquier orden: «PÉREZ LÓPEZ, JUAN» coincide con «Juan Pérez López».
    /// Una palabra de más o de menos no coincide.
    /// </summary>
    public static bool Coincide(string enDocumento, string titular)
    {
        static string[] Palabras(string s) => [.. Normalizar(s).Split(' ', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal)];
        var (a, b) = (Palabras(enDocumento), Palabras(titular));
        return a.Length > 0 && a.SequenceEqual(b);
    }

    /// <summary>#876: el nombre del titular escrito al cotejar, como mucho.</summary>
    public const int TitularMaximo = 200;

    /// <summary>Por qué no se puede aprobar; <c>null</c> si el cotejo pasa.</summary>
    public static string? Motivo(string? enDocumento, string titular)
    {
        ArgumentNullException.ThrowIfNull(titular);
        if (string.IsNullOrWhiteSpace(enDocumento))
        {
            return "Escribe el nombre del titular tal como aparece en la escritura";
        }
        // #876: un nombre, no un texto libre de cualquier tamaño.
        if (enDocumento.Trim().Length > TitularMaximo)
        {
            return $"Máximo {TitularMaximo} caracteres";
        }
        return Coincide(enDocumento, titular)
            ? null
            : $"El titular de la escritura ({enDocumento.Trim()}) no coincide con el titular del trámite ({titular})";
    }
}
