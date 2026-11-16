//! Datos del Catastro: la cartografía real (`reales`: levantamiento CAD + INEGI, ~1,100 predios
//! registrados) con padrón de personas ficticio (CURP/RFC válidos), construcciones,
//! propietarios e historial predial sintéticos.
//!
//! - Determinista: misma semilla, mismos datos.
//! - Idempotente: si el municipio ya existe NO regenera (no borra nada); solo
//!   asegura los vínculos de las cuentas demo. Para regenerar: `make borrar`.
//! - Corre como DUEÑO de las tablas (escribe catálogos y no le aplica RLS).
//! - Carga por lotes con `unnest` de arreglos: una sentencia por tabla.

pub mod azar;
pub mod personas;
pub mod plan;
pub mod reales;

use std::collections::HashMap;

use anyhow::Context;
use catastro_core::Dinero;
use rust_decimal::Decimal;
use sqlx::{PgConnection, PgPool};

use plan::{LOTES_NOTARIA, RESERVADOS_DEMO, Titular};

pub struct Opciones {
    pub semilla: u64,
    /// Lotes sintéticos en las manzanas sin levantamiento (`reales::lotificar`). Apagado por omisión
    /// para que las pruebas no carguen ~100 mil predios; `make datos` lo prende.
    pub lotificar: bool,
    /// Solo la cartografía de INEGI (municipio, regiones, colonias, manzanas, calles, valores de
    /// suelo) y los catálogos de valuación: sin predios ni personas. Es lo que lleva producción
    /// (`make sembrar`). Ojo: después ya no se cargan predios sintéticos (el municipio ya existe).
    pub solo_cartografia: bool,
}

impl Default for Opciones {
    fn default() -> Self {
        Opciones {
            semilla: 2026,
            lotificar: false,
            solo_cartografia: false,
        }
    }
}

#[derive(Debug, Default)]
pub struct Resumen {
    /// `true` si ya había datos y no se generó nada.
    pub ya_existia: bool,
    pub regiones: usize,
    pub colonias: usize,
    pub manzanas: usize,
    pub tramos: usize,
    pub predios: usize,
    pub construcciones: usize,
    pub personas: usize,
    pub propietarios: usize,
    pub bimestres: usize,
}

/// Correo de las cuentas que crea `make demo` (crates/api/src/demo.rs).
pub const CORREO_CIUDADANO_DEMO: &str = "ciu@demo.catastro.example";
pub const CORREO_NOTARIA_DEMO: &str = "not@demo.catastro.example";
const NOTARIA_DEMO: i32 = 7;

/// Genera los datos si no existen (serializado con un candado: varias pruebas
/// pueden llamarlo a la vez) y vincula las cuentas demo si ya existen.
pub async fn asegurar(pool: &PgPool, op: &Opciones) -> anyhow::Result<Resumen> {
    let mut tx = pool.begin().await?;
    sqlx::query("SELECT pg_advisory_xact_lock(hashtext('catastro_datagen'))")
        .execute(&mut *tx)
        .await?;
    let existe: bool =
        sqlx::query_scalar("SELECT EXISTS (SELECT 1 FROM cartografia.municipio WHERE municipio_id = $1)")
            .bind(plan::MUNICIPIO)
            .fetch_one(&mut *tx)
            .await?;
    let resumen = if existe {
        Resumen {
            ya_existia: true,
            ..Resumen::default()
        }
    } else {
        cargar(&mut tx, op).await.context("cargar los datos")?
    };
    let servicios = servicios(&mut tx).await?;
    if !resumen.ya_existia || servicios {
        // El adeudo y las estadísticas se leen de vistas materializadas: se refrescan dentro del
        // candado, para que otra prueba en paralelo nunca las lea vacías.
        sqlx::query("SELECT auditoria.refrescar_vistas('todo')")
            .execute(&mut *tx)
            .await?;
    }
    tx.commit().await?;
    vincular_demo(pool).await?;
    Ok(resumen)
}

