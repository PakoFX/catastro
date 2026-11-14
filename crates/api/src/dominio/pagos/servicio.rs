//! Conciliación con Openpay por webhook (RF-PAG-05, ERS §7).
//!
//! El webhook no trae firma: su cuerpo solo dice "algo pasó con el cargo X".
//! Se guarda en la bandeja (idempotente), se encola `consultar_cargo` en la
//! MISMA transacción y se responde 200 de inmediato. El worker re-consulta el
//! cargo a Openpay y solo entonces avanza el pago (nunca retrocede).

use catastro_core::compartido::{OrdenPagoId, PagoId, Resultado};
use catastro_core::pagos::{
    CargoPasarela, CargoResumen, Concepto, CorridaConciliacion, Discrepancia, EstadoCargo, EstadoOrdenPago,
    EventoOrden, EventoWebhook, MetodoCargo, MetodoPago, OrdenPago, ReciboEmitido, RepoConciliacion,
    RepoConciliacionDiaria, RepoPagos, RepoRecibos, SolicitudCargo, monto_orden, order_id_intento,
};
use catastro_core::puertos::{Almacen, ColaTrabajo, PasarelaPago, Reloj, Trabajo, Transaccion};
use catastro_core::tramites::{EstadoTramite, EventoTramite, RepoTramites, Tramite};
use catastro_core::{Contexto, Dinero, ErrorDominio, Pagina};

use crate::infra::archivos::Archivos;
use crate::infra::openpay::ErrorOpenpay;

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
    A::Tx: RepoConciliacion + RepoPagos + RepoTramites + ColaTrabajo,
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
            error = pagar_orden(&mut tx, pago.id, pago.orden_id, &cargo).await?;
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

/// Orden pendiente + cargo que la cubre exacto → pagada, y el trámite pasa a «pagado»
/// en la misma transacción. Si no, el pago queda completado y el evento con el error
/// para que Caja lo concilie a mano.
/// El recibo oficial (RF-PAG-06) se encola aquí: PDF, firma y R2 van fuera de la transacción.
async fn pagar_orden<T: RepoConciliacion + RepoPagos + RepoTramites + ColaTrabajo>(
    tx: &mut T,
    pago_id: PagoId,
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
    let Some(folio) = tx.folio_de_orden(orden_id).await? else {
        return Ok(Some("trámite inexistente".into()));
    };
    let Some(mut t) = tx.para_actualizar(&folio).await? else {
        return Ok(Some("trámite inexistente".into()));
    };
    match t.transicionar(EventoTramite::ConfirmarPago, None, None) {
        Ok(c) if tx.guardar_estado(&t, &c).await? => {
            // Pagado y con expediente aprobado: pasa solo a la firma del Director (§8.1).
            t.version += 1;
            let c = t.transicionar(EventoTramite::PasarAAutorizacion, None, None)?;
            if !tx.guardar_estado(&t, &c).await? {
                return Err(ErrorDominio::Conflicto("el trámite cambió mientras tanto".into()));
            }
            tx.encolar(&Trabajo::EmitirRecibo { pago_id }, None).await?;
            Ok(None)
        }
        Ok(_) => Err(ErrorDominio::Conflicto("el trámite cambió mientras tanto".into())),
        Err(e) => Ok(Some(format!("pago completado pero el trámite no avanzó: {e}"))),
    }
}

// ---------------------------------------------------------------------
// Pago en línea del trámite (RF-PAG-01..04)
// ---------------------------------------------------------------------

/// Cuánto se paga y qué intentos lleva.
#[derive(Debug, Clone)]
pub struct EstadoPago {
    pub exento: bool,
    pub conceptos: Vec<Concepto>,
    pub monto: Dinero,
    pub orden: Option<OrdenPago>,
    pub cargos: Vec<CargoResumen>,
    pub recibo: Option<ReciboEmitido>,
}

/// Horas que vive una orden (y la ficha de tienda).
pub const VIGENCIA_ORDEN_HORAS: i64 = 72;

async fn tramite_visible<T: RepoTramites>(tx: &mut T, folio: &str) -> Resultado<Tramite> {
    tx.para_actualizar(folio)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("trámite"))
}

