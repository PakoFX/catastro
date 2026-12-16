using System.Globalization;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Ordenes;
using Catastro.Core.Pagos;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Catastro.Api.Dominio.Tramites;

/// <param name="Procede"><c>null</c> mientras no se hace.</param>
public sealed record VisitaTramite(long Id, DateTimeOffset Programada, string? Nota, bool? Procede, string? Resultado, DateTimeOffset? RealizadaEn);

public sealed record TipoDocumentoCaso(string Clave, string Nombre);

/// <param name="Asignado">Nombre del Gestor que lo lleva (solo lo ve el personal).</param>
/// <param name="Mio">Lo lleva quien pregunta.</param>
/// <param name="MotivoCambio"><c>compra</c>, <c>herencia</c> o <c>sentencia</c> (cambio de propietario).</param>
/// <param name="CausaBaja"><c>duplicado</c>, <c>error_registro</c>, <c>via_publica</c> o <c>sentencia</c>.</param>
/// <param name="FaltaAceptar">La constancia espera el código del solicitante (RF-TRA-12).</param>
/// <param name="TiposDocumento">Lo que el Gestor puede pedir: los requisitos de este trámite que no consulta el sistema y que aún no están en el expediente (MIG-10).</param>
/// <param name="Movimientos">Historial del caso, del más viejo al más nuevo (ADR-0010). Solo para el personal; <c>null</c> para los demás.</param>
/// <param name="Devolucion">RF-CAS-04 (#236) y MIG-9 (#308): motivo de la última devolución del Director (cobros, trazo, cédula, constancia o movimiento) mientras el caso no vuelva a él; solo para el personal.</param>
/// <param name="Retirables">#766: lo que pidió el Gestor y el solicitante aún no sube; se puede retirar si se pidió por error. Solo para el personal.</param>
/// <param name="SoltarPedido">#926: el Gestor que lo lleva pidió soltarlo y el Director aún no decide. Solo para el personal.</param>
public sealed record CasoTramite(
    string? Asignado,
    bool Mio,
    string? MotivoCambio,
    decimal? Porcentaje,
    string? Transmite,
    string? ClaveSolicitada,
    string? CausaBaja,
    bool FaltaAceptar,
    IReadOnlyList<VisitaTramite> Visitas,
    IReadOnlyList<TipoDocumentoCaso> TiposDocumento,
    IReadOnlyList<MovimientoCaso>? Movimientos,
    string? Devolucion = null,
    IReadOnlyList<TipoDocumentoCaso>? Retirables = null,
    SoltarPedido? SoltarPedido = null);

/// <summary>#926: la solicitud del Gestor para soltar el caso, mientras el Director decide.</summary>
public sealed record SoltarPedido(string Gestor, string Motivo, DateTimeOffset PedidoEn);

/// <summary>#926: una solicitud para soltar un caso, en la lista del Director.</summary>
/// <param name="Abiertos">Casos abiertos que lleva ese Gestor.</param>
public sealed record SolicitudSoltarCaso(string Folio, TipoTramite Tipo, long GestorId, string Gestor, int Abiertos, string Motivo, DateTimeOffset PedidoEn);

/// <summary>#926: el Director decide la solicitud de soltar el caso.</summary>
/// <param name="Aprobar"><c>true</c>: el caso pasa a otro Gestor; <c>false</c>: se queda con el mismo.</param>
/// <param name="Gestor">Al aprobar, el Gestor que lo recibe; <c>null</c>: lo elige el sistema (el que menos casos recibió en el mes).</param>
/// <param name="Motivo">Obligatorio al rechazar; al aprobar, opcional (queda el motivo del Gestor).</param>
public sealed record DecisionSoltar(bool Aprobar, long? Gestor, string? Motivo);

/// <summary>#683: un caso que le dieron o le quitaron a quien pregunta, en los últimos 3 días.</summary>
/// <param name="Recibido"><c>true</c>: se lo asignaron; <c>false</c>: pasó a otro Gestor.</param>
/// <param name="Por">Quién lo decidió; <c>null</c> si fue el reparto.</param>
/// <param name="Lleva">Quién lo lleva ahora; <c>null</c> si está libre.</param>
/// <param name="Nuevo">#916: un trámite que acaba de llegar: libre en la bandeja (24 h) o que el reparto le dio por primera vez.</param>
/// <param name="SoltarRechazado">#926: el Director no aprobó que soltara el caso; sigue siendo suyo.</param>
/// <param name="Urgente">#927: un caso suyo con plazo legal, vencido o con 3 días hábiles o menos; <c>CreadoEn</c> es su fecha límite.</param>
/// <param name="Leido">#1051: la persona abrió el trámite después del aviso; no cuenta en la campana.</param>
/// <param name="Evento">#1093: qué pasó en el caso, si no es una asignación: <c>pagado</c>, <c>devuelto</c> (el Director lo
/// regresó, con motivo), <c>cobros_autorizados</c>, <c>cobros_devueltos</c> (con motivo), <c>oposicion</c>, o el final:
/// <c>emitido</c>, <c>rechazado</c> o <c>cancelado</c> (llegan leídos).</param>
public sealed record AvisoCaso(string Folio, TipoTramite Tipo, bool Recibido, string? Por, string? Lleva, string? Motivo, DateTimeOffset CreadoEn, bool DocumentosCorregidos, bool Nuevo = false, bool SoltarRechazado = false, bool Urgente = false, bool Leido = false, string? Evento = null);

/// <summary>#1093: un trámite que espera la firma del Director.</summary>
/// <param name="Gestor">Quién lo lleva.</param>
/// <param name="LlegoEn">Cuándo pasó a «por autorizar».</param>
/// <param name="Leido">El Director abrió el trámite después de que llegó.</param>
public sealed record CasoPorAutorizar(string Folio, TipoTramite Tipo, string? Gestor, DateTimeOffset LlegoEn, bool Leido);

/// <summary>#1117: el trámite cuyo aviso ya leyó el ciudadano, y en qué estado estaba al leerlo.</summary>
public sealed record AvisoLeido(string Folio, string Estado);

/// <summary>#1117: los trámites cuyos avisos se marcan («Marcar todas como leídas»).</summary>
public sealed record MarcarAvisosLeidos(IReadOnlyList<string> Folios);

/// <summary>#1037: una propuesta de cobro que espera la decisión del Director.</summary>
/// <param name="Gestor">Quién la propuso.</param>
/// <param name="Monto">Total propuesto, en pesos con dos decimales.</param>
/// <param name="Leido">El Director abrió el trámite después de la propuesta.</param>
public sealed record CobroPorAutorizar(string Folio, TipoTramite Tipo, string? Gestor, string Monto, DateTimeOffset PropuestoEn, bool Leido);

