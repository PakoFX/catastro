//! Recibos por vivienda (RF-40..42, ERS §13): luz, agua y predial de un predio,
//! vinculación de contratos, carga del recibo y archivo de convenio.
//!
//! Quién ve un predio lo decide el RLS de `cartografia.predio`; aquí solo se exige
//! el permiso. Ciudadano: `recibo:subir:propios`. Ventanilla: `recibo:capturar:todos`.

mod servicio;

use std::collections::HashMap;

use axum::Json;
use axum::extract::rejection::PathRejection;
use axum::extract::{Multipart, Path, State};
use axum::http::{StatusCode, header};
use axum::response::IntoResponse;
use catastro_core::recibos::{
    COLUMNAS_CONVENIO, ContratoId, DatosRecibo, OrigenRecibo, Recibo, ReciboServicioId, TipoServicio,
};
use catastro_core::{Actor, Dinero, ErrorDominio, Pagina};
use chrono::{Days, NaiveDate, Utc};
use serde::{Deserialize, Serialize};
use utoipa::{IntoParams, ToSchema};
use utoipa_axum::{router::OpenApiRouter, routes};
use uuid::Uuid;

use crate::app::AppState;
use crate::consulta::Consulta;
use crate::error::{AppError, Problema, Resultado};
use crate::infra::postgres::Pg;
use crate::sesion::Sesion;

const VER: [&str; 3] = ["predio:ver:propios", "predio:ver:instrumento", "predio:ver:todos"];
const SUBIR: [&str; 2] = ["recibo:subir:propios", "recibo:capturar:todos"];
const CAPTURAR: &str = "recibo:capturar:todos";

pub fn router() -> OpenApiRouter<AppState> {
    OpenApiRouter::new()
        .routes(routes!(recibos_predio, subir_recibo))
        .routes(routes!(vincular_servicio))
        .routes(routes!(archivo_recibo))
        .routes(routes!(cargar_convenio))
}

fn exigir_alguno<'a>(s: &'a Sesion, permisos: &[&str]) -> Result<&'a Actor, AppError> {
    let elegido = permisos.iter().copied().find(|p| s.tiene(p)).unwrap_or(permisos[0]);
    s.exigir(elegido)
}

fn uuid(p: Result<Path<Uuid>, PathRejection>) -> Resultado<Uuid> {
    p.map(|Path(u)| u)
        .map_err(|_| ErrorDominio::NoEncontrado("predio").into())
}

// ---------------------------------------------------------------------
// Modelos
// ---------------------------------------------------------------------

#[derive(Deserialize, IntoParams)]
#[into_params(parameter_in = Query)]
pub struct ConsultaRecibos {
    /// `luz`, `agua` o `predial` (por omisión `luz`).
    pub servicio: Option<String>,
    #[param(minimum = 1, example = 1)]
    pub pagina: Option<u32>,
    #[param(minimum = 1, maximum = 100, example = 12)]
    pub por_pagina: Option<u32>,
}

/// Un recibo. `periodo_fin` es el último día facturado.
#[derive(Serialize, ToSchema)]
pub struct ReciboVivienda {
    /// `null` en el predial (sale del historial de Tesorería).
    pub id: Option<i64>,
    /// `luz`, `agua` o `predial`.
    pub servicio: String,
    #[schema(example = "Comisión Federal de Electricidad")]
    pub proveedor: String,
    /// RPU, cuenta de CMAS o clave catastral.
    pub numero_cuenta: String,
    pub periodo_inicio: NaiveDate,
    pub periodo_fin: NaiveDate,
    pub fecha_emision: NaiveDate,
    pub fecha_limite: NaiveDate,
    #[schema(value_type = Option<String>, example = "412")]
    pub consumo: Option<rust_decimal::Decimal>,
    #[schema(example = "kWh")]
    pub unidad: Option<String>,
    #[schema(value_type = String, example = "689.50")]
    pub importe: Dinero,
    /// `pendiente`, `pagado`, `vencido` o `en_aclaracion`. Un pendiente con la fecha límite
    /// pasada llega como `vencido`.
    pub estado: String,
    pub pagado_en: Option<NaiveDate>,
    /// `convenio_archivo`, `carga_ciudadano`, `captura_ventanilla`, `proveedor_simulado` o `padron_predial`.
    pub origen: String,
    /// Hay PDF o foto en `GET /predios/{uuid}/recibos/{id}/archivo`.
    pub con_archivo: bool,
}

