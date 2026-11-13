//! Value objects: si el valor existe, es válido. Constructores que validan,
//! campos privados, igualdad por valor. Nunca `String`/`f64` sueltos para
//! datos con reglas.

mod clave_catastral;
mod contacto;
mod contrasena;
mod curp;
mod dinero;
mod rfc;

pub use clave_catastral::{ClaveCatastral, PartesClave};
pub use contacto::{Celular, Correo};
pub use contrasena::Contrasena;
pub use curp::{Curp, Sexo};
pub use dinero::{Dinero, ErrorDinero};
pub use rfc::Rfc;

/// Error de un value object: un mensaje listo para mostrar junto al campo.
#[derive(Debug, Clone, PartialEq, Eq, thiserror::Error)]
#[error("{0}")]
pub struct ErrorValor(pub &'static str);

/// Fecha `AAMMDD` de CURP/RFC. El siglo lo decide quien llama.
pub(crate) fn fecha_aammdd(texto: &str, siglo: i32) -> Option<chrono::NaiveDate> {
    let n = |r: std::ops::Range<usize>| texto.get(r)?.parse::<u32>().ok();
    chrono::NaiveDate::from_ymd_opt(siglo + n(0..2)? as i32, n(2..4)?, n(4..6)?)
}