/// Servicios por tramo (RF-EST-01), también en bases cargadas antes de
/// que existieran. Deterministas sin tocar la semilla del plan: cada colonia tiene un nivel de
/// 55 a 100 % y cada tramo sortea cada servicio contra `base × nivel` con `hashtext`.
/// `true` si cargó algo (hay que refrescar las vistas).
async fn servicios(c: &mut PgConnection) -> anyhow::Result<bool> {
    let hay: bool = sqlx::query_scalar("SELECT EXISTS (SELECT 1 FROM cartografia.servicio_tramo)")
        .fetch_one(&mut *c)
        .await?;
    if hay {
        return Ok(false);
    }
    sqlx::query(
        "INSERT INTO cartografia.servicio_tramo (tramo_id, servicio, disponible, fecha)
         SELECT t.tramo_id, b.servicio,
                abs(hashtext(t.tramo_id || ':' || b.servicio)) % 100
                  < b.base * (55 + abs(hashtext('colonia:' || coalesce(t.colonia_id, 0))) % 46) / 100,
                DATE '2026-01-15'
           FROM cartografia.tramo_calle t
          CROSS JOIN (VALUES ('energia_electrica'::catalogo.servicio, 100), ('alumbrado_publico', 92),
                             ('agua_potable', 97), ('drenaje_sanitario', 88), ('pavimento', 80),
                             ('banquetas_guarniciones', 72), ('recoleccion_residuos', 95),
                             ('transporte_publico', 65), ('internet_telefonia', 78)) b(servicio, base)",
    )
    .execute(&mut *c)
    .await?;
    Ok(true)
}

/// Ids en el orden en que se insertaron (identity asignado en el orden de `ORDER BY ord`).
fn ordenados(mut ids: Vec<i64>) -> Vec<i64> {
    ids.sort_unstable();
    ids
}

fn decimales(xs: impl Iterator<Item = Dinero>) -> Vec<Decimal> {
    xs.map(Dinero::como_decimal).collect()
}

