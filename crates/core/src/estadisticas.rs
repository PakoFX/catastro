//! Estadísticas de servicios para el Director y ANA (RF-EST-01..03).
//! La API agrega `cartografia.mv_servicios_predio` (una fila por predio activo) con el filtro.

use crate::predios::UsoPredio;
use crate::puertos::ResultadoInfra;

enum_bd! {
    pub enum TipoZona {
        Urbana => "urbana",
        Suburbana => "suburbana",
        Rural => "rural",
    }
}

enum_bd! {
    /// Los nueve servicios del catálogo, en el orden en que se muestran y exportan.
    pub enum Servicio {
        AguaPotable => "agua_potable",
        DrenajeSanitario => "drenaje_sanitario",
        AlumbradoPublico => "alumbrado_publico",
        Pavimento => "pavimento",
        EnergiaElectrica => "energia_electrica",
        BanquetasGuarniciones => "banquetas_guarniciones",
        RecoleccionResiduos => "recoleccion_residuos",
        TransportePublico => "transporte_publico",
        InternetTelefonia => "internet_telefonia",
    }
}

impl Servicio {
    pub fn nombre(self) -> &'static str {
        match self {
            Servicio::AguaPotable => "Agua potable",
            Servicio::DrenajeSanitario => "Drenaje",
            Servicio::AlumbradoPublico => "Alumbrado",
            Servicio::Pavimento => "Pavimento",
            Servicio::EnergiaElectrica => "Energía eléctrica",
            Servicio::BanquetasGuarniciones => "Banquetas",
            Servicio::RecoleccionResiduos => "Recolección de basura",
            Servicio::TransportePublico => "Transporte público",
            Servicio::InternetTelefonia => "Internet y telefonía",
        }
    }
}

/// Calles con menos de este número de servicios cuentan en el mosaico del tablero.
pub const UMBRAL_CALLE: i64 = 5;

#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct FiltroServicios {
    pub zona: Option<TipoZona>,
    pub uso: Option<UsoPredio>,
}

/// Cuántos predios hay y cuántos tienen cada servicio (en el orden de `Servicio::TODOS`).
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct Cobertura {
    pub predios: i64,
    pub con: Vec<i64>,
}

impl Cobertura {
    /// Porcentaje con un decimal; 0 sin predios.
    pub fn porcentaje(&self, s: Servicio) -> f64 {
        let i = Servicio::TODOS.iter().position(|x| *x == s).unwrap_or(0);
        match (self.predios, self.con.get(i)) {
            (0, _) | (_, None) => 0.0,
            (p, Some(&n)) => (1000.0 * n as f64 / p as f64).round() / 10.0,
        }
    }

    /// Suma de coberturas (el total sale de las colonias).
    pub fn sumar(&mut self, otra: &Cobertura) {
        self.predios += otra.predios;
        self.con.resize(Servicio::TODOS.len(), 0);
        for (a, b) in self.con.iter_mut().zip(&otra.con) {
            *a += b;
        }
    }

    fn promedio(&self) -> f64 {
        Servicio::TODOS.iter().map(|s| self.porcentaje(*s)).sum::<f64>() / Servicio::TODOS.len() as f64
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CoberturaColonia {
    /// Para pintar la colonia en el mapa temático (capa pública de Martin).
    pub colonia_id: Option<i64>,
    pub colonia: String,
    pub cobertura: Cobertura,
}

/// Una calle dentro de una colonia: «servicios» = los que tiene la mayoría de sus predios.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CalleServicios {
    pub calle: String,
    pub colonia: String,
    pub predios: i64,
    pub servicios: i64,
}

#[derive(Debug, Clone, Default, PartialEq)]
pub struct ReporteServicios {
    pub total: Cobertura,
    /// De mejor a peor cobertura promedio.
    pub colonias: Vec<CoberturaColonia>,
    /// De menos a más servicios.
    pub calles: Vec<CalleServicios>,
}

impl ReporteServicios {
    /// Arma el reporte: total sumado y colonias ordenadas por cobertura promedio.
    pub fn nuevo(mut colonias: Vec<CoberturaColonia>, mut calles: Vec<CalleServicios>) -> Self {
        let mut total = Cobertura::default();
        for c in &colonias {
            total.sumar(&c.cobertura);
        }
        colonias.sort_by(|a, b| {
            b.cobertura
                .promedio()
                .total_cmp(&a.cobertura.promedio())
                .then(a.colonia.cmp(&b.colonia))
        });
        calles.sort_by(|a, b| {
            a.servicios
                .cmp(&b.servicios)
                .then(b.predios.cmp(&a.predios))
                .then(a.calle.cmp(&b.calle))
        });
        ReporteServicios {
            total,
            colonias,
            calles,
        }
    }

    pub fn calles_bajo_umbral(&self) -> usize {
        self.calles.iter().filter(|c| c.servicios < UMBRAL_CALLE).count()
    }
}

pub trait RepoEstadisticas {
    /// Cobertura por colonia y servicios por calle con el filtro aplicado.
    fn servicios(
        &mut self,
        filtro: &FiltroServicios,
    ) -> impl Future<Output = ResultadoInfra<(Vec<CoberturaColonia>, Vec<CalleServicios>)>> + Send;
}

#[cfg(test)]
mod pruebas {
    use super::*;

    fn colonia(nombre: &str, predios: i64, con: [i64; 9]) -> CoberturaColonia {
        CoberturaColonia {
            colonia_id: None,
            colonia: nombre.into(),
            cobertura: Cobertura {
                predios,
                con: con.to_vec(),
            },
        }
    }

    #[test]
    fn rf_est_01_total_porcentajes_y_orden() {
        let r = ReporteServicios::nuevo(
            vec![
                colonia("Allende", 4, [1, 0, 0, 0, 4, 0, 0, 0, 0]),
                colonia("Centro", 6, [6; 9]),
            ],
            vec![
                CalleServicios {
                    calle: "Aldama".into(),
                    colonia: "Centro".into(),
                    predios: 6,
                    servicios: 9,
                },
                CalleServicios {
                    calle: "Río".into(),
                    colonia: "Allende".into(),
                    predios: 4,
                    servicios: 1,
                },
            ],
        );
        assert_eq!(r.total.predios, 10);
        assert_eq!(r.total.porcentaje(Servicio::AguaPotable), 70.0);
        assert_eq!(r.colonias[0].colonia, "Centro", "mejor cobertura primero");
        assert_eq!(r.colonias[1].cobertura.porcentaje(Servicio::AguaPotable), 25.0);
        assert_eq!(r.calles[0].calle, "Río", "menos servicios primero");
        assert_eq!(r.calles_bajo_umbral(), 1);
        assert_eq!(Cobertura::default().porcentaje(Servicio::Pavimento), 0.0);
    }
}
