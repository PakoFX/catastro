//! RF-ADM-01/02: backoffice de usuarios, roles, tarifas, catálogos, bitácora y panel.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::http::StatusCode;
use catastro_api::infra::argon::Argon;
use catastro_core::puertos::HashContrasenas;
use catastro_core::{Contrasena, Rol};
use chrono::{Duration, Utc};
use serde_json::{Value, json};
use sqlx::PgPool;
use uuid::Uuid;

use comun::{UsuarioPrueba, crear_usuario, pedir, sesion};

const CLAVE: &str = "una-contrasena-larga";

/// Administrador con sesión y segundo factor.
async fn adm(dueno: &PgPool) -> (UsuarioPrueba, String) {
    let u = crear_usuario(dueno, Rol::Administrador, "x").await;
    let c = sesion(dueno, u.usuario_id, true).await;
    (u, c)
}

async fn login(app: &axum::Router, correo: &str) -> StatusCode {
    pedir(
        app,
        "POST",
        "/api/v1/sesiones",
        None,
        Some(json!({ "correo": correo, "contrasena": CLAVE })),
    )
    .await
    .0
}

async fn get(app: &axum::Router, ruta: &str, cookie: &str) -> (StatusCode, Value) {
    pedir(app, "GET", ruta, Some(cookie), None).await
}

/// Lo que el trigger de la bitácora guarda tal cual (hashes, secretos) jamás sale por la API.
fn sin_secretos(cuerpo: &Value, secretos: &[&str]) {
    let texto = cuerpo.to_string();
    for s in secretos {
        assert!(!texto.contains(s), "se filtró {s}");
    }
}

/// RF-ADM-01: el ciudadano no entra a nada del backoffice; el personal sin TOTP tampoco.
#[tokio::test]
async fn rf_adm_01_ciudadano_recibe_403_en_cada_endpoint() {
    let app = comun::app().await;
    let dueno = comun::pool_dueno().await;
    let ciu = crear_usuario(&dueno, Rol::Ciudadano, "x").await;
    let cookie = sesion(&dueno, ciu.usuario_id, true).await;
    let id = ciu.usuario_id;
    let cuerpo_rol = json!({ "rol": "DIR" });
    let cuerpo_motivo = json!({ "motivo": "prueba de permisos" });
    let cuerpo_tarifa =
        json!({ "tipo_tramite": "cedula", "concepto": "x", "monto": "1.00", "vigente_desde": "2099-01-01" });
    let casos: Vec<(&str, String, Option<Value>)> = vec![
        ("GET", "/api/v1/usuarios".into(), None),
        ("GET", format!("/api/v1/usuarios/{id}"), None),
        ("PUT", format!("/api/v1/usuarios/{id}/rol"), Some(cuerpo_rol)),
        ("POST", format!("/api/v1/usuarios/{id}/bloquear"), Some(cuerpo_motivo)),
        ("POST", format!("/api/v1/usuarios/{id}/desbloquear"), None),
        ("DELETE", format!("/api/v1/usuarios/{id}/totp"), None),
        ("GET", "/api/v1/roles".into(), None),
        ("GET", "/api/v1/bitacora".into(), None),
        ("GET", "/api/v1/bitacora/entidades".into(), None),
        ("GET", "/api/v1/solicitudes".into(), None),
        ("GET", "/api/v1/tarifas".into(), None),
        ("POST", "/api/v1/tarifas".into(), Some(cuerpo_tarifa)),
        ("GET", "/api/v1/catalogos".into(), None),
        ("GET", "/api/v1/catalogos/tarifa".into(), None),
        ("GET", "/api/v1/panel/resumen".into(), None),
    ];
    for (metodo, ruta, cuerpo) in &casos {
        let (e, p) = pedir(&app, metodo, ruta, Some(&cookie), cuerpo.clone()).await;
        assert_eq!(e, StatusCode::FORBIDDEN, "{metodo} {ruta}");
        assert_eq!(p["type"], "prohibido");
        let (e, _) = pedir(&app, metodo, ruta, None, cuerpo.clone()).await;
        assert_eq!(e, StatusCode::UNAUTHORIZED, "{metodo} {ruta} sin sesión");
    }

    // Un administrador sin segundo factor en la sesión tampoco opera.
    let a = crear_usuario(&dueno, Rol::Administrador, "x").await;
    let sin_mfa = sesion(&dueno, a.usuario_id, false).await;
    assert_eq!(get(&app, "/api/v1/usuarios", &sin_mfa).await.0, StatusCode::FORBIDDEN);
    assert_eq!(
        get(&app, "/api/v1/panel/resumen", &sin_mfa).await.0,
        StatusCode::FORBIDDEN
    );

    // Ventanilla: personal sin permisos de administración.
    let v = crear_usuario(&dueno, Rol::Ventanilla, "x").await;
    let ven = sesion(&dueno, v.usuario_id, true).await;
    assert_eq!(get(&app, "/api/v1/bitacora", &ven).await.0, StatusCode::FORBIDDEN);
    let (e, panel) = get(&app, "/api/v1/panel/resumen", &ven).await;
    assert_eq!(e, StatusCode::OK);
    assert!(panel["usuarios"].is_null() && panel["solicitudes_24h"].is_null() && panel["bitacora_7_dias"].is_null());
}