impl From<Recibo> for ReciboVivienda {
    fn from(r: Recibo) -> Self {
        let hoy = Utc::now().date_naive();
        let d = r.datos;
        ReciboVivienda {
            id: r.id.map(|i| i.0),
            servicio: r.servicio.as_str().into(),
            proveedor: r.proveedor,
            numero_cuenta: r.numero_cuenta,
            periodo_inicio: d.periodo_inicio,
            periodo_fin: d.periodo_fin - Days::new(1),
            fecha_emision: d.fecha_emision,
            fecha_limite: d.fecha_limite,
            consumo: d.consumo,
            unidad: r.unidad,
            importe: d.importe,
            estado: d.estado.efectivo(d.fecha_limite, hoy).as_str().into(),
            pagado_en: d.pagado_en,
            origen: r.origen.as_str().into(),
            con_archivo: r.con_archivo,
        }
    }
}

/// Contrato de luz o agua vinculado al predio.
#[derive(Serialize, ToSchema)]
pub struct ContratoServicio {
    pub id: i64,
    /// `luz` o `agua`.
    pub servicio: String,
    /// `CFE` o `CMAS`.
    pub proveedor: String,
    #[schema(example = "451200987731")]
    pub numero_cuenta: String,
}

/// Tarjeta de un servicio: sus cuentas y el recibo más reciente.
#[derive(Serialize, ToSchema)]
pub struct ResumenServicio {
    pub servicio: String,
    pub cuentas: Vec<ContratoServicio>,
    pub ultimo: Option<ReciboVivienda>,
}

#[derive(Serialize, ToSchema)]
pub struct RecibosPredio {
    /// Siempre `luz`, `agua` y `predial`, en ese orden.
    pub servicios: Vec<ResumenServicio>,
    /// Historial del servicio pedido, del más reciente al más viejo.
    pub elementos: Vec<ReciboVivienda>,
    pub total: i64,
}

#[derive(Deserialize, ToSchema)]
pub struct VincularServicioBody {
    /// `CFE` o `CMAS`.
    #[schema(example = "CFE")]
    pub proveedor: String,
    /// RPU de CFE (12 dígitos) o cuenta de CMAS (`00-118-4402`). Los espacios se ignoran.
    #[schema(example = "4512 0098 7731")]
    pub numero_cuenta: String,
    /// Como aparece en el recibo.
    pub titular_nombre: Option<String>,
}

/// Recibo para subir (`multipart/form-data`). Fechas `AAAA-MM-DD`.
#[derive(ToSchema)]
#[allow(dead_code)] // solo describe el multipart en OpenAPI
pub struct SubidaRecibo {
    /// Id del contrato (de `servicios[].cuentas`).
    pub contrato: i64,
    pub periodo_inicio: NaiveDate,
    /// Último día facturado.
    pub periodo_fin: NaiveDate,
    pub fecha_emision: NaiveDate,
    pub fecha_limite: NaiveDate,
    #[schema(value_type = Option<String>, example = "412")]
    pub consumo: Option<String>,
    #[schema(example = "689.50")]
    pub importe: String,
    /// `pendiente` (por omisión) o `pagado`.
    pub estado: Option<String>,
    /// Obligatoria si está pagado.
    pub pagado_en: Option<NaiveDate>,
    /// PDF, JPG o PNG hasta 15 MB. Obligatorio para el ciudadano.
    #[schema(value_type = Option<String>, format = Binary)]
    pub archivo: Option<Vec<u8>>,
}

#[derive(Serialize, ToSchema)]
pub struct ReciboCreado {
    pub id: i64,
}

/// Archivo de convenio (`multipart/form-data`).
#[derive(ToSchema)]
#[allow(dead_code)] // solo describe el multipart en OpenAPI
pub struct SubidaConvenio {
    /// `CFE` o `CMAS`.
    pub proveedor: String,
    /// CSV UTF-8 con encabezado
    /// `cuenta,periodo_inicio,periodo_fin,fecha_emision,fecha_limite,consumo,importe,estado,pagado_en`.
    #[schema(value_type = String, format = Binary)]
    pub archivo: Vec<u8>,
}

#[derive(Serialize, ToSchema)]
pub struct FilaRechazada {
    /// Línea del archivo (1 = encabezado).
    pub linea: usize,
    pub motivo: String,
}

#[derive(Serialize, ToSchema)]
pub struct ResultadoConvenio {
    pub lote: i64,
    pub aceptados: usize,
    pub rechazados: Vec<FilaRechazada>,
}

// ---------------------------------------------------------------------
// Rutas
// ---------------------------------------------------------------------

