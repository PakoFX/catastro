//! Fase 1 · listo cuando: reglas espaciales con PostGIS real (sin traslapes,
//! superficie calculada, clave catastral generada).
#![allow(clippy::unwrap_used, clippy::expect_used)]

use catastro_core::ClaveCatastral;
use catastro_datagen::{Opciones, asegurar};
use sqlx::PgPool;

async fn pool() -> PgPool {
    dotenvy::dotenv().ok();
    let pool = PgPool::connect(&std::env::var("DATABASE_URL_MIGRACIONES").expect("DATABASE_URL_MIGRACIONES"))
        .await
        .expect("PostGIS arriba");
    asegurar(&pool, &Opciones::default()).await.expect("datos sintéticos");
    pool
}

/// Solo los predios generados (otras pruebas insertan predios propios, sin localidad).
// Las altas en línea (RF-MOV-01) también quedan en la localidad 0001; las distingue quién las pidió.
fn generados(t: &str) -> String {
    format!("{t}.localidad = '0001' AND {t}.clave_catastral IS NOT NULL AND {t}.solicitado_por IS NULL")
}
const GENERADOS: &str = "localidad = '0001' AND clave_catastral IS NOT NULL AND solicitado_por IS NULL";

/// RF-EDI-03: sin traslapes entre predios (interiores que se cruzan).
#[tokio::test]
async fn rf_edi_03_predios_sin_traslapes_y_dentro_del_municipio() {
    let pool = pool().await;
    let (traslapes, area): (i64, f64) = sqlx::query_as(&format!(
        "SELECT count(*), coalesce(sum(ST_Area(ST_Transform(ST_Intersection(a.geom, b.geom), 32615))), 0)
           FROM cartografia.predio a JOIN cartografia.predio b
             ON a.predio_id < b.predio_id AND a.geom && b.geom AND ST_Relate(a.geom, b.geom, '2********')
          WHERE {} AND {}",
        generados("a"),
        generados("b")
    ))
    .fetch_one(&pool)
    .await
    .unwrap();
    assert_eq!((traslapes, area), (0, 0.0));

    let fuera: i64 = sqlx::query_scalar(&format!(
        "SELECT count(*) FROM cartografia.predio p
           LEFT JOIN cartografia.municipio m ON ST_CoveredBy(p.geom, m.geom)
           LEFT JOIN cartografia.manzana z ON z.manzana_id = p.manzana_id
          WHERE {}
            AND (m.municipio_id IS NULL OR NOT ST_IsValid(p.geom)
                 OR NOT ST_CoveredBy(p.geom, ST_Buffer(z.geom::geography, 0.5)::geometry))",
        generados("p")
    ))
    .fetch_one(&pool)
    .await
    .unwrap();
    assert_eq!(fuera, 0, "todo predio válido, dentro del municipio y de su manzana");
}

/// RF-EDI-02: superficie calculada en UTM 15N.
#[tokio::test]
async fn rf_edi_02_superficie_calculada_coincide_con_st_area() {
    let pool = pool().await;
    let (n, malos, legal_lejos): (i64, i64, i64) = sqlx::query_as(&format!(
        "SELECT count(*),
                count(*) FILTER (WHERE superficie_calc_m2 IS NULL
                                    OR abs(superficie_calc_m2 - ST_Area(ST_Transform(geom, 32615))) > 0.01),
                count(*) FILTER (WHERE abs(superficie_m2 - superficie_calc_m2) > superficie_calc_m2 * 0.035)
           FROM cartografia.predio WHERE {GENERADOS}"
    ))
    .fetch_one(&pool)
    .await
    .unwrap();
    assert!(n >= 1000, "se generaron {n} predios");
    assert_eq!(malos, 0);
    assert_eq!(
        legal_lejos, 0,
        "la superficie legal difiere a lo más 3 % de la calculada"
    );
}

/// Clave catastral de 22 dígitos con dígito verificador de core, única.
#[tokio::test]
async fn clave_catastral_valida_en_todos_los_predios() {
    let pool = pool().await;
    let claves: Vec<String> = sqlx::query_scalar(&format!(
        "SELECT clave_catastral FROM cartografia.predio WHERE {GENERADOS}"
    ))
    .fetch_all(&pool)
    .await
    .unwrap();
    assert!(claves.len() >= 1000);
    for c in &claves {
        assert!(ClaveCatastral::nueva(c).is_ok(), "{c}");
    }
}

/// Padrón: CURP/RFC válidos, porcentajes en 100 y titular por predio.
#[tokio::test]
async fn padron_e_historial_consistentes() {
    let pool = pool().await;
    let curps: Vec<String> = sqlx::query_scalar("SELECT curp FROM padron.persona WHERE curp IS NOT NULL")
        .fetch_all(&pool)
        .await
        .unwrap();
    assert!(curps.iter().all(|c| catastro_core::Curp::nueva(c).is_ok()));

    let sin_100: i64 = sqlx::query_scalar(&format!(
        "SELECT count(*) FROM (
           SELECT p.predio_id FROM cartografia.predio p
             JOIN padron.propietario_predio pp ON pp.predio_id = p.predio_id AND upper_inf(pp.vigencia)
            WHERE {} GROUP BY p.predio_id HAVING sum(pp.porcentaje) <> 100) x",
        generados("p")
    ))
    .fetch_one(&pool)
    .await
    .unwrap();
    assert_eq!(sin_100, 0);

    // 12 bimestres por predio y adeudo cerca del 20 % (ERS §10.3).
    let (bimestres, con_adeudo, predios): (i64, i64, i64) = sqlx::query_as(&format!(
        "SELECT (SELECT count(*) FROM padron.historial_predial h JOIN cartografia.predio p USING (predio_id)
                  WHERE {g}),
                (SELECT count(*) FROM padron.mv_adeudo_predio a JOIN cartografia.predio p USING (predio_id)
                  WHERE {g} AND NOT a.al_corriente),
                (SELECT count(*) FROM cartografia.predio WHERE {GENERADOS})",
        g = generados("p")
    ))
    .fetch_one(&pool)
    .await
    .unwrap();
    assert_eq!(bimestres, predios * 12);
    let pct = con_adeudo as f64 / predios as f64;
    assert!((0.15..0.26).contains(&pct), "adeudo en {pct}");
}
