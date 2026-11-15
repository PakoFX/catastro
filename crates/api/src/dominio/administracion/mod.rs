//! Administración y bitácora (RF-ADM-01/02): usuarios, roles, tarifas,
//! catálogos, bitácora, registro de solicitudes y panel del backoffice.
//! Todas las listas responden `{ elementos, total }` y paginan con
//! `pagina` (desde 1) y `por_pagina` (20 por omisión, máximo 100).

pub mod modelo;
pub mod servicio;

use axum::Json;
use axum::extract::{Path, State};
use axum::http::StatusCode;
use catastro_core::ErrorDominio;
use catastro_core::administracion::{Catalogo, Motivo, NuevoRol};
use catastro_core::catalogos;
use catastro_core::compartido::UsuarioId;
use catastro_core::puertos::{Aleatorio, Reloj};
use utoipa_axum::{router::OpenApiRouter, routes};

use crate::app::AppState;
use crate::consulta::Consulta;
use crate::dominio::cuentas::{modelo::SolicitudRegistro, servicio as cuentas};
use crate::error::{AppError, Problema, Resultado};
use crate::infra::argon::Argon;
use crate::infra::postgres::Pg;
use crate::infra::{AleatorioSo, RelojSistema};
use crate::sesion::{RequestId, Sesion};
use modelo::*;

const USUARIOS: &str = "usuario:administrar:todos";
const BITACORA: &str = "bitacora:leer:todos";
const CATALOGOS: &str = "catalogo:administrar:todos";

pub fn router() -> OpenApiRouter<AppState> {
    OpenApiRouter::new()
        .routes(routes!(listar_usuarios, alta_personal))
        .routes(routes!(detalle_usuario))
        .routes(routes!(cambiar_rol))
        .routes(routes!(bloquear))
        .routes(routes!(desbloquear))
        .routes(routes!(reiniciar_totp))
        .routes(routes!(listar_roles, crear_rol))
        .routes(routes!(borrar_rol))
        .routes(routes!(listar_permisos))
        .routes(routes!(fijar_permisos))
        .routes(routes!(listar_bitacora))
        .routes(routes!(entidades_bitacora))
        .routes(routes!(verificar_bitacora))
        .routes(routes!(listar_solicitudes))
        .routes(routes!(listar_tarifas, publicar_tarifa))
        .routes(routes!(tarifas_vigentes))
        .routes(routes!(listar_catalogos))
        .routes(routes!(ver_catalogo))
        .routes(routes!(agregar_dia))
        .routes(routes!(quitar_dia))
        .routes(routes!(crear_tipo_documento))
        .routes(routes!(editar_tipo_documento))
        .routes(routes!(guardar_requisito))
        .routes(routes!(quitar_requisito))
        .routes(routes!(resumen_panel))
}

fn pg(estado: &AppState) -> Pg {
    Pg(estado.pool.clone())
}

// ---------------------------------------------------------------------
// Usuarios y roles
// ---------------------------------------------------------------------

/// Usuarios con filtro y paginación, del más reciente al más antiguo. Permiso `usuario:administrar:todos`.
#[utoipa::path(
    get, path = "/usuarios", tag = "administracion", params(ConsultaUsuarios),
    responses(
        (status = 200, body = ListaUsuarios),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json", description = "Sin permiso o sin segundo factor"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Filtro inválido"),
    )
)]
async fn listar_usuarios(
    State(estado): State<AppState>,
    s: Sesion,
    Consulta(c): Consulta<ConsultaUsuarios>,
) -> Resultado<Json<ListaUsuarios>> {
    s.exigir(USUARIOS)?;
    let (filtro, pag) = c.validar().map_err(AppError::Validacion)?;
    let r = servicio::listar_usuarios(&pg(&estado), &s.ctx, &filtro, pag).await?;
    Ok(Json(ListaUsuarios::de(r)))
}

