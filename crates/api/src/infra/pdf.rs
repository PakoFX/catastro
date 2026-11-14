//! PDF de los documentos emitidos con Typst embebido (ERS §3: «Typst + qrcode»).
//! Plantillas, fuentes y logotipo van dentro del binario (`crates/api/plantillas/`).

use std::sync::LazyLock;

use anyhow::{Result, anyhow};
use qrcode::QrCode;
use qrcode::render::svg;
use typst::foundations::{Bytes, Dict, IntoValue, Value};
use typst_as_lib::TypstEngine;
use typst_layout::PagedDocument;

const FUENTES: [&[u8]; 4] = [
    include_bytes!("../../plantillas/fuentes/NotoSans-Regular.ttf"),
    include_bytes!("../../plantillas/fuentes/NotoSans-Bold.ttf"),
    include_bytes!("../../plantillas/fuentes/NotoSansMono-Regular.ttf"),
    include_bytes!("../../plantillas/fuentes/Patria_Regular.otf"),
];
const COMUN: &str = include_str!("../../plantillas/comun.typ");
const LOGO: &[u8] = include_bytes!("../../plantillas/logo.png");

type Motor = TypstEngine<typst_as_lib::TypstTemplateMainFile>;

fn motor(principal: &'static str) -> Motor {
    TypstEngine::builder()
        .main_file(principal)
        .fonts(FUENTES)
        .with_static_source_file_resolver([("comun.typ", COMUN)])
        .with_static_file_resolver([("logo.png", LOGO)])
        .build()
}

static RECIBO: LazyLock<Motor> = LazyLock::new(|| motor(include_str!("../../plantillas/recibo.typ")));
static CEDULA: LazyLock<Motor> = LazyLock::new(|| motor(include_str!("../../plantillas/cedula.typ")));
static NO_ADEUDO: LazyLock<Motor> = LazyLock::new(|| motor(include_str!("../../plantillas/no_adeudo.typ")));
static ORDEN_PAGO: LazyLock<Motor> = LazyLock::new(|| motor(include_str!("../../plantillas/orden_pago.typ")));
static ESTADISTICAS: LazyLock<Motor> = LazyLock::new(|| motor(include_str!("../../plantillas/estadisticas.typ")));

/// Lo que imprime el recibo (docs/prototipo/DocRecibo.dc.html), ya en texto.
#[derive(Debug, Clone)]
pub struct Recibo {
    pub folio: String,
    pub ejercicio: String,
    /// `12/11/2026 10:42`, hora de Coatzacoalcos.
    pub fecha: String,
    pub tramite: String,
    pub total: String,
    pub estado: String,
    pub clave: String,
    pub contribuyente: String,
    pub curp: String,
    pub domicilio: String,
    /// (descripción, clave de tarifa, importe)
    pub conceptos: Vec<(String, String, String)>,
    pub con_letra: String,
    pub forma_pago: String,
    pub operacion: String,
    pub autorizacion: String,
    pub observaciones: String,
    pub url_verificacion: String,
    pub kid: String,
}

fn qr_svg(url: &str) -> Result<Bytes> {
    let svg = QrCode::new(url.as_bytes())?
        .render::<svg::Color>()
        .quiet_zone(false)
        .build();
    Ok(Bytes::new(svg.into_bytes()))
}

pub fn recibo(d: &Recibo) -> Result<Vec<u8>> {
    let mut entrada = Dict::new();
    for (k, v) in [
        ("folio", &d.folio),
        ("ejercicio", &d.ejercicio),
        ("fecha", &d.fecha),
        ("tramite", &d.tramite),
        ("total", &d.total),
        ("estado", &d.estado),
        ("clave", &d.clave),
        ("contribuyente", &d.contribuyente),
        ("curp", &d.curp),
        ("domicilio", &d.domicilio),
        ("con_letra", &d.con_letra),
        ("forma_pago", &d.forma_pago),
        ("operacion", &d.operacion),
        ("autorizacion", &d.autorizacion),
        ("observaciones", &d.observaciones),
        ("url_verificacion", &d.url_verificacion),
        ("kid", &d.kid),
    ] {
        entrada.insert(k.into(), v.as_str().into_value());
    }
    let conceptos: Vec<Value> = d
        .conceptos
        .iter()
        .map(|(desc, clave, importe)| {
            let mut c = Dict::new();
            c.insert("descripcion".into(), desc.as_str().into_value());
            c.insert("clave".into(), clave.as_str().into_value());
            c.insert("importe".into(), importe.as_str().into_value());
            Value::Dict(c)
        })
        .collect();
    entrada.insert("conceptos".into(), conceptos.into_value());
    entrada.insert("qr".into(), qr_svg(&d.url_verificacion)?.into_value());

    compilar(&RECIBO, entrada)
}

fn compilar(motor: &Motor, entrada: Dict) -> Result<Vec<u8>> {
    let doc: PagedDocument = motor
        .compile_with_input(entrada)
        .output
        .map_err(|e| anyhow!("typst: {e:?}"))?;
    typst_pdf::pdf(&doc, &Default::default()).map_err(|e| anyhow!("pdf: {e:?}"))
}

