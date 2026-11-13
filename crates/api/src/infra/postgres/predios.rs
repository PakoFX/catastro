//! `RepoPredios` sobre la transacción. Todo pasa por RLS (`set_config` ya
//! hecho en `Pg::iniciar`): aquí no se filtra por usuario, la base lo hace.

use catastro_core::compartido::{PersonaId, PredioId, UsuarioId};
use catastro_core::predios::{
    Candidato, Colonia, FichaPredio, FiltroPredios, GeometriaPredio, IdPropietario, Pagina, PredioEncontrado,
    PredioMio, RepoPredios, Tesela, titular_con,
};
use catastro_core::puertos::{ErrorInfra, ResultadoInfra};
use catastro_core::{ClaveCatastral, Dinero};
use chrono::{DateTime, Utc};
use uuid::Uuid;

use super::{PgTx, infra};

fn clave(c: Option<String>) -> ResultadoInfra<Option<ClaveCatastral>> {
    c.map(|c| ClaveCatastral::nueva(&c)).transpose().map_err(ErrorInfra::de)
}

fn enumerado<T: std::str::FromStr<Err = catastro_core::ErrorValor>>(s: &str) -> ResultadoInfra<T> {
    s.parse().map_err(ErrorInfra::de)
}

fn dinero(d: rust_decimal::Decimal) -> ResultadoInfra<Dinero> {
    Dinero::nuevo(d).map_err(ErrorInfra::de)
}

/// `%` y `_` del usuario se buscan literales.
fn patron(texto: &str) -> String {
    let escapado = texto.replace('\\', "\\\\").replace('%', "\\%").replace('_', "\\_");
    format!("%{escapado}%")
}

struct FilaMio {
    uuid: Uuid,
    clave: Option<String>,
    colonia: Option<String>,
    calle_frente: Option<String>,
    numero_postal: Option<String>,
    superficie_m2: rust_decimal::Decimal,
    estado: String,
    al_corriente: bool,
    cedula_folio: Option<String>,
    cedula_vence: Option<chrono::NaiveDate>,
}

impl TryFrom<FilaMio> for PredioMio {
    type Error = ErrorInfra;
    fn try_from(f: FilaMio) -> ResultadoInfra<Self> {
        Ok(PredioMio {
            uuid: f.uuid,
            clave: clave(f.clave)?,
            colonia: f.colonia,
            calle_frente: f.calle_frente,
            numero_postal: f.numero_postal,
            superficie_m2: f.superficie_m2,
            estado: enumerado(&f.estado)?,
            al_corriente: f.al_corriente,
            cedula_folio: f.cedula_folio,
            cedula_vence: f.cedula_vence,
        })
    }
}

struct FilaGeo {
    uuid: Uuid,
    clave: Option<String>,
    uso: String,
    geojson: String,
    x0: f64,
    y0: f64,
    x1: f64,
    y1: f64,
}

