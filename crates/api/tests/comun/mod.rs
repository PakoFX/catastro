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

/// Dueño de las tablas: solo para preparar datos (no le aplica RLS).
pub async fn pool_dueno() -> PgPool {
    dotenvy::dotenv().ok();
    PgPool::connect(&std::env::var("DATABASE_URL_MIGRACIONES").expect("DATABASE_URL_MIGRACIONES"))
        .await
        .expect("PostGIS arriba")
}

/// CURP con estructura válida y única (la BD solo revisa el formato).
pub fn curp_unica() -> String {
    let b = Uuid::now_v7().into_bytes();
    let l = |i: usize| char::from(b'A' + b[i] % 26);
    let d: String = b[10..16].iter().map(|x| char::from(b'0' + x % 10)).collect();
    format!(
        "{}A{}{}{d}H{}{}{}{}{}0{}",
        l(15),
        l(14),
        l(13),
        l(12),
        l(11),
        l(10),
        l(9),
        l(8),
        b[7] % 10
    )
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
