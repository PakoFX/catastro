using Catastro.Core;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <param name="PersonaId">La persona física: la de la cuenta o, en una moral, su representante.</param>
public sealed record CurpPorConsultar(long PersonaId, string Curp, string Nombre);

/// <summary>RF-CTA-05 (0076): consultas de CURP a RENAPO. Las escribe el worker (PgSistema).</summary>
public sealed partial class PgTx
{
    /// <summary>La CURP declarada (o la del padrón) de la cuenta y el nombre a comparar; <c>null</c> si no hay.</summary>
    public Task<CurpPorConsultar?> CurpPorConsultar(UsuarioId u, CancellationToken ct = default) =>
        Conexion.QuerySingleOrDefaultAsync<CurpPorConsultar?>(Cmd(
            """
            SELECT f.persona_id, coalesce(f.curp, f.curp_declarada) AS curp,
                   concat_ws(' ', f.nombres, f.apellido_paterno, f.apellido_materno) AS nombre
              FROM seguridad.usuario u
              JOIN padron.persona p USING (persona_id)
              JOIN padron.persona f ON f.persona_id = coalesce(p.representante_id, p.persona_id)
             WHERE u.usuario_id = @u AND coalesce(f.curp, f.curp_declarada) IS NOT NULL
            """,
            new { u = u.Valor },
            ct));

    /// <summary>
    /// Guarda la llamada en <c>validacion_externa</c> y el resultado vigente de la CURP. Una falla del proveedor
    /// (<paramref name="resultado"/> = <c>sin_respuesta</c>) nunca pisa una respuesta real de RENAPO. Si coincide,
    /// marca la CURP como verificada en el padrón.
    /// </summary>
    public async Task GuardarConsultaCurp(
        CurpPorConsultar c, string proveedor, string resultado, string resultadoLlamada, string? requestId, string respuesta,
        int latenciaMs, CancellationToken ct = default)
    {
        await Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO tramites.validacion_externa (persona_id, proveedor, operacion, request_id, resultado, respuesta, latencia_ms)
            VALUES (@persona, @proveedor, 'curp', @requestId, @resultadoLlamada, @respuesta::jsonb, @latenciaMs);

            INSERT INTO seguridad.consulta_curp AS c (curp, resultado, proveedor)
            VALUES (@curp, @resultado, @proveedor)
            ON CONFLICT (curp) DO UPDATE SET resultado = EXCLUDED.resultado, proveedor = EXCLUDED.proveedor, consultada_en = now()
             WHERE EXCLUDED.resultado <> 'sin_respuesta' OR c.resultado = 'sin_respuesta';

            UPDATE padron.persona SET curp_verificada_en = now()
             WHERE @resultado = 'coincide' AND coalesce(curp, curp_declarada) = @curp;
            """,
            new { persona = c.PersonaId, curp = c.Curp, proveedor, resultado, resultadoLlamada, requestId, respuesta, latenciaMs },
            ct));
    }
}
