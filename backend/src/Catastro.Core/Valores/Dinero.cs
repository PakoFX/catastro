using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Catastro.Core.Valores;

/// <summary>Por qué un importe no es válido.</summary>
public enum MotivoDinero
{
    Negativo,
    FraccionDeCentavo,
    Invalido,
    Desbordamiento,
}

public sealed class ErrorDinero : ErrorValor
{
    public MotivoDinero Motivo { get; }

    public ErrorDinero(MotivoDinero motivo) : base(Mensaje(motivo)) => Motivo = motivo;

    public ErrorDinero() : this(MotivoDinero.Invalido) { }

    public ErrorDinero(string mensaje) : base(mensaje) => Motivo = MotivoDinero.Invalido;

    public ErrorDinero(string mensaje, Exception interno) : base(mensaje, interno) => Motivo = MotivoDinero.Invalido;

    private static string Mensaje(MotivoDinero m) => m switch
    {
        MotivoDinero.Negativo => "El importe no puede ser negativo",
        MotivoDinero.FraccionDeCentavo => "El importe tiene más de dos decimales",
        MotivoDinero.Desbordamiento => "El importe excede el máximo permitido",
        _ => "El importe no es un número válido",
    };
}

/// <summary>
/// Importe en pesos mexicanos. <c>double</c> no representa 0.10 exacto: sumar tarifas en
/// flotante descuadra centavos. Envuelve un <c>decimal</c> con dos invariantes que se revisan
/// al construirlo y nunca después: no es negativo y tiene a lo más dos decimales.
/// Un cálculo que produce más decimales se redondea UNA vez con <see cref="Redondear"/>.
/// En JSON viaja como texto (<c>"969.98"</c>), igual que en la API de Rust.
/// </summary>
[JsonConverter(typeof(ConvertidorDinero))]
public readonly record struct Dinero : IComparable<Dinero>
{
    private readonly decimal _valor;

    private Dinero(decimal valor) => _valor = valor;

    public static Dinero Cero { get; } = new(0.00m);

    /// <summary>Construye desde un decimal exacto. Falla si es negativo o trae fracción de centavo.</summary>
    public static Dinero Nuevo(decimal valor)
    {
        if (valor < 0m)
        {
            throw new ErrorDinero(MotivoDinero.Negativo);
        }
        var redondeado = decimal.Round(valor, 2);
        if (redondeado != valor)
        {
            throw new ErrorDinero(MotivoDinero.FraccionDeCentavo);
        }
        // Siempre con dos decimales: el cero de la BD llega sin escala y saldría "0".
        return new Dinero(redondeado + 0.00m);
    }

    /// <summary>Construye desde centavos enteros (lo que manejan las pasarelas de pago).</summary>
    public static Dinero DesdeCentavos(long centavos) => Nuevo(new decimal(centavos) / 100m);

    /// <summary>Redondea un resultado de cálculo a centavos (medio hacia arriba, como en tesorería).</summary>
    public static Dinero Redondear(decimal valor) =>
        Nuevo(decimal.Round(valor, 2, MidpointRounding.AwayFromZero));

    public static Dinero Parse(string texto)
    {
        const NumberStyles estilo = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint
            | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;
        return decimal.TryParse(texto, estilo, CultureInfo.InvariantCulture, out var d)
            ? Nuevo(d)
            : throw new ErrorDinero(MotivoDinero.Invalido);
    }

    public decimal ComoDecimal => _valor;

    /// <summary>Importe en centavos enteros, para Openpay y comparaciones exactas.</summary>
    public long Centavos => (long)decimal.Truncate(_valor * 100m);

    public Dinero Sumar(Dinero otro)
    {
        try
        {
            return new Dinero(_valor + otro._valor);
        }
        catch (OverflowException e)
        {
            throw new ErrorDinero("El importe excede el máximo permitido", e);
        }
    }

    /// <summary>Multiplica por un factor (superficie, coeficiente, tasa) y redondea a centavos.</summary>
    public Dinero Multiplicar(decimal factor)
    {
        decimal producto;
        try
        {
            producto = _valor * factor;
        }
        catch (OverflowException e)
        {
            throw new ErrorDinero("El importe excede el máximo permitido", e);
        }
        return Redondear(producto);
    }

    public static Dinero operator +(Dinero a, Dinero b) => a.Sumar(b);

    public static bool operator <(Dinero a, Dinero b) => a._valor < b._valor;

    public static bool operator >(Dinero a, Dinero b) => a._valor > b._valor;

    public static bool operator <=(Dinero a, Dinero b) => a._valor <= b._valor;

    public static bool operator >=(Dinero a, Dinero b) => a._valor >= b._valor;

    public int CompareTo(Dinero other) => _valor.CompareTo(other._valor);

    /// <summary>Suma una secuencia de importes.</summary>
    public static Dinero Sumar(IEnumerable<Dinero> importes) => importes.Aggregate(Cero, (a, b) => a + b);

    /// <summary>Texto para JSON y BD: siempre dos decimales, punto, sin separador de miles.</summary>
    public string ComoTexto() => _valor.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>Formato es-MX: <c>$1,234.50</c>.</summary>
    public override string ToString() => "$" + _valor.ToString("#,##0.00", CultureInfo.InvariantCulture);

    /// <summary>Importe con letra como en los recibos: <c>NOVECIENTOS SESENTA Y NUEVE PESOS 98/100 M.N.</c></summary>
    public string ConLetra()
    {
        var c = Centavos;
        var pesos = c / 100;
        var moneda = pesos == 1 ? "PESO" : "PESOS";
        var palabras = pesos == 0 ? "CERO" : NumeroEnLetra(pesos);
        // «UN MILLÓN DE PESOS»: tras millón(es) exactos va «DE».
        var de = pesos >= 1_000_000 && pesos % 1_000_000 == 0 ? " DE" : "";
        return string.Create(CultureInfo.InvariantCulture, $"{palabras}{de} {moneda} {c % 100:00}/100 M.N.");
    }

    private static readonly string[] Unidades =
    [
        "", "UN", "DOS", "TRES", "CUATRO", "CINCO", "SEIS", "SIETE", "OCHO", "NUEVE",
        "DIEZ", "ONCE", "DOCE", "TRECE", "CATORCE", "QUINCE", "DIECISÉIS", "DIECISIETE", "DIECIOCHO", "DIECINUEVE",
        "VEINTE", "VEINTIÚN", "VEINTIDÓS", "VEINTITRÉS", "VEINTICUATRO", "VEINTICINCO", "VEINTISÉIS", "VEINTISIETE",
        "VEINTIOCHO", "VEINTINUEVE",
    ];

    private static readonly string[] Decenas =
        ["", "", "", "TREINTA", "CUARENTA", "CINCUENTA", "SESENTA", "SETENTA", "OCHENTA", "NOVENTA"];

    private static readonly string[] Centenas =
    [
        "", "CIENTO", "DOSCIENTOS", "TRESCIENTOS", "CUATROCIENTOS", "QUINIENTOS", "SEISCIENTOS", "SETECIENTOS",
        "OCHOCIENTOS", "NOVECIENTOS",
    ];

    private static string MenorMil(long n)
    {
        var (c, r) = (n / 100, n % 100);
        var centena = n == 100 ? "CIEN" : Centenas[c];
        var resto = r switch
        {
            0 => "",
            <= 29 => Unidades[r],
            _ when r % 10 == 0 => Decenas[r / 10],
            _ => $"{Decenas[r / 10]} Y {Unidades[r % 10]}",
        };
        return string.Join(' ', new[] { centena, resto }.Where(s => s.Length > 0));
    }

    /// <summary>Entero positivo en letra (español de México, mayúsculas).</summary>
    private static string NumeroEnLetra(long n)
    {
        var (millones, miles, resto) = (n / 1_000_000, n / 1000 % 1000, n % 1000);
        var partes = new List<string>();
        if (millones == 1)
        {
            partes.Add("UN MILLÓN");
        }
        else if (millones > 1)
        {
            partes.Add($"{NumeroEnLetra(millones)} MILLONES");
        }
        if (miles == 1)
        {
            partes.Add("MIL");
        }
        else if (miles > 1)
        {
            partes.Add($"{MenorMil(miles)} MIL");
        }
        if (resto > 0)
        {
            partes.Add(MenorMil(resto));
        }
        return string.Join(' ', partes);
    }
}

/// <summary>JSON: escribe <c>"969.98"</c>; lee texto o número y valida (un valor inválido nunca llega al servicio).</summary>
public sealed class ConvertidorDinero : JsonConverter<Dinero>
{
    public override Dinero Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.String => Dinero.Parse(reader.GetString() ?? ""),
            JsonTokenType.Number => Dinero.Nuevo(reader.GetDecimal()),
            _ => throw new ErrorDinero(MotivoDinero.Invalido),
        };

    public override void Write(Utf8JsonWriter writer, Dinero value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ComoTexto());
}

internal static class TextoAscii
{
    public static bool EsMayuscula(char c) => c is >= 'A' and <= 'Z';

    public static bool EsDigito(char c) => c is >= '0' and <= '9';

    public static int BytesUtf8(string s) => Encoding.UTF8.GetByteCount(s);
}
