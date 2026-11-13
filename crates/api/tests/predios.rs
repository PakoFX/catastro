//! Fase 4 · listo cuando: el ciudadano ve solo sus predios (lista, ficha y
//! teselas), el personal busca en todo el padrón y la vinculación pide CURP/RFC + folio.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::Router;
use axum::body::Body;
use axum::http::{HeaderMap, Request, StatusCode};
use catastro_api::sesion::COOKIE;
use catastro_core::Rol;
use http_body_util::BodyExt;
use serde_json::{Value, json};
use sqlx::PgPool;
use tower::ServiceExt;
use uuid::Uuid;

struct Respuesta {
    estado: StatusCode,
    cabeceras: HeaderMap,
    cuerpo: Vec<u8>,
}

impl Respuesta {
    fn json(&self) -> Value {
        serde_json::from_slice(&self.cuerpo).unwrap_or(Value::Null)
    }
}

async fn pedir(app: &Router, metodo: &str, ruta: &str, sesion: Option<Uuid>, cuerpo: Option<Value>) -> Respuesta {
    pedir_con(app, metodo, ruta, sesion, cuerpo, None).await
}

async fn pedir_con(
    app: &Router,
    metodo: &str,
    ruta: &str,
    sesion: Option<Uuid>,
    cuerpo: Option<Value>,
    etag: Option<&str>,
) -> Respuesta {
    let mut req = Request::builder().method(metodo).uri(ruta);
    if let Some(id) = sesion {
        req = req.header("cookie", format!("{COOKIE}={id}"));
    }
    if let Some(e) = etag {
        req = req.header("if-none-match", e);
    }
    let body = match cuerpo {
        Some(c) => {
            req = req.header("content-type", "application/json");
            Body::from(c.to_string())
        }
        None => Body::empty(),
    };
    let r = app.clone().oneshot(req.body(body).unwrap()).await.unwrap();
    Respuesta {
        estado: r.status(),
        cabeceras: r.headers().clone(),
        cuerpo: r.into_body().collect().await.unwrap().to_bytes().to_vec(),
    }
}

/// Dueño con los datos sintéticos cargados (idempotente).
async fn dueno() -> PgPool {
    let dueno = comun::pool_dueno().await;
    catastro_datagen::asegurar(&dueno, &catastro_datagen::Opciones::default())
        .await
        .unwrap();
    dueno
}

/// Usuario con sesión vigente y segundo factor.
async fn con_sesion(dueno: &PgPool, rol: Rol) -> (comun::UsuarioPrueba, Uuid) {
    let u = comun::crear_usuario(dueno, rol, "x").await;
    let s = sqlx::query_scalar(
        "INSERT INTO seguridad.sesion (usuario_id, expira, mfa_en) VALUES ($1, now() + interval '1 hour', now())
         RETURNING sesion_id",
    )
    .bind(u.usuario_id)
    .fetch_one(dueno)
    .await
    .unwrap();
    (u, s)
}

/// Predio de prueba de 8×8 m en la franja libre del suroeste del municipio
/// (la posición sale del id: nunca se traslapan entre sí ni con los generados).
async fn predio_de_prueba(dueno: &PgPool, dueno_de: Option<i64>) -> (i64, Uuid) {
    let (id, uuid): (i64, Uuid) = sqlx::query_as(
        "INSERT INTO cartografia.predio (tipo_predio, superficie_m2) VALUES ('urbano', 64)
         RETURNING predio_id, uuid_publico",
    )
    .fetch_one(dueno)
    .await
    .unwrap();
    sqlx::query(
        "UPDATE cartografia.predio p
            SET geom = ST_Multi(ST_Transform(ST_MakeEnvelope(o.x, o.y, o.x + 8, o.y + 8, 32615), 4326))
           FROM (SELECT ST_XMin(b) + 100 + ($1 % 200) * 10 AS x, ST_YMin(b) + 100 + (($1 / 200) % 200) * 10 AS y
                   FROM (SELECT ST_Transform(geom, 32615) AS b FROM cartografia.municipio
                          WHERE municipio_id = '040') m) o
          WHERE p.predio_id = $1",
    )
    .bind(id)
    .execute(dueno)
    .await
    .unwrap();
    if let Some(persona) = dueno_de {
        sqlx::query(
            "INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje)
             VALUES ($1, $2, 'propietario', 100)",
        )
        .bind(persona)
        .bind(id)
        .execute(dueno)
        .await
        .unwrap();
    }
    (id, uuid)
}

