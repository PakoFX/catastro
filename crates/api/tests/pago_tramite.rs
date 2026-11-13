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
    let (e, _) = pedir(&app, "POST", &pagos, Some(&ca), Some(json!({"metodo": "bank_account"}))).await;
    assert_eq!(e, StatusCode::CONFLICT);
    // El expediente ya se probó en `expediente.rs`: aquí se salta a «por pagar».
    sqlx::query("UPDATE tramites.tramite SET estado = 'por_pagar' WHERE folio = $1")
        .bind(&folio)
        .execute(&dueno)
        .await
        .unwrap();

    let (e, _) = pedir(&app, "POST", &pagos, Some(&cb), Some(json!({"metodo": "bank_account"}))).await;
    assert_eq!(e, StatusCode::NOT_FOUND, "trámite ajeno");
    let (e, _) = pedir(
        &app,
        "POST",
        &pagos,
        Some(&ven),
        Some(json!({"metodo": "bank_account"})),
    )
    .await;
    assert_eq!(e, StatusCode::FORBIDDEN, "ventanilla no paga");
    let (e, _) = pedir(&app, "POST", &pagos, Some(&ca), Some(json!({"metodo": "card"}))).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "tarjeta sin token");

    let (e, tienda) = pedir(&app, "POST", &pagos, Some(&ca), Some(json!({"metodo": "store"}))).await;
    assert_eq!(
        (e, &tienda["estado"]),
        (StatusCode::CREATED, &json!("in_progress")),
        "{tienda}"
    );
    assert!(tienda["referencia"].is_string());
    let (e, spei) = pedir(&app, "POST", &pagos, Some(&ca), Some(json!({"metodo": "bank_account"}))).await;
    assert_eq!(e, StatusCode::CREATED, "{spei}");
    let (_, p) = pedir(&app, "GET", &pago, Some(&ca), None).await;
    assert_eq!(p["cargos"].as_array().unwrap().len(), 2);
    assert_eq!(p["orden"]["estado"], "pendiente");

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
    assert_eq!(t["estado"], "pagado");
    let (e, _) = pedir(&app, "POST", &pagos, Some(&ca), Some(json!({"metodo": "store"}))).await;
    assert_eq!(e, StatusCode::CONFLICT, "ya no hay nada por pagar");
}
