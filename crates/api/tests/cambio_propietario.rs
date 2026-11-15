//! RF-MOV-02: cambio de propietario. El comprador lo pide con la clave, ventanilla aprueba el
//! expediente, el propietario puede oponerse en su plazo y el Director resuelve y autoriza.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::http::StatusCode;
use catastro_core::Rol;
use comun::pedir;
use serde_json::{Value, json};
use sqlx::PgPool;

struct Caso {
    predio: i64,
    folio: String,
    ot: i64,
    vendedor: (i64, String),
    comprador: (i64, String),
}

/// Predio con clave del vendedor; el comprador pide el cambio y ventanilla aprueba.
async fn caso(app: &axum::Router, dueno: &PgPool, ven: &str) -> Caso {
    let (v, vc) = comun::sesion_de_rol(dueno, Rol::Ciudadano).await;
    let (c, cc) = comun::sesion_de_rol(dueno, Rol::Ciudadano).await;
    let (predio, _) = comun::predio_de_prueba(dueno, Some(v.persona_id)).await;
    comun::asignar_clave(dueno, predio).await;
    let clave: String = sqlx::query_scalar("SELECT clave_catastral::text FROM cartografia.predio WHERE predio_id = $1")
        .bind(predio)
        .fetch_one(dueno)
        .await
        .unwrap();
    let pedir_cambio = async |cookie: &str, clave: &str| {
        pedir(
            app,
            "POST",
            "/api/v1/tramites/cambio-propietario",
            Some(cookie),
            Some(json!({"clave": clave})),
        )
        .await
    };

    let (e, p) = pedir_cambio(&cc, "123").await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "{p}");
    let (e, p) = pedir_cambio(&vc, &clave).await;
    assert_eq!(e, StatusCode::CONFLICT, "{p}");
    assert!(p.to_string().contains("Ya eres propietario"), "{p}");
    let (e, t) = pedir_cambio(&cc, &clave).await;
    assert_eq!(e, StatusCode::CREATED, "{t}");
    let (e, p) = pedir_cambio(&cc, &clave).await;
    assert_eq!(e, StatusCode::CONFLICT, "movimiento en curso: {p}");
    let claves: Vec<&str> = t["requisitos"]
        .as_array()
        .unwrap()
        .iter()
        .map(|r| r["clave"].as_str().unwrap())
        .collect();
    assert!(claves.contains(&"INE") && claves.contains(&"ESCRITURA"), "{t}");

    let folio = t["folio"].as_str().unwrap().to_owned();
    comun::expediente_aprobado(app, &cc, ven, &t).await;
    let ot: i64 = sqlx::query_scalar(
        "SELECT o.ot_id FROM tramites.orden_trabajo o JOIN tramites.tramite t USING (tramite_id)
          WHERE t.folio = $1 AND o.estado = 'por_autorizar'",
    )
    .bind(&folio)
    .fetch_one(dueno)
    .await
    .unwrap();
    Caso {
        predio,
        folio,
        ot,
        vendedor: (v.persona_id, vc),
        comprador: (c.persona_id, cc),
    }
}

async fn predio(dueno: &PgPool, id: i64) -> (String, Vec<i64>) {
    sqlx::query_as(
        "SELECT p.estado::text,
                ARRAY(SELECT pp.persona_id FROM padron.propietario_predio pp WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia))
           FROM cartografia.predio p WHERE p.predio_id = $1",
    )
    .bind(id)
    .fetch_one(dueno)
    .await
    .unwrap()
}