/// Tesela XYZ que contiene el centroide del predio.
async fn tesela_de(dueno: &PgPool, predio: i64, z: u32) -> String {
    let (lon, lat): (f64, f64) = sqlx::query_as(
        "SELECT ST_X(c), ST_Y(c) FROM (SELECT ST_Centroid(geom) c FROM cartografia.predio WHERE predio_id = $1) t",
    )
    .bind(predio)
    .fetch_one(dueno)
    .await
    .unwrap();
    let n = f64::from(1u32 << z);
    let x = ((lon + 180.0) / 360.0 * n).floor();
    let r = lat.to_radians();
    let y = ((1.0 - (r.tan() + 1.0 / r.cos()).ln() / std::f64::consts::PI) / 2.0 * n).floor();
    format!("/api/v1/tiles/predios/{z}/{x}/{y}.mvt")
}

fn contiene(bytes: &[u8], uuid: Uuid) -> bool {
    let aguja = uuid.to_string();
    bytes.windows(aguja.len()).any(|w| w == aguja.as_bytes())
}

/// RF-VIN-03 / RF-MAP-03: el ciudadano solo ve lo suyo; lo ajeno es 404.
#[tokio::test]
async fn rf_vin_03_ciudadano_ve_solo_sus_predios() {
    let dueno = dueno().await;
    let app = comun::app().await;
    let (a, sa) = con_sesion(&dueno, Rol::Ciudadano).await;
    let (b, _) = con_sesion(&dueno, Rol::Ciudadano).await;
    let (_, pa) = predio_de_prueba(&dueno, Some(a.persona_id)).await;
    let (_, pb) = predio_de_prueba(&dueno, Some(b.persona_id)).await;

    let r = pedir(&app, "GET", "/api/v1/predios/mios", Some(sa), None).await;
    assert_eq!(r.estado, StatusCode::OK);
    let uuids: Vec<String> = r
        .json()
        .as_array()
        .unwrap()
        .iter()
        .map(|p| p["uuid"].as_str().unwrap().to_owned())
        .collect();
    assert_eq!(uuids, vec![pa.to_string()]);

    let ficha = pedir(&app, "GET", &format!("/api/v1/predios/{pa}"), Some(sa), None).await;
    assert_eq!(ficha.estado, StatusCode::OK);
    assert_eq!(ficha.json()["superficie_m2"], "64.00");
    assert_eq!(ficha.json()["superficie_calc_m2"], "64.00");
    let ajena = pedir(&app, "GET", &format!("/api/v1/predios/{pb}"), Some(sa), None).await;
    assert_eq!(ajena.estado, StatusCode::NOT_FOUND);
    assert_eq!(ajena.cabeceras["content-type"], "application/problem+json");

    let geo = pedir(&app, "GET", &format!("/api/v1/predios/{pa}/geometria"), Some(sa), None).await;
    assert_eq!(
        (geo.estado, geo.json()["type"].clone()),
        (StatusCode::OK, json!("Feature"))
    );
    assert_eq!(geo.json()["geometry"]["type"], "MultiPolygon");
    let geo_ajena = pedir(&app, "GET", &format!("/api/v1/predios/{pb}/geometria"), Some(sa), None).await;
    assert_eq!(geo_ajena.estado, StatusCode::NOT_FOUND);
    let todas = pedir(&app, "GET", "/api/v1/predios/mios/geometria", Some(sa), None).await;
    assert_eq!(todas.json()["features"].as_array().unwrap().len(), 1);
    assert_eq!(todas.json()["bbox"].as_array().unwrap().len(), 4);

    let buscar = pedir(&app, "GET", "/api/v1/predios", Some(sa), None).await;
    assert_eq!(buscar.estado, StatusCode::FORBIDDEN, "la búsqueda es del personal");
    let sin = pedir(&app, "GET", "/api/v1/predios/mios", None, None).await;
    assert_eq!(sin.estado, StatusCode::UNAUTHORIZED);
    let basura = pedir(&app, "GET", "/api/v1/predios/no-es-uuid", Some(sa), None).await;
    assert_eq!(basura.estado, StatusCode::NOT_FOUND);
}

