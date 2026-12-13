using System.Text.Json;
using Catastro.Core;
using Catastro.Core.Administracion;
using Catastro.Core.Cuentas;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary>
/// Repos de administración (RF-ADM) sobre la transacción: usuarios, roles, bitácora, registro de solicitudes,
/// tarifas, catálogos y panel. Los usuarios se leen de <c>seguridad.v_usuario_admin</c> (sin hash ni secreto TOTP).
/// Portado de infra/postgres/administracion.rs.
/// </summary>
public sealed partial class PgTx : IRepoAdministracion, IRepoBitacora, IRepoTarifas, IRepoPanel
{
    private class FilaAdmUsuario
    {
        public long UsuarioId { get; init; }
        public string Nombre { get; init; } = "";
        public string Correo { get; init; } = "";
        public string Rol { get; init; } = "";
        public string RolNombre { get; init; } = "";
        public string Estado { get; init; } = "";
        public bool TieneTotp { get; init; }
        public bool TieneEfirma { get; init; }
        public DateTime? UltimoAcceso { get; init; }
        public DateTime CreadoEn { get; init; }

        public UsuarioResumen Resumen() => new(
            new UsuarioId(UsuarioId), Nombre, Correo, Rol, RolNombre, EnumBd.Parse<EstadoCuenta>(Estado), TieneTotp, TieneEfirma,
            UltimoAcceso is { } u ? Utc(u) : null, Utc(CreadoEn));
    }

    private sealed class FilaAdmDetalle : FilaAdmUsuario
    {
        public bool CorreoVerificado { get; init; }
        public bool CelularVerificado { get; init; }
        public short IntentosFallidos { get; init; }
        public DateTime? BloqueadoHasta { get; init; }
        public long SesionesActivas { get; init; }
        public DateTime? EliminadaEn { get; init; }
        public string[] Permisos { get; init; } = [];
        public string? Celular { get; init; }
        public DateTime? InvitacionVence { get; init; }
    }

    private sealed class FilaAdmObjetivo
    {
        public long UsuarioId { get; init; }
        public string Rol { get; init; } = "";
        public string Estado { get; init; } = "";
        public DateTime? BloqueadoHasta { get; init; }
        public bool TieneTotp { get; init; }
        public bool TieneEfirma { get; init; }
        public bool TieneNotaria { get; init; }
        public bool EsMoral { get; init; }
        public bool Eliminada { get; init; }
    }

    private sealed class FilaAdmRol
    {
        public long RolId { get; init; }
        public string Clave { get; init; } = "";
        public string Base { get; init; } = "";
        public string Nombre { get; init; } = "";
        public string? Descripcion { get; init; }
        public long Usuarios { get; init; }
    }

    private sealed class FilaAdmRolPermiso
    {
        public long RolId { get; init; }
        public string Permiso { get; init; } = "";
        public string Descripcion { get; init; } = "";
    }

    private const string FiltroAdmUsuarios =
        """
         WHERE (@q::text IS NULL OR strpos(lower(v.nombre || ' ' || v.correo), lower(@q)) > 0)
           AND (@rol::text IS NULL OR v.rol = @rol) AND (@estado::text IS NULL OR v.estado = @estado)
        """;

