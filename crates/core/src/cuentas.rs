//! Cuentas, sesiones y bloqueo por intentos (RF-CTA).

use std::future::Future;

use chrono::{DateTime, Duration, NaiveDate, Utc};
use uuid::Uuid;

use crate::compartido::{Actor, ErrorDominio, Permiso, PersonaId, Resultado, Rol, UsuarioId};
use crate::puertos::ResultadoInfra;
use crate::valores::{Celular, Correo, Curp, Rfc, Sexo};

enum_bd! {
    pub enum EstadoUsuario {
        Pendiente => "pendiente",
        Verificada => "verificada",
        Bloqueada => "bloqueada",
        Baja => "baja",
    }
}

pub const MAX_INTENTOS: i16 = 5;
pub const MINUTOS_BLOQUEO: i64 = 15;
pub const MINUTOS_INACTIVIDAD: i64 = 30;
pub const HORAS_VERIFICAR_CORREO: i64 = 24;
pub const MINUTOS_RECUPERAR: i64 = 30;

/// Lo que el login necesita del usuario. El hash solo viaja al puerto `HashContrasenas`.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Usuario {
    pub id: UsuarioId,
    pub persona_id: PersonaId,
    pub rol: Rol,
    pub correo: Correo,
    pub password_hash: String,
    pub estado: EstadoUsuario,
    pub intentos_fallidos: i16,
    pub bloqueado_hasta: Option<DateTime<Utc>>,
    pub tiene_totp: bool,
}

impl Usuario {
    /// Un mismo mensaje para "no existe", "contraseña mala" y "bloqueado"
    /// sería ideal; aquí se distingue el bloqueo para avisar cuándo reintentar.
    pub fn puede_intentar(&self, ahora: DateTime<Utc>) -> Resultado<()> {
        match self.estado {
            EstadoUsuario::Baja => Err(ErrorDominio::Prohibido("cuenta dada de baja")),
            // RF-ADM-01: bloqueo del administrador, sin vencimiento.
            EstadoUsuario::Bloqueada => Err(ErrorDominio::Prohibido("cuenta bloqueada por la administración")),
            _ if self.bloqueado_hasta.is_some_and(|h| h > ahora) => {
                Err(ErrorDominio::Prohibido("cuenta bloqueada temporalmente"))
            }
            _ => Ok(()),
        }
    }

    /// RF-CTA-06: al quinto fallo se bloquea 15 minutos.
    pub fn registrar_fallo(&mut self, ahora: DateTime<Utc>) {
        self.intentos_fallidos += 1;
        if self.intentos_fallidos >= MAX_INTENTOS {
            self.bloqueado_hasta = Some(ahora + Duration::minutes(MINUTOS_BLOQUEO));
            self.intentos_fallidos = 0;
        }
    }

    pub fn registrar_exito(&mut self) {
        self.intentos_fallidos = 0;
        self.bloqueado_hasta = None;
    }

    /// RF-CTA-08: TOTP obligatorio para el personal.
    pub fn requiere_mfa(&self) -> bool {
        self.rol.es_personal()
    }
}

/// Registro de persona física (RF-CTA-01). Los value objects ya vienen validados.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct NuevaPersonaFisica {
    pub nombre: String,
    pub primer_apellido: String,
    pub segundo_apellido: Option<String>,
    pub curp: Curp,
    pub rfc: Option<Rfc>,
    pub fecha_nacimiento: NaiveDate,
    pub sexo: Sexo,
}

