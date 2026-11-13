//! Casos de uso de cuentas. Genéricos sobre los puertos: se prueban con dobles.

use catastro_core::compartido::{Resultado, UsuarioId};
use catastro_core::cuentas::{NuevaCuenta, PropositoToken, RepoCuentas};
use catastro_core::puertos::{
    Aleatorio, Almacen, ColaTrabajo, HashContrasenas, MensajeCorreo, Reloj, Trabajo, Transaccion,
};
use catastro_core::{Contexto, ErrorDominio, Rol};

use super::modelo::Registro;
use crate::infra::sha256;

pub struct Puertos<'a, A, H, R, T> {
    pub almacen: &'a A,
    pub hash: &'a H,
    pub azar: &'a R,
    pub reloj: &'a T,
    pub url_publica: &'a str,
}

/// RF-CTA-01/03/04: cuenta pendiente + token de verificación + correo en la cola.
pub async fn registrar<A, H, R, T>(p: &Puertos<'_, A, H, R, T>, ctx: &Contexto, r: Registro) -> Resultado<UsuarioId>
where
    A: Almacen,
    A::Tx: RepoCuentas + ColaTrabajo,
    H: HashContrasenas,
    R: Aleatorio,
    T: Reloj,
{
    // Argon2 antes de abrir la transacción: no se retiene una conexión mientras se hashea.
    let password_hash = p.hash.hashear(&r.contrasena).await?;

    let mut tx = p.almacen.iniciar(ctx).await?;
    if tx.existe_curp(&r.persona.curp).await? {
        return Err(ErrorDominio::Conflicto("Ya existe una cuenta con esta CURP".into()));
    }
    if tx.existe_correo(&r.correo).await? {
        return Err(ErrorDominio::Conflicto("Ya existe una cuenta con este correo".into()));
    }
    // ponytail: dos registros simultáneos con la misma CURP chocan en el UNIQUE y dan 500;
    // traducir la violación a 409 si llega a pasar en la práctica.
    let id = tx
        .crear_cuenta(&NuevaCuenta {
            persona: r.persona,
            correo: r.correo.clone(),
            celular: r.celular,
            password_hash,
            rol: Rol::Ciudadano,
        })
        .await?;

    let token = p.azar.token();
    let proposito = PropositoToken::VerificarCorreo;
    tx.crear_token(id, proposito, sha256(&token), p.reloj.ahora() + proposito.vigencia())
        .await?;
    let enlace = format!("{}/verificar-correo?token={token}", p.url_publica);
    let correo = MensajeCorreo {
        para: r.correo,
        asunto: "Verifica tu correo · Catastro de Coatzacoalcos".into(),
        html: format!(
            "<p>Para activar tu cuenta abre este enlace (vence en 24 horas):</p>\
             <p><a href=\"{enlace}\">{enlace}</a></p>\
             <p>Si no creaste esta cuenta, ignora este correo.</p>\
             <p><small>PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL</small></p>"
        ),
    };
    tx.encolar(&Trabajo::EnviarCorreo(correo), None).await?;
    tx.confirmar().await?;
    Ok(id)
}

/// RF-CTA-04: el enlace del correo activa la cuenta. Un solo uso, 24 h.
pub async fn verificar_correo<A, T>(almacen: &A, reloj: &T, ctx: &Contexto, token: &str) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoCuentas,
    T: Reloj,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let id = tx
        .consumir_token(PropositoToken::VerificarCorreo, sha256(token.trim()), reloj.ahora())
        .await?
        .ok_or(ErrorDominio::Validacion {
            campo: "token",
            mensaje: "El enlace no es válido o ya venció".into(),
        })?;
    tx.marcar_correo_verificado(id).await?;
    tx.confirmar().await?;
    Ok(())
}
