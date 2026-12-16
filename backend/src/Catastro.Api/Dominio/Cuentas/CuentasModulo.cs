using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Http.HttpResults;
using IdentificadorAcceso = Catastro.Core.Cuentas.IdentificadorAcceso;

namespace Catastro.Api.Dominio.Cuentas;

/// <summary>Cuentas y acceso (RF-CTA). Portado de dominio/cuentas/mod.rs: mismas rutas y respuestas.</summary>
public sealed class CuentasModulo : IModulo
{
    public static void Registrar(IServiceCollection servicios)
    {
        servicios.AddSingleton<IHashContrasenas, Argon>();
        servicios.AddSingleton(_ => Totp.DesdeHex(Environment.GetEnvironmentVariable("TOTP_LLAVE") ?? ""));
        servicios.AddSingleton(sp => new PuertosCuentas(
            sp.GetRequiredService<IHashContrasenas>(),
            sp.GetRequiredService<IAleatorio>(),
            sp.GetRequiredService<IReloj>(),
            sp.GetRequiredService<Configuracion>().UrlPublica));
    }

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("").WithTags("cuentas");

        g.MapPost("/cuentas", RegistrarCuenta).WithName("registrar")
            .WithSummary("Registro de cuenta; queda pendiente hasta verificar el correo. Responde lo mismo si la persona ya tenía cuenta.")
            .ProducesProblem(409).ProducesProblem(422).ProducesProblem(429).RequireRateLimiting(LimitePorIp.Registro);
        g.MapPost("/cuentas/verificar-correo", VerificarCorreo).WithName("verificar_correo")
            .WithSummary("Verifica el correo con el token del enlace (24 h, un solo uso).")
            .ProducesProblem(422);
        g.MapPost("/cuentas/actual/correo", SolicitarCambioCorreo).WithName("solicitar_cambio_correo")
            .WithSummary("Envía al correo nuevo un enlace de un solo uso que vence en 24 horas.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapPost("/cuentas/confirmar-correo", ConfirmarCorreo).WithName("confirmar_correo")
            .WithSummary("Confirma el cambio de correo, anula los enlaces pendientes y cierra todas las sesiones.")
            .ProducesProblem(409).ProducesProblem(422);
        g.MapPut("/cuentas/actual/celular", CambiarCelular).WithName("cambiar_celular")
            .WithSummary("Actualiza el celular propio. El número nuevo queda sin verificar.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapPost("/cuentas/reenviar-verificacion", ReenviarVerificacion).WithName("reenviar_verificacion")
            .WithSummary("Pide otro enlace de verificación. Siempre 202: no revela si la cuenta existe.");
        g.MapPost("/sesiones", IniciarSesion).WithName("iniciar_sesion")
            .WithSummary("Inicia sesión con correo, CURP o RFC: cookie HttpOnly + SameSite=Strict. 5 fallos bloquean 15 min.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(429).RequireRateLimiting(LimitePorIp.Ingreso);
        g.MapGet("/sesiones/actual", SesionActual).WithName("sesion_actual")
            .WithSummary("Rol y permisos de quien está en sesión (la web arma su menú con esto).")
            .ProducesProblem(401);
        g.MapDelete("/sesiones/actual", CerrarSesion).WithName("cerrar_sesion")
            .WithSummary("Cierra la sesión y borra la cookie.")
            .ProducesProblem(401);
        g.MapPost("/cuentas/actual/solicitud-baja", SolicitarBaja).WithName("solicitar_baja")
            .WithSummary("#914 (RF-CTA-14): el ciudadano o la persona moral pide dar de baja su cuenta, con su motivo y su contraseña (y su segundo factor reciente, si tiene TOTP). La cuenta sigue activa hasta que el Administrador la atiende. Sin trámites abiertos ni otra solicitud pendiente.")
            .Produces<SolicitudBajaDto>(201).ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/cuentas/actual/solicitud-baja", MiSolicitudBaja).WithName("mi_solicitud_baja")
            .WithSummary("#914: la última solicitud de baja de quien está en sesión (pendiente, aprobada o rechazada con su motivo), o null si nunca pidió una.")
            .ProducesProblem(401);
        g.MapPost("/cuentas/recuperar", SolicitarRecuperacion).WithName("solicitar_recuperacion")
            .WithSummary("Pide el enlace para restablecer la contraseña. Siempre 202: no revela si la cuenta existe.");
        g.MapPost("/cuentas/reactivacion/enlace", PedirEnlaceReactivacion).WithName("pedir_enlace_reactivacion")
            .WithSummary("#592: manda a una cuenta dada de baja el enlace para pedir que la reactiven. Siempre 202: no revela si la cuenta existe ni si está dada de baja.");
        g.MapPost("/cuentas/reactivacion", PedirReactivacion).WithName("pedir_reactivacion")
            .WithSummary("#592: con el token del enlace, deja la solicitud de reactivación con su motivo; la decide el Administrador.")
            .Produces(204).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/cuentas/restablecer", Restablecer).WithName("restablecer")
            .WithSummary("Fija la contraseña nueva con el token del enlace y el código del correo, y cierra todas las sesiones.")
            .ProducesProblem(422);
        g.MapPost("/cuentas/restablecer/codigo", EnviarCodigo).WithName("enviar_codigo")
            .WithSummary("Manda al correo el código de 6 dígitos del enlace (3 envíos, 60 s entre envíos, 5 intentos). #772: 202 dice si se mandó y cuánto esperar para otro; 409 si ya se gastaron los envíos; 422 si el enlace ya no sirve.")
            .ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/sesiones/actual/totp", IniciarTotp).WithName("iniciar_totp")
            .WithSummary("Genera un secreto TOTP para enrolar la app autenticadora (aún no se guarda).")
            .ProducesProblem(409);
        g.MapPut("/sesiones/actual/totp", ConfirmarTotp).WithName("confirmar_totp")
            .WithSummary("Confirma el enrolamiento con el primer código, eleva la sesión y devuelve, una sola vez, los 10 códigos de recuperación (RF-CTA-15).")
            .ProducesProblem(409).ProducesProblem(422);
        g.MapDelete("/sesiones/actual/totp", QuitarTotp).WithName("quitar_totp")
            .WithSummary("RF-CTA-15: quita la app autenticadora propia y sus códigos de recuperación para configurarla otra vez. Pide segundo factor reciente.")
            .Produces(204).ProducesProblem(403).ProducesProblem(409);
        g.MapPost("/sesiones/actual/codigos-recuperacion", RegenerarCodigos).WithName("regenerar_codigos_recuperacion")
            .WithSummary("RF-CTA-15: 10 códigos de recuperación nuevos; los anteriores dejan de servir. Pide segundo factor reciente.")
            .ProducesProblem(403).ProducesProblem(409);
        g.MapPost("/sesiones/actual/segundo-factor", SegundoFactor).WithName("segundo_factor")
            .WithSummary("Segundo factor de la sesión: código de la app autenticadora o uno de recuperación (RF-CTA-15).")
            .ProducesProblem(403).ProducesProblem(422);
    }

    private static async Task<Created<CuentaCreada>> RegistrarCuenta(
        SolicitudRegistro solicitud, Anonimo anonimo, Pg pg, PuertosCuentas p, CancellationToken ct)
    {
        var r = await ServicioCuentas.Registrar(pg, p, anonimo.Ctx, solicitud.Validar(), ct);
        return TypedResults.Created((string?)null,
            new CuentaCreada("pendiente", "Te enviamos un enlace para verificar tu correo; vence en 24 horas.", r.CurpEnOtraCuenta, r.TokenIdentidad));
    }

    private static async Task<Ok<CorreoVerificado>> VerificarCorreo(
        SolicitudVerificacion s, Anonimo anonimo, Pg pg, PuertosCuentas p, CancellationToken ct) =>
        TypedResults.Ok(new CorreoVerificado(await ServicioCuentas.VerificarCorreo(pg, p, anonimo.Ctx, s.Token, ct)));

    private static async Task<Accepted> SolicitarCambioCorreo(
        SolicitudCambioCorreo c, Sesion s, Pg pg, PuertosCuentas p, HttpContext http, CancellationToken ct)
    {
        s.ExigirAccesoCuenta();
        await ServicioCuentas.SolicitarCambioCorreo(pg, p, s.Ctx, c.Validar(), ClaveActual(c.Contrasena), Origen(http), ct);
        return TypedResults.Accepted((string?)null);
    }

    private static async Task<NoContent> ConfirmarCorreo(
        SolicitudVerificacion c, Anonimo anonimo, Pg pg, PuertosCuentas p, CancellationToken ct)
    {
        await ServicioCuentas.ConfirmarCorreo(pg, p, anonimo.Ctx, c.Token, ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> CambiarCelular(SolicitudCambioCelular c, Sesion s, Pg pg, CancellationToken ct)
    {
        s.ExigirAccesoCuenta();
        await ServicioCuentas.CambiarCelular(pg, s.Ctx, c.Validar(), ct);
        return TypedResults.NoContent();
    }

    private static Contrasena? ClaveActual(string? texto)
    {
        try
        {
            return Contrasena.Nueva(texto ?? "");
        }
        catch (ErrorValor)
        {
            return null; // Una contraseña sin forma también cuenta como intento fallido.
        }
    }

    private static async Task<Accepted> ReenviarVerificacion(
        SolicitudReenvio s, Anonimo anonimo, Pg pg, PuertosCuentas p, CancellationToken ct)
    {
        // Un correo mal formado responde igual.
        Correo? correo = null;
        try
        {
            correo = Correo.Nuevo(s.Correo ?? "");
        }
        catch (ErrorValor)
        {
        }
        if (correo is { } c)
        {
            await ServicioCuentas.ReenviarVerificacion(pg, p, anonimo.Ctx, c, ct);
        }
        return TypedResults.Accepted((string?)null);
    }

    /// <summary>Misma cookie que Rust: <c>catastro_sesion=…; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=…</c>.</summary>
    private static void Cookie(HttpContext http, string valor, long maxAge) =>
        http.Response.Headers.SetCookie = $"{Sesion.Cookie}={valor}; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age={maxAge}";

    private static async Task<NoContent> IniciarSesion(
        SolicitudSesion s, Anonimo anonimo, Pg pg, PuertosCuentas p, HttpContext http, CancellationToken ct)
    {
        // Un formato inválido es un intento fallido más, sin pistas. Una contraseña sin forma también cuenta para el bloqueo.
        IdentificadorAcceso? quien;
        try
        {
            quien = IdentificadorAcceso.Nuevo(s.Correo);
        }
        catch (ErrorValor)
        {
            quien = null;
        }
        var id = await ServicioCuentas.IniciarSesion(pg, p, anonimo.Ctx, quien, ClaveActual(s.Contrasena), Origen(http), ct);
        Cookie(http, id.ToString(), ServicioCuentas.HorasSesion * 3600L);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<SesionActual>> SesionActual(Sesion s, Pg pg, Llavero llavero, CancellationToken ct)
    {
        var (permisos, nombre, llave, codigos) = await ServicioCuentas.SesionActual(pg, llavero, s.Ctx, s.Actor.UsuarioId, ct);
        return TypedResults.Ok(new SesionActual(s.Actor.Rol.Clave(), s.Elevada, s.SegundoFactor, [.. permisos.Select(x => x.ToString())], nombre, llave, codigos));
    }

    private static async Task<Created<SolicitudBajaDto>> SolicitarBaja(SolicitudDeBaja c, Sesion s, Pg pg, PuertosCuentas p, HttpContext http, CancellationToken ct)
    {
        var solicitud = await ServicioCuentas.SolicitarBaja(pg, p, s.Ctx, c.Motivo, ClaveActual(c.Contrasena), s.Elevada, Origen(http), ct);
        return TypedResults.Created("/api/v1/cuentas/actual/solicitud-baja", SolicitudBajaDto.De(solicitud));
    }

    private static async Task<Ok<MiSolicitudBaja>> MiSolicitudBaja(Sesion s, Pg pg, CancellationToken ct)
    {
        var solicitud = await ServicioCuentas.MiSolicitudBaja(pg, s.Ctx, ct);
        return TypedResults.Ok(new MiSolicitudBaja(solicitud is null ? null : SolicitudBajaDto.De(solicitud)));
    }

    private static async Task<NoContent> CerrarSesion(Sesion s, Pg pg, HttpContext http, CancellationToken ct)
    {
        await ServicioCuentas.CerrarSesion(pg, s.Ctx, s.Id, ct);
        Cookie(http, "", 0);
        return TypedResults.NoContent();
    }

    private static async Task<Accepted> SolicitarRecuperacion(
        SolicitudRecuperacion s, Anonimo anonimo, Pg pg, PuertosCuentas p, CancellationToken ct)
    {
        IdentificadorAcceso? quien = null;
        try
        {
            quien = IdentificadorAcceso.Nuevo(s.Correo);
        }
        catch (ErrorValor)
        {
            // Mismo 202: no se revela nada.
        }
        if (quien is not null)
        {
            await ServicioCuentas.SolicitarRecuperacion(pg, p, anonimo.Ctx, quien, ct);
        }
        return TypedResults.Accepted((string?)null);
    }

    private static async Task<Accepted> PedirEnlaceReactivacion(
        SolicitudRecuperacion s, Anonimo anonimo, Pg pg, PuertosCuentas p, CancellationToken ct)
    {
        IdentificadorAcceso? quien = null;
        try
        {
            quien = IdentificadorAcceso.Nuevo(s.Correo);
        }
        catch (ErrorValor)
        {
            // Mismo 202: no se revela nada.
        }
        if (quien is not null)
        {
            await ServicioCuentas.PedirEnlaceReactivacion(pg, p, anonimo.Ctx, quien, ct);
        }
        return TypedResults.Accepted((string?)null);
    }

    private static async Task<NoContent> PedirReactivacion(
        SolicitudReactivacionCuenta s, Anonimo anonimo, Pg pg, PuertosCuentas p, CancellationToken ct)
    {
        await ServicioCuentas.PedirReactivacion(pg, p, anonimo.Ctx, s.Token, s.Motivo, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Accepted<EnvioDeCodigo>> EnviarCodigo(
        SolicitudVerificacion s, Anonimo anonimo, Pg pg, PuertosCuentas p, CancellationToken ct)
    {
        var (enviado, espera) = await ServicioCuentas.EnviarCodigo(pg, p, anonimo.Ctx, s.Token, ct);
        return TypedResults.Accepted((string?)null, new EnvioDeCodigo(enviado, espera));
    }

    private static async Task<NoContent> Restablecer(
        SolicitudRestablecer s, Anonimo anonimo, Pg pg, PuertosCuentas p, CancellationToken ct)
    {
        Contrasena contrasena;
        try
        {
            contrasena = Contrasena.Elegida(s.Contrasena ?? "");
        }
        catch (ErrorValor e)
        {
            throw Validacion.En("contrasena", e);
        }
        await ServicioCuentas.Restablecer(pg, p, anonimo.Ctx, s.Token, s.Codigo, contrasena, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<NuevoTotp>> IniciarTotp(Sesion s, Pg pg, CancellationToken ct)
    {
        var (secreto, uri) = await ServicioCuentas.IniciarTotp(pg, s.Ctx, s.Actor.UsuarioId, ct);
        return TypedResults.Ok(new NuevoTotp(secreto, uri, Totp.GenerarQr(uri)));
    }

    /// <summary>IP y navegador (hasta 256 caracteres) del intento de acceso, para el historial del Administrador (#768).</summary>
    private static Catastro.Core.Cuentas.OrigenAcceso Origen(HttpContext http)
    {
        var agente = http.Request.Headers.UserAgent.ToString() is { Length: > 0 } a ? a[..Math.Min(a.Length, 256)] : null;
        return new Catastro.Core.Cuentas.OrigenAcceso(http.Connection.RemoteIpAddress, agente);
    }

    private static async Task<Ok<CodigosRecuperacionNuevos>> ConfirmarTotp(
        Sesion s, ConfirmarTotp c, Pg pg, PuertosCuentas p, Totp totp, HttpContext http, CancellationToken ct) =>
        TypedResults.Ok(new CodigosRecuperacionNuevos(await ServicioCuentas.ConfirmarTotp(pg, p, totp, s.Ctx, s.Id, c.Secreto, c.Codigo, Origen(http), ct)));

    private static async Task<NoContent> QuitarTotp(Sesion s, Pg pg, CancellationToken ct)
    {
        if (!s.Elevada)
        {
            throw new SegundoFactorVencido();
        }
        await ServicioCuentas.QuitarMiTotp(pg, s.Ctx, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<CodigosRecuperacionNuevos>> RegenerarCodigos(Sesion s, Pg pg, PuertosCuentas p, Totp totp, CancellationToken ct)
    {
        if (!s.Elevada)
        {
            throw new SegundoFactorVencido();
        }
        return TypedResults.Ok(new CodigosRecuperacionNuevos(await ServicioCuentas.RegenerarCodigos(pg, p, totp, s.Ctx, ct)));
    }

    private static async Task<NoContent> SegundoFactor(
        Sesion s, CodigoTotp c, Pg pg, PuertosCuentas p, Totp totp, HttpContext http, CancellationToken ct)
    {
        await ServicioCuentas.VerificarSegundoFactor(pg, p, totp, s.Ctx, s.Id, c.Codigo, Origen(http), ct);
        return TypedResults.NoContent();
    }
}
