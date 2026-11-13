//! Cuentas y acceso (RF-CTA).

pub mod modelo;
pub mod servicio;

use axum::Json;
use axum::extract::State;
use axum::http::{HeaderMap, HeaderValue, StatusCode, header};
use catastro_core::{Contrasena, Correo, ErrorDominio};
use utoipa_axum::{router::OpenApiRouter, routes};

use crate::app::AppState;
use crate::error::{AppError, Problema, Resultado};
use crate::infra::argon::Argon;
use crate::infra::postgres::Pg;
use crate::infra::{AleatorioSo, RelojSistema};
use crate::sesion::{COOKIE, RequestId, Sesion};
use modelo::{
    CodigoTotp, ConfirmarTotp, CuentaCreada, NuevoTotp, SesionActual, SolicitudRecuperacion, SolicitudRegistro,
    SolicitudRestablecer, SolicitudSesion, SolicitudVerificacion,
};
use servicio::Puertos;

pub fn router() -> OpenApiRouter<AppState> {
    OpenApiRouter::new()
        .routes(routes!(registrar))
        .routes(routes!(verificar_correo))
        .routes(routes!(iniciar_sesion))
        .routes(routes!(sesion_actual, cerrar_sesion))
        .routes(routes!(solicitar_recuperacion))
        .routes(routes!(restablecer))
        .routes(routes!(iniciar_totp, confirmar_totp))
        .routes(routes!(segundo_factor))
}

/// Registro de ciudadano. La cuenta queda pendiente hasta verificar el correo.
#[utoipa::path(
    post, path = "/cuentas", tag = "cuentas", request_body = SolicitudRegistro,
    responses(
        (status = 201, body = CuentaCreada),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "CURP o correo ya registrados"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Datos por corregir"),
    )
)]
async fn registrar(
    State(estado): State<AppState>,
    RequestId(ctx): RequestId,
    Json(solicitud): Json<SolicitudRegistro>,
) -> Resultado<(StatusCode, Json<CuentaCreada>)> {
    let registro = solicitud.validar().map_err(AppError::Validacion)?;
    let puertos = Puertos {
        almacen: &Pg(estado.pool.clone()),
        hash: &Argon,
        azar: &AleatorioSo,
        reloj: &RelojSistema,
        url_publica: &estado.url_publica,
    };
    servicio::registrar(&puertos, &ctx, registro).await?;
    Ok((
        StatusCode::CREATED,
        Json(CuentaCreada {
            estado: "pendiente",
            mensaje: "Te enviamos un enlace para verificar tu correo; vence en 24 horas.",
        }),
    ))
}

/// Verifica el correo con el token del enlace (24 h, un solo uso).
#[utoipa::path(
    post, path = "/cuentas/verificar-correo", tag = "cuentas", request_body = SolicitudVerificacion,
    responses(
        (status = 204, description = "Correo verificado; ya puede iniciar sesión"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Enlace inválido, usado o vencido"),
    )
)]
async fn verificar_correo(
    State(estado): State<AppState>,
    RequestId(ctx): RequestId,
    Json(s): Json<SolicitudVerificacion>,
) -> Resultado<StatusCode> {
    servicio::verificar_correo(&Pg(estado.pool.clone()), &RelojSistema, &ctx, &s.token).await?;
    Ok(StatusCode::NO_CONTENT)
}

fn cookie(valor: &str, max_age: i64) -> HeaderMap {
    let c = format!("{COOKIE}={valor}; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age={max_age}");
    let mut h = HeaderMap::new();
    if let Ok(v) = HeaderValue::from_str(&c) {
        h.insert(header::SET_COOKIE, v);
    }
    h
}

/// Inicia sesión: cookie `HttpOnly` + `SameSite=Strict`. 5 fallos bloquean 15 min.
#[utoipa::path(
    post, path = "/sesiones", tag = "cuentas", request_body = SolicitudSesion,
    responses(
        (status = 204, description = "Sesión iniciada (cookie `catastro_sesion`)"),
        (status = 401, body = Problema, content_type = "application/problem+json", description = "Correo o contraseña incorrectos"),
        (status = 403, body = Problema, content_type = "application/problem+json", description = "Cuenta bloqueada o sin verificar"),
    )
)]
async fn iniciar_sesion(
    State(estado): State<AppState>,
    RequestId(ctx): RequestId,
    Json(s): Json<SolicitudSesion>,
) -> Resultado<(StatusCode, HeaderMap)> {
    // Un formato inválido es un intento fallido más, sin pistas.
    let (Ok(correo), Ok(contrasena)) = (Correo::nuevo(&s.correo), Contrasena::nueva(s.contrasena)) else {
        return Err(ErrorDominio::NoAutenticado.into());
    };
    let id = servicio::iniciar_sesion(
        &Pg(estado.pool.clone()),
        &Argon,
        &RelojSistema,
        &ctx,
        &correo,
        &contrasena,
    )
    .await?;
    Ok((
        StatusCode::NO_CONTENT,
        cookie(&id.to_string(), servicio::HORAS_SESION * 3600),
    ))
}

