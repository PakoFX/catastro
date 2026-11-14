//! `RepoConciliacion` sobre la transacción: bandeja del webhook y estados del cargo.

use catastro_core::compartido::{OrdenPagoId, PagoId, TramiteId, UsuarioId, WebhookId};
use catastro_core::pagos::{
    CargoPasarela, CargoResumen, ClienteCargo, Concepto, CorridaConciliacion, Discrepancia, EstadoOrdenPago,
    EventoWebhook, MetodoPago, OrdenPago, PagoRegistrado, RepoConciliacion, RepoConciliacionDiaria, RepoPagos,
};
use catastro_core::puertos::{ErrorInfra, ResultadoInfra};
use catastro_core::tramites::TipoTramite;
use catastro_core::{Dinero, Pagina};
use chrono::{DateTime, Utc};
use rust_decimal::Decimal;
use uuid::Uuid;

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

impl RepoPagos for PgTx {
    async fn conceptos_vigentes(&mut self, tipo: TipoTramite) -> ResultadoInfra<Vec<Concepto>> {
        sqlx::query!(
            "SELECT tarifa_id, concepto, monto, unidad_cobro FROM catalogo.tarifa
              WHERE tipo_tramite::text = $1
                AND vigencia @> (now() AT TIME ZONE 'America/Mexico_City')::date
              ORDER BY tarifa_id",
            tipo.as_str()
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(|t| {
            Ok(Concepto {
                tarifa_id: t.tarifa_id,
                descripcion: t.concepto,
                monto: Dinero::nuevo(t.monto).map_err(ErrorInfra::de)?,
                unidad: t.unidad_cobro,
            })
        })
        .collect()
    }

    async fn orden_del_tramite(&mut self, tramite_id: TramiteId) -> ResultadoInfra<Option<OrdenPago>> {
        let id = sqlx::query_scalar!(
            "SELECT orden_pago_id FROM pagos.orden_pago WHERE tramite_id = $1 ORDER BY orden_pago_id DESC LIMIT 1",
            tramite_id.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?;
        match id {
            Some(id) => self.orden_para_actualizar(OrdenPagoId(id)).await,
            None => Ok(None),
        }
    }

    async fn crear_orden(
        &mut self,
        tramite_id: TramiteId,
        conceptos: &[Concepto],
        monto: Dinero,
        fecha_limite: DateTime<Utc>,
    ) -> ResultadoInfra<OrdenPago> {
        let order_id = format!("OP{}", Uuid::now_v7().simple());
        let id = sqlx::query_scalar!(
            "INSERT INTO pagos.orden_pago (tramite_id, order_id, monto, fecha_limite)
             VALUES ($1, $2, $3, $4) RETURNING orden_pago_id",
            tramite_id.0,
            order_id,
            Decimal::from(monto),
            fecha_limite
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        for (i, c) in conceptos.iter().enumerate() {
            sqlx::query!(
                "INSERT INTO pagos.orden_pago_concepto (orden_pago_id, renglon, tarifa_id, descripcion, monto)
                 VALUES ($1, $2, $3, $4, $5)",
                id,
                i16::try_from(i + 1).map_err(ErrorInfra::de)?,
                c.tarifa_id,
                c.descripcion,
                Decimal::from(c.monto)
            )
            .execute(self.c())
            .await
            .map_err(infra)?;
        }
        Ok(OrdenPago {
            id: OrdenPagoId(id),
            tramite_id,
            order_id,
            monto,
            fecha_limite,
            estado: EstadoOrdenPago::Pendiente,
        })
    }

    async fn contribuyente_del_tramite(
        &mut self,
        tramite_id: TramiteId,
    ) -> ResultadoInfra<(String, Option<String>, Option<String>)> {
        let f = sqlx::query!(
            r#"SELECT coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS "contribuyente!",
                      pe.curp::text AS curp,
                      (SELECT p.clave_catastral::text FROM tramites.tramite_predio tp JOIN cartografia.predio p USING (predio_id)
                        WHERE tp.tramite_id = t.tramite_id ORDER BY tp.predio_id LIMIT 1) AS clave
                 FROM tramites.tramite t JOIN padron.persona pe ON pe.persona_id = t.titular_id
                WHERE t.tramite_id = $1"#,
            tramite_id.0
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        Ok((f.contribuyente, f.curp, f.clave))
    }

    async fn cargos(&mut self, orden_id: OrdenPagoId) -> ResultadoInfra<Vec<CargoResumen>> {
        sqlx::query!(
            r#"SELECT openpay_id, metodo::text AS "metodo!", estado::text AS "estado!", monto, referencia,
                      url_comprobante, creado_en
                 FROM pagos.pago WHERE orden_pago_id = $1 ORDER BY pago_id DESC"#,
            orden_id.0
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(|p| {
            Ok(CargoResumen {
                openpay_id: p.openpay_id,
                metodo: p.metodo.parse().map_err(ErrorInfra::de)?,
                estado: p.estado.parse().map_err(ErrorInfra::de)?,
                monto: Dinero::nuevo(p.monto).map_err(ErrorInfra::de)?,
                referencia: p.referencia,
                url_comprobante: p.url_comprobante,
                creado_en: p.creado_en,
            })
        })
        .collect()
    }

    async fn registrar_cargo(
        &mut self,
        orden_id: OrdenPagoId,
        metodo: MetodoPago,
        c: &CargoPasarela,
    ) -> ResultadoInfra<PagoId> {
        sqlx::query_scalar!(
            "INSERT INTO pagos.pago (orden_pago_id, openpay_id, metodo, estado, monto, referencia, url_comprobante,
                                     autorizacion, error_code, completado_en)
             VALUES ($1, $2, $3::text::catalogo.metodo_pago, $4::text::catalogo.estado_pago, $5, $6, $7, $8, $9,
                     CASE WHEN $4 = 'completed' THEN now() END)
             ON CONFLICT (openpay_id) DO UPDATE SET openpay_id = EXCLUDED.openpay_id
             RETURNING pago_id",
            orden_id.0,
            c.openpay_id,
            metodo.as_str(),
            c.estado.as_str(),
            Decimal::from(c.monto),
            c.referencia,
            c.url_comprobante,
            c.autorizacion,
            c.error_code
        )
        .fetch_one(self.c())
        .await
        .map(PagoId)
        .map_err(infra)
    }

    async fn cliente(&mut self, usuario: UsuarioId) -> ResultadoInfra<Option<ClienteCargo>> {
        sqlx::query!(
            r#"SELECT concat_ws(' ', p.nombres, p.apellido_paterno, p.apellido_materno) AS "nombre!", u.correo::text AS "correo!"
                 FROM seguridad.usuario u JOIN padron.persona p USING (persona_id) WHERE u.usuario_id = $1"#,
            usuario.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .map(|f| {
            Ok(ClienteCargo {
                nombre: f.nombre,
                correo: catastro_core::Correo::nuevo(&f.correo).map_err(ErrorInfra::de)?,
            })
        })
        .transpose()
    }

    async fn folio_de_orden(&mut self, orden_id: OrdenPagoId) -> ResultadoInfra<Option<String>> {
        sqlx::query_scalar!(
            "SELECT t.folio FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id) WHERE o.orden_pago_id = $1",
            orden_id.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)
    }
}

impl RepoConciliacionDiaria for PgTx {
    async fn conciliacion_diaria(&mut self) -> ResultadoInfra<CorridaConciliacion> {
        let r = sqlx::query!(
            r#"SELECT expiradas AS "expiradas!", consultas AS "consultas!" FROM pagos.conciliacion_diaria()"#
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        Ok(CorridaConciliacion {
            ordenes_expiradas: r.expiradas,
            cargos_por_consultar: r.consultas,
        })
    }

    async fn discrepancias(&mut self) -> ResultadoInfra<Vec<Discrepancia>> {
        sqlx::query!(
            r#"SELECT pago_id AS "pago_id!", openpay_id AS "openpay_id!", folio AS "folio!", metodo AS "metodo!",
                      monto AS "monto!", monto_orden AS "monto_orden!", completado_en, motivo AS "motivo!"
                 FROM pagos.v_discrepancia ORDER BY completado_en DESC NULLS LAST"#
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(|f| {
            Ok(Discrepancia {
                pago_id: PagoId(f.pago_id),
                openpay_id: f.openpay_id,
                folio: f.folio,
                metodo: f.metodo,
                monto: Dinero::nuevo(f.monto).map_err(ErrorInfra::de)?,
                monto_orden: Dinero::nuevo(f.monto_orden).map_err(ErrorInfra::de)?,
                completado_en: f.completado_en,
                motivo: f.motivo,
            })
        })
        .collect()
    }

    async fn resolver_discrepancia(&mut self, pago: PagoId, por: UsuarioId, nota: &str) -> ResultadoInfra<bool> {
        let n = sqlx::query!(
            "UPDATE pagos.pago SET resuelto_en = now(), resuelto_por = $2, nota_resolucion = $3
              WHERE pago_id = $1 AND pago_id IN (SELECT pago_id FROM pagos.v_discrepancia)",
            pago.0,
            por.0,
            nota
        )
        .execute(self.c())
        .await
        .map_err(infra)?
        .rows_affected();
        Ok(n == 1)
    }

    async fn resumen_conciliacion(&mut self) -> ResultadoInfra<(i64, Option<DateTime<Utc>>)> {
        let r = sqlx::query!(
            r#"SELECT (SELECT count(*) FROM pagos.pago WHERE estado IN ('in_progress', 'charge_pending')) AS "abiertos!",
                      (SELECT min(ejecutar_en) FROM auditoria.cola_trabajo
                        WHERE tipo = 'conciliar' AND terminado_en IS NULL) AS siguiente"#
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        Ok((r.abiertos, r.siguiente))
    }
}
