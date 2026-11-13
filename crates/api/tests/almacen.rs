//! El Almacen de Postgres: set_config por transacción, rollback al soltar y outbox.
#![allow(clippy::unwrap_used, clippy::expect_used)]

use catastro_api::infra::postgres::Pg;
use catastro_core::compartido::{PersonaId, UsuarioId};
use catastro_core::puertos::{Almacen, ColaTrabajo, Trabajo, Transaccion};
use catastro_core::{Actor, Contexto, Rol};
use sqlx::PgPool;
use uuid::Uuid;

async fn pg() -> Pg {
    dotenvy::dotenv().ok();
    Pg(PgPool::connect(&std::env::var("DATABASE_URL").unwrap()).await.unwrap())
}

fn ctx() -> Contexto {
    Contexto {
        actor: Some(Actor {
            usuario_id: UsuarioId(42),
            persona_id: PersonaId(42),
            rol: Rol::Ventanilla,
        }),
        request_id: Uuid::now_v7(),
    }
}

#[tokio::test]
async fn la_transaccion_lleva_usuario_rol_y_request_id() {
    let pg = pg().await;
    let ctx = ctx();
    let mut tx = pg.iniciar(&ctx).await.unwrap();
    let (u, r, q): (String, String, String) = sqlx::query_as(
        "SELECT current_setting('app.usuario_id'), current_setting('app.rol'), current_setting('app.request_id')",
    )
    .fetch_one(tx.c())
    .await
    .unwrap();
    assert_eq!((u.as_str(), r.as_str()), ("42", "VEN"));
    assert_eq!(q, ctx.request_id.to_string());
    tx.confirmar().await.unwrap();

    // Fuera de la transacción ya no hay rol: la conexión vuelve limpia al pool.
    let fuera: Option<String> = sqlx::query_scalar("SELECT nullif(current_setting('app.rol', true), '')")
        .fetch_one(&pg.0)
        .await
        .unwrap();
    assert_eq!(fuera, None);
}

#[tokio::test]
async fn soltar_sin_confirmar_hace_rollback_y_confirmar_encola() {
    let pg = pg().await;
    let marca = Uuid::now_v7();
    let trabajo = Trabajo::ConsultarCargo {
        openpay_id: marca.to_string(),
    };
    let cuenta = |pool: PgPool| async move {
        sqlx::query_scalar::<_, i64>("SELECT count(*) FROM auditoria.cola_trabajo WHERE payload->>'openpay_id' = $1")
            .bind(marca.to_string())
            .fetch_one(&pool)
            .await
            .unwrap()
    };

    let mut tx = pg.iniciar(&ctx()).await.unwrap();
    tx.encolar(&trabajo, None).await.unwrap();
    drop(tx);
    assert_eq!(cuenta(pg.0.clone()).await, 0, "sin confirmar no queda nada");

    let mut tx = pg.iniciar(&ctx()).await.unwrap();
    tx.encolar(&trabajo, None).await.unwrap();
    tx.confirmar().await.unwrap();
    assert_eq!(cuenta(pg.0.clone()).await, 1);
}
