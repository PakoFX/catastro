-- #592: una cuenta dada de baja (MIG-5) se puede reactivar.
--
-- 1. La persona pide la reactivación con un enlace de un solo uso que llega a su correo: `token_un_uso` acepta el
--    propósito `reactivar_cuenta`.
-- 2. La solicitud, con su motivo, queda en `seguridad.solicitud_reactivacion` hasta que el Administrador la aprueba o
--    la rechaza con motivo. Solo hay una pendiente por cuenta.
-- 3. El Administrador también puede reactivar directo; eso cierra como aprobada la solicitud pendiente, si había.
--
-- Igual que `seguridad.usuario` y `token_un_uso`, la tabla no tiene RLS: la pide una persona sin sesión y la decide el
-- Administrador; la API exige el permiso `usuario:administrar:todos` para listarla y decidirla.

ALTER TABLE seguridad.token_un_uso DROP CONSTRAINT token_un_uso_proposito_check;
ALTER TABLE seguridad.token_un_uso ADD CONSTRAINT token_un_uso_proposito_check
    CHECK (proposito IN ('verificar_correo', 'recuperar_password', 'reactivar_cuenta'));

CREATE TABLE seguridad.solicitud_reactivacion (
    solicitud_id    bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    usuario_id      bigint NOT NULL REFERENCES seguridad.usuario,
    motivo          text NOT NULL CHECK (char_length(motivo) BETWEEN 10 AND 1000),
    estado          text NOT NULL DEFAULT 'pendiente' CHECK (estado IN ('pendiente', 'aprobada', 'rechazada')),
    pedida_en       timestamptz NOT NULL DEFAULT now(),
    decidida_por    bigint REFERENCES seguridad.usuario,
    decidida_en     timestamptz,
    motivo_decision text CHECK (char_length(motivo_decision) BETWEEN 5 AND 500),
    CHECK ((estado = 'pendiente') = (decidida_en IS NULL))
);
CREATE UNIQUE INDEX solicitud_reactivacion_pendiente_ux ON seguridad.solicitud_reactivacion (usuario_id)
    WHERE estado = 'pendiente';
CREATE INDEX solicitud_reactivacion_estado_ix ON seguridad.solicitud_reactivacion (estado, pedida_en);

GRANT SELECT, INSERT, UPDATE ON seguridad.solicitud_reactivacion TO catastro_app;

CREATE TRIGGER aud_solicitud_reactivacion AFTER INSERT OR UPDATE ON seguridad.solicitud_reactivacion
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('solicitud_id');
