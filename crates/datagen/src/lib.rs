//! Datos sintéticos del Catastro (Fase 1): Coatzacoalcos ficticio con
//! regiones, colonias, manzanas, calles, ~5,000 predios, construcciones,
//! padrón de personas (CURP/RFC válidos), propietarios e historial predial.
//!
//! - Determinista: misma semilla, mismos datos.
//! - Idempotente: si el municipio ya existe NO regenera (no borra nada); solo
//!   asegura los vínculos de las cuentas demo. Para regenerar: `make borrar`.
//! - Corre como DUEÑO de las tablas (escribe catálogos y no le aplica RLS).
//! - Carga por lotes con `unnest` de arreglos: una sentencia por tabla.

pub mod azar;
pub mod personas;
pub mod plan;

use std::collections::HashMap;

use anyhow::Context;
use catastro_core::Dinero;
use rust_decimal::Decimal;
use sqlx::{PgConnection, PgPool};

use plan::{LOTES_NOTARIA, Plan, RESERVADOS_DEMO, Titular};

pub struct Opciones {
    pub semilla: u64,
    pub predios: usize,
}

impl Default for Opciones {
    fn default() -> Self {
        Opciones {
            semilla: 2026,
            predios: 5000,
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
        let p = plan::planear(op.semilla, op.predios);
        cargar(&mut tx, &p).await.context("cargar datos sintéticos")?
    };
    let servicios = servicios(&mut tx).await?;
    tx.commit().await?;
    if !resumen.ya_existia || servicios {
        // El adeudo y las estadísticas se leen de vistas materializadas: se refrescan tras la carga.
        sqlx::query("SELECT auditoria.refrescar_vistas('todo')")
            .execute(pool)
            .await?;
    }
    vincular_demo(pool).await?;
    Ok(resumen)
}

/// Servicios por tramo (RF-EST-01) y regiones suburbanas, también en bases cargadas antes de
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
    // Las dos regiones del oriente son suburbanas.
    sqlx::query(
        "UPDATE cartografia.region SET tipo_zona = 'suburbana'
          WHERE region_id IN (SELECT region_id FROM cartografia.region ORDER BY numero DESC LIMIT 2)",
    )
    .execute(&mut *c)
    .await?;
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

/// Origen de coordenadas: centro aproximado de Coatzacoalcos en UTM 15N.
async fn origen(c: &mut PgConnection) -> anyhow::Result<(f64, f64)> {
    Ok(sqlx::query_as(
        "SELECT ST_X(p), ST_Y(p) FROM ST_Transform(ST_SetSRID(ST_MakePoint(-94.45, 18.14), 4326), 32615) p",
    )
    .fetch_one(c)
    .await?)
}

/// Ids en el orden en que se insertaron (identity asignado en el orden de `ORDER BY ord`).
fn ordenados(mut ids: Vec<i64>) -> Vec<i64> {
    ids.sort_unstable();
    ids
}

fn decimales(xs: impl Iterator<Item = Dinero>) -> Vec<Decimal> {
    xs.map(Dinero::como_decimal).collect()
}

const GEOM: &str = "ST_Multi(ST_Transform(ST_GeomFromText(g, 32615), 4326))";

async fn cargar(c: &mut PgConnection, p: &Plan) -> anyhow::Result<Resumen> {
    let (ox, oy) = origen(c).await?;
    let wkt = |r: &plan::Rect| r.wkt(ox, oy);

    sqlx::query(&format!(
        "INSERT INTO cartografia.municipio (municipio_id, nombre, geom)
         SELECT $1, 'Coatzacoalcos', {GEOM} FROM (SELECT $2::text AS g) t"
    ))
    .bind(plan::MUNICIPIO)
    .bind(wkt(&p.municipio))
    .execute(&mut *c)
    .await?;
    sqlx::query(
        "INSERT INTO cartografia.localidad (municipio_id, clave, nombre) VALUES ($1, $2, 'Coatzacoalcos')
         ON CONFLICT DO NOTHING",
    )
    .bind(plan::MUNICIPIO)
    .bind(plan::LOCALIDAD)
    .execute(&mut *c)
    .await?;

    let regiones = ordenados(
        sqlx::query_scalar(&format!(
            "INSERT INTO cartografia.region (zona, numero, nombre, tipo_zona, geom)
             SELECT $1, n, nom, 'urbana', {GEOM}
               FROM unnest($2::text[], $3::text[], $4::text[]) WITH ORDINALITY AS t(n, nom, g, ord)
              ORDER BY ord RETURNING region_id"
        ))
        .bind(plan::ZONA)
        .bind(p.regiones.iter().map(|r| r.numero.clone()).collect::<Vec<_>>())
        .bind(p.regiones.iter().map(|r| r.nombre.clone()).collect::<Vec<_>>())
        .bind(p.regiones.iter().map(|r| wkt(&r.rect)).collect::<Vec<_>>())
        .fetch_all(&mut *c)
        .await?,
    );

    let colonias = ordenados(
        sqlx::query_scalar(&format!(
            "INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
             SELECT n, t, cp, {GEOM}
               FROM unnest($1::text[], $2::text[], $3::text[], $4::text[]) WITH ORDINALITY AS x(n, t, cp, g, ord)
              ORDER BY ord RETURNING colonia_id"
        ))
        .bind(p.colonias.iter().map(|x| x.nombre.clone()).collect::<Vec<_>>())
        .bind(p.colonias.iter().map(|x| x.tipo.to_owned()).collect::<Vec<_>>())
        .bind(p.colonias.iter().map(|x| x.codigo_postal.clone()).collect::<Vec<_>>())
        .bind(p.colonias.iter().map(|x| wkt(&x.rect)).collect::<Vec<_>>())
        .fetch_all(&mut *c)
        .await?,
    );

    let manzanas = ordenados(
        sqlx::query_scalar(&format!(
            "INSERT INTO cartografia.manzana (region_id, numero, geom)
             SELECT r, n, {GEOM}
               FROM unnest($1::bigint[], $2::text[], $3::text[]) WITH ORDINALITY AS x(r, n, g, ord)
              ORDER BY ord RETURNING manzana_id"
        ))
        .bind(p.manzanas.iter().map(|m| regiones[m.region]).collect::<Vec<_>>())
        .bind(p.manzanas.iter().map(|m| m.numero.clone()).collect::<Vec<_>>())
        .bind(p.manzanas.iter().map(|m| wkt(&m.rect)).collect::<Vec<_>>())
        .fetch_all(&mut *c)
        .await?,
    );

    let calles = ordenados(
        sqlx::query_scalar(
            "INSERT INTO cartografia.calle (codigo_calle, tipo_vialidad, nombre)
             SELECT co, t, n FROM unnest($1::text[], $2::text[], $3::text[]) WITH ORDINALITY AS x(co, t, n, ord)
              ORDER BY ord RETURNING calle_id",
        )
        .bind(p.calles.iter().map(|x| x.codigo.clone()).collect::<Vec<_>>())
        .bind(p.calles.iter().map(|x| x.tipo.to_owned()).collect::<Vec<_>>())
        .bind(p.calles.iter().map(|x| x.nombre.clone()).collect::<Vec<_>>())
        .fetch_all(&mut *c)
        .await?,
    );

    let tramos = ordenados(
        sqlx::query_scalar(
            "INSERT INTO cartografia.tramo_calle (calle_id, colonia_id, geom)
             SELECT ca, co, ST_Transform(ST_GeomFromText(g, 32615), 4326)
               FROM unnest($1::bigint[], $2::bigint[], $3::text[]) WITH ORDINALITY AS x(ca, co, g, ord)
              ORDER BY ord RETURNING tramo_id",
        )
        .bind(p.tramos.iter().map(|t| calles[t.calle]).collect::<Vec<_>>())
        .bind(p.tramos.iter().map(|t| colonias[t.colonia]).collect::<Vec<_>>())
        .bind(p.tramos.iter().map(|t| t.wkt(ox, oy)).collect::<Vec<_>>())
        .fetch_all(&mut *c)
        .await?,
    );
    sqlx::query(
        "INSERT INTO cartografia.valor_suelo (tramo_id, valor_m2, vigencia, autorizado)
         SELECT t, v, daterange('2026-01-01', '2027-01-01'), true FROM unnest($1::bigint[], $2::numeric[]) AS x(t, v)",
    )
    .bind(&tramos)
    .bind(decimales(p.tramos.iter().map(|t| t.valor_m2)))
    .execute(&mut *c)
    .await?;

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

    // Predios: el trigger calcula superficie_calc_m2 y valida municipio, manzana y traslapes.
    let ls = &p.lotes;
    let col = |f: &dyn Fn(&plan::Lote) -> String| ls.iter().map(f).collect::<Vec<String>>();
    let filas: Vec<(i64, String)> = sqlx::query_as(&format!(
        "INSERT INTO cartografia.predio
           (manzana_id, colonia_id, tramo_frente_id, zona, municipio, localidad, region, manzana, lote,
            digito_verificador, numero_postal, tipo_predio, uso, estado_fisico, tipo_registro,
            superficie_m2, geom, estado, fecha_alta)
         SELECT mz, co, tr, $4, $5, $6, re, nm, lo, dv, np, 'urbano', us::catalogo.uso_predio,
                ef::catalogo.estado_fisico, tr2::catalogo.tipo_registro, su, {GEOM}, 'activo', fa
           FROM unnest($1::bigint[], $2::bigint[], $3::bigint[], $7::text[], $8::text[], $9::text[], $10::text[],
                       $11::text[], $12::text[], $13::text[], $14::text[], $15::numeric[], $16::text[], $17::date[])
                AS x(mz, co, tr, re, nm, lo, dv, np, us, ef, tr2, su, g, fa)
         RETURNING predio_id, clave_catastral"
    ))
    .bind(ls.iter().map(|l| manzanas[l.manzana]).collect::<Vec<_>>())
    .bind(
        ls.iter()
            .map(|l| colonias[p.manzanas[l.manzana].colonia])
            .collect::<Vec<_>>(),
    )
    .bind(ls.iter().map(|l| tramos[l.tramo]).collect::<Vec<_>>())
    .bind(plan::ZONA)
    .bind(plan::MUNICIPIO)
    .bind(plan::LOCALIDAD)
    .bind(col(&|l| p.regiones[p.manzanas[l.manzana].region].numero.clone()))
    .bind(col(&|l| p.manzanas[l.manzana].numero.clone()))
    .bind(col(&|l| l.lote.clone()))
    .bind(col(&|l| l.clave.as_str()[21..].to_owned()))
    .bind(col(&|l| l.numero_postal.clone()))
    .bind(col(&|l| l.uso.to_owned()))
    .bind(col(&|l| l.estado_fisico.to_owned()))
    .bind(col(&|l| l.tipo_registro.to_owned()))
    .bind(ls.iter().map(|l| l.superficie_legal).collect::<Vec<_>>())
    .bind(col(&|l| l.wkt(ox, oy)))
    .bind(ls.iter().map(|l| l.fecha_alta).collect::<Vec<_>>())
    .fetch_all(&mut *c)
    .await?;
    let por_clave: HashMap<String, i64> = filas.into_iter().map(|(id, clave)| (clave, id)).collect();
    let predio = |l: &plan::Lote| por_clave.get(l.clave.as_str()).copied().unwrap_or_default();

    // Construcciones
    let cons: Vec<_> = ls
        .iter()
        .filter_map(|l| l.construccion.as_ref().map(|k| (predio(l), k)))
        .collect();
    sqlx::query(&format!(
        "INSERT INTO cartografia.construccion
           (predio_id, tipologia_id, estado_conservacion, terminacion_obra, anio_construccion, area_m2, niveles, geom)
         SELECT pr, t.tipologia_id, ec, te, an, ar, ni, {GEOM}
           FROM unnest($1::bigint[], $2::text[], $3::text[], $4::text[], $5::smallint[], $6::numeric[],
                       $7::smallint[], $8::text[]) AS x(pr, tc, ec, te, an, ar, ni, g)
           JOIN catalogo.tipologia_construccion t ON t.clave = x.tc"
    ))
    .bind(cons.iter().map(|x| x.0).collect::<Vec<_>>())
    .bind(cons.iter().map(|x| x.1.tipologia.to_owned()).collect::<Vec<_>>())
    .bind(cons.iter().map(|x| x.1.conservacion.to_owned()).collect::<Vec<_>>())
    .bind(cons.iter().map(|x| x.1.terminacion.to_owned()).collect::<Vec<_>>())
    .bind(cons.iter().map(|x| x.1.anio).collect::<Vec<_>>())
    .bind(
        cons.iter()
            .map(|x| {
                use rust_decimal::prelude::FromPrimitive;
                Decimal::from_f64(x.1.rect.area() * f64::from(x.1.niveles))
                    .unwrap_or_default()
                    .round_dp(2)
            })
            .collect::<Vec<_>>(),
    )
    .bind(cons.iter().map(|x| x.1.niveles).collect::<Vec<_>>())
    .bind(cons.iter().map(|x| wkt(&x.1.rect)).collect::<Vec<_>>())
    .execute(&mut *c)
    .await?;

    // Propietarios (vigentes desde la fecha de alta)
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
        regiones: regiones.len(),
        colonias: colonias.len(),
        manzanas: manzanas.len(),
        tramos: tramos.len(),
        predios: por_clave.len(),
        construcciones: cons.len(),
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
