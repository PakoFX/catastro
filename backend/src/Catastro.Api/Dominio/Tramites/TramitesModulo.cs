using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Catastro.Api.Dominio.Tramites;

/// <summary>
/// Trámites en línea (RF-TRA-01/02/04, RF-DOC): solicitar, mis trámites, bandeja, detalle, cancelar,
/// expediente y firma. RLS (0010) decide qué ve cada quien; un trámite ajeno es 404.
/// Portado de dominio/tramites/mod.rs.
/// </summary>
public sealed class TramitesModulo : IModulo
{
    private static readonly string[] Solicitar = ["tramite:solicitar:propios", "tramite:solicitar:instrumento"];
    private static readonly string[] Ver = ["tramite:ver:todos", "tramite:solicitar:propios", "tramite:solicitar:instrumento"];
    private const string Subir = "documento:subir:propios";
    private const string Revisar = "documento:revisar:todos";
    private const string FirmarPermiso = "cedula:firmar:todos";

    public static void Registrar(IServiceCollection servicios)
    {
        // Archivos: R2 si hay credenciales (y no se pidió memoria ni disco); si no, en memoria. `ARCHIVOS=disco`
        // (solo local, sin R2) los guarda en .archivos-local/ de la raíz del repo para que una demo sobreviva a reiniciar la API.
        servicios.AddSingleton<IArchivos>(_ => Environment.GetEnvironmentVariable("ARCHIVOS") switch
        {
            "disco" => new ArchivosEnDisco(Path.Combine(Entorno.Raiz ?? ".", ArchivosEnDisco.CarpetaLocal)),
            not "memoria" when R2.DesdeEntorno() is { } r2 => r2,
            _ => new ArchivosEnMemoria(),
        });
        servicios.AddSingleton<Typst>();
        servicios.AddSingleton<IVerificadorIne, VerificadorIneSimulado>();
        servicios.AddSingleton<Catastro.Api.Trabajos.IManejadorTrabajo, ManejadorAvisarTramite>();
        // #235: el Director firma y el worker emite con la misma llave, la suya (Llavero.De).
        servicios.AddSingleton(_ => Llavero.DesdeEntorno());
        servicios.AddSingleton<Catastro.Api.Trabajos.IManejadorTrabajo, ManejadorVencerDocumento>();
        servicios.AddSingleton<Catastro.Api.Trabajos.IManejadorTrabajo, ManejadorVencerObservaciones>();
        servicios.AddSingleton<Catastro.Api.Trabajos.IManejadorTrabajo, ManejadorVencerDiferencia>();
        // Sin llave de firma la emisión espera en la cola (como en Rust: `make llave`).
        if (LlaveLocal.DesdeEntorno() is { } llave)
        {
            servicios.AddSingleton<IFirmador>(llave);
            servicios.AddSingleton<EmisorDocumentos>();
            servicios.AddSingleton<Catastro.Api.Trabajos.IManejadorTrabajo, ManejadorEmitirDocumento>();
            servicios.AddSingleton<EmisorAcuses>();
            servicios.AddSingleton<Catastro.Api.Trabajos.IManejadorTrabajo, ManejadorEmitirAcuse>();
        }
    }

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/tramites").WithTags("tramites");

