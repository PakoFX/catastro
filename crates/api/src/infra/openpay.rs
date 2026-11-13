//! Openpay SOLO en sandbox (RF-PAG-02..05) y un doble en memoria.
//!
//! - Autenticación: HTTP Basic con la llave privada como usuario y contraseña vacía.
//! - `order_id` viaja en cada cargo: Openpay responde 409/1006 si se repite (idempotencia).
//! - La tarjeta llega como `source_id` (token de Openpay.js): el servidor nunca ve el número.
//! - El importe viaja como número JSON con dos decimales tal cual sale de `Dinero`; jamás `f64`.
//! - Se registran solo identificadores (`openpay_id`, `order_id`, `request_id`), nunca
//!   el nombre ni el correo del cliente.

use std::collections::HashMap;
use std::sync::Mutex;
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::Duration;

use catastro_core::Dinero;
use catastro_core::pagos::{CargoPasarela, EstadoCargo, MetodoCargo, SolicitudCargo};
use catastro_core::puertos::{ErrorInfra, PasarelaPago, ResultadoInfra};
use chrono::{DateTime, Utc};
use reqwest::Url;
use serde::{Deserialize, Serialize};
use serde_json::value::RawValue;

/// Único host aceptado. Producción (`api.openpay.mx`) se rechaza al construir.
pub const HOST_SANDBOX: &str = "sandbox-api.openpay.mx";

/// Rechazo de Openpay con su cuerpo de error (`http_code`, `error_code`, `category`…).
/// Viaja dentro de `ErrorInfra`; quien necesite distinguirlo usa [`ErrorOpenpay::de`].
#[derive(Debug, Clone, PartialEq, Eq, thiserror::Error)]
#[error("openpay {http_code}/{error_code} ({categoria}): {descripcion}")]
pub struct ErrorOpenpay {
    pub http_code: u16,
    /// Código crudo de Openpay (1001 petición inválida, 1005 no existe, 1006 orden
    /// repetida, 3001 tarjeta declinada…). Se guarda sin traducir.
    pub error_code: i32,
    /// `request`, `internal` o `gateway`.
    pub categoria: String,
    pub descripcion: String,
    pub request_id: Option<String>,
}

impl ErrorOpenpay {
    pub fn de(e: &ErrorInfra) -> Option<&ErrorOpenpay> {
        e.0.downcast_ref()
    }

    /// El banco o el antifraude declinó la tarjeta (categoría `gateway`, 3xxx). Es una
    /// respuesta de negocio para el ciudadano, no una caída del proveedor.
    pub fn es_rechazo(&self) -> bool {
        self.categoria == "gateway"
    }

    /// El `order_id` ya se cobró antes (1006): reintentar no duplica el cargo.
    pub fn es_orden_repetida(&self) -> bool {
        self.error_code == 1006
    }
}

#[derive(Debug, thiserror::Error)]
#[error("openpay: {0}")]
struct ErrorAdaptador(String);

fn falla(m: impl Into<String>) -> ErrorInfra {
    ErrorInfra::de(ErrorAdaptador(m.into()))
}

pub struct Openpay {
    http: reqwest::Client,
    /// `{base}/v1/{merchant_id}`
    raiz: String,
    llave_privada: String,
}

impl Openpay {
    /// `base` acepta `https://sandbox-api.openpay.mx` con o sin `/v1`. Cualquier otro
    /// host (o `http`) se rechaza: el proyecto solo cobra en sandbox.
    pub fn nuevo(base: &str, merchant_id: &str, llave_privada: String) -> ResultadoInfra<Self> {
        let raiz = normalizar_base(base)?;
        let url: Url = raiz.parse().map_err(ErrorInfra::de)?;
        if url.scheme() != "https" || url.host_str() != Some(HOST_SANDBOX) {
            return Err(falla(format!("solo se permite el sandbox ({HOST_SANDBOX})")));
        }
        Self::armar(&raiz, merchant_id, llave_privada)
    }

    /// `OPENPAY_BASE_URL`, `OPENPAY_MERCHANT_ID`, `OPENPAY_PRIVATE_KEY`.
    pub fn desde_entorno() -> ResultadoInfra<Self> {
        let v = |n: &str| std::env::var(n).map_err(|_| falla(format!("falta {n}")));
        Self::nuevo(
            &v("OPENPAY_BASE_URL")?,
            &v("OPENPAY_MERCHANT_ID")?,
            v("OPENPAY_PRIVATE_KEY")?,
        )
    }