/// Rol y permisos de quien está en sesión (la web arma su menú con esto).
#[utoipa::path(
    get, path = "/sesiones/actual", tag = "cuentas",
    responses(
        (status = 200, body = SesionActual),
        (status = 401, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn sesion_actual(s: Sesion) -> Json<SesionActual> {
    Json(SesionActual {
        rol: s.actor().rol.as_str(),
        elevada: s.elevada,
        segundo_factor: s.segundo_factor,
        permisos: s.permisos.iter().map(ToString::to_string).collect(),
    })
}

/// Cierra la sesión y borra la cookie.
#[utoipa::path(
    delete, path = "/sesiones/actual", tag = "cuentas",
    responses(
        (status = 204, description = "Sesión cerrada"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn cerrar_sesion(State(estado): State<AppState>, s: Sesion) -> Resultado<(StatusCode, HeaderMap)> {
    servicio::cerrar_sesion(&Pg(estado.pool.clone()), &s.ctx, s.id).await?;
    Ok((StatusCode::NO_CONTENT, cookie("", 0)))
}

/// Pide el enlace para restablecer la contraseña. Siempre 202: no revela si el correo existe.
#[utoipa::path(
    post, path = "/cuentas/recuperar", tag = "cuentas", request_body = SolicitudRecuperacion,
    responses((status = 202, description = "Si el correo tiene cuenta, se envió un enlace de 30 minutos"))
)]
async fn solicitar_recuperacion(
    State(estado): State<AppState>,
    RequestId(ctx): RequestId,
    Json(s): Json<SolicitudRecuperacion>,
) -> Resultado<StatusCode> {
    if let Ok(correo) = Correo::nuevo(&s.correo) {
        let pg = Pg(estado.pool.clone());
        let puertos = Puertos {
            almacen: &pg,
            hash: &Argon,
            azar: &AleatorioSo,
            reloj: &RelojSistema,
            url_publica: &estado.url_publica,
        };
        servicio::solicitar_recuperacion(&puertos, &ctx, &correo).await?;
    }
    Ok(StatusCode::ACCEPTED)
}

/// Fija la contraseña nueva con el token del enlace y cierra todas las sesiones.
#[utoipa::path(
    post, path = "/cuentas/restablecer", tag = "cuentas", request_body = SolicitudRestablecer,
    responses(
        (status = 204, description = "Contraseña cambiada; las sesiones anteriores se cerraron"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Enlace inválido o contraseña corta"),
    )
)]
async fn restablecer(
    State(estado): State<AppState>,
    RequestId(ctx): RequestId,
    Json(s): Json<SolicitudRestablecer>,
) -> Resultado<StatusCode> {
    let contrasena = Contrasena::nueva(s.contrasena).map_err(|e| ErrorDominio::en("contrasena", e))?;
    let pg = Pg(estado.pool.clone());
    let puertos = Puertos {
        almacen: &pg,
        hash: &Argon,
        azar: &AleatorioSo,
        reloj: &RelojSistema,
        url_publica: &estado.url_publica,
    };
    servicio::restablecer(&puertos, &ctx, &s.token, &contrasena).await?;
    Ok(StatusCode::NO_CONTENT)
}

/// Genera un secreto TOTP para enrolar la app autenticadora (aún no se guarda).
#[utoipa::path(
    post, path = "/sesiones/actual/totp", tag = "cuentas",
    responses(
        (status = 200, body = NuevoTotp),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Ya tiene TOTP"),
    )
)]
async fn iniciar_totp(State(estado): State<AppState>, s: Sesion) -> Resultado<Json<NuevoTotp>> {
    let (secreto, uri) = servicio::iniciar_totp(&Pg(estado.pool.clone()), &s.ctx, s.actor().usuario_id).await?;
    Ok(Json(NuevoTotp { secreto, uri }))
}

/// Confirma el enrolamiento con el primer código y eleva la sesión.
#[utoipa::path(
    put, path = "/sesiones/actual/totp", tag = "cuentas", request_body = ConfirmarTotp,
    responses(
        (status = 204, description = "TOTP activo y sesión con segundo factor"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Ya tiene TOTP"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Código incorrecto"),
    )
)]
async fn confirmar_totp(
    State(estado): State<AppState>,
    s: Sesion,
    Json(c): Json<ConfirmarTotp>,
) -> Resultado<StatusCode> {
    let pg = Pg(estado.pool.clone());
    let usuario = s.actor().usuario_id;
    servicio::confirmar_totp(
        &pg,
        &estado.totp,
        &RelojSistema,
        &s.ctx,
        s.id,
        usuario,
        &c.secreto,
        &c.codigo,
    )
    .await?;
    Ok(StatusCode::NO_CONTENT)
}

/// Segundo factor de la sesión: código de la app autenticadora.
#[utoipa::path(
    post, path = "/sesiones/actual/segundo-factor", tag = "cuentas", request_body = CodigoTotp,
    responses(
        (status = 204, description = "Sesión con segundo factor"),
        (status = 403, body = Problema, content_type = "application/problem+json", description = "Bloqueada por intentos"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Código incorrecto"),
    )
)]
async fn segundo_factor(State(estado): State<AppState>, s: Sesion, Json(c): Json<CodigoTotp>) -> Resultado<StatusCode> {
    let pg = Pg(estado.pool.clone());
    let usuario = s.actor().usuario_id;
    servicio::verificar_segundo_factor(&pg, &estado.totp, &RelojSistema, &s.ctx, s.id, usuario, &c.codigo).await?;
    Ok(StatusCode::NO_CONTENT)
}
