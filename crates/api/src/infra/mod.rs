//! Implementaciones de los puertos de `catastro-core`.

pub mod archivos;
pub mod argon;
pub mod firma;
pub mod openpay;
pub mod pdf;
pub mod postgres;
pub mod r2;
pub mod resend;
pub mod totp;

use catastro_core::puertos::Reloj;
use chrono::{DateTime, Utc};

pub struct RelojSistema;

impl Reloj for RelojSistema {
    fn ahora(&self) -> DateTime<Utc> {
        Utc::now()
    }
}

use argon2::password_hash::rand_core::{OsRng, RngCore};
use catastro_core::puertos::Aleatorio;
use sha2::{Digest, Sha256};

/// Aleatoriedad del sistema operativo.
pub struct AleatorioSo;

impl Aleatorio for AleatorioSo {
    fn token(&self) -> String {
        let mut b = [0u8; 32];
        OsRng.fill_bytes(&mut b);
        b.iter().map(|x| format!("{x:02x}")).collect()
    }

    fn codigo_6(&self) -> String {
        // ponytail: sesgo de módulo de ~0.02 %, irrelevante para un código de un uso con expiración.
        format!("{:06}", OsRng.next_u32() % 1_000_000)
    }
}

/// Lo que se guarda de un token: nunca el token.
pub fn sha256(texto: &str) -> [u8; 32] {
    Sha256::digest(texto.as_bytes()).into()
}

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn tokens_y_codigos() {
        let (a, b) = (AleatorioSo.token(), AleatorioSo.token());
        assert_eq!(a.len(), 64);
        assert_ne!(a, b);
        let c = AleatorioSo.codigo_6();
        assert!(c.len() == 6 && c.bytes().all(|x| x.is_ascii_digit()));
        assert_ne!(sha256(&a), sha256(&b));
    }
}
