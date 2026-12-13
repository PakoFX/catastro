using System.Globalization;
using Catastro.Api.Dominio.Cuentas;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Administracion;
using Catastro.Core.Catalogos;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Microsoft.AspNetCore.Http.HttpResults;
using Requisito = Catastro.Core.Catalogos.Requisito;

namespace Catastro.Api.Dominio.Administracion;

/// <summary>
/// Administración y bitácora (RF-ADM-01/02): usuarios, roles, tarifas, catálogos, bitácora, registro de solicitudes y
/// panel del backoffice. Todas las listas responden <c>{ elementos, total }</c> y paginan con <c>pagina</c> (desde 1) y
/// <c>por_pagina</c> (20 por omisión, máximo 100). Portado de dominio/administracion/mod.rs.
/// </summary>
public sealed class AdministracionModulo : IModulo
{
    private const string Usuarios = "usuario:administrar:todos";
    private const string BitacoraPermiso = "bitacora:leer:todos";
    private const string Catalogos = "catalogo:administrar:todos";

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("").WithTags("administracion");

        // Usuarios y roles
        g.MapGet("/usuarios", ListarUsuarios).WithName("listar_usuarios")
            .WithSummary("Usuarios con filtro y paginación, del más reciente al más antiguo. Permiso `usuario:administrar:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapPost("/usuarios", AltaPersonalRuta).WithName("alta_personal")
            .WithSummary("Da de alta una cuenta del personal (RF-ADM-01) y le envía un enlace de 72 h para elegir su contraseña.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/usuarios/{id:long}", DetalleUsuario).WithName("detalle_usuario")
            .WithSummary("Detalle de una cuenta (sin secretos). Permiso `usuario:administrar:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapPut("/usuarios/{id:long}/rol", CambiarRolRuta).WithName("cambiar_rol")
            .WithSummary("Cambia el rol de una cuenta y cierra sus sesiones. Nadie cambia su propio rol.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/usuarios/{id:long}/invitacion", ReenviarInvitacion).WithName("reenviar_invitacion")
            .WithSummary("Reenvía la invitación de alguien del personal que no ha elegido su contraseña; anula el enlace anterior (#869). Permiso `usuario:administrar:todos` con segundo factor reciente.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/usuarios/{id:long}/bloquear", Bloquear).WithName("bloquear")
            .WithSummary("Bloquea una cuenta (no puede iniciar sesión) y cierra sus sesiones. El motivo va a la bitácora.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPatch("/usuarios/{id:long}", EditarUsuario).WithName("editar_usuario")
            .WithSummary("MIG-5: cambia el nombre (persona física) y el celular, que vuelve a quedar sin verificar. Queda en la bitácora.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/usuarios/{id:long}/baja", DarDeBaja).WithName("dar_de_baja")
            .WithSummary("MIG-5: baja lógica con motivo. Cierra sus sesiones, conserva su historial y, si es Gestor, sus casos vuelven al reparto. No se deshace.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/usuarios/{id:long}/correos", CorreosDeCuenta).WithName("correos_de_usuario")
            .WithSummary("#598: los correos que se le mandaron a la cuenta (solo el asunto) y sus enlaces de un solo uso, sin el token.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapPost("/usuarios/{id:long}/reactivar", Reactivar).WithName("reactivar_usuario")
            .WithSummary("#592: reactiva una cuenta dada de baja, con motivo y segundo factor reciente; le avisa por correo y cierra su solicitud pendiente.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/usuarios/reactivaciones", Reactivaciones).WithName("listar_reactivaciones")
            .WithSummary("#592: solicitudes de reactivación de cuentas dadas de baja, por decidir, de la más antigua a la más nueva.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapPost("/usuarios/reactivaciones/{id:long}/decision", DecidirReactivacion).WithName("decidir_reactivacion")
            .WithSummary("#592: aprueba (reactiva la cuenta) o rechaza la solicitud, con motivo y segundo factor reciente; le avisa por correo.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/usuarios/solicitudes-baja", SolicitudesBaja).WithName("listar_solicitudes_baja")
            .WithSummary("#914: solicitudes de baja de ciudadanos y personas morales, por decidir, de la más antigua a la más nueva.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapPost("/usuarios/solicitudes-baja/{id:long}/decision", DecidirSolicitudBaja).WithName("decidir_solicitud_baja")
            .WithSummary("#914: acepta (da de baja la cuenta, que se puede reactivar) o rechaza la solicitud, con motivo y segundo factor reciente; le avisa por correo.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/usuarios/{id:long}/desbloquear", Desbloquear).WithName("desbloquear")
            .WithSummary("Quita el bloqueo administrativo y el temporal por intentos fallidos.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapDelete("/usuarios/{id:long}/sesiones", CerrarSesiones).WithName("cerrar_sesiones_usuario")
            .WithSummary("#769: cierra todas las sesiones de la cuenta sin bloquearla; puede volver a entrar. Queda en la bitácora.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapDelete("/usuarios/{id:long}/totp", ReiniciarTotp).WithName("reiniciar_totp")
            .WithSummary("Quita el segundo factor (TOTP) para que la persona lo vuelva a enrolar; cierra sus sesiones.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapDelete("/usuarios/{id:long}/efirma", ReiniciarEfirma).WithName("reiniciar_efirma")
            .WithSummary("Quita la e.firma registrada para que la persona la vuelva a confirmar; cierra sus sesiones.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/usuarios/{id:long}/llave-firma", GenerarLlaveFirma).WithName("generar_llave_firma")
            .WithSummary("#703: genera en el servidor la llave con la que el Director firma documentos. 409 si no es Director o ya tiene una vigente.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapGet("/roles", ListarRoles).WithName("listar_roles")
            .WithSummary("Los roles (los 8 de sistema y los creados) con sus permisos y cuántas cuentas tiene cada uno.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapPost("/roles", CrearRol).WithName("crear_rol")
            .WithSummary("Crea un rol a partir de uno del personal (su base) con los permisos elegidos.")
            .Produces(201).ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422);
        g.MapDelete("/roles/{clave}", BorrarRol).WithName("borrar_rol")
            .WithSummary("Borra un rol creado que ya no tiene cuentas. Los 8 de sistema no se borran.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/permisos", ListarPermisos).WithName("listar_permisos")
            .WithSummary("Catálogo de permisos (`recurso:acción:alcance`). Permiso `usuario:administrar:todos`.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapPut("/roles/{clave}/permisos", FijarPermisos).WithName("fijar_permisos")
            .WithSummary("Reemplaza los permisos de un rol; aplica desde el siguiente request de cada cuenta.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);

        // Bitácora y registro de solicitudes
        g.MapGet("/bitacora", ListarBitacora).WithName("listar_bitacora")
            .WithSummary("Bitácora de cambios (RF-ADM-02), del más reciente al más antiguo. Hashes, secretos y tokens salen como `[protegido]`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapGet("/bitacora/entidades", EntidadesBitacora).WithName("entidades_bitacora")
            .WithSummary("Entidades (`esquema.tabla`) presentes en la bitácora, para el filtro.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapGet("/bitacora/verificacion", VerificarBitacora).WithName("verificar_bitacora")
            .WithSummary("Recalcula la cadena de hashes de la bitácora (RF-ADM-02).")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapGet("/solicitudes", ListarSolicitudes).WithName("listar_solicitudes")
            .WithSummary("Registro de solicitudes HTTP, del más reciente al más antiguo. Sin cuerpos, query string, IP ni agente.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapGet("/accesos", ListarAccesos).WithName("listar_accesos")
            .WithSummary("#768: intentos de inicio de sesión, exitosos y fallidos, con su IP y navegador, del más reciente al más antiguo.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapGet("/accesos/sospechosos", AccesosSospechosos).WithName("accesos_sospechosos")
            .WithSummary("#768: cuentas e IP con 10 o más intentos fallidos en la última hora, las de más fallos primero.")
            .ProducesProblem(401).ProducesProblem(403);

        // Tarifas y catálogos
        g.MapGet("/tarifas", ListarTarifas).WithName("listar_tarifas")
            .WithSummary("Tarifas con su historial de versiones (concepto, vigencia más reciente primero).")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapPost("/tarifas", PublicarTarifa).WithName("publicar_tarifa")
            .WithSummary("Publica una versión nueva de una tarifa (RF-ADM-01). La vigente del mismo concepto se cierra un día antes.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422);
        g.MapDelete("/tarifas/{id:long}", CancelarTarifa).WithName("cancelar_tarifa")
            .WithSummary("Cancela una versión de tarifa que todavía no entra en vigor; la anterior vuelve a quedar sin fin (#625).")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/tarifas/{id:long}/fin", CerrarTarifa).WithName("cerrar_tarifa")
            .WithSummary("Le pone fecha de fin a una versión sin fin: desde ese día el concepto deja de cobrarse (#625).")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPut("/tarifas/{id:long}", EditarTarifa).WithName("editar_tarifa")
            .WithSummary("Corrige en su lugar una versión que todavía no entra en vigor: monto y primer día. La anterior termina el día que esta empieza (#860).")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/tarifas/conceptos", ConceptosTarifa).WithName("conceptos_tarifa")
            .WithSummary("Un renglón por concepto de tarifa, con la versión que rige hoy y la siguiente programada (#860).")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapGet("/tarifas/vigentes", TarifasVigentes).WithName("tarifas_vigentes")
            .WithSummary("Tarifas vigentes hoy, una por concepto. Público (página de inicio).");
        g.MapGet("/catalogos", ListarCatalogos).WithName("listar_catalogos")
            .WithSummary("Catálogos administrables con su número de registros.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapGet("/catalogos/{clave}", VerCatalogo).WithName("ver_catalogo")
            .WithSummary("Registros de un catálogo como tabla genérica (solo lectura).")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(422);
        g.MapPost("/catalogos/dia_inhabil", AgregarDia).WithName("agregar_dia")
            .WithSummary("Agrega un día inhábil (a partir de mañana) para los plazos de 15 días hábiles.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/catalogos/dia_inhabil/periodo", RegistrarPeriodoInhabil).WithName("registrar_periodo_inhabil")
            .WithSummary("Registra un periodo inhábil (desde, hasta y motivo): cada día de lunes a viernes que aún no lo sea. Hasta 31 días, a partir de mañana (#929).")
            .Produces<PeriodoInhabilRegistrado>(201).ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapDelete("/catalogos/dia_inhabil/{fecha}", QuitarDia).WithName("quitar_dia")
            .WithSummary("Quita un día inhábil futuro (los de hoy o antes ya contaron en plazos).")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/catalogos/tipo_documento", CrearTipoDocumento).WithName("crear_tipo_documento")
            .WithSummary("Crea un tipo de documento.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422);
        g.MapPut("/catalogos/tipo_documento/{clave}", EditarTipoDocumento).WithName("editar_tipo_documento")
            .WithSummary("Edita un tipo de documento (la clave no cambia).")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(422);
        g.MapPut("/catalogos/requisito_tramite", GuardarRequisito).WithName("guardar_requisito")
            .WithSummary("Agrega o cambia un requisito de un trámite (RF-DOC-01).")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapDelete("/catalogos/requisito_tramite/{tipo_tramite}/{documento}", QuitarRequisito).WithName("quitar_requisito")
            .WithSummary("Quita un requisito de un trámite.")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(422);

        // Panel
        g.MapGet("/panel/resumen", ResumenPanelRuta).WithName("resumen_panel")
            .WithSummary("Cifras del panel del personal. Cada bloque llega solo si el rol tiene su permiso; los demás vienen en `null`.")
            .ProducesProblem(401).ProducesProblem(403);
    }

    // -----------------------------------------------------------------
    // Usuarios y roles
    // -----------------------------------------------------------------

    private static async Task<Ok<Lista<UsuarioFila>>> ListarUsuarios([AsParameters] ConsultaUsuarios c, Sesion s, Pg pg, CancellationToken ct)
    {
        var l = c.Leer();
        s.Exigir(Usuarios);
        var (filtro, pag) = c.Validar(l);
        var r = await ServicioAdministracion.ListarUsuarios(pg, s.Ctx, filtro, pag, ct);
        return TypedResults.Ok(new Lista<UsuarioFila>([.. r.Elementos.Select(UsuarioFila.De)], r.Total));
    }

    private static async Task<Ok<UsuarioDetalleDto>> DetalleUsuario(long id, Sesion s, Pg pg, Llavero llavero, CancellationToken ct)
    {
        s.Exigir(Usuarios);
        var (detalle, llave) = await ServicioAdministracion.DetalleUsuario(pg, llavero, s.Ctx, new UsuarioId(id), ct);
        return TypedResults.Ok(UsuarioDetalleDto.De(detalle, llave));
    }

    private static async Task<NoContent> ReenviarInvitacion(long id, Sesion s, Pg pg, PuertosCuentas puertos, CancellationToken ct)
    {
        s.ExigirReciente(Usuarios);
        await ServicioCuentas.ReenviarInvitacion(pg, puertos, s.Ctx, new UsuarioId(id), ct);
        return TypedResults.NoContent();
    }

    private static async Task<Created<PersonalCreado>> AltaPersonalRuta(AltaPersonal a, Sesion s, Pg pg, PuertosCuentas puertos, CancellationToken ct)
    {
        s.ExigirReciente(Usuarios);
        // Misma validación que el registro; la contraseña es aleatoria y nadie la conoce.
        var registro = new SolicitudRegistro(a.Nombre, a.PrimerApellido, a.SegundoApellido, a.Curp, a.Rfc, a.Correo, a.Celular, puertos.Azar.Token())
            .Validar();
        var id = await ServicioCuentas.AltaPersonal(pg, puertos, s.Ctx, registro, a.Rol, ct);
        return TypedResults.Created((string?)null, new PersonalCreado(id.Valor));
    }

    private static async Task<NoContent> CambiarRolRuta(long id, CambioRol c, Sesion s, Pg pg, CancellationToken ct)
    {
        s.ExigirReciente(Usuarios);
        await ServicioAdministracion.CambiarRol(pg, s.Ctx, new UsuarioId(id), c.Rol, ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> Bloquear(long id, SolicitudBloqueo b, Sesion s, Pg pg, CancellationToken ct)
    {
        s.ExigirReciente(Usuarios);
        var motivo = Motivo.Nuevo(b.Motivo);
        await ServicioAdministracion.Bloquear(pg, s.Ctx, new UsuarioId(id), motivo, ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> EditarUsuario(long id, EdicionUsuario e, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Usuarios);
        var (nombre, celular) = e.Validar();
        await ServicioAdministracion.EditarDatos(pg, s.Ctx, new UsuarioId(id), nombre, celular, ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> DarDeBaja(long id, SolicitudBloqueo b, Sesion s, Pg pg, CancellationToken ct)
    {
        s.ExigirReciente(Usuarios);
        var motivo = Motivo.Nuevo(b.Motivo);
        await ServicioAdministracion.DarDeBaja(pg, s.Ctx, new UsuarioId(id), motivo, ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> Reactivar(long id, SolicitudBloqueo b, Sesion s, Pg pg, Configuracion config, CancellationToken ct)
    {
        s.ExigirReciente(Usuarios);
        var motivo = Motivo.Nuevo(b.Motivo);
        await ServicioAdministracion.Reactivar(pg, config.UrlPublica, s.Ctx, new UsuarioId(id), motivo, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<CorreosCuenta>> CorreosDeCuenta(long id, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Usuarios);
        var (correos, enlaces) = await ServicioAdministracion.CorreosDeCuenta(pg, s.Ctx, new UsuarioId(id), ct);
        return TypedResults.Ok(new CorreosCuenta([.. correos.Select(CorreoCuentaFila.De)], [.. enlaces.Select(EnlaceCuentaFila.De)]));
    }

    private static async Task<Ok<Lista<SolicitudReactivacionFila>>> Reactivaciones(Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Usuarios);
        var r = await ServicioAdministracion.Reactivaciones(pg, s.Ctx, ct);
        return TypedResults.Ok(new Lista<SolicitudReactivacionFila>([.. r.Select(SolicitudReactivacionFila.De)], r.Count));
    }

    private static async Task<NoContent> DecidirReactivacion(long id, DecisionReactivacion d, Sesion s, Pg pg, Configuracion config, CancellationToken ct)
    {
        s.ExigirReciente(Usuarios);
        var motivo = Motivo.Nuevo(d.Motivo);
        await ServicioAdministracion.DecidirReactivacion(pg, config.UrlPublica, s.Ctx, id, d.Aprobar, motivo, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<Lista<SolicitudBajaFila>>> SolicitudesBaja(Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Usuarios);
        var r = await ServicioAdministracion.SolicitudesBaja(pg, s.Ctx, ct);
        return TypedResults.Ok(new Lista<SolicitudBajaFila>([.. r.Select(SolicitudBajaFila.De)], r.Count));
    }

    private static async Task<NoContent> DecidirSolicitudBaja(long id, DecisionBaja d, Sesion s, Pg pg, CancellationToken ct)
    {
        s.ExigirReciente(Usuarios);
        var motivo = Motivo.Nuevo(d.Motivo);
        await ServicioAdministracion.DecidirSolicitudBaja(pg, s.Ctx, id, d.Aprobar, motivo, ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> Desbloquear(long id, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        s.ExigirReciente(Usuarios);
        await ServicioAdministracion.Desbloquear(pg, reloj, s.Ctx, new UsuarioId(id), ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> CerrarSesiones(long id, Sesion s, Pg pg, CancellationToken ct)
    {
        s.ExigirReciente(Usuarios);
        await ServicioAdministracion.CerrarSesiones(pg, s.Ctx, new UsuarioId(id), ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> ReiniciarTotp(long id, Sesion s, Pg pg, CancellationToken ct)
    {
        s.ExigirReciente(Usuarios);
        await ServicioAdministracion.ReiniciarTotp(pg, s.Ctx, new UsuarioId(id), ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> ReiniciarEfirma(long id, Sesion s, Pg pg, CancellationToken ct)
    {
        s.ExigirReciente(Usuarios);
        await ServicioAdministracion.ReiniciarEfirma(pg, s.Ctx, new UsuarioId(id), ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> GenerarLlaveFirma(long id, Sesion s, Pg pg, Llavero llavero, CancellationToken ct)
    {
        s.ExigirReciente(Usuarios);
        await ServicioAdministracion.GenerarLlaveFirma(pg, llavero, s.Ctx, new UsuarioId(id), ct);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<Lista<RolDetalle>>> ListarRoles(Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Usuarios);
        var r = await ServicioAdministracion.Roles(pg, s.Ctx, ct);
        return TypedResults.Ok(Listas.Todos<RolDetalle>([.. r.Select(RolDetalle.De)]));
    }

    private static async Task<StatusCodeHttpResult> CrearRol(CuerpoNuevoRol c, Sesion s, Pg pg, CancellationToken ct)
    {
        s.ExigirReciente(Usuarios);
        var nuevo = NuevoRol.Nuevo(c.Clave, c.Base, c.Nombre, c.Descripcion);
        await ServicioAdministracion.CrearRol(pg, s.Ctx, nuevo, c.Permisos, ct);
        return TypedResults.StatusCode(201);
    }

    private static async Task<NoContent> BorrarRol(string clave, Sesion s, Pg pg, CancellationToken ct)
    {
        s.ExigirReciente(Usuarios);
        await ServicioAdministracion.BorrarRol(pg, s.Ctx, clave, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<Lista<PermisoDescritoDto>>> ListarPermisos(Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Usuarios);
        var p = await ServicioAdministracion.Permisos(pg, s.Ctx, ct);
        return TypedResults.Ok(Listas.Todos<PermisoDescritoDto>([.. p.Select(PermisoDescritoDto.De)]));
    }

    private static async Task<NoContent> FijarPermisos(string clave, CuerpoPermisosRol c, Sesion s, Pg pg, CancellationToken ct)
    {
        s.ExigirReciente(Usuarios);
        await ServicioAdministracion.FijarPermisos(pg, s.Ctx, clave, c.Permisos, ct);
        return TypedResults.NoContent();
    }

    // -----------------------------------------------------------------
    // Bitácora y registro de solicitudes
    // -----------------------------------------------------------------

    private static async Task<Ok<Lista<EventoBitacoraDto>>> ListarBitacora([AsParameters] ConsultaBitacora c, Sesion s, Pg pg, CancellationToken ct)
    {
        var l = c.Leer();
        s.Exigir(BitacoraPermiso);
        var (filtro, pag) = c.Validar(l);
        var r = await ServicioAdministracion.Bitacora(pg, s.Ctx, filtro, pag, ct);
        return TypedResults.Ok(new Lista<EventoBitacoraDto>([.. r.Elementos.Select(EventoBitacoraDto.De)], r.Total));
    }

    private static async Task<Ok<Lista<string>>> EntidadesBitacora(Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(BitacoraPermiso);
        return TypedResults.Ok(Listas.Todos<string>(await ServicioAdministracion.EntidadesBitacora(pg, s.Ctx, ct)));
    }

    private static async Task<Ok<Verificacion>> VerificarBitacora(Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(BitacoraPermiso);
        var v = await ServicioAdministracion.VerificarBitacora(pg, s.Ctx, ct);
        return TypedResults.Ok(new Verificacion(v.Rotos == 0, v.Total, v.Rotos, v.PrimerRoto));
    }

    private static async Task<Ok<Lista<SolicitudHttp>>> ListarSolicitudes([AsParameters] ConsultaSolicitudes c, Sesion s, Pg pg, CancellationToken ct)
    {
        var l = c.Leer();
        s.Exigir(BitacoraPermiso);
        var (filtro, pag) = c.Validar(l);
        var r = await ServicioAdministracion.Solicitudes(pg, s.Ctx, filtro, pag, ct);
        return TypedResults.Ok(new Lista<SolicitudHttp>([.. r.Elementos.Select(SolicitudHttp.De)], r.Total));
    }

    private static async Task<Ok<Lista<IntentoAccesoDto>>> ListarAccesos([AsParameters] ConsultaAccesos c, Sesion s, Pg pg, CancellationToken ct)
    {
        var l = c.Leer();
        s.Exigir(BitacoraPermiso);
        var (filtro, pag) = c.Validar(l);
        var r = await ServicioAdministracion.Accesos(pg, s.Ctx, filtro, pag, ct);
        return TypedResults.Ok(new Lista<IntentoAccesoDto>([.. r.Elementos.Select(IntentoAccesoDto.De)], r.Total));
    }

    private static async Task<Ok<Lista<AccesoSospechosoDto>>> AccesosSospechosos(Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        s.Exigir(BitacoraPermiso);
        var r = await ServicioAdministracion.AccesosSospechosos(pg, reloj, s.Ctx, ct);
        return TypedResults.Ok(Listas.Todos<AccesoSospechosoDto>([.. r.Select(AccesoSospechosoDto.De)]));
    }

    // -----------------------------------------------------------------
    // Tarifas y catálogos
    // -----------------------------------------------------------------

    private static async Task<Ok<Lista<TarifaFila>>> ListarTarifas([AsParameters] ConsultaTarifas c, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        var l = c.Leer();
        s.Exigir(Catalogos);
        var (tipo, vigentes, pag) = c.Validar(l);
        var hoy = reloj.Hoy();
        var r = await ServicioAdministracion.Tarifas(pg, s.Ctx, tipo, vigentes ? hoy : null, Query.NoVacio(c.Concepto), pag, ct);
        return TypedResults.Ok(new Lista<TarifaFila>([.. r.Elementos.Select(t => TarifaFila.De(t, hoy))], r.Total));
    }

    private static async Task<Created<TarifaFila>> PublicarTarifa(SolicitudTarifa t, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        s.Exigir(Catalogos);
        var hoy = reloj.Hoy();
        var nueva = t.Validar(hoy);
        var creada = await ServicioAdministracion.PublicarTarifa(pg, s.Ctx, nueva, ct);
        return TypedResults.Created((string?)null, TarifaFila.De(creada, hoy));
    }

    private static async Task<NoContent> CancelarTarifa(long id, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        s.Exigir(Catalogos);
        await ServicioAdministracion.CancelarTarifa(pg, s.Ctx, id, reloj.Hoy(), ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> CerrarTarifa(long id, SolicitudFinTarifa f, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        s.Exigir(Catalogos);
        await ServicioAdministracion.CerrarTarifa(pg, s.Ctx, id, f.UltimoDia, f.Retirar ?? false, reloj.Hoy(), ct);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<TarifaFila>> EditarTarifa(long id, SolicitudEdicionTarifa e, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        s.Exigir(Catalogos);
        var hoy = reloj.Hoy();
        var editada = await ServicioAdministracion.EditarTarifa(pg, s.Ctx, id, e.Validar(), e.VigenteDesde, hoy, ct);
        return TypedResults.Ok(TarifaFila.De(editada, hoy));
    }

    private static async Task<Ok<Lista<ConceptoTarifaFila>>> ConceptosTarifa([AsParameters] ConsultaConceptosTarifa c, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        s.Exigir(Catalogos);
        var hoy = reloj.Hoy();
        var r = await ServicioAdministracion.ConceptosTarifa(pg, s.Ctx, c.Validar(), hoy, ct);
        return TypedResults.Ok(Listas.Todos<ConceptoTarifaFila>([.. r.Select(x => ConceptoTarifaFila.De(x, hoy))]));
    }

    private static async Task<Ok<Lista<TarifaVigente>>> TarifasVigentes(Anonimo a, Pg pg, IReloj reloj, CancellationToken ct)
    {
        var r = await ServicioAdministracion.TarifasVigentes(pg, reloj, a.Ctx, ct);
        return TypedResults.Ok(Listas.Todos<TarifaVigente>([.. r.Select(TarifaVigente.De)]));
    }

    private static async Task<Ok<Lista<CatalogoResumen>>> ListarCatalogos(Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir(Catalogos);
        var r = await ServicioAdministracion.Catalogos(pg, s.Ctx, ct);
        return TypedResults.Ok(Listas.Todos<CatalogoResumen>([.. r.Select(x => new CatalogoResumen(EnumBd.Texto(x.Catalogo), x.Catalogo.Nombre(), x.Registros))]));
    }

    private static async Task<Ok<TablaCatalogoDto>> VerCatalogo(string clave, [AsParameters] ConsultaPagina c, Sesion s, Pg pg, CancellationToken ct)
    {
        var l = c.Leer();
        s.Exigir(Catalogos);
        var catalogo = EnumBd.TryParse<Catalogo>(clave, out var x) ? x : throw new NoEncontrado("catálogo");
        var pag = ConsultaPagina.Validar(l);
        var t = await ServicioAdministracion.Catalogo(pg, s.Ctx, catalogo, pag, ct);
        return TypedResults.Ok(TablaCatalogoDto.De(catalogo, t));
    }

    // -----------------------------------------------------------------
    // Edición de catálogos: primero el permiso y después el cuerpo (#769); quien no administra recibe 403, no 422.
    // -----------------------------------------------------------------

    private static async Task<NoContent> Editar(Sesion s, Pg pg, IReloj reloj, Func<EdicionCatalogo> armar, CancellationToken ct)
    {
        s.Exigir(Catalogos);
        await ServicioAdministracion.EditarCatalogo(pg, reloj, s.Ctx, armar(), ct);
        return TypedResults.NoContent();
    }

    private static T Enumerado<T>(string campo, string? s) where T : struct, Enum =>
        EnumBd.TryParse<T>(s ?? "", out var v) ? v : throw new Validacion(campo, "Valor desconocido");

    private static TipoDocumento TipoDoc(string clave, CuerpoTipoDocumento c) =>
        TipoDocumento.Nuevo(
            clave,
            c.Nombre,
            Enumerado<AplicaA>("aplica_a", c.AplicaA),
            c.RequiereAmbosLados,
            c.Validador is { Length: > 0 } v ? Enumerado<Validador>("validador", v) : null,
            c.VigenciaDias);

    private static Task<NoContent> AgregarDia(CuerpoDiaInhabil c, Sesion s, Pg pg, IReloj reloj, CancellationToken ct) =>
        Editar(s, pg, reloj, () => new EdicionCatalogo.AgregarDia(DiaInhabil.Nuevo(c.Fecha, c.Motivo, reloj.Hoy())), ct);

    private static async Task<Created<PeriodoInhabilRegistrado>> RegistrarPeriodoInhabil(CuerpoPeriodoInhabil c, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        s.Exigir(Catalogos);
        var p = PeriodoInhabil.Nuevo(c.Desde, c.Hasta, c.Motivo, reloj.Hoy());
        var dias = await ServicioAdministracion.RegistrarPeriodoInhabil(pg, reloj, s.Ctx, p, ct);
        return TypedResults.Created((string?)null, new PeriodoInhabilRegistrado(p.Desde, p.Hasta, p.Motivo, dias));
    }

    // En Rust un `Path<NaiveDate>` inválido era 400 de Axum (texto plano); aquí 422 en `fecha`.
    private static Task<NoContent> QuitarDia(string fecha, Sesion s, Pg pg, IReloj reloj, CancellationToken ct) =>
        Editar(s, pg, reloj, () => new EdicionCatalogo.QuitarDia(
            DateOnly.TryParseExact(fecha, "yyyy-M-d", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d
                : throw new Validacion("fecha", "Fecha inválida")), ct);

    private static Task<NoContent> CrearTipoDocumento(CuerpoTipoDocumento c, Sesion s, Pg pg, IReloj reloj, CancellationToken ct) =>
        Editar(s, pg, reloj, () => new EdicionCatalogo.CrearTipoDocumento(TipoDoc(c.Clave ?? "", c)), ct);

    private static Task<NoContent> EditarTipoDocumento(string clave, CuerpoTipoDocumento c, Sesion s, Pg pg, IReloj reloj, CancellationToken ct) =>
        Editar(s, pg, reloj, () => new EdicionCatalogo.EditarTipoDocumento(TipoDoc(clave, c)), ct);

    private static Task<NoContent> GuardarRequisito(CuerpoRequisito c, Sesion s, Pg pg, IReloj reloj, CancellationToken ct) =>
        Editar(s, pg, reloj, () => new EdicionCatalogo.GuardarRequisito(Requisito.Nuevo(
            Enumerado<TipoTramite>("tipo_tramite", c.TipoTramite),
            c.Documento,
            c.TipoPersona is { Length: > 0 } t ? Enumerado<AplicaA>("tipo_persona", t) : null,
            c.Obligatorio,
            c.Condicion)), ct);

    private static Task<NoContent> QuitarRequisito([Microsoft.AspNetCore.Mvc.FromRoute(Name = "tipo_tramite")] string tipoTramite, string documento, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
        => Editar(s, pg, reloj, () => new EdicionCatalogo.QuitarRequisito(Enumerado<TipoTramite>("tipo_tramite", tipoTramite), documento.ToUpperInvariant()), ct);

    // -----------------------------------------------------------------
    // Panel
    // -----------------------------------------------------------------

    private static async Task<Ok<ResumenPanel>> ResumenPanelRuta(Sesion s, Pg pg, CancellationToken ct)
    {
        s.ExigirPersonal();
        var r = await ServicioAdministracion.Panel(pg, s.Ctx, new BloquesPanel(s.Tiene(Usuarios), s.Tiene(BitacoraPermiso)), ct);
        return TypedResults.Ok(new ResumenPanel(
            r.Usuarios is { } u
                ? new PanelUsuarios(
                    [.. u.PorRolEstado.Select(c => new ConteoRolEstadoDto(c.Rol, EnumBd.Texto(c.Estado), c.Total))],
                    [.. u.Altas.Select(c => new ConteoDiaDto(c.Fecha, c.Total))])
                : null,
            r.Solicitudes is { } so ? new PanelSolicitudes(so.Total, so.Errores5xx, so.P95Ms) : null,
            r.Bitacora is { } b ? [.. b.Select(c => new ConteoEntidadDto(c.Entidad, c.Total))] : null));
    }
}
