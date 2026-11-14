//! Trámites: máquina de estados (ERS §8.1), separación de funciones (§4.2),
//! días hábiles (RF-TRA-04) y vigencias (RF-TRA-08).

use std::collections::HashSet;
use std::future::Future;

use chrono::{DateTime, Datelike, NaiveDate, Utc, Weekday};
use uuid::Uuid;

use crate::administracion::{Pagina, Paginacion};
use crate::compartido::{Actor, ErrorDominio, PersonaId, PredioId, Resultado, Rol, TramiteId, UsuarioId};
use crate::puertos::ResultadoInfra;

enum_bd! {
    pub enum TipoTramite {
        Cedula => "cedula",
        NoAdeudo => "no_adeudo",
        Alta => "alta",
        CambioPropietario => "cambio_propietario",
        Fusion => "fusion",
        Subdivision => "subdivision",
        Baja => "baja",
        CambioZona => "cambio_zona",
    }
}

impl TipoTramite {
    /// Días de vigencia del documento emitido (RF-TRA-08). `None` = no vence.
    pub fn vigencia_dias(self) -> Option<u32> {
        match self {
            TipoTramite::Cedula => Some(90),
            TipoTramite::NoAdeudo => Some(60),
            _ => None,
        }
    }
}

enum_bd! {
    pub enum EstadoTramite {
        Recibido => "recibido",
        EnRevision => "en_revision",
        Observaciones => "observaciones",
        PorPagar => "por_pagar",
        Pagado => "pagado",
        PorAutorizar => "por_autorizar",
        Emitido => "emitido",
        Rechazado => "rechazado",
        Vencido => "vencido",
        Cancelado => "cancelado",
    }
}

impl EstadoTramite {
    /// Estados que se avisan por correo al solicitante (cuando no los causó él mismo,
    /// salvo el acuse de recibido).
    pub fn avisable(self) -> bool {
        use EstadoTramite as E;
        matches!(
            self,
            E::Recibido | E::Observaciones | E::PorPagar | E::Emitido | E::Rechazado | E::Vencido | E::Cancelado
        )
    }

    pub fn es_final(self) -> bool {
        matches!(self, Self::Emitido | Self::Rechazado | Self::Vencido | Self::Cancelado)
    }
}

/// Lo que le pasa a un trámite. Cada evento dice quién puede dispararlo.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum EventoTramite {
    DocumentosCompletos,
    Observar,
    Corregir,
    AprobarExpediente,
    AprobarExento,
    ConfirmarPago,
    ExpirarOrden,
    PasarAAutorizacion,
    Firmar,
    Regresar,
    Rechazar,
    Cancelar,
    VencerPlazo,
    /// RF-MOV-02: el Director resuelve la controversia a favor del propietario.
    Denegar,
    /// Movimiento que abre ventanilla sin expediente (cambio de zona): directo a autorizar.
    DeOficio,
}

/// Quién puede disparar un evento.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Quien {
    /// Worker, webhook o la propia transición encadenada.
    Sistema,
    /// El que inició el trámite (ciudadano o notaría).
    Solicitante,
    Rol(Rol),
}

impl EventoTramite {
    pub fn nombre(self) -> &'static str {
        match self {
            Self::DocumentosCompletos => "documentos completos",
            Self::Observar => "observar",
            Self::Corregir => "corregir",
            Self::AprobarExpediente => "aprobar expediente",
            Self::AprobarExento => "aprobar exento",
            Self::ConfirmarPago => "confirmar pago",
            Self::ExpirarOrden => "expirar orden",
            Self::PasarAAutorizacion => "pasar a autorización",
            Self::Firmar => "firmar",
            Self::Regresar => "regresar",
            Self::Rechazar => "rechazar",
            Self::Cancelar => "cancelar",
            Self::VencerPlazo => "vencer plazo",
            Self::Denegar => "denegar",
            Self::DeOficio => "de oficio",
        }
    }

    pub fn quien(self) -> Quien {
        use EventoTramite::*;
        match self {
            DocumentosCompletos | ConfirmarPago | ExpirarOrden | PasarAAutorizacion | VencerPlazo => Quien::Sistema,
            Corregir | Cancelar => Quien::Solicitante,
            Observar | AprobarExpediente | AprobarExento | Rechazar | DeOficio => Quien::Rol(Rol::Ventanilla),
            Firmar | Regresar | Denegar => Quien::Rol(Rol::Director),
        }
    }

    pub fn exige_motivo(self) -> bool {
        matches!(self, Self::Observar | Self::Regresar | Self::Rechazar | Self::Denegar)
    }
}

