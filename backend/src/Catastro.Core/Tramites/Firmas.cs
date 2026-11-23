using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Catastro.Core.Tramites;

/// <summary>
/// Lo que se firma con Ed25519 (RF-43). Cambiar un solo campo (o el PDF, vía su SHA-256) invalida la firma.
/// Portado de crates/core/src/firmas.rs. <b>Compatibilidad obligatoria:</b> <see cref="Canonica"/> produce
/// exactamente los bytes que producía Rust (<c>serde_json</c> sin <c>preserve_order</c>); si cambia un solo
/// byte, los QR de los documentos ya emitidos dejan de verificarse.
/// </summary>
/// <param name="Uuid">UUID público del QR.</param>
/// <param name="Tipo"><c>cedula</c>, <c>no_adeudo</c>, <c>recibo_oficial</c>, <c>orden_pago</c>, <c>acuse</c>.</param>
/// <param name="Folio">Folio del documento.</param>
/// <param name="Clave">Clave catastral del predio, si el documento es de un predio.</param>
/// <param name="Sha256">SHA-256 del PDF en hexadecimal (minúsculas).</param>
/// <param name="VigenteHasta"><c>null</c> = sin vencimiento (recibo, acuse).</param>
/// <param name="Kid">Identificador de la llave.</param>
public sealed record CargaFirmada(Guid Uuid, string Tipo, string Folio, string? Clave, string Sha256, DateOnly? VigenteHasta, string Kid)
{
    /// <summary>
    /// Bytes exactos que se firman: JSON compacto con las llaves en orden alfabético (BTreeMap de serde),
    /// <c>null</c> explícito, fechas <c>AAAA-MM-DD</c> y UUID en minúsculas con guiones.
    /// </summary>
    public byte[] Canonica()
    {
        // Ya en orden: clave, folio, kid, sha256, tipo, uuid, vigente_hasta.
        var sb = new StringBuilder("{");
        void Campo(string nombre, string? valor, bool primero = false)
        {
            if (!primero)
            {
                sb.Append(',');
            }
            Texto(sb, nombre);
            sb.Append(':');
            if (valor is null)
            {
                sb.Append("null");
            }
            else
            {
                Texto(sb, valor);
            }
        }
        Campo("clave", Clave, primero: true);
        Campo("folio", Folio);
        Campo("kid", Kid);
        Campo("sha256", Sha256);
        Campo("tipo", Tipo);
        Campo("uuid", Uuid.ToString("D"));
        Campo("vigente_hasta", VigenteHasta?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        sb.Append('}');
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    /// <summary>Cadena JSON con el mismo escape que serde_json: solo <c>"</c>, <c>\</c> y controles.</summary>
    private static void Texto(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (var c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case < ' ': sb.Append("\\u00").Append(((int)c).ToString("x2", CultureInfo.InvariantCulture)); break;
                default: sb.Append(c); break;
            }
        }
        sb.Append('"');
    }

    /// <summary>La carga como se guarda en <c>carga_firmada</c> (jsonb): mismas llaves.</summary>
    public string Json() => Encoding.UTF8.GetString(Canonica());

    /// <summary>Lee la carga guardada en la BD (jsonb reordena llaves; aquí no importa).</summary>
    /// <exception cref="JsonException">No es una carga válida.</exception>
    public static CargaFirmada DesdeJson(string json)
    {
        using var d = JsonDocument.Parse(json);
        var r = d.RootElement;
        string? Opcional(string n) => r.TryGetProperty(n, out var v) && v.ValueKind != JsonValueKind.Null ? v.GetString() : null;
        string Exigir(string n) => Opcional(n) ?? throw new JsonException($"falta {n}");
        return new CargaFirmada(
            Guid.Parse(Exigir("uuid")),
            Exigir("tipo"),
            Exigir("folio"),
            Opcional("clave"),
            Exigir("sha256"),
            Opcional("vigente_hasta") is { } f ? DateOnly.ParseExact(f, "yyyy-MM-dd", CultureInfo.InvariantCulture) : null,
            Exigir("kid"));
    }
}
