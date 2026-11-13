//! Administración de la cola: listar, resumen, reintentar y descartar fallidos.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::body::Body;
use axum::http::{Request, StatusCode};
use catastro_core::Rol;
use serde_json::{Value, json};
use sqlx::PgPool;
use uuid::Uuid;

/// Tipo propio de la prueba: el worker no lo conoce y nunca lo toma.
fn tipo_unico() -> String {
    format!("prueba_{}", Uuid::now_v7().simple())
}

/// Trabajo que agotó sus intentos (dead letter), sembrado como dueño.
async fn fallido(dueno: &PgPool, tipo: &str) -> i64 {
    sqlx::query_scalar(
        "INSERT INTO auditoria.cola_trabajo (tipo, payload, intentos, max_intentos, ultimo_error)
         VALUES ($1, '{\"para\": \"ana@correo.mx\"}', 5, 5, 'proveedor caído') RETURNING trabajo_id",
    )
    .bind(tipo)
    .fetch_one(dueno)
    .await
    .unwrap()
}

fn get(ruta: &str, cookie: &str) -> Request<Body> {
    Request::get(ruta).header("cookie", cookie).body(Body::empty()).unwrap()
}

fn post(ruta: &str, cookie: &str, cuerpo: Option<Value>) -> Request<Body> {
    let req = Request::post(ruta).header("cookie", cookie);
    match cuerpo {
        Some(c) => req
            .header("content-type", "application/json")
            .body(Body::from(c.to_string()))
            .unwrap(),
        None => req.body(Body::empty()).unwrap(),
    }
}

async fn listar(app: &axum::Router, cookie: &str, estado: &str, tipo: &str) -> Vec<Value> {
    let (s, cuerpo) = comun::pedir_req(
        app,
        get(&format!("/api/v1/trabajos?estado={estado}&tipo={tipo}"), cookie),
    )
    .await;
    assert_eq!(s, StatusCode::OK);
    cuerpo["elementos"].as_array().unwrap().clone()
}

/// Solo quien tiene `trabajo:administrar:todos` (ADM) entra.
#[tokio::test]
async fn solo_adm_administra_la_cola() {
    let app = comun::app().await;
    let dueno = comun::pool_dueno().await;
    let id = fallido(&dueno, &tipo_unico()).await;

    for rol in [Rol::Ciudadano, Rol::Cajero, Rol::Director] {
        let (_, cookie) = comun::sesion_de_rol(&dueno, rol).await;
        assert_eq!(
            comun::pedir_req(&app, get("/api/v1/trabajos", &cookie)).await.0,
            StatusCode::FORBIDDEN,
            "{rol}"
        );
        assert_eq!(
            comun::pedir_req(&app, get("/api/v1/trabajos/resumen", &cookie)).await.0,
            StatusCode::FORBIDDEN
        );
        let r = post(&format!("/api/v1/trabajos/{id}/reintentar"), &cookie, None);
        assert_eq!(comun::pedir_req(&app, r).await.0, StatusCode::FORBIDDEN);
    }
    let sin_sesion = Request::get("/api/v1/trabajos").body(Body::empty()).unwrap();
    assert_eq!(comun::pedir_req(&app, sin_sesion).await.0, StatusCode::UNAUTHORIZED);
}

/// ADM ve la lista (sin payload) y el resumen por estado.
#[tokio::test]
async fn adm_lista_y_resume_sin_payload() {
    let app = comun::app().await;
    let dueno = comun::pool_dueno().await;
    let tipo = tipo_unico();
    let id = fallido(&dueno, &tipo).await;
    let (_, cookie) = comun::sesion_de_rol(&dueno, Rol::Administrador).await;

    let lista = listar(&app, &cookie, "fallido", &tipo).await;
    assert_eq!(lista.len(), 1);
    let t = &lista[0];
    assert_eq!(t["id"], id);
    assert_eq!(t["estado"], "fallido");
    assert_eq!((t["intentos"].as_i64(), t["max_intentos"].as_i64()), (Some(5), Some(5)));
    assert_eq!(t["ultimo_error"], "proveedor caído");
    assert!(t.get("payload").is_none(), "nunca el payload");
    assert!(!t.to_string().contains("ana@correo.mx"));
    assert!(listar(&app, &cookie, "pendiente", &tipo).await.is_empty());

    let (s, r) = comun::pedir_req(&app, get("/api/v1/trabajos/resumen", &cookie)).await;
    assert_eq!(s, StatusCode::OK);
    assert!(r["fallido"].as_i64().unwrap() >= 1);
    for estado in ["pendiente", "en_curso", "terminado", "descartado"] {
        assert!(r[estado].is_i64(), "{estado}");
    }

    let (s, p) = comun::pedir_req(&app, get("/api/v1/trabajos?por_pagina=1&pagina=1", &cookie)).await;
    assert_eq!(s, StatusCode::OK);
    assert_eq!(p["elementos"].as_array().unwrap().len(), 1);
    assert!(p["total"].as_i64().unwrap() >= 1);
}