/// Detalle de una cuenta (sin secretos). Permiso `usuario:administrar:todos`.
#[utoipa::path(
    get, path = "/usuarios/{id}", tag = "administracion",
    params(("id" = i64, Path, description = "Id del usuario")),
    responses(
        (status = 200, body = UsuarioDetalle),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn detalle_usuario(
    State(estado): State<AppState>,
    s: Sesion,
    Path(id): Path<i64>,
) -> Resultado<Json<UsuarioDetalle>> {
    s.exigir(USUARIOS)?;
    let d = servicio::detalle_usuario(&pg(&estado), &s.ctx, UsuarioId(id)).await?;
    Ok(Json(d.into()))
}

/// Da de alta una cuenta del personal (RF-ADM-01) y le envía un enlace de 72 h
/// para elegir su contraseña. Permiso `usuario:administrar:todos`.
#[utoipa::path(
    post, path = "/usuarios", tag = "administracion", request_body = AltaPersonal,
    responses(
        (status = 201, body = PersonalCreado),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "CURP o correo ya registrados"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Datos inválidos o rol que no es del personal"),
    )
)]
async fn alta_personal(
    State(estado): State<AppState>,
    s: Sesion,
    Json(a): Json<AltaPersonal>,
) -> Resultado<(StatusCode, Json<PersonalCreado>)> {
    s.exigir(USUARIOS)?;
    // Misma validación que el registro; la contraseña es aleatoria y nadie la conoce.
    let registro = SolicitudRegistro {
        nombre: a.nombre,
        primer_apellido: a.primer_apellido,
        segundo_apellido: a.segundo_apellido,
        curp: a.curp,
        rfc: a.rfc,
        correo: a.correo,
        celular: a.celular,
        contrasena: AleatorioSo.token(),
    }
    .validar()
    .map_err(AppError::Validacion)?;
    let puertos = cuentas::Puertos {
        almacen: &pg(&estado),
        hash: &Argon,
        azar: &AleatorioSo,
        reloj: &RelojSistema,
        url_publica: &estado.url_publica,
    };
    let id = cuentas::alta_personal(&puertos, &s.ctx, registro, &a.rol).await?;
    Ok((StatusCode::CREATED, Json(PersonalCreado { id: id.0 })))
}

/// Cambia el rol de una cuenta y cierra sus sesiones. Nadie cambia su propio rol.
/// Permiso `usuario:administrar:todos`.
#[utoipa::path(
    put, path = "/usuarios/{id}/rol", tag = "administracion", request_body = CambioRol,
    params(("id" = i64, Path, description = "Id del usuario")),
    responses(
        (status = 204, description = "Rol cambiado; las sesiones de la cuenta se cerraron"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Es tu propia cuenta, ya tiene ese rol o está dada de baja"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Rol desconocido o notaría sin asignar"),
    )
)]
async fn cambiar_rol(
    State(estado): State<AppState>,
    s: Sesion,
    Path(id): Path<i64>,
    Json(c): Json<CambioRol>,
) -> Resultado<StatusCode> {
    s.exigir(USUARIOS)?;
    servicio::cambiar_rol(&pg(&estado), &s.ctx, UsuarioId(id), &c.rol).await?;
    Ok(StatusCode::NO_CONTENT)
}

/// Bloquea una cuenta (no puede iniciar sesión) y cierra sus sesiones. El motivo va a la bitácora.
/// Permiso `usuario:administrar:todos`.
#[utoipa::path(
    post, path = "/usuarios/{id}/bloquear", tag = "administracion", request_body = SolicitudBloqueo,
    params(("id" = i64, Path, description = "Id del usuario")),
    responses(
        (status = 204, description = "Cuenta bloqueada"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Es tu propia cuenta o ya está bloqueada"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Falta el motivo"),
    )
)]
async fn bloquear(
    State(estado): State<AppState>,
    s: Sesion,
    Path(id): Path<i64>,
    Json(b): Json<SolicitudBloqueo>,
) -> Resultado<StatusCode> {
    s.exigir(USUARIOS)?;
    let motivo = Motivo::nuevo(&b.motivo)?;
    servicio::bloquear(&pg(&estado), &s.ctx, UsuarioId(id), &motivo).await?;
    Ok(StatusCode::NO_CONTENT)
}

