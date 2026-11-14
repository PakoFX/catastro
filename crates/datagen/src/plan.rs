//! Plan de la ciudad ficticia, sin base de datos: regiones, colonias,
//! manzanas, calles, lotes, construcciones, padrón e historial predial.
//!
//! Coordenadas en metros relativos al centro (UTM 15N, SRID 32615); al cargar
//! se suma el origen (-94.45, 18.14 transformado) y PostGIS las pasa a 4326.
//! Todo es rectangular y alineado a los ejes: los lotes comparten bordes
//! exactos y no se traslapan por construcción.

use std::collections::HashSet;

use catastro_core::predios::TipoVinculo;
use catastro_core::valores::PartesClave;
use catastro_core::{ClaveCatastral, Dinero};
use chrono::NaiveDate;
use rust_decimal::Decimal;
use rust_decimal::dec;
use rust_decimal::prelude::FromPrimitive;

use crate::azar::Azar;
use crate::personas::{self, PersonaFisica, PersonaMoral};

pub const MUNICIPIO: &str = "040";
pub const LOCALIDAD: &str = "0001";
pub const ZONA: &str = "01";
/// Ejercicios del historial predial: 12 bimestres.
pub const EJERCICIOS: [i16; 2] = [2025, 2026];
/// Margen del límite municipal alrededor de la ciudad. La franja suroeste
/// (primeros 2.5 km) queda libre para las pruebas.
pub const MARGEN: f64 = 3000.0;

const MZ_X: usize = 4;
const MZ_Y: usize = 3;
const CALLE: f64 = 12.0;
const CELDA_X: f64 = 640.0;
const CELDA_Y: f64 = 320.0;
const AVENIDA: f64 = 24.0;

const COLONIAS: &[&str] = &[
    "Centro Histórico",
    "Brisas del Golfo",
    "Las Gaviotas",
    "Puerto Esperanza",
    "Lomas del Malecón",
    "El Palmar",
    "Santa Isabel",
    "Los Manglares",
    "Petrolera",
    "Rincón del Río",
    "Nuevo Coatza",
    "Las Dunas",
    "Jardines del Puerto",
    "Villa Marina",
    "El Tesoro",
    "Benito Juárez Norte",
    "Benito Juárez Sur",
    "Insurgentes",
    "La Ceiba",
    "Los Almendros",
    "Playa Azul",
    "Costa Verde",
    "Unidad Pescadores",
    "Industrial Pajaritos",
    "El Faro",
    "Las Palmas",
    "Revolución",
    "San Martín",
    "Los Laureles",
    "Prolongación Malecón",
];
const CALLES: &[&str] = &[
    "Ignacio Zaragoza",
    "Miguel Hidalgo",
    "Francisco I. Madero",
    "Benito Juárez",
    "Morelos",
    "Guadalupe Victoria",
    "Independencia",
    "Lerdo de Tejada",
    "Ignacio Allende",
    "Aldama",
    "Revolución",
    "5 de Mayo",
    "Quintana Roo",
    "Malecón Costero",
    "De los Pescadores",
    "Del Puerto",
    "Las Gaviotas",
    "Los Pinos",
    "Los Cedros",
    "Las Flores",
    "Río Coatzacoalcos",
    "Río Calzadas",
    "Golfo de México",
    "Héroes de Nacozari",
    "Emiliano Zapata",
    "Venustiano Carranza",
    "Lázaro Cárdenas",
    "Juan Escutia",
    "Niños Héroes",
    "Úrsulo Galván",
    "Salvador Díaz Mirón",
    "Manuel Gutiérrez Zamora",
];

#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Rect {
    pub x0: f64,
    pub y0: f64,
    pub x1: f64,
    pub y1: f64,
}

impl Rect {
    pub fn area(&self) -> f64 {
        (self.x1 - self.x0) * (self.y1 - self.y0)
    }

    /// WKT absoluto en UTM 15N. Mismo f64 => misma cadena => bordes idénticos.
    pub fn wkt(&self, ox: f64, oy: f64) -> String {
        let (x0, y0, x1, y1) = (self.x0 + ox, self.y0 + oy, self.x1 + ox, self.y1 + oy);
        format!("POLYGON(({x0:.3} {y0:.3},{x1:.3} {y0:.3},{x1:.3} {y1:.3},{x0:.3} {y1:.3},{x0:.3} {y0:.3}))")
    }

