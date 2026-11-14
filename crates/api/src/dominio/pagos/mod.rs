//! Pagos (RF-PAG): webhook de Openpay y su bandeja.

pub mod modelo;
pub mod recibo;
pub mod servicio;

use axum::Json;
use axum::extract::{FromRequestParts, Path, Query, State};
use axum::http::request::Parts;
use axum::http::{StatusCode, header};
use axum::response::{IntoResponse, Response};
use catastro_core::ErrorDominio;
use catastro_core::Pagina;
use catastro_core::pagos::MetodoCargo;
use std::collections::BTreeMap;
use utoipa_axum::{router::OpenApiRouter, routes};

use crate::app::AppState;
use crate::error::{AppError, Problema, Resultado};
use crate::idempotencia::{self, ClaveIdempotencia};
use crate::infra::RelojSistema;
use crate::infra::postgres::Pg;
use crate::sesion::{RequestId, Sesion};
use modelo::{
    CargoCreado, ConsultaPagina, CorridaConciliacion, EventoOpenpay, PaginaWebhooks, PagoTramite, ReporteConciliacion,
    ResolucionDiscrepancia, SolicitudPago,
};

pub fn router() -> OpenApiRouter<AppState> {
    OpenApiRouter::new()
        .routes(routes!(webhook_openpay))
        .routes(routes!(listar_webhooks))
        .routes(routes!(pago_tramite))
        .routes(routes!(recibo_tramite))
        .routes(routes!(orden_pago_tramite))
        .routes(routes!(pagar_tramite))
        .routes(routes!(verificar_pago))
        .routes(routes!(reporte_conciliacion, conciliar_ahora))
        .routes(routes!(resolver_discrepancia))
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

// ---------------------------------------------------------------------
// Pago en línea del trámite (RF-PAG-01..05)
// ---------------------------------------------------------------------

const PAGAR: &str = "pago:pagar:propios";
const VER_PAGO: [&str; 3] = [PAGAR, "tramite:ver:todos", "pago:conciliar:todos"];

fn exigir_alguno(s: &Sesion, permisos: &[&str]) -> Resultado<()> {
    match permisos.iter().find(|p| s.exigir(p).is_ok()) {
        Some(_) => Ok(()),
        None => s.exigir(permisos[0]).map(|_| ()),
    }
}

/// PDF firmado del recibo oficial del trámite (RF-PAG-06). Lo descarga quien ve el trámite.
#[utoipa::path(
    get, path = "/tramites/{folio}/recibo", tag = "pagos",
    params(("folio" = String, Path, example = "CAT-2026-000123")),
    responses(
        (status = 200, content_type = "application/pdf", body = Vec<u8>),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json", description = "Sin trámite o aún sin recibo"),
    )
)]
async fn recibo_tramite(State(estado): State<AppState>, s: Sesion, Path(folio): Path<String>) -> Resultado<Response> {
    exigir_alguno(&s, &VER_PAGO)?;
    let (recibo, pdf) = servicio::pdf_recibo(&Pg(estado.pool.clone()), &estado.archivos, &s.ctx, &folio).await?;
    Ok((
        [
            (header::CONTENT_TYPE, "application/pdf".to_owned()),
            (
                header::CONTENT_DISPOSITION,
                format!("inline; filename=\"{recibo}.pdf\""),
            ),
        ],
        pdf,
    )
        .into_response())
}

/// PDF de la orden de pago pendiente (RF-PAG-01): línea de captura, referencia de tienda y CLABE.
/// No es comprobante. Lo descarga quien ve el trámite.
#[utoipa::path(
    get, path = "/tramites/{folio}/orden-pago", tag = "pagos",
    params(("folio" = String, Path, example = "CAT-2026-000123")),
    responses(
        (status = 200, content_type = "application/pdf", body = Vec<u8>),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json", description = "Sin trámite o sin orden pendiente"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "La orden venció"),
    )
)]
async fn orden_pago_tramite(
    State(estado): State<AppState>,
    s: Sesion,
    Path(folio): Path<String>,
) -> Resultado<Response> {
    exigir_alguno(&s, &VER_PAGO)?;
    let (folio_op, pdf) = servicio::pdf_orden(
        &Pg(estado.pool.clone()),
        &s.ctx,
        &estado.url_publica,
        chrono::Utc::now(),
        &folio,
    )
    .await?;
    Ok((
        [
            (header::CONTENT_TYPE, "application/pdf".to_owned()),
            (
                header::CONTENT_DISPOSITION,
                format!("inline; filename=\"{folio_op}.pdf\""),
            ),
        ],
        pdf,
    )
        .into_response())
}

