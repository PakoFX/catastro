using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Predios;
using Catastro.Core.Puertos;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Catastro.Api.Dominio.Predios;

// #915: el Administrador elige a un usuario, ve sus predios en el visor y todo lo que pidió de cada uno.
// Aparte de la bitácora de seguridad, que sigue registrando todo: esta es la vista ordenada por predio.

/// <summary>Un predio de la cuenta elegida.</summary>
/// <param name="Relacion"><c>titular</c>, <c>copropietario</c> o <c>vinculado</c>.</param>
/// <param name="Porcentaje">Porción de la propiedad, en por ciento; <c>null</c> si solo lo tiene vinculado.</param>
/// <param name="Medio">Cómo lo vinculó (<c>curp</c>, <c>gestor</c>…); <c>null</c> si es dueño sin vínculo.</param>
public sealed record PredioDeCuenta(Guid Uuid, string? Clave, string? Colonia, string? Calle, string? Numero, string Relacion,
    string? Porcentaje, string? Medio, DateTimeOffset? VinculadoEn);

/// <summary>Los predios de la cuenta y la caja que los encuadra en el mapa.</summary>
/// <param name="Caja">[lng mínima, lat mínima, lng máxima, lat máxima]; <c>null</c> si no tiene predios con geometría.</param>
public sealed record PrediosDeCuenta(PredioDeCuenta[] Predios, double[]? Caja);

/// <summary>Un momento de la línea de tiempo del trámite.</summary>
/// <param name="Tipo"><c>solicitud</c>, <c>estado</c>, <c>orden</c> (se le pidió pagar), <c>pago</c>, <c>devolucion</c> o <c>documento</c> (se le entregó).</param>
/// <param name="Estado">En <c>estado</c>, al que pasó el trámite; en <c>orden</c> y <c>documento</c>, el suyo.</param>
/// <param name="Detalle">El motivo del cambio de estado o los conceptos de la orden.</param>
/// <param name="Medio">En <c>pago</c>: <c>tarjeta</c>, <c>SPEI</c> o <c>tienda</c>.</param>
/// <param name="Folio">El del recibo (pago) o el del documento emitido.</param>
/// <param name="Codigo">Código del verificador del recibo o del documento.</param>
public sealed record PasoTramite(DateTimeOffset Cuando, string Tipo, string? Estado, string? Detalle, Dinero? Monto, string? Medio, string? Folio, Guid? Codigo);

/// <summary>Un documento que entregó en el trámite.</summary>
public sealed record DocumentoEntregado(string Nombre, string Estado, string? Motivo, DateTimeOffset SubidoEn);

/// <summary>Un trámite de la cuenta sobre el predio, con su línea de tiempo y lo que pagó.</summary>
/// <param name="DiasHabiles">Días hábiles que le quedan si sigue abierto.</param>
/// <param name="Gestor">Quién lo lleva.</param>
public sealed record TramiteDeCuenta(string Folio, string Tipo, string Estado, bool Abierto, DateTimeOffset FechaSolicitud, DateOnly? FechaLimite,
    int? DiasHabiles, string? Gestor, PasoTramite[] Linea, DocumentoEntregado[] Documentos, Dinero TotalPagado);

/// <summary>Todo lo que la cuenta pidió sobre el predio: los abiertos primero y el total pagado.</summary>
public sealed record ActividadDeCuenta(TramiteDeCuenta[] Tramites, Dinero TotalPagado);

/// <summary>Casos de uso de #915.</summary>
public static class ServicioPrediosDeUsuario
{
    public static async Task<PrediosDeCuenta> Predios<TTx>(IAlmacen<TTx> almacen, Contexto ctx, UsuarioId usuario, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoPrediosDeUsuario
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        if (!await tx.EsCuentaExterna(usuario, ct))
        {
            throw new NoEncontrado("usuario");
        }
        var predios = await tx.PrediosDeUsuario(usuario, ct);
        var caja = await tx.CajaPrediosDeUsuario(usuario, ct);
        await tx.Confirmar(ct);
        return new([.. predios.Select(p => new PredioDeCuenta(p.Uuid, p.Clave, p.Colonia, p.Calle, p.Numero, p.Relacion,
            p.Porcentaje is { } x ? Texto.Decimal(x) : null, p.Medio, p.VinculadoEn))], caja);
    }

