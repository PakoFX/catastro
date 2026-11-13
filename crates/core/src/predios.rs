//! Predios: estados (ERS §8.4), exentos (RF-PAG-08), vinculación (RF-VIN).

use std::future::Future;

use rust_decimal::Decimal;

use crate::compartido::{Actor, ErrorDominio, PersonaId, PredioId, Resultado, Rol};
use crate::puertos::ResultadoInfra;
use crate::valores::{ClaveCatastral, Curp, Rfc};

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
    Some(match copropietarios.len() {
        1 => titular.nombre.clone(),
        2 => format!("{} y copropietario", titular.nombre),
        _ => format!("{} y copropietarios", titular.nombre),
    })
}

/// Identificador del propietario para vincular: nunca solo el nombre (RF-VIN-01).
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum IdPropietario {
    Curp(Curp),
    Rfc(Rfc),
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ResumenPredio {
    pub id: PredioId,
    pub clave: ClaveCatastral,
    pub estado: EstadoPredio,
    pub tipo_registro: TipoRegistro,
    pub vinculo: TipoVinculo,
    pub titular: String,
}

pub trait RepoPredios {
    /// Predios vinculados a la persona (RF-VIN-03).
    fn de_persona(&mut self, persona_id: PersonaId) -> impl Future<Output = ResultadoInfra<Vec<ResumenPredio>>> + Send;
    /// Predio que coincide con propietario + folio del último recibo predial (RF-VIN-02).
    fn para_vincular(
        &mut self,
        propietario: &IdPropietario,
        folio_recibo: &str,
    ) -> impl Future<Output = ResultadoInfra<Option<PredioId>>> + Send;
    fn vincular(
        &mut self,
        persona_id: PersonaId,
        predio_id: PredioId,
        vinculo: TipoVinculo,
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
    /// Adeudo predial según `padron.historial_predial` (no adeudo, bajas).
    fn tiene_adeudo(&mut self, predio_id: PredioId) -> impl Future<Output = ResultadoInfra<bool>> + Send;
    fn copropietarios(
        &mut self,
        predio_id: PredioId,
    ) -> impl Future<Output = ResultadoInfra<Vec<Copropietario>>> + Send;
}

#[cfg(test)]
mod pruebas {
    use super::*;
    use crate::compartido::UsuarioId;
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
    }
}
