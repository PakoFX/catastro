//! DTOs del webhook de Openpay y de su bandeja.

use catastro_core::Dinero;
use catastro_core::pagos::EventoWebhook;

use super::servicio::EstadoPago;
use chrono::{DateTime, Utc};
use serde::{Deserialize, Serialize};
use utoipa::{IntoParams, ToSchema};

/// Lo que se lee del cuerpo del webhook. Lo demás se guarda tal cual en la
/// bandeja pero NO se cree: el estado del cargo se re-consulta a Openpay.
#[derive(Debug, Deserialize, ToSchema)]
pub struct EventoOpenpay {
    /// `verification` al registrar el webhook; `charge.succeeded`, `charge.failed`,
    /// `charge.cancelled`, `charge.refunded`, `chargeback.*`… después.
    #[serde(rename = "type")]
    #[schema(example = "charge.succeeded")]
    pub tipo: String,
    /// Solo en `verification`: se pega en el panel de Openpay para activar el webhook.
    #[schema(example = "Y7sVw2ki")]
    pub verification_code: Option<String>,
    pub transaction: Option<TransaccionOpenpay>,
}

#[derive(Debug, Deserialize, ToSchema)]
pub struct TransaccionOpenpay {
    #[schema(example = "trzjaozcik8msyqshka4")]
    pub id: String,
}

#[derive(Debug, Deserialize, IntoParams)]
#[into_params(parameter_in = Query)]
pub struct ConsultaPagina {
    /// Desde 1.
    #[param(minimum = 1, example = 1)]
    pub pagina: Option<u32>,
    #[param(minimum = 1, maximum = 100, example = 20)]
    pub por_pagina: Option<u32>,
}

/// Renglón de la bandeja. Sin el cuerpo: puede traer nombre y correo del cliente.
#[derive(Debug, Serialize, ToSchema)]
pub struct EventoBandeja {
    #[schema(example = 7)]
    pub id: i64,
    #[schema(example = "charge.succeeded")]
    pub tipo: String,
    /// Id del cargo en Openpay; en `verification`, el código de verificación.
    #[schema(example = "trzjaozcik8msyqshka4")]
    pub openpay_id: String,
    pub recibido_en: DateTime<Utc>,
    /// `null` mientras el worker no lo concilia.
    pub procesado_en: Option<DateTime<Utc>>,
    #[schema(example = "pago desconocido")]
    pub error: Option<String>,
}

impl From<EventoWebhook> for EventoBandeja {
    fn from(e: EventoWebhook) -> Self {
        EventoBandeja {
            id: e.id.0,
            tipo: e.tipo,
            openpay_id: e.openpay_id,
            recibido_en: e.recibido_en,
            procesado_en: e.procesado_en,
            error: e.error,
        }
    }
}

#[derive(Debug, Serialize, ToSchema)]
pub struct PaginaWebhooks {
    pub elementos: Vec<EventoBandeja>,
    #[schema(example = 54)]
    pub total: i64,
}

// ---------------------------------------------------------------------
// Pago en línea del trámite
// ---------------------------------------------------------------------

#[derive(Serialize, ToSchema)]
pub struct ConceptoPago {
    #[schema(example = "Cédula catastral")]
    pub descripcion: String,
    #[schema(value_type = String, example = "969.98")]
    pub monto: Dinero,
}

#[derive(Serialize, ToSchema)]
pub struct OrdenTramite {
    /// `pendiente`, `pagada`, `expirada` o `cancelada`.
    pub estado: &'static str,
    pub fecha_limite: DateTime<Utc>,
}

#[derive(Serialize, ToSchema)]
pub struct CargoTramite {
    pub openpay_id: String,
    /// `card`, `bank_account` (SPEI) o `store` (tienda).
    pub metodo: &'static str,
    /// Estado de Openpay: `in_progress`, `charge_pending`, `completed`, `failed`…
    pub estado: &'static str,
    #[schema(value_type = String, example = "969.98")]
    pub monto: Dinero,
    /// CLABE (SPEI) o referencia de tienda.
    pub referencia: Option<String>,
    /// Código de barras de tienda.
    pub url_comprobante: Option<String>,
    pub creado_en: DateTime<Utc>,
}

/// Cuánto cuesta el trámite y cómo van sus intentos de pago.
#[derive(Serialize, ToSchema)]
pub struct PagoTramite {
    /// Bien municipal, ejido o institución: no genera orden de pago (RF-PAG-08).
    pub exento: bool,
    #[schema(value_type = String, example = "969.98")]
    pub monto: Dinero,
    pub conceptos: Vec<ConceptoPago>,
    pub orden: Option<OrdenTramite>,
    /// Del más reciente al más viejo.
    pub cargos: Vec<CargoTramite>,
    /// Recibo oficial firmado; llega unos segundos después de que el pago se completa.
    pub recibo: Option<ReciboTramite>,
}