/// RF-ADM-01: lista de usuarios con búsqueda, filtros y paginación estable, sin secretos.
#[tokio::test]
async fn rf_adm_01_lista_filtra_y_pagina_usuarios() {
    let app = comun::app().await;
    let dueno = comun::pool_dueno().await;
    let (_, cookie) = adm(&dueno).await;
    let marca = format!("MARCA{}", Uuid::now_v7().simple());
    let mut ids = vec![];
    for rol in [Rol::Ventanilla, Rol::Ventanilla, Rol::Cajero] {
        let u = crear_usuario(&dueno, rol, "hash-que-no-debe-salir").await;
        sqlx::query("UPDATE padron.persona SET nombres = $1 WHERE persona_id = $2")
            .bind(&marca)
            .bind(u.persona_id)
            .execute(&dueno)
            .await
            .unwrap();
        ids.push(u.usuario_id);
    }

    let (e, todos) = get(&app, &format!("/api/v1/usuarios?q={}", marca.to_lowercase()), &cookie).await;
    assert_eq!(e, StatusCode::OK);
    assert_eq!(todos["total"], 3);
    // Del más reciente al más antiguo.
    let orden: Vec<i64> = todos["elementos"]
        .as_array()
        .unwrap()
        .iter()
        .map(|u| u["id"].as_i64().unwrap())
        .collect();
    assert_eq!(orden, ids.iter().rev().copied().collect::<Vec<_>>());
    let primero = &todos["elementos"][0];
    assert_eq!(primero["rol"]["clave"], "CAJ");
    assert_eq!(primero["estado"], "activo");
    assert_eq!(primero["tiene_totp"], false);
    assert!(primero["nombre"].as_str().unwrap().starts_with(&marca));
    sin_secretos(&todos, &["hash-que-no-debe-salir", "password", "totp_secreto"]);

    let (_, p1) = get(&app, &format!("/api/v1/usuarios?q={marca}&por_pagina=2"), &cookie).await;
    let (_, p2) = get(
        &app,
        &format!("/api/v1/usuarios?q={marca}&por_pagina=2&pagina=2"),
        &cookie,
    )
    .await;
    assert_eq!(
        (p1["elementos"].as_array().unwrap().len(), p1["total"].as_i64()),
        (2, Some(3))
    );
    assert_eq!(p2["elementos"].as_array().unwrap().len(), 1);
    assert_eq!(p2["elementos"][0]["id"], ids[0]);

    let (_, ven) = get(&app, &format!("/api/v1/usuarios?q={marca}&rol=VEN"), &cookie).await;
    assert_eq!(ven["total"], 2);
    let (_, bloq) = get(&app, &format!("/api/v1/usuarios?q={marca}&estado=bloqueado"), &cookie).await;
    assert_eq!(bloq["total"], 0);

    let (e, err) = get(&app, "/api/v1/usuarios?rol=X1&estado=raro&por_pagina=500", &cookie).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
    assert!(err["campos"]["rol"].is_string() && err["campos"]["estado"].is_string());
    assert!(err["campos"]["por_pagina"].is_string());
    assert_eq!(
        get(&app, "/api/v1/usuarios?pagina=abc", &cookie).await.0,
        StatusCode::UNPROCESSABLE_ENTITY
    );

    let (e, detalle) = get(&app, &format!("/api/v1/usuarios/{}", ids[0]), &cookie).await;
    assert_eq!(e, StatusCode::OK);
    assert_eq!(detalle["usuario"]["rol"]["clave"], "VEN");
    assert!(
        detalle["permisos"]
            .as_array()
            .unwrap()
            .contains(&json!("documento:revisar:todos"))
    );
    sin_secretos(&detalle, &["hash-que-no-debe-salir"]);
    assert_eq!(
        get(&app, "/api/v1/usuarios/999999999", &cookie).await.0,
        StatusCode::NOT_FOUND
    );

    let (e, roles) = get(&app, "/api/v1/roles", &cookie).await;
    assert_eq!(e, StatusCode::OK);
    // Los 8 de sistema; otra prueba en paralelo puede tener uno creado.
    let sistema = roles["elementos"]
        .as_array()
        .unwrap()
        .iter()
        .filter(|r| r["sistema"] == true)
        .count();
    assert_eq!(sistema, 8);
    let adm_rol = roles["elementos"]
        .as_array()
        .unwrap()
        .iter()
        .find(|r| r["clave"] == "ADM")
        .unwrap();
    assert!(adm_rol["usuarios"].as_i64().unwrap() >= 1);
    assert!(
        adm_rol["permisos"]
            .as_array()
            .unwrap()
            .iter()
            .all(|p| !p["permiso"].as_str().unwrap().starts_with("tramite:"))
    );
}

