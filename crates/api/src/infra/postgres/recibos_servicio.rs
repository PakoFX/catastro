//! `RepoRecibosServicio`: contratos y recibos de luz, agua y predial por predio
//! (`padron.v_recibos_predio`, que respeta el RLS de `cartografia.predio`).

use catastro_core::Dinero;
use catastro_core::compartido::{Pagina, PredioId, UsuarioId};
use catastro_core::puertos::{ErrorInfra, ResultadoInfra};
use catastro_core::recibos::{
    Contrato, ContratoId, DatosRecibo, LoteId, NuevoRecibo, Proveedor, Recibo, ReciboServicioId, RepoRecibosServicio,
    TipoServicio,
};
use chrono::NaiveDate;
use rust_decimal::Decimal;
use uuid::Uuid;

use super::tramites::enumerado;
use super::{PgTx, infra};

/// Fila de la vista con el periodo partido en fechas (`fin` exclusivo).
struct Fila {
    id: Option<i64>,
    servicio: String,
    proveedor: String,
    numero_cuenta: String,
    inicio: NaiveDate,
    fin: NaiveDate,
    fecha_emision: NaiveDate,
    fecha_limite: NaiveDate,
    consumo: Option<Decimal>,
    unidad: Option<String>,
    importe: Decimal,
    estado: String,
    pagado_en: Option<NaiveDate>,
    origen: String,
    con_archivo: bool,
}

impl TryFrom<Fila> for Recibo {
    type Error = ErrorInfra;
    fn try_from(f: Fila) -> ResultadoInfra<Recibo> {
        Ok(Recibo {
            id: f.id.map(ReciboServicioId),
            servicio: enumerado(&f.servicio)?,
            proveedor: f.proveedor,
            numero_cuenta: f.numero_cuenta,
            datos: DatosRecibo {
                periodo_inicio: f.inicio,
                periodo_fin: f.fin,
                fecha_emision: f.fecha_emision,
                fecha_limite: f.fecha_limite,
                consumo: f.consumo,
                importe: Dinero::nuevo(f.importe).map_err(ErrorInfra::de)?,
                estado: enumerado(&f.estado)?,
                pagado_en: f.pagado_en,
            },
            unidad: f.unidad,
            origen: enumerado(&f.origen)?,
            con_archivo: f.con_archivo,
        })
    }
}

impl RepoRecibosServicio for PgTx {
    async fn predio(&mut self, uuid: Uuid) -> ResultadoInfra<Option<PredioId>> {
        Ok(
            sqlx::query_scalar!("SELECT predio_id FROM cartografia.predio WHERE uuid_publico = $1", uuid)
                .fetch_optional(self.c())
                .await
                .map_err(infra)?
                .map(PredioId),
        )
    }

