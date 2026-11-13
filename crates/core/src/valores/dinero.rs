//! Value object para importes en pesos mexicanos.
//!
//! `f64` no representa 0.10 exacto: sumar tarifas en flotante descuadra
//! centavos. `Dinero` envuelve un `Decimal` con dos invariantes que se
//! revisan al construirlo y nunca después:
//!   * no es negativo (precios, pagos, valores catastrales);
//!   * tiene a lo más dos decimales (centavos).
//!
//! Un cálculo que produce más decimales (superficie × valor unitario) se
//! redondea UNA vez, explícitamente, con `Dinero::redondear`.

use std::fmt;
use std::iter::Sum;
use std::ops::Add;
use std::str::FromStr;

use rust_decimal::{Decimal, RoundingStrategy};
use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash, Serialize, Deserialize)]
#[serde(try_from = "Decimal", into = "Decimal")]
pub struct Dinero(Decimal);

#[derive(Debug, Clone, PartialEq, Eq, thiserror::Error)]
pub enum ErrorDinero {
    #[error("El importe no puede ser negativo")]
    Negativo,
    #[error("El importe tiene más de dos decimales")]
    FraccionDeCentavo,
    #[error("El importe no es un número válido")]
    Invalido,
    #[error("El importe excede el máximo permitido")]
    Desbordamiento,
}

impl Dinero {
    pub const CERO: Dinero = Dinero(Decimal::ZERO);

    /// Construye desde un decimal exacto. Falla si es negativo o trae fracción de centavo.
    pub fn nuevo(valor: Decimal) -> Result<Self, ErrorDinero> {
        if valor.is_sign_negative() && !valor.is_zero() {
            return Err(ErrorDinero::Negativo);
        }
        if valor.normalize().scale() > 2 {
            return Err(ErrorDinero::FraccionDeCentavo);
        }
        // Siempre con dos decimales: el cero de la BD llega sin escala y saldría "0".
        let mut v = valor.round_dp(2);
        v.rescale(2);
        Ok(Dinero(v))
    }

    /// Construye desde centavos enteros (lo que manejan las pasarelas de pago).
    pub fn desde_centavos(centavos: i64) -> Result<Self, ErrorDinero> {
        Self::nuevo(Decimal::new(centavos, 2))
    }

    /// Redondea un resultado de cálculo a centavos (medio hacia arriba, como
    /// se redondea en tesorería) y valida que no sea negativo.
    pub fn redondear(valor: Decimal) -> Result<Self, ErrorDinero> {
        Self::nuevo(valor.round_dp_with_strategy(2, RoundingStrategy::MidpointAwayFromZero))
    }

    pub fn como_decimal(self) -> Decimal {
        self.0
    }

    /// Importe en centavos enteros, para Openpay y comparaciones exactas.
    pub fn centavos(self) -> i64 {
        // Invariante: dos decimales como máximo; numeric(12,2) cabe en i64.
        (self.0 * Decimal::ONE_HUNDRED).trunc().mantissa() as i64
    }

    pub fn sumar(self, otro: Dinero) -> Result<Dinero, ErrorDinero> {
        self.0
            .checked_add(otro.0)
            .map(Dinero)
            .ok_or(ErrorDinero::Desbordamiento)
    }

    /// Multiplica por un factor (superficie, coeficiente, tasa) y redondea a centavos.
    pub fn multiplicar(self, factor: Decimal) -> Result<Dinero, ErrorDinero> {
        let producto = self.0.checked_mul(factor).ok_or(ErrorDinero::Desbordamiento)?;
        Self::redondear(producto)
    }
}

impl Dinero {
    /// Importe con letra como en los recibos de tesorería:
    /// `NOVECIENTOS SESENTA Y NUEVE PESOS 98/100 M.N.`
    pub fn con_letra(self) -> String {
        let c = self.centavos();
        let pesos = c / 100;
        let moneda = if pesos == 1 { "PESO" } else { "PESOS" };
        let palabras = if pesos == 0 {
            "CERO".to_owned()
        } else {
            numero_en_letra(pesos)
        };
        // «UN MILLÓN DE PESOS»: tras millón(es) exactos va «DE».
        let de = if pesos >= 1_000_000 && pesos % 1_000_000 == 0 {
            " DE"
        } else {
            ""
        };
        format!("{palabras}{de} {moneda} {:02}/100 M.N.", c % 100)
    }
}