pub async fn estado_pago<A>(almacen: &A, ctx: &Contexto, folio: &str) -> Resultado<EstadoPago>
where
    A: Almacen,
    A::Tx: RepoPagos + RepoTramites + RepoRecibos,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let t = tramite_visible(&mut tx, folio).await?;
    let exento = tx.exento(t.id).await?;
    let recibo = tx.recibo_del_tramite(t.id).await?;
    let conceptos = tx.conceptos_vigentes(t.tipo).await?;
    let orden = tx.orden_del_tramite(t.id).await?;
    let cargos = match &orden {
        Some(o) => tx.cargos(o.id).await?,
        None => vec![],
    };
    tx.confirmar().await?;
    let monto = match &orden {
        Some(o) => o.monto,
        None => monto_orden(&conceptos)?,
    };
    Ok(EstadoPago {
        exento,
        conceptos,
        monto,
        orden,
        cargos,
        recibo,
    })
}

/// PDF del recibo oficial del trámite (lo ve quien ve el trámite): (folio, bytes).
pub async fn pdf_recibo<A>(
    almacen: &A,
    archivos: &Archivos,
    ctx: &Contexto,
    folio: &str,
) -> Resultado<(String, Vec<u8>)>
where
    A: Almacen,
    A::Tx: RepoTramites + RepoRecibos,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let t = tramite_visible(&mut tx, folio).await?;
    let recibo = tx
        .recibo_del_tramite(t.id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("recibo"))?;
    tx.confirmar().await?;
    Ok((recibo.folio, archivos.leer(&recibo.pdf_llave).await?))
}

/// PDF de la orden de pago vigente (RF-PAG-01): (folio OP, bytes). No se firma ni se guarda:
/// no es comprobante. La referencia de tienda y la CLABE salen del último intento de cada uno.
pub async fn pdf_orden<A>(
    almacen: &A,
    ctx: &Contexto,
    url_publica: &str,
    ahora: chrono::DateTime<chrono::Utc>,
    folio: &str,
) -> Resultado<(String, Vec<u8>)>
where
    A: Almacen,
    A::Tx: RepoPagos + RepoTramites,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let t = tramite_visible(&mut tx, folio).await?;
    let orden = tx
        .orden_del_tramite(t.id)
        .await?
        .filter(|o| o.estado == EstadoOrdenPago::Pendiente)
        .ok_or(ErrorDominio::NoEncontrado("orden de pago pendiente"))?;
    if orden.fecha_limite < ahora {
        return Err(ErrorDominio::Conflicto(
            "La orden venció; genera una nueva desde la página de pago".into(),
        ));
    }
    let cargos = tx.cargos(orden.id).await?;
    let conceptos = tx.conceptos_vigentes(t.tipo).await?;
    let (contribuyente, curp, clave) = tx.contribuyente_del_tramite(t.id).await?;
    tx.confirmar().await?;

    let referencia = |m: MetodoPago| {
        cargos
            .iter()
            .filter(|c| c.metodo == m && c.estado == EstadoCargo::InProgress)
            .max_by_key(|c| c.creado_en)
            .and_then(|c| c.referencia.clone())
            .unwrap_or_else(|| "Genérala en la página de pago".into())
    };
    let local = |f: chrono::DateTime<chrono::Utc>| f.with_timezone(&super::recibo::HORA_LOCAL);
    let numero: String = t.folio.chars().filter(char::is_ascii_digit).collect();
    let ejercicio = local(ahora).format("%Y").to_string();
    let folio_op = t.folio.replacen("CAT-", "OP-", 1);
    // ponytail: línea de captura = municipio + ejercicio + consecutivo del trámite; sin dígito de control bancario.
    let cola = format!("{:0>8}", &numero[numero.len().saturating_sub(8)..]);
    let datos = serde_json::json!({
        "folio": folio_op,
        "ejercicio": ejercicio,
        "linea": format!("0401 {ejercicio} {} {}", &cola[..4], &cola[4..]),
        "emision": local(ahora).format("%d/%m/%Y").to_string(),
        "limite": local(orden.fecha_limite).format("%d/%m/%Y %H:%M").to_string(),
        "tramite": t.folio,
        "concepto": conceptos.iter().map(|c| c.descripcion.as_str()).collect::<Vec<_>>().join(", "),
        "contribuyente": contribuyente,
        "curp": curp.unwrap_or_else(|| "—".into()),
        "clave": clave.unwrap_or_else(|| "—".into()),
        "total": orden.monto.to_string(),
        "paynet": referencia(MetodoPago::Tienda),
        "clabe": referencia(MetodoPago::Spei),
        "url_pago": format!("{}/mis-tramites/{}/pago", url_publica.trim_end_matches('/'), t.folio),
    });
    let pdf = tokio::task::spawn_blocking(move || crate::infra::pdf::orden_pago(&datos))
        .await
        .map_err(super::recibo::infra)?
        .map_err(super::recibo::infra)?;
    Ok((folio_op, pdf))
}

