//! Catálogos que alimentan los trámites y que el administrador edita (RF-ADM-01):
//! días inhábiles (plazos, RF-TRA-04), tipos de documento y requisitos (RF-DOC-01).
//! Las tarifas viven en `administracion` porque se versionan por vigencia.

use std::future::Future;

use chrono::NaiveDate;

use crate::compartido::{ErrorDominio, Resultado};
use crate::puertos::ResultadoInfra;
use crate::tramites::TipoTramite;

fn texto(campo: &'static str, s: &str, max: usize) -> Resultado<String> {
    let t = s.split_whitespace().collect::<Vec<_>>().join(" ");
    if t.chars().count() < 3 || t.chars().count() > max {
        return Err(ErrorDominio::en(campo, format!("Entre 3 y {max} caracteres")));
    }
    Ok(t)
}

/// Un día inhábil nuevo. Solo a futuro: los plazos ya calculados no se mueven.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct DiaInhabil {
    pub fecha: NaiveDate,
    pub motivo: String,
}

impl DiaInhabil {
    pub fn nuevo(fecha: NaiveDate, motivo: &str, hoy: NaiveDate) -> Resultado<Self> {
        if fecha <= hoy {
            return Err(ErrorDominio::en("fecha", "Solo se agregan días a partir de mañana"));
        }
        Ok(DiaInhabil {
            fecha,
            motivo: texto("motivo", motivo, 120)?,
        })
    }
}

/// Quitar un día inhábil: igual que agregarlo, solo a futuro.
pub fn puede_quitar_dia(fecha: NaiveDate, hoy: NaiveDate) -> Resultado<()> {
    if fecha <= hoy {
        return Err(ErrorDominio::Conflicto(
            "Un día inhábil de hoy o del pasado ya contó en los plazos; no se quita".into(),
        ));
    }
    Ok(())
}

enum_bd! {
    pub enum AplicaA {
        Ambas => "ambas",
        Fisica => "fisica",
        Moral => "moral",
    }
}

