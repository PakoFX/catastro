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
    };
    while w.una_vez().await.unwrap() {}
    let (intentos, terminado, error) = estado(&pool, &falla).await;
    assert_eq!((intentos, terminado), (1, false));
    assert!(error.unwrap().contains("resend caído"));
}
