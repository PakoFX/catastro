//! Casos de uso de trámites. Cada uno en una transacción con RLS.

use catastro_core::administracion::Pagina;
use catastro_core::compartido::Resultado;
use catastro_core::puertos::{Almacen, Reloj, Transaccion};
use catastro_core::tramites::{
    DetalleTramite, EventoTramite, FiltroTramites, NuevoTramite, PLAZO_DIAS_HABILES, RepoTramites, ResumenTramite,
    TipoTramite, sumar_dias_habiles,
};
use catastro_core::{Contexto, ErrorDominio};
use uuid::Uuid;

/// RF-TRA-01/02/04: cédula o no adeudo sobre un predio que el actor ve (RLS), a
/// nombre del titular principal, con fecha límite a 15 días hábiles.
pub async fn solicitar<A, R>(
    almacen: &A,
    reloj: &R,
    ctx: &Contexto,
    tipo: TipoTramite,
    predio: Uuid,
) -> Resultado<DetalleTramite>
where
    A: Almacen,
    A::Tx: RepoTramites,
    R: Reloj,
{
    let actor = ctx.actor()?.clone();
    if !tipo.se_solicita_en_linea() {
        return Err(ErrorDominio::en(
            "tipo",
            "En línea solo se solicita cédula catastral o constancia de no adeudo",
        ));
    }
    let mut tx = almacen.iniciar(ctx).await?;
    let p = tx
        .predio_para_tramite(predio)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("predio"))?;
    if let Some(folio) = tx.abierto(p.predio_id, tipo).await? {
        return Err(ErrorDominio::Conflicto(format!(
            "Ya hay un trámite abierto para este predio: {folio}"
        )));
    }
    let hoy = reloj.hoy();
    // 15 hábiles caben de sobra en 45 naturales aunque caiga Semana Santa.
    let inhabiles = tx.dias_inhabiles(hoy, hoy + chrono::Days::new(45)).await?;
    let nuevo = NuevoTramite {
        tipo,
        solicitante_id: actor.usuario_id,
        titular_id: p.titular_id,
        predios: vec![p.predio_id],
        fecha_limite: sumar_dias_habiles(hoy, PLAZO_DIAS_HABILES, &inhabiles),
    };
    let (_, folio) = tx.crear(&nuevo).await?;
    let detalle = tx.detalle(&folio).await?.ok_or(ErrorDominio::NoEncontrado("trámite"))?;
    tx.confirmar().await?;
    Ok(detalle)
}

/// Mis trámites (solicitante) o la bandeja (personal): RLS decide cuáles.
pub async fn listar<A>(almacen: &A, ctx: &Contexto, filtro: &FiltroTramites) -> Resultado<Pagina<ResumenTramite>>
where
    A: Almacen,
    A::Tx: RepoTramites,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let pagina = tx.listar(filtro).await?;
    tx.confirmar().await?;
    Ok(pagina)
}

pub async fn detalle<A>(almacen: &A, ctx: &Contexto, folio: &str) -> Resultado<DetalleTramite>
where
    A: Almacen,
    A::Tx: RepoTramites,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let d = tx.detalle(folio).await?.ok_or(ErrorDominio::NoEncontrado("trámite"))?;
    tx.confirmar().await?;
    Ok(d)
}

/// El solicitante cancela mientras siga en «recibido» (ERS §8.1).
pub async fn cancelar<A>(almacen: &A, ctx: &Contexto, folio: &str) -> Resultado<DetalleTramite>
where
    A: Almacen,
    A::Tx: RepoTramites,
{
    let actor = ctx.actor()?.clone();
    let mut tx = almacen.iniciar(ctx).await?;
    let mut t = tx
        .para_actualizar(folio)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("trámite"))?;
    let cambio = t.transicionar(EventoTramite::Cancelar, Some(&actor), None)?;
    if !tx.guardar_estado(&t, &cambio).await? {
        return Err(ErrorDominio::Conflicto(
            "El trámite cambió mientras tanto; vuelve a cargarlo".into(),
        ));
    }
    let d = tx.detalle(folio).await?.ok_or(ErrorDominio::NoEncontrado("trámite"))?;
    tx.confirmar().await?;
    Ok(d)
}
