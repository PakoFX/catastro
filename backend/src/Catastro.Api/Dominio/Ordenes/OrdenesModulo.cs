using Catastro.Api.Dominio.Tramites;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Ordenes;
using Catastro.Core.Puertos;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Catastro.Api.Dominio.Ordenes;

/// <summary>
/// Editor cartográfico (RF-EDI-01..04), alta de predio en línea (RF-MOV-01), fusión, subdivisión y baja
/// (RF-MOV-03..05), cambio de propietario (RF-MOV-02) y cambio de zona. El editor traza sobre su orden de
/// trabajo; el Director autoriza o regresa. Portado de dominio/ordenes/{mod,propiedad,zona}.rs.
/// </summary>
public sealed class OrdenesModulo : IModulo
{
    private static readonly string[] Solicitar = ["tramite:solicitar:propios", "tramite:solicitar:instrumento"];
    private const string TrazarPermiso = "predio:trazar:ot";
    private const string AutorizarPermiso = "movimiento:autorizar:todos";
    private const string AutorizarAlta = "movimiento:autorizar:alta";
    private static readonly string[] Autorizan = [AutorizarPermiso, AutorizarAlta];
    // EVE-15 (#472): `tramite:ver:todos` deja al Administrador ver las órdenes sin tocarlas (ADR-0011).
    private static readonly string[] Ver = [TrazarPermiso, AutorizarPermiso, AutorizarAlta, "ot:abrir:todos", "tramite:ver:todos"];

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("").WithTags("ordenes");

