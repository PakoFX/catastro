//! Casos de uso de la administración de la cola.

use catastro_core::compartido::{Resultado, TrabajoId};
use catastro_core::puertos::{Almacen, Transaccion};
use catastro_core::trabajos::{AccionTrabajo, EstadoTrabajo, FiltroTrabajos, RepoTrabajos, ResumenTrabajo};
use catastro_core::{Contexto, ErrorDominio, Pagina};

pub async fn listar<A>(
    almacen: &A,
    ctx: &Contexto,
    filtro: &FiltroTrabajos,
    pagina: Pagina,
) -> Resultado<(Vec<ResumenTrabajo>, i64)>
where
    A: Almacen,
    A::Tx: RepoTrabajos,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let r = tx.listar_trabajos(filtro, pagina).await?;
    tx.confirmar().await?;
    Ok(r)
}

pub async fn contar<A>(almacen: &A, ctx: &Contexto) -> Resultado<Vec<(EstadoTrabajo, i64)>>
where
    A: Almacen,
    A::Tx: RepoTrabajos,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let r = tx.contar_trabajos().await?;
    tx.confirmar().await?;
    Ok(r)
}

/// Reintentar o descartar un trabajo fallido. La fila se bloquea antes de validar:
/// si el worker la tiene, esperamos a que la suelte y vemos su estado real.
pub async fn aplicar<A>(almacen: &A, ctx: &Contexto, id: TrabajoId, accion: AccionTrabajo) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoTrabajos,
{
    let actor = ctx.actor()?;
    let mut tx = almacen.iniciar(ctx).await?;
    let estado = tx
        .trabajo_para_actualizar(id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("trabajo"))?;
    estado.validar(&accion)?;
    tx.aplicar_trabajo(id, &accion, actor.usuario_id).await?;
    tx.confirmar().await?;
    tracing::info!(
        trabajo_id = id.0,
        accion = accion_nombre(&accion),
        "trabajo administrado a mano"
    );
    Ok(())
}

fn accion_nombre(a: &AccionTrabajo) -> &'static str {
    match a {
        AccionTrabajo::Reintentar => "reintentar",
        AccionTrabajo::Descartar { .. } => "descartar",
    }
}