        g.MapPost("", SolicitarTramite).WithName("solicitar")
            .WithSummary("Solicita una cédula catastral o una constancia de no adeudo sobre un predio propio o del instrumento.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/requisitos", RequisitosServicio).WithName("requisitos_servicio")
            .WithSummary("Documentos que el catálogo pide hoy para un tipo de trámite (`?tipo=cedula`). Público: las fichas de los servicios (#636).")
            .ProducesProblem(422);
        g.MapGet("/mios", MisTramites).WithName("mis_tramites")
            .WithSummary("Trámites que yo solicité, del más reciente al más viejo (incluye los terminados).")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapGet("", Bandeja).WithName("bandeja")
            .WithSummary("Bandeja de ventanilla y dirección: por omisión solo los abiertos.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapGet("/{folio}", Detalle).WithName("detalle")
            .WithSummary("Detalle con historial y requisitos. Uno ajeno responde 404.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapPost("/{folio}/cancelar", Cancelar).WithName("cancelar")
            .WithSummary("El solicitante cancela un trámite en «recibido», o en «en revisión» hasta una hora después de enviarlo si ningún Gestor lo lleva. El Gestor, el alta exenta que abrió, hasta que envía el trazo.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/{folio}/documentos", SubirDocumento).WithName("subir_documento")
            .WithSummary("El solicitante sube un documento del expediente (multipart: tipo y archivo).")
            .Accepts<IFormFile>("multipart/form-data").DisableAntiforgery()
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapDelete("/{folio}/documentos/{id:long}", QuitarDocumento).WithName("quitar_documento")
            .WithSummary("Antes de enviar el expediente a revisión, el solicitante quita un documento que subió (#635). Para cambiarlo basta con subir otro del mismo tipo.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/{folio}/enviar-revision", EnviarARevision).WithName("enviar_a_revision")
            .WithSummary("El solicitante manda a revisión un trámite en «recibido» o «observaciones» con los documentos obligatorios completos. La constancia sin documentos sigue sola a pago (#986).")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/{folio}/documentos/{id:long}/revision", RevisarDocumento).WithName("revisar_documento")
            .WithSummary("Ventanilla aprueba o rechaza (con motivo) un documento en revisión manual.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/{folio}/documentos/{id:long}/deshacer-rechazo", DeshacerRechazo).WithName("deshacer_rechazo_documento")
            .WithSummary("Ventanilla deshace un rechazo hecho por error: el documento vuelve a revisión mientras el trámite siga en revisión.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/{folio}/enviar-observaciones", EnviarObservaciones).WithName("enviar_observaciones")
            .WithSummary("Ventanilla termina la revisión y manda al solicitante todas las observaciones juntas (#1049). Solo con todos los documentos revisados y algo rechazado o faltante.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapGet("/{folio}/documentos/revisiones", RevisionesDocumentos).WithName("revisiones_documentos")
            .WithSummary("Historial de aprobaciones y rechazos manuales de los documentos del trámite.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapGet("/{folio}/documentos/consultas-ine", ConsultasIne).WithName("consultas_ine")
            .WithSummary("Consultas de vigencia de la INE del expediente, y si hoy responde el simulador (RF-DOC-03).")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapPost("/{folio}/documentos/{id:long}/consulta-ine", ConsultarIne).WithName("consultar_ine")
            .WithSummary("El Gestor pregunta la vigencia de la INE que revisa y compara su CURP y nombre con los de la cuenta. No aprueba ni rechaza, y los datos de la credencial no se guardan.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422).ProducesProblem(503);
        g.MapGet("/{folio}/documentos/{id:long}/archivo", ArchivoDocumento).WithName("archivo_documento")
            .WithSummary("El archivo de un documento, para verlo en el navegador. Lo ve quien ve el trámite.")
            .Produces(200, contentType: "application/octet-stream").ProducesProblem(401).ProducesProblem(404);
        g.MapPost("/{folio}/enviar-a-firma", EnviarAFirma).WithName("enviar_a_firma")
            .WithSummary("El Gestor que lleva la cédula la envía a la firma del Director, ya capturada (BPMN G7). Permiso `cedula:editar:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/{folio}/firmar", Firmar).WithName("firmar")
            .WithSummary("El Director firma un trámite «por autorizar»: pasa a «emitido» y el documento se genera y firma en segundo plano.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/{folio}/regresar", Regresar).WithName("regresar")
            .WithSummary("El Director regresa un trámite «por autorizar», con motivo: la cédula, al Gestor para corregir la captura; la constancia, a observaciones con el documento que se reabre.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/{folio}/documento-emitido", DocumentoEmitidoDe).WithName("documento_emitido")
            .WithSummary("La cédula o constancia emitida del trámite (404 mientras no se emite).")
            .ProducesProblem(401).ProducesProblem(404);
        g.MapGet("/{folio}/documento-emitido/pdf", PdfDocumentoEmitido).WithName("pdf_documento_emitido")
            .WithSummary("PDF firmado de la cédula o constancia del trámite.")
            .Produces(200, contentType: "application/pdf").ProducesProblem(401).ProducesProblem(404);
        g.MapGet("/{folio}/acuse", EstadoAcuse).WithName("estado_acuse")
            .WithSummary("#1140: en qué va el acuse de recibo: listo, preparando, fallido o sin_acuse (trámites anteriores al acuse).")
            .ProducesProblem(401).ProducesProblem(404);
        g.MapPost("/{folio}/acuse/reintentar", ReintentarAcuse).WithName("reintentar_acuse")
            .WithSummary("#1140: si el acuse falló, pide otro intento; en otro estado no hace nada. Devuelve el estado.")
            .ProducesProblem(401).ProducesProblem(404);
        g.MapGet("/{folio}/acuse/pdf", PdfAcuse).WithName("pdf_acuse")
            .WithSummary("PDF firmado del acuse de recibo de la solicitud (RF-TRA-03); 404 mientras el worker no lo emite.")
            .Produces(200, contentType: "application/pdf").ProducesProblem(401).ProducesProblem(404);
    }

    /// <summary>Exige el primero de los permisos que el rol tenga (o el primero de la lista, para el mensaje).</summary>
    private static void ExigirAlguno(Sesion s, string[] permisos) =>
        s.Exigir(permisos.FirstOrDefault(s.Tiene) ?? permisos[0]);

    private static async Task<Created<DetalleTramiteDto>> SolicitarTramite(SolicitudTramite cuerpo, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        ExigirAlguno(s, Solicitar);
        var d = await ServicioTramites.Solicitar(pg, reloj, s.Ctx, ModeloTramites.Tipo(cuerpo.Tipo), cuerpo.Predio, ct);
        return TypedResults.Created((string?)null, DetalleTramiteDto.De(d));
    }

    private static async Task<Ok<IReadOnlyList<RequisitoServicio>>> RequisitosServicio(string? tipo, Anonimo a, Pg pg, CancellationToken ct) =>
        TypedResults.Ok(await ServicioTramites.RequisitosServicio(pg, a.Ctx, tipo ?? "", ct));

    private static async Task<Ok<PaginaTramites>> MisTramites([AsParameters] ConsultaTramites c, Sesion s, Pg pg, CancellationToken ct)
    {
        ExigirAlguno(s, Solicitar);
        var p = await ServicioTramites.Listar(pg, s.Ctx, c.Filtro(bandeja: false), ct);
        return TypedResults.Ok(new PaginaTramites([.. p.Elementos.Select(ResumenTramiteDto.De)], p.Total));
    }

    private static async Task<Ok<PaginaTramites>> Bandeja([AsParameters] ConsultaTramites c, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir("tramite:ver:todos");
        var p = await ServicioTramites.Listar(pg, s.Ctx, c.Filtro(bandeja: true), ct);
        return TypedResults.Ok(new PaginaTramites([.. p.Elementos.Select(ResumenTramiteDto.De)], p.Total));
    }

    private static async Task<Ok<DetalleTramiteDto>> Detalle(string folio, Sesion s, Pg pg, CancellationToken ct)
    {
        ExigirAlguno(s, Ver);
        return TypedResults.Ok(DetalleTramiteDto.De(await ServicioTramites.Detalle(pg, s.Ctx, folio, ct)));
    }

    private static async Task<Ok<DetalleTramiteDto>> Cancelar(string folio, Sesion s, Pg pg, CancellationToken ct)
    {
        // RF-MOV-10: el Gestor cancela el alta exenta que él abrió (el servicio comprueba que sea suya).
        ExigirAlguno(s, [.. Solicitar, "movimiento:abrir:exento"]);
        return TypedResults.Ok(DetalleTramiteDto.De(await ServicioTramites.Cancelar(pg, s.Ctx, folio, ct)));
    }

    private static async Task<Ok<DetalleTramiteDto>> SubirDocumento(string folio, Sesion s, Pg pg, IArchivos archivos, HttpRequest req, CancellationToken ct)
    {
        s.Exigir(s.Tiene(Subir) ? Subir : "movimiento:abrir:exento");
        // #636: la misma lectura que «Mi identidad», con el aviso de «hasta 15 MB» si el envío no cabe.
        var (tipo, datos) = await Cuentas.Subida.Leer(req, ct);
        return TypedResults.Ok(DetalleTramiteDto.De(await ServicioTramites.SubirDocumento(pg, archivos, s.Ctx, folio, tipo, datos, ct)));
    }

    private static async Task<Ok<DetalleTramiteDto>> QuitarDocumento(string folio, long id, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Subir);
        return TypedResults.Ok(DetalleTramiteDto.De(await ServicioTramites.QuitarDocumento(pg, s.Ctx, folio, new DocumentoId(id), ct)));
    }

    private static async Task<Ok<DetalleTramiteDto>> EnviarARevision(string folio, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Subir);
        return TypedResults.Ok(DetalleTramiteDto.De(await ServicioTramites.EnviarARevision(pg, s.Ctx, folio, ct)));
    }

    private static async Task<Ok<DetalleTramiteDto>> RevisarDocumento(string folio, long id, RevisionDocumento r, Sesion s, Pg pg, IReloj reloj, Configuracion config, CancellationToken ct)
    {
        s.Exigir(Revisar);
        EventoDocumento evento = r.Aprobar ? new EventoDocumento.AprobarManual() : new EventoDocumento.Rechazar(r.Motivo ?? "");
        return TypedResults.Ok(DetalleTramiteDto.De(
            await ServicioTramites.RevisarDocumento(pg, reloj, config.UrlPublica, s.Ctx, folio, new DocumentoId(id), evento, r.TitularDocumento, ct)));
    }

    private static async Task<Ok<DetalleTramiteDto>> DeshacerRechazo(string folio, long id, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Revisar);
        return TypedResults.Ok(DetalleTramiteDto.De(await ServicioTramites.DeshacerRechazo(pg, s.Ctx, folio, new DocumentoId(id), ct)));
    }

    private static async Task<Ok<DetalleTramiteDto>> EnviarObservaciones(string folio, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Revisar);
        return TypedResults.Ok(DetalleTramiteDto.De(await ServicioTramites.EnviarObservaciones(pg, s.Ctx, folio, ct)));
    }