/// RF-MAP-03: la tesela del ciudadano no trae predios ajenos; la del personal sí.
#[tokio::test]
async fn rf_map_03_tesela_filtrada_por_rol_con_cache() {
    let dueno = dueno().await;
    let app = comun::app().await;
    let (a, sa) = con_sesion(&dueno, Rol::Ciudadano).await;
    let (b, sb) = con_sesion(&dueno, Rol::Ciudadano).await;
    let (_, sv) = con_sesion(&dueno, Rol::Ventanilla).await;
    let (ia, pa) = predio_de_prueba(&dueno, Some(a.persona_id)).await;
    let (ib, pb) = predio_de_prueba(&dueno, Some(b.persona_id)).await;
    // Predios contiguos: casi siempre en la misma tesela, a veces en la vecina.
    let (ruta, ruta_b) = (tesela_de(&dueno, ia, 17).await, tesela_de(&dueno, ib, 17).await);
    let ve = |cuerpo: &[u8], p| contiene(cuerpo, p);

    let ta = pedir(&app, "GET", &ruta, Some(sa), None).await;
    assert_eq!(ta.estado, StatusCode::OK);
    assert_eq!(ta.cabeceras["content-type"], "application/vnd.mapbox-vector-tile");
    assert_eq!(ta.cabeceras["cache-control"], "private, max-age=60");
    assert!(ve(&ta.cuerpo, pa));
    for (sesion, ajeno, tesela) in [(sa, pb, &ruta_b), (sb, pa, &ruta)] {
        let t = pedir(&app, "GET", tesela, Some(sesion), None).await;
        assert!(
            !ve(&t.cuerpo, ajeno),
            "un ciudadano no recibe predios ajenos en la tesela"
        );
    }
    let tb = pedir(&app, "GET", &ruta_b, Some(sb), None).await;
    assert!(ve(&tb.cuerpo, pb));
    let (va, vb) = (
        pedir(&app, "GET", &ruta, Some(sv), None).await,
        pedir(&app, "GET", &ruta_b, Some(sv), None).await,
    );
    assert!(ve(&va.cuerpo, pa) && ve(&vb.cuerpo, pb), "ventanilla ve todo");

    let etag = ta.cabeceras["etag"].to_str().unwrap().to_owned();
    let otra_vez = pedir_con(&app, "GET", &ruta, Some(sa), None, Some(&etag)).await;
    assert_eq!(otra_vez.estado, StatusCode::NOT_MODIFIED);
    assert!(otra_vez.cuerpo.is_empty());

    let lejos = pedir(&app, "GET", &tesela_de(&dueno, ia, 14).await, Some(sv), None).await;
    assert_eq!(lejos.estado, StatusCode::OK);
    assert!(lejos.cuerpo.is_empty(), "debajo de z15 no se dibujan predios");
    let mala = pedir(&app, "GET", "/api/v1/tiles/predios/2/9/0.mvt", Some(sv), None).await;
    assert_eq!(mala.estado, StatusCode::UNPROCESSABLE_ENTITY);
    let sin = pedir(&app, "GET", &ruta, None, None).await;
    assert_eq!(sin.estado, StatusCode::UNAUTHORIZED);
}

