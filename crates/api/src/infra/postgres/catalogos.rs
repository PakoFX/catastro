//! `RepoCatalogos`: escritura de días inhábiles, tipos de documento y requisitos.

use catastro_core::catalogos::{DiaInhabil, RepoCatalogos, Requisito, TipoDocumento};
use catastro_core::puertos::ResultadoInfra;
use catastro_core::tramites::TipoTramite;
use chrono::NaiveDate;

use super::{PgTx, infra};

impl RepoCatalogos for PgTx {
    async fn agregar_dia(&mut self, d: &DiaInhabil) -> ResultadoInfra<bool> {
        Ok(sqlx::query!(
            "INSERT INTO catalogo.dia_inhabil (fecha, motivo) VALUES ($1, $2) ON CONFLICT DO NOTHING",
            d.fecha,
            d.motivo
        )
        .execute(self.c())
        .await
        .map_err(infra)?
        .rows_affected()
            == 1)
    }

    async fn quitar_dia(&mut self, fecha: NaiveDate) -> ResultadoInfra<bool> {
        Ok(sqlx::query!("DELETE FROM catalogo.dia_inhabil WHERE fecha = $1", fecha)
            .execute(self.c())
            .await
            .map_err(infra)?
            .rows_affected()
            == 1)
    }

    async fn crear_tipo_documento(&mut self, t: &TipoDocumento) -> ResultadoInfra<bool> {
        Ok(sqlx::query!(
            "INSERT INTO catalogo.tipo_documento (clave, nombre, aplica_a, requiere_ambos_lados, validador, vigencia_dias)
             VALUES ($1, $2, $3::text::catalogo.aplica_a, $4, $5, $6) ON CONFLICT (clave) DO NOTHING",
            t.clave,
            t.nombre,
            t.aplica_a.as_str(),
            t.requiere_ambos_lados,
            t.validador.map(|v| v.as_str()),
            t.vigencia_dias
        )
        .execute(self.c())
        .await
        .map_err(infra)?
        .rows_affected()
            == 1)
    }

    async fn editar_tipo_documento(&mut self, t: &TipoDocumento) -> ResultadoInfra<bool> {
        Ok(sqlx::query!(
            "UPDATE catalogo.tipo_documento
                SET nombre = $2, aplica_a = $3::text::catalogo.aplica_a, requiere_ambos_lados = $4,
                    validador = $5, vigencia_dias = $6
              WHERE clave = $1",
            t.clave,
            t.nombre,
            t.aplica_a.as_str(),
            t.requiere_ambos_lados,
            t.validador.map(|v| v.as_str()),
            t.vigencia_dias
        )
        .execute(self.c())
        .await
        .map_err(infra)?
        .rows_affected()
            == 1)
    }

    async fn guardar_requisito(&mut self, r: &Requisito) -> ResultadoInfra<bool> {
        Ok(sqlx::query!(
            "INSERT INTO catalogo.requisito_tramite (tipo_tramite, tipo_documento_id, tipo_persona, obligatorio, condicion)
             SELECT $1::text::catalogo.tipo_tramite, tipo_documento_id, $3::text::catalogo.tipo_persona, $4, $5
               FROM catalogo.tipo_documento WHERE clave = $2
             ON CONFLICT (tipo_tramite, tipo_documento_id) DO UPDATE
                SET tipo_persona = EXCLUDED.tipo_persona, obligatorio = EXCLUDED.obligatorio, condicion = EXCLUDED.condicion",
            r.tipo_tramite.as_str(),
            r.documento,
            r.tipo_persona.map(|t| t.as_str()),
            r.obligatorio,
            r.condicion
        )
        .execute(self.c())
        .await
        .map_err(infra)?
        .rows_affected()
            == 1)
    }

    async fn quitar_requisito(&mut self, tipo: TipoTramite, documento: &str) -> ResultadoInfra<bool> {
        Ok(sqlx::query!(
            "DELETE FROM catalogo.requisito_tramite
              WHERE tipo_tramite = $1::text::catalogo.tipo_tramite
                AND tipo_documento_id = (SELECT tipo_documento_id FROM catalogo.tipo_documento WHERE clave = $2)",
            tipo.as_str(),
            documento
        )
        .execute(self.c())
        .await
        .map_err(infra)?
        .rows_affected()
            == 1)
    }
}
