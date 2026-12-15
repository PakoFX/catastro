-- #1064 (RF-MOV-11): cada heredero pide su parte en su propio trámite y varios avanzan a la vez sobre el mismo predio.
-- Antes el segundo esperaba a que se autorizara el primero, con sus 15 días hábiles de oposición. La compra, la
-- sentencia y la herencia del predio completo siguen siendo de una en una.

-- Hay otro cambio validado que no puede ir junto con este: solo van juntas las herencias parciales de la misma persona.
CREATE FUNCTION tramites.cambio_incompatible(p_tramite bigint) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT EXISTS (
        SELECT 1
          FROM tramites.tramite t
          JOIN tramites.tramite_predio x ON x.tramite_id = t.tramite_id
          JOIN tramites.tramite_predio tp ON tp.predio_id = x.predio_id AND tp.tramite_id <> t.tramite_id
          JOIN tramites.tramite o ON o.tramite_id = tp.tramite_id
         WHERE t.tramite_id = p_tramite AND o.tipo = 'cambio_propietario'
           AND o.estado IN ('por_pagar', 'pagado', 'por_autorizar')
           AND (t.motivo_cambio = 'herencia' AND o.motivo_cambio = 'herencia'
                AND t.porcentaje < 100 AND o.porcentaje < 100
                AND t.transmite_id = o.transmite_id) IS NOT TRUE)
$$;
REVOKE EXECUTE ON FUNCTION tramites.cambio_incompatible(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.cambio_incompatible(bigint) TO catastro_app;

-- Igual que en la 0114, con la regla de arriba y el tope: entre todas las herencias no se pasa de la parte de quien transmite.
CREATE OR REPLACE FUNCTION tramites.motivo_no_cambio(p_tramite bigint) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT CASE
        WHEN p.predio_id IS NULL THEN 'La clave no está en el padrón: si la escritura ya está a su nombre debe pedir un alta; rechaza la escritura con ese motivo'
        WHEN p.estado <> 'activo' THEN 'El predio no está activo'
        WHEN NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia))
            THEN 'El predio no tiene propietario registrado'
        WHEN t.porcentaje < 100 AND NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                                                 WHERE pp.predio_id = p.predio_id AND pp.persona_id = t.transmite_id
                                                   AND upper_inf(pp.vigencia) AND pp.porcentaje >= t.porcentaje)
            THEN 'Quien transmite no es dueño vigente de ese porcentaje'
        WHEN tramites.cambio_incompatible(t.tramite_id)
          OR EXISTS (SELECT 1 FROM tramites.tramite o JOIN tramites.tramite_predio tp USING (tramite_id)
                      WHERE tp.predio_id = p.predio_id AND o.tipo IN ('fusion', 'subdivision', 'baja')
                        AND o.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado'))
            THEN 'El predio ya tiene un movimiento en curso'
        WHEN t.porcentaje < 100 AND t.porcentaje + (SELECT coalesce(sum(o.porcentaje), 0)
                               FROM tramites.tramite o JOIN tramites.tramite_predio tp USING (tramite_id)
                              WHERE tp.predio_id = p.predio_id AND o.tipo = 'cambio_propietario' AND o.tramite_id <> t.tramite_id
                                AND o.estado IN ('por_pagar', 'pagado', 'por_autorizar'))
             > (SELECT sum(pp.porcentaje) FROM padron.propietario_predio pp
                 WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia) AND pp.persona_id = t.transmite_id)
            THEN 'Entre todos los herederos piden más de lo que tiene quien transmite'
        WHEN EXISTS (SELECT 1 FROM padron.historial_predial h
                      WHERE h.predio_id = p.predio_id AND h.saldo > 0 AND NOT padron.predial_prescrito(h.ejercicio, h.periodo))
            THEN CASE WHEN t.estado = 'en_revision'
                      THEN 'Hay predial pendiente: rechaza el documento con ese motivo, para que el solicitante lo arregle con el dueño'
                      ELSE 'Hay predial pendiente' END
    END
      FROM tramites.tramite t
      LEFT JOIN tramites.tramite_predio x USING (tramite_id)
      LEFT JOIN cartografia.predio p ON p.predio_id = x.predio_id
     WHERE t.tramite_id = p_tramite
$$;
