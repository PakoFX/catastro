//! `RepoEstadisticas`: agrega `cartografia.mv_servicios_predio` con el filtro de zona y uso.

use catastro_core::estadisticas::{
    CalleServicios, Cobertura, CoberturaColonia, FiltroServicios, RepoEstadisticas, Servicio,
};
use catastro_core::puertos::ResultadoInfra;

use super::{PgTx, infra};

const FILTRO: &str = "($1::text IS NULL OR tipo_zona::text = $1) AND ($2::text IS NULL OR uso::text = $2)";

impl RepoEstadisticas for PgTx {
    async fn servicios(
        &mut self,
        filtro: &FiltroServicios,
    ) -> ResultadoInfra<(Vec<CoberturaColonia>, Vec<CalleServicios>)> {
        let zona = filtro.zona.map(|z| z.as_str());
        let uso = filtro.uso.map(|u| u.as_str());
        // Una columna por servicio, en el orden de `Servicio::TODOS`.
        let columnas: Vec<String> = Servicio::TODOS
            .iter()
            .map(|s| format!("count(*) FILTER (WHERE '{}' = ANY (servicios::text[]))", s.as_str()))
            .collect();
        let colonias: Vec<(Option<i64>, String, i64, Vec<i64>)> = sqlx::query_as(&format!(
            "SELECT colonia_id, coalesce(colonia, 'Sin colonia'), count(*), ARRAY[{}]::bigint[]
               FROM cartografia.mv_servicios_predio WHERE {FILTRO} GROUP BY 1, 2",
            columnas.join(", ")
        ))
        .bind(zona)
        .bind(uso)
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        // Servicios de una calle (por colonia): los que tiene la mayoría de sus predios.
        let calles: Vec<(String, String, i64, i64)> = sqlx::query_as(&format!(
            "WITH f AS (SELECT * FROM cartografia.mv_servicios_predio WHERE {FILTRO}),
                  g AS (SELECT calle_id, calle, coalesce(colonia, 'Sin colonia') AS colonia, count(*) AS predios
                          FROM f GROUP BY 1, 2, 3),
                  s AS (SELECT calle_id, coalesce(colonia, 'Sin colonia') AS colonia, x, count(*) AS n
                          FROM f, unnest(servicios) x GROUP BY 1, 2, 3)
             SELECT g.calle, g.colonia, g.predios, count(s.x) FILTER (WHERE 2 * s.n > g.predios)
               FROM g LEFT JOIN s USING (calle_id, colonia)
              GROUP BY g.calle_id, g.calle, g.colonia, g.predios"
        ))
        .bind(zona)
        .bind(uso)
        .fetch_all(self.c())
        .await
        .map_err(infra)?;
        Ok((
            colonias
                .into_iter()
                .map(|(colonia_id, colonia, predios, con)| CoberturaColonia {
                    colonia_id,
                    colonia,
                    cobertura: Cobertura { predios, con },
                })
                .collect(),
            calles
                .into_iter()
                .map(|(calle, colonia, predios, servicios)| CalleServicios {
                    calle,
                    colonia,
                    predios,
                    servicios,
                })
                .collect(),
        ))
    }
}