/// Quita el bloqueo administrativo y el temporal por intentos fallidos.
/// Permiso `usuario:administrar:todos`.
#[utoipa::path(
    post, path = "/usuarios/{id}/desbloquear", tag = "administracion",
    params(("id" = i64, Path, description = "Id del usuario")),
    responses(
        (status = 204, description = "Cuenta desbloqueada"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "La cuenta no está bloqueada"),
    )
)]
async fn desbloquear(State(estado): State<AppState>, s: Sesion, Path(id): Path<i64>) -> Resultado<StatusCode> {
    s.exigir(USUARIOS)?;
    servicio::desbloquear(&pg(&estado), &RelojSistema, &s.ctx, UsuarioId(id)).await?;
    Ok(StatusCode::NO_CONTENT)
}

/// Quita el segundo factor (TOTP) para que la persona lo vuelva a enrolar; cierra sus sesiones.
/// Permiso `usuario:administrar:todos`.
#[utoipa::path(
    delete, path = "/usuarios/{id}/totp", tag = "administracion",
    params(("id" = i64, Path, description = "Id del usuario")),
    responses(
        (status = 204, description = "Segundo factor eliminado"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "No tiene segundo factor"),
    )
)]
async fn reiniciar_totp(State(estado): State<AppState>, s: Sesion, Path(id): Path<i64>) -> Resultado<StatusCode> {
    s.exigir(USUARIOS)?;
    servicio::reiniciar_totp(&pg(&estado), &s.ctx, UsuarioId(id)).await?;
    Ok(StatusCode::NO_CONTENT)
}

/// Los roles (los 8 de sistema y los creados) con sus permisos y cuántas cuentas tiene cada uno. Permiso `usuario:administrar:todos`.
#[utoipa::path(
    get, path = "/roles", tag = "administracion",
    responses(
        (status = 200, body = ListaRoles),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn listar_roles(State(estado): State<AppState>, s: Sesion) -> Resultado<Json<ListaRoles>> {
    s.exigir(USUARIOS)?;
    let r = servicio::roles(&pg(&estado), &s.ctx).await?;
    Ok(Json(ListaRoles::todos(r)))
}

/// Crea un rol a partir de uno del personal (su base) con los permisos elegidos.
/// Permiso `usuario:administrar:todos`.
#[utoipa::path(
    post, path = "/roles", tag = "administracion", request_body = CuerpoNuevoRol,
    responses(
        (status = 201, description = "Rol creado"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Ya existe un rol con esa clave"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Clave, base, nombre o permisos inválidos"),
    )
)]
async fn crear_rol(State(estado): State<AppState>, s: Sesion, Json(c): Json<CuerpoNuevoRol>) -> Resultado<StatusCode> {
    s.exigir(USUARIOS)?;
    let nuevo = NuevoRol::nuevo(&c.clave, &c.base, &c.nombre, c.descripcion.as_deref())?;
    servicio::crear_rol(&pg(&estado), &s.ctx, &nuevo, &c.permisos).await?;
    Ok(StatusCode::CREATED)
}

/// Borra un rol creado que ya no tiene cuentas. Los 8 de sistema no se borran.
/// Permiso `usuario:administrar:todos`.
#[utoipa::path(
    delete, path = "/roles/{clave}", tag = "administracion",
    params(("clave" = String, Path, description = "Clave del rol")),
    responses(
        (status = 204, description = "Rol borrado"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Rol de sistema o con cuentas"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "No existe el rol"),
    )
)]
async fn borrar_rol(State(estado): State<AppState>, s: Sesion, Path(clave): Path<String>) -> Resultado<StatusCode> {
    s.exigir(USUARIOS)?;
    servicio::borrar_rol(&pg(&estado), &s.ctx, &clave).await?;
    Ok(StatusCode::NO_CONTENT)
}

