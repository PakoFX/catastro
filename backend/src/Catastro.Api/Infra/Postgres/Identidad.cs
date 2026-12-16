using Catastro.Api.Dominio.Cuentas;
using Catastro.Core;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

public sealed record FilaIdentidad(bool Probada, string TipoPersona, string Estado, string? Motivo, string Correo);

public sealed record FilaIdentidadDetalle(string? Representante, string? EnPadron, bool CuentaPrevia, string? Motivo, string? Renapo);

/// <summary>Validación de identidad (0039). RLS: cada quien ve lo suyo; el Gestor, todo.</summary>
public sealed partial class PgTx
{
    private const string NombrePersona = "coalesce({0}.razon_social, concat_ws(' ', {0}.nombres, {0}.apellido_paterno, {0}.apellido_materno))";

    private static string NombreDe(string alias) => NombrePersona.Replace("{0}", alias, StringComparison.Ordinal);

    public Task<FilaIdentidad?> Identidad(UsuarioId u, CancellationToken ct = default) => Identidad(u, false, ct);

    public Task<FilaIdentidad?> Identidad(UsuarioId u, bool propia, CancellationToken ct) =>
        Conexion.QuerySingleOrDefaultAsync<FilaIdentidad?>(Cmd(
            """
            SELECT u.identidad_probada AS probada, p.tipo_persona::text AS tipo_persona,
                   CASE WHEN u.identidad_probada THEN 'validada' ELSE coalesce(v.estado, 'sin_enviar') END AS estado,
                   v.motivo, u.correo::text AS correo
              FROM seguridad.usuario u
              JOIN seguridad.rol r ON r.rol_id = u.rol_id AND (r.base IN ('CIU', 'MOR') OR (@propia AND u.usuario_id = seguridad.usuario_actual()))
              JOIN padron.persona p USING (persona_id)
              LEFT JOIN seguridad.validacion_identidad v ON v.usuario_id = u.usuario_id
             WHERE u.usuario_id = @u FOR UPDATE OF u
            """,
            new { u = u.Valor, propia },
            ct));

    /// <summary>#919: nombre, CURP, RFC, correo y celular de la cuenta, con lo declarado si aún no se prueba.</summary>
    public Task<DatosCuenta> DatosCuenta(CancellationToken ct = default) =>
        Conexion.QuerySingleAsync<DatosCuenta>(Cmd(
            $"""
            SELECT {NombreDe("p")} AS nombre,
                   CASE WHEN p.tipo_persona = 'moral' THEN coalesce(rep.curp, rep.curp_declarada)
                        ELSE coalesce(p.curp, p.curp_declarada) END::text AS curp,
                   coalesce(p.rfc, p.rfc_declarado)::text AS rfc,
                   CASE WHEN p.tipo_persona = 'moral' THEN nullif({NombreDe("rep")}, '') END AS representante,
                   u.correo::text AS correo, u.correo_verificado_en IS NOT NULL AS correo_verificado,
                   CASE WHEN EXISTS (SELECT 1 FROM seguridad.token_un_uso t
                                      WHERE t.usuario_id = u.usuario_id AND t.proposito = 'cambiar_correo'
                                        AND t.usado_en IS NULL AND t.anulado_en IS NULL AND t.expira > now())
                        THEN u.correo_pendiente::text END AS correo_pendiente,
                   u.celular::text AS celular, u.celular_verificado_en IS NOT NULL AS celular_verificado
              FROM seguridad.usuario u
              JOIN padron.persona p USING (persona_id)
              LEFT JOIN padron.persona rep ON rep.persona_id = p.representante_id
             WHERE u.usuario_id = seguridad.usuario_actual()
            """, null, ct));

    private sealed record FilaDocIdentidad(string Clave, DateTime SubidoEn);

    public async Task<IReadOnlyDictionary<string, DateTimeOffset>> DocumentosIdentidad(UsuarioId u, CancellationToken ct = default) =>
        (await Conexion.QueryAsync<FilaDocIdentidad>(Cmd(
            "SELECT clave, max(subido_en) AS subido_en FROM seguridad.documento_identidad WHERE usuario_id = @u GROUP BY clave",
            new { u = u.Valor },
            ct))).ToDictionary(f => f.Clave, f => (DateTimeOffset)Utc(f.SubidoEn));