    async fn contratos(&mut self, predio: PredioId) -> ResultadoInfra<Vec<Contrato>> {
        sqlx::query!(
            r#"SELECT c.contrato_id, ps.servicio::text AS "servicio!", ps.clave, c.numero_cuenta
                 FROM padron.contrato_servicio c
                 JOIN catalogo.proveedor_servicio ps USING (proveedor_id)
                WHERE c.predio_id = $1 AND upper_inf(c.vigencia)
                ORDER BY ps.servicio, c.contrato_id"#,
            predio.0
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(|c| {
            Ok(Contrato {
                id: ContratoId(c.contrato_id),
                servicio: enumerado(&c.servicio)?,
                proveedor: c.clave,
                numero_cuenta: c.numero_cuenta,
            })
        })
        .collect()
    }

    async fn ultimos(&mut self, predio: PredioId) -> ResultadoInfra<Vec<Recibo>> {
        sqlx::query_as!(
            Fila,
            r#"SELECT DISTINCT ON (servicio)
                      recibo_servicio_id AS id, servicio::text AS "servicio!", proveedor AS "proveedor!",
                      numero_cuenta AS "numero_cuenta!", lower(periodo) AS "inicio!", upper(periodo) AS "fin!",
                      fecha_emision AS "fecha_emision!", fecha_limite AS "fecha_limite!", consumo, unidad,
                      importe AS "importe!", estado AS "estado!", pagado_en, origen AS "origen!",
                      archivo_key IS NOT NULL AS "con_archivo!"
                 FROM padron.v_recibos_predio
                WHERE predio_id = $1
                ORDER BY servicio, lower(periodo) DESC"#,
            predio.0
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(Recibo::try_from)
        .collect()
    }

    async fn recibos(
        &mut self,
        predio: PredioId,
        servicio: TipoServicio,
        pagina: Pagina,
    ) -> ResultadoInfra<(Vec<Recibo>, i64)> {
        let total = sqlx::query_scalar!(
            r#"SELECT count(*) AS "n!" FROM padron.v_recibos_predio WHERE predio_id = $1 AND servicio::text = $2"#,
            predio.0,
            servicio.as_str()
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        let filas = sqlx::query_as!(
            Fila,
            r#"SELECT recibo_servicio_id AS id, servicio::text AS "servicio!", proveedor AS "proveedor!",
                      numero_cuenta AS "numero_cuenta!", lower(periodo) AS "inicio!", upper(periodo) AS "fin!",
                      fecha_emision AS "fecha_emision!", fecha_limite AS "fecha_limite!", consumo, unidad,
                      importe AS "importe!", estado AS "estado!", pagado_en, origen AS "origen!",
                      archivo_key IS NOT NULL AS "con_archivo!"
                 FROM padron.v_recibos_predio
                WHERE predio_id = $1 AND servicio::text = $2
                ORDER BY lower(periodo) DESC, numero_cuenta
                LIMIT $3 OFFSET $4"#,
            predio.0,
            servicio.as_str(),
            pagina.limite(),
            pagina.desplazamiento()
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(Recibo::try_from)
        .collect::<ResultadoInfra<_>>()?;
        Ok((filas, total))
    }

    async fn proveedor(&mut self, clave: &str) -> ResultadoInfra<Option<Proveedor>> {
        sqlx::query!(
            r#"SELECT proveedor_id, clave, servicio::text AS "servicio!"
                 FROM catalogo.proveedor_servicio WHERE clave = $1 AND activo AND servicio <> 'predial'"#,
            clave
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .map(|p| {
            Ok(Proveedor {
                id: p.proveedor_id,
                clave: p.clave,
                servicio: enumerado(&p.servicio)?,
            })
        })
        .transpose()
    }

    async fn cuenta_valida(&mut self, proveedor: i16, cuenta: &str) -> ResultadoInfra<bool> {
        sqlx::query_scalar!(
            r#"SELECT $2 ~ formato_cuenta AS "ok!" FROM catalogo.proveedor_servicio WHERE proveedor_id = $1"#,
            proveedor,
            cuenta
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)
    }

    async fn contrato_por_cuenta(
        &mut self,
        proveedor: i16,
        cuenta: &str,
    ) -> ResultadoInfra<Option<(ContratoId, PredioId)>> {
        Ok(sqlx::query!(
            "SELECT contrato_id, predio_id FROM padron.contrato_servicio
              WHERE proveedor_id = $1 AND numero_cuenta = $2 AND upper_inf(vigencia)",
            proveedor,
            cuenta
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .map(|c| (ContratoId(c.contrato_id), PredioId(c.predio_id))))
    }

    async fn vincular(
        &mut self,
        predio: PredioId,
        proveedor: i16,
        cuenta: &str,
        titular: Option<&str>,
        usuario: UsuarioId,
    ) -> ResultadoInfra<ContratoId> {
        sqlx::query_scalar!(
            "INSERT INTO padron.contrato_servicio (predio_id, proveedor_id, numero_cuenta, titular_nombre, vinculado_por)
             VALUES ($1, $2, $3, $4, $5) RETURNING contrato_id",
            predio.0,
            proveedor,
            cuenta,
            titular,
            usuario.0
        )
        .fetch_one(self.c())
        .await
        .map(ContratoId)
        .map_err(infra)
    }

    async fn periodo_ocupado(
        &mut self,
        contrato: ContratoId,
        inicio: NaiveDate,
        fin: NaiveDate,
    ) -> ResultadoInfra<bool> {
        sqlx::query_scalar!(
            r#"SELECT EXISTS (SELECT 1 FROM padron.recibo_servicio
                               WHERE contrato_id = $1 AND periodo && daterange($2, $3)) AS "ocupado!""#,
            contrato.0,
            inicio,
            fin
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)
    }

    async fn registrar(&mut self, r: &NuevoRecibo) -> ResultadoInfra<ReciboServicioId> {
        let d = &r.datos;
        let (llave, sha) = r.archivo.as_ref().map(|(l, s)| (l.as_str(), s.as_slice())).unzip();
        sqlx::query_scalar!(
            "INSERT INTO padron.recibo_servicio
                 (contrato_id, periodo, fecha_emision, fecha_limite, consumo, importe, estado, pagado_en,
                  origen, lote_id, archivo_key, archivo_sha256)
             VALUES ($1, daterange($2, $3), $4, $5, $6, $7, $8::text::catalogo.estado_recibo, $9,
                     $10::text::catalogo.origen_recibo, $11, $12, $13)
             RETURNING recibo_servicio_id",
            r.contrato.0,
            d.periodo_inicio,
            d.periodo_fin,
            d.fecha_emision,
            d.fecha_limite,
            d.consumo,
            d.importe.como_decimal(),
            d.estado.as_str(),
            d.pagado_en,
            r.origen.as_str(),
            r.lote.map(|l| l.0),
            llave,
            sha
        )
        .fetch_one(self.c())
        .await
        .map(ReciboServicioId)
        .map_err(infra)
    }

    async fn lote_cargado(&mut self, sha256: &[u8; 32]) -> ResultadoInfra<bool> {
        sqlx::query_scalar!(
            r#"SELECT EXISTS (SELECT 1 FROM auditoria.lote_carga WHERE archivo_sha256 = $1) AS "si!""#,
            sha256.as_slice()
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)
    }

    async fn crear_lote(
        &mut self,
        proveedor: i16,
        sha256: &[u8; 32],
        registros: i32,
        rechazados: i32,
        usuario: UsuarioId,
    ) -> ResultadoInfra<LoteId> {
        sqlx::query_scalar!(
            "INSERT INTO auditoria.lote_carga (proveedor_id, archivo_sha256, registros, rechazados, cargado_por)
             VALUES ($1, $2, $3, $4, $5) RETURNING lote_id",
            proveedor,
            sha256.as_slice(),
            registros,
            rechazados,
            usuario.0
        )
        .fetch_one(self.c())
        .await
        .map(LoteId)
        .map_err(infra)
    }

    async fn archivo(&mut self, predio: PredioId, recibo: ReciboServicioId) -> ResultadoInfra<Option<String>> {
        Ok(sqlx::query_scalar!(
            "SELECT archivo_key FROM padron.v_recibos_predio WHERE predio_id = $1 AND recibo_servicio_id = $2",
            predio.0,
            recibo.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .flatten())
    }
}
