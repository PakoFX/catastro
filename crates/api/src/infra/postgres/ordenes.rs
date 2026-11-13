//! `RepoOrdenes` sobre la transacción: órdenes de trabajo, borradores y alta del predio.

use catastro_core::compartido::{PredioId, TramiteId, UsuarioId};
use catastro_core::ordenes::{
    DetalleOt, EstadoOt, OrdenTrabajo, RepoOrdenes, ResumenOt, UbicacionClave, ValidacionTrazo,
};
use catastro_core::puertos::ResultadoInfra;
use catastro_core::tramites::TipoTramite;
use rust_decimal::Decimal;

use super::{PgTx, infra};
use crate::infra::postgres::tramites::enumerado;

/// Geometría de entrada: GeoJSON en WGS84, siempre MultiPolygon.
const GEOM: &str = "ST_Multi(ST_SetSRID(ST_GeomFromGeoJSON($1), 4326))";

impl RepoOrdenes for PgTx {
    async fn crear_predio_en_tramite(
        &mut self,
        tipo_predio: &str,
        superficie_m2: Decimal,
        colonia: Option<i64>,
        domicilio: &str,
    ) -> ResultadoInfra<PredioId> {
        // `solicitado_por` sale de app.usuario_id (default): la política predio_alta_ver lo deja ver.
        sqlx::query_scalar!(
            "INSERT INTO cartografia.predio (tipo_predio, superficie_m2, colonia_id, domicilio_declarado)
             VALUES ($1::text::catalogo.tipo_predio, $2, $3, $4) RETURNING predio_id",
            tipo_predio,
            superficie_m2,
            colonia,
            domicilio
        )
        .fetch_one(self.c())
        .await
        .map(PredioId)
        .map_err(infra)
    }