/// Catálogo de permisos (`recurso:acción:alcance`). Permiso `usuario:administrar:todos`.
#[utoipa::path(
    get, path = "/permisos", tag = "administracion",
    responses(
        (status = 200, body = ListaPermisos),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn listar_permisos(State(estado): State<AppState>, s: Sesion) -> Resultado<Json<ListaPermisos>> {
    s.exigir(USUARIOS)?;
    let p = servicio::permisos(&pg(&estado), &s.ctx).await?;
    Ok(Json(ListaPermisos::todos(p)))
}

/// Reemplaza los permisos de un rol; aplica desde el siguiente request de cada cuenta.
/// El administrador no recibe permisos de trámites ni pierde `usuario:administrar:todos`.
/// Permiso `usuario:administrar:todos`.
#[utoipa::path(
    put, path = "/roles/{clave}/permisos", tag = "administracion", request_body = CuerpoPermisosRol,
    params(("clave" = String, Path, description = "Clave del rol (`VEN`, `ADM`…)")),
    responses(
        (status = 204, description = "Permisos guardados"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Rol o permiso desconocido, o rompe la separación de funciones"),
    )
)]
async fn fijar_permisos(
    State(estado): State<AppState>,
    s: Sesion,
    Path(clave): Path<String>,
    Json(c): Json<CuerpoPermisosRol>,
) -> Resultado<StatusCode> {
    s.exigir(USUARIOS)?;
    servicio::fijar_permisos(&pg(&estado), &s.ctx, &clave, &c.permisos).await?;
    Ok(StatusCode::NO_CONTENT)
}

// ---------------------------------------------------------------------
// Bitácora y registro de solicitudes
// ---------------------------------------------------------------------

/// Bitácora de cambios (RF-ADM-02), del más reciente al más antiguo. Hashes,
/// secretos y tokens salen como `[protegido]`. Permiso `bitacora:leer:todos`.
#[utoipa::path(
    get, path = "/bitacora", tag = "administracion", params(ConsultaBitacora),
    responses(
        (status = 200, body = ListaBitacora),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Filtro inválido"),
    )
)]
async fn listar_bitacora(
    State(estado): State<AppState>,
    s: Sesion,
    Consulta(c): Consulta<ConsultaBitacora>,
) -> Resultado<Json<ListaBitacora>> {
    s.exigir(BITACORA)?;
    let (filtro, pag) = c.validar().map_err(AppError::Validacion)?;
    let r = servicio::bitacora(&pg(&estado), &s.ctx, &filtro, pag).await?;
    Ok(Json(ListaBitacora::de(r)))
}

/// Entidades (`esquema.tabla`) presentes en la bitácora, para el filtro. Permiso `bitacora:leer:todos`.
#[utoipa::path(
    get, path = "/bitacora/entidades", tag = "administracion",
    responses(
        (status = 200, body = ListaEntidades),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn entidades_bitacora(State(estado): State<AppState>, s: Sesion) -> Resultado<Json<ListaEntidades>> {
    s.exigir(BITACORA)?;
    let r = servicio::entidades_bitacora(&pg(&estado), &s.ctx).await?;
    Ok(Json(ListaEntidades::todos(r)))
}

/// Recalcula la cadena de hashes de la bitácora (RF-ADM-02): si alguien editó o borró
/// una fila por fuera de la API, aquí aparece. Permiso `bitacora:leer:todos`.
#[utoipa::path(
    get, path = "/bitacora/verificacion", tag = "administracion",
    responses(
        (status = 200, body = Verificacion),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn verificar_bitacora(State(estado): State<AppState>, s: Sesion) -> Resultado<Json<Verificacion>> {
    s.exigir(BITACORA)?;
    let v = servicio::verificar_bitacora(&pg(&estado), &s.ctx).await?;
    Ok(Json(Verificacion {
        integra: v.rotos == 0,
        total: v.total,
        rotos: v.rotos,
        primer_roto: v.primer_roto,
    }))
}

/// Registro de solicitudes HTTP (quién pidió qué y cuándo), del más reciente al más antiguo.
/// Sin cuerpos, query string, IP ni agente. Permiso `bitacora:leer:todos`.
#[utoipa::path(
    get, path = "/solicitudes", tag = "administracion", params(ConsultaSolicitudes),
    responses(
        (status = 200, body = ListaSolicitudes),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Filtro inválido"),
    )
)]
async fn listar_solicitudes(
    State(estado): State<AppState>,
    s: Sesion,
    Consulta(c): Consulta<ConsultaSolicitudes>,
) -> Resultado<Json<ListaSolicitudes>> {
    s.exigir(BITACORA)?;
    let (filtro, pag) = c.validar().map_err(AppError::Validacion)?;
    let r = servicio::solicitudes(&pg(&estado), &s.ctx, &filtro, pag).await?;
    Ok(Json(ListaSolicitudes::de(r)))
}

