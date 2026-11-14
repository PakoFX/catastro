//! Cambio de propietario (RF-MOV-02): el comprador lo pide con la clave catastral, el
//! propietario vigente puede oponerse en su plazo y el Director resuelve la controversia.
//! La autorización vive en `servicio::autorizar` (como el resto de los movimientos).

use axum::Json;
use axum::extract::{Path, State};
use axum::http::StatusCode;
use catastro_core::compartido::{Actor, Resultado};
use catastro_core::ordenes::{DetalleOt, EventoOt, RepoOrdenes};
use catastro_core::predios::{self, EstadoPredio, EventoPredio};
use catastro_core::propiedad::{AFavor, OposicionPendiente, PredioCompra, RepoPropiedad};
use catastro_core::puertos::{Almacen, Reloj, Transaccion};
use catastro_core::tramites::{
    DetalleTramite, EventoTramite, NuevoTramite, PLAZO_DIAS_HABILES, RepoTramites, TipoTramite, sumar_dias_habiles,
};
use catastro_core::{ClaveCatastral, Contexto, ErrorDominio};
use chrono::NaiveDate;
use serde::{Deserialize, Serialize};
use utoipa::ToSchema;
use utoipa_axum::{router::OpenApiRouter, routes};

use super::modelo::DetalleOrden;
use super::servicio::con_ot;
use crate::app::AppState;
use crate::dominio::tramites::modelo::DetalleTramite as DetalleTramiteApi;
use crate::error::{Problema, Resultado as ResultadoApi};
use crate::infra::RelojSistema;
use crate::infra::postgres::Pg;
use crate::sesion::Sesion;

pub fn router() -> OpenApiRouter<AppState> {
    OpenApiRouter::new()
        .routes(routes!(solicitar_cambio_propietario))
        .routes(routes!(mis_oposiciones))
        .routes(routes!(oponerse))
        .routes(routes!(resolver_controversia))
}

// ---------------------------------------------------------------------
// Casos de uso
// ---------------------------------------------------------------------

/// El comprador pide el cambio sobre un predio que aún no ve. Queda como titular del trámite.
pub async fn solicitar<A, R>(almacen: &A, reloj: &R, ctx: &Contexto, clave: &str) -> Resultado<DetalleTramite>
where
    A: Almacen,
    A::Tx: RepoTramites + RepoPropiedad,
    R: Reloj,
{
    let actor = ctx.actor()?.clone();
    let clave: String = clave.chars().filter(|c| !c.is_whitespace()).collect();
    let clave = ClaveCatastral::nueva(&clave).map_err(|e| ErrorDominio::en("clave", e))?;
    let mut tx = almacen.iniciar(ctx).await?;
    let predio = match tx.predio_para_compra(clave.as_str()).await? {
        PredioCompra::NoExiste => return Err(ErrorDominio::en("clave", "No hay un predio con esa clave")),
        PredioCompra::NoSePuede(m) => return Err(ErrorDominio::Conflicto(m)),
        PredioCompra::Disponible(p) => p,
    };
    let hoy = reloj.hoy();
    let inhabiles = tx.dias_inhabiles(hoy, hoy + chrono::Days::new(45)).await?;
    let (_, folio) = tx
        .crear(&NuevoTramite {
            tipo: TipoTramite::CambioPropietario,
            solicitante_id: actor.usuario_id,
            titular_id: actor.persona_id,
            predios: vec![predio],
            fecha_limite: sumar_dias_habiles(hoy, PLAZO_DIAS_HABILES, &inhabiles),
        })
        .await?;
    let d = tx.detalle(&folio).await?.ok_or(ErrorDominio::NoEncontrado("trámite"))?;
    tx.confirmar().await?;
    Ok(d)
}

pub async fn pendientes<A>(almacen: &A, ctx: &Contexto) -> Resultado<Vec<OposicionPendiente>>
where
    A: Almacen,
    A::Tx: RepoPropiedad,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let v = tx.oposiciones_pendientes().await?;
    tx.confirmar().await?;
    Ok(v)
}

