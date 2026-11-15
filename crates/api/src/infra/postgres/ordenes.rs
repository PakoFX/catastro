//! `RepoOrdenes` sobre la transacción: órdenes de trabajo, borradores y alta del predio.

use catastro_core::compartido::{PersonaId, PredioId, TramiteId, UsuarioId};
use catastro_core::estadisticas::TipoZona;
use catastro_core::ordenes::{
    Anillo, Aplicado, CambioZona, DetalleOt, EstadoOt, OrdenTrabajo, PredioOt, PredioZona, RepoOrdenes, ResumenOt,
    UbicacionClave, ValidacionTrazo,
};
use catastro_core::propiedad::RepoPropiedad;
use catastro_core::puertos::ResultadoInfra;
use catastro_core::tramites::TipoTramite;
use rust_decimal::Decimal;

use super::{PgTx, infra};
use crate::infra::postgres::tramites::enumerado;

/// Geometría de entrada: un Polygon GeoJSON en WGS84.
const GEOM: &str = "ST_SetSRID(ST_GeomFromGeoJSON($1), 4326)";

/// Anillos exteriores de un JSON `[[[lng, lat], …], …]` (con vértice de cierre) a `Anillo`s.
fn anillos(v: serde_json::Value) -> Vec<Anillo> {
    serde_json::from_value::<Vec<Anillo>>(v)
        .unwrap_or_default()
        .into_iter()
        .map(|mut a| {
            a.pop();
            a
        })
        .collect()
}

/// Los triggers de PostGIS (P0001..P0003) y la clave única dan un motivo para el Director.
fn rechazo<T>(r: Result<T, sqlx::Error>) -> Aplicado<T> {
    match r {
        Ok(v) => Ok(Ok(v)),
        Err(sqlx::Error::Database(e)) if e.code().is_some_and(|c| c.starts_with("P000")) => {
            Ok(Err(e.message().to_owned()))
        }
        Err(sqlx::Error::Database(e)) if e.code().as_deref() == Some("23505") => Ok(Err(
            "Otro predio tomó esa clave mientras tanto; vuelve a autorizar".into(),
        )),
        Err(e) => Err(infra(e)),
    }
}

impl PgTx {
    /// El historial de geometría (fn_predio_geom_hist) toma la OT de aquí.
    async fn marcar_ot(&mut self, ot: i64) -> ResultadoInfra<()> {
        sqlx::query!("SELECT set_config('app.ot_id', $1, true)", ot.to_string())
            .fetch_one(self.c())
            .await
            .map_err(infra)?;
        Ok(())
    }

    pub(super) async fn ficha(&mut self, predio: PredioId, tramite: TramiteId, causa: &str) -> ResultadoInfra<()> {
        sqlx::query!(
            "INSERT INTO tramites.ficha_catastral (predio_id, tramite_id, movimiento, causa)
             SELECT $1, $2, tipo::text::catalogo.movimiento, $3 FROM tramites.tramite WHERE tramite_id = $2",
            predio.0,
            tramite.0,
            causa
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }
}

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
            // Baja, cambio de propietario y de zona: nada que trazar; la OT llega directo al Director.
            "INSERT INTO tramites.orden_trabajo (tramite_id, tipo, abierta_por, estado)
             VALUES ($1, $2::text::catalogo.movimiento, $3,
                     CASE WHEN $2 IN ('baja', 'cambio_propietario', 'cambio_zona') THEN 'por_autorizar'
                          ELSE 'abierta' END::catalogo.estado_ot)
             RETURNING ot_id",
            tramite.0,
            tipo.as_str(),
            abierta_por.0
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        // Fusión: el lote menor conserva su clave (RF-MOV-03) y se propone la unión como borrador.
        sqlx::query!(
            "INSERT INTO tramites.ot_predio (ot_id, predio_id, rol)
             SELECT $1, tp.predio_id,
                    CASE WHEN $3 IN ('subdivision', 'baja', 'cambio_propietario', 'cambio_zona') THEN 'origen'
                         WHEN $3 = 'fusion' AND row_number() OVER (ORDER BY p.lote, p.predio_id) > 1 THEN 'origen'
                         ELSE 'resultado' END
               FROM tramites.tramite_predio tp JOIN cartografia.predio p USING (predio_id)
              WHERE tp.tramite_id = $2",
            id,
            tramite.0,
            tipo.as_str()
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        if tipo == TipoTramite::Fusion {
            sqlx::query!(
                "UPDATE tramites.ot_predio
                    SET lotes = ARRAY(SELECT (ST_Dump(u)).geom
                                        FROM (SELECT ST_Union(p.geom) AS u FROM tramites.ot_predio x
                                                JOIN cartografia.predio p USING (predio_id) WHERE x.ot_id = $1) s)
                  WHERE ot_id = $1 AND rol = 'resultado'",
                id
            )
            .execute(self.c())
            .await
            .map_err(infra)?;
        }
        Ok(id)
    }

