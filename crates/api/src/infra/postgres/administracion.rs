//! Repos de administración (RF-ADM) sobre la transacción: usuarios, roles,
//! bitácora, registro de solicitudes, tarifas, catálogos y panel.
//! Los usuarios se leen de `seguridad.v_usuario_admin` (sin hash ni secreto TOTP).

use catastro_core::administracion::{
    Catalogo, ConteoDia, ConteoEntidad, ConteoRolEstado, EstadoCuenta, EventoBitacora, FiltroBitacora,
    FiltroSolicitudes, FiltroUsuarios, NuevaTarifa, NuevoRol, Objetivo, Pagina, Paginacion, PermisoDescrito,
    RepoAdministracion, RepoBitacora, RepoPanel, RepoTarifas, ResumenSolicitudes, RolConPermisos, Solicitud,
    TablaCatalogo, Tarifa, UsuarioDetalle, UsuarioResumen, VerificacionBitacora,
};
use catastro_core::compartido::UsuarioId;
use catastro_core::cuentas::EstadoUsuario;
use catastro_core::puertos::{ErrorInfra, ResultadoInfra};
use catastro_core::tramites::TipoTramite;
use chrono::{DateTime, NaiveDate, Utc};
use rust_decimal::Decimal;
use serde_json::Value;

use super::{PgTx, infra};

fn parse<T: std::str::FromStr>(s: &str) -> ResultadoInfra<T>
where
    T::Err: std::error::Error + Send + Sync + 'static,
{
    s.parse::<T>().map_err(ErrorInfra::de)
}

struct FilaUsuario {
    usuario_id: i64,
    nombre: String,
    correo: String,
    rol: String,
    rol_nombre: String,
    estado: String,
    tiene_totp: bool,
    ultimo_acceso: Option<DateTime<Utc>>,
    creado_en: DateTime<Utc>,
}

impl TryFrom<FilaUsuario> for UsuarioResumen {
    type Error = ErrorInfra;
    fn try_from(f: FilaUsuario) -> ResultadoInfra<Self> {
        Ok(UsuarioResumen {
            id: UsuarioId(f.usuario_id),
            nombre: f.nombre,
            correo: f.correo,
            rol: f.rol,
            rol_nombre: f.rol_nombre,
            estado: parse(&f.estado)?,
            tiene_totp: f.tiene_totp,
            ultimo_acceso: f.ultimo_acceso,
            creado_en: f.creado_en,
        })
    }
}