    /// <summary>
    /// Cambia con cada documento que se sube y con cada envío o decisión (#678): el último documento más la versión de la
    /// validación. Las dos solo crecen, así que la suma también.
    /// </summary>
    public Task<long> RevisionIdentidad(UsuarioId u, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<long>(Cmd(
            """
            SELECT coalesce((SELECT max(documento_id) FROM seguridad.documento_identidad WHERE usuario_id = @u), 0)
                 + coalesce((SELECT version FROM seguridad.validacion_identidad WHERE usuario_id = @u), 0)
            """,
            new { u = u.Valor },
            ct));

    /// <summary>#679: quita las versiones anteriores de ese documento y regresa sus llaves, para borrar los archivos.</summary>
    public async Task<IReadOnlyList<string>> QuitarDocumentoIdentidad(UsuarioId u, string clave, CancellationToken ct = default) =>
        [.. await Conexion.QueryAsync<string>(Cmd(
            "DELETE FROM seguridad.documento_identidad WHERE usuario_id = @u AND clave = @clave RETURNING storage_key",
            new { u = u.Valor, clave },
            ct))];

    public Task GuardarDocumentoIdentidad(UsuarioId u, string clave, string llave, byte[] sha, string mime, int bytes, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO seguridad.documento_identidad (usuario_id, clave, storage_key, sha256, mime, bytes)
            VALUES (@u, @clave, @llave, @sha, @mime, @bytes)
            """,
            new { u = u.Valor, clave, llave, sha, mime, bytes },
            ct));

    public Task EnviarIdentidad(UsuarioId u, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO seguridad.validacion_identidad (usuario_id, estado) VALUES (@u, 'por_revisar')
            ON CONFLICT (usuario_id) DO UPDATE SET estado = 'por_revisar', motivo = NULL, revisada_por = NULL, revisada_en = NULL, enviada_en = now(),
                                                  version = validacion_identidad.version + 1
            """,
            new { u = u.Valor },
            ct));

    private sealed record FilaIdentidadResumen(
        long UsuarioId, string TipoPersona, string Nombre, string? Identificador, string Correo, string Estado, DateTime? EnviadaEn, string? Decidio, DateTime? DecididaEn);

    private static IdentidadResumen AIdentidad(FilaIdentidadResumen f) => new(
        f.UsuarioId, f.TipoPersona, f.Nombre, f.Identificador, f.Correo, f.Estado, f.EnviadaEn is { } e ? Utc(e) : null, f.Decidio, f.DecididaEn is { } d ? Utc(d) : null);

    private static readonly string SelectIdentidad =
        $"""
        SELECT u.usuario_id, p.tipo_persona::text AS tipo_persona, {NombreDe("p")} AS nombre,
               CASE WHEN p.tipo_persona = 'moral' THEN coalesce(p.rfc, p.rfc_declarado)
                    ELSE coalesce(p.curp, p.curp_declarada)::text END AS identificador,
               u.correo::text AS correo, CASE WHEN u.identidad_probada THEN 'validada' ELSE coalesce(v.estado, 'sin_enviar') END AS estado, v.enviada_en,
               CASE WHEN rev.usuario_id IS NOT NULL THEN {NombreDe("gp")} END AS decidio,
               CASE WHEN rev.usuario_id IS NOT NULL THEN v.revisada_en END AS decidida_en
          FROM seguridad.usuario u
          JOIN seguridad.rol r ON r.rol_id = u.rol_id AND r.base IN ('CIU', 'MOR')
          JOIN padron.persona p USING (persona_id)
          LEFT JOIN seguridad.validacion_identidad v ON v.usuario_id = u.usuario_id
          -- #721: quién decidió. Si la probó otro camino (un trámite, el folio de un recibo), lo último del Gestor ya no vale.
          LEFT JOIN seguridad.usuario rev ON rev.usuario_id = v.revisada_por AND (v.estado = 'validada' OR NOT u.identidad_probada)
          LEFT JOIN padron.persona gp ON gp.persona_id = rev.persona_id
        """;

