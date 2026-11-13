//! Casos de uso del editor cartográfico (RF-EDI-01..04) y del alta en línea (RF-MOV-01).
//! Cada uno en una transacción con RLS.

use catastro_core::compartido::{Actor, Resultado};
use catastro_core::ordenes::{DetalleOt, EstadoOt, EventoOt, RepoOrdenes, ResumenOt, ValidacionTrazo};
use catastro_core::puertos::{Almacen, Reloj, Transaccion};
use catastro_core::tramites::{
    DetalleTramite, EventoTramite, NuevoTramite, PLAZO_DIAS_HABILES, RepoTramites, TipoTramite, sumar_dias_habiles,
};
use catastro_core::valores::PartesClave;
use catastro_core::{ClaveCatastral, Contexto, ErrorDominio};
use rust_decimal::Decimal;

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

/// Polígono de vértices `[longitud, latitud]` (WGS84, RF-EDI-02) a GeoJSON; cierra el anillo.
pub fn poligono(vertices: &[[f64; 2]]) -> Resultado<String> {
    let invalido = |m: &str| ErrorDominio::en("vertices", m);
    if !(3..=500).contains(&vertices.len()) {
        return Err(invalido("El polígono necesita de 3 a 500 vértices"));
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

/// La orden y, si tiene borrador, cómo valida hoy (otro predio pudo aparecer entretanto).
pub async fn detalle<A>(almacen: &A, ctx: &Contexto, id: i64) -> Resultado<(DetalleOt, Option<ValidacionTrazo>)>
where
    A: Almacen,
    A::Tx: RepoOrdenes,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let d = tx
        .detalle_ot(id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("orden de trabajo"))?;
    let v = match &d.borrador {
        Some(b) => Some(tx.validar_trazo(d.predio_id, &b.to_string()).await?),
        None => None,
    };
    tx.confirmar().await?;
    Ok((d, v))
}

/// Validación en vivo mientras el editor dibuja; no guarda nada.
pub async fn validar<A>(almacen: &A, ctx: &Contexto, id: i64, vertices: &[[f64; 2]]) -> Resultado<ValidacionTrazo>
where
    A: Almacen,
    A::Tx: RepoOrdenes,
{
    let geojson = poligono(vertices)?;
    let mut tx = almacen.iniciar(ctx).await?;
    let d = tx
        .detalle_ot(id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("orden de trabajo"))?;
    let v = tx.validar_trazo(d.predio_id, &geojson).await?;
    tx.confirmar().await?;
    Ok(v)
}

/// Aplica un evento de la OT con el bloqueo puesto; `antes` corre dentro de la misma
/// transacción (guardar o borrar el borrador, autorizar el alta).
async fn con_ot<A, F>(almacen: &A, ctx: &Contexto, id: i64, evento: EventoOt, antes: F) -> Resultado<DetalleOt>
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
    ot.aplicar(&evento, &actor, d.borrador.is_some())?;
    antes(&mut tx, &d, &actor).await?;
    tx.guardar_ot(&ot).await?;
    let d = tx
        .detalle_ot(id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("orden de trabajo"))?;
    tx.confirmar().await?;
    Ok(d)
}

/// RF-EDI-01/03: el editor guarda su borrador; se rechaza si no valida.
pub async fn trazar<A>(almacen: &A, ctx: &Contexto, id: i64, vertices: &[[f64; 2]]) -> Resultado<DetalleOt>
where
    A: Almacen,
    A::Tx: RepoOrdenes + RepoTramites,
{
    let geojson = poligono(vertices)?;
    con_ot(
        almacen,
        ctx,
        id,
        EventoOt::Trazar,
        async |tx: &mut A::Tx, d: &DetalleOt, _: &Actor| {
            let v = tx.validar_trazo(d.predio_id, &geojson).await?;
            if let Some(p) = v.problema() {
                return Err(ErrorDominio::en("vertices", p));
            }
            tx.guardar_borrador(id, d.predio_id, Some(&geojson)).await?;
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
            tx.guardar_borrador(id, d.predio_id, None).await?;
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

/// RF-EDI-04 / ERS §7.3: el Director autoriza. En la misma transacción: clave de 22
/// dígitos con su verificador, predio activo con el trazo, propiedad, ficha catastral y
/// trámite emitido. Los triggers de PostGIS revalidan el trazo.
pub async fn autorizar<A>(almacen: &A, ctx: &Contexto, id: i64) -> Resultado<DetalleOt>
where
    A: Almacen,
    A::Tx: RepoOrdenes + RepoTramites,
{
    con_ot(
        almacen,
        ctx,
        id,
        EventoOt::Autorizar,
        async |tx: &mut A::Tx, d: &DetalleOt, actor: &Actor| {
            if d.tipo_tramite != TipoTramite::Alta {
                return Err(ErrorDominio::Conflicto("Por ahora solo se autorizan altas".into()));
            }
            let u = tx
                .ubicacion_borrador(id, d.predio_id)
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
            let digito = clave.as_str().chars().last().unwrap_or('0');
            let mut t = tx
                .para_actualizar(&d.resumen.tramite_folio)
                .await?
                .ok_or(ErrorDominio::NoEncontrado("trámite"))?;
            tx.aplicar_alta(id, t.id, d.predio_id, &u, digito)
                .await?
                .map_err(ErrorDominio::Conflicto)?;
            let cambio = t.transicionar(EventoTramite::Firmar, Some(actor), None)?;
            if !tx.guardar_estado(&t, &cambio).await? {
                return Err(ErrorDominio::Conflicto("El trámite cambió mientras tanto".into()));
            }
            Ok(())
        },
    )
    .await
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
