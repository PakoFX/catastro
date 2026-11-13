//! Clave catastral de 22 dígitos (ERS §1.3):
//! zona(2) municipio(3) localidad(4) región(2) manzana(3) lote(3) nivel(2) departamento(2) dígito(1).
// ponytail: dígito verificador PROVISIONAL (Luhn sobre los 21 anteriores). El
// algoritmo real está pendiente con el ingeniero (ERS §12.2); cambia solo aquí,
// sin migración (ERS §6.4).

use std::fmt;

use serde::{Deserialize, Serialize};

use super::ErrorValor;

#[derive(Debug, Clone, PartialEq, Eq, Hash, PartialOrd, Ord, Serialize, Deserialize)]
#[serde(try_from = "String", into = "String")]
pub struct ClaveCatastral(String);

/// Componentes tal como viven en `cartografia.predio`.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct PartesClave {
    pub zona: String,
    pub municipio: String,
    pub localidad: String,
    pub region: String,
    pub manzana: String,
    pub lote: String,
    pub nivel: String,
    pub departamento: String,
}

const ANCHOS: [usize; 8] = [2, 3, 4, 2, 3, 3, 2, 2];

impl ClaveCatastral {
    /// Valida una clave completa de 22 dígitos, incluido su dígito verificador.
    pub fn nueva(texto: &str) -> Result<Self, ErrorValor> {
        let t = texto.trim();
        if t.len() != 22 || !t.bytes().all(|b| b.is_ascii_digit()) {
            return Err(ErrorValor("La clave catastral debe tener 22 dígitos"));
        }
        if digito_verificador(&t[..21]) != t.as_bytes()[21] - b'0' {
            return Err(ErrorValor("El dígito verificador de la clave catastral no coincide"));
        }
        Ok(ClaveCatastral(t.to_owned()))
    }

    /// Arma la clave desde sus partes y calcula el dígito verificador (alta de predio).
    pub fn componer(p: &PartesClave) -> Result<Self, ErrorValor> {
        let partes = [
            &p.zona,
            &p.municipio,
            &p.localidad,
            &p.region,
            &p.manzana,
            &p.lote,
            &p.nivel,
            &p.departamento,
        ];
        if partes
            .iter()
            .zip(ANCHOS)
            .any(|(s, n)| s.len() != n || !s.bytes().all(|b| b.is_ascii_digit()))
        {
            return Err(ErrorValor(
                "Alguna parte de la clave catastral no tiene el ancho correcto",
            ));
        }
        let base: String = partes.iter().map(|s| s.as_str()).collect();
        let dv = digito_verificador(&base);
        Ok(ClaveCatastral(format!("{base}{dv}")))
    }

    pub fn as_str(&self) -> &str {
        &self.0
    }
}

/// Luhn (mod 10): duplica cada segundo dígito desde la derecha.
fn digito_verificador(digitos: &str) -> u8 {
    let suma: u32 = digitos
        .bytes()
        .rev()
        .enumerate()
        .map(|(i, b)| {
            let d = u32::from(b - b'0') * if i % 2 == 0 { 2 } else { 1 };
            if d > 9 { d - 9 } else { d }
        })
        .sum();
    ((10 - suma % 10) % 10) as u8
}

impl TryFrom<String> for ClaveCatastral {
    type Error = ErrorValor;
    fn try_from(s: String) -> Result<Self, Self::Error> {
        ClaveCatastral::nueva(&s)
    }
}

impl From<ClaveCatastral> for String {
    fn from(c: ClaveCatastral) -> Self {
        c.0
    }
}

impl fmt::Display for ClaveCatastral {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.0)
    }
}

#[cfg(test)]
mod pruebas {
    use super::*;

    fn partes() -> PartesClave {
        PartesClave {
            zona: "01".into(),
            municipio: "040".into(),
            localidad: "0001".into(),
            region: "01".into(),
            manzana: "001".into(),
            lote: "001".into(),
            nivel: "00".into(),
            departamento: "00".into(),
        }
    }

    #[test]
    fn componer_y_validar_ida_y_vuelta() {
        let c = ClaveCatastral::componer(&partes()).unwrap();
        assert_eq!(c.as_str().len(), 22);
        assert_eq!(ClaveCatastral::nueva(c.as_str()).unwrap(), c);
    }

    #[test]
    fn rechaza_digito_y_formato() {
        let c = ClaveCatastral::componer(&partes()).unwrap();
        let mut mala = c.as_str()[..21].to_owned();
        mala.push(if c.as_str().ends_with('9') { '0' } else { '9' });
        assert!(ClaveCatastral::nueva(&mala).is_err());
        assert!(ClaveCatastral::nueva("123").is_err());
        assert!(
            ClaveCatastral::componer(&PartesClave {
                lote: "1".into(),
                ..partes()
            })
            .is_err()
        );
    }
}
