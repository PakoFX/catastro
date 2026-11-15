//! Extractor de sesión: cookie → sesión vigente → `Contexto` con actor y permisos.
//! Toda ruta privada lo pide; la autorización fina la repite RLS en la base.

use axum::extract::FromRequestParts;
use axum::http::header;
use axum::http::request::Parts;
use catastro_core::cuentas::RepoSesiones;
use catastro_core::puertos::{Almacen, Reloj, Transaccion};
use catastro_core::{Actor, Contexto, Permiso};
use uuid::Uuid;

use crate::app::AppState;
use crate::error::AppError;
use crate::infra::RelojSistema;
use crate::infra::postgres::Pg;

/// `HttpOnly; Secure; SameSite=Strict` (ERS §4.3).
pub const COOKIE: &str = "catastro_sesion";

pub struct Sesion {
    pub id: Uuid,
    pub ctx: Contexto,
    /// Segundo factor reciente: requisito de acciones sensibles del ciudadano.
    pub elevada: bool,
    /// Segundo factor en algún momento de esta sesión: requisito del personal.
    pub segundo_factor: bool,
    pub permisos: Vec<Permiso>,
}

impl Sesion {
    pub fn actor(&self) -> &Actor {
        // Una `Sesion` siempre se arma con actor.
        self.ctx.actor.as_ref().unwrap_or_else(|| unreachable!())
    }

    /// Exige el permiso exacto `recurso:accion:alcance`. El personal, además,
    /// necesita haber confirmado su TOTP en esta sesión (RF-CTA-08).
    pub fn exigir(&self, permiso: &str) -> Result<&Actor, AppError> {
        if self.actor().rol.es_personal() && !self.segundo_factor {
            return Err(AppError::Prohibido(
                "confirma tu segundo factor (TOTP) para continuar".into(),
            ));
        }
        if self.tiene(permiso) {
            Ok(self.actor())
        } else {
            Err(AppError::Prohibido(format!("falta el permiso {permiso}")))
        }
    }

    /// ¿El rol trae este permiso? Para respuestas que muestran más o menos según el rol.
    pub fn tiene(&self, permiso: &str) -> bool {
        self.permisos.iter().any(|p| p.to_string() == permiso)
    }

    /// Solo personal del Ayuntamiento, con su segundo factor confirmado (RF-CTA-08).
    pub fn exigir_personal(&self) -> Result<&Actor, AppError> {
        if !self.actor().rol.es_personal() {
            return Err(AppError::Prohibido("solo para personal del Ayuntamiento".into()));
        }
        if !self.segundo_factor {
            return Err(AppError::Prohibido(
                "confirma tu segundo factor (TOTP) para continuar".into(),
            ));
        }
        Ok(self.actor())
    }
}

/// Request-id que puso `SetRequestIdLayer` (v7); si no hay, uno nuevo.
pub fn request_id(parts: &Parts) -> Uuid {
    parts
        .headers
        .get("x-request-id")
        .and_then(|v| v.to_str().ok())
        .and_then(|v| v.parse().ok())
        .unwrap_or_else(Uuid::now_v7)
}

/// Contexto anónimo (sin sesión) con el request-id: registro, login, webhooks.
pub struct RequestId(pub Contexto);

impl<S: Send + Sync> FromRequestParts<S> for RequestId {
    type Rejection = std::convert::Infallible;

    async fn from_request_parts(parts: &mut Parts, _: &S) -> Result<Self, Self::Rejection> {
        Ok(RequestId(Contexto {
            actor: None,
            request_id: request_id(parts),
        }))
    }
}

fn cookie(parts: &Parts) -> Option<Uuid> {
    parts
        .headers
        .get_all(header::COOKIE)
        .iter()
        .filter_map(|v| v.to_str().ok())
        .flat_map(|v| v.split(';'))
        .find_map(|par| par.trim().strip_prefix(COOKIE)?.strip_prefix('=')?.parse().ok())
}

impl FromRequestParts<AppState> for Sesion {
    type Rejection = AppError;

    async fn from_request_parts(parts: &mut Parts, estado: &AppState) -> Result<Self, AppError> {
        let id = cookie(parts).ok_or(AppError::NoAutenticado)?;
        let request_id = request_id(parts);
        let ahora = RelojSistema.ahora();

        // ponytail: una transacción corta por request para validar la sesión y sus
        // permisos; si pesa en k6, cachear permisos por rol en memoria.
        let mut tx = Pg(estado.pool.clone())
            .iniciar(&Contexto {
                actor: None,
                request_id,
            })
            .await?;
        let (sesion, actor) = tx.buscar(id).await?.ok_or(AppError::NoAutenticado)?;
        if !sesion.vigente(ahora) {
            return Err(AppError::NoAutenticado);
        }
        tx.tocar(id, ahora).await?;
        let permisos = tx.permisos(actor.usuario_id).await?;
        tx.confirmar().await?;

        Ok(Sesion {
            id,
            elevada: sesion.elevada(ahora),
            segundo_factor: sesion.con_segundo_factor(),
            ctx: Contexto {
                actor: Some(actor),
                request_id,
            },
            permisos,
        })
    }
}
