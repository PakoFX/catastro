//! Cuentas y acceso (RF-CTA).

pub mod modelo;
pub mod servicio;

use axum::Json;
use axum::extract::State;
use axum::http::StatusCode;
use utoipa_axum::{router::OpenApiRouter, routes};

use crate::app::AppState;
use crate::error::{AppError, Problema, Resultado};
use crate::infra::argon::Argon;
use crate::infra::postgres::Pg;
use crate::infra::{AleatorioSo, RelojSistema};
use crate::sesion::RequestId;
use modelo::{CuentaCreada, SolicitudRegistro, SolicitudVerificacion};
use servicio::Puertos;

pub fn router() -> OpenApiRouter<AppState> {
    OpenApiRouter::new()
        .routes(routes!(registrar))
        .routes(routes!(verificar_correo))
}

/// Registro de ciudadano. La cuenta queda pendiente hasta verificar el correo.
#[utoipa::path(
    post, path = "/cuentas", tag = "cuentas", request_body = SolicitudRegistro,
    responses(
        (status = 201, body = CuentaCreada),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "CURP o correo ya registrados"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Datos por corregir"),
    )
)]
async fn registrar(
    State(estado): State<AppState>,
    RequestId(ctx): RequestId,
    Json(solicitud): Json<SolicitudRegistro>,
) -> Resultado<(StatusCode, Json<CuentaCreada>)> {
    let registro = solicitud.validar().map_err(AppError::Validacion)?;
    let puertos = Puertos {
        almacen: &Pg(estado.pool.clone()),
        hash: &Argon,
        azar: &AleatorioSo,
        reloj: &RelojSistema,
        url_publica: &estado.url_publica,
    };
    servicio::registrar(&puertos, &ctx, registro).await?;
    Ok((
        StatusCode::CREATED,
        Json(CuentaCreada {
            estado: "pendiente",
            mensaje: "Te enviamos un enlace para verificar tu correo; vence en 24 horas.",
        }),
    ))
}

/// Verifica el correo con el token del enlace (24 h, un solo uso).
#[utoipa::path(
    post, path = "/cuentas/verificar-correo", tag = "cuentas", request_body = SolicitudVerificacion,
    responses(
        (status = 204, description = "Correo verificado; ya puede iniciar sesión"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Enlace inválido, usado o vencido"),
    )
)]
async fn verificar_correo(
    State(estado): State<AppState>,
    RequestId(ctx): RequestId,
    Json(s): Json<SolicitudVerificacion>,
) -> Resultado<StatusCode> {
    servicio::verificar_correo(&Pg(estado.pool.clone()), &RelojSistema, &ctx, &s.token).await?;
    Ok(StatusCode::NO_CONTENT)
}