/// La única tabla de transiciones (ERS §8.1). Lo que no está aquí es 409.
pub fn aplicar(estado: EstadoTramite, evento: EventoTramite) -> Resultado<EstadoTramite> {
    use EstadoTramite as E;
    use EventoTramite as V;
    let nuevo = match (estado, evento) {
        (E::Recibido, V::DocumentosCompletos) => E::EnRevision,
        (E::Recibido, V::Cancelar) => E::Cancelado,
        (E::EnRevision, V::Observar) => E::Observaciones,
        (E::EnRevision, V::AprobarExpediente) => E::PorPagar,
        (E::EnRevision, V::AprobarExento) => E::PorAutorizar,
        (E::EnRevision, V::Rechazar) => E::Rechazado,
        (E::Observaciones, V::Corregir) => E::EnRevision,
        (E::Observaciones, V::VencerPlazo) => E::Vencido,
        (E::PorPagar, V::ConfirmarPago) => E::Pagado,
        (E::PorPagar, V::ExpirarOrden) => E::Vencido,
        (E::Pagado, V::PasarAAutorizacion) => E::PorAutorizar,
        (E::PorAutorizar, V::Firmar) => E::Emitido,
        (E::PorAutorizar, V::Regresar) => E::Observaciones,
        (E::PorAutorizar, V::Denegar) => E::Rechazado,
        (E::Recibido, V::DeOficio) => E::PorAutorizar,
        _ => {
            return Err(ErrorDominio::TransicionInvalida {
                entidad: "trámite",
                estado: estado.as_str(),
                evento: evento.nombre(),
            });
        }
    };
    Ok(nuevo)
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Tramite {
    pub id: TramiteId,
    pub folio: String,
    pub tipo: TipoTramite,
    pub estado: EstadoTramite,
    pub solicitante_id: UsuarioId,
    pub titular_id: PersonaId,
    pub atendido_por: Option<UsuarioId>,
    pub autorizado_por: Option<UsuarioId>,
    pub fecha_limite: NaiveDate,
    /// Bloqueo optimista.
    pub version: i32,
}

/// Lo que el repositorio persiste: nuevo estado + renglón de `tramite_evento`.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CambioEstado {
    pub de: EstadoTramite,
    pub a: EstadoTramite,
    pub usuario_id: Option<UsuarioId>,
    pub motivo: Option<String>,
}

impl Tramite {
    /// Valida quién, separación de funciones y la transición; muta `self`.
    /// `actor = None` es el sistema.
    pub fn transicionar(
        &mut self,
        evento: EventoTramite,
        actor: Option<&Actor>,
        motivo: Option<String>,
    ) -> Resultado<CambioEstado> {
        match (evento.quien(), actor) {
            (Quien::Sistema, None) => {}
            (Quien::Solicitante, Some(a)) if a.usuario_id == self.solicitante_id => {}
            (Quien::Rol(r), Some(a)) if a.rol == r => {}
            _ => return Err(ErrorDominio::Prohibido("este evento no corresponde a quien lo intenta")),
        }
        if evento == EventoTramite::DeOficio && self.tipo != TipoTramite::CambioZona {
            return Err(ErrorDominio::Conflicto(
                "Solo el cambio de zona se abre de oficio".into(),
            ));
        }
        let motivo = motivo.map(|m| m.trim().to_owned()).filter(|m| !m.is_empty());
        if evento.exige_motivo() && motivo.is_none() {
            return Err(ErrorDominio::Validacion {
                campo: "motivo",
                mensaje: "El motivo es obligatorio".into(),
            });
        }
        let a = aplicar(self.estado, evento)?;
        let usuario_id = actor.map(|a| a.usuario_id);

        match evento {
            EventoTramite::Firmar => {
                let firmante = usuario_id.ok_or(ErrorDominio::Prohibido("firma sin actor"))?;
                if Some(firmante) == self.atendido_por || firmante == self.solicitante_id {
                    return Err(ErrorDominio::SeparacionFunciones(
                        "quien atiende o solicita no autoriza",
                    ));
                }
                self.autorizado_por = Some(firmante);
            }
            // De oficio: quien lo abre lo atiende, así no puede también autorizarlo.
            EventoTramite::DeOficio => self.atendido_por = usuario_id,
            EventoTramite::AprobarExpediente | EventoTramite::AprobarExento | EventoTramite::Observar => {
                if usuario_id == Some(self.solicitante_id) {
                    return Err(ErrorDominio::SeparacionFunciones("nadie revisa su propio trámite"));
                }
                self.atendido_por = usuario_id;
            }
            _ => {}
        }

        let cambio = CambioEstado {
            de: self.estado,
            a,
            usuario_id,
            motivo,
        };
        self.estado = a;
        Ok(cambio)
    }
}

