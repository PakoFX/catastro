using Catastro.Core;
using Catastro.Core.Predios;
using Catastro.Core.Valores;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary>
/// <c>IRepoPredios</c> sobre la transacción (portado de infra/postgres/predios.rs). Todo pasa por RLS
/// (<c>set_config</c> ya hecho en <see cref="Pg.Iniciar"/>): aquí no se filtra por usuario, la base lo hace.
/// </summary>
public sealed partial class PgTx : IRepoPredios
{
    // Filas con propiedades: Dapper mapea por nombre de columna (snake_case → PascalCase).
    private sealed class FilaPredioMio
    {
        public Guid Uuid { get; init; }
        public string? Clave { get; init; }
        public string? Colonia { get; init; }
        public string? CalleFrente { get; init; }
        public string? NumeroPostal { get; init; }
        public decimal? SuperficieM2 { get; init; }
        public string Estado { get; init; } = "";
        public bool AlCorriente { get; init; }
        public string? CedulaFolio { get; init; }
        public DateOnly? CedulaVence { get; init; }
        public bool Propio { get; init; }
        public string? MovimientoFolio { get; init; }
        public string? MovimientoTipo { get; init; }
        public string? Impedimento { get; init; }

        public PredioMio Dominio() => new(
            Uuid, ClavePredio(Clave), Colonia, CalleFrente, NumeroPostal, SuperficieM2,
            EnumBd.Parse<EstadoPredio>(Estado), AlCorriente, CedulaFolio, CedulaVence, Propio, MovimientoFolio, MovimientoTipo, Impedimento);
    }

    private sealed class FilaPredioFicha
    {
        public Guid Uuid { get; init; }
        public string? Clave { get; init; }
        public string Estado { get; init; } = "";
        public string TipoPredio { get; init; } = "";
        public string Uso { get; init; } = "";
        public string TipoRegistro { get; init; } = "";
        public decimal? SuperficieM2 { get; init; }
        public decimal? SuperficieCalcM2 { get; init; }
        public string? Zona { get; init; }
        public string? Region { get; init; }
        public string? NombreRegion { get; init; }
        public string? Manzana { get; init; }
        public string? Colonia { get; init; }
        public string? CodigoPostal { get; init; }
        public string? CalleFrente { get; init; }
        public string? NumeroPostal { get; init; }
        public decimal? ValorSueloM2 { get; init; }
        public bool ValorAutorizado { get; init; }
        public string? NombreTitular { get; init; }
        public long? Copropietarios { get; init; }
        public decimal SaldoPredial { get; init; }
        public bool AlCorriente { get; init; }
        public string? CedulaFolio { get; init; }
        public DateOnly? CedulaVence { get; init; }
    }

    private sealed class FilaPredioEncontrado
    {
        public Guid Uuid { get; init; }
        public string? Clave { get; init; }
        public string? Colonia { get; init; }
        public string? CalleFrente { get; init; }
        public string? NumeroPostal { get; init; }
        public string Uso { get; init; } = "";
        public string Estado { get; init; } = "";
        public string? NombreTitular { get; init; }
        public long? Copropietarios { get; init; }
    }

    private sealed class FilaPredioGeo
    {
        public Guid Uuid { get; init; }
        public string? Clave { get; init; }
        public string Uso { get; init; } = "";
        public string Geojson { get; init; } = "";
        public string Categoria { get; init; } = "";
        public short Niveles { get; init; }
        public short Variante { get; init; }
        public double X0 { get; init; }
        public double Y0 { get; init; }
        public double X1 { get; init; }
        public double Y1 { get; init; }
    }

    private sealed class FilaPredioColonia
    {
        public long ColoniaId { get; init; }
        public string Nombre { get; init; } = "";
        public string CodigoPostal { get; init; } = "";
        public double X0 { get; init; }
        public double Y0 { get; init; }
        public double X1 { get; init; }
        public double Y1 { get; init; }
    }

    private sealed class FilaPredioCandidato
    {
        public long PredioId { get; init; }
        public long PropietarioId { get; init; }
        public string Medio { get; init; } = "";
    }

    private static ClaveCatastral? ClavePredio(string? c) => c is null ? null : ClaveCatastral.Nueva(c);

