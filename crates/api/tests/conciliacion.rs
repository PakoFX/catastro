//! RF-PAG-07: conciliación diaria. Caja ve los cobros que no cuadran (aquí, un doble
//! cobro: SPEI y tienda pagados sobre la misma orden), los marca resueltos con nota, y
//! la corrida expira órdenes vencidas y re-consulta los cargos abiertos.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use std::sync::Arc;

use axum::http::StatusCode;
use catastro_api::dominio::pagos::servicio::conciliar_cargo;
use catastro_api::infra::openpay::{Pasarela, PasarelaFalsa};
use catastro_api::infra::postgres::Pg;
use catastro_core::pagos::EstadoCargo;
use catastro_core::{Contexto, Rol};
use comun::pedir;
use serde_json::{Value, json};
use sqlx::PgPool;

async fn por_pagar(app: &axum::Router, dueno: &PgPool, ciu: &str, persona: i64) -> String {
    let (_, predio) = comun::predio_de_prueba(dueno, Some(persona)).await;
    let (_, t) = pedir(
        app,
        "POST",
        "/api/v1/tramites",
        Some(ciu),
        Some(json!({"tipo": "cedula", "predio": predio})),
    )
    .await;
    let folio = t["folio"].as_str().unwrap().to_owned();
    sqlx::query("UPDATE tramites.tramite SET estado = 'por_pagar' WHERE folio = $1")
        .bind(&folio)
        .execute(dueno)
        .await
        .unwrap();
    folio
}

async fn cobrar(app: &axum::Router, folio: &str, ciu: &str, metodo: &str) -> String {
    let req = axum::http::Request::post(format!("/api/v1/tramites/{folio}/pagos"))
        .header("content-type", "application/json")
        .header("cookie", ciu)
        .header("idempotency-key", uuid::Uuid::now_v7().to_string())
        .body(axum::body::Body::from(json!({ "metodo": metodo }).to_string()))
        .unwrap();
    let (e, r) = comun::pedir_req(app, req).await;
    assert_eq!(e, StatusCode::CREATED, "{r}");
    r["openpay_id"].as_str().unwrap().to_owned()
}

fn discrepancia<'a>(reporte: &'a Value, openpay_id: &str) -> Option<&'a Value> {
    reporte["discrepancias"]
        .as_array()
        .unwrap()
        .iter()
        .find(|d| d["openpay_id"] == openpay_id)
}

