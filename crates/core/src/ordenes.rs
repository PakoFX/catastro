//! Órdenes de trabajo del editor cartográfico (RF-EDI-01..04, ERS §7.3): quién traza,
//! quién autoriza y en qué estado. Separación de funciones también en `CHECK` (0001).

use std::future::Future;

use chrono::{DateTime, Utc};
use rust_decimal::Decimal;
use uuid::Uuid;

use crate::compartido::{Actor, ErrorDominio, PredioId, Resultado, Rol, TramiteId, UsuarioId};
use crate::estadisticas::TipoZona;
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
    /// El Director la cancela con motivo (RF-MOV-02: controversia a favor del propietario).
    Cancelar {
        motivo: String,
    },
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
            EventoOt::Regresar { .. } | EventoOt::Autorizar | EventoOt::Cancelar { .. } => Rol::Director,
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
                EventoOt::Cancelar { .. } => "cancelar",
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
            (E::PorAutorizar, EventoOt::Regresar { motivo } | EventoOt::Cancelar { motivo }) => {
                let motivo = motivo.trim();
                if motivo.is_empty() {
                    return Err(ErrorDominio::Validacion {
                        campo: "motivo",
                        mensaje: "El motivo es obligatorio".into(),
                    });
                }
                self.observaciones = Some(motivo.to_owned());
                if matches!(evento, EventoOt::Cancelar { .. }) {
                    E::Cancelada
                } else {
                    E::EnTrazo
                }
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

enum_bd! {
    /// Papel del predio en la OT: el que ya existe y cambia o se da de baja (origen), o el
    /// que queda (resultado). Alta: un resultado; fusión: el lote menor es el resultado y
    /// los demás origen; subdivisión: la madre es origen y los lotes nacen al autorizar.
    pub enum RolOt {
        Origen => "origen",
        Resultado => "resultado",
    }
}

/// Anillo exterior `[lng, lat]` sin el vértice de cierre.
pub type Anillo = Vec<[f64; 2]>;

#[derive(Debug, Clone, PartialEq)]
pub struct PredioOt {
    pub predio_id: PredioId,
    pub uuid: Uuid,
    pub rol: RolOt,
    pub clave: Option<String>,
    pub estado: String,
    /// Calculada (UTM 15N) si ya tiene geometría; la de la escritura si no.
    pub superficie_m2: Decimal,
    /// Geometría vigente (una entrada por parte).
    pub contorno: Vec<Anillo>,
    /// Borrador del editor: un polígono por lote.
    pub lotes: Vec<Anillo>,
}

/// Lo que el editor necesita para trazar.
#[derive(Debug, Clone, PartialEq)]
pub struct DetalleOt {
    pub resumen: ResumenOt,
    pub tipo_tramite: TipoTramite,
    pub abierta_por: UsuarioId,
    pub editor_id: Option<UsuarioId>,
    pub observaciones: Option<String>,
    pub predios: Vec<PredioOt>,
    pub domicilio: Option<String>,
    /// [oeste, sur, este, norte] de la colonia declarada, para acercar el mapa.
    pub caja_colonia: Option<[f64; 4]>,
    /// Cambio de propietario: plazo y oposición (RF-MOV-02).
    pub oposicion: Option<crate::propiedad::Oposicion>,
    /// Cambio de zona: la vigente del predio y la propuesta.
    pub zona: Option<CambioZona>,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CambioZona {
    pub actual: Option<TipoZona>,
    pub propuesta: TipoZona,
    pub motivo: String,
}

/// Predio que ventanilla busca por clave para cambiarle la zona.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct PredioZona {
    pub predio: PredioId,
    pub titular: Option<crate::compartido::PersonaId>,
    pub activo: bool,
    pub zona: Option<TipoZona>,
    /// Ya tiene un movimiento sin terminar.
    pub en_curso: bool,
}

impl DetalleOt {
    /// Renglón que guarda el trazo: la madre en una subdivisión, el resultado en lo demás.
    pub fn trazo(&self) -> Option<&PredioOt> {
        let rol = if self.tipo_tramite == TipoTramite::Subdivision {
            RolOt::Origen
        } else {
            RolOt::Resultado
        };
        self.predios.iter().find(|p| p.rol == rol)
    }

    pub fn lotes(&self) -> &[Anillo] {
        self.trazo().map(|p| &p.lotes[..]).unwrap_or_default()
    }

    /// Los predios de la propia OT no cuentan como traslape (la madre, los que se fusionan).
    pub fn excluir(&self) -> Vec<PredioId> {
        self.predios.iter().map(|p| p.predio_id).collect()
    }

    /// Contra qué se compara el área trazada: la escritura (alta), la suma de los que se
    /// fusionan o el predio madre.
    pub fn superficie_referencia(&self) -> Decimal {
        self.predios
            .iter()
            .filter(|p| self.tipo_tramite != TipoTramite::Subdivision || p.rol == RolOt::Origen)
            .map(|p| p.superficie_m2)
            .sum()
    }
}

/// Validación del trazo completo de la OT (uno o varios lotes).
#[derive(Debug, Clone, PartialEq)]
pub struct ValidacionOt {
    pub lotes: Vec<ValidacionTrazo>,
    pub area_m2: Decimal,
    pub referencia_m2: Decimal,
    /// Subdivisión: los lotes quedan dentro de la madre.
    pub dentro_origen: Option<bool>,
    /// Subdivisión (RF-MOV-04): la suma de los lotes es la superficie de la madre.
    pub cuadra: Option<bool>,
    pub problema: Option<String>,
}

impl ValidacionOt {
    pub fn es_valida(&self) -> bool {
        self.problema.is_none()
    }
}

/// Reglas de conjunto sobre la validación de cada lote. `encimados`: algún par de lotes
/// comparte interior. ponytail: tolerancia fija de 1 m² o 0.5 % para cuadrar la subdivisión.
pub fn evaluar(
    tipo: TipoTramite,
    lotes: Vec<ValidacionTrazo>,
    encimados: bool,
    dentro_origen: Option<bool>,
    referencia_m2: Decimal,
) -> ValidacionOt {
    let area_m2: Decimal = lotes.iter().map(|l| l.area_m2).sum();
    let subdivision = tipo == TipoTramite::Subdivision;
    let cuadra = subdivision.then(|| {
        let tolerancia = (referencia_m2 * Decimal::new(5, 3)).max(Decimal::ONE);
        (area_m2 - referencia_m2).abs() <= tolerancia
    });
    let varios = lotes.len() > 1;
    let problema = if lotes.is_empty() {
        Some("Traza el predio".into())
    } else if subdivision && lotes.len() < 2 {
        Some("La subdivisión necesita al menos dos lotes".into())
    } else if !subdivision && varios {
        Some("Traza un solo polígono".into())
    } else if let Some((i, p)) = lotes.iter().enumerate().find_map(|(i, l)| l.problema().map(|p| (i, p))) {
        Some(if varios { format!("Lote {}: {p}", i + 1) } else { p })
    } else if encimados {
        Some("Los lotes se enciman entre sí".into())
    } else if dentro_origen == Some(false) {
        Some("Los lotes salen del predio madre".into())
    } else if cuadra == Some(false) {
        Some(format!(
            "La suma de los lotes ({} m²) no cuadra con el predio madre ({} m²)",
            area_m2.round_dp(2),
            referencia_m2.round_dp(2)
        ))
    } else {
        None
    };
    ValidacionOt {
        lotes,
        area_m2,
        referencia_m2,
        dentro_origen,
        cuadra,
        problema,
    }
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

/// `Ok(Err(motivo))`: los triggers de PostGIS rechazaron el cambio (traslape que apareció
/// entretanto, fuera de manzana o clave repetida).
pub type Aplicado<T = ()> = ResultadoInfra<Result<T, String>>;

pub trait RepoOrdenes {
    /// RF-MOV-01: predio en trámite (sin geometría ni clave) que solo ve quien lo pide.
    fn crear_predio_en_tramite(
        &mut self,
        tipo_predio: &str,
        superficie_m2: Decimal,
        colonia: Option<i64>,
        domicilio: &str,
    ) -> impl Future<Output = ResultadoInfra<PredioId>> + Send;
    /// RF-MOV-03/04: por qué no procede la fusión o subdivisión de estos predios (`None` = procede).
    fn motivo_no_movimiento(
        &mut self,
        tipo: TipoTramite,
        predios: &[PredioId],
    ) -> impl Future<Output = ResultadoInfra<Option<String>>> + Send;
    /// Abre la OT con sus predios y sus papeles; en una fusión propone la unión como borrador.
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
    /// `geojson` = un Polygon en WGS84. `excluir`: predios de la misma OT.
    fn validar_trazo(
        &mut self,
        excluir: &[PredioId],
        geojson: &str,
    ) -> impl Future<Output = ResultadoInfra<ValidacionTrazo>> + Send;
    /// ¿Algún par de lotes comparte interior? ¿Quedan dentro de `origen`?
    fn revisar_lotes(
        &mut self,
        origen: Option<PredioId>,
        lotes: &[String],
    ) -> impl Future<Output = ResultadoInfra<(bool, Option<bool>)>> + Send;
    /// Lista vacía = descartar el borrador.
    fn guardar_lotes(
        &mut self,
        ot: i64,
        predio: PredioId,
        lotes: &[String],
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
    /// RF-EDI-05: índices de `lotes` en espiral horaria dentro de su manzana, desde el noroeste.
    fn orden_espiral(&mut self, lotes: &[String]) -> impl Future<Output = ResultadoInfra<Vec<usize>>> + Send;
    /// Manzana que contiene la geometría y su siguiente lote libre.
    fn ubicacion(&mut self, geojson: &str) -> impl Future<Output = ResultadoInfra<Option<UbicacionClave>>> + Send;
    /// Predio nuevo de una subdivisión: copia los datos de la madre, en trámite y en la OT.
    fn nuevo_lote(
        &mut self,
        ot: i64,
        madre: PredioId,
        geojson: &str,
    ) -> impl Future<Output = ResultadoInfra<PredioId>> + Send;
    /// Activa un predio nuevo con su trazo y clave; propietarios: los de `copiar_de` o el
    /// titular del trámite al 100 %. Deja la ficha catastral con `causa`.
    #[allow(clippy::too_many_arguments)]
    fn activar(
        &mut self,
        ot: i64,
        tramite: TramiteId,
        predio: PredioId,
        geojson: &str,
        u: &UbicacionClave,
        digito: char,
        copiar_de: Option<PredioId>,
        causa: &str,
    ) -> impl Future<Output = Aplicado> + Send;
    /// Nueva geometría de un predio que ya tiene clave (el resultado de una fusión).
    fn cambiar_geometria(
        &mut self,
        ot: i64,
        tramite: TramiteId,
        predio: PredioId,
        geojson: &str,
        causa: &str,
    ) -> impl Future<Output = Aplicado> + Send;
    fn predio_para_zona(&mut self, clave: &str) -> impl Future<Output = ResultadoInfra<Option<PredioZona>>> + Send;
    fn proponer_zona(
        &mut self,
        ot: i64,
        zona: TipoZona,
        motivo: &str,
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
    /// Fija la zona propia del predio y deja la ficha.
    fn aplicar_zona(
        &mut self,
        tramite: TramiteId,
        predio: PredioId,
        zona: TipoZona,
        causa: &str,
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
    /// RF-MOV-05: baja sin borrar nada; cierra la propiedad vigente y deja la ficha.
    fn dar_de_baja(
        &mut self,
        tramite: TramiteId,
        predio: PredioId,
        causa: &str,
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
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

    fn lote(area: i64) -> ValidacionTrazo {
        ValidacionTrazo {
            valida: true,
            area_m2: Decimal::from(area),
            dentro_municipio: true,
            manzana: Some("001".into()),
            traslape: None,
        }
    }

    #[test]
    fn rf_mov_04_la_subdivision_cuadra_con_la_madre() {
        let sub = TipoTramite::Subdivision;
        let v = evaluar(sub, vec![lote(100), lote(100)], false, Some(true), Decimal::from(200));
        assert!(v.es_valida(), "{v:?}");
        assert_eq!(v.cuadra, Some(true));
        let v = evaluar(sub, vec![lote(100), lote(90)], false, Some(true), Decimal::from(200));
        assert!(v.problema.unwrap().starts_with("La suma de los lotes (190 m²)"));
        let v = evaluar(sub, vec![lote(200)], false, Some(true), Decimal::from(200));
        assert_eq!(v.problema.unwrap(), "La subdivisión necesita al menos dos lotes");
        let v = evaluar(sub, vec![lote(100), lote(100)], true, Some(true), Decimal::from(200));
        assert_eq!(v.problema.unwrap(), "Los lotes se enciman entre sí");
        let mut fuera = lote(100);
        fuera.manzana = None;
        let v = evaluar(sub, vec![lote(100), fuera], false, Some(false), Decimal::from(200));
        assert_eq!(v.problema.unwrap(), "Lote 2: El trazo no cae dentro de una manzana");
    }

    #[test]
    fn rf_mov_03_alta_y_fusion_son_un_poligono() {
        for tipo in [TipoTramite::Alta, TipoTramite::Fusion] {
            let v = evaluar(tipo, vec![lote(150)], false, None, Decimal::from(200));
            assert!(
                v.es_valida() && v.cuadra.is_none(),
                "la diferencia con la escritura solo se informa"
            );
            let v = evaluar(tipo, vec![lote(100), lote(100)], false, None, Decimal::from(200));
            assert_eq!(v.problema.unwrap(), "Traza un solo polígono");
            assert_eq!(
                evaluar(tipo, vec![], false, None, Decimal::ZERO).problema.unwrap(),
                "Traza el predio"
            );
        }
    }
}
