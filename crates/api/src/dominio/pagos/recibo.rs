//! Recibo oficial firmado (RF-PAG-06, RF-43). Lo emite el worker después de que
//! el cargo queda completado: tx1 lee y reserva folio, fuera de transacción se
//! genera el PDF, se firma y se sube; tx2 lo registra (idempotente por pago).

use chrono::FixedOffset;
use sha2::{Digest, Sha256};

use catastro_core::compartido::{PagoId, Resultado};
use catastro_core::firmas::CargaFirmada;
use catastro_core::pagos::{NuevoRecibo, ReciboEmitido, RepoRecibos};
use catastro_core::puertos::{Almacen, ErrorInfra, Firmador, Transaccion};
use catastro_core::{Contexto, ErrorDominio};
use uuid::Uuid;

use crate::infra::archivos::Archivos;
use crate::infra::pdf;

#[derive(Debug, thiserror::Error)]
#[error("{0}")]
struct ErrorEmision(String);

pub(crate) fn infra(e: impl std::fmt::Display) -> ErrorDominio {
    ErrorInfra::de(ErrorEmision(e.to_string())).into()
}

/// Hora de Coatzacoalcos. ponytail: México dejó el horario de verano en 2022; UTC−6 fijo.
pub(crate) const HORA_LOCAL: FixedOffset = match FixedOffset::west_opt(6 * 3600) {
    Some(h) => h,
    None => panic!("desfase fuera de rango"),
};

pub async fn emitir_recibo<A, F>(
    almacen: &A,
    firmador: &F,
    archivos: &Archivos,
    url_publica: &str,
    ctx: &Contexto,
    pago: PagoId,
) -> Resultado<ReciboEmitido>
where
    A: Almacen,
    A::Tx: RepoRecibos,
    F: Firmador,
{
    let (datos, folio, (llave_id, titular)) = {
        let mut tx = almacen.iniciar(ctx).await?;
        if let Some(r) = tx.recibo_de_pago(pago).await? {
            return Ok(r);
        }
        let datos = tx
            .datos_recibo(pago)
            .await?
            .ok_or(ErrorDominio::NoEncontrado("pago completado"))?;
        let llave = tx.llave_vigente(firmador.kid()).await?.ok_or_else(|| {
            infra(format!(
                "la llave {} no está vigente en seguridad.llave_firma",
                firmador.kid()
            ))
        })?;
        let folio = tx.reservar_folio_recibo().await?;
        tx.confirmar().await?;
        (datos, folio, llave)
    };

    let uuid = Uuid::now_v7();
    let pagado = datos.pagado_en.with_timezone(&HORA_LOCAL);
    let impreso = pdf::Recibo {
        folio: folio.clone(),
        ejercicio: pagado.format("%Y").to_string(),
        fecha: pagado.format("%d/%m/%Y %H:%M").to_string(),
        tramite: datos.tramite_folio.clone(),
        total: datos.total.to_string(),
        estado: "Pagado".into(),
        clave: datos.clave.clone().unwrap_or_else(|| "—".into()),
        contribuyente: datos.contribuyente.clone(),
        curp: datos.curp.clone().unwrap_or_else(|| "—".into()),
        domicilio: datos
            .direccion
            .as_ref()
            .map_or_else(|| "—".into(), |d| format!("{d}, Coatzacoalcos, Ver.")),
        conceptos: datos
            .conceptos
            .iter()
            .map(|(d, c, m)| (d.clone(), c.clone(), m.to_string()))
            .collect(),
        con_letra: datos.total.con_letra(),
        forma_pago: datos.metodo.forma_pago_sat().into(),
        operacion: datos.openpay_id.clone(),
        autorizacion: datos.autorizacion.clone().unwrap_or_else(|| "—".into()),
        observaciones: format!("Ampara el trámite {}.", datos.tramite_folio),
        url_verificacion: format!("{}/v/{uuid}", url_publica.trim_end_matches('/')),
        kid: firmador.kid().into(),
    };
    let bytes = tokio::task::spawn_blocking(move || pdf::recibo(&impreso))
        .await
        .map_err(infra)?
        .map_err(infra)?;
    let sha = Sha256::digest(&bytes).to_vec();
    let carga = CargaFirmada {
        uuid,
        tipo: "recibo_oficial".into(),
        folio: folio.clone(),
        clave: datos.clave.clone(),
        sha256: sha.iter().map(|b| format!("{b:02x}")).collect(),
        vigente_hasta: None,
        kid: firmador.kid().into(),
    };
    let firma = firmador.firmar(&carga.canonica()).await?;
    let llave = format!("emitidos/recibos/{uuid}.pdf");
    archivos.guardar(&llave, "application/pdf", bytes).await?;

    let nuevo = NuevoRecibo {
        pago_id: pago,
        tramite_id: datos.tramite_id,
        predio_id: datos.predio_id,
        uuid,
        folio,
        pdf_llave: llave,
        pdf_sha256: sha,
        carga: serde_json::to_value(&carga).map_err(infra)?,
        firma,
        llave_id,
        firmado_por: titular,
    };
    let mut tx = almacen.iniciar(ctx).await?;
    if !tx.guardar_recibo(&nuevo).await? {
        // Otra corrida ganó: el PDF subido queda huérfano (ponytail: lo limpia un barrido si llega a importar).
        let r = tx
            .recibo_de_pago(pago)
            .await?
            .ok_or(ErrorDominio::NoEncontrado("recibo"))?;
        return Ok(r);
    }
    tx.confirmar().await?;
    tracing::info!(folio = %nuevo.folio, pago = pago.0, "recibo oficial emitido");
    Ok(ReciboEmitido {
        folio: nuevo.folio,
        uuid,
        pdf_llave: nuevo.pdf_llave,
        cancelado: false,
    })
}
