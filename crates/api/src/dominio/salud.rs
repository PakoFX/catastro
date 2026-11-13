//! Health checks. Ninguno consulta servicios externos: una caída de Openpay
//! no debe reiniciar el contenedor.

use axum::Json;
use axum::extract::State;
use serde::Serialize;
use utoipa::ToSchema;
use utoipa_axum::{router::OpenApiRouter, routes};

use crate::app::AppState;
use crate::error::{AppError, Problema, Resultado};

pub fn router() -> OpenApiRouter<AppState> {
    OpenApiRouter::new().routes(routes!(vivo)).routes(routes!(lista))
}

#[derive(Serialize, ToSchema)]
pub struct Vivo {
    #[schema(example = "vivo")]
    estado: &'static str,
    #[schema(example = "0.1.0")]
    version: &'static str,
}

#[derive(Serialize, ToSchema)]
pub struct Lista {
    #[schema(example = "lista")]
    estado: &'static str,
    #[schema(example = "3.5.2")]
    postgis: String,
}

/// El proceso responde. No toca nada.
#[utoipa::path(get, path = "/salud", tag = "salud", responses((status = 200, body = Vivo)))]
async fn vivo() -> Json<Vivo> {
    Json(Vivo {
        estado: "vivo",
        version: env!("CARGO_PKG_VERSION"),
    })
}

/// La API puede atender: la base de datos y PostGIS responden.
#[utoipa::path(
    get, path = "/salud/lista", tag = "salud",
    responses(
        (status = 200, body = Lista),
        (status = 503, body = Problema, content_type = "application/problem+json", description = "La base de datos no responde"),
    )
)]
async fn lista(State(estado): State<AppState>) -> Resultado<Json<Lista>> {
    let postgis = sqlx::query_scalar!("SELECT postgis_lib_version()")
        .fetch_one(&estado.pool)
        .await
        .map_err(|e| {
            tracing::warn!(error = %e, "la base de datos no responde");
            AppError::NoDisponible
        })?
        .unwrap_or_default();
    Ok(Json(Lista {
        estado: "lista",
        postgis,
    }))
}
