using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Catastro.Core;
using Catastro.Core.Pagos;
using Catastro.Core.Valores;

namespace Catastro.Api.Infra;

/// <summary>Rechazo de Openpay con su cuerpo de error (<c>http_code</c>, <c>error_code</c>, <c>category</c>…).</summary>
public sealed class ErrorOpenpay : Exception
{
    public int HttpCode { get; }

    /// <summary>Código crudo (1001 inválida, 1005 no existe, 1006 orden repetida, 3001 declinada…).</summary>
    public int ErrorCode { get; }

    /// <summary><c>request</c>, <c>internal</c> o <c>gateway</c>.</summary>
    public string Categoria { get; }

    public string? RequestId { get; }

    public ErrorOpenpay(int httpCode, int errorCode, string categoria, string descripcion, string? requestId = null)
        : base($"openpay {httpCode}/{errorCode} ({categoria}): {descripcion}") =>
        (HttpCode, ErrorCode, Categoria, RequestId) = (httpCode, errorCode, categoria, requestId);

    public ErrorOpenpay() : this(0, 0, "", "") { }

    public ErrorOpenpay(string mensaje) : this(0, 0, "", mensaje) { }

    public ErrorOpenpay(string mensaje, Exception interno) : base(mensaje, interno) => Categoria = "";

    /// <summary>El banco o el antifraude declinó la tarjeta (gateway, 3xxx): respuesta de negocio, no caída.</summary>
    public bool EsRechazo => Categoria == "gateway";

    /// <summary>El <c>order_id</c> ya se cobró antes (1006): reintentar no duplica el cargo.</summary>
    public bool EsOrdenRepetida => ErrorCode == 1006;
}

/// <summary>
/// Openpay SOLO en sandbox (RF-PAG-02..05). Portado de infra/openpay.rs.
/// Basic Auth con la llave privada; <c>order_id</c> en cada cargo (idempotencia); la tarjeta llega como
/// <c>source_id</c> (Openpay.js); el importe viaja como número JSON con dos decimales, jamás flotante.
/// Se registran solo identificadores, nunca nombre ni correo del cliente.
/// </summary>
public sealed partial class Openpay : IPasarelaPago
{
    /// <summary>Único host aceptado. Producción (<c>api.openpay.mx</c>) se rechaza al construir.</summary>
    public const string HostSandbox = "sandbox-api.openpay.mx";

    private readonly HttpClient _http;
    private readonly ILogger _log;

    /// <summary><c>{base}/v1/{merchant_id}</c>.</summary>
    public string Raiz { get; }

    private Openpay(HttpClient http, string raiz, ILogger log) => (_http, Raiz, _log) = (http, raiz, log);

    /// <summary>Acepta <c>https://sandbox-api.openpay.mx</c> con o sin <c>/v1</c>. Otro host o <c>http</c> se rechaza.</summary>
    public static Openpay Nuevo(string baseUrl, string merchantId, string llavePrivada, ILogger log, HttpMessageHandler? manejador = null, bool soloSandbox = true)
    {
        var raiz = NormalizarBase(baseUrl);
        if (soloSandbox && (!Uri.TryCreate(raiz, UriKind.Absolute, out var u) || u.Scheme != "https" || u.Host != HostSandbox))
        {
            throw new InvalidOperationException($"solo se permite el sandbox ({HostSandbox})");
        }
        if (!EsIdentificador(merchantId))
        {
            throw new InvalidOperationException("OPENPAY_MERCHANT_ID inválido");
        }
        var http = manejador is null ? new HttpClient() : new HttpClient(manejador);
        http.Timeout = TimeSpan.FromSeconds(20);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{llavePrivada}:")));
        return new Openpay(http, $"{raiz}/v1/{merchantId}", log);
    }