/// JSON (todo texto, listas y objetos) a valores de Typst.
fn valor(j: &serde_json::Value) -> Value {
    use serde_json::Value as J;
    match j {
        J::Null => Value::None,
        J::Bool(b) => b.into_value(),
        J::Number(n) => n.to_string().into_value(),
        J::String(s) => s.as_str().into_value(),
        J::Array(a) => a.iter().map(valor).collect::<Vec<_>>().into_value(),
        J::Object(o) => Value::Dict(o.iter().map(|(k, v)| (k.as_str().into(), valor(v))).collect()),
    }
}

/// Cédula (`cedula.typ`) o constancia (`no_adeudo.typ`) desde sus datos de formato;
/// el QR sale de `url_verificacion`.
fn emitido(motor: &Motor, datos: &serde_json::Value) -> Result<Vec<u8>> {
    let Value::Dict(mut entrada) = valor(datos) else {
        return Err(anyhow!("los datos del documento no son un objeto"));
    };
    let url = datos["url_verificacion"].as_str().unwrap_or_default();
    entrada.insert("qr".into(), qr_svg(url)?.into_value());
    compilar(motor, entrada)
}

pub fn cedula(datos: &serde_json::Value) -> Result<Vec<u8>> {
    emitido(&CEDULA, datos)
}

pub fn no_adeudo(datos: &serde_json::Value) -> Result<Vec<u8>> {
    emitido(&NO_ADEUDO, datos)
}

/// Orden de pago (`orden_pago.typ`): todo texto; el QR lleva a `url_pago`.
pub fn orden_pago(datos: &serde_json::Value) -> Result<Vec<u8>> {
    let Value::Dict(mut entrada) = valor(datos) else {
        return Err(anyhow!("los datos de la orden no son un objeto"));
    };
    entrada.insert(
        "qr".into(),
        qr_svg(datos["url_pago"].as_str().unwrap_or_default())?.into_value(),
    );
    compilar(&ORDEN_PAGO, entrada)
}

/// Reporte de servicios por colonia (`estadisticas.typ`); todo texto.
pub fn estadisticas(datos: &serde_json::Value) -> Result<Vec<u8>> {
    let Value::Dict(entrada) = valor(datos) else {
        return Err(anyhow!("los datos del reporte no son un objeto"));
    };
    compilar(&ESTADISTICAS, entrada)
}

#[cfg(test)]
mod pruebas {
    use super::*;

    pub fn ejemplo() -> Recibo {
        Recibo {
            folio: "REC-2026-0000001".into(),
            ejercicio: "2026".into(),
            fecha: "13/11/2026 03:30".into(),
            tramite: "CAT-2026-000004".into(),
            total: "$969.98".into(),
            estado: "Pagado".into(),
            clave: "0104000101001001000008".into(),
            contribuyente: "Ana Pérez García".into(),
            curp: "PEGA900101MVZRRN09".into(),
            domicilio: "Benito Juárez 100, Coatzacoalcos, Ver.".into(),
            conceptos: vec![(
                "Expedición de cédula catastral".into(),
                "TAR-CED-2026".into(),
                "$969.98".into(),
            )],
            con_letra: "NOVECIENTOS SESENTA Y NUEVE PESOS 98/100 M.N.".into(),
            forma_pago: "04/28 · Tarjeta bancaria".into(),
            operacion: "trbl6ulm6ehzispqqkaz".into(),
            autorizacion: "801585".into(),
            observaciones: "Ampara el trámite CAT-2026-000004 (Cédula catastral).".into(),
            url_verificacion: "http://localhost:5173/v/01a1d405-582f-7a5c-aa4b-0cc1dec0070d".into(),
            kid: "dev-2026-01".into(),
        }
    }

    #[test]
    fn genera_un_pdf() {
        let pdf = recibo(&ejemplo()).unwrap();
        assert!(pdf.starts_with(b"%PDF-"));
        if let Ok(ruta) = std::env::var("GUARDAR_PDF") {
            std::fs::write(ruta, &pdf).unwrap();
        }
    }

    fn comunes() -> serde_json::Value {
        serde_json::json!({
            "ejercicio": "2026", "fecha": "12/11/2026", "vigente_hasta": "10/02/2027",
            "lugar_fecha": "Coatzacoalcos, Ver., 12 de noviembre de 2026", "tramite": "CAT-2026-000131",
            "titular": "Ana Pérez García", "curp": "PEGA900101MVZRRN09",
            "domicilio": "Hidalgo 214, Col. Centro, C.P. 96400, Coatzacoalcos, Ver.",
            "superficie": "200.00 m²", "tipo_registro": "Privado", "kid": "dev-2026-01",
            "url_verificacion": "http://localhost:5173/v/01a1d405-582f-7a5c-aa4b-0cc1dec0070d",
        })
    }

