//! Cartografía real de Coatzacoalcos:
//! - Predios: el levantamiento CAD (`db/predios_coatza_poligonos.geojson`).
//! - Manzanas, regiones y calles: Marco Geoestadístico 2025 de INEGI (`db/inegi/*.geojson`,
//!   salen de `make inegi`). Las manzanas se arman uniendo los frentes de manzana (INEGI no deja
//!   bajar la capa de manzanas desde el visor); cada AGEB es una región catastral. Se carga todo el
//!   municipio: la ciudad (localidad 0001, 84 AGEB) es la zona catastral 01 y el resto de las
//!   localidades (68 AGEB) la zona 02; así ninguna zona pasa de 99 regiones (la clave da 2 dígitos).
//!
//! - El CAD trae duplicados y astillas de traslape: cada polígono se recorta contra los ya
//!   aceptados (con 2 cm de holgura) y se descarta si pierde más de la mitad.
//! - El CAD dibuja los lotes unos metros más grandes que INEGI sus manzanas: cada predio va a la
//!   manzana con la que más se encima y se recorta a ella; si le queda menos de la mitad, se
//!   descarta. Así el trigger (predio dentro de su manzana) sigue estricto.
//! - La numeración es catastral, no la de INEGI: regiones y manzanas con predios primero, de norte
//!   a sur. Así la región 01, manzana 001 sigue teniendo los lotes de las cuentas demo.
//! - La región 01-02 es suburbana (dato ficticio para los filtros por zona); la zona 02 es rural y
//!   el resto de la 01, urbana.
//! - Los terrenos `INDEFINIDO` quedan sin registrar: son los huecos donde el editor da altas nuevas.
//! - INEGI no publica polígonos de colonias: siguen siendo k-means de las manzanas, con nombres
//!   ficticios.

use anyhow::Context;
use catastro_core::Dinero;
use rust_decimal::Decimal;
use sqlx::PgConnection;

use crate::plan::{self, COLONIAS, Terreno};

const GEOJSON: &str = include_str!("../../../db/predios_coatza_poligonos.geojson");
const AGEB: &str = include_str!("../../../db/inegi/ageb.geojson");
const FRENTES: &str = include_str!("../../../db/inegi/frentes.geojson");
const VIALIDADES: &str = include_str!("../../../db/inegi/vialidades.geojson");

