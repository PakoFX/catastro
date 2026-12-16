using System.Globalization;
using Catastro.Api.Dominio.Predios;
using Catastro.Core;
using Catastro.Core.Cuentas;
using Catastro.Core.Pagos;
using Catastro.Core.Valores;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary>Predial en línea, bienes exentos y predios de otra persona (0042).</summary>
public sealed partial class PgTx
{
    private sealed record FilaBimestre(long HistorialId, short Ejercicio, short Periodo, decimal Saldo,
        decimal ImporteBase, decimal Recargos, decimal Descuentos, decimal Pagado);

    public Task<bool> PredioExento(PredioId predio, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT exento FROM cartografia.predio WHERE predio_id = @predio", new { predio = predio.Valor }, ct));

    /// <summary>
    /// Bimestres con saldo, del más viejo al más nuevo. Si todos los dueños de hoy llegaron por un trámite, solo desde que
    /// adquirieron; los que vienen de la carga del padrón deben todo. Lo prescrito (más de 30 bimestres, 0048) no se cobra.
    /// </summary>
    public async Task<IReadOnlyList<BimestreAdeudado>> BimestresAdeudados(PredioId predio, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaBimestre>(Cmd(
            """
            WITH duenos AS (SELECT persona_id FROM padron.propietario_predio WHERE predio_id = @predio AND upper_inf(vigencia)),
                 filas AS (SELECT v.* FROM padron.propietario_predio v JOIN duenos USING (persona_id) WHERE v.predio_id = @predio),
                 desde AS (SELECT CASE WHEN bool_or(tramite_id IS NULL) THEN '-infinity'::date ELSE coalesce(min(lower(vigencia)), '-infinity') END AS f FROM filas)
            SELECT h.historial_id, h.ejercicio, h.periodo, h.saldo, h.importe_base, h.recargos, h.descuentos, h.pagado
              FROM padron.historial_predial h, desde
             WHERE h.predio_id = @predio AND h.saldo > 0 AND NOT padron.predial_prescrito(h.ejercicio, h.periodo)
               AND (make_date(h.ejercicio, h.periodo * 2 - 1, 1) + interval '2 months')::date > coalesce(desde.f, '-infinity'::date)
             ORDER BY h.ejercicio, h.periodo
            """,
            new { predio = predio.Valor },
            ct))).Select(f => new BimestreAdeudado(f.HistorialId, f.Ejercicio, f.Periodo, Dinero.Nuevo(f.Saldo))
            {
                Desglose = new DesglosePredial(f.ImporteBase, f.Recargos, f.Descuentos, f.Pagado),
            })];

    public Task BloquearPredial(PredioId predio, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd("SELECT pg_advisory_xact_lock(hashtextextended('predial:' || @predio, 0))", new { predio = predio.Valor }, ct));

    internal async Task<PredioId?> PredioDelPagoPredial(string folio, CancellationToken ct) =>
        await Conexion.QuerySingleOrDefaultAsync<long?>(Cmd(
            """
            SELECT tp.predio_id FROM tramites.tramite t JOIN tramites.tramite_predio tp USING (tramite_id)
             WHERE t.folio = @folio AND t.tipo = 'predial'
            """, new { folio }, ct)) is { } id ? new PredioId(id) : null;

    internal Task<bool> PredialConIntento(PredioId predio, long[] bimestres, string? folio, CancellationToken ct) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT pagos.predial_con_intento(@predio, @bimestres, @folio)", new { predio = predio.Valor, bimestres, folio }, ct));

    internal async Task<long[]> BimestresDeOrden(OrdenPagoId orden, CancellationToken ct) =>
        [.. await Conexion.QueryAsync<long>(Cmd(
            "SELECT historial_id FROM pagos.orden_pago_concepto WHERE orden_pago_id = @id AND historial_id IS NOT NULL",
            new { id = orden.Valor }, ct))];

    public Task<bool> PredialDeOtro(PredioId predio, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd("SELECT tramites.predial_de_otro(@predio)", new { predio = predio.Valor }, ct));

