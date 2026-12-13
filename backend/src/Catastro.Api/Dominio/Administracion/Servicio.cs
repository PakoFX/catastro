using System.Globalization;
using System.Text.Json;
using Catastro.Api.Infra;
using Catastro.Core;
using Catastro.Core.Administracion;
using Catastro.Core.Catalogos;
using Catastro.Core.Cuentas;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Requisito = Catastro.Core.Catalogos.Requisito;

namespace Catastro.Api.Dominio.Administracion;

/// <summary>Qué bloques del panel puede ver quien pregunta (según sus permisos).</summary>
public sealed record BloquesPanel(bool Usuarios, bool Actividad);

public sealed record ResumenPanelDatos(
    (IReadOnlyList<ConteoRolEstado> PorRolEstado, IReadOnlyList<ConteoDia> Altas)? Usuarios,
    ResumenSolicitudes? Solicitudes,
    IReadOnlyList<ConteoEntidad>? Bitacora);

/// <summary>Una edición de catálogo (RF-ADM-01). Cada una en su transacción, con bitácora por trigger.</summary>
public abstract record EdicionCatalogo
{
    public sealed record AgregarDia(DiaInhabil Dia) : EdicionCatalogo;

    public sealed record QuitarDia(DateOnly Fecha) : EdicionCatalogo;

    public sealed record CrearTipoDocumento(TipoDocumento Tipo) : EdicionCatalogo;

    public sealed record EditarTipoDocumento(TipoDocumento Tipo) : EdicionCatalogo;

    public sealed record GuardarRequisito(Requisito Requisito) : EdicionCatalogo;

    public sealed record QuitarRequisito(TipoTramite Tipo, string Documento) : EdicionCatalogo;
}

/// <summary>
/// Casos de uso de administración (portado de dominio/administracion/servicio.rs). Cada uno, una transacción con
/// el actor fijado (RLS y bitácora); las reglas viven en Catastro.Core.Administracion.
/// </summary>
public static class ServicioAdministracion
{
    private const string Usuario = "seguridad.usuario";
    private const string Rol = "seguridad.rol";

    public const int DiasAltas = 30;
    public const int DiasBitacora = 7;

    private static string Id(UsuarioId id) => id.Valor.ToString(CultureInfo.InvariantCulture);

    private static string Json(object detalle) => JsonSerializer.Serialize(detalle);

    public static async Task<Pagina<UsuarioResumen>> ListarUsuarios<TTx>(IAlmacen<TTx> a, Contexto ctx, FiltroUsuarios f, Paginacion p, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var r = await tx.ListarUsuariosAdmin(f, p, ct);
        await tx.Confirmar(ct);
        return r;
    }

    public static async Task<(UsuarioDetalle Detalle, bool? TieneLlaveFirma)> DetalleUsuario<TTx>(IAlmacen<TTx> a, Llavero llavero, Contexto ctx, UsuarioId id, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion, IRepoEmision
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(llavero);
        await using var tx = await a.Iniciar(ctx, ct);
        var r = await tx.DetalleUsuarioAdmin(id, ct) ?? throw new NoEncontrado("usuario");
        bool? llave = await tx.EsDirector(id, ct) ? await llavero.De(tx, id, ct) is not null : null;
        await tx.Confirmar(ct);
        return (r, llave);
    }

    /// <summary>RF-ADM-01: cambia el rol y cierra sus sesiones (los permisos viejos no sobreviven).</summary>
    public static async Task CambiarRol<TTx>(IAlmacen<TTx> a, Contexto ctx, UsuarioId id, string clave, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion, IRepoSesiones
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await a.Iniciar(ctx, ct);
        var o = await tx.ObjetivoAdmin(id, ct) ?? throw new NoEncontrado("usuario");
        var rol = await RolPorClave(tx, clave, ct);
        ReglasAdministracion.ValidarCambioRol(actor, o, rol.Clave, rol.Base);
        if (rol.Base != Catastro.Core.Rol.Administrador)
        {
            await NoDejarSinAdministrador(tx, id, "quitarle el rol", ct);
        }
        await tx.AsignarRolUsuario(id, rol.Clave, ct);
        await tx.RevocarSesionesDeUsuario(id, ct);
        await tx.RegistrarEventoBitacora("CAMBIAR_ROL", Usuario, Id(id), Json(new Dictionary<string, string> { ["rol_anterior"] = o.Rol, ["rol_nuevo"] = rol.Clave }), ct);
        await tx.Confirmar(ct);
    }

