//! DTOs de administración. Las listas responden `{ elementos, total }`; los
//! filtros llegan por query string y se validan TODOS a la vez (422 con `campos`).

use std::collections::BTreeMap;

use catastro_core::administracion::{
    self as adm, Catalogo, EstadoCuenta, FiltroBitacora, FiltroSolicitudes, FiltroUsuarios, Paginacion, RangoEstado,
    UnidadCobro,
};
use catastro_core::compartido::UsuarioId;
use catastro_core::tramites::TipoTramite;
use catastro_core::{Dinero, ErrorDominio};
use chrono::{DateTime, Duration, NaiveDate, Utc};
use serde::{Deserialize, Serialize};
use utoipa::{IntoParams, ToSchema};
use uuid::Uuid;

/// Junta los errores de varios campos en un solo 422.
#[derive(Default)]
pub struct Errores(BTreeMap<String, String>);

impl Errores {
    pub fn revisar<T>(&mut self, r: Result<T, ErrorDominio>) -> Option<T> {
        match r {
            Ok(v) => Some(v),
            Err(ErrorDominio::Validacion { campo, mensaje }) => {
                self.0.insert(campo.to_owned(), mensaje);
                None
            }
            Err(otro) => {
                self.0.insert("consulta".into(), otro.to_string());
                None
            }
        }
    }

    pub fn campo<T, E: std::fmt::Display>(&mut self, campo: &'static str, r: Result<T, E>) -> Option<T> {
        self.revisar(r.map_err(|e| ErrorDominio::en(campo, e)))
    }

    pub fn terminar<T>(self, valor: Option<T>) -> Result<T, BTreeMap<String, String>> {
        match valor {
            Some(v) if self.0.is_empty() => Ok(v),
            _ => Err(self.0),
        }
    }
}

