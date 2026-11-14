//! Plantilla institucional de los correos (identidad SND: guinda #9B2247,
//! dorado #A57F2C). Tablas y estilos en línea: es lo único que respetan
//! Gmail, Outlook y Apple Mail. El logo va como imagen en línea `cid:logo`
//! (lo adjunta el adaptador de Resend). Nunca lleva CURP, RFC ni datos del predio.

use catastro_core::Correo;
use catastro_core::puertos::MensajeCorreo;
use catastro_core::tramites::{EstadoTramite, TipoTramite};

pub const LOGO_CID: &str = "logo";
pub const LOGO_PNG: &[u8] = include_bytes!("../assets/logo-correo.png");

const LEYENDA: &str = "PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL";

pub struct Plantilla<'a> {
    pub asunto: &'a str,
    pub titulo: &'a str,
    pub parrafos: &'a [&'a str],
    /// Texto y URL del botón principal.
    pub boton: Option<(&'a str, &'a str)>,
    /// Línea chica al final del cuerpo (vigencia, "si no fuiste tú…").
    pub nota: &'a str,
}

fn esc(s: &str) -> String {
    s.replace('&', "&amp;")
        .replace('<', "&lt;")
        .replace('>', "&gt;")
        .replace('"', "&quot;")
        .replace('\'', "&#39;")
}

impl Plantilla<'_> {
    pub fn mensaje(&self, para: Correo) -> MensajeCorreo {
        MensajeCorreo {
            para,
            asunto: self.asunto.to_owned(),
            html: self.html(),
            texto: self.texto(),
        }
    }

    pub fn html(&self) -> String {
        let parrafos: String = self
            .parrafos
            .iter()
            .map(|p| {
                format!(
                    r#"<p style="margin:0 0 16px;font-size:16px;line-height:24px;color:#161a1d">{}</p>"#,
                    esc(p)
                )
            })
            .collect();
        let boton = self.boton.map_or(String::new(), |(texto, url)| {
            let (texto, url) = (esc(texto), esc(url));
            format!(
                r#"<table role="presentation" cellpadding="0" cellspacing="0" style="margin:8px 0 24px"><tr>
<td style="background:#9B2247;border-radius:6px"><a href="{url}" style="display:inline-block;padding:14px 28px;font-family:Arial,Helvetica,sans-serif;font-size:16px;font-weight:bold;color:#ffffff;text-decoration:none">{texto}</a></td>
</tr></table>
<p style="margin:0 0 16px;font-size:13px;line-height:20px;color:#545454">Si el botón no funciona, copia este enlace en tu navegador:<br><a href="{url}" style="color:#9B2247;word-break:break-all">{url}</a></p>"#
            )
        });
        format!(
            r#"<!doctype html>
<html lang="es"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta name="color-scheme" content="light"><title>{asunto}</title></head>
<body style="margin:0;padding:0;background:#f6f2ea">
<div style="display:none;max-height:0;overflow:hidden">{preencabezado}</div>
<table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#f6f2ea"><tr><td align="center" style="padding:24px 12px">
<table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:600px;background:#ffffff;border-radius:8px;overflow:hidden;font-family:Arial,Helvetica,sans-serif">
<tr><td style="background:#9B2247;border-bottom:4px solid #A57F2C;padding:20px 24px">
<img src="cid:{LOGO_CID}" width="240" alt="H. Ayuntamiento de Coatzacoalcos" style="display:block;width:240px;max-width:100%;height:auto;border:0">
</td></tr>
<tr><td style="padding:32px 32px 8px">
<p style="margin:0 0 4px;font-size:12px;letter-spacing:1px;text-transform:uppercase;color:#A57F2C;font-weight:bold">Catastro Municipal</p>
<h1 style="margin:0 0 20px;font-family:Georgia,'Times New Roman',serif;font-size:24px;line-height:30px;color:#611232;font-weight:normal">{titulo}</h1>
{parrafos}{boton}
<p style="margin:0 0 24px;font-size:13px;line-height:20px;color:#545454">{nota}</p>
</td></tr>
<tr><td style="padding:16px 32px;background:#f3e4e9;font-size:12px;line-height:18px;color:#611232">
H. Ayuntamiento de Coatzacoalcos · Dirección de Catastro<br>
Este correo se envió automáticamente; no respondas a él.
</td></tr>
<tr><td style="padding:10px 32px;background:#611232;font-size:11px;letter-spacing:.5px;color:#ffffff;text-align:center;font-weight:bold">{LEYENDA}</td></tr>
</table>
</td></tr></table>
</body></html>"#,
            asunto = esc(self.asunto),
            preencabezado = esc(self.parrafos.first().copied().unwrap_or_default()),
            titulo = esc(self.titulo),
            nota = esc(self.nota),
        )
    }

    pub fn texto(&self) -> String {
        let mut t = format!("{}\n\n", self.titulo);
        for p in self.parrafos {
            t.push_str(p);
            t.push_str("\n\n");
        }
        if let Some((texto, url)) = self.boton {
            t.push_str(&format!("{texto}: {url}\n\n"));
        }
        t.push_str(&format!(
            "{}\n\n--\nH. Ayuntamiento de Coatzacoalcos · Dirección de Catastro\n{LEYENDA}\n",
            self.nota
        ));
        t
    }
}

