//! Webhook de Openpay (RF-PAG-05): Basic Auth, bandeja idempotente y
//! re-consulta del cargo en el worker (avanza, nunca retrocede).
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::body::Body;
use axum::http::{Request, StatusCode};
use base64::Engine;
use catastro_api::infra::openpay::PasarelaFalsa;
use catastro_api::infra::resend::CorreoFalso;
use catastro_api::trabajos::Worker;
use catastro_core::pagos::{CargoPasarela, EstadoCargo};
use catastro_core::{Dinero, Rol};
use serde_json::{Value, json};
use sqlx::PgPool;
use uuid::Uuid;

fn basic(usuario: &str, contrasena: &str) -> String {
    let b = base64::engine::general_purpose::STANDARD.encode(format!("{usuario}:{contrasena}"));
    format!("Basic {b}")
}

fn buena() -> String {
    basic(comun::WEBHOOK_USUARIO, comun::WEBHOOK_CONTRASENA)
}

async fn webhook(app: &axum::Router, auth: Option<&str>, cuerpo: Value) -> StatusCode {
    let mut req = Request::post("/api/v1/openpay/webhook").header("content-type", "application/json");
    if let Some(a) = auth {
        req = req.header("authorization", a);
    }
    comun::pedir_req(app, req.body(Body::from(cuerpo.to_string())).unwrap())
        .await
        .0
}

/// Id con la forma de Openpay, único por corrida.
fn id_unico() -> String {
    format!("tr{}", Uuid::now_v7().simple())
}

fn evento(tipo: &str, openpay_id: &str) -> Value {
    json!({
        "type": tipo,
        "event_date": "2026-11-13T10:00:00-06:00",
        "transaction": { "id": openpay_id, "status": "completed", "amount": 1.00 }
    })
}

async fn eventos(dueno: &PgPool, openpay_id: &str) -> i64 {
    sqlx::query_scalar("SELECT count(*) FROM pagos.webhook_evento WHERE openpay_id = $1")
        .bind(openpay_id)
        .fetch_one(dueno)
        .await
        .unwrap()
}

async fn trabajos(dueno: &PgPool, openpay_id: &str) -> i64 {
    sqlx::query_scalar(
        "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'consultar_cargo' AND payload->>'openpay_id' = $1",
    )
    .bind(openpay_id)
    .fetch_one(dueno)
    .await
    .unwrap()
}

/// RF-PAG-05: sin la Basic Auth correcta, 401 y no se guarda nada.
#[tokio::test]
async fn rf_pag_05_webhook_exige_basic_auth() {
    let app = comun::app().await;
    let dueno = comun::pool_dueno().await;
    let id = id_unico();
    let cuerpo = evento("charge.succeeded", &id);

    assert_eq!(webhook(&app, None, cuerpo.clone()).await, StatusCode::UNAUTHORIZED);
    let mala = basic(comun::WEBHOOK_USUARIO, "otra");
    assert_eq!(
        webhook(&app, Some(&mala), cuerpo.clone()).await,
        StatusCode::UNAUTHORIZED
    );
    assert_eq!(webhook(&app, Some("Bearer x"), cuerpo).await, StatusCode::UNAUTHORIZED);
    assert_eq!(eventos(&dueno, &id).await, 0);
}

/// RF-PAG-05: el ping de registro responde 200 y deja el código en la bandeja.
#[tokio::test]
async fn rf_pag_05_ping_de_verificacion() {
    let app = comun::app().await;
    let dueno = comun::pool_dueno().await;
    let codigo = format!("v{}", &Uuid::now_v7().simple().to_string()[20..]);
    let cuerpo =
        json!({ "type": "verification", "event_date": "2026-11-13T10:00:00-06:00", "verification_code": codigo });

    assert_eq!(webhook(&app, Some(&buena()), cuerpo).await, StatusCode::OK);
    let procesado: bool = sqlx::query_scalar(
        "SELECT procesado_en IS NOT NULL FROM pagos.webhook_evento WHERE tipo = 'verification' AND openpay_id = $1",
    )
    .bind(&codigo)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert!(procesado);
    assert_eq!(trabajos(&dueno, &codigo).await, 0, "la verificación no encola nada");
}

