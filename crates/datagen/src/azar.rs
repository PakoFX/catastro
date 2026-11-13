//! Generador pseudoaleatorio determinista (SplitMix64): la misma semilla da
//! exactamente los mismos datos en cualquier máquina y versión. Sin dependencias.

pub struct Azar(u64);

impl Azar {
    pub fn nuevo(semilla: u64) -> Self {
        Azar(semilla)
    }

    pub fn u64(&mut self) -> u64 {
        self.0 = self.0.wrapping_add(0x9E37_79B9_7F4A_7C15);
        let mut z = self.0;
        z = (z ^ (z >> 30)).wrapping_mul(0xBF58_476D_1CE4_E5B9);
        z = (z ^ (z >> 27)).wrapping_mul(0x94D0_49BB_1331_11EB);
        z ^ (z >> 31)
    }

    /// Entero en `0..n` (sesgo de módulo despreciable para n pequeños).
    pub fn rango(&mut self, n: usize) -> usize {
        (self.u64() % n.max(1) as u64) as usize
    }

    /// Flotante uniforme en `[a, b)`.
    pub fn entre(&mut self, a: f64, b: f64) -> f64 {
        a + (b - a) * ((self.u64() >> 11) as f64 / (1u64 << 53) as f64)
    }

    pub fn prob(&mut self, p: f64) -> bool {
        self.entre(0.0, 1.0) < p
    }

    pub fn elegir<'a, T>(&mut self, xs: &'a [T]) -> &'a T {
        &xs[self.rango(xs.len())]
    }
}

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn misma_semilla_misma_secuencia() {
        let (mut a, mut b) = (Azar::nuevo(7), Azar::nuevo(7));
        assert!((0..100).all(|_| a.u64() == b.u64()));
        let x = Azar::nuevo(1).entre(2.0, 3.0);
        assert!((2.0..3.0).contains(&x));
    }
}
