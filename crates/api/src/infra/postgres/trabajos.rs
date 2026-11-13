//! `RepoTrabajos` sobre la transacción. Se lee de `auditoria.v_trabajo`
//! (estado derivado, sin payload); se escribe en `auditoria.cola_trabajo`.

use catastro_core::Pagina;
use catastro_core::compartido::{TrabajoId, UsuarioId};
use catastro_core::puertos::{ErrorInfra, ResultadoInfra};
use catastro_core::trabajos::{AccionTrabajo, EstadoTrabajo, FiltroTrabajos, RepoTrabajos, ResumenTrabajo};

use super::{PgTx, infra};

impl RepoTrabajos for PgTx {
    async fn listar_trabajos(
        &mut self,
        filtro: &FiltroTrabajos,
        pagina: Pagina,
    ) -> ResultadoInfra<(Vec<ResumenTrabajo>, i64)> {
        let estado = filtro.estado.map(EstadoTrabajo::as_str);
        let filas = sqlx::query!(
            r#"SELECT trabajo_id AS "trabajo_id!", tipo AS "tipo!", estado AS "estado!",
                      intentos AS "intentos!", max_intentos AS "max_intentos!", ejecutar_en AS "ejecutar_en!",
                      terminado_en, ultimo_error, descartado_en, motivo_descarte,
                      count(*) OVER () AS "total!"
                 FROM auditoria.v_trabajo
                WHERE ($1::text IS NULL OR estado = $1) AND ($2::text IS NULL OR tipo = $2)
                ORDER BY trabajo_id DESC
                LIMIT $3 OFFSET $4"#,
            estado,
            filtro.tipo,
            pagina.limite(),
            pagina.desplazamiento(),
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        let total = match filas.first() {
            Some(f) => f.total,
            // Página fuera de rango: el total se cuenta aparte para que la web pinte el paginador.
            None => sqlx::query_scalar!(
                r#"SELECT count(*) AS "n!" FROM auditoria.v_trabajo
                    WHERE ($1::text IS NULL OR estado = $1) AND ($2::text IS NULL OR tipo = $2)"#,
                estado,
                filtro.tipo,
            )
            .fetch_one(self.c())
            .await
            .map_err(infra)?,
        };
        let elementos = filas
            .into_iter()
            .map(|f| {
                Ok(ResumenTrabajo {
                    id: TrabajoId(f.trabajo_id),
                    tipo: f.tipo,
                    estado: f.estado.parse().map_err(ErrorInfra::de)?,
                    intentos: f.intentos,
                    max_intentos: f.max_intentos,
                    ejecutar_en: f.ejecutar_en,
                    terminado_en: f.terminado_en,
                    ultimo_error: f.ultimo_error,
                    descartado_en: f.descartado_en,
                    motivo_descarte: f.motivo_descarte,
                })
            })
            .collect::<ResultadoInfra<_>>()?;
        Ok((elementos, total))
    }

    async fn contar_trabajos(&mut self) -> ResultadoInfra<Vec<(EstadoTrabajo, i64)>> {
        sqlx::query!(r#"SELECT estado AS "estado!", count(*) AS "n!" FROM auditoria.v_trabajo GROUP BY estado"#)
            .fetch_all(self.c())
            .await
            .map_err(infra)?
            .into_iter()
            .map(|f| Ok((f.estado.parse().map_err(ErrorInfra::de)?, f.n)))
            .collect()
    }

    async fn trabajo_para_actualizar(&mut self, id: TrabajoId) -> ResultadoInfra<Option<EstadoTrabajo>> {
        // FOR UPDATE sobre la tabla (la vista no se bloquea); NOWAIT no: el worker suelta rápido.
        let estado = sqlx::query_scalar!(
            r#"SELECT v.estado AS "estado!" FROM auditoria.v_trabajo v
                WHERE v.trabajo_id = (SELECT trabajo_id FROM auditoria.cola_trabajo WHERE trabajo_id = $1 FOR UPDATE)"#,
            id.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?;
        estado.map(|e| e.parse().map_err(ErrorInfra::de)).transpose()
    }

    async fn aplicar_trabajo(&mut self, id: TrabajoId, accion: &AccionTrabajo, por: UsuarioId) -> ResultadoInfra<()> {
        match accion {
            AccionTrabajo::Reintentar => sqlx::query!(
                "UPDATE auditoria.cola_trabajo
                    SET intentos = 0, ejecutar_en = now(), bloqueado_hasta = NULL
                  WHERE trabajo_id = $1",
                id.0
            )
            .execute(self.c())
            .await
            .map_err(infra)?,
            AccionTrabajo::Descartar { motivo } => sqlx::query!(
                "UPDATE auditoria.cola_trabajo
                    SET terminado_en = now(), descartado_en = now(), descartado_por = $2,
                        motivo_descarte = $3, bloqueado_hasta = NULL
                  WHERE trabajo_id = $1",
                id.0,
                por.0,
                motivo.trim()
            )
            .execute(self.c())
            .await
            .map_err(infra)?,
        };
        Ok(())
    }
}
