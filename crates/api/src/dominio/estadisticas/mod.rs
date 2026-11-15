//! Estadísticas de servicios (RF-EST-01..03): cobertura por colonia, calles con menos
//! servicios y exportación a CSV y PDF. Permiso `estadistica:ver:todos` (DIR y ANA).

use axum::Json;
use axum::extract::State;
use axum::http::header;
use axum::response::{IntoResponse, Response};
use catastro_core::estadisticas::{FiltroServicios, RepoEstadisticas, ReporteServicios, Servicio, UMBRAL_CALLE};
use catastro_core::puertos::{Almacen, Transaccion};
use catastro_core::{Contexto, ErrorDominio};
use serde::{Deserialize, Serialize};
use utoipa::{IntoParams, ToSchema};
use utoipa_axum::{router::OpenApiRouter, routes};

use crate::app::AppState;
use crate::consulta::Consulta;
use crate::error::{Problema, Resultado};
use crate::infra::postgres::Pg;
use crate::sesion::Sesion;

const PERMISO: &str = "estadistica:ver:todos";
/// Calles en el ranking.
const RANKING: usize = 10;

pub fn router() -> OpenApiRouter<AppState> {
    OpenApiRouter::new()
        .routes(routes!(estadisticas_servicios))
        .routes(routes!(estadisticas_csv))
        .routes(routes!(estadisticas_pdf))
}

#[derive(Deserialize, IntoParams)]
#[into_params(parameter_in = Query)]
pub struct ConsultaServicios {
    /// `urbana`, `suburbana` o `rural`; sin valor, todas.
    pub zona: Option<String>,
    /// `habitacional`, `comercial`, `industrial` o `indefinido`; sin valor, todos.
    pub uso: Option<String>,
}

impl ConsultaServicios {
    fn filtro(&self) -> Result<FiltroServicios, ErrorDominio> {
        let vacio = |v: &Option<String>| v.as_deref().map(str::trim).filter(|v| !v.is_empty()).map(str::to_owned);
        Ok(FiltroServicios {
            zona: vacio(&self.zona)
                .map(|z| z.parse().map_err(|_| ErrorDominio::en("zona", "Zona desconocida")))
                .transpose()?,
            uso: vacio(&self.uso)
                .map(|u| u.parse().map_err(|_| ErrorDominio::en("uso", "Uso desconocido")))
                .transpose()?,
        })
    }
}

/// Porcentaje de predios con un servicio.
#[derive(Serialize, ToSchema)]
pub struct CoberturaServicio {
    /// Clave del catálogo (`agua_potable`…).
    pub servicio: String,
    pub nombre: String,
    pub porcentaje: f64,
}

#[derive(Serialize, ToSchema)]
pub struct ColoniaServicios {
    /// `colonia_id` de la capa `colonias` de Martin; `null` = predios sin colonia.
    pub colonia_id: Option<i64>,
    pub colonia: String,
    pub predios: i64,
    /// Porcentajes en el mismo orden que `cobertura`.
    pub porcentajes: Vec<f64>,
}

#[derive(Serialize, ToSchema)]
pub struct CalleServicios {
    pub calle: String,
    pub colonia: String,
    pub predios: i64,
    /// Servicios que tiene la mayoría de sus predios, de `total_servicios`.
    pub servicios: i64,
}

/// RF-EST-01/02: tablero de servicios con el filtro aplicado.
#[derive(Serialize, ToSchema)]
pub struct EstadisticasServicios {
    pub predios: i64,
    /// Los nueve servicios del catálogo, en orden fijo.
    pub cobertura: Vec<CoberturaServicio>,
    pub total_servicios: usize,
    /// Calles con menos de `umbral` servicios.
    pub calles_bajo_umbral: usize,
    pub umbral: i64,
    /// De mejor a peor cobertura promedio.
    pub colonias: Vec<ColoniaServicios>,
    /// Las 10 calles con menos servicios.
    pub calles: Vec<CalleServicios>,
}