/// RF-MAP-04: búsqueda del personal paginada, por clave y por colonia.
#[tokio::test]
async fn rf_map_04_busqueda_paginada_del_personal() {
    let dueno = dueno().await;
    let app = comun::app().await;
    let (_, sv) = con_sesion(&dueno, Rol::Ventanilla).await;

    let p2 = pedir(&app, "GET", "/api/v1/predios?pagina=2&por_pagina=10", Some(sv), None).await;
    assert_eq!(p2.estado, StatusCode::OK);
    let j = p2.json();
    assert_eq!(j["elementos"].as_array().unwrap().len(), 10);
    assert!(j["total"].as_i64().unwrap() >= 5000);
    let p1 = pedir(&app, "GET", "/api/v1/predios?pagina=1&por_pagina=10", Some(sv), None).await;
    assert_ne!(p1.json()["elementos"][0]["uuid"], j["elementos"][0]["uuid"]);

    let clave = "0104000010100100100008";
    let por_clave = pedir(&app, "GET", &format!("/api/v1/predios?q={clave}"), Some(sv), None).await;
    assert_eq!(por_clave.json()["total"], 1);
    assert_eq!(por_clave.json()["elementos"][0]["clave"], clave);
    let prefijo = pedir(
        &app,
        "GET",
        "/api/v1/predios?q=01040000101001&por_pagina=100",
        Some(sv),
        None,
    )
    .await;
    assert_eq!(prefijo.json()["total"], 14, "manzana 001 de la región 01");

    let colonias = pedir(&app, "GET", "/api/v1/colonias", None, None).await;
    assert_eq!(colonias.estado, StatusCode::OK);
    let lista = colonias.json();
    assert!(lista.as_array().unwrap().len() >= 30);
    assert_eq!(lista[0]["bbox"].as_array().unwrap().len(), 4);
    let id = lista[0]["id"].as_i64().unwrap();
    let por_colonia = pedir(&app, "GET", &format!("/api/v1/predios?colonia={id}"), Some(sv), None).await;
    let total = por_colonia.json()["total"].as_i64().unwrap();
    assert!((1..1000).contains(&total), "{total}");
    let nombre = lista[0]["nombre"].as_str().unwrap().replace(' ', "%20");
    let por_nombre = pedir(&app, "GET", &format!("/api/v1/predios?q={nombre}"), Some(sv), None).await;
    assert!(por_nombre.json()["total"].as_i64().unwrap() >= total);

    let uuid = p2.json()["elementos"][0]["uuid"].as_str().unwrap().to_owned();
    let ficha = pedir(&app, "GET", &format!("/api/v1/predios/{uuid}"), Some(sv), None).await;
    assert_eq!(ficha.estado, StatusCode::OK);
    assert!(ficha.json()["titular"].is_string());
    assert!(ficha.json()["valor_suelo_m2"].is_string(), "dinero como texto");

    let mucho = pedir(&app, "GET", "/api/v1/predios?por_pagina=101", Some(sv), None).await;
    assert_eq!(mucho.estado, StatusCode::UNPROCESSABLE_ENTITY);
    let mal = pedir(&app, "GET", "/api/v1/predios?pagina=x", Some(sv), None).await;
    assert_eq!(mal.estado, StatusCode::UNPROCESSABLE_ENTITY);
    let (_, sc) = con_sesion(&dueno, Rol::Cajero).await;
    let caja = pedir(&app, "GET", "/api/v1/predios", Some(sc), None).await;
    assert_eq!(caja.estado, StatusCode::FORBIDDEN, "caja no ve predios");
}

/// La notaría ve los predios de sus instrumentos y nada más.
#[tokio::test]
async fn notaria_ve_predios_de_su_instrumento() {
    let dueno = dueno().await;
    let app = comun::app().await;
    let (n, sn) = con_sesion(&dueno, Rol::Notaria).await;
    let (dentro_id, dentro) = predio_de_prueba(&dueno, None).await;
    let (_, fuera) = predio_de_prueba(&dueno, None).await;
    let numero = i32::try_from(dentro_id).unwrap() + 1000;
    sqlx::query(
        "WITH n AS (INSERT INTO padron.notaria (numero, entidad, titular_id) VALUES ($1, 'Pruebas', $2)
                    RETURNING notaria_id),
              u AS (UPDATE seguridad.usuario SET notaria_id = (SELECT notaria_id FROM n) WHERE usuario_id = $3),
              i AS (INSERT INTO padron.instrumento_publico (notaria_id, numero, fecha)
                    SELECT notaria_id, '1', current_date FROM n RETURNING instrumento_id)
         INSERT INTO padron.instrumento_predio (instrumento_id, predio_id) SELECT instrumento_id, $4 FROM i",
    )
    .bind(numero)
    .bind(n.persona_id)
    .bind(n.usuario_id)
    .bind(dentro_id)
    .execute(&dueno)
    .await
    .unwrap();

    let mios = pedir(&app, "GET", "/api/v1/predios/mios", Some(sn), None).await;
    assert_eq!(mios.json().as_array().unwrap().len(), 1);
    assert_eq!(mios.json()[0]["uuid"], dentro.to_string());
    let si = pedir(&app, "GET", &format!("/api/v1/predios/{dentro}"), Some(sn), None).await;
    assert_eq!(si.estado, StatusCode::OK);
    let no = pedir(&app, "GET", &format!("/api/v1/predios/{fuera}"), Some(sn), None).await;
    assert_eq!(no.estado, StatusCode::NOT_FOUND);
}