    fn con(mut base: serde_json::Value, extra: serde_json::Value) -> serde_json::Value {
        if let (Some(b), serde_json::Value::Object(e)) = (base.as_object_mut(), extra) {
            b.extend(e);
        }
        base
    }

    fn guardar(nombre: &str, pdf: &[u8]) {
        if let Ok(dir) = std::env::var("GUARDAR_PDF_DIR") {
            std::fs::write(std::path::Path::new(&dir).join(nombre), pdf).unwrap();
        }
    }

    #[test]
    fn genera_cedula_y_constancia() {
        let cedula = con(
            comunes(),
            serde_json::json!({
                "folio": "CED-2026-000123",
                "clave": [["Z.CAT","01"],["MPIO","040"],["LOC","0001"],["REG","01"],["MANZ","001"],["LOTE","001"],["NIV","00"],["DEPTO","00"],["D.V.","7"]],
                "motivo": "Actualización de la información catastral, a instancia del propietario",
                "apellido_paterno": "PÉREZ", "apellido_materno": "GARCÍA", "nombres": "ANA", "destino": "Habitacional",
                "calle": "Hidalgo 214", "colonia": "Centro", "codigo_postal": "96400",
                "tipo_predio": "Urbano", "tipo_suelo": "No aplica (urbano)", "tipo_avaluo": "Catastral",
                "coeficientes": "Frente 1.00 · Profundidad 1.00",
                "construcciones": [{"tipo": "Habitacional media (HMB)", "estado": "B", "terminacion": "C", "anio": "2008", "area": "75.00 m²"}],
                "valor_terreno": "$300,000.00", "valor_construcciones": "$112,500.00", "valor_total": "$412,500.00",
                "fundamento": "Ley de Catastro del Estado de Veracruz, Arts. 5 fracc. XXVII, 6 inciso q y 24. Valor determinado desde el 12/11/2026.",
            }),
        );
        let pdf = super::cedula(&cedula).unwrap();
        assert!(pdf.starts_with(b"%PDF-"));
        guardar("cedula.pdf", &pdf);
        let constancia = con(
            comunes(),
            serde_json::json!({
                "folio": "NAD-2026-000088", "clave": "0104000101001001000007", "recibo": "REC-2026-0000459",
                "vigente_hasta": "11/01/2027",
                "hace_constar": "Que, de acuerdo con el padrón de contribuyentes del impuesto predial, el predio descrito no presenta adeudos del impuesto predial ni de derechos municipales al día 12 de noviembre de 2026.",
                "periodos": [{"ejercicio": "2025", "bimestres": "1 a 6", "importe": "$1,950.00", "pagado": "$1,950.00", "saldo": "$0.00"}],
            }),
        );
        let pdf = super::no_adeudo(&constancia).unwrap();
        assert!(pdf.starts_with(b"%PDF-"));
        guardar("no_adeudo.pdf", &pdf);
    }

    #[test]
    fn genera_orden_de_pago() {
        let pdf = super::orden_pago(&serde_json::json!({
            "folio": "OP-2026-000123", "ejercicio": "2026", "linea": "0401 2026 0000 0123",
            "emision": "12/11/2026", "limite": "15/11/2026 10:42", "tramite": "CAT-2026-000123",
            "concepto": "Expedición de cédula catastral", "contribuyente": "Ana Pérez García",
            "curp": "PEGA900101MVZRRN09", "clave": "0104000101001001000007", "total": "$969.98",
            "paynet": "Genera la referencia en la página de pago", "clabe": "000000000000000001",
            "url_pago": "http://localhost:5173/mis-tramites/CAT-2026-000123/pago",
        }))
        .unwrap();
        assert!(pdf.starts_with(b"%PDF-"));
        guardar("orden_pago.pdf", &pdf);
    }

    #[test]
    fn genera_reporte_de_estadisticas() {
        let servicios: Vec<String> = catastro_core::estadisticas::Servicio::TODOS
            .iter()
            .map(|s| s.nombre().into())
            .collect();
        let datos = serde_json::json!({
            "fecha": "13/11/2026 10:00", "ejercicio": "2026", "filtro": "Zona: todas · Uso: todos",
            "predios": "5000", "calles_bajo": "12", "umbral": "5", "total_servicios": "9",
            "servicios": servicios, "total": vec!["87.0"; 9],
            "colonias": vec![serde_json::json!({"colonia": "Centro", "predios": "300", "porcentajes": vec!["98.0"; 9]}); 40],
            "calles": vec![serde_json::json!({"calle": "Calle Aldama", "colonia": "Petrolera", "servicios": "4"}); 10],
        });
        // Como en la API: en un hilo con la pila de `spawn_blocking` (2 MiB).
        let pdf = std::thread::Builder::new()
            .stack_size(2 << 20)
            .spawn(move || super::estadisticas(&datos))
            .unwrap()
            .join()
            .unwrap()
            .unwrap();
        assert!(pdf.starts_with(b"%PDF-"));
        guardar("estadisticas.pdf", &pdf);
    }
}
