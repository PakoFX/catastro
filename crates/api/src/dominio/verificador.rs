//! Verificador público del QR (RF-43, RF-45). Sin sesión y con el rol `catastro_publico`,
//! que solo lee `tramites.v_verificador_publico` e inserta en `auditoria.verificacion_qr`.
//! La autenticidad se prueba con la firma Ed25519 sobre la carga canónica, no con la BD.

use std::net::SocketAddr;
use std::sync::LazyLock;

use argon2::password_hash::rand_core::{OsRng, RngCore};
use axum::Json;
use axum::extract::{ConnectInfo, Path, State};
use catastro_core::firmas::{self, CargaFirmada};
use chrono::{DateTime, NaiveDate, Utc};
use serde::Serialize;
use sha2::{Digest, Sha256};
use utoipa::ToSchema;
use utoipa_axum::{router::OpenApiRouter, routes};
use uuid::Uuid;

use crate::app::AppState;
use crate::error::{AppError, Problema, Resultado};

pub fn router() -> OpenApiRouter<AppState> {
    OpenApiRouter::new().routes(routes!(verificar))
}

/// Lo que se puede decir en público de un documento: nunca nombres ni montos.
#[derive(Serialize, ToSchema)]
pub struct VerificacionDocumento {
    /// `vigente`, `vencido`, `sustituido`, `cancelado` o `firma_invalida`.
    #[schema(example = "vigente")]
    pub resultado: &'static str,
    /// `cedula`, `no_adeudo`, `recibo_oficial`, `orden_pago` o `acuse`.
    #[schema(example = "recibo_oficial")]
    pub tipo: String,
    #[schema(example = "REC-2026-0000451")]
    pub folio: String,
    #[schema(example = "0104000101001001000007")]
    pub clave: Option<String>,
    pub emitido_en: DateTime<Utc>,
    /// `None` = no vence (recibo, acuse).
    pub vigente_hasta: Option<NaiveDate>,
}

/// Sal de la IP anonimizada. ponytail: aleatoria por proceso; un reinicio la cambia, y
/// con eso basta para no poder seguir a nadie entre días.
static SAL: LazyLock<[u8; 32]> = LazyLock::new(|| {
    let mut s = [0u8; 32];
    OsRng.fill_bytes(&mut s);
    s
});

fn ip_anonima(ip: std::net::IpAddr) -> Vec<u8> {
    let dia = Utc::now().date_naive().to_string();
    Sha256::new()
        .chain_update(*SAL)
        .chain_update(dia)
        .chain_update(ip.to_string())
        .finalize()
        .to_vec()
}

/// Estado efectivo de un documento firmado por su UUID público (el del QR). Cada consulta
/// queda registrada, también las de UUID inexistente.
#[utoipa::path(
    get, path = "/verificar/{uuid}", tag = "verificador",
    params(("uuid" = Uuid, Path, description = "UUID público del QR")),
    responses(
        (status = 200, body = VerificacionDocumento),
        (status = 404, body = Problema, content_type = "application/problem+json", description = "No hay documento con ese UUID"),
    )
)]
async fn verificar(
    State(estado): State<AppState>,
    extensiones: axum::http::Extensions,
    Path(uuid): Path<Uuid>,
) -> Resultado<Json<VerificacionDocumento>> {
    let fila = sqlx::query!(
        r#"SELECT documento_emitido_id AS "id!", tipo AS "tipo!", folio AS "folio!", clave, estado AS "estado!",
                  emitido_en AS "emitido_en!", vigente_hasta, carga_firmada AS "carga!", firma AS "firma!",
                  clave_publica AS "clave_publica!"
             FROM tramites.v_verificador_publico WHERE uuid_publico = $1"#,
        uuid
    )
    .fetch_optional(&estado.pool_publico)
    .await?;

    let (id, respuesta) = match fila {
        None => (None, None),
        Some(f) => {
            let autentica = serde_json::from_value::<CargaFirmada>(f.carga)
                .is_ok_and(|c| c.uuid == uuid && firmas::verificar(&f.clave_publica, &c.canonica(), &f.firma));
            let resultado = match (autentica, f.estado.as_str()) {
                (false, _) => "firma_invalida",
                (true, "vencido") => "vencido",
                (true, "sustituido") => "sustituido",
                (true, "cancelado") => "cancelado",
                (true, _) => "vigente",
            };
            (
                Some(f.id),
                Some(VerificacionDocumento {
                    resultado,
                    tipo: f.tipo,
                    folio: f.folio,
                    clave: f.clave,
                    emitido_en: f.emitido_en,
                    vigente_hasta: f.vigente_hasta,
                }),
            )
        }
    };
    let resultado = respuesta.as_ref().map_or("no_existe", |r| r.resultado);
    sqlx::query!(
        "INSERT INTO auditoria.verificacion_qr (documento_emitido_id, uuid_consultado, firma_valida, resultado, ip_hash)
         VALUES ($1, $2, $3, $4, $5)",
        id,
        uuid,
        respuesta.as_ref().map(|r| r.resultado != "firma_invalida"),
        resultado,
        extensiones.get::<ConnectInfo<SocketAddr>>().map(|c| ip_anonima(c.0.ip())),
    )
    .execute(&estado.pool_publico)
    .await?;
    respuesta.map(Json).ok_or(AppError::NoEncontrado)
}
