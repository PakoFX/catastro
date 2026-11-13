//! RF-TRA-01/02/04: el ciudadano solicita sobre sus predios, ve solo sus
//! trámites, cancela en «recibido»; ventanilla ve la bandeja.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::http::StatusCode;
use catastro_core::Rol;
use comun::pedir;
use serde_json::json;

#[tokio::test]
async fn rf_tra_01_solicitar_cedula_y_seguirla() {
    let dueno = comun::dueno_con_datos().await;
    let app = comun::app().await;
    let (a, ca) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (b, cb) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (_, ven) = comun::sesion_de_rol(&dueno, Rol::Ventanilla).await;
    let (_, pa) = comun::predio_de_prueba(&dueno, Some(a.persona_id)).await;
    let (_, pb) = comun::predio_de_prueba(&dueno, Some(b.persona_id)).await;

    // Predio ajeno: 404, no 403 (no revela que existe).
    let (e, _) = pedir(
        &app,
        "POST",
        "/api/v1/tramites",
        Some(&ca),
        Some(json!({"tipo": "cedula", "predio": pb})),
    )
    .await;
    assert_eq!(e, StatusCode::NOT_FOUND);
    // En línea solo cédula y no adeudo.
    let (e, j) = pedir(
        &app,
        "POST",
        "/api/v1/tramites",
        Some(&ca),
        Some(json!({"tipo": "fusion", "predio": pa})),
    )
    .await;
    assert_eq!(
        (e, j["campos"]["tipo"].is_string()),
        (StatusCode::UNPROCESSABLE_ENTITY, true)
    );

    let (e, t) = pedir(
        &app,
        "POST",
        "/api/v1/tramites",
        Some(&ca),
        Some(json!({"tipo": "cedula", "predio": pa})),
    )
    .await;
    assert_eq!(e, StatusCode::CREATED, "{t}");
    let folio = t["folio"].as_str().unwrap().to_owned();
    assert!(folio.starts_with("CAT-"));
    assert_eq!(t["estado"], "recibido");
    assert_eq!(t["predio_uuid"], pa.to_string());
    assert_eq!(t["eventos"].as_array().unwrap().len(), 1);
    let claves: Vec<&str> = t["requisitos"]
        .as_array()
        .unwrap()
        .iter()
        .map(|r| r["clave"].as_str().unwrap())
        .collect();
    assert!(
        claves.contains(&"INE") && !claves.contains(&"ACTA_CONSTITUTIVA"),
        "persona física: {claves:?}"
    );
    // 15 días hábiles: al menos 21 naturales después.
    let limite = chrono::NaiveDate::parse_from_str(t["fecha_limite"].as_str().unwrap(), "%Y-%m-%d").unwrap();
    assert!((limite - chrono::Utc::now().date_naive()).num_days() >= 20);

    // Otro igual mientras sigue abierto: 409. No adeudo sí se puede.
    let (e, _) = pedir(
        &app,
        "POST",
        "/api/v1/tramites",
        Some(&ca),
        Some(json!({"tipo": "cedula", "predio": pa})),
    )
    .await;
    assert_eq!(e, StatusCode::CONFLICT);
    let (e, _) = pedir(
        &app,
        "POST",
        "/api/v1/tramites",
        Some(&ca),
        Some(json!({"tipo": "no_adeudo", "predio": pa})),
    )
    .await;
    assert_eq!(e, StatusCode::CREATED);

    // Mis trámites: solo los míos.
    let (_, mios) = pedir(&app, "GET", "/api/v1/tramites/mios", Some(&ca), None).await;
    assert_eq!(mios["total"], 2);
    let (_, ajenos) = pedir(&app, "GET", "/api/v1/tramites/mios", Some(&cb), None).await;
    assert_eq!(ajenos["total"], 0);
    let (e, _) = pedir(&app, "GET", &format!("/api/v1/tramites/{folio}"), Some(&cb), None).await;
    assert_eq!(e, StatusCode::NOT_FOUND);

    // Ventanilla: bandeja (con filtro) y detalle; el ciudadano no ve la bandeja.
    let (e, _) = pedir(&app, "GET", "/api/v1/tramites", Some(&ca), None).await;
    assert_eq!(e, StatusCode::FORBIDDEN);
    let (e, bandeja) = pedir(
        &app,
        "GET",
        "/api/v1/tramites?tipo=cedula&estado=recibido&por_pagina=100",
        Some(&ven),
        None,
    )
    .await;
    assert_eq!(e, StatusCode::OK);
    assert!(
        bandeja["elementos"]
            .as_array()
            .unwrap()
            .iter()
            .any(|t| t["folio"] == folio.as_str())
    );
    let (e, _) = pedir(&app, "GET", "/api/v1/tramites?estado=inventado", Some(&ven), None).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);

    // Ventanilla no cancela; el solicitante sí, una vez.
    let (e, _) = pedir(
        &app,
        "POST",
        &format!("/api/v1/tramites/{folio}/cancelar"),
        Some(&ven),
        None,
    )
    .await;
    assert_eq!(e, StatusCode::FORBIDDEN);
    let (e, c) = pedir(
        &app,
        "POST",
        &format!("/api/v1/tramites/{folio}/cancelar"),
        Some(&ca),
        None,
    )
    .await;
    assert_eq!((e, c["estado"].as_str()), (StatusCode::OK, Some("cancelado")));
    assert_eq!(c["eventos"].as_array().unwrap().len(), 2);
    let (e, _) = pedir(
        &app,
        "POST",
        &format!("/api/v1/tramites/{folio}/cancelar"),
        Some(&ca),
        None,
    )
    .await;
    assert_eq!(e, StatusCode::CONFLICT);
    // Cancelado ya no bloquea uno nuevo.
    let (e, _) = pedir(
        &app,
        "POST",
        "/api/v1/tramites",
        Some(&ca),
        Some(json!({"tipo": "cedula", "predio": pa})),
    )
    .await;
    assert_eq!(e, StatusCode::CREATED);
}
