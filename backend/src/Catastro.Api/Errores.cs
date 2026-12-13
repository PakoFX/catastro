using System.Text.Json;
using System.Text.Json.Serialization;
using Catastro.Core;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Diagnostics;

namespace Catastro.Api;

/// <summary>
/// Cuerpo de error común a todos los endpoints: <c>application/problem+json</c> (RFC 9457).
/// Al cliente se le dice qué pasó y qué hacer; el detalle interno va al registro.
/// </summary>
public sealed record Problema(
    [property: JsonPropertyName("type")] string Tipo,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("status")] int Status,
    [property: JsonPropertyName("detail"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Detail = null,
    [property: JsonPropertyName("campos"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    SortedDictionary<string, string>? Campos = null);

/// <summary>Errores propios de la capa HTTP (sin equivalente en el dominio).</summary>
public sealed class NoDisponible(Exception? interno = null) : Exception("servicio no disponible", interno);

/// <summary>Varios campos inválidos a la vez (un formulario completo).</summary>
public sealed class ValidacionCampos(SortedDictionary<string, string> campos) : Exception("validación fallida")
{
    public SortedDictionary<string, string> Campos { get; } = campos;
}

public static partial class Problemas
{
    [System.Text.RegularExpressions.GeneratedRegex("'([^']+)'")]
    private static partial System.Text.RegularExpressions.Regex CamposFaltantes();

    [System.Text.RegularExpressions.GeneratedRegex("^Failed to bind parameter \".* ([A-Za-z_]+)\" from ")]
    private static partial System.Text.RegularExpressions.Regex ParametroInvalido();

    public const string ContentType = "application/problem+json";

    /// <summary>#691: el texto trae un carácter que la base no guarda (NUL).</summary>
    public const string CaracteresNoValidos = "Hay caracteres no válidos";

    /// <summary>Traduce cualquier excepción al problema que ve el cliente (equivale a <c>IntoResponse for AppError</c>).</summary>
    public static Problema De(Exception e) => e switch
    {
        ValidacionCampos v => Validacion(v.Campos),
        Validacion v => Validacion(new SortedDictionary<string, string>(StringComparer.Ordinal) { [v.Campo] = v.Mensaje }),
        ErrorValor v => Validacion(new SortedDictionary<string, string>(StringComparer.Ordinal) { ["cuerpo"] = v.Message }),
        NoEncontrado => new("no-encontrado", "No encontramos lo que buscas", 404),
        NoAutenticado => new("no-autenticado", "Inicia sesión para continuar", 401),
        SegundoFactorVencido v => new("segundo-factor-reciente", "Confirma tu identidad para continuar", 403, v.Message),
        IdentidadPendiente => new("identidad-pendiente", "Primero confirma tu identidad", 403,
            "Envía tus documentos en «Mi identidad». Cuando un Gestor los valide, podrás hacer trámites y vincular tus predios."),
        Prohibido p => new("prohibido", "No tienes permiso para esta operación", 403, p.Motivo),
        SeparacionFunciones s => new("prohibido", "No tienes permiso para esta operación", 403, s.Motivo),
        TransicionInvalida t => new("conflicto-estado", "La operación no es posible en el estado actual", 409, t.Message),
        Conflicto c => new("conflicto-estado", "La operación no es posible en el estado actual", 409, c.Motivo),
        DemasiadosIntentos d => new("demasiadas-solicitudes", "Demasiados intentos", 429, d.Motivo),
        // #779: sin conexiones libres (o la base no contesta a tiempo): es pasajero, no un error de la API.
        NoDisponible or Npgsql.NpgsqlException { InnerException: TimeoutException } => new("no-disponible", "El servicio no está disponible, intenta en unos minutos", 503),
        _ => new("interno", "Ocurrió un error, intenta de nuevo", 500),
    };

    private static Problema Validacion(SortedDictionary<string, string> campos) =>
        new("validacion-fallida", "Hay datos por corregir", 422, null, campos);

    /// <summary>
    /// Un cuerpo JSON mal formado o con un value object inválido llega envuelto en
    /// <see cref="BadHttpRequestException"/>/<see cref="JsonException"/>: se busca la causa real.
    /// </summary>
    public static Exception Desenvolver(Exception e)
    {
        for (var x = e; x is not null; x = x.InnerException)
        {
            if (x is ErrorValor or ErrorDominio)
            {
                return x;
            }
            if (x is JsonException j)
            {
                // Campos obligatorios que faltan: System.Text.Json los nombra (ya en snake_case) en el mensaje
                // «… missing required properties including: 'primer_apellido', 'curp'.». Un error por campo.
                if (j.Message.Contains("missing required properties", StringComparison.Ordinal))
                {
                    var faltan = CamposFaltantes().Matches(j.Message[j.Message.IndexOf(':', StringComparison.Ordinal)..])
                        .Select(m => m.Groups[1].Value)
                        .ToList();
                    if (faltan.Count > 0)
                    {
                        return new ValidacionCampos(new SortedDictionary<string, string>(
                            faltan.ToDictionary(c => c, _ => "Este dato es obligatorio"), StringComparer.Ordinal));
                    }
                }
                var campo = (j.Path ?? "$").TrimStart('$', '.');
                return new Validacion(
                    campo.Length > 0 ? campo : "cuerpo",
                    j.Message.StartsWith(Infra.TextoSinNul.Mensaje, StringComparison.Ordinal) ? CaracteresNoValidos : "El dato no tiene el formato esperado");
            }
        }
        // #632: un dato de la ruta o de la consulta con otro tipo (?gestor=abc): se dice cuál.
        if (e is BadHttpRequestException { StatusCode: 400 } m && ParametroInvalido().Match(m.Message) is { Success: true } p)
        {
            return new Validacion(JsonNamingPolicy.SnakeCaseLower.ConvertName(p.Groups[1].Value), "El dato no tiene el formato esperado");
        }
        return e is BadHttpRequestException b && b.StatusCode is 400 or 415
            ? new Validacion("cuerpo", "La solicitud no tiene el formato esperado")
            : e;
    }

    public static Task Escribir(HttpContext http, Problema p)
    {
        ArgumentNullException.ThrowIfNull(http);
        http.Response.StatusCode = p.Status;
        return http.Response.WriteAsJsonAsync(p, (JsonSerializerOptions?)null, ContentType);
    }
}

/// <summary>Middleware de errores: toda excepción sale como problem+json; las internas se registran.</summary>
public sealed partial class ManejadorErrores(ILogger<ManejadorErrores> log) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var causa = Problemas.Desenvolver(exception);
        var p = Problemas.De(causa);
        if (p.Status >= 500)
        {
            // Solo el tipo y el mensaje técnico al registro; nunca el cuerpo de la solicitud.
            ErrorInterno(log, causa);
        }
        await Problemas.Escribir(httpContext, p);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "error interno")]
    private static partial void ErrorInterno(ILogger log, Exception e);
}
