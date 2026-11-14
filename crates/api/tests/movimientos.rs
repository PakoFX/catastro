//! RF-MOV-03/04/05, RF-EDI-05: fusión, subdivisión y baja por la orden de trabajo. El ciudadano pide, ventanilla
//! aprueba el expediente, el editor traza (la fusión llega con la unión propuesta) y el Director
//! autoriza: bajas sin borrar nada, claves nuevas por lote y los mismos propietarios.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::http::{Request, StatusCode};
use catastro_core::Rol;
use comun::{pedir, pedir_req};
use serde_json::{Value, json};
use sqlx::PgPool;
use uuid::Uuid;

const PDF: &[u8] = b"%PDF-1.4\n% prueba\n";

/// Sube todos los requisitos obligatorios y ventanilla los aprueba; devuelve el trámite.
async fn expediente_aprobado(app: &axum::Router, ciudadano: &str, ventanilla: &str, t: &Value) -> Value {
    let folio = t["folio"].as_str().unwrap();
    let mut t = t.clone();
    let claves: Vec<String> = t["requisitos"]
        .as_array()
        .unwrap()
        .iter()
        .filter(|r| r["obligatorio"] == true)
        .map(|r| r["clave"].as_str().unwrap().to_owned())
        .collect();
    for tipo in &claves {
        let limite = "XLIMITEX";
        let mut cuerpo = format!(
            "--{limite}\r\nContent-Disposition: form-data; name=\"tipo\"\r\n\r\n{tipo}\r\n--{limite}\r\n\
             Content-Disposition: form-data; name=\"archivo\"; filename=\"doc.pdf\"\r\nContent-Type: application/pdf\r\n\r\n"
        )
        .into_bytes();
        cuerpo.extend_from_slice(PDF);
        cuerpo.extend_from_slice(format!("\r\n--{limite}--\r\n").as_bytes());
        let req = Request::post(format!("/api/v1/tramites/{folio}/documentos"))
            .header("cookie", ciudadano)
            .header("content-type", format!("multipart/form-data; boundary={limite}"))
            .body(axum::body::Body::from(cuerpo))
            .unwrap();
        let (e, r) = pedir_req(app, req).await;
        assert_eq!(e, StatusCode::OK, "{r}");
        t = r;
    }
    for r in t["requisitos"].as_array().unwrap().clone() {
        let Some(id) = r["documento"]["id"].as_i64() else {
            continue;
        };
        let ruta = format!("/api/v1/tramites/{folio}/documentos/{id}/revision");
        let (e, r) = pedir(app, "POST", &ruta, Some(ventanilla), Some(json!({"aprobar": true}))).await;
        assert_eq!(e, StatusCode::OK, "{r}");
        t = r;
    }
    assert_eq!(t["estado"], "por_autorizar", "{t}");
    t
}

async fn ot_de(app: &axum::Router, editor: &str, folio: &str) -> i64 {
    let (_, l) = pedir(app, "GET", "/api/v1/ordenes-trabajo", Some(editor), None).await;
    l.as_array()
        .unwrap()
        .iter()
        .find(|o| o["tramite_folio"] == folio)
        .expect("OT abierta")["id"]
        .as_i64()
        .unwrap()
}

/// Rectángulo en UTM 15N relativo a `c` (x, y), como anillo `[lng, lat]` sin cierre.
async fn rect(dueno: &PgPool, c: (f64, f64), x0: f64, y0: f64, x1: f64, y1: f64) -> Vec<[f64; 2]> {
    let g: Value =
        sqlx::query_scalar("SELECT ST_AsGeoJSON(ST_Transform(ST_MakeEnvelope($1, $2, $3, $4, 32615), 4326), 9)::jsonb")
            .bind(c.0 + x0)
            .bind(c.1 + y0)
            .bind(c.0 + x1)
            .bind(c.1 + y1)
            .fetch_one(dueno)
            .await
            .unwrap();
    let a: Vec<[f64; 2]> = serde_json::from_value(g["coordinates"][0].clone()).unwrap();
    a[..a.len() - 1].to_vec()
}

