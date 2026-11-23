using System.Text.Json;
using System.Text.Json.Serialization;
using static Catastro.Core.Valores.TextoAscii;

namespace Catastro.Core.Valores;

public enum Sexo
{
    Hombre,
    Mujer,
    NoBinario,
}

/// <summary>Value object que viaja en JSON como texto y se valida al leerlo.</summary>
public interface IValorTexto<TSelf> where TSelf : IValorTexto<TSelf>
{
    static abstract TSelf Desde(string texto);

    string Valor { get; }
}

public sealed class ConvertidorValorTexto<T> : JsonConverter<T> where T : IValorTexto<T>
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String
            ? T.Desde(reader.GetString() ?? "")
            : throw new ErrorValor("Se esperaba texto");

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Valor);
}

/// <summary>CURP (RF-CTA-05): estructura, fecha real, sexo, entidad y dígito verificador. RENAPO es aparte.</summary>
[JsonConverter(typeof(ConvertidorValorTexto<Curp>))]
public sealed record Curp : IValorTexto<Curp>
{
    /// <summary>Entidades de nacimiento de RENAPO (NE = nacido en el extranjero).</summary>
    private static readonly HashSet<string> Entidades =
    [
        "AS", "BC", "BS", "CC", "CL", "CM", "CS", "CH", "DF", "DG", "GT", "GR", "HG", "JC", "MC", "MN", "MS", "NT",
        "NL", "OC", "PL", "QT", "QR", "SP", "SL", "SR", "TC", "TS", "TL", "VZ", "YN", "ZS", "NE",
    ];

    private const string Diccionario = "0123456789ABCDEFGHIJKLMNÑOPQRSTUVWXYZ";

    public string Valor { get; }

    private Curp(string valor) => Valor = valor;

    public static Curp Desde(string texto) => Nueva(texto);

    public static Curp Nueva(string texto)
    {
        var c = texto.Trim().ToUpperInvariant();
        if (c.Length != 18 || c.Any(ch => ch > 127))
        {
            throw new ErrorValor("La CURP debe tener 18 caracteres");
        }
        bool Letra(int i) => EsMayuscula(c[i]);
        bool Digito(int i) => EsDigito(c[i]);
        var formato = Letra(0) && c[1] is 'A' or 'E' or 'I' or 'O' or 'U' or 'X' && Letra(2) && Letra(3)
            && Enumerable.Range(4, 6).All(Digito)
            && c[10] is 'H' or 'M' or 'X'
            && Enumerable.Range(13, 3).All(Letra)
            && (Letra(16) || Digito(16))
            && Digito(17);
        if (!formato)
        {
            throw new ErrorValor("La CURP no tiene un formato válido");
        }
        if (!Entidades.Contains(c[11..13]))
        {
            throw new ErrorValor("La entidad de nacimiento de la CURP no existe");
        }
        if (Fecha(c) is null)
        {
            throw new ErrorValor("La fecha de nacimiento de la CURP no existe");
        }
        if (DigitoVerificador(c[..17]) != c[17] - '0')
        {
            throw new ErrorValor("El dígito verificador de la CURP no coincide");
        }
        return new Curp(c);
    }

    /// <summary>Agrega el dígito verificador a los primeros 17 caracteres (datos sintéticos).</summary>
    public static Curp Completar(string primeros17)
    {
        var b = primeros17.Trim().ToUpperInvariant();
        if (b.Length != 17)
        {
            throw new ErrorValor("Se esperan los primeros 17 caracteres de la CURP");
        }
        return Nueva(b + DigitoVerificador(b));
    }

    /// <summary>Siglo por el diferenciador (posición 17): dígito → 1900, letra → 2000.</summary>
    public DateOnly FechaNacimiento => Fecha(Valor) ?? DateOnly.MinValue;

    public Sexo Sexo => Valor[10] switch
    {
        'H' => Sexo.Hombre,
        'M' => Sexo.Mujer,
        _ => Sexo.NoBinario,
    };

    private static DateOnly? Fecha(string c) => Fechas.Aammdd(c[4..10], EsDigito(c[16]) ? 1900 : 2000);

    /// <summary>Σ valor(c) × (18 − i) sobre los primeros 17; dígito = (10 − Σ mod 10) mod 10.</summary>
    private static int DigitoVerificador(string primeros17)
    {
        var suma = 0;
        for (var i = 0; i < primeros17.Length; i++)
        {
            suma += Math.Max(Diccionario.IndexOf(primeros17[i], StringComparison.Ordinal), 0) * (18 - i);
        }
        return (10 - suma % 10) % 10;
    }

    public override string ToString() => Valor;
}

/// <summary>RFC: validación estructural (13 = persona física, 12 = persona moral). Sin dígito de homoclave.</summary>
[JsonConverter(typeof(ConvertidorValorTexto<Rfc>))]
public sealed record Rfc : IValorTexto<Rfc>
{
    public string Valor { get; }

    private Rfc(string valor) => Valor = valor;

    public static Rfc Desde(string texto) => Nuevo(texto);

    public static Rfc Nuevo(string texto)
    {
        var r = texto.Trim().ToUpperInvariant();
        var letras = r.Length switch
        {
            13 => 4,
            12 => 3,
            _ => throw new ErrorValor("El RFC debe tener 12 (persona moral) o 13 (persona física) caracteres"),
        };
        var fecha = r.Substring(letras, 6);
        var ok = r[..letras].All(c => EsMayuscula(c) || c is '&' or 'Ñ')
            && fecha.All(EsDigito)
            && r[(letras + 6)..].All(c => EsMayuscula(c) || EsDigito(c));
        if (!ok)
        {
            throw new ErrorValor("El RFC no tiene un formato válido");
        }
        // El siglo no se sabe; basta con que el día exista en algún siglo (29 de febrero: 2000).
        if (Fechas.Aammdd(fecha, 2000) is null && Fechas.Aammdd(fecha, 1900) is null)
        {
            throw new ErrorValor("La fecha del RFC no existe");
        }
        return new Rfc(r);
    }

    public bool EsPersonaMoral => Valor.Length == 12;

    public override string ToString() => Valor;
}
