//! `RepoTramites` sobre la transacción. RLS (0010) decide qué trámites ve cada
//! quien: el solicitante los suyos, ventanilla y dirección todos.

use std::collections::HashSet;

use catastro_core::administracion::Pagina;
use catastro_core::compartido::{PersonaId, PredioId, TramiteId, UsuarioId};
use catastro_core::documentos::RepoDocumentos;
use catastro_core::puertos::{ColaTrabajo, ErrorInfra, ResultadoInfra, Trabajo};
use catastro_core::tramites::{
    CambioEstado, DetalleTramite, EstadoTramite, EventoHistorial, FiltroTramites, NuevoTramite, PredioParaTramite,
    RepoTramites, ResumenTramite, TipoTramite, Tramite,
};
use chrono::{DateTime, NaiveDate, Utc};
use uuid::Uuid;

use super::{PgTx, infra};

pub(crate) fn enumerado<T: std::str::FromStr<Err = catastro_core::ErrorValor>>(s: &str) -> ResultadoInfra<T> {
    s.parse().map_err(ErrorInfra::de)
}

struct FilaResumen {
    folio: String,
    tipo: String,
    estado: String,
    fecha_solicitud: DateTime<Utc>,
    fecha_limite: NaiveDate,
    titular: String,
    predio_uuid: Option<Uuid>,
    clave: Option<String>,
    direccion: Option<String>,
}

impl TryFrom<FilaResumen> for ResumenTramite {
    type Error = ErrorInfra;
    fn try_from(f: FilaResumen) -> ResultadoInfra<Self> {
        Ok(ResumenTramite {
            folio: f.folio,
            tipo: enumerado(&f.tipo)?,
            estado: enumerado(&f.estado)?,
            fecha_solicitud: f.fecha_solicitud,
            fecha_limite: f.fecha_limite,
            titular: f.titular,
            predio_uuid: f.predio_uuid,
            clave: f.clave,
            direccion: f.direccion.filter(|d| !d.is_empty()),
        })
    }
}

