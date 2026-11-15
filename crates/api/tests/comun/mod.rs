//! Utilidades de prueba: pools y usuarios ficticios únicos por corrida.
#![allow(dead_code, clippy::unwrap_used, clippy::expect_used)]

use catastro_core::Rol;
use sqlx::PgPool;
use uuid::Uuid;

pub async fn pool_app() -> PgPool {
    dotenvy::dotenv().ok();
    PgPool::connect(&std::env::var("DATABASE_URL").expect("DATABASE_URL"))
        .await
        .expect("PostGIS arriba")
}

pub const TOTP_LLAVE: &str = "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f";

pub fn totp() -> catastro_api::infra::totp::Totp {
    catastro_api::infra::totp::Totp::desde_hex(TOTP_LLAVE).unwrap()
}

/// Basic Auth del webhook de Openpay en pruebas.
pub const WEBHOOK_USUARIO: &str = "openpay";
pub const WEBHOOK_CONTRASENA: &str = "secreto-de-prueba";

pub async fn estado() -> catastro_api::app::AppState {
    catastro_api::app::AppState {
        pool: pool_app().await,
        pool_publico: PgPool::connect(&std::env::var("DATABASE_URL_PUBLICO").expect("DATABASE_URL_PUBLICO"))
            .await
            .expect("PostGIS arriba"),
        url_publica: "http://localhost:5173".into(),
        totp: totp(),
        webhook_openpay: catastro_api::config::CredencialesWebhook::nuevas(
            WEBHOOK_USUARIO.into(),
            WEBHOOK_CONTRASENA.into(),
        ),
        archivos: catastro_api::infra::archivos::Archivos::memoria(),
        pasarela: catastro_api::infra::openpay::Pasarela::Falsa(std::sync::Arc::default()),
    }
}

/// Router completo (capas y rutas) sin auditoría.
pub async fn app() -> axum::Router {
    app_con(estado().await)
}

/// Igual que `app`, con un estado armado por la prueba (p. ej. su propia pasarela falsa).
pub fn app_con(estado: catastro_api::app::AppState) -> axum::Router {
    let config = catastro_api::config::Config {
        direccion: "127.0.0.1:0".parse().unwrap(),
        database_url: String::new(),
        database_url_publico: String::new(),
        origenes_cors: vec![],
        url_publica: "http://localhost:5173".into(),
        resend_api_key: None,
        correo_remitente: "Catastro <no@x.mx>".into(),
        webhook_openpay: None,
    };
    catastro_api::app::construir(estado, std::sync::Arc::default(), &config)
}

/// POST JSON y regresa (estado, cuerpo).
pub async fn post(
    app: &axum::Router,
    ruta: &str,
    cuerpo: serde_json::Value,
) -> (axum::http::StatusCode, serde_json::Value) {
    let req = axum::http::Request::post(ruta)
        .header("content-type", "application/json")
        .body(axum::body::Body::from(cuerpo.to_string()))
        .unwrap();
    pedir_req(app, req).await
}

/// Cualquier petición; regresa (estado, cuerpo JSON o `Null`).
pub async fn pedir_req(
    app: &axum::Router,
    req: axum::http::Request<axum::body::Body>,
) -> (axum::http::StatusCode, serde_json::Value) {
    use http_body_util::BodyExt;
    use tower::ServiceExt;
    let r = app.clone().oneshot(req).await.unwrap();
    let estado = r.status();
    let bytes = r.into_body().collect().await.unwrap().to_bytes();
    (
        estado,
        serde_json::from_slice(&bytes).unwrap_or(serde_json::Value::Null),
    )
}

/// Usuario del rol dado con sesión vigente y segundo factor. Regresa el encabezado `Cookie`.
pub async fn sesion_de_rol(dueno: &PgPool, rol: Rol) -> (UsuarioPrueba, String) {
    let u = crear_usuario(dueno, rol, "x").await;
    let id: Uuid = sqlx::query_scalar(
        "INSERT INTO seguridad.sesion (usuario_id, expira, mfa_en) VALUES ($1, now() + interval '1 hour', now())
         RETURNING sesion_id",
    )
    .bind(u.usuario_id)
    .fetch_one(dueno)
    .await
    .unwrap();
    (u, format!("{}={id}", catastro_api::sesion::COOKIE))
}