/// RF-ADM-01: cambiar el rol cierra las sesiones de la cuenta; nadie se cambia el suyo.
#[tokio::test]
async fn rf_adm_01_cambio_de_rol_revoca_sesiones() {
    let app = comun::app().await;
    let dueno = comun::pool_dueno().await;
    let (yo, cookie) = adm(&dueno).await;
    let otro = crear_usuario(&dueno, Rol::Ventanilla, "x").await;
    let su_sesion = sesion(&dueno, otro.usuario_id, true).await;
    assert_eq!(get(&app, "/api/v1/sesiones/actual", &su_sesion).await.0, StatusCode::OK);

    let ruta = format!("/api/v1/usuarios/{}/rol", otro.usuario_id);
    let (e, _) = pedir(&app, "PUT", &ruta, Some(&cookie), Some(json!({ "rol": "DIR" }))).await;
    assert_eq!(e, StatusCode::NO_CONTENT);
    assert_eq!(
        get(&app, "/api/v1/sesiones/actual", &su_sesion).await.0,
        StatusCode::UNAUTHORIZED,
        "la sesión con permisos viejos se cerró"
    );
    let (_, d) = get(&app, &format!("/api/v1/usuarios/{}", otro.usuario_id), &cookie).await;
    assert_eq!(d["usuario"]["rol"]["clave"], "DIR");
    assert_eq!(d["sesiones_activas"], 0);

    let (e, p) = pedir(&app, "PUT", &ruta, Some(&cookie), Some(json!({ "rol": "DIR" }))).await;
    assert_eq!(
        (e, p["type"].as_str()),
        (StatusCode::CONFLICT, Some("conflicto-estado"))
    );
    let (e, p) = pedir(&app, "PUT", &ruta, Some(&cookie), Some(json!({ "rol": "JEFE" }))).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
    assert!(p["campos"]["rol"].is_string());
    let (e, p) = pedir(&app, "PUT", &ruta, Some(&cookie), Some(json!({ "rol": "NOT" }))).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "notaría sin notaría asignada");
    assert!(p["campos"]["rol"].is_string());

    let propia = format!("/api/v1/usuarios/{}/rol", yo.usuario_id);
    let (e, _) = pedir(&app, "PUT", &propia, Some(&cookie), Some(json!({ "rol": "DIR" }))).await;
    assert_eq!(e, StatusCode::CONFLICT);
    let (e, _) = pedir(
        &app,
        "PUT",
        "/api/v1/usuarios/999999999/rol",
        Some(&cookie),
        Some(json!({ "rol": "DIR" })),
    )
    .await;
    assert_eq!(e, StatusCode::NOT_FOUND);
}

/// RF-ADM-01: el bloqueo impide entrar y cierra sesiones; nadie se bloquea a sí mismo.
#[tokio::test]
async fn rf_adm_01_bloqueo_impide_login_y_no_aplica_a_si_mismo() {
    let app = comun::app().await;
    let dueno = comun::pool_dueno().await;
    let (yo, cookie) = adm(&dueno).await;
    let hash = Argon.hashear(&Contrasena::nueva(CLAVE.into()).unwrap()).await.unwrap();
    let otro = crear_usuario(&dueno, Rol::Ciudadano, &hash).await;
    assert_eq!(login(&app, &otro.correo).await, StatusCode::NO_CONTENT);
    let su_sesion = sesion(&dueno, otro.usuario_id, false).await;

    let (e, p) = pedir(
        &app,
        "POST",
        &format!("/api/v1/usuarios/{}/bloquear", yo.usuario_id),
        Some(&cookie),
        Some(json!({ "motivo": "probar el autobloqueo" })),
    )
    .await;
    assert_eq!(e, StatusCode::CONFLICT, "{p}");

    let bloquear = format!("/api/v1/usuarios/{}/bloquear", otro.usuario_id);
    let (e, p) = pedir(&app, "POST", &bloquear, Some(&cookie), Some(json!({ "motivo": " x " }))).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
    assert!(p["campos"]["motivo"].is_string());
    let motivo = format!("Suplantación reportada {}", Uuid::now_v7().simple());
    let (e, _) = pedir(
        &app,
        "POST",
        &bloquear,
        Some(&cookie),
        Some(json!({ "motivo": motivo })),
    )
    .await;
    assert_eq!(e, StatusCode::NO_CONTENT);
    assert_eq!(
        pedir(
            &app,
            "POST",
            &bloquear,
            Some(&cookie),
            Some(json!({ "motivo": motivo }))
        )
        .await
        .0,
        StatusCode::CONFLICT
    );

    assert_eq!(login(&app, &otro.correo).await, StatusCode::FORBIDDEN);
    assert_eq!(
        get(&app, "/api/v1/sesiones/actual", &su_sesion).await.0,
        StatusCode::UNAUTHORIZED
    );
    let (_, d) = get(&app, &format!("/api/v1/usuarios/{}", otro.usuario_id), &cookie).await;
    assert_eq!(d["usuario"]["estado"], "bloqueado");

    // El motivo queda en la bitácora como evento de dominio.
    let (_, b) = get(
        &app,
        &format!(
            "/api/v1/bitacora?entidad=seguridad.usuario&entidad_id={}&accion=bloquear",
            otro.usuario_id
        ),
        &cookie,
    )
    .await;
    assert_eq!(b["total"], 1);
    assert_eq!(b["elementos"][0]["usuario"]["id"], yo.usuario_id);
    assert_eq!(b["elementos"][0]["cambios"][0]["nuevo"], motivo.as_str());

    let desbloquear = format!("/api/v1/usuarios/{}/desbloquear", otro.usuario_id);
    assert_eq!(
        pedir(&app, "POST", &desbloquear, Some(&cookie), None).await.0,
        StatusCode::NO_CONTENT
    );
    assert_eq!(
        pedir(&app, "POST", &desbloquear, Some(&cookie), None).await.0,
        StatusCode::CONFLICT
    );
    assert_eq!(login(&app, &otro.correo).await, StatusCode::NO_CONTENT);
}

