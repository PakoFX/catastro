using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Catastro.Core.Administracion;

/// <summary>
/// Texto de un valor JSON como lo escribe <c>serde_json::Value::to_string()</c> en Rust, para que la bitácora y los
/// catálogos muestren lo mismo en los dos backends:
/// <list type="bullet">
/// <item>objetos con las llaves en orden (BTreeMap), compacto y sin espacios;</item>
/// <item>enteros tal cual; los demás números como <c>f64</c> con el formato de <c>ryu</c>
/// (<c>100.00</c> de un <c>numeric</c> sale <c>100.0</c>, <c>969.98</c> sale igual);</item>
/// <item>cadenas con los escapes de serde (comillas, diagonal invertida y control; lo demás tal cual).</item>
/// </list>
/// </summary>
public static class JsonSerde
{
    /// <summary>Serialización compacta con las reglas de serde_json.</summary>
    public static string Compacto(JsonElement v)
    {
        var sb = new StringBuilder();
        Escribir(sb, v);
        return sb.ToString();
    }

    /// <summary>Como <c>texto()</c> de administracion.rs: <c>null</c> → nada; cadena → su contenido; lo demás, compacto.</summary>
    public static string? Texto(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => v.GetString(),
        _ => Compacto(v),
    };

    /// <summary>Igualdad de <c>serde_json::Value</c> (un entero y un flotante del mismo valor son distintos).</summary>
    public static bool Iguales(JsonElement? a, JsonElement? b) =>
        (a, b) switch
        {
            (null, null) => true,
            ({ } x, { } y) => Compacto(x) == Compacto(y),
            _ => false,
        };

    private static void Escribir(StringBuilder sb, JsonElement v)
    {
        switch (v.ValueKind)
        {
            case JsonValueKind.Object:
                sb.Append('{');
                var primero = true;
                // serde_json sin `preserve_order`: BTreeMap, orden por bytes. Una llave repetida: gana la última.
                var llaves = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
                foreach (var p in v.EnumerateObject())
                {
                    llaves[p.Name] = p.Value;
                }
                foreach (var (k, x) in llaves)
                {
                    if (!primero)
                    {
                        sb.Append(',');
                    }
                    primero = false;
                    Cadena(sb, k);
                    sb.Append(':');
                    Escribir(sb, x);
                }
                sb.Append('}');
                break;
            case JsonValueKind.Array:
                sb.Append('[');
                var i = 0;
                foreach (var x in v.EnumerateArray())
                {
                    if (i++ > 0)
                    {
                        sb.Append(',');
                    }
                    Escribir(sb, x);
                }
                sb.Append(']');
                break;
            case JsonValueKind.String:
                Cadena(sb, v.GetString() ?? "");
                break;
            case JsonValueKind.Number:
                sb.Append(Numero(v.GetRawText()));
                break;
            case JsonValueKind.True:
                sb.Append("true");
                break;
            case JsonValueKind.False:
                sb.Append("false");
                break;
            default:
                sb.Append("null");
                break;
        }
    }

    /// <summary>Número como lo deja serde_json: entero si cabe en i64/u64; si no, f64 formateado con ryu.</summary>
    public static string Numero(string crudo)
    {
        ArgumentNullException.ThrowIfNull(crudo);
        var entero = crudo.AsSpan().IndexOfAny(".eE") < 0;
        if (entero && long.TryParse(crudo, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l))
        {
            return l.ToString(CultureInfo.InvariantCulture);
        }
        if (entero && ulong.TryParse(crudo, NumberStyles.None, CultureInfo.InvariantCulture, out var u))
        {
            return u.ToString(CultureInfo.InvariantCulture);
        }
        return Ryu(double.Parse(crudo, NumberStyles.Float, CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// <c>ryu::Buffer::format_finite</c>: dígitos más cortos que reconstruyen el valor; notación decimal si el
    /// exponente decimal cae en (-5, 16], científica (<c>1e+16</c>, <c>1.5e-7</c>) fuera de ahí; enteros con <c>.0</c>.
    /// </summary>
    public static string Ryu(double d)
    {
        if (d == 0)
        {
            return double.IsNegative(d) ? "-0.0" : "0.0";
        }
        // "E16" no es el más corto; "R" sí (desde .NET Core 3.0). De ahí se sacan dígitos y exponente.
        var r = Math.Abs(d).ToString("R", CultureInfo.InvariantCulture);
        var e = r.IndexOf('E', StringComparison.Ordinal);
        var mantisa = e < 0 ? r : r[..e];
        var exp = e < 0 ? 0 : int.Parse(r[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var punto = mantisa.IndexOf('.', StringComparison.Ordinal);
        var digitos = (punto < 0 ? mantisa : mantisa.Remove(punto, 1)).TrimStart('0');
        var enteros = (punto < 0 ? mantisa.Length : punto) - (mantisa.Length - mantisa.TrimStart('0').Length);
        if (mantisa.StartsWith("0.", StringComparison.Ordinal))
        {
            // 0.00123 → dígitos "123", la posición del punto se corre por los ceros.
            var ceros = mantisa[2..].Length - mantisa[2..].TrimStart('0').Length;
            enteros = -ceros;
        }
        digitos = digitos.TrimEnd('0');
        if (digitos.Length == 0)
        {
            digitos = "0";
        }
        // kk = posición del punto decimal respecto al primer dígito (como en ryu).
        var kk = enteros + exp;
        var n = digitos.Length;
        var sb = new StringBuilder();
        if (double.IsNegative(d))
        {
            sb.Append('-');
        }
        if (n <= kk && kk <= 16)
        {
            sb.Append(digitos).Append('0', kk - n).Append(".0");
        }
        else if (0 < kk && kk <= 16)
        {
            sb.Append(digitos.AsSpan(0, kk)).Append('.').Append(digitos.AsSpan(kk));
        }
        else if (-5 < kk && kk <= 0)
        {
            sb.Append("0.").Append('0', -kk).Append(digitos);
        }
        else
        {
            sb.Append(digitos[0]);
            if (n > 1)
            {
                sb.Append('.').Append(digitos.AsSpan(1));
            }
            // serde_json escribe el signo del exponente positivo: 1e+16, 1.5e+300, 1e-6.
            sb.Append('e').Append(kk - 1 > 0 ? "+" : "").Append((kk - 1).ToString(CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    private static void Cadena(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (var c in s)
        {
            switch (c)
            {
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\r':
                    sb.Append("\\r");
                    break;
                case '\t':
                    sb.Append("\\t");
                    break;
                case '\b':
                    sb.Append("\\b");
                    break;
                case '\f':
                    sb.Append("\\f");
                    break;
                case < ' ':
                    sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }
}