impl RepoTramites for PgTx {
    async fn crear(&mut self, n: &NuevoTramite) -> ResultadoInfra<(TramiteId, String)> {
        let t = sqlx::query!(
            "INSERT INTO tramites.tramite (tipo, solicitante_id, titular_id, fecha_limite)
             VALUES ($1::text::catalogo.tipo_tramite, $2, $3, $4)
             RETURNING tramite_id, folio",
            n.tipo.as_str(),
            n.solicitante_id.0,
            n.titular_id.0,
            n.fecha_limite
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        let predios: Vec<i64> = n.predios.iter().map(|p| p.0).collect();
        sqlx::query!(
            "INSERT INTO tramites.tramite_predio (tramite_id, predio_id) SELECT $1, unnest($2::bigint[])",
            t.tramite_id,
            &predios
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        sqlx::query!(
            "INSERT INTO tramites.tramite_evento (tramite_id, a_estado, usuario_id) VALUES ($1, 'recibido', $2)",
            t.tramite_id,
            n.solicitante_id.0
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        let id = TramiteId(t.tramite_id);
        self.encolar(
            &Trabajo::AvisarTramite {
                tramite_id: id,
                estado: EstadoTramite::Recibido,
            },
            None,
        )
        .await?;
        Ok((id, t.folio))
    }

    async fn para_actualizar(&mut self, folio: &str) -> ResultadoInfra<Option<Tramite>> {
        let Some(f) = sqlx::query!(
            r#"SELECT tramite_id, folio, tipo::text AS "tipo!", estado::text AS "estado!", solicitante_id, titular_id,
                      atendido_por, autorizado_por, fecha_limite, version
                 FROM tramites.tramite WHERE folio = $1 FOR UPDATE"#,
            folio
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        else {
            return Ok(None);
        };
        Ok(Some(Tramite {
            id: TramiteId(f.tramite_id),
            folio: f.folio,
            tipo: enumerado(&f.tipo)?,
            estado: enumerado(&f.estado)?,
            solicitante_id: UsuarioId(f.solicitante_id),
            titular_id: PersonaId(f.titular_id),
            atendido_por: f.atendido_por.map(UsuarioId),
            autorizado_por: f.autorizado_por.map(UsuarioId),
            fecha_limite: f.fecha_limite,
            version: f.version,
        }))
    }

    async fn exento(&mut self, tramite: TramiteId) -> ResultadoInfra<bool> {
        sqlx::query_scalar!(
            r#"SELECT coalesce(bool_and(p.exento), false) AS "exento!"
                 FROM tramites.tramite_predio tp JOIN cartografia.predio p USING (predio_id)
                WHERE tp.tramite_id = $1"#,
            tramite.0
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)
    }

    async fn guardar_estado(&mut self, t: &Tramite, c: &CambioEstado) -> ResultadoInfra<bool> {
        let hecho = sqlx::query!(
            "UPDATE tramites.tramite
                SET estado = $2::text::catalogo.estado_tramite, atendido_por = $3, autorizado_por = $4, version = version + 1
              WHERE tramite_id = $1 AND version = $5",
            t.id.0,
            c.a.as_str(),
            t.atendido_por.map(|u| u.0),
            t.autorizado_por.map(|u| u.0),
            t.version
        )
        .execute(self.c())
        .await
        .map_err(infra)?
        .rows_affected()
            == 1;
        if hecho {
            sqlx::query!(
                "INSERT INTO tramites.tramite_evento (tramite_id, de_estado, a_estado, usuario_id, motivo)
                 VALUES ($1, $2::text::catalogo.estado_tramite, $3::text::catalogo.estado_tramite, $4, $5)",
                t.id.0,
                c.de.as_str(),
                c.a.as_str(),
                c.usuario_id.map(|u| u.0),
                c.motivo
            )
            .execute(self.c())
            .await
            .map_err(infra)?;
            // Lo que el solicitante hizo él mismo (cancelar, corregir) no se le avisa.
            if c.a.avisable() && c.usuario_id != Some(t.solicitante_id) {
                self.encolar(
                    &Trabajo::AvisarTramite {
                        tramite_id: t.id,
                        estado: c.a,
                    },
                    None,
                )
                .await?;
            }
        }
        Ok(hecho)
    }

    async fn dias_inhabiles(&mut self, desde: NaiveDate, hasta: NaiveDate) -> ResultadoInfra<HashSet<NaiveDate>> {
        Ok(sqlx::query_scalar!(
            "SELECT fecha FROM catalogo.dia_inhabil WHERE fecha BETWEEN $1 AND $2",
            desde,
            hasta
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .collect())
    }

    async fn predio_para_tramite(&mut self, uuid: Uuid) -> ResultadoInfra<Option<PredioParaTramite>> {
        Ok(sqlx::query!(
            r#"SELECT predio_id AS "predio_id!", titular_id AS "titular_id!"
                 FROM cartografia.v_predio_ficha
                WHERE uuid_publico = $1 AND estado <> 'baja' AND titular_id IS NOT NULL"#,
            uuid
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .map(|f| PredioParaTramite {
            predio_id: PredioId(f.predio_id),
            titular_id: PersonaId(f.titular_id),
        }))
    }

    async fn abierto(&mut self, predio: PredioId, tipo: TipoTramite) -> ResultadoInfra<Option<String>> {
        // ponytail: RLS limita a los trámites que el actor ve; el de un copropietario no choca. Basta para cédula/no adeudo.
        sqlx::query_scalar!(
            "SELECT t.folio FROM tramites.tramite t
               JOIN tramites.tramite_predio tp USING (tramite_id)
              WHERE tp.predio_id = $1 AND t.tipo = $2::text::catalogo.tipo_tramite
                AND t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado')
              LIMIT 1",
            predio.0,
            tipo.as_str()
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)
    }

    async fn listar(&mut self, f: &FiltroTramites) -> ResultadoInfra<Pagina<ResumenTramite>> {
        let estado = f.estado.map(|e| e.as_str());
        let tipo = f.tipo.map(|t| t.as_str());
        let total = sqlx::query_scalar!(
            r#"SELECT count(*) AS "n!" FROM tramites.tramite t
                WHERE ($1::text IS NULL OR t.estado::text = $1) AND ($2::text IS NULL OR t.tipo::text = $2)
                  AND (NOT $3 OR t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado'))"#,
            estado,
            tipo,
            f.abiertos
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        let elementos = sqlx::query_as!(
            FilaResumen,
            r#"SELECT t.folio, t.tipo::text AS "tipo!", t.estado::text AS "estado!", t.fecha_solicitud, t.fecha_limite,
                      coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS "titular!",
                      pf.uuid_publico AS "predio_uuid?", pf.clave_catastral::text AS clave,
                      concat_ws(' ', pf.calle_frente, pf.numero_postal) AS direccion
                 FROM tramites.tramite t
                 JOIN padron.persona pe ON pe.persona_id = t.titular_id
                 LEFT JOIN LATERAL (SELECT predio_id FROM tramites.tramite_predio
                                     WHERE tramite_id = t.tramite_id ORDER BY predio_id LIMIT 1) tp ON true
                 LEFT JOIN cartografia.v_predio_ficha pf ON pf.predio_id = tp.predio_id
                WHERE ($1::text IS NULL OR t.estado::text = $1) AND ($2::text IS NULL OR t.tipo::text = $2)
                  AND (NOT $3 OR t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado'))
                ORDER BY t.fecha_solicitud DESC, t.tramite_id DESC
                LIMIT $4 OFFSET $5"#,
            estado,
            tipo,
            f.abiertos,
            f.paginacion.limite(),
            f.paginacion.desplazamiento()
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(ResumenTramite::try_from)
        .collect::<ResultadoInfra<_>>()?;
        Ok(Pagina { elementos, total })
    }

    async fn detalle(&mut self, folio: &str) -> ResultadoInfra<Option<DetalleTramite>> {
        let Some(f) = sqlx::query!(
            r#"SELECT t.tramite_id, t.folio, t.tipo::text AS "tipo!", t.estado::text AS "estado!", t.fecha_solicitud,
                      t.fecha_limite, t.observaciones, pe.tipo_persona::text AS "tipo_persona!",
                      coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS "titular!",
                      pf.uuid_publico AS "predio_uuid?", pf.clave_catastral::text AS clave,
                      concat_ws(' ', pf.calle_frente, pf.numero_postal) AS direccion
                 FROM tramites.tramite t
                 JOIN padron.persona pe ON pe.persona_id = t.titular_id
                 LEFT JOIN LATERAL (SELECT predio_id FROM tramites.tramite_predio
                                     WHERE tramite_id = t.tramite_id ORDER BY predio_id LIMIT 1) tp ON true
                 LEFT JOIN cartografia.v_predio_ficha pf ON pf.predio_id = tp.predio_id
                WHERE t.folio = $1"#,
            folio
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        else {
            return Ok(None);
        };
        let eventos = sqlx::query!(
            r#"SELECT de_estado::text AS de, a_estado::text AS "a!", motivo, creado_en
                 FROM tramites.tramite_evento WHERE tramite_id = $1 ORDER BY evento_id"#,
            f.tramite_id
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(|e| {
            Ok(EventoHistorial {
                de: e.de.as_deref().map(enumerado).transpose()?,
                a: enumerado(&e.a)?,
                motivo: e.motivo,
                creado_en: e.creado_en,
            })
        })
        .collect::<ResultadoInfra<_>>()?;
        let (requisitos, documentos) = RepoDocumentos::expediente(self, folio).await?;
        Ok(Some(DetalleTramite {
            resumen: ResumenTramite::try_from(FilaResumen {
                folio: f.folio,
                tipo: f.tipo,
                estado: f.estado,
                fecha_solicitud: f.fecha_solicitud,
                fecha_limite: f.fecha_limite,
                titular: f.titular,
                predio_uuid: f.predio_uuid,
                clave: f.clave,
                direccion: f.direccion,
            })?,
            observaciones: f.observaciones,
            eventos,
            requisitos,
            documentos,
        }))
    }
}
