//! Casos de uso de cuentas. Genéricos sobre los puertos: se prueban con dobles.

use catastro_core::compartido::{Resultado, UsuarioId};
use catastro_core::cuentas::{EstadoUsuario, NuevaCuenta, PropositoToken, RepoCuentas, RepoSesiones};
use catastro_core::puertos::{
    Aleatorio, Almacen, ColaTrabajo, HashContrasenas, MensajeCorreo, Reloj, Trabajo, Transaccion,
};
use catastro_core::{Contexto, Contrasena, Correo, ErrorDominio, Rol};
use chrono::Duration;
use uuid::Uuid;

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

/// Duración máxima de una sesión; la inactividad la corta antes (30 min).
pub const HORAS_SESION: i64 = 12;

/// Login (RF-CTA-03/06). Mismo error para "no existe" y "contraseña mala".
pub async fn iniciar_sesion<A, H, T>(
    almacen: &A,
    hash: &H,
    reloj: &T,
    ctx: &Contexto,
    correo: &Correo,
    contrasena: &Contrasena,
) -> Resultado<Uuid>
where
    A: Almacen,
    A::Tx: RepoCuentas + RepoSesiones,
    H: HashContrasenas,
    T: Reloj,
{
    let ahora = reloj.ahora();
    // ponytail: Argon2 verifica con la transacción abierta (~50 ms en release); separar en dos
    // transacciones si la carga de login lo pide.
    let mut tx = almacen.iniciar(ctx).await?;
    let Some(mut usuario) = tx.por_correo(correo).await? else {
        // Gasta lo mismo que un intento real para no revelar qué correos existen.
        hash.hashear(contrasena).await?;
        return Err(ErrorDominio::NoAutenticado);
    };
    usuario.puede_intentar(ahora)?;
    if !hash.verificar(contrasena, &usuario.password_hash).await? {
        usuario.registrar_fallo(ahora);
        tx.guardar_acceso(&usuario).await?;
        tx.confirmar().await?; // el fallo cuenta aunque se responda error
        return Err(ErrorDominio::NoAutenticado);
    }
    if usuario.estado == EstadoUsuario::Pendiente {
        return Err(ErrorDominio::Prohibido("verifica tu correo antes de iniciar sesión"));
    }
    // ponytail: TOTP del personal (RF-CTA-08) aún no; la sesión nace sin elevar.
    usuario.registrar_exito();
    tx.guardar_acceso(&usuario).await?;
    let sesion = tx.crear(usuario.id, ahora + Duration::hours(HORAS_SESION)).await?;
    tx.confirmar().await?;
    Ok(sesion)
}

pub async fn cerrar_sesion<A>(almacen: &A, ctx: &Contexto, sesion: Uuid) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoSesiones,
{
    let mut tx = almacen.iniciar(ctx).await?;
    tx.revocar(sesion).await?;
    tx.confirmar().await?;
    Ok(())
}

/// RF-CTA-07: si el correo existe, manda un enlace de 30 min. La respuesta es
/// la misma exista o no, para no revelar qué correos tienen cuenta.
pub async fn solicitar_recuperacion<A, H, R, T>(
    p: &Puertos<'_, A, H, R, T>,
    ctx: &Contexto,
    correo: &Correo,
) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoCuentas + ColaTrabajo,
    R: Aleatorio,
    T: Reloj,
{
    let mut tx = p.almacen.iniciar(ctx).await?;
    let Some(usuario) = tx.por_correo(correo).await? else {
        return Ok(());
    };
    let token = p.azar.token();
    let proposito = PropositoToken::RecuperarPassword;
    tx.crear_token(
        usuario.id,
        proposito,
        sha256(&token),
        p.reloj.ahora() + proposito.vigencia(),
    )
    .await?;
    let enlace = format!("{}/restablecer?token={token}", p.url_publica);
    let mensaje = MensajeCorreo {
        para: usuario.correo,
        asunto: "Restablece tu contraseña · Catastro de Coatzacoalcos".into(),
        html: format!(
            "<p>Para elegir una contraseña nueva abre este enlace (vence en 30 minutos):</p>\
             <p><a href=\"{enlace}\">{enlace}</a></p>\
             <p>Si no lo pediste, ignora este correo: tu contraseña no cambia.</p>\
             <p><small>PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL</small></p>"
        ),
    };
    tx.encolar(&Trabajo::EnviarCorreo(mensaje), None).await?;
    tx.confirmar().await?;
    Ok(())
}

/// Cambia la contraseña con el token, desbloquea y revoca todas las sesiones.
pub async fn restablecer<A, H, R, T>(
    p: &Puertos<'_, A, H, R, T>,
    ctx: &Contexto,
    token: &str,
    contrasena: &Contrasena,
) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoCuentas + RepoSesiones,
    H: HashContrasenas,
    T: Reloj,
{
    let hash = p.hash.hashear(contrasena).await?;
    let mut tx = p.almacen.iniciar(ctx).await?;
    let id = tx
        .consumir_token(PropositoToken::RecuperarPassword, sha256(token.trim()), p.reloj.ahora())
        .await?
        .ok_or(ErrorDominio::Validacion {
            campo: "token",
            mensaje: "El enlace no es válido o ya venció".into(),
        })?;
    tx.cambiar_password(id, &hash).await?;
    tx.revocar_de_usuario(id).await?;
    tx.confirmar().await?;
    Ok(())
}
