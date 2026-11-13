//! `RepoCuentas` sobre la transacción. Los tokens se guardan como sha256.

use catastro_core::compartido::{PersonaId, UsuarioId};
use catastro_core::cuentas::{EstadoUsuario, NuevaCuenta, PropositoToken, RepoCuentas, Usuario};
use catastro_core::puertos::{ErrorInfra, ResultadoInfra};
use catastro_core::{Correo, Curp, Rol};
use chrono::{DateTime, Utc};

use super::{PgTx, infra};

impl RepoCuentas for PgTx {
    async fn existe_curp(&mut self, curp: &Curp) -> ResultadoInfra<bool> {
        sqlx::query_scalar!(
            r#"SELECT EXISTS (SELECT 1 FROM padron.persona WHERE curp = $1) AS "e!""#,
            curp.as_str()
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)
    }

    async fn existe_correo(&mut self, correo: &Correo) -> ResultadoInfra<bool> {
        sqlx::query_scalar!(
            r#"SELECT EXISTS (SELECT 1 FROM seguridad.usuario WHERE correo = $1::text::citext) AS "e!""#,
            correo.as_str()
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)
    }

    async fn crear_cuenta(&mut self, c: &NuevaCuenta) -> ResultadoInfra<UsuarioId> {
        let p = &c.persona;
        let persona_id = sqlx::query_scalar!(
            "INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, apellido_materno, curp, rfc)
             VALUES ('fisica', $1, $2, $3, $4, $5) RETURNING persona_id",
            p.nombre,
            p.primer_apellido,
            p.segundo_apellido,
            p.curp.as_str(),
            p.rfc.as_ref().map(|r| r.as_str()),
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        sqlx::query_scalar!(
            "INSERT INTO seguridad.usuario (persona_id, rol_id, correo, celular, password_hash)
             SELECT $1, rol_id, $2::text::citext, $3, $4 FROM seguridad.rol WHERE clave = $5
             RETURNING usuario_id",
            persona_id,
            c.correo.as_str(),
            c.celular.as_str(),
            c.password_hash,
            c.rol.as_str(),
        )
        .fetch_one(self.c())
        .await
        .map(UsuarioId)
        .map_err(infra)
    }

    async fn por_correo(&mut self, correo: &Correo) -> ResultadoInfra<Option<Usuario>> {
        let f = sqlx::query_as!(
            FilaUsuario,
            r#"SELECT u.usuario_id, u.persona_id, r.clave AS "rol!: String", u.correo::text AS "correo!",
                      u.password_hash, u.estado::text AS "estado!", u.intentos_fallidos, u.bloqueado_hasta,
                      u.totp_secreto_cifrado IS NOT NULL AS "tiene_totp!"
                 FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
                WHERE u.correo = $1::text::citext"#,
            correo.as_str()
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?;
        f.map(Usuario::try_from).transpose()
    }

    async fn por_id(&mut self, id: UsuarioId) -> ResultadoInfra<Option<Usuario>> {
        let f = sqlx::query_as!(
            FilaUsuario,
            r#"SELECT u.usuario_id, u.persona_id, r.clave AS "rol!: String", u.correo::text AS "correo!",
                      u.password_hash, u.estado::text AS "estado!", u.intentos_fallidos, u.bloqueado_hasta,
                      u.totp_secreto_cifrado IS NOT NULL AS "tiene_totp!"
                 FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
                WHERE u.usuario_id = $1"#,
            id.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?;
        f.map(Usuario::try_from).transpose()
    }

    async fn guardar_totp(&mut self, id: UsuarioId, cifrado: &[u8]) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE seguridad.usuario SET totp_secreto_cifrado = $2 WHERE usuario_id = $1",
            id.0,
            cifrado
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn totp_de(&mut self, id: UsuarioId) -> ResultadoInfra<Option<Vec<u8>>> {
        sqlx::query_scalar!(
            "SELECT totp_secreto_cifrado FROM seguridad.usuario WHERE usuario_id = $1",
            id.0
        )
        .fetch_optional(self.c())
        .await
        .map(Option::flatten)
        .map_err(infra)
    }

    async fn guardar_acceso(&mut self, u: &Usuario) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE seguridad.usuario SET intentos_fallidos = $2, bloqueado_hasta = $3 WHERE usuario_id = $1",
            u.id.0,
            u.intentos_fallidos,
            u.bloqueado_hasta
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn crear_token(
        &mut self,
        usuario_id: UsuarioId,
        proposito: PropositoToken,
        token_hash: [u8; 32],
        expira: DateTime<Utc>,
    ) -> ResultadoInfra<()> {
        sqlx::query!(
            "INSERT INTO seguridad.token_un_uso (token_hash, usuario_id, proposito, expira) VALUES ($1, $2, $3, $4)",
            &token_hash[..],
            usuario_id.0,
            proposito.as_str(),
            expira
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn consumir_token(
        &mut self,
        proposito: PropositoToken,
        token_hash: [u8; 32],
        ahora: DateTime<Utc>,
    ) -> ResultadoInfra<Option<UsuarioId>> {
        // Un solo UPDATE: dos requests con el mismo token no lo usan dos veces.
        sqlx::query_scalar!(
            "UPDATE seguridad.token_un_uso SET usado_en = $3
              WHERE token_hash = $1 AND proposito = $2 AND usado_en IS NULL AND expira > $3
              RETURNING usuario_id",
            &token_hash[..],
            proposito.as_str(),
            ahora
        )
        .fetch_optional(self.c())
        .await
        .map(|o| o.map(UsuarioId))
        .map_err(infra)
    }

    async fn marcar_correo_verificado(&mut self, id: UsuarioId) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE seguridad.usuario
                SET correo_verificado_en = coalesce(correo_verificado_en, now()),
                    estado = CASE WHEN estado = 'pendiente' THEN 'verificada' ELSE estado END
              WHERE usuario_id = $1",
            id.0
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn cambiar_password(&mut self, id: UsuarioId, hash: &str) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE seguridad.usuario SET password_hash = $2, intentos_fallidos = 0, bloqueado_hasta = NULL
              WHERE usuario_id = $1",
            id.0,
            hash
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }
}

struct FilaUsuario {
    usuario_id: i64,
    persona_id: i64,
    rol: String,
    correo: String,
    password_hash: String,
    estado: String,
    intentos_fallidos: i16,
    bloqueado_hasta: Option<DateTime<Utc>>,
    tiene_totp: bool,
}

impl TryFrom<FilaUsuario> for Usuario {
    type Error = ErrorInfra;
    fn try_from(f: FilaUsuario) -> ResultadoInfra<Usuario> {
        Ok(Usuario {
            id: UsuarioId(f.usuario_id),
            persona_id: PersonaId(f.persona_id),
            rol: f.rol.parse::<Rol>().map_err(ErrorInfra::de)?,
            correo: Correo::nuevo(&f.correo).map_err(ErrorInfra::de)?,
            password_hash: f.password_hash,
            estado: f.estado.parse::<EstadoUsuario>().map_err(ErrorInfra::de)?,
            intentos_fallidos: f.intentos_fallidos,
            bloqueado_hasta: f.bloqueado_hasta,
            tiene_totp: f.tiene_totp,
        })
    }
}
