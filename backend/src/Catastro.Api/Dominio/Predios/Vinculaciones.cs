using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Catastro.Core.Cuentas;
using Catastro.Core.Predios;
using Catastro.Core.Puertos;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Sesion = Catastro.Api.Sesiones.Sesion;

namespace Catastro.Api.Dominio.Predios;

/// <param name="FolioRecibo">Folio del último recibo predial del predio.</param>
public sealed record PeticionVinculacionPorNombre(string FolioRecibo);

/// <summary>
/// RF-VIN-05 (EVE-8): solicitud para vincular un predio que solo coincide por nombre. La cuenta ve la suya con datos
/// mínimos; los campos de las personas y la clave solo llegan al Gestor (<c>null</c> para el ciudadano).
/// </summary>
/// <param name="Estado"><c>pendiente</c>, <c>aprobada</c> o <c>rechazada</c>.</param>
/// <param name="TerminaEn">Últimos 4 dígitos de la clave catastral.</param>
/// <param name="Motivo">Motivo del rechazo, si lo hubo.</param>
/// <param name="CuentaCurp">CURP o RFC que declaró la cuenta.</param>
/// <param name="DuenoCurp">CURP o RFC del dueño en el padrón.</param>
public sealed record SolicitudPorNombre(
    long Id,
    string Estado,
    string? Colonia,
    string TipoPredio,
    string? TerminaEn,
    DateTimeOffset CreadaEn,
    string? Motivo,
    Guid? Predio,
    string? Clave,
    string? CuentaNombre,
    string? CuentaCurp,
    string? CuentaCorreo,
    string? DuenoNombre,
    string? DuenoCurp);

/// <param name="Decision"><c>aprueba</c> o <c>rechaza</c>.</param>
/// <param name="Motivo">Obligatorio al rechazar; lo lee el ciudadano.</param>
public sealed record DecisionVinculacion(string Decision, string? Motivo);

/// <summary>Dueño vigente de un predio por el folio de su último recibo, con el nombre de la cuenta para comparar.</summary>
public sealed record DuenoPorFolio(long PredioId, long PropietarioId, string NombreDueno, string NombreCuenta, long PersonaCuenta);

/// <summary>RF-VIN-05 (EVE-8, parte 2): las coincidencias solo por nombre las decide un Gestor.</summary>
public sealed class VinculacionesModulo : IModulo
{
    private const string Vincular = "predio:vincular:propios";
    private const string Decidir = "identidad:validar:todos";