    public Task<OrdenPago> CrearOrdenPredial(TramiteId tramite, IReadOnlyList<BimestreAdeudado> bimestres, DateTimeOffset limite, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bimestres);
        IReadOnlyList<Concepto> conceptos = [.. bimestres.Select(b => new Concepto(
            0, string.Create(CultureInfo.InvariantCulture, $"Predial {b.Ejercicio}, bimestre {b.Periodo}"), b.Saldo, "MXN", b.Id)
        {
            DesglosePredial = b.Desglose,
        })];
        return CrearOrden(tramite, conceptos, Cobro.MontoOrden(conceptos), limite, ct);
    }

    public async Task GenerarPredial(TramiteId tramite, CancellationToken ct = default)
    {
        if (await Conexion.ExecuteScalarAsync<int>(Cmd("SELECT padron.generar_predial(@id)", new { id = tramite.Valor }, ct)) > 0)
        {
            // La ficha y «Mis predios» leen el adeudo de una vista: se refresca después de confirmar, como al pagar.
            await Encolar(new Core.Puertos.RefrescarAdeudos(), null, ct);
        }
    }

    /// <summary>Abona todo o nada. Regresa el motivo si algún bimestre ya cambió.</summary>
    public Task<string?> AbonarPredial(OrdenPagoId orden, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd("SELECT padron.abonar_predial(@id)", new { id = orden.Valor }, ct));

    /// <summary>
    /// Refresca el adeudo de la ficha y deja agendado el refresco del siguiente bimestre, cuando prescribe uno más
    /// (0049). Si ya hay uno agendado no agrega otro.
    /// </summary>
    public async Task RefrescarAdeudos(CancellationToken ct = default)
    {
        await Conexion.ExecuteAsync(Cmd("SELECT auditoria.refrescar_vistas('predial')", null, ct));
        await Conexion.ExecuteAsync(Cmd("SELECT padron.agendar_refresco_adeudos()", null, ct));
    }

    // -----------------------------------------------------------------
    // Bienes exentos y titulares que no son quien pide
    // -----------------------------------------------------------------

    /// <summary>Persona provisional: pasa al padrón (o es la que ya está) al autorizarse el alta.</summary>
    public async Task<PersonaId> CrearPersonaProvisional(NuevaPersonaFisica? fisica, NuevaPersonaMoral? moral, CancellationToken ct = default)
    {
        var f = fisica ?? moral?.Representante ?? throw new ArgumentNullException(nameof(fisica));
        var id = await Conexion.ExecuteScalarAsync<long>(Cmd(
            """
            SELECT padron.crear_persona_provisional('fisica', @nombre, @paterno, @materno, NULL, NULL, @curp, @rfc)
            """,
            new { nombre = f.Nombre, paterno = f.PrimerApellido, materno = f.SegundoApellido, curp = f.Curp.Valor, rfc = f.Rfc?.Valor },
            ct));
        if (moral is not null)
        {
            id = await Conexion.ExecuteScalarAsync<long>(Cmd(
                """
                SELECT padron.crear_persona_provisional('moral', NULL, NULL, NULL, @razon, @rep, NULL, @rfc)
                """,
                new { razon = moral.RazonSocial, rep = id, rfc = moral.Rfc.Valor },
                ct));
        }
        return new PersonaId(id);
    }

    public Task MarcarDeOficio(string folio, string tipoRegistro, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            UPDATE tramites.tramite SET de_oficio = true WHERE folio = @folio;
            UPDATE cartografia.predio SET tipo_registro = @tipoRegistro::text::catalogo.tipo_registro
             WHERE predio_id IN (SELECT predio_id FROM tramites.tramite_predio JOIN tramites.tramite USING (tramite_id) WHERE folio = @folio)
            """,
            new { folio, tipoRegistro },
            ct));

    public Task<bool> EsDeOficio(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd("SELECT de_oficio FROM tramites.tramite WHERE tramite_id = @id", new { id = tramite.Valor }, ct));

    // -----------------------------------------------------------------
    // Seguir predios ajenos (RF-MOR-03)
    // -----------------------------------------------------------------

    private sealed record FilaSeguimiento(long SeguimientoId, string Clave, string Motivo, string Estado, DateTime CreadoEn);

    private sealed record FilaSeguimientoDueno(long SeguimientoId, string Clave, string Quien, string Motivo, string Estado, DateTime CreadoEn);

    public Task<string?> PedirSeguimiento(string clave, string motivo, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd("SELECT padron.pedir_seguimiento(@clave, @motivo)", new { clave, motivo }, ct));

    // Sin los permisos para vincular (#638): quien los pide no conoce la clave, y no se le dice antes de que acepten.
    public async Task<IReadOnlyList<Seguimiento>> MisSeguimientos(CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaSeguimiento>(Cmd(
            "SELECT seguimiento_id, clave, motivo, estado, creado_en FROM padron.seguimiento WHERE usuario_id = seguridad.usuario_actual() AND medio IS NULL ORDER BY creado_en DESC LIMIT 100",
            null,
            ct))).Select(f => new Seguimiento(f.SeguimientoId, f.Clave, null, f.Motivo, f.Estado, Utc(f.CreadoEn)))];

    public async Task<IReadOnlyList<Seguimiento>> SeguimientosDeMisPredios(CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaSeguimientoDueno>(Cmd("SELECT * FROM padron.seguimientos_de_mis_predios()", null, ct)))
            .Select(f => new Seguimiento(f.SeguimientoId, f.Clave, f.Quien, f.Motivo, f.Estado, Utc(f.CreadoEn)))];

    public Task<string?> DecidirSeguimiento(long id, string estado, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd("SELECT padron.decidir_seguimiento(@id, @estado)", new { id, estado }, ct));
}
