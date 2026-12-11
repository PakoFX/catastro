-- #811 (ERS §11, RF-PAG-06): pagos.recibo_oficial protegido con RLS por rol y
-- lista blanca de columnas modificables en UPDATE para GES y DIR.
-- Los disparadores (aud_recibo) y funciones SECURITY DEFINER corren como la dueña
-- de la tabla y quedan fuera de la RLS.
ALTER TABLE pagos.recibo_oficial ENABLE ROW LEVEL SECURITY;

-- Lectura -----------------------------------------------------------------
-- El personal autorizado (GES, DIR, ADM) consulta todos los recibos.
CREATE POLICY recibo_personal ON pagos.recibo_oficial FOR SELECT
    USING ((SELECT seguridad.rol_actual()) IN ('GES', 'DIR', 'ADM'));

-- El ciudadano y la persona moral solo ven recibos de sus propios trámites
-- (apoyado en la RLS de pagos.pago -> pagos.orden_pago -> tramites.tramite).
CREATE POLICY recibo_mio ON pagos.recibo_oficial FOR SELECT
    USING ((SELECT seguridad.rol_actual()) IN ('CIU', 'MOR')
           AND EXISTS (SELECT 1 FROM pagos.pago p WHERE p.pago_id = recibo_oficial.pago_id));

-- El worker / sistema (PgSistema). Una conexión sin sesión no ve nada.
CREATE POLICY recibo_sistema ON pagos.recibo_oficial FOR SELECT
    USING (coalesce((SELECT seguridad.rol_actual()), '') = '' AND current_setting('app.sistema', true) = 'si');

-- Escritura ---------------------------------------------------------------
-- Solo el sistema emite recibos oficiales. Nadie borra (sin política DELETE).
CREATE POLICY recibo_alta ON pagos.recibo_oficial FOR INSERT
    WITH CHECK (coalesce((SELECT seguridad.rol_actual()), '') = '' AND current_setting('app.sistema', true) = 'si');

-- Sistema y Director actualizan/cancelan; Gestor solo sobre recibos vigentes
-- (para solicitar cancelación). El detalle por columna lo impone el trigger.
CREATE POLICY recibo_cambio_sistema ON pagos.recibo_oficial FOR UPDATE
    USING (coalesce((SELECT seguridad.rol_actual()), '') = '' AND current_setting('app.sistema', true) = 'si')
    WITH CHECK (coalesce((SELECT seguridad.rol_actual()), '') = '' AND current_setting('app.sistema', true) = 'si');

CREATE POLICY recibo_cambio_director ON pagos.recibo_oficial FOR UPDATE
    USING ((SELECT seguridad.rol_actual()) = 'DIR')
    WITH CHECK ((SELECT seguridad.rol_actual()) = 'DIR');

CREATE POLICY recibo_cambio_gestor ON pagos.recibo_oficial FOR UPDATE
    USING ((SELECT seguridad.rol_actual()) = 'GES' AND cancelado_en IS NULL AND cancelado_por IS NULL)
    WITH CHECK ((SELECT seguridad.rol_actual()) = 'GES' AND cancelado_en IS NULL AND cancelado_por IS NULL);

-- Protección por columna (lista blanca) -----------------------------------
-- RLS filtra filas, no columnas: ningún rol humano puede alterar los datos
-- originales del recibo (ni futuras columnas ajenas a su función).
CREATE FUNCTION pagos.fn_recibo_campos_permitidos() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    v_rol text := coalesce(seguridad.rol_actual(), '');
    v_permitidas text[];
BEGIN
    IF v_rol = '' THEN
        RETURN NEW;
    ELSIF v_rol = 'GES' THEN
        v_permitidas := ARRAY['cancelacion_motivo', 'cancelacion_pedida_por', 'cancelacion_pedida_en'];
    ELSIF v_rol = 'DIR' THEN
        v_permitidas := ARRAY[
            'cancelado_en', 'cancelado_por', 'motivo_cancelacion',
            'cancelacion_motivo', 'cancelacion_pedida_por', 'cancelacion_pedida_en',
            'observaciones'
        ];
    ELSE
        RAISE EXCEPTION 'solo el personal autorizado o el sistema puede modificar un recibo' USING ERRCODE = 'P0020';
    END IF;

    IF (to_jsonb(NEW) - v_permitidas) IS DISTINCT FROM (to_jsonb(OLD) - v_permitidas) THEN
        RAISE EXCEPTION 'el rol % no puede modificar esos campos del recibo oficial', v_rol USING ERRCODE = 'P0020';
    END IF;
    RETURN NEW;
END $$;

CREATE TRIGGER recibo_campos_permitidos BEFORE UPDATE ON pagos.recibo_oficial
    FOR EACH ROW EXECUTE FUNCTION pagos.fn_recibo_campos_permitidos();
