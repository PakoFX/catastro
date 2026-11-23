namespace Catastro.Core.Valores;

/// <summary>
/// Error de un value object: un mensaje listo para mostrar junto al campo.
/// La API lo traduce a <c>422 validacion-fallida</c> con su campo en <c>campos</c>.
/// </summary>
public class ErrorValor : Exception
{
    public ErrorValor() { }

    public ErrorValor(string mensaje) : base(mensaje) { }

    public ErrorValor(string mensaje, Exception interno) : base(mensaje, interno) { }
}

internal static class Fechas
{
    /// <summary>Fecha <c>AAMMDD</c> de CURP/RFC. El siglo lo decide quien llama; <c>null</c> si el día no existe.</summary>
    public static DateOnly? Aammdd(string texto, int siglo)
    {
        if (texto.Length < 6
            || !int.TryParse(texto.AsSpan(0, 2), out var aa)
            || !int.TryParse(texto.AsSpan(2, 2), out var mm)
            || !int.TryParse(texto.AsSpan(4, 2), out var dd))
        {
            return null;
        }
        var anio = siglo + aa;
        if (mm is < 1 or > 12 || dd < 1 || dd > DateTime.DaysInMonth(anio, mm))
        {
            return null;
        }
        return new DateOnly(anio, mm, dd);
    }
}
