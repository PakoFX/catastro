//! Órdenes de trabajo del editor cartográfico (RF-EDI-01..04, ERS §7.3): quién traza,
//! quién autoriza y en qué estado. Separación de funciones también en `CHECK` (0001).

use std::future::Future;

use chrono::{DateTime, Utc};
use rust_decimal::Decimal;
use uuid::Uuid;

use crate::compartido::{Actor, ErrorDominio, PredioId, Resultado, Rol, TramiteId, UsuarioId};
use crate::puertos::ResultadoInfra;
use crate::tramites::TipoTramite;

enum_bd! {
    pub enum EstadoOt {
        Abierta => "abierta",
        EnTrazo => "en_trazo",
        PorAutorizar => "por_autorizar",
        Cerrada => "cerrada",
        Cancelada => "cancelada",
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum EventoOt {
    /// El editor guarda un borrador; la primera vez la OT queda a su nombre.
    Trazar,
    /// El editor tira su borrador.
    Descartar,
    EnviarAAutorizacion,
    /// El Director devuelve el trazo al editor con motivo.
    Regresar {
        motivo: String,
    },
    /// El Director aplica el trazo; la OT se cierra.
    Autorizar,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct OrdenTrabajo {
    pub id: i64,
    pub tramite_id: TramiteId,
    pub estado: EstadoOt,
    pub abierta_por: UsuarioId,
    pub editor_id: Option<UsuarioId>,
    pub autorizada_por: Option<UsuarioId>,
    pub observaciones: Option<String>,
}

impl OrdenTrabajo {
    /// Valida rol, separación de funciones y estado; muta `self`.
    pub fn aplicar(&mut self, evento: &EventoOt, actor: &Actor, hay_borrador: bool) -> Resultado<()> {
        use EstadoOt as E;
        let rol = match evento {
            EventoOt::Regresar { .. } | EventoOt::Autorizar => Rol::Director,
            _ => Rol::Editor,
        };
        if actor.rol != rol {
            return Err(ErrorDominio::Prohibido(
                "este paso de la orden de trabajo no te corresponde",
            ));
        }
        if rol == Rol::Editor && self.editor_id.is_some_and(|e| e != actor.usuario_id) {
            return Err(ErrorDominio::Prohibido("la orden de trabajo la traza otro editor"));
        }
        let invalida = || ErrorDominio::TransicionInvalida {
            entidad: "orden de trabajo",
            estado: self.estado.as_str(),
            evento: match evento {
                EventoOt::Trazar => "trazar",
                EventoOt::Descartar => "descartar",
                EventoOt::EnviarAAutorizacion => "enviar a autorización",
                EventoOt::Regresar { .. } => "regresar",
                EventoOt::Autorizar => "autorizar",
            },
        };
        self.estado = match (self.estado, evento) {
            (E::Abierta | E::EnTrazo, EventoOt::Trazar) => {
                self.editor_id = Some(actor.usuario_id);
                E::EnTrazo
            }
            (E::EnTrazo, EventoOt::Descartar) => E::Abierta,
            (E::EnTrazo, EventoOt::EnviarAAutorizacion) if hay_borrador => E::PorAutorizar,
            (E::EnTrazo, EventoOt::EnviarAAutorizacion) => {
                return Err(ErrorDominio::Conflicto("Traza el predio antes de enviarlo".into()));
            }
            (E::PorAutorizar, EventoOt::Regresar { motivo }) => {
                let motivo = motivo.trim();
                if motivo.is_empty() {
                    return Err(ErrorDominio::Validacion {
                        campo: "motivo",
                        mensaje: "El motivo es obligatorio".into(),
                    });
                }
                self.observaciones = Some(motivo.to_owned());
                E::EnTrazo
            }
            (E::PorAutorizar, EventoOt::Autorizar) => {
                // RF-EDI-04 / §4.2: ni quien trazó ni quien abrió la OT la autorizan.
                if Some(actor.usuario_id) == self.editor_id || actor.usuario_id == self.abierta_por {
                    return Err(ErrorDominio::SeparacionFunciones(
                        "quien traza o abre la orden no la autoriza",
                    ));
                }
                self.autorizada_por = Some(actor.usuario_id);
                E::Cerrada
            }
            _ => return Err(invalida()),
        };
        Ok(())
    }
}

/// Resultado de validar un trazo contra el municipio, las manzanas y los predios vivos.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ValidacionTrazo {
    /// `false` = el polígono se cruza consigo mismo (lo demás no se evalúa).
    pub valida: bool,
    /// Área en UTM 15N (RF-EDI-02).
    pub area_m2: Decimal,
    pub dentro_municipio: bool,
    /// Número de la manzana que lo contiene, si alguna.
    pub manzana: Option<String>,
    /// Clave (o «en trámite N») del primer predio con el que se traslapa.
    pub traslape: Option<String>,
}

impl ValidacionTrazo {
    /// RF-EDI-03: dentro del municipio y de una manzana, sin traslape.
    pub fn es_valido(&self) -> bool {
        self.valida && self.dentro_municipio && self.manzana.is_some() && self.traslape.is_none()
    }

    /// El primer problema, para el 422 al guardar.
    pub fn problema(&self) -> Option<String> {
        if !self.valida {
            Some("El polígono se cruza consigo mismo".into())
        } else if !self.dentro_municipio {
            Some("El trazo queda fuera del límite municipal".into())
        } else if self.manzana.is_none() {
            Some("El trazo no cae dentro de una manzana".into())
        } else {
            self.traslape
                .as_ref()
                .map(|p| format!("El trazo se encima con el predio {p}"))
        }
    }
}

/// Renglón de la lista de órdenes.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ResumenOt {
    pub id: i64,
    pub estado: EstadoOt,
    pub tipo: String,
    pub tramite_folio: String,
    pub titular: String,
    pub colonia: Option<String>,
    pub abierta_en: DateTime<Utc>,
    pub editor: Option<String>,
}

/// Lo que el editor necesita para trazar.
#[derive(Debug, Clone, PartialEq)]
pub struct DetalleOt {
    pub resumen: ResumenOt,
    pub tipo_tramite: TipoTramite,
    pub abierta_por: UsuarioId,
    pub editor_id: Option<UsuarioId>,
    pub observaciones: Option<String>,
    pub predio_id: PredioId,
    pub predio_uuid: Uuid,
    pub superficie_escritura: Decimal,
    pub domicilio: Option<String>,
    /// [oeste, sur, este, norte] de la colonia declarada, para acercar el mapa.
    pub caja_colonia: Option<[f64; 4]>,
    /// GeoJSON (MultiPolygon) del borrador.
    pub borrador: Option<serde_json::Value>,
    pub clave: Option<String>,
}

/// Datos para asignar la clave al autorizar: manzana que contiene el trazo.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct UbicacionClave {
    pub manzana_id: i64,
    pub zona: String,
    pub region: String,
    pub manzana: String,
    /// Siguiente lote libre de la manzana (3 dígitos).
    pub lote: String,
}

