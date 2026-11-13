//! Personas ficticias con CURP y RFC válidos según los value objects de core.
//! Los nombres son comunes en México; la combinación es inventada.

use std::collections::HashSet;

use catastro_core::{Curp, Rfc};

use crate::azar::Azar;

const NOMBRES_H: &[&str] = &[
    "José",
    "Juan",
    "Luis",
    "Carlos",
    "Jorge",
    "Miguel",
    "Francisco",
    "Alejandro",
    "Roberto",
    "Fernando",
    "Ricardo",
    "Eduardo",
    "Raúl",
    "Javier",
    "Sergio",
    "Arturo",
    "Manuel",
    "Héctor",
    "Daniel",
    "Óscar",
    "Rafael",
    "Ernesto",
    "Gerardo",
    "Andrés",
    "Pedro",
    "Ramón",
    "Enrique",
    "Víctor",
    "Alberto",
    "Julio",
];
const NOMBRES_M: &[&str] = &[
    "María",
    "Guadalupe",
    "Rosa",
    "Patricia",
    "Laura",
    "Elena",
    "Leticia",
    "Adriana",
    "Verónica",
    "Gabriela",
    "Claudia",
    "Silvia",
    "Teresa",
    "Alejandra",
    "Martha",
    "Lucía",
    "Mónica",
    "Sandra",
    "Beatriz",
    "Norma",
    "Araceli",
    "Isabel",
    "Carmen",
    "Yolanda",
    "Diana",
    "Karla",
    "Fernanda",
    "Susana",
    "Irma",
    "Angélica",
];
const APELLIDOS: &[&str] = &[
    "Hernández",
    "García",
    "Martínez",
    "López",
    "González",
    "Pérez",
    "Rodríguez",
    "Sánchez",
    "Ramírez",
    "Cruz",
    "Flores",
    "Gómez",
    "Morales",
    "Vázquez",
    "Jiménez",
    "Reyes",
    "Díaz",
    "Torres",
    "Gutiérrez",
    "Ruiz",
    "Mendoza",
    "Aguilar",
    "Ortiz",
    "Moreno",
    "Castillo",
    "Romero",
    "Álvarez",
    "Méndez",
    "Chávez",
    "Rivera",
    "Juárez",
    "Ramos",
    "Domínguez",
    "Herrera",
    "Medina",
    "Castro",
    "Vargas",
    "Guzmán",
    "Velázquez",
    "Rojas",
    "Contreras",
    "Salazar",
    "Luna",
    "Ortega",
    "Santiago",
    "Guerrero",
    "Bautista",
    "Estrada",
    "Cortés",
    "Alvarado",
    "Sosa",
    "Fuentes",
    "Toledo",
    "Peña",
    "Zamudio",
    "Cabrera",
    "Lara",
    "Espinoza",
    "Ríos",
    "Uscanga",
];
/// Entidades de nacimiento: la mayoría veracruzanos, algunos de estados vecinos.
const ENTIDADES: &[&str] = &[
    "VZ", "VZ", "VZ", "VZ", "VZ", "VZ", "VZ", "TC", "OC", "CS", "PL", "DF", "YN", "CM",
];
const GIROS: &[&str] = &[
    "Inmobiliaria",
    "Comercializadora",
    "Constructora",
    "Servicios",
    "Grupo",
    "Distribuidora",
];
const RAZONES: &[&str] = &[
    "del Golfo",
    "Coatza",
    "Istmo",
    "Puerto Norte",
    "Malecón",
    "Pajaritos",
    "Barrillas",
    "Río Calzadas",
    "Allende",
    "Sotavento",
    "Tonalá",
    "Las Barrillas",
];

pub struct PersonaFisica {
    pub nombres: String,
    pub apellido_paterno: String,
    pub apellido_materno: String,
    pub curp: Curp,
    pub rfc: Option<Rfc>,
}

pub struct PersonaMoral {
    pub razon_social: String,
    pub rfc: Rfc,
    /// Índice en la lista de personas físicas.
    pub representante: usize,
}

/// Mayúsculas sin acentos, como se escriben en la CURP (la Ñ cuenta como X).
fn plegar(s: &str) -> String {
    s.chars()
        .map(|c| match c {
            'á' | 'Á' => 'A',
            'é' | 'É' => 'E',
            'í' | 'Í' => 'I',
            'ó' | 'Ó' => 'O',
            'ú' | 'Ú' | 'ü' | 'Ü' => 'U',
            'ñ' | 'Ñ' => 'X',
            otro => otro.to_ascii_uppercase(),
        })
        .filter(char::is_ascii_alphabetic)
        .collect()
}

fn es_vocal(c: char) -> bool {
    matches!(c, 'A' | 'E' | 'I' | 'O' | 'U')
}

