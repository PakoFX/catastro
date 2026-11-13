//! Predios, vinculación y mapa (RF-VIN, RF-MAP). Fase 4.
//!
//! Quién ve qué lo decide RLS en la base (`cartografia.predio`); aquí solo se
//! exige el permiso de la ruta. Un predio ajeno responde 404, no 403, para no
//! revelar que existe.

pub mod modelo;
pub mod servicio;

use axum::Json;
use axum::extract::rejection::{PathRejection, QueryRejection};
use axum::extract::{Path, Query, State};
use axum::http::{HeaderMap, HeaderValue, StatusCode, header};
use axum::response::{IntoResponse, Response};
use catastro_core::Actor;
use catastro_core::predios::{FiltroPredios, Tesela};
use sha2::{Digest, Sha256};
use std::collections::BTreeMap;
use utoipa_axum::{router::OpenApiRouter, routes};
use uuid::Uuid;

use crate::app::AppState;
use crate::error::{AppError, Problema, Resultado};
use crate::infra::RelojSistema;
use crate::infra::postgres::Pg;
use crate::sesion::{RequestId, Sesion};
use modelo::{
    ColeccionPredios, ColoniaMapa, ConsultaPredios, FichaPredio, GeoPredio, MiPredio, PaginaPredios,
    SolicitudVinculacion, TeselaMvt,
};

pub fn router() -> OpenApiRouter<AppState> {
    OpenApiRouter::new()
        .routes(routes!(mis_predios))
        .routes(routes!(mis_geometrias))
        .routes(routes!(buscar))
        .routes(routes!(ficha))
        .routes(routes!(geometria))
        .routes(routes!(vincular))
        .routes(routes!(tesela))
        .routes(routes!(colonias))
}

const VER_PREDIOS: [&str; 3] = ["predio:ver:todos", "predio:ver:instrumento", "predio:ver:propios"];
const VER_MIOS: [&str; 2] = ["predio:ver:propios", "predio:ver:instrumento"];

/// Exige el primero de los permisos que tenga la sesión (con TOTP si es personal).
fn exigir_alguno<'a>(s: &'a Sesion, permisos: &[&str]) -> Result<&'a Actor, AppError> {
    let elegido = permisos
        .iter()
        .copied()
        .find(|p| s.permisos.iter().any(|x| x.to_string() == *p))
        .or(permisos.first().copied())
        .unwrap_or_default();
    s.exigir(elegido)
}

fn uuid(p: Result<Path<Uuid>, PathRejection>) -> Resultado<Uuid> {
    p.map(|Path(u)| u).map_err(|_| AppError::NoEncontrado)
}

fn validacion(campo: &str, mensaje: &str) -> AppError {
    AppError::Validacion(BTreeMap::from([(campo.to_owned(), mensaje.to_owned())]))
}

/// Predios propios o vinculados (ciudadano) o del instrumento (notaría).
/// Permiso: `predio:ver:propios` o `predio:ver:instrumento`.
#[utoipa::path(
    get, path = "/predios/mios", tag = "predios",
    responses(
        (status = 200, body = Vec<MiPredio>),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json", description = "Sin permiso (el personal usa la búsqueda)"),
    )
)]
async fn mis_predios(State(estado): State<AppState>, s: Sesion) -> Resultado<Json<Vec<MiPredio>>> {
    exigir_alguno(&s, &VER_MIOS)?;
    let mios = servicio::mios(&Pg(estado.pool.clone()), &s.ctx).await?;
    Ok(Json(mios.into_iter().map(MiPredio::from).collect()))
}

