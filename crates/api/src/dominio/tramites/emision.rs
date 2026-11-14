//! Firma del Director y emisión de la cédula o la constancia (RF-TRA-05..09, RF-43, RF-44).
//! Firmar pasa el trámite a «emitido» y encola `EmitirDocumento`; el worker arma el PDF
//! con la transacción cerrada, lo firma, lo sube y lo registra (idempotente por trámite).

use chrono::{DateTime, Datelike, Duration, Utc};
use rust_decimal::Decimal;
use serde_json::json;
use sha2::{Digest, Sha256};
use uuid::Uuid;

use catastro_core::compartido::{Resultado, TramiteId};
use catastro_core::emision::{DatosEmision, DocumentoTramite, NuevaEmision, RepoEmision};
use catastro_core::firmas::CargaFirmada;
use catastro_core::pagos::RepoRecibos;
use catastro_core::puertos::{Almacen, ColaTrabajo, Firmador, Trabajo, Transaccion};
use catastro_core::tramites::{DetalleTramite, EventoTramite, RepoTramites, TipoTramite};
use catastro_core::{Contexto, Dinero, ErrorDominio};

use crate::dominio::pagos::recibo::{HORA_LOCAL, infra};
use crate::infra::archivos::Archivos;
use crate::infra::pdf;

const MESES: [&str; 12] = [
    "enero",
    "febrero",
    "marzo",
    "abril",
    "mayo",
    "junio",
    "julio",
    "agosto",
    "septiembre",
    "octubre",
    "noviembre",
    "diciembre",
];

/// RF-TRA-07/09: el Director firma un trámite «por autorizar» (pagado o exento, con
/// expediente aprobado). Necesita llave de firma vigente; la constancia, además, que
/// el predio no deba nada.
pub async fn firmar<A>(almacen: &A, ctx: &Contexto, folio: &str) -> Resultado<DetalleTramite>
where
    A: Almacen,
    A::Tx: RepoTramites + RepoEmision + ColaTrabajo,
{
    let actor = ctx.actor()?.clone();
    let mut tx = almacen.iniciar(ctx).await?;
    let mut t = tx
        .para_actualizar(folio)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("trámite"))?;
    if !matches!(t.tipo, TipoTramite::Cedula | TipoTramite::NoAdeudo) {
        return Err(ErrorDominio::Conflicto(
            "Este trámite se autoriza desde su orden de trabajo".into(),
        ));
    }
    let cambio = t.transicionar(EventoTramite::Firmar, Some(&actor), None)?;
    if !tx.tiene_llave(actor.usuario_id).await? {
        return Err(ErrorDominio::Conflicto(
            "No tienes una llave de firma vigente; pídela al administrador".into(),
        ));
    }
    let datos = tx
        .datos_emision(t.id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("predio del trámite"))?;
    if datos.clave.is_none() {
        return Err(ErrorDominio::Conflicto(
            "El predio aún no tiene clave catastral; no se puede emitir".into(),
        ));
    }
    if t.tipo == TipoTramite::NoAdeudo && !datos.sin_adeudo() {
        return Err(ErrorDominio::Conflicto(
            "El predio tiene adeudo de predial; no procede la constancia".into(),
        ));
    }
    if !tx.guardar_estado(&t, &cambio).await? {
        return Err(ErrorDominio::Conflicto(
            "El trámite cambió mientras tanto; vuelve a cargarlo".into(),
        ));
    }
    tx.encolar(&Trabajo::EmitirDocumento { tramite_id: t.id }, None).await?;
    let d = tx.detalle(folio).await?.ok_or(ErrorDominio::NoEncontrado("trámite"))?;
    tx.confirmar().await?;
    Ok(d)
}

