//! Casos de uso del editor cartográfico (RF-EDI-01..04) y del alta en línea (RF-MOV-01).
//! Cada uno en una transacción con RLS.

use catastro_core::compartido::PredioId;
use catastro_core::compartido::{Actor, Resultado};
use catastro_core::ordenes::{
    Anillo, DetalleOt, EstadoOt, EventoOt, RepoOrdenes, ResumenOt, RolOt, UbicacionClave, ValidacionOt, evaluar,
};
use catastro_core::propiedad::RepoPropiedad;
use catastro_core::puertos::{Almacen, Reloj, Transaccion};
use catastro_core::tramites::{
    DetalleTramite, EventoTramite, NuevoTramite, PLAZO_DIAS_HABILES, RepoTramites, TipoTramite, Tramite,
    sumar_dias_habiles,
};
use catastro_core::valores::PartesClave;
use catastro_core::{ClaveCatastral, Contexto, ErrorDominio};
use rust_decimal::Decimal;
use uuid::Uuid;

/// Lo que declara el ciudadano al dar de alta su predio.
#[derive(Debug, Clone)]
pub struct SolicitudAlta {
    pub tipo_predio: String,
    pub superficie_m2: Decimal,
    pub colonia: Option<i64>,
    pub domicilio: String,
}

/// RF-MOV-01 / RF-MAP-05: el ciudadano pide el alta de un predio. Queda en trámite, sin
/// geometría ni clave, visible solo para él y el personal; sigue el expediente de siempre.
pub async fn solicitar_alta<A, R>(almacen: &A, reloj: &R, ctx: &Contexto, s: SolicitudAlta) -> Resultado<DetalleTramite>
where
    A: Almacen,
    A::Tx: RepoTramites + RepoOrdenes,
    R: Reloj,
{
    let actor = ctx.actor()?.clone();
    if !matches!(s.tipo_predio.as_str(), "urbano" | "suburbano" | "rural") {
        return Err(ErrorDominio::en("tipo_predio", "Elige urbano, suburbano o rural"));
    }
    if s.superficie_m2 <= Decimal::ZERO || s.superficie_m2 > Decimal::from(10_000_000) {
        return Err(ErrorDominio::en(
            "superficie_m2",
            "Escribe la superficie de tu escritura en m²",
        ));
    }
    let domicilio = s.domicilio.trim();
    if domicilio.len() < 5 {
        return Err(ErrorDominio::en("domicilio", "Escribe la calle y el número"));
    }
    let mut tx = almacen.iniciar(ctx).await?;
    let predio = tx
        .crear_predio_en_tramite(&s.tipo_predio, s.superficie_m2.round_dp(2), s.colonia, domicilio)
        .await?;
    let hoy = reloj.hoy();
    let inhabiles = tx.dias_inhabiles(hoy, hoy + chrono::Days::new(45)).await?;
    let (_, folio) = tx
        .crear(&NuevoTramite {
            tipo: TipoTramite::Alta,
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

/// RF-MOV-03/04: el ciudadano pide fusionar predios colindantes suyos o subdividir uno.
/// Se valida de entrada (colindancia, propietarios, adeudo); el expediente sigue igual.
pub async fn solicitar_movimiento<A, R>(
    almacen: &A,
    reloj: &R,
    ctx: &Contexto,
    tipo: TipoTramite,
    predios: &[Uuid],
) -> Resultado<DetalleTramite>
where
    A: Almacen,
    A::Tx: RepoTramites + RepoOrdenes,
    R: Reloj,
{
    let actor = ctx.actor()?.clone();
    if !matches!(tipo, TipoTramite::Fusion | TipoTramite::Subdivision | TipoTramite::Baja) {
        return Err(ErrorDominio::en("tipo", "Elige fusión, subdivisión o baja"));
    }
    if predios.is_empty() || predios.len() > 10 {
        return Err(ErrorDominio::en("predios", "Elige de 1 a 10 predios"));
    }
    let mut tx = almacen.iniciar(ctx).await?;
    let mut ids: Vec<PredioId> = Vec::new();
    let mut titular = None;
    for uuid in predios {
        let p = tx
            .predio_para_tramite(*uuid)
            .await?
            .ok_or(ErrorDominio::NoEncontrado("predio"))?;
        for abierto in [TipoTramite::Fusion, TipoTramite::Subdivision, TipoTramite::Baja] {
            if let Some(folio) = tx.abierto(p.predio_id, abierto).await? {
                return Err(ErrorDominio::Conflicto(format!(
                    "Uno de los predios ya está en el trámite {folio}"
                )));
            }
        }
        titular.get_or_insert(p.titular_id);
        if !ids.contains(&p.predio_id) {
            ids.push(p.predio_id);
        }
    }
    if let Some(motivo) = tx.motivo_no_movimiento(tipo, &ids).await? {
        return Err(ErrorDominio::en("predios", &motivo));
    }
    let hoy = reloj.hoy();
    let inhabiles = tx.dias_inhabiles(hoy, hoy + chrono::Days::new(45)).await?;
    let (_, folio) = tx
        .crear(&NuevoTramite {
            tipo,
            solicitante_id: actor.usuario_id,
            titular_id: titular.unwrap_or(actor.persona_id),
            predios: ids,
            fecha_limite: sumar_dias_habiles(hoy, PLAZO_DIAS_HABILES, &inhabiles),
        })
        .await?;
    let d = tx.detalle(&folio).await?.ok_or(ErrorDominio::NoEncontrado("trámite"))?;
    tx.confirmar().await?;
    Ok(d)
}

/// Polígono de vértices `[longitud, latitud]` (WGS84, RF-EDI-02) a GeoJSON; cierra el anillo.
pub fn poligono(vertices: &[[f64; 2]]) -> Resultado<String> {
    let invalido = |m: &str| ErrorDominio::en("poligonos", m);
    if !(3..=500).contains(&vertices.len()) {
        return Err(invalido("Cada polígono necesita de 3 a 500 vértices"));
    }
    if vertices
        .iter()
        .any(|[x, y]| !x.is_finite() || !y.is_finite() || x.abs() > 180.0 || y.abs() > 90.0)
    {
        return Err(invalido(
            "Hay una coordenada fuera de rango (longitud, latitud en grados)",
        ));
    }
    let mut anillo = vertices.to_vec();
    if anillo.first() != anillo.last() {
        anillo.push(vertices[0]);
    }
    if anillo.len() < 4 {
        return Err(invalido("El polígono necesita al menos 3 vértices distintos"));
    }
    Ok(serde_json::json!({"type": "Polygon", "coordinates": [anillo]}).to_string())
}

/// Los lotes del editor a GeoJSON (a lo más 50).
pub fn poligonos(lotes: &[Anillo]) -> Resultado<Vec<String>> {
    if lotes.len() > 50 {
        return Err(ErrorDominio::en("poligonos", "A lo más 50 lotes por orden"));
    }
    lotes.iter().map(|l| poligono(l)).collect()
}

/// Valida cada lote (municipio, manzana, traslape fuera de la OT) y luego el conjunto.
async fn validar_en<T: RepoOrdenes>(tx: &mut T, d: &DetalleOt, lotes: &[String]) -> Resultado<ValidacionOt> {
    let excluir = d.excluir();
    let mut cada = Vec::with_capacity(lotes.len());
    for g in lotes {
        cada.push(tx.validar_trazo(&excluir, g).await?);
    }
    let origen = match d.tipo_tramite {
        TipoTramite::Subdivision => d.trazo().map(|p| p.predio_id),
        _ => None,
    };
    // Un polígono que se cruza consigo mismo no se compara con nada más (GEOS truena).
    let (encimados, dentro) = if cada.iter().all(|v| v.valida) && (lotes.len() > 1 || origen.is_some()) {
        tx.revisar_lotes(origen, lotes).await?
    } else {
        (false, None)
    };
    Ok(evaluar(
        d.tipo_tramite,
        cada,
        encimados,
        dentro,
        d.superficie_referencia(),
    ))
}

pub async fn listar<A>(almacen: &A, ctx: &Contexto, estados: &[EstadoOt]) -> Resultado<Vec<ResumenOt>>
where
    A: Almacen,
    A::Tx: RepoOrdenes,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let l = tx.listar_ot(estados).await?;
    tx.confirmar().await?;
    Ok(l)
}

/// La orden y, si tiene borrador abierto, cómo valida hoy (otro predio pudo aparecer entretanto).
pub async fn detalle<A>(almacen: &A, ctx: &Contexto, id: i64) -> Resultado<(DetalleOt, Option<ValidacionOt>)>
where
    A: Almacen,
    A::Tx: RepoOrdenes,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let d = tx
        .detalle_ot(id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("orden de trabajo"))?;
    let abierta = !matches!(d.resumen.estado, EstadoOt::Cerrada | EstadoOt::Cancelada);
    let v = if abierta && !d.lotes().is_empty() {
        Some(validar_en(&mut tx, &d, &poligonos(d.lotes())?).await?)
    } else {
        None
    };
    tx.confirmar().await?;
    Ok((d, v))
}

/// Validación en vivo mientras el editor dibuja; no guarda nada.
pub async fn validar<A>(almacen: &A, ctx: &Contexto, id: i64, lotes: &[Anillo]) -> Resultado<ValidacionOt>
where
    A: Almacen,
    A::Tx: RepoOrdenes,
{
    let lotes = poligonos(lotes)?;
    let mut tx = almacen.iniciar(ctx).await?;
    let d = tx
        .detalle_ot(id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("orden de trabajo"))?;
    let v = validar_en(&mut tx, &d, &lotes).await?;
    tx.confirmar().await?;
    Ok(v)
}

/// Aplica un evento de la OT con el bloqueo puesto; `antes` corre dentro de la misma
/// transacción (guardar o borrar el borrador, autorizar el movimiento).
pub(super) async fn con_ot<A, F>(
    almacen: &A,
    ctx: &Contexto,
    id: i64,
    evento: EventoOt,
    antes: F,
) -> Resultado<DetalleOt>
where
    A: Almacen,
    A::Tx: RepoOrdenes + RepoTramites,
    F: AsyncFnOnce(&mut A::Tx, &DetalleOt, &Actor) -> Resultado<()>,
{
    let actor = ctx.actor()?.clone();
    let mut tx = almacen.iniciar(ctx).await?;
    let mut ot = tx
        .ot_para_actualizar(id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("orden de trabajo"))?;
    let d = tx
        .detalle_ot(id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("orden de trabajo"))?;
    ot.aplicar(&evento, &actor, !d.lotes().is_empty())?;
    antes(&mut tx, &d, &actor).await?;
    tx.guardar_ot(&ot).await?;
    let d = tx
        .detalle_ot(id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("orden de trabajo"))?;
    tx.confirmar().await?;
    Ok(d)
}

fn renglon_trazo(d: &DetalleOt) -> Resultado<PredioId> {
    d.trazo()
        .map(|p| p.predio_id)
        .ok_or_else(|| ErrorDominio::Conflicto("La orden no tiene predio que trazar".into()))
}

/// RF-EDI-01/03: el editor guarda su borrador (uno o varios lotes); se rechaza si no valida.
pub async fn trazar<A>(almacen: &A, ctx: &Contexto, id: i64, lotes: &[Anillo]) -> Resultado<DetalleOt>
where
    A: Almacen,
    A::Tx: RepoOrdenes + RepoTramites,
{
    let lotes = poligonos(lotes)?;
    con_ot(
        almacen,
        ctx,
        id,
        EventoOt::Trazar,
        async |tx: &mut A::Tx, d: &DetalleOt, _: &Actor| {
            if let Some(p) = validar_en(tx, d, &lotes).await?.problema {
                return Err(ErrorDominio::en("poligonos", &p));
            }
            tx.guardar_lotes(id, renglon_trazo(d)?, &lotes).await?;
            Ok(())
        },
    )
    .await
}

pub async fn descartar<A>(almacen: &A, ctx: &Contexto, id: i64) -> Resultado<DetalleOt>
where
    A: Almacen,
    A::Tx: RepoOrdenes + RepoTramites,
{
    con_ot(
        almacen,
        ctx,
        id,
        EventoOt::Descartar,
        async |tx: &mut A::Tx, d: &DetalleOt, _: &Actor| {
            tx.guardar_lotes(id, renglon_trazo(d)?, &[]).await?;
            Ok(())
        },
    )
    .await
}

pub async fn enviar<A>(almacen: &A, ctx: &Contexto, id: i64) -> Resultado<DetalleOt>
where
    A: Almacen,
    A::Tx: RepoOrdenes + RepoTramites,
{
    con_ot(
        almacen,
        ctx,
        id,
        EventoOt::EnviarAAutorizacion,
        async |_: &mut A::Tx, _: &DetalleOt, _: &Actor| Ok(()),
    )
    .await
}

pub async fn regresar<A>(almacen: &A, ctx: &Contexto, id: i64, motivo: String) -> Resultado<DetalleOt>
where
    A: Almacen,
    A::Tx: RepoOrdenes + RepoTramites,
{
    con_ot(
        almacen,
        ctx,
        id,
        EventoOt::Regresar { motivo },
        async |_: &mut A::Tx, _: &DetalleOt, _: &Actor| Ok(()),
    )
    .await
}

/// Manzana, siguiente lote y dígito verificador para un predio nuevo.
async fn clave_para<T: RepoOrdenes>(tx: &mut T, geojson: &str) -> Resultado<(UbicacionClave, char)> {
    let u = tx
        .ubicacion(geojson)
        .await?
        .ok_or_else(|| ErrorDominio::Conflicto("El trazo ya no cae dentro de una manzana".into()))?;
    let clave = ClaveCatastral::componer(&PartesClave {
        zona: u.zona.clone(),
        municipio: "040".into(),
        localidad: "0001".into(),
        region: u.region.clone(),
        manzana: u.manzana.clone(),
        lote: u.lote.clone(),
        nivel: "00".into(),
        departamento: "00".into(),
    })
    .map_err(|e| ErrorDominio::Conflicto(e.to_string()))?;
    Ok((u, clave.as_str().chars().last().unwrap_or('0')))
}

/// RF-EDI-04 / RF-MOV-01/03/04 / ERS §7.3: el Director autoriza y todo se aplica en la misma
/// transacción; los triggers de PostGIS revalidan cada geometría.
/// - Alta: el predio se activa con clave nueva y el titular del trámite como propietario.
/// - Fusión: los demás predios a baja y el lote menor conserva su clave con la geometría unida.
/// - Subdivisión: la madre a baja; cada lote nace con su clave y los propietarios de la madre.
pub async fn autorizar<A>(almacen: &A, ctx: &Contexto, id: i64) -> Resultado<DetalleOt>
where
    A: Almacen,
    A::Tx: RepoOrdenes + RepoTramites + RepoPropiedad,
{
    con_ot(
        almacen,
        ctx,
        id,
        EventoOt::Autorizar,
        async |tx: &mut A::Tx, d: &DetalleOt, actor: &Actor| {
            let folio = d.resumen.tramite_folio.clone();
            let mut t = tx
                .para_actualizar(&folio)
                .await?
                .ok_or(ErrorDominio::NoEncontrado("trámite"))?;
            if d.tipo_tramite == TipoTramite::Baja {
                // RF-MOV-05: sin trazo; se revalida que siga sin adeudo.
                let ids = d.excluir();
                if let Some(m) = tx.motivo_no_movimiento(TipoTramite::Baja, &ids).await? {
                    return Err(ErrorDominio::Conflicto(m));
                }
                for p in ids {
                    tx.dar_de_baja(t.id, p, &format!("Baja de predio por el trámite {folio}"))
                        .await?;
                }
                return firmar(tx, &mut t, actor).await;
            }
            if let Some(z) = d.zona.as_ref().filter(|_| d.tipo_tramite == TipoTramite::CambioZona) {
                for p in d.excluir() {
                    let causa = format!(
                        "Cambio de zona a {} por el trámite {folio}: {}",
                        z.propuesta.as_str(),
                        z.motivo
                    );
                    tx.aplicar_zona(t.id, p, z.propuesta, &causa).await?;
                }
                return firmar(tx, &mut t, actor).await;
            }
            if d.tipo_tramite == TipoTramite::CambioPropietario {
                // RF-MOV-02: pasado el plazo sin oposición, o resuelta a favor del comprador.
                d.oposicion
                    .as_ref()
                    .ok_or_else(|| ErrorDominio::Conflicto("El trámite no tiene plazo de oposición".into()))?
                    .permite_autorizar()?;
                for p in d.excluir() {
                    let causa = format!("Cambio de propietario a {} por el trámite {folio}", d.resumen.titular);
                    tx.cambiar_propietario(t.id, p, t.titular_id, &causa)
                        .await?
                        .map_err(ErrorDominio::Conflicto)?;
                }
                return firmar(tx, &mut t, actor).await;
            }
            let lotes = poligonos(d.lotes())?;
            if let Some(p) = validar_en(tx, d, &lotes).await?.problema {
                return Err(ErrorDominio::Conflicto(p));
            }
            let trazo = d
                .trazo()
                .ok_or_else(|| ErrorDominio::Conflicto("La orden no tiene predio".into()))?;
            let clave_trazo = trazo.clave.clone().unwrap_or_default();
            let aplicado = match d.tipo_tramite {
                TipoTramite::Alta => {
                    let (u, dv) = clave_para(tx, &lotes[0]).await?;
                    let causa = format!("Alta de predio por el trámite {folio}");
                    tx.activar(id, t.id, trazo.predio_id, &lotes[0], &u, dv, None, &causa)
                        .await?
                }
                TipoTramite::Fusion => {
                    if let Some(m) = tx.motivo_no_movimiento(TipoTramite::Fusion, &d.excluir()).await? {
                        return Err(ErrorDominio::Conflicto(m));
                    }
                    for p in d.predios.iter().filter(|p| p.rol == RolOt::Origen) {
                        let causa = format!("Baja por fusión en el predio {clave_trazo} (trámite {folio})");
                        tx.dar_de_baja(t.id, p.predio_id, &causa).await?;
                    }
                    let causa = format!("Fusión por el trámite {folio}");
                    tx.cambiar_geometria(id, t.id, trazo.predio_id, &lotes[0], &causa)
                        .await?
                }
                TipoTramite::Subdivision => {
                    let madre = trazo.predio_id;
                    if let Some(m) = tx.motivo_no_movimiento(TipoTramite::Subdivision, &[madre]).await? {
                        return Err(ErrorDominio::Conflicto(m));
                    }
                    tx.dar_de_baja(t.id, madre, &format!("Baja por subdivisión (trámite {folio})"))
                        .await?;
                    let mut r = Ok(());
                    // RF-EDI-05: los lotes nuevos se numeran en espiral horaria.
                    let orden = tx.orden_espiral(&lotes).await?;
                    for (k, g) in orden.iter().map(|&i| &lotes[i]).enumerate() {
                        let nuevo = tx.nuevo_lote(id, madre, g).await?;
                        let (u, dv) = clave_para(tx, g).await?;
                        let causa = format!("Lote {} de la subdivisión de {clave_trazo} (trámite {folio})", k + 1);
                        r = tx.activar(id, t.id, nuevo, g, &u, dv, Some(madre), &causa).await?;
                        if r.is_err() {
                            break;
                        }
                    }
                    r
                }
                _ => {
                    return Err(ErrorDominio::Conflicto(
                        "Este movimiento aún no se autoriza aquí".into(),
                    ));
                }
            };
            aplicado.map_err(ErrorDominio::Conflicto)?;
            firmar(tx, &mut t, actor).await
        },
    )
    .await
}

/// El movimiento aplicado deja el trámite emitido.
async fn firmar<T: RepoTramites>(tx: &mut T, t: &mut Tramite, actor: &Actor) -> Resultado<()> {
    let cambio = t.transicionar(EventoTramite::Firmar, Some(actor), None)?;
    if !tx.guardar_estado(t, &cambio).await? {
        return Err(ErrorDominio::Conflicto("El trámite cambió mientras tanto".into()));
    }
    Ok(())
}

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn rf_edi_02_poligono_cierra_el_anillo() {
        let g = poligono(&[[-94.45, 18.14], [-94.44, 18.14], [-94.44, 18.15]]).unwrap();
        assert_eq!(
            g,
            r#"{"coordinates":[[[-94.45,18.14],[-94.44,18.14],[-94.44,18.15],[-94.45,18.14]]],"type":"Polygon"}"#
        );
        assert!(poligono(&[[-94.45, 18.14], [-94.44, 18.14]]).is_err());
        assert!(poligono(&[[-94.45, 18.14], [-94.44, 98.0], [-94.44, 18.15]]).is_err());
        assert!(poligono(&[[f64::NAN, 18.14], [-94.44, 18.14], [-94.44, 18.15]]).is_err());
    }
}
