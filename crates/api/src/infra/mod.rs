//! Implementaciones de los puertos de `catastro-core`.

pub mod argon;
pub mod postgres;
pub mod resend;

use catastro_core::puertos::Reloj;
use chrono::{DateTime, Utc};

pub struct RelojSistema;

impl Reloj for RelojSistema {
    fn ahora(&self) -> DateTime<Utc> {
        Utc::now()
    }
}
