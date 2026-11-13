//! Correo transaccional con Resend (ADR-0002) y un doble en memoria.
//! Nunca se registra el destinatario ni el cuerpo: solo el asunto.

use std::sync::Mutex;
use std::time::Duration;

use catastro_core::puertos::{Correos, ErrorInfra, MensajeCorreo, ResultadoInfra};
use serde_json::json;

pub struct Resend {
    http: reqwest::Client,
    url: String,
    llave: String,
    remitente: String,
}

impl Resend {
    pub fn nuevo(llave: String, remitente: String) -> Self {
        Self::con_url("https://api.resend.com".into(), llave, remitente)
    }

    /// Para apuntar a un servidor de prueba.
    pub fn con_url(url: String, llave: String, remitente: String) -> Self {
        let http = reqwest::Client::builder()
            .timeout(Duration::from_secs(5))
            .build()
            .unwrap_or_default();
        Self {
            http,
            url,
            llave,
            remitente,
        }
    }
}

impl Correos for Resend {
    async fn enviar(&self, m: &MensajeCorreo) -> ResultadoInfra<()> {
        self.http
            .post(format!("{}/emails", self.url))
            .bearer_auth(&self.llave)
            .json(&json!({ "from": self.remitente, "to": [m.para.as_str()], "subject": m.asunto, "html": m.html }))
            .send()
            .await
            .and_then(reqwest::Response::error_for_status)
            .map_err(ErrorInfra::de)?;
        tracing::info!(asunto = %m.asunto, "correo enviado");
        Ok(())
    }
}

/// Doble para pruebas y para local sin llave: guarda lo "enviado".
#[derive(Default)]
pub struct CorreoFalso(pub Mutex<Vec<MensajeCorreo>>);

impl Correos for CorreoFalso {
    async fn enviar(&self, m: &MensajeCorreo) -> ResultadoInfra<()> {
        tracing::info!(asunto = %m.asunto, "correo NO enviado (doble falso)");
        self.0.lock().unwrap_or_else(|e| e.into_inner()).push(m.clone());
        Ok(())
    }
}

#[cfg(test)]
mod pruebas {
    #![allow(clippy::unwrap_used)]
    use super::*;
    use axum::Json;
    use axum::http::{HeaderMap, StatusCode};
    use axum::routing::post;
    use catastro_core::Correo;
    use serde_json::Value;

    #[tokio::test]
    async fn manda_lo_que_resend_espera_y_propaga_errores() {
        let app = axum::Router::new().route(
            "/emails",
            post(|h: HeaderMap, Json(c): Json<Value>| async move {
                let ok = h["authorization"] == "Bearer re_prueba"
                    && c["to"][0] == "ana@correo.mx"
                    && c["subject"] == "Verifica tu correo"
                    && c["from"] == "Catastro <no@x.mx>";
                if ok {
                    StatusCode::OK
                } else {
                    StatusCode::UNPROCESSABLE_ENTITY
                }
            }),
        );
        let escucha = tokio::net::TcpListener::bind("127.0.0.1:0").await.unwrap();
        let url = format!("http://{}", escucha.local_addr().unwrap());
        tokio::spawn(async move { axum::serve(escucha, app).await });

        let m = MensajeCorreo {
            para: Correo::nuevo("ana@correo.mx").unwrap(),
            asunto: "Verifica tu correo".into(),
            html: "<p>hola</p>".into(),
        };
        let bien = Resend::con_url(url.clone(), "re_prueba".into(), "Catastro <no@x.mx>".into());
        assert!(bien.enviar(&m).await.is_ok());
        let mal = Resend::con_url(url, "re_otra".into(), "Catastro <no@x.mx>".into());
        assert!(mal.enviar(&m).await.is_err(), "un 4xx es error, no éxito silencioso");
    }
}
