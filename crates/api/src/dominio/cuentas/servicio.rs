//! Casos de uso de cuentas. Genéricos sobre los puertos: se prueban con dobles.

use catastro_core::administracion::RepoAdministracion;
use catastro_core::compartido::{Resultado, UsuarioId};
use catastro_core::cuentas::{EstadoUsuario, NuevaCuenta, PropositoToken, RepoCuentas, RepoSesiones};
use catastro_core::puertos::{
    Aleatorio, Almacen, ColaTrabajo, ErrorInfra, HashContrasenas, Reloj, Trabajo, Transaccion,
};
use catastro_core::{Contexto, Contrasena, Correo, ErrorDominio, Rol};
use chrono::Duration;
use uuid::Uuid;

use super::modelo::Registro;
use crate::correos;
use crate::infra::sha256;
use crate::infra::totp::Totp;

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
            rol: Rol::Ciudadano.as_str().into(),
        })
        .await?;

    let token = p.azar.token();
    let proposito = PropositoToken::VerificarCorreo;
    tx.crear_token(id, proposito, sha256(&token), p.reloj.ahora() + proposito.vigencia())
        .await?;
    let enlace = format!("{}/verificar-correo?token={token}", p.url_publica);
    let correo = correos::verificacion(r.correo, &enlace);
    tx.encolar(&Trabajo::EnviarCorreo(correo), None).await?;
    tx.confirmar().await?;
    Ok(id)
}

/// RF-ADM-01: el administrador da de alta una cuenta del personal. Sin contraseña
/// utilizable: llega un enlace de 72 h para elegirla (mismo flujo que restablecer).
pub async fn alta_personal<A, H, R, T>(
    p: &Puertos<'_, A, H, R, T>,
    ctx: &Contexto,
    r: Registro,
    clave_rol: &str,
) -> Resultado<UsuarioId>
where
    A: Almacen,
    A::Tx: RepoCuentas + ColaTrabajo + RepoAdministracion,
    H: HashContrasenas,
    R: Aleatorio,
    T: Reloj,
{
    // `r.contrasena` es aleatoria y nadie la conoce: la cuenta no entra hasta usar el enlace.
    let password_hash = p.hash.hashear(&r.contrasena).await?;
    let mut tx = p.almacen.iniciar(ctx).await?;
    let rol = tx
        .roles()
        .await?
        .into_iter()
        .find(|x| x.clave == clave_rol.trim())
        .ok_or_else(|| ErrorDominio::en("rol", "Rol desconocido"))?;
    if !rol.base.es_personal() {
        return Err(ErrorDominio::en("rol", "Solo se dan de alta cuentas del personal"));
    }
    if tx.existe_curp(&r.persona.curp).await? {
        return Err(ErrorDominio::Conflicto("Ya existe una cuenta con esta CURP".into()));
    }
    if tx.existe_correo(&r.correo).await? {
        return Err(ErrorDominio::Conflicto("Ya existe una cuenta con este correo".into()));
    }
    let id = tx
        .crear_cuenta(&NuevaCuenta {
            persona: r.persona,
            correo: r.correo.clone(),
            celular: r.celular,
            password_hash,
            rol: rol.clave,
        })
        .await?;
    // El correo se prueba al usar el enlace, que solo llega ahí.
    tx.marcar_correo_verificado(id).await?;
    let token = p.azar.token();
    tx.crear_token(
        id,
        PropositoToken::RecuperarPassword,
        sha256(&token),
        p.reloj.ahora() + Duration::hours(72),
    )
    .await?;
    let enlace = format!("{}/restablecer?token={token}", p.url_publica);
    tx.encolar(
        &Trabajo::EnviarCorreo(correos::invitacion(r.correo, &rol.nombre, &enlace)),
        None,
    )
    .await?;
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
    let mensaje = correos::recuperacion(usuario.correo, &enlace);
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

fn unix<T: Reloj>(reloj: &T) -> u64 {
    u64::try_from(reloj.ahora().timestamp()).unwrap_or_default()
}

/// RF-CTA-08 paso 1: secreto nuevo para el QR. No se guarda hasta confirmarlo.
pub async fn iniciar_totp<A>(almacen: &A, ctx: &Contexto, usuario_id: UsuarioId) -> Resultado<(String, String)>
where
    A: Almacen,
    A::Tx: RepoCuentas,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let u = tx
        .por_id(usuario_id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("usuario"))?;
    if u.tiene_totp {
        return Err(ErrorDominio::Conflicto("Ya tienes un segundo factor activo".into()));
    }
    Ok(Totp::nuevo_secreto(u.correo.as_str()))
}

/// RF-CTA-08 paso 2: el primer código válido guarda el secreto (cifrado) y eleva la sesión.
pub async fn confirmar_totp<A, T>(
    almacen: &A,
    totp: &Totp,
    reloj: &T,
    ctx: &Contexto,
    sesion_id: Uuid,
    secreto: &str,
    codigo: &str,
) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoCuentas + RepoSesiones,
    T: Reloj,
{
    let usuario_id = ctx.actor()?.usuario_id;
    let mut tx = almacen.iniciar(ctx).await?;
    let u = tx
        .por_id(usuario_id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("usuario"))?;
    if u.tiene_totp {
        return Err(ErrorDominio::Conflicto("Ya tienes un segundo factor activo".into()));
    }
    let valido = Totp::verificar(secreto, codigo.trim(), unix(reloj)).map_err(|e| ErrorDominio::en("secreto", e))?;
    if !valido {
        return Err(ErrorDominio::Validacion {
            campo: "codigo",
            mensaje: "El código no es correcto".into(),
        });
    }
    tx.guardar_totp(usuario_id, &totp.cifrar(secreto).map_err(ErrorInfra::de)?)
        .await?;
    tx.elevar(sesion_id, reloj.ahora()).await?;
    tx.confirmar().await?;
    Ok(())
}

/// Código de la app autenticadora: eleva la sesión. Los fallos cuentan para el bloqueo de 5.
// ponytail: no se impide reusar el mismo código dentro de su ventana de 30 s; guardar el
// último paso usado si se exige protección contra repetición.
pub async fn verificar_segundo_factor<A, T>(
    almacen: &A,
    totp: &Totp,
    reloj: &T,
    ctx: &Contexto,
    sesion_id: Uuid,
    codigo: &str,
) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoCuentas + RepoSesiones,
    T: Reloj,
{
    let usuario_id = ctx.actor()?.usuario_id;
    let ahora = reloj.ahora();
    let mut tx = almacen.iniciar(ctx).await?;
    let mut u = tx
        .por_id(usuario_id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("usuario"))?;
    u.puede_intentar(ahora)?;
    let cifrado = tx
        .totp_de(usuario_id)
        .await?
        .ok_or(ErrorDominio::Conflicto("Primero activa tu segundo factor".into()))?;
    let secreto = totp.descifrar(&cifrado).map_err(ErrorInfra::de)?;
    if !Totp::verificar(&secreto, codigo.trim(), unix(reloj)).map_err(ErrorInfra::de)? {
        u.registrar_fallo(ahora);
        tx.guardar_acceso(&u).await?;
        tx.confirmar().await?;
        return Err(ErrorDominio::Validacion {
            campo: "codigo",
            mensaje: "El código no es correcto".into(),
        });
    }
    u.registrar_exito();
    tx.guardar_acceso(&u).await?;
    tx.elevar(sesion_id, ahora).await?;
    tx.confirmar().await?;
    Ok(())
}
