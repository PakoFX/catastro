-- =====================================================================
-- Vistas de lectura · Catastro Coatzacoalcos · v0.1
--
-- Reglas:
--   * Vistas normales con security_invoker = true: respetan el RLS de
--     predio (sin eso, una vista corre con permisos de su dueño y el
--     ciudadano vería predios ajenos).
--   * Vistas materializadas SOLO para agregados o datos que cambian por
--     lotes. No tienen RLS: no exponen datos por persona y solo se dan
--     a roles de personal.
--   * Ninguna regla legal (baja sin adeudo, emisión) lee una vista
--     materializada si su fuente cambia en línea.
-- =====================================================================

-- ---------------------------------------------------------------------
-- 1) Adeudo predial por predio  (materializada)
--    Fuente: historial_predial, que solo cambia cuando se carga el lote
--    de Tesorería. Se refresca al final de cada carga, así que nunca
--    está desfasada respecto a su fuente.
-- ---------------------------------------------------------------------
CREATE MATERIALIZED VIEW padron.mv_adeudo_predio AS
SELECT h.predio_id,
       sum(h.saldo)                                         AS saldo_total,
       count(*) FILTER (WHERE h.saldo > 0)                  AS periodos_con_adeudo,
       min(h.ejercicio) FILTER (WHERE h.saldo > 0)          AS primer_ejercicio_adeudo,
       max(h.fecha_pago)                                    AS ultimo_pago,
       bool_and(h.saldo <= 0)                               AS al_corriente
FROM padron.historial_predial h
GROUP BY h.predio_id;

CREATE UNIQUE INDEX mv_adeudo_predio_pk ON padron.mv_adeudo_predio (predio_id);   -- requerido para REFRESH CONCURRENTLY

-- ---------------------------------------------------------------------
-- 2) Ficha del predio  (normal, respeta RLS)
--    Lo que piden el panel lateral del mapa, la búsqueda y la cédula:
--    predio + ubicación + calle de frente + valor de suelo vigente +
--    titular principal + adeudo. Un solo SELECT para la API.
-- ---------------------------------------------------------------------
CREATE VIEW cartografia.v_predio_ficha WITH (security_invoker = true) AS
SELECT p.predio_id,
       p.uuid_publico,
       p.clave_catastral,
       p.estado,
       p.tipo_predio,
       p.uso,
       p.tipo_registro,
       p.exento,
       p.superficie_m2,
       p.superficie_calc_m2,
       r.zona, r.numero AS region_numero, r.tipo_zona,
       z.numero         AS manzana_numero,
       c.nombre         AS colonia,
       c.codigo_postal,
       ca.nombre        AS calle_frente,
       p.numero_postal,
       vs.valor_m2      AS valor_suelo_m2,
       coalesce(vs.autorizado, false) AS valor_autorizado,
       t.persona_id     AS titular_id,
       t.nombre_titular,
       t.copropietarios,
       coalesce(a.saldo_total, 0)     AS saldo_predial,
       coalesce(a.al_corriente, true) AS al_corriente
FROM cartografia.predio p
LEFT JOIN cartografia.manzana z      ON z.manzana_id = p.manzana_id
LEFT JOIN cartografia.region r       ON r.region_id = z.region_id
LEFT JOIN cartografia.colonia c      ON c.colonia_id = p.colonia_id
LEFT JOIN cartografia.tramo_calle tc ON tc.tramo_id = p.tramo_frente_id
LEFT JOIN cartografia.calle ca       ON ca.calle_id = tc.calle_id
LEFT JOIN cartografia.valor_suelo vs ON vs.tramo_id = p.tramo_frente_id
                                    AND vs.vigencia @> current_date
LEFT JOIN LATERAL (                      -- titular = mayor porcentaje vigente (regla del PDF)
    SELECT pp.persona_id,
           coalesce(pe.razon_social,
                    concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS nombre_titular,
           count(*) OVER () - 1 AS copropietarios
    FROM padron.propietario_predio pp
    JOIN padron.persona pe ON pe.persona_id = pp.persona_id
    WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia)
    ORDER BY pp.porcentaje DESC, pp.vinculo_id
    LIMIT 1
) t ON true
LEFT JOIN padron.mv_adeudo_predio a  ON a.predio_id = p.predio_id;