/// Monto del trámite (desde la tarifa vigente, o el de su orden) y sus intentos de pago.
/// Lo ve quien ve el trámite.
#[utoipa::path(
    get, path = "/tramites/{folio}/pago", tag = "pagos",
    params(("folio" = String, Path, example = "CAT-2026-000123")),
    responses(
        (status = 200, body = PagoTramite),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Sin tarifa vigente"),
    )
)]
async fn pago_tramite(
    State(estado): State<AppState>,
    s: Sesion,
    Path(folio): Path<String>,
) -> Resultado<Json<PagoTramite>> {
    exigir_alguno(&s, &VER_PAGO)?;
    Ok(Json(
        servicio::estado_pago(&Pg(estado.pool.clone()), &s.ctx, &folio)
            .await?
            .into(),
    ))
}

/// Paga un trámite «por pagar» con tarjeta (token de Openpay.js + 3D Secure), SPEI o
/// tienda. Solo sandbox; nunca se reciben datos de tarjeta. La confirmación llega por
/// webhook o por «verificar», siempre re-consultando a Openpay. Permiso `pago:pagar:propios`.
#[utoipa::path(
    post, path = "/tramites/{folio}/pagos", tag = "pagos", request_body = SolicitudPago,
    params(
        ("folio" = String, Path, example = "CAT-2026-000123"),
        ("Idempotency-Key" = String, Header, description = "8 a 128 de [A-Za-z0-9_-]; un reintento con la misma clave recibe la misma respuesta sin volver a cobrar"),
    ),
    responses(
        (status = 201, body = CargoCreado),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json", description = "No eres quien lo solicitó"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "No está por pagar, ya hay un intento en curso o la misma clave sigue en proceso"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Método inválido, tarjeta rechazada o clave reusada con otro cuerpo"),
    )
)]
async fn pagar_tramite(
    State(estado): State<AppState>,
    s: Sesion,
    clave: ClaveIdempotencia,
    Path(folio): Path<String>,
    Json(p): Json<SolicitudPago>,
) -> Resultado<(StatusCode, Json<CargoCreado>)> {
    s.exigir(PAGAR)?;
    let pg = Pg(estado.pool.clone());
    let alcance = format!("POST /tramites/{folio}/pagos");
    idempotencia::una_vez(&pg, &s.ctx, &clave, &alcance, &p, || cobrar(&estado, &s, &folio, &p)).await
}

async fn cobrar(
    estado: &AppState,
    s: &Sesion,
    folio: &str,
    p: &SolicitudPago,
) -> Resultado<(StatusCode, Json<CargoCreado>)> {
    let metodo = match p.metodo.as_str() {
        "card" => {
            let falta = |c: &'static str| ErrorDominio::en(c, "Falta el dato de Openpay.js");
            MetodoCargo::Tarjeta {
                source_id: p
                    .source_id
                    .clone()
                    .filter(|v| !v.is_empty())
                    .ok_or_else(|| falta("source_id"))?,
                device_session_id: p
                    .device_session_id
                    .clone()
                    .filter(|v| !v.is_empty())
                    .ok_or_else(|| falta("device_session_id"))?,
                url_retorno: format!("{}/mis-tramites/{folio}/pago", estado.url_publica),
            }
        }
        "bank_account" => MetodoCargo::Spei,
        // La fecha la fija el servicio con la de la orden.
        "store" => MetodoCargo::Tienda {
            fecha_limite: chrono::DateTime::<chrono::Utc>::MIN_UTC,
        },
        _ => return Err(ErrorDominio::en("metodo", "card, bank_account o store").into()),
    };
    let r = servicio::pagar(
        &Pg(estado.pool.clone()),
        &estado.pasarela,
        &RelojSistema,
        &s.ctx,
        folio,
        metodo,
    )
    .await?;
    Ok((
        StatusCode::CREATED,
        Json(CargoCreado {
            openpay_id: r.cargo.openpay_id,
            metodo: r.metodo.as_str().into(),
            estado: r.cargo.estado.as_str().into(),
            monto: r.cargo.monto,
            referencia: r.cargo.referencia,
            url_comprobante: r.cargo.url_comprobante,
            url_3ds: r.cargo.url_3ds,
        }),
    ))
}

