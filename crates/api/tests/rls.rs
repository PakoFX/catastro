//! Fase 2 · listo cuando: un ciudadano NO ve predios ajenos (RLS) y ventanilla sí.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use catastro_api::infra::postgres::Pg;
use catastro_core::compartido::{PersonaId, UsuarioId};
use catastro_core::puertos::Almacen;
use catastro_core::{Actor, Contexto, Rol};
use uuid::Uuid;

async fn predio(dueno: &sqlx::PgPool) -> i64 {
    sqlx::query_scalar(
        "INSERT INTO cartografia.predio (tipo_predio, superficie_m2) VALUES ('urbano', 200) RETURNING predio_id",
    )
    .fetch_one(dueno)
    .await
    .unwrap()
}

#[tokio::test]
async fn ciudadano_solo_ve_lo_suyo_y_ventanilla_todo() {
    let dueno = comun::pool_dueno().await;
    let pg = Pg(comun::pool_app().await);

    let ciudadano = comun::crear_usuario(&dueno, Rol::Ciudadano, "x").await;
    let ventanilla = comun::crear_usuario(&dueno, Rol::Ventanilla, "x").await;
    let (propio, ajeno) = (predio(&dueno).await, predio(&dueno).await);
    sqlx::query("INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje) VALUES ($1, $2, 'propietario', 100)")
        .bind(ciudadano.persona_id)
        .bind(propio)
        .execute(&dueno)
        .await
        .unwrap();

    let visibles = |actor: Option<Actor>| {
        let pg = pg.clone();
        async move {
            let mut tx = pg
                .iniciar(&Contexto {
                    actor,
                    request_id: Uuid::now_v7(),
                })
                .await
                .unwrap();
            sqlx::query_scalar::<_, i64>(
                "SELECT predio_id FROM cartografia.predio WHERE predio_id IN ($1, $2) ORDER BY 1",
            )
            .bind(propio)
            .bind(ajeno)
            .fetch_all(tx.c())
            .await
            .unwrap()
        }
    };
    let actor = |u: &comun::UsuarioPrueba, rol| Actor {
        usuario_id: UsuarioId(u.usuario_id),
        persona_id: PersonaId(u.persona_id),
        rol,
    };

    assert_eq!(visibles(Some(actor(&ciudadano, Rol::Ciudadano))).await, vec![propio]);
    assert_eq!(
        visibles(Some(actor(&ventanilla, Rol::Ventanilla))).await,
        vec![propio, ajeno]
    );
    assert!(visibles(None).await.is_empty(), "sin actor no se ve nada");
}
