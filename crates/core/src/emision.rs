//! Emisión de la cédula catastral (DGCV-015) y de la constancia de no adeudo
//! (RF-TRA-05..09, RF-43, RF-44): valuación pura y lo que el repositorio entrega.

use std::future::Future;

use chrono::{DateTime, NaiveDate, Utc};
use rust_decimal::Decimal;
use uuid::Uuid;

use crate::compartido::{PredioId, TramiteId, UsuarioId};
use crate::puertos::ResultadoInfra;
use crate::tramites::TipoTramite;
use crate::valores::{Dinero, ErrorDinero};

/// Una construcción del predio con el valor unitario vigente de su tipología.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Construccion {
    /// `Habitacional media (HMB)`.
    pub tipologia: String,
    pub estado: String,
    pub terminacion: String,
    pub anio: i16,
    pub area_m2: Decimal,
    /// `None` = la tipología no tiene valor vigente.
    pub valor_m2: Option<Dinero>,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Valuacion {
    pub terreno: Dinero,
    pub construcciones: Dinero,
    pub total: Dinero,
    /// RF-TRA-06: sin valor autorizado (suelo o construcción) el valor es provisional.
    pub provisional: bool,
}

/// RF-TRA-06: terreno = superficie × valor unitario × Π coeficientes;
/// construcción = Σ área × valor por tipología. Un valor que falta cuenta 0 y vuelve
/// provisional el avalúo. ponytail: los deméritos de construcción no tienen catálogo
/// todavía (E y T son texto libre); cuando lo tengan, se multiplican aquí igual que los del terreno.
pub fn valuar(
    superficie_m2: Decimal,
    valor_suelo_m2: Option<Dinero>,
    valor_autorizado: bool,
    coeficientes: &[Decimal],
    construcciones: &[Construccion],
) -> Result<Valuacion, ErrorDinero> {
    let factor = coeficientes.iter().fold(superficie_m2, |f, c| f * c);
    let terreno = valor_suelo_m2.map_or(Ok(Dinero::CERO), |v| v.multiplicar(factor))?;
    let construcciones_total = construcciones
        .iter()
        .map(|c| c.valor_m2.map_or(Ok(Dinero::CERO), |v| v.multiplicar(c.area_m2)))
        .try_fold(Dinero::CERO, |s, v| s.sumar(v?))?;
    Ok(Valuacion {
        terreno,
        construcciones: construcciones_total,
        total: terreno.sumar(construcciones_total)?,
        provisional: valor_suelo_m2.is_none()
            || !valor_autorizado
            || construcciones.iter().any(|c| c.valor_m2.is_none()),
    })
}

/// Un ejercicio del historial predial (RF-TRA-02).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct EjercicioPredial {
    pub ejercicio: i16,
    /// `1 a 6`.
    pub bimestres: String,
    pub importe: Decimal,
    pub pagado: Decimal,
    pub saldo: Decimal,
}

/// Todo lo que imprime la cédula o la constancia, leído en una transacción.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct DatosEmision {
    pub tramite_id: TramiteId,
    pub tramite_folio: String,
    pub tipo: TipoTramite,
    /// Quien firmó el trámite (Director); firma el documento con su llave.
    pub autorizado_por: Option<UsuarioId>,
    pub predio_id: PredioId,
    /// `None` = predio en trámite de alta, sin clave: no se emite nada.
    pub clave: Option<String>,
    pub nombres: String,
    pub apellido_paterno: Option<String>,
    pub apellido_materno: Option<String>,
    pub curp: Option<String>,
    pub calle: Option<String>,
    pub numero: Option<String>,
    pub colonia: Option<String>,
    pub codigo_postal: Option<String>,
    pub tipo_predio: String,
    pub uso: String,
    pub tipo_suelo: Option<String>,
    pub tipo_registro: String,
    pub superficie_m2: Decimal,
    pub valor_suelo_m2: Option<Dinero>,
    pub valor_autorizado: bool,
    /// (causa, factor) de mérito o demérito del terreno.
    pub coeficientes: Vec<(String, Decimal)>,
    pub construcciones: Vec<Construccion>,
    /// Últimos tres ejercicios, del más viejo al más nuevo.
    pub ejercicios: Vec<EjercicioPredial>,
    /// Folio del recibo oficial que ampara el trámite.
    pub recibo: Option<String>,
}

impl DatosEmision {
    pub fn valuar(&self) -> Result<Valuacion, ErrorDinero> {
        let coeficientes: Vec<Decimal> = self.coeficientes.iter().map(|(_, f)| *f).collect();
        valuar(
            self.superficie_m2,
            self.valor_suelo_m2,
            self.valor_autorizado,
            &coeficientes,
            &self.construcciones,
        )
    }