impl RepoAdministracion for PgTx {
    async fn listar_usuarios(&mut self, f: &FiltroUsuarios, pag: Paginacion) -> ResultadoInfra<Pagina<UsuarioResumen>> {
        let q = f.q.as_deref().map(str::trim).filter(|q| !q.is_empty());
        let rol = f.rol.as_deref();
        let estado = f.estado.map(EstadoCuenta::as_str);
        // strpos en lugar de LIKE: lo que escriba el administrador no se interpreta como patrón.
        let total = sqlx::query_scalar!(
            r#"SELECT count(*) AS "n!" FROM seguridad.v_usuario_admin v
                WHERE ($1::text IS NULL OR strpos(lower(v.nombre || ' ' || v.correo), lower($1)) > 0)
                  AND ($2::text IS NULL OR v.rol = $2) AND ($3::text IS NULL OR v.estado = $3)"#,
            q,
            rol,
            estado
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        let filas = sqlx::query_as!(
            FilaUsuario,
            r#"SELECT v.usuario_id AS "usuario_id!", v.nombre AS "nombre!", v.correo AS "correo!", v.rol AS "rol!",
                      v.rol_nombre AS "rol_nombre!", v.estado AS "estado!", v.tiene_totp AS "tiene_totp!",
                      v.ultimo_acceso, v.creado_en AS "creado_en!"
                 FROM seguridad.v_usuario_admin v
                WHERE ($1::text IS NULL OR strpos(lower(v.nombre || ' ' || v.correo), lower($1)) > 0)
                  AND ($2::text IS NULL OR v.rol = $2) AND ($3::text IS NULL OR v.estado = $3)
                ORDER BY v.creado_en DESC, v.usuario_id DESC
                LIMIT $4 OFFSET $5"#,
            q,
            rol,
            estado,
            pag.limite(),
            pag.desplazamiento()
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        Ok(Pagina {
            elementos: filas
                .into_iter()
                .map(UsuarioResumen::try_from)
                .collect::<ResultadoInfra<_>>()?,
            total,
        })
    }

    async fn detalle_usuario(&mut self, id: UsuarioId) -> ResultadoInfra<Option<UsuarioDetalle>> {
        let Some(f) = sqlx::query!(
            r#"SELECT v.usuario_id AS "usuario_id!", v.nombre AS "nombre!", v.correo AS "correo!", v.rol AS "rol!",
                      v.rol_nombre AS "rol_nombre!", v.estado AS "estado!", v.tiene_totp AS "tiene_totp!",
                      v.ultimo_acceso, v.creado_en AS "creado_en!", v.correo_verificado AS "correo_verificado!",
                      v.celular_verificado AS "celular_verificado!", v.intentos_fallidos AS "intentos_fallidos!",
                      v.bloqueado_hasta,
                      (SELECT count(*) FROM seguridad.sesion s
                        WHERE s.usuario_id = v.usuario_id AND s.revocada_en IS NULL AND s.expira > now()
                          AND s.ultimo_uso > now() - interval '30 minutes') AS "sesiones_activas!",
                      ARRAY(SELECT rp.permiso FROM seguridad.rol_permiso rp JOIN seguridad.rol r USING (rol_id)
                             WHERE r.clave = v.rol ORDER BY rp.permiso) AS "permisos!"
                 FROM seguridad.v_usuario_admin v WHERE v.usuario_id = $1"#,
            id.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        else {
            return Ok(None);
        };
        let resumen = UsuarioResumen::try_from(FilaUsuario {
            usuario_id: f.usuario_id,
            nombre: f.nombre,
            correo: f.correo,
            rol: f.rol,
            rol_nombre: f.rol_nombre,
            estado: f.estado,
            tiene_totp: f.tiene_totp,
            ultimo_acceso: f.ultimo_acceso,
            creado_en: f.creado_en,
        })?;
        Ok(Some(UsuarioDetalle {
            resumen,
            correo_verificado: f.correo_verificado,
            celular_verificado: f.celular_verificado,
            intentos_fallidos: f.intentos_fallidos,
            bloqueado_hasta: f.bloqueado_hasta,
            sesiones_activas: f.sesiones_activas,
            permisos: f.permisos,
        }))
    }

    async fn objetivo(&mut self, id: UsuarioId) -> ResultadoInfra<Option<Objetivo>> {
        let Some(f) = sqlx::query!(
            r#"SELECT u.usuario_id, r.clave::text AS "rol!", u.estado::text AS "estado!", u.bloqueado_hasta,
                      u.totp_secreto_cifrado IS NOT NULL AS "tiene_totp!", u.notaria_id IS NOT NULL AS "tiene_notaria!"
                 FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
                WHERE u.usuario_id = $1
                  FOR UPDATE OF u"#,
            id.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        else {
            return Ok(None);
        };
        Ok(Some(Objetivo {
            id: UsuarioId(f.usuario_id),
            rol: f.rol,
            estado: parse::<EstadoUsuario>(&f.estado)?,
            bloqueado_hasta: f.bloqueado_hasta,
            tiene_totp: f.tiene_totp,
            tiene_notaria: f.tiene_notaria,
        }))
    }

    async fn asignar_rol(&mut self, id: UsuarioId, clave: &str) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE seguridad.usuario SET rol_id = (SELECT rol_id FROM seguridad.rol WHERE clave = $2)
              WHERE usuario_id = $1",
            id.0,
            clave
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn fijar_bloqueo(&mut self, id: UsuarioId, bloquear: bool) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE seguridad.usuario
                SET estado = CASE WHEN $2 THEN 'bloqueada'
                                  WHEN correo_verificado_en IS NOT NULL THEN 'verificada'
                                  ELSE 'pendiente' END::catalogo.estado_usuario,
                    intentos_fallidos = CASE WHEN $2 THEN intentos_fallidos ELSE 0 END,
                    bloqueado_hasta = CASE WHEN $2 THEN bloqueado_hasta END
              WHERE usuario_id = $1",
            id.0,
            bloquear
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn quitar_totp(&mut self, id: UsuarioId) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE seguridad.usuario SET totp_secreto_cifrado = NULL WHERE usuario_id = $1",
            id.0
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn roles(&mut self) -> ResultadoInfra<Vec<RolConPermisos>> {
        let roles = sqlx::query!(
            r#"SELECT r.rol_id, r.clave::text AS "clave!", r.base::text AS "base!", r.nombre, r.descripcion,
                      (SELECT count(*) FROM seguridad.usuario u WHERE u.rol_id = r.rol_id) AS "usuarios!"
                 FROM seguridad.rol r ORDER BY r.rol_id"#
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        let permisos = sqlx::query!(
            "SELECT rp.rol_id, p.permiso, p.descripcion
               FROM seguridad.rol_permiso rp JOIN seguridad.permiso p USING (permiso)
              ORDER BY rp.rol_id, p.permiso"
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        roles
            .into_iter()
            .map(|r| {
                Ok(RolConPermisos {
                    base: parse(&r.base)?,
                    clave: r.clave,
                    nombre: r.nombre,
                    descripcion: r.descripcion,
                    permisos: permisos
                        .iter()
                        .filter(|p| p.rol_id == r.rol_id)
                        .map(|p| PermisoDescrito {
                            permiso: p.permiso.clone(),
                            descripcion: p.descripcion.clone(),
                        })
                        .collect(),
                    usuarios: r.usuarios,
                })
            })
            .collect()
    }

    async fn permisos_existentes(&mut self) -> ResultadoInfra<Vec<PermisoDescrito>> {
        Ok(
            sqlx::query!("SELECT permiso, descripcion FROM seguridad.permiso ORDER BY permiso")
                .fetch_all(self.c())
                .await
                .map_err(infra)?
                .into_iter()
                .map(|p| PermisoDescrito {
                    permiso: p.permiso,
                    descripcion: p.descripcion,
                })
                .collect(),
        )
    }

    async fn crear_rol(&mut self, r: &NuevoRol) -> ResultadoInfra<()> {
        sqlx::query!(
            "INSERT INTO seguridad.rol (clave, base, nombre, descripcion) VALUES ($1, $2, $3, $4)",
            r.clave,
            r.base.as_str(),
            r.nombre,
            r.descripcion
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn borrar_rol(&mut self, clave: &str) -> ResultadoInfra<()> {
        sqlx::query!(
            "WITH r AS (SELECT rol_id FROM seguridad.rol WHERE clave = $1),
                  p AS (DELETE FROM seguridad.rol_permiso WHERE rol_id IN (SELECT rol_id FROM r))
             DELETE FROM seguridad.rol WHERE rol_id IN (SELECT rol_id FROM r)",
            clave
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn fijar_permisos(&mut self, clave: &str, agregar: &[String], quitar: &[String]) -> ResultadoInfra<()> {
        sqlx::query!(
            "DELETE FROM seguridad.rol_permiso
              WHERE rol_id = (SELECT rol_id FROM seguridad.rol WHERE clave = $1) AND permiso = ANY($2)",
            clave,
            quitar
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        sqlx::query!(
            "INSERT INTO seguridad.rol_permiso (rol_id, permiso)
             SELECT rol_id, unnest($2::text[]) FROM seguridad.rol WHERE clave = $1",
            clave,
            agregar
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn registrar_evento(
        &mut self,
        accion: &str,
        entidad: &str,
        entidad_id: &str,
        detalle: Value,
    ) -> ResultadoInfra<()> {
        // El hash lo calcula el trigger de la cadena; '\x00' solo llena el NOT NULL.
        sqlx::query!(
            r#"INSERT INTO auditoria.bitacora (usuario_id, request_id, accion, entidad, entidad_id, valor_nuevo, hash)
               VALUES (nullif(current_setting('app.usuario_id', true), '')::bigint,
                       nullif(current_setting('app.request_id', true), '')::uuid,
                       $1, $2, $3, $4, '\x00'::bytea)"#,
            accion,
            entidad,
            entidad_id,
            detalle
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }
}

impl RepoBitacora for PgTx {
    async fn listar_bitacora(&mut self, f: &FiltroBitacora, pag: Paginacion) -> ResultadoInfra<Pagina<EventoBitacora>> {
        let usuario = f.usuario.map(|u| u.0);
        let total = sqlx::query_scalar!(
            r#"SELECT count(*) AS "n!" FROM auditoria.bitacora b
                WHERE ($1::text IS NULL OR b.entidad = $1) AND ($2::text IS NULL OR b.accion = $2)
                  AND ($3::bigint IS NULL OR b.usuario_id = $3)
                  AND ($4::date IS NULL OR b.fecha_hora >= $4::date::timestamp AT TIME ZONE 'America/Mexico_City')
                  AND ($5::date IS NULL OR b.fecha_hora < ($5::date + 1)::timestamp AT TIME ZONE 'America/Mexico_City')
                  AND ($6::text IS NULL OR b.entidad_id = $6)"#,
            f.entidad,
            f.accion,
            usuario,
            f.desde,
            f.hasta,
            f.entidad_id
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        let filas = sqlx::query!(
            r#"SELECT b.bitacora_id, b.fecha_hora, b.usuario_id, u.correo::text AS usuario_correo, b.accion,
                      b.entidad, b.entidad_id, b.request_id, b.valor_anterior, b.valor_nuevo
                 FROM auditoria.bitacora b LEFT JOIN seguridad.usuario u ON u.usuario_id = b.usuario_id
                WHERE ($1::text IS NULL OR b.entidad = $1) AND ($2::text IS NULL OR b.accion = $2)
                  AND ($3::bigint IS NULL OR b.usuario_id = $3)
                  AND ($4::date IS NULL OR b.fecha_hora >= $4::date::timestamp AT TIME ZONE 'America/Mexico_City')
                  AND ($5::date IS NULL OR b.fecha_hora < ($5::date + 1)::timestamp AT TIME ZONE 'America/Mexico_City')
                  AND ($8::text IS NULL OR b.entidad_id = $8)
                ORDER BY b.bitacora_id DESC
                LIMIT $6 OFFSET $7"#,
            f.entidad,
            f.accion,
            usuario,
            f.desde,
            f.hasta,
            pag.limite(),
            pag.desplazamiento(),
            f.entidad_id
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        Ok(Pagina {
            elementos: filas
                .into_iter()
                .map(|b| EventoBitacora {
                    id: b.bitacora_id,
                    fecha: b.fecha_hora,
                    usuario_id: b.usuario_id.map(UsuarioId),
                    usuario_correo: b.usuario_correo,
                    accion: b.accion,
                    entidad: b.entidad,
                    entidad_id: b.entidad_id,
                    request_id: b.request_id,
                    anterior: b.valor_anterior,
                    nuevo: b.valor_nuevo,
                })
                .collect(),
            total,
        })
    }

    async fn entidades_bitacora(&mut self) -> ResultadoInfra<Vec<String>> {
        sqlx::query_scalar!("SELECT DISTINCT entidad FROM auditoria.bitacora ORDER BY entidad")
            .fetch_all(self.c())
            .await
            .map_err(infra)
    }

    async fn verificar_bitacora(&mut self) -> ResultadoInfra<VerificacionBitacora> {
        let v = sqlx::query!(
            r#"SELECT total AS "total!", rotos AS "rotos!", primer_roto FROM auditoria.verificar_bitacora()"#
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        Ok(VerificacionBitacora {
            total: v.total,
            rotos: v.rotos,
            primer_roto: v.primer_roto,
        })
    }

    async fn listar_solicitudes(
        &mut self,
        f: &FiltroSolicitudes,
        pag: Paginacion,
    ) -> ResultadoInfra<Pagina<Solicitud>> {
        let (min, max) = f.estado.map(|r| (r.min, r.max)).unzip();
        let usuario = f.usuario.map(|u| u.0);
        let metodo = f.metodo.as_deref().map(str::to_uppercase);
        let total = sqlx::query_scalar!(
            r#"SELECT count(*) AS "n!" FROM auditoria.registro_solicitud r
                WHERE ($1::text IS NULL OR r.metodo = $1)
                  AND ($2::smallint IS NULL OR r.estado BETWEEN $2 AND $3)
                  AND ($4::bigint IS NULL OR r.usuario_id = $4)
                  AND ($5::date IS NULL OR r.ocurrido_en >= $5::date::timestamp AT TIME ZONE 'America/Mexico_City')
                  AND ($6::date IS NULL OR r.ocurrido_en < ($6::date + 1)::timestamp AT TIME ZONE 'America/Mexico_City')"#,
            metodo,
            min,
            max,
            usuario,
            f.desde,
            f.hasta
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        let filas = sqlx::query!(
            r#"SELECT r.registro_id, r.request_id, r.metodo, r.ruta, r.estado, r.duracion_ms, r.usuario_id,
                      u.correo::text AS usuario_correo, r.rol, r.ocurrido_en
                 FROM auditoria.registro_solicitud r LEFT JOIN seguridad.usuario u ON u.usuario_id = r.usuario_id
                WHERE ($1::text IS NULL OR r.metodo = $1)
                  AND ($2::smallint IS NULL OR r.estado BETWEEN $2 AND $3)
                  AND ($4::bigint IS NULL OR r.usuario_id = $4)
                  AND ($5::date IS NULL OR r.ocurrido_en >= $5::date::timestamp AT TIME ZONE 'America/Mexico_City')
                  AND ($6::date IS NULL OR r.ocurrido_en < ($6::date + 1)::timestamp AT TIME ZONE 'America/Mexico_City')
                ORDER BY r.ocurrido_en DESC, r.registro_id DESC
                LIMIT $7 OFFSET $8"#,
            metodo,
            min,
            max,
            usuario,
            f.desde,
            f.hasta,
            pag.limite(),
            pag.desplazamiento()
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        Ok(Pagina {
            elementos: filas
                .into_iter()
                .map(|r| Solicitud {
                    id: r.registro_id,
                    request_id: r.request_id,
                    metodo: r.metodo,
                    ruta: r.ruta,
                    estado_http: r.estado,
                    duracion_ms: r.duracion_ms,
                    usuario_id: r.usuario_id.map(UsuarioId),
                    usuario_correo: r.usuario_correo,
                    rol: r.rol,
                    fecha: r.ocurrido_en,
                })
                .collect(),
            total,
        })
    }
}

struct FilaTarifa {
    tarifa_id: i64,
    tipo_tramite: String,
    concepto: String,
    monto: Decimal,
    unidad_cobro: String,
    desde: NaiveDate,
    hasta: Option<NaiveDate>,
}

impl TryFrom<FilaTarifa> for Tarifa {
    type Error = ErrorInfra;
    fn try_from(f: FilaTarifa) -> ResultadoInfra<Self> {
        Ok(Tarifa {
            id: f.tarifa_id,
            tipo_tramite: parse::<TipoTramite>(&f.tipo_tramite)?,
            concepto: f.concepto,
            monto: catastro_core::Dinero::nuevo(f.monto).map_err(ErrorInfra::de)?,
            unidad_cobro: parse(&f.unidad_cobro)?,
            desde: f.desde,
            hasta: f.hasta,
        })
    }
}

fn tarifas(filas: Vec<FilaTarifa>) -> ResultadoInfra<Vec<Tarifa>> {
    filas.into_iter().map(Tarifa::try_from).collect()
}

impl RepoTarifas for PgTx {
    async fn listar_tarifas(
        &mut self,
        tipo: Option<TipoTramite>,
        vigentes_en: Option<NaiveDate>,
        pag: Paginacion,
    ) -> ResultadoInfra<Pagina<Tarifa>> {
        let tipo = tipo.map(TipoTramite::as_str);
        let total = sqlx::query_scalar!(
            r#"SELECT count(*) AS "n!" FROM catalogo.tarifa t
                WHERE ($1::text IS NULL OR t.tipo_tramite::text = $1) AND ($2::date IS NULL OR t.vigencia @> $2::date)"#,
            tipo,
            vigentes_en
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        let filas = sqlx::query_as!(
            FilaTarifa,
            r#"SELECT t.tarifa_id, t.tipo_tramite::text AS "tipo_tramite!", t.concepto, t.monto, t.unidad_cobro,
                      lower(t.vigencia) AS "desde!", upper(t.vigencia) AS hasta
                 FROM catalogo.tarifa t
                WHERE ($1::text IS NULL OR t.tipo_tramite::text = $1) AND ($2::date IS NULL OR t.vigencia @> $2::date)
                ORDER BY t.tipo_tramite, t.concepto, lower(t.vigencia) DESC, t.tarifa_id DESC
                LIMIT $3 OFFSET $4"#,
            tipo,
            vigentes_en,
            pag.limite(),
            pag.desplazamiento()
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        Ok(Pagina {
            elementos: tarifas(filas)?,
            total,
        })
    }

    async fn tarifas_vigentes(&mut self, hoy: NaiveDate) -> ResultadoInfra<Vec<Tarifa>> {
        let filas = sqlx::query_as!(
            FilaTarifa,
            r#"SELECT t.tarifa_id, t.tipo_tramite::text AS "tipo_tramite!", t.concepto, t.monto, t.unidad_cobro,
                      lower(t.vigencia) AS "desde!", upper(t.vigencia) AS hasta
                 FROM catalogo.tarifa t
                WHERE t.vigencia @> $1::date
                ORDER BY t.tipo_tramite, t.concepto"#,
            hoy
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        tarifas(filas)
    }

    async fn traslapadas(
        &mut self,
        tipo: TipoTramite,
        concepto: &str,
        desde: NaiveDate,
    ) -> ResultadoInfra<Vec<Tarifa>> {
        // Serializa las publicaciones del mismo concepto: la segunda ve la versión que dejó la primera.
        sqlx::query!(
            "SELECT pg_advisory_xact_lock(hashtext('catalogo.tarifa|' || $1 || '|' || $2))",
            tipo.as_str(),
            concepto
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        let filas = sqlx::query_as!(
            FilaTarifa,
            r#"SELECT t.tarifa_id, t.tipo_tramite::text AS "tipo_tramite!", t.concepto, t.monto, t.unidad_cobro,
                      lower(t.vigencia) AS "desde!", upper(t.vigencia) AS hasta
                 FROM catalogo.tarifa t
                WHERE t.tipo_tramite::text = $1 AND t.concepto = $2 AND t.vigencia && daterange($3::date, NULL)
                ORDER BY lower(t.vigencia)
                  FOR UPDATE"#,
            tipo.as_str(),
            concepto,
            desde
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        tarifas(filas)
    }

    async fn cerrar_tarifa(&mut self, id: i64, hasta: NaiveDate) -> ResultadoInfra<()> {
        sqlx::query!(
            "UPDATE catalogo.tarifa SET vigencia = daterange(lower(vigencia), $2::date) WHERE tarifa_id = $1",
            id,
            hasta
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn crear_tarifa(&mut self, t: &NuevaTarifa) -> ResultadoInfra<Tarifa> {
        let fila = sqlx::query_as!(
            FilaTarifa,
            r#"INSERT INTO catalogo.tarifa (tipo_tramite, concepto, monto, unidad_cobro, vigencia)
               VALUES ($1::text::catalogo.tipo_tramite, $2, $3, $4, daterange($5::date, NULL))
               RETURNING tarifa_id, tipo_tramite::text AS "tipo_tramite!", concepto, monto, unidad_cobro,
                         lower(vigencia) AS "desde!", upper(vigencia) AS hasta"#,
            t.tipo_tramite.as_str(),
            t.concepto,
            t.monto.como_decimal(),
            t.unidad_cobro.as_str(),
            t.desde
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        Tarifa::try_from(fila)
    }

    async fn catalogos(&mut self) -> ResultadoInfra<Vec<(Catalogo, i64)>> {
        let filas = sqlx::query!(
            r#"SELECT 'tarifa' AS "clave!", count(*) AS "n!" FROM catalogo.tarifa
               UNION ALL SELECT 'tipo_documento', count(*) FROM catalogo.tipo_documento
               UNION ALL SELECT 'requisito_tramite', count(*) FROM catalogo.requisito_tramite
               UNION ALL SELECT 'tipologia_construccion', count(*) FROM catalogo.tipologia_construccion
               UNION ALL SELECT 'valor_construccion', count(*) FROM catalogo.valor_construccion
               UNION ALL SELECT 'coeficiente', count(*) FROM catalogo.coeficiente
               UNION ALL SELECT 'dia_inhabil', count(*) FROM catalogo.dia_inhabil
               UNION ALL SELECT 'proveedor_servicio', count(*) FROM catalogo.proveedor_servicio"#
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        filas.into_iter().map(|f| Ok((parse(&f.clave)?, f.n))).collect()
    }

    async fn filas_catalogo(&mut self, catalogo: Catalogo, pag: Paginacion) -> ResultadoInfra<TablaCatalogo> {
        let tabla = catalogo.as_str();
        let columnas = sqlx::query_scalar!(
            r#"SELECT column_name::text AS "c!" FROM information_schema.columns
                WHERE table_schema = 'catalogo' AND table_name = $1 ORDER BY ordinal_position"#,
            tabla
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        // Única consulta dinámica del módulo: el nombre de tabla sale de la lista blanca
        // `Catalogo` (nunca del cliente) y los valores van como parámetros.
        let total: i64 = sqlx::query_scalar(&format!("SELECT count(*) FROM catalogo.{tabla}"))
            .fetch_one(self.c())
            .await
            .map_err(infra)?;
        let objetos: Vec<Value> = sqlx::query_scalar(&format!(
            "SELECT to_jsonb(t) FROM (SELECT * FROM catalogo.{tabla} ORDER BY 1, 2 LIMIT $1 OFFSET $2) t"
        ))
        .bind(pag.limite())
        .bind(pag.desplazamiento())
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        Ok(TablaCatalogo::desde_objetos(columnas, &objetos, total))
    }
}

impl RepoPanel for PgTx {
    async fn usuarios_por_rol_estado(&mut self) -> ResultadoInfra<Vec<ConteoRolEstado>> {
        let filas = sqlx::query!(
            r#"SELECT v.rol AS "rol!", v.estado AS "estado!", count(*) AS "total!"
                 FROM seguridad.v_usuario_admin v GROUP BY 1, 2 ORDER BY 1, 2"#
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        filas
            .into_iter()
            .map(|f| {
                Ok(ConteoRolEstado {
                    rol: f.rol,
                    estado: parse(&f.estado)?,
                    total: f.total,
                })
            })
            .collect()
    }

    async fn altas_por_dia(&mut self, dias: i32) -> ResultadoInfra<Vec<ConteoDia>> {
        let filas = sqlx::query!(
            r#"WITH hoy AS (SELECT (now() AT TIME ZONE 'America/Mexico_City')::date AS d)
               SELECT dia::date AS "fecha!", count(u.usuario_id) AS "total!"
                 FROM hoy, generate_series(hoy.d - ($1::int - 1), hoy.d, interval '1 day') AS dia
                 LEFT JOIN seguridad.usuario u
                   ON u.creado_en >= dia AT TIME ZONE 'America/Mexico_City'
                  AND u.creado_en < (dia + interval '1 day') AT TIME ZONE 'America/Mexico_City'
                GROUP BY dia ORDER BY dia"#,
            dias
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        Ok(filas
            .into_iter()
            .map(|f| ConteoDia {
                fecha: f.fecha,
                total: f.total,
            })
            .collect())
    }

    async fn solicitudes_24h(&mut self) -> ResultadoInfra<ResumenSolicitudes> {
        let f = sqlx::query!(
            r#"SELECT count(*) AS "total!", count(*) FILTER (WHERE estado >= 500) AS "errores!",
                      percentile_disc(0.95) WITHIN GROUP (ORDER BY duracion_ms) AS p95
                 FROM auditoria.registro_solicitud WHERE ocurrido_en > now() - interval '24 hours'"#
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        Ok(ResumenSolicitudes {
            total: f.total,
            errores_5xx: f.errores,
            p95_ms: f.p95,
        })
    }

    async fn eventos_por_entidad(&mut self, dias: i32) -> ResultadoInfra<Vec<ConteoEntidad>> {
        let filas = sqlx::query!(
            r#"SELECT entidad, count(*) AS "total!" FROM auditoria.bitacora
                WHERE fecha_hora > now() - make_interval(days => $1)
                GROUP BY entidad ORDER BY 2 DESC, 1"#,
            dias
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        Ok(filas
            .into_iter()
            .map(|f| ConteoEntidad {
                entidad: f.entidad,
                total: f.total,
            })
            .collect())
    }
}