/// RF-ADM-02: la bitácora resume los cambios sin mostrar hashes ni secretos TOTP.
#[tokio::test]
async fn rf_adm_02_bitacora_oculta_secretos() {
    let app = comun::app().await;
    let dueno = comun::pool_dueno().await;
    let (yo, cookie) = adm(&dueno).await;
    let hash = format!("$argon2id$v=19$prueba{}", Uuid::now_v7().simple());
    let otro = crear_usuario(&dueno, Rol::Director, &hash).await;
    sqlx::query(
        "UPDATE seguridad.usuario SET totp_secreto_cifrado = decode('cafebabe0123', 'hex') WHERE usuario_id = $1",
    )
    .bind(otro.usuario_id)
    .execute(&dueno)
    .await
    .unwrap();
    let su_sesion = sesion(&dueno, otro.usuario_id, true).await;

    let totp = format!("/api/v1/usuarios/{}/totp", otro.usuario_id);
    assert_eq!(
        pedir(&app, "DELETE", &totp, Some(&cookie), None).await.0,
        StatusCode::NO_CONTENT
    );
    assert_eq!(
        pedir(&app, "DELETE", &totp, Some(&cookie), None).await.0,
        StatusCode::CONFLICT
    );
    assert_eq!(
        get(&app, "/api/v1/sesiones/actual", &su_sesion).await.0,
        StatusCode::UNAUTHORIZED
    );

    let (e, b) = get(
        &app,
        &format!(
            "/api/v1/bitacora?entidad=seguridad.usuario&entidad_id={}&por_pagina=100",
            otro.usuario_id
        ),
        &cookie,
    )
    .await;
    assert_eq!(e, StatusCode::OK);
    sin_secretos(&b, &[&hash, "cafebabe", "argon2"]);
    let eventos = b["elementos"].as_array().unwrap();
    let accion = |a: &str| eventos.iter().find(|e| e["accion"] == a).unwrap();
    let alta = accion("INSERT");
    let campo = |ev: &Value, c: &str| {
        ev["cambios"]
            .as_array()
            .unwrap()
            .iter()
            .find(|x| x["campo"] == c)
            .cloned()
            .unwrap()
    };
    assert_eq!(campo(alta, "password_hash")["nuevo"], "[protegido]");
    let reinicio = eventos
        .iter()
        .find(|e| e["accion"] == "UPDATE" && e["usuario"]["id"] == yo.usuario_id)
        .unwrap_or_else(|| panic!("sin UPDATE del ADM en la bitácora; respuesta: {b:#}"));
    let t = campo(reinicio, "totp_secreto_cifrado");
    assert_eq!(
        (t["anterior"].as_str(), t["nuevo"].is_null()),
        (Some("[protegido]"), true)
    );
    assert!(reinicio["request_id"].is_string());
    assert!(reinicio["cambios"].as_array().unwrap().len() == 1, "solo lo que cambió");
    assert!(eventos.iter().any(|e| e["accion"] == "REINICIAR_TOTP"));

    let (_, ent) = get(&app, "/api/v1/bitacora/entidades", &cookie).await;
    assert!(
        ent["elementos"]
            .as_array()
            .unwrap()
            .contains(&json!("seguridad.usuario"))
    );
    let (e, _) = get(&app, "/api/v1/bitacora?desde=2026-02-01&hasta=2026-01-01", &cookie).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
}

/// Registro de solicitudes: filtros por método y clase de código, sin IP ni agente.
#[tokio::test]
async fn registro_de_solicitudes_filtra_por_metodo_y_clase() {
    let app = comun::app().await;
    let dueno = comun::pool_dueno().await;
    let (yo, cookie) = adm(&dueno).await;
    let ruta = format!("/api/v1/prueba/{}", Uuid::now_v7().simple());
    for (metodo, estado) in [("PATCH", 503), ("PATCH", 200)] {
        sqlx::query(
            "INSERT INTO auditoria.registro_solicitud
               (request_id, usuario_id, rol, metodo, ruta, estado, duracion_ms, ip, agente_usuario, ocurrido_en)
             VALUES ($1, $2, 'ADM', $3, $4, $5, 15, '10.1.2.3', 'agente-secreto', now())",
        )
        .bind(Uuid::now_v7())
        .bind(yo.usuario_id)
        .bind(metodo)
        .bind(&ruta)
        .bind(estado as i16)
        .execute(&dueno)
        .await
        .unwrap();
    }
    let (e, r) = get(
        &app,
        &format!(
            "/api/v1/solicitudes?metodo=patch&estado_http=5xx&usuario={}",
            yo.usuario_id
        ),
        &cookie,
    )
    .await;
    assert_eq!(e, StatusCode::OK);
    assert_eq!(r["total"], 1);
    let s = &r["elementos"][0];
    assert_eq!(
        (s["ruta"].as_str(), s["estado_http"].as_i64()),
        (Some(ruta.as_str()), Some(503))
    );
    assert_eq!(s["usuario"]["correo"], yo.correo.as_str());
    sin_secretos(&r, &["10.1.2.3", "agente-secreto"]);
    let (e, p) = get(&app, "/api/v1/solicitudes?estado_http=9xx", &cookie).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
    assert!(p["campos"]["estado_http"].is_string());

    // El panel del administrador trae todos los bloques.
    let (e, panel) = get(&app, "/api/v1/panel/resumen", &cookie).await;
    assert_eq!(e, StatusCode::OK);
    assert_eq!(panel["usuarios"]["altas_30_dias"].as_array().unwrap().len(), 30);
    assert!(
        panel["usuarios"]["por_rol_estado"]
            .as_array()
            .unwrap()
            .iter()
            .any(|c| c["rol"] == "ADM")
    );
    assert!(panel["solicitudes_24h"]["errores_5xx"].as_i64().unwrap() >= 1);
    assert!(panel["solicitudes_24h"]["p95_ms"].is_number());
    assert!(panel["bitacora_7_dias"].is_array());
}

