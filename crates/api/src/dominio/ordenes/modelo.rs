//! DTOs del editor cartográfico y del alta en línea.

use catastro_core::ordenes::{self, EstadoOt};
use chrono::{DateTime, NaiveDate, Utc};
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

#[derive(Deserialize, ToSchema)]
pub struct SolicitudMovimiento {
    /// `fusion` o `subdivision`.
    #[schema(example = "fusion")]
    pub tipo: String,
    /// Fusión: dos o más predios colindantes; subdivisión: uno.
    pub predios: Vec<Uuid>,
}

/// Lotes del trazo: cada uno, vértices `[longitud, latitud]` en WGS84; el anillo se cierra solo.
/// Alta y fusión llevan un polígono; subdivisión, uno por lote.
#[derive(Deserialize, ToSchema)]
pub struct Trazo {
    #[schema(example = json!([[[-94.4581, 18.1395], [-94.4579, 18.1395], [-94.4579, 18.1393]]]))]
    pub poligonos: Vec<Vec<[f64; 2]>>,
}

/// Validación de un lote.
#[derive(Serialize, ToSchema)]
pub struct ValidacionLote {
    /// `false` = el polígono se cruza consigo mismo.
    pub valida: bool,
    #[schema(value_type = String, example = "251.40")]
    pub area_m2: Decimal,
    pub dentro_municipio: bool,
    pub manzana: Option<String>,
    /// Clave del predio con el que se encima.
    pub traslape: Option<String>,
}

/// RF-EDI-03 / RF-MOV-04: cómo valida el trazo completo.
#[derive(Serialize, ToSchema)]
pub struct ValidacionTrazo {
    /// Sin problema: se puede guardar y enviar.
    pub valida: bool,
    /// Suma de los lotes en m² (UTM 15N).
    #[schema(value_type = String, example = "251.40")]
    pub area_m2: Decimal,
    /// Escritura (alta), suma de los predios (fusión) o predio madre (subdivisión).
    #[schema(value_type = String, example = "250.00")]
    pub referencia_m2: Decimal,
    /// Todos los lotes dentro del municipio.
    pub dentro_municipio: bool,
    /// Manzana del primer lote.
    pub manzana: Option<String>,
    /// Primer predio con el que algún lote se encima.
    pub traslape: Option<String>,
    /// Subdivisión: los lotes quedan dentro de la madre.
    pub dentro_origen: Option<bool>,
    /// Subdivisión: la suma de los lotes cuadra con la madre.
    pub cuadra: Option<bool>,
    /// Primer problema en lenguaje llano; `null` si el trazo se puede guardar.
    pub problema: Option<String>,
    pub lotes: Vec<ValidacionLote>,
}

