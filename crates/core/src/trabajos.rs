//! Administración de la cola de trabajos (outbox `auditoria.cola_trabajo`).
//!
//! El estado no es columna: lo deriva `auditoria.v_trabajo` (migración 0007).
//! Un trabajo que agotó `max_intentos` queda `fallido` (dead letter) hasta que
//! el administrador lo reintenta o lo descarta con motivo.

use std::future::Future;

use chrono::{DateTime, Utc};

use crate::compartido::{ErrorDominio, Pagina, Resultado, TrabajoId, UsuarioId};
use crate::puertos::ResultadoInfra;

enum_bd! {
    pub enum EstadoTrabajo {
        Pendiente => "pendiente",
        EnCurso => "en_curso",
        Fallido => "fallido",
        Terminado => "terminado",
        Descartado => "descartado",
    }
}

/// Acción manual del administrador sobre un trabajo.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum AccionTrabajo {
    /// Vuelve a `pendiente` con `intentos = 0`. `ultimo_error` se conserva como
    /// historial hasta el siguiente intento (que lo limpia o lo reemplaza).
    Reintentar,
    /// Lo da por terminado sin ejecutarlo; queda quién y por qué.
    Descartar { motivo: String },
}

impl EstadoTrabajo {
    /// Solo un trabajo `fallido` se toca a mano: uno pendiente o en curso es
    /// del worker, y uno terminado o descartado ya no tiene vuelta.
    pub fn validar(self, accion: &AccionTrabajo) -> Resultado<()> {
        if let AccionTrabajo::Descartar { motivo } = accion
            && motivo.trim().is_empty()
        {
            return Err(ErrorDominio::Validacion {
                campo: "motivo",
                mensaje: "Indica por qué se descarta el trabajo".into(),
            });
        }
        if self == EstadoTrabajo::Fallido {
            return Ok(());
        }
        Err(ErrorDominio::TransicionInvalida {
            entidad: "trabajo",
            estado: self.as_str(),
            evento: match accion {
                AccionTrabajo::Reintentar => "reintentar",
                AccionTrabajo::Descartar { .. } => "descartar",
            },
        })
    }
}

/// Lo que se muestra de un trabajo. Sin `payload`: trae correos y datos personales.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ResumenTrabajo {
    pub id: TrabajoId,
    pub tipo: String,
    pub estado: EstadoTrabajo,
    pub intentos: i16,
    pub max_intentos: i16,
    pub ejecutar_en: DateTime<Utc>,
    pub terminado_en: Option<DateTime<Utc>>,
    pub ultimo_error: Option<String>,
    pub descartado_en: Option<DateTime<Utc>>,
    pub motivo_descarte: Option<String>,
}

#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct FiltroTrabajos {
    pub estado: Option<EstadoTrabajo>,
    pub tipo: Option<String>,
}

pub trait RepoTrabajos {
    /// Página de trabajos (más recientes primero) y el total que cumple el filtro.
    fn listar_trabajos(
        &mut self,
        filtro: &FiltroTrabajos,
        pagina: Pagina,
    ) -> impl Future<Output = ResultadoInfra<(Vec<ResumenTrabajo>, i64)>> + Send;
    fn contar_trabajos(&mut self) -> impl Future<Output = ResultadoInfra<Vec<(EstadoTrabajo, i64)>>> + Send;
    /// Bloquea la fila (`FOR UPDATE`) para que el worker no la tome a la vez.
    fn trabajo_para_actualizar(
        &mut self,
        id: TrabajoId,
    ) -> impl Future<Output = ResultadoInfra<Option<EstadoTrabajo>>> + Send;
    fn aplicar_trabajo(
        &mut self,
        id: TrabajoId,
        accion: &AccionTrabajo,
        por: UsuarioId,
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
}

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn solo_un_fallido_se_reintenta_o_descarta() {
        let descartar = AccionTrabajo::Descartar {
            motivo: "correo inexistente".into(),
        };
        for accion in [AccionTrabajo::Reintentar, descartar] {
            assert!(EstadoTrabajo::Fallido.validar(&accion).is_ok());
            for estado in EstadoTrabajo::TODOS.iter().filter(|e| **e != EstadoTrabajo::Fallido) {
                assert!(matches!(
                    estado.validar(&accion),
                    Err(ErrorDominio::TransicionInvalida { .. })
                ));
            }
        }
    }

    #[test]
    fn descartar_exige_motivo() {
        let r = EstadoTrabajo::Fallido.validar(&AccionTrabajo::Descartar { motivo: "  ".into() });
        assert!(matches!(r, Err(ErrorDominio::Validacion { campo: "motivo", .. })));
    }
}