-- ---------------------------------------------------------------------
-- 3) Mis predios  (normal, respeta RLS)
--    Lista del ciudadano: el RLS ya filtra; la vista solo agrega la
--    cédula vigente para mostrar "vigente hasta".
-- ---------------------------------------------------------------------
CREATE VIEW cartografia.v_mis_predios WITH (security_invoker = true) AS
SELECT f.uuid_publico, f.clave_catastral, f.colonia, f.calle_frente, f.numero_postal,
       f.superficie_m2, f.estado, f.al_corriente,
       ce.folio              AS cedula_folio,
       ce.fecha_vencimiento  AS cedula_vence
FROM cartografia.v_predio_ficha f
LEFT JOIN tramites.cedula_catastral ce ON ce.predio_id = f.predio_id AND ce.estado = 'vigente';

-- ---------------------------------------------------------------------
-- 4) Bandeja de ventanilla  (normal)
--    Trámites abiertos con lo que la ventanilla necesita para priorizar.
--    Reemplaza ~6 consultas por pantalla.
-- ---------------------------------------------------------------------
CREATE VIEW tramites.v_bandeja AS
SELECT t.tramite_id,
       t.folio,
       t.tipo,
       t.estado,
       t.fecha_solicitud,
       t.fecha_limite,
       t.fecha_limite - current_date                       AS dias_naturales_restantes,
       coalesce(pe.razon_social,
                concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS titular,
       (SELECT string_agg(p.clave_catastral, ', ' ORDER BY p.clave_catastral)
          FROM tramites.tramite_predio tp
          JOIN cartografia.predio p ON p.predio_id = tp.predio_id
         WHERE tp.tramite_id = t.tramite_id)               AS claves,
       d.total            AS docs_total,
       d.por_revisar      AS docs_por_revisar,
       d.rechazados       AS docs_rechazados,
       t.atendido_por
FROM tramites.tramite t
JOIN padron.persona pe ON pe.persona_id = t.titular_id
LEFT JOIN LATERAL (
    SELECT count(*)                                                   AS total,
           count(*) FILTER (WHERE estado = 'en_revision_manual')      AS por_revisar,
           count(*) FILTER (WHERE estado = 'rechazado')               AS rechazados
    FROM tramites.documento WHERE tramite_id = t.tramite_id
) d ON true
WHERE t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado');

-- ---------------------------------------------------------------------
-- 5) Verificador público del QR  (normal, security_barrier)
--    Lo único que ve alguien sin sesión al escanear: tipo, folio,
--    estado y vigencia. Sin nombres, sin montos, sin IDs internos.
-- ---------------------------------------------------------------------
CREATE VIEW tramites.v_verificador_publico WITH (security_barrier = true) AS
SELECT codigo_verificacion, 'cedula'::text AS tipo, folio, clave_catastral,
       estado::text, fecha_emision, fecha_vencimiento
FROM tramites.cedula_catastral
UNION ALL
SELECT n.codigo_verificacion, 'no_adeudo', n.folio, p.clave_catastral,
       n.estado::text, n.fecha_emision, n.fecha_vencimiento
FROM tramites.constancia_no_adeudo n
JOIN cartografia.predio p ON p.predio_id = n.predio_id
UNION ALL
SELECT codigo_verificacion, 'recibo', folio, NULL,
       CASE WHEN cancelado_en IS NULL THEN 'vigente' ELSE 'cancelado' END,
       emitido_en, NULL
FROM pagos.recibo_oficial;
-- (la API consulta SIEMPRE con WHERE codigo_verificacion = $1; cada tabla ya tiene índice único ahí)

-- ---------------------------------------------------------------------
-- 6) Servicios por calle y por colonia  (materializadas)
--    El panel del Director/ANA: % de predios con cada servicio.
--    Agrega toda la ciudad: caro en vivo, barato precalculado.
--    Refresco nocturno + al capturar un lote de servicios.
-- ---------------------------------------------------------------------
CREATE MATERIALIZED VIEW cartografia.mv_servicio_tramo_actual AS
SELECT DISTINCT ON (tramo_id, servicio) tramo_id, servicio, disponible, fecha
FROM cartografia.servicio_tramo
ORDER BY tramo_id, servicio, fecha DESC;

CREATE UNIQUE INDEX mv_servicio_tramo_actual_pk ON cartografia.mv_servicio_tramo_actual (tramo_id, servicio);

