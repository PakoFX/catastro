//! Configuración desde variables de entorno (.env en local).

use std::net::SocketAddr;

use anyhow::{Context, Result};
use axum::http::HeaderValue;

#[derive(Debug, Clone)]
pub struct Config {
    pub direccion: SocketAddr,
    pub database_url: String,
    /// Rol `catastro_publico` para el verificador del QR.
    pub database_url_publico: String,
    pub origenes_cors: Vec<HeaderValue>,
    /// Base de los enlaces que van en correos (verificación, recuperación).
    pub url_publica: String,
    /// Sin llave, los correos van al doble falso (solo se registra el asunto).
    pub resend_api_key: Option<String>,
    pub correo_remitente: String,
    /// Basic Auth que Openpay manda en cada webhook. Sin ella, el webhook responde 401 a todo.
    pub webhook_openpay: Option<CredencialesWebhook>,
}

/// Usuario y contraseña del webhook de Openpay (`OPENPAY_WEBHOOK_USER`/`_PASSWORD`).
#[derive(Clone)]
pub struct CredencialesWebhook {
    usuario: String,
    contrasena: String,
}

impl std::fmt::Debug for CredencialesWebhook {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.debug_struct("CredencialesWebhook").finish_non_exhaustive()
    }
}

impl CredencialesWebhook {
    /// `None` si falta alguno de los dos: un webhook sin contraseña no se acepta.
    pub fn nuevas(usuario: String, contrasena: String) -> Option<Self> {
        (!usuario.is_empty() && !contrasena.is_empty()).then_some(Self { usuario, contrasena })
    }

    /// Compara el encabezado `Authorization: Basic …` en tiempo constante (sobre
    /// SHA-256 de cada parte, así tampoco se filtra la longitud).
    pub fn aceptan(&self, authorization: &str) -> bool {
        use base64::Engine;
        use subtle::ConstantTimeEq;
        let Some(codificado) = authorization.strip_prefix("Basic ") else {
            return false;
        };
        let Ok(bytes) = base64::engine::general_purpose::STANDARD.decode(codificado.trim()) else {
            return false;
        };
        let Some((usuario, contrasena)) = std::str::from_utf8(&bytes).ok().and_then(|t| t.split_once(':')) else {
            return false;
        };
        let igual = |a: &str, b: &str| crate::infra::sha256(a).ct_eq(&crate::infra::sha256(b));
        (igual(usuario, &self.usuario) & igual(contrasena, &self.contrasena)).into()
    }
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
            database_url_publico: leer("DATABASE_URL_PUBLICO")?,
            origenes_cors,
            url_publica: leer("URL_PUBLICA").unwrap_or_else(|_| "http://localhost:5173".into()),
            resend_api_key: leer("RESEND_API_KEY").ok().filter(|k| !k.is_empty()),
            correo_remitente: leer("CORREO_REMITENTE")
                .unwrap_or_else(|_| "Catastro Coatzacoalcos <no-responder@catastro.example>".into()),
            webhook_openpay: CredencialesWebhook::nuevas(
                leer("OPENPAY_WEBHOOK_USER").unwrap_or_default(),
                leer("OPENPAY_WEBHOOK_PASSWORD").unwrap_or_default(),
            ),
        })
    }
}

fn leer(nombre: &str) -> Result<String> {
    std::env::var(nombre).with_context(|| format!("falta la variable de entorno {nombre}"))
}

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn basic_auth_del_webhook() {
        // "openpay:secreto" en base64.
        let c = CredencialesWebhook::nuevas("openpay".into(), "secreto".into()).unwrap_or_else(|| unreachable!());
        assert!(c.aceptan("Basic b3BlbnBheTpzZWNyZXRv"));
        assert!(!c.aceptan("Basic b3BlbnBheTpvdHJh"), "contraseña distinta");
        assert!(!c.aceptan("Bearer b3BlbnBheTpzZWNyZXRv"));
        assert!(!c.aceptan("Basic %%%"));
        assert!(CredencialesWebhook::nuevas("openpay".into(), String::new()).is_none());
    }
}
