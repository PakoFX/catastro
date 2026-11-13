//! `RepoRecibos` sobre la transacción: datos, folio y alta del recibo oficial firmado.

use catastro_core::Dinero;
use catastro_core::compartido::{PagoId, PredioId, TramiteId, UsuarioId};
use catastro_core::pagos::{DatosRecibo, NuevoRecibo, ReciboEmitido, RepoRecibos};
use catastro_core::puertos::{ErrorInfra, ResultadoInfra};

use super::{PgTx, infra};
use crate::infra::postgres::tramites::enumerado;

impl RepoRecibos for PgTx {
    async fn recibo_de_pago(&mut self, pago: PagoId) -> ResultadoInfra<Option<ReciboEmitido>> {
        Ok(sqlx::query!(
            r#"SELECT folio, codigo_verificacion, pdf_storage_key, cancelado_en IS NOT NULL AS "cancelado!"
                 FROM pagos.recibo_oficial WHERE pago_id = $1"#,
            pago.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .map(|r| ReciboEmitido {
            folio: r.folio,
            uuid: r.codigo_verificacion,
            pdf_llave: r.pdf_storage_key,
            cancelado: r.cancelado,
        }))
    }

    async fn recibo_del_tramite(&mut self, tramite: TramiteId) -> ResultadoInfra<Option<ReciboEmitido>> {
        Ok(sqlx::query!(
            r#"SELECT r.folio, r.codigo_verificacion, r.pdf_storage_key, r.cancelado_en IS NOT NULL AS "cancelado!"
                 FROM pagos.recibo_oficial r
                 JOIN pagos.pago p USING (pago_id)
                 JOIN pagos.orden_pago o USING (orden_pago_id)
                WHERE o.tramite_id = $1
                ORDER BY r.emitido_en DESC LIMIT 1"#,
            tramite.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .map(|r| ReciboEmitido {
            folio: r.folio,
            uuid: r.codigo_verificacion,
            pdf_llave: r.pdf_storage_key,
            cancelado: r.cancelado,
        }))
    }

    async fn datos_recibo(&mut self, pago: PagoId) -> ResultadoInfra<Option<DatosRecibo>> {
        let Some(f) = sqlx::query!(
            r#"SELECT t.tramite_id, t.folio, t.tipo::text AS "tipo!", tp.predio_id AS "predio_id?",
                      pf.clave_catastral::text AS clave,
                      concat_ws(' ', pf.calle_frente, pf.numero_postal) AS direccion,
                      coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS "contribuyente!",
                      pe.curp::text AS curp, pg.monto, pg.metodo::text AS "metodo!", pg.openpay_id, pg.autorizacion,
                      o.order_id, o.orden_pago_id, pg.completado_en AS "completado_en!"
                 FROM pagos.pago pg
                 JOIN pagos.orden_pago o USING (orden_pago_id)
                 JOIN tramites.tramite t USING (tramite_id)
                 JOIN padron.persona pe ON pe.persona_id = t.titular_id
                 LEFT JOIN LATERAL (SELECT predio_id FROM tramites.tramite_predio
                                     WHERE tramite_id = t.tramite_id ORDER BY predio_id LIMIT 1) tp ON true
                 LEFT JOIN cartografia.v_predio_ficha pf ON pf.predio_id = tp.predio_id
                WHERE pg.pago_id = $1 AND pg.estado = 'completed'"#,
            pago.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        else {
            return Ok(None);
        };
        let conceptos = sqlx::query!(
            r#"SELECT c.descripcion, c.monto,
                      'TAR-' || upper(left(ta.tipo_tramite::text, 3)) || '-' || to_char(lower(ta.vigencia), 'YYYY') AS "clave!"
                 FROM pagos.orden_pago_concepto c JOIN catalogo.tarifa ta USING (tarifa_id)
                WHERE c.orden_pago_id = $1 ORDER BY c.renglon"#,
            f.orden_pago_id
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(|c| Ok((c.descripcion, c.clave, Dinero::nuevo(c.monto).map_err(ErrorInfra::de)?)))
        .collect::<ResultadoInfra<Vec<_>>>()?;
        Ok(Some(DatosRecibo {
            tramite_id: TramiteId(f.tramite_id),
            tramite_folio: f.folio,
            tipo_tramite: enumerado(&f.tipo)?,
            predio_id: f.predio_id.map(PredioId),
            clave: f.clave,
            direccion: f.direccion.filter(|d| !d.is_empty()),
            contribuyente: f.contribuyente,
            curp: f.curp,
            conceptos,
            total: Dinero::nuevo(f.monto).map_err(ErrorInfra::de)?,
            metodo: enumerado(&f.metodo)?,
            openpay_id: f.openpay_id,
            autorizacion: f.autorizacion,
            order_id: f.order_id,
            pagado_en: f.completado_en,
        }))
    }

    async fn reservar_folio_recibo(&mut self) -> ResultadoInfra<String> {
        sqlx::query_scalar!(
            r#"SELECT 'REC-' || to_char(now() AT TIME ZONE 'America/Mexico_City', 'YYYY') || '-'
                      || lpad(nextval('pagos.folio_recibo_seq')::text, 7, '0') AS "folio!""#
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)
    }

    async fn llave_vigente(&mut self, kid: &str) -> ResultadoInfra<Option<(i16, UsuarioId)>> {
        Ok(sqlx::query!(
            "SELECT llave_id, titular_id FROM seguridad.llave_firma
              WHERE kid = $1 AND vigencia @> now() AND (revocada_en IS NULL OR revocada_en > now())",
            kid
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .map(|r| (r.llave_id, UsuarioId(r.titular_id))))
    }

    async fn guardar_recibo(&mut self, r: &NuevoRecibo) -> ResultadoInfra<bool> {
        // El pago bloqueado: dos corridas del mismo recibo se forman y la segunda ve la primera.
        sqlx::query!(
            "SELECT pago_id FROM pagos.pago WHERE pago_id = $1 FOR UPDATE",
            r.pago_id.0
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        if self.recibo_de_pago(r.pago_id).await?.is_some() {
            return Ok(false);
        }
        let documento = sqlx::query_scalar!(
            "INSERT INTO tramites.documento_emitido
                 (uuid_publico, tipo, folio, tramite_id, predio_id, pdf_storage_key, pdf_sha256, carga_firmada, firma,
                  llave_id, firmado_por)
             VALUES ($1, 'recibo_oficial', $2, $3, $4, $5, $6, $7, $8, $9, $10)
             RETURNING documento_emitido_id",
            r.uuid,
            r.folio,
            r.tramite_id.0,
            r.predio_id.map(|p| p.0),
            r.pdf_llave,
            r.pdf_sha256,
            r.carga,
            r.firma,
            r.llave_id,
            r.firmado_por.0,
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        sqlx::query!(
            "INSERT INTO pagos.recibo_oficial
                 (codigo_verificacion, folio, pago_id, tipo_recibo, firma_autoridad, pdf_storage_key, documento_emitido_id)
             VALUES ($1, $2, $3, 'Derechos catastrales', 'Dirección de Catastro (firma electrónica Ed25519)', $4, $5)",
            r.uuid,
            r.folio,
            r.pago_id.0,
            r.pdf_llave,
            documento,
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(true)
    }
}
