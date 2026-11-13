//! RF-DOC-01/02/05: el solicitante sube su expediente, ventanilla lo revisa y el
//! trámite avanza solo: recibido → en revisión → observaciones → en revisión → por pagar.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::http::{Request, StatusCode};
use catastro_core::Rol;
use comun::{pedir, pedir_req};
use serde_json::{Value, json};

const PDF: &[u8] = b"%PDF-1.4\n% prueba\n";

async fn subir(app: &axum::Router, cookie: &str, folio: &str, tipo: &str, datos: &[u8]) -> (StatusCode, Value) {
    let limite = "XLIMITEX";
    let mut cuerpo = format!(
        "--{limite}\r\nContent-Disposition: form-data; name=\"tipo\"\r\n\r\n{tipo}\r\n--{limite}\r\n\
         Content-Disposition: form-data; name=\"archivo\"; filename=\"doc.pdf\"\r\nContent-Type: application/pdf\r\n\r\n"
    )
    .into_bytes();
    cuerpo.extend_from_slice(datos);
    cuerpo.extend_from_slice(format!("\r\n--{limite}--\r\n").as_bytes());
    let req = Request::post(format!("/api/v1/tramites/{folio}/documentos"))
        .header("cookie", cookie)
        .header("content-type", format!("multipart/form-data; boundary={limite}"))
        .body(axum::body::Body::from(cuerpo))
        .unwrap();
    pedir_req(app, req).await
}

fn documento<'a>(t: &'a Value, clave: &str) -> &'a Value {
    &t["requisitos"]
        .as_array()
        .unwrap()
        .iter()
        .find(|r| r["clave"] == clave)
        .unwrap()["documento"]
}

#[tokio::test]
async fn rf_doc_05_expediente_de_punta_a_punta() {
    let dueno = comun::dueno_con_datos().await;
    let app = comun::app().await;
    let (a, ca) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (_, cb) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (_, ven) = comun::sesion_de_rol(&dueno, Rol::Ventanilla).await;
    let (_, predio) = comun::predio_de_prueba(&dueno, Some(a.persona_id)).await;
    let (e, t) = pedir(
        &app,
        "POST",
        "/api/v1/tramites",
        Some(&ca),
        Some(json!({"tipo": "cedula", "predio": predio})),
    )
    .await;
    assert_eq!(e, StatusCode::CREATED, "{t}");
    let folio = t["folio"].as_str().unwrap().to_owned();

    // Archivo que no es PDF/JPG/PNG, tipo que no se pide, trámite ajeno.
    let (e, _) = subir(&app, &ca, &folio, "INE", b"MZ ejecutable").await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
    let (e, _) = subir(&app, &ca, &folio, "ACTA_CONSTITUTIVA", PDF).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
    let (e, _) = subir(&app, &cb, &folio, "INE", PDF).await;
    assert_eq!(e, StatusCode::NOT_FOUND);

    let (e, t) = subir(&app, &ca, &folio, "INE", PDF).await;
    assert_eq!((e, &t["estado"]), (StatusCode::OK, &json!("recibido")), "{t}");
    assert_eq!(documento(&t, "INE")["estado"], "en_revision_manual");
    let (e, _) = subir(&app, &ca, &folio, "INE", PDF).await;
    assert_eq!(e, StatusCode::CONFLICT);
    subir(&app, &ca, &folio, "ESCRITURA", PDF).await;
    // Ventanilla no revisa mientras falte algo.
    let ine = documento(&t, "INE")["id"].as_i64().unwrap();
    let revision = |id: i64| format!("/api/v1/tramites/{folio}/documentos/{id}/revision");
    let (e, _) = pedir(&app, "POST", &revision(ine), Some(&ven), Some(json!({"aprobar": true}))).await;
    assert_eq!(e, StatusCode::CONFLICT);
    let (_, t) = subir(&app, &ca, &folio, "PREDIAL", PDF).await;
    assert_eq!(t["estado"], "en_revision", "{t}");

    // El archivo: lo ve el solicitante y ventanilla; nadie más.
    let archivo = format!("/api/v1/tramites/{folio}/documentos/{ine}/archivo");
    let req = |c: &str| {
        Request::get(&archivo)
            .header("cookie", c)
            .body(axum::body::Body::empty())
            .unwrap()
    };
    use http_body_util::BodyExt;
    use tower::ServiceExt;
    let r = app.clone().oneshot(req(&ven)).await.unwrap();
    assert_eq!(r.status(), StatusCode::OK);
    assert_eq!(r.headers()["content-type"], "application/pdf");
    assert_eq!(r.into_body().collect().await.unwrap().to_bytes(), PDF);
    assert_eq!(
        app.clone().oneshot(req(&cb)).await.unwrap().status(),
        StatusCode::NOT_FOUND
    );

    // El ciudadano no revisa; rechazar exige motivo.
    let (e, _) = pedir(&app, "POST", &revision(ine), Some(&ca), Some(json!({"aprobar": true}))).await;
    assert_eq!(e, StatusCode::FORBIDDEN);
    let predial = documento(&t, "PREDIAL")["id"].as_i64().unwrap();
    let (e, _) = pedir(
        &app,
        "POST",
        &revision(predial),
        Some(&ven),
        Some(json!({"aprobar": false})),
    )
    .await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
    let escritura = documento(&t, "ESCRITURA")["id"].as_i64().unwrap();
    for id in [ine, escritura] {
        let (e, t) = pedir(&app, "POST", &revision(id), Some(&ven), Some(json!({"aprobar": true}))).await;
        assert_eq!((e, &t["estado"]), (StatusCode::OK, &json!("en_revision")), "{t}");
    }
    let (_, t) = pedir(
        &app,
        "POST",
        &revision(predial),
        Some(&ven),
        Some(json!({"aprobar": false, "motivo": "El recibo está ilegible"})),
    )
    .await;
    assert_eq!(t["estado"], "observaciones", "{t}");
    assert_eq!(documento(&t, "PREDIAL")["motivo_rechazo"], "El recibo está ilegible");

    // Corrige: vuelve a revisión y, aprobado, queda por pagar.
    let (_, t) = subir(&app, &ca, &folio, "PREDIAL", PDF).await;
    assert_eq!(t["estado"], "en_revision", "{t}");
    let nuevo = documento(&t, "PREDIAL")["id"].as_i64().unwrap();
    assert_ne!(nuevo, predial);
    let (_, t) = pedir(
        &app,
        "POST",
        &revision(nuevo),
        Some(&ven),
        Some(json!({"aprobar": true})),
    )
    .await;
    assert_eq!(t["estado"], "por_pagar", "{t}");
    let (e, _) = subir(&app, &ca, &folio, "CARTA_PODER", PDF).await;
    assert_eq!(e, StatusCode::CONFLICT, "por pagar ya no recibe documentos");
}

