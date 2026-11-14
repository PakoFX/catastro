//! Casos de uso de trámites. Cada uno en una transacción con RLS.

use catastro_core::administracion::Pagina;
use catastro_core::compartido::{Actor, DocumentoId, Resultado};
use catastro_core::documentos::{
    self as docs, EstadoDocumento, EventoDocumento, NuevoDocumento, RepoDocumentos, extension, puede_subir, situacion,
    tipo_archivo,
};
use catastro_core::ordenes::RepoOrdenes;
use catastro_core::propiedad::{PLAZO_OPOSICION_DIAS_HABILES, RepoPropiedad};
use catastro_core::puertos::{Almacen, Reloj, Transaccion};
use catastro_core::tramites::{
    DetalleTramite, EstadoTramite, EventoTramite, FiltroTramites, NuevoTramite, PLAZO_DIAS_HABILES, RepoTramites,
    ResumenTramite, TipoTramite, Tramite, sumar_dias_habiles,
};
use catastro_core::{Contexto, ErrorDominio};
use sha2::{Digest, Sha256};
use uuid::Uuid;

use crate::infra::archivos::Archivos;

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

// ---------------------------------------------------------------------
// Expediente (RF-DOC-01/02/05)
// ---------------------------------------------------------------------

/// Antes de subir nada: es el solicitante, el trámite admite documentos y pide ese tipo.
async fn validar_subida<T: RepoTramites + RepoDocumentos>(
    tx: &mut T,
    actor: &Actor,
    folio: &str,
    clave: &str,
) -> Resultado<Tramite> {
    let t = tx
        .para_actualizar(folio)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("trámite"))?;
    if t.solicitante_id != actor.usuario_id {
        return Err(ErrorDominio::Prohibido(
            "solo quien solicitó el trámite sube documentos",
        ));
    }
    if !matches!(t.estado, EstadoTramite::Recibido | EstadoTramite::Observaciones) {
        return Err(ErrorDominio::Conflicto(format!(
            "El trámite está en «{}»; ya no recibe documentos",
            t.estado.as_str()
        )));
    }
    let (requisitos, vigentes) = tx.expediente(folio).await?;
    puede_subir(&requisitos, &vigentes, clave)?;
    Ok(t)
}

/// El solicitante sube un documento. El archivo va a R2 con la transacción cerrada; si
/// la segunda transacción falla, queda un objeto huérfano.
/// ponytail: huérfanos posibles; limpieza periódica si llegan a pesar.
/// Con todo lo obligatorio entregado, el trámite pasa a revisión.
pub async fn subir_documento<A>(
    almacen: &A,
    archivos: &Archivos,
    ctx: &Contexto,
    folio: &str,
    clave: &str,
    datos: Vec<u8>,
) -> Resultado<DetalleTramite>
where
    A: Almacen,
    A::Tx: RepoTramites + RepoDocumentos,
{
    let actor = ctx.actor()?.clone();
    let clave = clave.trim().to_uppercase();
    let mime = tipo_archivo(&datos)?;
    let bytes = u32::try_from(datos.len()).map_err(|_| ErrorDominio::en("archivo", "Archivo demasiado grande"))?;
    let sha256: [u8; 32] = Sha256::digest(&datos).into();

    let mut tx = almacen.iniciar(ctx).await?;
    validar_subida(&mut tx, &actor, folio, &clave).await?;
    tx.confirmar().await?;

    let llave = format!("tramites/{folio}/{}.{}", Uuid::now_v7(), extension(mime));
    archivos.guardar(&llave, mime, datos).await?;

    let mut tx = almacen.iniciar(ctx).await?;
    let mut t = validar_subida(&mut tx, &actor, folio, &clave).await?;
    // Sin validadores automáticos todavía (RF-DOC-03): el sistema lo manda a revisión manual.
    let validando = docs::aplicar(EstadoDocumento::Pendiente, &EventoDocumento::TomarValidacion, None)?;
    let estado = docs::aplicar(validando.estado, &EventoDocumento::EnviarARevision, None)?.estado;
    tx.registrar(&NuevoDocumento {
        tramite_id: t.id,
        estado,
        clave,
        storage_key: llave,
        sha256,
        mime: mime.to_owned(),
        bytes,
    })
    .await?;
    let (requisitos, vigentes) = tx.expediente(folio).await?;
    if situacion(&requisitos, &vigentes).completo() {
        let cambio = match t.estado {
            EstadoTramite::Recibido => t.transicionar(EventoTramite::DocumentosCompletos, None, None)?,
            _ => t.transicionar(EventoTramite::Corregir, Some(&actor), None)?,
        };
        if !tx.guardar_estado(&t, &cambio).await? {
            return Err(ErrorDominio::Conflicto(
                "El trámite cambió mientras tanto; vuelve a cargarlo".into(),
            ));
        }
    }
    let d = tx.detalle(folio).await?.ok_or(ErrorDominio::NoEncontrado("trámite"))?;
    tx.confirmar().await?;
    Ok(d)
}

