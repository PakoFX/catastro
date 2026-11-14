//! Casos de uso de administración. Cada uno, una transacción con el actor
//! fijado (RLS y bitácora); las reglas viven en `catastro_core::administracion`.

use catastro_core::administracion::{
    self as adm, ConteoDia, ConteoEntidad, ConteoRolEstado, EventoBitacora, FiltroBitacora, FiltroSolicitudes,
    FiltroUsuarios, Motivo, NuevaTarifa, NuevoRol, Pagina, Paginacion, RepoAdministracion, RepoBitacora, RepoPanel,
    RepoTarifas, ResumenSolicitudes, RolConPermisos, Solicitud, TablaCatalogo, Tarifa, UsuarioDetalle, UsuarioResumen,
};
use catastro_core::catalogos::{DiaInhabil, RepoCatalogos, Requisito, TipoDocumento, puede_quitar_dia};
use catastro_core::compartido::{Resultado, UsuarioId};
use catastro_core::cuentas::RepoSesiones;
use catastro_core::puertos::{Almacen, Reloj, Transaccion};
use catastro_core::tramites::TipoTramite;
use catastro_core::{Contexto, ErrorDominio};
use serde_json::json;

const USUARIO: &str = "seguridad.usuario";
const ROL: &str = "seguridad.rol";

pub async fn listar_usuarios<A>(
    a: &A,
    ctx: &Contexto,
    f: &FiltroUsuarios,
    p: Paginacion,
) -> Resultado<Pagina<UsuarioResumen>>
where
    A: Almacen,
    A::Tx: RepoAdministracion,
{
    let mut tx = a.iniciar(ctx).await?;
    let r = tx.listar_usuarios(f, p).await?;
    tx.confirmar().await?;
    Ok(r)
}

pub async fn detalle_usuario<A>(a: &A, ctx: &Contexto, id: UsuarioId) -> Resultado<UsuarioDetalle>
where
    A: Almacen,
    A::Tx: RepoAdministracion,
{
    let mut tx = a.iniciar(ctx).await?;
    let r = tx
        .detalle_usuario(id)
        .await?
        .ok_or(ErrorDominio::NoEncontrado("usuario"))?;
    tx.confirmar().await?;
    Ok(r)
}

/// RF-ADM-01: cambia el rol y cierra sus sesiones (los permisos viejos no sobreviven).
pub async fn cambiar_rol<A>(a: &A, ctx: &Contexto, id: UsuarioId, clave: &str) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoAdministracion + RepoSesiones,
{
    let actor = ctx.actor()?;
    let mut tx = a.iniciar(ctx).await?;
    let o = tx.objetivo(id).await?.ok_or(ErrorDominio::NoEncontrado("usuario"))?;
    let rol = rol_por_clave(&mut tx, clave).await?;
    adm::validar_cambio_rol(actor, &o, &rol.clave, rol.base)?;
    tx.asignar_rol(id, &rol.clave).await?;
    tx.revocar_de_usuario(id).await?;
    tx.registrar_evento(
        "CAMBIAR_ROL",
        USUARIO,
        &id.to_string(),
        json!({ "rol_anterior": o.rol, "rol_nuevo": rol.clave }),
    )
    .await?;
    tx.confirmar().await?;
    Ok(())
}

/// RF-ADM-01: bloqueo administrativo con motivo; cierra sus sesiones.
pub async fn bloquear<A>(a: &A, ctx: &Contexto, id: UsuarioId, motivo: &Motivo) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoAdministracion + RepoSesiones,
{
    let actor = ctx.actor()?;
    let mut tx = a.iniciar(ctx).await?;
    let o = tx.objetivo(id).await?.ok_or(ErrorDominio::NoEncontrado("usuario"))?;
    adm::validar_bloqueo(actor, &o)?;
    tx.fijar_bloqueo(id, true).await?;
    tx.revocar_de_usuario(id).await?;
    tx.registrar_evento(
        "BLOQUEAR",
        USUARIO,
        &id.to_string(),
        json!({ "motivo": motivo.as_str() }),
    )
    .await?;
    tx.confirmar().await?;
    Ok(())
}

