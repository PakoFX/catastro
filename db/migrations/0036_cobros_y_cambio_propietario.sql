-- =====================================================================
-- 0036 · Cobro antes del trabajo y cambio de propietario (ADR-0007)
--
-- RF-COB-01: GES propone los cobros de alta, fusión y subdivisión; DIR los
-- autoriza, devuelve o rechaza; se pagan antes de abrir la orden de trabajo.
-- RF-MOV-11: el cambio de propietario no bloquea el predio hasta que GES
-- valida el documento, se cobra, respeta porcentajes y quita accesos.
-- =====================================================================

-- 1) Cobros -------------------------------------------------------------
ALTER TABLE pagos.orden_pago
    ADD COLUMN propuesta_por  bigint REFERENCES seguridad.usuario,
    ADD COLUMN autorizada_por bigint REFERENCES seguridad.usuario,
    ADD COLUMN observaciones  text,
    ADD CONSTRAINT autoriza_otra_persona CHECK (propuesta_por IS NULL OR autorizada_por IS NULL OR autorizada_por <> propuesta_por),
    ADD CONSTRAINT por_autorizar_con_autor CHECK (estado <> 'por_autorizar' OR propuesta_por IS NOT NULL);
DROP INDEX pagos.orden_pago_una_pendiente;
CREATE UNIQUE INDEX orden_pago_una_viva ON pagos.orden_pago (tramite_id) WHERE estado IN ('pendiente', 'por_autorizar');

CREATE OR REPLACE FUNCTION seguridad.fn_permiso_prohibido(p_base char(3), p_permiso text) RETURNS boolean
LANGUAGE sql IMMUTABLE AS $$
    SELECT CASE p_base
        WHEN 'ADM' THEN p_permiso ~ '^(tramite|cedula|movimiento|controversia|pago|recibo|cobro):'
        WHEN 'GES' THEN p_permiso ~ '^(pago:resolver|recibo:cancelar|cobro:autorizar|movimiento:autorizar|cedula:firmar|controversia:resolver):'
        WHEN 'DIR' THEN p_permiso ~ '^(pago:proponer|recibo:pedir_cancelacion|cobro:proponer|predio:trazar|ot:abrir|cedula:editar):'
        ELSE false END
$$;
INSERT INTO seguridad.permiso (permiso, descripcion) VALUES
    ('cobro:proponer:todos',  'Proponer los cobros de un movimiento'),
    ('cobro:autorizar:todos', 'Autorizar, devolver o rechazar los cobros de un movimiento');
INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT r.rol_id, v.permiso
  FROM (VALUES ('GES', 'cobro:proponer:todos'), ('DIR', 'cobro:autorizar:todos')) AS v(clave, permiso)
  JOIN seguridad.rol r ON r.clave = v.clave;

-- Montos de referencia del prototipo: se cambian en Catálogos y tarifas.
INSERT INTO catalogo.tarifa (tipo_tramite, concepto, monto, vigencia)
SELECT v.tipo::catalogo.tipo_tramite, v.concepto, v.monto, daterange('2026-01-01', NULL)
  FROM (VALUES
    (1, 'alta',               'Plano catastral (hasta 1,000 m²)',      500.00),
    (2, 'alta',               'Plano: cada 100 m² adicionales',         50.00),
    (3, 'fusion',             'Fusión de predios',                     500.00),
    (4, 'subdivision',        'Subdivisión (por lote)',                250.00),
    (5, 'cambio_propietario', 'Cambio de propietario',                 300.00)) AS v(n, tipo, concepto, monto)
 -- Si ya se publicó una del mismo concepto, esa manda.
 WHERE NOT EXISTS (SELECT 1 FROM catalogo.tarifa t WHERE t.tipo_tramite = v.tipo::catalogo.tipo_tramite AND t.concepto = v.concepto)
 ORDER BY v.n;

ALTER POLICY orden_alta ON pagos.orden_pago
    WITH CHECK (EXISTS (SELECT 1 FROM tramites.tramite t
                         WHERE t.tramite_id = orden_pago.tramite_id
                           AND (coalesce(seguridad.rol_actual(), '') = ''
                                OR (seguridad.rol_actual() = 'GES' AND orden_pago.estado = 'por_autorizar')
                                OR (t.solicitante_id = seguridad.usuario_actual() AND orden_pago.estado = 'pendiente'))));