/// RF-ADM-01: una tarifa nueva cierra la anterior sin tocar su monto; la página
/// pública lee la vigente.
#[tokio::test]
async fn rf_adm_01_tarifa_nueva_conserva_historial() {
    let app = comun::app().await;
    let dueno = comun::pool_dueno().await;
    let (_, cookie) = adm(&dueno).await;
    let concepto = format!("Alta de predio {}", Uuid::now_v7().simple());
    let anterior: i64 = sqlx::query_scalar(
        "INSERT INTO catalogo.tarifa (tipo_tramite, concepto, monto, vigencia)
         VALUES ('alta', $1, 100.00, daterange('2026-01-01', NULL)) RETURNING tarifa_id",
    )
    .bind(&concepto)
    .fetch_one(&dueno)
    .await
    .unwrap();
    // Misma fecha legal que usa la API (UTC−6).
    let hoy = (Utc::now() - Duration::hours(6)).date_naive();

    let nueva = |monto: &str, desde: String| json!({ "tipo_tramite": "alta", "concepto": concepto, "monto": monto, "vigente_desde": desde });
    let (e, creada) = pedir(
        &app,
        "POST",
        "/api/v1/tarifas",
        Some(&cookie),
        Some(nueva("150.50", hoy.to_string())),
    )
    .await;
    assert_eq!(e, StatusCode::CREATED, "{creada}");
    assert_eq!(creada["monto"], "150.50");
    assert_eq!(creada["vigente"], true);
    assert!(creada["vigencia_hasta"].is_null());

    let (_, lista) = get(&app, "/api/v1/tarifas?tipo_tramite=alta&por_pagina=100", &cookie).await;
    let versiones: Vec<&Value> = lista["elementos"]
        .as_array()
        .unwrap()
        .iter()
        .filter(|t| t["concepto"] == concepto.as_str())
        .collect();
    assert_eq!(versiones.len(), 2, "el historial se conserva");
    assert_eq!(versiones[0]["monto"], "150.50");
    assert_eq!(versiones[1]["id"], anterior);
    assert_eq!(versiones[1]["monto"], "100.00", "el monto anterior no se toca");
    assert_eq!(versiones[1]["vigencia_hasta"], (hoy - Duration::days(1)).to_string());
    assert_eq!(versiones[1]["vigente"], false);

    let (e, publicas) = pedir(&app, "GET", "/api/v1/tarifas/vigentes", None, None).await;
    assert_eq!(e, StatusCode::OK);
    let vigentes = publicas["elementos"].as_array().unwrap();
    let mia: Vec<_> = vigentes.iter().filter(|t| t["concepto"] == concepto.as_str()).collect();
    assert_eq!(mia.len(), 1);
    assert_eq!(mia[0]["monto"], "150.50");
    assert!(
        vigentes
            .iter()
            .any(|t| t["tipo_tramite"] == "cedula" && t["monto"] == "969.98")
    );

    let (e, _) = pedir(
        &app,
        "POST",
        "/api/v1/tarifas",
        Some(&cookie),
        Some(nueva("160.00", hoy.to_string())),
    )
    .await;
    assert_eq!(e, StatusCode::CONFLICT, "dos versiones el mismo día");
    let (e, p) = pedir(
        &app,
        "POST",
        "/api/v1/tarifas",
        Some(&cookie),
        Some(json!({ "tipo_tramite": "nada", "concepto": " ", "monto": "1.005", "vigente_desde": "2020-01-01" })),
    )
    .await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
    assert!(p["campos"]["tipo_tramite"].is_string() && p["campos"]["monto"].is_string());
    let (e, p) = pedir(
        &app,
        "POST",
        "/api/v1/tarifas",
        Some(&cookie),
        Some(nueva("1.00", (hoy - Duration::days(1)).to_string())),
    )
    .await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
    assert!(p["campos"]["vigente_desde"].is_string());

    // Ni siquiera el dueño de las tablas edita un monto publicado.
    let r = sqlx::query("UPDATE catalogo.tarifa SET monto = 1 WHERE tarifa_id = $1")
        .bind(anterior)
        .execute(&dueno)
        .await;
    assert!(r.is_err());

    // Catálogos: lista con conteos y tabla genérica.
    let (e, cats) = get(&app, "/api/v1/catalogos", &cookie).await;
    assert_eq!(e, StatusCode::OK);
    assert_eq!(cats["total"], 8);
    let (e, tabla) = get(&app, "/api/v1/catalogos/tarifa?por_pagina=1", &cookie).await;
    assert_eq!(e, StatusCode::OK);
    assert_eq!(tabla["columnas"][0], "tarifa_id");
    assert_eq!(tabla["elementos"].as_array().unwrap().len(), 1);
    assert!(tabla["total"].as_i64().unwrap() >= 3);
    assert_eq!(
        get(&app, "/api/v1/catalogos/usuario", &cookie).await.0,
        StatusCode::NOT_FOUND
    );
}

