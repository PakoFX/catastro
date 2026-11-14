//! Cartografía real: los polígonos del levantamiento de Coatzacoalcos
//! (`db/predios_coatza_poligonos.geojson`, exportado de CAD). Es la única geometría: el
//! municipio, las regiones, manzanas, colonias y calles salen de aquí.
//!
//! - El CAD trae duplicados y astillas de traslape: cada polígono se recorta contra los ya
//!   aceptados (con 2 cm de holgura) y se descarta si pierde más de la mitad.
//! - Manzana = predios que se tocan (DBSCAN, 0.5 m). Dos regiones partidas por la mediana
//!   oeste-este (la 02 es suburbana); manzanas numeradas de norte a sur.
//! - Los terrenos `INDEFINIDO` quedan dentro de su manzana pero sin registrar: son los huecos
//!   donde el editor da altas nuevas.
//! - Colonias por k-means de las manzanas; cada manzana recibe un tramo de calle alrededor.

use anyhow::Context;
use catastro_core::Dinero;
use rust_decimal::Decimal;
use sqlx::PgConnection;

use crate::plan::{self, CALLES, COLONIAS, Terreno};

const GEOJSON: &str = include_str!("../../../db/predios_coatza_poligonos.geojson");
const N_COLONIAS: usize = 8;

