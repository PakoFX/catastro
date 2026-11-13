//! Orden de pago y cargo de Openpay (ERS §8.3, RF-PAG).

use std::future::Future;

use chrono::{DateTime, Utc};

use crate::compartido::{Actor, ErrorDominio, OrdenPagoId, Pagina, PagoId, Resultado, Rol, TramiteId, WebhookId};
use crate::puertos::ResultadoInfra;
use crate::tramites::TipoTramite;
use crate::valores::{Correo, Dinero};

enum_bd! {
    pub enum EstadoOrdenPago {
        Pendiente => "pendiente",
        Pagada => "pagada",
        Expirada => "expirada",
        Cancelada => "cancelada",
    }
}

enum_bd! {
    /// Mismos nombres que Openpay: la conciliación compara sin traducir.
    pub enum EstadoCargo {
        InProgress => "in_progress",
        ChargePending => "charge_pending",
        Completed => "completed",
        Failed => "failed",
        Cancelled => "cancelled",
        Refunded => "refunded",
    }
}

impl EstadoCargo {
    /// Openpay manda eventos repetidos y fuera de orden: solo se avanza.
    pub fn puede_pasar_a(self, nuevo: EstadoCargo) -> bool {
        use EstadoCargo::*;
        matches!(
            (self, nuevo),
            (ChargePending, Completed | Failed) | (InProgress, Completed | Failed | Cancelled) | (Completed, Refunded)
        )
    }
}