/// Entero positivo en letra (español de México, mayúsculas).
fn numero_en_letra(n: i64) -> String {
    const UNIDADES: [&str; 30] = [
        "",
        "UN",
        "DOS",
        "TRES",
        "CUATRO",
        "CINCO",
        "SEIS",
        "SIETE",
        "OCHO",
        "NUEVE",
        "DIEZ",
        "ONCE",
        "DOCE",
        "TRECE",
        "CATORCE",
        "QUINCE",
        "DIECISÉIS",
        "DIECISIETE",
        "DIECIOCHO",
        "DIECINUEVE",
        "VEINTE",
        "VEINTIÚN",
        "VEINTIDÓS",
        "VEINTITRÉS",
        "VEINTICUATRO",
        "VEINTICINCO",
        "VEINTISÉIS",
        "VEINTISIETE",
        "VEINTIOCHO",
        "VEINTINUEVE",
    ];
    const DECENAS: [&str; 10] = [
        "",
        "",
        "",
        "TREINTA",
        "CUARENTA",
        "CINCUENTA",
        "SESENTA",
        "SETENTA",
        "OCHENTA",
        "NOVENTA",
    ];
    const CENTENAS: [&str; 10] = [
        "",
        "CIENTO",
        "DOSCIENTOS",
        "TRESCIENTOS",
        "CUATROCIENTOS",
        "QUINIENTOS",
        "SEISCIENTOS",
        "SETECIENTOS",
        "OCHOCIENTOS",
        "NOVECIENTOS",
    ];
    fn menor_mil(n: i64) -> String {
        let (c, r) = (n / 100, n % 100);
        let centena = if n == 100 { "CIEN" } else { CENTENAS[c as usize] };
        let resto = match r {
            0 => String::new(),
            1..=29 => UNIDADES[r as usize].to_owned(),
            _ if r % 10 == 0 => DECENAS[(r / 10) as usize].to_owned(),
            _ => format!("{} Y {}", DECENAS[(r / 10) as usize], UNIDADES[(r % 10) as usize]),
        };
        [centena, resto.as_str()]
            .iter()
            .filter(|s| !s.is_empty())
            .copied()
            .collect::<Vec<_>>()
            .join(" ")
    }
    let (millones, miles, resto) = (n / 1_000_000, (n / 1000) % 1000, n % 1000);
    let mut partes = Vec::new();
    match millones {
        0 => {}
        1 => partes.push("UN MILLÓN".to_owned()),
        m => partes.push(format!("{} MILLONES", numero_en_letra(m))),
    }
    match miles {
        0 => {}
        1 => partes.push("MIL".to_owned()),
        m => partes.push(format!("{} MIL", menor_mil(m))),
    }
    if resto > 0 {
        partes.push(menor_mil(resto));
    }
    partes.join(" ")
}

impl TryFrom<Decimal> for Dinero {
    type Error = ErrorDinero;
    fn try_from(valor: Decimal) -> Result<Self, Self::Error> {
        Self::nuevo(valor)
    }
}

impl From<Dinero> for Decimal {
    fn from(d: Dinero) -> Self {
        d.0
    }
}

impl FromStr for Dinero {
    type Err = ErrorDinero;
    fn from_str(s: &str) -> Result<Self, Self::Err> {
        Decimal::from_str_exact(s.trim())
            .map_err(|_| ErrorDinero::Invalido)
            .and_then(Self::nuevo)
    }
}

/// Suma sin desbordar en la práctica: numeric(12,2) está muy lejos del límite de Decimal.
impl Add for Dinero {
    type Output = Dinero;
    fn add(self, otro: Dinero) -> Dinero {
        Dinero(self.0 + otro.0)
    }
}

impl Sum for Dinero {
    fn sum<I: Iterator<Item = Dinero>>(iter: I) -> Dinero {
        iter.fold(Dinero::CERO, Add::add)
    }
}

/// Formato es-MX: `$1,234.50`.
impl fmt::Display for Dinero {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        let texto = format!("{:.2}", self.0);
        let (entero, fraccion) = texto.split_once('.').unwrap_or((&texto, "00"));
        let mut con_comas = String::with_capacity(entero.len() + entero.len() / 3);
        for (i, c) in entero.chars().enumerate() {
            if i > 0 && (entero.len() - i) % 3 == 0 {
                con_comas.push(',');
            }
            con_comas.push(c);
        }
        write!(f, "${con_comas}.{fraccion}")
    }
}