/// Deja la cartografía en la BD y las tablas temporales `real_lote` (ord, geometría, tramo) y
/// `real_mz` (manzana, colonia) para la carga de predios. Devuelve los terrenos a registrar,
/// ordenados por clave, cada uno con su `ord` del GeoJSON.
pub async fn cartografia(c: &mut PgConnection, sinteticos: bool) -> anyhow::Result<Vec<(i64, Terreno)>> {
    sqlx::query(
        "CREATE TEMP TABLE real_lote ON COMMIT DROP AS
         SELECT ord, f->'properties'->>'destino_uso' AS uso, (f->'properties'->>'superficie_m2')::numeric AS sup,
                ST_SetSRID(ST_GeomFromGeoJSON(f->'geometry'), 4326) AS g, ''::text AS k, 0 AS lote, 0::bigint AS tramo_id
           FROM jsonb_array_elements($1::jsonb->'features') WITH ORDINALITY AS x(f, ord)",
    )
    .bind(GEOJSON)
    .execute(&mut *c)
    .await
    .context("leer el GeoJSON")?;

    // ponytail: recorte secuencial en el orden del CAD (gana el primero); 1,264 polígonos, < 1 s.
    sqlx::query(
        "DO $$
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
         END $$",
    )
    .execute(&mut *c)
    .await
    .context("limpiar traslapes")?;

    // Manzanas de INEGI: frentes unidos por clave geoestadística. Los primeros 13 caracteres de la
    // clave son su AGEB, y los caracteres 6-9 su localidad (0001 = la ciudad, zona 01).
    sqlx::query(
        "CREATE TEMP TABLE real_mz ON COMMIT DROP AS
         SELECT k, left(k, 13) AS ageb, CASE substr(k, 6, 4) WHEN '0001' THEN '01' ELSE '02' END AS zona,
                geom, ''::text AS region, ''::text AS numero, 0::bigint AS manzana_id, 0::bigint AS colonia_id
           FROM (SELECT f->'properties'->>'CVEGEO' AS k,
                        ST_Multi(ST_CollectionExtract(ST_MakeValid(ST_BuildArea(ST_Union(
                          ST_SetSRID(ST_GeomFromGeoJSON(f->'geometry'), 4326)))), 3)) AS geom
                   FROM jsonb_array_elements($1::jsonb->'features') AS f GROUP BY 1) z
          WHERE NOT ST_IsEmpty(geom)",
    )
    .bind(FRENTES)
    .execute(&mut *c)
    .await
    .context("armar manzanas de INEGI")?;
    sqlx::query("CREATE INDEX ON real_mz USING gist (geom)")
        .execute(&mut *c)
        .await?;

    // Municipio: todo lo de INEGI con ~1 km de margen. INEGI no deja bajar el límite municipal
    // (AGEM) desde el visor, así que es un rectángulo; la franja del suroeste la usan las pruebas.
    sqlx::query(
        "INSERT INTO cartografia.municipio (municipio_id, nombre, geom)
         SELECT $1, 'Coatzacoalcos', ST_Multi(ST_Expand(ST_Envelope(ST_Collect(g)), 0.01))
           FROM (SELECT geom AS g FROM real_mz UNION ALL SELECT g FROM real_lote) x",
    )
    .bind(plan::MUNICIPIO)
    .execute(&mut *c)
    .await?;
    sqlx::query(
        "INSERT INTO cartografia.localidad (municipio_id, clave, nombre) VALUES ($1, $2, 'Coatzacoalcos')
         ON CONFLICT DO NOTHING",
    )
    .bind(plan::MUNICIPIO)
    .bind(plan::LOCALIDAD)
    .execute(&mut *c)
    .await?;

    // Cada predio a la manzana con la que más se encima, recortado a ella (pieza mayor).
    sqlx::query(
        "WITH a AS (
           SELECT DISTINCT ON (r.ord) r.ord, z.k,
                  (SELECT p.geom FROM ST_Dump(ST_CollectionExtract(ST_MakeValid(ST_Intersection(r.g, z.geom)), 3)) p
                    ORDER BY ST_Area(p.geom) DESC LIMIT 1) AS g
             FROM real_lote r JOIN real_mz z ON z.geom && r.g AND ST_Intersects(z.geom, r.g)
            ORDER BY r.ord, ST_Area(ST_Intersection(r.g, z.geom)) DESC)
         UPDATE real_lote r SET k = a.k, g = ST_Multi(a.g)
           FROM a WHERE a.ord = r.ord AND ST_Area(a.g) >= 0.5 * ST_Area(r.g)",
    )
    .execute(&mut *c)
    .await
    .context("asignar predios a manzanas")?;
    for sql in [
        "DELETE FROM real_lote WHERE k = ''",
        "UPDATE real_lote r SET lote = x.lote
           FROM (SELECT ord, row_number() OVER (PARTITION BY k ORDER BY ord) AS lote
                   FROM real_lote WHERE uso <> 'INDEFINIDO') x
          WHERE x.ord = r.ord",
        // Numeración catastral: lo que tiene predios primero, luego de norte a sur y de oeste a este.
        "WITH c AS (SELECT z.k, z.ageb, ST_X(ST_Centroid(z.geom)) AS x, ST_Y(ST_Centroid(z.geom)) AS y,
                           EXISTS (SELECT 1 FROM real_lote r WHERE r.k = z.k AND r.lote > 0) AS con
                      FROM real_mz z),
              ag AS (SELECT c.ageb, lpad(row_number() OVER (PARTITION BY min(z.zona)
                                                         ORDER BY bool_or(con) DESC, max(y) DESC, min(x))::text, 2, '0') AS region
                       FROM c JOIN real_mz z USING (k) GROUP BY c.ageb)
         UPDATE real_mz z SET region = ag.region,
                numero = lpad(n.numero::text, 3, '0')
           FROM ag, (SELECT k, row_number() OVER (PARTITION BY ageb ORDER BY con DESC, y DESC, x) AS numero FROM c) n
          WHERE ag.ageb = z.ageb AND n.k = z.k",
    ] {
        sqlx::query(sql).execute(&mut *c).await?;
    }
    if sinteticos {
        lotificar(c).await.context("lotificar manzanas")?;
    }

    // Regiones = AGEB de INEGI (las rurales no traen polígono: su envolvente), recortadas al municipio.
    sqlx::query(
        "WITH reg AS (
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
          WHERE (reg.zona, reg.numero) = (z.zona, z.region) AND mz.numero = z.numero",
    )
    .bind(AGEB)
    .bind(plan::MUNICIPIO)
    .execute(&mut *c)
    .await
    .context("regiones y manzanas")?;

    // Colonias: k-means de las manzanas; cada una es la unión de sus manzanas "cerrada" (+25 m, -20 m)
    // para que incluya sus calles y sea una zona continua. Cada una cede lo que ya tomó la anterior.
    sqlx::query(&format!(
        "WITH km AS (SELECT manzana_id, ST_ClusterKMeans(ST_Centroid(geom), {n}) OVER () AS col FROM real_mz),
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
          WHERE km.manzana_id = z.manzana_id",
        n = COLONIAS.len()
    ))
    .bind(COLONIAS)
    .execute(&mut *c)
    .await?;

    // Calles de INEGI: una calle por vialidad de cada localidad, un tramo por segmento dentro del
    // municipio. El tramo toma la colonia más cercana (a menos de ~30 m).
    sqlx::query(
        "CREATE TEMP TABLE real_via ON COMMIT DROP AS
         SELECT 'L' || (f->'properties'->>'CVE_LOC') || 'V' || (f->'properties'->>'CVEVIAL') AS codigo,
                f->'properties'->>'TIPOVIAL' AS tipo,
                nullif(f->'properties'->>'NOMVIAL', 'Ninguno') AS nombre,
                ST_SetSRID(ST_GeomFromGeoJSON(f->'geometry'), 4326) AS g
           FROM jsonb_array_elements($1::jsonb->'features') AS f",
    )
    .bind(VIALIDADES)
    .execute(&mut *c)
    .await
    .context("leer vialidades de INEGI")?;
    sqlx::query(
        "WITH v AS (SELECT r.* FROM real_via r JOIN cartografia.municipio m ON m.municipio_id = $1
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
           FROM tr",
    )
    .bind(plan::MUNICIPIO)
    .execute(&mut *c)
    .await
    .context("calles de INEGI")?;

    // Frente de cada predio: el tramo más cercano.
    sqlx::query(
        "UPDATE real_lote r SET tramo_id = (SELECT t.tramo_id FROM cartografia.tramo_calle t
                                              ORDER BY t.geom <-> r.g LIMIT 1)
          WHERE r.lote > 0",
    )
    .execute(&mut *c)
    .await?;

    // Superficie = la del polígono ya limpio (la del CAD no cuadra en los recortados).
    type Fila = (i64, String, String, String, i32, Decimal, String, Decimal);
    let filas: Vec<Fila> = sqlx::query_as(
        "SELECT r.ord, m.zona, m.region, m.numero, r.lote, round(ST_Area(ST_Transform(r.g, 32615))::numeric, 2), r.uso, v.valor_m2
           FROM real_lote r JOIN real_mz m USING (k)
           JOIN cartografia.valor_suelo v ON v.tramo_id = r.tramo_id
          WHERE r.lote > 0
          ORDER BY m.zona, m.region, m.numero, r.lote",
    )
    .fetch_all(&mut *c)
    .await?;
    Ok(filas
        .into_iter()
        .map(|(ord, zona, region, manzana, lote, superficie, uso, valor)| {
            let terreno = Terreno {
                zona,
                region,
                manzana,
                lote: format!("{lote:03}"),
                superficie,
                uso,
                valor_m2: Dinero::redondear(valor).unwrap_or(Dinero::CERO),
            };
            (ord, terreno)
        })
        .collect())
}