enum_bd! {
    pub enum MetodoPago {
        Tarjeta => "card",
        Spei => "bank_account",
        Tienda => "store",
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum EventoOrden {
    CargoCompletado,
    Expirar,
    Cancelar { justificacion: String },
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct OrdenPago {
    pub id: OrdenPagoId,
    pub tramite_id: TramiteId,
    /// Se manda a Openpay como `order_id` (idempotencia).
    pub order_id: String,
    pub monto: Dinero,
    pub fecha_limite: DateTime<Utc>,
    pub estado: EstadoOrdenPago,
}

impl OrdenPago {
    /// `actor = None` es el sistema (webhook re-consultado, vencimientos).
    pub fn aplicar(&mut self, evento: &EventoOrden, actor: Option<&Actor>) -> Resultado<()> {
        use EstadoOrdenPago as E;
        let nuevo = match (self.estado, evento, actor) {
            (E::Pendiente, EventoOrden::CargoCompletado, None) => E::Pagada,
            (E::Pendiente, EventoOrden::Expirar, None) => E::Expirada,
            (E::Pendiente, EventoOrden::Cancelar { justificacion }, Some(a)) if a.rol == Rol::Cajero => {
                if justificacion.trim().is_empty() {
                    return Err(ErrorDominio::Validacion {
                        campo: "justificacion",
                        mensaje: "La cancelación requiere justificación".into(),
                    });
                }
                E::Cancelada
            }
            (_, EventoOrden::Cancelar { .. }, _) if !actor.is_some_and(|a| a.rol == Rol::Cajero) => {
                return Err(ErrorDominio::Prohibido("solo caja cancela órdenes"));
            }
            (estado, evento, _) => {
                return Err(ErrorDominio::TransicionInvalida {
                    entidad: "orden de pago",
                    estado: estado.as_str(),
                    evento: match evento {
                        EventoOrden::CargoCompletado => "cargo completado",
                        EventoOrden::Expirar => "expirar",
                        EventoOrden::Cancelar { .. } => "cancelar",
                    },
                });
            }
        };
        self.estado = nuevo;
        Ok(())
    }

    /// ¿El cargo que reporta Openpay paga ESTA orden? Monto exacto, nunca "aproximado".
    pub fn cubre(&self, cargo: &CargoPasarela) -> bool {
        cargo.estado == EstadoCargo::Completed && cargo.monto == self.monto
    }
}

/// Cómo paga el ciudadano. La tarjeta llega tokenizada por Openpay.js (RF-PAG-02).
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum MetodoCargo {
    Tarjeta {
        source_id: String,
        device_session_id: String,
        url_retorno: String,
    },
    Spei,
    Tienda {
        fecha_limite: DateTime<Utc>,
    },
}

impl MetodoCargo {
    pub fn metodo(&self) -> MetodoPago {
        match self {
            MetodoCargo::Tarjeta { .. } => MetodoPago::Tarjeta,
            MetodoCargo::Spei => MetodoPago::Spei,
            MetodoCargo::Tienda { .. } => MetodoPago::Tienda,
        }
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct SolicitudCargo {
    pub order_id: String,
    pub monto: Dinero,
    pub descripcion: String,
    pub metodo: MetodoCargo,
    pub cliente: ClienteCargo,
}

/// A quién se le cobra. Openpay lo exige en todo cargo sin cliente registrado
/// (error 1001 "Attribute customer is required"). Solo nombre y correo: nada más
/// de la persona sale hacia la pasarela.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ClienteCargo {
    pub nombre: String,
    pub correo: Correo,
}

/// Lo que Openpay dice de un cargo (al crearlo o al re-consultarlo).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CargoPasarela {
    pub openpay_id: String,
    pub estado: EstadoCargo,
    pub monto: Dinero,
    /// Referencia Paynet o CLABE SPEI.
    pub referencia: Option<String>,
    pub url_comprobante: Option<String>,
    /// Redirección de 3D Secure (tarjeta).
    pub url_3ds: Option<String>,
    pub autorizacion: Option<String>,
    pub error_code: Option<i32>,
}

/// Cobro: crear órdenes y registrar cargos (Fase 7, aún sin adaptador).
/// Renglón de la orden: una tarifa vigente del tipo de trámite (RF-PAG-01).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Concepto {
    pub tarifa_id: i64,
    pub descripcion: String,
    pub monto: Dinero,
    /// `MXN` o `UMA`.
    pub unidad: String,
}

/// Total de la orden. El navegador nunca calcula montos: sale de aquí.
/// ponytail: solo tarifas en MXN; las de UMA piden el valor de la UMA del año.
pub fn monto_orden(conceptos: &[Concepto]) -> Resultado<Dinero> {
    if conceptos.is_empty() {
        return Err(ErrorDominio::Conflicto(
            "No hay tarifa vigente para este trámite".into(),
        ));
    }
    if conceptos.iter().any(|c| c.unidad != "MXN") {
        return Err(ErrorDominio::Conflicto(
            "Hay tarifas en UMA; todavía no se cobran en línea".into(),
        ));
    }
    let total: Dinero = conceptos.iter().map(|c| c.monto).sum();
    if total == Dinero::CERO {
        return Err(ErrorDominio::Conflicto("El trámite no tiene costo".into()));
    }
    Ok(total)
}

/// `order_id` que va a Openpay en cada intento: Openpay no acepta repetirlo, y eso
/// mismo frena el doble clic (dos intentos simultáneos piden el mismo número).
pub fn order_id_intento(orden: &OrdenPago, intentos_previos: i64) -> String {
    format!("{}-{}", orden.order_id, intentos_previos + 1)
}

/// Un cargo de la orden, para mostrarlo.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CargoResumen {
    pub openpay_id: String,
    pub metodo: MetodoPago,
    pub estado: EstadoCargo,
    pub monto: Dinero,
    pub referencia: Option<String>,
    pub url_comprobante: Option<String>,
    pub creado_en: DateTime<Utc>,
}

pub trait RepoPagos {
    fn conceptos_vigentes(&mut self, tipo: TipoTramite) -> impl Future<Output = ResultadoInfra<Vec<Concepto>>> + Send;
    /// La orden más reciente del trámite (cualquier estado), bloqueada.
    fn orden_del_tramite(
        &mut self,
        tramite_id: TramiteId,
    ) -> impl Future<Output = ResultadoInfra<Option<OrdenPago>>> + Send;
    fn crear_orden(
        &mut self,
        tramite_id: TramiteId,
        conceptos: &[Concepto],
        monto: Dinero,
        fecha_limite: DateTime<Utc>,
    ) -> impl Future<Output = ResultadoInfra<OrdenPago>> + Send;
    /// Del más reciente al más viejo.
    fn cargos(&mut self, orden_id: OrdenPagoId) -> impl Future<Output = ResultadoInfra<Vec<CargoResumen>>> + Send;
    /// Upsert por `openpay_id`: repetirlo no duplica.
    fn registrar_cargo(
        &mut self,
        orden_id: OrdenPagoId,
        metodo: MetodoPago,
        cargo: &CargoPasarela,
    ) -> impl Future<Output = ResultadoInfra<PagoId>> + Send;
    /// Nombre y correo de quien paga (Openpay los pide en el cargo).
    fn cliente(
        &mut self,
        usuario: crate::compartido::UsuarioId,
    ) -> impl Future<Output = ResultadoInfra<Option<ClienteCargo>>> + Send;
    /// Folio del trámite de la orden (para avanzarlo al confirmarse el pago).
    fn folio_de_orden(&mut self, orden_id: OrdenPagoId) -> impl Future<Output = ResultadoInfra<Option<String>>> + Send;
}

/// Un cargo ya registrado, tal como lo tenemos (no como lo cuenta el webhook).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct PagoRegistrado {
    pub id: PagoId,
    pub orden_id: OrdenPagoId,
    pub estado: EstadoCargo,
}