/// Predio activo de 10×10 m del ciudadano, en la manzana que lo contiene.
async fn predio(dueno: &PgPool, persona: i64, c: (f64, f64), x0: f64) -> (i64, Uuid) {
    let (id, uuid): (i64, Uuid) = sqlx::query_as(
        "INSERT INTO cartografia.predio (tipo_predio, superficie_m2, geom, manzana_id)
         SELECT 'urbano', 100, ST_Multi(ST_Transform(e, 4326)),
                (SELECT manzana_id FROM cartografia.manzana z WHERE ST_Covers(ST_Transform(z.geom, 32615), e) LIMIT 1)
           FROM (SELECT ST_MakeEnvelope($1, $2, $3, $4, 32615) AS e) s
         RETURNING predio_id, uuid_publico",
    )
    .bind(c.0 + x0)
    .bind(c.1 - 5.0)
    .bind(c.0 + x0 + 10.0)
    .bind(c.1 + 5.0)
    .fetch_one(dueno)
    .await
    .unwrap();
    sqlx::query(
        "INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje) VALUES ($1, $2, 'propietario', 100)",
    )
    .bind(persona)
    .bind(id)
    .execute(dueno)
    .await
    .unwrap();
    comun::asignar_clave(dueno, id).await;
    (id, uuid)
}

