using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Catastro.Core.Puertos;
using CoreSesion = Catastro.Core.Cuentas.Sesion;

namespace Catastro.Api.Sesiones;

/// <summary>
/// Sesión de la petición: cookie → sesión vigente → <see cref="Contexto"/> con actor y permisos.
/// Toda ruta privada la pide como parámetro (<c>(Sesion s) =&gt; …</c>); la autorización fina la repite RLS.
/// </summary>
public sealed class Sesion
{
    /// <summary><c>HttpOnly; Secure; SameSite=Strict</c> (ERS §4.3).</summary>
    public const string Cookie = "catastro_sesion";

    public required Guid Id { get; init; }
    public required Contexto Ctx { get; init; }

    /// <summary>Segundo factor en los últimos 30 minutos: requisito de las operaciones sensibles (<see cref="ExigirReciente"/>).</summary>
    public required bool Elevada { get; init; }

    /// <summary>Segundo factor en algún momento de esta sesión: requisito del personal.</summary>
    public required bool SegundoFactor { get; init; }

    public required IReadOnlyList<Permiso> Permisos { get; init; }

    public Actor Actor => Ctx.Actor!;

    /// <summary>
    /// Exige el permiso exacto <c>recurso:accion:alcance</c>. El personal, además, necesita haber
    /// confirmado su TOTP en esta sesión (RF-CTA-08).
    /// </summary>
    public Actor Exigir(string permiso)
    {
        ExigirAccesoCuenta();
        return Tiene(permiso) ? Actor : throw new Prohibido($"falta el permiso {permiso}");
    }

    /// <summary>
    /// Operación sensible (RF-CTA-08): firmar, autorizar, cambiar roles o permisos y cancelar recibos.
    /// Además del permiso, el segundo factor debe ser de los últimos 30 minutos; si no, 403 con tipo
    /// <c>segundo-factor-reciente</c> y la web pide el código otra vez.
    /// </summary>
    public Actor ExigirReciente(string permiso)
    {
        var actor = Exigir(permiso);
        return Elevada ? actor : throw new SegundoFactorVencido();
    }

    /// <summary>Los datos propios no requieren un permiso de administración. El personal debe completar el ingreso.</summary>
    public void ExigirAccesoCuenta()
    {
        if (Actor.Rol.EsPersonal() && !SegundoFactor)
        {
            throw new Prohibido("confirma tu segundo factor (TOTP) para continuar");
        }
    }

    /// <summary>¿El rol trae este permiso? Para respuestas que muestran más o menos según el rol.</summary>
    public bool Tiene(string permiso) => Permisos.Any(p => p.ToString() == permiso);

    /// <summary>Solo personal del Ayuntamiento, con su segundo factor confirmado (RF-CTA-08).</summary>
    public Actor ExigirPersonal()
    {
        if (!Actor.Rol.EsPersonal())
        {
            throw new Prohibido("solo para personal del Ayuntamiento");
        }
        return SegundoFactor ? Actor : throw new Prohibido("confirma tu segundo factor (TOTP) para continuar");
    }

    /// <summary>Enlace de parámetros de Minimal APIs: sin cookie o sesión vencida → 401.</summary>
    public static async ValueTask<Sesion?> BindAsync(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (!Guid.TryParse(http.Request.Cookies[Cookie], out var id))
        {
            throw new NoAutenticado();
        }
        var servicios = http.RequestServices;
        var pg = servicios.GetRequiredService<Pg>();
        var ahora = servicios.GetRequiredService<IReloj>().Ahora();
        var requestId = SolicitudId.De(http);

        // Una transacción corta por request para validar la sesión y sus permisos.
        await using var tx = await pg.Iniciar(new Contexto(null, requestId), http.RequestAborted);
        var encontrada = await tx.BuscarSesion(id, http.RequestAborted) ?? throw new NoAutenticado();
        (CoreSesion sesion, Actor actor) = encontrada;
        if (!sesion.Vigente(ahora))
        {
            throw new NoAutenticado();
        }
        await tx.TocarSesion(id, ahora, http.RequestAborted);
        var permisos = await tx.Permisos(actor.UsuarioId, http.RequestAborted);
        await tx.Confirmar(http.RequestAborted);

        // Para el registro de solicitudes (auditoría): quién fue.
        http.Items[ActorAuditado.Llave] = new ActorAuditado(actor.UsuarioId.Valor, actor.Rol.Clave());

        // SIN_SEGUNDO_FACTOR=1 (solo local): la sesión cuenta como confirmada y reciente; no se pide el TOTP.
        var sinSegundoFactor = servicios.GetService<Configuracion>()?.SinSegundoFactor == true;
        return new Sesion
        {
            Id = id,
            Elevada = sinSegundoFactor || sesion.Elevada(ahora),
            SegundoFactor = sinSegundoFactor || sesion.ConSegundoFactor,
            Ctx = new Contexto(actor, requestId),
            Permisos = permisos,
        };
    }
}

/// <summary>Contexto anónimo (sin sesión) con el request-id: registro, login, webhooks.</summary>
public sealed record Anonimo(Contexto Ctx)
{
    public static ValueTask<Anonimo?> BindAsync(HttpContext http) =>
        ValueTask.FromResult<Anonimo?>(new Anonimo(new Contexto(null, SolicitudId.De(http))));
}

/// <summary>Quién hizo la solicitud, para el registro de auditoría (solo identificadores).</summary>
public sealed record ActorAuditado(long UsuarioId, string Rol)
{
    public const string Llave = "catastro.actor";
}

/// <summary>Request-id en UUID v7: se acepta el que manda el cliente si es válido; si no, uno nuevo.</summary>
public static class SolicitudId
{
    public const string Encabezado = "x-request-id";
    private const string Llave = "catastro.request_id";

    public static Guid De(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (http.Items[Llave] is Guid g)
        {
            return g;
        }
        var id = Guid.TryParse(http.Request.Headers[Encabezado], out var recibido) ? recibido : Guid.CreateVersion7();
        http.Items[Llave] = id;
        return id;
    }

    /// <summary>Middleware: fija el request-id y lo devuelve en la respuesta.</summary>
    public static IApplicationBuilder UsarSolicitudId(this IApplicationBuilder app) =>
        app.Use(async (http, siguiente) =>
        {
            var id = De(http);
            http.Response.OnStarting(() =>
            {
                http.Response.Headers[Encabezado] = id.ToString();
                return Task.CompletedTask;
            });
            await siguiente(http);
        });
}