enum_bd! {
    /// Validadores automáticos que existen en el código (RF-DOC-03). Sin validador = revisión manual.
    pub enum Validador {
        Ine => "ine",
        Predial => "predial",
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct TipoDocumento {
    /// `INE`, `ESCRITURA`… No cambia: los requisitos la usan.
    pub clave: String,
    pub nombre: String,
    pub aplica_a: AplicaA,
    pub requiere_ambos_lados: bool,
    pub validador: Option<Validador>,
    /// Antigüedad máxima aceptada, en días.
    pub vigencia_dias: Option<i32>,
}

impl TipoDocumento {
    pub fn nuevo(
        clave: &str,
        nombre: &str,
        aplica_a: AplicaA,
        requiere_ambos_lados: bool,
        validador: Option<Validador>,
        vigencia_dias: Option<i32>,
    ) -> Resultado<Self> {
        let clave = clave.trim().to_uppercase();
        let valida = clave.len() <= 30
            && clave.starts_with(|c: char| c.is_ascii_uppercase())
            && clave
                .chars()
                .all(|c| c.is_ascii_uppercase() || c.is_ascii_digit() || c == '_');
        if !valida || clave.len() < 2 {
            return Err(ErrorDominio::en(
                "clave",
                "Mayúsculas, dígitos y _; empieza con letra (2 a 30)",
            ));
        }
        if vigencia_dias.is_some_and(|d| !(1..=3650).contains(&d)) {
            return Err(ErrorDominio::en("vigencia_dias", "Entre 1 y 3650 días"));
        }
        Ok(TipoDocumento {
            clave,
            nombre: texto("nombre", nombre, 120)?,
            aplica_a,
            requiere_ambos_lados,
            validador,
            vigencia_dias,
        })
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Requisito {
    pub tipo_tramite: TipoTramite,
    /// Clave del tipo de documento.
    pub documento: String,
    /// `None` = persona física y moral.
    pub tipo_persona: Option<AplicaA>,
    pub obligatorio: bool,
    pub condicion: Option<String>,
}

impl Requisito {
    pub fn nuevo(
        tipo_tramite: TipoTramite,
        documento: &str,
        tipo_persona: Option<AplicaA>,
        obligatorio: bool,
        condicion: Option<&str>,
    ) -> Resultado<Self> {
        let condicion = condicion
            .map(str::trim)
            .filter(|c| !c.is_empty())
            .map(|c| texto("condicion", c, 200))
            .transpose()?;
        Ok(Requisito {
            tipo_tramite,
            documento: documento.trim().to_uppercase(),
            // «ambas» como persona es lo mismo que no decir.
            tipo_persona: tipo_persona.filter(|t| *t != AplicaA::Ambas),
            obligatorio,
            condicion,
        })
    }
}

/// Escritura de catálogos. Leerlos es `RepoAdministracion::catalogo`.
pub trait RepoCatalogos {
    /// `false` si la fecha ya estaba.
    fn agregar_dia(&mut self, d: &DiaInhabil) -> impl Future<Output = ResultadoInfra<bool>> + Send;
    /// `false` si no existía.
    fn quitar_dia(&mut self, fecha: NaiveDate) -> impl Future<Output = ResultadoInfra<bool>> + Send;
    /// `false` si la clave ya existe.
    fn crear_tipo_documento(&mut self, t: &TipoDocumento) -> impl Future<Output = ResultadoInfra<bool>> + Send;
    /// `false` si la clave no existe.
    fn editar_tipo_documento(&mut self, t: &TipoDocumento) -> impl Future<Output = ResultadoInfra<bool>> + Send;
    /// Alta o cambio. `false` si el tipo de documento no existe.
    fn guardar_requisito(&mut self, r: &Requisito) -> impl Future<Output = ResultadoInfra<bool>> + Send;
    /// `false` si no existía.
    fn quitar_requisito(
        &mut self,
        tipo: TipoTramite,
        documento: &str,
    ) -> impl Future<Output = ResultadoInfra<bool>> + Send;
}

#[cfg(test)]
mod pruebas {
    #![allow(clippy::unwrap_used)]
    use super::*;

    fn d(s: &str) -> NaiveDate {
        s.parse().unwrap()
    }

    #[test]
    fn dias_inhabiles_solo_a_futuro() {
        let hoy = d("2026-11-13");
        assert!(DiaInhabil::nuevo(hoy, "Feria", hoy).is_err());
        assert!(DiaInhabil::nuevo(d("2026-12-12"), "  ", hoy).is_err());
        let n = DiaInhabil::nuevo(d("2026-12-12"), " Día  de la Virgen ", hoy).unwrap();
        assert_eq!(n.motivo, "Día de la Virgen");
        assert!(puede_quitar_dia(d("2026-11-02"), hoy).is_err());
        assert!(puede_quitar_dia(d("2026-12-12"), hoy).is_ok());
    }

    #[test]
    fn tipo_documento_y_requisito() {
        let t = TipoDocumento::nuevo(
            " comprobante_domicilio ",
            "Comprobante de domicilio",
            AplicaA::Ambas,
            false,
            None,
            Some(90),
        )
        .unwrap();
        assert_eq!(t.clave, "COMPROBANTE_DOMICILIO");
        assert!(TipoDocumento::nuevo("1INE", "Algo válido", AplicaA::Ambas, false, None, None).is_err());
        assert!(TipoDocumento::nuevo("INE", "Algo válido", AplicaA::Ambas, false, None, Some(0)).is_err());
        let r = Requisito::nuevo(TipoTramite::Cedula, "ine", Some(AplicaA::Ambas), true, Some("  ")).unwrap();
        assert_eq!((r.documento.as_str(), r.tipo_persona, r.condicion), ("INE", None, None));
    }
}
