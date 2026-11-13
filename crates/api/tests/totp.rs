//! RF-CTA-08: enrolamiento TOTP, segundo factor por sesión y bloqueo por códigos malos.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::body::Body;
use axum::http::{Request, StatusCode};
use catastro_api::infra::argon::Argon;
use catastro_core::puertos::HashContrasenas;
use catastro_core::{Contrasena, Rol};
use http_body_util::BodyExt;
use serde_json::{Value, json};
use totp_rs::{Algorithm, Secret, TOTP};
use tower::ServiceExt;

const CLAVE: &str = "una-contrasena-larga";

async fn pedir(app: &axum::Router, metodo: &str, ruta: &str, cookie: &str, cuerpo: Value) -> (StatusCode, Value) {
    let req = Request::builder()
        .method(metodo)
        .uri(ruta)
        .header("cookie", cookie)
        .header("content-type", "application/json")
        .body(Body::from(cuerpo.to_string()))
        .unwrap();
    let r = app.clone().oneshot(req).await.unwrap();
    let e = r.status();
    let b = r.into_body().collect().await.unwrap().to_bytes();
    (e, serde_json::from_slice(&b).unwrap_or(Value::Null))
}

async fn login(app: &axum::Router, correo: &str) -> String {
    let req = Request::post("/api/v1/sesiones")
        .header("content-type", "application/json")
        .body(Body::from(json!({ "correo": correo, "contrasena": CLAVE }).to_string()))
        .unwrap();
    let r = app.clone().oneshot(req).await.unwrap();
    assert_eq!(r.status(), StatusCode::NO_CONTENT);
    r.headers()["set-cookie"]
        .to_str()
        .unwrap()
        .split(';')
        .next()
        .unwrap()
        .to_owned()
}

fn codigo(secreto: &str) -> String {
    let bytes = Secret::Encoded(secreto.to_owned()).to_bytes().unwrap();
    TOTP::new_unchecked(Algorithm::SHA1, 6, 1, 30, bytes)
        .generate_current()
        .unwrap()
}

async fn segundo_factor(app: &axum::Router, cookie: &str) -> bool {
    pedir(app, "GET", "/api/v1/sesiones/actual", cookie, Value::Null)
        .await
        .1["segundo_factor"]
        == true
}

#[tokio::test]
async fn enrola_verifica_y_bloquea() {
    let app = comun::app().await;
    let hash = Argon.hashear(&Contrasena::nueva(CLAVE.into()).unwrap()).await.unwrap();
    let u = comun::crear_usuario(&comun::pool_dueno().await, Rol::Director, &hash).await;

    let cookie = login(&app, &u.correo).await;
    assert!(!segundo_factor(&app, &cookie).await);

    // Enrolar: secreto → código malo 422 → código bueno 204 y sesión con segundo factor.
    let (e, nuevo) = pedir(&app, "POST", "/api/v1/sesiones/actual/totp", &cookie, Value::Null).await;
    assert_eq!(e, StatusCode::OK);
    let secreto = nuevo["secreto"].as_str().unwrap().to_owned();
    assert!(nuevo["uri"].as_str().unwrap().starts_with("otpauth://totp/"));
    let confirmar = |c: String| {
        pedir(
            &app,
            "PUT",
            "/api/v1/sesiones/actual/totp",
            &cookie,
            json!({ "secreto": secreto, "codigo": c }),
        )
    };
    assert_eq!(confirmar("000000".into()).await.0, StatusCode::UNPROCESSABLE_ENTITY);
    assert_eq!(confirmar(codigo(&secreto)).await.0, StatusCode::NO_CONTENT);
    assert!(segundo_factor(&app, &cookie).await);
    assert_eq!(
        pedir(&app, "POST", "/api/v1/sesiones/actual/totp", &cookie, Value::Null)
            .await
            .0,
        StatusCode::CONFLICT
    );

    // Sesión nueva: sin segundo factor hasta dar el código.
    let otra = login(&app, &u.correo).await;
    assert!(!segundo_factor(&app, &otra).await);
    let verificar = |c: String| {
        pedir(
            &app,
            "POST",
            "/api/v1/sesiones/actual/segundo-factor",
            &otra,
            json!({ "codigo": c }),
        )
    };
    assert_eq!(verificar(codigo(&secreto)).await.0, StatusCode::NO_CONTENT);
    assert!(segundo_factor(&app, &otra).await);

    // Cinco códigos malos bloquean, aunque luego llegue uno bueno.
    let tercera = login(&app, &u.correo).await;
    let verificar = |c: String| {
        pedir(
            &app,
            "POST",
            "/api/v1/sesiones/actual/segundo-factor",
            &tercera,
            json!({ "codigo": c }),
        )
    };
    for _ in 0..5 {
        assert_eq!(verificar("000000".into()).await.0, StatusCode::UNPROCESSABLE_ENTITY);
    }
    assert_eq!(verificar(codigo(&secreto)).await.0, StatusCode::FORBIDDEN);
}
