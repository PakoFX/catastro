-- #913 (RF-CTA-13): ningún ciudadano ni persona moral inicia un trámite sin la identidad confirmada en «Mi identidad».
-- Antes solo la persona moral; la API avisa antes (identidad-pendiente) y esto es la red.
CREATE OR REPLACE FUNCTION tramites.fn_moral_validada() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF EXISTS (SELECT 1 FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
                WHERE u.usuario_id = NEW.solicitante_id AND r.base IN ('CIU', 'MOR') AND NOT u.identidad_probada) THEN
        RAISE EXCEPTION 'primero confirma tu identidad en «Mi identidad»' USING ERRCODE = 'P0020';
    END IF;
    RETURN NEW;
END $$;
