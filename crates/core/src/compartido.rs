//! Núcleo compartido: errores, roles, permisos, actor e identificadores.

use std::fmt;
use std::str::FromStr;

use uuid::Uuid;

use crate::puertos::ErrorInfra;
use crate::valores::ErrorValor;

id!(
    UsuarioId,
    PersonaId,
    PredioId,
    TramiteId,
    DocumentoId,
    OrdenPagoId,
    PagoId,
    NotariaId,
    TrabajoId,
    WebhookId
);

/// Errores del dominio. La API los traduce a `problem+json`:
/// Validacion → 422, NoEncontrado → 404, NoAutenticado → 401, Prohibido/SeparacionFunciones → 403,
/// TransicionInvalida/Conflicto → 409, DemasiadosIntentos → 429, Infra → 500.
#[derive(Debug, thiserror::Error)]
pub enum ErrorDominio {
    #[error("{campo}: {mensaje}")]
    Validacion { campo: &'static str, mensaje: String },
    #[error("no se encontró {0}")]
    NoEncontrado(&'static str),
    #[error("{entidad}: no se puede «{evento}» en estado «{estado}»")]
    TransicionInvalida {
        entidad: &'static str,
        estado: &'static str,
        evento: &'static str,
    },
    /// Credenciales malas o sesión ausente: el mismo mensaje para no revelar cuál.
    #[error("no autenticado")]
    NoAutenticado,
    #[error("sin permiso: {0}")]
    Prohibido(&'static str),
    /// ERS §4.2: quien captura no autoriza, el editor no autoriza sus trazos…
    #[error("separación de funciones: {0}")]
    SeparacionFunciones(&'static str),
    #[error("conflicto: {0}")]
    Conflicto(String),
    /// Límite de intentos (vinculación de predios): 429.
    #[error("demasiados intentos: {0}")]
    DemasiadosIntentos(&'static str),
    #[error(transparent)]
    Infra(#[from] ErrorInfra),
}

impl ErrorDominio {
    /// Ata un error de value object al campo del formulario que lo produjo.
    pub fn en(campo: &'static str, error: impl fmt::Display) -> Self {
        ErrorDominio::Validacion {
            campo,
            mensaje: error.to_string(),
        }
    }
}

pub type Resultado<T> = Result<T, ErrorDominio>;

/// Página de un listado (1-based). Se acota al construir: nadie pide 10,000 renglones.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Pagina {
    pagina: u32,
    por_pagina: u32,
}

impl Pagina {
    pub const MAXIMO: u32 = 100;

    pub fn nueva(pagina: Option<u32>, por_pagina: Option<u32>) -> Self {
        Pagina {
            pagina: pagina.unwrap_or(1).max(1),
            por_pagina: por_pagina.unwrap_or(20).clamp(1, Self::MAXIMO),
        }
    }

    pub fn limite(self) -> i64 {
        i64::from(self.por_pagina)
    }

    pub fn desplazamiento(self) -> i64 {
        i64::from(self.pagina - 1) * i64::from(self.por_pagina)
    }
}

enum_bd! {
    /// Los 8 roles de la ERS §4 (`seguridad.rol.clave`).
    pub enum Rol {
        Ciudadano => "CIU",
        Notaria => "NOT",
        Ventanilla => "VEN",
        Editor => "EDI",
        Director => "DIR",
        Cajero => "CAJ",
        Analista => "ANA",
        Administrador => "ADM",
    }
}

impl Rol {
    /// Personal del Ayuntamiento: TOTP obligatorio (RF-CTA-08).
    pub fn es_personal(self) -> bool {
        !matches!(self, Rol::Ciudadano | Rol::Notaria)
    }

    /// Nombre para personas (correos, pantallas).
    pub fn nombre(self) -> &'static str {
        match self {
            Rol::Ciudadano => "Ciudadano",
            Rol::Notaria => "Notaría",
            Rol::Ventanilla => "Ventanilla",
            Rol::Editor => "Editor cartográfico",
            Rol::Director => "Director",
            Rol::Cajero => "Caja",
            Rol::Analista => "Analista",
            Rol::Administrador => "Administrador",
        }
    }
}

/// Permiso `recurso:accion:alcance` (ERS §4.3), p. ej. `predio:leer:propios`.
#[derive(Debug, Clone, PartialEq, Eq, Hash)]
pub struct Permiso {
    pub recurso: String,
    pub accion: String,
    pub alcance: String,
}

impl FromStr for Permiso {
    type Err = ErrorValor;
    fn from_str(s: &str) -> Result<Self, Self::Err> {
        let mut partes = s.split(':');
        match (partes.next(), partes.next(), partes.next(), partes.next()) {
            (Some(r), Some(a), Some(al), None) if [r, a, al].iter().all(|p| !p.is_empty()) => Ok(Permiso {
                recurso: r.into(),
                accion: a.into(),
                alcance: al.into(),
            }),
            _ => Err(ErrorValor("el permiso debe tener la forma recurso:accion:alcance")),
        }
    }
}

impl fmt::Display for Permiso {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "{}:{}:{}", self.recurso, self.accion, self.alcance)
    }
}

/// Quién actúa. Lo arma la sesión; el dominio nunca lo deduce.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Actor {
    pub usuario_id: UsuarioId,
    pub persona_id: PersonaId,
    pub rol: Rol,
}

/// Contexto de un trámite: viaja a la transacción (`set_config` de RLS y bitácora).
#[derive(Debug, Clone)]
pub struct Contexto {
    /// `None` = el sistema (worker, webhook).
    pub actor: Option<Actor>,
    pub request_id: Uuid,
}

impl Contexto {
    pub fn actor(&self) -> Resultado<&Actor> {
        self.actor.as_ref().ok_or(ErrorDominio::Prohibido("se requiere sesión"))
    }

    /// Exige uno de los roles dados.
    pub fn exigir_rol(&self, roles: &[Rol]) -> Resultado<&Actor> {
        let actor = self.actor()?;
        if roles.contains(&actor.rol) {
            Ok(actor)
        } else {
            Err(ErrorDominio::Prohibido("rol no autorizado"))
        }
    }
}

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn pagina_acotada() {
        let p = Pagina::nueva(Some(3), Some(500));
        assert_eq!((p.limite(), p.desplazamiento()), (100, 200));
        let p = Pagina::nueva(Some(0), None);
        assert_eq!((p.limite(), p.desplazamiento()), (20, 0));
    }

    #[test]
    fn permiso_ida_y_vuelta() {
        let p: Permiso = "predio:leer:propios".parse().unwrap();
        assert_eq!(p.alcance, "propios");
        assert_eq!(p.to_string(), "predio:leer:propios");
        assert!("predio:leer".parse::<Permiso>().is_err());
        assert!("a:b:c:d".parse::<Permiso>().is_err());
    }

    #[test]
    fn roles_con_las_claves_de_la_bd() {
        assert_eq!("DIR".parse::<Rol>().unwrap(), Rol::Director);
        assert_eq!(Rol::TODOS.len(), 8);
        assert!(Rol::Ventanilla.es_personal() && !Rol::Ciudadano.es_personal());
    }
}