pub trait RepoOrdenes {
    /// RF-MOV-01: predio en trámite (sin geometría ni clave) que solo ve quien lo pide.
    fn crear_predio_en_tramite(
        &mut self,
        tipo_predio: &str,
        superficie_m2: Decimal,
        colonia: Option<i64>,
        domicilio: &str,
    ) -> impl Future<Output = ResultadoInfra<PredioId>> + Send;
    fn abrir_ot(
        &mut self,
        tramite: TramiteId,
        tipo: TipoTramite,
        abierta_por: UsuarioId,
    ) -> impl Future<Output = ResultadoInfra<i64>> + Send;
    fn listar_ot(&mut self, estados: &[EstadoOt]) -> impl Future<Output = ResultadoInfra<Vec<ResumenOt>>> + Send;
    fn detalle_ot(&mut self, id: i64) -> impl Future<Output = ResultadoInfra<Option<DetalleOt>>> + Send;
    fn ot_para_actualizar(&mut self, id: i64) -> impl Future<Output = ResultadoInfra<Option<OrdenTrabajo>>> + Send;
    fn guardar_ot(&mut self, ot: &OrdenTrabajo) -> impl Future<Output = ResultadoInfra<()>> + Send;
    /// `geojson` = un Polygon o MultiPolygon en WGS84.
    fn validar_trazo(
        &mut self,
        predio: PredioId,
        geojson: &str,
    ) -> impl Future<Output = ResultadoInfra<ValidacionTrazo>> + Send;
    /// `None` borra el borrador.
    fn guardar_borrador(
        &mut self,
        ot: i64,
        predio: PredioId,
        geojson: Option<&str>,
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
    /// Manzana del borrador y siguiente lote; `None` si el borrador ya no cae en una.
    fn ubicacion_borrador(
        &mut self,
        ot: i64,
        predio: PredioId,
    ) -> impl Future<Output = ResultadoInfra<Option<UbicacionClave>>> + Send;
    /// Aplica el borrador al predio con su clave, lo activa, da la propiedad al titular
    /// del trámite y deja la ficha catastral.
    /// Los triggers de PostGIS vuelven a validar: `Ok(Err(motivo))` si rechazan el trazo
    /// (traslape que apareció entretanto, fuera de manzana o clave repetida).
    fn aplicar_alta(
        &mut self,
        ot: i64,
        tramite: TramiteId,
        predio: PredioId,
        u: &UbicacionClave,
        digito: char,
    ) -> impl Future<Output = ResultadoInfra<Result<(), String>>> + Send;
}

#[cfg(test)]
mod pruebas {
    use super::*;
    use crate::compartido::PersonaId;

