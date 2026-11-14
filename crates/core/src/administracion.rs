//! Administración (RF-ADM-01/02): usuarios y roles, tarifas con vigencia,
//! catálogos, bitácora y registro de solicitudes. Reglas puras y sus puertos.

use std::future::Future;

use chrono::{DateTime, NaiveDate, Utc};
use serde_json::Value;
use uuid::Uuid;

use crate::compartido::{Actor, ErrorDominio, Resultado, Rol, UsuarioId};
use crate::cuentas::EstadoUsuario;
use crate::puertos::ResultadoInfra;
use crate::tramites::TipoTramite;
use crate::valores::Dinero;

// ---------------------------------------------------------------------
// Paginación
// ---------------------------------------------------------------------

pub const POR_PAGINA: u32 = 20;
pub const POR_PAGINA_MAX: u32 = 100;

/// Página 1-based; `por_pagina` entre 1 y 100 (20 si no viene).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Paginacion {
    pagina: u32,
    por_pagina: u32,
}

impl Paginacion {
    pub fn nueva(pagina: Option<u32>, por_pagina: Option<u32>) -> Resultado<Self> {
        let pagina = pagina.unwrap_or(1);
        let por_pagina = por_pagina.unwrap_or(POR_PAGINA);
        if pagina == 0 {
            return Err(ErrorDominio::en("pagina", "La página empieza en 1"));
        }
        if !(1..=POR_PAGINA_MAX).contains(&por_pagina) {
            return Err(ErrorDominio::en("por_pagina", "Entre 1 y 100 elementos por página"));
        }
        Ok(Paginacion { pagina, por_pagina })
    }

    pub fn limite(self) -> i64 {
        i64::from(self.por_pagina)
    }

    pub fn desplazamiento(self) -> i64 {
        i64::from(self.pagina - 1) * i64::from(self.por_pagina)
    }
}

impl Default for Paginacion {
    fn default() -> Self {
        Paginacion {
            pagina: 1,
            por_pagina: POR_PAGINA,
        }
    }
}

/// Una página de resultados y el total que cumple el filtro.
#[derive(Debug, Clone, PartialEq)]
pub struct Pagina<T> {
    pub elementos: Vec<T>,
    pub total: i64,
}

impl<T> Pagina<T> {
    pub fn mapear<U>(self, f: impl FnMut(T) -> U) -> Pagina<U> {
        Pagina {
            elementos: self.elementos.into_iter().map(f).collect(),
            total: self.total,
        }
    }
}

// ---------------------------------------------------------------------
// Usuarios y roles
// ---------------------------------------------------------------------

enum_bd! {
    /// Estado de la cuenta como lo ve el administrador. `bloqueado` incluye el
    /// bloqueo temporal por intentos (RF-CTA-06) y el administrativo.
    pub enum EstadoCuenta {
        Activo => "activo",
        Bloqueado => "bloqueado",
        SinVerificar => "sin_verificar",
        Baja => "baja",
    }
}

#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct FiltroUsuarios {
    /// Busca en nombre y correo (sin distinguir mayúsculas).
    pub q: Option<String>,
    /// Clave del rol (de sistema o creado).
    pub rol: Option<String>,
    pub estado: Option<EstadoCuenta>,
}

/// Fila de la tabla de usuarios. Nunca trae hashes ni secretos.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct UsuarioResumen {
    pub id: UsuarioId,
    pub nombre: String,
    pub correo: String,
    /// Clave del rol: uno de los 8 de sistema o uno creado por el administrador.
    pub rol: String,
    pub rol_nombre: String,
    pub estado: EstadoCuenta,
    pub tiene_totp: bool,
    pub ultimo_acceso: Option<DateTime<Utc>>,
    pub creado_en: DateTime<Utc>,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct UsuarioDetalle {
    pub resumen: UsuarioResumen,
    pub correo_verificado: bool,
    pub celular_verificado: bool,
    pub intentos_fallidos: i16,
    pub bloqueado_hasta: Option<DateTime<Utc>>,
    pub sesiones_activas: i64,
    pub permisos: Vec<String>,
}

/// Lo que las reglas necesitan saber del usuario sobre el que se actúa.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Objetivo {
    pub id: UsuarioId,
    /// Clave de su rol actual.
    pub rol: String,
    pub estado: EstadoUsuario,
    pub bloqueado_hasta: Option<DateTime<Utc>>,
    pub tiene_totp: bool,
    pub tiene_notaria: bool,
}

/// Nadie se cambia el rol ni se bloquea a sí mismo: otro administrador lo hace.
fn no_a_si_mismo(actor: &Actor, objetivo: &Objetivo, que: &str) -> Resultado<()> {
    if actor.usuario_id == objetivo.id {
        return Err(ErrorDominio::Conflicto(format!(
            "No puedes {que} tu propia cuenta; pídelo a otro administrador"
        )));
    }
    Ok(())
}

