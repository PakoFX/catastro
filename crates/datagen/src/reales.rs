//! Cartografía real de Coatzacoalcos:
//! - Predios: el levantamiento CAD (`db/predios_coatza_poligonos.geojson`).
//! - Manzanas, regiones y calles: Marco Geoestadístico 2025 de INEGI (`db/inegi/*.geojson`,
//!   salen de `make inegi`). Las manzanas se arman uniendo los frentes de manzana (INEGI no deja
//!   bajar la capa de manzanas desde el visor); cada AGEB urbana es una región catastral.
//!
//! - El CAD trae duplicados y astillas de traslape: cada polígono se recorta contra los ya
//!   aceptados (con 2 cm de holgura) y se descarta si pierde más de la mitad.
//! - El CAD dibuja los lotes unos metros más grandes que INEGI sus manzanas: cada predio va a la
//!   manzana con la que más se encima y se recorta a ella; si le queda menos de la mitad, se
//!   descarta. Así el trigger (predio dentro de su manzana) sigue estricto.
//! - La numeración es catastral, no la de INEGI: regiones y manzanas con predios primero, de norte
//!   a sur. Así la región 01, manzana 001 sigue teniendo los lotes de las cuentas demo.
//! - La región 02 es suburbana (dato ficticio para los filtros por zona); las demás, urbanas.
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
const N_COLONIAS: usize = 20;

/// Deja la cartografía en la BD y las tablas temporales `real_lote` (ord, geometría, tramo) y
/// `real_mz` (manzana, colonia) para la carga de predios. Devuelve los terrenos a registrar,
/// ordenados por clave, cada uno con su `ord` del GeoJSON.
pub async fn cartografia(c: &mut PgConnection) -> anyhow::Result<Vec<(i64, Terreno)>> {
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

    // Municipio: el levantamiento con ~3 km de margen (la franja del suroeste la usan las pruebas).
    // Es el mismo recorte que INEGI_RECORTE en el Makefile.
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

    // Manzanas de INEGI: frentes unidos por clave geoestadística, solo las que caen completas en
    // el municipio. Los primeros 13 caracteres de la clave son su AGEB.
    sqlx::query(
        "CREATE TEMP TABLE real_mz ON COMMIT DROP AS
         SELECT k, left(k, 13) AS ageb, geom, ''::text AS region, ''::text AS numero,
                0::bigint AS manzana_id, 0::bigint AS colonia_id
           FROM (SELECT f->'properties'->>'CVEGEO' AS k,
                        ST_Multi(ST_CollectionExtract(ST_MakeValid(ST_BuildArea(ST_Union(
                          ST_SetSRID(ST_GeomFromGeoJSON(f->'geometry'), 4326)))), 3)) AS geom
                   FROM jsonb_array_elements($1::jsonb->'features') AS f GROUP BY 1) z
          WHERE NOT ST_IsEmpty(geom)
            AND ST_CoveredBy(geom, (SELECT geom FROM cartografia.municipio WHERE municipio_id = $2))",
    )
    .bind(FRENTES)
    .bind(plan::MUNICIPIO)
    .execute(&mut *c)
    .await
    .context("armar manzanas de INEGI")?;
    sqlx::query("CREATE INDEX ON real_mz USING gist (geom)")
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
              ag AS (SELECT ageb, lpad(row_number() OVER (ORDER BY bool_or(con) DESC, max(y) DESC, min(x))::text, 2, '0') AS region
                       FROM c GROUP BY ageb)
         UPDATE real_mz z SET region = ag.region,
                numero = lpad(n.numero::text, 3, '0')
           FROM ag, (SELECT k, row_number() OVER (PARTITION BY ageb ORDER BY con DESC, y DESC, x) AS numero FROM c) n
          WHERE ag.ageb = z.ageb AND n.k = z.k",
    ] {
        sqlx::query(sql).execute(&mut *c).await?;
    }

    // Regiones = AGEB urbanas de INEGI, recortadas al municipio.
    sqlx::query(
        "WITH reg AS (
             INSERT INTO cartografia.region (zona, numero, nombre, tipo_zona, geom)
             SELECT $1, z.region, 'AGEB ' || substr(z.ageb, 10, 3) || '-' || substr(z.ageb, 13, 1),
                    CASE z.region WHEN '02' THEN 'suburbana' ELSE 'urbana' END::catalogo.tipo_zona,
                    ST_Multi(ST_CollectionExtract(ST_MakeValid(ST_Intersection(
                      coalesce(a.g, ST_ConvexHull(z.geom)), m.geom)), 3))
               FROM (SELECT ageb, region, ST_Collect(geom) AS geom FROM real_mz GROUP BY ageb, region) z
               JOIN cartografia.municipio m ON m.municipio_id = $3
               LEFT JOIN (SELECT f->'properties'->>'CVEGEO' AS ageb,
                                 ST_SetSRID(ST_GeomFromGeoJSON(f->'geometry'), 4326) AS g
                            FROM jsonb_array_elements($2::jsonb->'features') AS f) a USING (ageb)
             RETURNING region_id, numero),
              mz AS (
             INSERT INTO cartografia.manzana (region_id, numero, geom)
             SELECT reg.region_id, z.numero, z.geom FROM real_mz z JOIN reg ON reg.numero = z.region
             RETURNING manzana_id, region_id, numero)
         UPDATE real_mz z SET manzana_id = mz.manzana_id
           FROM mz JOIN reg USING (region_id) WHERE reg.numero = z.region AND mz.numero = z.numero",
    )
    .bind(plan::ZONA)
    .bind(AGEB)
    .bind(plan::MUNICIPIO)
    .execute(&mut *c)
    .await
    .context("regiones y manzanas")?;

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
    let filas: Vec<(i64, String, String, i32, Decimal, String, Decimal)> = sqlx::query_as(
        "SELECT r.ord, m.region, m.numero, r.lote, round(ST_Area(ST_Transform(r.g, 32615))::numeric, 2), r.uso, v.valor_m2
           FROM real_lote r JOIN real_mz m USING (k)
           JOIN cartografia.valor_suelo v ON v.tramo_id = r.tramo_id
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