impl From<&ReporteServicios> for EstadisticasServicios {
    fn from(r: &ReporteServicios) -> Self {
        EstadisticasServicios {
            predios: r.total.predios,
            cobertura: Servicio::TODOS
                .iter()
                .map(|s| CoberturaServicio {
                    servicio: s.as_str().into(),
                    nombre: s.nombre().into(),
                    porcentaje: r.total.porcentaje(*s),
                })
                .collect(),
            total_servicios: Servicio::TODOS.len(),
            calles_bajo_umbral: r.calles_bajo_umbral(),
            umbral: UMBRAL_CALLE,
            colonias: r
                .colonias
                .iter()
                .map(|c| ColoniaServicios {
                    colonia_id: c.colonia_id,
                    colonia: c.colonia.clone(),
                    predios: c.cobertura.predios,
                    porcentajes: Servicio::TODOS.iter().map(|s| c.cobertura.porcentaje(*s)).collect(),
                })
                .collect(),
            calles: r
                .calles
                .iter()
                .take(RANKING)
                .map(|c| CalleServicios {
                    calle: c.calle.clone(),
                    colonia: c.colonia.clone(),
                    predios: c.predios,
                    servicios: c.servicios,
                })
                .collect(),
        }
    }
}

async fn reporte<A>(almacen: &A, ctx: &Contexto, filtro: &FiltroServicios) -> Resultado<ReporteServicios>
where
    A: Almacen,
    A::Tx: RepoEstadisticas,
{
    let mut tx = almacen.iniciar(ctx).await?;
    let (colonias, calles) = tx.servicios(filtro).await?;
    tx.confirmar().await?;
    Ok(ReporteServicios::nuevo(colonias, calles))
}

/// Cobertura de servicios por colonia y calles con menos servicios (RF-EST-01/02).
/// Sale de la vista materializada: se recalcula de noche y al capturar servicios.
#[utoipa::path(
    get, path = "/estadisticas/servicios", tag = "estadisticas", params(ConsultaServicios),
    responses(
        (status = 200, body = EstadisticasServicios),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn estadisticas_servicios(
    State(estado): State<AppState>,
    s: Sesion,
    Consulta(q): Consulta<ConsultaServicios>,
) -> Resultado<Json<EstadisticasServicios>> {
    s.exigir(PERMISO)?;
    let r = reporte(&Pg(estado.pool.clone()), &s.ctx, &q.filtro()?).await?;
    Ok(Json((&r).into()))
}

/// Celda CSV (RFC 4180): entre comillas si trae coma, comilla o salto.
fn celda(t: &str) -> String {
    if t.contains([',', '"', '\n']) {
        format!("\"{}\"", t.replace('"', "\"\""))
    } else {
        t.to_owned()
    }
}

/// CSV de cobertura por colonia con los nueve servicios (RF-EST-03).
pub fn csv(r: &ReporteServicios) -> String {
    let mut s = String::from("Colonia,Predios");
    for x in Servicio::TODOS {
        s.push(',');
        s.push_str(&celda(&format!("{} (%)", x.nombre())));
    }
    s.push_str("\r\n");
    for c in &r.colonias {
        s.push_str(&format!("{},{}", celda(&c.colonia), c.cobertura.predios));
        for x in Servicio::TODOS {
            s.push_str(&format!(",{:.1}", c.cobertura.porcentaje(*x)));
        }
        s.push_str("\r\n");
    }
    s
}

/// Cobertura por colonia en CSV (RF-EST-03), con el mismo filtro.
#[utoipa::path(
    get, path = "/estadisticas/servicios/csv", tag = "estadisticas", params(ConsultaServicios),
    responses(
        (status = 200, content_type = "text/csv", body = String),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn estadisticas_csv(
    State(estado): State<AppState>,
    s: Sesion,
    Consulta(q): Consulta<ConsultaServicios>,
) -> Resultado<Response> {
    s.exigir(PERMISO)?;
    let r = reporte(&Pg(estado.pool.clone()), &s.ctx, &q.filtro()?).await?;
    Ok((
        [
            (header::CONTENT_TYPE, "text/csv; charset=utf-8"),
            (
                header::CONTENT_DISPOSITION,
                "attachment; filename=\"servicios-por-colonia.csv\"",
            ),
        ],
        // BOM: Excel abre el UTF-8 con acentos.
        format!("\u{feff}{}", csv(&r)),
    )
        .into_response())
}

/// Reporte en PDF (RF-EST-03): mosaicos, cobertura por colonia y calles con menos servicios.
#[utoipa::path(
    get, path = "/estadisticas/servicios/pdf", tag = "estadisticas", params(ConsultaServicios),
    responses(
        (status = 200, content_type = "application/pdf", body = Vec<u8>),
        (status = 401, body = Problema, content_type = "application/problem+json"),
        (status = 403, body = Problema, content_type = "application/problem+json"),
        (status = 422, body = Problema, content_type = "application/problem+json"),
    )
)]
async fn estadisticas_pdf(
    State(estado): State<AppState>,
    s: Sesion,
    Consulta(q): Consulta<ConsultaServicios>,
) -> Resultado<Response> {
    s.exigir(PERMISO)?;
    let filtro = q.filtro()?;
    let r = reporte(&Pg(estado.pool.clone()), &s.ctx, &filtro).await?;
    let ahora = chrono::Utc::now().with_timezone(&crate::dominio::pagos::recibo::HORA_LOCAL);
    // Los datos se arman en el hilo bloqueante: el `json!` grande infla la pila del futuro en debug.
    let pdf = tokio::task::spawn_blocking(move || crate::infra::pdf::estadisticas(&datos_pdf(&r, &filtro, ahora)))
        .await
        .map_err(crate::dominio::pagos::recibo::infra)?
        .map_err(crate::dominio::pagos::recibo::infra)?;
    Ok((
        [
            (header::CONTENT_TYPE, "application/pdf"),
            (
                header::CONTENT_DISPOSITION,
                "inline; filename=\"servicios-por-colonia.pdf\"",
            ),
        ],
        pdf,
    )
        .into_response())
}