    /// <summary>Quita <c>/</c> y <c>/v1</c> finales: el <c>.env</c> puede traer <c>https://sandbox-api.openpay.mx/v1/</c>.</summary>
    private static string NormalizarBase(string b)
    {
        b = (b ?? "").Trim().TrimEnd('/');
        if (b.EndsWith("/v1", StringComparison.Ordinal))
        {
            b = b[..^3];
        }
        return b.Length == 0 ? throw new InvalidOperationException("OPENPAY_BASE_URL vacío") : b;
    }

    public static bool EsIdentificador(string s) => s.Length is > 0 and <= 64 && s.All(char.IsAsciiLetterOrDigit);

    public async Task<CargoPasarela> CrearCargo(SolicitudCargo solicitud, CancellationToken ct = default)
    {
        // Exactamente `application/json`, como la API de Rust: sin `; charset=utf-8` (el cuerpo ya va en UTF-8).
        string cuerpo;
        try
        {
            cuerpo = CuerpoCargo(solicitud);
        }
        catch (Exception e) when (e is ArgumentException or JsonException or InvalidOperationException or ErrorValor)
        {
            throw new CargoNoEnviado(e);
        }
        using var contenido = new StringContent(cuerpo, Encoding.UTF8);
        contenido.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var r = await _http.PostAsync(new Uri($"{Raiz}/charges"), contenido, ct);
        return Registrar(Interpretar((int)r.StatusCode, await r.Content.ReadAsStringAsync(ct)));
    }

    public async Task<CargoPasarela> ConsultarCargo(string openpayId, CancellationToken ct = default)
    {
        // Va en la ruta: nada de `/`, `?` ni `..` que cambie el recurso consultado.
        if (!EsIdentificador(openpayId))
        {
            throw new InvalidOperationException("openpay_id inválido");
        }
        using var r = await _http.GetAsync(new Uri($"{Raiz}/charges/{openpayId}"), ct);
        return Registrar(Interpretar((int)r.StatusCode, await r.Content.ReadAsStringAsync(ct)));
    }

    public async Task<CargoListado?> BuscarCargoPorOrden(string orderId, CancellationToken ct = default)
    {
        using var r = await _http.GetAsync(new Uri($"{Raiz}/charges?order_id={Uri.EscapeDataString(orderId)}&limit=100"), ct);
        var cuerpo = await r.Content.ReadAsStringAsync(ct);
        ValidarRespuesta((int)r.StatusCode, cuerpo);
        using var datos = JsonDocument.Parse(cuerpo);
        return datos.RootElement.EnumerateArray()
            .Where(c => Texto(c, "order_id") == orderId)
            .Select(CargoDeListado).SingleOrDefault();
    }

    public async Task<IReadOnlyList<CargoListado>> ListarCargos(DateOnly desde, DateOnly hasta, CancellationToken ct = default)
    {
        const int limite = 100;
        List<CargoListado> cargos = [];
        for (var offset = 0; ; offset += limite)
        {
            var url = FormattableString.Invariant(
                $"{Raiz}/charges?creation%5Bgte%5D={desde:yyyy-MM-dd}&creation%5Blte%5D={hasta:yyyy-MM-dd}&limit={limite}&offset={offset}");
            using var r = await _http.GetAsync(new Uri(url), ct);
            var cuerpo = await r.Content.ReadAsStringAsync(ct);
            ValidarRespuesta((int)r.StatusCode, cuerpo);
            using var pagina = JsonDocument.Parse(cuerpo);
            foreach (var c in pagina.RootElement.EnumerateArray())
            {
                // El comercio puede tener cargos de otras aplicaciones o métodos/estados que Catastro no usa.
                if (CargoDeListado(c) is { } listado)
                {
                    cargos.Add(listado);
                }
            }
            if (pagina.RootElement.GetArrayLength() < limite)
            {
                return cargos;
            }
        }
    }

