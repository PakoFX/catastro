//! DTOs de predios y mapa. Superficies y dinero viajan como texto decimal
//! (`"250.00"`), nunca como flotante. Sin datos personales en el mapa.

use catastro_core::predios::{self, IdPropietario};
use catastro_core::{Curp, Dinero, ErrorDominio, Rfc};
use chrono::NaiveDate;
use rust_decimal::Decimal;
use serde::{Deserialize, Serialize};
use serde_json::value::RawValue;
use utoipa::{IntoParams, ToSchema};
use uuid::Uuid;

fn clave(c: Option<catastro_core::ClaveCatastral>) -> Option<String> {
    c.map(String::from)
}

/// Fila de «mis predios».
#[derive(Serialize, ToSchema)]
pub struct MiPredio {
    pub uuid: Uuid,
    #[schema(example = "0104000010100100100008")]
    pub clave: Option<String>,
    #[schema(example = "Centro Histórico")]
    pub colonia: Option<String>,
    pub calle_frente: Option<String>,
    pub numero_postal: Option<String>,
    #[schema(value_type = String, example = "212.50")]
    pub superficie_m2: Decimal,
    #[schema(example = "activo")]
    pub estado: &'static str,
    /// Sin adeudo predial.
    pub al_corriente: bool,
    pub cedula_folio: Option<String>,
    pub cedula_vence: Option<NaiveDate>,
}

impl From<predios::PredioMio> for MiPredio {
    fn from(p: predios::PredioMio) -> Self {
        MiPredio {
            uuid: p.uuid,
            clave: clave(p.clave),
            colonia: p.colonia,
            calle_frente: p.calle_frente,
            numero_postal: p.numero_postal,
            superficie_m2: p.superficie_m2,
            estado: p.estado.as_str(),
            al_corriente: p.al_corriente,
            cedula_folio: p.cedula_folio,
            cedula_vence: p.cedula_vence,
        }
    }
}

/// Ficha del predio para el panel lateral del mapa.
#[derive(Serialize, ToSchema)]
pub struct FichaPredio {
    pub uuid: Uuid,
    #[schema(example = "0104000010100100100008")]
    pub clave: Option<String>,
    #[schema(example = "activo")]
    pub estado: &'static str,
    #[schema(example = "urbano")]
    pub tipo_predio: &'static str,
    #[schema(example = "habitacional")]
    pub uso: &'static str,
    #[schema(example = "privado")]
    pub tipo_registro: &'static str,
    /// Exento de pago (dominio público, ejido, institución).
    pub exento: bool,
    /// Superficie legal (documento).
    #[schema(value_type = String, example = "212.50")]
    pub superficie_m2: Decimal,
    /// Superficie calculada en UTM 15N.
    #[schema(value_type = Option<String>, example = "212.50")]
    pub superficie_calc_m2: Option<Decimal>,
    pub zona: Option<String>,
    pub region: Option<String>,
    pub manzana: Option<String>,
    pub colonia: Option<String>,
    pub codigo_postal: Option<String>,
    pub calle_frente: Option<String>,
    pub numero_postal: Option<String>,
    #[schema(value_type = Option<String>, example = "1850.00")]
    pub valor_suelo_m2: Option<Dinero>,
    /// Sin valor autorizado la cédula sale con valor provisional (RF-TRA-06).
    pub valor_autorizado: bool,
    /// Titular de mayor porción + «y copropietario(s)» (RF-VIN-04).
    #[schema(example = "María López Pérez y copropietario")]
    pub titular: Option<String>,
    #[schema(value_type = String, example = "0.00")]
    pub saldo_predial: Dinero,
    pub al_corriente: bool,
}

impl From<predios::FichaPredio> for FichaPredio {
    fn from(f: predios::FichaPredio) -> Self {
        FichaPredio {
            uuid: f.uuid,
            clave: clave(f.clave),
            estado: f.estado.as_str(),
            tipo_predio: f.tipo_predio.as_str(),
            uso: f.uso.as_str(),
            tipo_registro: f.tipo_registro.as_str(),
            exento: f.tipo_registro.es_exento(),
            superficie_m2: f.superficie_m2,
            superficie_calc_m2: f.superficie_calc_m2,
            zona: f.zona,
            region: f.region,
            manzana: f.manzana,
            colonia: f.colonia,
            codigo_postal: f.codigo_postal,
            calle_frente: f.calle_frente,
            numero_postal: f.numero_postal,
            valor_suelo_m2: f.valor_suelo_m2,
            valor_autorizado: f.valor_autorizado,
            titular: f.titular,
            saldo_predial: f.saldo_predial,
            al_corriente: f.al_corriente,
        }
    }
}

/// Resultado de búsqueda.
#[derive(Serialize, ToSchema)]
pub struct PredioBuscado {
    pub uuid: Uuid,
    pub clave: Option<String>,
    pub colonia: Option<String>,
    pub calle_frente: Option<String>,
    pub numero_postal: Option<String>,
    #[schema(example = "habitacional")]
    pub uso: &'static str,
    #[schema(example = "activo")]
    pub estado: &'static str,
    pub titular: Option<String>,
}

impl From<predios::PredioEncontrado> for PredioBuscado {
    fn from(p: predios::PredioEncontrado) -> Self {
        PredioBuscado {
            uuid: p.uuid,
            clave: clave(p.clave),
            colonia: p.colonia,
            calle_frente: p.calle_frente,
            numero_postal: p.numero_postal,
            uso: p.uso.as_str(),
            estado: p.estado.as_str(),
            titular: p.titular,
        }
    }
}