fn no_dado_de_baja(objetivo: &Objetivo) -> Resultado<()> {
    if objetivo.estado == EstadoUsuario::Baja {
        return Err(ErrorDominio::Conflicto("La cuenta está dada de baja".into()));
    }
    Ok(())
}

/// RF-ADM-01: cambio de rol (`clave`, que parte de `base`). El rol de notaría exige notaría asignada.
pub fn validar_cambio_rol(actor: &Actor, objetivo: &Objetivo, clave: &str, base: Rol) -> Resultado<()> {
    no_a_si_mismo(actor, objetivo, "cambiar el rol de")?;
    no_dado_de_baja(objetivo)?;
    if objetivo.rol == clave {
        return Err(ErrorDominio::Conflicto(format!("La cuenta ya tiene el rol {clave}")));
    }
    if base == Rol::Notaria && !objetivo.tiene_notaria {
        return Err(ErrorDominio::en(
            "rol",
            "Para el rol de notaría la cuenta debe tener una notaría asignada",
        ));
    }
    Ok(())
}

pub fn validar_bloqueo(actor: &Actor, objetivo: &Objetivo) -> Resultado<()> {
    no_a_si_mismo(actor, objetivo, "bloquear")?;
    no_dado_de_baja(objetivo)?;
    if objetivo.estado == EstadoUsuario::Bloqueada {
        return Err(ErrorDominio::Conflicto("La cuenta ya está bloqueada".into()));
    }
    Ok(())
}

/// Quita el bloqueo administrativo y también el temporal por intentos.
pub fn validar_desbloqueo(objetivo: &Objetivo, ahora: DateTime<Utc>) -> Resultado<()> {
    let temporal = objetivo.bloqueado_hasta.is_some_and(|h| h > ahora);
    if objetivo.estado != EstadoUsuario::Bloqueada && !temporal {
        return Err(ErrorDominio::Conflicto("La cuenta no está bloqueada".into()));
    }
    Ok(())
}

pub fn validar_reinicio_totp(objetivo: &Objetivo) -> Resultado<()> {
    if !objetivo.tiene_totp {
        return Err(ErrorDominio::Conflicto(
            "La cuenta no tiene segundo factor activo".into(),
        ));
    }
    Ok(())
}

/// Justificación de un bloqueo: queda en la bitácora.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Motivo(String);

impl Motivo {
    pub fn nuevo(texto: &str) -> Resultado<Self> {
        let limpio = texto.split_whitespace().collect::<Vec<_>>().join(" ");
        match limpio.chars().count() {
            0..5 => Err(ErrorDominio::en("motivo", "Describe el motivo (al menos 5 caracteres)")),
            501.. => Err(ErrorDominio::en("motivo", "El motivo admite hasta 500 caracteres")),
            _ => Ok(Motivo(limpio)),
        }
    }