    public static void Registrar(IServiceCollection servicios) => servicios.AddSingleton<ServicioVinculaciones>();

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/predios").WithTags("predios");
        g.MapPost("/vinculaciones", Pedir).WithName("pedir_vinculacion_por_nombre")
            .WithSummary("RF-VIN-05: pide que un Gestor revise un predio que coincide con tu nombre pero no con tu CURP o RFC. No da acceso hasta que lo aprueba.")
            .WithDescription("Permiso `predio:vincular:propios`. Cuenta para el límite de intentos si el folio no corresponde a un predio a tu nombre.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422).ProducesProblem(429);
        g.MapGet("/vinculaciones", Listar).WithName("solicitudes_vinculacion")
            .WithSummary("Solicitudes de vinculación por nombre: el Gestor ve todas; la cuenta, las suyas con datos mínimos.")
            .WithDescription("Permiso `identidad:validar:todos` o `predio:vincular:propios`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapPost("/vinculaciones/{id:long}/decision", Resolver).WithName("decidir_vinculacion")
            .WithSummary("El Gestor aprueba (se vincula el predio) o rechaza con motivo.")
            .WithDescription("Permiso `identidad:validar:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
    }

    private static async Task<Created<SolicitudPorNombre>> Pedir(PeticionVinculacionPorNombre p, Sesion s, ServicioVinculaciones v, CancellationToken ct)
    {
        s.Exigir(Vincular);
        return TypedResults.Created((string?)null, await v.Pedir(s.Ctx, p, ct));
    }

    private static async Task<Ok<IReadOnlyList<SolicitudPorNombre>>> Listar([FromQuery(Name = "estado")] string? estado, Sesion s, ServicioVinculaciones v, CancellationToken ct)
    {
        s.Exigir(s.Tiene(Decidir) ? Decidir : Vincular);
        return TypedResults.Ok(await v.Listar(s.Ctx, estado, ct));
    }

    private static async Task<Ok<SolicitudPorNombre>> Resolver(long id, DecisionVinculacion d, Sesion s, ServicioVinculaciones v, CancellationToken ct)
    {
        s.Exigir(Decidir);
        return TypedResults.Ok(await v.Decidir(s.Ctx, id, d, ct));
    }
}

public sealed class ServicioVinculaciones(Pg pg, IReloj reloj)
{
    public async Task<SolicitudPorNombre> Pedir(Contexto ctx, PeticionVinculacionPorNombre p, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(p);
        var actor = ctx.ExigirActor();
        var folio = (p.FolioRecibo ?? "").Trim().ToUpperInvariant();
        if (folio.Length is 0 or > 40)
        {
            throw new Validacion("folio_recibo", "Escribe el folio del último recibo");
        }
        await using var tx = await pg.Iniciar(ctx, ct);
        if (actor.Rol == Rol.Moral && !await tx.IdentidadProbada(actor.UsuarioId, ct))
        {
            throw new Prohibido("tu cuenta de persona moral aún no está validada");
        }
        // Mismo límite que vincular (EVE-10): un folio que no es de un predio a tu nombre cuenta como intento fallido.
        ReglasPredio.PuedeIntentarVincular(await tx.IntentosFallidosVinculacion(
            actor.UsuarioId, reloj.Ahora().AddMinutes(-ReglasPredio.VentanaVincularMin), ct));
        if ((await tx.DuenosPorFolio(folio, ct)).FirstOrDefault(d => Nombres.Coinciden(d.NombreCuenta, d.NombreDueno)) is not { } dueno)
        {
            await tx.RegistrarIntentoVinculacion(actor.UsuarioId, false, ct);
            await tx.Confirmar(ct);
            throw new Validacion("folio_recibo", "No encontramos un predio con ese folio a tu nombre");
        }
        var id = await tx.CrearSolicitudVinculacion(dueno, ct)
            ?? throw new Conflicto("Ya pediste que un Gestor revise ese predio");
        var s = (await tx.SolicitudesVinculacion(null, id, ct))[0];
        await tx.Confirmar(ct);
        return s;
    }

    public async Task<IReadOnlyList<SolicitudPorNombre>> Listar(Contexto ctx, string? estado, CancellationToken ct)
    {
        if (estado is not (null or "pendiente" or "aprobada" or "rechazada"))
        {
            throw new Validacion("estado", "Estado desconocido");
        }
        await using var tx = await pg.Iniciar(ctx, ct);
        var l = await tx.SolicitudesVinculacion(estado, null, ct);
        await tx.Confirmar(ct);
        return l;
    }

    public async Task<SolicitudPorNombre> Decidir(Contexto ctx, long id, DecisionVinculacion d, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(d);
        ctx.ExigirRol(Rol.Gestor);
        var aprueba = d.Decision switch
        {
            "aprueba" => true,
            "rechaza" => false,
            _ => throw new Validacion("decision", "Elige aprobar o rechazar"),
        };
        var motivo = d.Motivo?.Trim();
        if (!aprueba && motivo is not { Length: >= 5 and <= 2000 })
        {
            throw new Validacion("motivo", "Explica el rechazo en 5 a 2000 caracteres");
        }
        await using var tx = await pg.Iniciar(ctx, ct);
        switch (await tx.DecidirVinculacion(id, aprueba, motivo, ct))
        {
            case "no_encontrada":
                throw new NoEncontrado("solicitud");
            case { } no:
                throw new Conflicto(no);
        }
        var s = (await tx.SolicitudesVinculacion(null, id, ct))[0];
        await tx.Confirmar(ct);
        return s;
    }
}