/// RF-PAG-05: el mismo evento dos veces deja un renglón y un trabajo.
#[tokio::test]
async fn rf_pag_05_evento_repetido_no_duplica() {
    let app = comun::app().await;
    let dueno = comun::pool_dueno().await;
    let id = id_unico();

    for _ in 0..2 {
        let r = webhook(&app, Some(&buena()), evento("charge.succeeded", &id)).await;
        assert_eq!(r, StatusCode::OK);
    }
    assert_eq!(eventos(&dueno, &id).await, 1);
    assert_eq!(trabajos(&dueno, &id).await, 1);

    // Otro tipo del mismo cargo sí es otro evento (UNIQUE tipo + openpay_id).
    assert_eq!(
        webhook(&app, Some(&buena()), evento("charge.refunded", &id)).await,
        StatusCode::OK
    );
    assert_eq!(eventos(&dueno, &id).await, 2);

    let sin_id = json!({ "type": "charge.succeeded", "transaction": { "id": "../x" } });
    assert_eq!(
        webhook(&app, Some(&buena()), sin_id).await,
        StatusCode::UNPROCESSABLE_ENTITY
    );
}

/// Trámite + orden pendiente de $350 + pago `charge_pending`, como dueño.
async fn sembrar_pago(dueno: &PgPool, openpay_id: &str) -> (i64, i64) {
    let u = comun::crear_usuario(dueno, Rol::Ciudadano, "x").await;
    let tramite_id: i64 = sqlx::query_scalar(
        "INSERT INTO tramites.tramite (tipo, estado, solicitante_id, titular_id, fecha_limite)
         VALUES ('cedula', 'por_pagar', $1, $2, current_date + 21) RETURNING tramite_id",
    )
    .bind(u.usuario_id)
    .bind(u.persona_id)
    .fetch_one(dueno)
    .await
    .unwrap();
    let orden_id: i64 = sqlx::query_scalar(
        "INSERT INTO pagos.orden_pago (tramite_id, order_id, monto, fecha_limite)
         VALUES ($1, $2, 350.00, now() + interval '3 days') RETURNING orden_pago_id",
    )
    .bind(tramite_id)
    .bind(format!("OP-{}", Uuid::now_v7().simple()))
    .fetch_one(dueno)
    .await
    .unwrap();
    let pago_id: i64 = sqlx::query_scalar(
        "INSERT INTO pagos.pago (orden_pago_id, openpay_id, metodo, estado, monto)
         VALUES ($1, $2, 'card', 'charge_pending', 350.00) RETURNING pago_id",
    )
    .bind(orden_id)
    .bind(openpay_id)
    .fetch_one(dueno)
    .await
    .unwrap();
    (orden_id, pago_id)
}

fn cargo(openpay_id: &str, estado: EstadoCargo) -> CargoPasarela {
    CargoPasarela {
        openpay_id: openpay_id.into(),
        estado,
        monto: Dinero::desde_centavos(35000).unwrap(),
        referencia: None,
        url_comprobante: None,
        url_3ds: None,
        autorizacion: (estado == EstadoCargo::Completed).then(|| "801585".into()),
        error_code: None,
    }
}

async fn vaciar_cola(w: &Worker<CorreoFalso, PasarelaFalsa>) {
    while w.una_vez().await.unwrap() {}
}

async fn estado_pago(dueno: &PgPool, pago_id: i64) -> (String, bool, Option<String>) {
    sqlx::query_as("SELECT estado::text, completado_en IS NOT NULL, autorizacion FROM pagos.pago WHERE pago_id = $1")
        .bind(pago_id)
        .fetch_one(dueno)
        .await
        .unwrap()
}

async fn bandeja(dueno: &PgPool, openpay_id: &str, tipo: &str) -> (bool, Option<String>) {
    sqlx::query_as(
        "SELECT procesado_en IS NOT NULL, error FROM pagos.webhook_evento WHERE openpay_id = $1 AND tipo = $2",
    )
    .bind(openpay_id)
    .bind(tipo)
    .fetch_one(dueno)
    .await
    .unwrap()
}