    pub fn as_str(&self) -> &str {
        &self.0
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct PermisoDescrito {
    pub permiso: String,
    pub descripcion: String,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct RolConPermisos {
    pub clave: String,
    /// Rol de la ERS §4 del que parte: decide qué ve en la BD (RLS) y qué pasos del flujo da.
    pub base: Rol,
    pub nombre: String,
    pub descripcion: Option<String>,
    pub permisos: Vec<PermisoDescrito>,
    pub usuarios: i64,
}

impl RolConPermisos {
    /// Los 8 de la ERS: no se borran.
    pub fn sistema(&self) -> bool {
        self.clave == self.base.as_str()
    }
}

/// Rol creado por el administrador (RF-ADM-01).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct NuevoRol {
    pub clave: String,
    pub base: Rol,
    pub nombre: String,
    pub descripcion: Option<String>,
}

impl NuevoRol {
    pub fn nuevo(clave: &str, base: &str, nombre: &str, descripcion: Option<&str>) -> Resultado<Self> {
        let clave = clave.trim().to_uppercase();
        if clave.len() != 3 || !clave.bytes().all(|b| b.is_ascii_uppercase()) {
            return Err(ErrorDominio::en("clave", "La clave son 3 letras (p. ej. SUP)"));
        }
        if clave.parse::<Rol>().is_ok() {
            return Err(ErrorDominio::en("clave", format!("{clave} es un rol de sistema")));
        }
        let base = base
            .trim()
            .parse::<Rol>()
            .ok()
            .filter(|b| b.es_personal())
            .ok_or_else(|| ErrorDominio::en("base", "Elige un rol del personal como base"))?;
        let limpio = |t: &str| t.split_whitespace().collect::<Vec<_>>().join(" ");
        let nombre = limpio(nombre);
        if !(3..=60).contains(&nombre.chars().count()) {
            return Err(ErrorDominio::en("nombre", "El nombre lleva de 3 a 60 caracteres"));
        }
        let descripcion = descripcion.map(limpio).filter(|d| !d.is_empty());
        if descripcion.as_ref().is_some_and(|d| d.chars().count() > 200) {
            return Err(ErrorDominio::en(
                "descripcion",
                "La descripción admite hasta 200 caracteres",
            ));
        }
        Ok(NuevoRol {
            clave,
            base,
            nombre,
            descripcion,
        })
    }
}

/// Solo se borra un rol creado y sin cuentas.
pub fn validar_baja_rol(r: &RolConPermisos) -> Resultado<()> {
    if r.sistema() {
        return Err(ErrorDominio::Conflicto("Los roles de sistema no se borran".into()));
    }
    if r.usuarios > 0 {
        return Err(ErrorDominio::Conflicto(format!(
            "{} cuenta(s) tienen el rol {}; cámbialas antes de borrarlo",
            r.usuarios, r.clave
        )));
    }
    Ok(())
}

/// Permisos con que el ADM sigue administrando: quitárselos dejaría el sistema sin dueño.
pub const PERMISOS_ADM_FIJOS: [&str; 1] = ["usuario:administrar:todos"];

/// Cambio de permisos de un rol (RF-ADM-01). Devuelve `(agregar, quitar)` contra `actuales`.
/// `existentes` es el catálogo `seguridad.permiso`. Separación de funciones (§4.2): un rol con
/// base ADM no recibe permisos de trámites, cédulas ni movimientos; el ADM de sistema (`sistema`)
/// tampoco pierde los suyos fijos.
pub fn cambio_permisos(
    base: Rol,
    sistema: bool,
    nuevos: &[String],
    actuales: &[String],
    existentes: &[String],
) -> Resultado<(Vec<String>, Vec<String>)> {
    let mut nuevos: Vec<String> = nuevos.iter().map(|p| p.trim().to_owned()).collect();
    nuevos.sort();
    nuevos.dedup();
    if let Some(p) = nuevos.iter().find(|p| !existentes.contains(p)) {
        return Err(ErrorDominio::en("permisos", format!("No existe el permiso {p}")));
    }
    if base == Rol::Administrador {
        if let Some(p) = nuevos
            .iter()
            .find(|p| ["tramite:", "cedula:", "movimiento:"].iter().any(|r| p.starts_with(r)))
        {
            return Err(ErrorDominio::en(
                "permisos",
                format!("Separación de funciones: el administrador no recibe {p}"),
            ));
        }
        if let Some(p) = PERMISOS_ADM_FIJOS
            .iter()
            .find(|p| sistema && !nuevos.iter().any(|n| n == *p))
        {
            return Err(ErrorDominio::en(
                "permisos",
                format!("El administrador no puede perder {p}"),
            ));
        }
    }
    let agregar = nuevos.iter().filter(|p| !actuales.contains(p)).cloned().collect();
    let quitar = actuales.iter().filter(|p| !nuevos.contains(p)).cloned().collect();
    Ok((agregar, quitar))
}

pub trait RepoAdministracion {
    fn listar_usuarios(
        &mut self,
        filtro: &FiltroUsuarios,
        pag: Paginacion,
    ) -> impl Future<Output = ResultadoInfra<Pagina<UsuarioResumen>>> + Send;
    fn detalle_usuario(&mut self, id: UsuarioId)
    -> impl Future<Output = ResultadoInfra<Option<UsuarioDetalle>>> + Send;
    /// Bloquea la fila (`FOR UPDATE`) para que dos administradores no choquen.
    fn objetivo(&mut self, id: UsuarioId) -> impl Future<Output = ResultadoInfra<Option<Objetivo>>> + Send;
    fn asignar_rol(&mut self, id: UsuarioId, clave: &str) -> impl Future<Output = ResultadoInfra<()>> + Send;
    /// `true` = bloqueo administrativo; `false` = vuelve a su estado previo y limpia intentos.
    fn fijar_bloqueo(&mut self, id: UsuarioId, bloquear: bool) -> impl Future<Output = ResultadoInfra<()>> + Send;
    fn quitar_totp(&mut self, id: UsuarioId) -> impl Future<Output = ResultadoInfra<()>> + Send;
    fn roles(&mut self) -> impl Future<Output = ResultadoInfra<Vec<RolConPermisos>>> + Send;
    /// Catálogo completo de permisos.
    fn permisos_existentes(&mut self) -> impl Future<Output = ResultadoInfra<Vec<PermisoDescrito>>> + Send;
    fn crear_rol(&mut self, r: &NuevoRol) -> impl Future<Output = ResultadoInfra<()>> + Send;
    fn borrar_rol(&mut self, clave: &str) -> impl Future<Output = ResultadoInfra<()>> + Send;
    fn fijar_permisos(
        &mut self,
        clave: &str,
        agregar: &[String],
        quitar: &[String],
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
    /// Evento de dominio en la bitácora (además del UPDATE que registra el trigger).
    fn registrar_evento(
        &mut self,
        accion: &str,
        entidad: &str,
        entidad_id: &str,
        detalle: Value,
    ) -> impl Future<Output = ResultadoInfra<()>> + Send;
}

// ---------------------------------------------------------------------
// Bitácora y registro de solicitudes
// ---------------------------------------------------------------------

#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct FiltroBitacora {
    pub entidad: Option<String>,
    /// Historia de un registro concreto (con `entidad`).
    pub entidad_id: Option<String>,
    pub accion: Option<String>,
    pub usuario: Option<UsuarioId>,
    /// Días legales (America/Mexico_City), ambos inclusivos.
    pub desde: Option<NaiveDate>,
    pub hasta: Option<NaiveDate>,
}

#[derive(Debug, Clone, PartialEq)]
pub struct EventoBitacora {
    pub id: i64,
    pub fecha: DateTime<Utc>,
    pub usuario_id: Option<UsuarioId>,
    pub usuario_correo: Option<String>,
    pub accion: String,
    pub entidad: String,
    pub entidad_id: String,
    pub request_id: Option<Uuid>,
    pub anterior: Option<Value>,
    pub nuevo: Option<Value>,
}

/// Un campo que cambió, ya en texto y con los valores sensibles ocultos.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Cambio {
    pub campo: String,
    pub anterior: Option<String>,
    pub nuevo: Option<String>,
}

pub const OCULTO: &str = "[protegido]";

/// Columnas cuyo valor nunca sale de la base: hashes, secretos, tokens.
pub fn es_sensible(campo: &str) -> bool {
    let c = campo.to_lowercase();
    [
        "hash",
        "secret",
        "token",
        "totp",
        "contrasena",
        "password",
        "llave_privada",
    ]
    .iter()
    .any(|s| c.contains(s))
}

fn texto(v: &Value) -> Option<String> {
    match v {
        Value::Null => None,
        Value::String(s) => Some(s.clone()),
        otro => Some(otro.to_string()),
    }
}

/// RF-ADM-02: resumen legible de un renglón de la bitácora. En un UPDATE solo
/// salen los campos que cambiaron; en INSERT/DELETE, todos. Lo sensible se
/// reporta como cambiado pero con el valor oculto.
pub fn resumir_cambios(anterior: Option<&Value>, nuevo: Option<&Value>) -> Vec<Cambio> {
    let vacio = serde_json::Map::new();
    let objeto = |v: Option<&Value>| match v {
        Some(Value::Object(m)) => m.clone(),
        _ => vacio.clone(),
    };
    let (a, n) = (objeto(anterior), objeto(nuevo));
    let mut campos: Vec<&String> = a.keys().chain(n.keys()).collect();
    campos.sort();
    campos.dedup();
    campos
        .into_iter()
        .filter_map(|campo| {
            let (va, vn) = (a.get(campo), n.get(campo));
            if anterior.is_some() && nuevo.is_some() && va == vn {
                return None;
            }
            let mostrar = |v: Option<&Value>| {
                let t = v.and_then(texto);
                if es_sensible(campo) {
                    t.map(|_| OCULTO.to_owned())
                } else {
                    t
                }
            };
            Some(Cambio {
                campo: campo.clone(),
                anterior: mostrar(va),
                nuevo: mostrar(vn),
            })
        })
        .collect()
}

/// Filtro de código HTTP: exacto (`404`) o por clase (`5xx`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct RangoEstado {
    pub min: i16,
    pub max: i16,
}

