-- #630 (RF-CAS-05): `repartir_casos` agenda su siguiente corrida dentro de la misma transacción. Si una corrida falla,
-- esa agenda también se deshace; agotados los intentos (o descartado el trabajo) nadie volvía a repartir. Ahora el
-- worker comprueba cada tanto que haya una corrida viva y, si no, la agenda.
CREATE FUNCTION tramites.asegurar_reparto() RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('tramites.asegurar_reparto'));
    INSERT INTO auditoria.cola_trabajo (tipo, payload, ejecutar_en)
    SELECT 'repartir_casos', '{"tipo": "repartir_casos"}', now() + interval '1 hour'
     WHERE NOT EXISTS (SELECT 1 FROM auditoria.cola_trabajo
                        WHERE tipo = 'repartir_casos' AND terminado_en IS NULL
                          AND (intentos < max_intentos OR bloqueado_hasta > now()));
    RETURN FOUND;
END $$;
REVOKE EXECUTE ON FUNCTION tramites.asegurar_reparto() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.asegurar_reparto() TO catastro_app;