    /// <param name="estado"><c>por_revisar</c>, <c>observada</c>, <c>rechazada</c> o <c>todas</c> (las que aún no se validan).</param>
    /// <param name="tipo"><c>fisica</c>, <c>moral</c> o <c>null</c> para las dos.</param>
    public async Task<IReadOnlyList<IdentidadResumen>> IdentidadesPorValidar(string? buscar, string estado, string? tipo, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaIdentidadResumen>(Cmd(
            $"""
            {SelectIdentidad}
             WHERE NOT u.identidad_probada AND u.estado = 'verificada'
               AND (@estado = 'todas' OR v.estado = @estado)
               AND (@tipo::text IS NULL OR p.tipo_persona::text = @tipo)
               AND (@buscar::text IS NULL OR u.correo = @buscar::text::citext OR p.curp_declarada = upper(@buscar) OR p.rfc_declarado = upper(@buscar))
             ORDER BY v.enviada_en NULLS LAST, u.usuario_id LIMIT 100
            """,
            new { buscar, estado, tipo },
            ct))).Select(AIdentidad)];

    public async Task<(FilaIdentidadDetalle Detalle, IdentidadResumen Resumen)?> IdentidadDetalle(UsuarioId u, CancellationToken ct = default)
    {
        var r = await Conexion.QuerySingleOrDefaultAsync<FilaIdentidadResumen>(Cmd($"{SelectIdentidad} WHERE u.usuario_id = @u", new { u = u.Valor }, ct));
        if (r is null)
        {
            return null;
        }
        var d = await Conexion.QuerySingleAsync<FilaIdentidadDetalle>(Cmd(
            $"""
            SELECT {NombreDe("rep")} AS representante, {NombreDe("pad")} AS en_padron,
                   EXISTS (SELECT 1 FROM seguridad.usuario o WHERE o.persona_id = pad.persona_id AND o.usuario_id <> u.usuario_id) AS cuenta_previa,
                   v.motivo,
                   (SELECT c.resultado FROM seguridad.consulta_curp c
                     WHERE c.curp = coalesce(coalesce(rep.curp, rep.curp_declarada), p.curp, p.curp_declarada)) AS renapo
              FROM seguridad.usuario u
              JOIN padron.persona p USING (persona_id)
              LEFT JOIN padron.persona rep ON rep.persona_id = p.representante_id
              LEFT JOIN padron.persona pad ON pad.tipo_persona = p.tipo_persona
                    AND CASE WHEN p.tipo_persona = 'moral' THEN pad.rfc = p.rfc_declarado ELSE pad.curp = p.curp_declarada END
              LEFT JOIN seguridad.validacion_identidad v ON v.usuario_id = u.usuario_id
             WHERE u.usuario_id = @u
            """,
            new { u = u.Valor },
            ct));
        static string? Vacio(string? s) => string.IsNullOrEmpty(s) ? null : s;
        return (d with { Representante = Vacio(d.Representante), EnPadron = Vacio(d.EnPadron) }, AIdentidad(r));
    }

    private sealed record FilaArchivoIdentidad(string StorageKey, string Mime);

    public async Task<(string Llave, string Mime)?> ArchivoIdentidad(UsuarioId u, string clave, CancellationToken ct = default) =>
        await Conexion.QueryFirstOrDefaultAsync<FilaArchivoIdentidad>(Cmd(
            "SELECT storage_key, mime FROM seguridad.documento_identidad WHERE usuario_id = @u AND clave = @clave ORDER BY documento_id DESC LIMIT 1",
            new { u = u.Valor, clave },
            ct)) is { } f ? (f.StorageKey, f.Mime) : null;

    public Task GuardarDecisionIdentidad(UsuarioId u, string estado, string? motivo, UsuarioId por, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO seguridad.validacion_identidad (usuario_id, estado, motivo, revisada_por, revisada_en)
            VALUES (@u, @estado, @motivo, @por, now())
            ON CONFLICT (usuario_id) DO UPDATE
               SET estado = excluded.estado, motivo = excluded.motivo, revisada_por = excluded.revisada_por, revisada_en = now(),
                   version = validacion_identidad.version + 1
            """,
            new { u = u.Valor, estado, motivo, por = por.Valor },
            ct));

    /// <summary>
    /// Al autorizar un alta o cambio de propietario con expediente revisado, queda probado quién es el solicitante que lo
    /// pidió a su nombre. Regresa el motivo si no se puede.
    /// </summary>
    public Task<string?> ConfirmarIdentidad(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd(
            """
            SELECT seguridad.probar_identidad(u.usuario_id)
              FROM tramites.tramite t JOIN seguridad.usuario u ON u.usuario_id = t.solicitante_id AND u.persona_id = t.titular_id
             WHERE t.tramite_id = @id AND NOT u.identidad_probada
            UNION ALL
            -- RF-MOR-04 / RF-MOV-10: el titular es otra persona.
            SELECT padron.confirmar_titular(@id)
            """,
            new { id = tramite.Valor },
            ct));
}
