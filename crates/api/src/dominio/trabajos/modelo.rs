//! DTOs de la administración de la cola. Nunca el `payload` (trae datos personales).

use catastro_core::trabajos::{EstadoTrabajo, ResumenTrabajo};
use chrono::{DateTime, Utc};
use serde::{Deserialize, Serialize};
use utoipa::{IntoParams, ToSchema};

/// Estado derivado del trabajo. `fallido` = agotó sus intentos (dead letter).
#[derive(Debug, Clone, Copy, Serialize, Deserialize, ToSchema)]
#[schema(as = EstadoTrabajo)]
#[serde(rename_all = "snake_case")]
pub enum EstadoTrabajoDto {
    Pendiente,
    EnCurso,
    Fallido,
    Terminado,
    Descartado,
}

impl From<EstadoTrabajo> for EstadoTrabajoDto {
    fn from(e: EstadoTrabajo) -> Self {
        match e {
            EstadoTrabajo::Pendiente => Self::Pendiente,
            EstadoTrabajo::EnCurso => Self::EnCurso,
            EstadoTrabajo::Fallido => Self::Fallido,
            EstadoTrabajo::Terminado => Self::Terminado,
            EstadoTrabajo::Descartado => Self::Descartado,
        }
    }
}

impl From<EstadoTrabajoDto> for EstadoTrabajo {
    fn from(e: EstadoTrabajoDto) -> Self {
        match e {
            EstadoTrabajoDto::Pendiente => Self::Pendiente,
            EstadoTrabajoDto::EnCurso => Self::EnCurso,
            EstadoTrabajoDto::Fallido => Self::Fallido,
            EstadoTrabajoDto::Terminado => Self::Terminado,
            EstadoTrabajoDto::Descartado => Self::Descartado,
        }
    }
}

#[derive(Debug, Deserialize, IntoParams)]
#[into_params(parameter_in = Query)]
pub struct ConsultaTrabajos {
    pub estado: Option<EstadoTrabajoDto>,
    /// Tipo exacto del trabajo (`enviar_correo`, `consultar_cargo`…).
    #[param(example = "enviar_correo")]
    pub tipo: Option<String>,
    /// Desde 1.
    #[param(minimum = 1, example = 1)]
    pub pagina: Option<u32>,
    #[param(minimum = 1, maximum = 100, example = 20)]
    pub por_pagina: Option<u32>,
}

#[derive(Debug, Serialize, ToSchema)]
pub struct TrabajoCola {
    #[schema(example = 42)]
    pub id: i64,
    #[schema(example = "enviar_correo")]
    pub tipo: String,
    pub estado: EstadoTrabajoDto,
    #[schema(example = 5)]
    pub intentos: i16,
    #[schema(example = 5)]
    pub max_intentos: i16,
    /// Próximo intento (o cuándo se encoló, si ya terminó).
    pub ejecutar_en: DateTime<Utc>,
    pub terminado_en: Option<DateTime<Utc>>,
    /// Error del último intento. Se conserva tras reintentar, hasta el siguiente intento.
    #[schema(example = "falla de infraestructura: resend caído")]
    pub ultimo_error: Option<String>,
    pub descartado_en: Option<DateTime<Utc>>,
    #[schema(example = "El correo del destinatario no existe")]
    pub motivo_descarte: Option<String>,
}

impl From<ResumenTrabajo> for TrabajoCola {
    fn from(t: ResumenTrabajo) -> Self {
        TrabajoCola {
            id: t.id.0,
            tipo: t.tipo,
            estado: t.estado.into(),
            intentos: t.intentos,
            max_intentos: t.max_intentos,
            ejecutar_en: t.ejecutar_en,
            terminado_en: t.terminado_en,
            ultimo_error: t.ultimo_error,
            descartado_en: t.descartado_en,
            motivo_descarte: t.motivo_descarte,
        }
    }
}

#[derive(Debug, Serialize, ToSchema)]
pub struct PaginaTrabajos {
    pub elementos: Vec<TrabajoCola>,
    /// Total que cumple el filtro (para el paginador).
    #[schema(example = 137)]
    pub total: i64,
}

/// Conteo por estado para los mosaicos del tablero.
#[derive(Debug, Default, Serialize, ToSchema)]
pub struct ResumenCola {
    #[schema(example = 3)]
    pub pendiente: i64,
    #[schema(example = 1)]
    pub en_curso: i64,
    #[schema(example = 2)]
    pub fallido: i64,
    #[schema(example = 1520)]
    pub terminado: i64,
    #[schema(example = 4)]
    pub descartado: i64,
}

impl ResumenCola {
    pub fn de(conteos: Vec<(EstadoTrabajo, i64)>) -> Self {
        let mut r = ResumenCola::default();
        for (estado, n) in conteos {
            *match estado {
                EstadoTrabajo::Pendiente => &mut r.pendiente,
                EstadoTrabajo::EnCurso => &mut r.en_curso,
                EstadoTrabajo::Fallido => &mut r.fallido,
                EstadoTrabajo::Terminado => &mut r.terminado,
                EstadoTrabajo::Descartado => &mut r.descartado,
            } = n;
        }
        r
    }
}

#[derive(Debug, Deserialize, ToSchema)]
pub struct SolicitudDescarte {
    /// Obligatorio: queda en la cola y en la bitácora.
    #[serde(default)]
    #[schema(example = "El correo del destinatario no existe")]
    pub motivo: String,
}