    async fn abrir_ot(&mut self, tramite: TramiteId, tipo: TipoTramite, abierta_por: UsuarioId) -> ResultadoInfra<i64> {
        let id = sqlx::query_scalar!(
            "INSERT INTO tramites.orden_trabajo (tramite_id, tipo, abierta_por)
             VALUES ($1, $2::text::catalogo.movimiento, $3) RETURNING ot_id",
            tramite.0,
            tipo.as_str(),
            abierta_por.0
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        sqlx::query!(
            "INSERT INTO tramites.ot_predio (ot_id, predio_id)
             SELECT $1, predio_id FROM tramites.tramite_predio WHERE tramite_id = $2",
            id,
            tramite.0
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(id)
    }

    async fn listar_ot(&mut self, estados: &[EstadoOt]) -> ResultadoInfra<Vec<ResumenOt>> {
        let estados: Vec<&str> = estados.iter().map(|e| e.as_str()).collect();
        sqlx::query!(
            r#"SELECT o.ot_id, o.estado::text AS "estado!", o.tipo::text AS "tipo!", t.folio,
                      coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS "titular!",
                      c.nombre AS "colonia?", o.fecha_apertura,
                      nullif(concat_ws(' ', ep.nombres, ep.apellido_paterno), '') AS editor
                 FROM tramites.orden_trabajo o
                 JOIN tramites.tramite t USING (tramite_id)
                 JOIN padron.persona pe ON pe.persona_id = t.titular_id
                 LEFT JOIN LATERAL (SELECT predio_id FROM tramites.ot_predio WHERE ot_id = o.ot_id
                                     ORDER BY predio_id LIMIT 1) op ON true
                 LEFT JOIN cartografia.predio p ON p.predio_id = op.predio_id
                 LEFT JOIN cartografia.colonia c ON c.colonia_id = p.colonia_id
                 LEFT JOIN seguridad.usuario eu ON eu.usuario_id = o.editor_id
                 LEFT JOIN padron.persona ep ON ep.persona_id = eu.persona_id
                WHERE o.estado::text = ANY($1)
                ORDER BY o.fecha_apertura"#,
            &estados as &[&str]
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(|r| {
            Ok(ResumenOt {
                id: r.ot_id,
                estado: enumerado(&r.estado)?,
                tipo: r.tipo,
                tramite_folio: r.folio,
                titular: r.titular,
                colonia: r.colonia,
                abierta_en: r.fecha_apertura,
                editor: r.editor,
            })
        })
        .collect()
    }

    async fn detalle_ot(&mut self, id: i64) -> ResultadoInfra<Option<DetalleOt>> {
        let Some(r) = sqlx::query!(
            r#"SELECT o.ot_id, o.estado::text AS "estado!", o.tipo::text AS "tipo!", t.folio, t.tipo::text AS "tipo_tramite!",
                      coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS "titular!",
                      c.nombre AS "colonia?", o.fecha_apertura, o.abierta_por, o.editor_id, o.observaciones,
                      nullif(concat_ws(' ', ep.nombres, ep.apellido_paterno), '') AS editor,
                      p.predio_id AS "predio_id!", p.uuid_publico AS "predio_uuid!", p.superficie_m2 AS "superficie!",
                      p.domicilio_declarado, p.clave_catastral::text AS clave,
                      ST_XMin(c.geom::box2d) AS "x0?", ST_YMin(c.geom::box2d) AS "y0?",
                      ST_XMax(c.geom::box2d) AS "x1?", ST_YMax(c.geom::box2d) AS "y1?",
                      ST_AsGeoJSON(op.geom_borrador)::jsonb AS borrador
                 FROM tramites.orden_trabajo o
                 JOIN tramites.tramite t USING (tramite_id)
                 JOIN padron.persona pe ON pe.persona_id = t.titular_id
                 JOIN LATERAL (SELECT predio_id, geom_borrador FROM tramites.ot_predio WHERE ot_id = o.ot_id
                                ORDER BY predio_id LIMIT 1) op ON true
                 JOIN cartografia.predio p ON p.predio_id = op.predio_id
                 LEFT JOIN cartografia.colonia c ON c.colonia_id = p.colonia_id
                 LEFT JOIN seguridad.usuario eu ON eu.usuario_id = o.editor_id
                 LEFT JOIN padron.persona ep ON ep.persona_id = eu.persona_id
                WHERE o.ot_id = $1"#,
            id
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        else {
            return Ok(None);
        };
        let caja = match (r.x0, r.y0, r.x1, r.y1) {
            (Some(a), Some(b), Some(c), Some(d)) => Some([a, b, c, d]),
            _ => None,
        };
        Ok(Some(DetalleOt {
            resumen: ResumenOt {
                id: r.ot_id,
                estado: enumerado(&r.estado)?,
                tipo: r.tipo,
                tramite_folio: r.folio,
                titular: r.titular,
                colonia: r.colonia,
                abierta_en: r.fecha_apertura,
                editor: r.editor,
            },
            tipo_tramite: enumerado(&r.tipo_tramite)?,
            abierta_por: UsuarioId(r.abierta_por),
            editor_id: r.editor_id.map(UsuarioId),
            observaciones: r.observaciones,
            predio_id: PredioId(r.predio_id),
            predio_uuid: r.predio_uuid,
            superficie_escritura: r.superficie,
            domicilio: r.domicilio_declarado,
            caja_colonia: caja,
            borrador: r.borrador,
            clave: r.clave,
        }))
    }

    async fn ot_para_actualizar(&mut self, id: i64) -> ResultadoInfra<Option<OrdenTrabajo>> {
        sqlx::query!(
            r#"SELECT ot_id, tramite_id, estado::text AS "estado!", abierta_por, editor_id, autorizada_por, observaciones
                 FROM tramites.orden_trabajo WHERE ot_id = $1 FOR UPDATE"#,
            id
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .map(|r| {
            Ok(OrdenTrabajo {
                id: r.ot_id,
                tramite_id: TramiteId(r.tramite_id),
                estado: enumerado(&r.estado)?,
                abierta_por: UsuarioId(r.abierta_por),
                editor_id: r.editor_id.map(UsuarioId),
                autorizada_por: r.autorizada_por.map(UsuarioId),
                observaciones: r.observaciones,
            })
        })
        .transpose()
    }

    async fn guardar_ot(&mut self, ot: &OrdenTrabajo) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE tramites.orden_trabajo
                SET estado = $2::text::catalogo.estado_ot, editor_id = $3, autorizada_por = $4, observaciones = $5,
                    fecha_cierre = CASE WHEN $2 IN ('cerrada', 'cancelada') THEN now() END
              WHERE ot_id = $1",
            ot.id,
            ot.estado.as_str(),
            ot.editor_id.map(|u| u.0),
            ot.autorizada_por.map(|u| u.0),
            ot.observaciones
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn validar_trazo(&mut self, predio: PredioId, geojson: &str) -> ResultadoInfra<ValidacionTrazo> {
        let valida: bool = sqlx::query_scalar(&format!("SELECT ST_IsValid({GEOM})"))
            .bind(geojson)
            .fetch_one(self.c())
            .await
            .map_err(infra)?;
        if !valida {
            return Ok(ValidacionTrazo {
                valida,
                area_m2: Decimal::ZERO,
                dentro_municipio: false,
                manzana: None,
                traslape: None,
            });
        }
        let (area_m2, dentro_municipio, manzana, traslape): (Decimal, bool, Option<String>, Option<String>) =
            sqlx::query_as(&format!(
                "SELECT area_m2, dentro_municipio, manzana, traslape FROM cartografia.validar_trazo({GEOM}, $2)"
            ))
            .bind(geojson)
            .bind(predio.0)
            .fetch_one(self.c())
            .await
            .map_err(infra)?;
        Ok(ValidacionTrazo {
            valida,
            area_m2,
            dentro_municipio,
            manzana,
            traslape,
        })
    }

    async fn guardar_borrador(&mut self, ot: i64, predio: PredioId, geojson: Option<&str>) -> ResultadoInfra<()> {
        sqlx::query(&format!(
            "UPDATE tramites.ot_predio SET geom_borrador = CASE WHEN $1::text IS NULL THEN NULL ELSE {GEOM} END
              WHERE ot_id = $2 AND predio_id = $3"
        ))
        .bind(geojson)
        .bind(ot)
        .bind(predio.0)
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn ubicacion_borrador(&mut self, ot: i64, predio: PredioId) -> ResultadoInfra<Option<UbicacionClave>> {
        Ok(sqlx::query!(
            r#"SELECT z.manzana_id, r.zona::text AS "zona!", r.numero::text AS "region!", z.numero::text AS "manzana!",
                      lpad((coalesce(max(p.lote::int), 0) + 1)::text, 3, '0') AS "lote!"
                 FROM tramites.ot_predio op
                 JOIN cartografia.manzana z
                   ON z.geom && op.geom_borrador
                  AND ST_CoveredBy(op.geom_borrador, ST_Buffer(z.geom::geography, 0.5)::geometry)
                 JOIN cartografia.region r USING (region_id)
                 LEFT JOIN cartografia.predio p ON p.manzana_id = z.manzana_id AND p.lote ~ '^\d{3}$'
                WHERE op.ot_id = $1 AND op.predio_id = $2
                GROUP BY z.manzana_id, r.zona, r.numero, z.numero
                LIMIT 1"#,
            ot,
            predio.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .map(|r| UbicacionClave {
            manzana_id: r.manzana_id,
            zona: r.zona,
            region: r.region,
            manzana: r.manzana,
            lote: r.lote,
        }))
    }

    async fn aplicar_alta(
        &mut self,
        ot: i64,
        tramite: TramiteId,
        predio: PredioId,
        u: &UbicacionClave,
        digito: char,
    ) -> ResultadoInfra<Result<(), String>> {
        // El historial de geometría (fn_predio_geom_hist) toma la OT de aquí.
        sqlx::query!("SELECT set_config('app.ot_id', $1, true)", ot.to_string())
            .fetch_one(self.c())
            .await
            .map_err(infra)?;
        // ponytail: localidad 0001 (cabecera); `cartografia.localidad` aún no tiene geometría.
        let r = sqlx::query!(
            "UPDATE cartografia.predio p
                SET geom = op.geom_borrador, manzana_id = $3, zona = $4, localidad = '0001', region = $5,
                    manzana = $6, lote = $7, digito_verificador = $8, estado = 'activo', fecha_alta = current_date,
                    colonia_id = coalesce((SELECT c.colonia_id FROM cartografia.colonia c
                                            WHERE ST_Covers(c.geom, ST_PointOnSurface(op.geom_borrador)) LIMIT 1),
                                          p.colonia_id),
                    tramo_frente_id = (SELECT t.tramo_id FROM cartografia.tramo_calle t
                                        ORDER BY t.geom <-> ST_PointOnSurface(op.geom_borrador) LIMIT 1)
               FROM tramites.ot_predio op
              WHERE op.ot_id = $1 AND op.predio_id = p.predio_id AND p.predio_id = $2",
            ot,
            predio.0,
            u.manzana_id,
            u.zona,
            u.region,
            u.manzana,
            u.lote,
            digito.to_string()
        )
        .execute(self.c())
        .await;
        if let Err(sqlx::Error::Database(e)) = &r {
            let codigo = e.code().unwrap_or_default();
            if codigo.starts_with("P000") {
                return Ok(Err(e.message().to_owned()));
            }
            if codigo == "23505" {
                return Ok(Err(
                    "Otro predio tomó esa clave mientras tanto; vuelve a autorizar".into()
                ));
            }
        }
        r.map_err(infra)?;
        sqlx::query!(
            "INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje, tramite_id)
             SELECT titular_id, $1, 'propietario', 100, tramite_id FROM tramites.tramite WHERE tramite_id = $2",
            predio.0,
            tramite.0
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        sqlx::query!(
            "INSERT INTO tramites.ficha_catastral (predio_id, tramite_id, movimiento, causa)
             SELECT $1, $2, 'alta', 'Alta de predio por el trámite ' || folio FROM tramites.tramite WHERE tramite_id = $2",
            predio.0,
            tramite.0
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(Ok(()))
    }
}