/// RF-40: tarjetas de luz, agua y predial e historial de un servicio. Lo ve quien ve el predio.
#[utoipa::path(
    get, path = "/predios/{uuid}/recibos", tag = "recibos", params(("uuid" = Uuid, Path), ConsultaRecibos),
    responses(
        (status = 200, body = RecibosPredio),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn recibos_predio(
    State(estado): State<AppState>,
    s: Sesion,
    p: Result<Path<Uuid>, PathRejection>,
    Consulta(q): Consulta<ConsultaRecibos>,
) -> Resultado<Json<RecibosPredio>> {
    exigir_alguno(&s, &VER)?;
    let servicio: TipoServicio = q
        .servicio
        .as_deref()
        .unwrap_or("luz")
        .parse()
        .map_err(|_| ErrorDominio::en("servicio", "Usa luz, agua o predial"))?;
    let v = servicio::consultar(
        &Pg(estado.pool.clone()),
        &s.ctx,
        uuid(p)?,
        servicio,
        Pagina::nueva(q.pagina, q.por_pagina),
    )
    .await?;
    let mut ultimos = v.ultimos;
    let servicios = TipoServicio::TODOS
        .iter()
        .map(|t| ResumenServicio {
            servicio: t.as_str().into(),
            cuentas: v
                .contratos
                .iter()
                .filter(|c| c.servicio == *t)
                .map(|c| ContratoServicio {
                    id: c.id.0,
                    servicio: c.servicio.as_str().into(),
                    proveedor: c.proveedor.clone(),
                    numero_cuenta: c.numero_cuenta.clone(),
                })
                .collect(),
            ultimo: ultimos
                .iter()
                .position(|r| r.servicio == *t)
                .map(|i| ultimos.swap_remove(i).into()),
        })
        .collect();
    Ok(Json(RecibosPredio {
        servicios,
        elementos: v.historial.into_iter().map(Into::into).collect(),
        total: v.total,
    }))
}

/// RF-41: vincula un RPU de CFE o una cuenta de CMAS al predio.
#[utoipa::path(
    post, path = "/predios/{uuid}/contratos", tag = "recibos", params(("uuid" = Uuid, Path)),
    request_body = VincularServicioBody,
    responses(
        (status = 201, body = ContratoServicio),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "La cuenta ya está vinculada"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Proveedor o formato de cuenta inválido"),
    )
)]
async fn vincular_servicio(
    State(estado): State<AppState>,
    s: Sesion,
    p: Result<Path<Uuid>, PathRejection>,
    Json(b): Json<VincularServicioBody>,
) -> Resultado<(StatusCode, Json<ContratoServicio>)> {
    exigir_alguno(&s, &SUBIR)?;
    let c = servicio::vincular(
        &Pg(estado.pool.clone()),
        &s.ctx,
        uuid(p)?,
        &b.proveedor,
        &b.numero_cuenta,
        b.titular_nombre.as_deref(),
    )
    .await?;
    Ok((
        StatusCode::CREATED,
        Json(ContratoServicio {
            id: c.id.0,
            servicio: c.servicio.as_str().into(),
            proveedor: c.proveedor,
            numero_cuenta: c.numero_cuenta,
        }),
    ))
}

/// Lee un multipart a texto por campo + el archivo.
async fn leer_partes(mut partes: Multipart) -> Resultado<(HashMap<String, String>, Option<Vec<u8>>)> {
    let invalido = |_| ErrorDominio::en("archivo", "No se pudo leer el envío");
    let (mut campos, mut archivo) = (HashMap::new(), None);
    while let Some(campo) = partes.next_field().await.map_err(invalido)? {
        let Some(nombre) = campo.name().map(str::to_owned) else {
            continue;
        };
        if nombre == "archivo" {
            let datos = campo.bytes().await.map_err(invalido)?.to_vec();
            archivo = (!datos.is_empty()).then_some(datos);
        } else {
            let v = campo.text().await.map_err(invalido)?;
            if !v.trim().is_empty() {
                campos.insert(nombre, v.trim().to_owned());
            }
        }
    }
    Ok((campos, archivo))
}

fn datos_recibo(c: &HashMap<String, String>) -> Result<(ContratoId, DatosRecibo), ErrorDominio> {
    let texto = |k: &'static str, msg: &'static str| c.get(k).ok_or(ErrorDominio::en(k, msg));
    let fecha = |k: &'static str| {
        texto(k, "Captura la fecha")
            .and_then(|v| NaiveDate::parse_from_str(v, "%Y-%m-%d").map_err(|_| ErrorDominio::en(k, "Fecha inválida")))
    };
    let opcional_fecha = |k: &'static str| c.get(k).map(|_| fecha(k)).transpose();
    let contrato = texto("contrato", "Elige el servicio")?
        .parse()
        .map_err(|_| ErrorDominio::en("contrato", "Elige el servicio"))?;
    let datos = DatosRecibo {
        periodo_inicio: fecha("periodo_inicio")?,
        periodo_fin: fecha("periodo_fin")? + Days::new(1),
        fecha_emision: fecha("fecha_emision")?,
        fecha_limite: fecha("fecha_limite")?,
        consumo: c
            .get("consumo")
            .map(|v| v.parse().map_err(|_| ErrorDominio::en("consumo", "Número inválido")))
            .transpose()?,
        importe: texto("importe", "Captura el importe")?
            .parse()
            .map_err(|_| ErrorDominio::en("importe", "Monto inválido"))?,
        estado: c
            .get("estado")
            .map_or("pendiente", String::as_str)
            .parse()
            .map_err(|_| ErrorDominio::en("estado", "Usa pendiente o pagado"))?,
        pagado_en: opcional_fecha("pagado_en")?,
    };
    Ok((ContratoId(contrato), datos))
}

