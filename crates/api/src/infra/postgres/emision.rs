//! `RepoEmision` sobre la transacción: datos, folio y alta de la cédula o la constancia.

use catastro_core::Dinero;
use catastro_core::compartido::{PredioId, TramiteId, UsuarioId};
use catastro_core::emision::{
    Construccion, DatosEmision, DocumentoTramite, EjercicioPredial, NuevaEmision, RepoEmision,
};
use catastro_core::puertos::{ErrorInfra, ResultadoInfra};
use catastro_core::tramites::TipoTramite;

use super::{PgTx, infra};
use crate::infra::postgres::tramites::enumerado;

fn dinero(d: rust_decimal::Decimal) -> ResultadoInfra<Dinero> {
    Dinero::nuevo(d).map_err(ErrorInfra::de)
}

impl RepoEmision for PgTx {
    async fn documento_del_tramite(&mut self, tramite: TramiteId) -> ResultadoInfra<Option<DocumentoTramite>> {
        Ok(sqlx::query!(
            r#"SELECT folio, uuid_publico, pdf_storage_key, vigente_hasta, tramites.estado_efectivo(d) AS "estado!"
                 FROM tramites.documento_emitido d
                WHERE tramite_id = $1 AND tipo IN ('cedula', 'no_adeudo')"#,
            tramite.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .map(|d| DocumentoTramite {
            folio: d.folio,
            uuid: d.uuid_publico,
            pdf_llave: d.pdf_storage_key,
            vigente_hasta: d.vigente_hasta,
            estado: d.estado,
        }))
    }

    async fn datos_emision(&mut self, tramite: TramiteId) -> ResultadoInfra<Option<DatosEmision>> {
        let Some(f) = sqlx::query!(
            r#"SELECT t.folio, t.tipo::text AS "tipo!", t.autorizado_por, p.predio_id, p.clave_catastral::text AS clave,
                      coalesce(pe.razon_social, pe.nombres) AS "nombres!", pe.apellido_paterno, pe.apellido_materno,
                      pe.curp::text AS curp, f.calle_frente, f.numero_postal, f.colonia, f.codigo_postal::text AS codigo_postal,
                      p.tipo_predio::text AS "tipo_predio!", p.uso::text AS "uso!", p.tipo_suelo::text AS tipo_suelo,
                      p.tipo_registro::text AS "tipo_registro!", p.superficie_m2, f.valor_suelo_m2,
                      f.valor_autorizado AS "valor_autorizado!",
                      (SELECT r.folio FROM pagos.recibo_oficial r JOIN pagos.pago USING (pago_id)
                         JOIN pagos.orden_pago o USING (orden_pago_id)
                        WHERE o.tramite_id = t.tramite_id AND r.cancelado_en IS NULL
                        ORDER BY r.emitido_en DESC LIMIT 1) AS recibo
                 FROM tramites.tramite t
                 JOIN padron.persona pe ON pe.persona_id = t.titular_id
                 JOIN LATERAL (SELECT predio_id FROM tramites.tramite_predio
                                WHERE tramite_id = t.tramite_id ORDER BY predio_id LIMIT 1) tp ON true
                 JOIN cartografia.predio p ON p.predio_id = tp.predio_id
                 JOIN cartografia.v_predio_ficha f ON f.predio_id = p.predio_id
                WHERE t.tramite_id = $1"#,
            tramite.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        else {
            return Ok(None);
        };
        let coeficientes = sqlx::query!(
            r#"SELECT c.causa || ' ' || c.clave AS "causa!", c.factor
                 FROM cartografia.predio_coeficiente pc JOIN catalogo.coeficiente c USING (coeficiente_id)
                WHERE pc.predio_id = $1 AND c.aplica_a = 'terreno' ORDER BY c.causa"#,
            f.predio_id
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(|c| (c.causa, c.factor))
        .collect();
        let construcciones = sqlx::query!(
            r#"SELECT tc.descripcion || ' (' || tc.clave || ')' AS "tipologia!", c.estado_conservacion,
                      c.terminacion_obra, c.anio_construccion, c.area_m2, v.valor_m2 AS "valor_m2?"
                 FROM cartografia.construccion c
                 JOIN catalogo.tipologia_construccion tc USING (tipologia_id)
                 LEFT JOIN catalogo.valor_construccion v
                        ON v.tipologia_id = c.tipologia_id AND v.vigencia @> current_date
                WHERE c.predio_id = $1 AND c.vigente ORDER BY c.construccion_id"#,
            f.predio_id
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(|c| {
            Ok(Construccion {
                tipologia: c.tipologia,
                estado: c.estado_conservacion,
                terminacion: c.terminacion_obra,
                anio: c.anio_construccion,
                area_m2: c.area_m2,
                valor_m2: c.valor_m2.map(dinero).transpose()?,
            })
        })
        .collect::<ResultadoInfra<Vec<_>>>()?;
        let ejercicios = sqlx::query!(
            r#"SELECT ejercicio, min(periodo) || ' a ' || max(periodo) AS "bimestres!",
                      sum(importe_base + recargos - descuentos) AS "importe!", sum(pagado) AS "pagado!",
                      sum(saldo) AS "saldo!"
                 FROM padron.historial_predial
                WHERE predio_id = $1
                  AND ejercicio > extract(year FROM now() AT TIME ZONE 'America/Mexico_City')::int - 3
                GROUP BY ejercicio ORDER BY ejercicio"#,
            f.predio_id
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(|e| EjercicioPredial {
            ejercicio: e.ejercicio,
            bimestres: e.bimestres,
            importe: e.importe,
            pagado: e.pagado,
            saldo: e.saldo,
        })
        .collect();
        Ok(Some(DatosEmision {
            tramite_id: tramite,
            tramite_folio: f.folio,
            tipo: enumerado(&f.tipo)?,
            autorizado_por: f.autorizado_por.map(UsuarioId),
            predio_id: PredioId(f.predio_id),
            clave: f.clave,
            nombres: f.nombres,
            apellido_paterno: f.apellido_paterno,
            apellido_materno: f.apellido_materno,
            curp: f.curp,
            calle: f.calle_frente,
            numero: f.numero_postal,
            colonia: f.colonia,
            codigo_postal: f.codigo_postal,
            tipo_predio: f.tipo_predio,
            uso: f.uso,
            tipo_suelo: f.tipo_suelo,
            tipo_registro: f.tipo_registro,
            superficie_m2: f.superficie_m2,
            valor_suelo_m2: f.valor_suelo_m2.map(dinero).transpose()?,
            valor_autorizado: f.valor_autorizado,
            coeficientes,
            construcciones,
            ejercicios,
            recibo: f.recibo,
        }))
    }

    async fn reservar_folio(&mut self, tipo: TipoTramite) -> ResultadoInfra<String> {
        let (prefijo, secuencia) = match tipo {
            TipoTramite::NoAdeudo => ("NAD", "tramites.folio_no_adeudo_seq"),
            _ => ("CED", "tramites.folio_cedula_seq"),
        };
        sqlx::query_scalar!(
            r#"SELECT $1 || '-' || to_char(now() AT TIME ZONE 'America/Mexico_City', 'YYYY') || '-'
                      || lpad(nextval($2::text::regclass)::text, 6, '0') AS "folio!""#,
            prefijo,
            secuencia
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)
    }

    async fn tiene_llave(&mut self, usuario: UsuarioId) -> ResultadoInfra<bool> {
        sqlx::query_scalar!(
            r#"SELECT EXISTS (SELECT 1 FROM seguridad.llave_firma
                               WHERE titular_id = $1 AND vigencia @> now()
                                 AND (revocada_en IS NULL OR revocada_en > now())) AS "existe!""#,
            usuario.0
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)
    }

    async fn guardar_emision(&mut self, e: &NuevaEmision) -> ResultadoInfra<bool> {
        // El trámite bloqueado: dos corridas se forman y la segunda ve la primera.
        sqlx::query!(
            "SELECT tramite_id FROM tramites.tramite WHERE tramite_id = $1 FOR UPDATE",
            e.tramite_id.0
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        if self.documento_del_tramite(e.tramite_id).await?.is_some() {
            return Ok(false);
        }
        let documento = sqlx::query_scalar!(
            "INSERT INTO tramites.documento_emitido
                 (uuid_publico, tipo, folio, tramite_id, predio_id, pdf_storage_key, pdf_sha256, carga_firmada, firma,
                  llave_id, firmado_por, emitido_en, vigente_hasta)
             VALUES ($1, $2::text::catalogo.tipo_documento_emitido, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13)
             RETURNING documento_emitido_id",
            e.uuid,
            e.tipo.as_str(),
            e.folio,
            e.tramite_id.0,
            e.predio_id.0,
            e.pdf_llave,
            e.pdf_sha256,
            e.carga,
            e.firma,
            e.llave_id,
            e.firmado_por.0,
            e.emitido_en,
            e.vigente_hasta
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        match &e.valuacion {
            Some(v) => {
                sqlx::query!(
                    "INSERT INTO tramites.cedula_catastral
                     (codigo_verificacion, folio, tramite_id, predio_id, clave_catastral, tipo_valor, valor_terreno,
                      valor_construcciones, datos_formato, pdf_storage_key, pdf_sha256, firmada_por, fecha_emision,
                      fecha_vencimiento, documento_emitido_id)
                 VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15)",
                    e.uuid,
                    e.folio,
                    e.tramite_id.0,
                    e.predio_id.0,
                    e.clave,
                    if v.provisional { "provisional" } else { "catastral" },
                    v.terreno.como_decimal(),
                    v.construcciones.como_decimal(),
                    e.datos,
                    e.pdf_llave,
                    e.pdf_sha256,
                    e.firmado_por.0,
                    e.emitido_en,
                    e.vigente_hasta,
                    documento
                )
                .execute(self.c())
                .await
            }
            None => {
                sqlx::query!(
                    "INSERT INTO tramites.constancia_no_adeudo
                     (codigo_verificacion, folio, tramite_id, predio_id, periodos_verificados, pdf_storage_key,
                      pdf_sha256, fecha_emision, fecha_vencimiento, documento_emitido_id)
                 VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)",
                    e.uuid,
                    e.folio,
                    e.tramite_id.0,
                    e.predio_id.0,
                    e.datos,
                    e.pdf_llave,
                    e.pdf_sha256,
                    e.emitido_en,
                    e.vigente_hasta,
                    documento
                )
                .execute(self.c())
                .await
            }
        }
        .map_err(infra)?;
        Ok(true)
    }
}
