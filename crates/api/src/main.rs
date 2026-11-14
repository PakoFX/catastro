use std::net::SocketAddr;
use std::sync::Arc;
use std::time::Duration;

use anyhow::{Context, Result};
use sqlx::postgres::PgPoolOptions;
use tokio::net::TcpListener;
use tracing_subscriber::EnvFilter;

use catastro_api::app::{self, AppState};
use catastro_api::auditoria::{Auditor, ObservadorBd, ObservadorTracing};
use catastro_api::config::Config;
use catastro_api::infra::firma::LlaveLocal;
use catastro_api::infra::openpay::{Openpay, PasarelaFalsa};
use catastro_api::infra::resend::{CorreoFalso, Resend};
use catastro_api::infra::totp::Totp;
use catastro_api::trabajos::{Emisor, Worker};
use catastro_core::puertos::{Correos, PasarelaPago};

#[tokio::main]
async fn main() -> Result<()> {
    dotenvy::dotenv().ok();
    match std::env::args().nth(1).as_deref() {
        // `catastro-api openapi`: imprime la especificación (para docs/api/openapi.json).
        Some("openapi") => {
            println!("{}", app::openapi().to_pretty_json()?);
            return Ok(());
        }
        // `catastro-api migrar`: aplica db/migrations (embebidas en el binario) con el DUEÑO
        // de las tablas. La API nunca corre con ese usuario.
        Some("migrar") => return migrar().await,
        // `catastro-api demo`: un usuario por rol. Solo con PERMITIR_DEMO=1 (lo pone `make demo`).
        Some("demo") => {
            anyhow::ensure!(
                std::env::var("PERMITIR_DEMO").as_deref() == Ok("1"),
                "usa `make demo` (solo local/test)"
            );
            let pool = sqlx::PgPool::connect(&std::env::var("DATABASE_URL")?).await?;
            return catastro_api::demo::sembrar(pool).await;
        }
        // `catastro-api llave`: crea la llave Ed25519 de desarrollo y registra su clave pública.
        Some("llave") => {
            let dueno = sqlx::PgPool::connect(&std::env::var("DATABASE_URL_MIGRACIONES")?).await?;
            let ruta = std::env::var("FIRMA_LLAVE_PRIVADA_PATH").context("falta FIRMA_LLAVE_PRIVADA_PATH")?;
            let kid = std::env::var("FIRMA_KID").context("falta FIRMA_KID")?;
            let titular = std::env::var("FIRMA_TITULAR").unwrap_or_else(|_| "dir@demo.catastro.example".into());
            return catastro_api::infra::firma::registrar(&dueno, std::path::Path::new(&ruta), &kid, &titular).await;
        }
        _ => {}
    }
    tracing_subscriber::fmt()
        .with_env_filter(
            EnvFilter::try_from_default_env().unwrap_or_else(|_| "catastro_api=info,tower_http=info".into()),
        )
        .init();

    let config = Config::desde_entorno()?;
    let totp = Totp::desde_hex(&std::env::var("TOTP_LLAVE").unwrap_or_default())?;
    let pool = PgPoolOptions::new()
        .max_connections(20)
        .acquire_timeout(Duration::from_secs(5))
        .connect(&config.database_url)
        .await
        .context("no se pudo conectar a la base de datos")?;

    let pool_publico = PgPoolOptions::new()
        .max_connections(5)
        .acquire_timeout(Duration::from_secs(5))
        .connect(&config.database_url_publico)
        .await
        .context("no se pudo conectar como catastro_publico")?;

    let (observador_bd, escritor) = ObservadorBd::iniciar(pool.clone());
    let auditor = Arc::new(Auditor::default().suscribir(ObservadorTracing).suscribir(observador_bd));

    // Worker de la cola en el mismo proceso.
    // ponytail: un solo proceso; separarlo en su propio contenedor si la cola crece.
    let pasarela = match Openpay::desde_entorno() {
        Ok(o) => Some(o),
        Err(e) => {
            tracing::warn!(error = %e, "sin Openpay sandbox: la re-consulta de cargos va a la pasarela falsa");
            None
        }
    };
    if config.resend_api_key.is_none() {
        tracing::warn!("sin RESEND_API_KEY: los correos van al doble falso");
    }
    let correos = config
        .resend_api_key
        .clone()
        .map(|llave| Resend::nuevo(llave, config.correo_remitente.clone()));
    let archivos = catastro_api::infra::archivos::Archivos::desde_entorno();
    let emisor = match LlaveLocal::desde_entorno() {
        Ok(firmador) => Some(Emisor {
            firmador,
            archivos: archivos.clone(),
            url_publica: config.url_publica.clone(),
        }),
        Err(e) => {
            tracing::warn!(error = %e, "sin llave de firma: los recibos esperan en la cola (make llave)");
            None
        }
    };
    match (correos, pasarela) {
        (Some(c), Some(p)) => lanzar_worker(pool.clone(), c, p, emisor, config.url_publica.clone()),
        (Some(c), None) => lanzar_worker(
            pool.clone(),
            c,
            PasarelaFalsa::default(),
            emisor,
            config.url_publica.clone(),
        ),
        (None, Some(p)) => lanzar_worker(
            pool.clone(),
            CorreoFalso::default(),
            p,
            emisor,
            config.url_publica.clone(),
        ),
        (None, None) => lanzar_worker(
            pool.clone(),
            CorreoFalso::default(),
            PasarelaFalsa::default(),
            emisor,
            config.url_publica.clone(),
        ),
    }

    let router = app::construir(
        AppState {
            pool,
            pool_publico,
            url_publica: config.url_publica.clone(),
            totp,
            webhook_openpay: config.webhook_openpay.clone(),
            archivos,
            pasarela: catastro_api::infra::openpay::Pasarela::desde_entorno(),
        },
        auditor,
        &config,
    );
    let listener = TcpListener::bind(config.direccion).await?;
    tracing::info!(direccion = %config.direccion, "API escuchando; Swagger en /api/v1/docs");
    axum::serve(listener, router.into_make_service_with_connect_info::<SocketAddr>())
        .with_graceful_shutdown(senal_de_apagado())
        .await?;

    // El router (y con él el último ObservadorBd) ya se soltó: el escritor vacía el canal y termina.
    if tokio::time::timeout(Duration::from_secs(10), escritor).await.is_err() {
        tracing::warn!("el registro de solicitudes no terminó de guardarse a tiempo");
    }
    Ok(())
}

