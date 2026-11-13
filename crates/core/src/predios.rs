//! Predios: estados (ERS §8.4), exentos (RF-PAG-08), vinculación (RF-VIN) y mapa (RF-MAP).

use std::future::Future;

use chrono::{DateTime, NaiveDate, Utc};
use rust_decimal::Decimal;
use uuid::Uuid;

use crate::compartido::{Actor, ErrorDominio, PersonaId, PredioId, Resultado, Rol, UsuarioId};
use crate::puertos::ResultadoInfra;
use crate::valores::{ClaveCatastral, Curp, Dinero, Rfc};

enum_bd! {
    pub enum EstadoPredio {
        EnTramite => "en_tramite",
        Activo => "activo",
        EnControversia => "en_controversia",
        Baja => "baja",
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum EventoPredio {
    /// Director autoriza el alta y se asigna clave.
    Autorizar,
    /// Oposición a un cambio de propietario.
    Oponerse,
    Resolver,
    /// Fusión, subdivisión o baja sin adeudo.
    DarDeBaja,
}

pub fn aplicar(estado: EstadoPredio, evento: EventoPredio, actor: Option<&Actor>) -> Resultado<EstadoPredio> {
    use EstadoPredio as E;
    use EventoPredio as V;
    // Todo lo que no es oposición lo decide el Director (§4.1).
    if evento != V::Oponerse && !actor.is_some_and(|a| a.rol == Rol::Director) {
        return Err(ErrorDominio::Prohibido(
            "solo el Director autoriza movimientos del predio",
        ));
    }
    match (estado, evento) {
        (E::EnTramite, V::Autorizar) => Ok(E::Activo),
        (E::Activo, V::Oponerse) => Ok(E::EnControversia),
        (E::EnControversia, V::Resolver) => Ok(E::Activo),
        (E::Activo, V::DarDeBaja) => Ok(E::Baja),
        _ => Err(ErrorDominio::TransicionInvalida {
            entidad: "predio",
            estado: estado.as_str(),
            evento: match evento {
                V::Autorizar => "autorizar",
                V::Oponerse => "oponerse",
                V::Resolver => "resolver",
                V::DarDeBaja => "dar de baja",
            },
        }),
    }
}

enum_bd! {
    pub enum TipoRegistro {
        Privado => "privado",
        DominioPublicoMunicipal => "dominio_publico_municipal",
        Ejido => "ejido",
        Institucion => "institucion",
    }
}

impl TipoRegistro {
    /// Exentos no generan orden de pago: van directo a autorización (RF-PAG-08).
    pub fn es_exento(self) -> bool {
        self != TipoRegistro::Privado
    }
}

enum_bd! {
    pub enum TipoVinculo {
        Propietario => "propietario",
        Copropietario => "copropietario",
        Poseedor => "poseedor",
    }
}

enum_bd! {
    pub enum UsoPredio {
        Habitacional => "habitacional",
        Comercial => "comercial",
        Industrial => "industrial",
        Indefinido => "indefinido",
    }
}

enum_bd! {
    pub enum TipoPredio {
        Urbano => "urbano",
        Suburbano => "suburbano",
        Rural => "rural",
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Copropietario {
    pub persona_id: PersonaId,
    pub nombre: String,
    /// Porción en porcentaje (0–100).
    pub porcion: Decimal,
}

/// RF-VIN-04: titular = mayor porción (empate: el primero) + «y copropietario(s)».
pub fn titular_de(copropietarios: &[Copropietario]) -> Option<String> {
    let mut titular = copropietarios.first()?;
    for c in copropietarios {
        if c.porcion > titular.porcion {
            titular = c;
        }
    }
    Some(titular_con(&titular.nombre, copropietarios.len() as i64 - 1))
}

/// RF-VIN-04 cuando solo se conoce cuántos copropietarios más hay (`v_predio_ficha`).
pub fn titular_con(nombre: &str, otros: i64) -> String {
    match otros {
        ..=0 => nombre.to_owned(),
        1 => format!("{nombre} y copropietario"),
        _ => format!("{nombre} y copropietarios"),
    }
}

/// Identificador del propietario para vincular: nunca solo el nombre (RF-VIN-01).
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum IdPropietario {
    Curp(Curp),
    Rfc(Rfc),
}

/// RF-VIN-02: tras 5 intentos fallidos en una hora se bloquea la vinculación
/// (el folio es un secreto corto: sin límite se adivinaría).
pub const MAX_INTENTOS_VINCULAR: i64 = 5;
pub const VENTANA_VINCULAR_MIN: i64 = 60;

pub fn puede_intentar_vincular(fallidos_en_ventana: i64) -> Resultado<()> {
    if fallidos_en_ventana >= MAX_INTENTOS_VINCULAR {
        Err(ErrorDominio::DemasiadosIntentos(
            "Demasiados intentos de vinculación; espera una hora e inténtalo de nuevo",
        ))
    } else {
        Ok(())
    }
}

/// Predio que coincide con propietario + folio (aún invisible para quien vincula).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Candidato {
    pub predio_id: PredioId,
    pub propietario_id: PersonaId,
    /// `curp` o `rfc`: con qué dato se probó.
    pub medio: String,
}

/// Fila de «mis predios» (`cartografia.v_mis_predios`).
#[derive(Debug, Clone, PartialEq)]
pub struct PredioMio {
    pub uuid: Uuid,
    pub clave: Option<ClaveCatastral>,
    pub colonia: Option<String>,
    pub calle_frente: Option<String>,
    pub numero_postal: Option<String>,
    pub superficie_m2: Decimal,
    pub estado: EstadoPredio,
    pub al_corriente: bool,
    pub cedula_folio: Option<String>,
    pub cedula_vence: Option<NaiveDate>,
}

/// Ficha del panel lateral (`cartografia.v_predio_ficha`).
#[derive(Debug, Clone, PartialEq)]
pub struct FichaPredio {
    pub uuid: Uuid,
    pub clave: Option<ClaveCatastral>,
    pub estado: EstadoPredio,
    pub tipo_predio: TipoPredio,
    pub uso: UsoPredio,
    pub tipo_registro: TipoRegistro,
    pub superficie_m2: Decimal,
    pub superficie_calc_m2: Option<Decimal>,
    pub zona: Option<String>,
    pub region: Option<String>,
    pub manzana: Option<String>,
    pub colonia: Option<String>,
    pub codigo_postal: Option<String>,
    pub calle_frente: Option<String>,
    pub numero_postal: Option<String>,
    pub valor_suelo_m2: Option<Dinero>,
    pub valor_autorizado: bool,
    /// Ya con «y copropietario(s)».
    pub titular: Option<String>,
    pub saldo_predial: Dinero,
    pub al_corriente: bool,
}

/// Resultado de la búsqueda del personal (RF-MAP-04).
#[derive(Debug, Clone, PartialEq)]
pub struct PredioEncontrado {
    pub uuid: Uuid,
    pub clave: Option<ClaveCatastral>,
    pub colonia: Option<String>,
    pub calle_frente: Option<String>,
    pub numero_postal: Option<String>,
    pub uso: UsoPredio,
    pub estado: EstadoPredio,
    pub titular: Option<String>,
}

/// Geometría en GeoJSON (WGS84) con su caja `[oeste, sur, este, norte]`.
#[derive(Debug, Clone, PartialEq)]
pub struct GeometriaPredio {
    pub uuid: Uuid,
    pub clave: Option<ClaveCatastral>,
    pub uso: UsoPredio,
    pub geojson: String,
    pub bbox: [f64; 4],
}

#[derive(Debug, Clone, PartialEq)]
pub struct Colonia {
    pub id: i64,
    pub nombre: String,
    pub codigo_postal: String,
    pub bbox: [f64; 4],
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Pagina<T> {
    pub elementos: Vec<T>,
    pub total: i64,
}

/// Búsqueda del personal: `texto` por clave (prefijo), titular, calle o colonia.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct FiltroPredios {
    pub texto: Option<String>,
    pub colonia_id: Option<i64>,
    pub pagina: u32,
    pub por_pagina: u32,
}

impl FiltroPredios {
    pub const MAX_POR_PAGINA: u32 = 100;

    pub fn nuevo(texto: Option<String>, colonia_id: Option<i64>, pagina: u32, por_pagina: u32) -> Resultado<Self> {
        if pagina == 0 {
            return Err(ErrorDominio::en("pagina", "La página empieza en 1"));
        }
        if !(1..=Self::MAX_POR_PAGINA).contains(&por_pagina) {
            return Err(ErrorDominio::en("por_pagina", "Entre 1 y 100 resultados por página"));
        }
        Ok(FiltroPredios {
            texto: texto.map(|t| t.trim().to_owned()).filter(|t| !t.is_empty()),
            colonia_id,
            pagina,
            por_pagina,
        })
    }

    pub fn desplazamiento(&self) -> i64 {
        i64::from(self.pagina - 1) * i64::from(self.por_pagina)
    }
}

/// Tesela XYZ (Web Mercator). Los predios se dibujan desde z15 (ERS §10.1).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Tesela {
    pub z: u8,
    pub x: u32,
    pub y: u32,
}

impl Tesela {
    pub const ZOOM_MAXIMO: u8 = 22;

    pub fn nueva(z: u8, x: u32, y: u32) -> Resultado<Self> {
        if z > Self::ZOOM_MAXIMO {
            return Err(ErrorDominio::en("z", "Zoom fuera de rango (0-22)"));
        }
        let n = 1u64 << z;
        if u64::from(x) >= n || u64::from(y) >= n {
            return Err(ErrorDominio::en("x", "La tesela no existe en ese zoom"));
        }
        Ok(Tesela { z, x, y })
    }
}

/// Puerto de predios y mapa. Las lecturas confían en RLS: quien no puede ver
/// un predio recibe `None` o vacío, nunca un error que revele que existe.
pub trait RepoPredios {
    /// RF-VIN-03: predios propios o vinculados de quien está en sesión.
    fn mios(&mut self) -> impl Future<Output = ResultadoInfra<Vec<PredioMio>>> + Send;
    fn mio(&mut self, predio_id: PredioId) -> impl Future<Output = ResultadoInfra<Option<PredioMio>>> + Send;
    fn ficha(&mut self, uuid: Uuid) -> impl Future<Output = ResultadoInfra<Option<FichaPredio>>> + Send;
    fn buscar(
        &mut self,
        filtro: &FiltroPredios,
    ) -> impl Future<Output = ResultadoInfra<Pagina<PredioEncontrado>>> + Send;
    /// `None` = todos los visibles (ciudadano y notaría tienen pocos, ERS §10.1).
    fn geometrias(&mut self, uuid: Option<Uuid>) -> impl Future<Output = ResultadoInfra<Vec<GeometriaPredio>>> + Send;
    /// MVT de `cartografia.mvt_predios` (RLS aplica dentro).
    fn tesela(&mut self, t: Tesela) -> impl Future<Output = ResultadoInfra<Vec<u8>>> + Send;
    fn colonias(&mut self) -> impl Future<Output = ResultadoInfra<Vec<Colonia>>> + Send;
    /// RF-VIN-01/02: predio cuyo propietario tiene esa CURP/RFC y cuyo último recibo predial tiene ese folio.
    fn para_vincular(
        &mut self,
        propietario: &IdPropietario,
        folio_recibo: &str,
    ) -> impl Future<Output = ResultadoInfra<Option<Candidato>>> + Send;
    /// Idempotente: vincular dos veces no duplica.
    fn vincular(&mut self, persona_id: PersonaId, c: &Candidato) -> impl Future<Output = ResultadoInfra<()>> + Send;
    fn intentos_fallidos(
        &mut self,
        usuario_id: UsuarioId,
        desde: DateTime<Utc>,
    ) -> impl Future<Output = ResultadoInfra<i64>> + Send;
    fn registrar_intento(
        &mut self,
        usuario_id: UsuarioId,
        exito: bool,
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
}

#[cfg(test)]
mod pruebas {
    use super::*;
    use rust_decimal::dec;

    #[test]
    fn estados_y_permisos() {
        let dir = Actor {
            usuario_id: UsuarioId(1),
            persona_id: PersonaId(1),
            rol: Rol::Director,
        };
        let edi = Actor {
            rol: Rol::Editor,
            ..dir.clone()
        };
        assert_eq!(
            aplicar(EstadoPredio::EnTramite, EventoPredio::Autorizar, Some(&dir)).unwrap(),
            EstadoPredio::Activo
        );
        assert!(aplicar(EstadoPredio::EnTramite, EventoPredio::Autorizar, Some(&edi)).is_err());
        assert!(aplicar(EstadoPredio::Baja, EventoPredio::Resolver, Some(&dir)).is_err());
        assert_eq!(
            aplicar(EstadoPredio::Activo, EventoPredio::Oponerse, None).unwrap(),
            EstadoPredio::EnControversia
        );
    }

    #[test]
    fn exentos_y_titular() {
        assert!(TipoRegistro::Ejido.es_exento() && !TipoRegistro::Privado.es_exento());
        let c = |id, nombre: &str, porcion| Copropietario {
            persona_id: PersonaId(id),
            nombre: nombre.into(),
            porcion,
        };
        assert_eq!(titular_de(&[c(1, "ANA", dec!(100))]).unwrap(), "ANA");
        assert_eq!(
            titular_de(&[c(1, "ANA", dec!(30)), c(2, "LUIS", dec!(50)), c(3, "EVA", dec!(20))]).unwrap(),
            "LUIS y copropietarios"
        );
        assert_eq!(
            titular_de(&[c(1, "ANA", dec!(50)), c(2, "LUIS", dec!(50))]).unwrap(),
            "ANA y copropietario"
        );
        assert!(titular_de(&[]).is_none());
        assert_eq!(titular_con("ANA", 0), "ANA");
        assert_eq!(titular_con("ANA", 2), "ANA y copropietarios");
    }

    #[test]
    fn teselas_filtros_e_intentos() {
        assert!(Tesela::nueva(15, 7_000, 14_000).is_ok());
        assert!(Tesela::nueva(2, 4, 0).is_err());
        assert!(Tesela::nueva(23, 0, 0).is_err());
        let f = FiltroPredios::nuevo(Some("  ".into()), None, 3, 20).unwrap();
        assert_eq!((f.texto.clone(), f.desplazamiento()), (None, 40));
        assert!(FiltroPredios::nuevo(None, None, 0, 20).is_err());
        assert!(FiltroPredios::nuevo(None, None, 1, 101).is_err());
        assert!(puede_intentar_vincular(4).is_ok());
        assert!(matches!(
            puede_intentar_vincular(5),
            Err(ErrorDominio::DemasiadosIntentos(_))
        ));
    }
}
