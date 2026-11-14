//! Puertos comunes: unidad de trabajo, reloj, cola y servicios externos.
//!
//! Los repositorios de cada módulo (`RepoTramites`, `RepoPagos`…) viven en su
//! módulo y los implementa la MISMA transacción (`Almacen::Tx`). Un caso de uso
//! pide justo los que usa:
//!
//! ```ignore
//! async fn solicitar_cedula<A: Almacen>(almacen: &A, ctx: &Contexto, …) -> Resultado<Folio>
//! where A::Tx: RepoTramites + RepoPredios + ColaTrabajo {
//!     let mut tx = almacen.iniciar(ctx).await?;   // BEGIN + set_config (RLS, bitácora)
//!     …                                            // todo el trámite con &mut tx
//!     tx.confirmar().await?;                       // COMMIT; un `?` antes = ROLLBACK
//! }
//! ```
//!
//! Las firmas usan `impl Future + Send` para que el futuro se pueda mover entre
//! hilos de Tokio; quien implementa escribe `async fn` normal.

use std::future::Future;
use std::time::Duration;

use chrono::{DateTime, NaiveDate, Utc};
use serde::{Deserialize, Serialize};

use crate::compartido::{Contexto, DocumentoId, TramiteId};
use crate::pagos::{CargoPasarela, SolicitudCargo};
use crate::valores::{Contrasena, Correo, Curp};

/// Falla técnica (BD caída, timeout del proveedor). El cliente ve un 500/503
/// genérico; el detalle va al registro.
#[derive(Debug, thiserror::Error)]
#[error("falla de infraestructura: {0}")]
pub struct ErrorInfra(#[source] pub Box<dyn std::error::Error + Send + Sync>);

impl ErrorInfra {
    pub fn de(e: impl std::error::Error + Send + Sync + 'static) -> Self {
        ErrorInfra(Box::new(e))
    }
}

pub type ResultadoInfra<T> = Result<T, ErrorInfra>;

// ---------------------------------------------------------------------
// Unidad de trabajo: cada trámite, una transacción
// ---------------------------------------------------------------------

/// Abre transacciones. En la API: el pool de Postgres.
pub trait Almacen: Send + Sync + 'static {
    type Tx: Transaccion;

    /// `BEGIN` y fija `app.usuario_id`, `app.rol` y `app.request_id` para RLS y bitácora.
    fn iniciar(&self, ctx: &Contexto) -> impl Future<Output = ResultadoInfra<Self::Tx>> + Send;
}

/// Una transacción abierta. Soltarla sin `confirmar` hace ROLLBACK.
pub trait Transaccion: Send {
    fn confirmar(self) -> impl Future<Output = ResultadoInfra<()>> + Send;
}

/// Outbox: lo externo (correo, Openpay, PDF) se encola DENTRO de la transacción
/// y el worker lo ejecuta después del commit (`auditoria.cola_trabajo`).
pub trait ColaTrabajo {
    fn encolar(
        &mut self,
        trabajo: &Trabajo,
        ejecutar_en: Option<DateTime<Utc>>,
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
}

/// Trabajos en segundo plano. Se guardan como JSON en `cola_trabajo.payload`.
#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
#[serde(tag = "tipo", rename_all = "snake_case")]
pub enum Trabajo {
    EnviarCorreo(MensajeCorreo),
    /// Validación automática de un documento (RF-DOC-03).
    ValidarDocumento {
        documento_id: DocumentoId,
    },
    /// Re-consulta a Openpay antes de cambiar estados (webhook sin firma).
    ConsultarCargo {
        openpay_id: String,
    },
    /// Generar, firmar y guardar el PDF del trámite (RF-TRA-05, RF-43).
    EmitirDocumento {
        tramite_id: TramiteId,
    },
    /// Vencimientos diarios: órdenes, documentos, plazos de observaciones.
    Vencimientos,
    /// Conciliación diaria contra Openpay (RF-PAG-07); se agenda sola cada día.
    Conciliar,
    /// Recibo oficial firmado de un cargo completado (RF-PAG-06).
    EmitirRecibo {
        pago_id: crate::compartido::PagoId,
    },
    /// Correo al solicitante: su trámite llegó a `estado`. Solo ids; el worker arma el mensaje.
    AvisarTramite {
        tramite_id: TramiteId,
        estado: crate::tramites::EstadoTramite,
    },
}

// ---------------------------------------------------------------------
// Reloj y aleatoriedad: fuera del dominio para que las pruebas sean deterministas
// ---------------------------------------------------------------------

pub trait Reloj: Send + Sync {
    fn ahora(&self) -> DateTime<Utc>;