/// RF-41/42: sube un recibo de luz o agua. El ciudadano adjunta el PDF o la foto
/// (origen `carga_ciudadano`); ventanilla lo captura con o sin archivo (`captura_ventanilla`).
#[utoipa::path(
    post, path = "/predios/{uuid}/recibos", tag = "recibos", params(("uuid" = Uuid, Path)),
    request_body(content = SubidaRecibo, content_type = "multipart/form-data"),
    responses(
        (status = 201, body = ReciboCreado),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Ya hay un recibo en ese periodo"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn subir_recibo(
    State(estado): State<AppState>,
    s: Sesion,
    p: Result<Path<Uuid>, PathRejection>,
    partes: Multipart,
) -> Resultado<(StatusCode, Json<ReciboCreado>)> {
    exigir_alguno(&s, &SUBIR)?;
    let origen = if s.tiene(CAPTURAR) {
        OrigenRecibo::CapturaVentanilla
    } else {
        OrigenRecibo::CargaCiudadano
    };
    let uuid = uuid(p)?;
    let (campos, archivo) = leer_partes(partes).await?;
    let (contrato, datos) = datos_recibo(&campos)?;
    let id = servicio::subir(
        &Pg(estado.pool.clone()),
        &estado.archivos,
        &s.ctx,
        uuid,
        servicio::Subida {
            contrato,
            datos,
            archivo,
            origen,
        },
    )
    .await?;
    Ok((StatusCode::CREATED, Json(ReciboCreado { id: id.0 })))
}

/// PDF o foto de un recibo. Lo ve quien ve el predio.
#[utoipa::path(
    get, path = "/predios/{uuid}/recibos/{id}/archivo", tag = "recibos",
    params(("uuid" = Uuid, Path), ("id" = i64, Path, description = "Id del recibo")),
    responses(
        (status = 200, description = "El archivo (PDF, JPG o PNG)", content_type = "application/octet-stream"),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 404, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn archivo_recibo(
    State(estado): State<AppState>,
    s: Sesion,
    Path((uuid, id)): Path<(Uuid, i64)>,
) -> Resultado<impl IntoResponse> {
    exigir_alguno(&s, &VER)?;
    let (datos, mime) = servicio::archivo(
        &Pg(estado.pool.clone()),
        &estado.archivos,
        &s.ctx,
        uuid,
        ReciboServicioId(id),
    )
    .await?;
    Ok((
        [
            (header::CONTENT_TYPE, mime),
            (header::CONTENT_DISPOSITION, "inline"),
            (header::CACHE_CONTROL, "private, no-store"),
            (header::X_CONTENT_TYPE_OPTIONS, "nosniff"),
        ],
        datos,
    ))
}

/// RF-42: ventanilla carga el archivo de convenio de CFE o CMAS. Las filas buenas entran
/// con origen `convenio_archivo` y su lote; las malas regresan con línea y motivo.
/// El mismo archivo no se carga dos veces.
#[utoipa::path(
    post, path = "/recibos/convenio", tag = "recibos",
    request_body(content = SubidaConvenio, content_type = "multipart/form-data"),
    responses(
        (status = 200, body = ResultadoConvenio),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 409, body = Problema, content_type = "application/problem+json", description = "Ese archivo ya se cargó"),
        (status = 422, body = Problema, content_type = "application/problem+json", description = "Encabezado o proveedor inválido"),
    )
)]
async fn cargar_convenio(
    State(estado): State<AppState>,
    s: Sesion,
    partes: Multipart,
) -> Resultado<Json<ResultadoConvenio>> {
    s.exigir(CAPTURAR)?;
    let (campos, archivo) = leer_partes(partes).await?;
    let archivo = archivo.ok_or(ErrorDominio::en(
        "archivo",
        format!("Adjunta el CSV con encabezado {COLUMNAS_CONVENIO}"),
    ))?;
    let proveedor = campos.get("proveedor").map_or("", String::as_str);
    let r = servicio::cargar_convenio(&Pg(estado.pool.clone()), &s.ctx, proveedor, &archivo).await?;
    Ok(Json(ResultadoConvenio {
        lote: r.lote,
        aceptados: r.aceptados,
        rechazados: r
            .rechazos
            .into_iter()
            .map(|x| FilaRechazada {
                linea: x.linea,
                motivo: x.motivo,
            })
            .collect(),
    }))
}