/// Ventanilla aprueba o rechaza un documento (RF-DOC-05). Al revisar el último,
/// el trámite pasa solo: todo aprobado → por pagar (o por autorizar si es exento);
/// algo rechazado → observaciones.
pub async fn revisar_documento<A, R>(
    almacen: &A,
    reloj: &R,
    ctx: &Contexto,
    folio: &str,
    documento: DocumentoId,
    evento: EventoDocumento,
) -> Resultado<DetalleTramite>
where
    A: Almacen,
    A::Tx: RepoTramites + RepoDocumentos + RepoOrdenes + RepoPropiedad,
    R: Reloj,
{
    let actor = ctx.actor()?.clone();
    let mut tx = almacen.iniciar(ctx).await?;
    let mut t = tx
        .para_actualizar(folio)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("trámite"))?;
    if t.estado != EstadoTramite::EnRevision {
        return Err(ErrorDominio::Conflicto(format!(
            "El trámite está en «{}»; no hay documentos por revisar",
            t.estado.as_str()
        )));
    }
    if t.solicitante_id == actor.usuario_id {
        return Err(ErrorDominio::SeparacionFunciones("nadie revisa su propio trámite"));
    }
    let doc = tx
        .obtener_para_actualizar(t.id, documento)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("documento"))?;
    let cambio = docs::aplicar(doc.estado, &evento, Some(&actor))?;
    tx.guardar_estado_documento(doc.id, &cambio).await?;

    let (requisitos, vigentes) = tx.expediente(folio).await?;
    let s = situacion(&requisitos, &vigentes);
    let cambio = match s.dictamen() {
        // RF-PAG-08: exento (municipal, ejido, institución) → directo a firma, sin orden de pago.
        // RF-MOV-01..05: los movimientos pasan a la orden de trabajo (editor o Director).
        // ponytail: sin orden de pago; cobrarlos cuando haya tarifa de alta/fusión/subdivisión.
        Some(true)
            if matches!(
                t.tipo,
                TipoTramite::Alta
                    | TipoTramite::Fusion
                    | TipoTramite::Subdivision
                    | TipoTramite::Baja
                    | TipoTramite::CambioPropietario
            ) =>
        {
            tx.abrir_ot(t.id, t.tipo, actor.usuario_id).await?;
            if t.tipo == TipoTramite::CambioPropietario {
                // RF-MOV-02: desde hoy corre el plazo para que el propietario se oponga.
                let hoy = reloj.hoy();
                let inhabiles = tx.dias_inhabiles(hoy, hoy + chrono::Days::new(30)).await?;
                tx.abrir_oposicion(t.id, sumar_dias_habiles(hoy, PLAZO_OPOSICION_DIAS_HABILES, &inhabiles))
                    .await?;
            }
            Some(t.transicionar(EventoTramite::AprobarExento, Some(&actor), None)?)
        }
        Some(true) => {
            let evento = if tx.exento(t.id).await? {
                EventoTramite::AprobarExento
            } else {
                EventoTramite::AprobarExpediente
            };
            Some(t.transicionar(evento, Some(&actor), None)?)
        }
        Some(false) => Some(t.transicionar(EventoTramite::Observar, Some(&actor), Some(s.observaciones()))?),
        None => None,
    };
    if let Some(c) = cambio
        && !tx.guardar_estado(&t, &c).await?
    {
        return Err(ErrorDominio::Conflicto(
            "El trámite cambió mientras tanto; vuelve a cargarlo".into(),
        ));
    }
    let d = tx.detalle(folio).await?.ok_or(ErrorDominio::NoEncontrado("trámite"))?;
    tx.confirmar().await?;
    Ok(d)
}

/// El archivo de un documento, si quien pide ve el trámite (RLS).
pub async fn archivo_documento<A>(
    almacen: &A,
    archivos: &Archivos,
    ctx: &Contexto,
    folio: &str,
    documento: DocumentoId,
) -> Resultado<(Vec<u8>, String)>
where
    A: Almacen,
    A::Tx: RepoDocumentos,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let (llave, mime) = tx
        .archivo(folio, documento)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("documento"))?;
    tx.confirmar().await?;
    Ok((archivos.leer(&llave).await?, mime))
}