    private static CargoListado? CargoDeListado(JsonElement c) =>
        Texto(c, "order_id") is { Length: > 0 } orderId
        && Texto(c, "id") is { } id && EsIdentificador(id)
        && Texto(c, "currency") == "MXN"
        && EnumBd.TryParse<MetodoPago>(Texto(c, "method") ?? "", out var metodo)
        && EnumBd.TryParse<EstadoCargo>(Texto(c, "status") ?? "", out _)
        && c.TryGetProperty("creation_date", out var fecha) && fecha.TryGetDateTimeOffset(out var creadoEn)
            ? new CargoListado(orderId, metodo, creadoEn, InterpretarCargo(c))
            : null;

    internal static DateOnly DiaLocal(DateTimeOffset fecha) => DateOnly.FromDateTime(fecha.ToOffset(TimeSpan.FromHours(-6)).DateTime);

    public async Task<CargoPasarela> Devolver(string openpayId, CancellationToken ct = default)
    {
        if (!EsIdentificador(openpayId))
        {
            throw new InvalidOperationException("openpay_id inválido");
        }
        using var contenido = new StringContent("""{"description":"Trámite rechazado"}""", Encoding.UTF8);
        contenido.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var r = await _http.PostAsync(new Uri($"{Raiz}/charges/{openpayId}/refund"), contenido, ct);
        return Registrar(Interpretar((int)r.StatusCode, await r.Content.ReadAsStringAsync(ct)));
    }

    private CargoPasarela Registrar(CargoPasarela c)
    {
        Respondio(_log, c.OpenpayId, c.Estado);
        return c;
    }