impl std::str::FromStr for RangoEstado {
    type Err = ErrorDominio;
    fn from_str(s: &str) -> Resultado<Self> {
        let s = s.trim().to_lowercase();
        let error = || ErrorDominio::en("estado_http", "Usa un código (404) o una clase (5xx)");
        if let Some(clase) = s.strip_suffix("xx") {
            let c: i16 = clase.parse().map_err(|_| error())?;
            return if (1..=5).contains(&c) {
                Ok(RangoEstado {
                    min: c * 100,
                    max: c * 100 + 99,
                })
            } else {
                Err(error())
            };
        }
        let n: i16 = s.parse().map_err(|_| error())?;
        if (100..=599).contains(&n) {
            Ok(RangoEstado { min: n, max: n })
        } else {
            Err(error())
        }
    }
}

#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct FiltroSolicitudes {
    pub metodo: Option<String>,
    pub estado: Option<RangoEstado>,
    pub usuario: Option<UsuarioId>,
    pub desde: Option<NaiveDate>,
    pub hasta: Option<NaiveDate>,
}

/// Un renglón del registro de solicitudes. Sin IP ni agente de usuario.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Solicitud {
    pub id: Uuid,
    pub request_id: Uuid,
    pub metodo: String,
    pub ruta: String,
    pub estado_http: i16,
    pub duracion_ms: i32,
    pub usuario_id: Option<UsuarioId>,
    pub usuario_correo: Option<String>,
    pub rol: Option<String>,
    pub fecha: DateTime<Utc>,
}

