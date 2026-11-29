using Npgsql;

namespace Catastro.Datagen;

/// <param name="Lotificar">
/// Lotes sintéticos en las manzanas sin levantamiento. Apagado por omisión para que las pruebas no
/// carguen ~100 mil predios; <c>make datos</c> lo prende.
/// </param>
/// <param name="SoloCartografia">
/// Solo la cartografía de INEGI y los catálogos de valuación, sin predios ni personas: es lo que lleva
/// producción (<c>make sembrar</c>). Después ya no se cargan predios sintéticos (el municipio ya existe).
/// </param>
internal sealed record Opciones(ulong Semilla = 2026, bool Lotificar = false, bool SoloCartografia = false);

/// <param name="YaExistia"><c>true</c> si ya había datos y no se generó nada.</param>
internal sealed record Resumen(
    bool YaExistia = false,
    long Regiones = 0,
    long Colonias = 0,
    long Manzanas = 0,
    long Tramos = 0,
    int Predios = 0,
    int Construcciones = 0,
    int Personas = 0,
    int Propietarios = 0,
    int Bimestres = 0);

/// <summary>
/// Datos del Catastro: la cartografía real (levantamiento CAD + INEGI, ~1,100 predios registrados) con
/// padrón ficticio (CURP/RFC válidos), construcciones, propietarios e historial predial sintéticos.
/// Determinista (misma semilla, mismos datos) e idempotente: si el municipio ya existe NO regenera; solo
/// asegura los vínculos de las cuentas demo. Corre como DUEÑO de las tablas (sin RLS).
/// </summary>
internal static class Carga
{
    /// <summary>Correos de las cuentas que crea <c>make demo</c>.</summary>
    public const string CorreoCiudadanoDemo = "ciu@demo.catastro.example";
    public const string CorreoNotariaDemo = "mor@demo.catastro.example";
    private const int NotariaDemo = 7;

    /// <summary>
    /// Genera los datos si no existen (serializado con un candado: varias corridas pueden llamarlo a la vez)
    /// y vincula las cuentas demo si ya existen.
    /// </summary>
    public static async Task<Resumen> Asegurar(NpgsqlDataSource fuente, Opciones op)
    {
        Resumen resumen;
        await using (var conexion = await fuente.OpenConnectionAsync())
        await using (var tx = await conexion.BeginTransactionAsync())
        {
            var c = new Db(conexion, tx);
            await c.Ejecutar("SELECT pg_advisory_xact_lock(hashtext('catastro_datagen'))");
            var existe = await c.Escalar<bool>("SELECT EXISTS (SELECT 1 FROM cartografia.municipio WHERE municipio_id = $1)", Planes.Municipio);
            resumen = existe ? new Resumen(YaExistia: true) : await Cargar(c, op);
            var servicios = await Servicios(c);
            if (!resumen.YaExistia || servicios)
            {
                // El adeudo y las estadísticas se leen de vistas materializadas: se refrescan dentro del candado.
                await c.Ejecutar("SELECT auditoria.refrescar_vistas('todo')");
            }
            await tx.CommitAsync();
        }
        await VincularDemo(fuente);
        return resumen;
    }

    /// <summary>
    /// Servicios por tramo (RF-EST-01), también en bases cargadas antes de que existieran. Deterministas:
    /// cada colonia tiene un nivel de 55 a 100 % y cada tramo sortea cada servicio con <c>hashtext</c>.
    /// </summary>
    private static async Task<bool> Servicios(Db c)
    {
        if (await c.Escalar<bool>("SELECT EXISTS (SELECT 1 FROM cartografia.servicio_tramo)"))
        {
            return false;
        }
        await c.Ejecutar(
            """
            INSERT INTO cartografia.servicio_tramo (tramo_id, servicio, disponible, fecha)
            SELECT t.tramo_id, b.servicio,
                   abs(hashtext(t.tramo_id || ':' || b.servicio)) % 100
                     < b.base * (55 + abs(hashtext('colonia:' || coalesce(t.colonia_id, 0))) % 46) / 100,
                   DATE '2026-01-15'
              FROM cartografia.tramo_calle t
             CROSS JOIN (VALUES ('energia_electrica'::catalogo.servicio, 100), ('alumbrado_publico', 92),
                                ('agua_potable', 97), ('drenaje_sanitario', 88), ('pavimento', 80),
                                ('banquetas_guarniciones', 72), ('recoleccion_residuos', 95),
                                ('transporte_publico', 65), ('internet_telefonia', 78)) b(servicio, base)
            """);
        return true;
    }

