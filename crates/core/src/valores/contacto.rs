//! Correo y celular de la cuenta (RF-CTA-01, RF-CTA-04).

use std::fmt;

use serde::{Deserialize, Serialize};

use super::ErrorValor;

/// Correo normalizado a minúsculas (la columna es `citext`).
// ponytail: validación sintáctica básica; la prueba real es el enlace de verificación (RF-CTA-04).
#[derive(Debug, Clone, PartialEq, Eq, Hash, Serialize, Deserialize)]
#[serde(try_from = "String", into = "String")]
pub struct Correo(String);

impl Correo {
    pub fn nuevo(texto: &str) -> Result<Self, ErrorValor> {
        let c = texto.trim().to_lowercase();
        let valido = c.len() <= 254
            && !c.contains(char::is_whitespace)
            && matches!(c.split_once('@'), Some((local, dominio))
                if !local.is_empty() && local.len() <= 64 && !dominio.contains('@')
                && dominio.contains('.') && !dominio.starts_with('.') && !dominio.ends_with('.')
                && !dominio.contains(".."));
        if valido {
            Ok(Correo(c))
        } else {
            Err(ErrorValor("El correo no es válido"))
        }
    }

    pub fn as_str(&self) -> &str {
        &self.0
    }
}

/// Celular mexicano en formato `+52` + 10 dígitos (como lo exige la BD).
#[derive(Debug, Clone, PartialEq, Eq, Hash, Serialize, Deserialize)]
#[serde(try_from = "String", into = "String")]
pub struct Celular(String);

impl Celular {
    /// Acepta `2291234567`, `229 123 4567`, `+52 229-123-4567`…
    pub fn nuevo(texto: &str) -> Result<Self, ErrorValor> {
        let digitos: String = texto.chars().filter(char::is_ascii_digit).collect();
        let nacional = match digitos.len() {
            10 => digitos,
            12 if digitos.starts_with("52") => digitos[2..].to_owned(),
            _ => return Err(ErrorValor("El celular debe tener 10 dígitos")),
        };
        Ok(Celular(format!("+52{nacional}")))
    }

    pub fn as_str(&self) -> &str {
        &self.0
    }
}

macro_rules! texto {
    ($t:ident, $ctor:ident) => {
        impl TryFrom<String> for $t {
            type Error = ErrorValor;
            fn try_from(s: String) -> Result<Self, Self::Error> {
                $t::$ctor(&s)
            }
        }
        impl From<$t> for String {
            fn from(v: $t) -> Self {
                v.0
            }
        }
        impl fmt::Display for $t {
            fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
                f.write_str(&self.0)
            }
        }
    };
}
texto!(Correo, nuevo);
texto!(Celular, nuevo);

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn correo() {
        assert_eq!(
            Correo::nuevo(" Ana.Perez@Correo.MX ").unwrap().as_str(),
            "ana.perez@correo.mx"
        );
        for malo in [
            "ana",
            "ana@",
            "@correo.mx",
            "ana@correo",
            "ana@@correo.mx",
            "a na@correo.mx",
            "ana@correo..mx",
        ] {
            assert!(Correo::nuevo(malo).is_err(), "{malo}");
        }
    }

    #[test]
    fn celular_normaliza_a_mas_52() {
        for bueno in ["2291234567", "229 123 4567", "+52 229-123-4567", "522291234567"] {
            assert_eq!(Celular::nuevo(bueno).unwrap().as_str(), "+522291234567", "{bueno}");
        }
        assert!(Celular::nuevo("12345").is_err());
        assert!(Celular::nuevo("+1 229 123 4567").is_err());
    }
}
