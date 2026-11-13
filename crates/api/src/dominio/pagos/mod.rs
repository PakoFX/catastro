//! Pagos (RF-PAG): webhook de Openpay y su bandeja.

pub mod modelo;
pub mod servicio;

use axum::Json;
use axum::extract::{FromRequestParts, Query, State};
use axum::http::request::Parts;
use axum::http::{StatusCode, header};
use axum::response::{IntoResponse, Response};
use catastro_core::Pagina;
use std::collections::BTreeMap;
use utoipa_axum::{router::OpenApiRouter, routes};

use crate::app::AppState;
use crate::error::{AppError, Problema, Resultado};
use crate::infra::postgres::Pg;
use crate::sesion::{RequestId, Sesion};
use modelo::{ConsultaPagina, EventoOpenpay, PaginaWebhooks};

pub fn router() -> OpenApiRouter<AppState> {
    OpenApiRouter::new()
        .routes(routes!(webhook_openpay))
        .routes(routes!(listar_webhooks))
}

/// Basic Auth del webhook (`OPENPAY_WEBHOOK_USER`/`_PASSWORD`). Va antes que el
/// cuerpo: sin credenciales no se lee ni se valida nada.
pub struct WebhookAutenticado;

impl FromRequestParts<AppState> for WebhookAutenticado {
    type Rejection = Response;

    async fn from_request_parts(parts: &mut Parts, estado: &AppState) -> Result<Self, Response> {
        let encabezado = parts
            .headers
            .get(header::AUTHORIZATION)
            .and_then(|v| v.to_str().ok())
            .unwrap_or_default();
        match &estado.webhook_openpay {
            Some(c) if c.aceptan(encabezado) => Ok(WebhookAutenticado),
            otro => {
                if otro.is_none() {
                    tracing::warn!("webhook de Openpay sin OPENPAY_WEBHOOK_USER/PASSWORD: se rechaza");
                }
                Err((
                    [(header::WWW_AUTHENTICATE, r#"Basic realm="openpay""#)],
                    AppError::NoAutenticado,
                )
                    .into_response())
            }
        }
    }
}

/// Un `transaction.id` de Openpay: letras y dígitos. Lo demás se rechaza antes de guardarlo.
fn es_id_openpay(id: &str) -> bool {
    !id.is_empty() && id.len() <= 64 && id.bytes().all(|b| b.is_ascii_alphanumeric())
}

fn invalido(campo: &str, mensaje: &str) -> AppError {
    AppError::Validacion(BTreeMap::from([(campo.to_owned(), mensaje.to_owned())]))
}

/// Webhook de Openpay (RF-PAG-05). Público, autenticado con HTTP Basic.
///
/// - `verification`: registra el código (se ve en `GET /webhooks` y en el registro) y responde 200.
/// - Eventos con `transaction.id`: se guardan en la bandeja (idempotente por tipo + id) y se
///   encola la re-consulta del cargo. El cuerpo NUNCA cambia estados.
/// - Eventos sin `transaction` (payouts, etc.): 200 y se ignoran.
#[utoipa::path(
    post, path = "/openpay/webhook", tag = "pagos", request_body = EventoOpenpay,
    security(("basic_openpay" = [])),
    responses(
        (status = 200, description = "Recibido (también si ya había llegado antes)"),
        (status = 401, body = Problema, content_type = "application/problem+json", description = "Basic Auth incorrecta"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Cuerpo sin la forma de un evento de Openpay"),
    )
)]
async fn webhook_openpay(
    _: WebhookAutenticado,
    State(estado): State<AppState>,
    RequestId(ctx): RequestId,
    Json(cuerpo): Json<serde_json::Value>,
) -> Resultado<StatusCode> {
    let evento: EventoOpenpay =
        serde_json::from_value(cuerpo.clone()).map_err(|_| invalido("type", "No es un evento de Openpay"))?;
    let crudo = cuerpo.to_string();
    let pg = Pg(estado.pool.clone());

    if evento.tipo == servicio::VERIFICACION {
        let codigo = evento
            .verification_code
            .filter(|c| es_id_openpay(c))
            .ok_or_else(|| invalido("verification_code", "Falta el código de verificación"))?;
        // No es secreto: hay que copiarlo al panel de Openpay para activar el webhook.
        tracing::info!(codigo = %codigo, "webhook de Openpay: código de verificación recibido");
        servicio::recibir_verificacion(&pg, &ctx, &codigo, &crudo).await?;
        return Ok(StatusCode::OK);
    }

    let Some(transaccion) = evento.transaction else {
        tracing::info!(tipo = %evento.tipo, "webhook de Openpay sin transacción: se ignora");
        return Ok(StatusCode::OK);
    };
    if !es_id_openpay(&transaccion.id) || evento.tipo.len() > 64 {
        return Err(invalido("transaction.id", "Identificador de cargo inválido"));
    }
    let nuevo = servicio::recibir_evento(&pg, &ctx, &evento.tipo, &transaccion.id, &crudo).await?;
    tracing::info!(tipo = %evento.tipo, openpay_id = %transaccion.id, nuevo, "webhook de Openpay recibido");
    Ok(StatusCode::OK)
}

/// Bandeja del webhook, más recientes primero. Sin el cuerpo del evento.
///
/// Permiso: `webhook:leer:todos` (ADM y CAJ).
#[utoipa::path(
    get, path = "/webhooks", tag = "pagos", params(ConsultaPagina),
    responses(
        (status = 200, body = PaginaWebhooks),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn listar_webhooks(
    State(estado): State<AppState>,
    s: Sesion,
    Query(q): Query<ConsultaPagina>,
) -> Resultado<Json<PaginaWebhooks>> {
    s.exigir("webhook:leer:todos")?;
    let pagina = Pagina::nueva(q.pagina, q.por_pagina);
    let (elementos, total) = servicio::listar_webhooks(&Pg(estado.pool.clone()), &s.ctx, pagina).await?;
    Ok(Json(PaginaWebhooks {
        elementos: elementos.into_iter().map(Into::into).collect(),
        total,
    }))
}