/// El Director regresa el trámite a observaciones con motivo (ERS §8.1).
pub async fn regresar<A>(almacen: &A, ctx: &Contexto, folio: &str, motivo: String) -> Resultado<DetalleTramite>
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
    let cambio = t.transicionar(EventoTramite::Regresar, Some(&actor), Some(motivo))?;
    if !tx.guardar_estado(&t, &cambio).await? {
        return Err(ErrorDominio::Conflicto(
            "El trámite cambió mientras tanto; vuelve a cargarlo".into(),
        ));
    }
    let d = tx.detalle(folio).await?.ok_or(ErrorDominio::NoEncontrado("trámite"))?;
    tx.confirmar().await?;
    Ok(d)
}

/// El documento emitido de un trámite visible (RLS), si ya existe.
pub async fn documento<A>(almacen: &A, ctx: &Contexto, folio: &str) -> Resultado<Option<DocumentoTramite>>
where
    A: Almacen,
    A::Tx: RepoTramites + RepoEmision,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let t = tx
        .para_actualizar(folio)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("trámite"))?;
    let d = tx.documento_del_tramite(t.id).await?;
    tx.confirmar().await?;
    Ok(d)
}

/// El PDF del documento emitido: (folio, bytes).
pub async fn pdf_documento<A>(
    almacen: &A,
    archivos: &Archivos,
    ctx: &Contexto,
    folio: &str,
) -> Resultado<(String, Vec<u8>)>
where
    A: Almacen,
    A::Tx: RepoTramites + RepoEmision,
{
    let d = documento(almacen, ctx, folio)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("documento emitido"))?;
    Ok((d.folio, archivos.leer(&d.pdf_llave).await?))
}

fn fecha_larga(f: DateTime<chrono::FixedOffset>) -> String {
    format!("{} de {} de {}", f.day(), MESES[f.month0() as usize], f.year())
}

fn primera_mayuscula(s: &str) -> String {
    let s = s.replace('_', " ");
    let mut c = s.chars();
    c.next()
        .map_or_else(String::new, |p| p.to_uppercase().chain(c).collect())
}

fn pesos(d: Decimal) -> String {
    Dinero::redondear(d.max(Decimal::ZERO)).map_or_else(|_| d.to_string(), |p| p.to_string())
}

fn o_guion(s: &Option<String>) -> String {
    s.clone().filter(|s| !s.trim().is_empty()).unwrap_or_else(|| "—".into())
}