/// <summary>Un paso del historial del caso (RF-CAS-01, RF-CAS-05, RF-CAS-06).</summary>
/// <param name="Tipo"><c>tomar</c>, <c>soltar</c> (antes de #926), <c>pedir_soltar</c>, <c>rechazar_soltar</c>, <c>reparto</c>, <c>reasignar</c>, <c>liberar</c>, <c>devolver</c> (el Director devuelve el caso, con motivo) o <c>reenviar</c> (vuelve a esperar al Director).</param>
/// <param name="De">Gestor que lo llevaba.</param>
/// <param name="A">Gestor que lo recibe.</param>
/// <param name="Por">Quién lo hizo; <c>null</c> si fue el sistema.</param>
public sealed record MovimientoCaso(string Tipo, string? De, string? A, string? Por, string? Motivo, DateTimeOffset CreadoEn);

/// <param name="Motivo">Por qué pide soltarlo; lo lee el Director y queda en el historial del caso.</param>
public sealed record SolicitudSoltar(string Motivo);

/// <param name="Id">Usuario del Gestor.</param>
/// <param name="Abiertos">Casos que lleva y no han terminado.</param>
/// <param name="RecibidosMes">#917: casos que recibió en el mes (repartos, tomas y reasignaciones; cada trámite una vez).</param>
public sealed record GestorCaso(long Id, string Nombre, int Abiertos, int RecibidosMes);

/// <param name="Gestor">Usuario del Gestor que recibe el caso.</param>
/// <param name="Motivo">Por qué se reasigna; queda en el historial del caso.</param>
public sealed record SolicitudReasignacion(long Gestor, string Motivo);

/// <param name="Clave">Tipo de documento.</param>
/// <param name="Motivo">Para qué se necesita; lo ve el solicitante.</param>
public sealed record SolicitudDocumento(string Clave, string Motivo);

/// <param name="Fecha">Cuándo será la visita.</param>
public sealed record SolicitudVisita(DateTimeOffset Fecha, string? Nota);

/// <param name="Procede">El terreno coincide y el trámite puede seguir.</param>
public sealed record ResultadoVisita(bool Procede, string Resultado);

/// <param name="Identificador">CURP o RFC del dueño que se opone.</param>
public sealed record OposicionVentanilla(string Identificador, string Motivo);

/// <param name="Tipo"><c>pruebas</c> (con fecha límite) o <c>juez</c>.</param>
/// <param name="OposicionId">Cuál oposición; hace falta si hay varias sin resolver.</param>
public sealed record EsperaControversia(string Tipo, string Motivo, DateOnly? Hasta, long? OposicionId = null);

/// <summary>RF-CAS-01..04: bandeja del Gestor, documentos pedidos, visitas y rechazo definitivo.</summary>
public sealed class CasosModulo : IModulo
{
    private const string Revisar = "documento:revisar:todos";
    private const string Reasignar = "caso:reasignar:todos";
    private static readonly string[] Ver =
        ["tramite:ver:todos", "tramite:solicitar:propios", "tramite:solicitar:instrumento", "tramite:solicitar:a_nombre"];