#[tokio::test]
async fn rf_mov_03_04_fusion_y_subdivision() {
    let dueno = comun::dueno_con_datos().await;
    let app = comun::app().await;
    let (ciu, cc) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (_, ven) = comun::sesion_de_rol(&dueno, Rol::Ventanilla).await;
    let (_, edi) = comun::sesion_de_rol(&dueno, Rol::Editor).await;
    let (_, dir) = comun::sesion_de_rol(&dueno, Rol::Director).await;

    // Centro (UTM) de un hueco de 24×12 m dentro de una manzana.
    let c: (f64, f64) = sqlx::query_as(
        "SELECT ST_X(c), ST_Y(c) FROM (SELECT (ST_Dump(ST_GeneratePoints(z.g, 30))).geom AS c, z.g
                                           FROM (SELECT ST_Transform(geom, 32615) AS g FROM cartografia.manzana
                                                  ORDER BY random() LIMIT 300) z) q
          WHERE ST_CoveredBy(ST_Expand(c, 13), g)
            AND NOT EXISTS (SELECT 1 FROM cartografia.predio p
                             WHERE p.geom && ST_Transform(ST_Expand(c, 13), 4326)
                               AND ST_Intersects(p.geom, ST_Transform(ST_Expand(c, 13), 4326)))
          LIMIT 1",
    )
    .fetch_one(&dueno)
    .await
    .unwrap();
    let (a_id, a) = predio(&dueno, ciu.persona_id, c, -10.0).await;
    let (b_id, b) = predio(&dueno, ciu.persona_id, c, 0.0).await;
    let (lejos_id, lejos) = comun::predio_de_prueba(&dueno, Some(ciu.persona_id)).await;
    comun::asignar_clave(&dueno, lejos_id).await;

    // --- Fusión: se valida al pedir ------------------------------------------------
    let pedir_mov = async |tipo: &str, predios: Vec<Uuid>| {
        pedir(
            &app,
            "POST",
            "/api/v1/tramites/movimiento",
            Some(&cc),
            Some(json!({"tipo": tipo, "predios": predios})),
        )
        .await
    };
    let (e, p) = pedir_mov("fusion", vec![a, lejos]).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "{p}");
    assert!(p.to_string().contains("no colindan"), "{p}");
    sqlx::query("INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado) VALUES ($1, 2026, 1, 300, 0)")
        .bind(b_id)
        .execute(&dueno)
        .await
        .unwrap();
    let (e, p) = pedir_mov("fusion", vec![a, b]).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "{p}");
    assert!(p.to_string().contains("predial pendiente"), "{p}");
    sqlx::query("UPDATE padron.historial_predial SET pagado = 300 WHERE predio_id = $1")
        .bind(b_id)
        .execute(&dueno)
        .await
        .unwrap();
    let (e, t) = pedir_mov("fusion", vec![a, b]).await;
    assert_eq!(e, StatusCode::CREATED, "{t}");
    let (e, _) = pedir_mov("subdivision", vec![a]).await;
    assert_eq!(e, StatusCode::CONFLICT, "ya está en una fusión");
    let folio = t["folio"].as_str().unwrap().to_owned();
    expediente_aprobado(&app, &cc, &ven, &t).await;

    // La OT llega con la unión propuesta: un lote de 200 m² que valida.
    let id = ot_de(&app, &edi, &folio).await;
    let ruta = |s: &str| format!("/api/v1/ordenes-trabajo/{id}{s}");
    let (_, d) = pedir(&app, "GET", &ruta(""), Some(&edi), None).await;
    assert_eq!(d["lotes"].as_array().unwrap().len(), 1, "{d}");
    assert_eq!(d["validacion"]["valida"], true, "{d}");
    let roles: Vec<&str> = d["predios"]
        .as_array()
        .unwrap()
        .iter()
        .map(|p| p["rol"].as_str().unwrap())
        .collect();
    assert_eq!(roles, ["resultado", "origen"]);
    let conserva = d["predios"][0]["clave"].as_str().unwrap().to_owned();
    let (e, d) = pedir(
        &app,
        "PUT",
        &ruta("/trazo"),
        Some(&edi),
        Some(json!({"poligonos": d["lotes"]})),
    )
    .await;
    assert_eq!(e, StatusCode::OK, "{d}");
    let (e, _) = pedir(&app, "POST", &ruta("/enviar"), Some(&edi), None).await;
    assert_eq!(e, StatusCode::OK);
    let (e, d) = pedir(&app, "POST", &ruta("/autorizar"), Some(&dir), None).await;
    assert_eq!((e, &d["estado"]), (StatusCode::OK, &json!("cerrada")), "{d}");

    let estados: Vec<(String, String, bool)> = sqlx::query_as(
        "SELECT p.clave_catastral, p.estado::text,
                EXISTS (SELECT 1 FROM padron.propietario_predio pp WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia))
           FROM cartografia.predio p WHERE p.predio_id IN ($1, $2) ORDER BY p.estado",
    )
    .bind(a_id)
    .bind(b_id)
    .fetch_all(&dueno)
    .await
    .unwrap();
    assert_eq!(estados[0].0, conserva, "conserva la clave del lote menor");
    assert_eq!((estados[0].1.as_str(), estados[0].2), ("activo", true));
    assert_eq!(
        (estados[1].1.as_str(), estados[1].2),
        ("baja", false),
        "baja sin borrar; propiedad cerrada"
    );
    let (area, fichas): (f64, i64) = sqlx::query_as(
        "SELECT (SELECT superficie_calc_m2::float8 FROM cartografia.predio WHERE clave_catastral = $1),
                (SELECT count(*) FROM tramites.ficha_catastral f JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = $2)",
    )
    .bind(&conserva)
    .bind(&folio)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert!((area - 200.0).abs() < 0.5, "{area}");
    assert_eq!(fichas, 2);

    // --- Subdivisión del predio fusionado -----------------------------------------
    let madre: Uuid = sqlx::query_scalar("SELECT uuid_publico FROM cartografia.predio WHERE clave_catastral = $1")
        .bind(&conserva)
        .fetch_one(&dueno)
        .await
        .unwrap();
    let (e, t) = pedir_mov("subdivision", vec![madre]).await;
    assert_eq!(e, StatusCode::CREATED, "{t}");
    let folio = t["folio"].as_str().unwrap().to_owned();
    assert!(t["requisitos"].to_string().contains("PLANO_LOTIFICACION"), "{t}");
    expediente_aprobado(&app, &cc, &ven, &t).await;
    let id = ot_de(&app, &edi, &folio).await;
    let ruta = |s: &str| format!("/api/v1/ordenes-trabajo/{id}{s}");
    let validar = async |lotes: Value| {
        let (e, r) = pedir(
            &app,
            "POST",
            &ruta("/validar"),
            Some(&edi),
            Some(json!({"poligonos": lotes})),
        )
        .await;
        assert_eq!(e, StatusCode::OK, "{r}");
        r["problema"].as_str().map(str::to_owned)
    };
    let izq = rect(&dueno, c, -10.0, -5.0, 0.0, 5.0).await;
    let der = rect(&dueno, c, 0.0, -5.0, 10.0, 5.0).await;
    let media = rect(&dueno, c, 0.0, -5.0, 5.0, 5.0).await;
    let todo = rect(&dueno, c, -10.0, -5.0, 10.0, 5.0).await;
    assert_eq!(
        validar(json!([todo])).await.unwrap(),
        "La subdivisión necesita al menos dos lotes"
    );
    assert_eq!(
        validar(json!([izq, todo])).await.unwrap(),
        "Los lotes se enciman entre sí"
    );
    assert!(
        validar(json!([izq, media]))
            .await
            .unwrap()
            .starts_with("La suma de los lotes")
    );
    let fuera = rect(&dueno, c, 0.0, -5.0, 12.0, 5.0).await;
    assert_eq!(
        validar(json!([izq, fuera])).await.unwrap(),
        "Los lotes salen del predio madre"
    );
    assert_eq!(
        validar(json!([izq, der])).await,
        None,
        "los lotes de la madre no son traslape"
    );

    let (e, d) = pedir(
        &app,
        "PUT",
        &ruta("/trazo"),
        Some(&edi),
        Some(json!({"poligonos": [izq, der]})),
    )
    .await;
    assert_eq!(e, StatusCode::OK, "{d}");
    pedir(&app, "POST", &ruta("/enviar"), Some(&edi), None).await;
    let (e, d) = pedir(&app, "POST", &ruta("/autorizar"), Some(&dir), None).await;
    assert_eq!(e, StatusCode::OK, "{d}");
    let nuevos: Vec<&Value> = d["predios"]
        .as_array()
        .unwrap()
        .iter()
        .filter(|p| p["rol"] == "resultado")
        .collect();
    assert_eq!(nuevos.len(), 2, "{d}");
    for p in &nuevos {
        let clave = p["clave"].as_str().unwrap();
        assert!(catastro_core::ClaveCatastral::nueva(clave).is_ok(), "{clave}");
        assert_eq!(p["estado"], "activo");
    }
    assert_ne!(nuevos[0]["clave"], nuevos[1]["clave"]);
    // RF-EDI-05: el lote menor es el primero en espiral horaria desde el noroeste de la manzana.
    let espiral: bool = sqlx::query_scalar(
        "SELECT array_agg(p.lote ORDER BY CASE WHEN a >= 315 THEN a - 360 ELSE a END) = array_agg(p.lote ORDER BY p.lote)
           FROM tramites.ot_predio op JOIN cartografia.predio p USING (predio_id)
           JOIN cartografia.manzana z USING (manzana_id),
           LATERAL degrees(ST_Azimuth(ST_Centroid(ST_Transform(z.geom, 32615)), ST_Centroid(ST_Transform(p.geom, 32615)))) a
          WHERE op.ot_id = $1 AND op.rol = 'resultado'",
    )
    .bind(id)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert!(espiral, "lotes en espiral horaria");
    let (madre_estado, duenos_nuevos): (String, i64) = sqlx::query_as(
        "SELECT (SELECT estado::text FROM cartografia.predio WHERE uuid_publico = $1),
                (SELECT count(*) FROM padron.propietario_predio pp JOIN tramites.ot_predio op USING (predio_id)
                  WHERE op.ot_id = $2 AND op.rol = 'resultado' AND pp.persona_id = $3 AND upper_inf(pp.vigencia))",
    )
    .bind(madre)
    .bind(id)
    .bind(ciu.persona_id)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert_eq!((madre_estado.as_str(), duenos_nuevos), ("baja", 2));
    let (_, t) = pedir(&app, "GET", &format!("/api/v1/tramites/{folio}"), Some(&cc), None).await;
    assert_eq!(t["estado"], "emitido", "{t}");
}