/// El propietario vigente se opone dentro del plazo; el predio pasa a controversia.
pub async fn oponerse_a<A>(almacen: &A, ctx: &Contexto, folio: &str, motivo: &str) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoPropiedad,
{
    let motivo = motivo.trim();
    if motivo.chars().count() < 10 {
        return Err(ErrorDominio::en(
            "motivo",
            "Explica por qué te opones (mínimo 10 caracteres)",
        ));
    }
    if motivo.chars().count() > 2000 {
        return Err(ErrorDominio::en("motivo", "Máximo 2000 caracteres"));
    }
    let mut tx = almacen.iniciar(ctx).await?;
    match tx.oponerse(folio, motivo).await?.as_deref() {
        None => {}
        Some("no_encontrado") => return Err(ErrorDominio::NoEncontrado("trámite")),
        Some(m) => return Err(ErrorDominio::Conflicto(m.to_owned())),
    }
    tx.confirmar().await?;
    Ok(())
}

/// El Director resuelve la controversia. A favor del comprador: el predio vuelve a activo y
/// la orden sigue por autorizar. A favor del propietario: la orden se cancela y el trámite se
/// rechaza con el motivo.
pub async fn resolver<A>(almacen: &A, ctx: &Contexto, id: i64, a_favor: AFavor, motivo: &str) -> Resultado<DetalleOt>
where
    A: Almacen,
    A::Tx: RepoOrdenes + RepoTramites + RepoPropiedad,
{
    let actor = ctx.actor()?.clone();
    let resolver_en = async |tx: &mut A::Tx, d: &DetalleOt| -> Resultado<()> {
        if d.tipo_tramite != TipoTramite::CambioPropietario {
            return Err(ErrorDominio::Conflicto(
                "Solo los cambios de propietario tienen controversia".into(),
            ));
        }
        let mut o = d
            .oposicion
            .clone()
            .ok_or_else(|| ErrorDominio::Conflicto("No hay una controversia por resolver".into()))?;
        o.resolver(a_favor, motivo)?;
        let t = tx
            .para_actualizar(&d.resumen.tramite_folio)
            .await?
            .ok_or(ErrorDominio::NoEncontrado("trámite"))?;
        tx.guardar_resolucion(t.id, &o, actor.usuario_id).await?;
        for p in &d.predios {
            let estado: EstadoPredio = p.estado.parse().map_err(|e| ErrorDominio::en("predio", e))?;
            let nuevo = predios::aplicar(estado, EventoPredio::Resolver, Some(&actor))?;
            tx.estado_predio(p.predio_id, nuevo).await?;
        }
        Ok(())
    };
    match a_favor {
        AFavor::Propietario => {
            con_ot(
                almacen,
                ctx,
                id,
                EventoOt::Cancelar { motivo: motivo.into() },
                async |tx: &mut A::Tx, d: &DetalleOt, actor: &Actor| {
                    resolver_en(tx, d).await?;
                    let mut t = tx
                        .para_actualizar(&d.resumen.tramite_folio)
                        .await?
                        .ok_or(ErrorDominio::NoEncontrado("trámite"))?;
                    let cambio = t.transicionar(EventoTramite::Denegar, Some(actor), Some(motivo.into()))?;
                    if !tx.guardar_estado(&t, &cambio).await? {
                        return Err(ErrorDominio::Conflicto("El trámite cambió mientras tanto".into()));
                    }
                    Ok(())
                },
            )
            .await
        }
        AFavor::Comprador => {
            let mut tx = almacen.iniciar(ctx).await?;
            let d = tx
                .detalle_ot(id)
                .await?
                .ok_or(ErrorDominio::NoEncontrado("orden de trabajo"))?;
            resolver_en(&mut tx, &d).await?;
            let d = tx
                .detalle_ot(id)
                .await?
                .ok_or(ErrorDominio::NoEncontrado("orden de trabajo"))?;
            tx.confirmar().await?;
            Ok(d)
        }
    }
}

// ---------------------------------------------------------------------
// Rutas
// ---------------------------------------------------------------------

#[derive(Deserialize, ToSchema)]
pub struct SolicitudCambioPropietario {
    /// Clave catastral de 22 dígitos del predio que compraste (los espacios se ignoran).
    #[schema(example = "0104000010100100700001")]
    pub clave: String,
}

/// Cambio de propietario pedido sobre un predio tuyo.
#[derive(Serialize, ToSchema)]
pub struct OposicionAbierta {
    #[schema(example = "CAT-2026-000123")]
    pub folio: String,
    pub clave: String,
    /// Quien dice haber comprado.
    pub comprador: String,
    /// Último día para oponerte.
    pub plazo: NaiveDate,
    /// Ya te opusiste; espera la resolución del Director.
    pub opuesta: bool,
}

#[derive(Deserialize, ToSchema)]
pub struct CuerpoOposicion {
    /// Por qué no reconoces la venta (10 a 2000 caracteres).
    pub motivo: String,
}