    /// Servidor local de prueba: se salta la regla del sandbox. Solo en pruebas.
    #[cfg(test)]
    fn local(base: &str, merchant_id: &str, llave_privada: &str) -> Self {
        #[allow(clippy::unwrap_used)]
        Self::armar(&normalizar_base(base).unwrap(), merchant_id, llave_privada.into()).unwrap()
    }

    fn armar(raiz: &str, merchant_id: &str, llave_privada: String) -> ResultadoInfra<Self> {
        if !es_identificador(merchant_id) {
            return Err(falla("OPENPAY_MERCHANT_ID inválido"));
        }
        let http = reqwest::Client::builder()
            .timeout(Duration::from_secs(20))
            .build()
            .map_err(ErrorInfra::de)?;
        Ok(Self {
            http,
            raiz: format!("{raiz}/v1/{merchant_id}"),
            llave_privada,
        })
    }

    async fn ejecutar(&self, req: reqwest::RequestBuilder) -> ResultadoInfra<CargoPasarela> {
        let r = req
            .basic_auth(&self.llave_privada, Some(""))
            .send()
            .await
            .map_err(ErrorInfra::de)?;
        let estado = r.status().as_u16();
        let cuerpo = r.text().await.map_err(ErrorInfra::de)?;
        let resultado = interpretar(estado, &cuerpo);
        match &resultado {
            Ok(c) => tracing::info!(openpay_id = %c.openpay_id, estado = %c.estado, "openpay respondió"),
            Err(e) => match ErrorOpenpay::de(e) {
                Some(o) => tracing::warn!(
                    http_code = o.http_code,
                    error_code = o.error_code,
                    request_id = o.request_id.as_deref().unwrap_or(""),
                    "openpay rechazó la petición"
                ),
                None => tracing::error!(error = %e, "respuesta de openpay ilegible"),
            },
        }
        resultado
    }
}

impl PasarelaPago for Openpay {
    #[tracing::instrument(skip_all, fields(order_id = %solicitud.order_id, metodo = %solicitud.metodo.metodo()))]
    async fn crear_cargo(&self, solicitud: &SolicitudCargo) -> ResultadoInfra<CargoPasarela> {
        let cuerpo = cuerpo_cargo(solicitud)?;
        self.ejecutar(
            self.http
                .post(format!("{}/charges", self.raiz))
                .header("content-type", "application/json")
                .body(cuerpo),
        )
        .await
    }

    #[tracing::instrument(skip(self))]
    async fn consultar_cargo(&self, openpay_id: &str) -> ResultadoInfra<CargoPasarela> {
        // Va en la ruta: nada de `/`, `?` ni `..` que cambie el recurso consultado.
        if !es_identificador(openpay_id) {
            return Err(falla("openpay_id inválido"));
        }
        self.ejecutar(self.http.get(format!("{}/charges/{openpay_id}", self.raiz)))
            .await
    }
}

/// Quita `/` y `/v1` finales: el `.env` puede traer `https://sandbox-api.openpay.mx/v1/`.
fn normalizar_base(base: &str) -> ResultadoInfra<String> {
    let b = base.trim().trim_end_matches('/');
    let b = b.strip_suffix("/v1").unwrap_or(b);
    if b.is_empty() {
        return Err(falla("OPENPAY_BASE_URL vacío"));
    }
    Ok(b.to_owned())
}

fn es_identificador(s: &str) -> bool {
    !s.is_empty() && s.len() <= 64 && s.bytes().all(|b| b.is_ascii_alphanumeric())
}

// ---------------------------------------------------------------------
// Petición
// ---------------------------------------------------------------------

#[derive(Serialize)]
struct CuerpoCargo<'a> {
    method: &'static str,
    /// Número JSON exacto (`350.00`), escrito desde el `Decimal` de `Dinero`.
    amount: Box<RawValue>,
    currency: &'static str,
    description: &'a str,
    order_id: &'a str,
    customer: ClienteOpenpay<'a>,
    #[serde(skip_serializing_if = "Option::is_none")]
    source_id: Option<&'a str>,
    #[serde(skip_serializing_if = "Option::is_none")]
    device_session_id: Option<&'a str>,
    #[serde(skip_serializing_if = "Option::is_none")]
    use_3d_secure: Option<bool>,
    #[serde(skip_serializing_if = "Option::is_none")]
    redirect_url: Option<&'a str>,
    #[serde(skip_serializing_if = "Option::is_none")]
    due_date: Option<String>,
}

#[derive(Serialize)]
struct ClienteOpenpay<'a> {
    name: &'a str,
    email: &'a str,
}