pub async fn desbloquear<A, T>(a: &A, reloj: &T, ctx: &Contexto, id: UsuarioId) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoAdministracion,
    T: Reloj,
{
    let mut tx = a.iniciar(ctx).await?;
    let o = tx.objetivo(id).await?.ok_or(ErrorDominio::NoEncontrado("usuario"))?;
    adm::validar_desbloqueo(&o, reloj.ahora())?;
    tx.fijar_bloqueo(id, false).await?;
    tx.registrar_evento("DESBLOQUEAR", USUARIO, &id.to_string(), json!({}))
        .await?;
    tx.confirmar().await?;
    Ok(())
}

/// RF-CTA-08: quita el segundo factor para que el personal lo vuelva a enrolar.
pub async fn reiniciar_totp<A>(a: &A, ctx: &Contexto, id: UsuarioId) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoAdministracion + RepoSesiones,
{
    let mut tx = a.iniciar(ctx).await?;
    let o = tx.objetivo(id).await?.ok_or(ErrorDominio::NoEncontrado("usuario"))?;
    adm::validar_reinicio_totp(&o)?;
    tx.quitar_totp(id).await?;
    tx.revocar_de_usuario(id).await?;
    tx.registrar_evento("REINICIAR_TOTP", USUARIO, &id.to_string(), json!({}))
        .await?;
    tx.confirmar().await?;
    Ok(())
}

/// RF-ADM-01: reemplaza los permisos de un rol. Aplica desde el siguiente request
/// (los permisos se leen en cada uno).
pub async fn fijar_permisos<A>(a: &A, ctx: &Contexto, clave: &str, permisos: &[String]) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoAdministracion,
{
    let mut tx = a.iniciar(ctx).await?;
    let existentes: Vec<String> = tx.permisos_existentes().await?.into_iter().map(|p| p.permiso).collect();
    let rol = rol_por_clave(&mut tx, clave).await?;
    let actuales: Vec<String> = rol.permisos.iter().map(|p| p.permiso.clone()).collect();
    let (agregar, quitar) = adm::cambio_permisos(rol.base, rol.sistema(), permisos, &actuales, &existentes)?;
    if agregar.is_empty() && quitar.is_empty() {
        return Ok(());
    }
    tx.fijar_permisos(&rol.clave, &agregar, &quitar).await?;
    tx.registrar_evento(
        "PERMISOS_ROL",
        ROL,
        &rol.clave,
        json!({ "agregados": agregar, "quitados": quitar }),
    )
    .await?;
    tx.confirmar().await?;
    Ok(())
}

async fn rol_por_clave<T: RepoAdministracion>(tx: &mut T, clave: &str) -> Resultado<RolConPermisos> {
    let clave = clave.trim().to_uppercase();
    tx.roles()
        .await?
        .into_iter()
        .find(|r| r.clave == clave)
        .ok_or_else(|| ErrorDominio::en("rol", format!("No existe el rol {clave}")))
}

/// RF-ADM-01: crea un rol a partir de uno del personal, con sus permisos.
pub async fn crear_rol<A>(a: &A, ctx: &Contexto, nuevo: &NuevoRol, permisos: &[String]) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoAdministracion,
{
    let mut tx = a.iniciar(ctx).await?;
    let existentes: Vec<String> = tx.permisos_existentes().await?.into_iter().map(|p| p.permiso).collect();
    let (agregar, _) = adm::cambio_permisos(nuevo.base, false, permisos, &[], &existentes)?;
    if tx.roles().await?.iter().any(|r| r.clave == nuevo.clave) {
        return Err(ErrorDominio::Conflicto(format!("Ya existe el rol {}", nuevo.clave)));
    }
    tx.crear_rol(nuevo).await?;
    tx.fijar_permisos(&nuevo.clave, &agregar, &[]).await?;
    tx.confirmar().await?;
    Ok(())
}

/// RF-ADM-01: borra un rol creado que ya no tiene cuentas.
pub async fn borrar_rol<A>(a: &A, ctx: &Contexto, clave: &str) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoAdministracion,
{
    let mut tx = a.iniciar(ctx).await?;
    let rol = rol_por_clave(&mut tx, clave).await?;
    adm::validar_baja_rol(&rol)?;
    tx.borrar_rol(&rol.clave).await?;
    tx.confirmar().await?;
    Ok(())
}

