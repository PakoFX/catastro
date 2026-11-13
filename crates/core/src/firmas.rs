//! Firma de documentos emitidos (RF-43): Ed25519 sobre una carga canónica.
//!
//! La carga es JSON con las llaves en orden alfabético y sin espacios (lo que da
//! `serde_json` sin `preserve_order`). El QR lleva el UUID público y la firma; el
//! verificador recompone la carga desde la BD y la comprueba con la clave pública.
//! Firmar y verificar son cálculo puro; la llave privada la guarda el adaptador.

use chrono::NaiveDate;
use ed25519_dalek::{Signature, Signer, SigningKey, Verifier, VerifyingKey};
use serde::{Deserialize, Serialize};
use uuid::Uuid;

/// Lo que se firma. Cambiar un solo campo (o el PDF, vía su SHA-256) invalida la firma.
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct CargaFirmada {
    pub uuid: Uuid,
    /// `cedula`, `no_adeudo`, `recibo_oficial`, `orden_pago`, `acuse`.
    pub tipo: String,
    pub folio: String,
    /// Clave catastral del predio, si el documento es de un predio.
    pub clave: Option<String>,
    /// SHA-256 del PDF en hexadecimal.
    pub sha256: String,
    /// `None` = sin vencimiento (recibo, acuse).
    pub vigente_hasta: Option<NaiveDate>,
    pub kid: String,
}

impl CargaFirmada {
    /// Bytes exactos que se firman.
    pub fn canonica(&self) -> Vec<u8> {
        // `to_value` pasa por `Map` (BTreeMap): llaves ordenadas. Un struct no falla al serializar.
        let valor = serde_json::to_value(self).unwrap_or_default();
        serde_json::to_vec(&valor).unwrap_or_default()
    }
}

/// Firma con una llave privada de 32 bytes.
pub fn firmar(llave_privada: &[u8; 32], carga: &[u8]) -> [u8; 64] {
    SigningKey::from_bytes(llave_privada).sign(carga).to_bytes()
}

/// Clave pública (32 bytes) de una llave privada.
pub fn clave_publica(llave_privada: &[u8; 32]) -> [u8; 32] {
    SigningKey::from_bytes(llave_privada).verifying_key().to_bytes()
}

/// `true` solo si la firma es de esa clave pública sobre esos bytes exactos.
pub fn verificar(clave_publica: &[u8], carga: &[u8], firma: &[u8]) -> bool {
    let (Ok(cp), Ok(f)) = (<[u8; 32]>::try_from(clave_publica), <[u8; 64]>::try_from(firma)) else {
        return false;
    };
    VerifyingKey::from_bytes(&cp).is_ok_and(|v| v.verify(carga, &Signature::from_bytes(&f)).is_ok())
}

#[cfg(test)]
mod pruebas {
    use super::*;

    fn carga() -> CargaFirmada {
        CargaFirmada {
            uuid: Uuid::nil(),
            tipo: "recibo_oficial".into(),
            folio: "REC-2026-0000001".into(),
            clave: None,
            sha256: "ab".repeat(32),
            vigente_hasta: None,
            kid: "dev-2026-01".into(),
        }
    }

    #[test]
    fn canonica_ordena_llaves_y_no_lleva_espacios() {
        let texto = String::from_utf8(carga().canonica()).unwrap();
        assert!(
            texto.starts_with(r#"{"clave":null,"folio":"REC-2026-0000001","kid":"#),
            "{texto}"
        );
        assert!(!texto.contains(' '));
    }

    #[test]
    fn firma_y_verifica_y_rechaza_alteraciones() {
        let privada = [7u8; 32];
        let publica = clave_publica(&privada);
        let c = carga();
        let firma = firmar(&privada, &c.canonica());
        assert!(verificar(&publica, &c.canonica(), &firma));

        let mut alterada = c.clone();
        alterada.folio = "REC-2026-0000002".into();
        assert!(!verificar(&publica, &alterada.canonica(), &firma), "otro folio");
        let mut f2 = firma;
        f2[0] ^= 1;
        assert!(!verificar(&publica, &c.canonica(), &f2), "firma alterada");
        assert!(
            !verificar(&clave_publica(&[8u8; 32]), &c.canonica(), &firma),
            "otra llave"
        );
        assert!(!verificar(&publica, &c.canonica(), b"corta"));
    }
}
