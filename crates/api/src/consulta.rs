//! Query string tipado con errores en `problem+json` (el `Query` de Axum
//! responde texto plano). Un parámetro mal formado es un 422 con `campos`.

use std::collections::BTreeMap;

use axum::extract::{FromRequestParts, Query};
use axum::http::request::Parts;
use serde::de::DeserializeOwned;

use crate::error::AppError;

pub struct Consulta<T>(pub T);

impl<T: DeserializeOwned, S: Send + Sync> FromRequestParts<S> for Consulta<T> {
    type Rejection = AppError;

    async fn from_request_parts(parts: &mut Parts, _: &S) -> Result<Self, AppError> {
        Query::<T>::try_from_uri(&parts.uri)
            .map(|Query(t)| Consulta(t))
            .map_err(|e| AppError::Validacion(BTreeMap::from([("consulta".to_owned(), e.body_text())])))
    }
}
