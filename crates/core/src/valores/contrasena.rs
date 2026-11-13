//! Contraseña en claro, solo de paso hacia el hash (RF-CTA-03: al menos 12 caracteres).
//! No implementa `Display`, `Serialize` ni `Clone`, y su `Debug` no la muestra:
//! así no puede terminar en un log ni en una respuesta por accidente.

use std::fmt;

use super::ErrorValor;

pub struct Contrasena(String);

impl Contrasena {
    pub const MINIMO: usize = 12;
    pub const MAXIMO: usize = 128;

    pub fn nueva(texto: String) -> Result<Self, ErrorValor> {
        match texto.chars().count() {
            n if n < Self::MINIMO => Err(ErrorValor("La contraseña debe tener al menos 12 caracteres")),
            n if n > Self::MAXIMO => Err(ErrorValor("La contraseña no puede pasar de 128 caracteres")),
            _ => Ok(Contrasena(texto)),
        }
    }

    /// Solo para el puerto que la hashea.
    pub fn exponer(&self) -> &str {
        &self.0
    }
}

impl fmt::Debug for Contrasena {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str("Contrasena(***)")
    }
}

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn longitud_y_debug_oculto() {
        assert!(Contrasena::nueva("corta".into()).is_err());
        let c = Contrasena::nueva("ñandú-catastro-2026".into()).unwrap();
        assert_eq!(format!("{c:?}"), "Contrasena(***)");
        assert_eq!(c.exponer(), "ñandú-catastro-2026");
    }
}
