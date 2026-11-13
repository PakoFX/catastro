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

static RECIBO: LazyLock<TypstEngine<typst_as_lib::TypstTemplateMainFile>> = LazyLock::new(|| {
    TypstEngine::builder()
        .main_file(include_str!("../../plantillas/recibo.typ"))
        .fonts(FUENTES)
        .with_static_source_file_resolver([("comun.typ", COMUN)])
        .with_static_file_resolver([("logo.png", LOGO)])
        .build()
});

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

    let doc: PagedDocument = RECIBO
        .compile_with_input(entrada)
        .output
        .map_err(|e| anyhow!("typst: {e:?}"))?;
    typst_pdf::pdf(&doc, &Default::default()).map_err(|e| anyhow!("pdf: {e:?}"))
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
}
