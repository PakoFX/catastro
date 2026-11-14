//! Cambio de propietario (RF-MOV-02): el comprador lo pide, el propietario vigente
//! puede oponerse dentro del plazo y el Director resuelve la controversia antes de
//! autorizar. Aquí van las reglas; el estado del predio usa `predios::aplicar`.

use std::future::Future;

use chrono::{DateTime, NaiveDate, Utc};

use crate::compartido::{ErrorDominio, PersonaId, PredioId, Resultado, TramiteId, UsuarioId};
use crate::puertos::ResultadoInfra;

/// Días hábiles que tiene el propietario para oponerse, desde que ventanilla aprueba.
pub const PLAZO_OPOSICION_DIAS_HABILES: u32 = 5;

enum_bd! {
    /// A favor de quién resolvió el Director.
    pub enum AFavor { Comprador => "comprador", Propietario => "propietario" }
}

/// La oposición del propietario: quién, por qué y cuándo.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Opuesta {
    pub por: String,
    pub motivo: String,
    pub en: DateTime<Utc>,
}

/// Plazo de oposición de un cambio de propietario y lo que pasó en él.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Oposicion {
    pub plazo: NaiveDate,
    /// `plazo < hoy` según la base (misma fecha que usa `tramites.oponerse`).
    pub plazo_vencido: bool,
    pub opuesta: Option<Opuesta>,
    pub a_favor: Option<AFavor>,
    pub motivo_resolucion: Option<String>,
}

impl Oposicion {
    /// El Director autoriza cuando el plazo pasó sin oposición o la resolvió a favor del comprador.
    pub fn permite_autorizar(&self) -> Resultado<()> {
        match (&self.opuesta, self.a_favor) {
            (_, Some(AFavor::Comprador)) => Ok(()),
            (_, Some(AFavor::Propietario)) => Err(ErrorDominio::Conflicto(
                "La controversia se resolvió a favor del propietario".into(),
            )),
            (Some(_), None) => Err(ErrorDominio::Conflicto(
                "El propietario se opuso: resuelve la controversia antes de autorizar".into(),
            )),
            (None, None) if !self.plazo_vencido => Err(ErrorDominio::Conflicto(format!(
                "El propietario puede oponerse hasta el {}; autoriza después",
                self.plazo.format("%d/%m/%Y")
            ))),
            (None, None) => Ok(()),
        }
    }

    /// Solo se resuelve una oposición presentada y sin resolver, con motivo.
    pub fn resolver(&mut self, a_favor: AFavor, motivo: &str) -> Resultado<()> {
        let motivo = motivo.trim();
        if motivo.is_empty() {
            return Err(ErrorDominio::en("motivo", "Explica la resolución"));
        }
        if self.opuesta.is_none() || self.a_favor.is_some() {
            return Err(ErrorDominio::Conflicto("No hay una controversia por resolver".into()));
        }
        self.a_favor = Some(a_favor);
        self.motivo_resolucion = Some(motivo.to_owned());
        Ok(())
    }
}

/// Lo que ve el propietario vigente: un cambio pedido sobre su predio.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct OposicionPendiente {
    pub folio: String,
    pub clave: String,
    pub comprador: String,
    pub plazo: NaiveDate,
    pub opuesta: bool,
}

/// Resultado de buscar el predio que se compra.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum PredioCompra {
    NoExiste,
    NoSePuede(String),
    Disponible(PredioId),
}

pub trait RepoPropiedad {
    /// El comprador no ve el predio (RLS): búsqueda por clave con permisos del dueño.
    fn predio_para_compra(&mut self, clave: &str) -> impl Future<Output = ResultadoInfra<PredioCompra>> + Send;
    fn abrir_oposicion(
        &mut self,
        tramite: TramiteId,
        plazo: NaiveDate,
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
    fn oposicion(&mut self, tramite: TramiteId) -> impl Future<Output = ResultadoInfra<Option<Oposicion>>> + Send;
    /// El propietario vigente se opone. `None` si se registró; si no, el motivo
    /// (`"no_encontrado"` cuando el trámite no es sobre un predio suyo).
    fn oponerse(&mut self, folio: &str, motivo: &str) -> impl Future<Output = ResultadoInfra<Option<String>>> + Send;
    fn oposiciones_pendientes(&mut self) -> impl Future<Output = ResultadoInfra<Vec<OposicionPendiente>>> + Send;
    fn guardar_resolucion(
        &mut self,
        tramite: TramiteId,
        oposicion: &Oposicion,
        usuario: UsuarioId,
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
    fn estado_predio(
        &mut self,
        predio: PredioId,
        estado: crate::predios::EstadoPredio,
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
    /// Cierra hoy la propiedad vigente, registra al nuevo propietario (100 %) y deja la ficha
    /// del movimiento. `Err` con el motivo si el predio ya no está activo.
    fn cambiar_propietario(
        &mut self,
        tramite: TramiteId,
        predio: PredioId,
        nuevo: PersonaId,
        causa: &str,
    ) -> impl Future<Output = ResultadoInfra<Result<(), String>>> + Send;
}

#[cfg(test)]
mod pruebas {
    use super::*;

    fn oposicion(vencido: bool, opuesta: bool) -> Oposicion {
        Oposicion {
            plazo: NaiveDate::from_ymd_opt(2026, 11, 20).unwrap(),
            plazo_vencido: vencido,
            opuesta: opuesta.then(|| Opuesta {
                por: "ANA".into(),
                motivo: "No vendí".into(),
                en: DateTime::<Utc>::UNIX_EPOCH,
            }),
            a_favor: None,
            motivo_resolucion: None,
        }
    }

    #[test]
    fn rf_mov_02_autorizar_espera_el_plazo_y_la_controversia() {
        let e = oposicion(false, false).permite_autorizar().unwrap_err();
        assert!(e.to_string().contains("20/11/2026"), "{e}");
        assert!(oposicion(true, false).permite_autorizar().is_ok());
        assert!(
            oposicion(true, true).permite_autorizar().is_err(),
            "oposición sin resolver"
        );

        let mut o = oposicion(false, true);
        o.resolver(AFavor::Comprador, "Escritura válida").unwrap();
        assert!(o.permite_autorizar().is_ok());
        let mut o = oposicion(false, true);
        o.resolver(AFavor::Propietario, "Firma falsa").unwrap();
        assert!(o.permite_autorizar().is_err());
    }

    #[test]
    fn rf_mov_02_solo_se_resuelve_una_oposicion_presentada() {
        assert!(oposicion(true, false).resolver(AFavor::Comprador, "x").is_err());
        let mut o = oposicion(false, true);
        assert!(o.resolver(AFavor::Comprador, "  ").is_err(), "sin motivo");
        o.resolver(AFavor::Comprador, "ok").unwrap();
        assert!(o.resolver(AFavor::Propietario, "otra vez").is_err());
    }
}
