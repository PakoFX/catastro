using System.Reflection;
using Catastro.Core.Valores;
using Npgsql;

namespace Catastro.Datagen;

/// <summary>
/// Cartografía real de Coatzacoalcos:
/// - Predios: el levantamiento CAD (<c>db/predios_coatza_poligonos.geojson</c>).
/// - Manzanas, regiones y calles: Marco Geoestadístico 2025 de INEGI (<c>db/inegi/*.geojson</c>, de
///   <c>make inegi</c>). Las manzanas se arman uniendo los frentes de manzana; cada AGEB es una región
///   catastral. La ciudad (localidad 0001) es la zona 01 y el resto de las localidades la zona 02.
/// - El CAD trae duplicados y astillas de traslape: cada polígono se recorta contra los ya aceptados
///   y se descarta si pierde más de la mitad. Cada predio va completo a la manzana con la que más se
///   encima, y esa manzana crece hasta cubrirlo (el levantamiento manda sobre el trazo de INEGI).
/// - Numeración catastral: regiones y manzanas con predios primero, de norte a sur. Así la región 01,
///   manzana 001 tiene los lotes de las cuentas demo.
/// - Los terrenos INDEFINIDO se registran como baldíos de uso indefinido.
/// - Donde el levantamiento cubre la mayor parte de una manzana, la manzana se arma con sus lotes (INEGI la dibuja
///   más grande, hasta media calle); en las demás, la de INEGI crece lo justo para cubrir los lotes.
/// - INEGI no publica colonias: son k-means de las manzanas, con nombres ficticios.
/// </summary>
internal static class Reales
{
    internal static string Recurso(string nombre)
    {
        using var flujo = Assembly.GetExecutingAssembly().GetManifestResourceStream(nombre)
            ?? throw new InvalidOperationException($"falta el recurso {nombre}");
        using var lector = new StreamReader(flujo);
        return lector.ReadToEnd();
    }

