//! Documentos del expediente: máquina de estados (ERS §8.2) y reglas del archivo.

use std::future::Future;

use chrono::{DateTime, NaiveDate, Utc};

use crate::compartido::{Actor, DocumentoId, ErrorDominio, Resultado, Rol, TramiteId, UsuarioId};
use crate::puertos::ResultadoInfra;
use crate::tramites::Requisito;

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

    /// Cuenta como entregado: no hay que volver a subirlo.
    pub fn entregado(self) -> bool {
        !matches!(self, Self::Rechazado | Self::Vencido)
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

/// Tipo real por los primeros bytes: el nombre y el `content-type` del navegador no se creen.
pub fn tipo_archivo(datos: &[u8]) -> Resultado<&'static str> {
    let mime = if datos.starts_with(b"%PDF-") {
        "application/pdf"
    } else if datos.starts_with(&[0xFF, 0xD8, 0xFF]) {
        "image/jpeg"
    } else if datos.starts_with(b"\x89PNG\r\n\x1a\n") {
        "image/png"
    } else {
        "application/octet-stream"
    };
    validar_archivo(mime, u32::try_from(datos.len()).unwrap_or(u32::MAX))?;
    Ok(mime)
}

pub fn extension(mime: &str) -> &'static str {
    match mime {
        "application/pdf" => "pdf",
        "image/jpeg" => "jpg",
        _ => "png",
    }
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
    /// Ya pasado por la validación del sistema (`aplicar`).
    pub estado: EstadoDocumento,
    /// Clave del tipo de documento.
    pub clave: String,
    pub storage_key: String,
    pub sha256: [u8; 32],
    pub mime: String,
    pub bytes: u32,
}

/// Documento vigente de cada tipo (el último que se subió), como lo ve el expediente.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct DocumentoExpediente {
    pub id: DocumentoId,
    /// Clave del tipo de documento.
    pub clave: String,
    pub estado: EstadoDocumento,
    pub mime: String,
    pub bytes: i32,
    pub motivo_rechazo: Option<String>,
    pub subido_en: DateTime<Utc>,
}

/// Cómo va el expediente (RF-DOC-01): decide qué se puede subir y cuándo avanza el trámite.
#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct Situacion {
    /// Obligatorios sin documento entregado.
    pub faltan: Vec<String>,
    pub por_revisar: usize,
    /// Claves rechazadas con su motivo.
    pub rechazados: Vec<(String, String)>,
}

pub fn situacion(requisitos: &[Requisito], vigentes: &[DocumentoExpediente]) -> Situacion {
    let de = |clave: &str| vigentes.iter().find(|d| d.clave == clave);
    Situacion {
        faltan: requisitos
            .iter()
            .filter(|r| r.obligatorio && !de(&r.clave).is_some_and(|d| d.estado.entregado()))
            .map(|r| r.clave.clone())
            .collect(),
        por_revisar: vigentes
            .iter()
            .filter(|d| {
                matches!(
                    d.estado,
                    EstadoDocumento::Pendiente | EstadoDocumento::Validando | EstadoDocumento::EnRevisionManual
                )
            })
            .count(),
        rechazados: vigentes
            .iter()
            .filter(|d| d.estado == EstadoDocumento::Rechazado)
            .map(|d| (d.clave.clone(), d.motivo_rechazo.clone().unwrap_or_default()))
            .collect(),
    }
}

impl Situacion {
    /// Todo lo obligatorio entregado y nada rechazado: listo para revisión.
    pub fn completo(&self) -> bool {
        self.faltan.is_empty() && self.rechazados.is_empty()
    }

    /// Ventanilla ya revisó todo: `Some(true)` aprobado, `Some(false)` con observaciones.
    pub fn dictamen(&self) -> Option<bool> {
        (self.por_revisar == 0).then(|| self.completo())
    }

    pub fn observaciones(&self) -> String {
        self.rechazados
            .iter()
            .map(|(c, m)| format!("{c}: {m}"))
            .collect::<Vec<_>>()
            .join("\n")
    }
}

