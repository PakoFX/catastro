//! DTOs del editor cartográfico y del alta en línea.

use catastro_core::ordenes::{self, EstadoOt};
use chrono::{DateTime, Utc};
use rust_decimal::Decimal;
use serde::{Deserialize, Serialize};
use utoipa::{IntoParams, ToSchema};
use uuid::Uuid;

#[derive(Deserialize, ToSchema)]
pub struct SolicitudAlta {
    /// `urbano`, `suburbano` o `rural`.
    #[schema(example = "urbano")]
    pub tipo_predio: String,
    /// Superficie según la escritura.
    #[schema(value_type = String, example = "250.00")]
    pub superficie_m2: Decimal,
    pub colonia_id: Option<i64>,
    #[schema(example = "Av. Universidad 1200")]
    pub domicilio: String,
}

#[derive(Deserialize, IntoParams)]
#[into_params(parameter_in = Query)]
pub struct ConsultaOrdenes {
    /// Uno o varios estados separados por coma; por omisión las abiertas
    /// (`abierta,en_trazo,por_autorizar`).
    pub estado: Option<String>,
}

pub fn estados(texto: Option<&str>) -> Result<Vec<EstadoOt>, catastro_core::ErrorDominio> {
    texto
        .unwrap_or("abierta,en_trazo,por_autorizar")
        .split(',')
        .map(|e| {
            e.trim()
                .parse()
                .map_err(|_| catastro_core::ErrorDominio::en("estado", "Estado de orden desconocido"))
        })
        .collect()
}

/// Vértices `[longitud, latitud]` en WGS84; el anillo se cierra solo.
#[derive(Deserialize, ToSchema)]
pub struct Trazo {
    #[schema(example = json!([[-94.4581, 18.1395], [-94.4579, 18.1395], [-94.4579, 18.1393]]))]
    pub vertices: Vec<[f64; 2]>,
}

#[derive(Serialize, ToSchema)]
pub struct ValidacionTrazo {
    pub valida: bool,
    /// Área en m² (UTM 15N).
    #[schema(value_type = String, example = "251.40")]
    pub area_m2: Decimal,
    pub dentro_municipio: bool,
    pub manzana: Option<String>,
    /// Clave o id del predio con el que se encima.
    pub traslape: Option<String>,
    /// Primer problema en lenguaje llano; `null` si el trazo se puede guardar.
    pub problema: Option<String>,
}

impl From<ordenes::ValidacionTrazo> for ValidacionTrazo {
    fn from(v: ordenes::ValidacionTrazo) -> Self {
        ValidacionTrazo {
            problema: v.problema(),
            valida: v.valida,
            area_m2: v.area_m2,
            dentro_municipio: v.dentro_municipio,
            manzana: v.manzana,
            traslape: v.traslape,
        }
    }
}

#[derive(Serialize, ToSchema)]
pub struct ResumenOrden {
    pub id: i64,
    /// `abierta`, `en_trazo`, `por_autorizar`, `cerrada` o `cancelada`.
    #[schema(example = "abierta")]
    pub estado: &'static str,
    #[schema(example = "alta")]
    pub tipo: String,
    #[schema(example = "CAT-2026-000123")]
    pub tramite_folio: String,
    pub titular: String,
    pub colonia: Option<String>,
    pub abierta_en: DateTime<Utc>,
    pub editor: Option<String>,
}

impl From<ordenes::ResumenOt> for ResumenOrden {
    fn from(r: ordenes::ResumenOt) -> Self {
        ResumenOrden {
            id: r.id,
            estado: r.estado.as_str(),
            tipo: r.tipo,
            tramite_folio: r.tramite_folio,
            titular: r.titular,
            colonia: r.colonia,
            abierta_en: r.abierta_en,
            editor: r.editor,
        }
    }
}

#[derive(Serialize, ToSchema)]
pub struct DetalleOrden {
    #[serde(flatten)]
    pub resumen: ResumenOrden,
    pub abierta_por: i64,
    pub editor_id: Option<i64>,
    /// Motivo del último regreso del Director.
    pub observaciones: Option<String>,
    pub predio_uuid: Uuid,
    #[schema(value_type = String, example = "250.00")]
    pub superficie_escritura: Decimal,
    pub domicilio: Option<String>,
    /// `[oeste, sur, este, norte]` de la colonia declarada, para centrar el mapa.
    pub caja_colonia: Option<[f64; 4]>,
    /// Borrador como GeoJSON (MultiPolygon, WGS84).
    #[schema(value_type = Option<Object>)]
    pub borrador: Option<serde_json::Value>,
    /// Cómo valida hoy el borrador.
    pub validacion: Option<ValidacionTrazo>,
    /// Clave asignada al autorizar.
    pub clave: Option<String>,
}

impl DetalleOrden {
    pub fn de(d: ordenes::DetalleOt, v: Option<ordenes::ValidacionTrazo>) -> Self {
        DetalleOrden {
            resumen: d.resumen.into(),
            abierta_por: d.abierta_por.0,
            editor_id: d.editor_id.map(|e| e.0),
            observaciones: d.observaciones,
            predio_uuid: d.predio_uuid,
            superficie_escritura: d.superficie_escritura,
            domicilio: d.domicilio,
            caja_colonia: d.caja_colonia,
            borrador: d.borrador,
            validacion: v.map(Into::into),
            clave: d.clave,
        }
    }
}
