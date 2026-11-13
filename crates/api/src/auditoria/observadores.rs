//! Observadores del registro de solicitudes.

use sqlx::PgPool;
use sqlx::types::ipnetwork::IpNetwork;
use tokio::sync::mpsc;
use tokio::task::JoinHandle;

use super::{EventoSolicitud, Observador};

/// Escribe cada evento en `tracing` (consola en local, OpenTelemetry después).
pub struct ObservadorTracing;

impl Observador for ObservadorTracing {
    fn notificar(&self, e: &EventoSolicitud) {
        tracing::info!(
            request_id = %e.request_id,
            usuario_id = e.usuario_id,
            metodo = %e.metodo,
            ruta = %e.ruta,
            estado = e.estado,
            duracion_ms = e.duracion_ms,
            "solicitud"
        );
    }
}

/// Persiste en `auditoria.registro_solicitud` sin frenar la respuesta: el
/// middleware deja el evento en un canal y una tarea los inserta en lotes.
pub struct ObservadorBd {
    canal: mpsc::Sender<EventoSolicitud>,
}

// ponytail: canal acotado; si la BD se atora y se llena, se descartan eventos
// con advertencia en vez de tumbar la API. Si el registro debe ser infalible,
// cambiar a escribirlo dentro de la transacción de cada trámite.
const CAPACIDAD: usize = 10_000;
const LOTE: usize = 500;

impl ObservadorBd {
    /// Arranca la tarea escritora. Cuando el último `ObservadorBd` se suelta
    /// (al apagar la API), la tarea vacía el canal y termina: espera su handle.
    pub fn iniciar(pool: PgPool) -> (Self, JoinHandle<()>) {
        let (canal, mut rx) = mpsc::channel(CAPACIDAD);
        let tarea = tokio::spawn(async move {
            let mut lote = Vec::with_capacity(LOTE);
            while rx.recv_many(&mut lote, LOTE).await > 0 {
                if let Err(e) = insertar(&pool, &lote).await {
                    tracing::error!(error = %e, perdidos = lote.len(), "no se pudo guardar el registro de solicitudes");
                }
                lote.clear();
            }
        });
        (Self { canal }, tarea)
    }
}

impl Observador for ObservadorBd {
    fn notificar(&self, e: &EventoSolicitud) {
        if self.canal.try_send(e.clone()).is_err() {
            tracing::warn!(request_id = %e.request_id, "registro de solicitudes saturado; evento descartado");
        }
    }
}

async fn insertar(pool: &PgPool, lote: &[EventoSolicitud]) -> Result<(), sqlx::Error> {
    let mut registro_id = Vec::with_capacity(lote.len());
    let mut request_id = Vec::with_capacity(lote.len());
    let mut usuario_id = Vec::with_capacity(lote.len());
    let mut rol = Vec::with_capacity(lote.len());
    let mut metodo = Vec::with_capacity(lote.len());
    let mut ruta = Vec::with_capacity(lote.len());
    let mut estado = Vec::with_capacity(lote.len());
    let mut duracion_ms = Vec::with_capacity(lote.len());
    let mut ip = Vec::with_capacity(lote.len());
    let mut agente_usuario = Vec::with_capacity(lote.len());
    let mut ocurrido_en = Vec::with_capacity(lote.len());
    for e in lote {
        registro_id.push(e.registro_id);
        request_id.push(e.request_id);
        usuario_id.push(e.usuario_id);
        rol.push(e.rol.clone());
        metodo.push(e.metodo.clone());
        ruta.push(e.ruta.clone());
        estado.push(e.estado as i16);
        duracion_ms.push(e.duracion_ms.min(i32::MAX as u32) as i32);
        ip.push(e.ip.map(IpNetwork::from));
        agente_usuario.push(e.agente_usuario.clone());
        ocurrido_en.push(e.ocurrido_en);
    }
    sqlx::query!(
        r#"INSERT INTO auditoria.registro_solicitud
             (registro_id, request_id, usuario_id, rol, metodo, ruta, estado, duracion_ms, ip, agente_usuario, ocurrido_en)
           SELECT * FROM UNNEST($1::uuid[], $2::uuid[], $3::int8[], $4::text[], $5::text[], $6::text[],
                                $7::int2[], $8::int4[], $9::inet[], $10::text[], $11::timestamptz[])"#,
        &registro_id,
        &request_id,
        &usuario_id as &[Option<i64>],
        &rol as &[Option<String>],
        &metodo,
        &ruta,
        &estado,
        &duracion_ms,
        &ip as &[Option<IpNetwork>],
        &agente_usuario as &[Option<String>],
        &ocurrido_en,
    )
    .execute(pool)
    .await?;
    Ok(())
}