#[cfg(test)]
mod pruebas {
    #[test]
    fn importe_con_letra() {
        let l = |c: i64| Dinero::desde_centavos(c).unwrap().con_letra();
        assert_eq!(l(96998), "NOVECIENTOS SESENTA Y NUEVE PESOS 98/100 M.N.");
        assert_eq!(l(100), "UN PESO 00/100 M.N.");
        assert_eq!(l(5), "CERO PESOS 05/100 M.N.");
        assert_eq!(l(10000), "CIEN PESOS 00/100 M.N.");
        assert_eq!(l(10100), "CIENTO UN PESOS 00/100 M.N.");
        assert_eq!(l(210_000), "DOS MIL CIEN PESOS 00/100 M.N.");
        assert_eq!(l(153_450), "MIL QUINIENTOS TREINTA Y CUATRO PESOS 50/100 M.N.");
        assert_eq!(l(2_100_000), "VEINTIÚN MIL PESOS 00/100 M.N.");
        assert_eq!(l(100_000_000), "UN MILLÓN DE PESOS 00/100 M.N.");
        assert_eq!(
            l(234_567_890),
            "DOS MILLONES TRESCIENTOS CUARENTA Y CINCO MIL SEISCIENTOS SETENTA Y OCHO PESOS 90/100 M.N."
        );
    }

    use super::*;
    use rust_decimal::dec;

    #[test]
    fn rechaza_negativos_y_fracciones_de_centavo() {
        assert_eq!(Dinero::nuevo(dec!(-0.01)), Err(ErrorDinero::Negativo));
        assert_eq!(Dinero::nuevo(dec!(1.005)), Err(ErrorDinero::FraccionDeCentavo));
        assert!(Dinero::nuevo(dec!(969.98)).is_ok());
        assert!(
            Dinero::nuevo(dec!(10.500)).is_ok(),
            "ceros a la derecha no son fracción de centavo"
        );
    }

    #[test]
    fn suma_exacta_donde_f64_falla() {
        assert_ne!(0.1_f64 + 0.2_f64, 0.3_f64);
        let suma: Dinero = ["0.10", "0.20"].iter().map(|s| s.parse::<Dinero>().unwrap()).sum();
        assert_eq!(suma, "0.30".parse().unwrap());
    }

    #[test]
    fn multiplicar_redondea_medio_hacia_arriba() {
        // 125.50 m² × $33.33/m² = 4182.915 -> 4182.92
        let valor_unitario: Dinero = "33.33".parse().unwrap();
        assert_eq!(
            valor_unitario.multiplicar(dec!(125.50)).unwrap(),
            "4182.92".parse().unwrap()
        );
    }

    #[test]
    fn centavos_ida_y_vuelta() {
        let d: Dinero = "969.98".parse().unwrap();
        assert_eq!(d.centavos(), 96_998);
        assert_eq!(Dinero::desde_centavos(96_998).unwrap(), d);
    }

    #[test]
    fn formato_es_mx() {
        assert_eq!("969.98".parse::<Dinero>().unwrap().to_string(), "$969.98");
        assert_eq!("1234567.5".parse::<Dinero>().unwrap().to_string(), "$1,234,567.50");
        assert_eq!(Dinero::CERO.to_string(), "$0.00");
    }

    #[test]
    fn json_como_texto_y_valida_al_deserializar() {
        let d: Dinero = "200.00".parse().unwrap();
        assert_eq!(serde_json::to_string(&d).unwrap(), "\"200.00\"");
        let cero = Dinero::nuevo(rust_decimal::Decimal::ZERO).unwrap();
        assert_eq!(serde_json::to_string(&cero).unwrap(), "\"0.00\"");
        assert_eq!(
            serde_json::to_string(&"7".parse::<Dinero>().unwrap()).unwrap(),
            "\"7.00\""
        );
        assert!(serde_json::from_str::<Dinero>("\"-5\"").is_err());
        assert!(serde_json::from_str::<Dinero>("\"1.001\"").is_err());
    }
}