/// Renglón de la bandeja del webhook. Sin `cuerpo`: puede traer nombre y correo del cliente.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct EventoWebhook {
    pub id: WebhookId,
    pub tipo: String,
    pub openpay_id: String,
    pub recibido_en: DateTime<Utc>,
    pub procesado_en: Option<DateTime<Utc>>,
    pub error: Option<String>,
}

/// Cobro completado que no cuadra (RF-PAG-07). El motivo lo calcula `pagos.v_discrepancia`.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Discrepancia {
    pub pago_id: PagoId,
    pub openpay_id: String,
    pub folio: String,
    pub metodo: String,
    pub monto: Dinero,
    pub monto_orden: Dinero,
    pub completado_en: Option<DateTime<Utc>>,
    pub motivo: String,
}

/// Lo que hizo una corrida de la conciliación diaria.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct CorridaConciliacion {
    pub ordenes_expiradas: i32,
    pub cargos_por_consultar: i32,
}

/// RF-PAG-07: conciliación diaria y su reporte para Caja.
pub trait RepoConciliacionDiaria {
    /// Expira órdenes vencidas, encola la re-consulta de cada cargo abierto y agenda la siguiente.
    fn conciliacion_diaria(&mut self) -> impl Future<Output = ResultadoInfra<CorridaConciliacion>> + Send;
    fn discrepancias(&mut self) -> impl Future<Output = ResultadoInfra<Vec<Discrepancia>>> + Send;
    /// `false` si ya no estaba entre las discrepancias.
    fn resolver_discrepancia(
        &mut self,
        pago: PagoId,
        por: crate::compartido::UsuarioId,
        nota: &str,
    ) -> impl Future<Output = ResultadoInfra<bool>> + Send;
    /// Cargos que esperan a Openpay y cuándo corre la siguiente conciliación.
    fn resumen_conciliacion(&mut self) -> impl Future<Output = ResultadoInfra<(i64, Option<DateTime<Utc>>)>> + Send;
}