impl From<ordenes::ValidacionOt> for ValidacionTrazo {
    fn from(v: ordenes::ValidacionOt) -> Self {
        ValidacionTrazo {
            valida: v.es_valida(),
            area_m2: v.area_m2,
            referencia_m2: v.referencia_m2,
            dentro_municipio: !v.lotes.is_empty() && v.lotes.iter().all(|l| l.dentro_municipio),
            manzana: v.lotes.iter().find_map(|l| l.manzana.clone()),
            traslape: v.lotes.iter().find_map(|l| l.traslape.clone()),
            dentro_origen: v.dentro_origen,
            cuadra: v.cuadra,
            problema: v.problema,
            lotes: v
                .lotes
                .into_iter()
                .map(|l| ValidacionLote {
                    valida: l.valida,
                    area_m2: l.area_m2,
                    dentro_municipio: l.dentro_municipio,
                    manzana: l.manzana,
                    traslape: l.traslape,
                })
                .collect(),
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

/// Predio de la orden con su papel.
#[derive(Serialize, ToSchema)]
pub struct PredioOrden {
    pub uuid: Uuid,
    /// `origen` (cambia o se da de baja) o `resultado` (queda).
    #[schema(example = "resultado")]
    pub rol: &'static str,
    pub clave: Option<String>,
    #[schema(example = "activo")]
    pub estado: String,
    #[schema(value_type = String, example = "250.00")]
    pub superficie_m2: Decimal,
    /// Geometría vigente: anillos `[lng, lat]`, uno por parte.
    pub contorno: Vec<Vec<[f64; 2]>>,
}

#[derive(Serialize, ToSchema)]
pub struct DetalleOrden {
    #[serde(flatten)]
    pub resumen: ResumenOrden,
    pub abierta_por: i64,
    pub editor_id: Option<i64>,
    /// Motivo del último regreso del Director.
    pub observaciones: Option<String>,
    /// Alta: el predio nuevo. Fusión: el que conserva la clave y los que se dan de baja.
    /// Subdivisión: la madre y, ya autorizada, los lotes nuevos.
    pub predios: Vec<PredioOrden>,
    pub domicilio: Option<String>,
    /// `[oeste, sur, este, norte]` de la colonia declarada, para centrar el mapa.
    pub caja_colonia: Option<[f64; 4]>,
    /// Borrador: un anillo `[lng, lat]` por lote, sin vértice de cierre.
    pub lotes: Vec<Vec<[f64; 2]>>,
    /// Cómo valida hoy el borrador (solo con la orden abierta).
    pub validacion: Option<ValidacionTrazo>,
    /// Cambio de propietario: plazo de oposición, oposición y resolución.
    pub oposicion: Option<OposicionOrden>,
    /// Cambio de zona: la vigente del predio, la propuesta y el motivo.
    pub zona: Option<ZonaOrden>,
}

#[derive(Serialize, ToSchema)]
pub struct ZonaOrden {
    #[schema(example = "urbana")]
    pub actual: Option<&'static str>,
    #[schema(example = "suburbana")]
    pub propuesta: &'static str,
    pub motivo: String,
}

#[derive(Serialize, ToSchema)]
pub struct OposicionOrden {
    /// Último día para que el propietario se oponga.
    pub plazo: NaiveDate,
    pub plazo_vencido: bool,
    /// Propietario que se opuso, su motivo y cuándo.
    pub opuesta_por: Option<String>,
    pub motivo: Option<String>,
    pub opuesta_en: Option<DateTime<Utc>>,
    /// `comprador` o `propietario`, cuando el Director ya resolvió.
    pub a_favor: Option<&'static str>,
    pub motivo_resolucion: Option<String>,
}

impl From<catastro_core::propiedad::Oposicion> for OposicionOrden {
    fn from(o: catastro_core::propiedad::Oposicion) -> Self {
        let (opuesta_por, motivo, opuesta_en) = match o.opuesta {
            Some(x) => (Some(x.por), Some(x.motivo), Some(x.en)),
            None => (None, None, None),
        };
        OposicionOrden {
            plazo: o.plazo,
            plazo_vencido: o.plazo_vencido,
            opuesta_por,
            motivo,
            opuesta_en,
            a_favor: o.a_favor.map(|a| a.as_str()),
            motivo_resolucion: o.motivo_resolucion,
        }
    }
}

impl DetalleOrden {
    pub fn de(d: ordenes::DetalleOt, v: Option<ordenes::ValidacionOt>) -> Self {
        let lotes = d.lotes().to_vec();
        DetalleOrden {
            resumen: d.resumen.into(),
            abierta_por: d.abierta_por.0,
            editor_id: d.editor_id.map(|e| e.0),
            observaciones: d.observaciones,
            predios: d
                .predios
                .into_iter()
                .map(|p| PredioOrden {
                    uuid: p.uuid,
                    rol: p.rol.as_str(),
                    clave: p.clave,
                    estado: p.estado,
                    superficie_m2: p.superficie_m2,
                    contorno: p.contorno,
                })
                .collect(),
            domicilio: d.domicilio,
            caja_colonia: d.caja_colonia,
            lotes,
            validacion: v.map(Into::into),
            oposicion: d.oposicion.map(Into::into),
            zona: d.zona.map(|z| ZonaOrden {
                actual: z.actual.map(|a| a.as_str()),
                propuesta: z.propuesta.as_str(),
                motivo: z.motivo,
            }),
        }
    }
}