    private static string Vinculo(Core.Predios.TipoVinculo t) => t switch
    {
        Core.Predios.TipoVinculo.Propietario => "propietario",
        Core.Predios.TipoVinculo.Copropietario => "copropietario",
        _ => "poseedor",
    };

    private static async Task<Resumen> Cargar(Db c, Opciones op)
    {
        var reales = await Reales.Cartografia(c, op.Lotificar && !op.SoloCartografia);
        var ords = reales.Select(t => t.Ord).ToArray();
        var p = Planes.Planear(op.Semilla, [.. reales.Select(t => t.Terreno)]);
        var regiones = await c.Escalar<long>("SELECT count(*) FROM cartografia.region");
        var colonias = await c.Escalar<long>("SELECT count(*) FROM cartografia.colonia");
        var manzanas = await c.Escalar<long>("SELECT count(*) FROM cartografia.manzana");
        var tramos = await c.Escalar<long>("SELECT count(*) FROM cartografia.tramo_calle");

        // Catálogo de tipologías (si una migración ya las sembró, se respetan).
        await c.Ejecutar(
            """
            INSERT INTO catalogo.tipologia_construccion (clave, descripcion) VALUES
              ('HAB-POP', 'Habitacional popular'), ('HAB-MED', 'Habitacional medio'),
              ('HAB-RES', 'Habitacional residencial'), ('COM', 'Comercial'), ('IND', 'Industrial'),
              ('PREC', 'Precaria')
            ON CONFLICT (clave) DO NOTHING
            """);
        await c.Ejecutar(
            """
            INSERT INTO catalogo.valor_construccion (tipologia_id, valor_m2, vigencia)
            SELECT tipologia_id, v, daterange('2026-01-01', '2027-01-01')
              FROM catalogo.tipologia_construccion
              JOIN (VALUES ('HAB-POP', 4200.00), ('HAB-MED', 6800.00), ('HAB-RES', 9800.00), ('COM', 7500.00),
                           ('IND', 5200.00), ('PREC', 1500.00)) AS x(clave, v) USING (clave)
            ON CONFLICT DO NOTHING
            """);

        if (op.SoloCartografia)
        {
            return new Resumen(Regiones: regiones, Colonias: colonias, Manzanas: manzanas, Tramos: tramos);
        }

        // Padrón (los ids salen en el orden de inserción: identity asignado con ORDER BY ord).
        var fisicas = await c.Ids(
            """
            INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, apellido_materno, curp, rfc)
            SELECT 'fisica', n, ap, am, cu, rf
              FROM unnest($1::text[], $2::text[], $3::text[], $4::text[], $5::text[])
                   WITH ORDINALITY AS x(n, ap, am, cu, rf, ord)
             ORDER BY ord RETURNING persona_id
            """,
            p.Fisicas.Select(x => x.Nombres).ToArray(),
            p.Fisicas.Select(x => x.ApellidoPaterno).ToArray(),
            p.Fisicas.Select(x => x.ApellidoMaterno).ToArray(),
            p.Fisicas.Select(x => x.Curp.Valor).ToArray(),
            p.Fisicas.Select(x => x.Rfc?.Valor).ToArray());
        fisicas.Sort();
        var morales = await c.Ids(
            """
            INSERT INTO padron.persona (tipo_persona, razon_social, rfc, representante_id)
            SELECT 'moral', r, rf, rep FROM unnest($1::text[], $2::text[], $3::bigint[])
                   WITH ORDINALITY AS x(r, rf, rep, ord)
             ORDER BY ord RETURNING persona_id
            """,
            p.Morales.Select(x => x.RazonSocial).ToArray(),
            p.Morales.Select(x => x.Rfc.Valor).ToArray(),
            p.Morales.Select(x => fisicas[x.Representante]).ToArray());
        morales.Sort();

        // Predios con la geometría del levantamiento: el trigger valida municipio, manzana y traslapes.
        var ls = p.Lotes;
        var porClave = new Dictionary<string, long>(StringComparer.Ordinal);
        await using (var lector = await c.Leer(
            """
            INSERT INTO cartografia.predio
              (manzana_id, colonia_id, tramo_frente_id, zona, municipio, localidad, region, manzana, lote,
               digito_verificador, numero_postal, tipo_predio, uso, estado_fisico, tipo_registro,
               superficie_m2, geom, estado, fecha_alta)
            SELECT m.manzana_id, m.colonia_id, r.tramo_id, substr(x.cl, 1, 2), $2, $3, m.region, m.numero, substr(x.cl, 15, 3),
                   substr(x.cl, 22, 1), x.np, CASE WHEN x.cl LIKE '02%' THEN 'rural' ELSE 'urbano' END::catalogo.tipo_predio, x.us::catalogo.uso_predio,
                   CASE WHEN x.cl LIKE '02%' THEN NULL ELSE x.ef::catalogo.estado_fisico END,
                   x.tr::catalogo.tipo_registro, x.su, r.g, 'activo', x.fa
              FROM unnest($1::bigint[], $4::text[], $5::text[], $6::text[], $7::text[], $8::text[], $9::numeric[], $10::date[])
                   AS x(ord, cl, np, us, ef, tr, su, fa)
              JOIN real_lote r USING (ord)
              JOIN real_mz m USING (k)
            RETURNING predio_id, clave_catastral::text
            """,
            ords,
            Planes.Municipio,
            Planes.Localidad,
            ls.Select(l => l.Clave.Valor).ToArray(),
            ls.Select(l => l.NumeroPostal).ToArray(),
            ls.Select(l => l.Uso).ToArray(),
            ls.Select(l => l.EstadoFisico).ToArray(),
            ls.Select(l => l.TipoRegistro).ToArray(),
            ls.Select(l => l.SuperficieLegal).ToArray(),
            ls.Select(l => l.FechaAlta).ToArray()))
        {
            while (await lector.ReadAsync())
            {
                porClave[lector.GetString(1)] = lector.GetInt64(0);
            }
        }
        long Predio(Lote l) => porClave.GetValueOrDefault(l.Clave.Valor);

        // Construcción = el predio remetido 1 m.
        var cons = ls.Where(l => l.Construccion is not null).Select(l => (Predio: Predio(l), K: l.Construccion!)).ToList();
        var construcciones = await c.Ejecutar(
            """
            INSERT INTO cartografia.construccion
              (predio_id, tipologia_id, estado_conservacion, terminacion_obra, anio_construccion, area_m2, niveles, geom)
            SELECT x.pr, t.tipologia_id, x.ec, x.te, x.an, round((ST_Area(b.g::geography) * x.ni)::numeric, 2), x.ni, ST_Multi(b.g)
              FROM unnest($1::bigint[], $2::text[], $3::text[], $4::text[], $5::smallint[], $6::smallint[])
                   AS x(pr, tc, ec, te, an, ni)
              JOIN catalogo.tipologia_construccion t ON t.clave = x.tc
              JOIN cartografia.predio p ON p.predio_id = x.pr
             CROSS JOIN LATERAL (SELECT ST_CollectionExtract(ST_MakeValid(ST_Buffer(p.geom::geography, -1)::geometry), 3) AS g) b
             WHERE ST_Area(b.g::geography) >= 1
            """,
            cons.Select(x => x.Predio).ToArray(),
            cons.Select(x => x.K.Tipologia).ToArray(),
            cons.Select(x => x.K.Conservacion).ToArray(),
            cons.Select(x => x.K.Terminacion).ToArray(),
            cons.Select(x => x.K.Anio).ToArray(),
            cons.Select(x => x.K.Niveles).ToArray());

        // Propietarios (vigentes desde la fecha de alta). El plan ya reparte 100 % por predio: el trigger
        // diferido que lo revisa se apaga en la carga (con ~120 mil vínculos tardaba minutos en el COMMIT).
        await c.Ejecutar("ALTER TABLE padron.propietario_predio DISABLE TRIGGER propietario_porcentaje");
        var props = ls.SelectMany(l => l.Propietarios.Select(x => (L: l, X: x))).ToList();
        await c.Ejecutar(
            """
            INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje, vigencia)
            SELECT pe, pr, tv::catalogo.tipo_vinculo, po, daterange(de, NULL)
              FROM unnest($1::bigint[], $2::bigint[], $3::text[], $4::numeric[], $5::date[]) AS x(pe, pr, tv, po, de)
            """,
            props.Select(x => x.X.Titular.Moral ? morales[x.X.Titular.Indice] : fisicas[x.X.Titular.Indice]).ToArray(),
            props.Select(x => Predio(x.L)).ToArray(),
            props.Select(x => Vinculo(x.X.Vinculo)).ToArray(),
            props.Select(x => x.X.Porcentaje).ToArray(),
            props.Select(x => x.L.FechaAlta).ToArray());
        await c.Ejecutar("ALTER TABLE padron.propietario_predio ENABLE TRIGGER propietario_porcentaje");

        // Historial predial
        var bims = ls.SelectMany(l => l.Historial.Select(b => (L: l, B: b))).ToList();
        await c.Ejecutar(
            """
            INSERT INTO padron.historial_predial
              (predio_id, ejercicio, periodo, folio_recibo, importe_base, recargos, pagado, fecha_pago)
            SELECT * FROM unnest($1::bigint[], $2::smallint[], $3::smallint[], $4::text[], $5::numeric[],
                                 $6::numeric[], $7::numeric[], $8::date[])
            """,
            bims.Select(x => Predio(x.L)).ToArray(),
            bims.Select(x => x.B.Ejercicio).ToArray(),
            bims.Select(x => x.B.Periodo).ToArray(),
            bims.Select(x => x.B.Folio).ToArray(),
            bims.Select(x => x.B.ImporteBase.ComoDecimal).ToArray(),
            bims.Select(x => x.B.Recargos.ComoDecimal).ToArray(),
            bims.Select(x => x.B.Pagado.ComoDecimal).ToArray(),
            bims.Select(x => x.B.FechaPago).ToArray());

        // Notaría demo con un instrumento que ampara dos predios.
        var titular = fisicas.Count > 0 ? fisicas[0] : throw new InvalidOperationException("sin personas");
        var notaria = await c.Escalar<long>(
            "INSERT INTO padron.notaria (numero, entidad, titular_id) VALUES ($1, 'Veracruz', $2) RETURNING notaria_id",
            NotariaDemo,
            titular);
        var instrumento = await c.Escalar<long>(
            "INSERT INTO padron.instrumento_publico (notaria_id, numero, volumen, fecha) VALUES ($1, '12345', 'CCXL', '2026-10-01') RETURNING instrumento_id",
            notaria);
        foreach (var (mz, lote) in Planes.LotesNotaria)
        {
            await c.Ejecutar(
                "INSERT INTO padron.instrumento_predio (instrumento_id, predio_id) SELECT $1, predio_id FROM cartografia.predio WHERE clave_catastral = $2",
                instrumento,
                Planes.Clave("01", mz, lote).Valor);
        }

        return new Resumen(
            false,
            regiones,
            colonias,
            manzanas,
            tramos,
            porClave.Count,
            construcciones,
            fisicas.Count + morales.Count,
            props.Count,
            bims.Count);
    }