fn opcional<T: std::str::FromStr>(e: &mut Errores, campo: &'static str, v: Option<&str>) -> Option<Option<T>>
where
    T::Err: std::fmt::Display,
{
    match v.map(str::trim).filter(|s| !s.is_empty()) {
        None => Some(None),
        Some(s) => e.campo(campo, s.parse::<T>()).map(Some),
    }
}

fn no_vacio(v: Option<String>) -> Option<String> {
    v.map(|s| s.trim().to_owned()).filter(|s| !s.is_empty())
}

fn rango_fechas(e: &mut Errores, desde: Option<NaiveDate>, hasta: Option<NaiveDate>) {
    if let (Some(d), Some(h)) = (desde, hasta)
        && d > h
    {
        e.revisar::<()>(Err(ErrorDominio::en(
            "hasta",
            "La fecha final es anterior a la inicial",
        )));
    }
}

// ---------------------------------------------------------------------
// Consultas (query string)
// ---------------------------------------------------------------------

#[derive(Deserialize, IntoParams)]
#[into_params(parameter_in = Query)]
pub struct ConsultaPagina {
    /// Página, desde 1.
    #[param(minimum = 1, example = 1)]
    pub pagina: Option<u32>,
    /// Elementos por página (1 a 100; 20 si no viene).
    #[param(minimum = 1, maximum = 100, example = 20)]
    pub por_pagina: Option<u32>,
}

impl ConsultaPagina {
    pub fn validar(self) -> Result<Paginacion, BTreeMap<String, String>> {
        let mut e = Errores::default();
        let p = e.revisar(Paginacion::nueva(self.pagina, self.por_pagina));
        e.terminar(p)
    }
}

#[derive(Deserialize, IntoParams)]
#[into_params(parameter_in = Query)]
pub struct ConsultaUsuarios {
    /// Texto a buscar en nombre o correo.
    pub q: Option<String>,
    /// Clave del rol: CIU, NOT, VEN, EDI, DIR, CAJ, ANA, ADM o uno creado.
    #[param(example = "VEN")]
    pub rol: Option<String>,
    /// activo | bloqueado | sin_verificar | baja
    #[param(example = "activo")]
    pub estado: Option<String>,
    #[param(minimum = 1)]
    pub pagina: Option<u32>,
    #[param(minimum = 1, maximum = 100)]
    pub por_pagina: Option<u32>,
}

impl ConsultaUsuarios {
    pub fn validar(self) -> Result<(FiltroUsuarios, Paginacion), BTreeMap<String, String>> {
        let mut e = Errores::default();
        let rol = no_vacio(self.rol).map(|r| r.trim().to_uppercase());
        let rol = e.campo(
            "rol",
            match rol {
                Some(r) if r.len() != 3 || !r.bytes().all(|b| b.is_ascii_uppercase()) => {
                    Err("La clave del rol son 3 letras")
                }
                r => Ok(r),
            },
        );
        let estado = opcional::<EstadoCuenta>(&mut e, "estado", self.estado.as_deref());
        let p = e.revisar(Paginacion::nueva(self.pagina, self.por_pagina));
        let r = rol.zip(estado).zip(p).map(|((rol, estado), p)| {
            (
                FiltroUsuarios {
                    q: no_vacio(self.q),
                    rol,
                    estado,
                },
                p,
            )
        });
        e.terminar(r)
    }
}

#[derive(Deserialize, IntoParams)]
#[into_params(parameter_in = Query)]
pub struct ConsultaBitacora {
    /// Tabla afectada (`esquema.tabla`), de `GET /bitacora/entidades`.
    #[param(example = "seguridad.usuario")]
    pub entidad: Option<String>,
    /// Id del registro afectado (para ver la historia de uno, junto con `entidad`).
    #[param(example = "42")]
    pub entidad_id: Option<String>,
    /// INSERT, UPDATE, DELETE o evento de dominio (BLOQUEAR, CAMBIAR_ROL…).
    #[param(example = "UPDATE")]
    pub accion: Option<String>,
    /// Id del usuario que hizo el cambio.
    pub usuario: Option<i64>,
    /// Día inicial (inclusive, hora de Coatzacoalcos).
    pub desde: Option<NaiveDate>,
    /// Día final (inclusive).
    pub hasta: Option<NaiveDate>,
    #[param(minimum = 1)]
    pub pagina: Option<u32>,
    #[param(minimum = 1, maximum = 100)]
    pub por_pagina: Option<u32>,
}

impl ConsultaBitacora {
    pub fn validar(self) -> Result<(FiltroBitacora, Paginacion), BTreeMap<String, String>> {
        let mut e = Errores::default();
        rango_fechas(&mut e, self.desde, self.hasta);
        let p = e.revisar(Paginacion::nueva(self.pagina, self.por_pagina));
        let r = p.map(|p| {
            (
                FiltroBitacora {
                    entidad: no_vacio(self.entidad),
                    entidad_id: no_vacio(self.entidad_id),
                    accion: no_vacio(self.accion).map(|a| a.to_uppercase()),
                    usuario: self.usuario.map(UsuarioId),
                    desde: self.desde,
                    hasta: self.hasta,
                },
                p,
            )
        });
        e.terminar(r)
    }
}

#[derive(Deserialize, IntoParams)]
#[into_params(parameter_in = Query)]
pub struct ConsultaSolicitudes {
    /// GET, POST, PUT, PATCH, DELETE.
    #[param(example = "POST")]
    pub metodo: Option<String>,
    /// Código exacto (`404`) o clase (`5xx`).
    #[param(example = "5xx")]
    pub estado_http: Option<String>,
    /// Id del usuario que hizo la solicitud.
    pub usuario: Option<i64>,
    pub desde: Option<NaiveDate>,
    pub hasta: Option<NaiveDate>,
    #[param(minimum = 1)]
    pub pagina: Option<u32>,
    #[param(minimum = 1, maximum = 100)]
    pub por_pagina: Option<u32>,
}

impl ConsultaSolicitudes {
    pub fn validar(self) -> Result<(FiltroSolicitudes, Paginacion), BTreeMap<String, String>> {
        let mut e = Errores::default();
        let estado = match self.estado_http.as_deref().map(str::trim).filter(|s| !s.is_empty()) {
            None => Some(None),
            Some(s) => e.revisar(s.parse::<RangoEstado>()).map(Some),
        };
        rango_fechas(&mut e, self.desde, self.hasta);
        let p = e.revisar(Paginacion::nueva(self.pagina, self.por_pagina));
        let r = estado.zip(p).map(|(estado, p)| {
            (
                FiltroSolicitudes {
                    metodo: no_vacio(self.metodo),
                    estado,
                    usuario: self.usuario.map(UsuarioId),
                    desde: self.desde,
                    hasta: self.hasta,
                },
                p,
            )
        });
        e.terminar(r)
    }
}

#[derive(Deserialize, IntoParams)]
#[into_params(parameter_in = Query)]
pub struct ConsultaTarifas {
    /// cedula, no_adeudo, alta…
    #[param(example = "cedula")]
    pub tipo_tramite: Option<String>,
    /// `true` = solo las vigentes hoy.
    pub vigentes: Option<bool>,
    #[param(minimum = 1)]
    pub pagina: Option<u32>,
    #[param(minimum = 1, maximum = 100)]
    pub por_pagina: Option<u32>,
}

impl ConsultaTarifas {
    pub fn validar(self) -> Result<(Option<TipoTramite>, bool, Paginacion), BTreeMap<String, String>> {
        let mut e = Errores::default();
        let tipo = opcional::<TipoTramite>(&mut e, "tipo_tramite", self.tipo_tramite.as_deref());
        let p = e.revisar(Paginacion::nueva(self.pagina, self.por_pagina));
        let r = tipo.zip(p).map(|(t, p)| (t, self.vigentes.unwrap_or(false), p));
        e.terminar(r)
    }
}

// ---------------------------------------------------------------------
// Usuarios y roles
// ---------------------------------------------------------------------

#[derive(Serialize, ToSchema)]
pub struct RolRef {
    #[schema(example = "VEN")]
    pub clave: String,
    #[schema(example = "Ventanilla")]
    pub nombre: String,
}

/// Renglón de la tabla de usuarios. Sin contraseñas, secretos ni CURP.
#[derive(Serialize, ToSchema)]
pub struct UsuarioFila {
    #[schema(example = 42)]
    pub id: i64,
    #[schema(example = "ANA PÉREZ LÓPEZ")]
    pub nombre: String,
    #[schema(example = "ana@correo.mx")]
    pub correo: String,
    pub rol: RolRef,
    /// activo | bloqueado | sin_verificar | baja
    #[schema(example = "activo")]
    pub estado: &'static str,
    pub tiene_totp: bool,
    /// Último uso de alguna de sus sesiones.
    pub ultimo_acceso: Option<DateTime<Utc>>,
    pub creado_en: DateTime<Utc>,
}

impl From<adm::UsuarioResumen> for UsuarioFila {
    fn from(u: adm::UsuarioResumen) -> Self {
        UsuarioFila {
            id: u.id.0,
            nombre: u.nombre,
            correo: u.correo,
            rol: RolRef {
                clave: u.rol,
                nombre: u.rol_nombre,
            },
            estado: u.estado.as_str(),
            tiene_totp: u.tiene_totp,
            ultimo_acceso: u.ultimo_acceso,
            creado_en: u.creado_en,
        }
    }
}

#[derive(Serialize, ToSchema)]
pub struct UsuarioDetalle {
    pub usuario: UsuarioFila,
    pub correo_verificado: bool,
    pub celular_verificado: bool,
    pub intentos_fallidos: i16,
    /// Fin del bloqueo temporal por intentos, si lo hay.
    pub bloqueado_hasta: Option<DateTime<Utc>>,
    /// Sesiones vigentes (no revocadas, no expiradas, con uso en los últimos 30 min).
    pub sesiones_activas: i64,
    /// Permisos de su rol.
    #[schema(example = json!(["predio:ver:todos", "documento:revisar:todos"]))]
    pub permisos: Vec<String>,
}

impl From<adm::UsuarioDetalle> for UsuarioDetalle {
    fn from(d: adm::UsuarioDetalle) -> Self {
        UsuarioDetalle {
            usuario: d.resumen.into(),
            correo_verificado: d.correo_verificado,
            celular_verificado: d.celular_verificado,
            intentos_fallidos: d.intentos_fallidos,
            bloqueado_hasta: d.bloqueado_hasta,
            sesiones_activas: d.sesiones_activas,
            permisos: d.permisos,
        }
    }
}

/// Alta de una cuenta del personal (RF-ADM-01). Sin contraseña: le llega un enlace para elegirla.
#[derive(Deserialize, ToSchema)]
pub struct AltaPersonal {
    #[schema(example = "Luis")]
    pub nombre: String,
    #[schema(example = "Ramírez")]
    pub primer_apellido: String,
    pub segundo_apellido: Option<String>,
    #[schema(example = "RALL850315HVZMSS09")]
    pub curp: String,
    pub rfc: Option<String>,
    #[schema(example = "luis.ramirez@coatzacoalcos.gob.mx")]
    pub correo: String,
    #[schema(example = "921 123 4567")]
    pub celular: String,
    /// Clave de un rol del personal: VEN, EDI, DIR, CAJ, ANA, ADM o uno creado sobre ellos.
    #[schema(example = "VEN")]
    pub rol: String,
}

#[derive(Serialize, ToSchema)]
pub struct PersonalCreado {
    pub id: i64,
}

#[derive(Deserialize, ToSchema)]
pub struct CambioRol {
    /// Clave del rol nuevo.
    #[schema(example = "DIR")]
    pub rol: String,
}

#[derive(Deserialize, ToSchema)]
pub struct SolicitudBloqueo {
    /// Justificación (5 a 500 caracteres); queda en la bitácora.
    #[schema(example = "Uso indebido de la cuenta reportado por la Dirección")]
    pub motivo: String,
}

#[derive(Serialize, ToSchema)]
pub struct PermisoDescrito {
    #[schema(example = "predio:ver:todos")]
    pub permiso: String,
    #[schema(example = "Ver todos los predios")]
    pub descripcion: String,
}

impl From<adm::PermisoDescrito> for PermisoDescrito {
    fn from(p: adm::PermisoDescrito) -> Self {
        PermisoDescrito {
            permiso: p.permiso,
            descripcion: p.descripcion,
        }
    }
}

#[derive(Serialize, ToSchema)]
pub struct RolDetalle {
    #[schema(example = "VEN")]
    pub clave: String,
    /// Rol de sistema del que parte: decide qué ve en la base y qué pasos del flujo da.
    #[schema(example = "VEN")]
    pub base: &'static str,
    /// Uno de los 8 de la ERS: no se borra.
    pub sistema: bool,
    #[schema(example = "Ventanilla")]
    pub nombre: String,
    pub descripcion: Option<String>,
    /// Cuántas cuentas tienen este rol.
    pub usuarios: i64,
    pub permisos: Vec<PermisoDescrito>,
}

impl From<adm::RolConPermisos> for RolDetalle {
    fn from(r: adm::RolConPermisos) -> Self {
        RolDetalle {
            sistema: r.sistema(),
            base: r.base.as_str(),
            clave: r.clave,
            nombre: r.nombre,
            descripcion: r.descripcion,
            usuarios: r.usuarios,
            permisos: r.permisos.into_iter().map(Into::into).collect(),
        }
    }
}

// ---------------------------------------------------------------------
// Bitácora y solicitudes
// ---------------------------------------------------------------------

#[derive(Serialize, ToSchema)]
pub struct UsuarioRef {
    #[schema(example = 42)]
    pub id: i64,
    /// `null` si la cuenta ya no existe.
    #[schema(example = "adm@catastro.example")]
    pub correo: Option<String>,
}

/// Un campo cambiado. Hashes, secretos y tokens salen como `[protegido]`.
#[derive(Serialize, ToSchema)]
pub struct CambioCampo {
    #[schema(example = "estado")]
    pub campo: String,
    #[schema(example = "verificada")]
    pub anterior: Option<String>,
    #[schema(example = "bloqueada")]
    pub nuevo: Option<String>,
}

#[derive(Serialize, ToSchema)]
pub struct EventoBitacora {
    #[schema(example = 1024)]
    pub id: i64,
    pub fecha: DateTime<Utc>,
    /// Quién hizo el cambio; `null` = el sistema.
    pub usuario: Option<UsuarioRef>,
    #[schema(example = "UPDATE")]
    pub accion: String,
    #[schema(example = "seguridad.usuario")]
    pub entidad: String,
    #[schema(example = "42")]
    pub entidad_id: String,
    /// Une el cambio con su solicitud en `GET /solicitudes`.
    pub request_id: Option<Uuid>,
    pub cambios: Vec<CambioCampo>,
}

fn usuario_ref(id: Option<UsuarioId>, correo: Option<String>) -> Option<UsuarioRef> {
    id.map(|id| UsuarioRef { id: id.0, correo })
}

impl From<adm::EventoBitacora> for EventoBitacora {
    fn from(b: adm::EventoBitacora) -> Self {
        let cambios = adm::resumir_cambios(b.anterior.as_ref(), b.nuevo.as_ref())
            .into_iter()
            .map(|c| CambioCampo {
                campo: c.campo,
                anterior: c.anterior,
                nuevo: c.nuevo,
            })
            .collect();
        EventoBitacora {
            id: b.id,
            fecha: b.fecha,
            usuario: usuario_ref(b.usuario_id, b.usuario_correo),
            accion: b.accion,
            entidad: b.entidad,
            entidad_id: b.entidad_id,
            request_id: b.request_id,
            cambios,
        }
    }
}

/// Renglón del registro de solicitudes HTTP: sin cuerpo, query string, IP ni agente.
#[derive(Serialize, ToSchema)]
pub struct SolicitudHttp {
    pub id: Uuid,
    pub request_id: Uuid,
    #[schema(example = "POST")]
    pub metodo: String,
    /// Patrón de la ruta, no la URL real.
    #[schema(example = "/api/v1/usuarios/{id}/rol")]
    pub ruta: String,
    #[schema(example = 204)]
    pub estado_http: i16,
    #[schema(example = 12)]
    pub duracion_ms: i32,
    pub usuario: Option<UsuarioRef>,
    #[schema(example = "ADM")]
    pub rol: Option<String>,
    pub fecha: DateTime<Utc>,
}

impl From<adm::Solicitud> for SolicitudHttp {
    fn from(s: adm::Solicitud) -> Self {
        SolicitudHttp {
            id: s.id,
            request_id: s.request_id,
            metodo: s.metodo,
            ruta: s.ruta,
            estado_http: s.estado_http,
            duracion_ms: s.duracion_ms,
            usuario: usuario_ref(s.usuario_id, s.usuario_correo),
            rol: s.rol,
            fecha: s.fecha,
        }
    }
}

// ---------------------------------------------------------------------
// Tarifas y catálogos
// ---------------------------------------------------------------------

#[derive(Serialize, ToSchema)]
pub struct TarifaFila {
    #[schema(example = 1)]
    pub id: i64,
    #[schema(example = "cedula")]
    pub tipo_tramite: &'static str,
    #[schema(example = "Cédula catastral")]
    pub concepto: String,
    /// Importe exacto como texto decimal (nunca flotante).
    #[schema(value_type = String, example = "969.98")]
    pub monto: Dinero,
    /// MXN | UMA
    #[schema(example = "MXN")]
    pub unidad_cobro: &'static str,
    /// Primer día de vigencia.
    pub vigencia_desde: NaiveDate,
    /// Último día de vigencia (inclusive); `null` = sin fin.
    pub vigencia_hasta: Option<NaiveDate>,
    /// Rige hoy (hora de Coatzacoalcos).
    pub vigente: bool,
}

impl TarifaFila {
    pub fn de(t: adm::Tarifa, hoy: NaiveDate) -> Self {
        TarifaFila {
            id: t.id,
            vigente: t.vigente(hoy),
            tipo_tramite: t.tipo_tramite.as_str(),
            concepto: t.concepto,
            monto: t.monto,
            unidad_cobro: t.unidad_cobro.as_str(),
            vigencia_desde: t.desde,
            vigencia_hasta: t.hasta.map(|h| h - Duration::days(1)),
        }
    }
}

/// Tarifa vigente para la página pública.
#[derive(Serialize, ToSchema)]
pub struct TarifaVigente {
    #[schema(example = "cedula")]
    pub tipo_tramite: &'static str,
    #[schema(example = "Cédula catastral")]
    pub concepto: String,
    #[schema(value_type = String, example = "969.98")]
    pub monto: Dinero,
    #[schema(example = "MXN")]
    pub unidad_cobro: &'static str,
    pub vigencia_desde: NaiveDate,
}

impl From<adm::Tarifa> for TarifaVigente {
    fn from(t: adm::Tarifa) -> Self {
        TarifaVigente {
            tipo_tramite: t.tipo_tramite.as_str(),
            concepto: t.concepto,
            monto: t.monto,
            unidad_cobro: t.unidad_cobro.as_str(),
            vigencia_desde: t.desde,
        }
    }
}

/// Versión nueva de una tarifa. Si ya hay una vigente del mismo concepto, se
/// cierra el día anterior a `vigente_desde`; nunca se edita su monto.
#[derive(Deserialize, ToSchema)]
pub struct SolicitudTarifa {
    #[schema(example = "cedula")]
    pub tipo_tramite: String,
    #[schema(example = "Cédula catastral")]
    pub concepto: String,
    /// Texto decimal con hasta dos decimales.
    #[schema(example = "1015.50")]
    pub monto: String,
    /// MXN (por omisión) o UMA.
    #[schema(example = "MXN")]
    pub unidad_cobro: Option<String>,
    /// Desde hoy en adelante.
    pub vigente_desde: NaiveDate,
}

impl SolicitudTarifa {
    pub fn validar(self, hoy: NaiveDate) -> Result<adm::NuevaTarifa, BTreeMap<String, String>> {
        let mut e = Errores::default();
        let tipo = e.campo("tipo_tramite", self.tipo_tramite.trim().parse::<TipoTramite>());
        let monto = e.campo("monto", self.monto.parse::<Dinero>());
        let unidad = opcional::<UnidadCobro>(&mut e, "unidad_cobro", self.unidad_cobro.as_deref())
            .map(|u| u.unwrap_or(UnidadCobro::Pesos));
        let nueva = match (tipo, monto, unidad) {
            (Some(t), Some(m), Some(u)) => e.revisar(adm::NuevaTarifa::nueva(
                t,
                &self.concepto,
                m,
                u,
                self.vigente_desde,
                hoy,
            )),
            _ => None,
        };
        e.terminar(nueva)
    }
}

#[derive(Serialize, ToSchema)]
pub struct CatalogoResumen {
    #[schema(example = "tipo_documento")]
    pub clave: &'static str,
    #[schema(example = "Tipos de documento")]
    pub nombre: &'static str,
    pub registros: i64,
}

impl From<(Catalogo, i64)> for CatalogoResumen {
    fn from((c, n): (Catalogo, i64)) -> Self {
        CatalogoResumen {
            clave: c.as_str(),
            nombre: c.nombre(),
            registros: n,
        }
    }
}

/// Contenido de un catálogo como tabla genérica (celdas en texto, `null` = vacío).
#[derive(Serialize, ToSchema)]
pub struct TablaCatalogo {
    #[schema(example = "tipo_documento")]
    pub clave: &'static str,
    #[schema(example = "Tipos de documento")]
    pub nombre: &'static str,
    #[schema(example = json!(["tipo_documento_id", "clave", "nombre"]))]
    pub columnas: Vec<String>,
    #[schema(example = json!([["1", "INE", "Credencial para votar"]]))]
    pub elementos: Vec<Vec<Option<String>>>,
    pub total: i64,
}

impl TablaCatalogo {
    pub fn de(c: Catalogo, t: adm::TablaCatalogo) -> Self {
        TablaCatalogo {
            clave: c.as_str(),
            nombre: c.nombre(),
            columnas: t.columnas,
            elementos: t.filas,
            total: t.total,
        }
    }
}

// ---------------------------------------------------------------------
// Panel
// ---------------------------------------------------------------------

#[derive(Serialize, ToSchema)]
pub struct ConteoRolEstado {
    #[schema(example = "VEN")]
    pub rol: String,
    #[schema(example = "activo")]
    pub estado: &'static str,
    pub total: i64,
}

#[derive(Serialize, ToSchema)]
pub struct ConteoDia {
    pub fecha: NaiveDate,
    pub total: i64,
}

#[derive(Serialize, ToSchema)]
pub struct PanelUsuarios {
    pub por_rol_estado: Vec<ConteoRolEstado>,
    /// Una entrada por día (con ceros), del más antiguo a hoy.
    pub altas_30_dias: Vec<ConteoDia>,
}

#[derive(Serialize, ToSchema)]
pub struct PanelSolicitudes {
    pub total: i64,
    pub errores_5xx: i64,
    /// Percentil 95 de la duración; `null` si no hubo solicitudes.
    pub p95_ms: Option<i32>,
}

#[derive(Serialize, ToSchema)]
pub struct ConteoEntidad {
    #[schema(example = "seguridad.usuario")]
    pub entidad: String,
    pub total: i64,
}

/// Bloques del panel; cada uno es `null` si el rol no tiene el permiso que lo muestra.
#[derive(Serialize, ToSchema)]
pub struct ResumenPanel {
    /// Con `usuario:administrar:todos`.
    pub usuarios: Option<PanelUsuarios>,
    /// Últimas 24 h. Con `bitacora:leer:todos`.
    pub solicitudes_24h: Option<PanelSolicitudes>,
    /// Eventos de los últimos 7 días por entidad. Con `bitacora:leer:todos`.
    pub bitacora_7_dias: Option<Vec<ConteoEntidad>>,
}

impl From<super::servicio::ResumenPanel> for ResumenPanel {
    fn from(r: super::servicio::ResumenPanel) -> Self {
        ResumenPanel {
            usuarios: r.usuarios.map(|(por, altas)| PanelUsuarios {
                por_rol_estado: por
                    .into_iter()
                    .map(|c| ConteoRolEstado {
                        rol: c.rol,
                        estado: c.estado.as_str(),
                        total: c.total,
                    })
                    .collect(),
                altas_30_dias: altas
                    .into_iter()
                    .map(|c| ConteoDia {
                        fecha: c.fecha,
                        total: c.total,
                    })
                    .collect(),
            }),
            solicitudes_24h: r.solicitudes.map(|s| PanelSolicitudes {
                total: s.total,
                errores_5xx: s.errores_5xx,
                p95_ms: s.p95_ms,
            }),
            bitacora_7_dias: r.bitacora.map(|b| {
                b.into_iter()
                    .map(|c| ConteoEntidad {
                        entidad: c.entidad,
                        total: c.total,
                    })
                    .collect()
            }),
        }
    }
}

// ---------------------------------------------------------------------
// Listas `{ elementos, total }` (una por tipo: nombres estables en OpenAPI)
// ---------------------------------------------------------------------

macro_rules! lista {
    ($($nombre:ident => $t:ty),+ $(,)?) => {$(
        #[derive(Serialize, ToSchema)]
        pub struct $nombre {
            pub elementos: Vec<$t>,
            /// Total que cumple el filtro (no solo esta página).
            #[schema(example = 1)]
            pub total: i64,
        }

        impl $nombre {
            pub fn de<T: Into<$t>>(p: adm::Pagina<T>) -> Self {
                $nombre { elementos: p.elementos.into_iter().map(Into::into).collect(), total: p.total }
            }

            pub fn todos<T: Into<$t>>(v: Vec<T>) -> Self {
                let total = i64::try_from(v.len()).unwrap_or(i64::MAX);
                $nombre { elementos: v.into_iter().map(Into::into).collect(), total }
            }
        }
    )+};
}

lista! {
    ListaUsuarios => UsuarioFila,
    ListaRoles => RolDetalle,
    ListaPermisos => PermisoDescrito,
    ListaBitacora => EventoBitacora,
    ListaEntidades => String,
    ListaSolicitudes => SolicitudHttp,
    ListaTarifas => TarifaFila,
    ListaTarifasVigentes => TarifaVigente,
    ListaCatalogos => CatalogoResumen,
}

/// Resultado de verificar la cadena de hashes de la bitácora.
#[derive(Serialize, ToSchema)]
pub struct Verificacion {
    /// `true` si todas las filas cuadran.
    pub integra: bool,
    #[schema(example = 5117)]
    pub total: i64,
    pub rotos: i64,
    /// Id de la primera fila alterada.
    pub primer_roto: Option<i64>,
}

/// Rol nuevo (RF-ADM-01). Parte de un rol del personal y lleva sus propios permisos.
#[derive(Deserialize, ToSchema)]
pub struct CuerpoNuevoRol {
    /// Tres letras que no sean de un rol de sistema.
    #[schema(example = "SUP")]
    pub clave: String,
    /// VEN, EDI, DIR, CAJ, ANA o ADM.
    #[schema(example = "VEN")]
    pub base: String,
    #[schema(example = "Supervisor de ventanilla")]
    pub nombre: String,
    pub descripcion: Option<String>,
    #[schema(example = json!(["tramite:ver:todos", "predio:ver:todos"]))]
    pub permisos: Vec<String>,
}

/// Permisos completos del rol: lo que no venga se quita.
#[derive(Deserialize, ToSchema)]
pub struct CuerpoPermisosRol {
    #[schema(example = json!(["tramite:ver:todos", "predio:ver:todos"]))]
    pub permisos: Vec<String>,
}

/// Día inhábil nuevo (solo a partir de mañana).
#[derive(Deserialize, ToSchema)]
pub struct CuerpoDiaInhabil {
    pub fecha: chrono::NaiveDate,
    #[schema(example = "Fiesta de la Virgen de Guadalupe")]
    pub motivo: String,
}

/// Tipo de documento. La clave (`INE`, `ESCRITURA`…) va en la ruta al editar y no cambia.
#[derive(Deserialize, ToSchema)]
pub struct CuerpoTipoDocumento {
    /// Solo al crear.
    #[schema(example = "COMPROBANTE_DOMICILIO")]
    pub clave: Option<String>,
    #[schema(example = "Comprobante de domicilio")]
    pub nombre: String,
    /// `ambas`, `fisica` o `moral`.
    #[schema(example = "ambas")]
    pub aplica_a: String,
    pub requiere_ambos_lados: bool,
    /// `ine`, `predial` o nada (revisión manual).
    pub validador: Option<String>,
    /// Antigüedad máxima aceptada, en días.
    pub vigencia_dias: Option<i32>,
}

/// Requisito de un trámite: alta o cambio.
#[derive(Deserialize, ToSchema)]
pub struct CuerpoRequisito {
    #[schema(example = "cedula")]
    pub tipo_tramite: String,
    /// Clave del tipo de documento.
    #[schema(example = "INE")]
    pub documento: String,
    /// `fisica`, `moral` o nada (ambas).
    pub tipo_persona: Option<String>,
    pub obligatorio: bool,
    pub condicion: Option<String>,
}