#[tokio::test]
async fn rf_mov_05_baja_sin_adeudo_y_sin_trazo() {
    let dueno = comun::dueno_con_datos().await;
    let app = comun::app().await;
    let (ciu, cc) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (ven_u, ven) = comun::sesion_de_rol(&dueno, Rol::Ventanilla).await;
    let (_, dir) = comun::sesion_de_rol(&dueno, Rol::Director).await;
    let (id, uuid) = comun::predio_de_prueba(&dueno, Some(ciu.persona_id)).await;
    comun::asignar_clave(&dueno, id).await;
    let pedir_baja = async || {
        pedir(
            &app,
            "POST",
            "/api/v1/tramites/movimiento",
            Some(&cc),
            Some(json!({"tipo": "baja", "predios": [uuid]})),
        )
        .await
    };

    sqlx::query("INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado) VALUES ($1, 2026, 1, 300, 0)")
        .bind(id)
        .execute(&dueno)
        .await
        .unwrap();
    let (e, p) = pedir_baja().await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "{p}");
    assert!(p.to_string().contains("predial pendiente"), "{p}");
    sqlx::query("UPDATE padron.historial_predial SET pagado = 300 WHERE predio_id = $1")
        .bind(id)
        .execute(&dueno)
        .await
        .unwrap();
    let (e, t) = pedir_baja().await;
    assert_eq!(e, StatusCode::CREATED, "{t}");
    let folio = t["folio"].as_str().unwrap().to_owned();
    expediente_aprobado(&app, &cc, &ven, &t).await;

    // Sin trazo: la OT nace por autorizar y ventanilla (quien la abrió) no la autoriza.
    let ot: (i64, String, i64) = sqlx::query_as(
        "SELECT o.ot_id, o.estado::text, o.abierta_por FROM tramites.orden_trabajo o
           JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = $1",
    )
    .bind(&folio)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert_eq!((ot.1.as_str(), ot.2), ("por_autorizar", ven_u.usuario_id));
    let ruta = format!("/api/v1/ordenes-trabajo/{}/autorizar", ot.0);
    let (e, d) = pedir(&app, "POST", &ruta, Some(&dir), None).await;
    assert_eq!(e, StatusCode::OK, "{d}");
    assert_eq!(d["estado"], "cerrada", "{d}");

    // Nada se borra: el predio queda en baja, la propiedad cerrada y la ficha con su causa.
    let (estado, vigentes, fichas): (String, i64, i64) = sqlx::query_as(
        "SELECT p.estado::text,
                (SELECT count(*) FROM padron.propietario_predio pp WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia)),
                (SELECT count(*) FROM tramites.ficha_catastral f WHERE f.predio_id = p.predio_id AND f.causa LIKE 'Baja de predio%')
           FROM cartografia.predio p WHERE p.predio_id = $1",
    )
    .bind(id)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert_eq!((estado.as_str(), vigentes, fichas), ("baja", 0, 1));
    let (_, t) = pedir(&app, "GET", &format!("/api/v1/tramites/{folio}"), Some(&cc), None).await;
    assert_eq!(t["estado"], "emitido", "{t}");
}