    public static void Registrar(IServiceCollection servicios)
    {
        servicios.AddSingleton<ServicioCasos>();
        servicios.AddSingleton<Catastro.Api.Trabajos.IManejadorTrabajo, ManejadorRepartirCasos>();
        servicios.AddSingleton<Catastro.Api.Trabajos.IManejadorTrabajo, ManejadorAvisarCaso>();
    }

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/tramites/{folio}").WithTags("tramites");
        g.MapGet("/caso", Caso).WithName("caso_tramite")
            .WithSummary("Quién lleva el trámite, sus visitas y los datos que lo distinguen.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapPost("/caso/tomar", Tomar).WithName("tomar_caso")
            .WithSummary("RF-CAS-01: el Gestor toma un trámite libre. Permiso `documento:revisar:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/caso/reasignar", ReasignarCaso).WithName("reasignar_caso")
            .WithSummary("RF-CAS-06: el Director pasa el caso a otro Gestor activo, con motivo. Permiso `caso:reasignar:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        api.MapGet("/casos/gestores", Gestores).WithName("gestores_activos").WithTags("tramites")
            .WithSummary("RF-CAS-06: Gestores activos y cuántos casos abiertos lleva cada uno; con `folio`, sin quien ya lleva ese caso ni quien lo pidió (MIG-8). Permiso `caso:reasignar:todos`.")
            .ProducesProblem(401).ProducesProblem(403);
        api.MapGet("/casos/avisos", Avisos).WithName("avisos_casos").WithTags("tramites")
            .WithSummary("Asignaciones recientes y expedientes corregidos pendientes de revisión del Gestor. Permiso `documento:revisar:todos`.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapPost("/caso/soltar", Soltar).WithName("soltar_caso")
            .WithSummary("RF-CAS-01 (#926): el Gestor pide soltar un caso suyo, con motivo; lo sigue llevando hasta que el Director decide.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/caso/soltar/decision", DecidirSoltar).WithName("decidir_soltar_caso")
            .WithSummary("RF-CAS-06 (#926): el Director aprueba (y elige otro Gestor o deja que elija el sistema) o rechaza con motivo la solicitud de soltar el caso. Permiso `caso:reasignar:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        api.MapGet("/casos/por-autorizar", PorAutorizar).WithName("casos_por_autorizar").WithTags("tramites")
            .WithSummary("#1093: trámites que esperan la firma del Director, del más reciente al más viejo, con quién lo lleva y si ya lo abrió (`leido`). Permiso `cedula:firmar:todos`.")
            .ProducesProblem(401).ProducesProblem(403);
        api.MapGet("/casos/cobros-por-autorizar", CobrosPorAutorizar).WithName("cobros_por_autorizar").WithTags("tramites")
            .WithSummary("#1037: propuestas de cobro que esperan al Director, con quién las propuso y si ya abrió el trámite. Permiso `cobro:autorizar:todos`.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapPost("/avisos/leido", MarcarAvisoLeido).WithName("marcar_aviso_leido")
            .WithSummary("#1051, #1117: da por leídos los avisos del trámite hasta ahora; dejan de contar en la campana. El personal con `tramite:ver:todos` y quien solicitó el trámite.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapDelete("/avisos/leido", MarcarAvisoNoLeido).WithName("marcar_aviso_no_leido")
            .WithSummary("#1117: regresa los avisos del trámite a «no leídos», para atenderlos después. Mismos permisos que marcarlos leídos.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        api.MapPost("/avisos/leidos", MarcarAvisosLeidos).WithName("marcar_avisos_leidos").WithTags("tramites")
            .WithSummary("#1117: «Marcar todas como leídas»: da por leídos los avisos de hasta 100 trámites. Los que no ve quien marca se ignoran.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        api.MapGet("/avisos/leidos", AvisosLeidos).WithName("avisos_leidos").WithTags("tramites")
            .WithSummary("#1117: los trámites cuyos avisos ya leyó quien consulta y en qué estado estaban (la campana del ciudadano), del más reciente al más viejo; hasta 200.")
            .ProducesProblem(401).ProducesProblem(403);
        api.MapGet("/casos/solicitudes-soltar", SolicitudesSoltar).WithName("solicitudes_soltar_casos").WithTags("tramites")
            .WithSummary("RF-CAS-06 (#926): solicitudes de los Gestores para soltar casos, de la más antigua a la más nueva. Permiso `caso:reasignar:todos`.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapPost("/caso/reenviar", Reenviar).WithName("reenviar_a_autorizacion")
            .WithSummary("RF-CAS-04: el Gestor reenvía al Director la baja o el cambio de propietario que le devolvió.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/documentos-solicitados", Pedir).WithName("pedir_documento")
            .WithSummary("RF-CAS-02: el Gestor pide un documento más; el trámite pasa a observaciones y se avisa.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapDelete("/documentos-solicitados/{clave}", Retirar).WithName("retirar_documento")
            .WithSummary("#766: el Gestor retira un documento que pidió por error, mientras el solicitante no haya subido nada. Sin otra observación pendiente, el trámite vuelve a revisión.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/visitas", Programar).WithName("programar_visita")
            .WithSummary("RF-CAS-03: programa una visita; el solicitante ve la fecha y recibe aviso.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/visitas/{id:long}/resultado", ResultadoDeVisita).WithName("registrar_visita")
            .WithSummary("RF-CAS-03: registra el resultado de una visita.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/rechazar", Rechazar).WithName("rechazar_tramite")
            .WithSummary("RF-CAS-04: rechazo definitivo. El Gestor, en revisión, observaciones o por pagar (#764; su orden de pago expira); el Director, una cédula o constancia por firmar.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/oposicion-ventanilla", Oponerse).WithName("oponerse_en_ventanilla")
            .WithSummary("RF-MOV-09: el Gestor registra la oposición que el dueño presenta en persona.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        var o = api.MapGroup("/ordenes-trabajo/{id:long}").WithTags("ordenes");
        o.MapPost("/rechazar", RechazarOrden).WithName("rechazar_orden")
            .WithSummary("RF-CAS-04: el Director rechaza en definitiva. Sin plano hecho se devuelve el pago.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        o.MapPost("/devolver", DevolverOrden).WithName("devolver_orden")
            .WithSummary("RF-CAS-04: el Director devuelve al Gestor, con motivo, una baja o un cambio de propietario para corregir.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        o.MapPost("/controversia/espera", Esperar).WithName("esperar_controversia")
            .WithSummary("RF-MOV-09: faltan pruebas (con fecha) o decide un juez. El predio sigue en controversia.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
    }

    private static async Task<Ok<CasoTramite>> Caso(string folio, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir(Ver.FirstOrDefault(s.Tiene) ?? Ver[0]);
        return TypedResults.Ok(await casos.Caso(s.Ctx, folio, ct));
    }

    private static async Task<Ok<CasoTramite>> Tomar(string folio, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir(Revisar);
        return TypedResults.Ok(await casos.Tomar(s.Ctx, folio, ct));
    }

    private static async Task<Ok<CasoTramite>> ReasignarCaso(string folio, SolicitudReasignacion c, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir(Reasignar);
        return TypedResults.Ok(await casos.Reasignar(s.Ctx, folio, c.Gestor, c.Motivo, ct));
    }

    private static async Task<Ok<IReadOnlyList<GestorCaso>>> Gestores(string? folio, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir(Reasignar);
        return TypedResults.Ok(await casos.Gestores(s.Ctx, folio, ct));
    }

    private static async Task<Ok<CasoTramite>> Soltar(string folio, SolicitudSoltar c, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir(Revisar);
        return TypedResults.Ok(await casos.Soltar(s.Ctx, folio, c.Motivo, ct));
    }

    private static async Task<Ok<CasoTramite>> DecidirSoltar(string folio, DecisionSoltar d, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(d);
        s.Exigir(Reasignar);
        return TypedResults.Ok(await casos.DecidirSoltar(s.Ctx, folio, d.Aprobar, d.Gestor, d.Motivo, ct));
    }

    private static async Task<Ok<IReadOnlyList<CasoPorAutorizar>>> PorAutorizar(Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir("cedula:firmar:todos");
        return TypedResults.Ok(await casos.PorAutorizar(s.Ctx, ct));
    }

    private static async Task<Ok<IReadOnlyList<CobroPorAutorizar>>> CobrosPorAutorizar(Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir("cobro:autorizar:todos");
        return TypedResults.Ok(await casos.CobrosPorAutorizar(s.Ctx, ct));
    }

    // #1117: el ciudadano también marca sus avisos; RLS deja marcar solo los trámites que cada quien ve.
    private static readonly string[] VerAvisos = ["tramite:ver:todos", "tramite:solicitar:propios", "tramite:solicitar:instrumento"];

    private static void ExigirAvisos(Sesion s) => s.Exigir(VerAvisos.FirstOrDefault(s.Tiene) ?? VerAvisos[0]);

    private static async Task<NoContent> MarcarAvisoLeido(string folio, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        ExigirAvisos(s);
        await casos.MarcarAvisoLeido(s.Ctx, folio, ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> MarcarAvisoNoLeido(string folio, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        ExigirAvisos(s);
        await casos.MarcarAvisoLeido(s.Ctx, folio, ct, leido: false);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> MarcarAvisosLeidos(MarcarAvisosLeidos cuerpo, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        ExigirAvisos(s);
        var folios = cuerpo?.Folios ?? [];
        if (folios.Count is 0 or > 100 || folios.Any(f => string.IsNullOrWhiteSpace(f) || f.Length > 20))
        {
            throw new ValidacionCampos(new SortedDictionary<string, string>(StringComparer.Ordinal) { ["folios"] = "Manda de 1 a 100 folios" });
        }
        await casos.MarcarAvisosLeidos(s.Ctx, folios, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<IReadOnlyList<AvisoLeido>>> AvisosLeidos(Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        ExigirAvisos(s);
        return TypedResults.Ok(await casos.AvisosLeidos(s.Ctx, ct));
    }

    private static async Task<Ok<IReadOnlyList<SolicitudSoltarCaso>>> SolicitudesSoltar(Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir(Reasignar);
        return TypedResults.Ok(await casos.SolicitudesSoltar(s.Ctx, ct));
    }

    private static async Task<Ok<CasoTramite>> Reenviar(string folio, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir(Revisar);
        return TypedResults.Ok(await casos.Reenviar(s.Ctx, folio, ct));
    }

    private static async Task<Ok<CasoTramite>> Pedir(string folio, SolicitudDocumento c, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir(Revisar);
        return TypedResults.Ok(await casos.PedirDocumento(s.Ctx, folio, c.Clave, c.Motivo, ct));
    }

    private static async Task<Ok<CasoTramite>> Retirar(string folio, string clave, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir(Revisar);
        return TypedResults.Ok(await casos.RetirarDocumento(s.Ctx, folio, clave, ct));
    }

    private static async Task<Ok<CasoTramite>> Programar(string folio, SolicitudVisita c, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir(Revisar);
        return TypedResults.Ok(await casos.ProgramarVisita(s.Ctx, folio, c.Fecha, c.Nota, ct));
    }

    private static async Task<Ok<CasoTramite>> ResultadoDeVisita(string folio, long id, ResultadoVisita c, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir(Revisar);
        return TypedResults.Ok(await casos.RegistrarVisita(s.Ctx, folio, id, c.Procede, c.Resultado, ct));
    }

    private static async Task<NoContent> Rechazar(string folio, Regreso c, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir(s.Tiene("cedula:firmar:todos") ? "cedula:firmar:todos" : Revisar);
        await casos.Rechazar(s.Ctx, folio, c.Motivo, ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> Oponerse(string folio, OposicionVentanilla c, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir(Revisar);
        await casos.OponerseEnVentanilla(s.Ctx, folio, c.Identificador, c.Motivo, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<IReadOnlyList<AvisoCaso>>> Avisos(Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir(Revisar);
        return TypedResults.Ok(await casos.Avisos(s.Ctx, ct));
    }

    private static async Task<NoContent> RechazarOrden(long id, Regreso c, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir(s.Tiene("movimiento:autorizar:alta") ? "movimiento:autorizar:alta" : "movimiento:autorizar:todos");
        await casos.RechazarOrden(
            s.Ctx, id, c.Motivo, tipo => s.Exigir(tipo == TipoTramite.Alta ? "movimiento:autorizar:alta" : "movimiento:autorizar:todos"), ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> DevolverOrden(long id, Regreso c, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir("movimiento:autorizar:todos");
        await casos.DevolverOrden(s.Ctx, id, c.Motivo, ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> Esperar(long id, EsperaControversia c, Sesion s, ServicioCasos casos, CancellationToken ct)
    {
        s.Exigir("controversia:resolver:todos");
        await casos.PonerEnEspera(s.Ctx, id, c.OposicionId, c.Tipo, c.Motivo, c.Hasta, ct);
        return TypedResults.NoContent();
    }
}

public sealed class ServicioCasos(Pg pg, IReloj reloj, Configuracion config)
{
    private static string Motivo(string? texto, string campo = "motivo")
    {
        var m = (texto ?? "").Trim();
        return m.EnumerateRunes().Count() is < 5 or > 2000 ? throw new Validacion(campo, "Explícalo en 5 a 2000 caracteres") : m;
    }

    private static string Cuando(DateTimeOffset fecha) =>
        fecha.ToOffset(EmisorDocumentos.HoraLocal).ToString("dd/MM/yyyy 'a las' HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// RF-CAS-01: quien trabaja un trámite libre se lo queda; si lo lleva otro Gestor, no se toca. La llaman todos los pasos del Gestor.
    /// </summary>
    public static async Task Llevar<TTx>(TTx tx, Tramite t, Actor actor, CancellationToken ct)
        where TTx : IRepoTramites
    {
        ArgumentNullException.ThrowIfNull(t);
        ArgumentNullException.ThrowIfNull(actor);
        if (t.SolicitanteId == actor.UsuarioId)
        {
            throw new SeparacionFunciones("nadie atiende su propio trámite");
        }
        var de = await tx.CasoAsignado(t.Id, ct);
        if (de is { } otro && otro != actor.UsuarioId)
        {
            throw await DeOtro(tx, t, ct);
        }
        if (de is null)
        {
            await tx.AsignarCaso(t.Id, actor.UsuarioId, ct);
        }
    }

    /// <summary>#683: dice quién lo lleva ahora; quizá se lo acaban de reasignar.</summary>
    private static async Task<Conflicto> DeOtro<TTx>(TTx tx, Tramite t, CancellationToken ct)
        where TTx : IRepoTramites =>
        new($"Este caso ahora lo lleva {await tx.NombreAsignado(t.Id, ct) ?? "otro Gestor"}");

    /// <summary>
    /// RF-DOC-07: revisar un documento no cambia al responsable del caso. Si está libre,
    /// se asigna al Gestor que revisa; si lo lleva otro, se permite la revisión sin reasignarlo.
    /// </summary>
    public static async Task LlevarDocumento<TTx>(TTx tx, Tramite t, Actor actor, CancellationToken ct)
        where TTx : IRepoTramites
    {
        ArgumentNullException.ThrowIfNull(t);
        ArgumentNullException.ThrowIfNull(actor);
        if (t.SolicitanteId == actor.UsuarioId)
        {
            throw new SeparacionFunciones("nadie atiende su propio trámite");
        }
        if (await tx.CasoAsignado(t.Id, ct) is null)
        {
            await tx.AsignarCaso(t.Id, actor.UsuarioId, ct);
        }
    }

    private static async Task<Tramite> Tramite(PgTx tx, string folio, CancellationToken ct) =>
        await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");

    private static bool Cerrado(EstadoTramite e) =>
        e is EstadoTramite.Emitido or EstadoTramite.Rechazado or EstadoTramite.Vencido or EstadoTramite.Cancelado;

    private static async Task<CasoTramite> Vista(PgTx tx, string folio, Actor actor, CancellationToken ct) =>
        await tx.Caso(folio, actor.UsuarioId, ct) ?? throw new NoEncontrado("trámite");

    private static async Task Guardar(PgTx tx, Tramite t, CambioEstado cambio, CancellationToken ct)
    {
        if (!await tx.GuardarEstadoTramite(t, cambio, ct))
        {
            throw new Conflicto("El trámite cambió mientras tanto; vuelve a cargarlo");
        }
    }

    public async Task<CasoTramite> Caso(Contexto ctx, string folio, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        await using var tx = await pg.Iniciar(ctx, ct);
        var v = await Vista(tx, folio, ctx.ExigirActor(), ct);
        await tx.Confirmar(ct);
        return v;
    }

    private async Task<CasoTramite> EnCaso(Contexto ctx, string folio, Func<PgTx, Tramite, Actor, Task> paso, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirRol(Rol.Gestor);
        await using var tx = await pg.Iniciar(ctx, ct);
        var t = await Tramite(tx, folio, ct);
        if (Cerrado(t.Estado))
        {
            throw new Conflicto("El trámite ya terminó");
        }
        await Llevar(tx, t, actor, ct);
        await paso(tx, t, actor);
        var v = await Vista(tx, folio, actor, ct);
        await tx.Confirmar(ct);
        return v;
    }

    /// <summary>RF-CAS-06: el Director o el Administrador asigna un caso libre o lo pasa a otro Gestor activo, con motivo (ADR-0011). Queda en el historial y en la bitácora.</summary>
    public async Task<CasoTramite> Reasignar(Contexto ctx, string folio, long gestor, string motivo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var m = MotivoCaso.Exigir(motivo);
        var actor = ctx.ExigirRol(Rol.Director, Rol.Administrador);
        await using var tx = await pg.Iniciar(ctx, ct);
        var id = await tx.TramiteVisible(folio, ct) ?? throw new NoEncontrado("trámite");
        switch (await tx.ReasignarCaso(id, new UsuarioId(gestor), m, ct))
        {
            case "ok":
                break;
            case "cerrado":
                throw new Conflicto("El trámite ya terminó");
            case "gestor":
                throw new Validacion("gestor", "Elige un Gestor activo");
            case "propio":
                throw new Validacion("gestor", "Ese Gestor pidió el trámite; no puede llevarlo");
            case "mismo":
                throw new Validacion("gestor", "El caso ya lo lleva ese Gestor; elige otro"); // MIG-8 (#307)
            default:
                throw new Prohibido("solo el Director o el Administrador reasignan casos");
        }
        var v = await Vista(tx, folio, actor, ct);
        await tx.Confirmar(ct);
        return v;
    }

    /// <summary>RF-CAS-06. Con <paramref name="folio"/>, sin quien ya lleva ese caso ni quien lo pidió (MIG-8, #307).</summary>
    public async Task<IReadOnlyList<GestorCaso>> Gestores(Contexto ctx, string? folio, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ctx.ExigirRol(Rol.Director, Rol.Administrador);
        await using var tx = await pg.Iniciar(ctx, ct);
        var g = await tx.GestoresActivos(folio, ct);
        await tx.Confirmar(ct);
        return g;
    }

    /// <summary>#683: lo que le asignaron o le quitaron hace poco, para el inicio del Gestor.</summary>
    public async Task<IReadOnlyList<AvisoCaso>> Avisos(Contexto ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirRol(Rol.Gestor);
        await using var tx = await pg.Iniciar(ctx, ct);
        var l = await tx.AvisosDeMisCasos(actor.UsuarioId, ct);
        await tx.Confirmar(ct);
        return l;
    }

    public Task<CasoTramite> Tomar(Contexto ctx, string folio, CancellationToken ct) =>
        EnCaso(ctx, folio, (_, _, _) => Task.CompletedTask, ct);

    /// <summary>RF-CAS-01 (#926): solo quien lleva el caso pide soltarlo, con motivo; lo sigue llevando hasta que el Director decide.</summary>
    public async Task<CasoTramite> Soltar(Contexto ctx, string folio, string motivo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var m = MotivoCaso.Exigir(motivo);
        var actor = ctx.ExigirRol(Rol.Gestor);
        await using var tx = await pg.Iniciar(ctx, ct);
        var t = await Tramite(tx, folio, ct);
        if (Cerrado(t.Estado))
        {
            throw new Conflicto("El trámite ya terminó");
        }
        if (await tx.CasoAsignado(t.Id, ct) is not { } lleva)
        {
            throw new Conflicto("El caso ya está libre");
        }
        if (lleva != actor.UsuarioId)
        {
            throw await DeOtro(tx, t, ct);
        }
        switch (await tx.PedirSoltar(t.Id, m, ct))
        {
            case "ok":
                break;
            case "pendiente":
                throw new Conflicto("Ya pediste soltar este caso; espera la decisión del Director");
            case "cerrado":
                throw new Conflicto("El trámite ya terminó");
            case "libre":
                throw new Conflicto("El caso ya está libre");
            case "ajeno":
                throw await DeOtro(tx, t, ct);
            default:
                throw new Prohibido("solo el Gestor que lleva el caso pide soltarlo");
        }
        var v = await Vista(tx, folio, actor, ct);
        await tx.Confirmar(ct);
        return v;
    }

    /// <summary>
    /// #926 (RF-CAS-06): el Director o el Administrador decide la solicitud de soltar el caso. Aprobada, el caso pasa en
    /// ese momento al Gestor elegido o al que elija el sistema; rechazada (con motivo), sigue con el mismo. Nunca queda libre.
    /// </summary>
    public async Task<CasoTramite> DecidirSoltar(Contexto ctx, string folio, bool aprobar, long? gestor, string? motivo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        // Rechazar exige motivo; al aprobar es opcional y, si viene, se valida igual.
        var m = aprobar && string.IsNullOrWhiteSpace(motivo) ? null : MotivoCaso.Exigir(motivo ?? "");
        var actor = ctx.ExigirRol(Rol.Director, Rol.Administrador);
        await using var tx = await pg.Iniciar(ctx, ct);
        var id = await tx.TramiteVisible(folio, ct) ?? throw new NoEncontrado("trámite");
        switch (await tx.DecidirSoltar(id, aprobar, aprobar && gestor is { } g ? new UsuarioId(g) : null, m, ct))
        {
            case "ok":
                break;
            case "cerrado":
                throw new Conflicto("El trámite ya terminó");
            case "sin_solicitud":
                throw new Conflicto("Ese caso ya no tiene una solicitud para soltarlo pendiente");
            case "sin_gestor":
                throw new Conflicto("No hay otro Gestor activo que pueda recibirlo; elige uno o rechaza la solicitud");
            case "gestor":
                throw new Validacion("gestor", "Elige un Gestor activo");
            case "propio":
                throw new Validacion("gestor", "Ese Gestor pidió el trámite; no puede llevarlo");
            case "mismo":
                throw new Validacion("gestor", "Ese Gestor es quien pidió soltarlo; elige otro");
            default:
                throw new Prohibido("solo el Director o el Administrador deciden");
        }
        var v = await Vista(tx, folio, actor, ct);
        await tx.Confirmar(ct);
        return v;
    }

    /// <summary>#926: las solicitudes pendientes para soltar casos (Director y Administrador).</summary>
    /// <summary>#1051: el personal abrió el trámite: sus avisos hasta ahora quedan leídos.</summary>
    public async Task MarcarAvisoLeido(Contexto ctx, string folio, CancellationToken ct, bool leido = true)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        if (await tx.MarcarAvisos([folio], leido, ct) != 1)
        {
            throw new NoEncontrado("trámite");
        }
        await tx.Confirmar(ct);
    }

    /// <summary>#1117: «Marcar todas como leídas»; los folios que la persona no ve se ignoran.</summary>
    public async Task MarcarAvisosLeidos(Contexto ctx, IReadOnlyList<string> folios, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        await tx.MarcarAvisos(folios, leido: true, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>#1117: lo que ya leyó quien consulta, para la campana del ciudadano.</summary>
    public async Task<IReadOnlyList<AvisoLeido>> AvisosLeidos(Contexto ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        var leidos = await tx.AvisosLeidos(ct);
        await tx.Confirmar(ct);
        return leidos;
    }

    /// <summary>#1093: los trámites que esperan la firma del Director, para su campana.</summary>
    public async Task<IReadOnlyList<CasoPorAutorizar>> PorAutorizar(Contexto ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        var r = await tx.CasosPorAutorizar(actor.UsuarioId, ct);
        await tx.Confirmar(ct);
        return r;
    }

    /// <summary>#1037: las propuestas de cobro por autorizar, para la campana del Director.</summary>
    public async Task<IReadOnlyList<CobroPorAutorizar>> CobrosPorAutorizar(Contexto ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        var r = await tx.CobrosPorAutorizar(actor.UsuarioId, ct);
        await tx.Confirmar(ct);
        return r;
    }

    public async Task<IReadOnlyList<SolicitudSoltarCaso>> SolicitudesSoltar(Contexto ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ctx.ExigirRol(Rol.Director, Rol.Administrador);
        await using var tx = await pg.Iniciar(ctx, ct);
        var r = await tx.SolicitudesSoltar(ct);
        await tx.Confirmar(ct);
        return r;
    }

    public Task<CasoTramite> PedirDocumento(Contexto ctx, string folio, string clave, string motivo, CancellationToken ct)
    {
        var m = Motivo(motivo);
        var c = (clave ?? "").Trim().ToUpperInvariant();
        return EnCaso(ctx, folio, async (tx, t, actor) =>
        {
            // RF-CAS-04 (#236): con la orden devuelta, el cambio de propietario ya pagado sigue en «pagado».
            var devuelta = await tx.OrdenDevuelta(t.Id, ct) is not null;
            if (t.Estado is not (EstadoTramite.EnRevision or EstadoTramite.Observaciones) && !(devuelta && t.Estado == EstadoTramite.Pagado))
            {
                throw new Conflicto($"El trámite está en «{t.Estado.Texto()}»; ya no se piden documentos");
            }
            if (await tx.PropuestaCobro(t.Id, ct) is { Orden.Estado: EstadoOrdenPago.PorAutorizar })
            {
                throw new Conflicto("Los cobros están con el Director; espera su decisión");
            }
            var (_, vigentes) = await tx.Expediente(folio, ct);
            var corregir = false;
            if (vigentes.FirstOrDefault(d => d.Clave == c) is { } d && d.Estado.Entregado())
            {
                // Devuelta por el Director: el documento ya aprobado se reabre y el solicitante sube otro (0068).
                if (!devuelta || !d.Estado.Aprobado())
                {
                    throw new Conflicto("Ese documento ya está en el expediente; si no sirve, recházalo con su motivo");
                }
                if (!await tx.ReabrirDocumento(d.Id, m, ct))
                {
                    throw new Conflicto("El trámite cambió mientras tanto; vuelve a cargarlo");
                }
                corregir = true;
            }
            // MIG-10 (#309): solo lo que tiene sentido en este trámite (la misma lista que ve el Gestor).
            else if ((await tx.DocumentosPedibles(t.Id, ct)).All(x => x.Clave != c) || !await tx.PedirDocumento(t.Id, c, m, actor.UsuarioId, ct))
            {
                throw new Validacion("clave", "Ese documento no aplica a este trámite, lo consulta el sistema o ya lo pediste");
            }
            if (t.Estado is EstadoTramite.EnRevision or EstadoTramite.Pagado)
            {
                var motivo = corregir ? $"Corrige un documento: {m}" : $"Falta un documento: {m}";
                await Guardar(tx, t, t.Transicionar(EventoTramite.Observar, actor, motivo), ct);
            }
            else
            {
                await tx.Encolar(new AvisarTramite(t.Id, EstadoTramite.Observaciones), null, ct);
            }
        }, ct);
    }

    /// <summary>
    /// #766: retira un documento que el Gestor pidió por error, mientras el solicitante no haya subido nada de ese tipo.
    /// Si el trámite quedó en observaciones por esa petición y ya no falta ni hay rechazado nada, vuelve a revisión; con
    /// correcciones que el solicitante todavía no envía, espera a que él las mande (#993).
    /// </summary>
    public Task<CasoTramite> RetirarDocumento(Contexto ctx, string folio, string clave, CancellationToken ct)
    {
        var c = (clave ?? "").Trim().ToUpperInvariant();
        return EnCaso(ctx, folio, async (tx, t, actor) =>
        {
            if (t.Estado is not (EstadoTramite.EnRevision or EstadoTramite.Observaciones))
            {
                throw new Conflicto($"El trámite está en «{t.Estado.Texto()}»; ya no se retiran documentos");
            }
            switch (await tx.RetirarPeticion(t.Id, c, ct))
            {
                case "sin_peticion":
                    throw new NoEncontrado("documento pedido");
                case "entregado":
                    throw new Conflicto("El solicitante ya subió ese documento; si no sirve, recházalo con su motivo");
                default:
                    break;
            }
            if (t.Estado != EstadoTramite.Observaciones || !await tx.ObservadoPorPeticion(t.Id, ct))
            {
                return;
            }
            var (requisitos, vigentes) = await tx.Expediente(folio, ct);
            if (Documentos.Situacion(requisitos, vigentes).Completo && vigentes.All(v => v.Estado != EstadoDocumento.Pendiente))
            {
                await Guardar(tx, t, t.Transicionar(EventoTramite.RetirarPeticion, actor, "El Gestor retiró el documento que pidió por error"), ct);
            }
        }, ct);
    }

    public Task<CasoTramite> ProgramarVisita(Contexto ctx, string folio, DateTimeOffset fecha, string? nota, CancellationToken ct)
    {
        var n = string.IsNullOrWhiteSpace(nota) ? null : nota.Trim();
        if (n?.Length > 500)
        {
            throw new Validacion("nota", "Máximo 500 caracteres");
        }
        return EnCaso(ctx, folio, async (tx, t, actor) =>
        {
            if (t.Tipo is TipoTramite.NoAdeudo)
            {
                throw new Conflicto("La constancia no lleva visita");
            }
            // Nadie trabaja sin pago: la visita del alta, la fusión y la subdivisión va después de pagar.
            var requerido = Cobro.SeProponen(t.Tipo) ? EstadoTramite.Pagado : EstadoTramite.EnRevision;
            // #1055: una cédula ya pagada también puede llevar otra visita si la anterior no procedió.
            if (t.Estado != requerido && t.Estado is not (EstadoTramite.Pagado or EstadoTramite.PorAutorizar))
            {
                throw new Conflicto(requerido == EstadoTramite.Pagado ? "La visita se programa cuando ya se pagó" : $"El trámite está en «{t.Estado.Texto()}»; todavía no lleva visita");
            }
            var desde = await tx.FechaMinimaVisita(t.Id, requerido, ct);
            var ahora = reloj.Ahora();
            if (fecha < desde || fecha > ahora.AddDays(90))
            {
                throw new Validacion("fecha", $"Elige una fecha desde el {Cuando(desde)} y hasta 90 días a partir de hoy");
            }
            // #628: en días y horas de atención.
            var local = fecha.ToOffset(EmisorDocumentos.HoraLocal);
            var dia = DateOnly.FromDateTime(local.DateTime);
            if (!DiasHabiles.EnHorario(local, await tx.DiasInhabiles(dia, dia, ct)))
            {
                throw new Validacion("fecha", "Elige un día hábil, de lunes a viernes, entre las 8:00 y las 15:00");
            }
            if (await tx.VisitaPendiente(t.Id, ct) is not { } pendiente)
            {
                await tx.ProgramarVisita(t.Id, fecha, n, actor.UsuarioId, ct);
            }
            else
            {
                await tx.ReprogramarVisita(pendiente.Id, fecha, n, actor.UsuarioId, ct);
            }
            if (fecha > ahora && await tx.CorreoSolicitante(t.Id, ct) is { } correo)
            {
                await tx.Encolar(Correos.Visita(correo, folio, Cuando(fecha), $"{config.UrlPublica}/mis-tramites/{folio}"), null, ct);
            }
        }, ct);
    }

    public Task<CasoTramite> RegistrarVisita(Contexto ctx, string folio, long visita, bool procede, string resultado, CancellationToken ct)
    {
        var r = Motivo(resultado, "resultado");
        return EnCaso(ctx, folio, async (tx, t, actor) =>
        {
            // #628: antes de la fecha no hay resultado que registrar; si cambió el día, se reprograma.
            if (await tx.VisitaPendiente(t.Id, ct) is { } p && p.Id == visita && p.Programada > reloj.Ahora())
            {
                throw new Conflicto($"La visita es el {Cuando(p.Programada)}; su resultado se registra después");
            }
            if (!await tx.RegistrarVisita(t.Id, visita, procede, r, actor.UsuarioId, ct))
            {
                throw new NoEncontrado("visita pendiente");
            }
            // #628: si no procede, el trámite no cambia de estado, pero no puede ir al Director hasta que otra visita proceda.
            if (!procede && await tx.CorreoSolicitante(t.Id, ct) is { } correo)
            {
                await tx.Encolar(Correos.VisitaNoProcede(correo, folio, $"{config.UrlPublica}/mis-tramites/{folio}"), null, ct);
            }
        }, ct);
    }

    public async Task Rechazar(Contexto ctx, string folio, string motivo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var m = MotivoCaso.Exigir(motivo);
        var actor = ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        var t = await Tramite(tx, folio, ct);
        if (t.SolicitanteId == actor.UsuarioId)
        {
            throw new SeparacionFunciones("nadie rechaza su propio trámite");
        }
        CambioEstado cambio;
        if (actor.Rol == Rol.Director)
        {
            if (t.Tipo is not (TipoTramite.Cedula or TipoTramite.NoAdeudo) || t.Estado != EstadoTramite.PorAutorizar)
            {
                throw new Conflicto("Este trámite se decide en sus cobros o en su orden de trabajo");
            }
            cambio = t.Transicionar(EventoTramite.Denegar, actor, m);
        }
        else
        {
            await Llevar(tx, t, actor, ct);
            if (await tx.PropuestaCobro(t.Id, ct) is { Orden.Estado: EstadoOrdenPago.PorAutorizar })
            {
                throw new Conflicto("Los cobros están con el Director; espera su decisión");
            }
            if (await tx.OrdenDevuelta(t.Id, ct) is not null)
            {
                throw new Conflicto("El Director te devolvió este trámite: corrígelo y reenvíalo; el rechazo definitivo lo decide él");
            }
            var porPagar = t.Estado == EstadoTramite.PorPagar;
            cambio = t.Transicionar(EventoTramite.Rechazar, actor, m);
            if (porPagar)
            {
                // #764: la CLABE SPEI o la referencia de tienda deja de cobrarse; un cobro tardío queda como discrepancia (#642).
                await tx.ExpirarOrdenes(t.Id, ct);
            }
        }
        await Guardar(tx, t, cambio, ct);
        if (t.Tipo == TipoTramite.Alta)
        {
            await tx.CerrarBorradores(t.Id, ct);
        }
        await tx.Confirmar(ct);
    }

    /// <summary>
    /// El Director rechaza en definitiva un movimiento ya en orden de trabajo. Si se cobró y el plano no se hizo, el pago se
    /// devuelve; con el plano hecho, no (ADR-0007).
    /// </summary>
    public async Task RechazarOrden(Contexto ctx, long id, string motivo, Action<TipoTramite> exigir, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(exigir);
        var m = MotivoCaso.Exigir(motivo);
        var actor = ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        var ot = await tx.OrdenTrabajoParaActualizar(id, ct) ?? throw new NoEncontrado("orden de trabajo");
        exigir(ot.Tipo);
        var d = await tx.DetalleOrdenTrabajo(id, ct) ?? throw new NoEncontrado("orden de trabajo");
        if (d.Oposicion is { EnControversia: true })
        {
            throw new Conflicto("Resuelve primero la controversia");
        }
        if (actor.UsuarioId == ot.EditorId || actor.UsuarioId == ot.AbiertaPor)
        {
            throw new SeparacionFunciones("quien traza o abre la orden no la decide");
        }
        // «Plano hecho» = el Gestor guardó un trazo en esta orden (aunque luego lo descartara).
        var planoHecho = ot.EditorId is not null;
        ot.Aplicar(new EventoOt.Cancelar(m), actor, d.Lotes().Count > 0);
        await tx.GuardarOrdenTrabajo(ot, ct);
        var t = await Tramite(tx, d.Resumen.TramiteFolio, ct);
        await Guardar(tx, t, t.Transicionar(t.Estado == EstadoTramite.Pagado ? EventoTramite.DenegarSinTrazo : EventoTramite.Denegar, actor, m), ct);
        if (t.Tipo == TipoTramite.Alta)
        {
            await tx.CerrarBorradores(t.Id, ct);
        }
        if (Cobro.SeProponen(t.Tipo))
        {
            await tx.ExpirarOrdenes(t.Id, ct);
            if (!planoHecho)
            {
                await tx.PedirDevolucion(t.Id, actor.UsuarioId, m, ct);
            }
        }
        await tx.Confirmar(ct);
    }

    /// <summary>
    /// RF-CAS-04 (#236): el Director devuelve al Gestor, con motivo, una baja o un cambio de propietario. La orden queda
    /// «devuelta» y el trámite vuelve con el Gestor: a «pagado» si ya se pagó (sin otro cobro), a «en revisión» si no
    /// (la baja es gratis; o exento). Con una oposición sin resolver no se devuelve.
    /// </summary>
    public async Task DevolverOrden(Contexto ctx, long id, string motivo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var m = MotivoCaso.Exigir(motivo);
        var actor = ctx.ExigirRol(Rol.Director);
        await using var tx = await pg.Iniciar(ctx, ct);
        var ot = await tx.OrdenTrabajoParaActualizar(id, ct) ?? throw new NoEncontrado("orden de trabajo");
        var d = await tx.DetalleOrdenTrabajo(id, ct) ?? throw new NoEncontrado("orden de trabajo");
        if (d.Oposicion is { EnControversia: true })
        {
            throw new Conflicto("Hay una oposición sin resolver: resuelve la controversia antes de devolverlo");
        }
        ot.Aplicar(new EventoOt.Devolver(m), actor, false);
        var t = await Tramite(tx, d.Resumen.TramiteFolio, ct);
        var evento = await tx.YaPagado(t.Id, ct) ? EventoTramite.DevolverAlGestor : EventoTramite.DevolverAlGestorExento;
        var cambio = t.Transicionar(evento, actor, m);
        await tx.GuardarOrdenTrabajo(ot, ct);
        await Guardar(tx, t, cambio, ct);
        await tx.RegistrarDevolucion(t.Folio, m, ct); // MIG-9 (#308): historial del caso
        await tx.Confirmar(ct);
    }

    /// <summary>
    /// RF-CAS-04 (#236): quien lleva el caso reenvía la orden devuelta, con el expediente aprobado. La misma orden vuelve
    /// a «por autorizar» y el trámite también, sin otro cobro.
    /// </summary>
    public Task<CasoTramite> Reenviar(Contexto ctx, string folio, CancellationToken ct) =>
        EnCaso(ctx, folio, async (tx, t, actor) =>
        {
            var id = await tx.OrdenDevuelta(t.Id, ct) ?? throw new Conflicto("El Director no devolvió este trámite");
            if (t.Estado is not (EstadoTramite.EnRevision or EstadoTramite.Pagado))
            {
                throw new Conflicto("Espera a que el solicitante corrija lo que le pediste");
            }
            var (requisitos, vigentes) = await tx.Expediente(folio, ct);
            if (Documentos.Situacion(requisitos, vigentes).Dictamen != true)
            {
                throw new Conflicto("Revisa el expediente completo antes de reenviarlo");
            }
            var ot = await tx.OrdenTrabajoParaActualizar(id, ct) ?? throw new NoEncontrado("orden de trabajo");
            ot.Aplicar(new EventoOt.Reenviar(), actor, false);
            await tx.GuardarOrdenTrabajo(ot, ct);
            await Guardar(tx, t, t.Transicionar(EventoTramite.EnviarAFirma, actor, null), ct);
        }, ct);

    public async Task OponerseEnVentanilla(Contexto ctx, string folio, string identificador, string motivo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ctx.ExigirRol(Rol.Gestor);
        var m = Motivo(motivo);
        await using var tx = await pg.Iniciar(ctx, ct);
        switch (await tx.OponerseEnVentanilla(folio, (identificador ?? "").Trim().ToUpperInvariant(), m, ct))
        {
            case null:
                break;
            case "no_encontrado":
                throw new NoEncontrado("trámite");
            case var otro:
                throw new Conflicto(otro);
        }
        await tx.Confirmar(ct);
    }

    public async Task PonerEnEspera(Contexto ctx, long id, long? oposicionId, string tipo, string motivo, DateOnly? hasta, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var m = Motivo(motivo);
        if (tipo is not ("pruebas" or "juez"))
        {
            throw new Validacion("tipo", "Elige pruebas o juez");
        }
        if (tipo == "pruebas" && (hasta is null || hasta <= reloj.Hoy()))
        {
            throw new Validacion("hasta", "Elige una fecha límite posterior a hoy");
        }
        await using var tx = await pg.Iniciar(ctx, ct);
        var d = await tx.DetalleOrdenTrabajo(id, ct) ?? throw new NoEncontrado("orden de trabajo");
        var t = await Tramite(tx, d.Resumen.TramiteFolio, ct);
        var oposicion = (d.Oposicion ?? throw new Conflicto("No hay una controversia por resolver")).PorResolver(oposicionId);
        if (t.Estado != EstadoTramite.PorAutorizar || !await tx.PonerEnEspera(oposicion.Id, tipo, m, tipo == "pruebas" ? hasta : null, ct))
        {
            throw new Conflicto("No hay una controversia por resolver");
        }
        if (await tx.CorreoSolicitante(t.Id, ct) is { } correo)
        {
            await tx.Encolar(Correos.Controversia(correo, t.Folio, tipo == "pruebas" ? hasta : null, $"{config.UrlPublica}/mis-tramites/{t.Folio}"), null, ct);
        }
        await tx.Confirmar(ct);
    }
}

/// <summary>Devuelve en Openpay el cobro de un trámite rechazado sin plano. Lo que no es tarjeta queda como discrepancia.</summary>
/// <summary>
/// Trabajo <c>repartir_casos</c> (RF-CAS-05): corre como sistema y agenda la siguiente corrida. #917: si quedan casos
/// sin Gestor (no hay ninguno disponible), avisa por correo al Director y al Administrador, una vez al día.
/// </summary>
public sealed class ManejadorRepartirCasos(PgSistema sistema, Configuracion config) : Catastro.Api.Trabajos.IManejadorTrabajo
{
    public string Tipo => "repartir_casos";

    public async Task Ejecutar(Trabajo trabajo, CancellationToken ct)
    {
        await using var tx = await sistema.Iniciar(Contexto.Sistema(), ct);
        await tx.RepartirCasos(ct);
        var (libres, correos) = await tx.AvisoSinGestores(Correos.AsuntoSinGestores, ct);
        foreach (var correo in correos)
        {
            await tx.Encolar(Correos.SinGestores(Correo.Desde(correo), libres, $"{config.UrlPublica}/personal/bandeja"), null, ct);
        }
        await tx.Confirmar(ct);
    }
}

/// <summary>Trabajo <c>avisar_caso</c> (#683): un correo al Gestor que recibe el caso y otro al que lo pierde.</summary>
public sealed class ManejadorAvisarCaso(PgSistema sistema, Configuracion config) : Catastro.Api.Trabajos.IManejadorTrabajo
{
    public string Tipo => "avisar_caso";

    public async Task Ejecutar(Trabajo trabajo, CancellationToken ct)
    {
        await using var tx = await sistema.Iniciar(Contexto.Sistema(), ct);
        foreach (var (correo, recibe, folio) in await tx.AvisosDeCaso(((AvisarCaso)trabajo).MovimientoId, ct))
        {
            // Cada correo es su propio trabajo: si uno falla, al reintentarlo no se repite el otro.
            await tx.Encolar(Correos.CasoMovido(Correo.Desde(correo), folio, recibe, $"{config.UrlPublica}/personal/bandeja/{folio}"), null, ct);
        }
        await tx.Confirmar(ct);
    }
}

public sealed class ManejadorDevolverCargo(PgSistema sistema, IPasarelaPago pasarela) : Catastro.Api.Trabajos.IManejadorTrabajo
{
    public string Tipo => "devolver_cargo";

    public async Task Ejecutar(Trabajo trabajo, CancellationToken ct)
    {
        var pago = ((DevolverCargo)trabajo).PagoId;
        (string OpenpayId, MetodoPago Metodo)? p;
        await using (var tx = await sistema.Iniciar(Contexto.Sistema(), ct))
        {
            p = await tx.PagoPorDevolver(pago, ct);
            await tx.Confirmar(ct);
        }
        // Openpay solo devuelve tarjetas: SPEI y tienda las devuelve el personal desde la conciliación.
        if (p is not { Metodo: MetodoPago.Tarjeta } x)
        {
            return;
        }
        // Se pregunta antes: si ya está devuelto (reintento), no se pide otra vez.
        var cargo = await pasarela.ConsultarCargo(x.OpenpayId, ct);
        if (cargo.Estado == EstadoCargo.Completed)
        {
            cargo = await pasarela.Devolver(x.OpenpayId, ct);
        }
        if (cargo.Estado != EstadoCargo.Refunded)
        {
            throw new InvalidOperationException($"openpay: la devolución quedó en {cargo.Estado.Texto()}");
        }
        await using var tx2 = await sistema.Iniciar(Contexto.Sistema(), ct);
        await tx2.RegistrarDevolucion(pago, ct);
        await tx2.Confirmar(ct);
    }
}
