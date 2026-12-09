-- EVE-5 (RF-MOV-11): al transmitir, el acceso por vínculo se revisa por quien vinculó y por el dueño cuyos datos probó.
-- Antes solo se comparaba `propietario_id`, pero la RLS (`predio_ciudadano_vinculado`) da el acceso por `persona_id`:
--  * un cotitular que vende su parte y se había vinculado con los datos de otro cotitular que sigue conservaba el acceso;
--  * un dueño que sigue, vinculado con los datos de quien vendió, perdía su vínculo.
-- Ahora el vínculo se conserva si quien vinculó sigue siendo dueño. Si no lo es, se borra cuando el dueño cuyos datos usó
-- ya no lo es o cuando quien vinculó fue dueño y dejó de serlo. El familiar que nunca fue dueño conserva el acceso
-- mientras el dueño cuyos datos probó lo siga siendo.
CREATE OR REPLACE FUNCTION padron.quitar_vinculos_de_exduenos(p_predio bigint) RETURNS void
LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    DELETE FROM padron.predio_vinculado v
     WHERE v.predio_id = p_predio
       AND NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                        WHERE pp.predio_id = v.predio_id AND pp.persona_id = v.persona_id AND upper_inf(pp.vigencia))
       AND (NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                         WHERE pp.predio_id = v.predio_id AND pp.persona_id = v.propietario_id AND upper_inf(pp.vigencia))
            OR EXISTS (SELECT 1 FROM padron.propietario_predio pp
                        WHERE pp.predio_id = v.predio_id AND pp.persona_id = v.persona_id))
$$;