async fn cargar(c: &mut PgConnection, op: &Opciones) -> anyhow::Result<Resumen> {
    let terrenos = reales::cartografia(c, op.lotificar && !op.solo_cartografia).await?;
    let ords: Vec<i64> = terrenos.iter().map(|t| t.0).collect();
    let terrenos: Vec<plan::Terreno> = terrenos.into_iter().map(|t| t.1).collect();
    let p = plan::planear(op.semilla, &terrenos);
    let cuenta = |sql: &'static str| sqlx::query_scalar::<_, i64>(sql);
    let (regiones, colonias, manzanas, tramos) = (
        cuenta("SELECT count(*) FROM cartografia.region")
            .fetch_one(&mut *c)
            .await?,
        cuenta("SELECT count(*) FROM cartografia.colonia")
            .fetch_one(&mut *c)
            .await?,
        cuenta("SELECT count(*) FROM cartografia.manzana")
            .fetch_one(&mut *c)
            .await?,
        cuenta("SELECT count(*) FROM cartografia.tramo_calle")
            .fetch_one(&mut *c)
            .await?,
    );

    // Catálogo de tipologías (si una migración ya las sembró, se respetan).
    sqlx::query(
        "INSERT INTO catalogo.tipologia_construccion (clave, descripcion) VALUES
           ('HAB-POP', 'Habitacional popular'), ('HAB-MED', 'Habitacional medio'),
           ('HAB-RES', 'Habitacional residencial'), ('COM', 'Comercial'), ('IND', 'Industrial'),
           ('PREC', 'Precaria')
         ON CONFLICT (clave) DO NOTHING",
    )
    .execute(&mut *c)
    .await?;
    sqlx::query(
        "INSERT INTO catalogo.valor_construccion (tipologia_id, valor_m2, vigencia)
         SELECT tipologia_id, v, daterange('2026-01-01', '2027-01-01')
           FROM catalogo.tipologia_construccion
           JOIN (VALUES ('HAB-POP', 4200.00), ('HAB-MED', 6800.00), ('HAB-RES', 9800.00), ('COM', 7500.00),
                        ('IND', 5200.00), ('PREC', 1500.00)) AS x(clave, v) USING (clave)
         ON CONFLICT DO NOTHING",
    )
    .execute(&mut *c)
    .await?;

    if op.solo_cartografia {
        return Ok(Resumen {
            regiones: regiones as usize,
            colonias: colonias as usize,
            manzanas: manzanas as usize,
            tramos: tramos as usize,
            ..Resumen::default()
        });
    }

    // Padrón
    let fisicas = ordenados(
        sqlx::query_scalar(
            "INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, apellido_materno, curp, rfc)
             SELECT 'fisica', n, ap, am, cu, rf
               FROM unnest($1::text[], $2::text[], $3::text[], $4::text[], $5::text[])
                    WITH ORDINALITY AS x(n, ap, am, cu, rf, ord)
              ORDER BY ord RETURNING persona_id",
        )
        .bind(p.fisicas.iter().map(|x| x.nombres.clone()).collect::<Vec<_>>())
        .bind(p.fisicas.iter().map(|x| x.apellido_paterno.clone()).collect::<Vec<_>>())
        .bind(p.fisicas.iter().map(|x| x.apellido_materno.clone()).collect::<Vec<_>>())
        .bind(p.fisicas.iter().map(|x| x.curp.as_str().to_owned()).collect::<Vec<_>>())
        .bind(
            p.fisicas
                .iter()
                .map(|x| x.rfc.as_ref().map(|r| r.as_str().to_owned()))
                .collect::<Vec<_>>(),
        )
        .fetch_all(&mut *c)
        .await?,
    );
    let morales = ordenados(
        sqlx::query_scalar(
            "INSERT INTO padron.persona (tipo_persona, razon_social, rfc, representante_id)
             SELECT 'moral', r, rf, rep FROM unnest($1::text[], $2::text[], $3::bigint[])
                    WITH ORDINALITY AS x(r, rf, rep, ord)
              ORDER BY ord RETURNING persona_id",
        )
        .bind(p.morales.iter().map(|x| x.razon_social.clone()).collect::<Vec<_>>())
        .bind(p.morales.iter().map(|x| x.rfc.as_str().to_owned()).collect::<Vec<_>>())
        .bind(p.morales.iter().map(|x| fisicas[x.representante]).collect::<Vec<_>>())
        .fetch_all(&mut *c)
        .await?,
    );

    // Predios con la geometría del levantamiento: el trigger valida municipio, manzana y traslapes.
    let ls = &p.lotes;
    let col = |f: &dyn Fn(&plan::Lote) -> String| ls.iter().map(f).collect::<Vec<String>>();
    let filas: Vec<(i64, String)> = sqlx::query(
        "INSERT INTO cartografia.predio
           (manzana_id, colonia_id, tramo_frente_id, zona, municipio, localidad, region, manzana, lote,
            digito_verificador, numero_postal, tipo_predio, uso, estado_fisico, tipo_registro,
            superficie_m2, geom, estado, fecha_alta)
         SELECT m.manzana_id, m.colonia_id, r.tramo_id, substr(x.cl, 1, 2), $3, $4, m.region, m.numero, substr(x.cl, 15, 3),
                substr(x.cl, 22, 1), x.np, CASE WHEN x.cl LIKE '02%' THEN 'rural' ELSE 'urbano' END::catalogo.tipo_predio, x.us::catalogo.uso_predio,
                CASE WHEN x.cl LIKE '02%' THEN NULL ELSE x.ef::catalogo.estado_fisico END,
                x.tr::catalogo.tipo_registro, x.su, r.g, 'activo', x.fa
           FROM unnest($1::bigint[], $5::text[], $6::text[], $7::text[], $8::text[], $9::text[], $10::numeric[], $11::date[])
                AS x(ord, cl, np, us, ef, tr, su, fa)
           JOIN real_lote r USING (ord)
           JOIN real_mz m USING (k)
         RETURNING predio_id, clave_catastral",
    )
    .bind(&ords)
    .bind("")
    .bind(plan::MUNICIPIO)
    .bind(plan::LOCALIDAD)
    .bind(col(&|l| l.clave.as_str().to_owned()))
    .bind(col(&|l| l.numero_postal.clone()))
    .bind(col(&|l| l.uso.to_owned()))
    .bind(col(&|l| l.estado_fisico.to_owned()))
    .bind(col(&|l| l.tipo_registro.to_owned()))
    .bind(ls.iter().map(|l| l.superficie_legal).collect::<Vec<_>>())
    .bind(ls.iter().map(|l| l.fecha_alta).collect::<Vec<_>>())
    .try_map(|f: sqlx::postgres::PgRow| {
        use sqlx::Row;
        Ok((f.try_get(0)?, f.try_get(1)?))
    })
    .fetch_all(&mut *c)
    .await
    .context("insertar predios")?;
    let por_clave: HashMap<String, i64> = filas.into_iter().map(|(id, clave)| (clave, id)).collect();
    let predio = |l: &plan::Lote| por_clave.get(l.clave.as_str()).copied().unwrap_or_default();

    // Construcción = el predio remetido 1 m.
    let cons: Vec<_> = ls
        .iter()
        .filter_map(|l| l.construccion.as_ref().map(|k| (predio(l), k)))
        .collect();
    let construcciones = sqlx::query(
        "INSERT INTO cartografia.construccion
           (predio_id, tipologia_id, estado_conservacion, terminacion_obra, anio_construccion, area_m2, niveles, geom)
         SELECT x.pr, t.tipologia_id, x.ec, x.te, x.an, round((ST_Area(b.g::geography) * x.ni)::numeric, 2), x.ni, ST_Multi(b.g)
           FROM unnest($1::bigint[], $2::text[], $3::text[], $4::text[], $5::smallint[], $6::smallint[])
                AS x(pr, tc, ec, te, an, ni)
           JOIN catalogo.tipologia_construccion t ON t.clave = x.tc
           JOIN cartografia.predio p ON p.predio_id = x.pr
          CROSS JOIN LATERAL (SELECT ST_CollectionExtract(ST_MakeValid(ST_Buffer(p.geom::geography, -1)::geometry), 3) AS g) b
          WHERE ST_Area(b.g::geography) >= 1",
    )
    .bind(cons.iter().map(|x| x.0).collect::<Vec<_>>())
    .bind(cons.iter().map(|x| x.1.tipologia.to_owned()).collect::<Vec<_>>())
    .bind(cons.iter().map(|x| x.1.conservacion.to_owned()).collect::<Vec<_>>())
    .bind(cons.iter().map(|x| x.1.terminacion.to_owned()).collect::<Vec<_>>())
    .bind(cons.iter().map(|x| x.1.anio).collect::<Vec<_>>())
    .bind(cons.iter().map(|x| x.1.niveles).collect::<Vec<_>>())
    .execute(&mut *c)
    .await?
    .rows_affected() as usize;

    // Propietarios (vigentes desde la fecha de alta). El plan ya reparte 100 % por predio: el trigger
    // diferido que lo revisa se apaga en la carga (con ~120 mil vínculos tardaba minutos en el COMMIT).
    sqlx::query("ALTER TABLE padron.propietario_predio DISABLE TRIGGER propietario_porcentaje")
        .execute(&mut *c)
        .await?;
    let props: Vec<_> = ls
        .iter()
        .flat_map(|l| l.propietarios.iter().map(move |x| (l, x)))
        .collect();
    sqlx::query(
        "INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje, vigencia)
         SELECT pe, pr, tv::catalogo.tipo_vinculo, po, daterange(de, NULL)
           FROM unnest($1::bigint[], $2::bigint[], $3::text[], $4::numeric[], $5::date[]) AS x(pe, pr, tv, po, de)",
    )
    .bind(
        props
            .iter()
            .map(|(_, (t, _, _))| match t {
                Titular::Fisica(i) => fisicas[*i],
                Titular::Moral(i) => morales[*i],
            })
            .collect::<Vec<_>>(),
    )
    .bind(props.iter().map(|(l, _)| predio(l)).collect::<Vec<_>>())
    .bind(props.iter().map(|(_, x)| x.2.as_str().to_owned()).collect::<Vec<_>>())
    .bind(props.iter().map(|(_, x)| x.1).collect::<Vec<_>>())
    .bind(props.iter().map(|(l, _)| l.fecha_alta).collect::<Vec<_>>())
    .execute(&mut *c)
    .await?;

    sqlx::query("ALTER TABLE padron.propietario_predio ENABLE TRIGGER propietario_porcentaje")
        .execute(&mut *c)
        .await?;

    // Historial predial
    let bims: Vec<_> = ls
        .iter()
        .flat_map(|l| l.historial.iter().map(move |b| (l, b)))
        .collect();
    sqlx::query(
        "INSERT INTO padron.historial_predial
           (predio_id, ejercicio, periodo, folio_recibo, importe_base, recargos, pagado, fecha_pago)
         SELECT * FROM unnest($1::bigint[], $2::smallint[], $3::smallint[], $4::text[], $5::numeric[],
                              $6::numeric[], $7::numeric[], $8::date[])",
    )
    .bind(bims.iter().map(|(l, _)| predio(l)).collect::<Vec<_>>())
    .bind(bims.iter().map(|(_, b)| b.ejercicio).collect::<Vec<_>>())
    .bind(bims.iter().map(|(_, b)| b.periodo).collect::<Vec<_>>())
    .bind(bims.iter().map(|(_, b)| b.folio.clone()).collect::<Vec<_>>())
    .bind(decimales(bims.iter().map(|(_, b)| b.importe_base)))
    .bind(decimales(bims.iter().map(|(_, b)| b.recargos)))
    .bind(decimales(bims.iter().map(|(_, b)| b.pagado)))
    .bind(bims.iter().map(|(_, b)| b.fecha_pago).collect::<Vec<_>>())
    .execute(&mut *c)
    .await?;

    // Notaría demo con un instrumento que ampara dos predios.
    let titular = fisicas.first().copied().context("sin personas")?;
    let notaria: i64 = sqlx::query_scalar(
        "INSERT INTO padron.notaria (numero, entidad, titular_id) VALUES ($1, 'Veracruz', $2) RETURNING notaria_id",
    )
    .bind(NOTARIA_DEMO)
    .bind(titular)
    .fetch_one(&mut *c)
    .await?;
    let instrumento: i64 = sqlx::query_scalar(
        "INSERT INTO padron.instrumento_publico (notaria_id, numero, volumen, fecha)
         VALUES ($1, '12345', 'CCXL', '2026-10-01') RETURNING instrumento_id",
    )
    .bind(notaria)
    .fetch_one(&mut *c)
    .await?;
    for (mz, lote) in LOTES_NOTARIA {
        sqlx::query(
            "INSERT INTO padron.instrumento_predio (instrumento_id, predio_id)
             SELECT $1, predio_id FROM cartografia.predio WHERE clave_catastral = $2",
        )
        .bind(instrumento)
        .bind(plan::clave("01", mz, lote).as_str())
        .execute(&mut *c)
        .await?;
    }

    Ok(Resumen {
        ya_existia: false,
        regiones: regiones as usize,
        colonias: colonias as usize,
        manzanas: manzanas as usize,
        tramos: tramos as usize,
        predios: por_clave.len(),
        construcciones,
        personas: fisicas.len() + morales.len(),
        propietarios: props.len(),
        bimestres: bims.len(),
    })
}