#[derive(Deserialize, ToSchema)]
pub struct CuerpoControversia {
    /// `comprador` o `propietario`.
    #[schema(example = "comprador")]
    pub a_favor: String,
    pub motivo: String,
}

/// RF-MOV-02: el comprador pide el cambio de propietario con la clave catastral. Abre un
/// trámite a su nombre con su expediente (INE y escritura); al aprobarlo ventanilla, el
/// propietario tiene 5 días hábiles para oponerse. Permiso `tramite:solicitar:propios`.
#[utoipa::path(
    post, path = "/tramites/cambio-propietario", tag = "ordenes", request_body = SolicitudCambioPropietario,
    responses(
        (status = 201, body = DetalleTramiteApi),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "El predio no está disponible (ya es tuyo, no está activo o tiene otro movimiento)"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Clave inválida o inexistente"),
    )
)]
async fn solicitar_cambio_propietario(
    State(estado): State<AppState>,
    s: Sesion,
    Json(c): Json<SolicitudCambioPropietario>,
) -> ResultadoApi<(StatusCode, Json<DetalleTramiteApi>)> {
    s.exigir("tramite:solicitar:propios")?;
    let d = solicitar(&Pg(estado.pool.clone()), &RelojSistema, &s.ctx, &c.clave).await?;
    Ok((StatusCode::CREATED, Json(d.into())))
}

/// RF-MOV-02: cambios de propietario pedidos sobre tus predios, con su plazo para oponerte.
/// Permiso `predio:ver:propios`.
#[utoipa::path(
    get, path = "/predios/mios/oposiciones", tag = "ordenes",
    responses(
        (status = 200, body = Vec<OposicionAbierta>),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn mis_oposiciones(State(estado): State<AppState>, s: Sesion) -> ResultadoApi<Json<Vec<OposicionAbierta>>> {
    s.exigir("predio:ver:propios")?;
    let v = pendientes(&Pg(estado.pool.clone()), &s.ctx).await?;
    Ok(Json(
        v.into_iter()
            .map(|o| OposicionAbierta {
                folio: o.folio,
                clave: o.clave,
                comprador: o.comprador,
                plazo: o.plazo,
                opuesta: o.opuesta,
            })
            .collect(),
    ))
}

/// RF-MOV-02: el propietario vigente se opone dentro del plazo. El predio pasa a controversia
/// y el Director la resuelve. Permiso `predio:ver:propios`.
#[utoipa::path(
    post, path = "/tramites/{folio}/oposicion", tag = "ordenes", request_body = CuerpoOposicion,
    params(("folio" = String, Path, example = "CAT-2026-000123")),
    responses(
        (status = 204, description = "Oposición registrada"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json", description = "No es un cambio sobre un predio tuyo"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Ya te opusiste o el plazo terminó"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn oponerse(
    State(estado): State<AppState>,
    s: Sesion,
    Path(folio): Path<String>,
    Json(c): Json<CuerpoOposicion>,
) -> ResultadoApi<StatusCode> {
    s.exigir("predio:ver:propios")?;
    oponerse_a(&Pg(estado.pool.clone()), &s.ctx, &folio, &c.motivo).await?;
    Ok(StatusCode::NO_CONTENT)
}

/// RF-MOV-02: el Director resuelve la controversia de un cambio de propietario. A favor del
/// comprador, después se autoriza la orden; a favor del propietario, la orden se cancela y el
/// trámite se rechaza. Permiso `controversia:resolver:todos`.
#[utoipa::path(
    post, path = "/ordenes-trabajo/{id}/controversia", tag = "ordenes", request_body = CuerpoControversia,
    params(("id" = i64, Path)),
    responses(
        (status = 200, body = DetalleOrden),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "No hay controversia por resolver"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn resolver_controversia(
    State(estado): State<AppState>,
    s: Sesion,
    Path(id): Path<i64>,
    Json(c): Json<CuerpoControversia>,
) -> ResultadoApi<Json<DetalleOrden>> {
    s.exigir("controversia:resolver:todos")?;
    let a_favor: AFavor = c
        .a_favor
        .parse()
        .map_err(|_| ErrorDominio::en("a_favor", "Elige comprador o propietario"))?;
    let d = resolver(&Pg(estado.pool.clone()), &s.ctx, id, a_favor, &c.motivo).await?;
    Ok(Json(DetalleOrden::de(d, None)))
}
