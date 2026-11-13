//! RF-TRA-05..09 / RF-43 / RF-44: el Director firma, el worker emite la cédula o la
//! constancia firmada con QR; la nueva sustituye a la vigente; con adeudo no hay constancia.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::http::StatusCode;
use catastro_api::dominio::tramites::emision::emitir_documento;
use catastro_api::infra::firma::{self, LlaveLocal};
use catastro_api::infra::postgres::PgSistema;
use catastro_core::compartido::TramiteId;
use catastro_core::{Contexto, Rol};
use comun::pedir;
use serde_json::json;
use sqlx::PgPool;
use uuid::Uuid;

async fn tramite_por_autorizar(
    app: &axum::Router,
    dueno: &PgPool,
    cookie: &str,
    tipo: &str,
    predio: Uuid,
) -> (String, i64) {
    let (e, t) = pedir(
        app,
        "POST",
        "/api/v1/tramites",
        Some(cookie),
        Some(json!({"tipo": tipo, "predio": predio})),
    )
    .await;
    assert_eq!(e, StatusCode::CREATED, "{t}");
    let folio = t["folio"].as_str().unwrap().to_owned();
    let id = sqlx::query_scalar(
        "UPDATE tramites.tramite SET estado = 'por_autorizar' WHERE folio = $1 RETURNING tramite_id",
    )
    .bind(&folio)
    .fetch_one(dueno)
    .await
    .unwrap();
    (folio, id)
}