/// «Ya pagué»: re-consulta el cargo a Openpay y aplica lo que diga (igual que el webhook).
/// Regresa el estado del pago ya actualizado.
#[utoipa::path(
    post, path = "/tramites/{folio}/pagos/{openpay_id}/verificar", tag = "pagos",
    params(("folio" = String, Path, example = "CAT-2026-000123"), ("openpay_id" = String, Path)),
    responses(
        (status = 200, body = PagoTramite),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn verificar_pago(
    State(estado): State<AppState>,
    s: Sesion,
    Path((folio, openpay_id)): Path<(String, String)>,
) -> Resultado<Json<PagoTramite>> {
    exigir_alguno(&s, &VER_PAGO)?;
    let pg = Pg(estado.pool.clone());
    servicio::verificar_pago(&pg, &estado.pasarela, &s.ctx, &folio, &openpay_id).await?;
    Ok(Json(servicio::estado_pago(&pg, &s.ctx, &folio).await?.into()))
}

// ---------------------------------------------------------------------
// Conciliación (RF-PAG-07)
// ---------------------------------------------------------------------

const CONCILIAR: &str = "pago:conciliar:todos";

/// Cobros completados que no cuadran (doble cobro, monto distinto, orden no pendiente,
/// trámite que no avanzó), cargos abiertos y la siguiente corrida. Permiso `pago:conciliar:todos`.
#[utoipa::path(
    get, path = "/pagos/conciliacion", tag = "pagos",
    responses(
        (status = 200, body = ReporteConciliacion),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn reporte_conciliacion(State(estado): State<AppState>, s: Sesion) -> Resultado<Json<ReporteConciliacion>> {
    s.exigir(CONCILIAR)?;
    Ok(Json(
        servicio::reporte_conciliacion(&Pg(estado.pool.clone()), &s.ctx)
            .await?
            .into(),
    ))
}

/// Corre la conciliación ya: expira órdenes vencidas y encola la re-consulta a Openpay
/// de cada cargo abierto (el worker las hace en segundos). Permiso `pago:conciliar:todos`.
#[utoipa::path(
    post, path = "/pagos/conciliacion", tag = "pagos",
    responses(
        (status = 200, body = CorridaConciliacion),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn conciliar_ahora(State(estado): State<AppState>, s: Sesion) -> Resultado<Json<CorridaConciliacion>> {
    s.exigir(CONCILIAR)?;
    let r = servicio::conciliacion_diaria(&Pg(estado.pool.clone()), &s.ctx).await?;
    Ok(Json(CorridaConciliacion {
        ordenes_expiradas: r.ordenes_expiradas,
        cargos_por_consultar: r.cargos_por_consultar,
    }))
}

/// Marca resuelta una discrepancia con la nota de qué se hizo (queda en bitácora).
/// Permiso `pago:conciliar:todos`.
#[utoipa::path(
    post, path = "/pagos/{pago_id}/resolucion", tag = "pagos", request_body = ResolucionDiscrepancia,
    params(("pago_id" = i64, Path)),
    responses(
        (status = 204),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json", description = "No es una discrepancia abierta"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn resolver_discrepancia(
    State(estado): State<AppState>,
    s: Sesion,
    Path(pago_id): Path<i64>,
    Json(r): Json<ResolucionDiscrepancia>,
) -> Resultado<StatusCode> {
    s.exigir(CONCILIAR)?;
    servicio::resolver_discrepancia(
        &Pg(estado.pool.clone()),
        &s.ctx,
        catastro_core::compartido::PagoId(pago_id),
        &r.nota,
    )
    .await?;
    Ok(StatusCode::NO_CONTENT)
}
