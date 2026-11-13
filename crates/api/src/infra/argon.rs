//! Argon2id (RF-CTA-03) con los parámetros por defecto del crate (19 MiB, t=2, p=1;
//! recomendación OWASP). Es CPU pesado: corre en `spawn_blocking`.

use argon2::Argon2;
use argon2::password_hash::rand_core::OsRng;
use argon2::password_hash::{PasswordHash, PasswordHasher, PasswordVerifier, SaltString};
use catastro_core::Contrasena;
use catastro_core::puertos::{ErrorInfra, HashContrasenas, ResultadoInfra};

#[derive(Debug, thiserror::Error)]
#[error("argon2: {0}")]
struct ErrorArgon(String);

fn error(e: impl std::fmt::Display) -> ErrorInfra {
    ErrorInfra::de(ErrorArgon(e.to_string()))
}

pub struct Argon;

impl HashContrasenas for Argon {
    async fn hashear(&self, contrasena: &Contrasena) -> ResultadoInfra<String> {
        let clara = contrasena.exponer().to_owned();
        tokio::task::spawn_blocking(move || {
            let sal = SaltString::generate(&mut OsRng);
            Argon2::default()
                .hash_password(clara.as_bytes(), &sal)
                .map(|h| h.to_string())
                .map_err(error)
        })
        .await
        .map_err(error)?
    }

    async fn verificar(&self, contrasena: &Contrasena, hash: &str) -> ResultadoInfra<bool> {
        let (clara, hash) = (contrasena.exponer().to_owned(), hash.to_owned());
        tokio::task::spawn_blocking(move || {
            let h = PasswordHash::new(&hash).map_err(error)?;
            Ok(Argon2::default().verify_password(clara.as_bytes(), &h).is_ok())
        })
        .await
        .map_err(error)?
    }
}

#[cfg(test)]
mod pruebas {
    #![allow(clippy::unwrap_used)]
    use super::*;

    #[tokio::test]
    async fn hashea_y_verifica() {
        let c = Contrasena::nueva("catastro-coatza-2026".into()).unwrap();
        let h = Argon.hashear(&c).await.unwrap();
        assert!(h.starts_with("$argon2id$"));
        assert!(Argon.verificar(&c, &h).await.unwrap());
        let otra = Contrasena::nueva("otra-contrasena-larga".into()).unwrap();
        assert!(!Argon.verificar(&otra, &h).await.unwrap());
    }
}
