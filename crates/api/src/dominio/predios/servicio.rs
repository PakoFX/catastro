//! Casos de uso de predios y mapa. Cada uno en una transacción con RLS: la
//! base decide qué predios ve el actor; aquí solo se traduce «no lo veo» a 404.

use catastro_core::compartido::Resultado;
use catastro_core::predios::{
    Colonia, FichaPredio, FiltroPredios, GeometriaPredio, IdPropietario, Pagina, PredioEncontrado, PredioMio,
    RepoPredios, Tesela, VENTANA_VINCULAR_MIN, puede_intentar_vincular,
};
use catastro_core::puertos::{Almacen, Reloj, Transaccion};
use catastro_core::{Contexto, ErrorDominio};
use uuid::Uuid;

/// RF-VIN-03 / RF-MAP-03: predios propios o vinculados (ciudadano) o del instrumento (notaría).
pub async fn mios<A>(almacen: &A, ctx: &Contexto) -> Resultado<Vec<PredioMio>>
where
    A: Almacen,
    A::Tx: RepoPredios,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let mios = tx.mios().await?;
    tx.confirmar().await?;
    Ok(mios)
}

pub async fn ficha<A>(almacen: &A, ctx: &Contexto, uuid: Uuid) -> Resultado<FichaPredio>
where
    A: Almacen,
    A::Tx: RepoPredios,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let ficha = tx.ficha(uuid).await?.ok_or(ErrorDominio::NoEncontrado("predio"))?;
    tx.confirmar().await?;
    Ok(ficha)
}

/// RF-MAP-04: búsqueda del personal, paginada.
pub async fn buscar<A>(almacen: &A, ctx: &Contexto, filtro: &FiltroPredios) -> Resultado<Pagina<PredioEncontrado>>
where
    A: Almacen,
    A::Tx: RepoPredios,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let pagina = tx.buscar(filtro).await?;
    tx.confirmar().await?;
    Ok(pagina)
}

/// Una geometría (`Some`) o todas las visibles (`None`, solo ciudadano y notaría).
pub async fn geometrias<A>(almacen: &A, ctx: &Contexto, uuid: Option<Uuid>) -> Resultado<Vec<GeometriaPredio>>
where
    A: Almacen,
    A::Tx: RepoPredios,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let geos = tx.geometrias(uuid).await?;
    tx.confirmar().await?;
    if uuid.is_some() && geos.is_empty() {
        return Err(ErrorDominio::NoEncontrado("predio"));
    }
    Ok(geos)
}

pub async fn tesela<A>(almacen: &A, ctx: &Contexto, t: Tesela) -> Resultado<Vec<u8>>
where
    A: Almacen,
    A::Tx: RepoPredios,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let mvt = tx.tesela(t).await?;
    tx.confirmar().await?;
    Ok(mvt)
}

pub async fn colonias<A>(almacen: &A, ctx: &Contexto) -> Resultado<Vec<Colonia>>
where
    A: Almacen,
    A::Tx: RepoPredios,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let colonias = tx.colonias().await?;
    tx.confirmar().await?;
    Ok(colonias)
}

/// RF-VIN-01/02: vincula por CURP/RFC del propietario + folio del último recibo
/// predial. Cada intento queda registrado; 5 fallidos en una hora bloquean.
/// El intento fallido se confirma (cuenta para el bloqueo) aunque la respuesta sea error.
pub async fn vincular<A, R>(
    almacen: &A,
    reloj: &R,
    ctx: &Contexto,
    propietario: &IdPropietario,
    folio_recibo: &str,
) -> Resultado<PredioMio>
where
    A: Almacen,
    A::Tx: RepoPredios,
    R: Reloj,
{
    let actor = ctx.actor()?.clone();
    let mut tx = almacen.iniciar(ctx).await?;
    // ponytail: dos intentos simultáneos pueden pasar el límite por uno; aceptable para un tope de 5.
    let desde = reloj.ahora() - chrono::Duration::minutes(VENTANA_VINCULAR_MIN);
    puede_intentar_vincular(tx.intentos_fallidos(actor.usuario_id, desde).await?)?;

    let Some(candidato) = tx.para_vincular(propietario, folio_recibo.trim()).await? else {
        tx.registrar_intento(actor.usuario_id, false).await?;
        tx.confirmar().await?;
        return Err(ErrorDominio::Validacion {
            campo: "folio_recibo",
            mensaje: "Los datos no coinciden con ningún predio. Revisa la CURP/RFC y el folio del último recibo".into(),
        });
    };
    tx.vincular(actor.persona_id, &candidato).await?;
    tx.registrar_intento(actor.usuario_id, true).await?;
    let predio = tx
        .mio(candidato.predio_id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("predio"))?;
    tx.confirmar().await?;
    Ok(predio)
}
