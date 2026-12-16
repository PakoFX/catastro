-- #1116: en Mis trámites, el predio salía en «—» cuando el ciudadano ya no lo veía (lo vendió, se dio de baja, se
-- fusionó o se subdividió): el RLS de cartografia.predio solo le deja ver lo que es suyo hoy. Ahora el trámite guarda
-- la clave y la dirección del predio (el último dato conocido) y la API las da aunque el predio ya no se vea.
-- La ficha del predio sigue protegida: solo se guardan esos dos textos.
--
-- tramite_predio.clave y .direccion se llenan al crear el trámite y se actualizan cuando el predio cambia de clave o de
-- dirección (un alta recibe su clave al final). situacion_predio dice por qué ya no se ve: 'baja', 'transferido' o
-- 'desvinculado', y solo a quien pidió el trámite.
--
-- Si se revierte la versión: las columnas, los triggers y las funciones se quedan; la API anterior no los usa.

ALTER TABLE tramites.tramite_predio
    ADD COLUMN clave text,
    ADD COLUMN direccion text;

COMMENT ON COLUMN tramites.tramite_predio.clave IS '#1116: clave catastral del predio, último dato conocido (para el historial).';
COMMENT ON COLUMN tramites.tramite_predio.direccion IS '#1116: calle y número (o el domicilio declarado del alta), último dato conocido.';

-- La misma dirección que la lista de trámites: calle de frente y número, o lo que declaró quien pidió el alta (#689).
CREATE FUNCTION tramites.datos_predio(p_predio bigint, OUT clave text, OUT direccion text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT p.clave_catastral::text,
           coalesce(nullif(concat_ws(' ', ca.nombre, p.numero_postal), ''), nullif(p.domicilio_declarado, ''))
      FROM cartografia.predio p
      LEFT JOIN cartografia.tramo_calle tc ON tc.tramo_id = p.tramo_frente_id
      LEFT JOIN cartografia.calle ca ON ca.calle_id = tc.calle_id
     WHERE p.predio_id = p_predio
$$;
-- Solo la usan los triggers de abajo (que corren como dueño): nadie más la llama.
REVOKE EXECUTE ON FUNCTION tramites.datos_predio(bigint) FROM PUBLIC;

CREATE FUNCTION tramites.fn_foto_predio() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    SELECT d.clave, d.direccion INTO NEW.clave, NEW.direccion FROM tramites.datos_predio(NEW.predio_id) d;
    RETURN NEW;
END $$;

CREATE TRIGGER foto_predio BEFORE INSERT ON tramites.tramite_predio
    FOR EACH ROW EXECUTE FUNCTION tramites.fn_foto_predio();

-- Si el predio cambia de clave o de dirección, sus trámites guardan lo nuevo; lo que ya no tenga dato se conserva.
CREATE FUNCTION tramites.fn_refrescar_foto_predio() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    UPDATE tramites.tramite_predio tp
       SET clave = coalesce(d.clave, tp.clave), direccion = coalesce(d.direccion, tp.direccion)
      FROM tramites.datos_predio(NEW.predio_id) d
     WHERE tp.predio_id = NEW.predio_id
       AND (coalesce(d.clave, tp.clave), coalesce(d.direccion, tp.direccion)) IS DISTINCT FROM (tp.clave, tp.direccion);
    RETURN NULL;
END $$;

CREATE TRIGGER foto_en_tramites AFTER UPDATE OF clave_catastral, numero_postal, tramo_frente_id, domicilio_declarado
    ON cartografia.predio FOR EACH ROW EXECUTE FUNCTION tramites.fn_refrescar_foto_predio();

-- Por qué quien pidió el trámite ya no ve su predio. A nadie más le responde (NULL), y no dice nada del predio
-- que no sea esto: ni dueño nuevo, ni datos de la ficha.
CREATE FUNCTION tramites.situacion_predio(p_tramite bigint, p_predio bigint) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT CASE
             WHEN p.estado = 'baja' THEN 'baja'
             WHEN EXISTS (SELECT 1 FROM padron.propietario_predio pp
                           WHERE pp.predio_id = p.predio_id AND pp.persona_id = seguridad.dueno_actual())
                  AND NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                                   WHERE pp.predio_id = p.predio_id AND pp.persona_id = seguridad.dueno_actual()
                                     AND upper_inf(pp.vigencia)) THEN 'transferido'
             ELSE 'desvinculado'
           END
      FROM tramites.tramite t
      JOIN tramites.tramite_predio tp ON tp.tramite_id = t.tramite_id AND tp.predio_id = p_predio
      JOIN cartografia.predio p ON p.predio_id = tp.predio_id
     WHERE t.tramite_id = p_tramite AND t.solicitante_id = seguridad.usuario_actual()
$$;

-- Los trámites que ya existen: la foto de hoy.
UPDATE tramites.tramite_predio tp
   SET (clave, direccion) = (SELECT d.clave, d.direccion FROM tramites.datos_predio(tp.predio_id) d);