    private static async Task<Ok<IReadOnlyList<DocumentoRevisionDto>>> RevisionesDocumentos(string folio, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir("tramite:ver:todos");
        var revisiones = await ServicioTramites.HistorialRevisiones(pg, s.Ctx, folio, ct);
        return TypedResults.Ok<IReadOnlyList<DocumentoRevisionDto>>([.. revisiones.Select(DocumentoRevisionDto.De)]);
    }

    private static async Task<Ok<ConsultasIneDto>> ConsultasIne(string folio, Sesion s, Pg pg, IVerificadorIne verificador, CancellationToken ct)
    {
        s.Exigir("tramite:ver:todos");
        var consultas = await ServicioConsultasIne.Historial(pg, s.Ctx, folio, ct);
        return TypedResults.Ok(new ConsultasIneDto(verificador.Simulado, [.. consultas.Select(ConsultaIneDto.De)]));
    }

    private static async Task<Ok<ConsultaIneDto>> ConsultarIne(string folio, long id, SolicitudConsultaIne c, Sesion s, Pg pg, IVerificadorIne verificador, CancellationToken ct)
    {
        s.Exigir(Revisar);
        return TypedResults.Ok(ConsultaIneDto.De(await ServicioConsultasIne.Consultar(
            pg, verificador, s.Ctx, folio, new DocumentoId(id), NumerosIne.Nuevos(c.Cic, c.IdentificadorCiudadano), FrenteIne.Nuevo(c.Curp, c.Nombre), ct)));
    }

