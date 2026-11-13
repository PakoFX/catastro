//! DTOs de cuentas. Lo que entra se convierte en value objects; si algo no
//! es válido se responden TODOS los campos con error a la vez.

use std::collections::BTreeMap;

use catastro_core::cuentas::NuevaPersonaFisica;
use catastro_core::{Celular, Contrasena, Correo, Curp, ErrorDominio, Rfc};
use serde::{Deserialize, Serialize};
use utoipa::ToSchema;

/// Registro de persona física (RF-CTA-01).
#[derive(Deserialize, ToSchema)]
pub struct SolicitudRegistro {
    #[schema(example = "Ana")]
    pub nombre: String,
    #[schema(example = "Pérez")]
    pub primer_apellido: String,
    pub segundo_apellido: Option<String>,
    #[schema(example = "PEXA900101MVZRRN09")]
    pub curp: String,
    pub rfc: Option<String>,
    #[schema(example = "ana@correo.mx")]
    pub correo: String,
    #[schema(example = "229 123 4567")]
    pub celular: String,
    /// Al menos 12 caracteres.
    #[schema(min_length = 12, max_length = 128)]
    pub contrasena: String,
}

pub struct Registro {
    pub persona: NuevaPersonaFisica,
    pub correo: Correo,
    pub celular: Celular,
    pub contrasena: Contrasena,
}

impl SolicitudRegistro {
    pub fn validar(self) -> Result<Registro, BTreeMap<String, String>> {
        let mut errores = BTreeMap::new();
        let mut campo = |nombre: &str, r: Result<(), String>| {
            if let Err(e) = r {
                errores.insert(nombre.to_owned(), e);
            }
        };
        let curp = Curp::nueva(&self.curp);
        campo("curp", curp.as_ref().map(|_| ()).map_err(ToString::to_string));
        let rfc = self
            .rfc
            .as_deref()
            .filter(|r| !r.trim().is_empty())
            .map(Rfc::nuevo)
            .transpose();
        campo("rfc", rfc.as_ref().map(|_| ()).map_err(ToString::to_string));
        let correo = Correo::nuevo(&self.correo);
        campo("correo", correo.as_ref().map(|_| ()).map_err(ToString::to_string));
        let celular = Celular::nuevo(&self.celular);
        campo("celular", celular.as_ref().map(|_| ()).map_err(ToString::to_string));
        let contrasena = Contrasena::nueva(self.contrasena);
        campo(
            "contrasena",
            contrasena.as_ref().map(|_| ()).map_err(ToString::to_string),
        );

        let (Ok(curp), Ok(rfc), Ok(correo), Ok(celular), Ok(contrasena)) = (curp, rfc, correo, celular, contrasena)
        else {
            return Err(errores);
        };
        let persona = NuevaPersonaFisica::nueva(
            &self.nombre,
            &self.primer_apellido,
            self.segundo_apellido.as_deref(),
            curp,
            rfc,
        )
        .map_err(|e| match e {
            ErrorDominio::Validacion { campo, mensaje } => BTreeMap::from([(campo.to_owned(), mensaje)]),
            otro => BTreeMap::from([("persona".to_owned(), otro.to_string())]),
        })?;
        Ok(Registro {
            persona,
            correo,
            celular,
            contrasena,
        })
    }
}

#[derive(Serialize, ToSchema)]
pub struct CuentaCreada {
    #[schema(example = "pendiente")]
    pub estado: &'static str,
    #[schema(example = "Te enviamos un enlace para verificar tu correo; vence en 24 horas.")]
    pub mensaje: &'static str,
}

#[derive(Deserialize, ToSchema)]
pub struct SolicitudVerificacion {
    /// El que llegó en el enlace del correo.
    pub token: String,
}

#[derive(Deserialize, ToSchema)]
pub struct SolicitudSesion {
    #[schema(example = "ana@correo.mx")]
    pub correo: String,
    pub contrasena: String,
}

#[derive(Serialize, ToSchema)]
pub struct SesionActual {
    #[schema(example = "CIU")]
    pub rol: &'static str,
    /// Segundo factor reciente (acciones sensibles del ciudadano).
    pub elevada: bool,
    /// TOTP confirmado en esta sesión; sin él el personal no puede operar.
    pub segundo_factor: bool,
    #[schema(example = json!(["predio:ver:propios", "tramite:solicitar:propios"]))]
    pub permisos: Vec<String>,
}

#[derive(Deserialize, ToSchema)]
pub struct SolicitudRecuperacion {
    #[schema(example = "ana@correo.mx")]
    pub correo: String,
}

#[derive(Deserialize, ToSchema)]
pub struct SolicitudRestablecer {
    pub token: String,
    #[schema(min_length = 12, max_length = 128)]
    pub contrasena: String,
}

#[derive(Serialize, ToSchema)]
pub struct NuevoTotp {
    /// Secreto en base32 (captura manual).
    pub secreto: String,
    /// URI `otpauth://` para mostrar como QR.
    pub uri: String,
}

#[derive(Deserialize, ToSchema)]
pub struct ConfirmarTotp {
    pub secreto: String,
    #[schema(example = "123456")]
    pub codigo: String,
}

#[derive(Deserialize, ToSchema)]
pub struct CodigoTotp {
    #[schema(example = "123456")]
    pub codigo: String,
}