impl RepoPredios for PgTx {
    async fn mios(&mut self) -> ResultadoInfra<Vec<PredioMio>> {
        sqlx::query_as!(
            FilaMio,
            r#"SELECT uuid_publico AS "uuid!", clave_catastral::text AS clave, colonia, calle_frente, numero_postal,
                      superficie_m2 AS "superficie_m2!", estado::text AS "estado!", al_corriente AS "al_corriente!",
                      cedula_folio, cedula_vence
                 FROM cartografia.v_mis_predios
                ORDER BY clave_catastral"#
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(PredioMio::try_from)
        .collect()
    }

    async fn mio(&mut self, predio_id: PredioId) -> ResultadoInfra<Option<PredioMio>> {
        sqlx::query_as!(
            FilaMio,
            r#"SELECT uuid_publico AS "uuid!", clave_catastral::text AS clave, colonia, calle_frente, numero_postal,
                      superficie_m2 AS "superficie_m2!", estado::text AS "estado!", al_corriente AS "al_corriente!",
                      cedula_folio, cedula_vence
                 FROM cartografia.v_mis_predios
                WHERE uuid_publico = (SELECT uuid_publico FROM cartografia.predio WHERE predio_id = $1)"#,
            predio_id.0
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .map(PredioMio::try_from)
        .transpose()
    }

    async fn ficha(&mut self, uuid: Uuid) -> ResultadoInfra<Option<FichaPredio>> {
        let Some(f) = sqlx::query!(
            r#"SELECT uuid_publico AS "uuid!", clave_catastral::text AS clave, estado::text AS "estado!",
                      tipo_predio::text AS "tipo_predio!", uso::text AS "uso!", tipo_registro::text AS "tipo_registro!",
                      superficie_m2 AS "superficie_m2!", superficie_calc_m2, zona::text AS zona,
                      region_numero::text AS region, manzana_numero::text AS manzana, colonia,
                      codigo_postal::text AS codigo_postal, calle_frente, numero_postal, valor_suelo_m2,
                      valor_autorizado AS "valor_autorizado!", nombre_titular, copropietarios,
                      greatest(saldo_predial, 0) AS "saldo_predial!", al_corriente AS "al_corriente!"
                 FROM cartografia.v_predio_ficha
                WHERE uuid_publico = $1"#,
            uuid
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        else {
            return Ok(None);
        };
        Ok(Some(FichaPredio {
            uuid: f.uuid,
            clave: clave(f.clave)?,
            estado: enumerado(&f.estado)?,
            tipo_predio: enumerado(&f.tipo_predio)?,
            uso: enumerado(&f.uso)?,
            tipo_registro: enumerado(&f.tipo_registro)?,
            superficie_m2: f.superficie_m2,
            superficie_calc_m2: f.superficie_calc_m2,
            zona: f.zona,
            region: f.region,
            manzana: f.manzana,
            colonia: f.colonia,
            codigo_postal: f.codigo_postal,
            calle_frente: f.calle_frente,
            numero_postal: f.numero_postal,
            valor_suelo_m2: f.valor_suelo_m2.map(dinero).transpose()?,
            valor_autorizado: f.valor_autorizado,
            titular: f.nombre_titular.map(|n| titular_con(&n, f.copropietarios.unwrap_or(0))),
            saldo_predial: dinero(f.saldo_predial)?,
            al_corriente: f.al_corriente,
        }))
    }

    async fn buscar(&mut self, filtro: &FiltroPredios) -> ResultadoInfra<Pagina<PredioEncontrado>> {
        let texto = filtro.texto.as_deref();
        let prefijo = texto
            .filter(|t| t.bytes().all(|b| b.is_ascii_digit()))
            .map(|t| format!("{t}%"));
        let patron = texto.map(patron);
        // ponytail: ILIKE sobre la vista (titular por LATERAL) recorre todo el padrón;
        // con 5,000 predios responde en milisegundos. Con 150,000, índice trigram.
        let total = sqlx::query_scalar!(
            r#"SELECT count(*) AS "n!"
                 FROM cartografia.v_predio_ficha f JOIN cartografia.predio p USING (predio_id)
                WHERE ($1::text IS NULL OR f.clave_catastral LIKE $2 OR f.nombre_titular ILIKE $1
                       OR f.calle_frente ILIKE $1 OR f.colonia ILIKE $1)
                  AND ($3::bigint IS NULL OR p.colonia_id = $3)"#,
            patron,
            prefijo,
            filtro.colonia_id,
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        let filas = sqlx::query!(
            r#"SELECT f.uuid_publico AS "uuid!", f.clave_catastral::text AS clave, f.colonia, f.calle_frente,
                      f.numero_postal, f.uso::text AS "uso!", f.estado::text AS "estado!", f.nombre_titular,
                      f.copropietarios
                 FROM cartografia.v_predio_ficha f JOIN cartografia.predio p USING (predio_id)
                WHERE ($1::text IS NULL OR f.clave_catastral LIKE $2 OR f.nombre_titular ILIKE $1
                       OR f.calle_frente ILIKE $1 OR f.colonia ILIKE $1)
                  AND ($3::bigint IS NULL OR p.colonia_id = $3)
                ORDER BY f.clave_catastral NULLS LAST, f.predio_id
                LIMIT $4 OFFSET $5"#,
            patron,
            prefijo,
            filtro.colonia_id,
            i64::from(filtro.por_pagina),
            filtro.desplazamiento(),
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        let elementos = filas
            .into_iter()
            .map(|f| {
                Ok(PredioEncontrado {
                    uuid: f.uuid,
                    clave: clave(f.clave)?,
                    colonia: f.colonia,
                    calle_frente: f.calle_frente,
                    numero_postal: f.numero_postal,
                    uso: enumerado(&f.uso)?,
                    estado: enumerado(&f.estado)?,
                    titular: f.nombre_titular.map(|n| titular_con(&n, f.copropietarios.unwrap_or(0))),
                })
            })
            .collect::<ResultadoInfra<_>>()?;
        Ok(Pagina { elementos, total })
    }

    async fn geometrias(&mut self, uuid: Option<Uuid>) -> ResultadoInfra<Vec<GeometriaPredio>> {
        sqlx::query_as!(
            FilaGeo,
            r#"SELECT uuid_publico AS "uuid!", clave_catastral::text AS clave, uso::text AS "uso!",
                      ST_AsGeoJSON(geom, 7) AS "geojson!", ST_XMin(geom) AS "x0!", ST_YMin(geom) AS "y0!",
                      ST_XMax(geom) AS "x1!", ST_YMax(geom) AS "y1!"
                 FROM cartografia.predio
                WHERE geom IS NOT NULL AND estado <> 'baja' AND ($1::uuid IS NULL OR uuid_publico = $1)
                ORDER BY clave_catastral NULLS LAST, predio_id"#,
            uuid
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(|f| {
            Ok(GeometriaPredio {
                uuid: f.uuid,
                clave: clave(f.clave)?,
                uso: enumerado(&f.uso)?,
                geojson: f.geojson,
                bbox: [f.x0, f.y0, f.x1, f.y1],
            })
        })
        .collect()
    }

    async fn tesela(&mut self, t: Tesela) -> ResultadoInfra<Vec<u8>> {
        let mvt = sqlx::query_scalar!(
            "SELECT cartografia.mvt_predios($1, $2, $3) AS mvt",
            i32::from(t.z),
            t.x as i32,
            t.y as i32
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)?;
        Ok(mvt.unwrap_or_default())
    }

    async fn colonias(&mut self) -> ResultadoInfra<Vec<Colonia>> {
        Ok(sqlx::query!(
            r#"SELECT colonia_id, nombre, codigo_postal::text AS "codigo_postal!",
                      ST_XMin(geom) AS "x0!", ST_YMin(geom) AS "y0!", ST_XMax(geom) AS "x1!", ST_YMax(geom) AS "y1!"
                 FROM cartografia.colonia ORDER BY nombre"#
        )
        .fetch_all(self.c())
        .await
        .map_err(infra)?
        .into_iter()
        .map(|f| Colonia {
            id: f.colonia_id,
            nombre: f.nombre,
            codigo_postal: f.codigo_postal,
            bbox: [f.x0, f.y0, f.x1, f.y1],
        })
        .collect())
    }

    async fn para_vincular(&mut self, propietario: &IdPropietario, folio: &str) -> ResultadoInfra<Option<Candidato>> {
        let (curp, rfc) = match propietario {
            IdPropietario::Curp(c) => (Some(c.as_str()), None),
            IdPropietario::Rfc(r) => (None, Some(r.as_str())),
        };
        Ok(sqlx::query!(
            r#"SELECT predio_id AS "predio_id!", propietario_id AS "propietario_id!", medio AS "medio!"
                 FROM padron.predio_para_vincular($1, $2, $3)"#,
            curp,
            rfc,
            folio
        )
        .fetch_optional(self.c())
        .await
        .map_err(infra)?
        .map(|f| Candidato {
            predio_id: PredioId(f.predio_id),
            propietario_id: PersonaId(f.propietario_id),
            medio: f.medio,
        }))
    }

    async fn vincular(&mut self, persona_id: PersonaId, c: &Candidato) -> ResultadoInfra<()> {
        sqlx::query!(
            "INSERT INTO padron.predio_vinculado (persona_id, predio_id, propietario_id, medio)
             VALUES ($1, $2, $3, $4) ON CONFLICT (persona_id, predio_id) DO NOTHING",
            persona_id.0,
            c.predio_id.0,
            c.propietario_id.0,
            c.medio
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }

    async fn intentos_fallidos(&mut self, usuario_id: UsuarioId, desde: DateTime<Utc>) -> ResultadoInfra<i64> {
        sqlx::query_scalar!(
            r#"SELECT count(*) AS "n!" FROM seguridad.intento_vinculacion
                WHERE usuario_id = $1 AND NOT exito AND creado_en >= $2"#,
            usuario_id.0,
            desde
        )
        .fetch_one(self.c())
        .await
        .map_err(infra)
    }

    async fn registrar_intento(&mut self, usuario_id: UsuarioId, exito: bool) -> ResultadoInfra<()> {
        sqlx::query!(
            "INSERT INTO seguridad.intento_vinculacion (usuario_id, exito) VALUES ($1, $2)",
            usuario_id.0,
            exito
        )
        .execute(self.c())
        .await
        .map_err(infra)?;
        Ok(())
    }
}