    /// Fecha legal en Coatzacoalcos (America/Mexico_City). Desde 2022 no hay
    /// horario de verano: UTC−6 fijo.
    fn hoy(&self) -> NaiveDate {
        (self.ahora() - chrono::Duration::hours(6)).date_naive()
    }
}

pub trait Aleatorio: Send + Sync {
    /// Token de un solo uso, url-safe, ≥ 256 bits (verificación, recuperación).
    fn token(&self) -> String;
    /// Código numérico de 6 dígitos para el celular (RF-CTA-04).
    fn codigo_6(&self) -> String;
}

// ---------------------------------------------------------------------
// Servicios externos (cada uno con su implementación real y un falso)
// ---------------------------------------------------------------------

/// Argon2id (RF-CTA-03). Es CPU pesado: la implementación lo corre fuera del runtime.
pub trait HashContrasenas: Send + Sync {
    fn hashear(&self, contrasena: &Contrasena) -> impl Future<Output = ResultadoInfra<String>> + Send;
    fn verificar(&self, contrasena: &Contrasena, hash: &str) -> impl Future<Output = ResultadoInfra<bool>> + Send;
}

/// RENAPO vía proveedor (RF-CTA-05). Un timeout es `Err`, nunca "no existe".
pub trait ValidadorCurp: Send + Sync {
    fn consultar(&self, curp: &Curp) -> impl Future<Output = ResultadoInfra<RespuestaRenapo>> + Send;
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum RespuestaRenapo {
    Valida { nombre_completo: String },
    NoEncontrada,
}

/// Correo transaccional: Resend (ADR-0002).
pub trait Correos: Send + Sync {
    fn enviar(&self, mensaje: &MensajeCorreo) -> impl Future<Output = ResultadoInfra<()>> + Send;
}

/// Solo identificadores y enlaces: nunca CURP, RFC ni datos del predio.
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct MensajeCorreo {
    pub para: Correo,
    pub asunto: String,
    pub html: String,
    /// Versión en texto plano (clientes sin HTML y mejor entregabilidad).
    #[serde(default)]
    pub texto: String,
}

/// Archivos: Cloudflare R2 vía API S3 (ADR-0001).
pub trait Almacenamiento: Send + Sync {
    /// URL firmada para que el navegador suba directo al bucket.
    fn url_subida(
        &self,
        llave: &str,
        mime: &str,
        vigencia: Duration,
    ) -> impl Future<Output = ResultadoInfra<String>> + Send;
    fn url_descarga(&self, llave: &str, vigencia: Duration) -> impl Future<Output = ResultadoInfra<String>> + Send;
    /// Para lo que genera el servidor (PDF emitidos).
    fn guardar(&self, llave: &str, mime: &str, datos: Vec<u8>) -> impl Future<Output = ResultadoInfra<()>> + Send;
}

/// Openpay en sandbox (RF-PAG-02..05). Nombres de estado iguales a los de Openpay.
pub trait PasarelaPago: Send + Sync {
    fn crear_cargo(&self, solicitud: &SolicitudCargo) -> impl Future<Output = ResultadoInfra<CargoPasarela>> + Send;
    /// La verdad sobre un cargo: se consulta SIEMPRE antes de creerle a un webhook.
    fn consultar_cargo(&self, openpay_id: &str) -> impl Future<Output = ResultadoInfra<CargoPasarela>> + Send;
}

/// Firma Ed25519 sobre JSON canónico (RF-43). La llave privada vive fuera de la BD.
pub trait Firmador: Send + Sync {
    /// Identificador de la llave (`seguridad.llave_firma`).
    fn kid(&self) -> &str;
    fn firmar(&self, carga_canonica: &[u8]) -> impl Future<Output = ResultadoInfra<Vec<u8>>> + Send;
}
