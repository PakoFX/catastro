//! RF-EST-01..03: cobertura de servicios por colonia, calles con menos servicios y
//! exportación, con filtro de zona y uso. Solo DIR y ANA.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::http::StatusCode;
use catastro_core::Rol;
use comun::pedir;

async fn bajar(app: &axum::Router, ruta: &str, cookie: &str) -> (StatusCode, Vec<u8>) {
    let req = axum::http::Request::get(ruta)
        .header("cookie", cookie)
        .body(axum::body::Body::empty())
        .unwrap();
    let r = tower::ServiceExt::oneshot(app.clone(), req).await.unwrap();
    let e = r.status();
    (
        e,
        axum::body::to_bytes(r.into_body(), usize::MAX).await.unwrap().to_vec(),
    )
}

#[tokio::test]
async fn rf_est_01_02_03_servicios_por_colonia_y_calle() {
    let dueno = comun::dueno_con_datos().await;
    let app = comun::app().await;
    let (_, dir) = comun::sesion_de_rol(&dueno, Rol::Director).await;
    let (_, ciu) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let ruta = "/api/v1/estadisticas/servicios";

    let (e, _) = pedir(&app, "GET", ruta, Some(&ciu), None).await;
    assert_eq!(e, StatusCode::FORBIDDEN);
    let (e, t) = pedir(&app, "GET", ruta, Some(&dir), None).await;
    assert_eq!(e, StatusCode::OK, "{t}");
    let predios = t["predios"].as_i64().unwrap();
    assert!(predios > 1000, "{t}");
    assert_eq!(t["cobertura"].as_array().unwrap().len(), 9);
    let agua = t["cobertura"][0]["porcentaje"].as_f64().unwrap();
    assert!(agua > 0.0 && agua < 100.0, "datagen deja huecos: {agua}");
    let colonias = t["colonias"].as_array().unwrap();
    assert!(colonias.len() > 1);
    assert_eq!(
        colonias.iter().map(|c| c["predios"].as_i64().unwrap()).sum::<i64>(),
        predios,
        "las colonias suman el total"
    );
    let calles: Vec<i64> = t["calles"]
        .as_array()
        .unwrap()
        .iter()
        .map(|c| c["servicios"].as_i64().unwrap())
        .collect();
    assert_eq!(calles.len(), 10);
    assert!(calles.is_sorted(), "menos servicios primero: {calles:?}");

    // Filtros: la zona suburbana es una parte; un valor desconocido es 422.
    let (_, s) = pedir(&app, "GET", &format!("{ruta}?zona=suburbana&uso="), Some(&dir), None).await;
    let sub = s["predios"].as_i64().unwrap();
    assert!(sub > 0 && sub < predios, "{sub} de {predios}");
    let (e, p) = pedir(&app, "GET", &format!("{ruta}?uso=hotel"), Some(&dir), None).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "{p}");

    // RF-EST-03: CSV (con BOM para Excel) y PDF.
    let (e, csv) = bajar(&app, &format!("{ruta}/csv?zona=urbana"), &dir).await;
    assert_eq!(e, StatusCode::OK);
    let csv = String::from_utf8(csv).unwrap();
    assert!(csv.starts_with("\u{feff}Colonia,Predios,Agua potable (%)"), "{csv}");
    let (e, pdf) = bajar(&app, &format!("{ruta}/pdf"), &dir).await;
    assert_eq!(e, StatusCode::OK);
    assert!(pdf.starts_with(b"%PDF-"));
    assert_eq!(bajar(&app, &format!("{ruta}/pdf"), &ciu).await.0, StatusCode::FORBIDDEN);
}