    /// <summary>#626: siempre queda al menos un Administrador activo.</summary>
    private static async Task NoDejarSinAdministrador<TTx>(TTx tx, UsuarioId id, string que, CancellationToken ct)
        where TTx : IRepoAdministracion
    {
        if (await tx.EsUltimoAdministrador(id, ct))
        {
            throw new Conflicto($"Es el único Administrador activo; antes de {que}, asigna el rol a otra cuenta");
        }
    }

    /// <summary>RF-ADM-01: bloqueo administrativo con motivo; cierra sus sesiones.</summary>
    public static async Task Bloquear<TTx>(IAlmacen<TTx> a, Contexto ctx, UsuarioId id, Motivo motivo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion, IRepoSesiones
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(motivo);
        var actor = ctx.ExigirActor();
        await using var tx = await a.Iniciar(ctx, ct);
        var o = await tx.ObjetivoAdmin(id, ct) ?? throw new NoEncontrado("usuario");
        ReglasAdministracion.ValidarBloqueo(actor, o);
        await NoDejarSinAdministrador(tx, id, "bloquearlo", ct);
        await tx.FijarBloqueoUsuario(id, true, ct);
        await tx.RevocarSesionesDeUsuario(id, ct);
        await tx.RegistrarEventoBitacora("BLOQUEAR", Usuario, Id(id), Json(new Dictionary<string, string> { ["motivo"] = motivo.Texto }), ct);
        await tx.Confirmar(ct);
    }

    /// <summary>MIG-5 (#237): baja lógica con motivo. Cierra sus sesiones, conserva su historial y, si es Gestor, sus casos vuelven al reparto (RF-CAS-06).</summary>
    public static async Task DarDeBaja<TTx>(IAlmacen<TTx> a, Contexto ctx, UsuarioId id, Motivo motivo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion, IRepoSesiones
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(motivo);
        var actor = ctx.ExigirActor();
        await using var tx = await a.Iniciar(ctx, ct);
        var o = await tx.ObjetivoAdmin(id, ct) ?? throw new NoEncontrado("usuario");
        ReglasAdministracion.ValidarBaja(actor, o);
        await NoDejarSinAdministrador(tx, id, "darlo de baja", ct);
        await tx.DarDeBajaUsuario(id, ct);
        await tx.RevocarSesionesDeUsuario(id, ct);
        await tx.CerrarSolicitudBaja(id, true, motivo.Texto, ct); // #914: si la persona había pedido su baja, queda atendida
        await tx.RegistrarEventoBitacora("BAJA", Usuario, Id(id), Json(new Dictionary<string, string> { ["motivo"] = motivo.Texto }), ct);
        await tx.Confirmar(ct);
    }

    /// <summary>MIG-5 (#237): edita el nombre y el celular. El cambio queda en la bitácora con los valores nuevos.</summary>
    public static async Task EditarDatos<TTx>(IAlmacen<TTx> a, Contexto ctx, UsuarioId id, NombreEditado? nombre, string? celular, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var o = await tx.ObjetivoAdmin(id, ct) ?? throw new NoEncontrado("usuario");
        ReglasAdministracion.ValidarEdicion(o, nombre is not null);
        if (!await tx.EditarDatosUsuario(id, nombre, celular, ct))
        {
            return; // #632: no cambió nada, no hay qué registrar
        }
        var detalle = new Dictionary<string, string>();
        if (nombre is not null)
        {
            detalle["nombre"] = string.Join(' ', new[] { nombre.Nombre, nombre.PrimerApellido, nombre.SegundoApellido }.Where(x => !string.IsNullOrEmpty(x)));
        }
        if (celular is not null)
        {
            detalle["celular"] = celular;
        }
        await tx.RegistrarEventoBitacora("EDITAR_DATOS", Usuario, Id(id), Json(detalle), ct);
        await tx.Confirmar(ct);
    }

    public static async Task Desbloquear<TTx>(IAlmacen<TTx> a, IReloj reloj, Contexto ctx, UsuarioId id, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(reloj);
        await using var tx = await a.Iniciar(ctx, ct);
        var o = await tx.ObjetivoAdmin(id, ct) ?? throw new NoEncontrado("usuario");
        ReglasAdministracion.ValidarDesbloqueo(o, reloj.Ahora());
        await tx.FijarBloqueoUsuario(id, false, ct);
        await tx.RegistrarEventoBitacora("DESBLOQUEAR", Usuario, Id(id), "{}", ct);
        await tx.Confirmar(ct);
    }