pub async fn permisos<A>(a: &A, ctx: &Contexto) -> Resultado<Vec<adm::PermisoDescrito>>
where
    A: Almacen,
    A::Tx: RepoAdministracion,
{
    let mut tx = a.iniciar(ctx).await?;
    let p = tx.permisos_existentes().await?;
    tx.confirmar().await?;
    Ok(p)
}

pub async fn roles<A>(a: &A, ctx: &Contexto) -> Resultado<Vec<RolConPermisos>>
where
    A: Almacen,
    A::Tx: RepoAdministracion,
{
    let mut tx = a.iniciar(ctx).await?;
    let r = tx.roles().await?;
    tx.confirmar().await?;
    Ok(r)
}

pub async fn bitacora<A>(a: &A, ctx: &Contexto, f: &FiltroBitacora, p: Paginacion) -> Resultado<Pagina<EventoBitacora>>
where
    A: Almacen,
    A::Tx: RepoBitacora,
{
    let mut tx = a.iniciar(ctx).await?;
    let r = tx.listar_bitacora(f, p).await?;
    tx.confirmar().await?;
    Ok(r)
}

pub async fn verificar_bitacora<A>(a: &A, ctx: &Contexto) -> Resultado<adm::VerificacionBitacora>
where
    A: Almacen,
    A::Tx: RepoBitacora,
{
    let mut tx = a.iniciar(ctx).await?;
    let r = tx.verificar_bitacora().await?;
    tx.confirmar().await?;
    Ok(r)
}

pub async fn entidades_bitacora<A>(a: &A, ctx: &Contexto) -> Resultado<Vec<String>>
where
    A: Almacen,
    A::Tx: RepoBitacora,
{
    let mut tx = a.iniciar(ctx).await?;
    let r = tx.entidades_bitacora().await?;
    tx.confirmar().await?;
    Ok(r)
}

pub async fn solicitudes<A>(a: &A, ctx: &Contexto, f: &FiltroSolicitudes, p: Paginacion) -> Resultado<Pagina<Solicitud>>
where
    A: Almacen,
    A::Tx: RepoBitacora,
{
    let mut tx = a.iniciar(ctx).await?;
    let r = tx.listar_solicitudes(f, p).await?;
    tx.confirmar().await?;
    Ok(r)
}

pub async fn tarifas<A>(
    a: &A,
    ctx: &Contexto,
    tipo: Option<catastro_core::tramites::TipoTramite>,
    vigentes_en: Option<chrono::NaiveDate>,
    p: Paginacion,
) -> Resultado<Pagina<Tarifa>>
where
    A: Almacen,
    A::Tx: RepoTarifas,
{
    let mut tx = a.iniciar(ctx).await?;
    let r = tx.listar_tarifas(tipo, vigentes_en, p).await?;
    tx.confirmar().await?;
    Ok(r)
}

pub async fn tarifas_vigentes<A, T>(a: &A, reloj: &T, ctx: &Contexto) -> Resultado<Vec<Tarifa>>
where
    A: Almacen,
    A::Tx: RepoTarifas,
    T: Reloj,
{
    let mut tx = a.iniciar(ctx).await?;
    let r = tx.tarifas_vigentes(reloj.hoy()).await?;
    tx.confirmar().await?;
    Ok(r)
}

/// RF-ADM-01: publica una versión nueva; la anterior solo se cierra (el historial queda).
pub async fn publicar_tarifa<A>(a: &A, ctx: &Contexto, nueva: &NuevaTarifa) -> Resultado<Tarifa>
where
    A: Almacen,
    A::Tx: RepoTarifas,
{
    let mut tx = a.iniciar(ctx).await?;
    let traslapadas = tx.traslapadas(nueva.tipo_tramite, &nueva.concepto, nueva.desde).await?;
    if let Some(id) = nueva.version_a_cerrar(&traslapadas)? {
        tx.cerrar_tarifa(id, nueva.desde).await?;
    }
    let t = tx.crear_tarifa(nueva).await?;
    tx.confirmar().await?;
    Ok(t)
}

