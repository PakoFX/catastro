namespace Catastro.Core.Tramites;

/// <summary>
/// MIG-8 (#307): el motivo con que alguien reasigna, suelta, rechaza o devuelve un caso. Lo leen el solicitante o el
/// siguiente Gestor, así que no basta cualquier texto («aafwqf»): al menos <see cref="Minimo"/> caracteres y
/// <see cref="Palabras"/> palabras. La web pide lo mismo (<c>lib/motivo.ts</c>).
/// </summary>
public static class MotivoCaso
{
    public const int Minimo = 10;
    public const int Palabras = 2;
    public const int Maximo = 2000;

    /// <summary>El motivo sin espacios a los lados. Lanza <see cref="Validacion"/> sobre <paramref name="campo"/>.</summary>
    public static string Exigir(string? texto, string campo = "motivo")
    {
        var m = (texto ?? "").Trim();
        var largo = m.EnumerateRunes().Count();
        if (largo > Maximo)
        {
            throw new Validacion(campo, $"Máximo {Maximo} caracteres");
        }
        var palabras = m.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Count(p => p.Any(char.IsLetter));
        return largo < Minimo || palabras < Palabras
            ? throw new Validacion(campo, $"Explícalo con al menos {Palabras} palabras y {Minimo} caracteres")
            : m;
    }
}
