-- RF-CAS-01 y RF-CAS-05 (ADR-0010): el historial del caso suma lo que hace el Gestor, y la bandeja
-- cuenta el plazo en días hábiles.
--
-- 1. El Gestor escribe sus propios movimientos: `tomar` (al tomarlo o al empezar a trabajarlo) y
--    `soltar` (siempre con motivo). El reparto, la reasignación y la liberación siguen en 0052.
-- 2. `tramites.dias_habiles_hasta(fecha)`: días hábiles que faltan para la fecha límite; 0 si vence
--    hoy y negativo si ya pasó. Sin sábados, domingos ni días inhábiles, en hora de Coatzacoalcos.

ALTER TABLE tramites.caso_movimiento
    ADD CONSTRAINT soltar_con_motivo CHECK (tipo <> 'soltar' OR length(trim(motivo)) >= 5);

CREATE POLICY caso_movimiento_gestor ON tramites.caso_movimiento FOR INSERT
    WITH CHECK (seguridad.rol_actual() = 'GES' AND por = seguridad.usuario_actual()
                AND (tipo = 'tomar' AND a = por AND de IS NULL
                     OR tipo = 'soltar' AND de = por AND a IS NULL));
GRANT INSERT ON tramites.caso_movimiento TO catastro_app;

CREATE FUNCTION tramites.dias_habiles_hasta(p_fecha date) RETURNS int
LANGUAGE sql STABLE SET search_path = pg_catalog, public AS $$
    SELECT CASE WHEN p_fecha < h.d THEN -1 ELSE 1 END
           * (SELECT count(*)::int
                FROM generate_series(least(p_fecha, h.d) + 1, greatest(p_fecha, h.d), interval '1 day') AS g(d)
               WHERE extract(isodow FROM g.d) < 6
                 AND NOT EXISTS (SELECT 1 FROM catalogo.dia_inhabil i WHERE i.fecha = g.d::date))
      FROM (SELECT (now() AT TIME ZONE 'America/Mexico_City')::date AS d) AS h
$$;