    /// Interiores que se cruzan (tocarse en el borde no cuenta).
    pub fn traslapa(&self, o: &Rect) -> bool {
        self.x0 < o.x1 && o.x0 < self.x1 && self.y0 < o.y1 && o.y0 < self.y1
    }
}

pub struct Region {
    pub numero: String,
    pub nombre: String,
    pub rect: Rect,
}

pub struct Colonia {
    pub nombre: String,
    pub tipo: &'static str,
    pub codigo_postal: String,
    pub rect: Rect,
}

pub struct Manzana {
    pub region: usize,
    pub colonia: usize,
    pub numero: String,
    pub rect: Rect,
}

pub struct Calle {
    pub codigo: String,
    pub tipo: &'static str,
    pub nombre: String,
}

pub struct Tramo {
    pub calle: usize,
    pub colonia: usize,
    pub linea: (f64, f64, f64, f64),
    pub valor_m2: Dinero,
}

impl Tramo {
    pub fn wkt(&self, ox: f64, oy: f64) -> String {
        let (x0, y0, x1, y1) = self.linea;
        format!(
            "LINESTRING({:.3} {:.3},{:.3} {:.3})",
            x0 + ox,
            y0 + oy,
            x1 + ox,
            y1 + oy
        )
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Titular {
    Fisica(usize),
    Moral(usize),
}

pub struct Construccion {
    pub tipologia: &'static str,
    pub conservacion: &'static str,
    pub terminacion: &'static str,
    pub anio: i16,
    pub niveles: i16,
    pub rect: Rect,
}

pub struct Bimestre {
    pub ejercicio: i16,
    pub periodo: i16,
    pub importe_base: Dinero,
    pub recargos: Dinero,
    pub pagado: Dinero,
    pub folio: Option<String>,
    pub fecha_pago: Option<NaiveDate>,
}

pub struct Lote {
    /// Vértices extra (x) sobre el borde que comparte con la otra fila de la
    /// manzana: sin ellos, al proyectar a 4326 un vértice ajeno a media arista
    /// deja una astilla de traslape.
    pub cortes: Vec<f64>,
    pub frente_sur: bool,
    pub manzana: usize,
    pub tramo: usize,
    pub lote: String,
    pub clave: ClaveCatastral,
    pub rect: Rect,
    pub superficie_legal: Decimal,
    pub uso: &'static str,
    pub estado_fisico: &'static str,
    pub tipo_registro: &'static str,
    pub numero_postal: String,
    pub fecha_alta: NaiveDate,
    pub construccion: Option<Construccion>,
    pub propietarios: Vec<(Titular, Decimal, TipoVinculo)>,
    pub historial: Vec<Bimestre>,
}

impl Lote {
    pub fn wkt(&self, ox: f64, oy: f64) -> String {
        let r = &self.rect;
        let mut v = vec![(r.x0, r.y0)];
        if !self.frente_sur {
            v.extend(self.cortes.iter().map(|x| (*x, r.y0)));
        }
        v.extend([(r.x1, r.y0), (r.x1, r.y1)]);
        if self.frente_sur {
            v.extend(self.cortes.iter().rev().map(|x| (*x, r.y1)));
        }
        v.extend([(r.x0, r.y1), (r.x0, r.y0)]);
        let puntos: Vec<String> = v.iter().map(|(x, y)| format!("{:.3} {:.3}", x + ox, y + oy)).collect();
        format!("POLYGON(({}))", puntos.join(","))
    }
}

pub struct Plan {
    pub municipio: Rect,
    pub regiones: Vec<Region>,
    pub colonias: Vec<Colonia>,
    pub manzanas: Vec<Manzana>,
    pub calles: Vec<Calle>,
    pub tramos: Vec<Tramo>,
    pub lotes: Vec<Lote>,
    pub fisicas: Vec<PersonaFisica>,
    pub morales: Vec<PersonaMoral>,
}

/// Lotes sin dueño sintético: los recibe el ciudadano demo (región 01, manzana 001, lotes 001-003).
pub const RESERVADOS_DEMO: usize = 3;
/// Lotes del instrumento de la notaría demo: región 01, manzana 002, lotes 001-002.
pub const LOTES_NOTARIA: [(&str, &str); 2] = [("002", "001"), ("002", "002")];

pub fn clave(region: &str, manzana: &str, lote: &str) -> ClaveCatastral {
    let partes = PartesClave {
        zona: ZONA.into(),
        municipio: MUNICIPIO.into(),
        localidad: LOCALIDAD.into(),
        region: region.into(),
        manzana: manzana.into(),
        lote: lote.into(),
        nivel: "00".into(),
        departamento: "00".into(),
    };
    // Anchos fijos de este generador: siempre válidos.
    ClaveCatastral::componer(&partes).unwrap_or_else(|e| unreachable!("{e}"))
}

fn dinero(x: f64) -> Dinero {
    Decimal::from_f64(x)
        .and_then(|d| Dinero::redondear(d).ok())
        .unwrap_or(Dinero::CERO)
}

fn fecha(a: i32, m: u32, d: u32) -> NaiveDate {
    NaiveDate::from_ymd_opt(a, m, d).unwrap_or_default()
}

pub fn planear(semilla: u64, predios: usize) -> Plan {
    let mut azar = Azar::nuevo(semilla);
    let por_manzana = predios.div_ceil(30 * MZ_X * MZ_Y).max(2);
    let n_colonias = predios.div_ceil(MZ_X * MZ_Y * por_manzana).max(1);
    let cols = ((n_colonias as f64 * 1.2).sqrt().ceil() as usize).clamp(1, 99);
    let filas = n_colonias.div_ceil(cols);
    let (ancho, alto) = (cols as f64 * CELDA_X, filas as f64 * CELDA_Y);
    let (bx, by) = (-ancho / 2.0, -alto / 2.0);
    let municipio = Rect {
        x0: bx - MARGEN,
        y0: by - MARGEN,
        x1: bx + ancho + MARGEN,
        y1: by + alto + MARGEN,
    };

    let regiones: Vec<Region> = (0..cols)
        .map(|c| Region {
            numero: format!("{:02}", c + 1),
            nombre: format!("Región {:02}", c + 1),
            rect: Rect {
                x0: bx + c as f64 * CELDA_X,
                y0: by,
                x1: bx + (c + 1) as f64 * CELDA_X,
                y1: by + alto,
            },
        })
        .collect();

    let mut colonias = Vec::new();
    let mut manzanas = Vec::new();
    let mut calles = Vec::new();
    let mut tramos = Vec::new();
    let mut lotes = Vec::new();
    let mut mz_por_region = vec![0usize; cols];

    for k in 0..n_colonias {
        let (c, f) = (k % cols, k / cols);
        let (w, d) = (azar.entre(100.0, 130.0).round(), azar.entre(56.0, 72.0).round());
        let (cw, ch) = (
            MZ_X as f64 * w + (MZ_X + 1) as f64 * CALLE,
            MZ_Y as f64 * d + (MZ_Y + 1) as f64 * CALLE,
        );
        let x0 = bx + c as f64 * CELDA_X + AVENIDA / 2.0 + azar.entre(0.0, CELDA_X - AVENIDA - cw).round();
        let y0 = by + f as f64 * CELDA_Y + AVENIDA / 2.0 + azar.entre(0.0, CELDA_Y - AVENIDA - ch).round();
        let rect_col = Rect {
            x0,
            y0,
            x1: x0 + cw,
            y1: y0 + ch,
        };
        let nombre = match (COLONIAS.get(k % COLONIAS.len()), k / COLONIAS.len()) {
            (Some(n), 0) => (*n).to_owned(),
            (Some(n), s) => format!("{n} Sección {}", s + 1),
            (None, _) => format!("Colonia {k}"),
        };
        let industrial = nombre.starts_with("Industrial");
        let tipo = match k % 7 {
            _ if industrial => "Zona industrial",
            0 | 3 => "Fraccionamiento",
            5 => "Unidad habitacional",
            6 => "Barrio",
            _ => "Colonia",
        };
        // Plusvalía: el centro y el malecón valen más.
        let plusvalia = azar.entre(0.7, 1.6) * if k < cols { 1.4 } else { 1.0 };
        colonias.push(Colonia {
            nombre,
            tipo,
            codigo_postal: format!("{:05}", 96400 + 5 * (k % 30) + k / 30),
            rect: rect_col,
        });

        // Calles horizontales: un tramo por manzana. Las verticales, un tramo por colonia.
        let mut tramo_h = [[0usize; MZ_X]; MZ_Y + 1];
        for (j, fila_tramos) in tramo_h.iter_mut().enumerate() {
            let y = y0 + CALLE / 2.0 + j as f64 * (d + CALLE);
            calles.push(Calle {
                codigo: format!("H{k:04}{j}"),
                tipo: if j == 0 { "Avenida" } else { "Calle" },
                nombre: azar.elegir(CALLES).to_string(),
            });
            for (i, t) in fila_tramos.iter_mut().enumerate() {
                let xa = x0 + CALLE + i as f64 * (w + CALLE);
                *t = tramos.len();
                tramos.push(Tramo {
                    calle: calles.len() - 1,
                    colonia: k,
                    linea: (xa, y, xa + w, y),
                    valor_m2: dinero((azar.entre(900.0, 2200.0) * plusvalia / 10.0).round() * 10.0),
                });
            }
        }
        for i in 0..=MZ_X {
            let x = x0 + CALLE / 2.0 + i as f64 * (w + CALLE);
            calles.push(Calle {
                codigo: format!("V{k:04}{i}"),
                tipo: "Calle",
                nombre: azar.elegir(CALLES).to_string(),
            });
            tramos.push(Tramo {
                calle: calles.len() - 1,
                colonia: k,
                linea: (x, y0, x, y0 + ch),
                valor_m2: dinero((azar.entre(900.0, 2200.0) * plusvalia / 10.0).round() * 10.0),
            });
        }

        for j in 0..MZ_Y {
            for (i, tramos_sur) in tramo_h[j].iter().enumerate() {
                let tramo_norte = tramo_h[j + 1][i];
                let mx0 = x0 + CALLE + i as f64 * (w + CALLE);
                let my0 = y0 + CALLE + j as f64 * (d + CALLE);
                mz_por_region[c] += 1;
                let numero = format!("{:03}", mz_por_region[c]);
                let rect = Rect {
                    x0: mx0,
                    y0: my0,
                    x1: mx0 + w,
                    y1: my0 + d,
                };
                manzanas.push(Manzana {
                    region: c,
                    colonia: k,
                    numero: numero.clone(),
                    rect,
                });
                let mz = manzanas.len() - 1;
                let mitad = my0 + (d / 2.0).round();
                let por_fila = por_manzana.div_ceil(2);
                let mut n_lote = 0;
                let primero = lotes.len();
                let mut todos_bordes: Vec<f64> = Vec::new();
                // RF-EDI-05: espiral horaria desde el noroeste: norte de oeste a este, sur de este a oeste.
                for (fila, ya, yb, tramo) in [(1, mitad, my0 + d, tramo_norte), (0, my0, mitad, *tramos_sur)] {
                    let pesos: Vec<f64> = (0..por_fila).map(|_| azar.entre(0.75, 1.25)).collect();
                    let total: f64 = pesos.iter().sum();
                    let mut bordes = vec![mx0];
                    let mut acum = 0.0;
                    for p in &pesos[..por_fila - 1] {
                        acum += p;
                        bordes.push((mx0 + w * acum / total).round());
                    }
                    bordes.push(mx0 + w);
                    todos_bordes.extend_from_slice(&bordes);
                    let orden: Vec<usize> = if fila == 1 {
                        (0..por_fila).collect()
                    } else {
                        (0..por_fila).rev().collect()
                    };
                    for idx in orden {
                        n_lote += 1;
                        let r = Rect {
                            x0: bordes[idx],
                            y0: ya,
                            x1: bordes[idx + 1],
                            y1: yb,
                        };
                        let lote = format!("{n_lote:03}");
                        let numero_postal = format!("{}", 100 + 2 * idx + fila);
                        lotes.push(nuevo_lote(
                            &mut azar,
                            mz,
                            tramo,
                            &regiones[c].numero,
                            &numero,
                            lote,
                            r,
                            fila == 0,
                            numero_postal,
                            industrial,
                            plusvalia,
                        ));
                    }
                }
                for l in &mut lotes[primero..] {
                    let (a, b) = (l.rect.x0, l.rect.x1);
                    let mut c: Vec<f64> = todos_bordes.iter().copied().filter(|x| *x > a && *x < b).collect();
                    c.sort_by(f64::total_cmp);
                    c.dedup();
                    l.cortes = c;
                }
            }
        }
    }
    lotes.truncate(predios);

    let mut ocupadas = HashSet::new();
    let fisicas = personas::fisicas(&mut azar, (predios * 3 / 4).max(10), &mut ocupadas);
    let morales = personas::morales(&mut azar, (predios / 50).max(5), fisicas.len());
    for (i, l) in lotes.iter_mut().enumerate() {
        l.propietarios = propietarios(&mut azar, i, fisicas.len(), morales.len());
        l.historial = historial(&mut azar, l, &tramos, i);
    }

    Plan {
        municipio,
        regiones,
        colonias,
        manzanas,
        calles,
        tramos,
        lotes,
        fisicas,
        morales,
    }
}

#[allow(clippy::too_many_arguments)]
fn nuevo_lote(
    azar: &mut Azar,
    manzana: usize,
    tramo: usize,
    region: &str,
    numero_mz: &str,
    lote: String,
    rect: Rect,
    frente_sur: bool,
    numero_postal: String,
    industrial: bool,
    plusvalia: f64,
) -> Lote {
    let uso = match azar.entre(0.0, 1.0) {
        x if industrial && x < 0.7 => "industrial",
        x if x < 0.80 => "habitacional",
        x if x < 0.95 => "comercial",
        x if x < 0.98 => "industrial",
        _ => "indefinido",
    };
    let estado_fisico = match azar.entre(0.0, 1.0) {
        x if x < 0.80 => "construido",
        x if x < 0.92 => "baldio",
        x if x < 0.97 => "en_construccion",
        _ => "precaria",
    };
    let tipo_registro = match azar.entre(0.0, 1.0) {
        x if x < 0.985 => "privado",
        x if x < 0.993 => "dominio_publico_municipal",
        _ => "institucion",
    };
    let area = rect.area();
    // 5 % de los predios trae una superficie legal que difiere un poco de la calculada.
    let legal = if azar.prob(0.05) {
        area * azar.entre(0.97, 1.03)
    } else {
        area
    };
    let construccion = matches!(estado_fisico, "construido" | "en_construccion" | "precaria").then(|| {
        let fondo = (rect.y1 - rect.y0) * 0.7;
        let (y0, y1) = if frente_sur {
            (rect.y0 + 2.0, rect.y0 + 2.0 + fondo - 2.0)
        } else {
            (rect.y1 - fondo, rect.y1 - 2.0)
        };
        let tipologia = match (estado_fisico, uso) {
            ("precaria", _) => "PREC",
            (_, "comercial") => "COM",
            (_, "industrial") => "IND",
            _ if plusvalia > 1.4 => "HAB-RES",
            _ if plusvalia > 1.0 => "HAB-MED",
            _ => "HAB-POP",
        };
        Construccion {
            tipologia,
            conservacion: azar.elegir(&["bueno", "bueno", "regular", "malo"]),
            terminacion: if estado_fisico == "en_construccion" {
                "obra_negra"
            } else {
                "terminada"
            },
            anio: 1970 + azar.rango(56) as i16,
            niveles: if azar.prob(0.3) { 2 } else { 1 },
            rect: Rect {
                x0: rect.x0 + 1.0,
                y0,
                x1: rect.x1 - 1.0,
                y1,
            },
        }
    });
    Lote {
        cortes: Vec::new(),
        frente_sur,
        manzana,
        tramo,
        clave: clave(region, numero_mz, &lote),
        lote,
        rect,
        superficie_legal: Decimal::from_f64(legal).unwrap_or_default().round_dp(2),
        uso,
        estado_fisico,
        tipo_registro,
        numero_postal,
        fecha_alta: fecha(
            1980 + azar.rango(46) as i32,
            1 + azar.rango(12) as u32,
            1 + azar.rango(28) as u32,
        ),
        construccion,
        propietarios: Vec::new(),
        historial: Vec::new(),
    }
}

fn propietarios(azar: &mut Azar, i: usize, fisicas: usize, morales: usize) -> Vec<(Titular, Decimal, TipoVinculo)> {
    if i < RESERVADOS_DEMO {
        return Vec::new();
    }
    let x = azar.entre(0.0, 1.0);
    if x < 0.03 {
        return vec![(Titular::Moral(azar.rango(morales)), dec!(100), TipoVinculo::Propietario)];
    }
    if x < 0.15 {
        let porciones: &[Decimal] = if azar.prob(0.5) {
            &[dec!(60), dec!(40)]
        } else if azar.prob(0.5) {
            &[dec!(50), dec!(50)]
        } else {
            &[dec!(50), dec!(30), dec!(20)]
        };
        let mut vistos = HashSet::new();
        let mut salida = Vec::new();
        for p in porciones {
            let mut f = azar.rango(fisicas);
            while !vistos.insert(f) {
                f = (f + 1) % fisicas;
            }
            salida.push((Titular::Fisica(f), *p, TipoVinculo::Copropietario));
        }
        return salida;
    }
    vec![(
        Titular::Fisica(azar.rango(fisicas)),
        dec!(100),
        TipoVinculo::Propietario,
    )]
}

/// 12 bimestres; 20 % de los predios con adeudo en los últimos 1-4 (ERS §10.3).
/// Los dos primeros del ciudadano demo al corriente; el tercero debe el último bimestre.
fn historial(azar: &mut Azar, l: &Lote, tramos: &[Tramo], i: usize) -> Vec<Bimestre> {
    let tasa = dec!(0.00025); // 0.15 % anual del valor del suelo, por bimestre
    let base = tramos[l.tramo]
        .valor_m2
        .multiplicar(l.superficie_legal * tasa)
        .unwrap_or(Dinero::CERO)
        .max(dinero(120.0));
    let adeudo = match i {
        0 | 1 => 0,
        2 => 1,
        _ if i < RESERVADOS_DEMO => 0,
        _ if azar.prob(0.2) => 1 + azar.rango(4),
        _ => 0,
    };
    let total = EJERCICIOS.len() * 6;
    let mut salida = Vec::with_capacity(total);
    for (n, (ejercicio, periodo)) in EJERCICIOS
        .iter()
        .flat_map(|e| (1..=6).map(move |p| (*e, p)))
        .enumerate()
    {
        let debe = n >= total - adeudo;
        let atraso = (total - n) as i64;
        let recargos = if debe {
            base.multiplicar(Decimal::new(2 * atraso, 2)).unwrap_or(Dinero::CERO)
        } else {
            Dinero::CERO
        };
        let mes = (periodo as u32) * 2 - 1;
        // El último bimestre de 2026 abre en noviembre: pagos hasta el día 12.
        let dias = if (ejercicio, periodo) == (2026, 6) { 12 } else { 28 };
        salida.push(Bimestre {
            ejercicio,
            periodo,
            importe_base: base,
            recargos,
            pagado: if debe { Dinero::CERO } else { base },
            folio: (!debe).then(|| format!("TES-{ejercicio}-{:07}", i * total + n + 1)),
            fecha_pago: (!debe).then(|| fecha(ejercicio as i32, mes, 1 + azar.rango(dias) as u32)),
        });
    }
    salida
}

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn determinista_y_sin_traslapes() {
        let a = planear(42, 1200);
        let b = planear(42, 1200);
        assert_eq!(a.lotes.len(), 1200);
        assert!(
            a.lotes
                .iter()
                .zip(&b.lotes)
                .all(|(x, y)| x.clave == y.clave && x.rect == y.rect)
        );
        assert!(a.fisicas.iter().zip(&b.fisicas).all(|(x, y)| x.curp == y.curp));

        let claves: HashSet<_> = a.lotes.iter().map(|l| l.clave.clone()).collect();
        assert_eq!(claves.len(), a.lotes.len(), "claves únicas");
        for (i, l) in a.lotes.iter().enumerate() {
            assert!(ClaveCatastral::nueva(l.clave.as_str()).is_ok());
            let mz = &a.manzanas[l.manzana].rect;
            assert!(l.rect.x0 >= mz.x0 && l.rect.x1 <= mz.x1 && l.rect.y0 >= mz.y0 && l.rect.y1 <= mz.y1);
            assert!(l.rect.area() > 0.0);
            for o in &a.lotes[i + 1..] {
                assert!(!l.rect.traslapa(&o.rect), "{} traslapa {}", l.clave, o.clave);
            }
        }
        for (i, m) in a.manzanas.iter().enumerate() {
            for o in &a.manzanas[i + 1..] {
                assert!(!m.rect.traslapa(&o.rect));
            }
        }
        for (i, c) in a.colonias.iter().enumerate() {
            for o in &a.colonias[i + 1..] {
                assert!(!c.rect.traslapa(&o.rect));
            }
        }
    }

    #[test]
    fn reservados_y_adeudo() {
        let p = planear(2026, 500);
        assert!(p.lotes[..RESERVADOS_DEMO].iter().all(|l| l.propietarios.is_empty()));
        assert!(
            p.lotes[RESERVADOS_DEMO..]
                .iter()
                .all(|l| { l.propietarios.iter().map(|x| x.1).sum::<Decimal>() == dec!(100) })
        );
        assert_eq!(p.lotes[0].clave, clave("01", "001", "001"));
        let saldo = |l: &Lote| l.historial.iter().filter(|b| b.pagado.como_decimal().is_zero()).count();
        assert_eq!((saldo(&p.lotes[0]), saldo(&p.lotes[1]), saldo(&p.lotes[2])), (0, 0, 1));
        assert_eq!(p.lotes[0].historial.len(), 12);
    }
}
