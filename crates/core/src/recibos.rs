//! Recibos por vivienda (RF-40..42, ERS §13): luz (CFE), agua (CMAS) y predial
//! juntos. CFE y CMAS no tienen API: los recibos llegan por archivo de convenio,
//! carga del ciudadano, captura en ventanilla o el proveedor simulado; cada uno
//! guarda su `origen`. Aquí van los tipos, las reglas y el lector del convenio.

use std::future::Future;

use chrono::NaiveDate;
use rust_decimal::Decimal;

use crate::Dinero;
use crate::compartido::{ErrorDominio, Pagina, PredioId, Resultado, UsuarioId};
use crate::puertos::ResultadoInfra;

id!(ContratoId, ReciboServicioId, LoteId);

enum_bd! {
    pub enum TipoServicio { Luz => "luz", Agua => "agua", Predial => "predial" }
}

enum_bd! {
    pub enum OrigenRecibo {
        ConvenioArchivo => "convenio_archivo",
        CargaCiudadano => "carga_ciudadano",
        CapturaVentanilla => "captura_ventanilla",
        ProveedorSimulado => "proveedor_simulado",
        PadronPredial => "padron_predial",
    }
}

enum_bd! {
    pub enum EstadoRecibo { Pendiente => "pendiente", Pagado => "pagado", Vencido => "vencido", EnAclaracion => "en_aclaracion" }
}

impl EstadoRecibo {
    /// Un pendiente con la fecha límite pasada se muestra vencido aunque nadie lo haya marcado.
    pub fn efectivo(self, fecha_limite: NaiveDate, hoy: NaiveDate) -> Self {
        match self {
            EstadoRecibo::Pendiente if fecha_limite < hoy => EstadoRecibo::Vencido,
            e => e,
        }
    }
}

/// Proveedor de luz o agua (`catalogo.proveedor_servicio`).
#[derive(Debug, Clone)]
pub struct Proveedor {
    pub id: i16,
    pub clave: String,
    pub servicio: TipoServicio,
}

/// Cuenta de servicio ligada a un predio (RPU de CFE, cuenta de CMAS).
#[derive(Debug, Clone)]
pub struct Contrato {
    pub id: ContratoId,
    pub servicio: TipoServicio,
    pub proveedor: String,
    pub numero_cuenta: String,
}

/// Una fila de `padron.v_recibos_predio`.
#[derive(Debug, Clone)]
pub struct Recibo {
    /// `None` en el predial (viene del historial de Tesorería).
    pub id: Option<ReciboServicioId>,
    pub servicio: TipoServicio,
    pub proveedor: String,
    pub numero_cuenta: String,
    pub datos: DatosRecibo,
    pub unidad: Option<String>,
    pub origen: OrigenRecibo,
    pub con_archivo: bool,
}

/// Lo que trae un recibo, venga de donde venga. `periodo_fin` es exclusivo.
#[derive(Debug, Clone, PartialEq)]
pub struct DatosRecibo {
    pub periodo_inicio: NaiveDate,
    pub periodo_fin: NaiveDate,
    pub fecha_emision: NaiveDate,
    pub fecha_limite: NaiveDate,
    pub consumo: Option<Decimal>,
    pub importe: Dinero,
    pub estado: EstadoRecibo,
    pub pagado_en: Option<NaiveDate>,
}

impl DatosRecibo {
    /// Las mismas reglas que los CHECK de `padron.recibo_servicio`, con mensaje por campo.
    pub fn validar(&self) -> Resultado<()> {
        if self.periodo_fin <= self.periodo_inicio {
            return Err(ErrorDominio::en(
                "periodo_fin",
                "No puede ser anterior al inicio del periodo",
            ));
        }
        if self.fecha_limite < self.fecha_emision {
            return Err(ErrorDominio::en("fecha_limite", "No puede ser anterior a la emisión"));
        }
        if self.consumo.is_some_and(|c| c < Decimal::ZERO) {
            return Err(ErrorDominio::en("consumo", "No puede ser negativo"));
        }
        match (self.estado, self.pagado_en) {
            (EstadoRecibo::Pagado, None) => Err(ErrorDominio::en("pagado_en", "Indica cuándo se pagó")),
            (EstadoRecibo::Pagado, _) | (_, None) => Ok(()),
            (_, Some(_)) => Err(ErrorDominio::en(
                "pagado_en",
                "Solo un recibo pagado lleva fecha de pago",
            )),
        }
    }
}

/// Recibo nuevo para `padron.recibo_servicio`.
#[derive(Debug, Clone)]
pub struct NuevoRecibo {
    pub contrato: ContratoId,
    pub datos: DatosRecibo,
    pub origen: OrigenRecibo,
    pub lote: Option<LoteId>,
    /// Llave en el almacenamiento y SHA-256 del PDF, si se subió.
    pub archivo: Option<(String, [u8; 32])>,
}

