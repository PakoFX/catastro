//! Errores de la API como `application/problem+json` (RFC 9457).
//! Al cliente se le dice qué pasó y qué hacer; el detalle interno va al registro.

use std::collections::BTreeMap;

use axum::http::{StatusCode, header};
use axum::response::{IntoResponse, Response};
use serde::Serialize;
use utoipa::ToSchema;

#[derive(Debug, thiserror::Error)]
pub enum AppError {
    #[error("validación fallida")]
    Validacion(BTreeMap<String, String>),
    #[error("no encontrado")]
    NoEncontrado,
    #[error("sin sesión")]
    NoAutenticado,
    #[error("prohibido: {0}")]
    Prohibido(String),
    #[error("conflicto de estado: {0}")]
    ConflictoEstado(String),
    #[error("servicio no disponible")]
    NoDisponible,
    #[error("demasiadas solicitudes: {0}")]
    DemasiadasSolicitudes(String),
    #[error(transparent)]
    Interno(#[from] anyhow::Error),
}

impl From<sqlx::Error> for AppError {
    fn from(e: sqlx::Error) -> Self {
        match e {
            sqlx::Error::RowNotFound => AppError::NoEncontrado,
            otro => AppError::Interno(otro.into()),
        }
    }
}

impl From<catastro_core::ErrorDominio> for AppError {
    fn from(e: catastro_core::ErrorDominio) -> Self {
        use catastro_core::ErrorDominio as D;
        match e {
            D::Validacion { campo, mensaje } => AppError::Validacion(BTreeMap::from([(campo.to_owned(), mensaje)])),
            D::NoEncontrado(_) => AppError::NoEncontrado,
            D::NoAutenticado => AppError::NoAutenticado,
            D::Prohibido(m) | D::SeparacionFunciones(m) => AppError::Prohibido(m.to_owned()),
            d @ D::TransicionInvalida { .. } => AppError::ConflictoEstado(d.to_string()),
            D::Conflicto(m) => AppError::ConflictoEstado(m),
            D::DemasiadosIntentos(m) => AppError::DemasiadasSolicitudes(m.to_owned()),
            D::Infra(i) => AppError::Interno(i.into()),
        }
    }
}

impl From<catastro_core::puertos::ErrorInfra> for AppError {
    fn from(e: catastro_core::puertos::ErrorInfra) -> Self {
        AppError::Interno(e.into())
    }
}

/// Cuerpo de error común a todos los endpoints.
#[derive(Debug, Serialize, ToSchema)]
pub struct Problema {
    /// Identificador estable sobre el que ramifica el cliente.
    #[schema(example = "validacion-fallida")]
    #[serde(rename = "type")]
    pub tipo: &'static str,
    #[schema(example = "Hay datos por corregir")]
    pub title: &'static str,
    #[schema(example = 422)]
    pub status: u16,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub detail: Option<String>,
    /// Errores por campo (solo en `validacion-fallida`).
    #[serde(skip_serializing_if = "Option::is_none")]
    #[schema(example = json!({"curp": "La CURP no es válida"}))]
    pub campos: Option<BTreeMap<String, String>>,
}

impl IntoResponse for AppError {
    fn into_response(self) -> Response {
        let (status, tipo, title, detail, campos) = match self {
            AppError::Validacion(c) => (
                StatusCode::UNPROCESSABLE_ENTITY,
                "validacion-fallida",
                "Hay datos por corregir",
                None,
                Some(c),
            ),
            AppError::NoEncontrado => (
                StatusCode::NOT_FOUND,
                "no-encontrado",
                "No encontramos lo que buscas",
                None,
                None,
            ),
            AppError::NoAutenticado => (
                StatusCode::UNAUTHORIZED,
                "no-autenticado",
                "Inicia sesión para continuar",
                None,
                None,
            ),
            AppError::Prohibido(d) => (
                StatusCode::FORBIDDEN,
                "prohibido",
                "No tienes permiso para esta operación",
                Some(d),
                None,
            ),
            AppError::ConflictoEstado(d) => (
                StatusCode::CONFLICT,
                "conflicto-estado",
                "La operación no es posible en el estado actual",
                Some(d),
                None,
            ),
            AppError::DemasiadasSolicitudes(d) => (
                StatusCode::TOO_MANY_REQUESTS,
                "demasiadas-solicitudes",
                "Demasiados intentos",
                Some(d),
                None,
            ),
            AppError::NoDisponible => (
                StatusCode::SERVICE_UNAVAILABLE,
                "no-disponible",
                "El servicio no está disponible, intenta en unos minutos",
                None,
                None,
            ),
            AppError::Interno(e) => {
                tracing::error!(error = %e, "error interno");
                (
                    StatusCode::INTERNAL_SERVER_ERROR,
                    "interno",
                    "Ocurrió un error, intenta de nuevo",
                    None,
                    None,
                )
            }
        };
        let cuerpo = Problema {
            tipo,
            title,
            status: status.as_u16(),
            detail,
            campos,
        };
        (
            status,
            [(header::CONTENT_TYPE, "application/problem+json")],
            axum::Json(cuerpo),
        )
            .into_response()
    }
}

pub type Resultado<T> = Result<T, AppError>;
