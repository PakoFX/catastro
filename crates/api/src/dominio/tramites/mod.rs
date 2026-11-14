//! Trámites en línea (RF-TRA-01/02/04): solicitar, mis trámites, bandeja,
//! detalle y cancelar. RLS (0010) decide qué ve cada quien; un trámite ajeno es 404.

pub mod emision;
pub mod modelo;
pub mod servicio;

use axum::Json;
use axum::extract::{Multipart, Path, State};
use axum::http::StatusCode;
use axum::http::header;
use axum::response::{IntoResponse, Response};
use catastro_core::ErrorDominio;
use catastro_core::administracion::Paginacion;
use catastro_core::compartido::DocumentoId;
use catastro_core::documentos::EventoDocumento;
use catastro_core::tramites::FiltroTramites;
use utoipa_axum::{router::OpenApiRouter, routes};

use crate::app::AppState;
use crate::consulta::Consulta;
use crate::error::{Problema, Resultado};
use crate::infra::RelojSistema;
use crate::infra::postgres::Pg;
use crate::sesion::Sesion;
use modelo::{
    ConsultaTramites, DetalleTramite, DocumentoEmitido, PaginaTramites, Regreso, RevisionDocumento, SolicitudTramite,
    SubidaDocumento,
};

pub fn router() -> OpenApiRouter<AppState> {
    OpenApiRouter::new()
        .routes(routes!(solicitar))
        .routes(routes!(mis_tramites))
        .routes(routes!(bandeja))
        .routes(routes!(detalle))
        .routes(routes!(cancelar))
        .routes(routes!(subir_documento))
        .routes(routes!(revisar_documento))
        .routes(routes!(archivo_documento))
        .routes(routes!(firmar))
        .routes(routes!(regresar))
        .routes(routes!(documento_emitido))
        .routes(routes!(pdf_documento_emitido))
}

const SOLICITAR: [&str; 2] = ["tramite:solicitar:propios", "tramite:solicitar:instrumento"];
const VER: [&str; 3] = [
    "tramite:ver:todos",
    "tramite:solicitar:propios",
    "tramite:solicitar:instrumento",
];

fn exigir_alguno(s: &Sesion, permisos: &[&str]) -> Resultado<()> {
    let elegido = permisos
        .iter()
        .find(|p| s.permisos.iter().any(|x| x.to_string() == **p))
        .unwrap_or(&permisos[0]);
    s.exigir(elegido).map(|_| ())
}

fn filtro(c: ConsultaTramites, abiertos: bool) -> Resultado<FiltroTramites> {
    Ok(FiltroTramites {
        estado: c.estado.as_deref().map(modelo::estado).transpose()?,
        tipo: c.tipo.as_deref().map(modelo::tipo).transpose()?,
        abiertos: c.abiertos.unwrap_or(abiertos),
        paginacion: Paginacion::nueva(c.pagina, c.por_pagina)?,
    })
}