/// Deja la cartografía en la BD y las tablas temporales `real_lote` (ord, geometría) y
/// `real_mz` (manzana, colonia, tramo) para la carga de predios. Devuelve los terrenos a
/// registrar, ordenados por clave, cada uno con su `ord` del GeoJSON.
pub async fn cartografia(c: &mut PgConnection) -> anyhow::Result<Vec<(i64, Terreno)>> {
    sqlx::query(
        "CREATE TEMP TABLE real_lote ON COMMIT DROP AS
         SELECT ord, f->'properties'->>'destino_uso' AS uso, (f->'properties'->>'superficie_m2')::numeric AS sup,
                ST_SetSRID(ST_GeomFromGeoJSON(f->'geometry'), 4326) AS g, 0 AS k, 0 AS lote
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

    // Municipio: el levantamiento con ~3 km de margen (la franja del suroeste la usan las pruebas).
    sqlx::query(
        "INSERT INTO cartografia.municipio (municipio_id, nombre, geom)
         SELECT $1, 'Coatzacoalcos', ST_Multi(ST_Expand(ST_Envelope(ST_Collect(g)), 0.03)) FROM real_lote",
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

    // Manzanas: grupo, región (mediana oeste-este) y número de norte a sur dentro de la región.
    for sql in [
        "WITH k AS (SELECT ord, ST_ClusterDBSCAN(ST_Transform(g, 32615), 0.5, 1) OVER () AS k FROM real_lote)
         UPDATE real_lote r SET k = k.k FROM k WHERE k.ord = r.ord",
        "UPDATE real_lote r SET lote = x.lote
           FROM (SELECT ord, row_number() OVER (PARTITION BY k ORDER BY ord) AS lote
                   FROM real_lote WHERE uso <> 'INDEFINIDO') x
          WHERE x.ord = r.ord",
        "CREATE TEMP TABLE real_mz ON COMMIT DROP AS
         SELECT k, ST_Multi(ST_CollectionExtract(ST_MakeValid(ST_Union(g)), 3)) AS geom,
                ''::text AS region, ''::text AS numero,
                0::bigint AS manzana_id, 0::bigint AS colonia_id, 0::bigint AS tramo_id
           FROM real_lote GROUP BY k",
        "WITH c AS (SELECT k, ST_X(ST_Centroid(geom)) AS x, ST_Y(ST_Centroid(geom)) AS y FROM real_mz),
              m AS (SELECT percentile_cont(0.5) WITHIN GROUP (ORDER BY x) AS x FROM c),
              r AS (SELECT c.k, c.x, c.y, CASE WHEN c.x <= m.x THEN '01' ELSE '02' END AS region FROM c, m)
         UPDATE real_mz z SET region = r.region,
                numero = lpad((SELECT count(*) FROM r o WHERE o.region = r.region AND (o.y, -o.x) >= (r.y, -r.x))::text, 3, '0')
           FROM r WHERE r.k = z.k",
    ] {
        sqlx::query(sql).execute(&mut *c).await?;
    }
    sqlx::query(
        "WITH reg AS (
             INSERT INTO cartografia.region (zona, numero, nombre, tipo_zona, geom)
             SELECT $1, region, 'Región ' || region,
                    CASE region WHEN '01' THEN 'urbana' ELSE 'suburbana' END::catalogo.tipo_zona,
                    ST_Multi(ST_ConvexHull(ST_Collect(geom)))
               FROM real_mz GROUP BY region
             RETURNING region_id, numero),
              mz AS (
             INSERT INTO cartografia.manzana (region_id, numero, geom)
             SELECT reg.region_id, z.numero, z.geom FROM real_mz z JOIN reg ON reg.numero = z.region
             RETURNING manzana_id, region_id, numero)
         UPDATE real_mz z SET manzana_id = mz.manzana_id
           FROM mz JOIN reg USING (region_id) WHERE reg.numero = z.region AND mz.numero = z.numero",
    )
    .bind(plan::ZONA)
    .execute(&mut *c)
    .await?;

    // Colonias: k-means de las manzanas, su unión a 3 m; cada una cede lo que ya tomó la anterior.
    sqlx::query(&format!(
        "WITH km AS (SELECT manzana_id, ST_ClusterKMeans(ST_Centroid(geom), {N_COLONIAS}) OVER () AS col FROM real_mz),
              g AS (SELECT col, ST_Union(ST_Buffer(z.geom::geography, 3)::geometry) AS geom
                      FROM real_mz z JOIN km USING (manzana_id) GROUP BY col),
              ins AS (INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
                      SELECT ($1::text[])[col + 1], 'Colonia', (96400 + 5 * col)::text,
                             ST_Multi(ST_CollectionExtract(ST_MakeValid(coalesce(
                               ST_Difference(geom, (SELECT ST_Union(h.geom) FROM g h WHERE h.col < g.col)), geom)), 3))
                        FROM g ORDER BY col
                      RETURNING colonia_id, codigo_postal)
         UPDATE real_mz z SET colonia_id = ins.colonia_id
           FROM km JOIN ins ON ins.codigo_postal = (96400 + 5 * km.col)::text
          WHERE km.manzana_id = z.manzana_id"
    ))
    .bind(&COLONIAS[..N_COLONIAS])
    .execute(&mut *c)
    .await?;

    // Un tramo de calle por manzana: su contorno a 5 m.
    sqlx::query(
        "WITH ca AS (INSERT INTO cartografia.calle (codigo_calle, tipo_vialidad, nombre)
                     SELECT 'R' || region || numero, 'Calle', ($1::text[])[1 + (k * 7) % cardinality($1::text[])]
                       FROM real_mz RETURNING calle_id, codigo_calle),
              tr AS (INSERT INTO cartografia.tramo_calle (calle_id, colonia_id, geom)
                     SELECT ca.calle_id, m.colonia_id,
                            (SELECT ST_ExteriorRing(d.geom) FROM ST_Dump(ST_Buffer(m.geom::geography, 5)::geometry) d
                              ORDER BY ST_Area(d.geom) DESC LIMIT 1)
                       FROM real_mz m JOIN ca ON ca.codigo_calle = 'R' || m.region || m.numero
                     RETURNING tramo_id, calle_id),
              upd AS (UPDATE real_mz m SET tramo_id = tr.tramo_id
                        FROM tr JOIN ca USING (calle_id) WHERE ca.codigo_calle = 'R' || m.region || m.numero)
         INSERT INTO cartografia.valor_suelo (tramo_id, valor_m2, vigencia, autorizado)
         SELECT tramo_id, 900 + abs(hashtext('suelo:' || tramo_id)) % 130 * 10, daterange('2026-01-01', '2027-01-01'), true
           FROM tr",
    )
    .bind(CALLES)
    .execute(&mut *c)
    .await?;

    // Superficie = la del polígono ya limpio (la del CAD no cuadra en los recortados).
    let filas: Vec<(i64, String, String, i32, Decimal, String, Decimal)> = sqlx::query_as(
        "SELECT r.ord, m.region, m.numero, r.lote, round(ST_Area(ST_Transform(r.g, 32615))::numeric, 2), r.uso, v.valor_m2
           FROM real_lote r JOIN real_mz m USING (k)
           JOIN cartografia.valor_suelo v ON v.tramo_id = m.tramo_id
          WHERE r.lote > 0
          ORDER BY m.region, m.numero, r.lote",
    )
    .fetch_all(&mut *c)
    .await?;
    Ok(filas
        .into_iter()
        .map(|(ord, region, manzana, lote, superficie, uso, valor)| {
            let terreno = Terreno {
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