/// Un predio generado con dueño persona física: (CURP, folio del último recibo, uuid).
async fn predio_vinculable(dueno: &PgPool, salto: i64) -> (String, String, String) {
    sqlx::query_as(
        "SELECT pe.curp::text, (SELECT h.folio_recibo FROM padron.historial_predial h
                                WHERE h.predio_id = p.predio_id AND h.folio_recibo IS NOT NULL
                                ORDER BY h.ejercicio DESC, h.periodo DESC LIMIT 1),
                p.uuid_publico::text
           FROM cartografia.predio p
           JOIN padron.propietario_predio pp ON pp.predio_id = p.predio_id AND upper_inf(pp.vigencia)
           JOIN padron.persona pe ON pe.persona_id = pp.persona_id AND pe.tipo_persona = 'fisica'
          WHERE p.localidad = '0001' AND pp.porcentaje = 100
          ORDER BY p.predio_id OFFSET $1 LIMIT 1",
    )
    .bind(salto)
    .fetch_one(dueno)
    .await
    .unwrap()
}

/// RF-VIN-01/02: vincular exige CURP/RFC del propietario + folio; 5 fallos bloquean.
#[tokio::test]
async fn rf_vin_02_vincular_con_curp_y_folio() {
    let dueno = dueno().await;
    let app = comun::app().await;
    let (_, sc) = con_sesion(&dueno, Rol::Ciudadano).await;
    let (curp, folio, uuid) = predio_vinculable(&dueno, 100).await;

    let mal = pedir(
        &app,
        "POST",
        "/api/v1/predios/vincular",
        Some(sc),
        Some(json!({"curp": curp, "folio_recibo": "TES-1999-0000000"})),
    )
    .await;
    assert_eq!(mal.estado, StatusCode::UNPROCESSABLE_ENTITY);
    assert!(mal.json()["campos"]["folio_recibo"].is_string());
    let antes = pedir(&app, "GET", &format!("/api/v1/predios/{uuid}"), Some(sc), None).await;
    assert_eq!(antes.estado, StatusCode::NOT_FOUND, "sin vincular no se ve");

    let cuerpo = json!({"curp": curp, "folio_recibo": folio});
    let ok = pedir(&app, "POST", "/api/v1/predios/vincular", Some(sc), Some(cuerpo.clone())).await;
    assert_eq!(ok.estado, StatusCode::OK, "{:?}", ok.json());
    assert_eq!(ok.json()["uuid"], uuid);
    let otra_vez = pedir(&app, "POST", "/api/v1/predios/vincular", Some(sc), Some(cuerpo)).await;
    assert_eq!(otra_vez.estado, StatusCode::OK, "repetir no duplica");
    let mios = pedir(&app, "GET", "/api/v1/predios/mios", Some(sc), None).await;
    assert_eq!(mios.json().as_array().unwrap().len(), 1);
    let ficha = pedir(&app, "GET", &format!("/api/v1/predios/{uuid}"), Some(sc), None).await;
    assert_eq!(ficha.estado, StatusCode::OK);

    let invalida = pedir(
        &app,
        "POST",
        "/api/v1/predios/vincular",
        Some(sc),
        Some(json!({"curp": "NO-ES-CURP", "folio_recibo": folio})),
    )
    .await;
    assert!(invalida.json()["campos"]["curp"].is_string());

    let (_, sv) = con_sesion(&dueno, Rol::Ventanilla).await;
    let personal = pedir(
        &app,
        "POST",
        "/api/v1/predios/vincular",
        Some(sv),
        Some(json!({"curp": curp, "folio_recibo": folio})),
    )
    .await;
    assert_eq!(personal.estado, StatusCode::FORBIDDEN);
}

/// RF-VIN-02: el folio es corto; 5 intentos fallidos en una hora bloquean (429).
#[tokio::test]
async fn rf_vin_02_bloqueo_tras_cinco_intentos() {
    let dueno = dueno().await;
    let app = comun::app().await;
    let (_, sc) = con_sesion(&dueno, Rol::Ciudadano).await;
    let (curp, folio, _) = predio_vinculable(&dueno, 200).await;
    for _ in 0..5 {
        let r = pedir(
            &app,
            "POST",
            "/api/v1/predios/vincular",
            Some(sc),
            Some(json!({"curp": curp, "folio_recibo": "TES-0000-0000001"})),
        )
        .await;
        assert_eq!(r.estado, StatusCode::UNPROCESSABLE_ENTITY);
    }
    let bloqueado = pedir(
        &app,
        "POST",
        "/api/v1/predios/vincular",
        Some(sc),
        Some(json!({"curp": curp, "folio_recibo": folio})),
    )
    .await;
    assert_eq!(bloqueado.estado, StatusCode::TOO_MANY_REQUESTS);
    assert_eq!(bloqueado.json()["type"], "demasiadas-solicitudes");
}
