//! Administración de la cola de trabajos (outbox `auditoria.cola_trabajo`).
//! Todo requiere `trabajo:administrar:todos` (ADM).

pub mod modelo;
pub mod servicio;

use axum::Json;
use axum::extract::{Path, Query, State};
use axum::http::StatusCode;
use catastro_core::Pagina;
use catastro_core::compartido::TrabajoId;
use catastro_core::trabajos::{AccionTrabajo, FiltroTrabajos};
use utoipa_axum::{router::OpenApiRouter, routes};

use crate::app::AppState;
use crate::error::{Problema, Resultado};
use crate::infra::postgres::Pg;
use crate::sesion::Sesion;
use modelo::{ConsultaTrabajos, PaginaTrabajos, ResumenCola, SolicitudDescarte};

const PERMISO: &str = "trabajo:administrar:todos";

pub fn router() -> OpenApiRouter<AppState> {
    OpenApiRouter::new()
        .routes(routes!(listar_trabajos))
        .routes(routes!(resumen_trabajos))
        .routes(routes!(reintentar_trabajo))
        .routes(routes!(descartar_trabajo))
}

/// Trabajos de la cola, más recientes primero. Sin `payload` (datos personales).
///
/// Permiso: `trabajo:administrar:todos`.
#[utoipa::path(
    get, path = "/trabajos", tag = "trabajos", params(ConsultaTrabajos),
    responses(
        (status = 200, body = PaginaTrabajos),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json", description = "Falta el permiso o el segundo factor"),
    )
)]
async fn listar_trabajos(
    State(estado): State<AppState>,
    s: Sesion,
    Query(q): Query<ConsultaTrabajos>,
) -> Resultado<Json<PaginaTrabajos>> {
    s.exigir(PERMISO)?;
    let filtro = FiltroTrabajos {
        estado: q.estado.map(Into::into),
        tipo: q.tipo.filter(|t| !t.trim().is_empty()),
    };
    let pagina = Pagina::nueva(q.pagina, q.por_pagina);
    let (elementos, total) = servicio::listar(&Pg(estado.pool.clone()), &s.ctx, &filtro, pagina).await?;
    Ok(Json(PaginaTrabajos {
        elementos: elementos.into_iter().map(Into::into).collect(),
        total,
    }))
}

/// Cuántos trabajos hay en cada estado (mosaicos del tablero).
///
/// Permiso: `trabajo:administrar:todos`.
#[utoipa::path(
    get, path = "/trabajos/resumen", tag = "trabajos",
    responses(
        (status = 200, body = ResumenCola),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn resumen_trabajos(State(estado): State<AppState>, s: Sesion) -> Resultado<Json<ResumenCola>> {
    s.exigir(PERMISO)?;
    let conteos = servicio::contar(&Pg(estado.pool.clone()), &s.ctx).await?;
    Ok(Json(ResumenCola::de(conteos)))
}

/// Reintenta un trabajo `fallido`: `intentos = 0` y se ejecuta en cuanto el worker
/// pase. `ultimo_error` se conserva como historial hasta el siguiente intento.
///
/// Permiso: `trabajo:administrar:todos`. Queda en la bitácora.
#[utoipa::path(
    post, path = "/trabajos/{id}/reintentar", tag = "trabajos",
    params(("id" = i64, Path, description = "Identificador del trabajo")),
    responses(
        (status = 204, description = "El trabajo volvió a `pendiente`"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "El trabajo no está fallido"),
    )
)]
async fn reintentar_trabajo(State(estado): State<AppState>, s: Sesion, Path(id): Path<i64>) -> Resultado<StatusCode> {
    s.exigir(PERMISO)?;
    servicio::aplicar(
        &Pg(estado.pool.clone()),
        &s.ctx,
        TrabajoId(id),
        AccionTrabajo::Reintentar,
    )
    .await?;
    Ok(StatusCode::NO_CONTENT)
}

/// Descarta un trabajo `fallido`: se da por terminado sin ejecutarse y queda
/// como `descartado`, con quién y por qué.
///
/// Permiso: `trabajo:administrar:todos`. Queda en la bitácora.
#[utoipa::path(
    post, path = "/trabajos/{id}/descartar", tag = "trabajos", request_body = SolicitudDescarte,
    params(("id" = i64, Path, description = "Identificador del trabajo")),
    responses(
        (status = 204, description = "El trabajo quedó `descartado`"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "El trabajo no está fallido"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Falta el motivo"),
    )
)]
async fn descartar_trabajo(
    State(estado): State<AppState>,
    s: Sesion,
    Path(id): Path<i64>,
    Json(d): Json<SolicitudDescarte>,
) -> Resultado<StatusCode> {
    s.exigir(PERMISO)?;
    let accion = AccionTrabajo::Descartar { motivo: d.motivo };
    servicio::aplicar(&Pg(estado.pool.clone()), &s.ctx, TrabajoId(id), accion).await?;
    Ok(StatusCode::NO_CONTENT)
}
