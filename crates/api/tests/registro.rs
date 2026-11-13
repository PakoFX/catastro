//! POST /api/v1/cuentas: registro con verificación de correo en la cola.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::http::StatusCode;
use serde_json::json;
use uuid::Uuid;

#[tokio::test]
async fn registra_encola_verificacion_y_rechaza_duplicados() {
    let app = comun::app().await;
    let correo = format!("{}@correo.mx", Uuid::now_v7().simple());
    let cuerpo = json!({
        "nombre": "ana", "primer_apellido": "pérez", "curp": comun::curp_unica(),
        "correo": correo, "celular": "229 123 4567", "contrasena": "una-contrasena-larga"
    });

    let (estado, r) = comun::post(&app, "/api/v1/cuentas", cuerpo.clone()).await;
    assert_eq!(estado, StatusCode::CREATED, "{r}");
    assert_eq!(r["estado"], "pendiente");

    // El correo salió a la cola con un enlace; el token no está en claro en la BD.
    let pool = comun::pool_app().await;
    let html: String = sqlx::query_scalar(
        "SELECT payload->>'html' FROM auditoria.cola_trabajo WHERE tipo = 'enviar_correo' AND payload->>'para' = $1",
    )
    .bind(&correo)
    .fetch_one(&pool)
    .await
    .unwrap();
    assert!(html.contains("http://localhost:5173/verificar-correo?token="));

    let (estado, r) = comun::post(&app, "/api/v1/cuentas", cuerpo).await;
    assert_eq!(estado, StatusCode::CONFLICT, "{r}");
}

#[tokio::test]
async fn reporta_todos_los_campos_invalidos_juntos() {
    let app = comun::app().await;
    let (estado, r) = comun::post(
        &app,
        "/api/v1/cuentas",
        json!({
            "nombre": "Ana", "primer_apellido": "Pérez", "curp": "NOESCURP",
            "correo": "ana@", "celular": "123", "contrasena": "corta"
        }),
    )
    .await;
    assert_eq!(estado, StatusCode::UNPROCESSABLE_ENTITY);
    for campo in ["curp", "correo", "celular", "contrasena"] {
        assert!(r["campos"][campo].is_string(), "falta {campo}: {r}");
    }
}