    /// RF-TRA-02: solo hay constancia si ningún ejercicio debe nada.
    pub fn sin_adeudo(&self) -> bool {
        self.ejercicios.iter().all(|e| e.saldo <= Decimal::ZERO)
    }
}

/// Lo que se registra al emitir (documento firmado + su tabla de detalle).
#[derive(Debug, Clone, PartialEq)]
pub struct NuevaEmision {
    pub tramite_id: TramiteId,
    pub predio_id: PredioId,
    pub tipo: TipoTramite,
    pub uuid: Uuid,
    pub folio: String,
    pub clave: String,
    pub emitido_en: DateTime<Utc>,
    pub vigente_hasta: NaiveDate,
    pub pdf_llave: String,
    pub pdf_sha256: Vec<u8>,
    pub carga: serde_json::Value,
    pub firma: Vec<u8>,
    pub llave_id: i16,
    pub firmado_por: UsuarioId,
    /// Solo cédula.
    pub valuacion: Option<Valuacion>,
    /// Cédula: secciones del DGCV-015; constancia: periodos verificados.
    pub datos: serde_json::Value,
}

/// Documento emitido de un trámite, para mostrarlo y descargarlo.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct DocumentoTramite {
    pub folio: String,
    pub uuid: Uuid,
    pub pdf_llave: String,
    pub vigente_hasta: Option<NaiveDate>,
    /// Estado efectivo: vigente, vencido, sustituido o cancelado.
    pub estado: String,
}

pub trait RepoEmision {
    /// La cédula o constancia del trámite, si ya se emitió.
    fn documento_del_tramite(
        &mut self,
        tramite: TramiteId,
    ) -> impl Future<Output = ResultadoInfra<Option<DocumentoTramite>>> + Send;
    fn datos_emision(
        &mut self,
        tramite: TramiteId,
    ) -> impl Future<Output = ResultadoInfra<Option<DatosEmision>>> + Send;
    /// `CED-AAAA-nnnnnn` o `NAD-AAAA-nnnnnn`; un reintento deja hueco.
    fn reservar_folio(&mut self, tipo: TipoTramite) -> impl Future<Output = ResultadoInfra<String>> + Send;
    /// ¿Tiene el usuario una llave de firma vigente?
    fn tiene_llave(&mut self, usuario: UsuarioId) -> impl Future<Output = ResultadoInfra<bool>> + Send;
    /// `false` si el trámite ya tenía documento (otra corrida ganó): no inserta nada.
    fn guardar_emision(&mut self, e: &NuevaEmision) -> impl Future<Output = ResultadoInfra<bool>> + Send;
}

#[cfg(test)]
mod pruebas {
    use rust_decimal::dec;

    use super::*;

    fn construccion(area: Decimal, valor: Option<i64>) -> Construccion {
        Construccion {
            tipologia: "Habitacional media (HMB)".into(),
            estado: "B".into(),
            terminacion: "C".into(),
            anio: 2008,
            area_m2: area,
            valor_m2: valor.map(|v| Dinero::desde_centavos(v * 100).unwrap()),
        }
    }

    #[test]
    fn rf_tra_06_ejemplo_del_prototipo() {
        // DocCedula: 200 m² × $1,500 = $300,000; 75 m² × $1,500 = $112,500.
        let v = valuar(
            dec!(200),
            Some(Dinero::desde_centavos(150_000).unwrap()),
            true,
            &[dec!(1.00), dec!(1.00)],
            &[construccion(dec!(75), Some(1_500))],
        )
        .unwrap();
        assert_eq!(v.terreno.to_string(), "$300,000.00");
        assert_eq!(v.construcciones.to_string(), "$112,500.00");
        assert_eq!(v.total.to_string(), "$412,500.00");
        assert!(!v.provisional);
    }

    #[test]
    fn rf_tra_06_coeficientes_y_redondeo() {
        // 123.45 × 987.65 × 0.95 = 115,829.122875 → $115,829.12
        let v = valuar(
            dec!(123.45),
            Some(Dinero::nuevo(dec!(987.65)).unwrap()),
            true,
            &[dec!(0.95)],
            &[],
        )
        .unwrap();
        assert_eq!(v.terreno.to_string(), "$115,829.12");
    }

    #[test]
    fn rf_tra_06_sin_valor_autorizado_es_provisional() {
        let base = Some(Dinero::desde_centavos(100_000).unwrap());
        assert!(valuar(dec!(10), base, false, &[], &[]).unwrap().provisional);
        assert!(valuar(dec!(10), None, true, &[], &[]).unwrap().provisional);
        let v = valuar(dec!(10), base, true, &[], &[construccion(dec!(5), None)]).unwrap();
        assert!(v.provisional);
        assert_eq!(v.construcciones, Dinero::CERO);
    }
}