/// RF-ADM-01: alta de personal sin contraseña utilizable; el enlace del correo la fija.
#[tokio::test]
async fn rf_adm_01_alta_de_personal_con_invitacion() {
    let dueno = comun::pool_dueno().await;
    let app = comun::app().await;
    let (_, c) = adm(&dueno).await;
    let (_, ven) = comun::sesion_de_rol(&dueno, Rol::Ventanilla).await;
    let correo = format!("{}@coatzacoalcos.gob.mx", Uuid::now_v7().simple());
    let cuerpo = |rol: &str, curp: &str| {
        json!({"nombre": "Luis", "primer_apellido": "Ramírez", "curp": curp, "correo": correo,
               "celular": "921 123 4567", "rol": rol})
    };
    let curp = comun::curp_unica();

    let (e, _) = pedir(&app, "POST", "/api/v1/usuarios", Some(&ven), Some(cuerpo("CAJ", &curp))).await;
    assert_eq!(e, StatusCode::FORBIDDEN);
    let (e, j) = pedir(&app, "POST", "/api/v1/usuarios", Some(&c), Some(cuerpo("CIU", &curp))).await;
    assert_eq!(
        (e, j["campos"]["rol"].is_string()),
        (StatusCode::UNPROCESSABLE_ENTITY, true)
    );
    let (e, j) = pedir(&app, "POST", "/api/v1/usuarios", Some(&c), Some(cuerpo("CAJ", "MAL"))).await;
    assert_eq!(
        (e, j["campos"]["curp"].is_string()),
        (StatusCode::UNPROCESSABLE_ENTITY, true)
    );

    let (e, j) = pedir(&app, "POST", "/api/v1/usuarios", Some(&c), Some(cuerpo("CAJ", &curp))).await;
    assert_eq!(e, StatusCode::CREATED, "{j}");
    let id = j["id"].as_i64().unwrap();
    let (e, _) = pedir(&app, "POST", "/api/v1/usuarios", Some(&c), Some(cuerpo("CAJ", &curp))).await;
    assert_eq!(e, StatusCode::CONFLICT);

    let (rol, estado, verificado): (String, String, bool) = sqlx::query_as(
        "SELECT r.clave, u.estado::text, u.correo_verificado_en IS NOT NULL
           FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id) WHERE u.usuario_id = $1",
    )
    .bind(id)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert_eq!((rol.as_str(), estado.as_str(), verificado), ("CAJ", "verificada", true));
    // Invitación: token de 72 h y correo en la cola.
    let horas: f64 = sqlx::query_scalar(
        "SELECT (extract(epoch FROM expira - now()) / 3600)::float8 FROM seguridad.token_un_uso WHERE usuario_id = $1",
    )
    .bind(id)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert!(horas > 71.0, "{horas}");
    let correos: i64 = sqlx::query_scalar(
        "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'enviar_correo' AND payload->>'para' = $1",
    )
    .bind(&correo)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert_eq!(correos, 1);
}

/// RF-ADM-01: días inhábiles, tipos de documento y requisitos editables, con bitácora.
#[tokio::test]
async fn rf_adm_01_catalogos_editables() {
    let dueno = comun::pool_dueno().await;
    let app = comun::app().await;
    let (_, c) = adm(&dueno).await;
    let (_, ven) = comun::sesion_de_rol(&dueno, Rol::Ventanilla).await;
    // Fecha futura única por corrida (la tabla es compartida entre pruebas).
    let n = i64::from(u16::from_be_bytes(
        Uuid::now_v7().as_bytes()[14..16].try_into().unwrap(),
    ));
    let fecha = (Utc::now() + Duration::days(400 + n % 3000)).date_naive().to_string();

    let dia = json!({"fecha": fecha, "motivo": "Fiesta patronal"});
    let (e, _) = pedir(
        &app,
        "POST",
        "/api/v1/catalogos/dia_inhabil",
        Some(&ven),
        Some(dia.clone()),
    )
    .await;
    assert_eq!(e, StatusCode::FORBIDDEN);
    let ayer = (Utc::now() - Duration::days(1)).date_naive().to_string();
    let (e, _) = pedir(
        &app,
        "POST",
        "/api/v1/catalogos/dia_inhabil",
        Some(&c),
        Some(json!({"fecha": ayer, "motivo": "Tarde"})),
    )
    .await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
    let (e, _) = pedir(
        &app,
        "POST",
        "/api/v1/catalogos/dia_inhabil",
        Some(&c),
        Some(dia.clone()),
    )
    .await;
    assert_eq!(e, StatusCode::NO_CONTENT);
    let (e, _) = pedir(&app, "POST", "/api/v1/catalogos/dia_inhabil", Some(&c), Some(dia)).await;
    assert_eq!(e, StatusCode::CONFLICT);
    let (e, _) = pedir(
        &app,
        "DELETE",
        &format!("/api/v1/catalogos/dia_inhabil/{fecha}"),
        Some(&c),
        None,
    )
    .await;
    assert_eq!(e, StatusCode::NO_CONTENT);
    let (e, _) = pedir(
        &app,
        "DELETE",
        &format!("/api/v1/catalogos/dia_inhabil/{ayer}"),
        Some(&c),
        None,
    )
    .await;
    assert_eq!(e, StatusCode::CONFLICT);

    let clave = format!("DOC_{}", Uuid::now_v7().simple().to_string()[20..].to_uppercase());
    let tipo = json!({"clave": clave, "nombre": "Comprobante de domicilio", "aplica_a": "ambas",
                      "requiere_ambos_lados": false, "vigencia_dias": 90});
    let (e, _) = pedir(
        &app,
        "POST",
        "/api/v1/catalogos/tipo_documento",
        Some(&c),
        Some(tipo.clone()),
    )
    .await;
    assert_eq!(e, StatusCode::NO_CONTENT);
    let (e, _) = pedir(&app, "POST", "/api/v1/catalogos/tipo_documento", Some(&c), Some(tipo)).await;
    assert_eq!(e, StatusCode::CONFLICT);
    let (e, _) = pedir(&app, "PUT", &format!("/api/v1/catalogos/tipo_documento/{clave}"), Some(&c),
        Some(json!({"nombre": "Comprobante de domicilio reciente", "aplica_a": "fisica", "requiere_ambos_lados": false, "validador": "nada"}))).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "validador desconocido");
    let (e, _) = pedir(
        &app,
        "PUT",
        &format!("/api/v1/catalogos/tipo_documento/{clave}"),
        Some(&c),
        Some(
            json!({"nombre": "Comprobante de domicilio reciente", "aplica_a": "fisica", "requiere_ambos_lados": false}),
        ),
    )
    .await;
    assert_eq!(e, StatusCode::NO_CONTENT);

    let req = json!({"tipo_tramite": "no_adeudo", "documento": clave, "obligatorio": false, "condicion": "Si el domicilio cambió"});
    let (e, _) = pedir(&app, "PUT", "/api/v1/catalogos/requisito_tramite", Some(&c), Some(req)).await;
    assert_eq!(e, StatusCode::NO_CONTENT);
    let (e, _) = pedir(
        &app,
        "PUT",
        "/api/v1/catalogos/requisito_tramite",
        Some(&c),
        Some(json!({"tipo_tramite": "no_adeudo", "documento": "NO_EXISTE", "obligatorio": true})),
    )
    .await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
    let (e, _) = pedir(
        &app,
        "DELETE",
        &format!("/api/v1/catalogos/requisito_tramite/no_adeudo/{clave}"),
        Some(&c),
        None,
    )
    .await;
    assert_eq!(e, StatusCode::NO_CONTENT);
    let (e, _) = pedir(
        &app,
        "DELETE",
        &format!("/api/v1/catalogos/requisito_tramite/no_adeudo/{clave}"),
        Some(&c),
        None,
    )
    .await;
    assert_eq!(e, StatusCode::NOT_FOUND);

    // Cada cambio quedó en la bitácora.
    let eventos: i64 = sqlx::query_scalar(
        "SELECT count(*) FROM auditoria.bitacora
          WHERE (entidad = 'catalogo.dia_inhabil' AND entidad_id = $1) OR (entidad = 'catalogo.tipo_documento' AND entidad_id = $2)",
    )
    .bind(&fecha)
    .bind(&clave)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert_eq!(eventos, 4, "alta y baja del día, alta y cambio del tipo");
}