/// Cuerpo JSON de `POST /charges`.
fn cuerpo_cargo(s: &SolicitudCargo) -> ResultadoInfra<String> {
    let amount = RawValue::from_string(format!("{:.2}", s.monto.como_decimal())).map_err(ErrorInfra::de)?;
    let mut c = CuerpoCargo {
        method: s.metodo.metodo().as_str(),
        amount,
        currency: "MXN",
        description: &s.descripcion,
        order_id: &s.order_id,
        customer: ClienteOpenpay {
            name: &s.cliente.nombre,
            email: s.cliente.correo.as_str(),
        },
        source_id: None,
        device_session_id: None,
        use_3d_secure: None,
        redirect_url: None,
        due_date: None,
    };
    match &s.metodo {
        // RF-PAG-02: siempre con 3D Secure; Openpay responde `charge_pending` y la URL.
        MetodoCargo::Tarjeta {
            source_id,
            device_session_id,
            url_retorno,
        } => {
            c.source_id = Some(source_id);
            c.device_session_id = Some(device_session_id);
            c.use_3d_secure = Some(true);
            c.redirect_url = Some(url_retorno);
        }
        MetodoCargo::Spei => {}
        MetodoCargo::Tienda { fecha_limite } => c.due_date = Some(fecha_openpay(*fecha_limite)),
    }
    serde_json::to_string(&c).map_err(ErrorInfra::de)
}

/// Openpay interpreta `due_date` sin zona en hora de la Ciudad de México
/// (responde `-06:00`). Desde 2022 no hay horario de verano: UTC−6 fijo.
fn fecha_openpay(f: DateTime<Utc>) -> String {
    (f - chrono::Duration::hours(6)).format("%Y-%m-%dT%H:%M:%S").to_string()
}

// ---------------------------------------------------------------------
// Respuesta
// ---------------------------------------------------------------------

#[derive(Deserialize)]
struct CargoOpenpay {
    id: String,
    status: String,
    amount: Box<RawValue>,
    #[serde(default)]
    authorization: Option<String>,
    #[serde(default)]
    error_code: Option<i32>,
    #[serde(default)]
    payment_method: Option<MetodoOpenpay>,
}

#[derive(Deserialize)]
struct MetodoOpenpay {
    #[serde(rename = "type")]
    tipo: String,
    #[serde(default)]
    url: Option<String>,
    #[serde(default)]
    clabe: Option<String>,
    #[serde(default)]
    reference: Option<String>,
    #[serde(default)]
    barcode_url: Option<String>,
}

#[derive(Deserialize)]
struct CuerpoError {
    http_code: Option<u16>,
    error_code: i32,
    #[serde(default)]
    category: String,
    #[serde(default)]
    description: String,
    #[serde(default)]
    request_id: Option<String>,
}

/// Traduce estado HTTP + cuerpo a un cargo o a un [`ErrorOpenpay`].
fn interpretar(estado: u16, cuerpo: &str) -> ResultadoInfra<CargoPasarela> {
    if !(200..300).contains(&estado) {
        return Err(match serde_json::from_str::<CuerpoError>(cuerpo) {
            Ok(e) => ErrorInfra::de(ErrorOpenpay {
                http_code: e.http_code.unwrap_or(estado),
                error_code: e.error_code,
                categoria: e.category,
                descripcion: e.description,
                request_id: e.request_id,
            }),
            Err(_) => falla(format!("HTTP {estado} sin cuerpo de error reconocible")),
        });
    }
    let c: CargoOpenpay = serde_json::from_str(cuerpo).map_err(ErrorInfra::de)?;
    let estado: EstadoCargo = c
        .status
        .parse()
        .map_err(|_| falla(format!("estado de cargo desconocido: {}", c.status)))?;
    let monto: Dinero = c
        .amount
        .get()
        .parse()
        .map_err(|_| falla(format!("importe ilegible: {}", c.amount.get())))?;
    let pm = c.payment_method;
    let de = |tipo: &str| pm.as_ref().filter(|m| m.tipo == tipo);
    Ok(CargoPasarela {
        openpay_id: c.id,
        estado,
        monto,
        referencia: de("bank_transfer")
            .and_then(|m| m.clabe.clone())
            .or_else(|| de("store").and_then(|m| m.reference.clone())),
        url_comprobante: de("store").and_then(|m| m.barcode_url.clone()),
        url_3ds: de("redirect").and_then(|m| m.url.clone()),
        // Con 3D Secure llega `""` hasta que el banco autoriza.
        autorizacion: c.authorization.filter(|a| !a.is_empty()),
        error_code: c.error_code,
    })
}