    fn actor(id: i64, rol: Rol) -> Actor {
        Actor {
            usuario_id: UsuarioId(id),
            persona_id: PersonaId(id),
            rol,
        }
    }

    fn ot() -> OrdenTrabajo {
        OrdenTrabajo {
            id: 1,
            tramite_id: TramiteId(1),
            estado: EstadoOt::Abierta,
            abierta_por: UsuarioId(10),
            editor_id: None,
            autorizada_por: None,
            observaciones: None,
        }
    }

    #[test]
    fn rf_edi_camino_feliz_y_regreso() {
        let (edi, dir) = (actor(20, Rol::Editor), actor(30, Rol::Director));
        let mut o = ot();
        o.aplicar(&EventoOt::Trazar, &edi, false).unwrap();
        assert_eq!((o.estado, o.editor_id), (EstadoOt::EnTrazo, Some(UsuarioId(20))));
        assert!(
            o.aplicar(&EventoOt::EnviarAAutorizacion, &edi, false).is_err(),
            "sin borrador"
        );
        o.aplicar(&EventoOt::EnviarAAutorizacion, &edi, true).unwrap();
        assert!(
            o.aplicar(&EventoOt::Regresar { motivo: " ".into() }, &dir, true)
                .is_err()
        );
        o.aplicar(
            &EventoOt::Regresar {
                motivo: "Cierra el polígono".into(),
            },
            &dir,
            true,
        )
        .unwrap();
        assert_eq!(o.estado, EstadoOt::EnTrazo);
        o.aplicar(&EventoOt::EnviarAAutorizacion, &edi, true).unwrap();
        o.aplicar(&EventoOt::Autorizar, &dir, true).unwrap();
        assert_eq!((o.estado, o.autorizada_por), (EstadoOt::Cerrada, Some(UsuarioId(30))));
    }

    #[test]
    fn rf_edi_04_separacion_de_funciones() {
        let mut o = ot();
        o.aplicar(&EventoOt::Trazar, &actor(20, Rol::Editor), false).unwrap();
        // Otro editor no toma una OT ajena; el Director no traza; el editor no autoriza.
        assert!(matches!(
            o.aplicar(&EventoOt::Trazar, &actor(21, Rol::Editor), false),
            Err(ErrorDominio::Prohibido(_))
        ));
        assert!(o.aplicar(&EventoOt::Trazar, &actor(30, Rol::Director), false).is_err());
        o.aplicar(&EventoOt::EnviarAAutorizacion, &actor(20, Rol::Editor), true)
            .unwrap();
        assert!(o.aplicar(&EventoOt::Autorizar, &actor(20, Rol::Editor), true).is_err());
        // Un Director que trazó (mismo usuario) o abrió la OT no autoriza.
        assert!(matches!(
            o.aplicar(&EventoOt::Autorizar, &actor(10, Rol::Director), true),
            Err(ErrorDominio::SeparacionFunciones(_))
        ));
    }

    #[test]
    fn rf_edi_03_problema_del_trazo() {
        let mut v = ValidacionTrazo {
            valida: true,
            area_m2: Decimal::ONE,
            dentro_municipio: true,
            manzana: Some("001".into()),
            traslape: None,
        };
        assert!(v.es_valido() && v.problema().is_none());
        v.traslape = Some("0104000010605800200007".into());
        assert_eq!(
            v.problema().unwrap(),
            "El trazo se encima con el predio 0104000010605800200007"
        );
        v.dentro_municipio = false;
        assert_eq!(v.problema().unwrap(), "El trazo queda fuera del límite municipal");
    }
}