#[tokio::test]
async fn rf_adm_01_permisos_por_rol() {
    let dueno = comun::pool_dueno().await;
    let app = comun::app().await;
    let (_, c) = adm(&dueno).await;
    let (_, ven) = comun::sesion_de_rol(&dueno, Rol::Ventanilla).await;
    let ruta = "/api/v1/roles/ANA/permisos";

    let (e, _) = pedir(&app, "PUT", ruta, Some(&ven), Some(json!({"permisos": []}))).await;
    assert_eq!(e, StatusCode::FORBIDDEN);
    let (e, roles) = pedir(&app, "GET", "/api/v1/roles", Some(&c), None).await;
    assert_eq!(e, StatusCode::OK);
    let de = |roles: &serde_json::Value, clave: &str| -> Vec<String> {
        let r = roles["elementos"]
            .as_array()
            .unwrap()
            .iter()
            .find(|r| r["clave"] == clave)
            .unwrap();
        r["permisos"]
            .as_array()
            .unwrap()
            .iter()
            .map(|p| p["permiso"].as_str().unwrap().to_owned())
            .collect()
    };
    let originales = de(&roles, "ANA");
    let (e, catalogo) = pedir(&app, "GET", "/api/v1/permisos", Some(&c), None).await;
    assert_eq!(e, StatusCode::OK);
    assert!(catalogo["total"].as_i64().unwrap() >= 10);

    // Separación de funciones y candado del ADM: 422 sin tocar nada.
    let mut adm_permisos = de(&roles, "ADM");
    adm_permisos.push("tramite:ver:todos".into());
    let (e, _) = pedir(
        &app,
        "PUT",
        "/api/v1/roles/ADM/permisos",
        Some(&c),
        Some(json!({"permisos": adm_permisos})),
    )
    .await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
    let (e, _) = pedir(
        &app,
        "PUT",
        "/api/v1/roles/ADM/permisos",
        Some(&c),
        Some(json!({"permisos": ["bitacora:leer:todos"]})),
    )
    .await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);
    let (e, _) = pedir(
        &app,
        "PUT",
        ruta,
        Some(&c),
        Some(json!({"permisos": ["no:existe:nada"]})),
    )
    .await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY);

    // Agregar y devolver: solo se agrega para no estorbar a otras pruebas que usen ANA.
    let mut con_extra = originales.clone();
    con_extra.push("bitacora:leer:todos".into());
    let (e, _) = pedir(&app, "PUT", ruta, Some(&c), Some(json!({"permisos": con_extra}))).await;
    assert_eq!(e, StatusCode::NO_CONTENT);
    let (_, roles) = pedir(&app, "GET", "/api/v1/roles", Some(&c), None).await;
    assert!(de(&roles, "ANA").contains(&"bitacora:leer:todos".to_owned()));
    let (e, _) = pedir(&app, "PUT", ruta, Some(&c), Some(json!({"permisos": originales}))).await;
    assert_eq!(e, StatusCode::NO_CONTENT);
    let evento: i64 = sqlx::query_scalar(
        "SELECT count(*) FROM auditoria.bitacora WHERE accion = 'PERMISOS_ROL' AND entidad_id = 'ANA'",
    )
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert!(evento >= 2);
}