// ---------------------------------------------------------------------
// Doble en memoria
// ---------------------------------------------------------------------

/// Doble para pruebas y para local sin llaves. Imita lo observable de Openpay:
/// tarjeta → `charge_pending` con URL de 3DS, SPEI/tienda → `in_progress` con
/// referencia, `order_id` repetido → 409/1006 y, si se pide, tarjetas declinadas (3001).
#[derive(Default)]
pub struct PasarelaFalsa {
    cargos: Mutex<HashMap<String, (String, CargoPasarela)>>,
    contador: AtomicU64,
    pub declinar_tarjetas: bool,
}

impl PasarelaFalsa {
    /// Simula lo que confirmaría la re-consulta tras un webhook (3DS aprobado, SPEI recibido…).
    pub fn fijar_estado(&self, openpay_id: &str, estado: EstadoCargo) -> bool {
        let mut cargos = self.cargos.lock().unwrap_or_else(|e| e.into_inner());
        match cargos.get_mut(openpay_id) {
            Some((_, c)) => {
                c.estado = estado;
                if estado == EstadoCargo::Completed {
                    c.autorizacion = Some("801585".into());
                }
                true
            }
            None => false,
        }
    }

    /// Pone un cargo tal cual (con el `openpay_id` que se quiera) para pruebas de conciliación.
    pub fn sembrar(&self, order_id: &str, cargo: CargoPasarela) {
        let mut cargos = self.cargos.lock().unwrap_or_else(|e| e.into_inner());
        cargos.insert(cargo.openpay_id.clone(), (order_id.to_owned(), cargo));
    }

    fn error(http_code: u16, error_code: i32, categoria: &str, descripcion: &str) -> ErrorInfra {
        ErrorInfra::de(ErrorOpenpay {
            http_code,
            error_code,
            categoria: categoria.into(),
            descripcion: descripcion.into(),
            request_id: None,
        })
    }
}

impl PasarelaPago for PasarelaFalsa {
    async fn crear_cargo(&self, s: &SolicitudCargo) -> ResultadoInfra<CargoPasarela> {
        if matches!(s.metodo, MetodoCargo::Tarjeta { .. }) && self.declinar_tarjetas {
            return Err(Self::error(402, 3001, "gateway", "The card was declined by the bank"));
        }
        let mut cargos = self.cargos.lock().unwrap_or_else(|e| e.into_inner());
        if cargos.values().any(|(orden, _)| *orden == s.order_id) {
            return Err(Self::error(
                409,
                1006,
                "request",
                "The order_id has already been processed",
            ));
        }
        let n = self.contador.fetch_add(1, Ordering::Relaxed) + 1;
        // Único entre corridas: las pruebas comparten la base y `openpay_id` es UNIQUE.
        let openpay_id = format!("trfalso{}", uuid::Uuid::now_v7().simple());
        let mut c = CargoPasarela {
            openpay_id: openpay_id.clone(),
            estado: EstadoCargo::InProgress,
            monto: s.monto,
            referencia: None,
            url_comprobante: None,
            url_3ds: None,
            autorizacion: None,
            error_code: None,
        };
        match &s.metodo {
            MetodoCargo::Tarjeta { .. } => {
                c.estado = EstadoCargo::ChargePending;
                c.url_3ds = Some(format!("https://{HOST_SANDBOX}/falso/{openpay_id}/redirect"));
            }
            MetodoCargo::Spei => c.referencia = Some(format!("{n:018}")),
            MetodoCargo::Tienda { .. } => {
                let referencia = format!("1010{n:012}");
                c.url_comprobante = Some(format!("https://{HOST_SANDBOX}/barcode/{referencia}"));
                c.referencia = Some(referencia);
            }
        }
        cargos.insert(openpay_id, (s.order_id.clone(), c.clone()));
        Ok(c)
    }

    async fn consultar_cargo(&self, openpay_id: &str) -> ResultadoInfra<CargoPasarela> {
        let cargos = self.cargos.lock().unwrap_or_else(|e| e.into_inner());
        cargos
            .get(openpay_id)
            .map(|(_, c)| c.clone())
            .ok_or_else(|| Self::error(404, 1005, "request", "The requested resource doesn't exist"))
    }
}

#[cfg(test)]
mod pruebas {
    #![allow(clippy::unwrap_used)]
    use super::*;
    use axum::Json;
    use axum::extract::Path;
    use axum::http::{HeaderMap, StatusCode};
    use axum::response::IntoResponse;
    use axum::routing::{get, post};
    use catastro_core::Correo;
    use catastro_core::pagos::ClienteCargo;
    use chrono::TimeZone;
    use serde_json::Value;

