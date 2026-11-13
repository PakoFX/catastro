//! Documentos del expediente: máquina de estados (ERS §8.2) y reglas del archivo.

use std::future::Future;

use chrono::NaiveDate;

use crate::compartido::{Actor, DocumentoId, ErrorDominio, Resultado, Rol, TramiteId, UsuarioId};
use crate::puertos::ResultadoInfra;
use crate::tramites::TipoTramite;

enum_bd! {
    pub enum EstadoDocumento {
        Pendiente => "pendiente",
        Validando => "validando",
        AprobadoAutomatico => "aprobado_automatico",
        EnRevisionManual => "en_revision_manual",
        AprobadoManual => "aprobado_manual",
        Rechazado => "rechazado",
        Vencido => "vencido",
    }
}

impl EstadoDocumento {
    pub fn aprobado(self) -> bool {
        matches!(self, Self::AprobadoAutomatico | Self::AprobadoManual)
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum EventoDocumento {
    /// El worker toma el trabajo de validación.
    TomarValidacion,
    ProveedorCoincide,
    /// No coincide, no hay validador o el proveedor falló: nunca se rechaza por eso.
    EnviarARevision,
    AprobarManual,
    Rechazar {
        motivo: String,
    },
    Vencer,
}

/// Resultado de una transición: lo que el repo escribe.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CambioDocumento {
    pub estado: EstadoDocumento,
    pub revisado_por: Option<UsuarioId>,
    pub motivo_rechazo: Option<String>,
}

/// `actor = None` es el worker. Aprobar/rechazar a mano solo ventanilla (RF-DOC-05).
pub fn aplicar(estado: EstadoDocumento, evento: &EventoDocumento, actor: Option<&Actor>) -> Resultado<CambioDocumento> {
    use EstadoDocumento as E;
    use EventoDocumento as V;
    let manual = matches!(evento, V::AprobarManual | V::Rechazar { .. });
    match (manual, actor) {
        (false, None) => {}
        (true, Some(a)) if a.rol == Rol::Ventanilla => {}
        _ => return Err(ErrorDominio::Prohibido("este evento no corresponde a quien lo intenta")),
    }
    let a = match (estado, evento) {
        (E::Pendiente, V::TomarValidacion) => E::Validando,
        (E::Validando, V::ProveedorCoincide) => E::AprobadoAutomatico,
        (E::Validando, V::EnviarARevision) => E::EnRevisionManual,
        (E::EnRevisionManual, V::AprobarManual) => E::AprobadoManual,
        (E::EnRevisionManual, V::Rechazar { motivo }) => {
            let motivo = motivo.trim();
            if motivo.is_empty() {
                return Err(ErrorDominio::Validacion {
                    campo: "motivo",
                    mensaje: "El motivo de rechazo es obligatorio".into(),
                });
            }
            return Ok(CambioDocumento {
                estado: E::Rechazado,
                revisado_por: actor.map(|a| a.usuario_id),
                motivo_rechazo: Some(motivo.to_owned()),
            });
        }
        (E::AprobadoAutomatico | E::AprobadoManual, V::Vencer) => E::Vencido,
        _ => {
            return Err(ErrorDominio::TransicionInvalida {
                entidad: "documento",
                estado: estado.as_str(),
                evento: match evento {
                    V::TomarValidacion => "tomar validación",
                    V::ProveedorCoincide => "proveedor coincide",
                    V::EnviarARevision => "enviar a revisión",
                    V::AprobarManual => "aprobar",
                    V::Rechazar { .. } => "rechazar",
                    V::Vencer => "vencer",
                },
            });
        }
    };
    Ok(CambioDocumento {
        estado: a,
        revisado_por: actor.map(|a| a.usuario_id),
        motivo_rechazo: None,
    })
}

pub const MIMES_PERMITIDOS: [&str; 3] = ["application/pdf", "image/jpeg", "image/png"];
pub const BYTES_MAXIMO: u32 = 15 * 1024 * 1024;

/// Reglas del archivo (mismas que los CHECK de `tramites.documento`).
pub fn validar_archivo(mime: &str, bytes: u32) -> Resultado<()> {
    if !MIMES_PERMITIDOS.contains(&mime) {
        return Err(ErrorDominio::Validacion {
            campo: "archivo",
            mensaje: "Solo se aceptan PDF, JPG o PNG".into(),
        });
    }
    if bytes == 0 || bytes > BYTES_MAXIMO {
        return Err(ErrorDominio::Validacion {
            campo: "archivo",
            mensaje: "El archivo debe pesar hasta 15 MB".into(),
        });
    }
    Ok(())
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Documento {
    pub id: DocumentoId,
    pub tramite_id: TramiteId,
    pub tipo_documento_id: i16,
    pub estado: EstadoDocumento,
    pub fecha_vigencia: Option<NaiveDate>,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct NuevoDocumento {
    pub tramite_id: TramiteId,
    pub tipo_documento_id: i16,
    pub storage_key: String,
    pub sha256: [u8; 32],
    pub mime: String,
    pub bytes: u32,
}

/// Un requisito del catálogo para un tipo de trámite (RF-DOC-01).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Requisito {
    pub tipo_documento_id: i16,
    pub nombre: String,
    pub obligatorio: bool,
}

/// ¿Cada requisito obligatorio tiene un documento aprobado?
pub fn expediente_completo(requisitos: &[Requisito], documentos: &[Documento]) -> bool {
    requisitos.iter().filter(|r| r.obligatorio).all(|r| {
        documentos
            .iter()
            .any(|d| d.tipo_documento_id == r.tipo_documento_id && d.estado.aprobado())
    })
}

pub trait RepoDocumentos {
    fn registrar(&mut self, nuevo: &NuevoDocumento) -> impl Future<Output = ResultadoInfra<DocumentoId>> + Send;
    fn obtener_para_actualizar(
        &mut self,
        id: DocumentoId,
    ) -> impl Future<Output = ResultadoInfra<Option<Documento>>> + Send;
    fn guardar_estado(
        &mut self,
        id: DocumentoId,
        cambio: &CambioDocumento,
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
    fn del_tramite(&mut self, tramite_id: TramiteId) -> impl Future<Output = ResultadoInfra<Vec<Documento>>> + Send;
    /// Requisitos según tipo de trámite y tipo de persona del titular.
    fn requisitos(
        &mut self,
        tipo: TipoTramite,
        persona_moral: bool,
    ) -> impl Future<Output = ResultadoInfra<Vec<Requisito>>> + Send;
}

#[cfg(test)]
mod pruebas {
    use super::*;
    use crate::compartido::PersonaId;

    fn ven() -> Actor {
        Actor {
            usuario_id: UsuarioId(2),
            persona_id: PersonaId(2),
            rol: Rol::Ventanilla,
        }
    }

    #[test]
    fn falla_del_proveedor_va_a_revision_y_rechazo_exige_motivo() {
        use EstadoDocumento as E;
        assert_eq!(
            aplicar(E::Validando, &EventoDocumento::EnviarARevision, None)
                .unwrap()
                .estado,
            E::EnRevisionManual
        );
        let vacio = EventoDocumento::Rechazar { motivo: " ".into() };
        assert!(aplicar(E::EnRevisionManual, &vacio, Some(&ven())).is_err());
        let c = aplicar(
            E::EnRevisionManual,
            &EventoDocumento::Rechazar {
                motivo: "ilegible".into(),
            },
            Some(&ven()),
        )
        .unwrap();
        assert_eq!((c.estado, c.revisado_por), (E::Rechazado, Some(UsuarioId(2))));
        // El worker no aprueba a mano; ventanilla no toma la validación.
        assert!(aplicar(E::EnRevisionManual, &EventoDocumento::AprobarManual, None).is_err());
        assert!(aplicar(E::Pendiente, &EventoDocumento::TomarValidacion, Some(&ven())).is_err());
        assert!(aplicar(E::Rechazado, &EventoDocumento::Vencer, None).is_err());
    }

    #[test]
    fn archivo_y_expediente() {
        assert!(validar_archivo("application/pdf", 1024).is_ok());
        assert!(validar_archivo("image/gif", 1024).is_err());
        assert!(validar_archivo("image/png", BYTES_MAXIMO + 1).is_err());

        let req = |id, obligatorio| Requisito {
            tipo_documento_id: id,
            nombre: String::new(),
            obligatorio,
        };
        let doc = |id, estado| Documento {
            id: DocumentoId(1),
            tramite_id: TramiteId(1),
            tipo_documento_id: id,
            estado,
            fecha_vigencia: None,
        };
        let requisitos = [req(1, true), req(2, false)];
        assert!(!expediente_completo(
            &requisitos,
            &[doc(1, EstadoDocumento::EnRevisionManual)]
        ));
        assert!(expediente_completo(
            &requisitos,
            &[doc(1, EstadoDocumento::AprobadoManual)]
        ));
    }
}
