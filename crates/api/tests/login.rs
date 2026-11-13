//! Sesiones: login con cookie, bloqueo al 5.º fallo, sesión actual y logout.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::body::Body;
use axum::http::{Request, StatusCode};
use catastro_api::infra::argon::Argon;
use catastro_core::puertos::HashContrasenas;
use catastro_core::{Contrasena, Rol};
use http_body_util::BodyExt;
use serde_json::{Value, json};
use tower::ServiceExt;

const CLAVE: &str = "una-contrasena-larga";

async fn login(app: &axum::Router, correo: &str, clave: &str) -> (StatusCode, Option<String>) {
    let req = Request::post("/api/v1/sesiones")
        .header("content-type", "application/json")
        .body(Body::from(json!({ "correo": correo, "contrasena": clave }).to_string()))
        .unwrap();
    let r = app.clone().oneshot(req).await.unwrap();
    let cookie = r
        .headers()
        .get("set-cookie")
        .map(|v| v.to_str().unwrap().split(';').next().unwrap().to_owned());
    (r.status(), cookie)
}

async fn con_cookie(app: &axum::Router, metodo: &str, cookie: &str) -> (StatusCode, Value) {
    let req = Request::builder()
        .method(metodo)
        .uri("/api/v1/sesiones/actual")
        .header("cookie", cookie)
        .body(Body::empty())
        .unwrap();
    let r = app.clone().oneshot(req).await.unwrap();
    let estado = r.status();
    let b = r.into_body().collect().await.unwrap().to_bytes();
    (estado, serde_json::from_slice(&b).unwrap_or(Value::Null))
}

#[tokio::test]
async fn login_sesion_actual_y_logout() {
    let app = comun::app().await;
    let hash = Argon.hashear(&Contrasena::nueva(CLAVE.into()).unwrap()).await.unwrap();
    let u = comun::crear_usuario(&comun::pool_dueno().await, Rol::Ciudadano, &hash).await;

    assert_eq!(login(&app, "nadie@correo.mx", CLAVE).await.0, StatusCode::UNAUTHORIZED);
    let (estado, cookie) = login(&app, &u.correo.to_uppercase(), CLAVE).await;
    assert_eq!(estado, StatusCode::NO_CONTENT);
    let cookie = cookie.expect("Set-Cookie");

    let (estado, yo) = con_cookie(&app, "GET", &cookie).await;
    assert_eq!(estado, StatusCode::OK);
    assert_eq!(yo["rol"], "CIU");
    assert!(
        yo["permisos"]
            .as_array()
            .unwrap()
            .iter()
            .any(|p| p == "predio:ver:propios")
    );

    assert_eq!(con_cookie(&app, "DELETE", &cookie).await.0, StatusCode::NO_CONTENT);
    assert_eq!(
        con_cookie(&app, "GET", &cookie).await.0,
        StatusCode::UNAUTHORIZED,
        "revocada"
    );
}

#[tokio::test]
async fn cinco_fallos_bloquean_aunque_despues_acierte() {
    let app = comun::app().await;
    let hash = Argon.hashear(&Contrasena::nueva(CLAVE.into()).unwrap()).await.unwrap();
    let u = comun::crear_usuario(&comun::pool_dueno().await, Rol::Ciudadano, &hash).await;

    for _ in 0..5 {
        assert_eq!(
            login(&app, &u.correo, "otra-contrasena-mala").await.0,
            StatusCode::UNAUTHORIZED
        );
    }
    assert_eq!(
        login(&app, &u.correo, CLAVE).await.0,
        StatusCode::FORBIDDEN,
        "bloqueada 15 min"
    );
}

#[tokio::test]
async fn recuperar_cambia_la_clave_y_cierra_sesiones() {
    let app = comun::app().await;
    let hash = Argon.hashear(&Contrasena::nueva(CLAVE.into()).unwrap()).await.unwrap();
    let u = comun::crear_usuario(&comun::pool_dueno().await, Rol::Ciudadano, &hash).await;
    let (_, cookie) = login(&app, &u.correo, CLAVE).await;

    // Mismo 202 exista o no el correo.
    let (e, _) = comun::post(
        &app,
        "/api/v1/cuentas/recuperar",
        json!({ "correo": "nadie@correo.mx" }),
    )
    .await;
    assert_eq!(e, StatusCode::ACCEPTED);
    let (e, _) = comun::post(&app, "/api/v1/cuentas/recuperar", json!({ "correo": u.correo })).await;
    assert_eq!(e, StatusCode::ACCEPTED);

    let html: String = sqlx::query_scalar(
        "SELECT payload->>'html' FROM auditoria.cola_trabajo WHERE payload->>'para' = $1 ORDER BY trabajo_id DESC LIMIT 1",
    )
    .bind(&u.correo)
    .fetch_one(&comun::pool_app().await)
    .await
    .unwrap();
    let token = html
        .split("token=")
        .nth(1)
        .unwrap()
        .split('"')
        .next()
        .unwrap()
        .to_owned();

    let nueva = "otra-contrasena-nueva";
    let restablecer = |t: String| {
        comun::post(
            &app,
            "/api/v1/cuentas/restablecer",
            json!({ "token": t, "contrasena": nueva }),
        )
    };
    assert_eq!(restablecer(token.clone()).await.0, StatusCode::NO_CONTENT);
    assert_eq!(
        restablecer(token).await.0,
        StatusCode::UNPROCESSABLE_ENTITY,
        "un solo uso"
    );

    assert_eq!(
        con_cookie(&app, "GET", &cookie.unwrap()).await.0,
        StatusCode::UNAUTHORIZED,
        "sesión vieja revocada"
    );
    assert_eq!(login(&app, &u.correo, CLAVE).await.0, StatusCode::UNAUTHORIZED);
    assert_eq!(login(&app, &u.correo, nueva).await.0, StatusCode::NO_CONTENT);
}