/// Primera vocal (o consonante) interna: después de la primera letra.
fn interna(s: &str, vocal: bool) -> char {
    s.chars().skip(1).find(|c| es_vocal(*c) == vocal).unwrap_or('X')
}

fn homoclave(azar: &mut Azar) -> String {
    const ALFABETO: &[u8] = b"ABCDEFGHIJKLMNPQRSTUVWXYZ0123456789";
    (0..3).map(|_| char::from(*azar.elegir(ALFABETO))).collect()
}

/// Genera `n` personas físicas con CURP únicas (estructura de RENAPO + dígito
/// verificador de core) y RFC en la mitad de ellas.
pub fn fisicas(azar: &mut Azar, n: usize, ocupadas: &mut HashSet<String>) -> Vec<PersonaFisica> {
    let mut rfcs = HashSet::new();
    let mut salida = Vec::with_capacity(n);
    while salida.len() < n {
        let mujer = azar.prob(0.5);
        let mut nombres = azar.elegir(if mujer { NOMBRES_M } else { NOMBRES_H }).to_string();
        if azar.prob(0.3) {
            nombres = format!("{nombres} {}", azar.elegir(if mujer { NOMBRES_M } else { NOMBRES_H }));
        }
        let paterno = azar.elegir(APELLIDOS).to_string();
        let materno = azar.elegir(APELLIDOS).to_string();
        let (p, m, n1) = (plegar(&paterno), plegar(&materno), plegar(&nombres));
        let fecha = format!(
            "{:02}{:02}{:02}",
            45 + azar.rango(55),
            1 + azar.rango(12),
            1 + azar.rango(28)
        );
        let entidad = azar.elegir(ENTIDADES);
        let base = format!(
            "{}{}{}{}{fecha}{}{entidad}{}{}{}",
            &p[..1],
            interna(&p, true),
            &m[..1],
            &n1[..1],
            if mujer { 'M' } else { 'H' },
            interna(&p, false),
            interna(&m, false),
            interna(&n1, false),
        );
        // El diferenciador (posición 17) separa homónimos nacidos el mismo día; dígito = siglo XX.
        let Some(curp) = (0..10)
            .filter_map(|d| Curp::completar(&format!("{base}{d}")).ok())
            .find(|c| !ocupadas.contains(c.as_str()))
        else {
            continue;
        };
        ocupadas.insert(curp.as_str().to_owned());
        let rfc = if azar.prob(0.5) {
            Rfc::nuevo(&format!("{}{}", &curp.as_str()[..10], homoclave(azar)))
                .ok()
                .filter(|r| rfcs.insert(r.as_str().to_owned()))
        } else {
            None
        };
        salida.push(PersonaFisica {
            nombres,
            apellido_paterno: paterno,
            apellido_materno: materno,
            curp,
            rfc,
        });
    }
    salida
}

/// Personas morales (RFC de 12) con un representante legal persona física.
pub fn morales(azar: &mut Azar, n: usize, fisicas: usize) -> Vec<PersonaMoral> {
    let mut rfcs = HashSet::new();
    let mut salida = Vec::with_capacity(n);
    while salida.len() < n {
        let giro = azar.elegir(GIROS);
        let nombre = azar.elegir(RAZONES);
        let razon_social = format!("{giro} {nombre} S.A. de C.V.");
        let iniciales: String = format!("{giro} {nombre} SA")
            .split_whitespace()
            .filter(|w| !matches!(*w, "del" | "de" | "las" | "Las"))
            .filter_map(|w| plegar(w).chars().next())
            .take(3)
            .collect();
        let texto = format!(
            "{iniciales}{:02}{:02}{:02}{}",
            90 + azar.rango(10),
            1 + azar.rango(12),
            1 + azar.rango(28),
            homoclave(azar)
        );
        let Ok(rfc) = Rfc::nuevo(&texto) else { continue };
        if !rfcs.insert(rfc.as_str().to_owned()) {
            continue;
        }
        salida.push(PersonaMoral {
            razon_social,
            rfc,
            representante: azar.rango(fisicas),
        });
    }
    salida
}

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn curp_y_rfc_validos_y_unicos() {
        let mut ocupadas = HashSet::new();
        let ps = fisicas(&mut Azar::nuevo(1), 2000, &mut ocupadas);
        assert_eq!(ocupadas.len(), 2000);
        for p in &ps {
            assert!(Curp::nueva(p.curp.as_str()).is_ok());
            if let Some(r) = &p.rfc {
                assert!(!r.es_persona_moral());
            }
        }
        let ms = morales(&mut Azar::nuevo(1), 50, ps.len());
        assert!(
            ms.iter()
                .all(|m| m.rfc.es_persona_moral() && m.representante < ps.len())
        );
        assert_eq!(plegar("Peña Núñez"), "PEXANUXEZ");
    }
}