/// RF-ADM-01: rol creado sobre una base. La base manda en RLS y flujo; los permisos, los suyos.
#[tokio::test]
async fn rf_adm_01_roles_creados() {
    let dueno = comun::pool_dueno().await;
    let app = comun::app().await;
    let (_, c) = adm(&dueno).await;
    // Clave al azar: las pruebas corren en paralelo sobre la misma base.
    let clave = loop {
        let b = Uuid::now_v7().into_bytes();
        let k: String = b[13..16].iter().map(|x| char::from(b'A' + x % 26)).collect();
        if k.parse::<Rol>().is_err() {
            break k;
        }
    };
    let cuerpo = |base: &str, permisos: &[&str]| json!({ "clave": clave.to_lowercase(), "base": base, "nombre": "Supervisor de prueba", "permisos": permisos });
    let crear = |cuerpo| pedir(&app, "POST", "/api/v1/roles", Some(&c), Some(cuerpo));
    assert_eq!(crear(cuerpo("CIU", &[])).await.0, StatusCode::UNPROCESSABLE_ENTITY);
    assert_eq!(
        crear(cuerpo("ADM", &["tramite:ver:todos"])).await.0,
        StatusCode::UNPROCESSABLE_ENTITY,
        "separación de funciones también en roles creados"
    );
    assert_eq!(crear(cuerpo("VEN", &["predio:ver:todos"])).await.0, StatusCode::CREATED);
    assert_eq!(crear(cuerpo("VEN", &[])).await.0, StatusCode::CONFLICT);
    let (_, roles) = get(&app, "/api/v1/roles", &c).await;
    let r = roles["elementos"]
        .as_array()
        .unwrap()
        .iter()
        .find(|r| r["clave"] == clave.as_str())
        .unwrap();
    assert_eq!((r["base"].as_str(), r["sistema"].as_bool()), (Some("VEN"), Some(false)));

    // Una cuenta con el rol nuevo: actúa como VEN, pero solo con sus permisos.
    let u = crear_usuario(&dueno, Rol::Ventanilla, "x").await;
    let ruta = format!("/api/v1/usuarios/{}/rol", u.usuario_id);
    let (e, _) = pedir(&app, "PUT", &ruta, Some(&c), Some(json!({ "rol": clave }))).await;
    assert_eq!(e, StatusCode::NO_CONTENT);
    let cookie = sesion(&dueno, u.usuario_id, true).await;
    let (e, yo) = get(&app, "/api/v1/sesiones/actual", &cookie).await;
    assert_eq!(e, StatusCode::OK);
    assert_eq!(yo["rol"], "VEN");
    assert_eq!(yo["permisos"], json!(["predio:ver:todos"]));
    let (_, lista) = get(&app, &format!("/api/v1/usuarios?rol={clave}"), &c).await;
    assert_eq!(lista["total"], 1);

    // No se borra con cuentas ni si es de sistema.
    let borrar = format!("/api/v1/roles/{clave}");
    assert_eq!(
        pedir(&app, "DELETE", &borrar, Some(&c), None).await.0,
        StatusCode::CONFLICT
    );
    assert_eq!(
        pedir(&app, "DELETE", "/api/v1/roles/VEN", Some(&c), None).await.0,
        StatusCode::CONFLICT
    );
    let (e, _) = pedir(&app, "PUT", &ruta, Some(&c), Some(json!({ "rol": "VEN" }))).await;
    assert_eq!(e, StatusCode::NO_CONTENT);
    assert_eq!(
        pedir(&app, "DELETE", &borrar, Some(&c), None).await.0,
        StatusCode::NO_CONTENT
    );
    let (_, roles) = get(&app, "/api/v1/roles", &c).await;
    assert!(
        roles["elementos"]
            .as_array()
            .unwrap()
            .iter()
            .all(|r| r["clave"] != clave.as_str())
    );
}

#[tokio::test]
async fn rf_adm_02_verificacion_de_la_cadena() {
    let dueno = comun::pool_dueno().await;
    let app = comun::app().await;
    let (yo, c) = adm(&dueno).await;
    let (_, ven) = comun::sesion_de_rol(&dueno, Rol::Ventanilla).await;
    let ruta = "/api/v1/bitacora/verificacion";

    let (e, _) = pedir(&app, "GET", ruta, Some(&ven), None).await;
    assert_eq!(e, StatusCode::FORBIDDEN);
    let (e, v) = pedir(&app, "GET", ruta, Some(&c), None).await;
    assert_eq!(e, StatusCode::OK);
    assert_eq!(v["integra"], true, "{v}");
    assert!(v["total"].as_i64().unwrap() > 0);

    // Alguien con acceso directo a la BD altera una fila: la cadena lo delata.
    // Se altera y restaura en SQL: pasar el jsonb por serde cambiaría `200.00` por `200.0`.
    // Solo una fila propia (el alta de este ADM): las demás pruebas corren en paralelo y una
    // fila ajena alterada les desaparece de sus filtros (p. ej. `entidad_id`).
    let id: i64 = sqlx::query_scalar(
        "SELECT bitacora_id FROM auditoria.bitacora
          WHERE entidad = 'seguridad.usuario' AND entidad_id = $1 AND accion = 'INSERT'",
    )
    .bind(yo.usuario_id.to_string())
    .fetch_one(&dueno)
    .await
    .unwrap();
    let alterar = |sql: &'static str| {
        let dueno = dueno.clone();
        async move {
            let mut tx = dueno.begin().await.unwrap();
            for q in [
                "ALTER TABLE auditoria.bitacora DISABLE TRIGGER bitacora_append_only",
                sql,
                "ALTER TABLE auditoria.bitacora ENABLE TRIGGER bitacora_append_only",
            ] {
                sqlx::query(q).bind(id).execute(&mut *tx).await.unwrap();
            }
            tx.commit().await.unwrap();
        }
    };
    alterar("UPDATE auditoria.bitacora SET entidad_id = entidad_id || '#' WHERE bitacora_id = $1").await;
    let (_, v) = pedir(&app, "GET", ruta, Some(&c), None).await;
    alterar("UPDATE auditoria.bitacora SET entidad_id = left(entidad_id, -1) WHERE bitacora_id = $1").await;
    assert_eq!(v["integra"], false, "{v}");
    assert_eq!(v["primer_roto"], id);
    let (_, v) = pedir(&app, "GET", ruta, Some(&c), None).await;
    assert_eq!(v["integra"], true, "{v}");
}