/// Resultado de recalcular la cadena de hashes (RF-ADM-02).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct VerificacionBitacora {
    pub total: i64,
    /// Filas cuyo hash no corresponde a su contenido o no apunta a la anterior.
    pub rotos: i64,
    pub primer_roto: Option<i64>,
}

pub trait RepoBitacora {
    fn listar_bitacora(
        &mut self,
        filtro: &FiltroBitacora,
        pag: Paginacion,
    ) -> impl Future<Output = ResultadoInfra<Pagina<EventoBitacora>>> + Send;
    fn entidades_bitacora(&mut self) -> impl Future<Output = ResultadoInfra<Vec<String>>> + Send;
    fn verificar_bitacora(&mut self) -> impl Future<Output = ResultadoInfra<VerificacionBitacora>> + Send;
    fn listar_solicitudes(
        &mut self,
        filtro: &FiltroSolicitudes,
        pag: Paginacion,
    ) -> impl Future<Output = ResultadoInfra<Pagina<Solicitud>>> + Send;
}

// ---------------------------------------------------------------------
// Tarifas y catálogos
// ---------------------------------------------------------------------

enum_bd! {
    pub enum UnidadCobro {
        Pesos => "MXN",
        Uma => "UMA",
    }
}

/// Una versión de tarifa. `hasta` es exclusivo (como `daterange '[)'`); `None` = abierta.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Tarifa {
    pub id: i64,
    pub tipo_tramite: TipoTramite,
    pub concepto: String,
    pub monto: Dinero,
    pub unidad_cobro: UnidadCobro,
    pub desde: NaiveDate,
    pub hasta: Option<NaiveDate>,
}

impl Tarifa {
    pub fn vigente(&self, hoy: NaiveDate) -> bool {
        self.desde <= hoy && self.hasta.is_none_or(|h| hoy < h)
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct NuevaTarifa {
    pub tipo_tramite: TipoTramite,
    pub concepto: String,
    pub monto: Dinero,
    pub unidad_cobro: UnidadCobro,
    pub desde: NaiveDate,
}

impl NuevaTarifa {
    pub fn nueva(
        tipo_tramite: TipoTramite,
        concepto: &str,
        monto: Dinero,
        unidad_cobro: UnidadCobro,
        desde: NaiveDate,
        hoy: NaiveDate,
    ) -> Resultado<Self> {
        let concepto = concepto.split_whitespace().collect::<Vec<_>>().join(" ");
        if concepto.is_empty() || concepto.chars().count() > 120 {
            return Err(ErrorDominio::en(
                "concepto",
                "El concepto es obligatorio (hasta 120 caracteres)",
            ));
        }
        // La historia no se reescribe: una tarifa nueva rige de hoy en adelante.
        if desde < hoy {
            return Err(ErrorDominio::en(
                "vigente_desde",
                "La vigencia no puede empezar antes de hoy",
            ));
        }
        Ok(NuevaTarifa {
            tipo_tramite,
            concepto,
            monto,
            unidad_cobro,
            desde,
        })
    }

    /// RF-ADM-01: dadas las versiones que se traslapan con `[desde, ∞)`, decide
    /// cuál cerrar. Solo se acepta cerrar UNA versión que empezó antes; una
    /// versión que inicia el mismo día o después sería reescribir lo programado.
    pub fn version_a_cerrar(&self, traslapadas: &[Tarifa]) -> Resultado<Option<i64>> {
        match traslapadas {
            [] => Ok(None),
            [anterior] if anterior.desde < self.desde => Ok(Some(anterior.id)),
            _ => Err(ErrorDominio::Conflicto(
                "Ya hay una versión de esta tarifa que inicia en esa fecha o después".into(),
            )),
        }
    }
}

enum_bd! {
    /// Catálogos que el administrador consulta (lista blanca: nada de nombres de tabla del cliente).
    pub enum Catalogo {
        Tarifa => "tarifa",
        TipoDocumento => "tipo_documento",
        RequisitoTramite => "requisito_tramite",
        TipologiaConstruccion => "tipologia_construccion",
        ValorConstruccion => "valor_construccion",
        Coeficiente => "coeficiente",
        DiaInhabil => "dia_inhabil",
        ProveedorServicio => "proveedor_servicio",
    }
}

impl Catalogo {
    pub fn nombre(self) -> &'static str {
        match self {
            Catalogo::Tarifa => "Tarifas",
            Catalogo::TipoDocumento => "Tipos de documento",
            Catalogo::RequisitoTramite => "Requisitos por trámite",
            Catalogo::TipologiaConstruccion => "Tipologías de construcción",
            Catalogo::ValorConstruccion => "Valores unitarios de construcción",
            Catalogo::Coeficiente => "Coeficientes de mérito y demérito",
            Catalogo::DiaInhabil => "Días inhábiles",
            Catalogo::ProveedorServicio => "Proveedores de servicios",
        }
    }
}

/// Contenido genérico de un catálogo para pintarlo como tabla.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct TablaCatalogo {
    pub columnas: Vec<String>,
    pub filas: Vec<Vec<Option<String>>>,
    pub total: i64,
}

