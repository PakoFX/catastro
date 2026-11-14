//! Pruebas de la fase 0 contra PostGIS real (docker compose up -d postgis).
#![allow(clippy::unwrap_used, clippy::expect_used)]

use std::sync::Arc;
use std::time::Duration;

use axum::Router;
use axum::body::Body;
use axum::http::{Request, StatusCode};
use axum::routing::get;
use http_body_util::BodyExt;
use sqlx::PgPool;
use tower::ServiceExt;
use uuid::Uuid;

use catastro_api::app::{self, AppState};
use catastro_api::auditoria::{Auditor, ObservadorBd};
use catastro_api::config::Config;

async fn pool() -> PgPool {
    dotenvy::dotenv().ok();
    let url = std::env::var("DATABASE_URL").expect("DATABASE_URL en .env");
    PgPool::connect(&url)
        .await
        .expect("PostGIS arriba: docker compose up -d postgis")
}

fn totp() -> catastro_api::infra::totp::Totp {
    catastro_api::infra::totp::Totp::desde_hex("000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f")
        .unwrap()
}

fn config() -> Config {
    Config {
        direccion: "127.0.0.1:0".parse().unwrap(),
        database_url: String::new(),
        database_url_publico: String::new(),
        origenes_cors: vec![],
        url_publica: "http://localhost:5173".into(),
        resend_api_key: None,
        correo_remitente: "Catastro <no@x.mx>".into(),
        webhook_openpay: None,
    }
}

#[tokio::test]
async fn salud_lista_responde_con_version_de_postgis() {
    let router = app::construir(
        AppState {
            pool: pool().await,
            pool_publico: pool().await,
            url_publica: "http://localhost:5173".into(),
            totp: totp(),
            webhook_openpay: None,
            archivos: catastro_api::infra::archivos::Archivos::memoria(),
            pasarela: catastro_api::infra::openpay::Pasarela::Falsa(std::sync::Arc::default()),
        },
        Arc::new(Auditor::default()),
        &config(),
    );
    let r = router
        .oneshot(Request::get("/api/v1/salud/lista").body(Body::empty()).unwrap())
        .await
        .unwrap();
    assert_eq!(r.status(), StatusCode::OK);
    assert!(
        r.headers().contains_key("x-request-id"),
        "toda respuesta lleva su request-id"
    );
    let cuerpo: serde_json::Value = serde_json::from_slice(&r.into_body().collect().await.unwrap().to_bytes()).unwrap();
    assert!(cuerpo["postgis"].as_str().unwrap().starts_with("3.5"));
}

#[tokio::test]
async fn cada_solicitud_queda_en_el_registro_con_su_ruta_como_patron() {
    let pool = pool().await;
    let (observador, escritor) = ObservadorBd::iniciar(pool.clone());
    let auditor = Arc::new(Auditor::default().suscribir(observador));
    let router: Router = app::con_auditoria(
        Router::new().route("/prueba/{id}", get(|| async { "ok" })),
        auditor.clone(),
    );

    let request_id = Uuid::now_v7();
    let r = router
        .oneshot(
            Request::get("/prueba/123?curp=XXXX")
                .header("x-request-id", request_id.to_string())
                .body(Body::empty())
                .unwrap(),
        )
        .await
        .unwrap();
    assert_eq!(r.status(), StatusCode::OK);

    drop(auditor); // suelta el último emisor: el escritor guarda y termina
    tokio::time::timeout(Duration::from_secs(5), escritor)
        .await
        .unwrap()
        .unwrap();

    let fila = sqlx::query!(
        "SELECT ruta, metodo, estado, registro_id FROM auditoria.registro_solicitud WHERE request_id = $1",
        request_id
    )
    .fetch_one(&pool)
    .await
    .unwrap();
    assert_eq!(fila.ruta, "/prueba/{id}", "se guarda el patrón, nunca la URL con datos");
    assert_eq!(fila.metodo, "GET");
    assert_eq!(fila.estado, 200);
    assert_eq!(fila.registro_id.get_version_num(), 7);
}

#[tokio::test]
async fn el_registro_de_solicitudes_no_se_puede_borrar() {
    let r = sqlx::query("DELETE FROM auditoria.registro_solicitud")
        .execute(&pool().await)
        .await;
    assert!(r.is_err());
}

#[test]
fn docs_api_openapi_json_esta_al_dia() {
    let generado = app::openapi().to_pretty_json().unwrap();
    let guardado = std::fs::read_to_string(concat!(env!("CARGO_MANIFEST_DIR"), "/../../docs/api/openapi.json"))
        .unwrap_or_default();
    assert!(
        generado.trim() == guardado.trim(),
        "docs/api/openapi.json está desactualizado: cargo run -q -p catastro-api -- openapi > docs/api/openapi.json"
    );
}