CREATE MATERIALIZED VIEW cartografia.mv_servicios_calle AS
WITH base AS (
    SELECT tc.calle_id, p.predio_id, s.servicio, s.disponible
    FROM cartografia.predio p
    JOIN cartografia.tramo_calle tc ON tc.tramo_id = p.tramo_frente_id
    JOIN cartografia.mv_servicio_tramo_actual s ON s.tramo_id = tc.tramo_id
    WHERE p.estado = 'activo'
)
SELECT ca.calle_id,
       ca.nombre AS calle,
       count(DISTINCT b.predio_id) AS predios,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'energia_electrica'      AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_energia,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'alumbrado_publico'      AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_alumbrado,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'agua_potable'           AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_agua,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'drenaje_sanitario'      AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_drenaje,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'pavimento'              AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_pavimento,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'banquetas_guarniciones' AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_banquetas,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'recoleccion_residuos'   AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_residuos,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'transporte_publico'     AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_transporte,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'internet_telefonia'     AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_internet,
       count(*) FILTER (WHERE b.disponible)::numeric / nullif(count(DISTINCT b.predio_id), 0) AS servicios_promedio  -- para el ranking
FROM base b
JOIN cartografia.calle ca ON ca.calle_id = b.calle_id
GROUP BY ca.calle_id, ca.nombre;

CREATE UNIQUE INDEX mv_servicios_calle_pk ON cartografia.mv_servicios_calle (calle_id);
CREATE INDEX mv_servicios_calle_rank ON cartografia.mv_servicios_calle (servicios_promedio);

CREATE MATERIALIZED VIEW cartografia.mv_servicios_colonia AS
WITH base AS (
    SELECT p.colonia_id, p.predio_id, s.servicio, s.disponible
    FROM cartografia.predio p
    JOIN cartografia.mv_servicio_tramo_actual s ON s.tramo_id = p.tramo_frente_id
    WHERE p.estado = 'activo' AND p.colonia_id IS NOT NULL
)
SELECT c.colonia_id,
       c.nombre AS colonia,
       count(DISTINCT b.predio_id) AS predios,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'energia_electrica'      AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_energia,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'alumbrado_publico'      AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_alumbrado,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'agua_potable'           AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_agua,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'drenaje_sanitario'      AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_drenaje,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'pavimento'              AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_pavimento,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'banquetas_guarniciones' AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_banquetas,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'recoleccion_residuos'   AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_residuos,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'transporte_publico'     AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_transporte,
       round(100.0 * count(*) FILTER (WHERE b.servicio = 'internet_telefonia'     AND b.disponible) / nullif(count(DISTINCT b.predio_id), 0), 1) AS pct_internet
FROM base b
JOIN cartografia.colonia c ON c.colonia_id = b.colonia_id
GROUP BY c.colonia_id, c.nombre;

CREATE UNIQUE INDEX mv_servicios_colonia_pk ON cartografia.mv_servicios_colonia (colonia_id);

-- ---------------------------------------------------------------------
-- 7) Refresco: una función que llama el worker (cola_trabajo)
--    CONCURRENTLY = los lectores no se bloquean mientras se recalcula.
--    El orden importa: servicios_tramo_actual alimenta a las otras dos.
-- ---------------------------------------------------------------------
CREATE FUNCTION auditoria.refrescar_vistas(p_grupo text) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    IF p_grupo IN ('predial', 'todo') THEN
        REFRESH MATERIALIZED VIEW CONCURRENTLY padron.mv_adeudo_predio;
    END IF;
    IF p_grupo IN ('servicios', 'todo') THEN
        REFRESH MATERIALIZED VIEW CONCURRENTLY cartografia.mv_servicio_tramo_actual;
        REFRESH MATERIALIZED VIEW CONCURRENTLY cartografia.mv_servicios_calle;
        REFRESH MATERIALIZED VIEW CONCURRENTLY cartografia.mv_servicios_colonia;
    END IF;
END $$;

-- Permisos (al desplegar):
-- GRANT SELECT ON cartografia.v_predio_ficha, cartografia.v_mis_predios, tramites.v_bandeja TO catastro_app;
-- GRANT SELECT ON cartografia.mv_servicios_calle, cartografia.mv_servicios_colonia TO catastro_app;  -- la API solo los sirve a DIR y ANA
-- GRANT SELECT ON tramites.v_verificador_publico TO catastro_publico;  -- rol sin sesión, SOLO esta vista
