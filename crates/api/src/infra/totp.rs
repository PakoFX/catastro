//! Segundo factor TOTP (RFC 6238: SHA-1, 6 dígitos, 30 s, ±1 paso), compatible
//! con cualquier app autenticadora. El secreto se guarda cifrado con AES-256-GCM
//! (`totp_secreto_cifrado` = nonce ‖ cifrado); la llave vive en `TOTP_LLAVE`.

use aes_gcm::aead::{Aead, AeadCore, KeyInit, OsRng};
use aes_gcm::{Aes256Gcm, Key, Nonce};
use totp_rs::{Algorithm, Secret, TOTP};

#[derive(Debug, thiserror::Error)]
pub enum ErrorTotp {
    #[error("TOTP_LLAVE debe tener 64 caracteres hexadecimales (openssl rand -hex 32)")]
    Llave,
    #[error("secreto TOTP inválido")]
    Secreto,
    #[error("no se pudo cifrar o descifrar el secreto")]
    Cifrado,
}

#[derive(Clone)]
pub struct Totp {
    aes: Aes256Gcm,
}

impl Totp {
    pub fn desde_hex(llave: &str) -> Result<Self, ErrorTotp> {
        let bytes: Vec<u8> = (0..llave.len())
            .step_by(2)
            .map(|i| llave.get(i..i + 2).and_then(|h| u8::from_str_radix(h, 16).ok()))
            .collect::<Option<_>>()
            .ok_or(ErrorTotp::Llave)?;
        let llave: [u8; 32] = bytes.try_into().map_err(|_| ErrorTotp::Llave)?;
        Ok(Totp {
            aes: Aes256Gcm::new(&Key::<Aes256Gcm>::from(llave)),
        })
    }

    /// Secreto nuevo en base32 y su URI `otpauth://` para el QR.
    pub fn nuevo_secreto(cuenta: &str) -> (String, String) {
        let b32 = Secret::generate_secret().to_encoded().to_string();
        let uri = format!(
            "otpauth://totp/Catastro%20Coatzacoalcos:{cuenta}?secret={b32}&issuer=Catastro%20Coatzacoalcos&algorithm=SHA1&digits=6&period=30"
        );
        (b32, uri)
    }

    /// ¿El código corresponde al secreto en `unix` (segundos)? Acepta ±30 s de desfase.
    pub fn verificar(secreto_b32: &str, codigo: &str, unix: u64) -> Result<bool, ErrorTotp> {
        let bytes = Secret::Encoded(secreto_b32.to_owned())
            .to_bytes()
            .map_err(|_| ErrorTotp::Secreto)?;
        let totp = TOTP::new_unchecked(Algorithm::SHA1, 6, 1, 30, bytes);
        Ok(codigo.len() == 6 && totp.check(codigo, unix))
    }

    pub fn cifrar(&self, secreto_b32: &str) -> Result<Vec<u8>, ErrorTotp> {
        let nonce = Aes256Gcm::generate_nonce(&mut OsRng);
        let mut salida = nonce.to_vec();
        salida.extend(
            self.aes
                .encrypt(&nonce, secreto_b32.as_bytes())
                .map_err(|_| ErrorTotp::Cifrado)?,
        );
        Ok(salida)
    }

    pub fn descifrar(&self, guardado: &[u8]) -> Result<String, ErrorTotp> {
        if guardado.len() < 12 {
            return Err(ErrorTotp::Cifrado);
        }
        let (nonce, cifrado) = guardado.split_at(12);
        let nonce: [u8; 12] = nonce.try_into().map_err(|_| ErrorTotp::Cifrado)?;
        let claro = self
            .aes
            .decrypt(&Nonce::from(nonce), cifrado)
            .map_err(|_| ErrorTotp::Cifrado)?;
        String::from_utf8(claro).map_err(|_| ErrorTotp::Cifrado)
    }
}

#[cfg(test)]
mod pruebas {
    #![allow(clippy::unwrap_used)]
    use super::*;

    const LLAVE: &str = "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f";

    #[test]
    fn vector_del_rfc_6238() {
        // RFC 6238, apéndice B: secreto ASCII "12345678901234567890", T = 59 → 94287082 (8 dígitos).
        let b32 = Secret::Raw(b"12345678901234567890".to_vec()).to_encoded().to_string();
        assert!(Totp::verificar(&b32, "287082", 59).unwrap());
        assert!(!Totp::verificar(&b32, "287083", 59).unwrap());
        assert!(
            !Totp::verificar(&b32, "287082", 59 + 120).unwrap(),
            "fuera de la ventana"
        );
    }

    #[test]
    fn cifra_ida_y_vuelta_y_rechaza_alteraciones() {
        let t = Totp::desde_hex(LLAVE).unwrap();
        let (b32, uri) = Totp::nuevo_secreto("ana@correo.mx");
        assert!(uri.contains(&b32));
        let mut c = t.cifrar(&b32).unwrap();
        assert_eq!(t.descifrar(&c).unwrap(), b32);
        c[20] ^= 1;
        assert!(t.descifrar(&c).is_err(), "GCM detecta la alteración");
        assert!(Totp::desde_hex("corta").is_err());
    }
}