/// Lo que regresa un intento de pago: el cargo y, con tarjeta, la URL de 3D Secure.
#[derive(Debug, Clone)]
pub struct IntentoPago {
    pub cargo: CargoPasarela,
    pub metodo: MetodoPago,
}

/// El solicitante paga un trámite «por pagar». La orden se crea (o reusa) con la
/// transacción abierta; Openpay se llama con ella cerrada; el cargo se registra después.
pub async fn pagar<A, P, R>(
    almacen: &A,
    pasarela: &P,
    reloj: &R,
    ctx: &Contexto,
    folio: &str,
    metodo: MetodoCargo,
) -> Resultado<IntentoPago>
where
    A: Almacen,
    A::Tx: RepoPagos + RepoTramites + RepoConciliacion,
    P: PasarelaPago,
    R: Reloj,
{
    let actor = ctx.actor()?.clone();
    let mut tx = almacen.iniciar(ctx).await?;
    let t = tramite_visible(&mut tx, folio).await?;
    if t.solicitante_id != actor.usuario_id {
        return Err(ErrorDominio::Prohibido(
            "solo quien solicitó el trámite lo paga en línea",
        ));
    }
    if tx.exento(t.id).await? {
        return Err(ErrorDominio::Conflicto(
            "Este trámite está exento de pago (bien municipal, ejido o institución)".into(),
        ));
    }
    if t.estado != EstadoTramite::PorPagar {
        return Err(ErrorDominio::Conflicto(format!(
            "El trámite está en «{}»; no hay nada por pagar",
            t.estado.as_str()
        )));
    }
    let orden = match tx.orden_del_tramite(t.id).await? {
        Some(o) if o.estado == EstadoOrdenPago::Pendiente && o.fecha_limite > reloj.ahora() => o,
        Some(o) if o.estado == EstadoOrdenPago::Pagada => {
            return Err(ErrorDominio::Conflicto("Este trámite ya está pagado".into()));
        }
        // Sin orden, o vencida/cancelada: una nueva con la tarifa de hoy.
        // ponytail: la vencida se queda «pendiente» hasta que el worker la expire.
        otra => {
            if let Some(mut vieja) = otra.filter(|o| o.estado == EstadoOrdenPago::Pendiente) {
                vieja.aplicar(&EventoOrden::Expirar, None)?;
                tx.guardar_orden(&vieja).await?;
            }
            let conceptos = tx.conceptos_vigentes(t.tipo).await?;
            let monto = monto_orden(&conceptos)?;
            let limite = reloj.ahora() + chrono::Duration::hours(VIGENCIA_ORDEN_HORAS);
            tx.crear_orden(t.id, &conceptos, monto, limite).await?
        }
    };
    let intentos = i64::try_from(tx.cargos(orden.id).await?.len()).unwrap_or(i64::MAX);
    let cliente = tx
        .cliente(actor.usuario_id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("usuario"))?;
    tx.confirmar().await?;

    let metodo = match metodo {
        MetodoCargo::Tienda { .. } => MetodoCargo::Tienda {
            fecha_limite: orden.fecha_limite,
        },
        m => m,
    };
    let tipo = metodo.metodo();
    let solicitud = SolicitudCargo {
        order_id: order_id_intento(&orden, intentos),
        monto: orden.monto,
        descripcion: format!("Trámite {folio}"),
        metodo,
        cliente,
    };
    let cargo = pasarela
        .crear_cargo(&solicitud)
        .await
        .map_err(|e| match ErrorOpenpay::de(&e) {
            Some(o) if o.es_rechazo() => ErrorDominio::en("tarjeta", "El banco rechazó la tarjeta; intenta con otra"),
            Some(o) if o.es_orden_repetida() => ErrorDominio::Conflicto("Ya hay un intento de pago en curso".into()),
            _ => ErrorDominio::from(e),
        })?;

    let mut tx = almacen.iniciar(ctx).await?;
    tx.registrar_cargo(orden.id, tipo, &cargo).await?;
    tx.confirmar().await?;
    Ok(IntentoPago { cargo, metodo: tipo })
}

