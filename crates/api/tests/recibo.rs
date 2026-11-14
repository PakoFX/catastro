//! RF-PAG-06 / RF-43: al completarse el pago, el worker emite el recibo oficial:
//! PDF con QR, firmado con Ed25519 sobre la carga canónica y guardado en el almacén.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use std::sync::Arc;

use axum::http::StatusCode;
use catastro_api::dominio::pagos::recibo::emitir_recibo;
use catastro_api::infra::firma::{self, LlaveLocal};
use catastro_api::infra::openpay::{Pasarela, PasarelaFalsa};
use catastro_api::infra::postgres::PgSistema;
use catastro_core::compartido::PagoId;
use catastro_core::firmas::{self as f, CargaFirmada};
use catastro_core::pagos::EstadoCargo;
use catastro_core::{Contexto, Rol};
use comun::pedir;
use serde_json::json;
use sha2::{Digest, Sha256};
use uuid::Uuid;

#[tokio::test]
async fn rf_pag_06_recibo_firmado_al_pagar() {
    let dueno = comun::dueno_con_datos().await;
    let falsa = Arc::new(PasarelaFalsa::default());
    let mut estado = comun::estado().await;
    estado.pasarela = Pasarela::Falsa(falsa.clone());
    let archivos = estado.archivos.clone();
    let app = comun::app_con(estado);

    // Llave de prueba registrada a nombre de un Director.
    let dir = comun::crear_usuario(&dueno, Rol::Director, "x").await;
    let kid = format!("prueba-{}", Uuid::now_v7().simple());
    let ruta = std::env::temp_dir().join(format!("{kid}.key"));
    firma::registrar(&dueno, &ruta, &kid, &dir.correo).await.unwrap();
    let firmador = LlaveLocal::desde_archivo(&ruta, &kid).unwrap();
    std::fs::remove_file(&ruta).ok();

    let (a, ca) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (_, cb) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (predio_id, predio) = comun::predio_de_prueba(&dueno, Some(a.persona_id)).await;
    comun::asignar_clave(&dueno, predio_id).await;
    let (_, t) = pedir(
        &app,
        "POST",
        "/api/v1/tramites",
        Some(&ca),
        Some(json!({"tipo": "cedula", "predio": predio})),
    )
    .await;
    let folio = t["folio"].as_str().unwrap().to_owned();
    sqlx::query("UPDATE tramites.tramite SET estado = 'por_pagar' WHERE folio = $1")
        .bind(&folio)
        .execute(&dueno)
        .await
        .unwrap();
    let req = axum::http::Request::post(format!("/api/v1/tramites/{folio}/pagos"))
        .header("content-type", "application/json")
        .header("cookie", &ca)
        .header("idempotency-key", Uuid::now_v7().to_string())
        .body(axum::body::Body::from(json!({"metodo": "bank_account"}).to_string()))
        .unwrap();
    let (_, spei) = comun::pedir_req(&app, req).await;
    let id = spei["openpay_id"].as_str().unwrap();
    let ruta_recibo = format!("/api/v1/tramites/{folio}/recibo");
    let (e, _) = pedir(&app, "GET", &ruta_recibo, Some(&ca), None).await;
    assert_eq!(e, StatusCode::NOT_FOUND, "sin pago no hay recibo");

    assert!(falsa.fijar_estado(id, EstadoCargo::Completed));
    let (_, p) = pedir(
        &app,
        "POST",
        &format!("/api/v1/tramites/{folio}/pagos/{id}/verificar"),
        Some(&ca),
        None,
    )
    .await;
    assert_eq!(p["orden"]["estado"], "pagada", "{p}");
    let (_, t) = pedir(&app, "GET", &format!("/api/v1/tramites/{folio}"), Some(&ca), None).await;
    assert_eq!(t["estado"], "por_autorizar", "pagado pasa solo a la firma del Director");
    assert!(p["recibo"].is_null(), "el recibo lo emite el worker");

    // Quedó encolado en la misma transacción del pago. Se emite llamando al servicio
    // (no al worker: vaciaría la cola de las demás pruebas que corren en paralelo).
    let pago_id: i64 = sqlx::query_scalar(
        "SELECT (payload->>'pago_id')::bigint FROM auditoria.cola_trabajo c
           JOIN pagos.pago p ON p.pago_id = (c.payload->>'pago_id')::bigint
          WHERE c.tipo = 'emitir_recibo' AND p.openpay_id = $1",
    )
    .bind(id)
    .fetch_one(&dueno)
    .await
    .unwrap();
    let pg = PgSistema(comun::pool_app().await);
    let sistema = Contexto {
        actor: None,
        request_id: Uuid::now_v7(),
    };
    let emitir = || {
        emitir_recibo(
            &pg,
            &firmador,
            &archivos,
            "http://localhost:5173",
            &sistema,
            PagoId(pago_id),
        )
    };
    let primero = emitir().await.unwrap();

    let (_, p) = pedir(&app, "GET", &format!("/api/v1/tramites/{folio}/pago"), Some(&ca), None).await;
    let rec = &p["recibo"];
    assert!(rec["folio"].as_str().unwrap().starts_with("REC-"), "{p}");
    let uuid: Uuid = rec["uuid"].as_str().unwrap().parse().unwrap();

    // Descarga: PDF, y ajeno no lo ve.
    let req = axum::http::Request::get(&ruta_recibo)
        .header("cookie", &ca)
        .body(axum::body::Body::empty())
        .unwrap();
    let r = tower::ServiceExt::oneshot(app.clone(), req).await.unwrap();
    assert_eq!(r.status(), StatusCode::OK);
    let pdf = axum::body::to_bytes(r.into_body(), usize::MAX).await.unwrap();
    assert!(pdf.starts_with(b"%PDF-"));
    let (e, _) = pedir(&app, "GET", &ruta_recibo, Some(&cb), None).await;
    assert_eq!(e, StatusCode::NOT_FOUND, "recibo ajeno");

    // La firma cubre la carga canónica, y la carga el SHA-256 del PDF descargado.
    let (carga, firma_bytes, publica): (serde_json::Value, Vec<u8>, Vec<u8>) = sqlx::query_as(
        "SELECT d.carga_firmada, d.firma, l.clave_publica FROM tramites.documento_emitido d
           JOIN seguridad.llave_firma l USING (llave_id) WHERE d.uuid_publico = $1",
    )
    .bind(uuid)
    .fetch_one(&dueno)
    .await
    .unwrap();
    let carga: CargaFirmada = serde_json::from_value(carga).unwrap();
    assert_eq!((carga.uuid, carga.tipo.as_str()), (uuid, "recibo_oficial"));
    assert!(
        carga.clave.is_some(),
        "el worker (sistema) lee el predio: la clave va firmada"
    );
    let sha: String = Sha256::digest(&pdf).iter().map(|b| format!("{b:02x}")).collect();
    assert_eq!(carga.sha256, sha);
    assert!(f::verificar(&publica, &carga.canonica(), &firma_bytes));
    let mut alterada = carga.clone();
    alterada.folio.push('X');
    assert!(!f::verificar(&publica, &alterada.canonica(), &firma_bytes));

    // Idempotente: una segunda corrida regresa el mismo recibo sin emitir otro.
    assert_eq!(emitir().await.unwrap(), primero);
    let n: i64 = sqlx::query_scalar("SELECT count(*) FROM pagos.recibo_oficial WHERE pago_id = $1")
        .bind(pago_id)
        .fetch_one(&dueno)
        .await
        .unwrap();
    assert_eq!(n, 1);

    // RF-45: el verificador público (sin sesión) da el estado efectivo y registra cada
    // consulta; un UUID que no existe da 404 y también queda registrado.
    let (e, v) = pedir(&app, "GET", &format!("/api/v1/verificar/{uuid}"), None, None).await;
    assert_eq!(e, StatusCode::OK, "{v}");
    assert_eq!(v["resultado"], "vigente", "{v}");
    assert_eq!(v["tipo"], "recibo_oficial");
    assert_eq!(v["folio"], rec["folio"]);
    assert!(
        v.get("contribuyente").is_none() && v.get("monto").is_none(),
        "nada personal: {v}"
    );
    let otro = Uuid::now_v7();
    let (e, _) = pedir(&app, "GET", &format!("/api/v1/verificar/{otro}"), None, None).await;
    assert_eq!(e, StatusCode::NOT_FOUND);
    let registros: Vec<(Option<bool>, String)> =
        sqlx::query_as("SELECT firma_valida, resultado FROM auditoria.verificacion_qr WHERE uuid_consultado = ANY($1)")
            .bind(vec![uuid, otro])
            .fetch_all(&dueno)
            .await
            .unwrap();
    assert!(registros.contains(&(Some(true), "vigente".into())), "{registros:?}");
    assert!(registros.contains(&(None, "no_existe".into())), "{registros:?}");
}
