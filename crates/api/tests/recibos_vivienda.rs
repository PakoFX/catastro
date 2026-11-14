//! RF-40..42: recibos de luz, agua y predial por vivienda. El ciudadano vincula su
//! RPU/cuenta y sube su recibo; ventanilla carga el archivo de convenio; cada recibo
//! guarda su origen y solo lo ve quien ve el predio.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::http::{Request, StatusCode};
use catastro_core::Rol;
use comun::{pedir, pedir_req};
use serde_json::{Value, json};
use uuid::Uuid;

const PDF: &[u8] = b"%PDF-1.4\n% recibo de prueba\n";

/// Multipart con campos de texto y, si viene, el archivo.
async fn multipart(
    app: &axum::Router,
    cookie: &str,
    ruta: &str,
    campos: &[(&str, &str)],
    archivo: Option<&[u8]>,
) -> (StatusCode, Value) {
    let limite = "XLIMITEX";
    let mut cuerpo = Vec::new();
    for (k, v) in campos {
        cuerpo.extend_from_slice(
            format!("--{limite}\r\nContent-Disposition: form-data; name=\"{k}\"\r\n\r\n{v}\r\n").as_bytes(),
        );
    }
    if let Some(datos) = archivo {
        cuerpo.extend_from_slice(
            format!(
                "--{limite}\r\nContent-Disposition: form-data; name=\"archivo\"; filename=\"r\"\r\n\
                 Content-Type: application/octet-stream\r\n\r\n"
            )
            .as_bytes(),
        );
        cuerpo.extend_from_slice(datos);
        cuerpo.extend_from_slice(b"\r\n");
    }
    cuerpo.extend_from_slice(format!("--{limite}--\r\n").as_bytes());
    let req = Request::post(ruta)
        .header("cookie", cookie)
        .header("content-type", format!("multipart/form-data; boundary={limite}"))
        .body(axum::body::Body::from(cuerpo))
        .unwrap();
    pedir_req(app, req).await
}

/// RPU de 12 dígitos que no choca con otras corridas.
fn rpu_unico() -> String {
    format!("{:012}", Uuid::now_v7().as_u128() % 1_000_000_000_000)
}

