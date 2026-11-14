//! Worker de la cola: ejecuta después del commit y reintenta con backoff.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use catastro_api::infra::openpay::PasarelaFalsa;
use catastro_api::infra::postgres::Pg;
use catastro_api::infra::resend::CorreoFalso;
use catastro_api::trabajos::Worker;
use catastro_core::puertos::{
    Almacen, ColaTrabajo, Correos, ErrorInfra, MensajeCorreo, ResultadoInfra, Trabajo, Transaccion,
};
use catastro_core::{Contexto, Correo};
use uuid::Uuid;

struct CorreoCaido;

impl Correos for CorreoCaido {
    async fn enviar(&self, _: &MensajeCorreo) -> ResultadoInfra<()> {
        Err(ErrorInfra::de(std::io::Error::other("resend caído")))
    }
}

async fn encolar(pg: &Pg, asunto: &str) {
    let mut tx = pg
        .iniciar(&Contexto {
            actor: None,
            request_id: Uuid::now_v7(),
        })
        .await
        .unwrap();
    let m = MensajeCorreo {
        para: Correo::nuevo("ana@correo.mx").unwrap(),
        asunto: asunto.into(),
        html: String::new(),
        texto: String::new(),
    };
    tx.encolar(&Trabajo::EnviarCorreo(m), None).await.unwrap();
    tx.confirmar().await.unwrap();
}

async fn estado(pool: &sqlx::PgPool, asunto: &str) -> (i16, bool, Option<String>) {
    sqlx::query_as(
        "SELECT intentos, terminado_en IS NOT NULL, ultimo_error FROM auditoria.cola_trabajo
          WHERE payload->>'asunto' = $1",
    )
    .bind(asunto)
    .fetch_one(pool)
    .await
    .unwrap()
}

#[tokio::test]
async fn envia_y_marca_o_reintenta_despues() {
    let pool = comun::pool_app().await;
    let pg = Pg(pool.clone());

    let ok = format!("ok-{}", Uuid::now_v7());
    encolar(&pg, &ok).await;
    let w = Worker {
        pool: pool.clone(),
        correos: CorreoFalso::default(),
        pasarela: PasarelaFalsa::default(),
        emisor: None,
        url_publica: "http://localhost:5173".into(),
    };
    while w.una_vez().await.unwrap() {}
    assert!(w.correos.0.lock().unwrap().iter().any(|m| m.asunto == ok));
    assert_eq!(estado(&pool, &ok).await, (1, true, None));

    let falla = format!("falla-{}", Uuid::now_v7());
    encolar(&pg, &falla).await;
    let w = Worker {
        pool: pool.clone(),
        correos: CorreoCaido,
        pasarela: PasarelaFalsa::default(),
        emisor: None,
        url_publica: "http://localhost:5173".into(),
    };
    while w.una_vez().await.unwrap() {}
    let (intentos, terminado, error) = estado(&pool, &falla).await;
    assert_eq!((intentos, terminado), (1, false));
    assert!(error.unwrap().contains("resend caído"));
}

/// Avisos: el solicitante recibe el acuse y el aviso de cada cambio que no hizo él.
#[tokio::test]
async fn avisos_de_tramite_por_correo() {
    use catastro_core::Rol;
    use catastro_core::compartido::TramiteId;
    use catastro_core::tramites::EstadoTramite;
    let dueno = comun::dueno_con_datos().await;
    let app = comun::app().await;
    let (a, ca) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (_, ven) = comun::sesion_de_rol(&dueno, Rol::Ventanilla).await;
    let (_, pa) = comun::predio_de_prueba(&dueno, Some(a.persona_id)).await;
    let (e, t) = comun::pedir(
        &app,
        "POST",
        "/api/v1/tramites",
        Some(&ca),
        Some(serde_json::json!({"tipo": "cedula", "predio": pa})),
    )
    .await;
    assert_eq!(e, axum::http::StatusCode::CREATED, "{t}");
    let folio = t["folio"].as_str().unwrap().to_owned();
    let t = comun::expediente_aprobado(&app, &ca, &ven, &t).await;
    assert_eq!(t["estado"], "por_pagar");

    // La cola trae un aviso por cambio (otras pruebas vacían la cola en paralelo: no se corre el worker).
    let id: i64 = sqlx::query_scalar("SELECT tramite_id FROM tramites.tramite WHERE folio = $1")
        .bind(&folio)
        .fetch_one(&dueno)
        .await
        .unwrap();
    let mut estados: Vec<String> = sqlx::query_scalar(
        "SELECT payload->>'estado' FROM auditoria.cola_trabajo
          WHERE tipo = 'avisar_tramite' AND (payload->>'tramite_id')::bigint = $1",
    )
    .bind(id)
    .fetch_all(&dueno)
    .await
    .unwrap();
    estados.sort();
    assert_eq!(estados, ["por_pagar", "recibido"]);

    let w = Worker {
        pool: comun::pool_app().await,
        correos: CorreoFalso::default(),
        pasarela: PasarelaFalsa::default(),
        emisor: None,
        url_publica: "http://localhost:5173".into(),
    };
    for e in [
        EstadoTramite::Recibido,
        EstadoTramite::PorPagar,
        EstadoTramite::EnRevision,
    ] {
        w.avisar(TramiteId(id), e).await.unwrap();
    }
    let enviados = w.correos.0.lock().unwrap();
    let asuntos: Vec<&str> = enviados.iter().map(|m| m.asunto.as_str()).collect();
    assert_eq!(asuntos.len(), 2, "en revisión no se avisa: {asuntos:?}");
    assert!(asuntos[0].starts_with("Recibimos") && asuntos[1].starts_with("Tu orden de pago"));
    assert!(
        enviados
            .iter()
            .all(|m| m.para.as_str() == a.correo && m.asunto.contains(&folio))
    );
    assert!(enviados[0].texto.contains(&format!("/mis-tramites/{folio}")));
}