/// RF-CTA-04: enlace de verificación (24 h).
pub fn verificacion(para: Correo, enlace: &str) -> MensajeCorreo {
    Plantilla {
        asunto: "Verifica tu correo · Catastro de Coatzacoalcos",
        titulo: "Confirma tu correo",
        parrafos: &[
            "Recibimos tu registro en el Catastro Municipal de Coatzacoalcos.",
            "Para activar tu cuenta confirma que este correo es tuyo:",
        ],
        boton: Some(("Verificar mi correo", enlace)),
        nota: "El enlace vence en 24 horas y sirve una sola vez. Si no creaste esta cuenta, ignora este correo.",
    }
    .mensaje(para)
}

/// RF-CTA-07: enlace para restablecer la contraseña (30 min).
pub fn recuperacion(para: Correo, enlace: &str) -> MensajeCorreo {
    Plantilla {
        asunto: "Restablece tu contraseña · Catastro de Coatzacoalcos",
        titulo: "Restablece tu contraseña",
        parrafos: &[
            "Alguien pidió restablecer la contraseña de tu cuenta del Catastro Municipal.",
            "Si fuiste tú, elige una contraseña nueva:",
        ],
        boton: Some(("Elegir contraseña nueva", enlace)),
        nota: "El enlace vence en 30 minutos y sirve una sola vez. Si no lo pediste, ignora este correo: tu contraseña no cambia.",
    }
    .mensaje(para)
}

/// Invitación a una cuenta del personal: elige su contraseña con el mismo flujo de restablecer.
pub fn invitacion(para: Correo, rol: &str, enlace: &str) -> MensajeCorreo {
    let parrafo = format!("La Dirección de Catastro te dio de alta en el sistema con el rol de {rol}.");
    Plantilla {
        asunto: "Tu cuenta del Catastro de Coatzacoalcos",
        titulo: "Activa tu cuenta",
        parrafos: &[&parrafo, "Elige tu contraseña para entrar. Después activarás el segundo factor (TOTP)."],
        boton: Some(("Elegir contraseña", enlace)),
        nota: "El enlace vence en 72 horas y sirve una sola vez. Si vence, usa «¿Olvidaste tu contraseña?» en la página de ingreso.",
    }
    .mensaje(para)
}

fn nombre_tramite(t: TipoTramite) -> &'static str {
    match t {
        TipoTramite::Cedula => "cédula catastral",
        TipoTramite::NoAdeudo => "constancia de no adeudo",
        TipoTramite::Alta => "alta de predio",
        TipoTramite::CambioPropietario => "cambio de propietario",
        TipoTramite::Fusion => "fusión de predios",
        TipoTramite::Subdivision => "subdivisión de predio",
        TipoTramite::Baja => "baja de predio",
        TipoTramite::CambioZona => "cambio de zona",
    }
}