        g.MapPost("/tramites/alta", SolicitarAlta).WithName("solicitar_alta")
            .WithSummary("El ciudadano pide el alta de un predio que aún no está en el padrón.")
            .WithDescription("Abre un trámite «alta» con su expediente (INE, escritura, croquis…); al aprobarse, se abre la orden de "
                + "trabajo para el editor. Permiso `tramite:solicitar:propios` o `tramite:solicitar:instrumento`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/tramites/movimiento", SolicitarMovimiento).WithName("solicitar_movimiento")
            .WithSummary("El ciudadano pide fusionar predios colindantes suyos o subdividir uno (RF-MOV-03/04).")
            .WithDescription("Mismos propietarios, misma manzana, predial al corriente. Abre el trámite con su expediente; al aprobarse, "
                + "la orden de trabajo. Permiso `tramite:solicitar:propios` o `tramite:solicitar:instrumento`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/ordenes-trabajo", Listar).WithName("listar_ordenes")
            .WithSummary("Órdenes de trabajo, de la más vieja a la más nueva.")
            .WithDescription("Permiso `predio:trazar:ot`, `movimiento:autorizar:todos`, `movimiento:autorizar:alta`, `ot:abrir:todos` "
                + "o `tramite:ver:todos` (solo lectura).")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapGet("/ordenes-trabajo/{id:long}", Detalle).WithName("detalle_orden")
            .WithSummary("Una orden con su borrador y cómo valida hoy.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapPost("/ordenes-trabajo/{id:long}/validar", Validar).WithName("validar_trazo")
            .WithSummary("Validación en vivo de un trazo (RF-EDI-03): área, municipio, manzana y traslapes. No guarda nada.")
            .WithDescription("Permiso `predio:trazar:ot`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(422);
        g.MapGet("/ordenes-trabajo/{id:long}/regiones-manzana", RegionesManzana).WithName("regiones_manzana_ot")
            .WithSummary("Regiones para proponer una manzana desde una orden de alta, de la más cercana al punto a la más lejana.")
            .WithDescription("Cada región trae su distancia al punto (0 si cae dentro) y el siguiente número de manzana libre. "
                + "Permisos `predio:trazar:ot` y `valor:proponer:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/ordenes-trabajo/{id:long}/propuestas-manzana", ProponerManzana).WithName("proponer_manzana_ot")
            .WithSummary("Guarda el lote y propone una manzana desde una orden de alta.")
            .WithDescription("Permisos `predio:trazar:ot` y `valor:proponer:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPut("/ordenes-trabajo/{id:long}/trazo", Trazar).WithName("trazar")
            .WithSummary("Guarda el borrador del trazo (RF-EDI-01/02); 422 si no valida.")
            .WithDescription("Permiso `predio:trazar:ot`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapDelete("/ordenes-trabajo/{id:long}/trazo", Descartar).WithName("descartar_trazo")
            .WithSummary("Descarta el borrador; la orden vuelve a «abierta».")
            .WithDescription("Permiso `predio:trazar:ot`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/ordenes-trabajo/{id:long}/enviar", Enviar).WithName("enviar_orden")
            .WithSummary("El editor envía su trazo a autorización.")
            .WithDescription("Permiso `predio:trazar:ot`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/ordenes-trabajo/{id:long}/autorizar", Autorizar).WithName("autorizar_orden")
            .WithSummary("El Director autoriza la orden (RF-EDI-04): se aplica el movimiento y el trámite queda emitido.")
            .WithDescription("Ni el editor ni quien abrió la orden pueden autorizar. Permiso `movimiento:autorizar:alta` o `movimiento:autorizar:todos` (con segundo factor).")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/ordenes-trabajo/{id:long}/regresar", Regresar).WithName("regresar_orden")
            .WithSummary("Quien autoriza regresa el trazo al gestor con motivo.")
            .WithDescription("Permiso `movimiento:autorizar:alta` (altas) o `movimiento:autorizar:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/ordenes-trabajo/{id:long}/controversia", ResolverControversia).WithName("resolver_controversia")
            .WithSummary("RF-MOV-02: el Director resuelve la controversia de un cambio de propietario.")
            .WithDescription("A favor del comprador, después se autoriza la orden; a favor del propietario, la orden se cancela y el "
                + "trámite se rechaza. Permiso `controversia:resolver:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/tramites/cambio-propietario", SolicitarCambioPropietario).WithName("solicitar_cambio_propietario")
            .WithSummary("RF-MOV-11: pide el cambio de propietario con la clave catastral. Responde lo mismo exista o no el predio.")
            .WithDescription("Abre un trámite a su nombre con su expediente (INE y escritura); al aprobarlo ventanilla, el propietario "
                + "tiene 5 días hábiles para oponerse. Permiso `tramite:solicitar:propios`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/predios/mios/oposiciones", MisOposiciones).WithName("mis_oposiciones")
            .WithSummary("RF-MOV-02: cambios de propietario pedidos sobre tus predios, con su plazo para oponerte.")
            .WithDescription("Permiso `predio:ver:propios`.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapPost("/tramites/{folio}/oposicion", Oponerse).WithName("oponerse")
            .WithSummary("RF-MOV-02: el dueño vigente del predio se opone dentro del plazo; el predio pasa a controversia.")
            .WithDescription("El Director la resuelve. Permiso `predio:ver:propios`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
    }

    /// <summary>Exige el primero de los permisos que el rol tenga (o el primero de la lista, para el mensaje).</summary>
    private static void ExigirAlguno(Sesion s, string[] permisos) => s.Exigir(permisos.FirstOrDefault(s.Tiene) ?? permisos[0]);

    /// <summary>RF-ROL-02: el permiso que se exige depende del trámite de la orden.</summary>
    private static Action<Catastro.Core.Tramites.TipoTramite> ExigirPara(Sesion s) => tipo => s.Exigir(tipo == Catastro.Core.Tramites.TipoTramite.Alta ? AutorizarAlta : AutorizarPermiso);

    private static async Task<Created<DetalleTramiteDto>> SolicitarAlta(SolicitudAlta c, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        ExigirAlguno(s, Solicitar);
        var d = await ServicioOrdenes.SolicitarAlta(pg, reloj, s.Ctx, c.Datos(), ct);
        return TypedResults.Created((string?)null, DetalleTramiteDto.De(d));
    }

    private static async Task<Created<DetalleTramiteDto>> SolicitarMovimiento(SolicitudMovimiento c, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        ExigirAlguno(s, Solicitar);
        var d = await ServicioOrdenes.SolicitarMovimiento(pg, reloj, s.Ctx, ModeloTramites.Tipo(c.Tipo), c.Predios, c.Causa, ct);
        return TypedResults.Created((string?)null, DetalleTramiteDto.De(d));
    }

    private static async Task<Ok<ResumenOrden[]>> Listar([FromQuery(Name = "estado")] string? estado, Sesion s, Pg pg, CancellationToken ct)
    {
        ExigirAlguno(s, Ver);
        var l = await ServicioOrdenes.Listar(pg, s.Ctx, TextoOrden.Estados(estado), ct);
        return TypedResults.Ok(l.Select(ResumenOrden.De).ToArray());
    }

    private static async Task<Ok<DetalleOrden>> Detalle(long id, Sesion s, Pg pg, CancellationToken ct)
    {
        ExigirAlguno(s, Ver);
        // Quien traza ve desde que abre la orden lo que falta (visita, captura) para poder enviarla.
        var (d, v, falta, faltaTrazar) = await ServicioOrdenes.DetalleParaEditar(pg, s.Ctx, id, s.Tiene(TrazarPermiso), ct);
        return TypedResults.Ok(DetalleOrden.De(d, v) with { FaltaParaEnviar = falta, FaltaParaTrazar = faltaTrazar });
    }

    private static async Task<Ok<ValidacionTrazoDto>> Validar(long id, Trazo t, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(TrazarPermiso);
        return TypedResults.Ok(ValidacionTrazoDto.De(await ServicioOrdenes.Validar(pg, s.Ctx, id, t.Poligonos, ct)));
    }

    private static async Task<Ok<DetalleOrden>> Trazar(long id, Trazo t, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(TrazarPermiso);
        await ServicioOrdenes.Trazar(pg, s.Ctx, id, t.Poligonos, t.Version, ct);
        var (d, v) = await ServicioOrdenes.Detalle(pg, s.Ctx, id, ct);
        return TypedResults.Ok(DetalleOrden.De(d, v));
    }

    private static async Task<Ok<IReadOnlyList<RegionManzana>>> RegionesManzana(long id, double lon, double lat, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(TrazarPermiso);
        s.Exigir("valor:proponer:todos");
        return TypedResults.Ok(await ServicioOrdenes.RegionesManzana(pg, s.Ctx, id, lon, lat, ct));
    }

    private static async Task<Ok<DetalleOrden>> ProponerManzana(long id, SolicitudManzanaOt solicitud, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        s.Exigir(TrazarPermiso);
        s.Exigir("valor:proponer:todos");
        await ServicioOrdenes.ProponerManzana(pg, s.Ctx, reloj, id, solicitud, ct);
        var (d, v) = await ServicioOrdenes.Detalle(pg, s.Ctx, id, ct);
        return TypedResults.Ok(DetalleOrden.De(d, v));
    }

    private static async Task<Ok<DetalleOrden>> Descartar(long id, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(TrazarPermiso);
        return TypedResults.Ok(DetalleOrden.De(await ServicioOrdenes.Descartar(pg, s.Ctx, id, ct), null));
    }

    private static async Task<Ok<DetalleOrden>> Enviar(long id, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(TrazarPermiso);
        await ServicioOrdenes.Enviar(pg, s.Ctx, id, ct);
        var (d, v) = await ServicioOrdenes.Detalle(pg, s.Ctx, id, ct);
        return TypedResults.Ok(DetalleOrden.De(d, v));
    }

    private static async Task<Ok<DetalleOrden>> Autorizar(long id, Sesion s, Pg pg, Configuracion config, CancellationToken ct)
    {
        s.ExigirReciente(Autorizan.FirstOrDefault(s.Tiene) ?? Autorizan[0]);
        return TypedResults.Ok(DetalleOrden.De(await ServicioOrdenes.Autorizar(pg, s.Ctx, id, ExigirPara(s), config.UrlPublica, ct), null));
    }

    private static async Task<Ok<DetalleOrden>> Regresar(long id, Regreso r, Sesion s, Pg pg, CancellationToken ct)
    {
        ExigirAlguno(s, Autorizan);
        await ServicioOrdenes.Regresar(pg, s.Ctx, id, r.Motivo, ExigirPara(s), ct);
        var (d, v) = await ServicioOrdenes.Detalle(pg, s.Ctx, id, ct);
        return TypedResults.Ok(DetalleOrden.De(d, v));
    }

    private static async Task<Ok<DetalleOrden>> ResolverControversia(long id, CuerpoControversia c, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir("controversia:resolver:todos");
        var aFavor = EnumBd.TryParse<AFavor>(c.AFavor, out var a) ? a : throw new Validacion("a_favor", "Elige comprador o propietario");
        return TypedResults.Ok(DetalleOrden.De(await ServicioOrdenes.Resolver(pg, s.Ctx, id, c.OposicionId, aFavor, c.Motivo, ct), null));
    }

    private static async Task<Created<DetalleTramiteDto>> SolicitarCambioPropietario(SolicitudCambioPropietario c, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        s.Exigir("tramite:solicitar:propios");
        var d = await ServicioOrdenes.SolicitarCambioPropietario(pg, reloj, s.Ctx, c.Datos(), ct);
        return TypedResults.Created((string?)null, DetalleTramiteDto.De(d));
    }

    private static async Task<Ok<OposicionAbierta[]>> MisOposiciones(Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir("predio:ver:propios");
        var v = await ServicioOrdenes.Pendientes(pg, s.Ctx, ct);
        return TypedResults.Ok(v.Select(o => new OposicionAbierta(o.Folio, o.Clave, o.Comprador, o.Plazo, o.Opuesta)).ToArray());
    }

    private static async Task<NoContent> Oponerse(string folio, CuerpoOposicion c, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir("predio:ver:propios");
        await ServicioOrdenes.Oponerse(pg, s.Ctx, folio, c.Motivo, ct);
        return TypedResults.NoContent();
    }


}