/// Lotes sintéticos para todas las manzanas sin levantamiento (va después de numerar, así
/// la región 01 / manzana 001 sigue siendo la del CAD). En metros (UTM 15N):
/// - Puntos a lo largo del contorno cada 7-15 m (frentes de distinto ancho).
/// - Voronoi de esos puntos: entre dos puntos seguidos de una calle recta la línea de corte es
///   perpendicular a ella, así que los lotes salen rectangulares y pegados a la calle.
/// - Cada lote llega a un fondo de 15-30 m; el centro de las manzanas grandes queda como predio interior.
/// - Se encogen 2 cm para que el ida y vuelta de proyección no los traslape (el trigger es estricto).
///
/// Determinista: anchos, fondos y usos salen de `hashtext`, no de `random()`.
async fn lotificar(c: &mut PgConnection) -> anyhow::Result<()> {
    sqlx::query(
        "CREATE TEMP TABLE real_parte ON COMMIT DROP AS
         SELECT z.k, coalesce(d.path[1], 1) AS parte, d.geom AS g, ST_ExteriorRing(d.geom) AS anillo,
                ST_Perimeter(d.geom) AS largo, 15 + abs(hashtext('fondo:' || z.k)) % 16 AS fondo
           FROM real_mz z
          -- Algunas manzanas de INEGI se enciman: cede la de clave mayor (y siempre ante una del CAD).
          CROSS JOIN LATERAL (SELECT ST_CollectionExtract(ST_MakeValid(coalesce(ST_Difference(z.geom, ST_Union(o.geom)), z.geom)), 3) AS g
                                FROM real_mz o
                               WHERE o.k <> z.k AND o.geom && z.geom AND ST_Relate(o.geom, z.geom, '2********')
                                 AND (o.k < z.k OR EXISTS (SELECT 1 FROM real_lote r WHERE r.k = o.k))) l
          CROSS JOIN LATERAL ST_Dump(ST_SimplifyPreserveTopology(ST_Transform(l.g, 32615), 0.5)) d
          WHERE NOT EXISTS (SELECT 1 FROM real_lote r WHERE r.k = z.k)",
    )
    .execute(&mut *c)
    .await?;
    sqlx::query(
        "WITH pt AS (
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
                      ST_Buffer(ST_Transform(p.g, 4326), -0.0000002), z.geom)), 3)) AS g
               FROM pieza p JOIN real_mz z USING (k)
              WHERE ST_Area(p.g) >= 40),
              num AS (
             SELECT k, g, row_number() OVER (ORDER BY k, ST_Y(ST_Centroid(g)) DESC, ST_X(ST_Centroid(g))) AS n,
                    row_number() OVER (PARTITION BY k ORDER BY ST_Y(ST_Centroid(g)) DESC, ST_X(ST_Centroid(g))) AS lote
               FROM lote WHERE NOT ST_IsEmpty(g))
         INSERT INTO real_lote (ord, uso, g, k, lote, tramo_id)
         SELECT 1000000 + n, CASE WHEN abs(hashtext('uso:' || n)) % 100 < 8 THEN 'COMERCIAL' ELSE 'HABITACIONAL' END,
                g, k, lote, 0
           FROM num WHERE lote <= 999",
    )
    .execute(&mut *c)
    .await?;
    Ok(())
}