#[tokio::test]
async fn rf_mov_02_cambio_de_propietario_con_oposicion() {
    let dueno = comun::dueno_con_datos().await;
    let app = comun::app().await;
    let (_, ven) = comun::sesion_de_rol(&dueno, Rol::Ventanilla).await;
    let (_, dir) = comun::sesion_de_rol(&dueno, Rol::Director).await;

    // --- A favor del comprador ---------------------------------------------------
    let k = caso(&app, &dueno, &ven).await;
    let ruta = |s: &str| format!("/api/v1/ordenes-trabajo/{}{s}", k.ot);
    let (_, d) = pedir(&app, "GET", &ruta(""), Some(&dir), None).await;
    assert_eq!(d["oposicion"]["plazo_vencido"], false, "{d}");
    let (e, p) = pedir(&app, "POST", &ruta("/autorizar"), Some(&dir), None).await;
    assert_eq!(e, StatusCode::CONFLICT, "dentro del plazo: {p}");

    let (e, l) = pedir(
        &app,
        "GET",
        "/api/v1/predios/mios/oposiciones",
        Some(&k.vendedor.1),
        None,
    )
    .await;
    assert_eq!(e, StatusCode::OK, "{l}");
    assert_eq!(
        (l[0]["folio"].as_str(), &l[0]["opuesta"]),
        (Some(k.folio.as_str()), &json!(false)),
        "{l}"
    );
    let (e, _) = oponer(&app, &k.folio, &k.vendedor.1, "no").await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
    let (e, _) = oponer(&app, &k.folio, &k.comprador.1, "Yo no soy el dueño pero me opongo").await;
    assert_eq!(e, StatusCode::NOT_FOUND, "solo el propietario vigente");
    let (e, p) = oponer(&app, &k.folio, &k.vendedor.1, "Nunca vendí este predio a nadie").await;
    assert_eq!(e, StatusCode::NO_CONTENT, "{p}");
    let (e, _) = oponer(&app, &k.folio, &k.vendedor.1, "Nunca vendí este predio a nadie").await;
    assert_eq!(e, StatusCode::CONFLICT, "una sola vez");
    assert_eq!(predio(&dueno, k.predio).await.0, "en_controversia");

    let (e, p) = pedir(&app, "POST", &ruta("/autorizar"), Some(&dir), None).await;
    assert_eq!(e, StatusCode::CONFLICT, "controversia sin resolver: {p}");
    let resolver =
        |a_favor: &'static str| json!({"a_favor": a_favor, "motivo": "La escritura está inscrita en el RPP"});
    let (e, _) = pedir(
        &app,
        "POST",
        &ruta("/controversia"),
        Some(&ven),
        Some(resolver("comprador")),
    )
    .await;
    assert_eq!(e, StatusCode::FORBIDDEN, "solo el Director");
    let (e, d) = pedir(
        &app,
        "POST",
        &ruta("/controversia"),
        Some(&dir),
        Some(resolver("comprador")),
    )
    .await;
    assert_eq!(e, StatusCode::OK, "{d}");
    assert_eq!(d["oposicion"]["a_favor"], "comprador", "{d}");
    assert_eq!(predio(&dueno, k.predio).await.0, "activo");
    let (e, d) = pedir(&app, "POST", &ruta("/autorizar"), Some(&dir), None).await;
    assert_eq!((e, &d["estado"]), (StatusCode::OK, &json!("cerrada")), "{d}");
    assert_eq!(predio(&dueno, k.predio).await, ("activo".into(), vec![k.comprador.0]));
    let historial: i64 = sqlx::query_scalar(
        "SELECT count(*) FROM padron.propietario_predio WHERE predio_id = $1 AND persona_id = $2 AND NOT upper_inf(vigencia)",
    )
    .bind(k.predio)
    .bind(k.vendedor.0)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert_eq!(historial, 1, "la propiedad anterior se cierra, no se borra");
    let (_, t) = pedir(
        &app,
        "GET",
        &format!("/api/v1/tramites/{}", k.folio),
        Some(&k.comprador.1),
        None,
    )
    .await;
    assert_eq!(t["estado"], "emitido", "{t}");

    // --- A favor del propietario: la orden se cancela y el trámite se rechaza ------
    let k = caso(&app, &dueno, &ven).await;
    let ruta = format!("/api/v1/ordenes-trabajo/{}/controversia", k.ot);
    let (e, _) = pedir(&app, "POST", &ruta, Some(&dir), Some(resolver("propietario"))).await;
    assert_eq!(e, StatusCode::CONFLICT, "no hay oposición");
    let (e, _) = oponer(&app, &k.folio, &k.vendedor.1, "La firma de la escritura es falsa").await;
    assert_eq!(e, StatusCode::NO_CONTENT);
    let (e, d) = pedir(&app, "POST", &ruta, Some(&dir), Some(resolver("propietario"))).await;
    assert_eq!((e, &d["estado"]), (StatusCode::OK, &json!("cancelada")), "{d}");
    assert_eq!(predio(&dueno, k.predio).await, ("activo".into(), vec![k.vendedor.0]));
    let (_, t) = pedir(
        &app,
        "GET",
        &format!("/api/v1/tramites/{}", k.folio),
        Some(&k.comprador.1),
        None,
    )
    .await;
    assert_eq!(t["estado"], "rechazado", "{t}");

    // --- Sin oposición: vencido el plazo se autoriza y ya no hay oposición posible --
    let k = caso(&app, &dueno, &ven).await;
    sqlx::query(
        "UPDATE tramites.oposicion SET plazo = current_date - 1
          WHERE tramite_id = (SELECT tramite_id FROM tramites.tramite WHERE folio = $1)",
    )
    .bind(&k.folio)
    .execute(&dueno)
    .await
    .unwrap();
    let (e, p) = oponer(&app, &k.folio, &k.vendedor.1, "Llegué tarde pero me opongo").await;
    assert_eq!(e, StatusCode::CONFLICT, "{p}");
    let (e, d) = pedir(
        &app,
        "POST",
        &format!("/api/v1/ordenes-trabajo/{}/autorizar", k.ot),
        Some(&dir),
        None,
    )
    .await;
    assert_eq!((e, &d["estado"]), (StatusCode::OK, &json!("cerrada")), "{d}");
    assert_eq!(predio(&dueno, k.predio).await.1, vec![k.comprador.0]);
}

async fn oponer(app: &axum::Router, folio: &str, cookie: &str, motivo: &str) -> (StatusCode, Value) {
    let ruta = format!("/api/v1/tramites/{folio}/oposicion");
    pedir(app, "POST", &ruta, Some(cookie), Some(json!({"motivo": motivo}))).await
}
