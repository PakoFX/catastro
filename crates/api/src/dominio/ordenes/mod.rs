//! Editor cartográfico (RF-EDI-01..04) y alta de predio en línea (RF-MOV-01).
//! El editor traza sobre su orden de trabajo; el Director autoriza o regresa.

pub mod modelo;
mod propiedad;
pub mod servicio;
mod zona;

use axum::Json;
use axum::extract::{Path, State};
use axum::http::StatusCode;
use utoipa_axum::{router::OpenApiRouter, routes};

use crate::app::AppState;
use crate::consulta::Consulta;
use crate::dominio::tramites::modelo::{DetalleTramite, Regreso};
use crate::error::{Problema, Resultado};
use crate::infra::RelojSistema;
use crate::infra::postgres::Pg;
use crate::sesion::Sesion;
use modelo::{ConsultaOrdenes, DetalleOrden, ResumenOrden, SolicitudAlta, SolicitudMovimiento, Trazo, ValidacionTrazo};

pub fn router() -> OpenApiRouter<AppState> {
    OpenApiRouter::new()
        .routes(routes!(solicitar_alta))
        .routes(routes!(solicitar_movimiento))
        .routes(routes!(listar_ordenes))
        .routes(routes!(detalle_orden))
        .routes(routes!(validar_trazo))
        .routes(routes!(trazar, descartar_trazo))
        .routes(routes!(enviar_orden))
        .routes(routes!(autorizar_orden))
        .routes(routes!(regresar_orden))
        .merge(propiedad::router())
        .merge(zona::router())
}

const SOLICITAR: [&str; 2] = ["tramite:solicitar:propios", "tramite:solicitar:instrumento"];
const TRAZAR: &str = "predio:trazar:ot";
const AUTORIZAR: &str = "movimiento:autorizar:todos";
const VER: [&str; 3] = [TRAZAR, AUTORIZAR, "ot:abrir:todos"];

fn exigir_alguno(s: &Sesion, permisos: &[&str]) -> Resultado<()> {
    let elegido = permisos
        .iter()
        .find(|p| s.permisos.iter().any(|x| x.to_string() == **p))
        .unwrap_or(&permisos[0]);
    s.exigir(elegido).map(|_| ())
}

/// El ciudadano pide el alta de un predio que aún no está en el padrón. Abre un trámite
/// «alta» con su expediente (INE, escritura, croquis…); al aprobarse, se abre la orden de
/// trabajo para el editor. Permiso `tramite:solicitar:propios` o `tramite:solicitar:instrumento`.
#[utoipa::path(
    post, path = "/tramites/alta", tag = "ordenes", request_body = SolicitudAlta,
    responses(
        (status = 201, body = DetalleTramite),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn solicitar_alta(
    State(estado): State<AppState>,
    s: Sesion,
    Json(c): Json<SolicitudAlta>,
) -> Resultado<(StatusCode, Json<DetalleTramite>)> {
    exigir_alguno(&s, &SOLICITAR)?;
    let d = servicio::solicitar_alta(
        &Pg(estado.pool.clone()),
        &RelojSistema,
        &s.ctx,
        servicio::SolicitudAlta {
            tipo_predio: c.tipo_predio,
            superficie_m2: c.superficie_m2,
            colonia: c.colonia_id,
            domicilio: c.domicilio,
        },
    )
    .await?;
    Ok((StatusCode::CREATED, Json(d.into())))
}

/// El ciudadano pide fusionar predios colindantes suyos (mismos propietarios, misma manzana,
/// predial al corriente) o subdividir uno (RF-MOV-03/04). Abre el trámite con su expediente;
/// al aprobarse, la orden de trabajo. Permiso `tramite:solicitar:propios` o `tramite:solicitar:instrumento`.
#[utoipa::path(
    post, path = "/tramites/movimiento", tag = "ordenes", request_body = SolicitudMovimiento,
    responses(
        (status = 201, body = DetalleTramite),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json", description = "Algún predio no existe o no es tuyo"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Algún predio ya está en otro movimiento"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "No colindan, otros propietarios, adeudo…"),
    )
)]
async fn solicitar_movimiento(
    State(estado): State<AppState>,
    s: Sesion,
    Json(c): Json<SolicitudMovimiento>,
) -> Resultado<(StatusCode, Json<DetalleTramite>)> {
    exigir_alguno(&s, &SOLICITAR)?;
    let tipo = crate::dominio::tramites::modelo::tipo(&c.tipo)?;
    let d = servicio::solicitar_movimiento(&Pg(estado.pool.clone()), &RelojSistema, &s.ctx, tipo, &c.predios).await?;
    Ok((StatusCode::CREATED, Json(d.into())))
}

