using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Catastro.Core.Puertos;

namespace Catastro.Api.Infra;

public sealed class RelojSistema : IReloj
{
    public DateTimeOffset Ahora() => DateTimeOffset.UtcNow;
}

/// <summary>Aleatoriedad del sistema operativo.</summary>
public sealed class AleatorioSo : IAleatorio
{
    /// <summary>32 bytes en hexadecimal (64 caracteres), igual que en Rust.</summary>
    public string Token() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    public string Codigo6() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("000000", CultureInfo.InvariantCulture);
}

public static class Hash
{
    /// <summary>Lo que se guarda de un token: nunca el token.</summary>
    public static byte[] Sha256(string texto) => SHA256.HashData(Encoding.UTF8.GetBytes(texto));
}

/// <summary>Opciones JSON de toda la API: snake_case como serde, enums como texto snake_case.</summary>
public static class Json
{
    public static JsonSerializerOptions Opciones { get; } = Configurar(new JsonSerializerOptions());

    public static JsonSerializerOptions Configurar(JsonSerializerOptions o)
    {
        ArgumentNullException.ThrowIfNull(o);
        o.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
        o.DictionaryKeyPolicy = null;
        // Como serde_json: acentos y < > sin escapar (la huella de idempotencia hashea estos bytes).
        o.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false));
        o.Converters.Add(new FechaUtc());
        o.Converters.Add(new TextoSinNul());
        // jsonb reordena las llaves: el discriminador "tipo" de la cola puede no venir primero.
        o.AllowOutOfOrderMetadataProperties = true;
        o.RespectNullableAnnotations = true;
        // Como serde: un campo que no admite null y falta en el cuerpo es 422 con su campo (no un null que
        // revienta después en 500); uno que admite null (`string?`, como `Option` en Rust) puede faltar.
        o.RespectRequiredConstructorParameters = true;
        o.TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                tipo =>
                {
                    foreach (var p in tipo.Properties.Where(p => p.IsRequired && p.IsSetNullable))
                    {
                        p.IsRequired = false;
                    }
                },
            },
        };
        return o;
    }
}

/// <summary>
/// #691: PostgreSQL no acepta el carácter NUL (<c>\u0000</c>) en <c>text</c>; un texto que lo trae daba 500 al llegar a la
/// base. Al leer el cuerpo se rechaza con 422 en el campo donde viene («Hay caracteres no válidos»).
/// </summary>
public sealed class TextoSinNul : JsonConverter<string>
{
    /// <summary>El mensaje con el que <see cref="Problemas.Desenvolver"/> reconoce el error.</summary>
    public const string Mensaje = "texto con NUL";

    public override bool HandleNull => false;

    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var texto = reader.GetString()!;
        return texto.Contains('\0', StringComparison.Ordinal) ? throw new JsonException(Mensaje) : texto;
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value);
    }
}

/// <summary>Fechas y horas en UTC con <c>Z</c>, como chrono en Rust (<c>2026-11-22T19:00:00.123456Z</c>).</summary>
public sealed class FechaUtc : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetDateTimeOffset();

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture));
    }
}
