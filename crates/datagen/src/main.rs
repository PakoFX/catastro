//! `make datos`: genera los datos sintéticos (solo local/test).
//! Variables: DATABASE_URL_MIGRACIONES (dueño), SEMILLA (2026), LOTIFICAR (1 = lotes sintéticos).

use std::time::Instant;

use anyhow::Context;
use catastro_datagen::{Opciones, asegurar};

#[tokio::main]
async fn main() -> anyhow::Result<()> {
    dotenvy::dotenv().ok();
    anyhow::ensure!(
        std::env::var("PERMITIR_DATOS").as_deref() == Ok("1"),
        "usa `make datos` (solo local/test)"
    );
    let entero = |n: &str, omision: u64| -> anyhow::Result<u64> {
        std::env::var(n).ok().map_or(Ok(omision), |v| {
            v.parse().with_context(|| format!("{n} no es un entero"))
        })
    };
    let op = Opciones {
        semilla: entero("SEMILLA", 2026)?,
        lotificar: entero("LOTIFICAR", 1)? == 1,
    };
    let url = std::env::var("DATABASE_URL_MIGRACIONES").context("falta DATABASE_URL_MIGRACIONES")?;
    let pool = sqlx::PgPool::connect(&url)
        .await
        .context("no se pudo conectar como dueño")?;
    let inicio = Instant::now();
    let r = asegurar(&pool, &op).await?;
    if r.ya_existia {
        println!("  Ya había datos: no se regeneró nada (para empezar de cero: make borrar && make all).");
    } else {
        println!(
            "  Semilla {}: {} regiones, {} colonias, {} manzanas, {} tramos de calle, {} predios,\n  \
             {} construcciones, {} personas, {} vínculos de propiedad, {} bimestres de predial",
            op.semilla,
            r.regiones,
            r.colonias,
            r.manzanas,
            r.tramos,
            r.predios,
            r.construcciones,
            r.personas,
            r.propietarios,
            r.bimestres
        );
    }
    println!(
        "  Cuentas demo vinculadas (si existen): ciu@demo → 3 predios, not@demo → notaría 7.  {:.1} s",
        inicio.elapsed().as_secs_f64()
    );
    Ok(())
}
