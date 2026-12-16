using System.Text.Json.Serialization;
using static Catastro.Core.Valores.TextoAscii;

namespace Catastro.Core.Valores;

/// <summary>Correo normalizado a minúsculas (la columna es <c>citext</c>). RF-CTA-01.</summary>
[JsonConverter(typeof(ConvertidorValorTexto<Correo>))]
public sealed record Correo : IValorTexto<Correo>
{
    public string Valor { get; }

    private Correo(string valor) => Valor = valor;

    public static Correo Desde(string texto) => Nuevo(texto);

    public static Correo Nuevo(string texto)
    {
        var c = texto.Trim().ToLowerInvariant();
        var arroba = c.IndexOf('@', StringComparison.Ordinal);
        var valido = BytesUtf8(c) <= 254 && !c.Any(char.IsWhiteSpace) && arroba >= 0;
        if (valido)
        {
            var local = c[..arroba];
            var dominio = c[(arroba + 1)..];
            valido = local.Length > 0 && BytesUtf8(local) <= 64 && !dominio.Contains('@', StringComparison.Ordinal)
                && dominio.Contains('.', StringComparison.Ordinal) && !dominio.StartsWith('.') && !dominio.EndsWith('.')
                && !dominio.Contains("..", StringComparison.Ordinal);
        }
        return valido ? new Correo(c) : throw new ErrorValor("El correo no es válido");
    }

    public string Enmascarado() => $"{Valor.EnumerateRunes().First()}***{Valor[Valor.IndexOf('@', StringComparison.Ordinal)..]}";

    public override string ToString() => Valor;
}

/// <summary>Celular mexicano en formato <c>+52</c> + 10 dígitos (como lo exige la BD). RF-CTA-04.</summary>
[JsonConverter(typeof(ConvertidorValorTexto<Celular>))]
public sealed record Celular : IValorTexto<Celular>
{
    public string Valor { get; }

    private Celular(string valor) => Valor = valor;

    public static Celular Desde(string texto) => Nuevo(texto);

    /// <summary>Acepta <c>2291234567</c>, <c>229 123 4567</c>, <c>+52 229-123-4567</c>…</summary>
    public static Celular Nuevo(string texto)
    {
        var digitos = new string(texto.Where(EsDigito).ToArray());
        var nacional = digitos.Length switch
        {
            10 => digitos,
            12 when digitos.StartsWith("52", StringComparison.Ordinal) => digitos[2..],
            _ => throw new ErrorValor("El celular debe tener 10 dígitos"),
        };
        // #623: ninguna lada de México empieza con 0.
        return nacional[0] == '0' ? throw new ErrorValor("El celular no puede empezar con 0") : new Celular("+52" + nacional);
    }

    public override string ToString() => Valor;
}

/// <summary>
/// Contraseña en claro, solo de paso hacia el hash (RF-CTA-03: al menos 12 caracteres).
/// No se serializa y su <c>ToString</c> no la muestra: no puede terminar en un log por accidente.
/// </summary>
public sealed class Contrasena
{
    public const int Minimo = 12;
    public const int Maximo = 128;

    private readonly string _texto;

    private Contrasena(string texto) => _texto = texto;

    public static Contrasena Nueva(string texto)
    {
        // Cuenta caracteres Unicode (como chars() de Rust), no unidades UTF-16.
        var n = texto.EnumerateRunes().Count();
        return n switch
        {
            < Minimo => throw new ErrorValor("La contraseña debe tener al menos 12 caracteres"),
            > Maximo => throw new ErrorValor("La contraseña no puede pasar de 128 caracteres"),
            _ => new Contrasena(texto),
        };
    }

    /// <summary>
    /// #623: la que alguien elige para su cuenta. No se usa al iniciar sesión: quien ya tenga una así debe poder entrar.
    /// </summary>
    public static Contrasena Elegida(string texto)
    {
        var c = Nueva(texto);
        return texto.EnumerateRunes().Distinct().Count() == 1
            ? throw new ErrorValor("La contraseña no puede ser un solo carácter repetido")
            : c;
    }

    /// <summary>Solo para el puerto que la hashea.</summary>
    public string Exponer() => _texto;

    public override string ToString() => "Contrasena(***)";
}

/// <summary>Componentes de la clave tal como viven en <c>cartografia.predio</c>.</summary>
public sealed record PartesClave(
    string Zona,
    string Municipio,
    string Localidad,
    string Region,
    string Manzana,
    string Lote,
    string Nivel,
    string Departamento);

/// <summary>
/// Clave catastral de 22 dígitos (ERS §1.3): zona(2) municipio(3) localidad(4) región(2) manzana(3)
/// lote(3) nivel(2) departamento(2) dígito(1). Dígito verificador PROVISIONAL: Luhn sobre los 21
/// anteriores (ERS §12.2); cambia solo aquí, sin migración.
/// </summary>
[JsonConverter(typeof(ConvertidorValorTexto<ClaveCatastral>))]
public sealed record ClaveCatastral : IValorTexto<ClaveCatastral>
{
    private static readonly int[] Anchos = [2, 3, 4, 2, 3, 3, 2, 2];

    public string Valor { get; }

    private ClaveCatastral(string valor) => Valor = valor;

    public static ClaveCatastral Desde(string texto) => Nueva(texto);

    /// <summary>Valida una clave completa de 22 dígitos, incluido su dígito verificador.</summary>
    public static ClaveCatastral Nueva(string texto)
    {
        var t = texto.Trim();
        if (t.Length != 22 || !t.All(EsDigito))
        {
            throw new ErrorValor("La clave catastral debe tener 22 dígitos");
        }
        if (DigitoVerificador(t[..21]) != t[21] - '0')
        {
            throw new ErrorValor("El dígito verificador de la clave catastral no coincide");
        }
        return new ClaveCatastral(t);
    }

    /// <summary>Arma la clave desde sus partes y calcula el dígito verificador (alta de predio).</summary>
    public static ClaveCatastral Componer(PartesClave p)
    {
        ArgumentNullException.ThrowIfNull(p);
        string[] partes = [p.Zona, p.Municipio, p.Localidad, p.Region, p.Manzana, p.Lote, p.Nivel, p.Departamento];
        if (partes.Zip(Anchos).Any(x => x.First.Length != x.Second || !x.First.All(EsDigito)))
        {
            throw new ErrorValor("Alguna parte de la clave catastral no tiene el ancho correcto");
        }
        var b = string.Concat(partes);
        return new ClaveCatastral(b + DigitoVerificador(b));
    }

    /// <summary>Luhn (mod 10): duplica cada segundo dígito desde la derecha.</summary>
    private static int DigitoVerificador(string digitos)
    {
        var suma = 0;
        for (var i = 0; i < digitos.Length; i++)
        {
            var d = (digitos[digitos.Length - 1 - i] - '0') * (i % 2 == 0 ? 2 : 1);
            suma += d > 9 ? d - 9 : d;
        }
        return (10 - suma % 10) % 10;
    }

    public override string ToString() => Valor;
}