    /// <summary>
    /// Idempotente: el ciudadano demo recibe los lotes reservados y la cuenta de notaría demo queda ligada a
    /// la notaría del instrumento. Si las cuentas aún no existen (<c>make demo</c>), no hace nada.
    /// </summary>
    public static async Task VincularDemo(NpgsqlDataSource fuente)
    {
        await using var conexion = await fuente.OpenConnectionAsync();
        await using var tx = await conexion.BeginTransactionAsync();
        var c = new Db(conexion, tx);
        for (var i = 0; i < Planes.ReservadosDemo; i++)
        {
            await c.Ejecutar(
                """
                INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje)
                SELECT u.persona_id, p.predio_id, 'propietario', 100
                  FROM seguridad.usuario u, cartografia.predio p
                 WHERE u.correo = $1::text::citext AND p.clave_catastral = $2
                   AND NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                                    WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia))
                """,
                CorreoCiudadanoDemo,
                Planes.Clave("01", "001", (i + 1).ToString("D3", System.Globalization.CultureInfo.InvariantCulture)).Valor);
        }
        // RF-40: luz (CFE) y agua (CMAS) de los predios del ciudadano demo, con 12 meses de recibos
        // bimestrales del proveedor simulado. El más reciente queda pendiente.
        await c.Ejecutar(
            """
            WITH demo AS (
                SELECT pp.predio_id FROM padron.propietario_predio pp
                  JOIN seguridad.usuario u ON u.persona_id = pp.persona_id
                 WHERE u.correo = $1::text::citext AND upper_inf(pp.vigencia)),
             nuevos AS (
                INSERT INTO padron.contrato_servicio (predio_id, proveedor_id, numero_cuenta, vigencia, verificado_en)
                SELECT d.predio_id, ps.proveedor_id,
                       CASE ps.clave WHEN 'CFE' THEN (451200000000 + d.predio_id)::text
                            ELSE regexp_replace(lpad(d.predio_id::text, 9, '0'), '^(..)(...)(....)$', '\1-\2-\3') END,
                       daterange(current_date - 400, NULL), now()
                  FROM demo d CROSS JOIN catalogo.proveedor_servicio ps
                 WHERE ps.clave IN ('CFE', 'CMAS')
                   AND NOT EXISTS (SELECT 1 FROM padron.contrato_servicio c
                                    WHERE c.predio_id = d.predio_id AND c.proveedor_id = ps.proveedor_id)
                RETURNING contrato_id, proveedor_id)
            INSERT INTO padron.recibo_servicio
                (contrato_id, periodo, fecha_emision, fecha_limite, consumo, importe, estado, pagado_en, origen)
            SELECT n.contrato_id, daterange(f.ini, f.fin), f.fin, f.fin + 15, c.consumo,
                   round(c.consumo * CASE ps.clave WHEN 'CFE' THEN 1.65 ELSE 9.50 END, 2),
                   CASE WHEN k = 0 THEN 'pendiente' ELSE 'pagado' END::catalogo.estado_recibo,
                   CASE WHEN k = 0 THEN NULL ELSE f.fin + 6 END,
                   'proveedor_simulado'
              FROM nuevos n
              JOIN catalogo.proveedor_servicio ps USING (proveedor_id)
             CROSS JOIN generate_series(0, 5) k
             CROSS JOIN LATERAL (SELECT (date_trunc('month', current_date) - make_interval(months => 2 * k + 2))::date AS ini,
                                        (date_trunc('month', current_date) - make_interval(months => 2 * k))::date AS fin) f
             CROSS JOIN LATERAL (SELECT (CASE ps.clave WHEN 'CFE' THEN 250 + abs(hashtext(n.contrato_id || ':' || k)) % 300
                                         ELSE 18 + abs(hashtext(n.contrato_id || ':' || k)) % 25 END)::numeric AS consumo) c
            """,
            CorreoCiudadanoDemo);
        await c.Ejecutar(
            """
            UPDATE seguridad.usuario u SET notaria_id = n.notaria_id
              FROM padron.notaria n
             WHERE u.correo = $1::text::citext AND u.notaria_id IS NULL
               AND n.entidad = 'Veracruz' AND n.numero = $2
            """,
            CorreoNotariaDemo,
            NotariaDemo);
        await tx.CommitAsync();
    }
}