/// Geometrías de mis predios en una sola respuesta (ERS §10.1: ciudadano y
/// notaría no necesitan teselas). Permiso: `predio:ver:propios` o `predio:ver:instrumento`.
#[utoipa::path(
    get, path = "/predios/mios/geometria", tag = "mapa",
    responses(
        (status = 200, body = ColeccionPredios, content_type = "application/geo+json"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn mis_geometrias(State(estado): State<AppState>, s: Sesion) -> Resultado<Response> {
    exigir_alguno(&s, &VER_MIOS)?;
    let geos = servicio::geometrias(&Pg(estado.pool.clone()), &s.ctx, None).await?;
    let features = geos
        .into_iter()
        .map(GeoPredio::try_from)
        .collect::<Result<Vec<_>, _>>()?;
    Ok(geojson(&ColeccionPredios::nueva(features)))
}

fn geojson<T: serde::Serialize>(cuerpo: &T) -> Response {
    let mut r = Json(cuerpo).into_response();
    r.headers_mut()
        .insert(header::CONTENT_TYPE, HeaderValue::from_static("application/geo+json"));
    r
}

/// Búsqueda del personal por clave (prefijo), titular, calle o colonia (RF-MAP-04).
/// Permiso: `predio:ver:todos`.
#[utoipa::path(
    get, path = "/predios", tag = "predios", params(ConsultaPredios),
    responses(
        (status = 200, body = PaginaPredios),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Página o tamaño fuera de rango"),
    )
)]
async fn buscar(
    State(estado): State<AppState>,
    s: Sesion,
    consulta: Result<Query<ConsultaPredios>, QueryRejection>,
) -> Resultado<Json<PaginaPredios>> {
    s.exigir("predio:ver:todos")?;
    let Query(c) = consulta.map_err(|_| validacion("q", "Parámetros de búsqueda inválidos"))?;
    let filtro = FiltroPredios::nuevo(c.q, c.colonia, c.pagina.unwrap_or(1), c.por_pagina.unwrap_or(20))?;
    let pagina = servicio::buscar(&Pg(estado.pool.clone()), &s.ctx, &filtro).await?;
    Ok(Json(PaginaPredios {
        elementos: pagina.elementos.into_iter().map(Into::into).collect(),
        total: pagina.total,
    }))
}

/// Ficha del predio. Un predio que el actor no puede ver responde 404.
/// Permiso: `predio:ver:todos`, `predio:ver:instrumento` o `predio:ver:propios`.
#[utoipa::path(
    get, path = "/predios/{uuid}", tag = "predios",
    params(("uuid" = Uuid, Path, description = "Identificador público del predio")),
    responses(
        (status = 200, body = FichaPredio),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json", description = "No existe o no es visible para el actor"),
    )
)]
async fn ficha(
    State(estado): State<AppState>,
    s: Sesion,
    p: Result<Path<Uuid>, PathRejection>,
) -> Resultado<Json<FichaPredio>> {
    exigir_alguno(&s, &VER_PREDIOS)?;
    let f = servicio::ficha(&Pg(estado.pool.clone()), &s.ctx, uuid(p)?).await?;
    Ok(Json(f.into()))
}

/// Geometría GeoJSON de un predio (para acercar y resaltar).
/// Permiso: `predio:ver:todos`, `predio:ver:instrumento` o `predio:ver:propios`.
#[utoipa::path(
    get, path = "/predios/{uuid}/geometria", tag = "mapa",
    params(("uuid" = Uuid, Path, description = "Identificador público del predio")),
    responses(
        (status = 200, body = GeoPredio, content_type = "application/geo+json"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn geometria(
    State(estado): State<AppState>,
    s: Sesion,
    p: Result<Path<Uuid>, PathRejection>,
) -> Resultado<Response> {
    exigir_alguno(&s, &VER_PREDIOS)?;
    let mut geos = servicio::geometrias(&Pg(estado.pool.clone()), &s.ctx, Some(uuid(p)?)).await?;
    let g = geos.pop().ok_or(AppError::NoEncontrado)?;
    Ok(geojson(&GeoPredio::try_from(g)?))
}

/// Vincula un predio con la CURP o RFC del propietario y el folio del último
/// recibo predial (RF-VIN-01/02). 5 intentos fallidos en una hora bloquean.
/// Permiso: `predio:vincular:propios`.
#[utoipa::path(
    post, path = "/predios/vincular", tag = "predios", request_body = SolicitudVinculacion,
    responses(
        (status = 200, body = MiPredio, description = "Predio vinculado (repetir no duplica)"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "CURP/RFC inválido o los datos no coinciden"),
        (status = 429, body = Problema, content_type = "application/problem+json", description = "Demasiados intentos fallidos"),
    )
)]
async fn vincular(
    State(estado): State<AppState>,
    s: Sesion,
    Json(solicitud): Json<SolicitudVinculacion>,
) -> Resultado<Json<MiPredio>> {
    s.exigir("predio:vincular:propios")?;
    let (propietario, folio) = solicitud.validar()?;
    let p = servicio::vincular(&Pg(estado.pool.clone()), &RelojSistema, &s.ctx, &propietario, &folio).await?;
    Ok(Json(p.into()))
}