    private static async Task<IResult> ArchivoDocumento(string folio, long id, Sesion s, Pg pg, IArchivos archivos, HttpResponse res, CancellationToken ct)
    {
        ExigirAlguno(s, Ver);
        var (datos, mime) = await ServicioTramites.ArchivoDocumento(pg, archivos, s.Ctx, folio, new DocumentoId(id), ct);
        res.Headers.ContentDisposition = "inline";
        res.Headers.CacheControl = "private, no-store";
        res.Headers.XContentTypeOptions = "nosniff";
        return Results.Bytes(datos, mime);
    }

    private static async Task<Ok<DetalleTramiteDto>> EnviarAFirma(string folio, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir("cedula:editar:todos");
        return TypedResults.Ok(DetalleTramiteDto.De(await ServicioTramites.EnviarAFirma(pg, s.Ctx, folio, ct)));
    }

    private static async Task<Ok<DetalleTramiteDto>> Firmar(string folio, Sesion s, Pg pg, Llavero llavero, CancellationToken ct)
    {
        s.ExigirReciente(FirmarPermiso);
        return TypedResults.Ok(DetalleTramiteDto.De(await ServicioTramites.Firmar(pg, llavero, s.Ctx, folio, ct)));
    }

    private static async Task<Ok<DetalleTramiteDto>> Regresar(string folio, RegresoDirector r, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(FirmarPermiso);
        return TypedResults.Ok(DetalleTramiteDto.De(await ServicioTramites.Regresar(pg, s.Ctx, folio, r.Motivo, r.Requisito, ct)));
    }

