//! RF-MOV-01 / RF-EDI-01..04: el ciudadano pide el alta, ventanilla aprueba el expediente
//! y se abre la orden de trabajo; el editor traza con validación en vivo, la envía y el
//! Director la autoriza (clave, predio activo, propiedad, ficha y trámite emitido) o la regresa.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::http::{Request, StatusCode};
use catastro_core::Rol;
use comun::{pedir, pedir_req};
use serde_json::{Value, json};
use sqlx::PgPool;

const PDF: &[u8] = b"%PDF-1.4\n% prueba\n";

async fn subir(app: &axum::Router, cookie: &str, folio: &str, tipo: &str) -> Value {
    let limite = "XLIMITEX";
    let mut cuerpo = format!(
        "--{limite}\r\nContent-Disposition: form-data; name=\"tipo\"\r\n\r\n{tipo}\r\n--{limite}\r\n\
         Content-Disposition: form-data; name=\"archivo\"; filename=\"doc.pdf\"\r\nContent-Type: application/pdf\r\n\r\n"
    )
    .into_bytes();
    cuerpo.extend_from_slice(PDF);
    cuerpo.extend_from_slice(format!("\r\n--{limite}--\r\n").as_bytes());
    let req = Request::post(format!("/api/v1/tramites/{folio}/documentos"))
        .header("cookie", cookie)
        .header("content-type", format!("multipart/form-data; boundary={limite}"))
        .body(axum::body::Body::from(cuerpo))
        .unwrap();
    let (e, t) = pedir_req(app, req).await;
    assert_eq!(e, StatusCode::OK, "{t}");
    t
}

/// Vértices `[lng, lat]` de un cuadrado en UTM 15N con centro en `centro` (SQL que da un punto).
async fn cuadrado(dueno: &PgPool, centro: &str, lado: f64) -> Vec<[f64; 2]> {
    let g: Value = sqlx::query_scalar(&format!(
        "SELECT ST_AsGeoJSON(ST_Transform(ST_Expand(c, $1 / 2), 4326), 9)::jsonb FROM ({centro}) q(c)"
    ))
    .bind(lado)
    .fetch_one(dueno)
    .await
    .unwrap();
    let anillo: Vec<[f64; 2]> = serde_json::from_value(g["coordinates"][0].clone()).unwrap();
    anillo[..anillo.len() - 1].to_vec()
}

/// Punto (UTM 15N) dentro de una manzana con un cuadrado libre de 8 m alrededor.
const LIBRE: &str = "SELECT c FROM (SELECT (ST_Dump(ST_GeneratePoints(z.g, 30))).geom AS c, z.g
                       FROM (SELECT ST_Transform(geom, 32615) AS g FROM cartografia.manzana
                              ORDER BY random() LIMIT 200) z) q
                      WHERE ST_CoveredBy(ST_Expand(c, 5), g)
                        AND NOT EXISTS (SELECT 1 FROM cartografia.predio p
                                         WHERE p.geom && ST_Transform(ST_Expand(c, 5), 4326)
                                           AND ST_Intersects(p.geom, ST_Transform(ST_Expand(c, 5), 4326)))
                      LIMIT 1";

/// Centro de un predio activo cuyo cuadrito de 2 m cae en su manzana (para el traslape).
const OCUPADO: &str = "SELECT ST_Transform(ST_PointOnSurface(p.geom), 32615) FROM cartografia.predio p
                        JOIN cartografia.manzana z ON z.manzana_id = p.manzana_id
                       WHERE p.estado = 'activo' AND p.nivel = '00'
                         AND ST_CoveredBy(ST_Transform(ST_Expand(ST_Transform(ST_PointOnSurface(p.geom), 32615), 1), 4326), z.geom)
                       LIMIT 1";

