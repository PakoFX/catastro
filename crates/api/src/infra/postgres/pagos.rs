//! `RepoConciliacion` sobre la transacción: bandeja del webhook y estados del cargo.

use catastro_core::compartido::{OrdenPagoId, PagoId, TramiteId, WebhookId};
use catastro_core::pagos::{CargoPasarela, EventoWebhook, OrdenPago, PagoRegistrado, RepoConciliacion};
use catastro_core::puertos::{ErrorInfra, ResultadoInfra};
use catastro_core::{Dinero, Pagina};

use super::{PgTx, infra};

impl RepoConciliacion for PgTx {
    async fn registrar_webhook(&mut self, tipo: &str, openpay_id: &str, cuerpo: &str) -> ResultadoInfra<bool> {
        // RF-PAG-05: idempotente por (tipo, openpay_id); un reenvío no inserta ni encola nada.
        let nuevo = sqlx::query_scalar!(
            "INSERT INTO pagos.webhook_evento (tipo, openpay_id, cuerpo) VALUES ($1, $2, $3::text::jsonb)
             ON CONFLICT (tipo, openpay_id) DO NOTHING RETURNING webhook_id",
            tipo,
            openpay_id,
            cuerpo
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?;
        Ok(nuevo.is_some())
    }

    async fn cerrar_webhooks(&mut self, openpay_id: &str, error: Option<&str>) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE pagos.webhook_evento SET procesado_en = now(), error = $2
              WHERE openpay_id = $1 AND procesado_en IS NULL",
            openpay_id,
            error
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn listar_webhooks(&mut self, pagina: Pagina) -> ResultadoInfra<(Vec<EventoWebhook>, i64)> {
        let filas = sqlx::query!(
            "SELECT webhook_id, tipo, openpay_id, recibido_en, procesado_en, error
               FROM pagos.webhook_evento
              ORDER BY recibido_en DESC, webhook_id DESC
              LIMIT $1 OFFSET $2",
            pagina.limite(),
            pagina.desplazamiento()
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        let total = sqlx::query_scalar!(r#"SELECT count(*) AS "n!" FROM pagos.webhook_evento"#)
            .fetch_one(self.c())
            .await
            .map_err(infra)?;
        let elementos = filas
            .into_iter()
            .map(|f| EventoWebhook {
                id: WebhookId(f.webhook_id),
                tipo: f.tipo,
                openpay_id: f.openpay_id,
                recibido_en: f.recibido_en,
                procesado_en: f.procesado_en,
                error: f.error,
            })
            .collect();
        Ok((elementos, total))
    }

    async fn pago_para_actualizar(&mut self, openpay_id: &str) -> ResultadoInfra<Option<PagoRegistrado>> {
        let Some(f) = sqlx::query!(
            r#"SELECT pago_id, orden_pago_id, estado AS "estado: String"
                 FROM pagos.pago WHERE openpay_id = $1 FOR UPDATE"#,
            openpay_id
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        else {
            return Ok(None);
        };
        Ok(Some(PagoRegistrado {
            id: PagoId(f.pago_id),
            orden_id: OrdenPagoId(f.orden_pago_id),
            estado: f.estado.parse().map_err(ErrorInfra::de)?,
        }))
    }

    async fn actualizar_pago(&mut self, id: PagoId, cargo: &CargoPasarela) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE pagos.pago
                SET estado = $2::text::catalogo.estado_pago,
                    autorizacion = coalesce($3, autorizacion),
                    error_code = coalesce($4, error_code),
                    completado_en = CASE WHEN $2 = 'completed' THEN coalesce(completado_en, now()) ELSE completado_en END
              WHERE pago_id = $1",
            id.0,
            cargo.estado.as_str(),
            cargo.autorizacion,
            cargo.error_code
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn orden_para_actualizar(&mut self, id: OrdenPagoId) -> ResultadoInfra<Option<OrdenPago>> {
        let Some(f) = sqlx::query!(
            r#"SELECT orden_pago_id, tramite_id, order_id, monto, fecha_limite, estado AS "estado: String"
                 FROM pagos.orden_pago WHERE orden_pago_id = $1 FOR UPDATE"#,
            id.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        else {
            return Ok(None);
        };
        Ok(Some(OrdenPago {
            id: OrdenPagoId(f.orden_pago_id),
            tramite_id: TramiteId(f.tramite_id),
            order_id: f.order_id,
            monto: Dinero::nuevo(f.monto).map_err(ErrorInfra::de)?,
            fecha_limite: f.fecha_limite,
            estado: f.estado.parse().map_err(ErrorInfra::de)?,
        }))
    }

    async fn guardar_orden(&mut self, orden: &OrdenPago) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE pagos.orden_pago SET estado = $2::text::catalogo.estado_orden_pago WHERE orden_pago_id = $1",
            orden.id.0,
            orden.estado.as_str()
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }
}
