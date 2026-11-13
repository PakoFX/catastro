//! PDF de los documentos emitidos con Typst embebido (ERS §3: «Typst + qrcode»).
//! Plantillas, fuentes y logotipo van dentro del binario (`crates/api/plantillas/`).

use std::sync::LazyLock;

use anyhow::{Result, anyhow};
use qrcode::QrCode;
use qrcode::render::svg;
use typst::foundations::{Bytes, Dict, IntoValue, Value};
use typst_as_lib::TypstEngine;
use typst_layout::PagedDocument;

const FUENTES: [&[u8]; 3] = [
    include_bytes!("../../plantillas/fuentes/NotoSans-Regular.ttf"),
    include_bytes!("../../plantillas/fuentes/NotoSans-Bold.ttf"),
    include_bytes!("../../plantillas/fuentes/Patria_Regular.otf"),
];
const COMUN: &str = include_str!("../../plantillas/comun.typ");
const LOGO: &[u8] = include_bytes!("../../plantillas/logo.png");

static RECIBO: LazyLock<TypstEngine<typst_as_lib::TypstTemplateMainFile>> = LazyLock::new(|| {
    TypstEngine::builder()
        .main_file(include_str!("../../plantillas/recibo.typ"))
        .fonts(FUENTES)
        .with_static_source_file_resolver([("comun.typ", COMUN)])
        .with_static_file_resolver([("logo.png", LOGO)])
        .build()
});

/// Lo que imprime el recibo. Los montos ya vienen formateados (`$969.98`).
#[derive(Debug, Clone)]
pub struct DatosRecibo {
    pub folio: String,
    pub fecha: String,
    pub contribuyente: String,
    pub tramite: String,
    pub clave: String,
    pub ubicacion: String,
    pub conceptos: Vec<(String, String)>,
    pub total: String,
    pub metodo: String,
    pub openpay_id: String,
    pub autorizacion: String,
    pub orden: String,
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

pub fn recibo(d: &DatosRecibo) -> Result<Vec<u8>> {
    let mut entrada = Dict::new();
    let mut texto = |k: &str, v: &str| entrada.insert(k.into(), v.into_value());
    texto("folio", &d.folio);
    texto("fecha", &d.fecha);
    texto("contribuyente", &d.contribuyente);
    texto("tramite", &d.tramite);
    texto("clave", &d.clave);
    texto("ubicacion", &d.ubicacion);
    texto("total", &d.total);
    texto("metodo", &d.metodo);
    texto("openpay_id", &d.openpay_id);
    texto("autorizacion", &d.autorizacion);
    texto("orden", &d.orden);
    texto("url_verificacion", &d.url_verificacion);
    texto("kid", &d.kid);
    let conceptos: Vec<Value> = d
        .conceptos
        .iter()
        .map(|(desc, monto)| {
            let mut c = Dict::new();
            c.insert("descripcion".into(), desc.as_str().into_value());
            c.insert("monto".into(), monto.as_str().into_value());
            Value::Dict(c)
        })
        .collect();
    entrada.insert("conceptos".into(), conceptos.into_value());
    entrada.insert("qr".into(), qr_svg(&d.url_verificacion)?.into_value());

    let doc: PagedDocument = RECIBO
        .compile_with_input(entrada)
        .output
        .map_err(|e| anyhow!("typst: {e:?}"))?;
    typst_pdf::pdf(&doc, &Default::default()).map_err(|e| anyhow!("pdf: {e:?}"))
}

#[cfg(test)]
mod pruebas {
    use super::*;

    pub fn ejemplo() -> DatosRecibo {
        DatosRecibo {
            folio: "REC-2026-0000001".into(),
            fecha: "13 de noviembre de 2026, 3:30 a. m.".into(),
            contribuyente: "DEMO CIU".into(),
            tramite: "CAT-2026-000004 · Cédula catastral".into(),
            clave: "01 040 0001 01 001 001 00 00 8".into(),
            ubicacion: "Benito Juárez 100".into(),
            conceptos: vec![("Cédula catastral".into(), "$969.98".into())],
            total: "$969.98".into(),
            metodo: "Tarjeta".into(),
            openpay_id: "trbl6ulm6ehzispqqkaz".into(),
            autorizacion: "801585".into(),
            orden: "OP01a1d4…".into(),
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
}