/// RF-PAG-05: el worker re-consulta a Openpay; el pago avanza a `completed`, la
/// orden queda pagada y un evento viejo después no lo regresa. Un cargo ajeno
/// se cierra como `pago desconocido` sin reintentos.
#[tokio::test]
async fn rf_pag_05_conciliacion_avanza_y_nunca_retrocede() {
    let app = comun::app().await;
    let dueno = comun::pool_dueno().await;
    let id = id_unico();
    let (orden_id, pago_id) = sembrar_pago(&dueno, &id).await;

    let w = Worker {
        pool: comun::pool_app().await,
        correos: CorreoFalso::default(),
        pasarela: PasarelaFalsa::default(),
        emisor: None,
        url_publica: "http://localhost:5173".into(),
    };
    // El cuerpo dice "succeeded", pero lo que manda es Openpay: aún `charge_pending`.
    w.pasarela.sembrar("OP", cargo(&id, EstadoCargo::ChargePending));
    assert_eq!(
        webhook(&app, Some(&buena()), evento("charge.succeeded", &id)).await,
        StatusCode::OK
    );
    vaciar_cola(&w).await;
    assert_eq!(
        estado_pago(&dueno, pago_id).await,
        ("charge_pending".into(), false, None)
    );
    assert_eq!(bandeja(&dueno, &id, "charge.succeeded").await, (true, None));

    // 3DS aprobado: Openpay confirma `completed`.
    w.pasarela.sembrar("OP", cargo(&id, EstadoCargo::Completed));
    assert_eq!(
        webhook(&app, Some(&buena()), evento("charge.updated", &id)).await,
        StatusCode::OK
    );
    vaciar_cola(&w).await;
    assert_eq!(
        estado_pago(&dueno, pago_id).await,
        ("completed".into(), true, Some("801585".into()))
    );
    let orden: String = sqlx::query_scalar("SELECT estado::text FROM pagos.orden_pago WHERE orden_pago_id = $1")
        .bind(orden_id)
        .fetch_one(&dueno)
        .await
        .unwrap();
    assert_eq!(orden, "pagada");
    let tramite: String = sqlx::query_scalar(
        "SELECT t.estado::text FROM tramites.tramite t JOIN pagos.orden_pago o USING (tramite_id) WHERE o.orden_pago_id = $1",
    )
    .bind(orden_id)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert_eq!(
        tramite, "por_autorizar",
        "el pago confirmado lleva el trámite a la firma"
    );
    assert_eq!(bandeja(&dueno, &id, "charge.updated").await, (true, None));

    // Un evento que llega tarde y Openpay que (por lo que sea) reporta un estado anterior.
    w.pasarela.sembrar("OP", cargo(&id, EstadoCargo::InProgress));
    assert_eq!(
        webhook(&app, Some(&buena()), evento("charge.created", &id)).await,
        StatusCode::OK
    );
    vaciar_cola(&w).await;
    assert_eq!(estado_pago(&dueno, pago_id).await.0, "completed", "nunca retrocede");
    let terminados: i64 = sqlx::query_scalar(
        "SELECT count(*) FROM auditoria.cola_trabajo
          WHERE payload->>'openpay_id' = $1 AND terminado_en IS NOT NULL AND intentos = 1",
    )
    .bind(&id)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert_eq!(terminados, 3);

    // Un cargo que no es nuestro se cierra con error y no se reintenta. Va en esta
    // misma prueba: dos workers en paralelo se robarían los trabajos.
    let ajeno = id_unico();
    assert_eq!(
        webhook(&app, Some(&buena()), evento("charge.succeeded", &ajeno)).await,
        StatusCode::OK
    );
    vaciar_cola(&w).await;
    assert_eq!(
        bandeja(&dueno, &ajeno, "charge.succeeded").await,
        (true, Some("pago desconocido".into()))
    );
    let (intentos, terminado): (i16, bool) = sqlx::query_as(
        "SELECT intentos, terminado_en IS NOT NULL FROM auditoria.cola_trabajo WHERE payload->>'openpay_id' = $1",
    )
    .bind(&ajeno)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert_eq!((intentos, terminado), (1, true));
}

/// La bandeja: ADM y CAJ la leen (sin cuerpo); el ciudadano no.
#[tokio::test]
async fn bandeja_de_webhooks_por_rol() {
    let app = comun::app().await;
    let dueno = comun::pool_dueno().await;
    let id = id_unico();
    assert_eq!(
        webhook(&app, Some(&buena()), evento("charge.failed", &id)).await,
        StatusCode::OK
    );
    let pedir = |cookie: String| {
        Request::get("/api/v1/webhooks?por_pagina=100")
            .header("cookie", cookie)
            .body(Body::empty())
            .unwrap()
    };
    for rol in [Rol::Administrador, Rol::Cajero] {
        let (_, cookie) = comun::sesion_de_rol(&dueno, rol).await;
        let (estado, cuerpo) = comun::pedir_req(&app, pedir(cookie)).await;
        assert_eq!(estado, StatusCode::OK, "{rol}");
        assert!(cuerpo["total"].as_i64().unwrap() >= 1);
        let e = cuerpo["elementos"].as_array().unwrap();
        assert!(e.iter().all(|x| x.get("cuerpo").is_none()));
    }
    let (_, cookie) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    assert_eq!(comun::pedir_req(&app, pedir(cookie)).await.0, StatusCode::FORBIDDEN);
}
