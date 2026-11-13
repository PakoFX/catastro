//! Configuración desde variables de entorno (.env en local).

use std::net::SocketAddr;

use anyhow::{Context, Result};
use axum::http::HeaderValue;

#[derive(Debug, Clone)]
pub struct Config {
    pub direccion: SocketAddr,
    pub database_url: String,
    pub origenes_cors: Vec<HeaderValue>,
    /// Base de los enlaces que van en correos (verificación, recuperación).
    pub url_publica: String,
    /// Sin llave, los correos van al doble falso (solo se registra el asunto).
    pub resend_api_key: Option<String>,
    pub correo_remitente: String,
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
            url_publica: leer("URL_PUBLICA").unwrap_or_else(|_| "http://localhost:5173".into()),
            resend_api_key: leer("RESEND_API_KEY").ok().filter(|k| !k.is_empty()),
            correo_remitente: leer("CORREO_REMITENTE")
                .unwrap_or_else(|_| "Catastro Coatzacoalcos <no-responder@catastro.example>".into()),
        })
    }
}

fn leer(nombre: &str) -> Result<String> {
    std::env::var(nombre).with_context(|| format!("falta la variable de entorno {nombre}"))
}