/// Dueño de las tablas: solo para preparar datos (no le aplica RLS).
pub async fn pool_dueno() -> PgPool {
    dotenvy::dotenv().ok();
    PgPool::connect(&std::env::var("DATABASE_URL_MIGRACIONES").expect("DATABASE_URL_MIGRACIONES"))
        .await
        .expect("PostGIS arriba")
}

/// CURP válida (con dígito verificador) y prácticamente única por corrida.
pub fn curp_unica() -> String {
    let b = Uuid::now_v7().into_bytes();
    let l = |i: usize| char::from(b'A' + b[i] % 26);
    let (aa, mm, dd) = (b[10] % 100, 1 + b[11] % 12, 1 + b[12] % 28);
    let base = format!(
        "{}A{}{}{aa:02}{mm:02}{dd:02}HVZ{}{}{}0",
        l(15),
        l(14),
        l(13),
        l(9),
        l(8),
        l(7)
    );
    catastro_core::Curp::completar(&base)
        .expect("CURP sintética")
        .as_str()
        .to_owned()
}

pub struct UsuarioPrueba {
    pub usuario_id: i64,
    pub persona_id: i64,
    pub correo: String,
}

/// Persona física + usuario verificado con el rol dado. `password_hash` lo pone quien llama.
pub async fn crear_usuario(dueno: &PgPool, rol: Rol, password_hash: &str) -> UsuarioPrueba {
    let correo = format!("{}@prueba.mx", Uuid::now_v7().simple());
    let persona_id: i64 = sqlx::query_scalar(
        "INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, curp)
         VALUES ('fisica', 'PRUEBA', 'FICTICIA', $1) RETURNING persona_id",
    )
    .bind(curp_unica())
    .fetch_one(dueno)
    .await
    .unwrap();
    let usuario_id: i64 = sqlx::query_scalar(
        "INSERT INTO seguridad.usuario (persona_id, rol_id, correo, correo_verificado_en, celular, password_hash, estado)
         SELECT $1, rol_id, $2, now(), '+522291234567', $3, 'verificada' FROM seguridad.rol WHERE clave = $4
         RETURNING usuario_id",
    )
    .bind(persona_id)
    .bind(&correo)
    .bind(password_hash)
    .bind(rol.as_str())
    .fetch_one(dueno)
    .await
    .unwrap();
    UsuarioPrueba {
        usuario_id,
        persona_id,
        correo,
    }
}

/// Sesión vigente creada directo en la base. `con_mfa` = segundo factor ya confirmado
/// (el personal lo necesita para operar). Regresa el encabezado `cookie`.
pub async fn sesion(dueno: &PgPool, usuario_id: i64, con_mfa: bool) -> String {
    let id: Uuid = sqlx::query_scalar(
        "INSERT INTO seguridad.sesion (usuario_id, expira, mfa_en)
         VALUES ($1, now() + interval '1 hour', CASE WHEN $2 THEN now() END) RETURNING sesion_id",
    )
    .bind(usuario_id)
    .bind(con_mfa)
    .fetch_one(dueno)
    .await
    .unwrap();
    format!("{}={id}", catastro_api::sesion::COOKIE)
}

/// Petición con cookie (opcional) y cuerpo JSON; regresa (estado, cuerpo).
pub async fn pedir(
    app: &axum::Router,
    metodo: &str,
    ruta: &str,
    cookie: Option<&str>,
    cuerpo: Option<serde_json::Value>,
) -> (axum::http::StatusCode, serde_json::Value) {
    use http_body_util::BodyExt;
    use tower::ServiceExt;
    let mut req = axum::http::Request::builder().method(metodo).uri(ruta);
    if let Some(c) = cookie {
        req = req.header("cookie", c);
    }
    let req = match cuerpo {
        Some(c) => req
            .header("content-type", "application/json")
            .body(axum::body::Body::from(c.to_string())),
        None => req.body(axum::body::Body::empty()),
    }
    .unwrap();
    let r = app.clone().oneshot(req).await.unwrap();
    let estado = r.status();
    let bytes = r.into_body().collect().await.unwrap().to_bytes();
    (
        estado,
        serde_json::from_slice(&bytes).unwrap_or(serde_json::Value::Null),
    )
}