#[tokio::test]
async fn rf_edi_alta_de_punta_a_punta() {
    let dueno = comun::dueno_con_datos().await;
    let app = comun::app().await;
    let (ciu, cc) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (_, ven) = comun::sesion_de_rol(&dueno, Rol::Ventanilla).await;
    let (editor, edi) = comun::sesion_de_rol(&dueno, Rol::Editor).await;
    let (_, otro_edi) = comun::sesion_de_rol(&dueno, Rol::Editor).await;
    let (_, dir) = comun::sesion_de_rol(&dueno, Rol::Director).await;

    // --- El ciudadano pide el alta -------------------------------------------------
    let alta = |sup: &str| json!({"tipo_predio": "urbano", "superficie_m2": sup, "domicilio": "Calle Prueba 12"});
    let (e, p) = pedir(
        &app,
        "POST",
        "/api/v1/tramites/alta",
        Some(&cc),
        Some(json!({"tipo_predio": "urbano", "superficie_m2": "0", "domicilio": "Calle 1"})),
    )
    .await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "{p}");
    let (e, t) = pedir(&app, "POST", "/api/v1/tramites/alta", Some(&cc), Some(alta("64"))).await;
    assert_eq!(e, StatusCode::CREATED, "{t}");
    assert_eq!(t["tipo"], "alta");
    let folio = t["folio"].as_str().unwrap().to_owned();
    let predio_uuid = t["predio_uuid"].clone();
    let (e, _) = pedir(&app, "GET", &format!("/api/v1/tramites/{folio}"), Some(&cc), None).await;
    assert_eq!(e, StatusCode::OK, "el ciudadano ve su trámite de alta");

    // --- Expediente: al aprobar el último documento se abre la OT ----------------
    let claves: Vec<String> = t["requisitos"]
        .as_array()
        .unwrap()
        .iter()
        .filter(|r| r["obligatorio"] == true)
        .map(|r| r["clave"].as_str().unwrap().to_owned())
        .collect();
    assert!(claves.contains(&"CROQUIS".to_owned()), "{claves:?}");
    let mut t = Value::Null;
    for c in &claves {
        t = subir(&app, &cc, &folio, c).await;
    }
    for r in t["requisitos"].as_array().unwrap().clone() {
        let Some(id) = r["documento"]["id"].as_i64() else {
            continue;
        };
        let ruta = format!("/api/v1/tramites/{folio}/documentos/{id}/revision");
        let (e, r) = pedir(&app, "POST", &ruta, Some(&ven), Some(json!({"aprobar": true}))).await;
        assert_eq!(e, StatusCode::OK, "{r}");
        t = r;
    }
    assert_eq!(t["estado"], "por_autorizar", "{t}");
    let (e, _) = pedir(
        &app,
        "POST",
        &format!("/api/v1/tramites/{folio}/firmar"),
        Some(&dir),
        None,
    )
    .await;
    assert_eq!(e, StatusCode::CONFLICT, "el alta se autoriza desde su OT");

    let (e, l) = pedir(&app, "GET", "/api/v1/ordenes-trabajo", Some(&edi), None).await;
    assert_eq!(e, StatusCode::OK, "{l}");
    let ot = l
        .as_array()
        .unwrap()
        .iter()
        .find(|o| o["tramite_folio"] == folio.as_str())
        .expect("OT abierta");
    assert_eq!((&ot["estado"], &ot["tipo"]), (&json!("abierta"), &json!("alta")));
    let id = ot["id"].as_i64().unwrap();
    let ruta = |s: &str| format!("/api/v1/ordenes-trabajo/{id}{s}");
    let (e, _) = pedir(&app, "GET", "/api/v1/ordenes-trabajo", Some(&cc), None).await;
    assert_eq!(e, StatusCode::FORBIDDEN);

    // --- Validación en vivo ---------------------------------------------------------
    let validar = async |v: &Vec<[f64; 2]>| {
        let (e, r) = pedir(
            &app,
            "POST",
            &ruta("/validar"),
            Some(&edi),
            Some(json!({"poligonos": [v]})),
        )
        .await;
        assert_eq!(e, StatusCode::OK, "{r}");
        r
    };
    let mar = vec![[-95.6, 18.6], [-95.59, 18.6], [-95.59, 18.61]];
    assert_eq!(validar(&mar).await["dentro_municipio"], false);
    let libre = cuadrado(&dueno, LIBRE, 8.0).await;
    let moño = vec![libre[0], libre[2], libre[1], libre[3]];
    assert_eq!(validar(&moño).await["valida"], false);
    let encima = cuadrado(&dueno, OCUPADO, 2.0).await;
    let r = validar(&encima).await;
    assert!(r["traslape"].is_string(), "{r}");
    let r = validar(&libre).await;
    assert_eq!(r["problema"], Value::Null, "{r}");
    let area: f64 = r["area_m2"].as_str().unwrap().parse().unwrap();
    assert!((area - 64.0).abs() < 1.0, "{r}");

    // --- Trazo, dueño de la OT, envío -------------------------------------------------
    let (e, _) = pedir(&app, "POST", &ruta("/enviar"), Some(&edi), None).await;
    assert_eq!(e, StatusCode::CONFLICT, "sin borrador no se envía");
    let (e, p) = pedir(
        &app,
        "PUT",
        &ruta("/trazo"),
        Some(&edi),
        Some(json!({"poligonos": [encima]})),
    )
    .await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "{p}");
    let (e, d) = pedir(
        &app,
        "PUT",
        &ruta("/trazo"),
        Some(&edi),
        Some(json!({"poligonos": [libre]})),
    )
    .await;
    assert_eq!(e, StatusCode::OK, "{d}");
    assert_eq!(
        (&d["estado"], &d["editor_id"]),
        (&json!("en_trazo"), &json!(editor.usuario_id))
    );
    assert_eq!(d["validacion"]["valida"], true, "{d}");
    let (e, _) = pedir(
        &app,
        "PUT",
        &ruta("/trazo"),
        Some(&otro_edi),
        Some(json!({"poligonos": [libre]})),
    )
    .await;
    assert_eq!(e, StatusCode::FORBIDDEN, "la OT ya es de otro editor");
    let (e, d) = pedir(&app, "POST", &ruta("/enviar"), Some(&edi), None).await;
    assert_eq!((e, &d["estado"]), (StatusCode::OK, &json!("por_autorizar")), "{d}");

    // --- El Director regresa y luego autoriza ----------------------------------------------
    let (e, _) = pedir(&app, "POST", &ruta("/autorizar"), Some(&edi), None).await;
    assert_eq!(e, StatusCode::FORBIDDEN, "el editor no autoriza");
    let (e, d) = pedir(
        &app,
        "POST",
        &ruta("/regresar"),
        Some(&dir),
        Some(json!({"motivo": "Ajusta el frente"})),
    )
    .await;
    assert_eq!((e, &d["estado"]), (StatusCode::OK, &json!("en_trazo")), "{d}");
    assert_eq!(d["observaciones"], "Ajusta el frente");
    let (e, _) = pedir(&app, "POST", &ruta("/enviar"), Some(&edi), None).await;
    assert_eq!(e, StatusCode::OK);
    let (e, d) = pedir(&app, "POST", &ruta("/autorizar"), Some(&dir), None).await;
    assert_eq!(e, StatusCode::OK, "{d}");
    assert_eq!(d["estado"], "cerrada");
    let clave = d["predios"][0]["clave"].as_str().expect("clave asignada").to_owned();
    assert!(catastro_core::ClaveCatastral::nueva(&clave).is_ok(), "{clave}");

    let (estado, dueno_ok, ficha): (String, bool, bool) = sqlx::query_as(
        "SELECT p.estado::text,
                EXISTS (SELECT 1 FROM padron.propietario_predio pp WHERE pp.predio_id = p.predio_id AND pp.persona_id = $2),
                EXISTS (SELECT 1 FROM tramites.ficha_catastral f WHERE f.predio_id = p.predio_id)
           FROM cartografia.predio p WHERE p.uuid_publico = $1::text::uuid",
    )
    .bind(predio_uuid.as_str().unwrap())
    .bind(ciu.persona_id)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert_eq!((estado.as_str(), dueno_ok, ficha), ("activo", true, true));
    let (_, t) = pedir(&app, "GET", &format!("/api/v1/tramites/{folio}"), Some(&cc), None).await;
    assert_eq!(t["estado"], "emitido", "{t}");
    assert_eq!(t["clave"], clave.as_str());
}
