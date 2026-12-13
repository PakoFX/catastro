using Catastro.Core;
using Catastro.Core.Cuentas;
using Catastro.Core.Valores;
using Dapper;
using Npgsql;

namespace Catastro.Api.Infra.Postgres;

/// <summary><c>IRepoCuentas</c> sobre la transacción (portado de infra/postgres/cuentas.rs). Los tokens se guardan como sha256.</summary>
public sealed partial class PgTx : IRepoCuentas
{
    public Task<bool> ExisteCurp(Curp curp, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT EXISTS (SELECT 1 FROM padron.buscar_persona(@curp, NULL) WHERE probada)", new { curp = curp.Valor }, ct));

    public Task<bool> ExisteRfc(Rfc rfc, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT EXISTS (SELECT 1 FROM padron.buscar_persona(NULL, @rfc) WHERE probada)",
            new { rfc = rfc.Valor }, ct));

    public async Task<UsuarioId> CrearCuentaProvisional(NuevaCuenta cuenta, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cuenta);
        async Task<long> Fisica(NuevaPersonaFisica p) => await Conexion.ExecuteScalarAsync<long>(Cmd(
            """
            SELECT padron.crear_persona_provisional('fisica', @nombre, @paterno, @materno, NULL, NULL, @curp, @rfc)
            """,
            new { nombre = p.Nombre, paterno = p.PrimerApellido, materno = p.SegundoApellido, curp = p.Curp.Valor, rfc = p.Rfc?.Valor },
            ct));
        var persona = await Fisica(cuenta.Persona!);
        if (cuenta.PersonaMoral is { } m)
        {
            persona = await Conexion.ExecuteScalarAsync<long>(Cmd(
                """
                SELECT padron.crear_persona_provisional('moral', NULL, NULL, NULL, @razon, @persona, NULL, @rfc)
                """,
                new { razon = m.RazonSocial, persona, rfc = m.Rfc.Valor },
                ct));
        }
        var id = await InsertarUsuario(persona, cuenta, ct);
        await Conexion.ExecuteAsync(Cmd("UPDATE seguridad.usuario SET identidad_probada = false WHERE usuario_id = @id", new { id = id.Valor }, ct));
        return id;
    }

    public Task<bool> TokenReciente(UsuarioId usuario, PropositoToken proposito, DateTimeOffset desde, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT EXISTS (SELECT 1 FROM seguridad.token_un_uso WHERE usuario_id = @u AND proposito = @p AND expira > @desde)",
            new { u = usuario.Valor, p = proposito.Texto(), desde = desde + proposito.Vigencia() },
            ct));

    public Task<bool> ExisteCorreo(Correo correo, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT EXISTS (SELECT 1 FROM seguridad.usuario WHERE correo = @correo::text::citext)", new { correo = correo.Valor }, ct));

    public async Task<UsuarioId> CrearCuenta(NuevaCuenta cuenta, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cuenta);
        long personaId;
        if (cuenta.EsPersonaMoral)
        {
            var rep = cuenta.PersonaMoral!.Representante;
            // La CURP del representante no está probada: si ya está en el padrón, se usa tal cual sin cambiarle nada.
            var repId = await Conexion.ExecuteScalarAsync<long?>(Cmd(
                """
                WITH nueva AS (
                    INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, apellido_materno, curp)
                    VALUES ('fisica', @nombre, @paterno, @materno, @curp)
                    ON CONFLICT (curp) DO NOTHING
                    RETURNING persona_id
                )
                SELECT persona_id FROM nueva
                UNION ALL
                SELECT persona_id FROM padron.persona WHERE curp = @curp
                LIMIT 1
                """,
                new { nombre = rep.Nombre, paterno = rep.PrimerApellido, materno = rep.SegundoApellido, curp = rep.Curp.Valor },
                ct))
                // Otra solicitud la insertó a la vez y esta consulta aún no la ve.
                ?? throw new Conflicto("Hay otro registro en curso con la CURP del representante; intenta de nuevo");

            var m = cuenta.PersonaMoral;
            personaId = await Conexion.ExecuteScalarAsync<long?>(Cmd(
                """
                INSERT INTO padron.persona (tipo_persona, razon_social, rfc, representante_id)
                VALUES ('moral', @razonSocial, @rfc, @repId)
                ON CONFLICT DO NOTHING
                RETURNING persona_id
                """,
                new { razonSocial = m.RazonSocial, rfc = m.Rfc.Valor, repId },
                ct)) ?? throw new Conflicto("Ya existe una cuenta con este RFC");
        }
        else
        {
            var p = cuenta.PersonaFisica!;
            personaId = await Conexion.ExecuteScalarAsync<long?>(Cmd(
                """
                INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, apellido_materno, curp, rfc)
                VALUES ('fisica', @nombre, @paterno, @materno, @curp, @rfc)
                ON CONFLICT DO NOTHING
                RETURNING persona_id
                """,
                new { nombre = p.Nombre, paterno = p.PrimerApellido, materno = p.SegundoApellido, curp = p.Curp.Valor, rfc = p.Rfc?.Valor },
                ct)) ?? throw new Conflicto("Ya existe una cuenta con esta CURP o RFC");
        }

        return await InsertarUsuario(personaId, cuenta, ct);
    }

    private async Task<UsuarioId> InsertarUsuario(long personaId, NuevaCuenta cuenta, CancellationToken ct)
    {
        var id = await Conexion.ExecuteScalarAsync<long?>(Cmd(
            """
            INSERT INTO seguridad.usuario (persona_id, rol_id, correo, celular, password_hash)
            SELECT @personaId, rol_id, @correo::text::citext, @celular, @hash FROM seguridad.rol WHERE clave = @rol
            RETURNING usuario_id
            """,
            new { personaId, correo = cuenta.Correo.Valor, celular = cuenta.Celular.Valor, hash = cuenta.PasswordHash, rol = cuenta.Rol },
            ct))
            ?? throw new InvalidOperationException($"no existe el rol {cuenta.Rol} en la base; corre `migrar` primero");
        return new UsuarioId(id);
    }

    private sealed record FilaUsuario(
        long UsuarioId,
        long PersonaId,
        string Rol,
        string Correo,
        string PasswordHash,
        string Estado,
        short IntentosFallidos,
        DateTime? BloqueadoHasta,
        bool TieneTotp);

    private const string SelectUsuario =
        """
        SELECT u.usuario_id, u.persona_id, r.base::text AS rol, u.correo::text AS correo,
               u.password_hash, u.estado::text AS estado, u.intentos_fallidos, u.bloqueado_hasta,
               u.totp_secreto_cifrado IS NOT NULL AS tiene_totp
          FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
        """;

    private static Usuario? AUsuario(FilaUsuario? f) => f is null ? null : new Usuario
    {
        Id = new UsuarioId(f.UsuarioId),
        PersonaId = new PersonaId(f.PersonaId),
        Rol = EnumBd.Parse<Rol>(f.Rol),
        Correo = Correo.Nuevo(f.Correo),
        PasswordHash = f.PasswordHash,
        Estado = EnumBd.Parse<EstadoUsuario>(f.Estado),
        IntentosFallidos = f.IntentosFallidos,
        BloqueadoHasta = f.BloqueadoHasta is { } b ? Utc(b) : null,
        TieneTotp = f.TieneTotp,
    };

    public async Task<Usuario?> UsuarioPorCorreo(Correo correo, CancellationToken ct = default) =>
        AUsuario(await Conexion.QuerySingleOrDefaultAsync<FilaUsuario>(Cmd(
            SelectUsuario + " WHERE u.correo = @correo::text::citext", new { correo = correo.Valor }, ct)));

    // #606: `curp` en el padrón es la probada; `curp_declarada` de una persona provisional, la que solo se escribió.
    public async Task<Usuario?> UsuarioConCurpProbada(Curp curp, CancellationToken ct = default) =>
        AUsuario(await Conexion.QueryFirstOrDefaultAsync<FilaUsuario>(Cmd(
            SelectUsuario + " WHERE u.eliminada_en IS NULL AND u.persona_id IN (SELECT b.persona_id FROM padron.buscar_persona(@curp, NULL) b WHERE b.probada AND b.fisica)",
            new { curp = curp.Valor },
            ct)));

    public async Task<Usuario?> UsuarioConCurpDeclarada(Curp curp, CancellationToken ct = default) =>
        AUsuario(await Conexion.QueryFirstOrDefaultAsync<FilaUsuario>(Cmd(
            SelectUsuario + """
             WHERE u.eliminada_en IS NULL AND u.persona_id IN (SELECT b.persona_id FROM padron.buscar_persona(@curp, NULL) b
                                     WHERE b.provisional AND b.fisica AND NOT b.probada)
             ORDER BY (u.estado = 'pendiente'), u.usuario_id
             LIMIT 1
            """,
            new { curp = curp.Valor },
            ct)));

    public Task<bool> ExisteCelular(Celular celular, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT EXISTS (SELECT 1 FROM seguridad.usuario WHERE celular = @celular AND eliminada_en IS NULL)", new { celular = celular.Valor }, ct));

    public Task<bool> RfcEnOtraCuenta(Rfc rfc, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT EXISTS (SELECT 1 FROM seguridad.usuario u JOIN padron.buscar_persona(NULL, @rfc) b USING (persona_id) WHERE u.eliminada_en IS NULL)
            """,
            new { rfc = rfc.Valor },
            ct));

    public async Task<Usuario?> UsuarioPorIdentificador(IdentificadorAcceso id, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (id.Correo is { } correo)
        {
            return await UsuarioPorCorreo(correo, ct);
        }
        var valores = new { curp = id.Curp?.Valor, rfc = id.Curp is null ? id.Rfc!.Valor : null };
        const string Buscada = "padron.buscar_persona(@curp::text, @rfc::text) b"; // #812: sin sesión, la base no deja leer el padrón
        // Manda la cuenta que ya probó esa identidad. Sin ella, la que la declaró, pero solo si es una. #621: las dadas de
        // baja solo cuentan si no hay otra; con dos en uso no se adivina cuál es y cada quien entra con su correo.
        var filas = (await Conexion.QueryAsync<FilaUsuario>(Cmd(
            SelectUsuario + $" WHERE u.eliminada_en IS NULL AND u.persona_id IN (SELECT b.persona_id FROM {Buscada} WHERE b.probada)", valores, ct))).ToList();
        if (filas.Count == 0)
        {
            filas = [.. await Conexion.QueryAsync<FilaUsuario>(Cmd(
                SelectUsuario + $" WHERE u.estado <> 'pendiente' AND u.eliminada_en IS NULL AND u.persona_id IN (SELECT b.persona_id FROM {Buscada} WHERE b.provisional AND NOT b.probada)"
                + " AND (u.estado <> 'baja' OR NOT EXISTS (SELECT 1 FROM seguridad.usuario o"
                + $" WHERE o.estado NOT IN ('pendiente', 'baja') AND o.persona_id IN (SELECT b.persona_id FROM {Buscada} WHERE b.provisional AND NOT b.probada))) LIMIT 2",
                valores,
                ct))];
        }
        return filas.Count == 1 ? AUsuario(filas[0]) : null;
    }

    private sealed record FilaEnvioCodigo(short CodigoEnvios, DateTime? CodigoEnviadoEn, string Correo);

    public async Task<EnvioCodigo> FijarCodigo(byte[] tokenHash, byte[] codigoHash, DateTimeOffset ahora, CancellationToken ct = default)
    {
        // La fila queda bloqueada: dos clics a la vez no mandan dos códigos.
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaEnvioCodigo>(Cmd(
            """
            SELECT t.codigo_envios, t.codigo_enviado_en, u.correo::text AS correo
              FROM seguridad.token_un_uso t JOIN seguridad.usuario u ON u.usuario_id = t.usuario_id
             WHERE t.token_hash = @tokenHash AND t.proposito = 'recuperar_password' AND t.usado_en IS NULL
               AND t.anulado_en IS NULL AND t.expira > @ahora AND t.codigo_intentos < @intentos
               FOR UPDATE OF t
            """,
            new { tokenHash, ahora, intentos = ReglasCuentas.MaxIntentosCodigo },
            ct));
        if (f is null)
        {
            return new EnvioCodigo(ResultadoCodigo.NoSirve);
        }
        if (f.CodigoEnvios >= ReglasCuentas.MaxEnviosCodigo)
        {
            return new EnvioCodigo(ResultadoCodigo.Agotado);
        }
        if (f.CodigoEnviadoEn is { } antes && Utc(antes).AddSeconds(ReglasCuentas.SegundosEntreCodigos) is var libre && libre > ahora)
        {
            return new EnvioCodigo(ResultadoCodigo.Espera, EsperaSegundos: Math.Min(ReglasCuentas.SegundosEntreCodigos, (int)Math.Ceiling((libre - ahora).TotalSeconds)));
        }
        await Conexion.ExecuteAsync(Cmd(
            """
            UPDATE seguridad.token_un_uso SET codigo_hash = @codigoHash, codigo_envios = codigo_envios + 1, codigo_enviado_en = @ahora
             WHERE token_hash = @tokenHash
            """,
            new { tokenHash, codigoHash, ahora },
            ct));
        return new EnvioCodigo(ResultadoCodigo.Enviado, Correo.Nuevo(f.Correo), ReglasCuentas.SegundosEntreCodigos);
    }

    public async Task<bool> ApartarAvisoRegistro(UsuarioId id, DateTimeOffset ahora, DateTimeOffset desde, CancellationToken ct = default) =>
        await Conexion.ExecuteAsync(Cmd(
            """
            UPDATE seguridad.usuario SET aviso_registro_en = @ahora
             WHERE usuario_id = @id AND (aviso_registro_en IS NULL OR aviso_registro_en <= @desde)
            """,
            new { id = id.Valor, ahora, desde },
            ct)) == 1;

    private sealed record FilaCodigo(long UsuarioId, bool Coincide);

    public async Task<UsoCodigo> ConsumirTokenConCodigo(byte[] tokenHash, byte[] codigoHash, DateTimeOffset ahora, CancellationToken ct = default)
    {
        // Un solo UPDATE: dos intentos a la vez no comparten el mismo conteo.
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaCodigo>(Cmd(
            """
            UPDATE seguridad.token_un_uso
               SET codigo_intentos = codigo_intentos + 1,
                   usado_en = CASE WHEN codigo_hash = @codigoHash THEN @ahora END
             WHERE token_hash = @tokenHash AND proposito = 'recuperar_password' AND usado_en IS NULL AND anulado_en IS NULL
               AND expira > @ahora AND codigo_intentos < @intentos
            RETURNING usuario_id, usado_en IS NOT NULL AS coincide
            """,
            new { tokenHash, codigoHash, ahora, intentos = ReglasCuentas.MaxIntentosCodigo },
            ct));
        return f switch
        {
            null => new UsoCodigo.EnlaceInvalido(),
            { Coincide: true } => new UsoCodigo.Correcto(new UsuarioId(f.UsuarioId)),
            _ => new UsoCodigo.CodigoMalo(),
        };
    }

    /// <summary>#837: elimina la cuenta de quien hace la petición (<c>seguridad.eliminar_cuenta</c>); devuelve por qué no se pudo.</summary>
    public Task<string?> EliminarCuenta(UsuarioId id, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd("SELECT seguridad.eliminar_cuenta(@id)", new { id = id.Valor }, ct));

    public async Task<Usuario?> UsuarioPorId(UsuarioId id, CancellationToken ct = default) =>
        AUsuario(await Conexion.QuerySingleOrDefaultAsync<FilaUsuario>(Cmd(
            SelectUsuario + " WHERE u.usuario_id = @id", new { id = id.Valor }, ct)));

    public async Task<Usuario?> UsuarioParaAcceso(UsuarioId id, CancellationToken ct = default) =>
        AUsuario(await Conexion.QuerySingleOrDefaultAsync<FilaUsuario>(Cmd(
            SelectUsuario + " WHERE u.usuario_id = @id FOR UPDATE OF u", new { id = id.Valor }, ct)));

    public Task GuardarTotp(UsuarioId id, byte[] cifrado, long paso, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            "UPDATE seguridad.usuario SET totp_secreto_cifrado = @cifrado, totp_ultimo_paso = @paso WHERE usuario_id = @id",
            new { id = id.Valor, cifrado, paso }, ct));

    public async Task<bool> UsarPasoTotp(UsuarioId id, long paso, CancellationToken ct = default) =>
        await Conexion.ExecuteAsync(Cmd(
            """
            UPDATE seguridad.usuario SET totp_ultimo_paso = @paso
             WHERE usuario_id = @id AND (totp_ultimo_paso IS NULL OR totp_ultimo_paso < @paso)
            """, new { id = id.Valor, paso }, ct)) == 1;

    public Task<byte[]?> TotpDe(UsuarioId id, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<byte[]?>(Cmd(
            "SELECT totp_secreto_cifrado FROM seguridad.usuario WHERE usuario_id = @id", new { id = id.Valor }, ct));

    public async Task GuardarCodigosRecuperacion(UsuarioId id, IReadOnlyList<byte[]> huellas, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(huellas);
        await Conexion.ExecuteAsync(Cmd(
            """
            DELETE FROM seguridad.codigo_recuperacion WHERE usuario_id = @id;
            INSERT INTO seguridad.codigo_recuperacion (usuario_id, codigo_hash) SELECT @id, unnest(@huellas);
            """, new { id = id.Valor, huellas = huellas.ToArray() }, ct));
    }

    public async Task<bool> UsarCodigoRecuperacion(UsuarioId id, byte[] huella, DateTimeOffset ahora, CancellationToken ct = default) =>
        await Conexion.ExecuteAsync(Cmd(
            """
            UPDATE seguridad.codigo_recuperacion SET usado_en = @ahora
             WHERE usuario_id = @id AND codigo_hash = @huella AND usado_en IS NULL
            """, new { id = id.Valor, huella, ahora }, ct)) == 1;

    public Task<int?> CodigosRecuperacionRestantes(UsuarioId id, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<int?>(Cmd(
            """
            SELECT CASE WHEN u.totp_secreto_cifrado IS NULL THEN NULL
                        ELSE (SELECT count(*)::int FROM seguridad.codigo_recuperacion c
                               WHERE c.usuario_id = u.usuario_id AND c.usado_en IS NULL) END
              FROM seguridad.usuario u WHERE u.usuario_id = @id
            """, new { id = id.Valor }, ct));

    public Task QuitarTotp(UsuarioId id, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            DELETE FROM seguridad.codigo_recuperacion WHERE usuario_id = @id;
            UPDATE seguridad.usuario SET totp_secreto_cifrado = NULL, totp_ultimo_paso = NULL WHERE usuario_id = @id;
            """, new { id = id.Valor }, ct));

    public async Task<Guid> CrearRetoEfirma(UsuarioId usuarioId, Guid sesionId, byte[] reto, DateTimeOffset expira, CancellationToken ct = default) =>
        await Conexion.ExecuteScalarAsync<Guid>(Cmd(
            """
            INSERT INTO seguridad.efirma_reto (usuario_id, sesion_id, reto, expira_en)
            VALUES (@usuario, @sesion, @reto, @expira)
            RETURNING reto_id
            """,
            new { usuario = usuarioId.Valor, sesion = sesionId, reto, expira },
            ct));

    private sealed record FilaRetoEfirma(Guid RetoId, long UsuarioId, Guid SesionId, byte[] Reto, DateTime ExpiraEn, DateTime? ConsumidoEn);

    public async Task<DatosRetoEfirma?> RetoEfirma(Guid retoId, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaRetoEfirma>(Cmd(
            """
            SELECT reto_id, usuario_id, sesion_id, reto, expira_en, consumido_en
              FROM seguridad.efirma_reto
             WHERE reto_id = @id
             FOR UPDATE
            """,
            new { id = retoId },
            ct));
        return f is null ? null : new DatosRetoEfirma(f.RetoId, new UsuarioId(f.UsuarioId), f.SesionId, f.Reto, Utc(f.ExpiraEn), f.ConsumidoEn is not null);
    }

    public Task ConsumirRetoEfirma(Guid retoId, DateTimeOffset cuando, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            "UPDATE seguridad.efirma_reto SET consumido_en = @ahora WHERE reto_id = @id AND consumido_en IS NULL",
            new { id = retoId, ahora = cuando },
            ct));

    private sealed record FilaCertEfirma(byte[] CertificadoDer, byte[] HuellaSha256, string? NumeroSerie, string? Rfc, string? Curp, string? Sujeto, DateTime VigenteDesde, DateTime VigenteHasta);

    public async Task<CertificadoEfirma?> CertificadoEfirma(UsuarioId usuarioId, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaCertEfirma>(Cmd(
            """
            SELECT certificado_der, huella_sha256, numero_serie, rfc, curp, sujeto, vigente_desde, vigente_hasta
              FROM seguridad.efirma_personal WHERE usuario_id = @id
            """,
            new { id = usuarioId.Valor },
            ct));
        return f is null ? null : new CertificadoEfirma(f.CertificadoDer, f.HuellaSha256, f.NumeroSerie, f.Rfc, f.Curp, f.Sujeto, Utc(f.VigenteDesde), Utc(f.VigenteHasta));
    }

    public async Task<bool> GuardarCertificadoEfirma(UsuarioId usuarioId, CertificadoEfirma cert, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cert);
        try
        {
            var filas = await Conexion.ExecuteAsync(Cmd(
                """
                INSERT INTO seguridad.efirma_personal
                    (usuario_id, certificado_der, huella_sha256, numero_serie, rfc, curp, sujeto, vigente_desde, vigente_hasta)
                VALUES (@id, @der, @huella, @serie, @rfc, @curp, @sujeto, @desde, @hasta)
                ON CONFLICT (usuario_id) DO NOTHING
                """,
                new
                {
                    id = usuarioId.Valor,
                    der = cert.Der,
                    huella = cert.HuellaSha256,
                    serie = cert.NumeroSerie,
                    rfc = cert.Rfc,
                    curp = cert.Curp,
                    sujeto = cert.Sujeto,
                    desde = cert.VigenteDesde,
                    hasta = cert.VigenteHasta,
                },
                ct));
            return filas == 1;
        }
        catch (PostgresException e) when (e.SqlState == "23505" && e.ConstraintName == "efirma_personal_huella_sha256_key")
        {
            throw new Conflicto("Esta e.firma ya está vinculada a otra cuenta.");
        }
    }

    public async Task<bool> ExisteHuellaEfirmaDeOtroUsuario(byte[] huellaSha256, UsuarioId usuarioId, CancellationToken ct = default) =>
        await Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT EXISTS (SELECT 1 FROM seguridad.efirma_personal WHERE huella_sha256 = @huella AND usuario_id <> @id)",
            new { huella = huellaSha256, id = usuarioId.Valor },
            ct));

    public Task BorrarCertificadoEfirma(UsuarioId usuarioId, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            "DELETE FROM seguridad.efirma_personal WHERE usuario_id = @id", new { id = usuarioId.Valor }, ct));

    public Task<string?> RfcDeUsuario(UsuarioId id, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd(
            """SELECT p.rfc FROM seguridad.usuario u JOIN padron.persona p ON p.persona_id = u.persona_id WHERE u.usuario_id = @id""", new { id = id.Valor }, ct));

    public Task<string?> NombreDeUsuario(UsuarioId id, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd(
            $"""
            SELECT nullif(btrim({NombreDe("p")}), '')
              FROM seguridad.usuario u JOIN padron.persona p ON p.persona_id = u.persona_id
             WHERE u.usuario_id = @id
            """, new { id = id.Valor }, ct));

    public Task GuardarAcceso(Usuario usuario, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(usuario);
        return Conexion.ExecuteAsync(Cmd(
            "UPDATE seguridad.usuario SET intentos_fallidos = @intentos, bloqueado_hasta = @hasta WHERE usuario_id = @id",
            new { id = usuario.Id.Valor, intentos = usuario.IntentosFallidos, hasta = usuario.BloqueadoHasta },
            ct));
    }

    public async Task<DateTimeOffset?> RegistrarFalloAcceso(UsuarioId id, DateTimeOffset ahora, CancellationToken ct = default) =>
        // En el SET, intentos_fallidos es el valor anterior; el candado de la fila ordena los intentos simultáneos.
        // Después del UPDATE, el contador solo queda en 0 si este fallo bloqueó la cuenta.
        await Conexion.QuerySingleOrDefaultAsync<DateTime?>(Cmd(
            """
            UPDATE seguridad.usuario
               SET intentos_fallidos = CASE WHEN intentos_fallidos + 1 >= @max THEN 0 ELSE intentos_fallidos + 1 END,
                   bloqueado_hasta = CASE WHEN intentos_fallidos + 1 >= @max THEN @hasta ELSE bloqueado_hasta END
             WHERE usuario_id = @id
            RETURNING CASE WHEN intentos_fallidos = 0 THEN bloqueado_hasta END
            """,
            new { id = id.Valor, max = (int)ReglasCuentas.MaxIntentos, hasta = ahora.AddMinutes(ReglasCuentas.MinutosBloqueo) },
            ct)) is { } h ? Utc(h) : null;

    public Task RegistrarIntentoAcceso(UsuarioId? id, OrigenAcceso origen, MotivoFalloAcceso? motivo, DateTimeOffset ahora, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(origen);
        return Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO seguridad.intento_acceso (usuario_id, ip, user_agent, exito, motivo, ocurrido_en)
            VALUES (@u, @ip::inet, @agente, @exito, @motivo, @ahora)
            """,
            new { u = id?.Valor, ip = origen.Ip?.ToString(), agente = origen.Agente, exito = motivo is null, motivo = motivo is { } m ? EnumBd.Texto(m) : null, ahora },
            ct));
    }

    public async Task CrearToken(UsuarioId usuarioId, PropositoToken proposito, byte[] tokenHash, DateTimeOffset expira, CancellationToken ct = default)
    {
        await AnularTokens(usuarioId, proposito, ct);
        await Conexion.ExecuteAsync(Cmd(
            "INSERT INTO seguridad.token_un_uso (token_hash, usuario_id, proposito, expira) VALUES (@tokenHash, @u, @p, @expira)",
            new { tokenHash, u = usuarioId.Valor, p = proposito.Texto(), expira },
            ct));
    }

    /// <summary>#772: un enlace nuevo deja sin efecto los anteriores sin usar del mismo propósito y cuenta.</summary>
    private Task<int> AnularTokens(UsuarioId usuarioId, PropositoToken proposito, CancellationToken ct) =>
        Conexion.ExecuteAsync(Cmd(
            """
            UPDATE seguridad.token_un_uso SET anulado_en = now()
             WHERE usuario_id = @u AND proposito = @p AND usado_en IS NULL AND anulado_en IS NULL
            """,
            new { u = usuarioId.Valor, p = proposito.Texto() },
            ct));

    public async Task<bool> CrearTokenSiYaEspero(UsuarioId usuarioId, PropositoToken proposito, byte[] tokenHash, DateTimeOffset expira, DateTimeOffset desde, CancellationToken ct = default)
    {
        // Primero se bloquea la cuenta y luego, en otra sentencia (con una foto nueva de la base), se
        // revisa la ventana: así la segunda solicitud simultánea ve el token que creó la primera.
        await Conexion.ExecuteAsync(Cmd(
            "SELECT 1 FROM seguridad.usuario WHERE usuario_id = @u FOR UPDATE", new { u = usuarioId.Valor }, ct));
        // La tabla no guarda cuándo se creó el token: se deduce de su vencimiento (expira = creado + vigencia).
        if (await Conexion.ExecuteScalarAsync<bool>(Cmd(
                "SELECT EXISTS (SELECT 1 FROM seguridad.token_un_uso WHERE usuario_id = @u AND proposito = @p AND expira - @vigencia > @desde)",
                new { u = usuarioId.Valor, p = proposito.Texto(), vigencia = proposito.Vigencia(), desde },
                ct)))
        {
            return false;
        }
        await CrearToken(usuarioId, proposito, tokenHash, expira, ct);
        return true;
    }

    public async Task<UsuarioId?> ConsumirToken(PropositoToken proposito, byte[] tokenHash, DateTimeOffset ahora, CancellationToken ct = default)
    {
        // Un solo UPDATE: dos requests con el mismo token no lo usan dos veces.
        var id = await Conexion.ExecuteScalarAsync<long?>(Cmd(
            """
            UPDATE seguridad.token_un_uso SET usado_en = @ahora
             WHERE token_hash = @tokenHash AND proposito = @p AND usado_en IS NULL AND anulado_en IS NULL AND expira > @ahora
             RETURNING usuario_id
            """,
            new { tokenHash, p = proposito.Texto(), ahora },
            ct));
        return id is { } v ? new UsuarioId(v) : null;
    }

    public Task<bool> TokenUsadoConCorreoVerificado(PropositoToken proposito, byte[] tokenHash, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT EXISTS (SELECT 1 FROM seguridad.token_un_uso t
                             JOIN seguridad.usuario u ON u.usuario_id = t.usuario_id
                            WHERE t.token_hash = @tokenHash AND t.proposito = @p
                              AND (t.usado_en IS NOT NULL OR t.anulado_en IS NOT NULL) AND u.correo_verificado_en IS NOT NULL)
            """,
            new { tokenHash, p = proposito.Texto() },
            ct));

    private sealed class FilaSolicitudBaja
    {
        public long SolicitudId { get; init; }
        public string Motivo { get; init; } = "";
        public string Estado { get; init; } = "";
        public DateTime PedidaEn { get; init; }
        public DateTime? DecididaEn { get; init; }
        public string? MotivoDecision { get; init; }

        public SolicitudBajaCuenta Dominio() => new(SolicitudId, Motivo, Estado, Utc(PedidaEn), DecididaEn is { } d ? Utc(d) : null, MotivoDecision);
    }

    public async Task<SolicitudBajaCuenta?> PedirBaja(UsuarioId id, string motivo, CancellationToken ct = default) =>
        // El índice único parcial deja una sola pendiente por cuenta, aunque lleguen dos a la vez.
        (await Conexion.QuerySingleOrDefaultAsync<FilaSolicitudBaja>(Cmd(
            """
            INSERT INTO seguridad.solicitud_baja (usuario_id, motivo) VALUES (@u, @motivo)
            ON CONFLICT (usuario_id) WHERE estado = 'pendiente' DO NOTHING
            RETURNING solicitud_id, motivo, estado, pedida_en, decidida_en, motivo_decision
            """,
            new { u = id.Valor, motivo },
            ct)))?.Dominio();

    public async Task<SolicitudBajaCuenta?> UltimaSolicitudBaja(UsuarioId id, CancellationToken ct = default) =>
        (await Conexion.QuerySingleOrDefaultAsync<FilaSolicitudBaja>(Cmd(
            """
            SELECT solicitud_id, motivo, estado, pedida_en, decidida_en, motivo_decision
              FROM seguridad.solicitud_baja WHERE usuario_id = @u ORDER BY solicitud_id DESC LIMIT 1
            """,
            new { u = id.Valor },
            ct)))?.Dominio();

    public Task<string?> FoliosAbiertos(UsuarioId id, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd("SELECT seguridad.folios_abiertos(@u)", new { u = id.Valor }, ct));

    public Task<bool> TieneReactivacionPendiente(UsuarioId id, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT EXISTS (SELECT 1 FROM seguridad.solicitud_reactivacion WHERE usuario_id = @u AND estado = 'pendiente')",
            new { u = id.Valor },
            ct));

    public async Task<bool> PedirReactivacion(UsuarioId id, string motivo, CancellationToken ct = default) =>
        // El índice único parcial deja una sola pendiente por cuenta, aunque lleguen dos a la vez.
        await Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO seguridad.solicitud_reactivacion (usuario_id, motivo)
            SELECT usuario_id, @motivo FROM seguridad.usuario WHERE usuario_id = @u AND estado = 'baja'
            ON CONFLICT (usuario_id) WHERE estado = 'pendiente' DO NOTHING
            """,
            new { u = id.Valor, motivo },
            ct)) == 1;

    public async Task<CuentaActivada?> MarcarCorreoVerificado(UsuarioId id, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<(string Correo, string Base, string Antes)>(Cmd(
            """
            WITH antes AS (SELECT usuario_id, estado::text AS estado FROM seguridad.usuario WHERE usuario_id = @id FOR UPDATE)
            UPDATE seguridad.usuario u
               SET correo_verificado_en = coalesce(u.correo_verificado_en, now()),
                   estado = CASE WHEN u.estado = 'pendiente' THEN 'verificada' ELSE u.estado END
              FROM antes a, seguridad.rol r
             WHERE u.usuario_id = a.usuario_id AND r.rol_id = u.rol_id
            RETURNING u.correo::text, r.base::text, a.estado
            """,
            new { id = id.Valor },
            ct));
        return f.Antes == "pendiente" && f.Base is "CIU" or "MOR" ? new CuentaActivada(Correo.Nuevo(f.Correo), f.Base == "MOR") : null;
    }

    public Task CambiarPassword(UsuarioId id, string hash, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            UPDATE seguridad.usuario SET password_hash = @hash, intentos_fallidos = 0, bloqueado_hasta = NULL
             WHERE usuario_id = @id
            """,
            new { id = id.Valor, hash },
            ct));

    private sealed record FilaRol(string Clave, string Nombre, string Base);

    public async Task<RolCuenta?> RolPorClave(string clave, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaRol>(Cmd(
            "SELECT clave::text AS clave, nombre, base::text AS base FROM seguridad.rol WHERE clave = @clave",
            new { clave },
            ct));
        return f is null ? null : new RolCuenta(f.Clave.Trim(), f.Nombre, EnumBd.Parse<Rol>(f.Base.Trim()));
    }
}
