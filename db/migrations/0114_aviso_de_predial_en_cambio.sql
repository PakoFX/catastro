-- #701 (RF-MOV-11): con predial pendiente el Gestor no puede aprobar el último documento, pero el aviso no decía qué
-- hacer y el trámite se quedaba en revisión sin que el solicitante lo supiera. Rechazar el documento con ese motivo lo
-- manda a observaciones. Igual que en 0048; solo cambia ese mensaje.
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
        WHEN tramites.cambio_en_curso(ARRAY[p.predio_id], t.tramite_id)
          OR EXISTS (SELECT 1 FROM tramites.tramite o JOIN tramites.tramite_predio tp USING (tramite_id)
                      WHERE tp.predio_id = p.predio_id AND o.tipo IN ('fusion', 'subdivision', 'baja')
                        AND o.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado'))
            THEN 'El predio ya tiene un movimiento en curso'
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
