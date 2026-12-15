-- La unidad del adeudo es el bimestre del padrón, incluso si se cambia de folio o solicitante.
CREATE FUNCTION pagos.predial_con_intento(p_predio bigint, p_bimestres bigint[], p_folio_actual text)
RETURNS boolean LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog AS $$
    SELECT EXISTS (
        SELECT 1 FROM pagos.intento_cargo i
          JOIN pagos.orden_pago_concepto c USING (orden_pago_id)
          JOIN padron.historial_predial h USING (historial_id)
          JOIN tramites.tramite t ON t.tramite_id = i.tramite_id
         WHERE h.predio_id = p_predio AND h.historial_id = ANY(p_bimestres)
           AND t.tipo = 'predial' AND t.folio IS DISTINCT FROM p_folio_actual
           AND i.estado IN ('preparado', 'enviado', 'revision', 'pendiente')
    )
$$;
REVOKE EXECUTE ON FUNCTION pagos.predial_con_intento(bigint, bigint[], text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION pagos.predial_con_intento(bigint, bigint[], text) TO catastro_app;