/// Columnas del archivo de convenio, en este orden. Fechas `AAAA-MM-DD` (`periodo_fin` es el
/// último día facturado), importe con punto.
pub const COLUMNAS_CONVENIO: &str =
    "cuenta,periodo_inicio,periodo_fin,fecha_emision,fecha_limite,consumo,importe,estado,pagado_en";

/// Una fila válida del convenio.
#[derive(Debug, Clone, PartialEq)]
pub struct FilaConvenio {
    pub linea: usize,
    pub cuenta: String,
    pub datos: DatosRecibo,
}

/// Una fila rechazada, con su línea (1 = encabezado) y el motivo.
#[derive(Debug, Clone, PartialEq)]
pub struct Rechazo {
    pub linea: usize,
    pub motivo: String,
}

/// Lee el archivo de convenio (CSV sin comillas: ningún campo lleva comas).
/// Una fila mala no tumba el archivo: se rechaza con su motivo y sigue.
pub fn leer_convenio(texto: &str) -> Resultado<(Vec<FilaConvenio>, Vec<Rechazo>)> {
    let mut lineas = texto.trim_start_matches('\u{feff}').lines().enumerate();
    let encabezado = lineas.next().map(|(_, l)| l.trim().to_lowercase()).unwrap_or_default();
    if encabezado != COLUMNAS_CONVENIO {
        return Err(ErrorDominio::en(
            "archivo",
            format!("El encabezado debe ser exactamente: {COLUMNAS_CONVENIO}"),
        ));
    }
    let (mut filas, mut rechazos) = (Vec::new(), Vec::new());
    for (i, linea) in lineas {
        if linea.trim().is_empty() {
            continue;
        }
        match fila(linea) {
            Ok((cuenta, datos)) => filas.push(FilaConvenio {
                linea: i + 1,
                cuenta,
                datos,
            }),
            Err(motivo) => rechazos.push(Rechazo { linea: i + 1, motivo }),
        }
    }
    Ok((filas, rechazos))
}

fn fila(linea: &str) -> Result<(String, DatosRecibo), String> {
    let c: Vec<&str> = linea.split(',').map(str::trim).collect();
    let [cuenta, inicio, fin, emision, limite, consumo, importe, estado, pagado] = c[..] else {
        return Err(format!("Se esperaban 9 columnas y hay {}", c.len()));
    };
    let fecha = |campo: &str, v: &str| {
        NaiveDate::parse_from_str(v, "%Y-%m-%d").map_err(|_| format!("{campo}: fecha inválida «{v}»"))
    };
    let datos = DatosRecibo {
        periodo_inicio: fecha("periodo_inicio", inicio)?,
        // El archivo trae el último día del periodo; dentro es exclusivo.
        periodo_fin: fecha("periodo_fin", fin)? + chrono::Days::new(1),
        fecha_emision: fecha("fecha_emision", emision)?,
        fecha_limite: fecha("fecha_limite", limite)?,
        consumo: match consumo {
            "" => None,
            v => Some(v.parse().map_err(|_| format!("consumo: número inválido «{v}»"))?),
        },
        importe: importe
            .parse()
            .map_err(|_| format!("importe: monto inválido «{importe}»"))?,
        estado: estado.parse().map_err(|_| format!("estado: desconocido «{estado}»"))?,
        pagado_en: match pagado {
            "" => None,
            v => Some(fecha("pagado_en", v)?),
        },
    };
    datos.validar().map_err(|e| e.to_string())?;
    if cuenta.is_empty() {
        return Err("cuenta: vacía".into());
    }
    Ok((cuenta.to_owned(), datos))
}

