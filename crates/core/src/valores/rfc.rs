//! RFC: validación estructural (13 = persona física, 12 = persona moral).
// ponytail: sin dígito verificador de la homoclave (algoritmo del SAT); la
// ERS solo pide validación estructural. Se agrega aquí si se necesita.

use std::fmt;

use serde::{Deserialize, Serialize};

use super::{ErrorValor, fecha_aammdd};

#[derive(Debug, Clone, PartialEq, Eq, Hash, Serialize, Deserialize)]
#[serde(try_from = "String", into = "String")]
pub struct Rfc(String);

impl Rfc {
    pub fn nuevo(texto: &str) -> Result<Self, ErrorValor> {
        let r = texto.trim().to_uppercase();
        let chars: Vec<char> = r.chars().collect();
        let letras = match chars.len() {
            13 => 4,
            12 => 3,
            _ => {
                return Err(ErrorValor(
                    "El RFC debe tener 12 (persona moral) o 13 (persona física) caracteres",
                ));
            }
        };
        let fecha: String = chars[letras..letras + 6].iter().collect();
        let ok = chars[..letras]
            .iter()
            .all(|c| c.is_ascii_uppercase() || *c == '&' || *c == 'Ñ')
            && fecha.chars().all(|c| c.is_ascii_digit())
            && chars[letras + 6..]
                .iter()
                .all(|c| c.is_ascii_uppercase() || c.is_ascii_digit());
        if !ok {
            return Err(ErrorValor("El RFC no tiene un formato válido"));
        }
        // El siglo no se sabe; basta con que el día exista en algún siglo (29 de febrero: 2000).
        if fecha_aammdd(&fecha, 2000).is_none() && fecha_aammdd(&fecha, 1900).is_none() {
            return Err(ErrorValor("La fecha del RFC no existe"));
        }
        Ok(Rfc(r))
    }

    pub fn es_persona_moral(&self) -> bool {
        self.0.chars().count() == 12
    }

    pub fn as_str(&self) -> &str {
        &self.0
    }
}

impl TryFrom<String> for Rfc {
    type Error = ErrorValor;
    fn try_from(s: String) -> Result<Self, Self::Error> {
        Rfc::nuevo(&s)
    }
}

impl From<Rfc> for String {
    fn from(r: Rfc) -> Self {
        r.0
    }
}

impl fmt::Display for Rfc {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.0)
    }
}

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn fisica_y_moral() {
        assert!(!Rfc::nuevo("GODE561231GR8").unwrap().es_persona_moral());
        assert!(Rfc::nuevo("ABC990101AB1").unwrap().es_persona_moral());
        assert!(Rfc::nuevo("ÑAB990101AB1").is_ok(), "la Ñ es válida");
    }

    #[test]
    fn rechaza_formato_y_fecha() {
        assert!(Rfc::nuevo("GODE561331GR8").is_err(), "mes 13");
        assert!(Rfc::nuevo("GOD1561231GR8").is_err());
        assert!(Rfc::nuevo("GODE56123").is_err());
    }
}