    /// <summary>
    /// Deja la cartografía en la BD y las tablas temporales <c>real_lote</c> y <c>real_mz</c> para la carga de
    /// predios. Devuelve los terrenos a registrar, ordenados por clave, cada uno con su <c>ord</c> del GeoJSON.
    /// </summary>
    public static async Task<List<(long Ord, Terreno Terreno)>> Cartografia(Db c, bool sinteticos)
    {
        await c.Ejecutar(
            """
            CREATE TEMP TABLE real_lote ON COMMIT DROP AS
            SELECT ord, f->'properties'->>'destino_uso' AS uso, (f->'properties'->>'superficie_m2')::numeric AS sup,
                   ST_SetSRID(ST_GeomFromGeoJSON(f->'geometry'), 4326) AS g, ''::text AS k, 0 AS lote, 0::bigint AS tramo_id
              FROM jsonb_array_elements($1::jsonb->'features') WITH ORDINALITY AS x(f, ord)
            """,
            Recurso("predios.geojson"));

        // Recorte secuencial en el orden del CAD (gana el primero); 1,264 polígonos, < 1 s.
        await c.Ejecutar(
            """
            DO $$
            DECLARE x record; d geometry;
            BEGIN
              CREATE TEMP TABLE real_ok (ord bigint PRIMARY KEY, g geometry) ON COMMIT DROP;
              CREATE INDEX ON real_ok USING gist (g);
              FOR x IN SELECT ord, g FROM real_lote ORDER BY ord LOOP
                SELECT ST_Difference(x.g, ST_Buffer(ST_Union(o.g), 0.0000002)) INTO d
                  FROM real_ok o WHERE o.g && x.g AND ST_Intersects(o.g, x.g);
                SELECT p.geom INTO d
                  FROM ST_Dump(ST_CollectionExtract(ST_MakeValid(coalesce(d, x.g)), 3)) p
                 ORDER BY ST_Area(p.geom) DESC LIMIT 1;
                IF d IS NOT NULL AND ST_Area(d) >= 0.5 * ST_Area(x.g) THEN
                  INSERT INTO real_ok VALUES (x.ord, d);
                END IF;
              END LOOP;
              DELETE FROM real_lote r WHERE NOT EXISTS (SELECT 1 FROM real_ok o WHERE o.ord = r.ord);
              UPDATE real_lote r SET g = ST_Multi(o.g) FROM real_ok o WHERE o.ord = r.ord;
            END $$
            """);

        // Manzanas de INEGI: frentes unidos por clave geoestadística. Los primeros 13 caracteres son su
        // AGEB, y los caracteres 6-9 su localidad (0001 = la ciudad, zona 01).
        await c.Ejecutar(
            """
            CREATE TEMP TABLE real_mz ON COMMIT DROP AS
            SELECT k, left(k, 13) AS ageb, CASE substr(k, 6, 4) WHEN '0001' THEN '01' ELSE '02' END AS zona,
                   geom, ''::text AS region, ''::text AS numero, 0::bigint AS manzana_id, 0::bigint AS colonia_id
              FROM (SELECT f->'properties'->>'CVEGEO' AS k,
                           ST_Multi(ST_CollectionExtract(ST_MakeValid(ST_BuildArea(ST_Union(
                             ST_SetSRID(ST_GeomFromGeoJSON(f->'geometry'), 4326)))), 3)) AS geom
                      FROM jsonb_array_elements($1::jsonb->'features') AS f GROUP BY 1) z
             WHERE NOT ST_IsEmpty(geom)
            """,
            Recurso("frentes.geojson"));
        await c.Ejecutar("CREATE INDEX ON real_mz USING gist (geom)");

        // Municipio: todo lo de INEGI con ~1 km de margen (INEGI no deja bajar el límite municipal).
        await c.Ejecutar(
            """
            INSERT INTO cartografia.municipio (municipio_id, nombre, geom)
            SELECT $1, 'Coatzacoalcos', ST_Multi(ST_Expand(ST_Envelope(ST_Collect(g)), 0.01))
              FROM (SELECT geom AS g FROM real_mz UNION ALL SELECT g FROM real_lote) x
            """,
            Planes.Municipio);
        await c.Ejecutar(
            "INSERT INTO cartografia.localidad (municipio_id, clave, nombre) VALUES ($1, $2, 'Coatzacoalcos') ON CONFLICT DO NOTHING",
            Planes.Municipio,
            Planes.Localidad);

        // Cada predio a la manzana con la que más se encima. El levantamiento manda sobre INEGI: el predio se
        // queda completo y su manzana crece hasta cubrirlo (INEGI dibuja algunas manzanas más chicas, por
        // ejemplo la entrada de la UV); las manzanas vecinas ceden lo que cubren de él.
        await c.Ejecutar(
            """
            WITH a AS (
              SELECT DISTINCT ON (r.ord) r.ord, z.k
                FROM real_lote r JOIN real_mz z ON z.geom && r.g AND ST_Relate(z.geom, r.g, '2********')
               ORDER BY r.ord, ST_Area(ST_Intersection(r.g, z.geom)) DESC, z.k)
            UPDATE real_lote r SET k = a.k FROM a WHERE a.ord = r.ord
            """);
        await c.Ejecutar("DELETE FROM real_lote WHERE k = ''");
        // Cubre ≥ 60 %: la manzana son sus lotes con las rendijas de menos de 6 m cerradas.
        await c.Ejecutar(
            """
            UPDATE real_mz z SET geom = ST_Multi(ST_CollectionExtract(ST_MakeValid(CASE
                     WHEN ST_Area(ST_Intersection(l.g, z.geom)) >= 0.6 * ST_Area(z.geom)
                     THEN ST_Union(l.g, ST_Transform(ST_Buffer(ST_Buffer(ST_Transform(l.g, 32615), 3, 'join=mitre'), -3, 'join=mitre'), 4326))
                     ELSE ST_Union(z.geom, l.g) END), 3))
              FROM (SELECT k, ST_Union(g) AS g FROM real_lote GROUP BY k) l
             WHERE l.k = z.k
            """);
        await c.Ejecutar(
            """
            WITH cede AS (SELECT z.k, ST_Union(r.g) AS g FROM real_mz z
                            JOIN real_lote r ON r.k <> z.k AND r.g && z.geom AND ST_Relate(r.g, z.geom, '2********')
                           GROUP BY z.k)
            UPDATE real_mz z SET geom = ST_Multi(ST_CollectionExtract(ST_MakeValid(ST_Difference(z.geom, cede.g)), 3))
              FROM cede WHERE cede.k = z.k
            """);
        await c.Ejecutar("DELETE FROM real_mz z WHERE ST_IsEmpty(z.geom) AND NOT EXISTS (SELECT 1 FROM real_lote r WHERE r.k = z.k)");
        await c.Ejecutar(
            """
            UPDATE real_lote r SET lote = x.lote
              FROM (SELECT ord, row_number() OVER (PARTITION BY k ORDER BY ord) AS lote
                      FROM real_lote) x
             WHERE x.ord = r.ord
            """);
        // Numeración catastral: lo que tiene predios primero, luego de norte a sur y de oeste a este.
        await c.Ejecutar(
            """
            WITH c AS (SELECT z.k, z.ageb, ST_X(ST_Centroid(z.geom)) AS x, ST_Y(ST_Centroid(z.geom)) AS y,
                              EXISTS (SELECT 1 FROM real_lote r WHERE r.k = z.k AND r.lote > 0) AS con
                         FROM real_mz z),
                 ag AS (SELECT c.ageb, lpad(row_number() OVER (PARTITION BY min(z.zona)
                                                            ORDER BY bool_or(con) DESC, max(y) DESC, min(x))::text, 2, '0') AS region
                          FROM c JOIN real_mz z USING (k) GROUP BY c.ageb)
            UPDATE real_mz z SET region = ag.region,
                   numero = lpad(n.numero::text, 3, '0')
              FROM ag, (SELECT k, row_number() OVER (PARTITION BY ageb ORDER BY con DESC, y DESC, x) AS numero FROM c) n
             WHERE ag.ageb = z.ageb AND n.k = z.k
            """);
        if (sinteticos)
        {
            await Lotificar(c);
        }

        // Regiones = AGEB de INEGI (las rurales no traen polígono: su envolvente), recortadas al municipio.
        await c.Ejecutar(
            """
            WITH reg AS (
                INSERT INTO cartografia.region (zona, numero, nombre, tipo_zona, geom)
                SELECT z.zona, z.region, 'AGEB ' || substr(z.ageb, 10, 3) || '-' || substr(z.ageb, 13, 1),
                       CASE WHEN z.zona = '02' THEN 'rural' WHEN z.region = '02' THEN 'suburbana' ELSE 'urbana' END::catalogo.tipo_zona,
                       ST_Multi(ST_CollectionExtract(ST_MakeValid(ST_Intersection(
                         coalesce(a.g, ST_ConvexHull(z.geom)), m.geom)), 3))
                  FROM (SELECT ageb, zona, region, ST_Collect(geom) AS geom FROM real_mz GROUP BY ageb, zona, region) z
                  JOIN cartografia.municipio m ON m.municipio_id = $2
                  LEFT JOIN (SELECT f->'properties'->>'CVEGEO' AS ageb,
                                    ST_SetSRID(ST_GeomFromGeoJSON(f->'geometry'), 4326) AS g
                               FROM jsonb_array_elements($1::jsonb->'features') AS f) a USING (ageb)
                RETURNING region_id, zona, numero),
                 mz AS (
                INSERT INTO cartografia.manzana (region_id, numero, geom)
                SELECT reg.region_id, z.numero, z.geom FROM real_mz z JOIN reg ON (reg.zona, reg.numero) = (z.zona, z.region)
                RETURNING manzana_id, region_id, numero)
            UPDATE real_mz z SET manzana_id = mz.manzana_id
              FROM mz JOIN reg USING (region_id)
             WHERE (reg.zona, reg.numero) = (z.zona, z.region) AND mz.numero = z.numero
            """,
            Recurso("ageb.geojson"),
            Planes.Municipio);

        // Colonias: k-means de las manzanas; cada una es la unión de sus manzanas "cerrada" (+25 m, -20 m)
        // para que incluya sus calles y sea una zona continua. Cada una cede lo que ya tomó la anterior.
        await c.Ejecutar(
            $"""
            WITH km AS (SELECT manzana_id, ST_ClusterKMeans(ST_Centroid(geom), {Planes.Colonias.Length}) OVER () AS col FROM real_mz),
                 g AS (SELECT col, ST_Buffer(ST_Buffer(ST_Union(z.geom)::geography, 25)::geometry::geography, -20)::geometry AS geom
                         FROM real_mz z JOIN km USING (manzana_id) GROUP BY col),
                 ins AS (INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
                         SELECT ($1::text[])[col + 1], 'Colonia', (96400 + 5 * col)::text,
                                ST_Multi(ST_CollectionExtract(ST_MakeValid(coalesce(
                                  ST_Difference(geom, (SELECT ST_Union(h.geom) FROM g h WHERE h.col < g.col)), geom)), 3))
                           FROM g ORDER BY col
                         RETURNING colonia_id, codigo_postal)
            UPDATE real_mz z SET colonia_id = ins.colonia_id
              FROM km JOIN ins ON ins.codigo_postal = (96400 + 5 * km.col)::text
             WHERE km.manzana_id = z.manzana_id
            """,
            (object)Planes.Colonias); // un arreglo solo se tomaría como la lista de parámetros completa

        // Calles de INEGI: una calle por vialidad de cada localidad, un tramo por segmento dentro del
        // municipio. El tramo toma la colonia más cercana (a menos de ~30 m).
        await c.Ejecutar(
            """
            CREATE TEMP TABLE real_via ON COMMIT DROP AS
            SELECT 'L' || (f->'properties'->>'CVE_LOC') || 'V' || (f->'properties'->>'CVEVIAL') AS codigo,
                   f->'properties'->>'TIPOVIAL' AS tipo,
                   nullif(f->'properties'->>'NOMVIAL', 'Ninguno') AS nombre,
                   ST_SetSRID(ST_GeomFromGeoJSON(f->'geometry'), 4326) AS g
              FROM jsonb_array_elements($1::jsonb->'features') AS f
            """,
            Recurso("vialidades.geojson"));
        await c.Ejecutar(
            """
            WITH v AS (SELECT r.* FROM real_via r JOIN cartografia.municipio m ON m.municipio_id = $1
                        WHERE ST_CoveredBy(r.g, m.geom) AND ST_IsValid(r.g) AND ST_NPoints(r.g) > 1),
                 ca AS (INSERT INTO cartografia.calle (codigo_calle, tipo_vialidad, nombre)
                        SELECT codigo, min(tipo), coalesce(min(nombre), 'Sin nombre') FROM v GROUP BY codigo
                        RETURNING calle_id, codigo_calle),
                 tr AS (INSERT INTO cartografia.tramo_calle (calle_id, colonia_id, geom)
                        SELECT ca.calle_id,
                               (SELECT o.colonia_id FROM cartografia.colonia o
                                 WHERE ST_DWithin(o.geom, v.g, 0.0003) ORDER BY o.geom <-> v.g LIMIT 1),
                               v.g
                          FROM v JOIN ca ON ca.codigo_calle = v.codigo
                        RETURNING tramo_id)
            INSERT INTO cartografia.valor_suelo (tramo_id, valor_m2, vigencia, autorizado)
            SELECT tramo_id, 900 + abs(hashtext('suelo:' || tramo_id)) % 130 * 10, daterange('2026-01-01', '2027-01-01'), true
              FROM tr
            """,
            Planes.Municipio);

        // Frente de cada predio: el tramo más cercano.
        await c.Ejecutar(
            """
            UPDATE real_lote r SET tramo_id = (SELECT t.tramo_id FROM cartografia.tramo_calle t
                                                 ORDER BY t.geom <-> r.g LIMIT 1)
             WHERE r.lote > 0
            """);

        // Superficie = la del polígono ya limpio (la del CAD no cuadra en los recortados).
        var salida = new List<(long, Terreno)>();
        await using var lector = await c.Leer(
            """
            SELECT r.ord, m.zona, m.region, m.numero, r.lote, round(ST_Area(ST_Transform(r.g, 32615))::numeric, 2), r.uso, v.valor_m2
              FROM real_lote r JOIN real_mz m USING (k)
              JOIN cartografia.valor_suelo v ON v.tramo_id = r.tramo_id
             WHERE r.lote > 0
             ORDER BY m.zona, m.region, m.numero, r.lote
            """);
        while (await lector.ReadAsync())
        {
            var t = new Terreno(
                lector.GetString(1),
                lector.GetString(2),
                lector.GetString(3),
                lector.GetInt32(4).ToString("D3", System.Globalization.CultureInfo.InvariantCulture),
                lector.GetDecimal(5),
                lector.GetString(6),
                Dinero.Redondear(lector.GetDecimal(7)));
            salida.Add((lector.GetInt64(0), t));
        }
        return salida;
    }

