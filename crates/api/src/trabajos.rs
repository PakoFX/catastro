//! Worker de `auditoria.cola_trabajo` (outbox). Toma un trabajo en una
//! transacción corta, lo ejecuta SIN transacción abierta y registra el
//! resultado. Fallas: reintento con backoff exponencial hasta `max_intentos`;
//! al agotarlos queda `fallido` y se administra en `/api/v1/trabajos`.

use std::time::Duration;

use catastro_core::compartido::TramiteId;
use catastro_core::puertos::{Correos, PasarelaPago, Trabajo};
use catastro_core::tramites::EstadoTramite;
use catastro_core::{Contexto, Correo};
use sqlx::PgPool;
use uuid::Uuid;

use crate::dominio::pagos::recibo::emitir_recibo;
use crate::dominio::pagos::servicio::{conciliacion_diaria, conciliar_cargo};
use crate::dominio::tramites::emision::emitir_documento;
use crate::infra::archivos::Archivos;
use crate::infra::firma::LlaveLocal;
use crate::infra::postgres::PgSistema;

/// Tipos que este worker sabe ejecutar; los demás se quedan en la cola.
const TIPOS: &[&str] = &["enviar_correo", "consultar_cargo", "conciliar", "avisar_tramite"];

/// Lo que hace falta para emitir documentos firmados. Sin llave, `emitir_recibo` espera en la cola.
pub struct Emisor {
    pub firmador: LlaveLocal,
    pub archivos: Archivos,
    pub url_publica: String,
}

/// El sistema actúa sin usuario: la bitácora lo registra con usuario NULL.
fn sistema() -> Contexto {
    Contexto {
        actor: None,
        request_id: Uuid::now_v7(),
    }
}

pub struct Worker<C, P> {
    pub pool: PgPool,
    pub correos: C,
    pub pasarela: P,
    pub emisor: Option<Emisor>,
    /// Base de los enlaces de los avisos (`URL_PUBLICA`).
    pub url_publica: String,
}

impl<C: Correos, P: PasarelaPago> Worker<C, P> {
    /// Procesa un trabajo listo. `Ok(false)` si no había ninguno.
    pub async fn una_vez(&self) -> anyhow::Result<bool> {
        let mut tipos: Vec<String> = TIPOS.iter().map(|t| (*t).to_owned()).collect();
        if self.emisor.is_some() {
            tipos.extend(["emitir_recibo".into(), "emitir_documento".into()]);
        }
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
              RETURNING trabajo_id, tipo, payload, intentos, max_intentos",
            &tipos
        )
        .fetch_optional(&self.pool)
        .await?
        else {
            return Ok(false);
        };

        let resultado = match serde_json::from_value::<Trabajo>(t.payload) {
            Ok(Trabajo::EnviarCorreo(m)) => self.correos.enviar(&m).await.map_err(anyhow::Error::from),
            Ok(Trabajo::ConsultarCargo { openpay_id }) => {
                conciliar_cargo(&PgSistema(self.pool.clone()), &self.pasarela, &sistema(), &openpay_id)
                    .await
                    .map(drop)
                    .map_err(anyhow::Error::from)
            }
            Ok(Trabajo::Conciliar) => conciliacion_diaria(&PgSistema(self.pool.clone()), &sistema())
                .await
                .map(drop)
                .map_err(anyhow::Error::from),
            Ok(Trabajo::EmitirDocumento { tramite_id }) => match &self.emisor {
                Some(e) => emitir_documento(
                    &PgSistema(self.pool.clone()),
                    &e.firmador,
                    &e.archivos,
                    &e.url_publica,
                    &sistema(),
                    tramite_id,
                )
                .await
                .map(drop)
                .map_err(anyhow::Error::from),
                None => Err(anyhow::anyhow!("sin llave de firma")),
            },
            Ok(Trabajo::EmitirRecibo { pago_id }) => match &self.emisor {
                Some(e) => emitir_recibo(
                    &PgSistema(self.pool.clone()),
                    &e.firmador,
                    &e.archivos,
                    &e.url_publica,
                    &sistema(),
                    pago_id,
                )
                .await
                .map(drop)
                .map_err(anyhow::Error::from),
                None => Err(anyhow::anyhow!("sin llave de firma")),
            },
            Ok(Trabajo::AvisarTramite { tramite_id, estado }) => self.avisar(tramite_id, estado).await,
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
                if t.intentos >= t.max_intentos {
                    // Dead letter: alguien tiene que verlo. Solo identificadores, nunca el payload.
                    tracing::error!(
                        trabajo_id = t.trabajo_id,
                        tipo = %t.tipo,
                        intentos = t.intentos,
                        "trabajo agotó sus intentos: queda fallido hasta que se reintente o descarte"
                    );
                } else {
                    tracing::warn!(trabajo_id = t.trabajo_id, tipo = %t.tipo, intentos = t.intentos, error = %e, "trabajo falló");
                }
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

    /// Correo al solicitante del trámite. Sin correo verificado no se manda nada.
    pub async fn avisar(&self, id: TramiteId, estado: EstadoTramite) -> anyhow::Result<()> {
        let Some(f) = sqlx::query!(
            r#"SELECT t.folio, t.tipo::text AS "tipo!", u.correo::text AS "correo!"
                 FROM tramites.tramite t JOIN seguridad.usuario u ON u.usuario_id = t.solicitante_id
                WHERE t.tramite_id = $1 AND u.correo_verificado_en IS NOT NULL"#,
            id.0
        )
        .fetch_optional(&self.pool)
        .await?
        else {
            return Ok(());
        };
        let enlace = format!("{}/mis-tramites/{}", self.url_publica, f.folio);
        match crate::correos::aviso_tramite(Correo::nuevo(&f.correo)?, &f.folio, f.tipo.parse()?, estado, &enlace) {
            Some(m) => Ok(self.correos.enviar(&m).await?),
            None => Ok(()),
        }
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
