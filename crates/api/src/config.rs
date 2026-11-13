//! Configuración desde variables de entorno (.env en local).

use std::net::SocketAddr;

use anyhow::{Context, Result};
use axum::http::HeaderValue;

#[derive(Debug, Clone)]
pub struct Config {
    pub direccion: SocketAddr,
    pub database_url: String,
    pub origenes_cors: Vec<HeaderValue>,
}

impl Config {
    pub fn desde_entorno() -> Result<Self> {
        let direccion = leer("API_DIRECCION")
            .unwrap_or_else(|_| "0.0.0.0:8080".into())
            .parse()
            .context("API_DIRECCION no es una dirección válida")?;
        let origenes_cors = leer("API_ORIGENES_CORS")
            .unwrap_or_default()
            .split(',')
            .filter(|o| !o.trim().is_empty())
            .map(|o| HeaderValue::from_str(o.trim()))
            .collect::<Result<_, _>>()
            .context("API_ORIGENES_CORS trae un origen inválido")?;
        Ok(Self {
            direccion,
            database_url: leer("DATABASE_URL")?,
            origenes_cors,
        })
    }
}

fn leer(nombre: &str) -> Result<String> {
    std::env::var(nombre).with_context(|| format!("falta la variable de entorno {nombre}"))
}