#[tokio::test]
async fn rf_pag_07_conciliacion() {
    let dueno = comun::dueno_con_datos().await;
    let falsa = Arc::new(PasarelaFalsa::default());
    let mut estado = comun::estado().await;
    estado.pasarela = Pasarela::Falsa(falsa.clone());
    let pool = estado.pool.clone();
    let app = comun::app_con(estado);
    let (a, ciu) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (_, caj) = comun::sesion_de_rol(&dueno, Rol::Cajero).await;
    let reporte = "/api/v1/pagos/conciliacion";

    let (e, _) = pedir(&app, "GET", reporte, Some(&ciu), None).await;
    assert_eq!(e, StatusCode::FORBIDDEN, "solo caja concilia");

    // Doble cobro: la persona genera SPEI y tienda, y paga los dos.
    let folio = por_pagar(&app, &dueno, &ciu, a.persona_id).await;
    let spei = cobrar(&app, &folio, &ciu, "bank_account").await;
    let tienda = cobrar(&app, &folio, &ciu, "store").await;
    let (_, r) = pedir(&app, "GET", reporte, Some(&caj), None).await;
    assert!(r["cargos_abiertos"].as_i64().unwrap() >= 2, "{r}");
    assert!(r["siguiente"].is_string(), "la corrida diaria está agendada: {r}");

    // La corrida encola la re-consulta de ambos; el worker (aquí, a mano) las hace.
    let (e, corrida) = pedir(&app, "POST", reporte, Some(&caj), None).await;
    assert_eq!(e, StatusCode::OK, "{corrida}");
    assert!(corrida["cargos_por_consultar"].as_i64().unwrap() >= 2, "{corrida}");
    let encolados: i64 = sqlx::query_scalar(
        "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'consultar_cargo' AND terminado_en IS NULL
            AND payload->>'openpay_id' IN ($1, $2)",
    )
    .bind(&spei)
    .bind(&tienda)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert_eq!(encolados, 2);
    let (_, otra) = pedir(&app, "POST", reporte, Some(&caj), None).await;
    let encolados_otra_vez: i64 = sqlx::query_scalar(
        "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'consultar_cargo' AND terminado_en IS NULL
            AND payload->>'openpay_id' IN ($1, $2)",
    )
    .bind(&spei)
    .bind(&tienda)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert_eq!(encolados_otra_vez, 2, "no se duplican consultas pendientes: {otra}");

    let sistema = Contexto {
        actor: None,
        request_id: uuid::Uuid::now_v7(),
    };
    let pg = Pg(pool);
    for id in [&spei, &tienda] {
        assert!(falsa.fijar_estado(id, EstadoCargo::Completed));
        conciliar_cargo(&pg, &*falsa, &sistema, id).await.unwrap();
    }
    let (_, t) = pedir(&app, "GET", &format!("/api/v1/tramites/{folio}"), Some(&ciu), None).await;
    assert_eq!(t["estado"], "por_autorizar", "pagado pasa solo a la firma del Director");

    let (_, r) = pedir(&app, "GET", reporte, Some(&caj), None).await;
    assert!(discrepancia(&r, &spei).is_none(), "el primero pagó la orden: {r}");
    let d = discrepancia(&r, &tienda).expect("el segundo es doble cobro");
    assert!(d["motivo"].as_str().unwrap().starts_with("Cobro duplicado"), "{d}");
    assert_eq!(d["folio"], folio.as_str());

    // Resolver: nota obligatoria, solo caja, una sola vez, y queda en bitácora.
    let resolucion = format!("/api/v1/pagos/{}/resolucion", d["pago_id"]);
    let (e, _) = pedir(&app, "POST", &resolucion, Some(&caj), Some(json!({"nota": "ok"}))).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
    let (e, _) = pedir(
        &app,
        "POST",
        &resolucion,
        Some(&ciu),
        Some(json!({"nota": "Devuelto en Openpay"})),
    )
    .await;
    assert_eq!(e, StatusCode::FORBIDDEN);
    let (e, _) = pedir(
        &app,
        "POST",
        &resolucion,
        Some(&caj),
        Some(json!({"nota": "Devuelto en Openpay"})),
    )
    .await;
    assert_eq!(e, StatusCode::NO_CONTENT);
    let (e, _) = pedir(
        &app,
        "POST",
        &resolucion,
        Some(&caj),
        Some(json!({"nota": "Devuelto en Openpay"})),
    )
    .await;
    assert_eq!(e, StatusCode::NOT_FOUND, "ya no está abierta");
    let (_, r) = pedir(&app, "GET", reporte, Some(&caj), None).await;
    assert!(discrepancia(&r, &tienda).is_none());
    let en_bitacora: bool = sqlx::query_scalar(
        "SELECT EXISTS (SELECT 1 FROM auditoria.bitacora WHERE entidad = 'pagos.pago' AND entidad_id = $1 AND valor_nuevo ? 'nota_resolucion' AND valor_nuevo->>'nota_resolucion' IS NOT NULL)",
    )
    .bind(d["pago_id"].to_string())
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert!(en_bitacora);

    // Una orden vencida se expira en la corrida.
    let folio2 = por_pagar(&app, &dueno, &ciu, a.persona_id).await;
    cobrar(&app, &folio2, &ciu, "store").await;
    sqlx::query(
        "UPDATE pagos.orden_pago SET fecha_limite = now() - interval '1 hour'
          WHERE tramite_id = (SELECT tramite_id FROM tramites.tramite WHERE folio = $1)",
    )
    .bind(&folio2)
    .execute(&dueno)
    .await
    .unwrap();
    let (_, corrida) = pedir(&app, "POST", reporte, Some(&caj), None).await;
    assert!(corrida["ordenes_expiradas"].as_i64().unwrap() >= 1, "{corrida}");
    let (_, p) = pedir(
        &app,
        "GET",
        &format!("/api/v1/tramites/{folio2}/pago"),
        Some(&ciu),
        None,
    )
    .await;
    assert_eq!(p["orden"]["estado"], "expirada");
}
