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
