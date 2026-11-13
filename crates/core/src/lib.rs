//! Reglas puras del Catastro: sin red, sin base de datos, sin reloj.
//! Lo que debe calcularse igual en la API (y, si un día hace falta, en el
//! navegador vía WASM) vive aquí, con sus pruebas.

pub mod dinero;

pub use dinero::{Dinero, ErrorDinero};