fn lanzar_worker<C, P>(pool: sqlx::PgPool, correos: C, pasarela: P, emisor: Option<Emisor>, url_publica: String)
where
    C: Correos + 'static,
    P: PasarelaPago + 'static,
{
    tokio::spawn(
        Worker {
            pool,
            correos,
            pasarela,
            emisor,
            url_publica,
        }
        .correr(),
    );
}

async fn migrar() -> Result<()> {
    let url = std::env::var("DATABASE_URL_MIGRACIONES").context("falta DATABASE_URL_MIGRACIONES")?;
    let pool = sqlx::PgPool::connect(&url)
        .await
        .context("no se pudo conectar como dueño")?;
    sqlx::migrate!("../../db/migrations").run(&pool).await?;
    println!("migraciones aplicadas");
    Ok(())
}

async fn senal_de_apagado() {
    let ctrl_c = async {
        let _ = tokio::signal::ctrl_c().await;
    };
    #[cfg(unix)]
    let term = async {
        if let Ok(mut s) = tokio::signal::unix::signal(tokio::signal::unix::SignalKind::terminate()) {
            s.recv().await;
        }
    };
    #[cfg(not(unix))]
    let term = std::future::pending::<()>();
    tokio::select! { _ = ctrl_c => {}, _ = term => {} }
    tracing::info!("apagando");
}
