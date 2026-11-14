//! Casos de uso de recibos por vivienda (RF-40..42). Lo externo (R2) nunca con la
//! transacción abierta: se valida, se sube el archivo y se registra en otra.

use catastro_core::compartido::{Pagina, PredioId, Resultado};
use catastro_core::documentos::{extension, tipo_archivo};
use catastro_core::puertos::{Almacen, Transaccion};
use catastro_core::recibos::{
    Contrato, ContratoId, DatosRecibo, NuevoRecibo, OrigenRecibo, Rechazo, Recibo, ReciboServicioId,
    RepoRecibosServicio, TipoServicio, leer_convenio,
};
use catastro_core::{Contexto, ErrorDominio};
use chrono::NaiveDate;
use sha2::{Digest, Sha256};
use uuid::Uuid;

use crate::infra::archivos::Archivos;

/// Lo que ve la pantalla de recibos de un predio.
pub struct VistaRecibos {
    pub contratos: Vec<Contrato>,
    pub ultimos: Vec<Recibo>,
    pub historial: Vec<Recibo>,
    pub total: i64,
}

async fn predio<T: RepoRecibosServicio>(tx: &mut T, uuid: Uuid) -> Resultado<PredioId> {
    tx.predio(uuid).await?.ok_or(ErrorDominio::NoEncontrado("predio"))
}

pub async fn consultar<A>(
    almacen: &A,
    ctx: &Contexto,
    uuid: Uuid,
    servicio: TipoServicio,
    pagina: Pagina,
) -> Resultado<VistaRecibos>
where
    A: Almacen,
    A::Tx: RepoRecibosServicio,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let p = predio(&mut tx, uuid).await?;
    let contratos = tx.contratos(p).await?;
    let ultimos = tx.ultimos(p).await?;
    let (historial, total) = tx.recibos(p, servicio, pagina).await?;
    tx.confirmar().await?;
    Ok(VistaRecibos {
        contratos,
        ultimos,
        historial,
        total,
    })
}

/// RF-41: liga un RPU de CFE o una cuenta de CMAS al predio.
pub async fn vincular<A>(
    almacen: &A,
    ctx: &Contexto,
    uuid: Uuid,
    proveedor: &str,
    cuenta: &str,
    titular: Option<&str>,
) -> Resultado<Contrato>
where
    A: Almacen,
    A::Tx: RepoRecibosServicio,
{
    let usuario = ctx.actor()?.usuario_id;
    let cuenta: String = cuenta.split_whitespace().collect();
    let titular = titular.map(str::trim).filter(|t| !t.is_empty());
    let mut tx = almacen.iniciar(ctx).await?;
    let p = predio(&mut tx, uuid).await?;
    let prov = tx
        .proveedor(proveedor.trim())
        .await?
        .ok_or(ErrorDominio::en("proveedor", "Elige CFE o CMAS"))?;
    if !tx.cuenta_valida(prov.id, &cuenta).await? {
        let formato = match prov.servicio {
            TipoServicio::Luz => "El RPU de CFE son 12 dígitos",
            _ => "La cuenta de CMAS es como 00-118-4402",
        };
        return Err(ErrorDominio::en("numero_cuenta", formato));
    }
    if let Some((_, otro)) = tx.contrato_por_cuenta(prov.id, &cuenta).await? {
        return Err(ErrorDominio::Conflicto(if otro == p {
            "Esa cuenta ya está vinculada a este predio".into()
        } else {
            "Esa cuenta ya está vinculada a otro predio".into()
        }));
    }
    // ponytail: dos vinculaciones simultáneas de la misma cuenta chocan con el EXCLUDE (500);
    // mapear 23P01 a 409 si llega a pasar.
    let id = tx.vincular(p, prov.id, &cuenta, titular, usuario).await?;
    tx.confirmar().await?;
    Ok(Contrato {
        id,
        servicio: prov.servicio,
        proveedor: prov.clave,
        numero_cuenta: cuenta,
    })
}

/// Lo que se revisa antes y después de subir el archivo: el contrato es del predio
/// y el periodo está libre.
async fn validar_subida<T: RepoRecibosServicio>(
    tx: &mut T,
    uuid: Uuid,
    contrato: ContratoId,
    datos: &DatosRecibo,
) -> Resultado<()> {
    let p = predio(tx, uuid).await?;
    if !tx.contratos(p).await?.iter().any(|c| c.id == contrato) {
        return Err(ErrorDominio::en(
            "contrato",
            "Ese servicio no está vinculado a este predio",
        ));
    }
    if tx
        .periodo_ocupado(contrato, datos.periodo_inicio, datos.periodo_fin)
        .await?
    {
        return Err(ErrorDominio::Conflicto(
            "Ya hay un recibo de ese servicio en ese periodo".into(),
        ));
    }
    Ok(())
}

/// Recibo que llega de la pantalla: datos, archivo opcional y quién lo trae.
pub struct Subida {
    pub contrato: ContratoId,
    pub datos: DatosRecibo,
    pub archivo: Option<Vec<u8>>,
    pub origen: OrigenRecibo,
}

