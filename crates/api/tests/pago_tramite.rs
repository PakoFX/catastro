//! RF-PAG-01..05: el solicitante paga su trámite «por pagar» en sandbox (SPEI,
//! tienda o tarjeta) y, cuando Openpay confirma, la orden queda pagada y el
//! trámite pasa a «pagado». La confirmación siempre es re-consultando a Openpay.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use std::sync::Arc;

use axum::http::StatusCode;
use catastro_api::infra::openpay::{Pasarela, PasarelaFalsa};
use catastro_core::Rol;
use catastro_core::pagos::EstadoCargo;
use comun::pedir;
use serde_json::json;

fn nueva() -> String {
    uuid::Uuid::now_v7().to_string()
}

/// POST con `Idempotency-Key` (obligatorio en lo que cobra).
async fn pagar(
    app: &axum::Router,
    ruta: &str,
    cookie: &str,
    clave: &str,
    cuerpo: serde_json::Value,
) -> (StatusCode, serde_json::Value) {
    let req = axum::http::Request::post(ruta)
        .header("content-type", "application/json")
        .header("cookie", cookie)
        .header("idempotency-key", clave)
        .body(axum::body::Body::from(cuerpo.to_string()))
        .unwrap();
    comun::pedir_req(app, req).await
}

#[tokio::test]
async fn rf_pag_02_pagar_y_confirmar() {
    let dueno = comun::dueno_con_datos().await;
    let falsa = Arc::new(PasarelaFalsa::default());
    let mut estado = comun::estado().await;
    estado.pasarela = Pasarela::Falsa(falsa.clone());
    let app = comun::app_con(estado);
    let (a, ca) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (_, cb) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (_, ven) = comun::sesion_de_rol(&dueno, Rol::Ventanilla).await;
    let (_, predio) = comun::predio_de_prueba(&dueno, Some(a.persona_id)).await;
    let (_, t) = pedir(
        &app,
        "POST",
        "/api/v1/tramites",
        Some(&ca),
        Some(json!({"tipo": "cedula", "predio": predio})),
    )
    .await;
    let folio = t["folio"].as_str().unwrap().to_owned();
    let pago = format!("/api/v1/tramites/{folio}/pago");
    let pagos = format!("/api/v1/tramites/{folio}/pagos");

    // Monto desde la tarifa vigente; antes de «por pagar» no se cobra.
    let (e, p) = pedir(&app, "GET", &pago, Some(&ca), None).await;
    assert_eq!((e, &p["monto"]), (StatusCode::OK, &json!("969.98")), "{p}");
    assert!(p["orden"].is_null());
    let (e, _) = pagar(&app, &pagos, &ca, &nueva(), json!({"metodo": "bank_account"})).await;
    assert_eq!(e, StatusCode::CONFLICT);
    // El expediente ya se probó en `expediente.rs`: aquí se salta a «por pagar».
    sqlx::query("UPDATE tramites.tramite SET estado = 'por_pagar' WHERE folio = $1")
        .bind(&folio)
        .execute(&dueno)
        .await
        .unwrap();

    let (e, _) = pagar(&app, &pagos, &cb, &nueva(), json!({"metodo": "bank_account"})).await;
    assert_eq!(e, StatusCode::NOT_FOUND, "trámite ajeno");
    let (e, _) = pagar(&app, &pagos, &ven, &nueva(), json!({"metodo": "bank_account"})).await;
    assert_eq!(e, StatusCode::FORBIDDEN, "ventanilla no paga");
    let (e, _) = pagar(&app, &pagos, &ca, &nueva(), json!({"metodo": "card"})).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "tarjeta sin token");

    let (e, tienda) = pagar(&app, &pagos, &ca, &nueva(), json!({"metodo": "store"})).await;
    assert_eq!(
        (e, &tienda["estado"]),
        (StatusCode::CREATED, &json!("in_progress")),
        "{tienda}"
    );
    assert!(tienda["referencia"].is_string());
    let (e, spei) = pagar(&app, &pagos, &ca, &nueva(), json!({"metodo": "bank_account"})).await;
    assert_eq!(e, StatusCode::CREATED, "{spei}");
    let (_, p) = pedir(&app, "GET", &pago, Some(&ca), None).await;
    assert_eq!(p["cargos"].as_array().unwrap().len(), 2);

    // ERS §11.2 Idempotency-Key: sin ella no se cobra; un reintento con la misma clave
    // regresa el mismo cargo sin crear otro; la misma clave con otro cuerpo se rechaza.
    let (e, _) = pedir(&app, "POST", &pagos, Some(&ca), Some(json!({"metodo": "store"}))).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "sin Idempotency-Key");
    let clave = nueva();
    let (e1, r1) = pagar(&app, &pagos, &ca, &clave, json!({"metodo": "store"})).await;
    let (e2, r2) = pagar(&app, &pagos, &ca, &clave, json!({"metodo": "store"})).await;
    assert_eq!((e1, e2), (StatusCode::CREATED, StatusCode::CREATED), "{r1} {r2}");
    assert_eq!(r1, r2, "misma respuesta");
    let (e, _) = pagar(&app, &pagos, &ca, &clave, json!({"metodo": "bank_account"})).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "clave reusada con otro cuerpo");
    let (_, p) = pedir(&app, "GET", &pago, Some(&ca), None).await;
    assert_eq!(
        p["cargos"].as_array().unwrap().len(),
        3,
        "el reintento no cobró otra vez"
    );
    assert_eq!(p["orden"]["estado"], "pendiente");

    // RF-PAG-01: la orden pendiente se imprime con su CLABE; ajeno no la ve.
    let orden_pdf = format!("/api/v1/tramites/{folio}/orden-pago");
    let pdf = async |cookie: &str| {
        let req = axum::http::Request::get(&orden_pdf)
            .header("cookie", cookie)
            .body(axum::body::Body::empty())
            .unwrap();
        let r = tower::ServiceExt::oneshot(app.clone(), req).await.unwrap();
        let estado = r.status();
        let cuerpo = axum::body::to_bytes(r.into_body(), usize::MAX).await.unwrap();
        (estado, cuerpo)
    };
    let (e, cuerpo) = pdf(&ca).await;
    assert_eq!(e, StatusCode::OK);
    assert!(cuerpo.starts_with(b"%PDF-"));
    assert_eq!(pdf(&cb).await.0, StatusCode::NOT_FOUND, "ajeno");

    // Llega la transferencia: el navegador no decide, se re-consulta a Openpay.
    let id = spei["openpay_id"].as_str().unwrap();
    let verificar = format!("{pagos}/{id}/verificar");
    let (_, p) = pedir(&app, "POST", &verificar, Some(&ca), None).await;
    assert_eq!(p["orden"]["estado"], "pendiente", "Openpay aún no confirma");
    assert!(falsa.fijar_estado(id, EstadoCargo::Completed));
    let (e, p) = pedir(&app, "POST", &verificar, Some(&cb), None).await;
    assert_eq!(e, StatusCode::NOT_FOUND, "pago ajeno");
    let (e, p2) = pedir(&app, "POST", &verificar, Some(&ca), None).await;
    assert_eq!(
        (e, &p2["orden"]["estado"]),
        (StatusCode::OK, &json!("pagada")),
        "{p} {p2}"
    );
    let (_, t) = pedir(&app, "GET", &format!("/api/v1/tramites/{folio}"), Some(&ca), None).await;
    assert_eq!(t["estado"], "por_autorizar");
    let (e, _) = pagar(&app, &pagos, &ca, &nueva(), json!({"metodo": "store"})).await;
    assert_eq!(e, StatusCode::CONFLICT, "ya no hay nada por pagar");
    assert_eq!(
        pdf(&ca).await.0,
        StatusCode::NOT_FOUND,
        "pagada: ya no hay orden que imprimir"
    );
}