/// Solicita una cédula catastral o una constancia de no adeudo sobre un
/// predio propio o del instrumento. Devuelve folio, fecha límite y requisitos.
/// Permiso: `tramite:solicitar:propios` o `tramite:solicitar:instrumento`.
#[utoipa::path(
    post, path = "/tramites", tag = "tramites", request_body = SolicitudTramite,
    responses(
        (status = 201, body = DetalleTramite),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json", description = "El predio no existe o no es tuyo"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Ya hay uno abierto del mismo tipo"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn solicitar(
    State(estado): State<AppState>,
    s: Sesion,
    Json(cuerpo): Json<SolicitudTramite>,
) -> Resultado<(StatusCode, Json<DetalleTramite>)> {
    exigir_alguno(&s, &SOLICITAR)?;
    let tipo = modelo::tipo(&cuerpo.tipo)?;
    let d = servicio::solicitar(&Pg(estado.pool.clone()), &RelojSistema, &s.ctx, tipo, cuerpo.predio).await?;
    Ok((StatusCode::CREATED, Json(d.into())))
}

/// Trámites que yo solicité, del más reciente al más viejo (incluye los terminados).
/// Permiso: `tramite:solicitar:propios` o `tramite:solicitar:instrumento`.
#[utoipa::path(
    get, path = "/tramites/mios", tag = "tramites", params(ConsultaTramites),
    responses(
        (status = 200, body = PaginaTramites),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn mis_tramites(
    State(estado): State<AppState>,
    s: Sesion,
    Consulta(c): Consulta<ConsultaTramites>,
) -> Resultado<Json<PaginaTramites>> {
    exigir_alguno(&s, &SOLICITAR)?;
    let p = servicio::listar(&Pg(estado.pool.clone()), &s.ctx, &filtro(c, false)?).await?;
    Ok(Json(PaginaTramites {
        elementos: p.elementos.into_iter().map(Into::into).collect(),
        total: p.total,
    }))
}

/// Bandeja de ventanilla y dirección: por omisión solo los abiertos.
/// Permiso: `tramite:ver:todos`.
#[utoipa::path(
    get, path = "/tramites", tag = "tramites", params(ConsultaTramites),
    responses(
        (status = 200, body = PaginaTramites),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn bandeja(
    State(estado): State<AppState>,
    s: Sesion,
    Consulta(c): Consulta<ConsultaTramites>,
) -> Resultado<Json<PaginaTramites>> {
    s.exigir("tramite:ver:todos")?;
    let p = servicio::listar(&Pg(estado.pool.clone()), &s.ctx, &filtro(c, true)?).await?;
    Ok(Json(PaginaTramites {
        elementos: p.elementos.into_iter().map(Into::into).collect(),
        total: p.total,
    }))
}

/// Detalle con historial y requisitos. Uno ajeno responde 404.
/// Permiso: `tramite:ver:todos` o ser quien lo solicitó.
#[utoipa::path(
    get, path = "/tramites/{folio}", tag = "tramites",
    params(("folio" = String, Path, example = "CAT-2026-000123")),
    responses(
        (status = 200, body = DetalleTramite),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn detalle(
    State(estado): State<AppState>,
    s: Sesion,
    Path(folio): Path<String>,
) -> Resultado<Json<DetalleTramite>> {
    exigir_alguno(&s, &VER)?;
    Ok(Json(
        servicio::detalle(&Pg(estado.pool.clone()), &s.ctx, &folio)
            .await?
            .into(),
    ))
}

/// El solicitante cancela un trámite que sigue en «recibido».
/// Permiso: ser quien lo solicitó.
#[utoipa::path(
    post, path = "/tramites/{folio}/cancelar", tag = "tramites",
    params(("folio" = String, Path, example = "CAT-2026-000123")),
    responses(
        (status = 200, body = DetalleTramite),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json", description = "No eres quien lo solicitó"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Ya no está en «recibido»"),
    )
)]
async fn cancelar(
    State(estado): State<AppState>,
    s: Sesion,
    Path(folio): Path<String>,
) -> Resultado<Json<DetalleTramite>> {
    exigir_alguno(&s, &SOLICITAR)?;
    Ok(Json(
        servicio::cancelar(&Pg(estado.pool.clone()), &s.ctx, &folio)
            .await?
            .into(),
    ))
}

const SUBIR: &str = "documento:subir:propios";
const REVISAR: &str = "documento:revisar:todos";

/// El solicitante sube un documento del expediente (`multipart/form-data`: `tipo` y
/// `archivo`). PDF, JPG o PNG hasta 15 MB; el tipo se lee del contenido. Con todo lo
/// obligatorio entregado el trámite pasa a revisión. Permiso `documento:subir:propios`.
#[utoipa::path(
    post, path = "/tramites/{folio}/documentos", tag = "tramites",
    params(("folio" = String, Path, example = "CAT-2026-000123")),
    request_body(content = SubidaDocumento, content_type = "multipart/form-data"),
    responses(
        (status = 200, body = DetalleTramite),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json", description = "No eres quien lo solicitó"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Ya no recibe documentos o ese ya está en revisión/aprobado"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Tipo que no se pide o archivo no válido"),
    )
)]
async fn subir_documento(
    State(estado): State<AppState>,
    s: Sesion,
    Path(folio): Path<String>,
    mut partes: Multipart,
) -> Resultado<Json<DetalleTramite>> {
    s.exigir(SUBIR)?;
    let (mut tipo, mut datos) = (None, None);
    let invalido = |_| ErrorDominio::en("archivo", "No se pudo leer el envío");
    while let Some(campo) = partes.next_field().await.map_err(invalido)? {
        match campo.name() {
            Some("tipo") => tipo = Some(campo.text().await.map_err(invalido)?),
            Some("archivo") => datos = Some(campo.bytes().await.map_err(invalido)?.to_vec()),
            _ => {}
        }
    }
    let tipo = tipo.ok_or(ErrorDominio::en("tipo", "Elige el tipo de documento"))?;
    let datos = datos.ok_or(ErrorDominio::en("archivo", "Adjunta el archivo"))?;
    Ok(Json(
        servicio::subir_documento(&Pg(estado.pool.clone()), &estado.archivos, &s.ctx, &folio, &tipo, datos)
            .await?
            .into(),
    ))
}