/// Suma días hábiles (sin sábados, domingos ni `dia_inhabil`), RF-TRA-04.
pub fn sumar_dias_habiles(desde: NaiveDate, dias: u32, inhabiles: &HashSet<NaiveDate>) -> NaiveDate {
    let mut fecha = desde;
    let mut faltan = dias;
    while faltan > 0 {
        fecha = fecha.succ_opt().unwrap_or(fecha);
        if !matches!(fecha.weekday(), Weekday::Sat | Weekday::Sun) && !inhabiles.contains(&fecha) {
            faltan -= 1;
        }
    }
    fecha
}

pub const PLAZO_DIAS_HABILES: u32 = 15;

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct NuevoTramite {
    pub tipo: TipoTramite,
    pub solicitante_id: UsuarioId,
    pub titular_id: PersonaId,
    pub predios: Vec<PredioId>,
    pub fecha_limite: NaiveDate,
}

impl TipoTramite {
    /// RF-TRA-01/02: lo que el ciudadano o la notaría piden en línea; lo demás es de ventanilla.
    pub fn se_solicita_en_linea(self) -> bool {
        matches!(self, Self::Cedula | Self::NoAdeudo)
    }
}

/// Predio visible para el actor (RLS) y la persona a cuyo nombre sale el trámite.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct PredioParaTramite {
    pub predio_id: PredioId,
    pub titular_id: PersonaId,
}

/// Documento que pide un trámite (RF-DOC-01), ya filtrado por tipo de persona del titular.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Requisito {
    pub clave: String,
    pub nombre: String,
    pub obligatorio: bool,
    pub condicion: Option<String>,
}

/// Renglón de «mis trámites» y de la bandeja.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ResumenTramite {
    pub folio: String,
    pub tipo: TipoTramite,
    pub estado: EstadoTramite,
    pub fecha_solicitud: DateTime<Utc>,
    pub fecha_limite: NaiveDate,
    pub titular: String,
    pub predio_uuid: Option<Uuid>,
    pub clave: Option<String>,
    pub direccion: Option<String>,
}

/// Un cambio de estado tal como lo ve el historial.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct EventoHistorial {
    pub de: Option<EstadoTramite>,
    pub a: EstadoTramite,
    pub motivo: Option<String>,
    pub creado_en: DateTime<Utc>,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct DetalleTramite {
    pub resumen: ResumenTramite,
    pub observaciones: Option<String>,
    pub eventos: Vec<EventoHistorial>,
    pub requisitos: Vec<Requisito>,
    /// Documento vigente de cada tipo (RF-DOC-01).
    pub documentos: Vec<crate::documentos::DocumentoExpediente>,
}

/// Filtro de listados. Quién ve qué lo decide RLS; `abiertos` deja fuera los finales.
#[derive(Debug, Clone, Default)]
pub struct FiltroTramites {
    pub estado: Option<EstadoTramite>,
    pub tipo: Option<TipoTramite>,
    pub abiertos: bool,
    pub paginacion: Paginacion,
}