    /// <summary>Cuerpo JSON de <c>POST /charges</c>. El importe se escribe como número exacto (<c>350.00</c>).</summary>
    public static string CuerpoCargo(SolicitudCargo s)
    {
        ArgumentNullException.ThrowIfNull(s);
        using var m = new MemoryStream();
        using (var w = new Utf8JsonWriter(m, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("method", s.Metodo.Metodo.Texto());
            w.WritePropertyName("amount");
            w.WriteRawValue(s.Monto.ComoTexto());
            w.WriteString("currency", "MXN");
            w.WriteString("description", s.Descripcion);
            w.WriteString("order_id", s.OrderId);
            w.WriteStartObject("customer");
            w.WriteString("name", s.Cliente.Nombre);
            w.WriteString("email", s.Cliente.Correo.Valor);
            w.WriteEndObject();
            switch (s.Metodo)
            {
                // RF-PAG-02: siempre con 3D Secure; Openpay responde `charge_pending` y la URL.
                case MetodoCargo.Tarjeta t:
                    w.WriteString("source_id", t.SourceId);
                    w.WriteString("device_session_id", t.DeviceSessionId);
                    w.WriteBoolean("use_3d_secure", true);
                    w.WriteString("redirect_url", t.UrlRetorno);
                    break;
                case MetodoCargo.Tienda t:
                    w.WriteString("due_date", FechaOpenpay(t.FechaLimite));
                    break;
                case MetodoCargo.Spei { FechaLimite: { } limite }:
                    w.WriteString("due_date", FechaOpenpay(limite));
                    break;
                default:
                    break;
            }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(m.ToArray());
    }

    /// <summary>Openpay interpreta <c>due_date</c> sin zona en hora de la Ciudad de México: UTC−6 fijo.</summary>
    public static string FechaOpenpay(DateTimeOffset f) =>
        f.ToUniversalTime().AddHours(-6).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>Traduce estado HTTP + cuerpo a un cargo o a un <see cref="ErrorOpenpay"/>.</summary>
    public static CargoPasarela Interpretar(int estado, string cuerpo)
    {
        ValidarRespuesta(estado, cuerpo);
        using var d = JsonDocument.Parse(cuerpo);
        return InterpretarCargo(d.RootElement);
    }

    private static string? Texto(JsonElement objeto, string nombre) =>
        objeto.TryGetProperty(nombre, out var valor) && valor.ValueKind == JsonValueKind.String ? valor.GetString() : null;

    private static void ValidarRespuesta(int estado, string cuerpo)
    {
        if (estado is < 200 or >= 300)
        {
            try
            {
                using var e = JsonDocument.Parse(cuerpo);
                var r = e.RootElement;
                string? S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                if (r.ValueKind == JsonValueKind.Object && r.TryGetProperty("error_code", out var codigo))
                {
                    throw new ErrorOpenpay(
                        r.TryGetProperty("http_code", out var h) && h.ValueKind == JsonValueKind.Number ? h.GetInt32() : estado,
                        codigo.GetInt32(), S("category") ?? "", S("description") ?? "", S("request_id"));
                }
            }
            catch (JsonException)
            {
            }
            throw new HttpRequestException($"openpay: HTTP {estado} sin cuerpo de error reconocible");
        }
    }

    private static CargoPasarela InterpretarCargo(JsonElement c)
    {
        var status = c.GetProperty("status").GetString() ?? "";
        if (!EnumBd.TryParse<EstadoCargo>(status, out var estadoCargo))
        {
            throw new InvalidOperationException($"openpay: estado de cargo desconocido: {status}");
        }
        // Openpay deja el cargo en `completed` y agrega `refund` al devolverlo (respuesta real del sandbox). Solo cuenta la total.
        if (c.TryGetProperty("refund", out var dev) && dev.ValueKind == JsonValueKind.Object
            && dev.TryGetProperty("status", out var ds) && ds.GetString() == "completed"
            && dev.TryGetProperty("amount", out var da) && Dinero.Parse(da.GetRawText()) == Dinero.Parse(c.GetProperty("amount").GetRawText()))
        {
            estadoCargo = EstadoCargo.Refunded;
        }
        var monto = Dinero.Parse(c.GetProperty("amount").GetRawText());
        JsonElement? pm = c.TryGetProperty("payment_method", out var p) && p.ValueKind == JsonValueKind.Object ? p : null;
        string? De(string tipo, string campo) =>
            pm is { } x && x.TryGetProperty("type", out var t) && t.GetString() == tipo && x.TryGetProperty(campo, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()
                : null;
        var autorizacion = c.TryGetProperty("authorization", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
        return new CargoPasarela(
            c.GetProperty("id").GetString()!,
            estadoCargo,
            monto,
            De("bank_transfer", "clabe") ?? De("store", "reference"),
            De("store", "barcode_url"),
            De("redirect", "url"),
            // Con 3D Secure llega "" hasta que el banco autoriza.
            string.IsNullOrEmpty(autorizacion) ? null : autorizacion,
            c.TryGetProperty("error_code", out var ec) && ec.ValueKind == JsonValueKind.Number ? ec.GetInt32() : null);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "openpay respondió {OpenpayId}: {Estado}")]
    private static partial void Respondio(ILogger log, string openpayId, EstadoCargo estado);
}

/// <summary>
/// Doble para pruebas y para local sin llaves. Imita lo observable de Openpay: tarjeta → <c>charge_pending</c>
/// con URL de 3DS, SPEI/tienda → <c>in_progress</c> con referencia, <c>order_id</c> repetido → 409/1006 y, si se
/// pide, tarjetas declinadas (3001).
/// </summary>
public sealed class PasarelaFalsa : IPasarelaPago
{
    private readonly ConcurrentDictionary<string, CargoListado> _cargos = new(StringComparer.Ordinal);
    private readonly Lock _candado = new();
    private long _contador;

    public bool DeclinarTarjetas { get; set; }

    public bool CompletarTarjetasAlCrear { get; set; }

    public bool CompletarReferenciasAlCrear { get; init; }

    public Task<CargoPasarela> Devolver(string openpayId, CancellationToken ct = default)
    {
        FijarEstado(openpayId, EstadoCargo.Refunded);
        return ConsultarCargo(openpayId, ct);
    }

    /// <summary>Simula lo que confirmaría la re-consulta tras un webhook (3DS aprobado, SPEI recibido…).</summary>
    public bool FijarEstado(string openpayId, EstadoCargo estado)
    {
        lock (_candado)
        {
            if (!_cargos.TryGetValue(openpayId, out var x))
            {
                return false;
            }
            _cargos[openpayId] = x with
            {
                Cargo = x.Cargo with
                {
                    Estado = estado,
                    Autorizacion = estado == EstadoCargo.Completed ? "801585" : x.Cargo.Autorizacion,
                },
            };
            return true;
        }
    }

    /// <summary>Pone un cargo tal cual (con el <c>openpay_id</c> que se quiera) para pruebas de conciliación.</summary>
    public void Sembrar(string orderId, CargoPasarela cargo)
    {
        ArgumentNullException.ThrowIfNull(cargo);
        _cargos[cargo.OpenpayId] = new CargoListado(orderId, MetodoPago.Tienda, DateTimeOffset.UtcNow, cargo);
    }

    public Task<CargoPasarela> CrearCargo(SolicitudCargo solicitud, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var s = solicitud;
        if (s.Metodo is MetodoCargo.Tarjeta && DeclinarTarjetas)
        {
            throw new ErrorOpenpay(402, 3001, "gateway", "The card was declined by the bank");
        }
        lock (_candado)
        {
            if (_cargos.Values.Any(x => x.OrderId == s.OrderId))
            {
                throw new ErrorOpenpay(409, 1006, "request", "The order_id has already been processed");
            }
            var n = Interlocked.Increment(ref _contador);
            // Único entre corridas: las pruebas comparten la base y `openpay_id` es UNIQUE.
            var openpayId = $"trfalso{Guid.CreateVersion7():N}";
            var c = s.Metodo switch
            {
                MetodoCargo.Tarjeta when CompletarTarjetasAlCrear => new CargoPasarela(openpayId, EstadoCargo.Completed, s.Monto, Autorizacion: "801585"),
                MetodoCargo.Tarjeta => new CargoPasarela(openpayId, EstadoCargo.ChargePending, s.Monto,
                    Url3ds: $"https://{Openpay.HostSandbox}/falso/{openpayId}/redirect"),
                MetodoCargo.Spei or MetodoCargo.Tienda when CompletarReferenciasAlCrear =>
                    new CargoPasarela(openpayId, EstadoCargo.Completed, s.Monto, Autorizacion: "801585"),
                MetodoCargo.Spei => new CargoPasarela(openpayId, EstadoCargo.InProgress, s.Monto,
                    Referencia: n.ToString("D18", CultureInfo.InvariantCulture)),
                _ => new CargoPasarela(openpayId, EstadoCargo.InProgress, s.Monto,
                    Referencia: $"1010{n:D12}",
                    UrlComprobante: $"https://{Openpay.HostSandbox}/barcode/1010{n:D12}"),
            };
            _cargos[openpayId] = new CargoListado(s.OrderId, s.Metodo.Metodo, DateTimeOffset.UtcNow, c);
            return Task.FromResult(c);
        }
    }

    public Task<CargoPasarela> ConsultarCargo(string openpayId, CancellationToken ct = default) =>
        _cargos.TryGetValue(openpayId, out var x)
            ? Task.FromResult(x.Cargo)
            : throw new ErrorOpenpay(404, 1005, "request", "The requested resource doesn't exist");

    public Task<IReadOnlyList<CargoListado>> ListarCargos(DateOnly desde, DateOnly hasta, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<CargoListado>>([.. _cargos.Values.Where(c =>
        {
            var dia = Openpay.DiaLocal(c.CreadoEn);
            return dia >= desde && dia <= hasta;
        })]);
    }

    public Task<CargoListado?> BuscarCargoPorOrden(string orderId, CancellationToken ct = default) =>
        Task.FromResult(_cargos.Values.SingleOrDefault(c => c.OrderId == orderId));
}
