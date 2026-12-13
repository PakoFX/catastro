using Catastro.Core.Puertos;

namespace Catastro.Core.Cuentas;

/// <summary>
/// RF-CTA-15 (#889): códigos de recuperación del segundo factor. Diez de un solo uso, <c>XXXX-XXXX</c> con 32 símbolos
/// sin los que se confunden (0/O, 1/I): 40 bits cada uno. Se guardan solo como huella; los fallos cuentan para el
/// bloqueo de 5 (RF-CTA-06), así que adivinar uno no es práctico.
/// </summary>
public static class CodigosRecuperacion
{
    public const int Cantidad = 10;

    /// <summary>Con estos o menos sin usar, la pantalla pide generar otros.</summary>
    public const int Pocos = 2;

    private const int Largo = 8;
    private const string Alfabeto = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    /// <summary><see cref="Cantidad"/> códigos distintos, ya con su guion, para mostrarse una sola vez.</summary>
    public static IReadOnlyList<string> Generar(IAleatorio azar)
    {
        ArgumentNullException.ThrowIfNull(azar);
        var codigos = new List<string>(Cantidad);
        while (codigos.Count < Cantidad)
        {
            // 32 símbolos: cada byte da uno sin sesgo con sus 5 bits bajos.
            var simbolos = azar.Bytes(Largo).Select(b => Alfabeto[b & 31]).ToArray();
            var codigo = $"{new string(simbolos, 0, 4)}-{new string(simbolos, 4, 4)}";
            if (!codigos.Contains(codigo, StringComparer.Ordinal))
            {
                codigos.Add(codigo);
            }
        }
        return codigos;
    }

    /// <summary>
    /// La forma canónica de lo que se tecleó (sin espacios ni guiones, en mayúsculas), o <c>null</c> si no tiene forma
    /// de código de recuperación. Un código de 6 dígitos de la app autenticadora da <c>null</c>.
    /// </summary>
    public static string? Normalizar(string? texto)
    {
        if (texto is null)
        {
            return null;
        }
        var limpio = new string([.. texto.Where(c => !char.IsWhiteSpace(c) && c != '-').Select(char.ToUpperInvariant)]);
        return limpio.Length == Largo && limpio.All(c => Alfabeto.Contains(c, StringComparison.Ordinal)) ? limpio : null;
    }
}