#[tokio::test]
async fn rf_tra_05_cedula_y_constancia_firmadas_por_el_director() {
    let dueno = comun::dueno_con_datos().await;
    let estado = comun::estado().await;
    let archivos = estado.archivos.clone();
    let app = comun::app_con(estado);

    // Director con llave registrada; otro Director sin llave.
    let dir = comun::crear_usuario(&dueno, Rol::Director, "x").await;
    let c_dir = comun::sesion(&dueno, dir.usuario_id, true).await;
    let kid = format!("prueba-{}", Uuid::now_v7().simple());
    let ruta = std::env::temp_dir().join(format!("{kid}.key"));
    firma::registrar(&dueno, &ruta, &kid, &dir.correo).await.unwrap();
    let firmador = LlaveLocal::desde_archivo(&ruta, &kid).unwrap();
    std::fs::remove_file(&ruta).ok();
    let (_, c_sin_llave) = comun::sesion_de_rol(&dueno, Rol::Director).await;

    let (a, ca) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (_, cb) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (predio_id, predio) = comun::predio_de_prueba(&dueno, Some(a.persona_id)).await;

    let pg = PgSistema(comun::pool_app().await);
    let sistema = Contexto {
        actor: None,
        request_id: Uuid::now_v7(),
    };
    let emitir = |t: i64| {
        emitir_documento(
            &pg,
            &firmador,
            &archivos,
            "http://localhost:5173",
            &sistema,
            TramiteId(t),
        )
    };

    // --- Cédula -----------------------------------------------------------------
    let (folio, tramite) = tramite_por_autorizar(&app, &dueno, &ca, "cedula", predio).await;
    let firmar = format!("/api/v1/tramites/{folio}/firmar");
    let (e, _) = pedir(&app, "POST", &firmar, Some(&ca), None).await;
    assert_eq!(e, StatusCode::FORBIDDEN, "el ciudadano no firma");
    let (e, p) = pedir(&app, "POST", &firmar, Some(&c_sin_llave), None).await;
    assert_eq!(e, StatusCode::CONFLICT, "sin llave vigente: {p}");
    let (e, p) = pedir(&app, "POST", &firmar, Some(&c_dir), None).await;
    assert_eq!(e, StatusCode::CONFLICT, "predio sin clave: {p}");
    comun::asignar_clave(&dueno, predio_id).await;
    let (e, d) = pedir(&app, "POST", &firmar, Some(&c_dir), None).await;
    assert_eq!(e, StatusCode::OK, "{d}");
    assert_eq!(d["estado"], "emitido");
    let encolado: bool = sqlx::query_scalar(
        "SELECT EXISTS (SELECT 1 FROM auditoria.cola_trabajo
                         WHERE tipo = 'emitir_documento' AND (payload->>'tramite_id')::bigint = $1)",
    )
    .bind(tramite)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert!(encolado, "la emisión va al outbox en la misma transacción");

    let ruta_doc = format!("/api/v1/tramites/{folio}/documento-emitido");
    let (e, _) = pedir(&app, "GET", &ruta_doc, Some(&ca), None).await;
    assert_eq!(e, StatusCode::NOT_FOUND, "aún no lo emite el worker");
    let cedula = emitir(tramite).await.unwrap();
    assert!(cedula.folio.starts_with("CED-"), "{cedula:?}");
    assert_eq!(emitir(tramite).await.unwrap(), cedula, "idempotente");

    let (e, doc) = pedir(&app, "GET", &ruta_doc, Some(&ca), None).await;
    assert_eq!(e, StatusCode::OK, "{doc}");
    assert_eq!(doc["estado"], "vigente");
    let (hoy_mas_90, provisional): (chrono::NaiveDate, String) = sqlx::query_as(
        "SELECT (now() AT TIME ZONE 'America/Mexico_City')::date + 90, tipo_valor FROM tramites.cedula_catastral
          WHERE tramite_id = $1",
    )
    .bind(tramite)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert_eq!(doc["vigente_hasta"], hoy_mas_90.to_string(), "RF-TRA-08: 90 días");
    assert_eq!(provisional, "provisional", "sin valor de suelo autorizado");
    let (e, _) = pedir(&app, "GET", &ruta_doc, Some(&cb), None).await;
    assert_eq!(e, StatusCode::NOT_FOUND, "ajeno");
    let req = axum::http::Request::get(format!("{ruta_doc}/pdf"))
        .header("cookie", &ca)
        .body(axum::body::Body::empty())
        .unwrap();
    let r = tower::ServiceExt::oneshot(app.clone(), req).await.unwrap();
    assert_eq!(r.status(), StatusCode::OK);
    assert!(
        axum::body::to_bytes(r.into_body(), usize::MAX)
            .await
            .unwrap()
            .starts_with(b"%PDF-")
    );

    let verificar = |u: Uuid| format!("/api/v1/verificar/{u}");
    let (_, v) = pedir(&app, "GET", &verificar(cedula.uuid), None, None).await;
    assert_eq!(
        (v["resultado"].as_str(), v["tipo"].as_str()),
        (Some("vigente"), Some("cedula")),
        "{v}"
    );

    // --- Constancia: con adeudo no procede; al corriente sí --------------------
    let (folio_nad, tramite_nad) = tramite_por_autorizar(&app, &dueno, &ca, "no_adeudo", predio).await;
    let anio: i16 = sqlx::query_scalar("SELECT extract(year FROM now())::smallint")
        .fetch_one(&dueno)
        .await
        .unwrap();
    sqlx::query(
        "INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado)
         VALUES ($1, $2, 1, 300, 0)",
    )
    .bind(predio_id)
    .bind(anio)
    .execute(&dueno)
    .await
    .unwrap();
    let firmar_nad = format!("/api/v1/tramites/{folio_nad}/firmar");
    let (e, p) = pedir(&app, "POST", &firmar_nad, Some(&c_dir), None).await;
    assert_eq!(e, StatusCode::CONFLICT, "con adeudo: {p}");
    sqlx::query("UPDATE padron.historial_predial SET pagado = 300, fecha_pago = current_date WHERE predio_id = $1")
        .bind(predio_id)
        .execute(&dueno)
        .await
        .unwrap();
    let (e, d) = pedir(&app, "POST", &firmar_nad, Some(&c_dir), None).await;
    assert_eq!(e, StatusCode::OK, "{d}");
    let constancia = emitir(tramite_nad).await.unwrap();
    assert!(constancia.folio.starts_with("NAD-"), "{constancia:?}");
    let periodos: serde_json::Value =
        sqlx::query_scalar("SELECT periodos_verificados FROM tramites.constancia_no_adeudo WHERE tramite_id = $1")
            .bind(tramite_nad)
            .fetch_one(&dueno)
            .await
            .unwrap();
    assert_eq!(periodos[0]["saldo"], "$0.00", "{periodos}");

    // --- RF-44: otra cédula del mismo predio sustituye a la anterior ------------
    let (_, tramite2) = tramite_por_autorizar(&app, &dueno, &ca, "cedula", predio).await;
    sqlx::query("UPDATE tramites.tramite SET autorizado_por = $2, estado = 'emitido' WHERE tramite_id = $1")
        .bind(tramite2)
        .bind(dir.usuario_id)
        .execute(&dueno)
        .await
        .unwrap();
    emitir(tramite2).await.unwrap();
    let (_, v) = pedir(&app, "GET", &verificar(cedula.uuid), None, None).await;
    assert_eq!(v["resultado"], "sustituido", "{v}");

    // --- Regresar exige motivo y vuelve a observaciones ------------------------
    let (folio3, _) = tramite_por_autorizar(&app, &dueno, &ca, "cedula", predio).await;
    let regresar = format!("/api/v1/tramites/{folio3}/regresar");
    let (e, _) = pedir(&app, "POST", &regresar, Some(&c_dir), Some(json!({"motivo": " "}))).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
    let (e, d) = pedir(
        &app,
        "POST",
        &regresar,
        Some(&c_dir),
        Some(json!({"motivo": "Falta el plano"})),
    )
    .await;
    assert_eq!(e, StatusCode::OK, "{d}");
    assert_eq!(d["estado"], "observaciones");
}