/// Tesela vectorial (MVT) de predios, filtrada por RLS según el rol. Capa
/// `predios` con `id` (uuid), `clave_catastral`, `uso` y `estado`; sin datos
/// personales. Vacía debajo de z15 (ERS §10.1). La ruta acepta `{y}.mvt`.
/// Permiso: `predio:ver:todos`, `predio:ver:instrumento` o `predio:ver:propios`.
#[utoipa::path(
    get, path = "/tiles/predios/{z}/{x}/{y}", tag = "mapa",
    params(
        ("z" = u8, Path, description = "Zoom (0-22)"),
        ("x" = u32, Path, description = "Columna"),
        ("y" = String, Path, description = "Fila, con o sin `.mvt` (`14373.mvt`)"),
        ("If-None-Match" = Option<String>, Header, description = "ETag de una respuesta anterior"),
    ),
    responses(
        (status = 200, description = "Tesela MVT (vacía si no hay predios visibles)", content_type = "application/vnd.mapbox-vector-tile", body = TeselaMvt),
        (status = 304, description = "Sin cambios respecto al ETag"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Tesela inexistente"),
    )
)]
async fn tesela(
    State(estado): State<AppState>,
    s: Sesion,
    p: Result<Path<(u8, u32, String)>, PathRejection>,
    cabeceras: HeaderMap,
) -> Resultado<Response> {
    exigir_alguno(&s, &VER_PREDIOS)?;
    let Path((z, x, y)) = p.map_err(|_| validacion("z", "La tesela no existe"))?;
    let y: u32 = y
        .strip_suffix(".mvt")
        .unwrap_or(&y)
        .parse()
        .map_err(|_| validacion("y", "La tesela no existe"))?;
    let t = Tesela::nueva(z, x, y)?;
    let mvt = servicio::tesela(&Pg(estado.pool.clone()), &s.ctx, t).await?;

    // El ETag sale del contenido: cada rol/usuario ve otra tesela, por eso `private` y `Vary: Cookie`.
    let digesto = Sha256::digest(&mvt);
    let etag = format!(
        "\"{}\"",
        digesto[..12].iter().map(|b| format!("{b:02x}")).collect::<String>()
    );
    let mut h = HeaderMap::new();
    h.insert(header::CACHE_CONTROL, HeaderValue::from_static("private, max-age=60"));
    h.insert(header::VARY, HeaderValue::from_static("Cookie"));
    if let Ok(v) = HeaderValue::from_str(&etag) {
        h.insert(header::ETAG, v);
    }
    let coincide = cabeceras
        .get(header::IF_NONE_MATCH)
        .and_then(|v| v.to_str().ok())
        .is_some_and(|v| v.split(',').any(|e| e.trim() == etag));
    if coincide {
        return Ok((StatusCode::NOT_MODIFIED, h).into_response());
    }
    h.insert(
        header::CONTENT_TYPE,
        HeaderValue::from_static("application/vnd.mapbox-vector-tile"),
    );
    Ok((StatusCode::OK, h, mvt).into_response())
}

/// Colonias con su caja envolvente, para el buscador y para acercar el mapa. Público.
#[utoipa::path(
    get, path = "/colonias", tag = "mapa",
    responses((status = 200, body = Vec<ColoniaMapa>))
)]
async fn colonias(State(estado): State<AppState>, RequestId(ctx): RequestId) -> Resultado<Response> {
    let cs = servicio::colonias(&Pg(estado.pool.clone()), &ctx).await?;
    let mut r = Json(cs.into_iter().map(ColoniaMapa::from).collect::<Vec<_>>()).into_response();
    r.headers_mut()
        .insert(header::CACHE_CONTROL, HeaderValue::from_static("public, max-age=3600"));
    Ok(r)
}