// ---------------------------------------------------------------------
// Tarifas y catálogos
// ---------------------------------------------------------------------

/// Tarifas con su historial de versiones (concepto, vigencia más reciente primero).
/// Permiso `catalogo:administrar:todos`.
#[utoipa::path(
    get, path = "/tarifas", tag = "administracion", params(ConsultaTarifas),
    responses(
        (status = 200, body = ListaTarifas),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Filtro inválido"),
    )
)]
async fn listar_tarifas(
    State(estado): State<AppState>,
    s: Sesion,
    Consulta(c): Consulta<ConsultaTarifas>,
) -> Resultado<Json<ListaTarifas>> {
    s.exigir(CATALOGOS)?;
    let (tipo, vigentes, pag) = c.validar().map_err(AppError::Validacion)?;
    let hoy = RelojSistema.hoy();
    let r = servicio::tarifas(&pg(&estado), &s.ctx, tipo, vigentes.then_some(hoy), pag).await?;
    Ok(Json(ListaTarifas {
        total: r.total,
        elementos: r.elementos.into_iter().map(|t| TarifaFila::de(t, hoy)).collect(),
    }))
}

/// Publica una versión nueva de una tarifa (RF-ADM-01). La versión vigente del
/// mismo concepto se cierra un día antes; su monto nunca se edita.
/// Permiso `catalogo:administrar:todos`.
#[utoipa::path(
    post, path = "/tarifas", tag = "administracion", request_body = SolicitudTarifa,
    responses(
        (status = 201, body = TarifaFila),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Ya hay una versión que inicia en esa fecha o después"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Datos por corregir"),
    )
)]
async fn publicar_tarifa(
    State(estado): State<AppState>,
    s: Sesion,
    Json(t): Json<SolicitudTarifa>,
) -> Resultado<(StatusCode, Json<TarifaFila>)> {
    s.exigir(CATALOGOS)?;
    let hoy = RelojSistema.hoy();
    let nueva = t.validar(hoy).map_err(AppError::Validacion)?;
    let creada = servicio::publicar_tarifa(&pg(&estado), &s.ctx, &nueva).await?;
    Ok((StatusCode::CREATED, Json(TarifaFila::de(creada, hoy))))
}

/// Tarifas vigentes hoy, una por concepto. Público (página de inicio).
#[utoipa::path(
    get, path = "/tarifas/vigentes", tag = "administracion",
    responses((status = 200, body = ListaTarifasVigentes))
)]
async fn tarifas_vigentes(
    State(estado): State<AppState>,
    RequestId(ctx): RequestId,
) -> Resultado<Json<ListaTarifasVigentes>> {
    let r = servicio::tarifas_vigentes(&pg(&estado), &RelojSistema, &ctx).await?;
    Ok(Json(ListaTarifasVigentes::todos(r)))
}