    private static async Task<Ok<DocumentoEmitido>> DocumentoEmitidoDe(string folio, Sesion s, Pg pg, CancellationToken ct)
    {
        ExigirAlguno(s, Ver);
        var d = await ServicioTramites.Documento(pg, s.Ctx, folio, ct) ?? throw new NoEncontrado("documento emitido");
        return TypedResults.Ok(DocumentoEmitido.De(d));
    }

    private static async Task<IResult> PdfDocumentoEmitido(string folio, Sesion s, Pg pg, IArchivos archivos, HttpResponse res, CancellationToken ct)
    {
        ExigirAlguno(s, Ver);
        var (nombre, pdf) = await ServicioTramites.PdfDocumento(pg, archivos, s.Ctx, folio, ct);
        res.Headers.ContentDisposition = $"inline; filename=\"{nombre}.pdf\"";
        res.Headers.CacheControl = "private, no-store";
        return Results.Bytes(pdf, "application/pdf");
    }

    private static async Task<Ok<AcuseEstadoDto>> EstadoAcuse(string folio, Sesion s, Pg pg, CancellationToken ct)
    {
        ExigirAlguno(s, Ver);
        return TypedResults.Ok(new AcuseEstadoDto((await ServicioTramites.ConsultarAcuse(pg, s.Ctx, folio, ct)).Texto()));
    }

    private static async Task<Ok<AcuseEstadoDto>> ReintentarAcuse(string folio, Sesion s, Pg pg, CancellationToken ct)
    {
        ExigirAlguno(s, Ver);
        return TypedResults.Ok(new AcuseEstadoDto((await ServicioTramites.ReintentarAcuse(pg, s.Ctx, folio, ct)).Texto()));
    }

    private static async Task<IResult> PdfAcuse(string folio, Sesion s, Pg pg, IArchivos archivos, HttpResponse res, CancellationToken ct)
    {
        ExigirAlguno(s, Ver);
        var (nombre, pdf) = await ServicioTramites.PdfAcuse(pg, archivos, s.Ctx, folio, ct);
        res.Headers.ContentDisposition = $"inline; filename=\"{nombre}.pdf\"";
        res.Headers.CacheControl = "private, no-store";
        return Results.Bytes(pdf, "application/pdf");
    }
}