/// Lo que imprime el PDF (y se guarda como `datos_formato`), todo ya en texto.
fn formato(
    d: &DatosEmision,
    clave: &str,
    folio: &str,
    emitido: DateTime<Utc>,
    vigente_hasta: chrono::NaiveDate,
    url: &str,
    kid: &str,
) -> Resultado<serde_json::Value> {
    let local = emitido.with_timezone(&HORA_LOCAL);
    let calle = [d.calle.as_deref(), d.numero.as_deref()]
        .into_iter()
        .flatten()
        .collect::<Vec<_>>()
        .join(" ");
    let domicilio = [
        Some(calle.clone()).filter(|c| !c.is_empty()),
        d.colonia.as_ref().map(|c| format!("Col. {c}")),
        d.codigo_postal.as_ref().map(|c| format!("C.P. {c}")),
        Some("Coatzacoalcos, Ver.".into()),
    ]
    .into_iter()
    .flatten()
    .collect::<Vec<_>>()
    .join(", ");
    let titular = [
        Some(d.nombres.clone()),
        d.apellido_paterno.clone(),
        d.apellido_materno.clone(),
    ]
    .into_iter()
    .flatten()
    .collect::<Vec<_>>()
    .join(" ");
    let mut f = json!({
        "folio": folio,
        "ejercicio": local.format("%Y").to_string(),
        "fecha": local.format("%d/%m/%Y").to_string(),
        "vigente_hasta": vigente_hasta.format("%d/%m/%Y").to_string(),
        "lugar_fecha": format!("Coatzacoalcos, Ver., {}", fecha_larga(local)),
        "clave": clave,
        "tramite": d.tramite_folio,
        "titular": titular,
        "curp": o_guion(&d.curp),
        "domicilio": domicilio,
        "superficie": format!("{:.2} m²", d.superficie_m2),
        "tipo_registro": primera_mayuscula(&d.tipo_registro),
        "url_verificacion": url,
        "kid": kid,
    });
    let extra = match d.tipo {
        TipoTramite::NoAdeudo => json!({
            "recibo": o_guion(&d.recibo),
            "hace_constar": format!(
                "Que, de acuerdo con el padrón de contribuyentes del impuesto predial, el predio descrito no presenta \
                 adeudos del impuesto predial ni de derechos municipales al día {}.",
                fecha_larga(local)
            ),
            "periodos": d.ejercicios.iter().map(|e| json!({
                "ejercicio": e.ejercicio.to_string(),
                "bimestres": e.bimestres,
                "importe": pesos(e.importe),
                "pagado": pesos(e.pagado),
                "saldo": pesos(e.saldo),
            })).collect::<Vec<_>>(),
        }),
        _ => {
            let v = d.valuar().map_err(infra)?;
            // Componentes de la clave (0001_schema: 2+3+4+2+3+3+2+2+1 = 22).
            let partes = [
                ("Z.CAT", 0..2),
                ("MPIO", 2..5),
                ("LOC", 5..9),
                ("REG", 9..11),
                ("MANZ", 11..14),
                ("LOTE", 14..17),
                ("NIV", 17..19),
                ("DEPTO", 19..21),
                ("D.V.", 21..22),
            ];
            json!({
                "clave": partes.map(|(n, r)| [n, clave.get(r).unwrap_or("")]),
                "motivo": "Actualización de la información catastral, a instancia del propietario",
                "apellido_paterno": o_guion(&d.apellido_paterno).to_uppercase(),
                "apellido_materno": o_guion(&d.apellido_materno).to_uppercase(),
                "nombres": d.nombres.to_uppercase(),
                "destino": primera_mayuscula(&d.uso),
                "calle": if calle.is_empty() { "—".into() } else { calle },
                "colonia": o_guion(&d.colonia),
                "codigo_postal": o_guion(&d.codigo_postal),
                "tipo_predio": primera_mayuscula(&d.tipo_predio),
                "tipo_suelo": d.tipo_suelo.as_deref().map_or_else(
                    || format!("No aplica ({})", d.tipo_predio.replace('_', " ")),
                    primera_mayuscula,
                ),
                "tipo_avaluo": if v.provisional { "Provisional" } else { "Catastral" },
                "coeficientes": if d.coeficientes.is_empty() {
                    "Sin méritos ni deméritos registrados".to_owned()
                } else {
                    d.coeficientes.iter().map(|(c, f)| format!("{} {f:.2}", primera_mayuscula(c))).collect::<Vec<_>>().join(" · ")
                },
                "construcciones": d.construcciones.iter().map(|c| json!({
                    "tipo": c.tipologia,
                    "estado": c.estado,
                    "terminacion": c.terminacion,
                    "anio": c.anio.to_string(),
                    "area": format!("{:.2} m²", c.area_m2),
                })).collect::<Vec<_>>(),
                "valor_terreno": v.terreno.to_string(),
                "valor_construcciones": v.construcciones.to_string(),
                "valor_total": v.total.to_string(),
                "fundamento": format!(
                    "Ley de Catastro del Estado de Veracruz, Arts. 5 fracc. XXVII, 6 inciso q y 24. Valor determinado desde el {}.",
                    local.format("%d/%m/%Y")
                ),
            })
        }
    };
    if let (Some(f), serde_json::Value::Object(e)) = (f.as_object_mut(), extra) {
        f.extend(e);
    }
    Ok(f)
}