#[derive(Serialize, ToSchema)]
pub struct ReciboTramite {
    #[schema(example = "REC-2026-0000451")]
    pub folio: String,
    /// UUID público que va en el QR (`/v/{uuid}`).
    pub uuid: uuid::Uuid,
    pub cancelado: bool,
}

impl From<EstadoPago> for PagoTramite {
    fn from(e: EstadoPago) -> Self {
        PagoTramite {
            exento: e.exento,
            monto: e.monto,
            conceptos: e
                .conceptos
                .into_iter()
                .map(|c| ConceptoPago {
                    descripcion: c.descripcion,
                    monto: c.monto,
                })
                .collect(),
            orden: e.orden.map(|o| OrdenTramite {
                estado: o.estado.as_str(),
                fecha_limite: o.fecha_limite,
            }),
            cargos: e
                .cargos
                .into_iter()
                .map(|c| CargoTramite {
                    openpay_id: c.openpay_id,
                    metodo: c.metodo.as_str(),
                    estado: c.estado.as_str(),
                    monto: c.monto,
                    referencia: c.referencia,
                    url_comprobante: c.url_comprobante,
                    creado_en: c.creado_en,
                })
                .collect(),
            recibo: e.recibo.map(|r| ReciboTramite {
                folio: r.folio,
                uuid: r.uuid,
                cancelado: r.cancelado,
            }),
        }
    }
}

/// Cómo se quiere pagar. Con tarjeta van el token de Openpay.js y el `device_session_id`
/// (nunca los datos de la tarjeta).
#[derive(Serialize, Deserialize, ToSchema)]
pub struct SolicitudPago {
    /// `card`, `bank_account` (SPEI) o `store` (tienda).
    #[schema(example = "bank_account")]
    pub metodo: String,
    pub source_id: Option<String>,
    pub device_session_id: Option<String>,
}

#[derive(Serialize, Deserialize, ToSchema)]
pub struct CargoCreado {
    pub openpay_id: String,
    pub metodo: String,
    pub estado: String,
    #[schema(value_type = String, example = "969.98")]
    pub monto: Dinero,
    pub referencia: Option<String>,
    pub url_comprobante: Option<String>,
    /// Con tarjeta: a dónde mandar al navegador para 3D Secure.
    pub url_3ds: Option<String>,
}

// ---------------------------------------------------------------------
// Conciliación (RF-PAG-07)
// ---------------------------------------------------------------------

#[derive(Serialize, ToSchema)]
pub struct DiscrepanciaPago {
    pub pago_id: i64,
    #[schema(example = "trzjaozcik8msyqshka4")]
    pub openpay_id: String,
    #[schema(example = "CAT-2026-000123")]
    pub folio: String,
    #[schema(example = "bank_account")]
    pub metodo: String,
    #[schema(value_type = String, example = "969.98")]
    pub monto: Dinero,
    #[schema(value_type = String, example = "969.98")]
    pub monto_orden: Dinero,
    pub completado_en: Option<DateTime<Utc>>,
    #[schema(example = "Cobro duplicado: la orden ya estaba pagada; devolver en Openpay")]
    pub motivo: String,
}

#[derive(Serialize, ToSchema)]
pub struct ReporteConciliacion {
    pub discrepancias: Vec<DiscrepanciaPago>,
    /// Cargos que esperan confirmación de Openpay (SPEI y tienda sin pagar, 3DS a medias).
    pub cargos_abiertos: i64,
    /// Siguiente corrida automática.
    pub siguiente: Option<DateTime<Utc>>,
}

impl From<super::servicio::ReporteConciliacion> for ReporteConciliacion {
    fn from(r: super::servicio::ReporteConciliacion) -> Self {
        Self {
            discrepancias: r
                .discrepancias
                .into_iter()
                .map(|d| DiscrepanciaPago {
                    pago_id: d.pago_id.0,
                    openpay_id: d.openpay_id,
                    folio: d.folio,
                    metodo: d.metodo,
                    monto: d.monto,
                    monto_orden: d.monto_orden,
                    completado_en: d.completado_en,
                    motivo: d.motivo,
                })
                .collect(),
            cargos_abiertos: r.cargos_abiertos,
            siguiente: r.siguiente,
        }
    }
}

#[derive(Serialize, ToSchema)]
pub struct CorridaConciliacion {
    pub ordenes_expiradas: i32,
    /// Re-consultas encoladas; el worker las hace en segundos.
    pub cargos_por_consultar: i32,
}

#[derive(Deserialize, ToSchema)]
pub struct ResolucionDiscrepancia {
    /// Qué se hizo (p. ej. «Devuelto en el panel de Openpay el 13/11»).
    #[schema(example = "Devuelto en el panel de Openpay")]
    pub nota: String,
}
