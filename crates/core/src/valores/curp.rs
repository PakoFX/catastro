//! CURP (RF-CTA-05): estructura, fecha real, sexo, entidad y dígito verificador.
//! La consulta a RENAPO es aparte (puerto `ValidadorCurp`).

use std::fmt;

use chrono::NaiveDate;
use serde::{Deserialize, Serialize};

use super::{ErrorValor, fecha_aammdd};

#[derive(Debug, Clone, PartialEq, Eq, Hash, Serialize, Deserialize)]
#[serde(try_from = "String", into = "String")]
pub struct Curp(String);

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Sexo {
    Hombre,
    Mujer,
    NoBinario,
}

/// Entidades de nacimiento de RENAPO (NE = nacido en el extranjero).
const ENTIDADES: &[&str] = &[
    "AS", "BC", "BS", "CC", "CL", "CM", "CS", "CH", "DF", "DG", "GT", "GR", "HG", "JC", "MC", "MN", "MS", "NT", "NL",
    "OC", "PL", "QT", "QR", "SP", "SL", "SR", "TC", "TS", "TL", "VZ", "YN", "ZS", "NE",
];

fn fecha(c: &str) -> Option<NaiveDate> {
    let siglo = if c.as_bytes()[16].is_ascii_digit() { 1900 } else { 2000 };
    fecha_aammdd(&c[4..10], siglo)
}

const DICCIONARIO: &str = "0123456789ABCDEFGHIJKLMNÑOPQRSTUVWXYZ";

impl Curp {
    pub fn nueva(texto: &str) -> Result<Self, ErrorValor> {
        let c = texto.trim().to_uppercase();
        let b = c.as_bytes();
        let letra = |i: usize| b.get(i).is_some_and(u8::is_ascii_uppercase);
        let digito = |i: usize| b.get(i).is_some_and(u8::is_ascii_digit);

        if b.len() != 18 || !c.is_ascii() {
            return Err(ErrorValor("La CURP debe tener 18 caracteres"));
        }
        if !(letra(0) && matches!(b[1], b'A' | b'E' | b'I' | b'O' | b'U' | b'X') && letra(2) && letra(3))
            || !(4..10).all(digito)
            || !matches!(b[10], b'H' | b'M' | b'X')
            || !(13..16).all(letra)
            || !(letra(16) || digito(16))
            || !digito(17)
        {
            return Err(ErrorValor("La CURP no tiene un formato válido"));
        }
        if !ENTIDADES.contains(&&c[11..13]) {
            return Err(ErrorValor("La entidad de nacimiento de la CURP no existe"));
        }
        if fecha(&c).is_none() {
            return Err(ErrorValor("La fecha de nacimiento de la CURP no existe"));
        }
        if digito_verificador(&c[..17]) != b[17] - b'0' {
            return Err(ErrorValor("El dígito verificador de la CURP no coincide"));
        }
        Ok(Curp(c))
    }

    /// Siglo por el diferenciador (posición 17): dígito → 1900, letra → 2000.
    pub fn fecha_nacimiento(&self) -> NaiveDate {
        // `nueva` ya validó que la fecha existe.
        fecha(&self.0).unwrap_or(NaiveDate::MIN)
    }

    pub fn sexo(&self) -> Sexo {
        match self.0.as_bytes()[10] {
            b'H' => Sexo::Hombre,
            b'M' => Sexo::Mujer,
            _ => Sexo::NoBinario,
        }
    }

    /// Agrega el dígito verificador a los primeros 17 caracteres (datos sintéticos).
    pub fn completar(primeros17: &str) -> Result<Self, ErrorValor> {
        let base = primeros17.trim().to_uppercase();
        if base.len() != 17 {
            return Err(ErrorValor("Se esperan los primeros 17 caracteres de la CURP"));
        }
        Curp::nueva(&format!("{base}{}", digito_verificador(&base)))
    }

    pub fn as_str(&self) -> &str {
        &self.0
    }
}

/// Σ valor(c) × (18 − i) sobre los primeros 17; dígito = (10 − Σ mod 10) mod 10.
fn digito_verificador(primeros17: &str) -> u8 {
    let suma: usize = primeros17
        .chars()
        .enumerate()
        .map(|(i, c)| DICCIONARIO.chars().position(|d| d == c).unwrap_or(0) * (18 - i))
        .sum();
    ((10 - suma % 10) % 10) as u8
}

impl TryFrom<String> for Curp {
    type Error = ErrorValor;
    fn try_from(s: String) -> Result<Self, Self::Error> {
        Curp::nueva(&s)
    }
}

impl From<Curp> for String {
    fn from(c: Curp) -> Self {
        c.0
    }
}

impl fmt::Display for Curp {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.0)
    }
}

#[cfg(test)]
mod pruebas {
    use super::*;

    // CURP públicas de expresidentes: su dígito verificador es real.
    #[test]
    fn acepta_curps_reales() {
        for c in ["LOOA531113HTCPBN07", "PXNE660720HMCXTN06", "cahf620818hmnlnl09"] {
            assert!(Curp::nueva(c).is_ok(), "{c}");
        }
        let c = Curp::nueva("LOOA531113HTCPBN07").unwrap();
        assert_eq!(Some(c.fecha_nacimiento()), NaiveDate::from_ymd_opt(1953, 11, 13));
        assert_eq!(c.sexo(), Sexo::Hombre);
    }

    #[test]
    fn rechaza_lo_que_no_es_curp() {
        assert!(Curp::nueva("LOOA531113HTCPBN08").is_err(), "dígito verificador");
        assert!(Curp::nueva("LOOA531131HTCPBN07").is_err(), "fecha inexistente");
        assert!(Curp::nueva("LOOA531113HZZPBN07").is_err(), "entidad inexistente");
        assert!(Curp::nueva("LOOA531113").is_err(), "longitud");
    }

    #[test]
    fn completar_calcula_el_digito() {
        assert_eq!(
            Curp::completar("looa531113htcpbn0").unwrap().as_str(),
            "LOOA531113HTCPBN07"
        );
        assert!(Curp::completar("LOOA531113HTCPBN").is_err());
    }
}
