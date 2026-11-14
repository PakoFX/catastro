//! Plan de los datos sintéticos, sin base de datos: padrón y, para cada terreno del
//! levantamiento real (`reales`), su clave, uso, construcción, dueños e historial predial.
//! La geometría no se inventa: es la del GeoJSON.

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

pub const COLONIAS: &[&str] = &[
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
pub const CALLES: &[&str] = &[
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

/// Un terreno del levantamiento, ya numerado por `reales`.
pub struct Terreno {
    pub region: String,
    pub manzana: String,
    pub lote: String,
    pub superficie: Decimal,
    /// `destino_uso` del CAD: HABITACIONAL, COMERCIAL o INSTITUCIONAL.
    pub uso: String,
    pub valor_m2: Dinero,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Titular {
    Fisica(usize),
    Moral(usize),
}

/// Su contorno es el del predio remetido 1 m (lo calcula PostGIS).
pub struct Construccion {
    pub tipologia: &'static str,
    pub conservacion: &'static str,
    pub terminacion: &'static str,
    pub anio: i16,
    pub niveles: i16,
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
    pub clave: ClaveCatastral,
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

pub struct Plan {
    /// Mismo orden que los terrenos recibidos.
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

pub fn dinero(x: f64) -> Dinero {
    Decimal::from_f64(x)
        .and_then(|d| Dinero::redondear(d).ok())
        .unwrap_or(Dinero::CERO)
}

fn fecha(a: i32, m: u32, d: u32) -> NaiveDate {
    NaiveDate::from_ymd_opt(a, m, d).unwrap_or_default()
}

/// `terrenos` ordenados por clave: los tres primeros son los reservados del ciudadano demo.
pub fn planear(semilla: u64, terrenos: &[Terreno]) -> Plan {
    let mut azar = Azar::nuevo(semilla);
    let n = terrenos.len();
    let mut ocupadas = HashSet::new();
    let fisicas = personas::fisicas(&mut azar, (n * 3 / 4).max(10), &mut ocupadas);
    let morales = personas::morales(&mut azar, (n / 50).max(5), fisicas.len());
    let lotes = terrenos
        .iter()
        .enumerate()
        .map(|(i, t)| {
            let mut l = nuevo_lote(&mut azar, t);
            l.propietarios = propietarios(&mut azar, i, fisicas.len(), morales.len());
            l.historial = historial(&mut azar, &l, t.valor_m2, i);
            l
        })
        .collect();
    Plan {
        lotes,
        fisicas,
        morales,
    }
}

fn nuevo_lote(azar: &mut Azar, t: &Terreno) -> Lote {
    let institucional = t.uso == "INSTITUCIONAL";
    let uso = match t.uso.as_str() {
        "HABITACIONAL" => "habitacional",
        "COMERCIAL" => "comercial",
        _ => "indefinido",
    };
    let estado_fisico = match azar.entre(0.0, 1.0) {
        _ if institucional => "construido",
        x if x < 0.85 => "construido",
        x if x < 0.92 => "baldio",
        x if x < 0.97 => "en_construccion",
        _ => "precaria",
    };
    let tipo_registro = match azar.entre(0.0, 1.0) {
        _ if institucional => "institucion",
        x if x < 0.99 => "privado",
        _ => "dominio_publico_municipal",
    };
    // 5 % de los predios trae una superficie legal que difiere un poco de la del CAD.
    let legal = if azar.prob(0.05) {
        (t.superficie * Decimal::from_f64(azar.entre(0.97, 1.03)).unwrap_or(Decimal::ONE)).round_dp(2)
    } else {
        t.superficie
    };
    let construccion = matches!(estado_fisico, "construido" | "en_construccion" | "precaria").then(|| {
        let tipologia = match (estado_fisico, uso) {
            ("precaria", _) => "PREC",
            (_, "comercial" | "indefinido") => "COM",
            _ if t.valor_m2.como_decimal() > dec!(1800) => "HAB-RES",
            _ if t.valor_m2.como_decimal() > dec!(1300) => "HAB-MED",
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
        }
    });
    let numero: u32 = t.lote.parse().unwrap_or(0);
    Lote {
        clave: clave(&t.region, &t.manzana, &t.lote),
        superficie_legal: legal,
        uso,
        estado_fisico,
        tipo_registro,
        numero_postal: format!("{}", 100 + 2 * numero),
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
fn historial(azar: &mut Azar, l: &Lote, valor_m2: Dinero, i: usize) -> Vec<Bimestre> {
    let tasa = dec!(0.00025); // 0.15 % anual del valor del suelo, por bimestre
    let base = valor_m2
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

    fn terrenos(n: usize) -> Vec<Terreno> {
        (0..n)
            .map(|i| Terreno {
                region: "01".into(),
                manzana: format!("{:03}", i / 20 + 1),
                lote: format!("{:03}", i % 20 + 1),
                superficie: dec!(200),
                uso: if i % 7 == 0 { "COMERCIAL" } else { "HABITACIONAL" }.into(),
                valor_m2: dinero(1500.0),
            })
            .collect()
    }

    #[test]
    fn determinista_y_claves_validas() {
        let (a, b) = (planear(42, &terrenos(300)), planear(42, &terrenos(300)));
        assert_eq!(a.lotes.len(), 300);
        assert!(
            a.lotes
                .iter()
                .zip(&b.lotes)
                .all(|(x, y)| x.clave == y.clave && x.fecha_alta == y.fecha_alta)
        );
        assert!(a.fisicas.iter().zip(&b.fisicas).all(|(x, y)| x.curp == y.curp));
        let claves: HashSet<_> = a.lotes.iter().map(|l| l.clave.clone()).collect();
        assert_eq!(claves.len(), 300, "claves únicas");
        assert!(a.lotes.iter().all(|l| ClaveCatastral::nueva(l.clave.as_str()).is_ok()));
    }

    #[test]
    fn reservados_y_adeudo() {
        let p = planear(2026, &terrenos(500));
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
