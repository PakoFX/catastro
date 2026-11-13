//! Conciliación con Openpay por webhook (RF-PAG-05, ERS §7).
//!
//! El webhook no trae firma: su cuerpo solo dice "algo pasó con el cargo X".
//! Se guarda en la bandeja (idempotente), se encola `consultar_cargo` en la
//! MISMA transacción y se responde 200 de inmediato. El worker re-consulta el
//! cargo a Openpay y solo entonces avanza el pago (nunca retrocede).

use catastro_core::compartido::{OrdenPagoId, Resultado};
use catastro_core::pagos::{CargoPasarela, EstadoCargo, EventoOrden, EventoWebhook, RepoConciliacion};
use catastro_core::puertos::{Almacen, ColaTrabajo, PasarelaPago, Trabajo, Transaccion};
use catastro_core::{Contexto, Pagina};

/// Tipo con el que se guarda el ping de registro del webhook.
pub const VERIFICACION: &str = "verification";

/// Guarda el evento y, si es nuevo, encola la re-consulta. `true` si era nuevo.
pub async fn recibir_evento<A>(
    almacen: &A,
    ctx: &Contexto,
    tipo: &str,
    openpay_id: &str,
    cuerpo: &str,
) -> Resultado<bool>
where
    A: Almacen,
    A::Tx: RepoConciliacion + ColaTrabajo,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let nuevo = tx.registrar_webhook(tipo, openpay_id, cuerpo).await?;
    if nuevo {
        let trabajo = Trabajo::ConsultarCargo {
            openpay_id: openpay_id.to_owned(),
        };
        tx.encolar(&trabajo, None).await?;
    }
    tx.confirmar().await?;
    Ok(nuevo)
}

/// Ping de registro: el código queda en la bandeja (ya procesado) para copiarlo
/// al panel de Openpay desde la administración.
pub async fn recibir_verificacion<A>(almacen: &A, ctx: &Contexto, codigo: &str, cuerpo: &str) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoConciliacion,
{
    let mut tx = almacen.iniciar(ctx).await?;
    if tx.registrar_webhook(VERIFICACION, codigo, cuerpo).await? {
        tx.cerrar_webhooks(codigo, None).await?;
    }
    tx.confirmar().await?;
    Ok(())
}

pub async fn listar_webhooks<A>(almacen: &A, ctx: &Contexto, pagina: Pagina) -> Resultado<(Vec<EventoWebhook>, i64)>
where
    A: Almacen,
    A::Tx: RepoConciliacion,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let r = tx.listar_webhooks(pagina).await?;
    tx.confirmar().await?;
    Ok(r)
}

/// Qué hizo el worker con un `consultar_cargo`.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Conciliacion {
    /// No hay `pagos.pago` con ese `openpay_id`: evento cerrado con error, sin reintento.
    PagoDesconocido,
    /// Openpay confirma el mismo estado que ya teníamos (evento repetido).
    SinCambio,
    /// El pago avanzó al estado que confirmó Openpay.
    Avanzo(EstadoCargo),
    /// Openpay reporta un estado anterior o incompatible: el pago no retrocede.
    Ignorado,
}

const PAGO_DESCONOCIDO: &str = "pago desconocido";

/// RF-PAG-05: re-consulta el cargo y aplica lo que diga Openpay. Fallas de red o
/// de BD regresan `Err` y el worker reintenta con backoff.
pub async fn conciliar_cargo<A, P>(
    almacen: &A,
    pasarela: &P,
    ctx: &Contexto,
    openpay_id: &str,
) -> Resultado<Conciliacion>
where
    A: Almacen,
    A::Tx: RepoConciliacion,
    P: PasarelaPago,
{
    // Antes de llamar a Openpay: un id que no es nuestro (p. ej. el evento de
    // prueba del panel) se cierra ya, sin gastar llamadas ni reintentos.
    {
        let mut tx = almacen.iniciar(ctx).await?;
        if tx.pago_para_actualizar(openpay_id).await?.is_none() {
            tx.cerrar_webhooks(openpay_id, Some(PAGO_DESCONOCIDO)).await?;
            tx.confirmar().await?;
            return Ok(Conciliacion::PagoDesconocido);
        }
        // Se suelta sin confirmar (rollback): nada externo con la transacción abierta.
    }

    let cargo = pasarela.consultar_cargo(openpay_id).await?;

    let mut tx = almacen.iniciar(ctx).await?;
    let Some(pago) = tx.pago_para_actualizar(openpay_id).await? else {
        tx.cerrar_webhooks(openpay_id, Some(PAGO_DESCONOCIDO)).await?;
        tx.confirmar().await?;
        return Ok(Conciliacion::PagoDesconocido);
    };
    let mut error = None;
    let resultado = if pago.estado == cargo.estado {
        Conciliacion::SinCambio
    } else if pago.estado.puede_pasar_a(cargo.estado) {
        tx.actualizar_pago(pago.id, &cargo).await?;
        if cargo.estado == EstadoCargo::Completed {
            error = pagar_orden(&mut tx, pago.orden_id, &cargo).await?;
        }
        Conciliacion::Avanzo(cargo.estado)
    } else {
        Conciliacion::Ignorado
    };
    tx.cerrar_webhooks(openpay_id, error.as_deref()).await?;
    tx.confirmar().await?;
    tracing::info!(
        openpay_id,
        anterior = %pago.estado,
        openpay = %cargo.estado,
        resultado = ?resultado,
        "cargo conciliado"
    );
    Ok(resultado)
}

/// Orden pendiente + cargo que la cubre exacto → pagada. Si no, el pago queda
/// completado y el evento con el error para que Caja lo concilie a mano.
// TODO(Fase 7): marcar el trámite como pagado y emitir el recibo oficial en esta misma transacción.
async fn pagar_orden<T: RepoConciliacion>(
    tx: &mut T,
    orden_id: OrdenPagoId,
    cargo: &CargoPasarela,
) -> Resultado<Option<String>> {
    let Some(mut orden) = tx.orden_para_actualizar(orden_id).await? else {
        return Ok(Some("orden de pago inexistente".into()));
    };
    if !orden.cubre(cargo) {
        return Ok(Some("el monto del cargo no cubre la orden".into()));
    }
    if let Err(e) = orden.aplicar(&EventoOrden::CargoCompletado, None) {
        return Ok(Some(e.to_string()));
    }
    tx.guardar_orden(&orden).await?;
    Ok(None)
}
