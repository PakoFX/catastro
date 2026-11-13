//! `Firmador` con una llave Ed25519 en archivo (RF-43).
//!
//! ponytail: llave en disco (`FIRMA_LLAVE_PRIVADA_PATH`, hex de 32 bytes, 0600, fuera
//! del repo). En producción iría en un KMS/HSM detrás del mismo puerto.

use std::path::Path;

use anyhow::{Context, Result, bail};
use argon2::password_hash::rand_core::{OsRng, RngCore};
use catastro_core::firmas;
use catastro_core::puertos::{Firmador, ResultadoInfra};
use sqlx::PgPool;

pub struct LlaveLocal {
    kid: String,
    privada: [u8; 32],
}

impl LlaveLocal {
    pub fn desde_archivo(ruta: &Path, kid: &str) -> Result<Self> {
        let hex = std::fs::read_to_string(ruta).with_context(|| format!("no se pudo leer {}", ruta.display()))?;
        let bytes = decodificar_hex(hex.trim()).context("la llave debe ser hex de 32 bytes")?;
        Ok(Self {
            kid: kid.to_owned(),
            privada: bytes,
        })
    }

    /// `FIRMA_LLAVE_PRIVADA_PATH` + `FIRMA_KID`. Sin ellas no se emite nada firmado.
    pub fn desde_entorno() -> Result<Self> {
        let ruta = std::env::var("FIRMA_LLAVE_PRIVADA_PATH").context("falta FIRMA_LLAVE_PRIVADA_PATH")?;
        let kid = std::env::var("FIRMA_KID").context("falta FIRMA_KID")?;
        Self::desde_archivo(Path::new(&ruta), &kid)
    }

    pub fn clave_publica(&self) -> [u8; 32] {
        firmas::clave_publica(&self.privada)
    }
}

impl Firmador for LlaveLocal {
    fn kid(&self) -> &str {
        &self.kid
    }

    async fn firmar(&self, carga_canonica: &[u8]) -> ResultadoInfra<Vec<u8>> {
        Ok(firmas::firmar(&self.privada, carga_canonica).to_vec())
    }
}

fn decodificar_hex(s: &str) -> Option<[u8; 32]> {
    if s.len() != 64 || !s.is_ascii() {
        return None;
    }
    let mut out = [0u8; 32];
    for (i, b) in out.iter_mut().enumerate() {
        *b = u8::from_str_radix(&s[2 * i..2 * i + 2], 16).ok()?;
    }
    Some(out)
}

/// `make llave`: crea la llave si no existe y registra su clave pública en
/// `seguridad.llave_firma` a nombre de `titular` (con el DUEÑO de las tablas).
/// Repetirlo no hace nada; un `kid` con otra clave pública es error.
pub async fn registrar(dueno: &PgPool, ruta: &Path, kid: &str, titular: &str) -> Result<()> {
    if !ruta.exists() {
        let mut privada = [0u8; 32];
        OsRng.fill_bytes(&mut privada);
        let hex: String = privada.iter().map(|b| format!("{b:02x}")).collect();
        if let Some(dir) = ruta.parent() {
            std::fs::create_dir_all(dir)?;
        }
        std::fs::write(ruta, hex)?;
        #[cfg(unix)]
        {
            use std::os::unix::fs::PermissionsExt;
            std::fs::set_permissions(ruta, std::fs::Permissions::from_mode(0o600))?;
        }
        println!("llave nueva en {}", ruta.display());
    }
    let llave = LlaveLocal::desde_archivo(ruta, kid)?;
    let publica = llave.clave_publica().to_vec();
    let huella = <sha2::Sha256 as sha2::Digest>::digest(&publica).to_vec();
    if let Some(existente) =
        sqlx::query_scalar::<_, Vec<u8>>("SELECT clave_publica FROM seguridad.llave_firma WHERE kid = $1")
            .bind(kid)
            .fetch_optional(dueno)
            .await?
    {
        if existente != publica {
            bail!("el kid {kid} ya está registrado con otra clave pública: usa otro FIRMA_KID");
        }
        println!("llave {kid} ya registrada");
        return Ok(());
    }
    let n = sqlx::query(
        "INSERT INTO seguridad.llave_firma (kid, clave_publica, huella_sha256, titular_id, vigencia)
         SELECT $1, $2, $3, u.usuario_id, tstzrange(now() - interval '1 minute', now() + interval '2 years')
           FROM seguridad.usuario u WHERE lower(u.correo) = lower($4)",
    )
    .bind(kid)
    .bind(&publica)
    .bind(&huella)
    .bind(titular)
    .execute(dueno)
    .await?
    .rows_affected();
    if n == 0 {
        bail!("no existe el usuario {titular} (corre `make demo` o usa FIRMA_TITULAR)");
    }
    println!("llave {kid} registrada a nombre de {titular}");
    Ok(())
}

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn hex_de_32_bytes() {
        assert_eq!(decodificar_hex(&"0a".repeat(32)), Some([10u8; 32]));
        assert_eq!(decodificar_hex("0a"), None);
        assert_eq!(decodificar_hex(&"zz".repeat(32)), None);
    }
}