/// «Ya pagué»: re-consulta el cargo a Openpay (nunca se le cree al navegador) y
/// aplica lo que diga, igual que el webhook. Sirve en local, donde el webhook no llega.
pub async fn verificar_pago<A, P>(
    almacen: &A,
    pasarela: &P,
    ctx: &Contexto,
    folio: &str,
    openpay_id: &str,
) -> Resultado<Conciliacion>
where
    A: Almacen,
    A::Tx: RepoPagos + RepoTramites + RepoConciliacion + ColaTrabajo,
    P: PasarelaPago,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let t = tramite_visible(&mut tx, folio).await?;
    let orden = tx
        .orden_del_tramite(t.id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("pago"))?;
    if !tx.cargos(orden.id).await?.iter().any(|c| c.openpay_id == openpay_id) {
        return Err(ErrorDominio::NoEncontrado("pago"));
    }
    tx.confirmar().await?;
    // Quien pregunta ya probó que ve el pago; la conciliación corre como sistema.
    let sistema = Contexto {
        actor: None,
        request_id: ctx.request_id,
    };
    conciliar_cargo(almacen, pasarela, &sistema, openpay_id).await
}

// ---------------------------------------------------------------------
// Conciliación diaria (RF-PAG-07)
// ---------------------------------------------------------------------

/// Expira órdenes vencidas y encola la re-consulta de cada cargo abierto. La corre el
/// worker cada día (como sistema) o Caja a mano; las consultas las hace el worker.
pub async fn conciliacion_diaria<A>(almacen: &A, ctx: &Contexto) -> Resultado<CorridaConciliacion>
where
    A: Almacen,
    A::Tx: RepoConciliacionDiaria,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let r = tx.conciliacion_diaria().await?;
    tx.confirmar().await?;
    tracing::info!(
        ordenes_expiradas = r.ordenes_expiradas,
        cargos_por_consultar = r.cargos_por_consultar,
        "conciliación diaria"
    );
    Ok(r)
}

/// Lo que Caja ve: cobros que no cuadran, cargos esperando a Openpay y la siguiente corrida.
#[derive(Debug, Clone)]
pub struct ReporteConciliacion {
    pub discrepancias: Vec<Discrepancia>,
    pub cargos_abiertos: i64,
    pub siguiente: Option<chrono::DateTime<chrono::Utc>>,
}

pub async fn reporte_conciliacion<A>(almacen: &A, ctx: &Contexto) -> Resultado<ReporteConciliacion>
where
    A: Almacen,
    A::Tx: RepoConciliacionDiaria,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let discrepancias = tx.discrepancias().await?;
    let (cargos_abiertos, siguiente) = tx.resumen_conciliacion().await?;
    tx.confirmar().await?;
    Ok(ReporteConciliacion {
        discrepancias,
        cargos_abiertos,
        siguiente,
    })
}

/// Caja marca resuelta una discrepancia (p. ej. ya devolvió en el panel de Openpay).
pub async fn resolver_discrepancia<A>(almacen: &A, ctx: &Contexto, pago: PagoId, nota: &str) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoConciliacionDiaria,
{
    let nota = nota.trim();
    if nota.chars().count() < 5 {
        return Err(ErrorDominio::en("nota", "Explica qué se hizo (mínimo 5 caracteres)"));
    }
    let actor = ctx.actor()?.clone();
    let mut tx = almacen.iniciar(ctx).await?;
    if !tx.resolver_discrepancia(pago, actor.usuario_id, nota).await? {
        return Err(ErrorDominio::NoEncontrado("discrepancia"));
    }
    tx.confirmar().await?;
    Ok(())
}
