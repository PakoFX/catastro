//! `RepoDocumentos`: expediente de un trámite. RLS (0014) decide quién ve y revisa.

use catastro_core::compartido::{DocumentoId, TramiteId};
use catastro_core::documentos::{CambioDocumento, Documento, DocumentoExpediente, NuevoDocumento, RepoDocumentos};
use catastro_core::puertos::{ErrorInfra, ResultadoInfra};
use catastro_core::tramites::Requisito;

use super::{PgTx, infra};

impl RepoDocumentos for PgTx {
    async fn expediente(&mut self, folio: &str) -> ResultadoInfra<(Vec<Requisito>, Vec<DocumentoExpediente>)> {
        let requisitos = sqlx::query_as!(
            Requisito,
            r#"SELECT d.clave, d.nombre, r.obligatorio, r.condicion
                 FROM tramites.tramite t
                 JOIN padron.persona pe ON pe.persona_id = t.titular_id
                 JOIN catalogo.requisito_tramite r ON r.tipo_tramite = t.tipo
                 JOIN catalogo.tipo_documento d USING (tipo_documento_id)
                WHERE t.folio = $1 AND (r.tipo_persona IS NULL OR r.tipo_persona::text = pe.tipo_persona::text)
                ORDER BY r.obligatorio DESC, d.tipo_documento_id"#,
            folio
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        let vigentes = sqlx::query!(
            r#"SELECT DISTINCT ON (doc.tipo_documento_id)
                      doc.documento_id, td.clave, doc.estado::text AS "estado!", doc.mime, doc.bytes,
                      doc.motivo_rechazo, doc.subido_en
                 FROM tramites.documento doc
                 JOIN catalogo.tipo_documento td USING (tipo_documento_id)
                 JOIN tramites.tramite t ON t.tramite_id = doc.tramite_id
                WHERE t.folio = $1
                ORDER BY doc.tipo_documento_id, doc.documento_id DESC"#,
            folio
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(|d| {
            Ok(DocumentoExpediente {
                id: DocumentoId(d.documento_id),
                clave: d.clave,
                estado: d.estado.parse().map_err(ErrorInfra::de)?,
                mime: d.mime,
                bytes: d.bytes,
                motivo_rechazo: d.motivo_rechazo,
                subido_en: d.subido_en,
            })
        })
        .collect::<ResultadoInfra<_>>()?;
        Ok((requisitos, vigentes))
    }

    async fn registrar(&mut self, n: &NuevoDocumento) -> ResultadoInfra<DocumentoId> {
        sqlx::query_scalar!(
            "INSERT INTO tramites.documento (tramite_id, tipo_documento_id, storage_key, sha256, mime, bytes, estado)
             SELECT $1, tipo_documento_id, $3, $4, $5, $6, $7::text::catalogo.estado_documento
               FROM catalogo.tipo_documento WHERE clave = $2
             RETURNING documento_id",
            n.tramite_id.0,
            n.clave,
            n.storage_key,
            &n.sha256[..],
            n.mime,
            i32::try_from(n.bytes).map_err(ErrorInfra::de)?,
            n.estado.as_str()
        )
        .fetch_one(self.c())
        .await
        .map(DocumentoId)
        .map_err(infra)
    }

    async fn obtener_para_actualizar(
        &mut self,
        tramite: TramiteId,
        id: DocumentoId,
    ) -> ResultadoInfra<Option<Documento>> {
        sqlx::query!(
            r#"SELECT documento_id, tramite_id, tipo_documento_id, estado::text AS "estado!", fecha_vigencia
                 FROM tramites.documento WHERE documento_id = $1 AND tramite_id = $2 FOR UPDATE"#,
            id.0,
            tramite.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .map(|d| {
            Ok(Documento {
                id: DocumentoId(d.documento_id),
                tramite_id: TramiteId(d.tramite_id),
                tipo_documento_id: d.tipo_documento_id,
                estado: d.estado.parse().map_err(ErrorInfra::de)?,
                fecha_vigencia: d.fecha_vigencia,
            })
        })
        .transpose()
    }

    async fn guardar_estado_documento(&mut self, id: DocumentoId, c: &CambioDocumento) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE tramites.documento
                SET estado = $2::text::catalogo.estado_documento, revisado_por = coalesce($3, revisado_por),
                    motivo_rechazo = $4
              WHERE documento_id = $1",
            id.0,
            c.estado.as_str(),
            c.revisado_por.map(|u| u.0),
            c.motivo_rechazo
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn archivo(&mut self, folio: &str, id: DocumentoId) -> ResultadoInfra<Option<(String, String)>> {
        Ok(sqlx::query!(
            "SELECT d.storage_key, d.mime FROM tramites.documento d JOIN tramites.tramite t USING (tramite_id)
              WHERE d.documento_id = $1 AND t.folio = $2",
            id.0,
            folio
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .map(|d| (d.storage_key, d.mime)))
    }
}