/// RF-41/42: el ciudadano sube su recibo (con archivo) o ventanilla lo captura (archivo opcional).
pub async fn subir<A>(
    almacen: &A,
    archivos: &Archivos,
    ctx: &Contexto,
    uuid: Uuid,
    subida: Subida,
) -> Resultado<ReciboServicioId>
where
    A: Almacen,
    A::Tx: RepoRecibosServicio,
{
    let Subida {
        contrato,
        datos,
        archivo,
        origen,
    } = subida;
    datos.validar()?;
    if origen == OrigenRecibo::CargaCiudadano && archivo.is_none() {
        return Err(ErrorDominio::en("archivo", "Adjunta el PDF o la foto del recibo"));
    }
    let archivo = archivo.map(|d| tipo_archivo(&d).map(|m| (d, m))).transpose()?;

    let mut tx = almacen.iniciar(ctx).await?;
    validar_subida(&mut tx, uuid, contrato, &datos).await?;
    tx.confirmar().await?;

    let guardado = match archivo {
        Some((d, mime)) => {
            let sha: [u8; 32] = Sha256::digest(&d).into();
            let llave = format!("recibos/{uuid}/{}.{}", Uuid::now_v7(), extension(mime));
            archivos.guardar(&llave, mime, d).await?;
            Some((llave, sha))
        }
        None => None,
    };

    let mut tx = almacen.iniciar(ctx).await?;
    validar_subida(&mut tx, uuid, contrato, &datos).await?;
    let id = tx
        .registrar(&NuevoRecibo {
            contrato,
            datos,
            origen,
            lote: None,
            archivo: guardado,
        })
        .await?;
    tx.confirmar().await?;
    Ok(id)
}

pub async fn archivo<A>(
    almacen: &A,
    archivos: &Archivos,
    ctx: &Contexto,
    uuid: Uuid,
    recibo: ReciboServicioId,
) -> Resultado<(Vec<u8>, &'static str)>
where
    A: Almacen,
    A::Tx: RepoRecibosServicio,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let p = predio(&mut tx, uuid).await?;
    let llave = tx
        .archivo(p, recibo)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("archivo"))?;
    tx.confirmar().await?;
    let datos = archivos.leer(&llave).await?;
    let mime = tipo_archivo(&datos)?;
    Ok((datos, mime))
}

/// Resultado de cargar un archivo de convenio.
pub struct CargaConvenio {
    pub lote: i64,
    pub aceptados: usize,
    pub rechazos: Vec<Rechazo>,
}

/// RF-42: ventanilla carga el archivo de convenio de CFE o CMAS. Todo en una
/// transacción: el lote y sus recibos entran juntos; las filas malas quedan en el reporte.
pub async fn cargar_convenio<A>(
    almacen: &A,
    ctx: &Contexto,
    proveedor: &str,
    archivo: &[u8],
) -> Resultado<CargaConvenio>
where
    A: Almacen,
    A::Tx: RepoRecibosServicio,
{
    let usuario = ctx.actor()?.usuario_id;
    let texto =
        std::str::from_utf8(archivo).map_err(|_| ErrorDominio::en("archivo", "El archivo debe estar en UTF-8"))?;
    let (filas, mut rechazos) = leer_convenio(texto)?;
    if filas.is_empty() && rechazos.is_empty() {
        return Err(ErrorDominio::en("archivo", "El archivo no trae recibos"));
    }
    let sha: [u8; 32] = Sha256::digest(archivo).into();

    let mut tx = almacen.iniciar(ctx).await?;
    let prov = tx
        .proveedor(proveedor.trim())
        .await?
        .ok_or(ErrorDominio::en("proveedor", "Elige CFE o CMAS"))?;
    if tx.lote_cargado(&sha).await? {
        return Err(ErrorDominio::Conflicto("Ese archivo ya se cargó".into()));
    }
    // Primero se decide qué entra (el lote guarda los totales y no se edita).
    let mut aceptados: Vec<(ContratoId, DatosRecibo)> = Vec::new();
    for f in filas {
        let traslapa = |c: ContratoId, a: NaiveDate, b: NaiveDate| {
            aceptados
                .iter()
                .any(|(x, d)| *x == c && d.periodo_inicio < b && a < d.periodo_fin)
        };
        let motivo = match tx.contrato_por_cuenta(prov.id, &f.cuenta).await? {
            None => Some(format!("La cuenta {} no está vinculada a ningún predio", f.cuenta)),
            Some((c, _)) if traslapa(c, f.datos.periodo_inicio, f.datos.periodo_fin) => {
                Some("Periodo repetido dentro del archivo".into())
            }
            Some((c, _))
                if tx
                    .periodo_ocupado(c, f.datos.periodo_inicio, f.datos.periodo_fin)
                    .await? =>
            {
                Some("Ya hay un recibo de esa cuenta en ese periodo".into())
            }
            Some((c, _)) => {
                aceptados.push((c, f.datos));
                None
            }
        };
        if let Some(motivo) = motivo {
            rechazos.push(Rechazo { linea: f.linea, motivo });
        }
    }
    rechazos.sort_by_key(|r| r.linea);
    let total = i32::try_from(aceptados.len() + rechazos.len()).unwrap_or(i32::MAX);
    let malos = i32::try_from(rechazos.len()).unwrap_or(i32::MAX);
    let lote = tx.crear_lote(prov.id, &sha, total, malos, usuario).await?;
    for (contrato, datos) in &aceptados {
        tx.registrar(&NuevoRecibo {
            contrato: *contrato,
            datos: datos.clone(),
            origen: OrigenRecibo::ConvenioArchivo,
            lote: Some(lote),
            archivo: None,
        })
        .await?;
    }
    tx.confirmar().await?;
    Ok(CargaConvenio {
        lote: lote.0,
        aceptados: aceptados.len(),
        rechazos,
    })
}