/// Catálogos administrables con su número de registros. Permiso `catalogo:administrar:todos`.
#[utoipa::path(
    get, path = "/catalogos", tag = "administracion",
    responses(
        (status = 200, body = ListaCatalogos),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn listar_catalogos(State(estado): State<AppState>, s: Sesion) -> Resultado<Json<ListaCatalogos>> {
    s.exigir(CATALOGOS)?;
    let r = servicio::catalogos(&pg(&estado), &s.ctx).await?;
    Ok(Json(ListaCatalogos::todos(r)))
}

/// Registros de un catálogo como tabla genérica (solo lectura). Permiso `catalogo:administrar:todos`.
#[utoipa::path(
    get, path = "/catalogos/{clave}", tag = "administracion",
    params(("clave" = String, Path, description = "Clave de `GET /catalogos`", example = "tipo_documento"), ConsultaPagina),
    responses(
        (status = 200, body = TablaCatalogo),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json", description = "No existe ese catálogo"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Paginación inválida"),
    )
)]
async fn ver_catalogo(
    State(estado): State<AppState>,
    s: Sesion,
    Path(clave): Path<String>,
    Consulta(c): Consulta<ConsultaPagina>,
) -> Resultado<Json<TablaCatalogo>> {
    s.exigir(CATALOGOS)?;
    let catalogo: Catalogo = clave.parse().map_err(|_| AppError::NoEncontrado)?;
    let pag = c.validar().map_err(AppError::Validacion)?;
    let t = servicio::catalogo(&pg(&estado), &s.ctx, catalogo, pag).await?;
    Ok(Json(TablaCatalogo::de(catalogo, t)))
}

// ---------------------------------------------------------------------
// Panel
// ---------------------------------------------------------------------

/// Cifras del panel del personal. Cada bloque llega solo si el rol tiene su
/// permiso (`usuario:administrar:todos` para usuarios; `bitacora:leer:todos`
/// para solicitudes y bitácora); los demás vienen en `null`.
#[utoipa::path(
    get, path = "/panel/resumen", tag = "administracion",
    responses(
        (status = 200, body = ResumenPanel),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json", description = "No es personal o falta su segundo factor"),
    )
)]
async fn resumen_panel(State(estado): State<AppState>, s: Sesion) -> Resultado<Json<ResumenPanel>> {
    s.exigir_personal()?;
    let bloques = servicio::BloquesPanel {
        usuarios: s.tiene(USUARIOS),
        actividad: s.tiene(BITACORA),
    };
    let r = servicio::panel(&pg(&estado), &s.ctx, bloques).await?;
    Ok(Json(r.into()))
}

fn enumerado<T: std::str::FromStr>(campo: &'static str, s: &str) -> Resultado<T> {
    s.parse()
        .map_err(|_| ErrorDominio::en(campo, "Valor desconocido").into())
}

async fn editar(estado: &AppState, s: &Sesion, e: servicio::EdicionCatalogo) -> Resultado<StatusCode> {
    s.exigir(CATALOGOS)?;
    servicio::editar_catalogo(&pg(estado), &RelojSistema, &s.ctx, e).await?;
    Ok(StatusCode::NO_CONTENT)
}

fn tipo_documento(clave: &str, c: CuerpoTipoDocumento) -> Resultado<catalogos::TipoDocumento> {
    Ok(catalogos::TipoDocumento::nuevo(
        clave,
        &c.nombre,
        enumerado("aplica_a", &c.aplica_a)?,
        c.requiere_ambos_lados,
        c.validador
            .as_deref()
            .filter(|v| !v.is_empty())
            .map(|v| enumerado("validador", v))
            .transpose()?,
        c.vigencia_dias,
    )?)
}

/// Agrega un día inhábil (a partir de mañana) para los plazos de 15 días hábiles.
/// Permiso `catalogo:administrar:todos`.
#[utoipa::path(
    post, path = "/catalogos/dia_inhabil", tag = "administracion", request_body = CuerpoDiaInhabil,
    responses(
        (status = 204, description = "Agregado"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Esa fecha ya es inhábil"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Fecha de hoy o pasada, o motivo vacío"),
    )
)]
async fn agregar_dia(
    State(estado): State<AppState>,
    s: Sesion,
    Json(c): Json<CuerpoDiaInhabil>,
) -> Resultado<StatusCode> {
    let d = catalogos::DiaInhabil::nuevo(c.fecha, &c.motivo, RelojSistema.hoy())?;
    editar(&estado, &s, servicio::EdicionCatalogo::AgregarDia(d)).await
}