    async fn listar_ot(&mut self, estados: &[EstadoOt]) -> ResultadoInfra<Vec<ResumenOt>> {
        let estados: Vec<&str> = estados.iter().map(|e| e.as_str()).collect();
        sqlx::query!(
            r#"SELECT o.ot_id, o.tramite_id, o.estado::text AS "estado!", o.tipo::text AS "tipo!", t.folio,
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
            r#"SELECT o.ot_id, o.tramite_id, o.estado::text AS "estado!", o.tipo::text AS "tipo!", t.folio, t.tipo::text AS "tipo_tramite!",
                      coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS "titular!",
                      c.nombre AS "colonia?", o.fecha_apertura, o.abierta_por, o.editor_id, o.observaciones,
                      nullif(concat_ws(' ', ep.nombres, ep.apellido_paterno), '') AS editor,
                      p.domicilio_declarado, o.tipo_zona::text AS zona_propuesta, o.motivo_zona,
                      coalesce(p.tipo_zona, r.tipo_zona)::text AS zona_actual,
                      ST_XMin(c.geom::box2d) AS "x0?", ST_YMin(c.geom::box2d) AS "y0?",
                      ST_XMax(c.geom::box2d) AS "x1?", ST_YMax(c.geom::box2d) AS "y1?"
                 FROM tramites.orden_trabajo o
                 JOIN tramites.tramite t USING (tramite_id)
                 JOIN padron.persona pe ON pe.persona_id = t.titular_id
                 LEFT JOIN LATERAL (SELECT predio_id FROM tramites.ot_predio WHERE ot_id = o.ot_id
                                     ORDER BY predio_id LIMIT 1) op ON true
                 LEFT JOIN cartografia.predio p ON p.predio_id = op.predio_id
                 LEFT JOIN cartografia.colonia c ON c.colonia_id = p.colonia_id
                 LEFT JOIN cartografia.manzana zz ON zz.manzana_id = p.manzana_id
                 LEFT JOIN cartografia.region r ON r.region_id = zz.region_id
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
        let predios = sqlx::query!(
            r#"SELECT op.predio_id, p.uuid_publico, op.rol, p.clave_catastral::text AS clave, p.estado::text AS "estado!",
                      coalesce(p.superficie_calc_m2, p.superficie_m2) AS "superficie!",
                      (SELECT coalesce(jsonb_agg(ST_AsGeoJSON(d.geom, 7)::jsonb -> 'coordinates' -> 0), '[]')
                         FROM ST_Dump(p.geom) d) AS "contorno!",
                      (SELECT coalesce(jsonb_agg(ST_AsGeoJSON(x, 7)::jsonb -> 'coordinates' -> 0 ORDER BY i), '[]')
                         FROM unnest(op.lotes) WITH ORDINALITY u(x, i)) AS "lotes!"
                 FROM tramites.ot_predio op JOIN cartografia.predio p USING (predio_id)
                WHERE op.ot_id = $1
                ORDER BY op.rol DESC, op.predio_id"#,
            id
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(|p| {
            Ok(PredioOt {
                predio_id: PredioId(p.predio_id),
                uuid: p.uuid_publico,
                rol: enumerado(&p.rol)?,
                clave: p.clave,
                estado: p.estado,
                superficie_m2: p.superficie,
                contorno: anillos(p.contorno),
                lotes: anillos(p.lotes),
            })
        })
        .collect::<ResultadoInfra<Vec<_>>>()?;
        let oposicion = self.oposicion(TramiteId(r.tramite_id)).await?;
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
            predios,
            domicilio: r.domicilio_declarado,
            caja_colonia: caja,
            oposicion,
            zona: match (r.zona_propuesta, r.motivo_zona) {
                (Some(z), Some(motivo)) => Some(CambioZona {
                    actual: r.zona_actual.as_deref().map(enumerado).transpose()?,
                    propuesta: enumerado(&z)?,
                    motivo,
                }),
                _ => None,
            },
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

    async fn motivo_no_movimiento(
        &mut self,
        tipo: TipoTramite,
        predios: &[PredioId],
    ) -> ResultadoInfra<Option<String>> {
        let ids: Vec<i64> = predios.iter().map(|p| p.0).collect();
        sqlx::query_scalar!("SELECT cartografia.motivo_no_movimiento($1, $2)", tipo.as_str(), &ids)
            .fetch_one(self.c())
            .await
            .map_err(infra)
    }

    async fn validar_trazo(&mut self, excluir: &[PredioId], geojson: &str) -> ResultadoInfra<ValidacionTrazo> {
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
        let ids: Vec<i64> = excluir.iter().map(|p| p.0).collect();
        let (area_m2, dentro_municipio, manzana, traslape): (Decimal, bool, Option<String>, Option<String>) =
            sqlx::query_as(&format!(
                "SELECT area_m2, dentro_municipio, manzana, traslape FROM cartografia.validar_trazo({GEOM}, $2)"
            ))
            .bind(geojson)
            .bind(&ids)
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

    async fn revisar_lotes(
        &mut self,
        origen: Option<PredioId>,
        lotes: &[String],
    ) -> ResultadoInfra<(bool, Option<bool>)> {
        let r = sqlx::query!(
            r#"WITH l AS (SELECT i, ST_SetSRID(ST_GeomFromGeoJSON(x), 4326) AS g
                            FROM unnest($1::text[]) WITH ORDINALITY u(x, i))
               SELECT EXISTS (SELECT 1 FROM l a JOIN l b ON a.i < b.i AND a.g && b.g
                               WHERE ST_Relate(a.g, b.g, '2********')) AS "encimados!",
                      (SELECT ST_CoveredBy(ST_Union(l.g), ST_Buffer(p.geom::geography, 0.5)::geometry)
                         FROM l, cartografia.predio p WHERE p.predio_id = $2 GROUP BY p.geom) AS dentro"#,
            lotes,
            origen.map(|p| p.0)
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        Ok((r.encimados, origen.and(r.dentro)))
    }

    async fn guardar_lotes(&mut self, ot: i64, predio: PredioId, lotes: &[String]) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE tramites.ot_predio
                SET lotes = ARRAY(SELECT ST_SetSRID(ST_GeomFromGeoJSON(x), 4326) FROM unnest($1::text[]) WITH ORDINALITY u(x, i) ORDER BY i)
              WHERE ot_id = $2 AND predio_id = $3",
            lotes,
            ot,
            predio.0
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn orden_espiral(&mut self, lotes: &[String]) -> ResultadoInfra<Vec<usize>> {
        // Azimut desde el centro de la manzana (UTM, horario desde el norte); el noroeste (315°) va primero.
        // ponytail: solo ordena los lotes nuevos entre sí; los ya numerados de la manzana no se renumeran.
        let orden: Vec<i64> = sqlx::query_scalar!(
            r#"SELECT l.i AS "i!"
                 FROM unnest($1::text[]) WITH ORDINALITY u(x, i)
                 CROSS JOIN LATERAL (SELECT u.i, ST_Transform(ST_SetSRID(ST_GeomFromGeoJSON(u.x), 4326), 32615) AS g) l
                 LEFT JOIN LATERAL (SELECT ST_Transform(z.geom, 32615) AS geom FROM cartografia.manzana z
                                     WHERE ST_Intersects(z.geom, ST_Transform(ST_PointOnSurface(l.g), 4326)) LIMIT 1) z ON true
                 CROSS JOIN LATERAL (SELECT degrees(ST_Azimuth(ST_Centroid(z.geom), ST_Centroid(l.g))) AS az) a
                ORDER BY CASE WHEN a.az >= 315 THEN a.az - 360 ELSE a.az END NULLS LAST, l.i"#,
            lotes
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        Ok(orden.into_iter().map(|i| i as usize - 1).collect())
    }

    async fn ubicacion(&mut self, geojson: &str) -> ResultadoInfra<Option<UbicacionClave>> {
        let r: Option<(i64, String, String, String, String)> = sqlx::query_as(&format!(
            r"SELECT z.manzana_id, r.zona::text, r.numero::text, z.numero::text,
                     lpad((coalesce(max(p.lote::int), 0) + 1)::text, 3, '0')
                FROM cartografia.manzana z
                JOIN cartografia.region r USING (region_id)
                LEFT JOIN cartografia.predio p ON p.manzana_id = z.manzana_id AND p.lote ~ '^\d{{3}}$'
               WHERE z.geom && {GEOM} AND ST_CoveredBy({GEOM}, ST_Buffer(z.geom::geography, 0.5)::geometry)
               GROUP BY z.manzana_id, r.zona, r.numero, z.numero
               LIMIT 1"
        ))
        .bind(geojson)
        .fetch_optional(self.c())
        .await
        .map_err(infra)?;
        Ok(r.map(|(manzana_id, zona, region, manzana, lote)| UbicacionClave {
            manzana_id,
            zona,
            region,
            manzana,
            lote,
        }))
    }

    async fn nuevo_lote(&mut self, ot: i64, madre: PredioId, geojson: &str) -> ResultadoInfra<PredioId> {
        let id: i64 = sqlx::query_scalar(&format!(
            "INSERT INTO cartografia.predio (tipo_predio, uso, estado_fisico, tipo_suelo, tipo_registro, superficie_m2, colonia_id)
             SELECT tipo_predio, uso, estado_fisico, tipo_suelo, tipo_registro,
                    round(ST_Area(ST_Transform({GEOM}, 32615))::numeric, 2), colonia_id
               FROM cartografia.predio WHERE predio_id = $2
             RETURNING predio_id"
        ))
        .bind(geojson)
        .bind(madre.0)
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        sqlx::query(&format!(
            "INSERT INTO tramites.ot_predio (ot_id, predio_id, rol, lotes) VALUES ($2, $3, 'resultado', ARRAY[{GEOM}])"
        ))
        .bind(geojson)
        .bind(ot)
        .bind(id)
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(PredioId(id))
    }

    async fn activar(
        &mut self,
        ot: i64,
        tramite: TramiteId,
        predio: PredioId,
        geojson: &str,
        u: &UbicacionClave,
        digito: char,
        copiar_de: Option<PredioId>,
        causa: &str,
    ) -> Aplicado {
        self.marcar_ot(ot).await?;
        // ponytail: localidad 0001 (cabecera); `cartografia.localidad` aún no tiene geometría.
        let r = sqlx::query(&format!(
            "UPDATE cartografia.predio p
                SET geom = ST_Multi({GEOM}), manzana_id = $3, zona = $4, localidad = '0001', region = $5,
                    manzana = $6, lote = $7, digito_verificador = $8, estado = 'activo', fecha_alta = current_date,
                    colonia_id = coalesce((SELECT c.colonia_id FROM cartografia.colonia c
                                            WHERE ST_Covers(c.geom, ST_PointOnSurface({GEOM})) LIMIT 1), p.colonia_id),
                    tramo_frente_id = (SELECT t.tramo_id FROM cartografia.tramo_calle t
                                        ORDER BY t.geom <-> ST_PointOnSurface({GEOM}) LIMIT 1)
              WHERE p.predio_id = $2"
        ))
        .bind(geojson)
        .bind(predio.0)
        .bind(u.manzana_id)
        .bind(&u.zona)
        .bind(&u.region)
        .bind(&u.manzana)
        .bind(&u.lote)
        .bind(digito.to_string())
        .execute(self.c())
        .await;
        if let Err(motivo) = rechazo(r)? {
            return Ok(Err(motivo));
        }
        match copiar_de {
            // Subdivisión: los propietarios de la madre al día de hoy (su vigencia cierra hoy).
            Some(madre) => {
                sqlx::query!(
                "INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje, tramite_id)
                 SELECT persona_id, $1, tipo_vinculo, porcentaje, $3 FROM padron.propietario_predio
                  WHERE predio_id = $2 AND vigencia @> current_date",
                predio.0,
                madre.0,
                tramite.0
            )
                .execute(self.c())
                .await
            }
            None => {
                sqlx::query!(
                "INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje, tramite_id)
                 SELECT titular_id, $1, 'propietario', 100, tramite_id FROM tramites.tramite WHERE tramite_id = $2",
                predio.0,
                tramite.0
            )
                .execute(self.c())
                .await
            }
        }
        .map_err(infra)?;
        self.ficha(predio, tramite, causa).await?;
        Ok(Ok(()))
    }

    async fn cambiar_geometria(
        &mut self,
        ot: i64,
        tramite: TramiteId,
        predio: PredioId,
        geojson: &str,
        causa: &str,
    ) -> Aplicado {
        self.marcar_ot(ot).await?;
        let r = sqlx::query(&format!(
            "UPDATE cartografia.predio SET geom = ST_Multi({GEOM}) WHERE predio_id = $2"
        ))
        .bind(geojson)
        .bind(predio.0)
        .execute(self.c())
        .await;
        if let Err(motivo) = rechazo(r)? {
            return Ok(Err(motivo));
        }
        self.ficha(predio, tramite, causa).await?;
        Ok(Ok(()))
    }

    async fn predio_para_zona(&mut self, clave: &str) -> ResultadoInfra<Option<PredioZona>> {
        sqlx::query!(
            r#"SELECT f.predio_id AS "predio_id!", f.titular_id, f.estado = 'activo' AS "activo!", f.tipo_zona::text AS zona,
                      EXISTS (SELECT 1 FROM tramites.tramite_predio tp JOIN tramites.tramite t USING (tramite_id)
                               WHERE tp.predio_id = f.predio_id
                                 AND t.tipo IN ('cambio_propietario', 'fusion', 'subdivision', 'baja', 'cambio_zona')
                                 AND t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado')) AS "en_curso!"
                 FROM cartografia.v_predio_ficha f WHERE f.clave_catastral = $1"#,
            clave
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .map(|r| {
            Ok(PredioZona {
                predio: PredioId(r.predio_id),
                titular: r.titular_id.map(PersonaId),
                activo: r.activo,
                zona: r.zona.as_deref().map(enumerado).transpose()?,
                en_curso: r.en_curso,
            })
        })
        .transpose()
    }

    async fn proponer_zona(&mut self, ot: i64, zona: TipoZona, motivo: &str) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE tramites.orden_trabajo SET tipo_zona = $2::text::catalogo.tipo_zona, motivo_zona = $3 WHERE ot_id = $1",
            ot,
            zona.as_str(),
            motivo
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn aplicar_zona(
        &mut self,
        tramite: TramiteId,
        predio: PredioId,
        zona: TipoZona,
        causa: &str,
    ) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE cartografia.predio SET tipo_zona = $2::text::catalogo.tipo_zona WHERE predio_id = $1",
            predio.0,
            zona.as_str()
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        self.ficha(predio, tramite, causa).await
    }

    async fn dar_de_baja(&mut self, tramite: TramiteId, predio: PredioId, causa: &str) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE cartografia.predio SET estado = 'baja' WHERE predio_id = $1",
            predio.0
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        // Nada se borra (RF-MOV-05): la propiedad vigente cierra hoy, inclusive.
        sqlx::query!(
            "UPDATE padron.propietario_predio SET vigencia = daterange(lower(vigencia), current_date, '[]')
              WHERE predio_id = $1 AND upper_inf(vigencia)",
            predio.0
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        self.ficha(predio, tramite, causa).await
    }
}
