using System.Globalization;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Recibos;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Catastro.Api.Dominio.Recibos;

/// <summary>
/// Recibos por vivienda (RF-40..42, ERS §13): luz, agua y predial de un predio, vinculación de contratos, carga del
/// recibo y archivo de convenio. Quién ve un predio lo decide el RLS de <c>cartografia.predio</c>; aquí solo se exige
/// el permiso. Ciudadano: <c>recibo:subir:propios</c>. Ventanilla: <c>recibo:capturar:todos</c>.
/// Portado de dominio/recibos/mod.rs.
/// </summary>
public sealed class RecibosModulo : IModulo
{
    private static readonly string[] Ver = ["predio:ver:propios", "predio:ver:instrumento", "predio:ver:todos"];
    private static readonly string[] SubirPermisos = ["recibo:subir:propios", "recibo:capturar:todos"];
    private const string Capturar = "recibo:capturar:todos";

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("").WithTags("recibos");

        g.MapGet("/predios/{uuid}/recibos", RecibosPredio).WithName("recibos_predio")
            .WithSummary("RF-40: tarjetas de luz, agua y predial e historial de un servicio. Lo ve quien ve el predio.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(422);
        g.MapPost("/predios/{uuid}/contratos", VincularServicio).WithName("vincular_servicio")
            .WithSummary("RF-41: vincula un RPU de CFE o una cuenta de CMAS al predio.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/predios/{uuid}/recibos", SubirRecibo).WithName("subir_recibo")
            .WithSummary("RF-41/42: sube un recibo de luz o agua (multipart).")
            .WithDescription("El ciudadano adjunta el PDF o la foto (origen `carga_ciudadano`); ventanilla lo captura con o sin archivo (`captura_ventanilla`).")
            .Accepts<IFormFile>("multipart/form-data").DisableAntiforgery()
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/predios/{uuid}/recibos/{id}/archivo", ArchivoRecibo).WithName("archivo_recibo")
            .WithSummary("PDF o foto de un recibo. Lo ve quien ve el predio.")
            .Produces(200, contentType: "application/octet-stream").ProducesProblem(401).ProducesProblem(404);
        g.MapPost("/recibos/convenio", CargarConvenio).WithName("cargar_convenio")
            .WithSummary("RF-42: ventanilla carga el archivo de convenio de CFE o CMAS.")
            .WithDescription("Las filas buenas entran con origen `convenio_archivo` y su lote; las malas regresan con línea y motivo. El mismo archivo no se carga dos veces.")
            .Accepts<IFormFile>("multipart/form-data").DisableAntiforgery()
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422);
    }

    private static void ExigirAlguno(Sesion s, string[] permisos) => s.Exigir(permisos.FirstOrDefault(s.Tiene) ?? permisos[0]);

    /// <summary>Un uuid mal formado es 404 «predio», como en Rust.</summary>
    private static Guid Uuid(string texto) => Guid.TryParse(texto, out var u) ? u : throw new NoEncontrado("predio");

    /// <summary>Fecha UTC, como <c>Utc::now().date_naive()</c> de Rust para el estado efectivo.</summary>
    private static DateOnly HoyUtc(IReloj reloj) => DateOnly.FromDateTime(reloj.Ahora().UtcDateTime);

    private static async Task<Ok<RecibosPredio>> RecibosPredio(string uuid, [AsParameters] ConsultaRecibos q, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        ExigirAlguno(s, Ver);
        var servicio = q.TipoServicio();
        var v = await ServicioRecibos.Consultar(pg, s.Ctx, Uuid(uuid), servicio, q.Paginado(), ct);
        var hoy = HoyUtc(reloj);
        var servicios = EnumBd.Todos<TipoServicio>().Order().Select(t => new ResumenServicio(
            EnumBd.Texto(t),
            [.. v.Contratos.Where(c => c.Servicio == t).Select(ContratoServicio.De)],
            v.Ultimos.FirstOrDefault(r => r.Servicio == t) is { } u ? ReciboVivienda.De(u, hoy) : null)).ToList();
        return TypedResults.Ok(new RecibosPredio(servicios, [.. v.Historial.Select(r => ReciboVivienda.De(r, hoy))], v.Total));
    }

    private static async Task<Created<ContratoServicio>> VincularServicio(string uuid, VincularServicioBody b, Sesion s, Pg pg, CancellationToken ct)
    {
        ExigirAlguno(s, SubirPermisos);
        var c = await ServicioRecibos.Vincular(pg, s.Ctx, Uuid(uuid), b.Proveedor, b.NumeroCuenta, b.TitularNombre, ct);
        return TypedResults.Created((string?)null, ContratoServicio.De(c));
    }

    /// <summary>Lee un multipart: texto por campo (recortado; vacío = no viene) y el archivo (vacío = no viene).</summary>
    private static async Task<(Dictionary<string, string> Campos, byte[]? Archivo)> LeerPartes(HttpRequest req, CancellationToken ct)
    {
        IFormCollection form;
        try
        {
            form = await req.ReadFormAsync(ct);
        }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException or IOException)
        {
            throw new Validacion("archivo", "No se pudo leer el envío");
        }
        var campos = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (nombre, valores) in form)
        {
            if (valores.LastOrDefault()?.Trim() is { Length: > 0 } v)
            {
                campos[nombre] = v;
            }
        }
        byte[]? archivo = null;
        if (form.Files.GetFile("archivo") is { Length: > 0 } f)
        {
            using var m = new MemoryStream();
            await f.CopyToAsync(m, ct);
            archivo = m.ToArray();
        }
        return (campos, archivo);
    }

    private static (ContratoId Contrato, DatosRecibo Datos) DatosRecibo(Dictionary<string, string> c)
    {
        string Texto(string k, string msg) => c.TryGetValue(k, out var v) ? v : throw new Validacion(k, msg);
        DateOnly Fecha(string k) => ReglasRecibos.Fecha(Texto(k, "Captura la fecha"), out var f) ? f : throw new Validacion(k, "Fecha inválida");
        var contrato = long.TryParse(Texto("contrato", "Elige el servicio"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var id)
            ? id
            : throw new Validacion("contrato", "Elige el servicio");
        var periodoInicio = Fecha("periodo_inicio");
        var periodoFin = Fecha("periodo_fin").AddDays(1);
        var fechaEmision = Fecha("fecha_emision");
        var fechaLimite = Fecha("fecha_limite");
        decimal? consumo = c.TryGetValue("consumo", out var cs)
            ? ReglasRecibos.Numero(cs, out var n) ? n : throw new Validacion("consumo", "Número inválido")
            : null;
        Dinero importe;
        try
        {
            importe = Dinero.Parse(Texto("importe", "Captura el importe"));
        }
        catch (ErrorValor)
        {
            throw new Validacion("importe", "Monto inválido");
        }
        var estado = EnumBd.TryParse<EstadoRecibo>(c.GetValueOrDefault("estado", "pendiente"), out var e)
            ? e
            : throw new Validacion("estado", "Usa pendiente o pagado");
        DateOnly? pagadoEn = c.ContainsKey("pagado_en") ? Fecha("pagado_en") : null;
        return (new ContratoId(contrato), new DatosRecibo(periodoInicio, periodoFin, fechaEmision, fechaLimite, consumo, importe, estado, pagadoEn));
    }

    private static async Task<Created<ReciboCreado>> SubirRecibo(string uuid, Sesion s, Pg pg, IArchivos archivos, HttpRequest req, CancellationToken ct)
    {
        ExigirAlguno(s, SubirPermisos);
        var origen = s.Tiene(Capturar) ? OrigenRecibo.CapturaVentanilla : OrigenRecibo.CargaCiudadano;
        var predio = Uuid(uuid);
        var (campos, archivo) = await LeerPartes(req, ct);
        var (contrato, datos) = DatosRecibo(campos);
        var id = await ServicioRecibos.Subir(pg, archivos, s.Ctx, predio, new Subida(contrato, datos, archivo, origen), ct);
        return TypedResults.Created((string?)null, new ReciboCreado(id.Valor));
    }

    private static async Task<IResult> ArchivoRecibo(string uuid, string id, Sesion s, Pg pg, IArchivos archivos, HttpResponse res, CancellationToken ct)
    {
        ExigirAlguno(s, Ver);
        // En Rust un `Path<(Uuid, i64)>` mal formado era 400 de Axum (texto plano); aquí 404, como el resto del módulo.
        var recibo = long.TryParse(id, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var r) ? r : throw new NoEncontrado("archivo");
        var (datos, mime) = await ServicioRecibos.Archivo(pg, archivos, s.Ctx, Uuid(uuid), new ReciboServicioId(recibo), ct);
        res.Headers.ContentDisposition = "inline";
        res.Headers.CacheControl = "private, no-store";
        res.Headers.XContentTypeOptions = "nosniff";
        return Results.Bytes(datos, mime);
    }

    private static async Task<Ok<ResultadoConvenio>> CargarConvenio(Sesion s, Pg pg, HttpRequest req, CancellationToken ct)
    {
        s.Exigir(Capturar);
        var (campos, archivo) = await LeerPartes(req, ct);
        if (archivo is null)
        {
            throw new Validacion("archivo", $"Adjunta el CSV con encabezado {ReglasRecibos.ColumnasConvenio}");
        }
        var r = await ServicioRecibos.CargarConvenio(pg, s.Ctx, campos.GetValueOrDefault("proveedor", ""), archivo, ct);
        return TypedResults.Ok(new ResultadoConvenio(r.Lote, r.Aceptados, [.. r.Rechazos.Select(x => new FilaRechazada(x.Linea, x.Motivo))]));
    }
}
