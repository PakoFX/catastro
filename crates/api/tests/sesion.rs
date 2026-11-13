//! Extractor de sesión: cookie → actor y permisos; 401 sin sesión vigente.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::Router;
use axum::body::Body;
use axum::http::{Request, StatusCode};
use axum::routing::get;
use tower::ServiceExt;
use uuid::Uuid;

use catastro_api::app::AppState;
use catastro_api::error::AppError;
use catastro_api::sesion::{COOKIE, Sesion};
use catastro_core::Rol;

fn router(estado: AppState) -> Router {
    Router::new()
        .route(
            "/firmar",
            get(|s: Sesion| async move {
                let actor = s.exigir("cedula:firmar:todos")?;
                Ok::<_, AppError>(actor.rol.as_str())
            }),
        )
        .with_state(estado)
}

async fn pedir(r: &Router, sesion: Option<Uuid>) -> StatusCode {
    let mut req = Request::get("/firmar");
    if let Some(id) = sesion {
        req = req.header("cookie", format!("otra=1; {COOKIE}={id}"));
    }
    r.clone()
        .oneshot(req.body(Body::empty()).unwrap())
        .await
        .unwrap()
        .status()
}

/// Sesión ya con segundo factor (`mfa_en`), salvo que se pida lo contrario.
async fn sesion_de(dueno: &sqlx::PgPool, rol: Rol, expira: &str) -> Uuid {
    sesion_con(dueno, rol, expira, true).await
}

async fn sesion_con(dueno: &sqlx::PgPool, rol: Rol, expira: &str, mfa: bool) -> Uuid {
    let u = comun::crear_usuario(dueno, rol, "x").await;
    let mfa = if mfa { "now()" } else { "NULL" };
    sqlx::query_scalar(&format!(
        "INSERT INTO seguridad.sesion (usuario_id, expira, mfa_en) VALUES ($1, now() + interval '{expira}', {mfa}) RETURNING sesion_id"
    ))
    .bind(u.usuario_id)
    .fetch_one(dueno)
    .await
    .unwrap()
}

#[tokio::test]
async fn permisos_por_rol_y_401_sin_sesion() {
    let dueno = comun::pool_dueno().await;
    let r = router(comun::estado().await);

    let director = sesion_de(&dueno, Rol::Director, "1 hour").await;
    let ventanilla = sesion_de(&dueno, Rol::Ventanilla, "1 hour").await;
    let expirada = sesion_de(&dueno, Rol::Director, "-1 minute").await;
    let sin_totp = sesion_con(&dueno, Rol::Director, "1 hour", false).await;

    assert_eq!(pedir(&r, Some(director)).await, StatusCode::OK);
    assert_eq!(pedir(&r, Some(ventanilla)).await, StatusCode::FORBIDDEN);
    assert_eq!(
        pedir(&r, Some(sin_totp)).await,
        StatusCode::FORBIDDEN,
        "personal sin segundo factor"
    );
    assert_eq!(pedir(&r, Some(expirada)).await, StatusCode::UNAUTHORIZED);
    assert_eq!(pedir(&r, Some(Uuid::now_v7())).await, StatusCode::UNAUTHORIZED);
    assert_eq!(pedir(&r, None).await, StatusCode::UNAUTHORIZED);

    sqlx::query("UPDATE seguridad.sesion SET revocada_en = now() WHERE sesion_id = $1")
        .bind(director)
        .execute(&dueno)
        .await
        .unwrap();
    assert_eq!(pedir(&r, Some(director)).await, StatusCode::UNAUTHORIZED, "revocada");
}