pub async fn catalogos<A>(a: &A, ctx: &Contexto) -> Resultado<Vec<(adm::Catalogo, i64)>>
where
    A: Almacen,
    A::Tx: RepoTarifas,
{
    let mut tx = a.iniciar(ctx).await?;
    let r = tx.catalogos().await?;
    tx.confirmar().await?;
    Ok(r)
}

pub async fn catalogo<A>(a: &A, ctx: &Contexto, c: adm::Catalogo, p: Paginacion) -> Resultado<TablaCatalogo>
where
    A: Almacen,
    A::Tx: RepoTarifas,
{
    let mut tx = a.iniciar(ctx).await?;
    let r = tx.filas_catalogo(c, p).await?;
    tx.confirmar().await?;
    Ok(r)
}

/// Qué bloques del panel puede ver quien pregunta (según sus permisos).
pub struct BloquesPanel {
    pub usuarios: bool,
    pub actividad: bool,
}

pub struct ResumenPanel {
    pub usuarios: Option<(Vec<ConteoRolEstado>, Vec<ConteoDia>)>,
    pub solicitudes: Option<ResumenSolicitudes>,
    pub bitacora: Option<Vec<ConteoEntidad>>,
}

pub const DIAS_ALTAS: i32 = 30;
pub const DIAS_BITACORA: i32 = 7;

pub async fn panel<A>(a: &A, ctx: &Contexto, bloques: BloquesPanel) -> Resultado<ResumenPanel>
where
    A: Almacen,
    A::Tx: RepoPanel,
{
    let mut tx = a.iniciar(ctx).await?;
    let usuarios = if bloques.usuarios {
        Some((tx.usuarios_por_rol_estado().await?, tx.altas_por_dia(DIAS_ALTAS).await?))
    } else {
        None
    };
    let (solicitudes, bitacora) = if bloques.actividad {
        (
            Some(tx.solicitudes_24h().await?),
            Some(tx.eventos_por_entidad(DIAS_BITACORA).await?),
        )
    } else {
        (None, None)
    };
    tx.confirmar().await?;
    Ok(ResumenPanel {
        usuarios,
        solicitudes,
        bitacora,
    })
}

/// Una edición de catálogo (RF-ADM-01). Cada una en su transacción, con bitácora por trigger.
pub enum EdicionCatalogo {
    AgregarDia(DiaInhabil),
    QuitarDia(chrono::NaiveDate),
    CrearTipoDocumento(TipoDocumento),
    EditarTipoDocumento(TipoDocumento),
    GuardarRequisito(Requisito),
    QuitarRequisito(TipoTramite, String),
}

pub async fn editar_catalogo<A, T>(a: &A, reloj: &T, ctx: &Contexto, e: EdicionCatalogo) -> Resultado<()>
where
    A: Almacen,
    A::Tx: RepoCatalogos,
    T: Reloj,
{
    use EdicionCatalogo as E;
    let mut tx = a.iniciar(ctx).await?;
    let (hecho, si_no) = match &e {
        E::AgregarDia(d) => (
            tx.agregar_dia(d).await?,
            ErrorDominio::Conflicto("Esa fecha ya es inhábil".into()),
        ),
        E::QuitarDia(f) => {
            puede_quitar_dia(*f, reloj.hoy())?;
            (tx.quitar_dia(*f).await?, ErrorDominio::NoEncontrado("día inhábil"))
        }
        E::CrearTipoDocumento(t) => (
            tx.crear_tipo_documento(t).await?,
            ErrorDominio::Conflicto(format!("Ya existe el tipo de documento {}", t.clave)),
        ),
        E::EditarTipoDocumento(t) => (
            tx.editar_tipo_documento(t).await?,
            ErrorDominio::NoEncontrado("tipo de documento"),
        ),
        E::GuardarRequisito(r) => (
            tx.guardar_requisito(r).await?,
            ErrorDominio::en("documento", "Ese tipo de documento no existe"),
        ),
        E::QuitarRequisito(t, d) => (
            tx.quitar_requisito(*t, d).await?,
            ErrorDominio::NoEncontrado("requisito"),
        ),
    };
    if !hecho {
        return Err(si_no);
    }
    tx.confirmar().await?;
    Ok(())
}