/// Persistencia de trámites. La implementa la transacción (`Almacen::Tx`).
pub trait RepoTramites {
    /// Inserta trámite + `tramite_predio` + primer `tramite_evento`. Devuelve id y folio.
    fn crear(&mut self, nuevo: &NuevoTramite) -> impl Future<Output = ResultadoInfra<(TramiteId, String)>> + Send;
    /// `SELECT … FOR UPDATE` por folio: nadie más lo cambia hasta el commit.
    fn para_actualizar(&mut self, folio: &str) -> impl Future<Output = ResultadoInfra<Option<Tramite>>> + Send;
    /// UPDATE con `version` + INSERT en `tramite_evento`. `false` si otro lo cambió antes.
    fn guardar_estado(
        &mut self,
        tramite: &Tramite,
        cambio: &CambioEstado,
    ) -> impl Future<Output = ResultadoInfra<bool>> + Send;
    fn dias_inhabiles(
        &mut self,
        desde: NaiveDate,
        hasta: NaiveDate,
    ) -> impl Future<Output = ResultadoInfra<HashSet<NaiveDate>>> + Send;
    /// `None` si el predio no existe o el actor no lo ve (RLS).
    /// Todos sus predios son exentos (municipal, ejido, institución): no se cobra (RF-PAG-08).
    fn exento(&mut self, tramite: TramiteId) -> impl Future<Output = ResultadoInfra<bool>> + Send;
    fn predio_para_tramite(
        &mut self,
        uuid: Uuid,
    ) -> impl Future<Output = ResultadoInfra<Option<PredioParaTramite>>> + Send;
    /// Folio de un trámite abierto del mismo tipo sobre el predio.
    fn abierto(
        &mut self,
        predio: PredioId,
        tipo: TipoTramite,
    ) -> impl Future<Output = ResultadoInfra<Option<String>>> + Send;
    fn listar(
        &mut self,
        filtro: &FiltroTramites,
    ) -> impl Future<Output = ResultadoInfra<Pagina<ResumenTramite>>> + Send;
    /// `None` si no existe o el actor no lo ve.
    fn detalle(&mut self, folio: &str) -> impl Future<Output = ResultadoInfra<Option<DetalleTramite>>> + Send;
}

#[cfg(test)]
mod pruebas {
    use super::*;

    fn actor(id: i64, rol: Rol) -> Actor {
        Actor {
            usuario_id: UsuarioId(id),
            persona_id: PersonaId(id),
            rol,
        }
    }

    fn tramite(estado: EstadoTramite) -> Tramite {
        Tramite {
            id: TramiteId(1),
            folio: "CAT-2026-000001".into(),
            tipo: TipoTramite::Cedula,
            estado,
            solicitante_id: UsuarioId(10),
            titular_id: PersonaId(10),
            atendido_por: Some(UsuarioId(20)),
            autorizado_por: None,
            fecha_limite: NaiveDate::from_ymd_opt(2026, 12, 1).unwrap(),
            version: 1,
        }
    }

    #[test]
    fn cambio_de_zona_se_abre_de_oficio_y_lo_firma_otro() {
        let ven = actor(30, Rol::Ventanilla);
        let mut t = tramite(EstadoTramite::Recibido);
        assert!(
            t.transicionar(EventoTramite::DeOficio, Some(&ven), None).is_err(),
            "solo cambio de zona"
        );
        t.tipo = TipoTramite::CambioZona;
        t.solicitante_id = UsuarioId(30);
        assert!(
            t.transicionar(EventoTramite::DeOficio, Some(&actor(40, Rol::Director)), None)
                .is_err()
        );
        let c = t.transicionar(EventoTramite::DeOficio, Some(&ven), None).unwrap();
        assert_eq!(
            (c.a, t.atendido_por),
            (EstadoTramite::PorAutorizar, Some(UsuarioId(30)))
        );
        let c = t
            .transicionar(EventoTramite::Firmar, Some(&actor(40, Rol::Director)), None)
            .unwrap();
        assert_eq!(c.a, EstadoTramite::Emitido);
    }

    #[test]
    fn rf_mov_02_el_director_deniega_con_motivo() {
        let dir = actor(20, Rol::Director);
        let mut t = tramite(EstadoTramite::PorAutorizar);
        assert!(
            t.transicionar(EventoTramite::Denegar, Some(&dir), None).is_err(),
            "sin motivo"
        );
        assert!(
            t.transicionar(
                EventoTramite::Denegar,
                Some(&actor(20, Rol::Ventanilla)),
                Some("x".into())
            )
            .is_err()
        );
        let c = t
            .transicionar(EventoTramite::Denegar, Some(&dir), Some("Oposición fundada".into()))
            .unwrap();
        assert_eq!(c.a, EstadoTramite::Rechazado);
        assert!(aplicar(EstadoTramite::EnRevision, EventoTramite::Denegar).is_err());
    }