    macro_rules! fixture {
        ($nombre:literal) => {
            include_str!(concat!(
                env!("CARGO_MANIFEST_DIR"),
                "/../../tests/fixtures/openpay/",
                $nombre
            ))
        };
    }

    fn pesos(texto: &str) -> Dinero {
        texto.parse().unwrap()
    }

    fn solicitud(metodo: MetodoCargo) -> SolicitudCargo {
        SolicitudCargo {
            order_id: "OP-0001".into(),
            monto: pesos("350"),
            descripcion: "Cédula catastral".into(),
            metodo,
            cliente: ClienteCargo {
                nombre: "Ana Prueba".into(),
                correo: Correo::nuevo("ana@example.com").unwrap(),
            },
        }
    }

    fn tarjeta() -> MetodoCargo {
        MetodoCargo::Tarjeta {
            source_id: "kioyrvlyhdujdjatjwmt".into(),
            device_session_id: "kR1MiQhz2otdIuUlQkbEyitIqVMiI16f".into(),
            url_retorno: "http://localhost:5173/pagos/retorno".into(),
        }
    }

    #[test]
    fn rf_pag_02_cuerpo_de_tarjeta_con_3ds_y_sin_datos_de_tarjeta() {
        let texto = cuerpo_cargo(&solicitud(tarjeta())).unwrap();
        assert!(
            texto.contains(r#""amount":350.00"#),
            "importe exacto, no flotante: {texto}"
        );
        let c: Value = serde_json::from_str(&texto).unwrap();
        assert_eq!(c["method"], "card");
        assert_eq!(c["source_id"], "kioyrvlyhdujdjatjwmt");
        assert_eq!(c["device_session_id"], "kR1MiQhz2otdIuUlQkbEyitIqVMiI16f");
        assert_eq!(c["use_3d_secure"], true);
        assert_eq!(c["redirect_url"], "http://localhost:5173/pagos/retorno");
        assert_eq!(c["order_id"], "OP-0001");
        assert_eq!(c["currency"], "MXN");
        assert_eq!(c["customer"]["name"], "Ana Prueba");
        assert_eq!(c["customer"]["email"], "ana@example.com");
        assert!(c.get("due_date").is_none());
        assert!(c.get("card").is_none() && !texto.contains("card_number"));
    }

    #[test]
    fn rf_pag_03_cuerpo_spei_y_tienda() {
        let spei: Value = serde_json::from_str(&cuerpo_cargo(&solicitud(MetodoCargo::Spei)).unwrap()).unwrap();
        assert_eq!(spei["method"], "bank_account");
        for campo in [
            "source_id",
            "device_session_id",
            "use_3d_secure",
            "redirect_url",
            "due_date",
        ] {
            assert!(spei.get(campo).is_none(), "{campo} no va en SPEI");
        }

        // 21 nov 05:59:59 UTC = 20 nov 23:59:59 en Coatzacoalcos.
        let fecha_limite = Utc.with_ymd_and_hms(2026, 11, 21, 5, 59, 59).unwrap();
        let mut s = solicitud(MetodoCargo::Tienda { fecha_limite });
        s.monto = pesos("120.5");
        let texto = cuerpo_cargo(&s).unwrap();
        assert!(texto.contains(r#""amount":120.50"#), "{texto}");
        let tienda: Value = serde_json::from_str(&texto).unwrap();
        assert_eq!(tienda["method"], "store");
        assert_eq!(tienda["due_date"], "2026-11-20T23:59:59");
    }

    #[test]
    fn interpreta_cargos_grabados_del_sandbox() {
        let spei = interpretar(200, fixture!("cargo_spei.json")).unwrap();
        assert_eq!(spei.openpay_id, "trexeehgngdwetuwusdt");
        assert_eq!(spei.estado, EstadoCargo::InProgress);
        assert_eq!(spei.monto, pesos("350"));
        assert_eq!(spei.referencia.as_deref(), Some("000000000000000001"));
        assert_eq!(
            (spei.url_3ds, spei.autorizacion, spei.url_comprobante),
            (None, None, None)
        );

        let tienda = interpretar(200, fixture!("cargo_tienda.json")).unwrap();
        assert_eq!(tienda.estado, EstadoCargo::InProgress);
        assert_eq!(tienda.monto, pesos("120.50"));
        assert_eq!(tienda.referencia.as_deref(), Some("1010103118486783"));
        assert!(tienda.url_comprobante.unwrap().contains("/barcode/1010103118486783"));

        let tds = interpretar(200, fixture!("cargo_tarjeta_3ds.json")).unwrap();
        assert_eq!(tds.estado, EstadoCargo::ChargePending);
        assert!(tds.url_3ds.unwrap().ends_with("/charges/trejsrl7scqqlxjyqtrv/redirect"));
        assert_eq!(tds.autorizacion, None, "`authorization: \"\"` no es una autorización");
        assert_eq!(tds.referencia, None);

        // La re-consulta devuelve `350.0`: mismo importe que `350.00`.
        let consulta = interpretar(200, fixture!("consulta_tarjeta_3ds.json")).unwrap();
        assert_eq!(consulta.monto, tds.monto);

        let pagado = interpretar(200, fixture!("cargo_tarjeta_completado.json")).unwrap();
        assert_eq!(pagado.estado, EstadoCargo::Completed);
        assert_eq!(pagado.autorizacion.as_deref(), Some("801585"));
        assert_eq!(pagado.monto, pesos("350"), "no confunde `fee.amount`");
    }

    #[test]
    fn interpreta_cargo_fallido_con_codigo_crudo() {
        let fallido = fixture!("consulta_tarjeta_3ds.json")
            .replace(r#""status":"charge_pending""#, r#""status":"failed","error_code":3004"#);
        let c = interpretar(200, &fallido).unwrap();
        assert_eq!(c.estado, EstadoCargo::Failed);
        assert_eq!(c.error_code, Some(3004));
    }

    #[test]
    fn interpreta_errores_de_openpay() {
        let err = |estado, cuerpo| interpretar(estado, cuerpo).unwrap_err();

        let e = err(402, fixture!("error_tarjeta_rechazada.json"));
        let o = ErrorOpenpay::de(&e).unwrap();
        assert_eq!((o.http_code, o.error_code), (402, 3001));
        assert!(o.es_rechazo() && !o.es_orden_repetida());
        assert_eq!(o.request_id.as_deref(), Some("b6872a6b-cb14-40a4-aaab-5b3a475a0942"));

        let e = err(409, fixture!("error_orden_repetida.json"));
        let o = ErrorOpenpay::de(&e).unwrap();
        assert!(o.es_orden_repetida() && !o.es_rechazo());

        let e = err(404, fixture!("error_no_existe.json"));
        assert_eq!(ErrorOpenpay::de(&e).unwrap().error_code, 1005);

        let e = err(502, "<html>Bad Gateway</html>");
        assert!(
            ErrorOpenpay::de(&e).is_none(),
            "una página HTML es falla técnica, no error de Openpay"
        );

        let raro = fixture!("cargo_spei.json").replace("in_progress", "en_el_limbo");
        assert!(interpretar(200, &raro).is_err(), "estado desconocido no se adivina");
    }

    #[test]
    fn solo_sandbox() {
        for base in [
            "https://sandbox-api.openpay.mx",
            "https://sandbox-api.openpay.mx/",
            "https://sandbox-api.openpay.mx/v1/",
        ] {
            let o = Openpay::nuevo(base, "mzdtln0bmtms6o3kck8f", "sk".into()).unwrap();
            assert_eq!(o.raiz, "https://sandbox-api.openpay.mx/v1/mzdtln0bmtms6o3kck8f");
        }
        for base in [
            "https://api.openpay.mx",
            "http://sandbox-api.openpay.mx",
            "https://sandbox-api.openpay.mx.evil.com",
            "https://api.openpay.co",
            "",
        ] {
            assert!(Openpay::nuevo(base, "m1", "sk".into()).is_err(), "{base}");
        }
        assert!(Openpay::nuevo("https://sandbox-api.openpay.mx", "m/../x", "sk".into()).is_err());
    }

    #[tokio::test]
    async fn habla_con_openpay_con_basic_auth_y_rutas_correctas() {
        // Basic base64("sk_prueba:")
        const AUTH: &str = "Basic c2tfcHJ1ZWJhOg==";
        let app = axum::Router::new()
            .route(
                "/v1/m1/charges",
                post(|h: HeaderMap, Json(c): Json<Value>| async move {
                    if h["authorization"] != AUTH {
                        return (StatusCode::UNAUTHORIZED, fixture!("error_no_existe.json")).into_response();
                    }
                    match c["method"].as_str() {
                        Some("bank_account") => (StatusCode::OK, fixture!("cargo_spei.json")).into_response(),
                        _ => (StatusCode::PAYMENT_REQUIRED, fixture!("error_tarjeta_rechazada.json")).into_response(),
                    }
                }),
            )
            .route(
                "/v1/m1/charges/{id}",
                get(|Path(id): Path<String>| async move {
                    if id == "trejsrl7scqqlxjyqtrv" {
                        (StatusCode::OK, fixture!("consulta_tarjeta_3ds.json"))
                    } else {
                        (StatusCode::NOT_FOUND, fixture!("error_no_existe.json"))
                    }
                }),
            );
        let escucha = tokio::net::TcpListener::bind("127.0.0.1:0").await.unwrap();
        let url = format!("http://{}/v1/", escucha.local_addr().unwrap());
        tokio::spawn(async move { axum::serve(escucha, app).await });

        let op = Openpay::local(&url, "m1", "sk_prueba");
        let spei = op.crear_cargo(&solicitud(MetodoCargo::Spei)).await.unwrap();
        assert_eq!(spei.estado, EstadoCargo::InProgress);
        let e = op.crear_cargo(&solicitud(tarjeta())).await.unwrap_err();
        assert!(ErrorOpenpay::de(&e).unwrap().es_rechazo());
        let c = op.consultar_cargo("trejsrl7scqqlxjyqtrv").await.unwrap();
        assert_eq!(c.estado, EstadoCargo::ChargePending);
        let e = op.consultar_cargo("tr0").await.unwrap_err();
        assert_eq!(ErrorOpenpay::de(&e).unwrap().http_code, 404);
        assert!(op.consultar_cargo("../otro").await.is_err());

        let mal = Openpay::local(&url, "m1", "sk_otra");
        let e = mal.crear_cargo(&solicitud(MetodoCargo::Spei)).await.unwrap_err();
        assert_eq!(
            ErrorOpenpay::de(&e).unwrap().http_code,
            404,
            "usa el http_code del cuerpo"
        );
    }

    #[tokio::test]
    async fn la_pasarela_falsa_imita_a_openpay() {
        let p = PasarelaFalsa::default();
        let t = p.crear_cargo(&solicitud(tarjeta())).await.unwrap();
        assert_eq!(t.estado, EstadoCargo::ChargePending);
        assert!(t.url_3ds.is_some());
        let repetida = p.crear_cargo(&solicitud(MetodoCargo::Spei)).await.unwrap_err();
        assert!(ErrorOpenpay::de(&repetida).unwrap().es_orden_repetida());

        assert!(p.fijar_estado(&t.openpay_id, EstadoCargo::Completed));
        let c = p.consultar_cargo(&t.openpay_id).await.unwrap();
        assert_eq!(c.estado, EstadoCargo::Completed);
        assert!(c.autorizacion.is_some());
        assert!(p.consultar_cargo("trnoexiste").await.is_err());

        let declina = PasarelaFalsa {
            declinar_tarjetas: true,
            ..Default::default()
        };
        let e = declina.crear_cargo(&solicitud(tarjeta())).await.unwrap_err();
        assert!(ErrorOpenpay::de(&e).unwrap().es_rechazo());
    }
}

/// Contrato contra el sandbox real de Openpay. Usa las variables `OPENPAY_*` del `.env`:
/// `cargo test -p catastro-api contrato_openpay -- --ignored`
#[cfg(test)]
mod contrato {
    #![allow(clippy::unwrap_used, clippy::expect_used)]
    use super::*;
    use catastro_core::Correo;
    use catastro_core::pagos::ClienteCargo;

    fn openpay() -> Openpay {
        // Sin `.env` (CI, worktree) valen las variables ya exportadas.
        dotenvy::from_filename(concat!(env!("CARGO_MANIFEST_DIR"), "/../../.env")).ok();
        Openpay::desde_entorno().expect("variables OPENPAY_* en .env")
    }

    fn solicitud(metodo: MetodoCargo, monto: &str) -> SolicitudCargo {
        SolicitudCargo {
            // Único por corrida: Openpay rechaza un order_id repetido (1006).
            order_id: format!("CTR-{}", uuid::Uuid::now_v7().simple()),
            monto: monto.parse().unwrap(),
            descripcion: "Prueba de contrato del Catastro".into(),
            metodo,
            cliente: ClienteCargo {
                nombre: "Ana Prueba".into(),
                correo: Correo::nuevo("ana.prueba@example.com").unwrap(),
            },
        }
    }

    /// Tokeniza en el servidor con la llave PÚBLICA, como lo haría Openpay.js en el
    /// navegador. Solo existe aquí: en la app la tarjeta nunca toca la API.
    async fn token_de_prueba(numero: &str) -> String {
        let base = normalizar_base(&std::env::var("OPENPAY_BASE_URL").unwrap()).unwrap();
        let merchant = std::env::var("OPENPAY_MERCHANT_ID").unwrap();
        let publica = std::env::var("OPENPAY_PUBLIC_KEY").unwrap();
        let r: serde_json::Value = reqwest::Client::new()
            .post(format!("{base}/v1/{merchant}/tokens"))
            .basic_auth(publica, Some(""))
            .json(&serde_json::json!({
                "card_number": numero,
                "holder_name": "Ana Prueba",
                "expiration_year": "30",
                "expiration_month": "12",
                "cvv2": "110",
            }))
            .send()
            .await
            .unwrap()
            .json()
            .await
            .unwrap();
        r["id"].as_str().expect("token de Openpay").to_owned()
    }

    #[tokio::test]
    #[ignore]
    async fn contrato_openpay_spei() {
        let op = openpay();
        let s = solicitud(MetodoCargo::Spei, "350.00");
        let c = op.crear_cargo(&s).await.unwrap();
        assert_eq!(c.estado, EstadoCargo::InProgress);
        assert_eq!(c.monto, s.monto);
        assert_eq!(c.referencia.as_ref().map(String::len), Some(18), "CLABE de 18 dígitos");
        assert_eq!(op.consultar_cargo(&c.openpay_id).await.unwrap(), c);

        let e = op.crear_cargo(&s).await.unwrap_err();
        assert!(ErrorOpenpay::de(&e).unwrap().es_orden_repetida(), "{e}");
    }

    #[tokio::test]
    #[ignore]
    async fn contrato_openpay_tienda() {
        let op = openpay();
        let fecha_limite = Utc::now() + chrono::Duration::days(3);
        let s = solicitud(MetodoCargo::Tienda { fecha_limite }, "120.50");
        let c = op.crear_cargo(&s).await.unwrap();
        assert_eq!(c.estado, EstadoCargo::InProgress);
        assert_eq!(c.monto, s.monto);
        assert!(c.referencia.is_some() && c.url_comprobante.is_some());
        assert_eq!(op.consultar_cargo(&c.openpay_id).await.unwrap(), c);
    }

    #[tokio::test]
    #[ignore]
    async fn contrato_openpay_tarjeta() {
        let op = openpay();
        let tarjeta = |source_id| MetodoCargo::Tarjeta {
            source_id,
            device_session_id: "kR1MiQhz2otdIuUlQkbEyitIqVMiI16f".into(),
            url_retorno: "http://localhost:5173/pagos/retorno".into(),
        };
        let s = solicitud(tarjeta(token_de_prueba("4111111111111111").await), "350.00");
        let c = op.crear_cargo(&s).await.unwrap();
        assert_eq!(c.estado, EstadoCargo::ChargePending, "3D Secure");
        assert!(c.url_3ds.as_deref().is_some_and(|u| u.starts_with("https://")));
        let consulta = op.consultar_cargo(&c.openpay_id).await.unwrap();
        assert_eq!((consulta.estado, consulta.monto), (c.estado, c.monto));

        // Tarjeta de prueba que el banco declina.
        let s = solicitud(tarjeta(token_de_prueba("4000000000000002").await), "350.00");
        let e = op.crear_cargo(&s).await.unwrap_err();
        let o = ErrorOpenpay::de(&e).expect("error de Openpay");
        assert!(o.es_rechazo(), "{o}");
    }
}

/// La pasarela que usan las rutas: Openpay sandbox si hay llaves; si no, el doble
/// (pruebas y local sin llaves).
#[derive(Clone)]
pub enum Pasarela {
    Openpay(std::sync::Arc<Openpay>),
    Falsa(std::sync::Arc<PasarelaFalsa>),
}

impl Pasarela {
    pub fn desde_entorno() -> Self {
        match Openpay::desde_entorno() {
            Ok(o) => Pasarela::Openpay(std::sync::Arc::new(o)),
            Err(_) => Pasarela::Falsa(std::sync::Arc::default()),
        }
    }
}

impl PasarelaPago for Pasarela {
    async fn crear_cargo(&self, s: &SolicitudCargo) -> ResultadoInfra<CargoPasarela> {
        match self {
            Pasarela::Openpay(o) => o.crear_cargo(s).await,
            Pasarela::Falsa(f) => f.crear_cargo(s).await,
        }
    }

    async fn consultar_cargo(&self, openpay_id: &str) -> ResultadoInfra<CargoPasarela> {
        match self {
            Pasarela::Openpay(o) => o.consultar_cargo(openpay_id).await,
            Pasarela::Falsa(f) => f.consultar_cargo(openpay_id).await,
        }
    }
}