/// Acceso a datos de recibos. Todo lo que recibe un predio asume que ya pasó por
/// [`RepoRecibosServicio::predio`], que respeta el RLS de `cartografia.predio`.
pub trait RepoRecibosServicio {
    /// El predio, si quien está en sesión lo ve.
    fn predio(&mut self, uuid: uuid::Uuid) -> impl Future<Output = ResultadoInfra<Option<PredioId>>> + Send;
    fn contratos(&mut self, predio: PredioId) -> impl Future<Output = ResultadoInfra<Vec<Contrato>>> + Send;
    /// El recibo más reciente de cada servicio.
    fn ultimos(&mut self, predio: PredioId) -> impl Future<Output = ResultadoInfra<Vec<Recibo>>> + Send;
    /// Historial de un servicio, del más reciente al más viejo, y el total.
    fn recibos(
        &mut self,
        predio: PredioId,
        servicio: TipoServicio,
        pagina: Pagina,
    ) -> impl Future<Output = ResultadoInfra<(Vec<Recibo>, i64)>> + Send;
    fn proveedor(&mut self, clave: &str) -> impl Future<Output = ResultadoInfra<Option<Proveedor>>> + Send;
    /// ¿La cuenta cumple el formato del proveedor?
    fn cuenta_valida(&mut self, proveedor: i16, cuenta: &str) -> impl Future<Output = ResultadoInfra<bool>> + Send;
    /// Contrato vigente con esa cuenta (en cualquier predio).
    fn contrato_por_cuenta(
        &mut self,
        proveedor: i16,
        cuenta: &str,
    ) -> impl Future<Output = ResultadoInfra<Option<(ContratoId, PredioId)>>> + Send;
    fn vincular(
        &mut self,
        predio: PredioId,
        proveedor: i16,
        cuenta: &str,
        titular: Option<&str>,
        usuario: UsuarioId,
    ) -> impl Future<Output = ResultadoInfra<ContratoId>> + Send;
    /// ¿Ya hay un recibo de ese contrato que se traslape con el periodo?
    fn periodo_ocupado(
        &mut self,
        contrato: ContratoId,
        inicio: NaiveDate,
        fin: NaiveDate,
    ) -> impl Future<Output = ResultadoInfra<bool>> + Send;
    fn registrar(&mut self, recibo: &NuevoRecibo) -> impl Future<Output = ResultadoInfra<ReciboServicioId>> + Send;
    fn lote_cargado(&mut self, sha256: &[u8; 32]) -> impl Future<Output = ResultadoInfra<bool>> + Send;
    fn crear_lote(
        &mut self,
        proveedor: i16,
        sha256: &[u8; 32],
        registros: i32,
        rechazados: i32,
        usuario: UsuarioId,
    ) -> impl Future<Output = ResultadoInfra<LoteId>> + Send;
    /// Llave del PDF de un recibo del predio.
    fn archivo(
        &mut self,
        predio: PredioId,
        recibo: ReciboServicioId,
    ) -> impl Future<Output = ResultadoInfra<Option<String>>> + Send;
}

#[cfg(test)]
mod pruebas {
    use super::*;

    const ENCABEZADO: &str =
        "cuenta,periodo_inicio,periodo_fin,fecha_emision,fecha_limite,consumo,importe,estado,pagado_en";

    fn d(s: &str) -> NaiveDate {
        NaiveDate::parse_from_str(s, "%Y-%m-%d").unwrap()
    }

    #[test]
    fn rf_42_lee_el_convenio_y_rechaza_por_fila() {
        let csv = format!(
            "\u{feff}{ENCABEZADO}\n\
             451200987731,2026-09-15,2026-11-15,2026-11-16,2026-11-30,412,689.50,pendiente,\n\
             \n\
             451200987731,2026-07-15,2026-09-15,2026-09-16,2026-09-30,,842.00,pagado,2026-09-20\n\
             451200987731,2026-07-15,2026-07-01,2026-09-16,2026-09-30,1,1.00,pendiente,\n\
             451200987731,2026-07-15,2026-09-15,2026-09-16,2026-09-30,1,1.00,pagado,\n\
             451200987731,x,2026-09-15\n"
        );
        let (filas, rechazos) = leer_convenio(&csv).unwrap();
        assert_eq!(filas.len(), 2);
        assert_eq!(filas[0].linea, 2);
        assert_eq!(filas[0].datos.importe.como_decimal().to_string(), "689.50");
        assert_eq!(filas[0].datos.periodo_fin, d("2026-11-16"));
        assert_eq!(filas[1].datos.consumo, None);
        assert_eq!(filas[1].datos.pagado_en, Some(d("2026-09-20")));
        assert_eq!(rechazos.iter().map(|r| r.linea).collect::<Vec<_>>(), vec![5, 6, 7]);
        assert!(rechazos[0].motivo.contains("periodo_fin"));
        assert!(rechazos[1].motivo.contains("pagado_en"));
        assert!(rechazos[2].motivo.contains("9 columnas"));
    }

    #[test]
    fn rf_42_encabezado_distinto_rechaza_el_archivo() {
        assert!(leer_convenio("cuenta,importe\n1,2").is_err());
        assert!(leer_convenio("").is_err());
    }

    #[test]
    fn rf_40_pendiente_vencido_se_muestra_vencido() {
        let hoy = d("2026-11-13");
        assert_eq!(
            EstadoRecibo::Pendiente.efectivo(d("2026-11-12"), hoy),
            EstadoRecibo::Vencido
        );
        assert_eq!(EstadoRecibo::Pendiente.efectivo(hoy, hoy), EstadoRecibo::Pendiente);
        assert_eq!(
            EstadoRecibo::Pagado.efectivo(d("2026-01-01"), hoy),
            EstadoRecibo::Pagado
        );
    }
}
