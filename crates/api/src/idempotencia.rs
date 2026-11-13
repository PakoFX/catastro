//! `Idempotency-Key` (ERS §11.2): obligatorio en lo que cobra o emite.
//!
//! La primera solicitud con una clave reserva la fila (`seguridad.idempotencia`) en su
//! propia transacción, corre el handler y guarda la respuesta. Un reintento con la misma
//! clave y el mismo cuerpo recibe esa respuesta sin volver a ejecutar nada; con otro
//! cuerpo, 422; mientras la primera sigue en curso, 409. Si la primera falla se borra la
//! reserva para poder reintentar (y Openpay frena el doble cargo con su `order_id`).

use axum::Json;
use axum::extract::FromRequestParts;
use axum::http::StatusCode;
use axum::http::request::Parts;
use catastro_core::puertos::Almacen;
use catastro_core::{Contexto, ErrorDominio};
use serde::Serialize;
use serde::de::DeserializeOwned;
use sha2::{Digest, Sha256};

use crate::app::AppState;
use crate::error::{AppError, Resultado};
use crate::infra::postgres::Pg;

pub const ENCABEZADO: &str = "idempotency-key";

/// Valor del encabezado: 8 a 128 de `[A-Za-z0-9_-]` (un UUID sirve).
pub struct ClaveIdempotencia(pub String);

fn valida(c: &str) -> bool {
    (8..=128).contains(&c.len()) && c.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_')
}

impl FromRequestParts<AppState> for ClaveIdempotencia {
    type Rejection = AppError;

    async fn from_request_parts(parts: &mut Parts, _: &AppState) -> Result<Self, AppError> {
        match parts.headers.get(ENCABEZADO).and_then(|v| v.to_str().ok()) {
            Some(c) if valida(c) => Ok(Self(c.to_owned())),
            _ => Err(ErrorDominio::en(
                "Idempotency-Key",
                "Falta el encabezado Idempotency-Key (8 a 128 letras, dígitos, - o _)",
            )
            .into()),
        }
    }
}

fn huella(alcance: &str, cuerpo: &impl Serialize) -> Resultado<String> {
    let json = serde_json::to_vec(cuerpo).map_err(anyhow::Error::from)?;
    let mut h = Sha256::new();
    h.update(alcance.as_bytes());
    h.update([0]);
    h.update(&json);
    Ok(format!("{:x}", h.finalize()))
}

/// Corre `f` una sola vez por (usuario, clave). `alcance` identifica la operación
/// (método + ruta con sus parámetros) para que la clave no se reuse en otra.
pub async fn una_vez<T, F, Fut>(
    pg: &Pg,
    ctx: &Contexto,
    clave: &ClaveIdempotencia,
    alcance: &str,
    cuerpo: &impl Serialize,
    f: F,
) -> Resultado<(StatusCode, Json<T>)>
where
    T: Serialize + DeserializeOwned,
    F: FnOnce() -> Fut,
    Fut: Future<Output = Resultado<(StatusCode, Json<T>)>>,
{
    let usuario = ctx.actor()?.usuario_id.0;
    let huella = huella(alcance, cuerpo)?;

    let mut tx = pg.iniciar(ctx).await?;
    let reservada = sqlx::query_scalar!(
        "INSERT INTO seguridad.idempotencia (usuario_id, clave, huella) VALUES ($1, $2, $3)
         ON CONFLICT DO NOTHING RETURNING true",
        usuario,
        clave.0,
        huella,
    )
    .fetch_optional(tx.c())
    .await?
    .is_some();
    if !reservada {
        let previa = sqlx::query!(
            "SELECT huella, codigo, respuesta FROM seguridad.idempotencia WHERE usuario_id = $1 AND clave = $2",
            usuario,
            clave.0,
        )
        .fetch_one(tx.c())
        .await?;
        tx.0.commit().await?;
        if previa.huella != huella {
            return Err(ErrorDominio::en("Idempotency-Key", "Esa clave ya se usó con otra solicitud").into());
        }
        // ponytail: una reserva huérfana (la API murió a la mitad) se queda «en curso»;
        // el cliente usa otra clave. Expirarlas si llega a estorbar.
        return match (previa.codigo, previa.respuesta) {
            (Some(c), Some(r)) => Ok((
                StatusCode::from_u16(u16::try_from(c).unwrap_or(500)).unwrap_or(StatusCode::OK),
                Json(serde_json::from_value(r).map_err(anyhow::Error::from)?),
            )),
            _ => Err(ErrorDominio::Conflicto("Esa solicitud sigue en proceso; espera un momento".into()).into()),
        };
    }
    tx.0.commit().await?;

    let resultado = f().await;

    let mut tx = pg.iniciar(ctx).await?;
    match &resultado {
        Ok((codigo, Json(cuerpo))) => {
            let respuesta = serde_json::to_value(cuerpo).map_err(anyhow::Error::from)?;
            sqlx::query!(
                "UPDATE seguridad.idempotencia SET codigo = $3, respuesta = $4 WHERE usuario_id = $1 AND clave = $2",
                usuario,
                clave.0,
                i16::try_from(codigo.as_u16()).unwrap_or(500),
                respuesta,
            )
            .execute(tx.c())
            .await?;
        }
        Err(_) => {
            sqlx::query!(
                "DELETE FROM seguridad.idempotencia WHERE usuario_id = $1 AND clave = $2",
                usuario,
                clave.0,
            )
            .execute(tx.c())
            .await?;
        }
    }
    tx.0.commit().await?;
    resultado
}

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn claves() {
        assert!(valida("0195f1c2-7d3e-7a00-8b1c-1234567890ab"));
        assert!(!valida("corta"));
        assert!(!valida("con espacio 123"));
        assert!(!valida(&"a".repeat(129)));
    }

    #[test]
    fn huella_distingue_cuerpo_y_alcance() {
        let a = huella("POST /x", &serde_json::json!({"m": 1})).unwrap();
        assert_eq!(a, huella("POST /x", &serde_json::json!({"m": 1})).unwrap());
        assert_ne!(a, huella("POST /x", &serde_json::json!({"m": 2})).unwrap());
        assert_ne!(a, huella("POST /y", &serde_json::json!({"m": 1})).unwrap());
    }
}