    #[test]
    fn solo_las_transiciones_de_la_ers() {
        use EstadoTramite as E;
        use EventoTramite as V;
        let eventos = [
            V::DocumentosCompletos,
            V::Observar,
            V::Corregir,
            V::AprobarExpediente,
            V::AprobarExento,
            V::ConfirmarPago,
            V::ExpirarOrden,
            V::PasarAAutorizacion,
            V::Firmar,
            V::Regresar,
            V::Rechazar,
            V::Cancelar,
            V::VencerPlazo,
        ];
        let validas = E::TODOS
            .iter()
            .flat_map(|e| eventos.iter().filter(move |v| aplicar(*e, **v).is_ok()))
            .count();
        assert_eq!(validas, 13, "§8.1 tiene 13 flechas entre estados");
        for e in E::TODOS.iter().filter(|e| e.es_final()) {
            assert!(eventos.iter().all(|v| aplicar(*e, *v).is_err()), "{e} es final");
        }
    }

    #[test]
    fn camino_feliz_de_cedula() {
        let mut t = tramite(EstadoTramite::Recibido);
        let ven = actor(20, Rol::Ventanilla);
        let dir = actor(30, Rol::Director);
        t.transicionar(EventoTramite::DocumentosCompletos, None, None).unwrap();
        t.transicionar(EventoTramite::AprobarExpediente, Some(&ven), None)
            .unwrap();
        t.transicionar(EventoTramite::ConfirmarPago, None, None).unwrap();
        t.transicionar(EventoTramite::PasarAAutorizacion, None, None).unwrap();
        let c = t.transicionar(EventoTramite::Firmar, Some(&dir), None).unwrap();
        assert_eq!((c.de, c.a), (EstadoTramite::PorAutorizar, EstadoTramite::Emitido));
        assert_eq!(t.autorizado_por, Some(UsuarioId(30)));
    }

    #[test]
    fn quien_puede_y_separacion_de_funciones() {
        let mut t = tramite(EstadoTramite::PorAutorizar);
        // Ventanilla no firma.
        assert!(matches!(
            t.transicionar(EventoTramite::Firmar, Some(&actor(20, Rol::Ventanilla)), None),
            Err(ErrorDominio::Prohibido(_))
        ));
        // Director que además atendió el trámite no firma.
        assert!(matches!(
            t.transicionar(EventoTramite::Firmar, Some(&actor(20, Rol::Director)), None),
            Err(ErrorDominio::SeparacionFunciones(_))
        ));
        // Regresar sin motivo.
        assert!(matches!(
            t.transicionar(
                EventoTramite::Regresar,
                Some(&actor(30, Rol::Director)),
                Some("  ".into())
            ),
            Err(ErrorDominio::Validacion { .. })
        ));
        // Solo el solicitante cancela.
        let mut r = tramite(EstadoTramite::Recibido);
        assert!(
            r.transicionar(EventoTramite::Cancelar, Some(&actor(11, Rol::Ciudadano)), None)
                .is_err()
        );
        assert!(
            r.transicionar(EventoTramite::Cancelar, Some(&actor(10, Rol::Ciudadano)), None)
                .is_ok()
        );
    }

    #[test]
    fn quince_dias_habiles() {
        // Lunes 2 de noviembre de 2026; inhábil el lunes 16 (Revolución).
        let lunes = NaiveDate::from_ymd_opt(2026, 11, 2).unwrap();
        let inhabiles = HashSet::from([NaiveDate::from_ymd_opt(2026, 11, 16).unwrap()]);
        assert_eq!(
            sumar_dias_habiles(lunes, 15, &HashSet::new()),
            NaiveDate::from_ymd_opt(2026, 11, 23).unwrap()
        );
        assert_eq!(
            sumar_dias_habiles(lunes, 15, &inhabiles),
            NaiveDate::from_ymd_opt(2026, 11, 24).unwrap()
        );
        // Desde viernes, 1 día hábil = lunes.
        let viernes = NaiveDate::from_ymd_opt(2026, 11, 6).unwrap();
        assert_eq!(
            sumar_dias_habiles(viernes, 1, &HashSet::new()),
            NaiveDate::from_ymd_opt(2026, 11, 9).unwrap()
        );
    }
}