/// Worker: genera, firma, sube y registra la cédula o la constancia del trámite.
pub async fn emitir_documento<A, F>(
    almacen: &A,
    firmador: &F,
    archivos: &Archivos,
    url_publica: &str,
    ctx: &Contexto,
    tramite: TramiteId,
) -> Resultado<DocumentoTramite>
where
    A: Almacen,
    A::Tx: RepoEmision + RepoRecibos,
    F: Firmador,
{
    let (datos, folio, (llave_id, titular)) = {
        let mut tx = almacen.iniciar(ctx).await?;
        if let Some(d) = tx.documento_del_tramite(tramite).await? {
            return Ok(d);
        }
        let datos = tx
            .datos_emision(tramite)
            .await?
            .ok_or(ErrorDominio::NoEncontrado("trámite con predio"))?;
        let llave = tx
            .llave_vigente(firmador.kid())
            .await?
            .ok_or_else(|| infra(format!("la llave {} no está vigente", firmador.kid())))?;
        if datos.autorizado_por != Some(llave.1) {
            return Err(infra(format!(
                "la llave {} no es de quien autorizó {}",
                firmador.kid(),
                datos.tramite_folio
            )));
        }
        let folio = tx.reservar_folio(datos.tipo).await?;
        tx.confirmar().await?;
        (datos, folio, llave)
    };
    let dias = datos
        .tipo
        .vigencia_dias()
        .ok_or_else(|| infra("ese trámite no emite documento"))?;
    let emitido_en = Utc::now();
    let vigente_hasta = emitido_en.with_timezone(&HORA_LOCAL).date_naive() + Duration::days(dias.into());
    let uuid = Uuid::now_v7();
    let url = format!("{}/v/{uuid}", url_publica.trim_end_matches('/'));
    let clave = datos
        .clave
        .clone()
        .ok_or_else(|| infra("el predio no tiene clave catastral"))?;
    let impreso = formato(&datos, &clave, &folio, emitido_en, vigente_hasta, &url, firmador.kid())?;
    let (bytes, carpeta) = {
        let impreso = impreso.clone();
        match datos.tipo {
            TipoTramite::NoAdeudo => (
                tokio::task::spawn_blocking(move || pdf::no_adeudo(&impreso)),
                "constancias",
            ),
            _ => (tokio::task::spawn_blocking(move || pdf::cedula(&impreso)), "cedulas"),
        }
    };
    let bytes = bytes.await.map_err(infra)?.map_err(infra)?;
    let sha = Sha256::digest(&bytes).to_vec();
    let carga = CargaFirmada {
        uuid,
        tipo: datos.tipo.as_str().into(),
        folio: folio.clone(),
        clave: Some(clave.clone()),
        sha256: sha.iter().map(|b| format!("{b:02x}")).collect(),
        vigente_hasta: Some(vigente_hasta),
        kid: firmador.kid().into(),
    };
    let firma = firmador.firmar(&carga.canonica()).await?;
    let pdf_llave = format!("emitidos/{carpeta}/{uuid}.pdf");
    archivos.guardar(&pdf_llave, "application/pdf", bytes).await?;

    let nueva = NuevaEmision {
        tramite_id: tramite,
        predio_id: datos.predio_id,
        tipo: datos.tipo,
        uuid,
        folio,
        clave,
        emitido_en,
        vigente_hasta,
        pdf_llave,
        pdf_sha256: sha,
        carga: serde_json::to_value(&carga).map_err(infra)?,
        firma,
        llave_id,
        firmado_por: titular,
        valuacion: match datos.tipo {
            TipoTramite::NoAdeudo => None,
            _ => Some(datos.valuar().map_err(infra)?),
        },
        datos: match datos.tipo {
            TipoTramite::NoAdeudo => impreso["periodos"].clone(),
            _ => impreso,
        },
    };
    let mut tx = almacen.iniciar(ctx).await?;
    if !tx.guardar_emision(&nueva).await? {
        // Otra corrida ganó: el PDF subido queda huérfano (igual que en el recibo).
        return tx
            .documento_del_tramite(tramite)
            .await?
            .ok_or(ErrorDominio::NoEncontrado("documento emitido"));
    }
    tx.confirmar().await?;
    tracing::info!(folio = %nueva.folio, tramite = tramite.0, "documento emitido");
    Ok(DocumentoTramite {
        folio: nueva.folio,
        uuid,
        pdf_llave: nueva.pdf_llave,
        vigente_hasta: Some(vigente_hasta),
        estado: "vigente".into(),
    })
}
