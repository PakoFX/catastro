//! DTOs del webhook de Openpay y de su bandeja.

use catastro_core::pagos::EventoWebhook;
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