    /// <summary>#592: solicitudes de reactivación por decidir.</summary>
    /// <summary>#598: los correos y enlaces de una cuenta, para que el Administrador vea qué se le mandó y si los usó.</summary>
    public static async Task<(IReadOnlyList<CorreoEnviado> Correos, IReadOnlyList<EnlaceCuenta> Enlaces)> CorreosDeCuenta<TTx>(
        IAlmacen<TTx> a, Contexto ctx, UsuarioId id, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        _ = await tx.ObjetivoAdmin(id, ct) ?? throw new NoEncontrado("usuario");
        var correos = await tx.CorreosDeUsuario(id, 50, ct);
        var enlaces = await tx.EnlacesDeUsuario(id, 20, ct);
        await tx.Confirmar(ct);
        return (correos, enlaces);
    }

    public static async Task<IReadOnlyList<SolicitudReactivacion>> Reactivaciones<TTx>(IAlmacen<TTx> a, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        return await tx.ReactivacionesPendientes(ct);
    }

    /// <summary>
    /// #592: el Administrador aprueba o rechaza, con motivo, la solicitud de una cuenta dada de baja. Al aprobarla, la
    /// cuenta vuelve a su estado; en los dos casos se le avisa por correo.
    /// </summary>
    public static async Task DecidirReactivacion<TTx>(IAlmacen<TTx> a, string urlPublica, Contexto ctx, long solicitud, bool aprobar, Motivo motivo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(motivo);
        var actor = ctx.ExigirActor();
        await using var tx = await a.Iniciar(ctx, ct);
        var s = await tx.ReactivacionPendiente(solicitud, ct) ?? throw new NoEncontrado("solicitud");
        var bloqueada = false;
        if (aprobar)
        {
            var o = await tx.ObjetivoAdmin(s.Usuario, ct) ?? throw new NoEncontrado("usuario");
            ReglasAdministracion.ValidarReactivacion(actor, o);
            bloqueada = await tx.ReactivarUsuario(s.Usuario, ct);
        }
        await tx.CerrarReactivacion(s.Usuario, aprobar, motivo.Texto, ct);
        await tx.RegistrarEventoBitacora(aprobar ? "REACTIVAR" : "RECHAZAR_REACTIVACION", Usuario, Id(s.Usuario),
            Json(new Dictionary<string, string> { ["motivo"] = motivo.Texto, ["solicitud"] = s.Id.ToString(CultureInfo.InvariantCulture) }), ct);
        await tx.Encolar(Correos.ReactivacionDecidida(Correo.Nuevo(s.Correo), aprobar, motivo.Texto, $"{urlPublica.TrimEnd('/')}/ingreso", bloqueada), null, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>#914: solicitudes de baja por decidir.</summary>
    public static async Task<IReadOnlyList<SolicitudBaja>> SolicitudesBaja<TTx>(IAlmacen<TTx> a, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        return await tx.BajasPendientes(ct);
    }

    /// <summary>
    /// #914: el Administrador acepta o rechaza, con motivo, la solicitud de baja de un ciudadano o persona moral. Al
    /// aceptarla, la cuenta queda dada de baja (se puede reactivar) y se cierran sus sesiones; en los dos casos se le
    /// avisa por correo. Si para entonces tiene trámites abiertos, la baja no procede.
    /// </summary>
    public static async Task DecidirSolicitudBaja<TTx>(IAlmacen<TTx> a, Contexto ctx, long solicitud, bool aprobar, Motivo motivo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion, IRepoCuentas, IRepoSesiones, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(motivo);
        var actor = ctx.ExigirActor();
        await using var tx = await a.Iniciar(ctx, ct);
        var s = await tx.BajaPendiente(solicitud, ct) ?? throw new NoEncontrado("solicitud");
        if (aprobar)
        {
            var o = await tx.ObjetivoAdmin(s.Usuario, ct) ?? throw new NoEncontrado("usuario");
            ReglasAdministracion.ValidarBaja(actor, o);
            if (await tx.FoliosAbiertos(s.Usuario, ct) is { } folios)
            {
                throw new Conflicto($"Tiene trámites abiertos ({folios}); no se puede dar de baja hasta que terminen o se cancelen");
            }
            await tx.DarDeBajaUsuario(s.Usuario, ct);
            await tx.RevocarSesionesDeUsuario(s.Usuario, ct);
        }
        await tx.CerrarSolicitudBaja(s.Usuario, aprobar, motivo.Texto, ct);
        await tx.RegistrarEventoBitacora(aprobar ? "BAJA" : "RECHAZAR_BAJA", Usuario, Id(s.Usuario),
            Json(new Dictionary<string, string> { ["motivo"] = motivo.Texto, ["solicitud"] = s.Id.ToString(CultureInfo.InvariantCulture) }), ct);
        await tx.Encolar(Correos.BajaDecidida(Correo.Nuevo(s.Correo), aprobar, motivo.Texto), null, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>#592: el Administrador reactiva directo una cuenta dada de baja; cierra como aprobada la solicitud que hubiera.</summary>
    public static async Task Reactivar<TTx>(IAlmacen<TTx> a, string urlPublica, Contexto ctx, UsuarioId id, Motivo motivo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(motivo);
        var actor = ctx.ExigirActor();
        await using var tx = await a.Iniciar(ctx, ct);
        var o = await tx.ObjetivoAdmin(id, ct) ?? throw new NoEncontrado("usuario");
        ReglasAdministracion.ValidarReactivacion(actor, o);
        var bloqueada = await tx.ReactivarUsuario(id, ct);
        await tx.CerrarReactivacion(id, true, motivo.Texto, ct);
        await tx.RegistrarEventoBitacora("REACTIVAR", Usuario, Id(id), Json(new Dictionary<string, string> { ["motivo"] = motivo.Texto }), ct);
        await tx.Encolar(Correos.ReactivacionDecidida(Correo.Nuevo(await tx.CorreoDeUsuario(id, ct)), true, motivo.Texto, $"{urlPublica.TrimEnd('/')}/ingreso", bloqueada), null, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>#769: cierra todas las sesiones de una cuenta sin bloquearla; la persona puede volver a entrar.</summary>
    public static async Task CerrarSesiones<TTx>(IAlmacen<TTx> a, Contexto ctx, UsuarioId id, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion, IRepoSesiones
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await a.Iniciar(ctx, ct);
        var o = await tx.ObjetivoAdmin(id, ct) ?? throw new NoEncontrado("usuario");
        ReglasAdministracion.ValidarCierreSesiones(actor, o);
        await tx.RevocarSesionesDeUsuario(id, ct);
        await tx.RegistrarEventoBitacora("CERRAR_SESIONES", Usuario, Id(id), "{}", ct);
        await tx.Confirmar(ct);
    }

    /// <summary>RF-CTA-08: quita el segundo factor para que el personal lo vuelva a enrolar.</summary>
    public static async Task ReiniciarTotp<TTx>(IAlmacen<TTx> a, Contexto ctx, UsuarioId id, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion, IRepoSesiones
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var o = await tx.ObjetivoAdmin(id, ct) ?? throw new NoEncontrado("usuario");
        ReglasAdministracion.ValidarReinicioTotp(o);
        await tx.QuitarTotpUsuario(id, ct);
        await tx.RevocarSesionesDeUsuario(id, ct);
        await tx.RegistrarEventoBitacora("REINICIAR_TOTP", Usuario, Id(id), "{}", ct);
        await tx.Confirmar(ct);
    }

    /// <summary>RF-46: quita la e.firma registrada para que el personal la vuelva a enrolar.</summary>
    public static async Task ReiniciarEfirma<TTx>(IAlmacen<TTx> a, Contexto ctx, UsuarioId id, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion, IRepoSesiones
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var o = await tx.ObjetivoAdmin(id, ct) ?? throw new NoEncontrado("usuario");
        ReglasAdministracion.ValidarReinicioEfirma(o);
        await tx.QuitarEfirmaUsuario(id, ct);
        await tx.RevocarSesionesDeUsuario(id, ct);
        await tx.RegistrarEventoBitacora("REINICIAR_EFIRMA", Usuario, Id(id), "{}", ct);
        await tx.Confirmar(ct);
    }

    /// <summary>
    /// #703 (RF-43): la llave con la que un Director firma. La privada queda en un archivo de la carpeta de llaves del
    /// servidor y nunca entra a la base; aquí se registra la pública.
    /// </summary>
    public static async Task GenerarLlaveFirma<TTx>(IAlmacen<TTx> a, Llavero llavero, Contexto ctx, UsuarioId id, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion, IRepoEmision
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(llavero);
        await using var tx = await a.Iniciar(ctx, ct);
        // Deja la fila de la cuenta bloqueada: dos clics a la vez no generan dos llaves.
        var o = await tx.ObjetivoAdmin(id, ct) ?? throw new NoEncontrado("usuario");
        ReglasAdministracion.ValidarLlaveFirma(o, await tx.EsDirector(id, ct), await llavero.De(tx, id, ct) is not null);
        var llave = await llavero.Nueva(ct);
        var guardada = false;
        try
        {
            await tx.RegistrarLlaveFirma(id, llave.Kid, llave.ClavePublica, ct);
            await tx.RegistrarEventoBitacora("GENERAR_LLAVE_FIRMA", Usuario, Id(id), Json(new Dictionary<string, string> { ["kid"] = llave.Kid }), ct);
            await tx.Confirmar(ct);
            guardada = true;
        }
        finally
        {
            if (!guardada)
            {
                llavero.Borrar(llave.Kid);
            }
        }
    }

    /// <summary>RF-ADM-01: reemplaza los permisos de un rol. Aplica desde el siguiente request (los permisos se leen en cada uno).</summary>
    public static async Task FijarPermisos<TTx>(IAlmacen<TTx> a, Contexto ctx, string clave, IReadOnlyList<string> permisos, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var existentes = (await tx.PermisosExistentes(ct)).Select(p => p.Permiso).ToList();
        var rol = await RolPorClave(tx, clave, ct);
        var actuales = rol.Permisos.Select(p => p.Permiso).ToList();
        var (agregar, quitar) = ReglasAdministracion.CambioPermisos(rol.Base, rol.Sistema, permisos, actuales, existentes);
        if (agregar.Count == 0 && quitar.Count == 0)
        {
            return;
        }
        await tx.FijarPermisosRol(rol.Clave, agregar, quitar, ct);
        await tx.RegistrarEventoBitacora("PERMISOS_ROL", Rol, rol.Clave, Json(new Dictionary<string, IReadOnlyList<string>> { ["agregados"] = agregar, ["quitados"] = quitar }), ct);
        await tx.Confirmar(ct);
    }

    private static async Task<RolConPermisos> RolPorClave<TTx>(TTx tx, string clave, CancellationToken ct) where TTx : IRepoAdministracion
    {
        var c = (clave ?? "").Trim().ToUpperInvariant();
        return (await tx.RolesConPermisos(ct)).FirstOrDefault(r => r.Clave == c)
            ?? throw new Validacion("rol", $"No existe el rol {c}");
    }

    /// <summary>RF-ADM-01: crea un rol a partir de uno del personal, con sus permisos.</summary>
    public static async Task CrearRol<TTx>(IAlmacen<TTx> a, Contexto ctx, NuevoRol nuevo, IReadOnlyList<string> permisos, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(nuevo);
        await using var tx = await a.Iniciar(ctx, ct);
        var existentes = (await tx.PermisosExistentes(ct)).Select(p => p.Permiso).ToList();
        var (agregar, _) = ReglasAdministracion.CambioPermisos(nuevo.Base, false, permisos, [], existentes);
        if ((await tx.RolesConPermisos(ct)).Any(r => r.Clave == nuevo.Clave))
        {
            throw new Conflicto($"Ya existe el rol {nuevo.Clave}");
        }
        await tx.CrearRolNuevo(nuevo, ct);
        await tx.FijarPermisosRol(nuevo.Clave, agregar, [], ct);
        await tx.Confirmar(ct);
    }

    /// <summary>RF-ADM-01: borra un rol creado que ya no tiene cuentas.</summary>
    public static async Task BorrarRol<TTx>(IAlmacen<TTx> a, Contexto ctx, string clave, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var rol = await RolPorClave(tx, clave, ct);
        ReglasAdministracion.ValidarBajaRol(rol);
        await tx.BorrarRolCreado(rol.Clave, ct);
        await tx.Confirmar(ct);
    }

    public static async Task<IReadOnlyList<PermisoDescrito>> Permisos<TTx>(IAlmacen<TTx> a, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var p = await tx.PermisosExistentes(ct);
        await tx.Confirmar(ct);
        return p;
    }

    public static async Task<IReadOnlyList<RolConPermisos>> Roles<TTx>(IAlmacen<TTx> a, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoAdministracion
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var r = await tx.RolesConPermisos(ct);
        await tx.Confirmar(ct);
        return r;
    }

    public static async Task<Pagina<EventoBitacora>> Bitacora<TTx>(IAlmacen<TTx> a, Contexto ctx, FiltroBitacora f, Paginacion p, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoBitacora
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var r = await tx.ListarBitacora(f, p, ct);
        await tx.Confirmar(ct);
        return r;
    }

    public static async Task<VerificacionBitacora> VerificarBitacora<TTx>(IAlmacen<TTx> a, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoBitacora
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var r = await tx.VerificarBitacora(ct);
        await tx.Confirmar(ct);
        return r;
    }

    public static async Task<IReadOnlyList<string>> EntidadesBitacora<TTx>(IAlmacen<TTx> a, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoBitacora
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var r = await tx.EntidadesBitacora(ct);
        await tx.Confirmar(ct);
        return r;
    }

    public static async Task<Pagina<Solicitud>> Solicitudes<TTx>(IAlmacen<TTx> a, Contexto ctx, FiltroSolicitudes f, Paginacion p, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoBitacora
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var r = await tx.ListarSolicitudes(f, p, ct);
        await tx.Confirmar(ct);
        return r;
    }

    /// <summary>#768: intentos de inicio de sesión.</summary>
    public static async Task<Pagina<IntentoAcceso>> Accesos<TTx>(IAlmacen<TTx> a, Contexto ctx, FiltroAccesos f, Paginacion p, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoBitacora
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var r = await tx.ListarAccesos(f, p, ct);
        await tx.Confirmar(ct);
        return r;
    }

    /// <summary>
    /// #768: cuentas e IP con <see cref="ReglasAccesos.FallosSospechosos"/> fallos o más en la última hora, para que el
    /// Administrador vea las ráfagas y bloquee la cuenta si hace falta.
    /// </summary>
    public static async Task<IReadOnlyList<AccesoSospechoso>> AccesosSospechosos<TTx>(IAlmacen<TTx> a, IReloj reloj, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoBitacora
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(reloj);
        await using var tx = await a.Iniciar(ctx, ct);
        var r = await tx.AccesosSospechosos(reloj.Ahora().AddMinutes(-ReglasAccesos.MinutosVentana), ReglasAccesos.FallosSospechosos, ct);
        await tx.Confirmar(ct);
        return r;
    }

    public static async Task<Pagina<Tarifa>> Tarifas<TTx>(
        IAlmacen<TTx> a, Contexto ctx, TipoTramite? tipo, DateOnly? vigentesEn, string? concepto, Paginacion p, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTarifas
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var r = await tx.ListarTarifas(tipo, vigentesEn, concepto, p, ct);
        await tx.Confirmar(ct);
        return r;
    }

    /// <summary>#860: un renglón por concepto, con la versión que rige hoy y la siguiente programada.</summary>
    public static async Task<IReadOnlyList<ConceptoTarifa>> ConceptosTarifa<TTx>(IAlmacen<TTx> a, Contexto ctx, TipoTramite? tipo, DateOnly hoy, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTarifas
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var r = ConceptoTarifa.Agrupar(await tx.TodasLasTarifas(tipo, ct), hoy);
        await tx.Confirmar(ct);
        return r;
    }

    /// <summary>#860: corrige en su lugar una versión que todavía no entra en vigor; la anterior termina el día que esta empieza.</summary>
    public static async Task<Tarifa> EditarTarifa<TTx>(IAlmacen<TTx> a, Contexto ctx, long id, Dinero monto, DateOnly desde, DateOnly hoy, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTarifas
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var t = await tx.TarifaParaCambiar(id, ct) ?? throw new NoEncontrado("tarifa");
        ReglasTarifa.ValidarEdicion(t, await tx.TarifaAnterior(t, ct), monto, desde, hoy);
        await tx.EditarTarifa(t, monto, desde, ct);
        var editada = await tx.TarifaParaCambiar(id, ct) ?? throw new NoEncontrado("tarifa");
        await tx.Confirmar(ct);
        return editada;
    }

    public static async Task<IReadOnlyList<Tarifa>> TarifasVigentes<TTx>(IAlmacen<TTx> a, IReloj reloj, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTarifas
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(reloj);
        await using var tx = await a.Iniciar(ctx, ct);
        var r = await tx.TarifasVigentes(reloj.Hoy(), ct);
        await tx.Confirmar(ct);
        return r;
    }

    /// <summary>RF-ADM-01: publica una versión nueva; la anterior solo se cierra (el historial queda).</summary>
    public static async Task<Tarifa> PublicarTarifa<TTx>(IAlmacen<TTx> a, Contexto ctx, NuevaTarifa nueva, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTarifas
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(nueva);
        await using var tx = await a.Iniciar(ctx, ct);
        if (await tx.ConceptoRegistrado(nueva.TipoTramite, nueva.Concepto, ct) is { } registrado && registrado != nueva.Concepto)
        {
            nueva = nueva.ConConcepto(registrado);
        }
        var traslapadas = await tx.TarifasTraslapadas(nueva.TipoTramite, nueva.Concepto, nueva.Desde, ct);
        if (nueva.VersionACerrar(traslapadas) is { } id)
        {
            await tx.CerrarTarifa(id, nueva.Desde, ct);
        }
        var t = await tx.CrearTarifa(nueva, ct);
        await tx.Confirmar(ct);
        return t;
    }

    /// <summary>#625: cancela una versión que todavía no entra en vigor; la anterior vuelve a quedar como estaba.</summary>
    public static async Task CancelarTarifa<TTx>(IAlmacen<TTx> a, Contexto ctx, long id, DateOnly hoy, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTarifas
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var t = await tx.TarifaParaCambiar(id, ct) ?? throw new NoEncontrado("tarifa");
        if (t.Desde <= hoy)
        {
            throw new Conflicto("Esta versión ya entró en vigor y no se cancela; para dejar de cobrarla, ponle fecha de fin");
        }
        await tx.CancelarTarifa(t, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>
    /// #625: le pone fin a una versión sin fecha de fin; después de <paramref name="ultimoDia"/> el concepto deja de cobrarse.
    /// #860: solo con <paramref name="retirar"/>, la confirmación de que el concepto se retira.
    /// </summary>
    public static async Task CerrarTarifa<TTx>(IAlmacen<TTx> a, Contexto ctx, long id, DateOnly ultimoDia, bool retirar, DateOnly hoy, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTarifas
    {
        ArgumentNullException.ThrowIfNull(a);
        if (ultimoDia < hoy)
        {
            throw new Validacion("ultimo_dia", "El último día de cobro es de hoy en adelante");
        }
        var hasta = ultimoDia.AddDays(1); // daterange '[)'
        await using var tx = await a.Iniciar(ctx, ct);
        var t = await tx.TarifaParaCambiar(id, ct) ?? throw new NoEncontrado("tarifa");
        if (t.Hasta is not null)
        {
            throw new Conflicto("Esta versión ya tiene fecha de fin");
        }
        if (ultimoDia < t.Desde)
        {
            throw new Validacion("ultimo_dia", "El último día de cobro no puede ser antes del inicio de la vigencia");
        }
        // #860: la versión sin fin es la última de su concepto: sin relevo, el concepto se queda sin precio.
        ReglasTarifa.ValidarFin(t, ultimoDia, retirar);
        await tx.CerrarTarifa(t.Id, hasta, ct);
        await tx.Confirmar(ct);
    }

    public static async Task<IReadOnlyList<(Catalogo Catalogo, long Registros)>> Catalogos<TTx>(IAlmacen<TTx> a, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTarifas
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var r = await tx.CatalogosConConteo(ct);
        await tx.Confirmar(ct);
        return r;
    }

    public static async Task<TablaCatalogo> Catalogo<TTx>(IAlmacen<TTx> a, Contexto ctx, Catalogo c, Paginacion p, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTarifas
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var tx = await a.Iniciar(ctx, ct);
        var r = await tx.FilasCatalogo(c, p, ct);
        await tx.Confirmar(ct);
        return r;
    }

    public static async Task<ResumenPanelDatos> Panel<TTx>(IAlmacen<TTx> a, Contexto ctx, BloquesPanel bloques, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoPanel
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(bloques);
        await using var tx = await a.Iniciar(ctx, ct);
        (IReadOnlyList<ConteoRolEstado>, IReadOnlyList<ConteoDia>)? usuarios = bloques.Usuarios
            ? (await tx.UsuariosPorRolEstado(ct), await tx.AltasPorDia(DiasAltas, ct))
            : null;
        ResumenSolicitudes? solicitudes = null;
        IReadOnlyList<ConteoEntidad>? bitacora = null;
        if (bloques.Actividad)
        {
            solicitudes = await tx.Solicitudes24h(ct);
            bitacora = await tx.EventosPorEntidad(DiasBitacora, ct);
        }
        await tx.Confirmar(ct);
        return new ResumenPanelDatos(usuarios, solicitudes, bitacora);
    }

    public static async Task EditarCatalogo<TTx>(IAlmacen<TTx> a, IReloj reloj, Contexto ctx, EdicionCatalogo e, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCatalogos
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(reloj);
        await using var tx = await a.Iniciar(ctx, ct);
        var tipo = e switch
        {
            EdicionCatalogo.CrearTipoDocumento c => c.Tipo,
            EdicionCatalogo.EditarTipoDocumento ed => ed.Tipo,
            _ => null,
        };
        if (tipo is not null && await tx.NombreDeDocumentoUsado(tipo, ct))
        {
            throw new Validacion("nombre", "Ya hay un tipo de documento con ese nombre");
        }
        var (hecho, siNo) = e switch
        {
            EdicionCatalogo.AgregarDia d => (await tx.AgregarDiaInhabil(d.Dia, ct), (ErrorDominio)new Conflicto("Esa fecha ya es inhábil")),
            EdicionCatalogo.QuitarDia q => await QuitarDia(tx, reloj, q.Fecha, ct),
            EdicionCatalogo.CrearTipoDocumento c => (await tx.CrearTipoDocumento(c.Tipo, ct), new Conflicto($"Ya existe el tipo de documento {c.Tipo.Clave}")),
            EdicionCatalogo.EditarTipoDocumento ed => (await tx.EditarTipoDocumento(ed.Tipo, ct), new NoEncontrado("tipo de documento")),
            EdicionCatalogo.GuardarRequisito g => (await tx.GuardarRequisitoTramite(g.Requisito, ct), new Validacion("documento", "Ese documento no existe o lo consulta el sistema")),
            EdicionCatalogo.QuitarRequisito qr => (await tx.QuitarRequisitoTramite(qr.Tipo, qr.Documento, ct), new NoEncontrado("requisito")),
            _ => throw new ArgumentOutOfRangeException(nameof(e)),
        };
        if (!hecho)
        {
            throw siNo;
        }
        await tx.Confirmar(ct);
    }

    /// <summary>
    /// #929: agrega cada día de lunes a viernes del periodo que no estaba, en una sola transacción y con un evento
    /// de bitácora con el rango y los días agregados. El trigger de plazos recorre las fechas límite como con un día suelto.
    /// </summary>
    public static async Task<IReadOnlyList<DateOnly>> RegistrarPeriodoInhabil<TTx>(IAlmacen<TTx> a, IReloj reloj, Contexto ctx, PeriodoInhabil p, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCatalogos, IRepoAdministracion
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(reloj);
        ArgumentNullException.ThrowIfNull(p);
        await using var tx = await a.Iniciar(ctx, ct);
        var nuevos = await tx.AgregarDiasInhabiles(p.Dias, ct);
        if (nuevos.Count == 0)
        {
            throw new Validacion("desde", "Todos los días hábiles de ese periodo ya son inhábiles");
        }
        var fmt = (DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        await tx.RegistrarEventoBitacora(
            "AGREGAR_PERIODO",
            "catalogo.dia_inhabil",
            $"{fmt(p.Desde)}..{fmt(p.Hasta)}",
            Json(new { desde = fmt(p.Desde), hasta = fmt(p.Hasta), motivo = p.Motivo, dias = nuevos.Select(fmt).ToArray() }),
            ct);
        await tx.Confirmar(ct);
        return nuevos;
    }

    private static async Task<(bool, ErrorDominio)> QuitarDia<TTx>(TTx tx, IReloj reloj, DateOnly fecha, CancellationToken ct) where TTx : IRepoCatalogos
    {
        ReglasCatalogos.PuedeQuitarDia(fecha, reloj.Hoy());
        return (await tx.QuitarDiaInhabil(fecha, ct), new NoEncontrado("día inhábil"));
    }
}