ALTER POLICY orden_cambio ON pagos.orden_pago
    WITH CHECK (coalesce(seguridad.rol_actual(), '') = '' OR estado = 'expirada'
                OR (seguridad.rol_actual() = 'DIR' AND estado IN ('pendiente', 'cancelada') AND autorizada_por = seguridad.usuario_actual()));

-- El personal solo decide lo que está por autorizar; nunca marca pagada ni toca el monto.
CREATE FUNCTION pagos.fn_orden_personal() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF coalesce(seguridad.rol_actual(), '') NOT IN ('GES', 'DIR') THEN
        RETURN NEW;
    END IF;
    IF (NEW.monto, NEW.tramite_id, NEW.order_id) IS DISTINCT FROM (OLD.monto, OLD.tramite_id, OLD.order_id)
       OR (NEW.estado IN ('pendiente', 'cancelada') AND OLD.estado <> 'por_autorizar')
       OR (NEW.estado = 'expirada' AND OLD.estado NOT IN ('pendiente', 'expirada')) THEN
        RAISE EXCEPTION 'la orden de pago no se cambia a mano' USING ERRCODE = 'P0020';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER orden_personal BEFORE UPDATE ON pagos.orden_pago FOR EACH ROW EXECUTE FUNCTION pagos.fn_orden_personal();

-- Un alta que no procede cierra su borrador como baja; nunca tuvo clave ni geometría.
ALTER TABLE cartografia.predio
    DROP CONSTRAINT activo_tiene_clave,
    ADD CONSTRAINT activo_tiene_clave CHECK (estado IN ('en_tramite', 'baja') OR (clave_catastral IS NOT NULL AND geom IS NOT NULL));

-- 2) Cambio de propietario ----------------------------------------------
ALTER TABLE tramites.tramite
    ADD COLUMN clave_solicitada text,
    ADD COLUMN motivo_cambio    text CHECK (motivo_cambio IN ('compra', 'herencia', 'sentencia')),
    ADD COLUMN porcentaje       numeric(5,2) CHECK (porcentaje > 0 AND porcentaje <= 100),
    ADD COLUMN transmite_id     bigint REFERENCES padron.persona;
UPDATE tramites.tramite t SET clave_solicitada = p.clave_catastral
  FROM tramites.tramite_predio tp JOIN cartografia.predio p USING (predio_id)
 WHERE tp.tramite_id = t.tramite_id AND t.tipo = 'cambio_propietario';