    public static async Task<ActividadDeCuenta> Actividad<TTx>(IAlmacen<TTx> almacen, Contexto ctx, UsuarioId usuario, Guid predio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoPrediosDeUsuario
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        if (!await tx.EsCuentaExterna(usuario, ct))
        {
            throw new NoEncontrado("usuario");
        }
        var a = await tx.ActividadEnPredio(usuario, predio, ct) ?? throw new NoEncontrado("predio");
        await tx.Confirmar(ct);
        var tramites = a.Tramites
            .Select(t => Armar(t, a))
            .OrderByDescending(t => t.Abierto)
            .ThenByDescending(t => t.FechaSolicitud)
            .ToArray();
        return new(tramites, Dinero.Sumar(tramites.Select(t => t.TotalPagado)));
    }

    /// <summary>La línea de tiempo: solicitud y cambios de estado, órdenes, pagos y documentos emitidos, por fecha.</summary>
    private static TramiteDeCuenta Armar(TramiteDeUsuario t, ActividadEnPredio a)
    {
        var pagos = a.Pagos.Where(p => p.TramiteId == t.Id).ToList();
        var linea = a.Eventos.Where(e => e.TramiteId == t.Id)
            .Select(e => e.De is null
                ? new PasoTramite(e.Cuando, "solicitud", e.A, e.Motivo, null, null, null, null)
                : new PasoTramite(e.Cuando, "estado", e.A, e.Motivo, null, null, null, null))
            .Concat(a.Ordenes.Where(o => o.TramiteId == t.Id)
                .Select(o => new PasoTramite(o.Cuando, "orden", o.Estado, o.Conceptos, Dinero.Nuevo(o.Monto), null, null, null)))
            .Concat(pagos.Select(p => new PasoTramite(p.Cuando, ReglasActividad.Cuenta(p) ? "pago" : "devolucion", p.Estado, null,
                Dinero.Nuevo(p.Monto), ReglasActividad.Medio(p.Medio), p.ReciboFolio, p.ReciboCodigo)))
            .Concat(a.Emitidos.Where(d => d.TramiteId == t.Id)
                .Select(d => new PasoTramite(d.Cuando, "documento", d.Estado, d.Tipo, null, null, d.Folio, d.Codigo)))
            .OrderBy(p => p.Cuando)
            .ToArray();
        var documentos = a.Documentos.Where(d => d.TramiteId == t.Id)
            .Select(d => new DocumentoEntregado(d.Nombre, d.Estado, d.Motivo, d.SubidoEn))
            .ToArray();
        var total = Dinero.Nuevo(pagos.Where(ReglasActividad.Cuenta).Sum(p => p.Monto));
        return new(t.Folio, t.Tipo, t.Estado, ReglasActividad.Abierto(t.Estado), t.FechaSolicitud, t.FechaLimite, t.DiasHabiles, t.Gestor,
            linea, documentos, total);
    }
}

/// <summary>Rutas de #915: solo para quien administra usuarios.</summary>
public sealed class PrediosDeUsuarioModulo : IModulo
{
    private const string Usuarios = "usuario:administrar:todos";

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/usuarios").WithTags("administracion");
        g.MapGet("/{id:long}/predios", PrediosDeUsuario).WithName("predios_de_usuario")
            .WithSummary("#915: los predios de una cuenta (suyos, de la empresa que representa o vinculados) y la caja que los encuadra. Permiso `usuario:administrar:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapGet("/{id:long}/predios/{uuid:guid}/tramites", ActividadEnPredio).WithName("tramites_de_usuario_en_predio")
            .WithSummary("#915: todo lo que la cuenta pidió sobre el predio: trámites (abiertos primero) con su línea de tiempo, pagos, documentos y total pagado. Permiso `usuario:administrar:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
    }

    private static async Task<Ok<PrediosDeCuenta>> PrediosDeUsuario(long id, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Usuarios);
        return TypedResults.Ok(await ServicioPrediosDeUsuario.Predios(pg, s.Ctx, new UsuarioId(id), ct));
    }

    private static async Task<Ok<ActividadDeCuenta>> ActividadEnPredio(long id, Guid uuid, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Usuarios);
        return TypedResults.Ok(await ServicioPrediosDeUsuario.Actividad(pg, s.Ctx, new UsuarioId(id), uuid, ct));
    }
}