/// RF-PAG-08: un predio exento (aquí, ejido) no genera orden de pago: con el
/// expediente aprobado el trámite pasa directo a «por autorizar».
#[tokio::test]
async fn rf_pag_08_exento_va_directo_a_firma() {
    let dueno = comun::dueno_con_datos().await;
    let app = comun::app().await;
    let (a, ca) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (_, ven) = comun::sesion_de_rol(&dueno, Rol::Ventanilla).await;
    let (predio_id, predio) = comun::predio_de_prueba(&dueno, Some(a.persona_id)).await;
    sqlx::query("UPDATE cartografia.predio SET tipo_registro = 'ejido' WHERE predio_id = $1")
        .bind(predio_id)
        .execute(&dueno)
        .await
        .unwrap();
    let (_, t) = pedir(
        &app,
        "POST",
        "/api/v1/tramites",
        Some(&ca),
        Some(json!({"tipo": "cedula", "predio": predio})),
    )
    .await;
    let folio = t["folio"].as_str().unwrap().to_owned();
    let mut t = Value::Null;
    for tipo in ["INE", "ESCRITURA", "PREDIAL"] {
        t = subir(&app, &ca, &folio, tipo, PDF).await.1;
    }
    for clave in ["INE", "ESCRITURA", "PREDIAL"] {
        let id = documento(&t, clave)["id"].as_i64().unwrap();
        let ruta = format!("/api/v1/tramites/{folio}/documentos/{id}/revision");
        let (e, r) = pedir(&app, "POST", &ruta, Some(&ven), Some(json!({"aprobar": true}))).await;
        assert_eq!(e, StatusCode::OK, "{r}");
        t = r;
    }
    assert_eq!(t["estado"], "por_autorizar", "{t}");

    let (_, p) = pedir(&app, "GET", &format!("/api/v1/tramites/{folio}/pago"), Some(&ca), None).await;
    assert_eq!((&p["exento"], &p["orden"]), (&json!(true), &Value::Null), "{p}");
    let req = Request::post(format!("/api/v1/tramites/{folio}/pagos"))
        .header("content-type", "application/json")
        .header("cookie", &ca)
        .header("idempotency-key", uuid::Uuid::now_v7().to_string())
        .body(axum::body::Body::from(json!({"metodo": "store"}).to_string()))
        .unwrap();
    let (e, r) = pedir_req(&app, req).await;
    assert_eq!(e, StatusCode::CONFLICT, "{r}");
    assert!(r["detail"].as_str().unwrap().contains("exento"), "{r}");
}