/// Ventanilla aprueba o rechaza (con motivo) un documento en revisión manual. Al revisar
/// el último, el trámite pasa a «por pagar» o a «observaciones». Permiso `documento:revisar:todos`.
#[utoipa::path(
    post, path = "/tramites/{folio}/documentos/{id}/revision", tag = "tramites", request_body = RevisionDocumento,
    params(("folio" = String, Path, example = "CAT-2026-000123"), ("id" = i64, Path, description = "Id del documento")),
    responses(
        (status = 200, body = DetalleTramite),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json", description = "Sin permiso o es tu propio trámite"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "El trámite o el documento no está en revisión"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Rechazo sin motivo"),
    )
)]
async fn revisar_documento(
    State(estado): State<AppState>,
    s: Sesion,
    Path((folio, id)): Path<(String, i64)>,
    Json(r): Json<RevisionDocumento>,
) -> Resultado<Json<DetalleTramite>> {
    s.exigir(REVISAR)?;
    let evento = if r.aprobar {
        EventoDocumento::AprobarManual
    } else {
        EventoDocumento::Rechazar {
            motivo: r.motivo.unwrap_or_default(),
        }
    };
    Ok(Json(
        servicio::revisar_documento(
            &Pg(estado.pool.clone()),
            &RelojSistema,
            &s.ctx,
            &folio,
            DocumentoId(id),
            evento,
        )
        .await?
        .into(),
    ))
}

/// El archivo de un documento, para verlo en el navegador. Lo ve quien ve el trámite.
#[utoipa::path(
    get, path = "/tramites/{folio}/documentos/{id}/archivo", tag = "tramites",
    params(("folio" = String, Path, example = "CAT-2026-000123"), ("id" = i64, Path, description = "Id del documento")),
    responses(
        (status = 200, description = "El archivo (PDF, JPG o PNG)", content_type = "application/octet-stream"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn archivo_documento(
    State(estado): State<AppState>,
    s: Sesion,
    Path((folio, id)): Path<(String, i64)>,
) -> Resultado<impl IntoResponse> {
    exigir_alguno(&s, &VER)?;
    let (datos, mime) = servicio::archivo_documento(
        &Pg(estado.pool.clone()),
        &estado.archivos,
        &s.ctx,
        &folio,
        DocumentoId(id),
    )
    .await?;
    Ok((
        [
            (header::CONTENT_TYPE, mime),
            (header::CONTENT_DISPOSITION, "inline".to_owned()),
            (header::CACHE_CONTROL, "private, no-store".to_owned()),
            (header::X_CONTENT_TYPE_OPTIONS, "nosniff".to_owned()),
        ],
        datos,
    ))
}

const FIRMAR: &str = "cedula:firmar:todos";

/// El Director firma un trámite «por autorizar»: pasa a «emitido» y el documento (cédula o
/// constancia) se genera y firma en segundo plano. Exige llave de firma vigente y, para la
/// constancia, predio sin adeudo. Permiso `cedula:firmar:todos` (con segundo factor).
#[utoipa::path(
    post, path = "/tramites/{folio}/firmar", tag = "tramites",
    params(("folio" = String, Path, example = "CAT-2026-000123")),
    responses(
        (status = 200, body = DetalleTramite),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json", description = "Sin permiso, sin segundo factor o quien atendió el trámite"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "No está «por autorizar», sin llave vigente o predio con adeudo"),
    )
)]
async fn firmar(
    State(estado): State<AppState>,
    s: Sesion,
    Path(folio): Path<String>,
) -> Resultado<Json<DetalleTramite>> {
    s.exigir(FIRMAR)?;
    Ok(Json(
        emision::firmar(&Pg(estado.pool.clone()), &s.ctx, &folio).await?.into(),
    ))
}

