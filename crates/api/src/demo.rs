//! Usuarios de demostración, uno por rol, para entrar desde la web (`make demo`
//! en local, `make sembrar` en staging/producción). Datos ficticios. Fuera de local
//! la contraseña sale de `DEMO_CONTRASENA`: la de este archivo es pública.
// ponytail: solo cuentas; el padrón completo (predios, recibos) lo genera crates/datagen (fase 1).

use anyhow::Context;
use catastro_core::cuentas::{NuevaCuenta, NuevaPersonaFisica, RepoCuentas};
use catastro_core::puertos::{Almacen, HashContrasenas, Transaccion};
use catastro_core::{Celular, Contexto, Contrasena, Correo, Curp, Rol};
use sqlx::PgPool;
use uuid::Uuid;

use crate::infra::argon::Argon;
use crate::infra::postgres::Pg;

pub const CONTRASENA: &str = "demo-catastro-2026";

pub async fn sembrar(pool: PgPool) -> anyhow::Result<()> {
    let pg = Pg(pool);
    let contrasena = std::env::var("DEMO_CONTRASENA")
        .ok()
        .filter(|c| !c.is_empty())
        .unwrap_or_else(|| CONTRASENA.into());
    let hash = Argon.hashear(&Contrasena::nueva(contrasena.clone())?).await?;
    if contrasena == CONTRASENA {
        println!("Contraseña de todos: {CONTRASENA}  (el personal enrola su TOTP al entrar)");
    } else {
        println!("Contraseña de todos: la de DEMO_CONTRASENA  (el personal enrola su TOTP al entrar)");
    }
    for (i, rol) in Rol::TODOS.iter().enumerate() {
        let correo = Correo::nuevo(&format!("{}@demo.catastro.example", rol.as_str().to_lowercase()))?;
        // XAX + letra por rol: CURP válida y fija, para que correr esto dos veces no duplique.
        let letra = char::from(b'A' + u8::try_from(i)?);
        let curp = Curp::completar(&format!("XAX{letra}000101HVZXXX0"))?;
        let mut tx = pg
            .iniciar(&Contexto {
                actor: None,
                request_id: Uuid::now_v7(),
            })
            .await?;
        if tx.existe_correo(&correo).await? || tx.existe_curp(&curp).await? {
            println!("  {:<32} {:<4} ya existía", correo.as_str(), rol.as_str());
            continue;
        }
        let persona = NuevaPersonaFisica::nueva("DEMO", rol.as_str(), None, curp, None)?;
        let id = tx
            .crear_cuenta(&NuevaCuenta {
                persona,
                correo: correo.clone(),
                celular: Celular::nuevo("2290000000")?,
                password_hash: hash.clone(),
                rol: rol.as_str().into(),
            })
            .await
            .context("crear cuenta demo")?;
        tx.marcar_correo_verificado(id).await?;
        tx.confirmar().await?;
        println!("  {:<32} {:<4} creado", correo.as_str(), rol.as_str());
    }
    Ok(())
}