#[tokio::test]
async fn rf_40_41_42_recibos_de_la_vivienda() {
    let dueno = comun::pool_dueno().await;
    let app = comun::app().await;
    let (a, ca) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (_, cb) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (_, ven) = comun::sesion_de_rol(&dueno, Rol::Ventanilla).await;
    let (_, uuid) = comun::predio_de_prueba(&dueno, Some(a.persona_id)).await;
    let ruta = format!("/api/v1/predios/{uuid}/recibos");

    // RF-40: sin contratos, las tres tarjetas vacías; otro ciudadano no ve el predio.
    let (e, t) = pedir(&app, "GET", &ruta, Some(&ca), None).await;
    assert_eq!(e, StatusCode::OK, "{t}");
    let servicios: Vec<&str> = t["servicios"]
        .as_array()
        .unwrap()
        .iter()
        .map(|s| s["servicio"].as_str().unwrap())
        .collect();
    assert_eq!(servicios, ["luz", "agua", "predial"]);
    assert_eq!(t["total"], 0);
    assert_eq!(
        pedir(&app, "GET", &ruta, Some(&cb), None).await.0,
        StatusCode::NOT_FOUND
    );

    // RF-41: vincular. Formato por proveedor, espacios fuera, y una cuenta en un solo predio.
    let contratos = format!("/api/v1/predios/{uuid}/contratos");
    let rpu = rpu_unico();
    let con_espacios = format!("{} {} {}", &rpu[..4], &rpu[4..8], &rpu[8..]);
    let (e, p) = pedir(
        &app,
        "POST",
        &contratos,
        Some(&ca),
        Some(json!({"proveedor": "CFE", "numero_cuenta": "123"})),
    )
    .await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "{p}");
    assert!(p["campos"]["numero_cuenta"].is_string(), "{p}");
    let (e, c) = pedir(
        &app,
        "POST",
        &contratos,
        Some(&ca),
        Some(json!({"proveedor": "CFE", "numero_cuenta": con_espacios})),
    )
    .await;
    assert_eq!(e, StatusCode::CREATED, "{c}");
    assert_eq!(c["numero_cuenta"], rpu.as_str());
    let contrato = c["id"].as_i64().unwrap().to_string();
    let (e, _) = pedir(
        &app,
        "POST",
        &contratos,
        Some(&ca),
        Some(json!({"proveedor": "CFE", "numero_cuenta": rpu})),
    )
    .await;
    assert_eq!(e, StatusCode::CONFLICT);
    let (e, _) = pedir(
        &app,
        "POST",
        &contratos,
        Some(&cb),
        Some(json!({"proveedor": "CFE", "numero_cuenta": rpu_unico()})),
    )
    .await;
    assert_eq!(e, StatusCode::NOT_FOUND, "un predio ajeno no existe para él");

    // RF-41: el ciudadano sube su recibo; sin archivo no se acepta.
    let campos = [
        ("contrato", contrato.as_str()),
        ("periodo_inicio", "2026-09-15"),
        ("periodo_fin", "2026-11-14"),
        ("fecha_emision", "2026-11-15"),
        ("fecha_limite", "2099-11-30"),
        ("consumo", "412"),
        ("importe", "689.50"),
    ];
    let (e, p) = multipart(&app, &ca, &ruta, &campos, None).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "{p}");
    let (e, p) = multipart(&app, &ca, &ruta, &campos, Some(PDF)).await;
    assert_eq!(e, StatusCode::CREATED, "{p}");
    let recibo = p["id"].as_i64().unwrap();
    let (e, _) = multipart(&app, &ca, &ruta, &campos, Some(PDF)).await;
    assert_eq!(e, StatusCode::CONFLICT, "mismo periodo");

    let (_, t) = pedir(&app, "GET", &format!("{ruta}?servicio=luz"), Some(&ca), None).await;
    let luz = &t["servicios"][0];
    assert_eq!(luz["cuentas"][0]["proveedor"], "CFE");
    assert_eq!(luz["ultimo"]["origen"], "carga_ciudadano");
    assert_eq!(
        luz["ultimo"]["periodo_fin"], "2026-11-14",
        "el último día, no el exclusivo"
    );
    assert_eq!(luz["ultimo"]["importe"], "689.50");
    assert_eq!(luz["ultimo"]["unidad"], "kWh");
    assert_eq!(luz["ultimo"]["con_archivo"], true);
    assert_eq!(luz["ultimo"]["estado"], "pendiente");

    // El archivo lo ve quien ve el predio.
    let archivo = format!("{ruta}/{recibo}/archivo");
    let req = |c: &str| {
        Request::get(&archivo)
            .header("cookie", c)
            .body(axum::body::Body::empty())
            .unwrap()
    };
    let r = tower::ServiceExt::oneshot(app.clone(), req(&ca)).await.unwrap();
    assert_eq!(r.status(), StatusCode::OK);
    assert_eq!(r.headers()["content-type"], "application/pdf");
    let r = tower::ServiceExt::oneshot(app.clone(), req(&cb)).await.unwrap();
    assert_eq!(r.status(), StatusCode::NOT_FOUND);

    // RF-42: convenio. Solo ventanilla; filas malas con su línea; el mismo archivo una vez.
    let csv = format!(
        "cuenta,periodo_inicio,periodo_fin,fecha_emision,fecha_limite,consumo,importe,estado,pagado_en\n\
         {rpu},2026-07-15,2026-09-14,2026-09-15,2026-09-30,498,842.00,pagado,2026-09-20\n\
         {rpu},2026-05-15,2026-07-14,2026-07-15,2026-07-30,377,598.10,pendiente,\n\
         {rpu},2026-10-01,2026-10-31,2026-11-01,2026-11-15,1,1.00,pendiente,\n\
         000000000000,2026-07-15,2026-09-14,2026-09-15,2026-09-30,1,1.00,pendiente,\n\
         {rpu},2026-07-15,2026-09-14,2026-09-15,2026-09-30,1,1.00,pendiente,\n"
    );
    let convenio = "/api/v1/recibos/convenio";
    let (e, _) = multipart(&app, &ca, convenio, &[("proveedor", "CFE")], Some(csv.as_bytes())).await;
    assert_eq!(e, StatusCode::FORBIDDEN);
    let (e, r) = multipart(&app, &ven, convenio, &[("proveedor", "CFE")], Some(csv.as_bytes())).await;
    assert_eq!(e, StatusCode::OK, "{r}");
    assert_eq!(r["aceptados"], 2, "{r}");
    let lineas: Vec<i64> = r["rechazados"]
        .as_array()
        .unwrap()
        .iter()
        .map(|x| x["linea"].as_i64().unwrap())
        .collect();
    assert_eq!(lineas, [4, 5, 6], "{r}");
    let (e, _) = multipart(&app, &ven, convenio, &[("proveedor", "CFE")], Some(csv.as_bytes())).await;
    assert_eq!(e, StatusCode::CONFLICT, "el mismo archivo no entra dos veces");
    let (e, _) = multipart(&app, &ven, convenio, &[("proveedor", "CFE")], Some(b"a,b\n1,2\n")).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);

    // Historial: más reciente primero, con su origen; el pendiente vencido se ve vencido.
    let (_, t) = pedir(
        &app,
        "GET",
        &format!("{ruta}?servicio=luz&por_pagina=2"),
        Some(&ca),
        None,
    )
    .await;
    assert_eq!(t["total"], 3);
    let h = t["elementos"].as_array().unwrap();
    assert_eq!(h.len(), 2);
    assert_eq!(h[0]["origen"], "carga_ciudadano");
    assert_eq!(h[1]["origen"], "convenio_archivo");
    assert_eq!(h[1]["estado"], "pagado");
    let (_, t) = pedir(
        &app,
        "GET",
        &format!("{ruta}?servicio=luz&pagina=2&por_pagina=2"),
        Some(&ca),
        None,
    )
    .await;
    assert_eq!(t["elementos"][0]["estado"], "vencido");

    // Ventanilla ve todos los predios y captura sin archivo (origen captura_ventanilla).
    let (e, c) = pedir(
        &app,
        "POST",
        &contratos,
        Some(&ven),
        Some(json!({"proveedor": "CMAS", "numero_cuenta": "00-118-4402x"})),
    )
    .await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "{c}");
    let cmas = format!(
        "{:02}-{:03}-{:04}",
        Uuid::now_v7().as_u128() % 100,
        Uuid::now_v7().as_u128() % 1000,
        Uuid::now_v7().as_u128() % 10000
    );
    let (e, c) = pedir(
        &app,
        "POST",
        &contratos,
        Some(&ven),
        Some(json!({"proveedor": "CMAS", "numero_cuenta": cmas})),
    )
    .await;
    assert_eq!(e, StatusCode::CREATED, "{c}");
    let agua = c["id"].as_i64().unwrap().to_string();
    let (e, p) = multipart(
        &app,
        &ven,
        &ruta,
        &[
            ("contrato", agua.as_str()),
            ("periodo_inicio", "2026-09-01"),
            ("periodo_fin", "2026-10-31"),
            ("fecha_emision", "2026-11-01"),
            ("fecha_limite", "2026-11-20"),
            ("importe", "214.00"),
            ("estado", "pagado"),
            ("pagado_en", "2026-11-08"),
        ],
        None,
    )
    .await;
    assert_eq!(e, StatusCode::CREATED, "{p}");
    let (_, t) = pedir(&app, "GET", &format!("{ruta}?servicio=agua"), Some(&ca), None).await;
    assert_eq!(t["servicios"][1]["ultimo"]["origen"], "captura_ventanilla");
    assert_eq!(t["servicios"][1]["ultimo"]["unidad"], "m³");
    assert_eq!(t["elementos"][0]["con_archivo"], false);
}