/// Aviso al solicitante: su trámite cambió de estado. Solo folio y tipo; el detalle
/// (motivos, montos, predio) se ve dentro del sistema. `None` si el estado no se avisa.
pub fn aviso_tramite(
    para: Correo,
    folio: &str,
    tipo: TipoTramite,
    estado: EstadoTramite,
    enlace: &str,
) -> Option<MensajeCorreo> {
    use EstadoTramite as E;
    let documento = matches!(tipo, TipoTramite::Cedula | TipoTramite::NoAdeudo);
    let (asunto, titulo, detalle): (&str, &str, &str) = match estado {
        E::Recibido => (
            "Recibimos tu trámite",
            "Recibimos tu trámite",
            "Te avisaremos por este medio cada vez que cambie de estado.",
        ),
        E::Observaciones => (
            "Tu trámite tiene observaciones",
            "Tu trámite tiene observaciones",
            "Ventanilla revisó tu solicitud y hay algo que corregir. Entra para ver qué falta y corrígelo antes de que venza el plazo.",
        ),
        E::PorPagar => (
            "Tu orden de pago está lista",
            "Ya puedes pagar",
            "Ventanilla aprobó tu expediente. Paga en línea con tarjeta, transferencia SPEI o en tienda.",
        ),
        E::Emitido if documento => (
            "Tu documento está listo",
            "Tu documento está listo",
            "Tu trámite fue autorizado y firmado. Ya puedes descargar el documento.",
        ),
        E::Emitido => (
            "Tu trámite fue autorizado",
            "Tu trámite fue autorizado",
            "La Dirección de Catastro autorizó tu trámite y el padrón ya está actualizado.",
        ),
        E::Rechazado => (
            "Tu trámite fue rechazado",
            "Tu trámite fue rechazado",
            "Entra para ver el motivo. Si corresponde, puedes iniciar una solicitud nueva.",
        ),
        E::Vencido => (
            "Tu trámite venció",
            "Tu trámite venció",
            "El plazo terminó sin que el trámite se completara. Puedes iniciar uno nuevo cuando quieras.",
        ),
        E::Cancelado => (
            "Tu trámite fue cancelado",
            "Tu trámite fue cancelado",
            "Entra para ver el detalle.",
        ),
        _ => return None,
    };
    let asunto = format!("{asunto} · {folio}");
    let intro = format!("Tu solicitud de {} con folio {folio}:", nombre_tramite(tipo));
    Some(
        Plantilla {
            asunto: &asunto,
            titulo,
            parrafos: &[&intro, detalle],
            boton: Some(("Ver mi trámite", enlace)),
            nota: "Recibes este aviso porque iniciaste el trámite en el Catastro Municipal de Coatzacoalcos.",
        }
        .mensaje(para),
    )
}

#[cfg(test)]
mod pruebas {
    #![allow(clippy::unwrap_used)]
    use super::*;

    #[test]
    fn escapa_y_trae_todo() {
        let m = verificacion(Correo::nuevo("ana@correo.mx").unwrap(), "https://x.mx/v?token=a&b=<c>");
        assert!(m.html.contains("cid:logo"));
        assert!(
            m.html.contains("https://x.mx/v?token=a&amp;b=&lt;c&gt;"),
            "la URL va escapada"
        );
        assert!(!m.html.contains("<c>"));
        assert!(m.html.contains(LEYENDA) && m.texto.contains(LEYENDA));
        assert!(
            m.texto.contains("https://x.mx/v?token=a&b=<c>"),
            "el texto plano va sin escapar"
        );
    }

    #[test]
    fn avisos_por_estado() {
        let c = || Correo::nuevo("ana@correo.mx").unwrap();
        let m = aviso_tramite(
            c(),
            "CAT-2026-000001",
            TipoTramite::Cedula,
            EstadoTramite::Emitido,
            "https://x.mx/t",
        )
        .unwrap();
        assert!(m.asunto.contains("CAT-2026-000001") && m.texto.contains("descargar"));
        let alta = aviso_tramite(c(), "F", TipoTramite::Alta, EstadoTramite::Emitido, "u").unwrap();
        assert!(alta.texto.contains("padrón"));
        assert!(aviso_tramite(c(), "F", TipoTramite::Alta, EstadoTramite::EnRevision, "u").is_none());
    }

    /// `cargo test -p catastro-api muestra_de_correo -- --ignored`: deja una vista
    /// previa en target/correo-muestra.html (con el logo incrustado).
    #[test]
    #[ignore]
    fn muestra_de_correo() {
        let m = recuperacion(
            Correo::nuevo("ana@correo.mx").unwrap(),
            "http://localhost:5173/restablecer?token=abc",
        );
        let datos: String = {
            use base64::Engine;
            base64::engine::general_purpose::STANDARD.encode(LOGO_PNG)
        };
        let html = m.html.replace("cid:logo", &format!("data:image/png;base64,{datos}"));
        std::fs::write(
            concat!(env!("CARGO_MANIFEST_DIR"), "/../../target/correo-muestra.html"),
            html,
        )
        .unwrap();
    }
}
