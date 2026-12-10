using Catastro.Core;
using Catastro.Core.Tramites;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary><c>IRepoIne</c>: consultas de vigencia de la INE (DIO-8). RLS (0088) decide quién las ve y las hace.</summary>
public sealed partial class PgTx : IRepoIne
{
    private sealed record FilaPorConsultar(long SolicitanteId, string Tramite, string Documento, string? Validador, string? Curp, string Nombre);

    public async Task<DocumentoPorConsultar?> DocumentoPorConsultar(string folio, DocumentoId id, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaPorConsultar>(Cmd(
            $"""
            SELECT t.solicitante_id, t.estado::text AS tramite, d.estado::text AS documento, td.validador,
                   coalesce(p.curp, p.curp_declarada)::text AS curp, {NombreDe("p")} AS nombre
              FROM tramites.documento d
              JOIN tramites.tramite t USING (tramite_id)
              JOIN catalogo.tipo_documento td USING (tipo_documento_id)
              JOIN seguridad.usuario u ON u.usuario_id = t.solicitante_id
              JOIN padron.persona cuenta ON cuenta.persona_id = u.persona_id
              JOIN padron.persona p ON p.persona_id = CASE WHEN cuenta.tipo_persona = 'moral' THEN t.titular_id ELSE cuenta.persona_id END
             WHERE t.folio = @folio AND d.documento_id = @id
            """,
            new { folio, id = id.Valor },
            ct));
        return f is null ? null : new DocumentoPorConsultar(
            new UsuarioId(f.SolicitanteId), EnumBd.Parse<EstadoTramite>(f.Tramite), EnumBd.Parse<EstadoDocumento>(f.Documento), f.Validador,
            new PersonaCuenta(f.Curp, f.Nombre));
    }

    private sealed record FilaConsultaIne(long DocumentoId, string Resultado, bool Simulada, bool CoincideCurp, bool CoincideNombre, string Consulto, DateTime CreadoEn);

    private static ConsultaIne DeFila(FilaConsultaIne f) =>
        new(new DocumentoId(f.DocumentoId), EnumBd.Parse<ResultadoIne>(f.Resultado), f.Simulada, new CotejoIne(f.CoincideCurp, f.CoincideNombre), f.Consulto, Utc(f.CreadoEn));

    public async Task<ConsultaIne> GuardarConsultaIne(DocumentoId id, UsuarioId gestor, ResultadoIne resultado, bool simulada, CotejoIne cotejo, CancellationToken ct = default) =>
        DeFila(await Conexion.QuerySingleAsync<FilaConsultaIne>(Cmd(
            $"""
            WITH c AS (
                INSERT INTO tramites.consulta_ine (documento_id, consultado_por, resultado, simulada, coincide_curp, coincide_nombre)
                VALUES (@id, @gestor, @resultado, @simulada, @curp, @nombre)
                RETURNING documento_id, consultado_por, resultado, simulada, coincide_curp, coincide_nombre, creado_en)
            SELECT c.documento_id, c.resultado, c.simulada, c.coincide_curp, c.coincide_nombre, {NombreDe("p")} AS consulto, c.creado_en
              FROM c
              JOIN seguridad.usuario u ON u.usuario_id = c.consultado_por
              JOIN padron.persona p ON p.persona_id = u.persona_id
            """,
            new { id = id.Valor, gestor = gestor.Valor, resultado = EnumBd.Texto(resultado), simulada, curp = cotejo.Curp, nombre = cotejo.Nombre },
            ct)));

    public async Task<IReadOnlyList<ConsultaIne>?> ConsultasIne(string folio, CancellationToken ct = default)
    {
        if (!await Conexion.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS (SELECT 1 FROM tramites.tramite WHERE folio = @folio)", new { folio }, ct)))
        {
            return null;
        }
        var filas = await Conexion.QueryAsync<FilaConsultaIne>(Cmd(
            $"""
            SELECT c.documento_id, c.resultado, c.simulada, c.coincide_curp, c.coincide_nombre, {NombreDe("p")} AS consulto, c.creado_en
              FROM tramites.consulta_ine c
              JOIN tramites.documento d USING (documento_id)
              JOIN tramites.tramite t USING (tramite_id)
              JOIN seguridad.usuario u ON u.usuario_id = c.consultado_por
              JOIN padron.persona p ON p.persona_id = u.persona_id
             WHERE t.folio = @folio
             ORDER BY c.consulta_id DESC
            """,
            new { folio },
            ct));
        return [.. filas.Select(DeFila)];
    }
}
