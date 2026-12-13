-- #914 (RF-CTA-14): el ciudadano y la persona moral ya no eliminan su cuenta: SOLICITAN LA BAJA con un motivo y el
-- Administrador la atiende (la acepta, y la cuenta queda dada de baja y reactivable, o la rechaza con motivo).
--
-- La tabla tiene la misma forma que `seguridad.solicitud_reactivacion` (#592) y, como ella, no tiene RLS: la pide la
-- persona con su sesión y la decide el Administrador; la API exige `usuario:administrar:todos` para listarla y decidirla.
-- Solo hay una pendiente por cuenta.
--
-- `seguridad.eliminar_cuenta` (#837) se queda: la web de la cuenta del ciudadano deja de llamarla y la quita junto con
-- su endpoint en otro cambio.

CREATE TABLE seguridad.solicitud_baja (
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
CREATE UNIQUE INDEX solicitud_baja_pendiente_ux ON seguridad.solicitud_baja (usuario_id)
    WHERE estado = 'pendiente';
CREATE INDEX solicitud_baja_estado_ix ON seguridad.solicitud_baja (estado, pedida_en);

GRANT SELECT, INSERT, UPDATE ON seguridad.solicitud_baja TO catastro_app;

CREATE TRIGGER aud_solicitud_baja AFTER INSERT OR UPDATE ON seguridad.solicitud_baja
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('solicitud_id');

-- Los folios de los trámites abiertos de la cuenta (NULL si no tiene). Un trámite abierto puede tener un pago en curso:
-- primero se termina o se cancela. SECURITY DEFINER porque el Administrador, que decide la baja, no ve los trámites
-- ajenos por RLS; solo devuelve folios de la cuenta que se pregunta.
CREATE FUNCTION seguridad.folios_abiertos(p_usuario bigint) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT string_agg(folio, ', ' ORDER BY folio)
      FROM tramites.tramite
     WHERE solicitante_id = p_usuario AND estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado')
$$;
REVOKE ALL ON FUNCTION seguridad.folios_abiertos(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION seguridad.folios_abiertos(bigint) TO catastro_app;