impl TablaCatalogo {
    /// Arma la tabla en el orden de las columnas; los valores sensibles se ocultan.
    pub fn desde_objetos(columnas: Vec<String>, objetos: &[Value], total: i64) -> Self {
        let filas = objetos
            .iter()
            .map(|o| {
                columnas
                    .iter()
                    .map(|c| {
                        let v = o.get(c).and_then(texto);
                        if es_sensible(c) {
                            v.map(|_| OCULTO.to_owned())
                        } else {
                            v
                        }
                    })
                    .collect()
            })
            .collect();
        TablaCatalogo { columnas, filas, total }
    }
}

pub trait RepoTarifas {
    fn listar_tarifas(
        &mut self,
        tipo: Option<TipoTramite>,
        vigentes_en: Option<NaiveDate>,
        pag: Paginacion,
    ) -> impl Future<Output = ResultadoInfra<Pagina<Tarifa>>> + Send;
    fn tarifas_vigentes(&mut self, hoy: NaiveDate) -> impl Future<Output = ResultadoInfra<Vec<Tarifa>>> + Send;
    /// Versiones del mismo concepto que se traslapan con `[desde, ∞)`, bloqueadas
    /// para que dos publicaciones simultáneas no choquen.
    fn traslapadas(
        &mut self,
        tipo: TipoTramite,
        concepto: &str,
        desde: NaiveDate,
    ) -> impl Future<Output = ResultadoInfra<Vec<Tarifa>>> + Send;
    fn cerrar_tarifa(&mut self, id: i64, hasta: NaiveDate) -> impl Future<Output = ResultadoInfra<()>> + Send;
    fn crear_tarifa(&mut self, t: &NuevaTarifa) -> impl Future<Output = ResultadoInfra<Tarifa>> + Send;
    fn catalogos(&mut self) -> impl Future<Output = ResultadoInfra<Vec<(Catalogo, i64)>>> + Send;
    fn filas_catalogo(
        &mut self,
        catalogo: Catalogo,
        pag: Paginacion,
    ) -> impl Future<Output = ResultadoInfra<TablaCatalogo>> + Send;
}

