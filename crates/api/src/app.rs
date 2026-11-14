//! Router, capas y documentación OpenAPI.

use std::sync::Arc;
use std::time::Duration;

use axum::Router;
use axum::http::{HeaderName, Method, Request, StatusCode, header};
use axum::middleware::from_fn_with_state;
use sqlx::PgPool;
use tower_http::cors::CorsLayer;
use tower_http::limit::RequestBodyLimitLayer;
use tower_http::request_id::{MakeRequestId, PropagateRequestIdLayer, RequestId, SetRequestIdLayer};
use tower_http::timeout::TimeoutLayer;
use tower_http::trace::TraceLayer;
use utoipa::OpenApi;
use utoipa_axum::router::OpenApiRouter;
use utoipa_swagger_ui::SwaggerUi;

use crate::auditoria::{Auditor, auditar};
use crate::config::{Config, CredencialesWebhook};
use crate::dominio;
use crate::infra::totp::Totp;

#[derive(Clone)]
pub struct AppState {
    pub pool: PgPool,
    /// Rol `catastro_publico`: solo el verificador del QR (sin sesión).
    pub pool_publico: PgPool,
    /// Base de los enlaces en correos.
    pub url_publica: String,
    /// Cifrado de secretos TOTP.
    pub totp: Totp,
    /// Basic Auth del webhook de Openpay; `None` = el webhook rechaza todo.
    pub webhook_openpay: Option<CredencialesWebhook>,
    /// Documentos subidos (R2 o memoria).
    pub archivos: crate::infra::archivos::Archivos,
    /// Openpay sandbox o el doble.
    pub pasarela: crate::infra::openpay::Pasarela,
}

#[derive(OpenApi)]
#[openapi(
    info(
        title = "API del Catastro Municipal de Coatzacoalcos",
        description = "Prototipo académico con datos ficticios. Errores en `application/problem+json` (RFC 9457).",
        license(name = "Uso académico")
    ),
    tags(
        (name = "salud", description = "Estado del servicio"),
        (name = "cuentas", description = "Registro, verificación y sesiones (RF-CTA)"),
        (name = "pagos", description = "Webhook de Openpay y su bandeja (RF-PAG-05)"),
        (name = "trabajos", description = "Administración de la cola de trabajos en segundo plano"),
        (name = "administracion", description = "Usuarios, roles, tarifas, catálogos, bitácora y panel (RF-ADM)"),
        (name = "predios", description = "Mis predios, ficha, búsqueda y vinculación (RF-VIN, RF-MAP-04)"),
        (name = "mapa", description = "Teselas de predios con RLS, geometrías y colonias (RF-MAP)"),
        (name = "tramites", description = "Solicitud, seguimiento y bandeja de trámites (RF-TRA)"),
        (name = "ordenes", description = "Alta en línea y editor cartográfico: órdenes de trabajo, trazo y autorización (RF-EDI, RF-MOV)"),
        (name = "estadisticas", description = "Cobertura de servicios por colonia y calle, CSV y PDF (RF-EST)"),
        (name = "recibos", description = "Recibos de luz, agua y predial por vivienda y archivos de convenio (RF-40..42)"),
        (name = "verificador", description = "Verificación pública del QR de documentos firmados (RF-43, RF-45)")
    ),
    modifiers(&Seguridad)
)]
struct ApiDoc;

/// Esquemas de autenticación que no salen de los handlers.
struct Seguridad;

impl utoipa::Modify for Seguridad {
    fn modify(&self, api: &mut utoipa::openapi::OpenApi) {
        use utoipa::openapi::security::{Http, HttpAuthScheme, SecurityScheme};
        api.components
            .get_or_insert_with(Default::default)
            .add_security_scheme("basic_openpay", SecurityScheme::Http(Http::new(HttpAuthScheme::Basic)));
    }
}

const X_REQUEST_ID: HeaderName = HeaderName::from_static("x-request-id");

/// Rutas documentadas, sin estado: sirve para el router y para exportar la especificación.
fn rutas() -> OpenApiRouter<AppState> {
    OpenApiRouter::with_openapi(ApiDoc::openapi()).nest(
        "/api/v1",
        dominio::salud::router()
            .merge(dominio::cuentas::router())
            .merge(dominio::estadisticas::router())
            .merge(dominio::ordenes::router())
            .merge(dominio::pagos::router())
            .merge(dominio::trabajos::router())
            .merge(dominio::administracion::router())
            .merge(dominio::predios::router())
            .merge(dominio::recibos::router())
            .merge(dominio::tramites::router())
            .merge(dominio::verificador::router()),
    )
}

pub fn openapi() -> utoipa::openapi::OpenApi {
    rutas().split_for_parts().1
}

/// Monta el registro de solicitudes. `route_layer`: solo rutas existentes, con `MatchedPath`.
pub fn con_auditoria<S: Clone + Send + Sync + 'static>(router: Router<S>, auditor: Arc<Auditor>) -> Router<S> {
    router.route_layer(from_fn_with_state(auditor, auditar))
}

pub fn construir(estado: AppState, auditor: Arc<Auditor>, config: &Config) -> Router {
    let (router, api) = rutas().split_for_parts();
    let router = con_auditoria(router, auditor)
        .with_state(estado)
        .merge(SwaggerUi::new("/api/v1/docs").url("/api/v1/openapi.json", api));

    let cors = CorsLayer::new()
        .allow_origin(config.origenes_cors.clone())
        .allow_credentials(true)
        .allow_methods([Method::GET, Method::POST, Method::PUT, Method::PATCH, Method::DELETE])
        .allow_headers([
            header::CONTENT_TYPE,
            X_REQUEST_ID,
            HeaderName::from_static("idempotency-key"),
        ])
        .expose_headers([X_REQUEST_ID]);

    // Orden: la última capa envuelve a todas; el request-id se fija primero.
    router
        .layer(PropagateRequestIdLayer::new(X_REQUEST_ID))
        .layer(cors)
        // 15 MiB por archivo + el sobre del multipart.
        .layer(RequestBodyLimitLayer::new(16 * 1024 * 1024))
        .layer(axum::extract::DefaultBodyLimit::disable())
        .layer(TimeoutLayer::with_status_code(
            StatusCode::REQUEST_TIMEOUT,
            Duration::from_secs(30),
        ))
        .layer(TraceLayer::new_for_http())
        .layer(SetRequestIdLayer::new(X_REQUEST_ID, IdV7))
}

/// Request-id en UUID v7.
#[derive(Clone, Copy)]
struct IdV7;

impl MakeRequestId for IdV7 {
    fn make_request_id<B>(&mut self, _: &Request<B>) -> Option<RequestId> {
        uuid::Uuid::now_v7().to_string().parse().ok().map(RequestId::new)
    }
}