-- La búsqueda responde lo mismo exista o no el predio: nunca un motivo de otros. Solo dice al solicitante
-- lo suyo (ya es dueño de todo, o ya tiene una solicitud abierta con esa clave).
DROP FUNCTION tramites.predio_para_compra(text);
CREATE FUNCTION tramites.predio_para_cambio(p_clave text, p_curp_transmite text)
RETURNS TABLE (predio_id bigint, transmite_id bigint, motivo text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT p.predio_id,
           (SELECT pe.persona_id FROM padron.persona pe
              JOIN padron.propietario_predio pp ON pp.persona_id = pe.persona_id AND pp.predio_id = p.predio_id AND upper_inf(pp.vigencia)
             WHERE pe.curp = p_curp_transmite OR pe.rfc = p_curp_transmite LIMIT 1),
           CASE
               WHEN EXISTS (SELECT 1 FROM tramites.tramite t
                             WHERE t.solicitante_id = seguridad.usuario_actual() AND t.clave_solicitada = p_clave
                               AND t.tipo = 'cambio_propietario' AND t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado'))
                   THEN 'Ya tienes una solicitud abierta con esa clave'
               WHEN EXISTS (SELECT 1 FROM padron.propietario_predio pp
                             WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia)
                               AND pp.persona_id = seguridad.persona_actual() AND pp.porcentaje = 100)
                   THEN 'Ya eres propietario de este predio'
           END
      FROM (SELECT 1) uno LEFT JOIN cartografia.predio p ON p.clave_catastral = p_clave
$$;
REVOKE EXECUTE ON FUNCTION tramites.predio_para_cambio(text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.predio_para_cambio(text, text) TO catastro_app;

-- Un cambio ya validado por GES (por pagar en adelante) sí bloquea otros movimientos del predio.
CREATE FUNCTION tramites.cambio_en_curso(p_predios bigint[], p_excepto bigint DEFAULT NULL) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT EXISTS (SELECT 1 FROM tramites.tramite t JOIN tramites.tramite_predio tp USING (tramite_id)
                    WHERE tp.predio_id = ANY (p_predios) AND t.tipo = 'cambio_propietario'
                      AND t.estado IN ('por_pagar', 'pagado', 'por_autorizar') AND t.tramite_id IS DISTINCT FROM p_excepto)
$$;
REVOKE EXECUTE ON FUNCTION tramites.cambio_en_curso(bigint[], bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.cambio_en_curso(bigint[], bigint) TO catastro_app;

CREATE OR REPLACE FUNCTION cartografia.motivo_no_movimiento(p_tipo text, p_predios bigint[])
RETURNS text LANGUAGE sql STABLE AS $$
    SELECT CASE
        WHEN p_tipo = 'fusion' AND count(*) < 2 THEN 'Elige al menos dos predios para fusionar'
        WHEN p_tipo = 'subdivision' AND count(*) <> 1 THEN 'Se subdivide un predio a la vez'
        WHEN p_tipo = 'baja' AND count(*) <> 1 THEN 'Se da de baja un predio a la vez'
        WHEN count(*) <> cardinality(p_predios) OR bool_or(p.estado <> 'activo')
            THEN 'Todos los predios deben estar activos'
        WHEN tramites.cambio_en_curso(p_predios) THEN 'Hay un cambio de propietario en curso'
        WHEN p_tipo <> 'baja' AND bool_or(p.geom IS NULL) THEN 'Todos los predios deben estar trazados'
        WHEN p_tipo = 'fusion' AND count(DISTINCT p.manzana_id) > 1 THEN 'Los predios deben estar en la misma manzana'
        WHEN p_tipo = 'fusion'
         AND ST_NumGeometries(ST_Union(ST_Buffer(ST_Transform(p.geom, 32615), 0.01))) > 1
            THEN 'Los predios no colindan'
        WHEN p_tipo = 'fusion' AND count(DISTINCT (
                SELECT string_agg(pp.persona_id || ':' || pp.porcentaje, ',' ORDER BY pp.persona_id)
                  FROM padron.propietario_predio pp
                 WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia))) > 1
            THEN 'Los predios deben tener los mismos propietarios'
        WHEN EXISTS (SELECT 1 FROM padron.historial_predial h WHERE h.predio_id = ANY (p_predios) AND h.saldo > 0)
            THEN 'Hay predial pendiente; ponte al corriente antes del movimiento'
    END
      FROM cartografia.predio p
     WHERE p.predio_id = ANY (p_predios)
$$;

-- Por qué un cambio validado no puede seguir. La corre GES al aprobar el expediente y DIR al autorizar.
CREATE FUNCTION tramites.motivo_no_cambio(p_tramite bigint) RETURNS text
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
        WHEN EXISTS (SELECT 1 FROM padron.historial_predial h WHERE h.predio_id = p.predio_id AND h.saldo > 0)
            THEN 'Hay predial pendiente'
    END
      FROM tramites.tramite t
      LEFT JOIN tramites.tramite_predio x USING (tramite_id)
      LEFT JOIN cartografia.predio p ON p.predio_id = x.predio_id
     WHERE t.tramite_id = p_tramite
$$;
REVOKE EXECUTE ON FUNCTION tramites.motivo_no_cambio(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.motivo_no_cambio(bigint) TO catastro_app;

-- Quien se vinculó probando los datos de un dueño que ya no lo es pierde el acceso (queda en la bitácora).
CREATE TRIGGER aud_predio_vinculado_baja AFTER DELETE ON padron.predio_vinculado
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('vinculo_id');
CREATE FUNCTION padron.quitar_vinculos_de_exduenos(p_predio bigint) RETURNS void
LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    DELETE FROM padron.predio_vinculado v
     WHERE v.predio_id = p_predio
       AND NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                        WHERE pp.predio_id = v.predio_id AND pp.persona_id = v.propietario_id AND upper_inf(pp.vigencia))
$$;
REVOKE EXECUTE ON FUNCTION padron.quitar_vinculos_de_exduenos(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.quitar_vinculos_de_exduenos(bigint) TO catastro_app;
