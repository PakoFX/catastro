//! Registro de solicitudes con patrón observer.
//!
//! Sujeto: `Auditor`. El middleware `auditar` arma un `EventoSolicitud` por
//! cada request y se lo notifica; cada `Observador` suscrito decide qué hacer
//! (escribir a la BD, registrar en tracing, métricas…). Agregar un destino
//! nuevo = implementar `Observador` y suscribirlo en `main`, sin tocar el
//! middleware.
//!
//! Solo identificadores, nunca contenido: sin cuerpo ni query string (puede
//! traer CURP o correo) y la ruta como patrón (`/predios/{uuid}`).

mod observadores;

use std::net::{IpAddr, SocketAddr};
use std::sync::Arc;
use std::time::Instant;

use axum::extract::{ConnectInfo, MatchedPath, Request, State};
use axum::http::header::USER_AGENT;
use axum::middleware::Next;
use axum::response::Response;
use chrono::{DateTime, Utc};
use uuid::Uuid;

pub use observadores::{ObservadorBd, ObservadorTracing};

/// Quién hizo la solicitud. El middleware de sesión (fase 2) lo inserta en
/// las extensiones de la RESPUESTA para que este middleware lo lea al final.
#[derive(Debug, Clone)]
pub struct Actor {
    pub usuario_id: i64,
    pub rol: String,
}

#[derive(Debug, Clone)]
pub struct EventoSolicitud {
    pub registro_id: Uuid,
    pub request_id: Uuid,
    pub usuario_id: Option<i64>,
    pub rol: Option<String>,
    pub metodo: String,
    pub ruta: String,
    pub estado: u16,
    pub duracion_ms: u32,
    pub ip: Option<IpAddr>,
    pub agente_usuario: Option<String>,
    pub ocurrido_en: DateTime<Utc>,
}

/// Un destino del registro. `notificar` corre en el camino de la respuesta:
/// debe ser rápido y nunca bloquear (lo lento se manda a una tarea aparte).
pub trait Observador: Send + Sync + 'static {
    fn notificar(&self, evento: &EventoSolicitud);
}

/// El sujeto: reparte cada evento a todos sus observadores.
#[derive(Default)]
pub struct Auditor {
    observadores: Vec<Box<dyn Observador>>,
}

impl Auditor {
    pub fn suscribir(mut self, observador: impl Observador) -> Self {
        self.observadores.push(Box::new(observador));
        self
    }

    pub fn notificar(&self, evento: &EventoSolicitud) {
        for o in &self.observadores {
            o.notificar(evento);
        }
    }
}

/// Rutas que no se registran: los health checks llegan cada pocos segundos.
const SIN_REGISTRO: &[&str] = &["/api/v1/salud", "/api/v1/salud/lista"];

/// Middleware. Se monta con `route_layer` para que `MatchedPath` exista.
// ponytail: las rutas inexistentes (404) no llegan aquí; las ve TraceLayer.
// Si hace falta auditar escaneos, montar un fallback con este middleware.
pub async fn auditar(State(auditor): State<Arc<Auditor>>, req: Request, next: Next) -> Response {
    let ruta = req.extensions().get::<MatchedPath>().map(|p| p.as_str().to_owned());
    let Some(ruta) = ruta.filter(|r| !SIN_REGISTRO.contains(&r.as_str())) else {
        return next.run(req).await;
    };

    let inicio = Instant::now();
    let ocurrido_en = Utc::now();
    let metodo = req.method().to_string();
    let request_id = req
        .headers()
        .get("x-request-id")
        .and_then(|v| v.to_str().ok())
        .and_then(|v| Uuid::parse_str(v).ok())
        .unwrap_or_else(Uuid::now_v7);
    // ponytail: IP del socket; detrás de Caddy hay que leer X-Forwarded-For de un proxy de confianza.
    let ip = req.extensions().get::<ConnectInfo<SocketAddr>>().map(|c| c.0.ip());
    let agente_usuario = req
        .headers()
        .get(USER_AGENT)
        .and_then(|v| v.to_str().ok())
        .map(|v| v.chars().take(256).collect());

    let respuesta = next.run(req).await;

    let actor = respuesta.extensions().get::<Actor>();
    auditor.notificar(&EventoSolicitud {
        registro_id: Uuid::now_v7(),
        request_id,
        usuario_id: actor.map(|a| a.usuario_id),
        rol: actor.map(|a| a.rol.clone()),
        metodo,
        ruta,
        estado: respuesta.status().as_u16(),
        duracion_ms: u32::try_from(inicio.elapsed().as_millis()).unwrap_or(u32::MAX),
        ip,
        agente_usuario,
        ocurrido_en,
    });
    respuesta
}

#[cfg(test)]
mod pruebas {
    use super::*;
    use std::sync::Mutex;

    struct Contador(Arc<Mutex<Vec<String>>>);
    impl Observador for Contador {
        fn notificar(&self, e: &EventoSolicitud) {
            self.0.lock().unwrap().push(e.ruta.clone());
        }
    }

    fn evento() -> EventoSolicitud {
        EventoSolicitud {
            registro_id: Uuid::now_v7(),
            request_id: Uuid::now_v7(),
            usuario_id: None,
            rol: None,
            metodo: "GET".into(),
            ruta: "/api/v1/predios/{uuid}".into(),
            estado: 200,
            duracion_ms: 3,
            ip: None,
            agente_usuario: None,
            ocurrido_en: Utc::now(),
        }
    }

    #[test]
    fn el_auditor_notifica_a_todos_sus_observadores() {
        let a = Arc::new(Mutex::new(vec![]));
        let b = Arc::new(Mutex::new(vec![]));
        let auditor = Auditor::default()
            .suscribir(Contador(a.clone()))
            .suscribir(Contador(b.clone()));
        auditor.notificar(&evento());
        assert_eq!(a.lock().unwrap().len(), 1);
        assert_eq!(b.lock().unwrap().len(), 1);
    }
}