/// Órdenes de trabajo, de la más vieja a la más nueva.
/// Permiso `predio:trazar:ot`, `movimiento:autorizar:todos` u `ot:abrir:todos`.
#[utoipa::path(
    get, path = "/ordenes-trabajo", tag = "ordenes", params(ConsultaOrdenes),
    responses(
        (status = 200, body = Vec<ResumenOrden>),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn listar_ordenes(
    State(estado): State<AppState>,
    s: Sesion,
    Consulta(c): Consulta<ConsultaOrdenes>,
) -> Resultado<Json<Vec<ResumenOrden>>> {
    exigir_alguno(&s, &VER)?;
    let estados = modelo::estados(c.estado.as_deref())?;
    let l = servicio::listar(&Pg(estado.pool.clone()), &s.ctx, &estados).await?;
    Ok(Json(l.into_iter().map(Into::into).collect()))
}

/// Una orden con su borrador y cómo valida hoy.
#[utoipa::path(
    get, path = "/ordenes-trabajo/{id}", tag = "ordenes",
    params(("id" = i64, Path)),
    responses(
        (status = 200, body = DetalleOrden),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn detalle_orden(
    State(estado): State<AppState>,
    s: Sesion,
    Path(id): Path<i64>,
) -> Resultado<Json<DetalleOrden>> {
    exigir_alguno(&s, &VER)?;
    let (d, v) = servicio::detalle(&Pg(estado.pool.clone()), &s.ctx, id).await?;
    Ok(Json(DetalleOrden::de(d, v)))
}

/// Validación en vivo de un trazo (RF-EDI-03): área, municipio, manzana y traslapes.
/// No guarda nada. Permiso `predio:trazar:ot`.
#[utoipa::path(
    post, path = "/ordenes-trabajo/{id}/validar", tag = "ordenes", request_body = Trazo,
    params(("id" = i64, Path)),
    responses(
        (status = 200, body = ValidacionTrazo),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn validar_trazo(
    State(estado): State<AppState>,
    s: Sesion,
    Path(id): Path<i64>,
    Json(t): Json<Trazo>,
) -> Resultado<Json<ValidacionTrazo>> {
    s.exigir(TRAZAR)?;
    let v = servicio::validar(&Pg(estado.pool.clone()), &s.ctx, id, &t.poligonos).await?;
    Ok(Json(v.into()))
}

/// Guarda el borrador del trazo (RF-EDI-01/02); 422 si no valida.
/// Permiso `predio:trazar:ot`.
#[utoipa::path(
    put, path = "/ordenes-trabajo/{id}/trazo", tag = "ordenes", request_body = Trazo,
    params(("id" = i64, Path)),
    responses(
        (status = 200, body = DetalleOrden),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json", description = "Sin permiso u orden de otro editor"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn trazar(
    State(estado): State<AppState>,
    s: Sesion,
    Path(id): Path<i64>,
    Json(t): Json<Trazo>,
) -> Resultado<Json<DetalleOrden>> {
    s.exigir(TRAZAR)?;
    let pg = Pg(estado.pool.clone());
    servicio::trazar(&pg, &s.ctx, id, &t.poligonos).await?;
    let (d, v) = servicio::detalle(&pg, &s.ctx, id).await?;
    Ok(Json(DetalleOrden::de(d, v)))
}

/// Descarta el borrador; la orden vuelve a «abierta». Permiso `predio:trazar:ot`.
#[utoipa::path(
    delete, path = "/ordenes-trabajo/{id}/trazo", tag = "ordenes",
    params(("id" = i64, Path)),
    responses(
        (status = 200, body = DetalleOrden),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn descartar_trazo(
    State(estado): State<AppState>,
    s: Sesion,
    Path(id): Path<i64>,
) -> Resultado<Json<DetalleOrden>> {
    s.exigir(TRAZAR)?;
    let d = servicio::descartar(&Pg(estado.pool.clone()), &s.ctx, id).await?;
    Ok(Json(DetalleOrden::de(d, None)))
}

/// El editor envía su trazo a autorización. Permiso `predio:trazar:ot`.
#[utoipa::path(
    post, path = "/ordenes-trabajo/{id}/enviar", tag = "ordenes",
    params(("id" = i64, Path)),
    responses(
        (status = 200, body = DetalleOrden),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Sin borrador o en otro estado"),
    )
)]
async fn enviar_orden(State(estado): State<AppState>, s: Sesion, Path(id): Path<i64>) -> Resultado<Json<DetalleOrden>> {
    s.exigir(TRAZAR)?;
    let pg = Pg(estado.pool.clone());
    servicio::enviar(&pg, &s.ctx, id).await?;
    let (d, v) = servicio::detalle(&pg, &s.ctx, id).await?;
    Ok(Json(DetalleOrden::de(d, v)))
}

/// El Director autoriza (RF-EDI-04): se asigna la clave catastral, el predio queda activo
/// con el trazo y el trámite emitido. Ni el editor ni quien abrió la orden pueden autorizar.
/// Permiso `movimiento:autorizar:todos` (con segundo factor).
#[utoipa::path(
    post, path = "/ordenes-trabajo/{id}/autorizar", tag = "ordenes",
    params(("id" = i64, Path)),
    responses(
        (status = 200, body = DetalleOrden),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json", description = "Sin permiso o separación de funciones"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "No está por autorizar o el trazo ya no valida"),
    )
)]
async fn autorizar_orden(
    State(estado): State<AppState>,
    s: Sesion,
    Path(id): Path<i64>,
) -> Resultado<Json<DetalleOrden>> {
    s.exigir(AUTORIZAR)?;
    let d = servicio::autorizar(&Pg(estado.pool.clone()), &s.ctx, id).await?;
    Ok(Json(DetalleOrden::de(d, None)))
}

/// El Director regresa el trazo al editor con motivo. Permiso `movimiento:autorizar:todos`.
#[utoipa::path(
    post, path = "/ordenes-trabajo/{id}/regresar", tag = "ordenes", request_body = Regreso,
    params(("id" = i64, Path)),
    responses(
        (status = 200, body = DetalleOrden),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn regresar_orden(
    State(estado): State<AppState>,
    s: Sesion,
    Path(id): Path<i64>,
    Json(r): Json<Regreso>,
) -> Resultado<Json<DetalleOrden>> {
    s.exigir(AUTORIZAR)?;
    let pg = Pg(estado.pool.clone());
    servicio::regresar(&pg, &s.ctx, id, r.motivo).await?;
    let (d, v) = servicio::detalle(&pg, &s.ctx, id).await?;
    Ok(Json(DetalleOrden::de(d, v)))
}
