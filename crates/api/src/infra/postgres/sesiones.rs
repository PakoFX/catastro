//! `RepoSesiones` sobre la transacción.

use catastro_core::compartido::{PersonaId, UsuarioId};
use catastro_core::cuentas::{RepoSesiones, Sesion};
use catastro_core::puertos::{ErrorInfra, ResultadoInfra};
use catastro_core::{Actor, Permiso, Rol};
use chrono::{DateTime, Utc};
use uuid::Uuid;

use super::{PgTx, infra};

impl RepoSesiones for PgTx {
    async fn crear(&mut self, usuario_id: UsuarioId, expira: DateTime<Utc>) -> ResultadoInfra<Uuid> {
        sqlx::query_scalar!(
            "INSERT INTO seguridad.sesion (usuario_id, expira) VALUES ($1, $2) RETURNING sesion_id",
            usuario_id.0,
            expira
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)
    }

    async fn buscar(&mut self, id: Uuid) -> ResultadoInfra<Option<(Sesion, Actor)>> {
        let Some(f) = sqlx::query!(
            r#"SELECT s.sesion_id, s.usuario_id, s.ultimo_uso, s.expira, s.mfa_en,
                      s.revocada_en IS NOT NULL AS "revocada!", u.persona_id, r.base AS "rol: String"
                 FROM seguridad.sesion s
                 JOIN seguridad.usuario u USING (usuario_id)
                 JOIN seguridad.rol r USING (rol_id)
                WHERE s.sesion_id = $1 AND u.estado NOT IN ('baja', 'bloqueada')"#,
            id
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        else {
            return Ok(None);
        };
        let rol: Rol = f.rol.parse().map_err(ErrorInfra::de)?;
        let usuario_id = UsuarioId(f.usuario_id);
        Ok(Some((
            Sesion {
                id: f.sesion_id,
                usuario_id,
                ultimo_uso: f.ultimo_uso,
                expira: f.expira,
                mfa_en: f.mfa_en,
                revocada: f.revocada,
            },
            Actor {
                usuario_id,
                persona_id: PersonaId(f.persona_id),
                rol,
            },
        )))
    }

    async fn tocar(&mut self, id: Uuid, ahora: DateTime<Utc>) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE seguridad.sesion SET ultimo_uso = $2 WHERE sesion_id = $1",
            id,
            ahora
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn elevar(&mut self, id: Uuid, ahora: DateTime<Utc>) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE seguridad.sesion SET mfa_en = $2 WHERE sesion_id = $1",
            id,
            ahora
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn revocar(&mut self, id: Uuid) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE seguridad.sesion SET revocada_en = now() WHERE sesion_id = $1 AND revocada_en IS NULL",
            id
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn revocar_de_usuario(&mut self, usuario_id: UsuarioId) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE seguridad.sesion SET revocada_en = now() WHERE usuario_id = $1 AND revocada_en IS NULL",
            usuario_id.0
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn permisos(&mut self, usuario_id: UsuarioId) -> ResultadoInfra<Vec<Permiso>> {
        let filas = sqlx::query_scalar!(
            "SELECT rp.permiso FROM seguridad.rol_permiso rp JOIN seguridad.usuario u USING (rol_id) WHERE u.usuario_id = $1",
            usuario_id.0
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        filas.iter().map(|p| p.parse().map_err(ErrorInfra::de)).collect()
    }
}