/// Se sube un tipo que el trámite pide y que no esté ya aprobado o en revisión.
pub fn puede_subir(requisitos: &[Requisito], vigentes: &[DocumentoExpediente], clave: &str) -> Resultado<()> {
    if !requisitos.iter().any(|r| r.clave == clave) {
        return Err(ErrorDominio::en("tipo", "Este trámite no pide ese documento"));
    }
    match vigentes.iter().find(|d| d.clave == clave) {
        Some(d) if d.estado.aprobado() => Err(ErrorDominio::Conflicto("Ese documento ya fue aprobado".into())),
        Some(d) if d.estado.entregado() => Err(ErrorDominio::Conflicto("Ese documento ya está en revisión".into())),
        _ => Ok(()),
    }
}

pub trait RepoDocumentos {
    /// Requisitos (según tipo de persona del titular) y el documento vigente de cada tipo.
    fn expediente(
        &mut self,
        folio: &str,
    ) -> impl Future<Output = ResultadoInfra<(Vec<Requisito>, Vec<DocumentoExpediente>)>> + Send;
    fn registrar(&mut self, nuevo: &NuevoDocumento) -> impl Future<Output = ResultadoInfra<DocumentoId>> + Send;
    /// Solo si es de ese trámite (bloquea la fila).
    fn obtener_para_actualizar(
        &mut self,
        tramite: TramiteId,
        id: DocumentoId,
    ) -> impl Future<Output = ResultadoInfra<Option<Documento>>> + Send;
    fn guardar_estado_documento(
        &mut self,
        id: DocumentoId,
        cambio: &CambioDocumento,
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
    /// Llave y tipo del archivo, si es de ese trámite.
    fn archivo(
        &mut self,
        folio: &str,
        id: DocumentoId,
    ) -> impl Future<Output = ResultadoInfra<Option<(String, String)>>> + Send;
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
    fn archivo_por_contenido() {
        assert!(validar_archivo("image/gif", 1024).is_err());
        assert!(validar_archivo("image/png", BYTES_MAXIMO + 1).is_err());
        assert_eq!(tipo_archivo(b"%PDF-1.7 ...").unwrap(), "application/pdf");
        assert_eq!(tipo_archivo(&[0xFF, 0xD8, 0xFF, 0xE0]).unwrap(), "image/jpeg");
        assert!(tipo_archivo(b"MZ\x90\x00 ejecutable").is_err());
        assert!(tipo_archivo(b"").is_err());
    }

    #[test]
    fn expediente_de_punta_a_punta() {
        use EstadoDocumento as E;
        let req = |clave: &str, obligatorio| Requisito {
            clave: clave.into(),
            nombre: clave.into(),
            obligatorio,
            condicion: None,
        };
        let doc = |clave: &str, estado| DocumentoExpediente {
            id: DocumentoId(1),
            clave: clave.into(),
            estado,
            mime: "application/pdf".into(),
            bytes: 10,
            motivo_rechazo: (estado == E::Rechazado).then(|| "Ilegible".into()),
            subido_en: DateTime::<Utc>::MIN_UTC,
        };
        let r = [req("INE", true), req("PREDIAL", true), req("CARTA_PODER", false)];
        let s = situacion(&r, &[doc("INE", E::EnRevisionManual)]);
        assert_eq!(s.faltan, ["PREDIAL"]);
        assert!(!s.completo());
        assert!(puede_subir(&r, &[], "ACTA").is_err());
        assert!(puede_subir(&r, &[doc("INE", E::EnRevisionManual)], "INE").is_err());

        let s = situacion(
            &r,
            &[doc("INE", E::EnRevisionManual), doc("PREDIAL", E::EnRevisionManual)],
        );
        assert!(s.completo());
        assert_eq!(s.dictamen(), None);

        let s = situacion(&r, &[doc("INE", E::AprobadoManual), doc("PREDIAL", E::Rechazado)]);
        assert_eq!(s.dictamen(), Some(false));
        assert_eq!(s.observaciones(), "PREDIAL: Ilegible");
        assert!(puede_subir(&r, &[doc("PREDIAL", E::Rechazado)], "PREDIAL").is_ok());

        let s = situacion(&r, &[doc("INE", E::AprobadoManual), doc("PREDIAL", E::AprobadoManual)]);
        assert_eq!(s.dictamen(), Some(true));
    }
}