    /// <summary><c>%</c> y <c>_</c> del usuario se buscan literales.</summary>
    private static string PatronPredios(string texto) =>
        "%" + texto.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal) + "%";

    /// <summary>#688: busca por llave primaria. Solo con RLS, PostgreSQL recorre todos los predios.</summary>
    private const string SoloMisPredios = "predio_id = ANY (ARRAY(SELECT cartografia.mis_predios_ids()))";

    /// <summary>#1135: sin dueño vigente no hay trámites. El predio recibe a su dueño al autorizarse el alta.</summary>
    private static string ImpedimentoDe(string predio) =>
        $"""
        CASE WHEN EXISTS (SELECT 1 FROM padron.propietario_predio due WHERE due.predio_id = {predio}.predio_id AND upper_inf(due.vigencia)) THEN NULL
             WHEN {predio}.estado = 'en_tramite' THEN '{ImpedimentosPredio.Alta}'
             ELSE '{ImpedimentosPredio.SinDueno}' END
        """;

    private static readonly string SelectPredioMio =
        $"""
        SELECT m.uuid_publico AS uuid, m.clave_catastral::text AS clave, m.colonia, m.calle_frente, m.numero_postal,
               m.superficie_m2, m.estado::text AS estado, m.al_corriente, m.cedula_folio, m.cedula_vence,
               mio.propio, mov.folio AS movimiento_folio,
               -- #1135: el cambio que pidió otra persona frena los movimientos del dueño; se le dice sin el folio ajeno.
               coalesce(mov.tipo, CASE WHEN mio.propio AND tramites.cambio_en_curso(ARRAY[m.predio_id]) THEN 'cambio_propietario' END) AS movimiento_tipo,
               {ImpedimentoDe("m")} AS impedimento
          FROM cartografia.v_mis_predios m
         CROSS JOIN LATERAL (
              SELECT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                              WHERE pp.predio_id = m.predio_id AND pp.persona_id = seguridad.dueno_actual()
                                AND upper_inf(pp.vigencia)) AS propio) mio
          -- #1072: el movimiento abierto que impide pedir cédula o constancia (los mismos que revisa SolicitarTramite,
          -- con la misma RLS); si hay varios, primero la fusión, subdivisión o baja, que también frena otro movimiento.
          LEFT JOIN LATERAL (
              SELECT t.folio, t.tipo::text AS tipo
                FROM tramites.tramite_predio tp JOIN tramites.tramite t USING (tramite_id)
               WHERE tp.predio_id = m.predio_id AND t.tipo IN ('alta', 'fusion', 'subdivision', 'baja', 'cambio_propietario')
                 AND t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado')
               ORDER BY t.tipo = 'cambio_propietario', t.folio DESC
               LIMIT 1) mov ON true
        """;

    public async Task<IReadOnlyList<PredioMio>> MisPredios(CancellationToken ct = default)
    {
        var filas = await Conexion.QueryAsync<FilaPredioMio>(Cmd(
            SelectPredioMio + " WHERE m." + SoloMisPredios + " ORDER BY m.clave_catastral", null, ct));
        return [.. filas.Select(f => f.Dominio())];
    }

    public async Task<PredioMio?> MiPredio(PredioId predioId, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaPredioMio>(Cmd(
            SelectPredioMio + " WHERE m.predio_id = @id",
            new { id = predioId.Valor },
            ct));
        return f?.Dominio();
    }

    public async Task<FichaPredio?> FichaPredio(Guid uuid, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaPredioFicha>(Cmd(
            """
            SELECT f.uuid_publico AS uuid, f.clave_catastral::text AS clave, f.estado::text AS estado,
                   f.tipo_predio::text AS tipo_predio, f.uso::text AS uso, f.tipo_registro::text AS tipo_registro,
                   f.superficie_m2, f.superficie_calc_m2, f.zona::text AS zona,
                   f.region_numero::text AS region, f.manzana_numero::text AS manzana, f.colonia,
                   (SELECT r.nombre FROM cartografia.region r WHERE r.zona = f.zona AND r.numero = f.region_numero) AS nombre_region,
                   f.codigo_postal::text AS codigo_postal, f.calle_frente, f.numero_postal, f.valor_suelo_m2,
                   f.valor_autorizado, f.nombre_titular, f.copropietarios,
                   greatest(f.saldo_predial, 0) AS saldo_predial, f.al_corriente,
                   ce.folio AS cedula_folio, ce.fecha_vencimiento AS cedula_vence
              FROM cartografia.v_predio_ficha f
              LEFT JOIN tramites.cedula_catastral ce ON ce.predio_id = f.predio_id AND ce.estado = 'vigente'
             WHERE f.uuid_publico = @uuid
            """,
            new { uuid },
            ct));
        return f is null ? null : new FichaPredio
        {
            Uuid = f.Uuid,
            Clave = ClavePredio(f.Clave),
            Estado = EnumBd.Parse<EstadoPredio>(f.Estado),
            TipoPredio = EnumBd.Parse<TipoPredio>(f.TipoPredio),
            Uso = EnumBd.Parse<UsoPredio>(f.Uso),
            TipoRegistro = EnumBd.Parse<TipoRegistro>(f.TipoRegistro),
            SuperficieM2 = f.SuperficieM2,
            SuperficieCalcM2 = f.SuperficieCalcM2,
            Zona = f.Zona,
            Region = f.Region,
            NombreRegion = f.NombreRegion,
            Manzana = f.Manzana,
            Colonia = f.Colonia,
            CodigoPostal = f.CodigoPostal,
            CalleFrente = f.CalleFrente,
            NumeroPostal = f.NumeroPostal,
            ValorSueloM2 = f.ValorSueloM2 is { } v ? Dinero.Nuevo(v) : null,
            ValorAutorizado = f.ValorAutorizado,
            Titular = f.NombreTitular is { } n ? ReglasPredio.TitularCon(n, f.Copropietarios ?? 0) : null,
            SaldoPredial = Dinero.Nuevo(f.SaldoPredial),
            AlCorriente = f.AlCorriente,
            CedulaFolio = f.CedulaFolio,
            CedulaVence = f.CedulaVence,
        };
    }

    public async Task<Pagina<PredioEncontrado>> BuscarPredios(FiltroPredios filtro, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filtro);
        var texto = filtro.TextoBuscado;
        var args = new
        {
            patron = texto is null ? null : PatronPredios(texto),
            prefijo = filtro.PrefijoClave is { } clave ? clave + "%" : null,
            patronCalle = filtro.CalleYNumero is { } cn ? PatronPredios(cn.Calle) : null,
            numero = filtro.CalleYNumero?.Numero,
            colonia = filtro.ColoniaId,
            zona = filtro.Zona is { } zona ? EnumBd.Texto(zona) : null,
            uso = filtro.Uso is { } uso ? EnumBd.Texto(uso) : null,
            tipoRegistro = filtro.TipoRegistro is { } registro ? EnumBd.Texto(registro) : null,
            limite = (long)filtro.PorPagina,
            desplazamiento = filtro.Desplazamiento,
        };
        // Primero los ids de la página sobre las tablas base (calles y colonias son pocas; personas, un barrido
        // de ~140,000 nombres) y después la ficha solo de esos. Filtrar sobre la vista calculaba titular, adeudo y
        // valor de suelo de los 184,000 predios antes de descartar: más de 5 min en el visor (RF-MAP).
        const string coincide =
            """
            WITH coincide AS (
                SELECT p.predio_id FROM cartografia.predio p
                 WHERE @patron::text IS NULL OR p.clave_catastral LIKE @prefijo
                UNION
                SELECT p.predio_id
                  FROM cartografia.calle ca
                  JOIN cartografia.tramo_calle tc ON tc.calle_id = ca.calle_id
                  JOIN cartografia.predio p ON p.tramo_frente_id = tc.tramo_id
                 WHERE cartografia.sin_acentos(ca.nombre) ILIKE cartografia.sin_acentos(@patron)
                UNION
                -- #717: «Magnolia 114»: la calle con el resto del texto y el número de la casa.
                SELECT p.predio_id
                  FROM cartografia.calle ca
                  JOIN cartografia.tramo_calle tc ON tc.calle_id = ca.calle_id
                  JOIN cartografia.predio p ON p.tramo_frente_id = tc.tramo_id
                 WHERE @patronCalle::text IS NOT NULL
                   AND cartografia.sin_acentos(ca.nombre) ILIKE cartografia.sin_acentos(@patronCalle)
                   AND upper(p.numero_postal) = upper(@numero)
                UNION
                SELECT p.predio_id
                  FROM cartografia.colonia c JOIN cartografia.predio p ON p.colonia_id = c.colonia_id
                 WHERE cartografia.sin_acentos(c.nombre) ILIKE cartografia.sin_acentos(@patron)
                UNION
                SELECT pp.predio_id
                  FROM padron.persona pe JOIN padron.propietario_predio pp ON pp.persona_id = pe.persona_id
                 WHERE upper_inf(pp.vigencia)
                   AND cartografia.sin_acentos(coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)))
                       ILIKE cartografia.sin_acentos(@patron)
            )
            """;
        const string filtrados =
            """
              FROM coincide k JOIN cartografia.predio p USING (predio_id)
              LEFT JOIN cartografia.manzana m ON m.manzana_id = p.manzana_id
              LEFT JOIN cartografia.region r ON r.region_id = m.region_id
             WHERE (@colonia::bigint IS NULL OR p.colonia_id = @colonia)
               AND (@zona::catalogo.tipo_zona IS NULL OR coalesce(p.tipo_zona, r.tipo_zona) = @zona::catalogo.tipo_zona)
               AND (@uso::catalogo.uso_predio IS NULL OR p.uso = @uso::catalogo.uso_predio)
               AND (@tipoRegistro::catalogo.tipo_registro IS NULL OR p.tipo_registro = @tipoRegistro::catalogo.tipo_registro)
            """;
        var ids = (await Conexion.QueryAsync<(long Id, long Total)>(Cmd(
            coincide + "SELECT p.predio_id AS id, count(*) OVER () AS total" + filtrados +
            """

             ORDER BY p.clave_catastral NULLS LAST, p.predio_id
             LIMIT @limite OFFSET @desplazamiento
            """,
            args,
            ct))).ToList();
        if (ids.Count == 0)
        {
            // Sin resultados, o una página más allá del final: ahí el total se cuenta aparte.
            var cuenta = filtro.Desplazamiento == 0
                ? 0
                : await Conexion.ExecuteScalarAsync<long>(Cmd(coincide + "SELECT count(*)" + filtrados, args, ct));
            return new Pagina<PredioEncontrado>([], cuenta);
        }
        var total = ids[0].Total;
        var filas = await Conexion.QueryAsync<FilaPredioEncontrado>(Cmd(
            """
            SELECT f.uuid_publico AS uuid, f.clave_catastral::text AS clave, f.colonia, f.calle_frente,
                   f.numero_postal, f.uso::text AS uso, f.estado::text AS estado, f.nombre_titular,
                   f.copropietarios
              FROM cartografia.v_predio_ficha f
             WHERE f.predio_id = ANY(@ids)
             ORDER BY f.clave_catastral NULLS LAST, f.predio_id
            """,
            new { ids = ids.Select(i => i.Id).ToArray() },
            ct));
        return new Pagina<PredioEncontrado>(
            [.. filas.Select(f => new PredioEncontrado(
                f.Uuid, ClavePredio(f.Clave), f.Colonia, f.CalleFrente, f.NumeroPostal,
                EnumBd.Parse<UsoPredio>(f.Uso), EnumBd.Parse<EstadoPredio>(f.Estado),
                f.NombreTitular is { } n ? ReglasPredio.TitularCon(n, f.Copropietarios ?? 0) : null))],
            total);
    }

    public async Task<IReadOnlyList<GeometriaPredio>> GeometriasPredios(Guid? uuid, CancellationToken ct = default)
    {
        // Sin uuid son «mis predios» (ciudadano y notaría); con uuid también lo pide el personal.
        var cuales = uuid is null ? "p." + SoloMisPredios : "p.uuid_publico = @uuid";
        var filas = await Conexion.QueryAsync<FilaPredioGeo>(Cmd(
            $"""
            SELECT p.uuid_publico AS uuid, p.clave_catastral::text AS clave, p.uso::text AS uso,
                   ST_AsGeoJSON(p.geom, 7) AS geojson, v.categoria, v.niveles, v.variante,
                   ST_XMin(p.geom) AS x0, ST_YMin(p.geom) AS y0, ST_XMax(p.geom) AS x1, ST_YMax(p.geom) AS y1
              FROM cartografia.predio p
             CROSS JOIN LATERAL cartografia.volumen_3d(p) v
             WHERE p.geom IS NOT NULL AND p.estado <> 'baja' AND {cuales}
             ORDER BY p.clave_catastral NULLS LAST, p.predio_id
            """,
            new { uuid },
            ct));
        return [.. filas.Select(f => new GeometriaPredio(
            f.Uuid, ClavePredio(f.Clave), EnumBd.Parse<UsoPredio>(f.Uso), f.Geojson, [f.X0, f.Y0, f.X1, f.Y1],
            new Volumen3D(f.Categoria, f.Niveles, f.Variante)))];
    }

    public async Task<TeselaMvt> TeselaPredios(Tesela t, string? fondo, CancellationToken ct = default)
    {
        // Una sola sentencia: la versión y la tesela salen del mismo snapshot.
        var (version, mvt) = await Conexion.QuerySingleAsync<(long, byte[]?)>(Cmd(
            "SELECT (SELECT count(*) FROM cartografia.cambio_mapa) AS version, cartografia.mvt_predios(@z, @x, @y, @fondo::text) AS mvt",
            new { z = (int)t.Z, x = (int)t.X, y = (int)t.Y, fondo },
            ct));
        return new TeselaMvt(version, mvt ?? []);
    }

    public async Task<long> VersionMapa(CancellationToken ct = default) =>
        await Conexion.ExecuteScalarAsync<long>(Cmd("SELECT count(*) FROM cartografia.cambio_mapa", null, ct));

    /// <summary>#506: las calles con algún tramo a 400 m o menos del punto, de la más cercana a la más lejana.</summary>
    public async Task<IReadOnlyList<Dominio.Predios.CalleCercana>> CallesCercanas(double lng, double lat, CancellationToken ct = default) =>
        [.. await Conexion.QueryAsync<Dominio.Predios.CalleCercana>(Cmd(
            """
            WITH p AS (SELECT ST_SetSRID(ST_MakePoint(@lng, @lat), 4326) AS g),
                 t AS (SELECT t.calle_id, min(ST_Distance(t.geom::geography, p.g::geography)) AS metros
                         FROM cartografia.tramo_calle t, p
                        WHERE ST_DWithin(t.geom::geography, p.g::geography, 400)
                        GROUP BY t.calle_id)
            SELECT c.calle_id AS id, c.nombre, c.tipo_vialidad, round(t.metros)::int AS distancia_m
              FROM t JOIN cartografia.calle c USING (calle_id)
             ORDER BY t.metros, c.nombre LIMIT 12
            """,
            new { lng, lat },
            ct))];

    /// <summary>La manzana que contiene el punto o, si cayó en la calle, la más cercana a 15 m o menos.</summary>
    public async Task<string?> ManzanaDelPunto(double lng, double lat, CancellationToken ct = default) =>
        await Conexion.QueryFirstOrDefaultAsync<string?>(Cmd(
            """
            WITH p AS (SELECT ST_SetSRID(ST_MakePoint(@lng, @lat), 4326) AS g)
            SELECT z.numero::text
              FROM cartografia.manzana z, p
             WHERE ST_DWithin(z.geom::geography, p.g::geography, 15)
             ORDER BY ST_Covers(z.geom, p.g) DESC, ST_Distance(z.geom::geography, p.g::geography), z.manzana_id
             LIMIT 1
            """,
            new { lng, lat },
            ct));

    public async Task<IReadOnlyList<Colonia>> ColoniasMapa(CancellationToken ct = default)
    {
        var filas = await Conexion.QueryAsync<FilaPredioColonia>(Cmd(
            """
            SELECT colonia_id, nombre, codigo_postal::text AS codigo_postal,
                   ST_XMin(geom) AS x0, ST_YMin(geom) AS y0, ST_XMax(geom) AS x1, ST_YMax(geom) AS y1
              FROM cartografia.colonia ORDER BY nombre
            """,
            null,
            ct));
        return [.. filas.Select(f => new Colonia(f.ColoniaId, f.Nombre, f.CodigoPostal, [f.X0, f.Y0, f.X1, f.Y1]))];
    }

    private sealed record FilaSugerida(string Identificador, string? Colonia, string TipoPredio, string? TerminaEn);

    public async Task<(string? Identificador, IReadOnlyList<PredioSugerido> Predios)> PrediosSugeridos(CancellationToken ct = default)
    {
        var filas = (await Conexion.QueryAsync<FilaSugerida>(Cmd(
            "SELECT identificador, colonia, tipo_predio, termina_en FROM padron.predios_sugeridos()", null, ct))).ToList();
        return (filas.FirstOrDefault()?.Identificador, [.. filas.Select(f => new PredioSugerido(f.Colonia, f.TipoPredio, f.TerminaEn))]);
    }

    private static (string? Curp, string? Rfc) DatosDe(IdPropietario propietario) => propietario switch
    {
        IdPropietario.PorCurp c => (c.Curp.Valor, null),
        IdPropietario.PorRfc r => (null, r.Rfc.Valor),
        _ => throw new ArgumentOutOfRangeException(nameof(propietario)),
    };

    public async Task<Candidato?> PredioParaVincular(IdPropietario propietario, string folioRecibo, CancellationToken ct = default)
    {
        var (curp, rfc) = DatosDe(propietario);
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaPredioCandidato>(Cmd(
            "SELECT predio_id, propietario_id, medio FROM padron.predio_para_vincular(@curp, @rfc, @folio)",
            new { curp, rfc, folio = folioRecibo },
            ct));
        return f is null ? null : new Candidato(new PredioId(f.PredioId), new PersonaId(f.PropietarioId), f.Medio);
    }

    public Task<bool> EsMiPersona(PersonaId persona, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd("SELECT padron.es_mi_persona(@p)", new { p = persona.Valor }, ct));

    private sealed record FilaPedirVinculo(long? NuevoPredio, string? MotivoNo);

    private sealed record FilaCorreoDueno(string Correo, string Clave);

    public async Task<(string? Motivo, IReadOnlyList<(Correo Correo, string Clave)> Avisos)> PedirVinculo(IdPropietario propietario, string folioRecibo, CancellationToken ct = default)
    {
        var (curp, rfc) = DatosDe(propietario);
        var r = await Conexion.QuerySingleAsync<FilaPedirVinculo>(Cmd(
            "SELECT nuevo_predio, motivo_no FROM padron.pedir_vinculo(@curp, @rfc, @folio)", new { curp, rfc, folio = folioRecibo }, ct));
        if (r.NuevoPredio is not { } predio)
        {
            return (r.MotivoNo, []);
        }
        var correos = await Conexion.QueryAsync<FilaCorreoDueno>(Cmd("SELECT correo, clave FROM padron.correos_de_duenos(@predio)", new { predio }, ct));
        return (null, [.. correos.Select(c => (Correo.Desde(c.Correo), c.Clave))]);
    }

    public Task VincularPredio(PersonaId personaId, Candidato c, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(c);
        return Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO padron.predio_vinculado (persona_id, predio_id, propietario_id, medio)
            VALUES (@persona, @predio, @propietario, @medio) ON CONFLICT (persona_id, predio_id) DO NOTHING
            """,
            new { persona = personaId.Valor, predio = c.PredioId.Valor, propietario = c.PropietarioId.Valor, medio = c.Medio },
            ct));
    }

    public Task<(string Declarado, string Padron)?> DeclaroSer(UsuarioId usuario, PersonaId propietario, CancellationToken ct = default) =>
        Conexion.QuerySingleOrDefaultAsync<(string Declarado, string Padron)?>(Cmd(
            """
            SELECT declarado, padron FROM padron.declaro_ser(@propietario)
            """,
            new { propietario = propietario.Valor },
            ct));

    public Task<bool> IdentidadProbada(UsuarioId usuario, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd("SELECT identidad_probada FROM seguridad.usuario WHERE usuario_id = @u", new { u = usuario.Valor }, ct));

    public Task<string?> ProbarIdentidad(UsuarioId usuario, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd("SELECT seguridad.probar_identidad(@u)", new { u = usuario.Valor }, ct));

    /// <summary>
    /// EVE-10: antes de contar, toma un candado por cuenta que dura hasta el fin de la transacción. Así dos intentos
    /// simultáneos de la misma cuenta se forman: el segundo cuenta después de que el primero registró el suyo y no
    /// se pasa del máximo. El candado va en su propia sentencia para que el conteo vea lo ya confirmado.
    /// </summary>
    public async Task<long> IntentosFallidosVinculacion(UsuarioId usuarioId, DateTimeOffset desde, CancellationToken ct = default)
    {
        await Conexion.ExecuteAsync(Cmd(
            "SELECT pg_advisory_xact_lock(hashtextextended('vincular:' || @u, 0))", new { u = usuarioId.Valor.ToString() }, ct));
        return await Conexion.ExecuteScalarAsync<long>(Cmd(
            """
            SELECT count(*) FROM seguridad.intento_vinculacion
             WHERE usuario_id = @u AND NOT exito AND creado_en >= @desde
            """,
            new { u = usuarioId.Valor, desde },
            ct));
    }

    public Task RegistrarIntentoVinculacion(UsuarioId usuarioId, bool exito, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            "INSERT INTO seguridad.intento_vinculacion (usuario_id, exito) VALUES (@u, @exito)",
            new { u = usuarioId.Valor, exito },
            ct));
}