    /// <summary>
    /// Lotes sintéticos para las manzanas sin levantamiento (después de numerar, así la región 01 / manzana 001
    /// sigue siendo la del CAD). Puntos sobre el contorno cada 7-15 m, Voronoi de esos puntos (lotes
    /// rectangulares pegados a la calle) y fondo de 15-30 m; el centro de las manzanas grandes queda como predio
    /// interior. Determinista: anchos, fondos y usos salen de <c>hashtext</c>, no de <c>random()</c>.
    /// </summary>
    private static async Task Lotificar(Db c)
    {
        await c.Ejecutar(
            """
            CREATE TEMP TABLE real_parte ON COMMIT DROP AS
            SELECT z.k, coalesce(d.path[1], 1) AS parte, d.geom AS g, ST_ExteriorRing(d.geom) AS anillo,
                   ST_Perimeter(d.geom) AS largo, 15 + abs(hashtext('fondo:' || z.k)) % 16 AS fondo, l.g AS cedida
              FROM real_mz z
             -- Algunas manzanas de INEGI se enciman: cede la de clave mayor (y siempre ante una del CAD).
             CROSS JOIN LATERAL (SELECT ST_CollectionExtract(ST_MakeValid(coalesce(ST_Difference(z.geom, ST_Union(o.geom)), z.geom)), 3) AS g
                                   FROM real_mz o
                                  WHERE o.k <> z.k AND o.geom && z.geom AND ST_Relate(o.geom, z.geom, '2********')
                                    AND (o.k < z.k OR EXISTS (SELECT 1 FROM real_lote r WHERE r.k = o.k))) l
             CROSS JOIN LATERAL ST_Dump(ST_SimplifyPreserveTopology(ST_Transform(l.g, 32615), 0.5)) d
             WHERE NOT EXISTS (SELECT 1 FROM real_lote r WHERE r.k = z.k)
            """);
        await c.Ejecutar(
            """
            WITH pt AS (
                SELECT m.k, m.parte, ST_LineInterpolatePoint(m.anillo, s.pos / ST_Length(m.anillo)) AS p
                  FROM real_parte m
                 CROSS JOIN LATERAL (
                       SELECT sum(7 + abs(hashtext(m.k || m.parte || ':' || i)) % 9) OVER (ORDER BY i) AS pos
                         FROM generate_series(1, ceil(m.largo / 7)::int) i) s
                 WHERE s.pos < ST_Length(m.anillo)),
                 pts AS (SELECT k, parte, ST_Collect(p) AS ps FROM pt GROUP BY k, parte HAVING count(*) >= 3),
                 celda AS (
                SELECT m.k, m.parte, v.geom AS c, ST_Buffer(m.g, -m.fondo) AS nucleo, m.g
                  FROM pts JOIN real_parte m USING (k, parte)
                 CROSS JOIN LATERAL ST_Dump(ST_VoronoiPolygons(pts.ps, 0, m.g)) v),
                 pieza AS (
                SELECT k, d.geom AS g
                  FROM celda CROSS JOIN LATERAL ST_Dump(ST_CollectionExtract(
                         ST_Intersection(c, ST_Difference(g, nucleo)), 3)) d
                UNION ALL  -- centro de las manzanas grandes: un predio interior por pieza
                SELECT k, d.geom FROM (SELECT DISTINCT ON (k, parte) k, nucleo FROM celda) n
                 CROSS JOIN LATERAL ST_Dump(n.nucleo) d
                UNION ALL  -- manzanas chicas: un solo lote
                SELECT m.k, m.g FROM real_parte m WHERE NOT EXISTS (SELECT 1 FROM pts WHERE (pts.k, pts.parte) = (m.k, m.parte))),
                 lote AS (
                SELECT p.k, ST_Multi(ST_CollectionExtract(ST_MakeValid(ST_Intersection(
                         ST_Buffer(ST_Transform(p.g, 4326), -0.0000002), z.cedida)), 3)) AS g
                  -- Contra lo que le quedó a la manzana tras ceder (sin simplificar): la pieza sale de una
                  -- versión simplificada a 0.5 m y, contra la manzana entera, invadiría a la vecina encimada.
                  FROM pieza p JOIN (SELECT DISTINCT ON (k) k, cedida FROM real_parte) z USING (k)
                 WHERE ST_Area(p.g) >= 40),
                 num AS (
                SELECT k, g, row_number() OVER (ORDER BY k, ST_Y(ST_Centroid(g)) DESC, ST_X(ST_Centroid(g))) AS n,
                       row_number() OVER (PARTITION BY k ORDER BY ST_Y(ST_Centroid(g)) DESC, ST_X(ST_Centroid(g))) AS lote
                  FROM lote WHERE NOT ST_IsEmpty(g))
            INSERT INTO real_lote (ord, uso, g, k, lote, tramo_id)
            SELECT 1000000 + n, CASE WHEN abs(hashtext('uso:' || n)) % 100 < 8 THEN 'COMERCIAL' ELSE 'HABITACIONAL' END,
                   g, k, lote, 0
              FROM num WHERE lote <= 999
            """);
        // Un margen de ~2 cm con los predios del levantamiento: tocarlos por un borde cuenta, con el redondeo,
        // como traslape en el trigger. Solo a los pocos lotes sintéticos que los tocan.
        await c.Ejecutar(
            """
            CREATE TEMP TABLE real_cad ON COMMIT DROP AS SELECT g FROM real_lote WHERE ord < 1000000;
            CREATE INDEX ON real_cad USING gist (g);
            ANALYZE real_cad;
            UPDATE real_lote s
               SET g = ST_Multi(ST_CollectionExtract(ST_MakeValid(ST_Difference(s.g, x.g)), 3))
              FROM (SELECT s2.ord, ST_Buffer(ST_Union(r.g), 0.0000002) AS g
                      FROM real_lote s2 JOIN real_cad r ON r.g && s2.g AND ST_Intersects(r.g, s2.g)
                     WHERE s2.ord >= 1000000 GROUP BY s2.ord) x
             WHERE s.ord = x.ord;
            DELETE FROM real_lote WHERE ord >= 1000000 AND ST_IsEmpty(g)
            """);
    }
}
