-- #959 (RF-VIN-01/02; decisión de Evelyn, 13 dic 2026): un ciudadano no ve predios de otras personas por ninguna vía.
-- Lo único ajeno que ve son los documentos de un trámite por el verificador con QR (el documento, no el predio). La
-- persona moral conserva el seguimiento con permiso del dueño (RF-MOR-03) y la vinculación con permiso (#638).
--
-- 1. Los permisos para vincular un predio ajeno (#638) que pidió una cuenta ciudadana se retiran: los pendientes ya no
--    llegan al dueño y los aceptados se desvinculan (el trigger `vinculo_con_permiso` borra el vínculo al retirarlo).
-- 2. Los vínculos que una cuenta ciudadana hizo antes de #638 con la CURP o el RFC de otra persona se borran. Se quedan
--    los de su propia persona, los de un predio del que es dueña o copropietaria y los que aprobó un Gestor (`gestor`).
-- 3. Una cuenta ciudadana ya no puede pedir ese permiso: lo rechaza la base aunque el servidor lo deje pasar.
--
-- Si se revierte: los vínculos y permisos retirados no regresan; el trigger se quita con
-- `DROP TRIGGER solo_moral_vincula_ajeno ON padron.seguimiento; DROP FUNCTION padron.fn_solo_moral_vincula_ajeno();`.

UPDATE padron.seguimiento s
   SET estado = 'retirado', decidido_por = s.usuario_id, decidido_en = now()
  FROM seguridad.usuario u
  JOIN seguridad.rol r USING (rol_id)
 WHERE u.usuario_id = s.usuario_id
   AND r.base = 'CIU'
   AND s.medio IS NOT NULL
   AND s.estado IN ('pendiente', 'aceptado');

DELETE FROM padron.predio_vinculado v
 USING seguridad.usuario u, seguridad.rol r, padron.persona yo, padron.persona dueno
 WHERE u.persona_id = v.persona_id
   AND r.rol_id = u.rol_id
   AND r.base = 'CIU'
   AND yo.persona_id = v.persona_id
   AND dueno.persona_id = v.propietario_id
   AND v.medio IN ('curp', 'rfc')
   AND v.propietario_id <> v.persona_id
   -- La misma persona registrada dos veces en el padrón (su CURP o RFC coincide con la suya validada).
   -- (coalesce: con la CURP o el RFC vacíos la comparación da NULL y no debe salvar el vínculo).
   AND NOT coalesce(u.identidad_probada
                    AND (dueno.curp = coalesce(yo.curp, yo.curp_declarada) OR dueno.rfc = coalesce(yo.rfc, yo.rfc_declarado)), false)
   -- Es dueña o copropietaria vigente del predio: es suyo aunque lo haya ligado con los datos del titular.
   AND NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                    WHERE pp.predio_id = v.predio_id AND pp.persona_id = v.persona_id AND upper_inf(pp.vigencia));

CREATE FUNCTION padron.fn_solo_moral_vincula_ajeno() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    IF EXISTS (SELECT 1 FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
                WHERE u.usuario_id = NEW.usuario_id AND r.base = 'CIU') THEN
        RAISE EXCEPTION 'un ciudadano solo vincula predios a su nombre' USING ERRCODE = 'P0001';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER solo_moral_vincula_ajeno BEFORE INSERT ON padron.seguimiento
    FOR EACH ROW WHEN (NEW.medio IS NOT NULL)
    EXECUTE FUNCTION padron.fn_solo_moral_vincula_ajeno();
