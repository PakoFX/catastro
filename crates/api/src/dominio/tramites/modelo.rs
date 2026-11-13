//! DTOs de trámites. El folio es el identificador público (`CAT-2026-000123`).

use catastro_core::tramites::{self, EstadoTramite, TipoTramite};
use chrono::{DateTime, NaiveDate, Utc};
use serde::{Deserialize, Serialize};
use utoipa::{IntoParams, ToSchema};
use uuid::Uuid;

#[derive(Deserialize, ToSchema)]
pub struct SolicitudTramite {
    /// `cedula` o `no_adeudo`.
    #[schema(example = "cedula")]
    pub tipo: String,
    /// Predio sobre el que se pide.
    pub predio: Uuid,
}

#[derive(Serialize, ToSchema)]
pub struct ResumenTramite {
    #[schema(example = "CAT-2026-000123")]
    pub folio: String,
    #[schema(example = "cedula")]
    pub tipo: &'static str,
    #[schema(example = "recibido")]
    pub estado: &'static str,
    pub fecha_solicitud: DateTime<Utc>,
    /// 15 días hábiles desde la solicitud (RF-TRA-04).
    pub fecha_limite: NaiveDate,
    pub titular: String,
    pub predio_uuid: Option<Uuid>,
    #[schema(example = "0104000010100100100008")]
    pub clave: Option<String>,
    #[schema(example = "Benito Juárez 100")]
    pub direccion: Option<String>,
}

impl From<tramites::ResumenTramite> for ResumenTramite {
    fn from(r: tramites::ResumenTramite) -> Self {
        ResumenTramite {
            folio: r.folio,
            tipo: r.tipo.as_str(),
            estado: r.estado.as_str(),
            fecha_solicitud: r.fecha_solicitud,
            fecha_limite: r.fecha_limite,
            titular: r.titular,
            predio_uuid: r.predio_uuid,
            clave: r.clave,
            direccion: r.direccion,
        }
    }
}

#[derive(Serialize, ToSchema)]
pub struct EventoTramite {
    pub de: Option<&'static str>,
    pub a: &'static str,
    pub motivo: Option<String>,
    pub creado_en: DateTime<Utc>,
}

#[derive(Serialize, ToSchema)]
pub struct RequisitoTramite {
    #[schema(example = "INE")]
    pub clave: String,
    pub nombre: String,
    pub obligatorio: bool,
    pub condicion: Option<String>,
    /// El último que se subió de este tipo; `null` si falta.
    pub documento: Option<DocumentoTramite>,
}

#[derive(Serialize, ToSchema)]
pub struct DocumentoTramite {
    pub id: i64,
    /// `en_revision_manual`, `aprobado_manual`, `rechazado`…
    #[schema(example = "en_revision_manual")]
    pub estado: &'static str,
    pub mime: String,
    pub bytes: i32,
    pub motivo_rechazo: Option<String>,
    pub subido_en: DateTime<Utc>,
}

#[derive(Serialize, ToSchema)]
pub struct DetalleTramite {
    #[serde(flatten)]
    pub resumen: ResumenTramite,
    pub observaciones: Option<String>,
    /// Historial de estados, del más viejo al más nuevo.
    pub eventos: Vec<EventoTramite>,
    /// Documentos que pide este trámite según el tipo de persona del titular (RF-DOC-01).
    pub requisitos: Vec<RequisitoTramite>,
}

impl From<tramites::DetalleTramite> for DetalleTramite {
    fn from(d: tramites::DetalleTramite) -> Self {
        DetalleTramite {
            resumen: d.resumen.into(),
            observaciones: d.observaciones,
            eventos: d
                .eventos
                .into_iter()
                .map(|e| EventoTramite {
                    de: e.de.map(EstadoTramite::as_str),
                    a: e.a.as_str(),
                    motivo: e.motivo,
                    creado_en: e.creado_en,
                })
                .collect(),
            requisitos: d
                .requisitos
                .into_iter()
                .map(|r| RequisitoTramite {
                    documento: d
                        .documentos
                        .iter()
                        .find(|x| x.clave == r.clave)
                        .map(|x| DocumentoTramite {
                            id: x.id.0,
                            estado: x.estado.as_str(),
                            mime: x.mime.clone(),
                            bytes: x.bytes,
                            motivo_rechazo: x.motivo_rechazo.clone(),
                            subido_en: x.subido_en,
                        }),
                    clave: r.clave,
                    nombre: r.nombre,
                    obligatorio: r.obligatorio,
                    condicion: r.condicion,
                })
                .collect(),
        }
    }
}

#[derive(Serialize, ToSchema)]
pub struct PaginaTramites {
    pub elementos: Vec<ResumenTramite>,
    pub total: i64,
}

#[derive(Deserialize, IntoParams)]
#[into_params(parameter_in = Query)]
pub struct ConsultaTramites {
    /// Estado exacto (`recibido`, `en_revision`…).
    pub estado: Option<String>,
    /// `cedula`, `no_adeudo`…
    pub tipo: Option<String>,
    /// Solo los que no han terminado.
    pub abiertos: Option<bool>,
    #[param(minimum = 1, example = 1)]
    pub pagina: Option<u32>,
    #[param(minimum = 1, maximum = 100, example = 20)]
    pub por_pagina: Option<u32>,
}

pub fn tipo(s: &str) -> Result<TipoTramite, catastro_core::ErrorDominio> {
    s.parse()
        .map_err(|_| catastro_core::ErrorDominio::en("tipo", "Tipo de trámite desconocido"))
}

pub fn estado(s: &str) -> Result<EstadoTramite, catastro_core::ErrorDominio> {
    s.parse()
        .map_err(|_| catastro_core::ErrorDominio::en("estado", "Estado de trámite desconocido"))
}

/// Documento para el expediente.
#[derive(ToSchema)]
#[allow(dead_code)] // solo describe el multipart en OpenAPI
pub struct SubidaDocumento {
    /// Clave del tipo de documento (`INE`, `PREDIAL`…).
    #[schema(example = "INE")]
    pub tipo: String,
    #[schema(value_type = String, format = Binary)]
    pub archivo: Vec<u8>,
}

/// Dictamen de ventanilla sobre un documento.
#[derive(Deserialize, ToSchema)]
pub struct RevisionDocumento {
    pub aprobar: bool,
    /// Obligatorio al rechazar; lo ve el solicitante.
    pub motivo: Option<String>,
}

#[derive(Deserialize, ToSchema)]
pub struct Regreso {
    /// Lo que debe corregir el solicitante; obligatorio.
    #[schema(example = "La superficie del título no coincide con la del predio")]
    pub motivo: String,
}

/// Cédula o constancia ya emitida y firmada.
#[derive(Serialize, ToSchema)]
pub struct DocumentoEmitido {
    #[schema(example = "CED-2026-000123")]
    pub folio: String,
    /// UUID público del QR (`/v/{uuid}`).
    pub uuid: Uuid,
    pub vigente_hasta: Option<NaiveDate>,
    /// Estado efectivo: `vigente`, `vencido`, `sustituido` o `cancelado`.
    #[schema(example = "vigente")]
    pub estado: String,
}

impl From<catastro_core::emision::DocumentoTramite> for DocumentoEmitido {
    fn from(d: catastro_core::emision::DocumentoTramite) -> Self {
        DocumentoEmitido {
            folio: d.folio,
            uuid: d.uuid,
            vigente_hasta: d.vigente_hasta,
            estado: d.estado,
        }
    }
}