/// Lo que imprime `estadisticas.typ`, todo en texto.
fn datos_pdf(
    r: &ReporteServicios,
    filtro: &FiltroServicios,
    ahora: chrono::DateTime<chrono::FixedOffset>,
) -> serde_json::Value {
    let e = EstadisticasServicios::from(r);
    serde_json::json!({
        "fecha": ahora.format("%d/%m/%Y %H:%M").to_string(),
        "ejercicio": ahora.format("%Y").to_string(),
        "filtro": format!(
            "Zona: {} · Uso: {}",
            filtro.zona.map_or("todas", |z| z.as_str()),
            filtro.uso.map_or("todos", |u| u.as_str())
        ),
        "predios": e.predios.to_string(),
        "calles_bajo": e.calles_bajo_umbral.to_string(),
        "umbral": e.umbral.to_string(),
        "total_servicios": e.total_servicios.to_string(),
        "servicios": e.cobertura.iter().map(|c| c.nombre.clone()).collect::<Vec<_>>(),
        "total": e.cobertura.iter().map(|c| format!("{:.1}", c.porcentaje)).collect::<Vec<_>>(),
        "colonias": e.colonias.iter().map(|c| serde_json::json!({
            "colonia": c.colonia, "predios": c.predios.to_string(),
            "porcentajes": c.porcentajes.iter().map(|p| format!("{p:.1}")).collect::<Vec<_>>(),
        })).collect::<Vec<_>>(),
        "calles": e.calles.iter().map(|c| serde_json::json!({
            "calle": c.calle, "colonia": c.colonia, "servicios": c.servicios.to_string(),
        })).collect::<Vec<_>>(),
    })
}

#[cfg(test)]
mod pruebas {
    use super::*;
    use catastro_core::estadisticas::{Cobertura, CoberturaColonia};

    #[test]
    fn rf_est_03_csv_escapa_y_trae_los_nueve() {
        let r = ReporteServicios::nuevo(
            vec![CoberturaColonia {
                colonia_id: None,
                colonia: "Centro, \"Viejo\"".into(),
                cobertura: Cobertura {
                    predios: 2,
                    con: vec![1, 2, 0, 0, 0, 0, 0, 0, 0],
                },
            }],
            vec![],
        );
        let c = csv(&r);
        let lineas: Vec<&str> = c.split("\r\n").collect();
        assert_eq!(lineas[0].split(',').count(), 11);
        assert_eq!(
            lineas[1],
            "\"Centro, \"\"Viejo\"\"\",2,50.0,100.0,0.0,0.0,0.0,0.0,0.0,0.0,0.0"
        );
    }
}
