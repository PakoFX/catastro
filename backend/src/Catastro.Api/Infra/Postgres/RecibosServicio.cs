using Catastro.Core;
using Catastro.Core.Recibos;
using Catastro.Core.Valores;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary>
/// <c>IRepoRecibosServicio</c>: contratos y recibos de luz, agua y predial por predio (<c>padron.v_recibos_predio</c>,
/// que respeta el RLS de <c>cartografia.predio</c>). Portado de infra/postgres/recibos_servicio.rs.
/// </summary>
public sealed partial class PgTx : IRepoRecibosServicio
{
    /// <summary>Fila de la vista con el periodo partido en fechas (<c>fin</c> exclusivo).</summary>
    private sealed class FilaReciboServicio
    {
        public long? Id { get; init; }
        public string Servicio { get; init; } = "";
        public string Proveedor { get; init; } = "";
        public string NumeroCuenta { get; init; } = "";
        public DateOnly Inicio { get; init; }
        public DateOnly Fin { get; init; }
        public DateOnly FechaEmision { get; init; }
        public DateOnly FechaLimite { get; init; }
        public decimal? Consumo { get; init; }
        public string? Unidad { get; init; }
        public decimal Importe { get; init; }
        public string Estado { get; init; } = "";
        public DateOnly? PagadoEn { get; init; }
        public string Origen { get; init; } = "";
        public bool ConArchivo { get; init; }

        public Recibo Dominio() => new(
            Id is { } i ? new ReciboServicioId(i) : null,
            EnumBd.Parse<TipoServicio>(Servicio),
            Proveedor,
            NumeroCuenta,
            new DatosRecibo(Inicio, Fin, FechaEmision, FechaLimite, Consumo, Dinero.Nuevo(Importe), EnumBd.Parse<EstadoRecibo>(Estado), PagadoEn),
            Unidad,
            EnumBd.Parse<OrigenRecibo>(Origen),
            ConArchivo);
    }

    private sealed class FilaContratoServicio
    {
        public long ContratoId { get; init; }
        public string Servicio { get; init; } = "";
        public string Clave { get; init; } = "";
        public string NumeroCuenta { get; init; } = "";
    }

    private sealed class FilaProveedorServicio
    {
        public short ProveedorId { get; init; }
        public string Clave { get; init; } = "";
        public string Servicio { get; init; } = "";
    }

    private const string ColumnasReciboServicio =
        """
        recibo_servicio_id AS id, servicio::text AS servicio, proveedor,
               numero_cuenta, lower(periodo) AS inicio, upper(periodo) AS fin,
               fecha_emision, fecha_limite, consumo, unidad,
               importe, estado, pagado_en, origen,
               archivo_key IS NOT NULL AS con_archivo
        """;

    public async Task<PredioId?> PredioDeRecibos(Guid uuid, CancellationToken ct = default) =>
        await Conexion.ExecuteScalarAsync<long?>(Cmd(
            "SELECT predio_id FROM cartografia.predio WHERE uuid_publico = @uuid", new { uuid }, ct)) is { } id
            ? new PredioId(id)
            : null;

    public async Task<IReadOnlyList<Contrato>> ContratosServicio(PredioId predio, CancellationToken ct = default)
    {
        var filas = await Conexion.QueryAsync<FilaContratoServicio>(Cmd(
            """
            SELECT c.contrato_id, ps.servicio::text AS servicio, ps.clave, c.numero_cuenta
              FROM padron.contrato_servicio c
              JOIN catalogo.proveedor_servicio ps USING (proveedor_id)
             WHERE c.predio_id = @predio AND upper_inf(c.vigencia)
             ORDER BY ps.servicio, c.contrato_id
            """,
            new { predio = predio.Valor },
            ct));
        return [.. filas.Select(c => new Contrato(new ContratoId(c.ContratoId), EnumBd.Parse<TipoServicio>(c.Servicio), c.Clave, c.NumeroCuenta))];
    }

    public async Task<IReadOnlyList<Recibo>> UltimosRecibos(PredioId predio, CancellationToken ct = default)
    {
        var filas = await Conexion.QueryAsync<FilaReciboServicio>(Cmd(
            $"""
            SELECT DISTINCT ON (servicio)
                   {ColumnasReciboServicio}
              FROM padron.v_recibos_predio
             WHERE predio_id = @predio
             ORDER BY servicio, lower(periodo) DESC
            """,
            new { predio = predio.Valor },
            ct));
        return [.. filas.Select(f => f.Dominio())];
    }

    public async Task<(IReadOnlyList<Recibo> Recibos, long Total)> RecibosServicio(PredioId predio, TipoServicio servicio, Pagina pagina, CancellationToken ct = default)
    {
        var args = new { predio = predio.Valor, servicio = EnumBd.Texto(servicio), limite = pagina.Limite, desplazamiento = pagina.Desplazamiento };
        var total = await Conexion.ExecuteScalarAsync<long>(Cmd(
            "SELECT count(*) FROM padron.v_recibos_predio WHERE predio_id = @predio AND servicio::text = @servicio", args, ct));
        var filas = await Conexion.QueryAsync<FilaReciboServicio>(Cmd(
            $"""
            SELECT {ColumnasReciboServicio}
              FROM padron.v_recibos_predio
             WHERE predio_id = @predio AND servicio::text = @servicio
             ORDER BY lower(periodo) DESC, numero_cuenta
             LIMIT @limite OFFSET @desplazamiento
            """,
            args,
            ct));
        return ([.. filas.Select(f => f.Dominio())], total);
    }