/// Dueño con los datos sintéticos cargados (idempotente).
pub async fn dueno_con_datos() -> PgPool {
    let dueno = pool_dueno().await;
    catastro_datagen::asegurar(&dueno, &catastro_datagen::Opciones::default())
        .await
        .unwrap();
    dueno
}

/// Predio de prueba de 8×8 m en la franja libre del suroeste del municipio, a 1 km del borde (el
/// rectángulo del municipio queda girado en UTM: con menos margen la esquina cae fuera)
/// (la posición sale del id: nunca se traslapan entre sí ni con los generados).
pub async fn predio_de_prueba(dueno: &PgPool, dueno_de: Option<i64>) -> (i64, Uuid) {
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
           FROM (SELECT ST_XMin(b) + 1000 + ($1 % 200) * 10 AS x, ST_YMin(b) + 1000 + (($1 / 200) % 200) * 10 AS y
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

/// Le da al predio de prueba una clave única y válida (localidad 0099: fuera de las
/// generadas, que revisa datagen) y lo activa.
pub async fn asignar_clave(dueno: &PgPool, predio_id: i64) {
    let (manzana, lote) = (
        format!("{:03}", predio_id / 1000 % 1000),
        format!("{:03}", predio_id % 1000),
    );
    let clave = catastro_core::ClaveCatastral::componer(&catastro_core::valores::PartesClave {
        zona: "01".into(),
        municipio: "040".into(),
        localidad: "0099".into(),
        region: "99".into(),
        manzana: manzana.clone(),
        lote: lote.clone(),
        nivel: "00".into(),
        departamento: "00".into(),
    })
    .unwrap();
    sqlx::query(
        "UPDATE cartografia.predio
            SET zona = '01', localidad = '0099', region = '99', manzana = $2, lote = $3,
                digito_verificador = right($4, 1), estado = 'activo'
          WHERE predio_id = $1",
    )
    .bind(predio_id)
    .bind(manzana)
    .bind(lote)
    .bind(clave.as_str())
    .execute(dueno)
    .await
    .unwrap();
}

const PDF: &[u8] = b"%PDF-1.4\n% prueba\n";

/// Sube todos los requisitos obligatorios y ventanilla los aprueba; devuelve el trámite.
pub async fn expediente_aprobado(
    app: &axum::Router,
    ciudadano: &str,
    ventanilla: &str,
    t: &serde_json::Value,
) -> serde_json::Value {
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
        let req = axum::http::Request::post(format!("/api/v1/tramites/{folio}/documentos"))
            .header("cookie", ciudadano)
            .header("content-type", format!("multipart/form-data; boundary={limite}"))
            .body(axum::body::Body::from(cuerpo))
            .unwrap();
        let (e, r) = pedir_req(app, req).await;
        assert_eq!(e, axum::http::StatusCode::OK, "{r}");
        t = r;
    }
    for r in t["requisitos"].as_array().unwrap().clone() {
        let Some(id) = r["documento"]["id"].as_i64() else {
            continue;
        };
        let ruta = format!("/api/v1/tramites/{folio}/documentos/{id}/revision");
        let (e, r) = pedir(
            app,
            "POST",
            &ruta,
            Some(ventanilla),
            Some(serde_json::json!({"aprobar": true})),
        )
        .await;
        assert_eq!(e, axum::http::StatusCode::OK, "{r}");
        t = r;
    }
    // Movimientos pasan a autorización; cédula y no adeudo, a pago.
    assert!(
        matches!(t["estado"].as_str(), Some("por_autorizar" | "por_pagar")),
        "{t}"
    );
    t
}
