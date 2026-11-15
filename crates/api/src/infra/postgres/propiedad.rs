//! `RepoPropiedad`: plazo de oposición, controversia y cambio de propietario (RF-MOV-02).
//! Lo que el comprador o el propietario no ven por RLS pasa por funciones de 0025.

use catastro_core::compartido::{PersonaId, PredioId, TramiteId, UsuarioId};
use catastro_core::predios::EstadoPredio;
use catastro_core::propiedad::{Oposicion, OposicionPendiente, Opuesta, PredioCompra, RepoPropiedad};
use catastro_core::puertos::ResultadoInfra;
use chrono::NaiveDate;

use super::tramites::enumerado;
use super::{PgTx, infra};

impl RepoPropiedad for PgTx {
    async fn predio_para_compra(&mut self, clave: &str) -> ResultadoInfra<PredioCompra> {
        let r = sqlx::query!(
            r#"SELECT predio_id AS "predio_id!", motivo FROM tramites.predio_para_compra($1)"#,
            clave
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?;
        Ok(match r {
            None => PredioCompra::NoExiste,
            Some(r) => match r.motivo {
                Some(m) => PredioCompra::NoSePuede(m),
                None => PredioCompra::Disponible(PredioId(r.predio_id)),
            },
        })
    }

    async fn abrir_oposicion(&mut self, tramite: TramiteId, plazo: NaiveDate) -> ResultadoInfra<()> {
        sqlx::query!(
            "INSERT INTO tramites.oposicion (tramite_id, plazo) VALUES ($1, $2)",
            tramite.0,
            plazo
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn oposicion(&mut self, tramite: TramiteId) -> ResultadoInfra<Option<Oposicion>> {
        sqlx::query!(
            r#"SELECT o.plazo, o.plazo < current_date AS "vencido!", o.motivo, o.opuesta_en, o.a_favor,
                      o.motivo_resolucion,
                      concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno, pe.razon_social) AS "por!"
                 FROM tramites.oposicion o
                 LEFT JOIN padron.persona pe ON pe.persona_id = o.persona_id
                WHERE o.tramite_id = $1"#,
            tramite.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .map(|o| {
            Ok(Oposicion {
                plazo: o.plazo,
                plazo_vencido: o.vencido,
                opuesta: match (o.motivo, o.opuesta_en) {
                    (Some(motivo), Some(en)) => Some(Opuesta { por: o.por, motivo, en }),
                    _ => None,
                },
                a_favor: o.a_favor.as_deref().map(enumerado).transpose()?,
                motivo_resolucion: o.motivo_resolucion,
            })
        })
        .transpose()
    }

    async fn oponerse(&mut self, folio: &str, motivo: &str) -> ResultadoInfra<Option<String>> {
        sqlx::query_scalar!("SELECT tramites.oponerse($1, $2)", folio, motivo)
            .fetch_one(self.c())
            .await
            .map_err(infra)
    }

    async fn oposiciones_pendientes(&mut self) -> ResultadoInfra<Vec<OposicionPendiente>> {
        Ok(sqlx::query!(
            r#"SELECT folio AS "folio!", clave AS "clave!", comprador AS "comprador!", plazo AS "plazo!", opuesta AS "opuesta!"
                 FROM tramites.oposiciones_pendientes()"#
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(|o| OposicionPendiente {
            folio: o.folio,
            clave: o.clave,
            comprador: o.comprador,
            plazo: o.plazo,
            opuesta: o.opuesta,
        })
        .collect())
    }

    async fn guardar_resolucion(
        &mut self,
        tramite: TramiteId,
        o: &Oposicion,
        usuario: UsuarioId,
    ) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE tramites.oposicion
                SET a_favor = $2, motivo_resolucion = $3, resuelta_por = $4, resuelta_en = now()
              WHERE tramite_id = $1 AND a_favor IS NULL",
            tramite.0,
            o.a_favor.map(|a| a.as_str()),
            o.motivo_resolucion,
            usuario.0
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn estado_predio(&mut self, predio: PredioId, estado: EstadoPredio) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE cartografia.predio SET estado = $2::text::catalogo.estado_predio WHERE predio_id = $1",
            predio.0,
            estado.as_str()
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn cambiar_propietario(
        &mut self,
        tramite: TramiteId,
        predio: PredioId,
        nuevo: PersonaId,
        causa: &str,
    ) -> ResultadoInfra<Result<(), String>> {
        let activo = sqlx::query_scalar!(
            r#"SELECT estado = 'activo' AS "activo!" FROM cartografia.predio WHERE predio_id = $1 FOR UPDATE"#,
            predio.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?;
        if activo != Some(true) {
            return Ok(Err("El predio ya no está activo".into()));
        }
        // Nada se borra: la propiedad vigente termina ayer y el comprador entra hoy, así la
        // suma de porcentajes nunca pasa de 100 (si entró hoy, su rango queda vacío pero el renglón sigue).
        sqlx::query!(
            "UPDATE padron.propietario_predio SET vigencia = daterange(lower(vigencia), current_date)
              WHERE predio_id = $1 AND upper_inf(vigencia)",
            predio.0
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        sqlx::query!(
            "INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje, tramite_id)
             VALUES ($1, $2, 'propietario', 100, $3)",
            nuevo.0,
            predio.0,
            tramite.0
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        self.ficha(predio, tramite, causa).await?;
        Ok(Ok(()))
    }
}