    public async Task<Proveedor?> ProveedorServicio(string clave, CancellationToken ct = default)
    {
        var p = await Conexion.QuerySingleOrDefaultAsync<FilaProveedorServicio>(Cmd(
            """
            SELECT proveedor_id, clave, servicio::text AS servicio
              FROM catalogo.proveedor_servicio WHERE clave = @clave AND activo AND servicio <> 'predial'
            """,
            new { clave },
            ct));
        return p is null ? null : new Proveedor(p.ProveedorId, p.Clave, EnumBd.Parse<TipoServicio>(p.Servicio));
    }

    public Task<bool> CuentaServicioValida(short proveedor, string cuenta, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT @cuenta ~ formato_cuenta AS ok FROM catalogo.proveedor_servicio WHERE proveedor_id = @proveedor",
            new { proveedor, cuenta },
            ct));

    public async Task<(ContratoId Contrato, PredioId Predio)?> ContratoPorCuenta(short proveedor, string cuenta, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<(long ContratoId, long PredioId)?>(Cmd(
            """
            SELECT contrato_id, predio_id FROM padron.contrato_servicio
             WHERE proveedor_id = @proveedor AND numero_cuenta = @cuenta AND upper_inf(vigencia)
            """,
            new { proveedor, cuenta },
            ct));
        return f is { } x ? (new ContratoId(x.ContratoId), new PredioId(x.PredioId)) : null;
    }

    public async Task<ContratoId> VincularContrato(PredioId predio, short proveedor, string cuenta, string? titular, UsuarioId usuario, CancellationToken ct = default) =>
        new(await Conexion.ExecuteScalarAsync<long>(Cmd(
            """
            INSERT INTO padron.contrato_servicio (predio_id, proveedor_id, numero_cuenta, titular_nombre, vinculado_por)
            VALUES (@predio, @proveedor, @cuenta, @titular, @usuario) RETURNING contrato_id
            """,
            new { predio = predio.Valor, proveedor, cuenta, titular, usuario = usuario.Valor },
            ct)));

    public Task<bool> PeriodoOcupado(ContratoId contrato, DateOnly inicio, DateOnly fin, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT EXISTS (SELECT 1 FROM padron.recibo_servicio
                            WHERE contrato_id = @contrato AND periodo && daterange(@inicio, @fin)) AS ocupado
            """,
            new { contrato = contrato.Valor, inicio, fin },
            ct));

    public async Task<ReciboServicioId> RegistrarReciboServicio(NuevoRecibo recibo, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(recibo);
        var d = recibo.Datos;
        return new(await Conexion.ExecuteScalarAsync<long>(Cmd(
            """
            INSERT INTO padron.recibo_servicio
                (contrato_id, periodo, fecha_emision, fecha_limite, consumo, importe, estado, pagado_en,
                 origen, lote_id, archivo_key, archivo_sha256)
            VALUES (@contrato, daterange(@inicio, @fin), @emision, @limite, @consumo, @importe, @estado::text::catalogo.estado_recibo, @pagado,
                    @origen::text::catalogo.origen_recibo, @lote, @llave, @sha)
            RETURNING recibo_servicio_id
            """,
            new
            {
                contrato = recibo.Contrato.Valor,
                inicio = d.PeriodoInicio,
                fin = d.PeriodoFin,
                emision = d.FechaEmision,
                limite = d.FechaLimite,
                consumo = d.Consumo,
                importe = d.Importe.ComoDecimal,
                estado = EnumBd.Texto(d.Estado),
                pagado = d.PagadoEn,
                origen = EnumBd.Texto(recibo.Origen),
                lote = recibo.Lote?.Valor,
                llave = recibo.Archivo?.Llave,
                sha = recibo.Archivo?.Sha256,
            },
            ct)));
    }

    public Task<bool> LoteCargado(byte[] sha256, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT EXISTS (SELECT 1 FROM auditoria.lote_carga WHERE archivo_sha256 = @sha256) AS si", new { sha256 }, ct));

    public async Task<LoteId> CrearLote(short proveedor, byte[] sha256, int registros, int rechazados, UsuarioId usuario, CancellationToken ct = default) =>
        new(await Conexion.ExecuteScalarAsync<long>(Cmd(
            """
            INSERT INTO auditoria.lote_carga (proveedor_id, archivo_sha256, registros, rechazados, cargado_por)
            VALUES (@proveedor, @sha256, @registros, @rechazados, @usuario) RETURNING lote_id
            """,
            new { proveedor, sha256, registros, rechazados, usuario = usuario.Valor },
            ct)));

    public Task<string?> ArchivoRecibo(PredioId predio, ReciboServicioId recibo, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd(
            "SELECT archivo_key FROM padron.v_recibos_predio WHERE predio_id = @predio AND recibo_servicio_id = @recibo",
            new { predio = predio.Valor, recibo = recibo.Valor },
            ct));
}
