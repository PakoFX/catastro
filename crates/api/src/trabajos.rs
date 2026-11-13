//! Worker de `auditoria.cola_trabajo` (outbox). Toma un trabajo en una
//! transacción corta, lo ejecuta SIN transacción abierta y registra el
//! resultado. Fallas: reintento con backoff exponencial hasta `max_intentos`.

use std::time::Duration;

use catastro_core::puertos::{Correos, Trabajo};
use sqlx::PgPool;

/// Tipos que este worker sabe ejecutar; los demás se quedan en la cola.
// ponytail: solo correo por ahora; cada módulo agrega su tipo aquí.
const TIPOS: &[&str] = &["enviar_correo"];

pub struct Worker<C> {
    pub pool: PgPool,
    pub correos: C,
}

impl<C: Correos> Worker<C> {
    /// Procesa un trabajo listo. `Ok(false)` si no había ninguno.
    pub async fn una_vez(&self) -> anyhow::Result<bool> {
        let tipos: Vec<String> = TIPOS.iter().map(|t| (*t).to_owned()).collect();
        // El candado dura 5 min: si el proceso muere a medio trabajo, otro lo retoma.
        let Some(t) = sqlx::query!(
            "UPDATE auditoria.cola_trabajo
                SET intentos = intentos + 1, bloqueado_hasta = now() + interval '5 minutes'
              WHERE trabajo_id = (
                    SELECT trabajo_id FROM auditoria.cola_trabajo
                     WHERE terminado_en IS NULL AND tipo = ANY($1) AND intentos < max_intentos
                       AND ejecutar_en <= now() AND (bloqueado_hasta IS NULL OR bloqueado_hasta < now())
                     ORDER BY ejecutar_en
                     LIMIT 1 FOR UPDATE SKIP LOCKED)
              RETURNING trabajo_id, payload, intentos",
            &tipos
        )
        .fetch_optional(&self.pool)
        .await?
        else {
            return Ok(false);
        };

        let resultado = match serde_json::from_value::<Trabajo>(t.payload) {
            Ok(Trabajo::EnviarCorreo(m)) => self.correos.enviar(&m).await.map_err(anyhow::Error::from),
            Ok(otro) => Err(anyhow::anyhow!("sin manejador para {otro:?}")),
            Err(e) => Err(e.into()),
        };

        match resultado {
            Ok(()) => {
                sqlx::query!(
                    "UPDATE auditoria.cola_trabajo SET terminado_en = now(), bloqueado_hasta = NULL, ultimo_error = NULL
                      WHERE trabajo_id = $1",
                    t.trabajo_id
                )
                .execute(&self.pool)
                .await?;
            }
            Err(e) => {
                tracing::warn!(trabajo_id = t.trabajo_id, intentos = t.intentos, error = %e, "trabajo falló");
                sqlx::query!(
                    "UPDATE auditoria.cola_trabajo
                        SET ultimo_error = $2, bloqueado_hasta = NULL,
                            ejecutar_en = now() + make_interval(mins => power(2, $3::int)::int)
                      WHERE trabajo_id = $1",
                    t.trabajo_id,
                    e.to_string(),
                    i32::from(t.intentos)
                )
                .execute(&self.pool)
                .await?;
            }
        }
        Ok(true)
    }

    /// Bucle del worker: vacía la cola y duerme 2 s cuando no hay nada.
    pub async fn correr(self) {
        loop {
            match self.una_vez().await {
                Ok(true) => continue,
                Ok(false) => {}
                Err(e) => tracing::error!(error = %e, "worker: error de base de datos"),
            }
            tokio::time::sleep(Duration::from_secs(2)).await;
        }
    }
}
