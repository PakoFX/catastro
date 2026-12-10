using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Core.Puertos;
using Catastro.Core.Valores;

namespace Catastro.Api.Infra;

/// <summary>
/// RF-CTA-05: CURP contra RENAPO con Didit (ERS §9.1), <c>POST /v3/database-validation/</c>, solo con el número
/// (sin imágenes). Didit compara el nombre declarado con el del registro y responde con un
/// <c>outcome_code</c> por servicio y un <c>match_type</c> general. La llave de sandbox (<c>sk_test_…</c>) no
/// consulta el registro ni cobra: siempre responde coincidencia total.
/// <para>
/// Lo que no es una respuesta de RENAPO (registro caído, 429, 5xx, timeout) es excepción: la cola reintenta.
/// Un 4xx distinto de 429 también, porque es un error nuestro (llave, formato) y no dice nada de la CURP.
/// </para>
/// </summary>
public sealed class RenapoDidit(HttpClient http, string llave) : IValidadorCurp
{
    public string Proveedor => "didit";

    public async Task<ConsultaRenapo> Consultar(Curp curp, string nombreDeclarado, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(curp);
        using var req = new HttpRequestMessage(HttpMethod.Post, "v3/database-validation/")
        {
            Content = JsonContent.Create(new Dictionary<string, object>
            {
                ["issuing_state"] = "MEX",
                ["identification_number"] = curp.Valor,
                ["full_name"] = nombreDeclarado,
                ["consent"] = true,
            }),
        };
        req.Headers.Add("x-api-key", llave);
        using var r = await http.SendAsync(req, ct);
        var crudo = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"didit respondió {(int)r.StatusCode}", null, r.StatusCode);
        }
        return Interpretar(crudo);
    }

    /// <summary>Convierte la respuesta de Didit en la de RENAPO. Pública para probarla con respuestas grabadas.</summary>
    public static ConsultaRenapo Interpretar(string crudo)
    {
        using var doc = JsonDocument.Parse(crudo);
        var raiz = doc.RootElement;
        var requestId = Texto(raiz, "request_id");
        var dv = raiz.TryGetProperty("database_validation", out var d) ? d : default;
        var codigos = dv.ValueKind == JsonValueKind.Object && dv.TryGetProperty("validations", out var vs) && vs.ValueKind == JsonValueKind.Array
            ? vs.EnumerateArray().Select(v => Texto(v, "outcome_code")).OfType<string>().ToList()
            : [];
        RespuestaRenapo respuesta = codigos switch
        {
            _ when codigos.Any(c => c is "REGISTRY_UNAVAILABLE" or "REGISTRY_ERROR" or "INCONCLUSIVE")
                => throw new HttpRequestException("didit: RENAPO no respondió", null, HttpStatusCode.BadGateway),
            _ when codigos.Contains("DOCUMENT_NOT_FOUND") => new RespuestaRenapo.NoEncontrada(),
            _ when codigos.Any(c => c is "DECEASED" or "DOCUMENT_SUPERSEDED") => new RespuestaRenapo.DadaDeBaja(),
            _ when codigos.Any(c => c is "NO_MATCH" or "PARTIAL_MATCH") => new RespuestaRenapo.NombreDistinto(),
            _ when codigos.Contains("MATCH") => new RespuestaRenapo.Coincide(),
            _ => (dv.ValueKind == JsonValueKind.Object ? Texto(dv, "match_type") : null) switch
            {
                "full_match" => new RespuestaRenapo.Coincide(),
                "partial_match" or "no_match" => new RespuestaRenapo.NombreDistinto(),
                _ => throw new HttpRequestException("didit: respuesta sin resultado", null, HttpStatusCode.BadGateway),
            },
        };
        return new ConsultaRenapo(respuesta, requestId, crudo);
    }

    private static string? Texto(JsonElement e, string campo) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(campo, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>Timeout de 5 s (ERS §9.2): lo que tarde más se reintenta desde la cola.</summary>
    public static HttpClient Cliente(string url = "https://verification.didit.me/") =>
        new() { BaseAddress = new Uri(url), Timeout = TimeSpan.FromSeconds(5) };
}

/// <summary>
/// Doble de RENAPO para local, CI y pruebas (sin <c>DIDIT_API_KEY</c>). Las CURP del padrón son de
/// <c>Catastro.Datagen</c> y no son de nadie, así que toda CURP coincide, salvo las de
/// <see cref="Casos"/>, que reproducen cada respuesta. Nunca se usan CURP reales.
/// </summary>
public sealed class RenapoFalso : IValidadorCurp
{
    /// <summary>CURP de prueba (estructura y dígito válidos) con la respuesta que provocan.</summary>
    public static readonly IReadOnlyDictionary<string, string> Casos = new Dictionary<string, string>
    {
        [NoExiste] = "no_encontrada",
        [DeBaja] = "dada_de_baja",
        [OtroNombre] = "nombre_distinto",
        [SinRespuesta] = "timeout",
    };

    public const string NoExiste = "NEXI900101HVZXXX04";
    public const string DeBaja = "BAJA900101HVZXXX08";
    public const string OtroNombre = "NOMB900101HVZXXX04";
    public const string SinRespuesta = "TIEM900101HVZXXX00";

    public string Proveedor => "falso";

    public Task<ConsultaRenapo> Consultar(Curp curp, string nombreDeclarado, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(curp);
        RespuestaRenapo r = Casos.GetValueOrDefault(curp.Valor) switch
        {
            "no_encontrada" => new RespuestaRenapo.NoEncontrada(),
            "dada_de_baja" => new RespuestaRenapo.DadaDeBaja(),
            "nombre_distinto" => new RespuestaRenapo.NombreDistinto(),
            "timeout" => throw new TaskCanceledException("RENAPO falso: sin respuesta"),
            _ => new RespuestaRenapo.Coincide(),
        };
        return Task.FromResult(new ConsultaRenapo(r, null, JsonSerializer.Serialize(new { proveedor = "falso", resultado = r.Clave })));
    }
}
