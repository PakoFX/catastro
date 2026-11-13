//! Semilla de roles y permisos (migración 0006).
#![allow(clippy::unwrap_used, clippy::expect_used)]

use catastro_core::{Permiso, Rol};
use sqlx::PgPool;

async fn pool() -> PgPool {
    dotenvy::dotenv().ok();
    PgPool::connect(&std::env::var("DATABASE_URL_MIGRACIONES").unwrap())
        .await
        .unwrap()
}

#[tokio::test]
async fn cada_rol_del_dominio_existe_y_sus_permisos_parsean() {
    let pool = pool().await;
    for rol in Rol::TODOS {
        let permisos: Vec<String> = sqlx::query_scalar(
            "SELECT rp.permiso FROM seguridad.rol_permiso rp JOIN seguridad.rol r USING (rol_id) WHERE r.clave = $1",
        )
        .bind(rol.as_str())
        .fetch_all(&pool)
        .await
        .unwrap();
        assert!(!permisos.is_empty(), "{rol} sin permisos");
        assert!(permisos.iter().all(|p| p.parse::<Permiso>().is_ok()));
    }
}

#[tokio::test]
async fn adm_no_recibe_permisos_de_tramites() {
    let pool = pool().await;
    let mut tx = pool.begin().await.unwrap();
    let r = sqlx::query(
        "INSERT INTO seguridad.rol_permiso SELECT rol_id, 'cedula:firmar:todos' FROM seguridad.rol WHERE clave = 'ADM'",
    )
    .execute(&mut *tx)
    .await;
    assert!(r.is_err());
}
