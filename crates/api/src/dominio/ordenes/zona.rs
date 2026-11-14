//! Cambio de zona de un predio: ventanilla lo abre de oficio con la zona propuesta y el
//! motivo; la orden nace por autorizar y el Director la autoriza (`servicio::autorizar`).

use axum::Json;
use axum::extract::State;
use axum::http::StatusCode;
use catastro_core::compartido::Resultado;
use catastro_core::estadisticas::TipoZona;
use catastro_core::ordenes::{DetalleOt, RepoOrdenes};
use catastro_core::puertos::{Almacen, Reloj, Transaccion};
use catastro_core::tramites::{
    EventoTramite, NuevoTramite, PLAZO_DIAS_HABILES, RepoTramites, TipoTramite, sumar_dias_habiles,
};
use catastro_core::{ClaveCatastral, Contexto, ErrorDominio};
use serde::Deserialize;
use utoipa::ToSchema;
use utoipa_axum::{router::OpenApiRouter, routes};

use super::modelo::DetalleOrden;
use crate::app::AppState;
use crate::error::{Problema, Resultado as ResultadoApi};
use crate::infra::RelojSistema;
use crate::infra::postgres::Pg;
use crate::sesion::Sesion;

pub fn router() -> OpenApiRouter<AppState> {
    OpenApiRouter::new().routes(routes!(abrir_cambio_zona))
}

pub async fn abrir<A, R>(almacen: &A, reloj: &R, ctx: &Contexto, c: &SolicitudCambioZona) -> Resultado<DetalleOt>
where
    A: Almacen,
    A::Tx: RepoOrdenes + RepoTramites,
    R: Reloj,
{
    let actor = ctx.actor()?.clone();
    let clave: String = c.clave.chars().filter(|x| x.is_ascii_digit()).collect();
    let clave = ClaveCatastral::nueva(&clave).map_err(|e| ErrorDominio::en("clave", e))?;
    let zona: TipoZona = c
        .tipo_zona
        .parse()
        .map_err(|_| ErrorDominio::en("tipo_zona", "Elige urbana, suburbana o rural"))?;
    let motivo = c.motivo.trim();
    if !(10..=2000).contains(&motivo.chars().count()) {
        return Err(ErrorDominio::en("motivo", "Explica el motivo (10 a 2000 caracteres)"));
    }
    let mut tx = almacen.iniciar(ctx).await?;
    let p = tx
        .predio_para_zona(clave.as_str())
        .await?
        .ok_or_else(|| ErrorDominio::en("clave", "No hay un predio con esa clave"))?;
    if !p.activo {
        return Err(ErrorDominio::Conflicto("El predio no está activo".into()));
    }
    if p.en_curso {
        return Err(ErrorDominio::Conflicto(
            "El predio ya tiene un movimiento en curso".into(),
        ));
    }
    if p.zona == Some(zona) {
        return Err(ErrorDominio::en("tipo_zona", "El predio ya está en esa zona"));
    }
    let titular = p
        .titular
        .ok_or_else(|| ErrorDominio::Conflicto("El predio no tiene propietario registrado".into()))?;
    let hoy = reloj.hoy();
    let inhabiles = tx.dias_inhabiles(hoy, hoy + chrono::Days::new(45)).await?;
    let (_, folio) = tx
        .crear(&NuevoTramite {
            tipo: TipoTramite::CambioZona,
            solicitante_id: actor.usuario_id,
            titular_id: titular,
            predios: vec![p.predio],
            fecha_limite: sumar_dias_habiles(hoy, PLAZO_DIAS_HABILES, &inhabiles),
        })
        .await?;
    let mut t = tx
        .para_actualizar(&folio)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("trámite"))?;
    let cambio = t.transicionar(EventoTramite::DeOficio, Some(&actor), None)?;
    if !tx.guardar_estado(&t, &cambio).await? {
        return Err(ErrorDominio::Conflicto("El trámite cambió mientras tanto".into()));
    }
    let ot = tx.abrir_ot(t.id, TipoTramite::CambioZona, actor.usuario_id).await?;
    tx.proponer_zona(ot, zona, motivo).await?;
    let d = tx
        .detalle_ot(ot)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("orden de trabajo"))?;
    tx.confirmar().await?;
    Ok(d)
}

#[derive(Deserialize, ToSchema)]
pub struct SolicitudCambioZona {
    /// Clave catastral de 22 dígitos (espacios y guiones se ignoran).
    #[schema(example = "0104000010100100700001")]
    pub clave: String,
    /// `urbana`, `suburbana` o `rural`.
    #[schema(example = "suburbana")]
    pub tipo_zona: String,
    /// Por qué cambia (dictamen, obra, uso real…); queda en la ficha.
    pub motivo: String,
}

/// Cambio de zona de un predio: ventanilla lo abre de oficio y la orden llega al Director
/// para autorizar. La zona de la región no cambia; el predio guarda la suya.
/// Permiso `ot:abrir:todos`.
#[utoipa::path(
    post, path = "/ordenes-trabajo/cambio-zona", tag = "ordenes", request_body = SolicitudCambioZona,
    responses(
        (status = 201, body = DetalleOrden),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Predio inactivo, sin propietario o con otro movimiento"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn abrir_cambio_zona(
    State(estado): State<AppState>,
    s: Sesion,
    Json(c): Json<SolicitudCambioZona>,
) -> ResultadoApi<(StatusCode, Json<DetalleOrden>)> {
    s.exigir("ot:abrir:todos")?;
    let d = abrir(&Pg(estado.pool.clone()), &RelojSistema, &s.ctx, &c).await?;
    Ok((StatusCode::CREATED, Json(DetalleOrden::de(d, None))))
}
