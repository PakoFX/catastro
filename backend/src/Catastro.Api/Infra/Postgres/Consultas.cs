using Catastro.Api.Dominio.Tramites;
using Catastro.Core;
using Catastro.Core.Tramites;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary>#923 (RF-CAS-07): consultas del ciudadano con un Gestor (0310). Lee con RLS; escribe por funciones.</summary>
public sealed partial class PgTx
{
    // En el orden de las columnas de SelectConsulta (Dapper construye el record por posición).
    internal sealed record FilaConsulta(
        long Id, string? Folio, string? Tipo, string Estado, DateTime CreadaEn, DateTime? CerradaEn, string? NotaCierre,
        string? Solicitante, string? Gestor, bool Mia, bool EsperaGestor, DateTime UltimoEn, int? DiasSinRespuesta, int DelCiudadano);

    internal sealed record FilaMensaje(long Id, bool DelPersonal, string Texto, string? Enlace, DateTime CreadoEn, string? Autor);

    // Nombres solo para el personal; «mia» = la atiende quien pregunta (o está libre y quien pregunta es Gestor).
    private const string SelectConsulta =
        """
        SELECT c.consulta_id AS id, t.folio, t.tipo::text AS tipo, c.estado, c.creada_en, c.cerrada_en, c.nota_cierre,
               CASE WHEN seguridad.rol_actual() IN ('GES', 'DIR', 'ADM') THEN (
                   SELECT nullif(coalesce(p.razon_social, concat_ws(' ', p.nombres, p.apellido_paterno, p.apellido_materno)), '')
                     FROM seguridad.usuario us JOIN padron.persona p ON p.persona_id = us.persona_id
                    WHERE us.usuario_id = c.solicitante_id) END AS solicitante,
               CASE WHEN seguridad.rol_actual() IN ('GES', 'DIR', 'ADM') THEN (
                   SELECT nullif(concat_ws(' ', p.nombres, p.apellido_paterno, p.apellido_materno), '')
                     FROM seguridad.usuario ug JOIN padron.persona p ON p.persona_id = ug.persona_id
                    WHERE ug.usuario_id = tramites.consulta_gestor(c.consulta_id)) END AS gestor,
               seguridad.rol_actual() = 'GES'
                   AND coalesce(tramites.consulta_gestor(c.consulta_id), seguridad.usuario_actual()) = seguridad.usuario_actual() AS mia,
               NOT u.del_personal AS espera_gestor, u.creado_en AS ultimo_en,
               CASE WHEN c.estado = 'abierta' AND NOT u.del_personal
                    THEN -tramites.dias_habiles_hasta((u.creado_en AT TIME ZONE 'America/Mexico_City')::date) END AS dias_sin_respuesta,
               (SELECT count(*)::int FROM tramites.consulta_mensaje m WHERE m.consulta_id = c.consulta_id AND NOT m.del_personal) AS del_ciudadano
          FROM tramites.consulta c
          LEFT JOIN tramites.tramite t ON t.tramite_id = c.tramite_id
          CROSS JOIN LATERAL (SELECT m.del_personal, m.creado_en FROM tramites.consulta_mensaje m
                               WHERE m.consulta_id = c.consulta_id ORDER BY m.mensaje_id DESC LIMIT 1) u
        """;

    /// <summary>Las consultas visibles: abiertas primero; entre ellas, las que esperan respuesta desde hace más.</summary>
    internal async Task<IReadOnlyList<FilaConsulta>> Consultas(bool soloAbiertas, CancellationToken ct = default) =>
        [.. await Conexion.QueryAsync<FilaConsulta>(Cmd(
            SelectConsulta + """

             WHERE (NOT @soloAbiertas OR c.estado = 'abierta')
             ORDER BY c.estado = 'abierta' DESC, (c.estado = 'abierta' AND NOT u.del_personal) DESC,
                      CASE WHEN NOT u.del_personal THEN u.creado_en END, u.creado_en DESC, c.consulta_id DESC
             LIMIT 200
            """,
            new { soloAbiertas },
            ct))];

    internal Task<FilaConsulta?> Consulta(long id, CancellationToken ct = default) =>
        Conexion.QuerySingleOrDefaultAsync<FilaConsulta>(Cmd(SelectConsulta + "\n WHERE c.consulta_id = @id", new { id }, ct));

    internal async Task<IReadOnlyList<FilaMensaje>> MensajesConsulta(long id, CancellationToken ct = default) =>
        [.. await Conexion.QueryAsync<FilaMensaje>(Cmd(
            """
            SELECT m.mensaje_id AS id, m.del_personal, m.texto, m.enlace, m.creado_en,
                   CASE WHEN seguridad.rol_actual() IN ('GES', 'DIR', 'ADM') THEN (
                       SELECT nullif(coalesce(p.razon_social, concat_ws(' ', p.nombres, p.apellido_paterno, p.apellido_materno)), '')
                         FROM seguridad.usuario ua JOIN padron.persona p ON p.persona_id = ua.persona_id
                        WHERE ua.usuario_id = m.autor_id) END AS autor
              FROM tramites.consulta_mensaje m
             WHERE m.consulta_id = @id
             ORDER BY m.mensaje_id
            """,
            new { id },
            ct))];

    internal async Task<(string Resultado, long? Id)> AbrirConsulta(string? folio, string texto, CancellationToken ct = default) =>
        await Conexion.QuerySingleAsync<(string, long?)>(Cmd(
            "SELECT resultado, consulta_id FROM tramites.abrir_consulta(@folio, @texto)", new { folio, texto }, ct));

    internal Task<string> EscribirConsulta(long id, string texto, string? enlace, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string>(Cmd(
            "SELECT tramites.escribir_consulta(@id, @texto, @enlace)", new { id, texto, enlace }, ct))!;

    internal Task<string> CerrarConsulta(long id, string? nota, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string>(Cmd("SELECT tramites.cerrar_consulta(@id, @nota)", new { id, nota }, ct))!;

    /// <summary>A quién avisar: el correo del Gestor que la atiende y el del ciudadano (verificado y activo).</summary>
    internal async Task<(string? Gestor, string? Ciudadano)> CorreosConsulta(long id, CancellationToken ct = default) =>
        await Conexion.QuerySingleOrDefaultAsync<(string?, string?)>(Cmd(
            "SELECT gestor, ciudadano FROM tramites.consulta_correos(@id)", new { id }, ct));
}