/// El Director regresa un trámite «por autorizar» a observaciones, con motivo.
/// Permiso `cedula:firmar:todos` (con segundo factor).
#[utoipa::path(
    post, path = "/tramites/{folio}/regresar", tag = "tramites", request_body = Regreso,
    params(("folio" = String, Path, example = "CAT-2026-000123")),
    responses(
        (status = 200, body = DetalleTramite),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "No está «por autorizar»"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Falta el motivo"),
    )
)]
async fn regresar(
    State(estado): State<AppState>,
    s: Sesion,
    Path(folio): Path<String>,
    Json(r): Json<Regreso>,
) -> Resultado<Json<DetalleTramite>> {
    s.exigir(FIRMAR)?;
    Ok(Json(
        emision::regresar(&Pg(estado.pool.clone()), &s.ctx, &folio, r.motivo)
            .await?
            .into(),
    ))
}

/// La cédula o constancia emitida del trámite (404 mientras no se emite).
/// Lo ve quien ve el trámite.
#[utoipa::path(
    get, path = "/tramites/{folio}/documento-emitido", tag = "tramites",
    params(("folio" = String, Path, example = "CAT-2026-000123")),
    responses(
        (status = 200, body = DocumentoEmitido),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json", description = "Sin trámite o aún sin documento"),
    )
)]
async fn documento_emitido(
    State(estado): State<AppState>,
    s: Sesion,
    Path(folio): Path<String>,
) -> Resultado<Json<DocumentoEmitido>> {
    exigir_alguno(&s, &VER)?;
    emision::documento(&Pg(estado.pool.clone()), &s.ctx, &folio)
        .await?
        .map(|d| Json(d.into()))
        .ok_or(ErrorDominio::NoEncontrado("documento emitido").into())
}

/// PDF firmado de la cédula o constancia del trámite.
#[utoipa::path(
    get, path = "/tramites/{folio}/documento-emitido/pdf", tag = "tramites",
    params(("folio" = String, Path, example = "CAT-2026-000123")),
    responses(
        (status = 200, content_type = "application/pdf", body = Vec<u8>),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json", description = "Sin trámite o aún sin documento"),
    )
)]
async fn pdf_documento_emitido(
    State(estado): State<AppState>,
    s: Sesion,
    Path(folio): Path<String>,
) -> Resultado<Response> {
    exigir_alguno(&s, &VER)?;
    let (nombre, pdf) = emision::pdf_documento(&Pg(estado.pool.clone()), &estado.archivos, &s.ctx, &folio).await?;
    Ok((
        [
            (header::CONTENT_TYPE, "application/pdf".to_owned()),
            (
                header::CONTENT_DISPOSITION,
                format!("inline; filename=\"{nombre}.pdf\""),
            ),
            (header::CACHE_CONTROL, "private, no-store".to_owned()),
        ],
        pdf,
    )
        .into_response())
}
