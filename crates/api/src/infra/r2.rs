//! Archivos en Cloudflare R2 por la API S3 (ADR-0001). Solo se firman URLs
//! (SigV4 con rusty-s3); la transferencia va por HTTP normal. El bucket es
//! privado: todo acceso es con URL firmada de vida corta.

use std::time::Duration;

use catastro_core::puertos::{Almacenamiento, ErrorInfra, ResultadoInfra};
use reqwest::Url;
use rusty_s3::actions::{DeleteObject, GetObject, PutObject};
use rusty_s3::{Bucket, Credentials, S3Action, UrlStyle};

#[derive(Debug, thiserror::Error)]
#[error("r2: {0}")]
struct ErrorR2(String);

#[derive(Clone)]
pub struct R2 {
    bucket: Bucket,
    credenciales: Credentials,
    http: reqwest::Client,
}

impl R2 {
    pub fn nuevo(cuenta: &str, llave: &str, secreto: &str, bucket: &str) -> Result<Self, ErrorInfra> {
        let endpoint: Url = format!("https://{cuenta}.r2.cloudflarestorage.com")
            .parse()
            .map_err(ErrorInfra::de)?;
        Self::con_endpoint(endpoint, llave, secreto, bucket)
    }

    pub fn con_endpoint(endpoint: Url, llave: &str, secreto: &str, bucket: &str) -> Result<Self, ErrorInfra> {
        Ok(R2 {
            bucket: Bucket::new(endpoint, UrlStyle::Path, bucket.to_owned(), "auto").map_err(ErrorInfra::de)?,
            credenciales: Credentials::new(llave, secreto),
            http: reqwest::Client::builder()
                .timeout(Duration::from_secs(30))
                .build()
                .map_err(ErrorInfra::de)?,
        })
    }

    /// `R2_ACCOUNT_ID`, `R2_ACCESS_KEY_ID`, `R2_SECRET_ACCESS_KEY`, `R2_BUCKET`.
    pub fn desde_entorno() -> Result<Self, ErrorInfra> {
        let v = |n: &str| std::env::var(n).map_err(|_| ErrorInfra::de(ErrorR2(format!("falta {n}"))));
        Self::nuevo(
            &v("R2_ACCOUNT_ID")?,
            &v("R2_ACCESS_KEY_ID")?,
            &v("R2_SECRET_ACCESS_KEY")?,
            &v("R2_BUCKET")?,
        )
    }

    /// Borrado (solo pruebas y limpieza: en el negocio nada se borra).
    pub async fn borrar(&self, llave: &str) -> ResultadoInfra<()> {
        let url = DeleteObject::new(&self.bucket, Some(&self.credenciales), llave).sign(Duration::from_secs(60));
        self.ejecutar(self.http.delete(url)).await
    }

    /// Descarga el objeto (los documentos se sirven a través de la API, con RLS).
    pub async fn leer(&self, llave: &str) -> ResultadoInfra<Vec<u8>> {
        let url = GetObject::new(&self.bucket, Some(&self.credenciales), llave).sign(Duration::from_secs(60));
        let r = self.http.get(url).send().await.map_err(ErrorInfra::de)?;
        if !r.status().is_success() {
            return Err(ErrorInfra::de(ErrorR2(format!("estado {}", r.status()))));
        }
        Ok(r.bytes().await.map_err(ErrorInfra::de)?.to_vec())
    }

    async fn ejecutar(&self, req: reqwest::RequestBuilder) -> ResultadoInfra<()> {
        let r = req.send().await.map_err(ErrorInfra::de)?;
        if r.status().is_success() {
            Ok(())
        } else {
            Err(ErrorInfra::de(ErrorR2(format!("estado {}", r.status()))))
        }
    }
}

impl Almacenamiento for R2 {
    /// El `content-type` va firmado: el navegador debe subir exactamente ese tipo.
    async fn url_subida(&self, llave: &str, mime: &str, vigencia: Duration) -> ResultadoInfra<String> {
        let mut put = PutObject::new(&self.bucket, Some(&self.credenciales), llave);
        put.headers_mut().insert("content-type", mime.to_owned());
        Ok(put.sign(vigencia).to_string())
    }

    async fn url_descarga(&self, llave: &str, vigencia: Duration) -> ResultadoInfra<String> {
        Ok(GetObject::new(&self.bucket, Some(&self.credenciales), llave)
            .sign(vigencia)
            .to_string())
    }

    async fn guardar(&self, llave: &str, mime: &str, datos: Vec<u8>) -> ResultadoInfra<()> {
        let mut put = PutObject::new(&self.bucket, Some(&self.credenciales), llave);
        put.headers_mut().insert("content-type", mime.to_owned());
        let url = put.sign(Duration::from_secs(60));
        self.ejecutar(self.http.put(url).header("content-type", mime).body(datos))
            .await
    }
}

#[cfg(test)]
mod pruebas {
    #![allow(clippy::unwrap_used, clippy::expect_used)]
    use super::*;

    fn r2() -> R2 {
        R2::con_endpoint(
            "https://cuenta.r2.cloudflarestorage.com".parse().unwrap(),
            "llave",
            "secreto",
            "bucket",
        )
        .unwrap()
    }

    #[tokio::test]
    async fn firma_urls_privadas_con_vencimiento() {
        let u = r2()
            .url_descarga("tramites/1/doc.pdf", Duration::from_secs(300))
            .await
            .unwrap();
        assert!(u.starts_with("https://cuenta.r2.cloudflarestorage.com/bucket/tramites/1/doc.pdf?"));
        assert!(u.contains("X-Amz-Expires=300") && u.contains("X-Amz-Signature="));
        let s = r2()
            .url_subida("a.pdf", "application/pdf", Duration::from_secs(60))
            .await
            .unwrap();
        assert!(s.contains("content-type"), "el tipo va en los encabezados firmados");
    }

    /// Contrato contra el bucket real del `.env` (sube, baja, compara y borra):
    /// `cargo test -p catastro-api contrato_r2 -- --ignored`
    #[tokio::test]
    #[ignore]
    async fn contrato_r2() {
        dotenvy::from_filename(concat!(env!("CARGO_MANIFEST_DIR"), "/../../.env")).expect(".env legible");
        let r2 = R2::desde_entorno().unwrap();
        let llave = format!("pruebas/contrato-{}.txt", uuid::Uuid::now_v7());
        let datos = b"PROTOTIPO ACADEMICO CON DATOS FICTICIOS".to_vec();

        r2.guardar(&llave, "text/plain", datos.clone()).await.unwrap();
        let url = r2.url_descarga(&llave, Duration::from_secs(60)).await.unwrap();
        let bajado = reqwest::get(&url)
            .await
            .unwrap()
            .error_for_status()
            .unwrap()
            .bytes()
            .await
            .unwrap();
        assert_eq!(bajado.as_ref(), datos.as_slice());

        // Sin firma, el bucket privado no entrega nada.
        let sin_firma = url.split('?').next().unwrap();
        assert!(!reqwest::get(sin_firma).await.unwrap().status().is_success());

        r2.borrar(&llave).await.unwrap();
        assert_eq!(
            reqwest::get(&url).await.unwrap().status(),
            reqwest::StatusCode::NOT_FOUND
        );
    }
}