impl NuevaPersonaFisica {
    /// Nombre obligatorio y el RFC (si viene) coherente con la CURP (mismas 10 primeras).
    pub fn nueva(
        nombre: &str,
        primer_apellido: &str,
        segundo_apellido: Option<&str>,
        curp: Curp,
        rfc: Option<Rfc>,
    ) -> Resultado<Self> {
        let limpio = |s: &str| s.split_whitespace().collect::<Vec<_>>().join(" ").to_uppercase();
        let (nombre, primer_apellido) = (limpio(nombre), limpio(primer_apellido));
        if nombre.is_empty() {
            return Err(ErrorDominio::Validacion {
                campo: "nombre",
                mensaje: "El nombre es obligatorio".into(),
            });
        }
        if primer_apellido.is_empty() {
            return Err(ErrorDominio::Validacion {
                campo: "primer_apellido",
                mensaje: "El primer apellido es obligatorio".into(),
            });
        }
        if let Some(r) = &rfc
            && (r.es_persona_moral() || r.as_str()[..10] != curp.as_str()[..10])
        {
            return Err(ErrorDominio::Validacion {
                campo: "rfc",
                mensaje: "El RFC no corresponde a la CURP".into(),
            });
        }
        Ok(NuevaPersonaFisica {
            nombre,
            primer_apellido,
            segundo_apellido: segundo_apellido.map(limpio).filter(|s| !s.is_empty()),
            fecha_nacimiento: curp.fecha_nacimiento(),
            sexo: curp.sexo(),
            curp,
            rfc,
        })
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct NuevaCuenta {
    pub persona: NuevaPersonaFisica,
    pub correo: Correo,
    pub celular: Celular,
    pub password_hash: String,
    /// Clave del rol (`seguridad.rol.clave`): de sistema o creado.
    pub rol: String,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum PropositoToken {
    VerificarCorreo,
    RecuperarPassword,
}

impl PropositoToken {
    pub fn as_str(self) -> &'static str {
        match self {
            Self::VerificarCorreo => "verificar_correo",
            Self::RecuperarPassword => "recuperar_password",
        }
    }

    pub fn vigencia(self) -> Duration {
        match self {
            Self::VerificarCorreo => Duration::hours(HORAS_VERIFICAR_CORREO),
            Self::RecuperarPassword => Duration::minutes(MINUTOS_RECUPERAR),
        }
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Sesion {
    pub id: Uuid,
    pub usuario_id: UsuarioId,
    pub ultimo_uso: DateTime<Utc>,
    pub expira: DateTime<Utc>,
    pub mfa_en: Option<DateTime<Utc>>,
    pub revocada: bool,
}

impl Sesion {
    pub fn vigente(&self, ahora: DateTime<Utc>) -> bool {
        !self.revocada && ahora < self.expira && ahora - self.ultimo_uso < Duration::minutes(MINUTOS_INACTIVIDAD)
    }

    /// El personal no hace nada sin segundo factor en esta sesión (RF-CTA-08).
    pub fn con_segundo_factor(&self) -> bool {
        self.mfa_en.is_some()
    }

    /// Acción sensible del ciudadano: segundo factor en los últimos 30 minutos.
    pub fn elevada(&self, ahora: DateTime<Utc>) -> bool {
        self.mfa_en
            .is_some_and(|m| ahora - m < Duration::minutes(MINUTOS_INACTIVIDAD))
    }
}

pub trait RepoCuentas {
    fn existe_curp(&mut self, curp: &Curp) -> impl Future<Output = ResultadoInfra<bool>> + Send;
    fn existe_correo(&mut self, correo: &Correo) -> impl Future<Output = ResultadoInfra<bool>> + Send;
    /// Inserta persona + usuario en la misma transacción.
    fn crear_cuenta(&mut self, cuenta: &NuevaCuenta) -> impl Future<Output = ResultadoInfra<UsuarioId>> + Send;
    fn por_correo(&mut self, correo: &Correo) -> impl Future<Output = ResultadoInfra<Option<Usuario>>> + Send;
    fn por_id(&mut self, id: UsuarioId) -> impl Future<Output = ResultadoInfra<Option<Usuario>>> + Send;
    /// Secreto TOTP ya cifrado por la aplicación.
    fn guardar_totp(&mut self, id: UsuarioId, cifrado: &[u8]) -> impl Future<Output = ResultadoInfra<()>> + Send;
    fn totp_de(&mut self, id: UsuarioId) -> impl Future<Output = ResultadoInfra<Option<Vec<u8>>>> + Send;
    /// Persiste intentos y bloqueo tras un login.
    fn guardar_acceso(&mut self, usuario: &Usuario) -> impl Future<Output = ResultadoInfra<()>> + Send;
    /// Guarda SOLO el sha256 del token.
    fn crear_token(
        &mut self,
        usuario_id: UsuarioId,
        proposito: PropositoToken,
        token_hash: [u8; 32],
        expira: DateTime<Utc>,
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
    /// Marca usado y devuelve el dueño si existía, no estaba usado y no expiró.
    fn consumir_token(
        &mut self,
        proposito: PropositoToken,
        token_hash: [u8; 32],
        ahora: DateTime<Utc>,
    ) -> impl Future<Output = ResultadoInfra<Option<UsuarioId>>> + Send;
    fn marcar_correo_verificado(&mut self, id: UsuarioId) -> impl Future<Output = ResultadoInfra<()>> + Send;
    fn cambiar_password(&mut self, id: UsuarioId, hash: &str) -> impl Future<Output = ResultadoInfra<()>> + Send;
}

pub trait RepoSesiones {
    fn crear(
        &mut self,
        usuario_id: UsuarioId,
        expira: DateTime<Utc>,
    ) -> impl Future<Output = ResultadoInfra<Uuid>> + Send;
    fn buscar(&mut self, id: Uuid) -> impl Future<Output = ResultadoInfra<Option<(Sesion, Actor)>>> + Send;
    fn tocar(&mut self, id: Uuid, ahora: DateTime<Utc>) -> impl Future<Output = ResultadoInfra<()>> + Send;
    fn elevar(&mut self, id: Uuid, ahora: DateTime<Utc>) -> impl Future<Output = ResultadoInfra<()>> + Send;
    fn revocar(&mut self, id: Uuid) -> impl Future<Output = ResultadoInfra<()>> + Send;
    /// Tras cambiar la contraseña: ninguna sesión vieja sigue viva.
    fn revocar_de_usuario(&mut self, usuario_id: UsuarioId) -> impl Future<Output = ResultadoInfra<()>> + Send;
    /// Permisos del rol de la cuenta (su clave real, no la base).
    fn permisos(&mut self, usuario_id: UsuarioId) -> impl Future<Output = ResultadoInfra<Vec<Permiso>>> + Send;
}

#[cfg(test)]
mod pruebas {
    use super::*;

    fn usuario() -> Usuario {
        Usuario {
            id: UsuarioId(1),
            persona_id: PersonaId(1),
            rol: Rol::Ciudadano,
            correo: Correo::nuevo("a@b.mx").unwrap(),
            password_hash: String::new(),
            estado: EstadoUsuario::Verificada,
            intentos_fallidos: 0,
            bloqueado_hasta: None,
            tiene_totp: false,
        }
    }

    #[test]
    fn bloqueo_al_quinto_fallo() {
        let ahora = DateTime::<Utc>::from_timestamp(1_800_000_000, 0).unwrap();
        let mut u = usuario();
        for _ in 0..4 {
            u.registrar_fallo(ahora);
        }
        assert!(u.puede_intentar(ahora).is_ok());
        u.registrar_fallo(ahora);
        assert!(u.puede_intentar(ahora).is_err());
        assert!(u.puede_intentar(ahora + Duration::minutes(16)).is_ok());
    }

    #[test]
    fn persona_fisica_coherente() {
        let curp = Curp::nueva("LOOA531113HTCPBN07").unwrap();
        let p = NuevaPersonaFisica::nueva(" andrés  manuel ", "lópez", Some(""), curp.clone(), None).unwrap();
        assert_eq!(p.nombre, "ANDRÉS MANUEL");
        assert_eq!(p.segundo_apellido, None);
        let rfc_ajeno = Rfc::nuevo("GODE561231GR8").unwrap();
        assert!(NuevaPersonaFisica::nueva("A", "B", None, curp.clone(), Some(rfc_ajeno)).is_err());
        let rfc_propio = Rfc::nuevo("LOOA531113AB1").unwrap();
        assert!(NuevaPersonaFisica::nueva("A", "B", None, curp, Some(rfc_propio)).is_ok());
    }

    #[test]
    fn sesion_por_inactividad() {
        let t0 = DateTime::<Utc>::from_timestamp(1_800_000_000, 0).unwrap();
        let s = Sesion {
            id: Uuid::nil(),
            usuario_id: UsuarioId(1),
            ultimo_uso: t0,
            expira: t0 + Duration::hours(12),
            mfa_en: None,
            revocada: false,
        };
        assert!(s.vigente(t0 + Duration::minutes(29)));
        assert!(!s.vigente(t0 + Duration::minutes(31)));
        assert!(!s.elevada(t0));
    }
}
