//! Adaptador Postgres: el pool es el `Almacen` y cada `PgTx` es la unidad de
//! trabajo de un trámite. Los `Repo…` del dominio se implementan sobre `PgTx`
//! (un archivo por módulo), así ninguna consulta corre fuera de la transacción.

mod administracion;
mod catalogos;
mod cuentas;
mod documentos;
mod pagos;
mod predios;
mod recibos;
mod sesiones;
mod trabajos;
mod tramites;

use catastro_core::Contexto;
use catastro_core::puertos::{Almacen, ColaTrabajo, ErrorInfra, ResultadoInfra, Trabajo, Transaccion};
use chrono::{DateTime, Utc};
use sqlx::{PgPool, Postgres};

#[derive(Clone)]
pub struct Pg(pub PgPool);

pub struct PgTx(pub sqlx::Transaction<'static, Postgres>);

impl PgTx {
    /// Conexión de la transacción para `sqlx::query!(…).fetch_…(tx.c())`.
    pub fn c(&mut self) -> &mut sqlx::PgConnection {
        &mut self.0
    }
}

pub(crate) fn infra(e: sqlx::Error) -> ErrorInfra {
    ErrorInfra::de(e)
}

impl Almacen for Pg {
    type Tx = PgTx;

    async fn iniciar(&self, ctx: &Contexto) -> ResultadoInfra<PgTx> {
        let mut tx = self.0.begin().await.map_err(infra)?;
        let (usuario, rol) = match &ctx.actor {
            Some(a) => (a.usuario_id.0.to_string(), a.rol.as_str()),
            None => (String::new(), ""),
        };
        // `true` = local a la transacción: al terminar, la conexión vuelve limpia al pool.
        sqlx::query!(
            "SELECT set_config('app.usuario_id', $1, true) AS u, set_config('app.rol', $2, true) AS r,
                    set_config('app.request_id', $3, true) AS q",
            usuario,
            rol,
            ctx.request_id.to_string(),
        )
        .fetch_one(&mut *tx)
        .await
        .map_err(infra)?;
        Ok(PgTx(tx))
    }
}

impl Transaccion for PgTx {
    async fn confirmar(self) -> ResultadoInfra<()> {
        self.0.commit().await.map_err(infra)
    }
}

impl ColaTrabajo for PgTx {
    async fn encolar(&mut self, trabajo: &Trabajo, ejecutar_en: Option<DateTime<Utc>>) -> ResultadoInfra<()> {
        let payload = serde_json::to_value(trabajo).map_err(ErrorInfra::de)?;
        let tipo = payload["tipo"].as_str().unwrap_or("desconocido").to_owned();
        sqlx::query!(
            "INSERT INTO auditoria.cola_trabajo (tipo, payload, ejecutar_en) VALUES ($1, $2, coalesce($3, now()))",
            tipo,
            payload,
            ejecutar_en,
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }
}