/// Idempotente: el ciudadano demo recibe los lotes reservados y la cuenta de
/// notaría demo queda ligada a la notaría del instrumento. Si las cuentas aún
/// no existen (`make demo`), no hace nada.
pub async fn vincular_demo(pool: &PgPool) -> anyhow::Result<()> {
    let mut tx = pool.begin().await?;
    for i in 0..RESERVADOS_DEMO {
        let lote = format!("{:03}", i + 1);
        sqlx::query(
            "INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje)
             SELECT u.persona_id, p.predio_id, 'propietario', 100
               FROM seguridad.usuario u, cartografia.predio p
              WHERE u.correo = $1::text::citext AND p.clave_catastral = $2
                AND NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                                 WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia))",
        )
        .bind(CORREO_CIUDADANO_DEMO)
        .bind(plan::clave("01", "001", &lote).as_str())
        .execute(&mut *tx)
        .await?;
    }
    // RF-40: luz (CFE) y agua (CMAS) de los predios del ciudadano demo, con 12 meses de
    // recibos bimestrales del proveedor simulado. El más reciente queda pendiente.
    sqlx::query(
        "WITH demo AS (
             SELECT pp.predio_id FROM padron.propietario_predio pp
               JOIN seguridad.usuario u ON u.persona_id = pp.persona_id
              WHERE u.correo = $1::text::citext AND upper_inf(pp.vigencia)),
         nuevos AS (
             INSERT INTO padron.contrato_servicio (predio_id, proveedor_id, numero_cuenta, vigencia, verificado_en)
             SELECT d.predio_id, ps.proveedor_id,
                    CASE ps.clave WHEN 'CFE' THEN (451200000000 + d.predio_id)::text
                         ELSE regexp_replace(lpad(d.predio_id::text, 9, '0'), '^(..)(...)(....)$', '\\1-\\2-\\3') END,
                    daterange(current_date - 400, NULL), now()
               FROM demo d CROSS JOIN catalogo.proveedor_servicio ps
              WHERE ps.clave IN ('CFE', 'CMAS')
                AND NOT EXISTS (SELECT 1 FROM padron.contrato_servicio c
                                 WHERE c.predio_id = d.predio_id AND c.proveedor_id = ps.proveedor_id)
             RETURNING contrato_id, proveedor_id)
         INSERT INTO padron.recibo_servicio
             (contrato_id, periodo, fecha_emision, fecha_limite, consumo, importe, estado, pagado_en, origen)
         SELECT n.contrato_id, daterange(f.ini, f.fin), f.fin, f.fin + 15, c.consumo,
                round(c.consumo * CASE ps.clave WHEN 'CFE' THEN 1.65 ELSE 9.50 END, 2),
                CASE WHEN k = 0 THEN 'pendiente' ELSE 'pagado' END::catalogo.estado_recibo,
                CASE WHEN k = 0 THEN NULL ELSE f.fin + 6 END,
                'proveedor_simulado'
           FROM nuevos n
           JOIN catalogo.proveedor_servicio ps USING (proveedor_id)
          CROSS JOIN generate_series(0, 5) k
          CROSS JOIN LATERAL (SELECT (date_trunc('month', current_date) - make_interval(months => 2 * k + 2))::date AS ini,
                                     (date_trunc('month', current_date) - make_interval(months => 2 * k))::date AS fin) f
          CROSS JOIN LATERAL (SELECT (CASE ps.clave WHEN 'CFE' THEN 250 + abs(hashtext(n.contrato_id || ':' || k)) % 300
                                      ELSE 18 + abs(hashtext(n.contrato_id || ':' || k)) % 25 END)::numeric AS consumo) c",
    )
    .bind(CORREO_CIUDADANO_DEMO)
    .execute(&mut *tx)
    .await?;
    sqlx::query(
        "UPDATE seguridad.usuario u SET notaria_id = n.notaria_id
           FROM padron.notaria n
          WHERE u.correo = $1::text::citext AND u.notaria_id IS NULL
            AND n.entidad = 'Veracruz' AND n.numero = $2",
    )
    .bind(CORREO_NOTARIA_DEMO)
    .bind(NOTARIA_DEMO)
    .execute(&mut *tx)
    .await?;
    tx.commit().await?;
    Ok(())
}