#[derive(Serialize, ToSchema)]
pub struct PaginaPredios {
    pub elementos: Vec<PredioBuscado>,
    /// Total de coincidencias (todas las páginas).
    #[schema(example = 5000)]
    pub total: i64,
}

/// Filtros de `GET /predios`.
#[derive(Deserialize, IntoParams)]
#[into_params(parameter_in = Query)]
pub struct ConsultaPredios {
    /// Clave (prefijo, solo dígitos), titular, calle o colonia.
    pub q: Option<String>,
    /// `id` de `GET /colonias`.
    pub colonia: Option<i64>,
    /// Desde 1 (por omisión 1).
    pub pagina: Option<u32>,
    /// 1 a 100 (por omisión 20).
    pub por_pagina: Option<u32>,
}

#[derive(Serialize, ToSchema)]
pub struct PropiedadesPredio {
    pub clave: Option<String>,
    #[schema(example = "habitacional")]
    pub uso: &'static str,
}

/// GeoJSON `Feature` de un predio (WGS84, EPSG:4326).
#[derive(Serialize, ToSchema)]
pub struct GeoPredio {
    #[serde(rename = "type")]
    #[schema(example = "Feature")]
    pub tipo: &'static str,
    pub id: Uuid,
    /// Geometría GeoJSON (`MultiPolygon`).
    #[schema(value_type = Object)]
    pub geometry: Box<RawValue>,
    pub properties: PropiedadesPredio,
    /// `[oeste, sur, este, norte]` para `fitBounds`.
    #[schema(example = json!([-94.4679, 18.1330, -94.4677, 18.1332]))]
    pub bbox: Vec<f64>,
}

impl TryFrom<predios::GeometriaPredio> for GeoPredio {
    type Error = ErrorDominio;
    fn try_from(g: predios::GeometriaPredio) -> Result<Self, ErrorDominio> {
        Ok(GeoPredio {
            tipo: "Feature",
            id: g.uuid,
            geometry: RawValue::from_string(g.geojson)
                .map_err(|e| ErrorDominio::Infra(catastro_core::puertos::ErrorInfra::de(e)))?,
            properties: PropiedadesPredio {
                clave: clave(g.clave),
                uso: g.uso.as_str(),
            },
            bbox: g.bbox.to_vec(),
        })
    }
}

/// GeoJSON `FeatureCollection` con la caja que envuelve a todos.
#[derive(Serialize, ToSchema)]
pub struct ColeccionPredios {
    #[serde(rename = "type")]
    #[schema(example = "FeatureCollection")]
    pub tipo: &'static str,
    pub features: Vec<GeoPredio>,
    /// `null` si no hay predios.
    pub bbox: Option<Vec<f64>>,
}

impl ColeccionPredios {
    pub fn nueva(features: Vec<GeoPredio>) -> Self {
        let bbox = features.iter().map(|f| &f.bbox).fold(None::<Vec<f64>>, |acc, b| {
            Some(match acc {
                None => b.clone(),
                Some(a) => vec![a[0].min(b[0]), a[1].min(b[1]), a[2].max(b[2]), a[3].max(b[3])],
            })
        });
        ColeccionPredios {
            tipo: "FeatureCollection",
            features,
            bbox,
        }
    }
}

#[derive(Serialize, ToSchema)]
pub struct ColoniaMapa {
    pub id: i64,
    #[schema(example = "Centro Histórico")]
    pub nombre: String,
    #[schema(example = "96400")]
    pub codigo_postal: String,
    /// `[oeste, sur, este, norte]` (WGS84).
    pub bbox: Vec<f64>,
}

impl From<predios::Colonia> for ColoniaMapa {
    fn from(c: predios::Colonia) -> Self {
        ColoniaMapa {
            id: c.id,
            nombre: c.nombre,
            codigo_postal: c.codigo_postal,
            bbox: c.bbox.to_vec(),
        }
    }
}

/// RF-VIN-01/02: CURP **o** RFC del propietario + folio del último recibo predial.
#[derive(Deserialize, ToSchema)]
pub struct SolicitudVinculacion {
    #[schema(example = "LOOA531113HTCPBN07")]
    pub curp: Option<String>,
    pub rfc: Option<String>,
    #[schema(example = "TES-2026-0000123")]
    pub folio_recibo: String,
}

impl SolicitudVinculacion {
    pub fn validar(self) -> Result<(IdPropietario, String), ErrorDominio> {
        let limpio = |s: Option<String>| s.map(|s| s.trim().to_owned()).filter(|s| !s.is_empty());
        let propietario = match (limpio(self.curp), limpio(self.rfc)) {
            (Some(c), None) => IdPropietario::Curp(Curp::nueva(&c).map_err(|e| ErrorDominio::en("curp", e))?),
            (None, Some(r)) => IdPropietario::Rfc(Rfc::nuevo(&r).map_err(|e| ErrorDominio::en("rfc", e))?),
            _ => {
                return Err(ErrorDominio::en(
                    "curp",
                    "Escribe la CURP o el RFC del propietario (solo uno)",
                ));
            }
        };
        let folio = self.folio_recibo.trim().to_owned();
        if folio.is_empty() || folio.len() > 40 {
            return Err(ErrorDominio::en(
                "folio_recibo",
                "Escribe el folio de tu último recibo predial",
            ));
        }
        Ok((propietario, folio))
    }
}

/// Tesela Mapbox Vector Tile (protobuf binario). Solo documenta la respuesta.
#[derive(ToSchema)]
#[schema(value_type = String, format = Binary)]
pub struct TeselaMvt(pub Vec<u8>);