/// Conciliación por webhook (RF-PAG-05): bandeja idempotente y re-consulta del cargo.
pub trait RepoConciliacion {
    /// Bandeja idempotente: `false` si `(tipo, openpay_id)` ya llegó antes.
    fn registrar_webhook(
        &mut self,
        tipo: &str,
        openpay_id: &str,
        cuerpo: &str,
    ) -> impl Future<Output = ResultadoInfra<bool>> + Send;
    /// Marca procesados los eventos pendientes de ese cargo, con el error si lo hubo.
    fn cerrar_webhooks(
        &mut self,
        openpay_id: &str,
        error: Option<&str>,
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
    fn listar_webhooks(
        &mut self,
        pagina: Pagina,
    ) -> impl Future<Output = ResultadoInfra<(Vec<EventoWebhook>, i64)>> + Send;
    /// Bloquea la fila del pago (`FOR UPDATE`): dos webhooks del mismo cargo no se pisan.
    fn pago_para_actualizar(
        &mut self,
        openpay_id: &str,
    ) -> impl Future<Output = ResultadoInfra<Option<PagoRegistrado>>> + Send;
    /// Guarda lo que confirmó Openpay; `completado_en` al pasar a `completed`.
    fn actualizar_pago(&mut self, id: PagoId, cargo: &CargoPasarela)
    -> impl Future<Output = ResultadoInfra<()>> + Send;
    fn orden_para_actualizar(
        &mut self,
        id: OrdenPagoId,
    ) -> impl Future<Output = ResultadoInfra<Option<OrdenPago>>> + Send;
    fn guardar_orden(&mut self, orden: &OrdenPago) -> impl Future<Output = ResultadoInfra<()>> + Send;
}

#[cfg(test)]
mod pruebas {
    use super::*;
    use crate::compartido::{PersonaId, UsuarioId};
    use rust_decimal::dec;

    fn orden() -> OrdenPago {
        OrdenPago {
            id: OrdenPagoId(1),
            tramite_id: TramiteId(1),
            order_id: "OP-1".into(),
            monto: Dinero::nuevo(dec!(350.00)).unwrap(),
            fecha_limite: DateTime::<Utc>::MIN_UTC,
            estado: EstadoOrdenPago::Pendiente,
        }
    }

    fn actor(rol: Rol) -> Actor {
        Actor {
            usuario_id: UsuarioId(1),
            persona_id: PersonaId(1),
            rol,
        }
    }

    #[test]
    fn orden_y_cancelacion() {
        let mut o = orden();
        assert!(
            o.aplicar(
                &EventoOrden::Cancelar {
                    justificacion: "x".into()
                },
                Some(&actor(Rol::Ventanilla))
            )
            .is_err()
        );
        assert!(
            o.aplicar(
                &EventoOrden::Cancelar {
                    justificacion: " ".into()
                },
                Some(&actor(Rol::Cajero))
            )
            .is_err()
        );
        o.aplicar(&EventoOrden::CargoCompletado, None).unwrap();
        assert_eq!(o.estado, EstadoOrdenPago::Pagada);
        assert!(o.aplicar(&EventoOrden::Expirar, None).is_err(), "pagada es final");
    }

    #[test]
    fn cargo_solo_avanza_y_monto_exacto() {
        assert!(EstadoCargo::InProgress.puede_pasar_a(EstadoCargo::Completed));
        assert!(!EstadoCargo::Completed.puede_pasar_a(EstadoCargo::InProgress));
        assert!(!EstadoCargo::Failed.puede_pasar_a(EstadoCargo::Completed));
        let cargo = |monto| CargoPasarela {
            openpay_id: "tr1".into(),
            estado: EstadoCargo::Completed,
            monto: Dinero::nuevo(monto).unwrap(),
            referencia: None,
            url_comprobante: None,
            url_3ds: None,
            autorizacion: None,
            error_code: None,
        };
        assert!(orden().cubre(&cargo(dec!(350))));
        assert!(!orden().cubre(&cargo(dec!(349.99))));
        assert_eq!("bank_account".parse::<MetodoPago>().unwrap(), MetodoPago::Spei);
    }

    #[test]
    fn monto_de_la_orden() {
        let c = |monto: rust_decimal::Decimal, unidad: &str| Concepto {
            tarifa_id: 1,
            descripcion: "Cédula".into(),
            monto: Dinero::nuevo(monto).unwrap(),
            unidad: unidad.into(),
        };
        assert_eq!(
            monto_orden(&[c(dec!(969.98), "MXN"), c(dec!(30.02), "MXN")]).unwrap(),
            Dinero::nuevo(dec!(1000.00)).unwrap()
        );
        assert!(monto_orden(&[]).is_err());
        assert!(monto_orden(&[c(dec!(10), "UMA")]).is_err());
        assert!(monto_orden(&[c(dec!(0), "MXN")]).is_err());
        assert_eq!(order_id_intento(&orden(), 2), "OP-1-3");
    }
}