    public async Task<Pagina<UsuarioResumen>> ListarUsuariosAdmin(FiltroUsuarios filtro, Paginacion pag, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filtro);
        var args = new
        {
            q = filtro.Q?.Trim() is { Length: > 0 } q ? q : null,
            rol = filtro.Rol,
            estado = filtro.Estado is { } e ? EnumBd.Texto(e) : null,
            limite = pag.Limite,
            desplazamiento = pag.Desplazamiento,
        };
        // strpos en lugar de LIKE: lo que escriba el administrador no se interpreta como patrón.
        var total = await Conexion.ExecuteScalarAsync<long>(Cmd(
            "SELECT count(*) FROM seguridad.v_usuario_admin v" + FiltroAdmUsuarios, args, ct));
        var filas = await Conexion.QueryAsync<FilaAdmUsuario>(Cmd(
            """
            SELECT v.usuario_id, v.nombre, v.correo, v.rol, v.rol_nombre, v.estado, v.tiene_totp, v.tiene_efirma,
                   v.ultimo_acceso, v.creado_en
              FROM seguridad.v_usuario_admin v
            """ + FiltroAdmUsuarios +
            """

             ORDER BY v.creado_en DESC, v.usuario_id DESC
             LIMIT @limite OFFSET @desplazamiento
            """,
            args,
            ct));
        return new Pagina<UsuarioResumen>([.. filas.Select(f => f.Resumen())], total);
    }

    public async Task<UsuarioDetalle?> DetalleUsuarioAdmin(UsuarioId id, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaAdmDetalle>(Cmd(
            """
            SELECT v.usuario_id, v.nombre, v.correo, v.rol, v.rol_nombre, v.estado, v.tiene_totp, v.tiene_efirma,
                   v.ultimo_acceso, v.creado_en, v.correo_verificado,
                   v.celular_verificado, v.intentos_fallidos,
                   v.bloqueado_hasta, v.eliminada_en,
                   (SELECT count(*) FROM seguridad.sesion s
                     WHERE s.usuario_id = v.usuario_id AND s.revocada_en IS NULL AND s.expira > now()
                       AND s.ultimo_uso > now() - interval '30 minutes') AS sesiones_activas,
                   ARRAY(SELECT rp.permiso FROM seguridad.rol_permiso rp JOIN seguridad.rol r USING (rol_id)
                          WHERE r.clave = v.rol ORDER BY rp.permiso) AS permisos,
                   u.celular,
                   -- #869: personal invitado que nunca ha entrado ni usado su enlace: cuándo vence el último.
                   CASE WHEN v.ultimo_acceso IS NULL AND v.estado = 'activo'
                             AND (SELECT r.base FROM seguridad.rol r WHERE r.clave = v.rol) IN ('GES', 'DIR', 'ADM')
                             AND EXISTS (SELECT 1 FROM seguridad.token_un_uso t
                                          WHERE t.usuario_id = v.usuario_id AND t.proposito = 'recuperar_password')
                             AND NOT EXISTS (SELECT 1 FROM seguridad.token_un_uso t
                                              WHERE t.usuario_id = v.usuario_id AND t.proposito = 'recuperar_password' AND t.usado_en IS NOT NULL)
                        THEN (SELECT max(t.expira) FROM seguridad.token_un_uso t
                               WHERE t.usuario_id = v.usuario_id AND t.proposito = 'recuperar_password' AND t.anulado_en IS NULL)
                   END AS invitacion_vence
              FROM seguridad.v_usuario_admin v JOIN seguridad.usuario u USING (usuario_id) WHERE v.usuario_id = @id
            """,
            new { id = id.Valor },
            ct));
        return f is null ? null : new UsuarioDetalle(
            f.Resumen(), f.CorreoVerificado, f.CelularVerificado, f.IntentosFallidos,
            f.BloqueadoHasta is { } b ? Utc(b) : null, f.SesionesActivas, f.Permisos, f.EliminadaEn is { } e ? Utc(e) : null,
            f.Celular, f.InvitacionVence is { } iv ? Utc(iv) : null);
    }

    public Task<bool> EsDirector(UsuarioId id, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT EXISTS (SELECT 1 FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id) WHERE u.usuario_id = @id AND r.base = 'DIR')",
            new { id = id.Valor },
            ct));

    public Task RegistrarLlaveFirma(UsuarioId titular, string kid, byte[] clavePublica, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO seguridad.llave_firma (kid, clave_publica, huella_sha256, titular_id, vigencia)
            VALUES (@kid, @clavePublica, sha256(@clavePublica), @titular, tstzrange(now() - interval '1 minute', now() + interval '2 years'))
            """,
            new { kid, clavePublica, titular = titular.Valor },
            ct));

    public async Task<bool> EsUltimoAdministrador(UsuarioId id, CancellationToken ct = default)
    {
        await Conexion.ExecuteAsync(Cmd("SELECT pg_advisory_xact_lock(hashtext('seguridad.administradores'))", null, ct));
        return await Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            WITH activos AS (
                SELECT u.usuario_id FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
                 WHERE r.base = 'ADM' AND u.estado = 'verificada')
            SELECT EXISTS (SELECT 1 FROM activos WHERE usuario_id = @id)
               AND NOT EXISTS (SELECT 1 FROM activos WHERE usuario_id <> @id)
            """,
            new { id = id.Valor },
            ct));
    }

    public async Task<Objetivo?> ObjetivoAdmin(UsuarioId id, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaAdmObjetivo>(Cmd(
            """
            SELECT u.usuario_id, r.clave::text AS rol, u.estado::text AS estado, u.bloqueado_hasta,
                   u.totp_secreto_cifrado IS NOT NULL AS tiene_totp,
                   EXISTS (SELECT 1 FROM seguridad.efirma_personal e WHERE e.usuario_id = u.usuario_id) AS tiene_efirma,
                   u.notaria_id IS NOT NULL AS tiene_notaria,
                   p.tipo_persona = 'moral' AS es_moral, u.eliminada_en IS NOT NULL AS eliminada
              FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id) JOIN padron.persona p USING (persona_id)
             WHERE u.usuario_id = @id
               FOR UPDATE OF u
            """,
            new { id = id.Valor },
            ct));
        return f is null ? null : new Objetivo(
            new UsuarioId(f.UsuarioId), f.Rol, EnumBd.Parse<EstadoUsuario>(f.Estado),
            f.BloqueadoHasta is { } b ? Utc(b) : null, f.TieneTotp, f.TieneEfirma, f.TieneNotaria, f.EsMoral, f.Eliminada);
    }

    public Task AsignarRolUsuario(UsuarioId id, string clave, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            UPDATE seguridad.usuario SET rol_id = (SELECT rol_id FROM seguridad.rol WHERE clave = @clave)
             WHERE usuario_id = @id
            """,
            new { id = id.Valor, clave },
            ct));

    public Task DarDeBajaUsuario(UsuarioId id, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            "UPDATE seguridad.usuario SET estado = 'baja', bloqueado_hasta = NULL, bloqueada_antes_de_baja = (estado = 'bloqueada') WHERE usuario_id = @id",
            new { id = id.Valor },
            ct));

    public async Task<bool> EditarDatosUsuario(UsuarioId id, NombreEditado? nombre, string? celular, CancellationToken ct = default)
    {
        var cambios = 0;
        if (nombre is not null)
        {
            cambios += await Conexion.ExecuteAsync(Cmd(
                """
                UPDATE padron.persona p
                   SET nombres = @n, apellido_paterno = @p, apellido_materno = @m
                  FROM seguridad.usuario u
                 WHERE u.usuario_id = @id AND p.persona_id = u.persona_id
                   AND (p.nombres, p.apellido_paterno, p.apellido_materno) IS DISTINCT FROM (@n, @p, @m)
                """,
                new { id = id.Valor, n = nombre.Nombre, p = nombre.PrimerApellido, m = nombre.SegundoApellido },
                ct));
        }
        if (celular is not null)
        {
            cambios += await Conexion.ExecuteAsync(Cmd(
                """
                UPDATE seguridad.usuario SET celular = @celular, celular_verificado_en = NULL
                 WHERE usuario_id = @id AND celular IS DISTINCT FROM @celular
                """,
                new { id = id.Valor, celular },
                ct));
        }
        return cambios > 0;
    }

    public Task FijarBloqueoUsuario(UsuarioId id, bool bloquear, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            UPDATE seguridad.usuario
               SET estado = CASE WHEN @bloquear THEN 'bloqueada'
                                 WHEN correo_verificado_en IS NOT NULL THEN 'verificada'
                                 ELSE 'pendiente' END::catalogo.estado_usuario,
                   intentos_fallidos = CASE WHEN @bloquear THEN intentos_fallidos ELSE 0 END,
                   bloqueado_hasta = CASE WHEN @bloquear THEN bloqueado_hasta END
             WHERE usuario_id = @id
            """,
            new { id = id.Valor, bloquear },
            ct));

    public Task<bool> ReactivarUsuario(UsuarioId id, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            UPDATE seguridad.usuario
               SET estado = CASE WHEN bloqueada_antes_de_baja THEN 'bloqueada'
                                 WHEN correo_verificado_en IS NOT NULL THEN 'verificada'
                                 ELSE 'pendiente' END::catalogo.estado_usuario,
                   intentos_fallidos = 0, bloqueado_hasta = NULL, bloqueada_antes_de_baja = false
             WHERE usuario_id = @id AND estado = 'baja'
            RETURNING estado = 'bloqueada'
            """,
            new { id = id.Valor },
            ct));

    private sealed class FilaReactivacion
    {
        public long SolicitudId { get; init; }
        public long UsuarioId { get; init; }
        public string Nombre { get; init; } = "";
        public string Correo { get; init; } = "";
        public string Rol { get; init; } = "";
        public string Motivo { get; init; } = "";
        public DateTime PedidaEn { get; init; }

        public SolicitudReactivacion Dominio() => new(SolicitudId, new UsuarioId(UsuarioId), Nombre, Correo, Rol, Motivo, Utc(PedidaEn));
    }

    private const string SelectReactivacion =
        """
        SELECT s.solicitud_id, s.usuario_id, v.nombre, v.correo, v.rol, s.motivo, s.pedida_en
          FROM seguridad.solicitud_reactivacion s
          JOIN seguridad.v_usuario_admin v USING (usuario_id)
        """;

    public async Task<IReadOnlyList<SolicitudReactivacion>> ReactivacionesPendientes(CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaReactivacion>(Cmd(
            SelectReactivacion + " WHERE s.estado = 'pendiente' ORDER BY s.pedida_en, s.solicitud_id", null, ct)))
            .Select(f => f.Dominio())];

    // #598: se lee de la cola solo el asunto (el cuerpo lleva enlaces y códigos). El correo se busca por la dirección
    // actual de la cuenta; si la cambió, los correos a la anterior no salen aquí.
    public async Task<IReadOnlyList<CorreoEnviado>> CorreosDeUsuario(UsuarioId id, int limite, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaCorreo>(Cmd(
            """
            SELECT c.trabajo_id AS id, c.payload->>'asunto' AS asunto, c.ejecutar_en AS enviado_en, v.estado,
                   c.terminado_en, c.ultimo_error AS error
              FROM auditoria.cola_trabajo c
              JOIN auditoria.v_trabajo v USING (trabajo_id)
             WHERE c.tipo = 'enviar_correo'
               AND lower(c.payload->>'para') = (SELECT lower(u.correo::text) FROM seguridad.usuario u WHERE u.usuario_id = @id)
             ORDER BY c.trabajo_id DESC
             LIMIT @limite
            """,
            new { id = id.Valor, limite },
            ct))).Select(f => f.Dominio())];

    public async Task<IReadOnlyList<EnlaceCuenta>> EnlacesDeUsuario(UsuarioId id, int limite, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaEnlace>(Cmd(
            // #772: un enlace anulado por otro más nuevo sale como vencido desde que se anuló.
            "SELECT proposito, least(expira, anulado_en) AS expira, usado_en FROM seguridad.token_un_uso WHERE usuario_id = @id ORDER BY expira DESC LIMIT @limite",
            new { id = id.Valor, limite },
            ct))).Select(f => f.Dominio())];

    private sealed class FilaCorreo
    {
        public long Id { get; init; }
        public string Asunto { get; init; } = "";
        public DateTime EnviadoEn { get; init; }
        public string Estado { get; init; } = "";
        public DateTime? TerminadoEn { get; init; }
        public string? Error { get; init; }

        public CorreoEnviado Dominio() => new(Id, Asunto, Utc(EnviadoEn), Estado, TerminadoEn is { } t ? Utc(t) : null, Error);
    }

    private sealed class FilaEnlace
    {
        public string Proposito { get; init; } = "";
        public DateTime Expira { get; init; }
        public DateTime? UsadoEn { get; init; }

        public EnlaceCuenta Dominio() => new(Proposito, Utc(Expira), UsadoEn is { } u ? Utc(u) : null);
    }

    public async Task<SolicitudReactivacion?> ReactivacionPendiente(long id, CancellationToken ct = default)
    {
        // Primero se bloquea la solicitud (la vista no admite FOR UPDATE) y luego se lee con sus datos.
        var hay = await Conexion.ExecuteScalarAsync<long?>(Cmd(
            "SELECT solicitud_id FROM seguridad.solicitud_reactivacion WHERE solicitud_id = @id AND estado = 'pendiente' FOR UPDATE",
            new { id },
            ct));
        if (hay is null)
        {
            return null;
        }
        var f = await Conexion.QuerySingleAsync<FilaReactivacion>(Cmd(SelectReactivacion + " WHERE s.solicitud_id = @id", new { id }, ct));
        return f.Dominio();
    }

    public Task CerrarReactivacion(UsuarioId usuario, bool aprobada, string motivo, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            UPDATE seguridad.solicitud_reactivacion
               SET estado = CASE WHEN @aprobada THEN 'aprobada' ELSE 'rechazada' END,
                   decidida_por = seguridad.usuario_actual(), decidida_en = now(), motivo_decision = @motivo
             WHERE usuario_id = @u AND estado = 'pendiente'
            """,
            new { u = usuario.Valor, aprobada, motivo },
            ct));

    private sealed class FilaBaja
    {
        public long SolicitudId { get; init; }
        public long UsuarioId { get; init; }
        public string Nombre { get; init; } = "";
        public string Correo { get; init; } = "";
        public string Rol { get; init; } = "";
        public string Motivo { get; init; } = "";
        public DateTime PedidaEn { get; init; }

        public SolicitudBaja Dominio() => new(SolicitudId, new UsuarioId(UsuarioId), Nombre, Correo, Rol, Motivo, Utc(PedidaEn));
    }

    private const string SelectBaja =
        """
        SELECT s.solicitud_id, s.usuario_id, v.nombre, v.correo, v.rol, s.motivo, s.pedida_en
          FROM seguridad.solicitud_baja s
          JOIN seguridad.v_usuario_admin v USING (usuario_id)
        """;

    public async Task<IReadOnlyList<SolicitudBaja>> BajasPendientes(CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaBaja>(Cmd(
            SelectBaja + " WHERE s.estado = 'pendiente' ORDER BY s.pedida_en, s.solicitud_id", null, ct)))
            .Select(f => f.Dominio())];

    public async Task<SolicitudBaja?> BajaPendiente(long id, CancellationToken ct = default)
    {
        // Primero se bloquea la solicitud (la vista no admite FOR UPDATE) y luego se lee con sus datos.
        var hay = await Conexion.ExecuteScalarAsync<long?>(Cmd(
            "SELECT solicitud_id FROM seguridad.solicitud_baja WHERE solicitud_id = @id AND estado = 'pendiente' FOR UPDATE",
            new { id },
            ct));
        if (hay is null)
        {
            return null;
        }
        var f = await Conexion.QuerySingleAsync<FilaBaja>(Cmd(SelectBaja + " WHERE s.solicitud_id = @id", new { id }, ct));
        return f.Dominio();
    }

    public Task CerrarSolicitudBaja(UsuarioId usuario, bool aprobada, string motivo, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            UPDATE seguridad.solicitud_baja
               SET estado = CASE WHEN @aprobada THEN 'aprobada' ELSE 'rechazada' END,
                   decidida_por = seguridad.usuario_actual(), decidida_en = now(), motivo_decision = @motivo
             WHERE usuario_id = @u AND estado = 'pendiente'
            """,
            new { u = usuario.Valor, aprobada, motivo },
            ct));

    public Task<string> CorreoDeUsuario(UsuarioId id, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string>(Cmd(
            "SELECT correo::text FROM seguridad.usuario WHERE usuario_id = @id", new { id = id.Valor }, ct))!;

    public Task QuitarTotpUsuario(UsuarioId id, CancellationToken ct = default) =>
        // RF-CTA-15 (#889): sus códigos de recuperación se van con la app autenticadora.
        Conexion.ExecuteAsync(Cmd(
            """
            DELETE FROM seguridad.codigo_recuperacion WHERE usuario_id = @id;
            UPDATE seguridad.usuario SET totp_secreto_cifrado = NULL, totp_ultimo_paso = NULL WHERE usuario_id = @id;
            """, new { id = id.Valor }, ct));

    public Task QuitarEfirmaUsuario(UsuarioId id, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            "DELETE FROM seguridad.efirma_personal WHERE usuario_id = @id", new { id = id.Valor }, ct));

    public async Task<IReadOnlyList<RolConPermisos>> RolesConPermisos(CancellationToken ct = default)
    {
        var roles = await Conexion.QueryAsync<FilaAdmRol>(Cmd(
            """
            SELECT r.rol_id, r.clave::text AS clave, r.base::text AS base, r.nombre, r.descripcion,
                   (SELECT count(*) FROM seguridad.usuario u WHERE u.rol_id = r.rol_id) AS usuarios
              FROM seguridad.rol r ORDER BY r.rol_id
            """,
            null,
            ct));
        var permisos = (await Conexion.QueryAsync<FilaAdmRolPermiso>(Cmd(
            """
            SELECT rp.rol_id, p.permiso, p.descripcion
              FROM seguridad.rol_permiso rp JOIN seguridad.permiso p USING (permiso)
             ORDER BY rp.rol_id, p.permiso
            """,
            null,
            ct))).ToList();
        return [.. roles.Select(r => new RolConPermisos(
            r.Clave, EnumBd.Parse<Rol>(r.Base), r.Nombre, r.Descripcion,
            [.. permisos.Where(p => p.RolId == r.RolId).Select(p => new PermisoDescrito(p.Permiso, p.Descripcion))],
            r.Usuarios))];
    }

    public async Task<IReadOnlyList<PermisoDescrito>> PermisosExistentes(CancellationToken ct = default) =>
        [.. await Conexion.QueryAsync<PermisoDescrito>(Cmd(
            "SELECT permiso, descripcion FROM seguridad.permiso ORDER BY permiso", null, ct))];

    public Task CrearRolNuevo(NuevoRol r, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(r);
        return Conexion.ExecuteAsync(Cmd(
            "INSERT INTO seguridad.rol (clave, base, nombre, descripcion) VALUES (@clave, @base, @nombre, @descripcion)",
            new { clave = r.Clave, @base = r.Base.Clave(), nombre = r.Nombre, descripcion = r.Descripcion },
            ct));
    }

    public Task BorrarRolCreado(string clave, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            WITH r AS (SELECT rol_id FROM seguridad.rol WHERE clave = @clave),
                 p AS (DELETE FROM seguridad.rol_permiso WHERE rol_id IN (SELECT rol_id FROM r))
            DELETE FROM seguridad.rol WHERE rol_id IN (SELECT rol_id FROM r)
            """,
            new { clave },
            ct));

    public async Task FijarPermisosRol(string clave, IReadOnlyList<string> agregar, IReadOnlyList<string> quitar, CancellationToken ct = default)
    {
        await Conexion.ExecuteAsync(Cmd(
            """
            DELETE FROM seguridad.rol_permiso
             WHERE rol_id = (SELECT rol_id FROM seguridad.rol WHERE clave = @clave) AND permiso = ANY(@quitar)
            """,
            new { clave, quitar = quitar.ToArray() },
            ct));
        await Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO seguridad.rol_permiso (rol_id, permiso)
            SELECT rol_id, unnest(@agregar::text[]) FROM seguridad.rol WHERE clave = @clave
            """,
            new { clave, agregar = agregar.ToArray() },
            ct));
    }

    public Task RegistrarEventoBitacora(string accion, string entidad, string entidadId, string detalle, CancellationToken ct = default) =>
        // El hash lo calcula el trigger de la cadena; '\x00' solo llena el NOT NULL.
        Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO auditoria.bitacora (usuario_id, request_id, accion, entidad, entidad_id, valor_nuevo, hash)
            VALUES (nullif(current_setting('app.usuario_id', true), '')::bigint,
                    nullif(current_setting('app.request_id', true), '')::uuid,
                    @accion, @entidad, @entidadId, @detalle::jsonb, '\x00'::bytea)
            """,
            new { accion, entidad, entidadId, detalle },
            ct));

    // -----------------------------------------------------------------
    // Bitácora y registro de solicitudes
    // -----------------------------------------------------------------

    private sealed class FilaAdmBitacora
    {
        public long BitacoraId { get; init; }
        public DateTime FechaHora { get; init; }
        public long? UsuarioId { get; init; }
        public string? UsuarioCorreo { get; init; }
        public string Accion { get; init; } = "";
        public string Entidad { get; init; } = "";
        public string EntidadId { get; init; } = "";
        public Guid? RequestId { get; init; }
        public string? ValorAnterior { get; init; }
        public string? ValorNuevo { get; init; }
    }

    private sealed class FilaAdmSolicitud
    {
        public Guid RegistroId { get; init; }
        public Guid RequestId { get; init; }
        public string Metodo { get; init; } = "";
        public string Ruta { get; init; } = "";
        public short Estado { get; init; }
        public int DuracionMs { get; init; }
        public long? UsuarioId { get; init; }
        public string? UsuarioCorreo { get; init; }
        public string? Rol { get; init; }
        public DateTime OcurridoEn { get; init; }
    }

    private static JsonElement? Jsonb(string? texto) => texto is null ? null : JsonElement.Parse(texto);

    private const string FiltroAdmBitacora =
        """
         WHERE (@entidad::text IS NULL OR b.entidad = @entidad) AND (@accion::text IS NULL OR b.accion = @accion)
           AND (@usuario::bigint IS NULL OR b.usuario_id = @usuario)
           AND (@desde::date IS NULL OR b.fecha_hora >= @desde::date::timestamp AT TIME ZONE 'America/Mexico_City')
           AND (@hasta::date IS NULL OR b.fecha_hora < (@hasta::date + 1)::timestamp AT TIME ZONE 'America/Mexico_City')
           AND (@entidadId::text IS NULL OR b.entidad_id = @entidadId)
        """;

    public async Task<Pagina<EventoBitacora>> ListarBitacora(FiltroBitacora filtro, Paginacion pag, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filtro);
        var args = new
        {
            entidad = filtro.Entidad,
            accion = filtro.Accion,
            usuario = filtro.Usuario?.Valor,
            desde = filtro.Desde,
            hasta = filtro.Hasta,
            entidadId = filtro.EntidadId,
            limite = pag.Limite,
            desplazamiento = pag.Desplazamiento,
        };
        var total = await Conexion.ExecuteScalarAsync<long>(Cmd("SELECT count(*) FROM auditoria.bitacora b" + FiltroAdmBitacora, args, ct));
        var filas = await Conexion.QueryAsync<FilaAdmBitacora>(Cmd(
            """
            SELECT b.bitacora_id, b.fecha_hora, b.usuario_id, u.correo::text AS usuario_correo, b.accion,
                   b.entidad, b.entidad_id, b.request_id, b.valor_anterior::text AS valor_anterior, b.valor_nuevo::text AS valor_nuevo
              FROM auditoria.bitacora b LEFT JOIN seguridad.usuario u ON u.usuario_id = b.usuario_id
            """ + FiltroAdmBitacora +
            """

             ORDER BY b.bitacora_id DESC
             LIMIT @limite OFFSET @desplazamiento
            """,
            args,
            ct));
        return new Pagina<EventoBitacora>(
            [.. filas.Select(b => new EventoBitacora(
                b.BitacoraId, Utc(b.FechaHora), b.UsuarioId is { } u ? new UsuarioId(u) : null, b.UsuarioCorreo,
                b.Accion, b.Entidad, b.EntidadId, b.RequestId, Jsonb(b.ValorAnterior), Jsonb(b.ValorNuevo)))],
            total);
    }

    public async Task<IReadOnlyList<string>> EntidadesBitacora(CancellationToken ct = default) =>
        [.. await Conexion.QueryAsync<string>(Cmd("SELECT DISTINCT entidad FROM auditoria.bitacora ORDER BY entidad", null, ct))];

    private sealed class FilaAdmVerificacion
    {
        public long Total { get; init; }
        public long Rotos { get; init; }
        public long? PrimerRoto { get; init; }
    }

    public async Task<VerificacionBitacora> VerificarBitacora(CancellationToken ct = default)
    {
        var v = await Conexion.QuerySingleAsync<FilaAdmVerificacion>(Cmd(
            "SELECT total, rotos, primer_roto FROM auditoria.verificar_bitacora()", null, ct));
        return new VerificacionBitacora(v.Total, v.Rotos, v.PrimerRoto);
    }

    private const string FiltroAdmSolicitudes =
        """
         WHERE (@metodo::text IS NULL OR r.metodo = @metodo)
           AND (@min::smallint IS NULL OR r.estado BETWEEN @min AND @max)
           AND (@usuario::bigint IS NULL OR r.usuario_id = @usuario)
           AND (@desde::date IS NULL OR r.ocurrido_en >= @desde::date::timestamp AT TIME ZONE 'America/Mexico_City')
           AND (@hasta::date IS NULL OR r.ocurrido_en < (@hasta::date + 1)::timestamp AT TIME ZONE 'America/Mexico_City')
        """;

    public async Task<Pagina<Solicitud>> ListarSolicitudes(FiltroSolicitudes filtro, Paginacion pag, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filtro);
        var args = new
        {
            metodo = filtro.Metodo?.ToUpperInvariant(),
            min = filtro.Estado?.Min,
            max = filtro.Estado?.Max,
            usuario = filtro.Usuario?.Valor,
            desde = filtro.Desde,
            hasta = filtro.Hasta,
            limite = pag.Limite,
            desplazamiento = pag.Desplazamiento,
        };
        var total = await Conexion.ExecuteScalarAsync<long>(Cmd("SELECT count(*) FROM auditoria.registro_solicitud r" + FiltroAdmSolicitudes, args, ct));
        var filas = await Conexion.QueryAsync<FilaAdmSolicitud>(Cmd(
            """
            SELECT r.registro_id, r.request_id, r.metodo, r.ruta, r.estado, r.duracion_ms, r.usuario_id,
                   u.correo::text AS usuario_correo, r.rol, r.ocurrido_en
              FROM auditoria.registro_solicitud r LEFT JOIN seguridad.usuario u ON u.usuario_id = r.usuario_id
            """ + FiltroAdmSolicitudes +
            """

             ORDER BY r.ocurrido_en DESC, r.registro_id DESC
             LIMIT @limite OFFSET @desplazamiento
            """,
            args,
            ct));
        return new Pagina<Solicitud>(
            [.. filas.Select(r => new Solicitud(
                r.RegistroId, r.RequestId, r.Metodo, r.Ruta, r.Estado, r.DuracionMs,
                r.UsuarioId is { } u ? new UsuarioId(u) : null, r.UsuarioCorreo, r.Rol, Utc(r.OcurridoEn)))],
            total);
    }

    private sealed class FilaAdmAcceso
    {
        public long IntentoId { get; init; }
        public long? UsuarioId { get; init; }
        public string? UsuarioCorreo { get; init; }
        public string? Ip { get; init; }
        public string? UserAgent { get; init; }
        public string? Motivo { get; init; }
        public DateTime OcurridoEn { get; init; }
    }

    private const string FiltroAdmAccesos =
        """
         WHERE (@usuario::bigint IS NULL OR i.usuario_id = @usuario)
           AND (@ip::inet IS NULL OR i.ip = @ip::inet)
           AND (@exito::boolean IS NULL OR i.exito = @exito)
           AND (@desde::date IS NULL OR i.ocurrido_en >= @desde::date::timestamp AT TIME ZONE 'America/Mexico_City')
           AND (@hasta::date IS NULL OR i.ocurrido_en < (@hasta::date + 1)::timestamp AT TIME ZONE 'America/Mexico_City')
        """;

    public async Task<Pagina<IntentoAcceso>> ListarAccesos(FiltroAccesos filtro, Paginacion pag, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filtro);
        var args = new
        {
            usuario = filtro.Usuario?.Valor,
            ip = filtro.Ip?.ToString(),
            exito = filtro.Exito,
            desde = filtro.Desde,
            hasta = filtro.Hasta,
            limite = pag.Limite,
            desplazamiento = pag.Desplazamiento,
        };
        var total = await Conexion.ExecuteScalarAsync<long>(Cmd("SELECT count(*) FROM seguridad.intento_acceso i" + FiltroAdmAccesos, args, ct));
        var filas = await Conexion.QueryAsync<FilaAdmAcceso>(Cmd(
            """
            SELECT i.intento_id, i.usuario_id, u.correo::text AS usuario_correo, host(i.ip) AS ip, i.user_agent,
                   i.motivo, i.ocurrido_en
              FROM seguridad.intento_acceso i LEFT JOIN seguridad.usuario u ON u.usuario_id = i.usuario_id
            """ + FiltroAdmAccesos +
            """

             ORDER BY i.ocurrido_en DESC, i.intento_id DESC
             LIMIT @limite OFFSET @desplazamiento
            """,
            args,
            ct));
        return new Pagina<IntentoAcceso>(
            [.. filas.Select(f => new IntentoAcceso(
                f.IntentoId, f.UsuarioId is { } u ? new UsuarioId(u) : null, f.UsuarioCorreo, f.Ip, f.UserAgent,
                f.Motivo is { } m ? EnumBd.Parse<MotivoFalloAcceso>(m) : null, Utc(f.OcurridoEn)))],
            total);
    }

    private sealed class FilaAdmSospechoso
    {
        public long? UsuarioId { get; init; }
        public string? UsuarioCorreo { get; init; }
        public string? Ip { get; init; }
        public long Fallos { get; init; }
        public DateTime Primero { get; init; }
        public DateTime Ultimo { get; init; }
    }

    public async Task<IReadOnlyList<AccesoSospechoso>> AccesosSospechosos(DateTimeOffset desde, int minimo, CancellationToken ct = default)
    {
        // Por cuenta y por IP por separado: una cuenta atacada desde muchas IP, o una IP que prueba muchas cuentas.
        var filas = await Conexion.QueryAsync<FilaAdmSospechoso>(Cmd(
            """
            WITH fallos AS (SELECT * FROM seguridad.intento_acceso WHERE NOT exito AND ocurrido_en >= @desde)
            SELECT f.usuario_id, u.correo::text AS usuario_correo, NULL::text AS ip,
                   count(*) AS fallos, min(f.ocurrido_en) AS primero, max(f.ocurrido_en) AS ultimo
              FROM fallos f JOIN seguridad.usuario u ON u.usuario_id = f.usuario_id
             GROUP BY f.usuario_id, u.correo HAVING count(*) >= @minimo
            UNION ALL
            SELECT NULL, NULL, host(f.ip), count(*), min(f.ocurrido_en), max(f.ocurrido_en)
              FROM fallos f WHERE f.ip IS NOT NULL
             GROUP BY f.ip HAVING count(*) >= @minimo
             ORDER BY fallos DESC, ultimo DESC
             LIMIT 50
            """,
            new { desde, minimo },
            ct));
        return [.. filas.Select(f => new AccesoSospechoso(
            f.UsuarioId is { } u ? new UsuarioId(u) : null, f.UsuarioCorreo, f.Ip, f.Fallos, Utc(f.Primero), Utc(f.Ultimo)))];
    }

    // -----------------------------------------------------------------
    // Tarifas y catálogos
    // -----------------------------------------------------------------

    private sealed class FilaAdmTarifa
    {
        public long TarifaId { get; init; }
        public string TipoTramite { get; init; } = "";
        public string Concepto { get; init; } = "";
        public decimal Monto { get; init; }
        public string UnidadCobro { get; init; } = "";
        public DateOnly Desde { get; init; }
        public DateOnly? Hasta { get; init; }

        public Tarifa Dominio() => new(
            TarifaId, EnumBd.Parse<TipoTramite>(TipoTramite), Concepto, Dinero.Nuevo(Monto),
            EnumBd.Parse<UnidadCobro>(UnidadCobro), Desde, Hasta);
    }

    private const string ColumnasAdmTarifa =
        """
        t.tarifa_id, t.tipo_tramite::text AS tipo_tramite, t.concepto, t.monto, t.unidad_cobro,
               lower(t.vigencia) AS desde, upper(t.vigencia) AS hasta
        """;

    public async Task<Pagina<Tarifa>> ListarTarifas(TipoTramite? tipo, DateOnly? vigentesEn, string? concepto, Paginacion pag, CancellationToken ct = default)
    {
        var args = new
        {
            tipo = tipo is { } t ? EnumBd.Texto(t) : null,
            vigentes = vigentesEn,
            concepto,
            limite = pag.Limite,
            desplazamiento = pag.Desplazamiento,
        };
        const string donde = " WHERE (@tipo::text IS NULL OR t.tipo_tramite::text = @tipo) AND (@vigentes::date IS NULL OR t.vigencia @> @vigentes::date)"
            + " AND (@concepto::text IS NULL OR lower(t.concepto) = lower(@concepto))";
        var total = await Conexion.ExecuteScalarAsync<long>(Cmd("SELECT count(*) FROM catalogo.tarifa t" + donde, args, ct));
        var filas = await Conexion.QueryAsync<FilaAdmTarifa>(Cmd(
            $"""
            SELECT {ColumnasAdmTarifa}
              FROM catalogo.tarifa t
            {donde}
             ORDER BY t.tipo_tramite, t.concepto, lower(t.vigencia) DESC, t.tarifa_id DESC
             LIMIT @limite OFFSET @desplazamiento
            """,
            args,
            ct));
        return new Pagina<Tarifa>([.. filas.Select(f => f.Dominio())], total);
    }

    public async Task<IReadOnlyList<Tarifa>> TodasLasTarifas(TipoTramite? tipo, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaAdmTarifa>(Cmd(
            $"""
            SELECT {ColumnasAdmTarifa}
              FROM catalogo.tarifa t
             WHERE @tipo::text IS NULL OR t.tipo_tramite::text = @tipo
            """,
            new { tipo = tipo is { } x ? EnumBd.Texto(x) : null },
            ct))).Select(f => f.Dominio())];

    public async Task<Tarifa?> TarifaAnterior(Tarifa t, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(t);
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaAdmTarifa>(Cmd(
            $"""
            SELECT {ColumnasAdmTarifa}
              FROM catalogo.tarifa t
             WHERE t.tipo_tramite::text = @tipo AND t.concepto = @concepto AND upper(t.vigencia) = @desde::date
               FOR UPDATE
            """,
            new { tipo = EnumBd.Texto(t.TipoTramite), concepto = t.Concepto, desde = t.Desde },
            ct));
        return f?.Dominio();
    }

    public Task EditarTarifa(Tarifa t, Dinero monto, DateOnly desde, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(t);
        // La exclusión de traslapes no es diferible: si la versión se adelanta, primero se recorta la anterior; si se
        // atrasa, primero se mueve la versión y luego se alarga la anterior.
        const string anterior =
            """
            UPDATE catalogo.tarifa SET vigencia = daterange(lower(vigencia), @desde::date)
             WHERE tipo_tramite::text = @tipo AND concepto = @concepto AND upper(vigencia) = @viejo::date;
            """;
        const string propia = "UPDATE catalogo.tarifa SET monto = @monto, vigencia = daterange(@desde::date, upper(vigencia)) WHERE tarifa_id = @id;";
        return Conexion.ExecuteAsync(Cmd(
            desde < t.Desde ? anterior + propia : propia + anterior,
            new { id = t.Id, tipo = EnumBd.Texto(t.TipoTramite), concepto = t.Concepto, viejo = t.Desde, desde, monto = monto.ComoDecimal },
            ct));
    }

    public async Task<IReadOnlyList<Tarifa>> TarifasVigentes(DateOnly hoy, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaAdmTarifa>(Cmd(
            $"""
            SELECT {ColumnasAdmTarifa}
              FROM catalogo.tarifa t
             WHERE t.vigencia @> @hoy::date
             ORDER BY t.tipo_tramite, t.concepto
            """,
            new { hoy },
            ct))).Select(f => f.Dominio())];

    public async Task<IReadOnlyList<Tarifa>> TarifasTraslapadas(TipoTramite tipo, string concepto, DateOnly desde, CancellationToken ct = default)
    {
        var t = EnumBd.Texto(tipo);
        // Serializa las publicaciones del mismo concepto: la segunda ve la versión que dejó la primera.
        await Conexion.ExecuteAsync(Cmd(
            "SELECT pg_advisory_xact_lock(hashtext('catalogo.tarifa|' || @tipo || '|' || @concepto))", new { tipo = t, concepto }, ct));
        return [.. (await Conexion.QueryAsync<FilaAdmTarifa>(Cmd(
            $"""
            SELECT {ColumnasAdmTarifa}
              FROM catalogo.tarifa t
             WHERE t.tipo_tramite::text = @tipo AND t.concepto = @concepto AND t.vigencia && daterange(@desde::date, NULL)
             ORDER BY lower(t.vigencia)
               FOR UPDATE
            """,
            new { tipo = t, concepto, desde },
            ct))).Select(f => f.Dominio())];
    }

    public Task CerrarTarifa(long id, DateOnly hasta, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            "UPDATE catalogo.tarifa SET vigencia = daterange(lower(vigencia), @hasta::date) WHERE tarifa_id = @id",
            new { id, hasta },
            ct));

    public async Task<Tarifa> CrearTarifa(NuevaTarifa t, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(t);
        var f = await Conexion.QuerySingleAsync<FilaAdmTarifa>(Cmd(
            """
            INSERT INTO catalogo.tarifa (tipo_tramite, concepto, monto, unidad_cobro, vigencia)
            VALUES (@tipo::text::catalogo.tipo_tramite, @concepto, @monto, @unidad, daterange(@desde::date, NULL))
            RETURNING tarifa_id, tipo_tramite::text AS tipo_tramite, concepto, monto, unidad_cobro,
                      lower(vigencia) AS desde, upper(vigencia) AS hasta
            """,
            new
            {
                tipo = EnumBd.Texto(t.TipoTramite),
                concepto = t.Concepto,
                monto = t.Monto.ComoDecimal,
                unidad = EnumBd.Texto(t.UnidadCobro),
                desde = t.Desde,
            },
            ct));
        return f.Dominio();
    }

    public Task<string?> ConceptoRegistrado(TipoTramite tipo, string concepto, CancellationToken ct = default) =>
        Conexion.QueryFirstOrDefaultAsync<string?>(Cmd(
            """
            SELECT concepto FROM catalogo.tarifa
             WHERE tipo_tramite::text = @tipo AND lower(concepto) = lower(@concepto)
             ORDER BY tarifa_id DESC
             LIMIT 1
            """,
            new { tipo = EnumBd.Texto(tipo), concepto },
            ct));

    public async Task<Tarifa?> TarifaParaCambiar(long id, CancellationToken ct = default)
    {
        // El mismo candado que TarifasTraslapadas: no se cancela ni se cierra a media publicación del concepto.
        var encontrada = await Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT pg_advisory_xact_lock(hashtext('catalogo.tarifa|' || tipo_tramite::text || '|' || concepto)) IS NOT NULL
              FROM catalogo.tarifa WHERE tarifa_id = @id
            """,
            new { id },
            ct));
        if (!encontrada)
        {
            return null;
        }
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaAdmTarifa>(Cmd(
            $"SELECT {ColumnasAdmTarifa} FROM catalogo.tarifa t WHERE t.tarifa_id = @id FOR UPDATE", new { id }, ct));
        return f?.Dominio();
    }

    public Task CancelarTarifa(Tarifa t, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(t);
        return Conexion.ExecuteAsync(Cmd(
            """
            DELETE FROM catalogo.tarifa WHERE tarifa_id = @id;
            UPDATE catalogo.tarifa SET vigencia = daterange(lower(vigencia), @hasta::date)
             WHERE tipo_tramite::text = @tipo AND concepto = @concepto AND upper(vigencia) = @desde::date;
            """,
            new { id = t.Id, tipo = EnumBd.Texto(t.TipoTramite), concepto = t.Concepto, desde = t.Desde, hasta = t.Hasta },
            ct));
    }

    public async Task<IReadOnlyList<(Catalogo Catalogo, long Registros)>> CatalogosConConteo(CancellationToken ct = default)
    {
        var filas = await Conexion.QueryAsync<(string Clave, long N)>(Cmd(
            """
            SELECT 'tarifa' AS clave, count(*) AS n FROM catalogo.tarifa
            UNION ALL SELECT 'tipo_documento', count(*) FROM catalogo.tipo_documento
            UNION ALL SELECT 'requisito_tramite', count(*) FROM catalogo.requisito_tramite
            UNION ALL SELECT 'tipologia_construccion', count(*) FROM catalogo.tipologia_construccion
            UNION ALL SELECT 'valor_construccion', count(*) FROM catalogo.valor_construccion
            UNION ALL SELECT 'coeficiente', count(*) FROM catalogo.coeficiente
            UNION ALL SELECT 'dia_inhabil', count(*) FROM catalogo.dia_inhabil
            UNION ALL SELECT 'proveedor_servicio', count(*) FROM catalogo.proveedor_servicio
            """,
            null,
            ct));
        return [.. filas.Select(f => (EnumBd.Parse<Catalogo>(f.Clave), f.N))];
    }

    public async Task<TablaCatalogo> FilasCatalogo(Catalogo catalogo, Paginacion pag, CancellationToken ct = default)
    {
        var tabla = EnumBd.Texto(catalogo);
        var columnas = (await Conexion.QueryAsync<string>(Cmd(
            """
            SELECT column_name::text AS c FROM information_schema.columns
             WHERE table_schema = 'catalogo' AND table_name = @tabla ORDER BY ordinal_position
            """,
            new { tabla },
            ct))).ToList();
        // Única consulta dinámica del módulo: el nombre de tabla sale de la lista blanca `Catalogo`
        // (nunca del cliente) y los valores van como parámetros.
        var total = await Conexion.ExecuteScalarAsync<long>(Cmd($"SELECT count(*) FROM catalogo.{tabla}", null, ct));
        var objetos = await Conexion.QueryAsync<string>(Cmd(
            $"SELECT to_jsonb(t)::text FROM (SELECT * FROM catalogo.{tabla} ORDER BY 1, 2 LIMIT @limite OFFSET @desplazamiento) t",
            new { limite = pag.Limite, desplazamiento = pag.Desplazamiento },
            ct));
        return TablaCatalogo.DesdeObjetos(columnas, [.. objetos.Select(o => JsonElement.Parse(o))], total);
    }

    // -----------------------------------------------------------------
    // Panel
    // -----------------------------------------------------------------

    public async Task<IReadOnlyList<ConteoRolEstado>> UsuariosPorRolEstado(CancellationToken ct = default)
    {
        var filas = await Conexion.QueryAsync<(string Rol, string Estado, long Total)>(Cmd(
            "SELECT v.rol, v.estado, count(*) AS total FROM seguridad.v_usuario_admin v GROUP BY 1, 2 ORDER BY 1, 2", null, ct));
        return [.. filas.Select(f => new ConteoRolEstado(f.Rol, EnumBd.Parse<EstadoCuenta>(f.Estado), f.Total))];
    }

    private sealed class FilaAdmDia
    {
        public DateOnly Fecha { get; init; }
        public long Total { get; init; }
    }

    public async Task<IReadOnlyList<ConteoDia>> AltasPorDia(int dias, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaAdmDia>(Cmd(
            """
            WITH hoy AS (SELECT (now() AT TIME ZONE 'America/Mexico_City')::date AS d)
            SELECT dia::date AS fecha, count(u.usuario_id) AS total
              FROM hoy, generate_series(hoy.d - (@dias::int - 1), hoy.d, interval '1 day') AS dia
              LEFT JOIN seguridad.usuario u
                ON u.creado_en >= dia AT TIME ZONE 'America/Mexico_City'
               AND u.creado_en < (dia + interval '1 day') AT TIME ZONE 'America/Mexico_City'
             GROUP BY dia ORDER BY dia
            """,
            new { dias },
            ct))).Select(f => new ConteoDia(f.Fecha, f.Total))];

    public async Task<ResumenSolicitudes> Solicitudes24h(CancellationToken ct = default)
    {
        var (total, errores, p95) = await Conexion.QuerySingleAsync<(long, long, int?)>(Cmd(
            """
            SELECT count(*) AS total, count(*) FILTER (WHERE estado >= 500) AS errores,
                   percentile_disc(0.95) WITHIN GROUP (ORDER BY duracion_ms) AS p95
              FROM auditoria.registro_solicitud WHERE ocurrido_en > now() - interval '24 hours'
            """,
            null,
            ct));
        return new ResumenSolicitudes(total, errores, p95);
    }

    public async Task<IReadOnlyList<ConteoEntidad>> EventosPorEntidad(int dias, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<(string Entidad, long Total)>(Cmd(
            """
            SELECT entidad, count(*) AS total FROM auditoria.bitacora
             WHERE fecha_hora > now() - make_interval(days => @dias)
             GROUP BY entidad ORDER BY 2 DESC, 1
            """,
            new { dias },
            ct))).Select(f => new ConteoEntidad(f.Entidad, f.Total))];
}