// ---------------------------------------------------------------------
// Panel
// ---------------------------------------------------------------------

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ConteoRolEstado {
    /// Clave del rol.
    pub rol: String,
    pub estado: EstadoCuenta,
    pub total: i64,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ConteoDia {
    pub fecha: NaiveDate,
    pub total: i64,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ResumenSolicitudes {
    pub total: i64,
    pub errores_5xx: i64,
    pub p95_ms: Option<i32>,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ConteoEntidad {
    pub entidad: String,
    pub total: i64,
}

pub trait RepoPanel {
    fn usuarios_por_rol_estado(&mut self) -> impl Future<Output = ResultadoInfra<Vec<ConteoRolEstado>>> + Send;
    /// Serie diaria (con ceros) de los últimos `dias` días legales, terminando hoy.
    fn altas_por_dia(&mut self, dias: i32) -> impl Future<Output = ResultadoInfra<Vec<ConteoDia>>> + Send;
    fn solicitudes_24h(&mut self) -> impl Future<Output = ResultadoInfra<ResumenSolicitudes>> + Send;
    fn eventos_por_entidad(&mut self, dias: i32) -> impl Future<Output = ResultadoInfra<Vec<ConteoEntidad>>> + Send;
}

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn cambio_de_permisos_respeta_separacion_de_funciones() {
        let v = |xs: &[&str]| xs.iter().map(|x| x.to_string()).collect::<Vec<_>>();
        let existentes = v(&["usuario:administrar:todos", "bitacora:leer:todos", "tramite:ver:todos"]);
        let actuales = v(&["usuario:administrar:todos", "bitacora:leer:todos"]);
        assert!(
            cambio_permisos(
                Rol::Administrador,
                true,
                &v(&["usuario:administrar:todos", "tramite:ver:todos"]),
                &actuales,
                &existentes
            )
            .is_err()
        );
        assert!(
            cambio_permisos(
                Rol::Administrador,
                true,
                &v(&["bitacora:leer:todos"]),
                &actuales,
                &existentes
            )
            .is_err()
        );
        assert!(
            cambio_permisos(
                Rol::Administrador,
                false,
                &v(&["bitacora:leer:todos"]),
                &actuales,
                &existentes
            )
            .is_ok(),
            "un rol creado con base ADM sí puede quedarse sin usuario:administrar"
        );
        assert!(cambio_permisos(Rol::Ventanilla, false, &v(&["no:existe:nada"]), &[], &existentes).is_err());
        let (a, q) = cambio_permisos(
            Rol::Ventanilla,
            true,
            &v(&["tramite:ver:todos", " tramite:ver:todos"]),
            &actuales,
            &existentes,
        )
        .unwrap();
        assert_eq!((a, q), (v(&["tramite:ver:todos"]), actuales));
    }
    use crate::compartido::PersonaId;
    use serde_json::json;

    fn actor(id: i64) -> Actor {
        Actor {
            usuario_id: UsuarioId(id),
            persona_id: PersonaId(id),
            rol: Rol::Administrador,
        }
    }

    fn objetivo(id: i64) -> Objetivo {
        Objetivo {
            id: UsuarioId(id),
            rol: "VEN".into(),
            estado: EstadoUsuario::Verificada,
            bloqueado_hasta: None,
            tiene_totp: true,
            tiene_notaria: false,
        }
    }

    #[test]
    fn paginacion_con_limites() {
        let p = Paginacion::nueva(None, None).unwrap();
        assert_eq!((p.limite(), p.desplazamiento()), (20, 0));
        let p = Paginacion::nueva(Some(3), Some(50)).unwrap();
        assert_eq!(p.desplazamiento(), 100);
        assert!(Paginacion::nueva(Some(0), None).is_err());
        assert!(Paginacion::nueva(None, Some(101)).is_err());
        assert!(Paginacion::nueva(None, Some(0)).is_err());
    }

    /// RF-ADM-01: nadie se cambia el rol ni se bloquea a sí mismo.
    #[test]
    fn rf_adm_01_no_a_si_mismo() {
        assert!(matches!(
            validar_cambio_rol(&actor(1), &objetivo(1), "DIR", Rol::Director),
            Err(ErrorDominio::Conflicto(_))
        ));
        assert!(matches!(
            validar_bloqueo(&actor(1), &objetivo(1)),
            Err(ErrorDominio::Conflicto(_))
        ));
        assert!(validar_cambio_rol(&actor(1), &objetivo(2), "DIR", Rol::Director).is_ok());
        assert!(validar_bloqueo(&actor(1), &objetivo(2)).is_ok());
    }

    #[test]
    fn rf_adm_01_roles_creados() {
        let r = NuevoRol::nuevo(" sup ", "VEN", "  Supervisor   de ventanilla ", Some("")).unwrap();
        assert_eq!(
            (r.clave.as_str(), r.base, r.nombre.as_str(), r.descripcion),
            ("SUP", Rol::Ventanilla, "Supervisor de ventanilla", None)
        );
        for (clave, base) in [
            ("VEN", "VEN"),
            ("S1P", "VEN"),
            ("SUPE", "VEN"),
            ("SUP", "CIU"),
            ("SUP", "XYZ"),
        ] {
            assert!(
                NuevoRol::nuevo(clave, base, "Supervisor", None).is_err(),
                "{clave}/{base}"
            );
        }
        let mut rol = RolConPermisos {
            clave: "SUP".into(),
            base: Rol::Ventanilla,
            nombre: "Supervisor".into(),
            descripcion: None,
            permisos: vec![],
            usuarios: 0,
        };
        assert!(validar_baja_rol(&rol).is_ok());
        rol.usuarios = 2;
        assert!(validar_baja_rol(&rol).is_err(), "con cuentas");
        rol.clave = "VEN".into();
        rol.usuarios = 0;
        assert!(validar_baja_rol(&rol).is_err(), "de sistema");
    }

    #[test]
    fn rol_igual_o_notaria_sin_notaria() {
        assert!(validar_cambio_rol(&actor(1), &objetivo(2), "VEN", Rol::Ventanilla).is_err());
        assert!(matches!(
            validar_cambio_rol(&actor(1), &objetivo(2), "NOT", Rol::Notaria),
            Err(ErrorDominio::Validacion { campo: "rol", .. })
        ));
    }

    #[test]
    fn desbloqueo_y_totp() {
        let ahora = DateTime::<Utc>::from_timestamp(1_800_000_000, 0).unwrap();
        let mut o = objetivo(2);
        assert!(validar_desbloqueo(&o, ahora).is_err());
        o.bloqueado_hasta = Some(ahora + chrono::Duration::minutes(5));
        assert!(validar_desbloqueo(&o, ahora).is_ok(), "quita el bloqueo temporal");
        o.bloqueado_hasta = None;
        o.estado = EstadoUsuario::Bloqueada;
        assert!(validar_desbloqueo(&o, ahora).is_ok());
        assert!(validar_bloqueo(&actor(1), &o).is_err(), "ya bloqueada");
        assert!(validar_reinicio_totp(&o).is_ok());
        o.tiene_totp = false;
        assert!(validar_reinicio_totp(&o).is_err());
    }

    #[test]
    fn motivo_recortado() {
        assert_eq!(
            Motivo::nuevo("  abuso   de  cuenta ").unwrap().as_str(),
            "abuso de cuenta"
        );
        assert!(Motivo::nuevo(" no ").is_err());
        assert!(Motivo::nuevo(&"x".repeat(501)).is_err());
    }

    /// RF-ADM-02: la bitácora nunca muestra hashes ni secretos.
    #[test]
    fn rf_adm_02_cambios_sin_secretos() {
        let antes = json!({"usuario_id": 7, "estado": "verificada", "password_hash": "$argon2id$v=19$x",
                           "totp_secreto_cifrado": "\\xdeadbeef", "intentos_fallidos": 0});
        let despues = json!({"usuario_id": 7, "estado": "bloqueada", "password_hash": "$argon2id$v=19$y",
                             "totp_secreto_cifrado": null, "intentos_fallidos": 0});
        let cambios = resumir_cambios(Some(&antes), Some(&despues));
        let campos: Vec<_> = cambios.iter().map(|c| c.campo.as_str()).collect();
        assert_eq!(campos, ["estado", "password_hash", "totp_secreto_cifrado"]);
        let texto = format!("{cambios:?}");
        assert!(!texto.contains("argon2") && !texto.contains("deadbeef"));
        assert_eq!(cambios[2].anterior.as_deref(), Some(OCULTO));
        assert_eq!(cambios[2].nuevo, None);
        assert_eq!(cambios[0].nuevo.as_deref(), Some("bloqueada"));
    }

    #[test]
    fn insert_lista_todos_los_campos() {
        let cambios = resumir_cambios(None, Some(&json!({"monto": 969.98, "concepto": "Cédula"})));
        assert_eq!(cambios.len(), 2);
        assert_eq!(cambios[1].nuevo.as_deref(), Some("969.98"));
    }

    #[test]
    fn rango_de_estado_http() {
        assert_eq!(
            "5xx".parse::<RangoEstado>().unwrap(),
            RangoEstado { min: 500, max: 599 }
        );
        assert_eq!(
            "404".parse::<RangoEstado>().unwrap(),
            RangoEstado { min: 404, max: 404 }
        );
        assert!("9xx".parse::<RangoEstado>().is_err());
        assert!("abc".parse::<RangoEstado>().is_err());
    }

    fn tarifa(id: i64, desde: &str, hasta: Option<&str>) -> Tarifa {
        Tarifa {
            id,
            tipo_tramite: TipoTramite::Cedula,
            concepto: "Cédula catastral".into(),
            monto: "969.98".parse().unwrap(),
            unidad_cobro: UnidadCobro::Pesos,
            desde: desde.parse().unwrap(),
            hasta: hasta.map(|h| h.parse().unwrap()),
        }
    }

    /// RF-ADM-01: una tarifa nueva cierra la anterior; nunca la reescribe.
    #[test]
    fn rf_adm_01_version_de_tarifa() {
        let hoy: NaiveDate = "2026-11-13".parse().unwrap();
        let nueva = |desde: &str| {
            NuevaTarifa::nueva(
                TipoTramite::Cedula,
                " Cédula  catastral ",
                "1000.00".parse().unwrap(),
                UnidadCobro::Pesos,
                desde.parse().unwrap(),
                hoy,
            )
        };
        assert!(nueva("2026-11-12").is_err(), "no retroactiva");
        let n = nueva("2026-11-13").unwrap();
        assert_eq!(n.concepto, "Cédula catastral");
        assert_eq!(n.version_a_cerrar(&[]).unwrap(), None);
        assert_eq!(n.version_a_cerrar(&[tarifa(1, "2026-01-01", None)]).unwrap(), Some(1));
        assert!(n.version_a_cerrar(&[tarifa(1, "2026-11-13", None)]).is_err());
        assert!(
            n.version_a_cerrar(&[
                tarifa(1, "2026-01-01", Some("2026-12-01")),
                tarifa(2, "2026-12-01", None)
            ])
            .is_err()
        );
        let t = tarifa(1, "2026-01-01", Some("2026-11-13"));
        assert!(t.vigente("2026-11-12".parse().unwrap()) && !t.vigente(hoy));
    }

    #[test]
    fn catalogo_en_orden_y_sin_secretos() {
        let t = TablaCatalogo::desde_objetos(
            vec!["clave".into(), "nombre".into(), "token_api".into()],
            &[json!({"nombre": "INE", "clave": "INE", "token_api": "s3cr3t"})],
            1,
        );
        assert_eq!(
            t.filas,
            vec![vec![Some("INE".into()), Some("INE".into()), Some(OCULTO.into())]]
        );
    }
}