/// Quita un día inhábil futuro (los de hoy o antes ya contaron en plazos).
/// Permiso `catalogo:administrar:todos`.
#[utoipa::path(
    delete, path = "/catalogos/dia_inhabil/{fecha}", tag = "administracion",
    params(("fecha" = chrono::NaiveDate, Path, example = "2026-12-12")),
    responses(
        (status = 204, description = "Quitado"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Es de hoy o del pasado"),
    )
)]
async fn quitar_dia(
    State(estado): State<AppState>,
    s: Sesion,
    Path(fecha): Path<chrono::NaiveDate>,
) -> Resultado<StatusCode> {
    editar(&estado, &s, servicio::EdicionCatalogo::QuitarDia(fecha)).await
}

/// Crea un tipo de documento. Permiso `catalogo:administrar:todos`.
#[utoipa::path(
    post, path = "/catalogos/tipo_documento", tag = "administracion", request_body = CuerpoTipoDocumento,
    responses(
        (status = 204, description = "Creado"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "La clave ya existe"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn crear_tipo_documento(
    State(estado): State<AppState>,
    s: Sesion,
    Json(c): Json<CuerpoTipoDocumento>,
) -> Resultado<StatusCode> {
    let clave = c.clave.clone().unwrap_or_default();
    let t = tipo_documento(&clave, c)?;
    editar(&estado, &s, servicio::EdicionCatalogo::CrearTipoDocumento(t)).await
}

/// Edita un tipo de documento (la clave no cambia). Permiso `catalogo:administrar:todos`.
#[utoipa::path(
    put, path = "/catalogos/tipo_documento/{clave}", tag = "administracion", request_body = CuerpoTipoDocumento,
    params(("clave" = String, Path, example = "INE")),
    responses(
        (status = 204, description = "Guardado"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn editar_tipo_documento(
    State(estado): State<AppState>,
    s: Sesion,
    Path(clave): Path<String>,
    Json(c): Json<CuerpoTipoDocumento>,
) -> Resultado<StatusCode> {
    let t = tipo_documento(&clave, c)?;
    editar(&estado, &s, servicio::EdicionCatalogo::EditarTipoDocumento(t)).await
}

/// Agrega o cambia un requisito de un trámite (RF-DOC-01). Permiso `catalogo:administrar:todos`.
#[utoipa::path(
    put, path = "/catalogos/requisito_tramite", tag = "administracion", request_body = CuerpoRequisito,
    responses(
        (status = 204, description = "Guardado"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Trámite o documento desconocido"),
    )
)]
async fn guardar_requisito(
    State(estado): State<AppState>,
    s: Sesion,
    Json(c): Json<CuerpoRequisito>,
) -> Resultado<StatusCode> {
    let r = catalogos::Requisito::nuevo(
        enumerado("tipo_tramite", &c.tipo_tramite)?,
        &c.documento,
        c.tipo_persona
            .as_deref()
            .filter(|t| !t.is_empty())
            .map(|t| enumerado("tipo_persona", t))
            .transpose()?,
        c.obligatorio,
        c.condicion.as_deref(),
    )?;
    editar(&estado, &s, servicio::EdicionCatalogo::GuardarRequisito(r)).await
}

/// Quita un requisito de un trámite. Permiso `catalogo:administrar:todos`.
#[utoipa::path(
    delete, path = "/catalogos/requisito_tramite/{tipo_tramite}/{documento}", tag = "administracion",
    params(("tipo_tramite" = String, Path, example = "cedula"), ("documento" = String, Path, example = "INE")),
    responses(
        (status = 204, description = "Quitado"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn quitar_requisito(
    State(estado): State<AppState>,
    s: Sesion,
    Path((tipo, documento)): Path<(String, String)>,
) -> Resultado<StatusCode> {
    let tipo = enumerado("tipo_tramite", &tipo)?;
    editar(
        &estado,
        &s,
        servicio::EdicionCatalogo::QuitarRequisito(tipo, documento.to_uppercase()),
    )
    .await
}
