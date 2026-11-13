//! Dónde viven los archivos subidos: R2 si hay credenciales; si no, en memoria
//! (pruebas y desarrollo sin R2; se pierden al reiniciar).

use std::collections::HashMap;
use std::sync::{Arc, Mutex};

use catastro_core::puertos::{Almacenamiento, ErrorInfra, ResultadoInfra};

use super::r2::R2;

#[derive(Clone)]
pub enum Archivos {
    R2(Box<R2>),
    Memoria(Arc<Mutex<HashMap<String, Vec<u8>>>>),
}

#[derive(Debug, thiserror::Error)]
#[error("archivos: {0}")]
struct ErrorArchivos(&'static str);

impl Archivos {
    pub fn desde_entorno() -> Self {
        match R2::desde_entorno() {
            Ok(r) => Archivos::R2(Box::new(r)),
            Err(_) => {
                tracing::warn!("sin R2_*: los documentos se guardan en memoria y se pierden al reiniciar");
                Archivos::memoria()
            }
        }
    }

    pub fn memoria() -> Self {
        Archivos::Memoria(Arc::default())
    }

    pub async fn guardar(&self, llave: &str, mime: &str, datos: Vec<u8>) -> ResultadoInfra<()> {
        match self {
            Archivos::R2(r) => r.guardar(llave, mime, datos).await,
            Archivos::Memoria(m) => {
                m.lock()
                    .map_err(|_| ErrorInfra::de(ErrorArchivos("candado envenenado")))?
                    .insert(llave.to_owned(), datos);
                Ok(())
            }
        }
    }

    pub async fn leer(&self, llave: &str) -> ResultadoInfra<Vec<u8>> {
        match self {
            Archivos::R2(r) => r.leer(llave).await,
            Archivos::Memoria(m) => m
                .lock()
                .map_err(|_| ErrorInfra::de(ErrorArchivos("candado envenenado")))?
                .get(llave)
                .cloned()
                .ok_or_else(|| ErrorInfra::de(ErrorArchivos("no existe"))),
        }
    }
}