/// Reintentar: fallido → pendiente (intentos 0, conserva el error). Otra vez → 409.
#[tokio::test]
async fn reintentar_un_fallido() {
    let app = comun::app().await;
    let dueno = comun::pool_dueno().await;
    let tipo = tipo_unico();
    let id = fallido(&dueno, &tipo).await;
    let (adm, cookie) = comun::sesion_de_rol(&dueno, Rol::Administrador).await;
    let ruta = format!("/api/v1/trabajos/{id}/reintentar");

    assert_eq!(
        comun::pedir_req(&app, post(&ruta, &cookie, None)).await.0,
        StatusCode::NO_CONTENT
    );
    let lista = listar(&app, &cookie, "pendiente", &tipo).await;
    assert_eq!(lista.len(), 1);
    assert_eq!(lista[0]["intentos"], 0);
    assert_eq!(lista[0]["ultimo_error"], "proveedor caído", "queda como historial");

    let (s, p) = comun::pedir_req(&app, post(&ruta, &cookie, None)).await;
    assert_eq!(
        (s, p["type"].as_str()),
        (StatusCode::CONFLICT, Some("conflicto-estado"))
    );

    // Bitácora: quién lo reintentó, sin el payload.
    let (usuario, valor): (Option<i64>, Value) = sqlx::query_as(
        "SELECT usuario_id, valor_nuevo FROM auditoria.bitacora
          WHERE entidad = 'auditoria.cola_trabajo' AND entidad_id = $1 AND accion = 'REINTENTAR'",
    )
    .bind(id.to_string())
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert_eq!(usuario, Some(adm.usuario_id));
    assert!(valor.get("payload").is_none());

    let r = post("/api/v1/trabajos/9223372036854775807/reintentar", &cookie, None);
    assert_eq!(comun::pedir_req(&app, r).await.0, StatusCode::NOT_FOUND);
}

/// Descartar exige motivo; deja quién y por qué, y ya no se puede reintentar.
#[tokio::test]
async fn descartar_un_fallido_con_motivo() {
    let app = comun::app().await;
    let dueno = comun::pool_dueno().await;
    let tipo = tipo_unico();
    let id = fallido(&dueno, &tipo).await;
    let (adm, cookie) = comun::sesion_de_rol(&dueno, Rol::Administrador).await;
    let ruta = format!("/api/v1/trabajos/{id}/descartar");

    for cuerpo in [json!({}), json!({ "motivo": "   " })] {
        let (s, p) = comun::pedir_req(&app, post(&ruta, &cookie, Some(cuerpo))).await;
        assert_eq!(s, StatusCode::UNPROCESSABLE_ENTITY);
        assert!(p["campos"]["motivo"].is_string());
    }
    let motivo = json!({ "motivo": "El correo del destinatario no existe" });
    assert_eq!(
        comun::pedir_req(&app, post(&ruta, &cookie, Some(motivo.clone())))
            .await
            .0,
        StatusCode::NO_CONTENT
    );

    let lista = listar(&app, &cookie, "descartado", &tipo).await;
    assert_eq!(lista.len(), 1);
    assert_eq!(lista[0]["motivo_descarte"], "El correo del destinatario no existe");
    assert!(lista[0]["descartado_en"].is_string());
    assert!(
        listar(&app, &cookie, "fallido", &tipo).await.is_empty(),
        "sale de los fallidos"
    );
    let por: Option<i64> =
        sqlx::query_scalar("SELECT descartado_por FROM auditoria.cola_trabajo WHERE trabajo_id = $1")
            .bind(id)
            .fetch_one(&dueno)
            .await
            .unwrap();
    assert_eq!(por, Some(adm.usuario_id));

    let reintentar = post(&format!("/api/v1/trabajos/{id}/reintentar"), &cookie, None);
    assert_eq!(comun::pedir_req(&app, reintentar).await.0, StatusCode::CONFLICT);
    assert_eq!(
        comun::pedir_req(&app, post(&ruta, &cookie, Some(motivo))).await.0,
        StatusCode::CONFLICT
    );
}
