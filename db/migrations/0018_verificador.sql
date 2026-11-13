-- RF-43/RF-45: el verificador público lee de `tramites.documento_emitido` (lo que se firma)
-- en vez de las tablas viejas. Expone solo lo que el QR necesita: tipo, folio, clave,
-- estado EFECTIVO, fechas, y la carga firmada + firma + clave pública para comprobarla.
-- Nunca nombres ni montos. El rol `catastro_publico` (sin sesión) no ve nada más.
DROP VIEW tramites.v_verificador_publico;

CREATE VIEW tramites.v_verificador_publico WITH (security_barrier = true) AS
SELECT d.documento_emitido_id,
       d.uuid_publico,
       d.tipo::text AS tipo,
       d.folio,
       d.carga_firmada ->> 'clave' AS clave,
       CASE
           WHEN d.estado = 'cancelado' THEN 'cancelado'
           WHEN d.estado = 'sustituido'
                OR EXISTS (SELECT 1 FROM tramites.documento_emitido n WHERE n.sustituye_a = d.documento_emitido_id)
               THEN 'sustituido'
           WHEN d.vigente_hasta < (now() AT TIME ZONE 'America/Mexico_City')::date THEN 'vencido'
           ELSE 'vigente'
       END AS estado,
       d.emitido_en,
       d.vigente_hasta,
       d.carga_firmada,
       d.firma,
       l.clave_publica
  FROM tramites.documento_emitido d
  JOIN seguridad.llave_firma l USING (llave_id);
-- (la API consulta SIEMPRE con WHERE uuid_publico = $1: índice único)

GRANT SELECT ON tramites.v_verificador_publico TO catastro_publico;

-- Cada consulta queda registrada con la IP anonimizada (sha256 con sal del servidor).
GRANT USAGE ON SCHEMA auditoria TO catastro_publico;
GRANT INSERT ON auditoria.verificacion_qr TO catastro_publico;

-- La API valida sus consultas con `sqlx::query!` usando catastro_app; no le da acceso
-- nuevo (ya lee documento_emitido), solo deja compilar la consulta del verificador.
GRANT SELECT ON tramites.v_verificador_publico TO catastro_app;

-- El worker emite recibos y documentos: necesita leer el predio para imprimir clave y
-- domicilio. Sin sesión hay dos cosas distintas: el worker y una petición anónima
-- (registro, login, webhook). Solo el worker marca su transacción con app.sistema = 'si'
-- (PgSistema), así una ruta anónima sigue sin ver predios.
CREATE POLICY predio_sistema ON cartografia.predio FOR SELECT
    USING (coalesce(seguridad.rol_actual(), '') = '' AND current_setting('app.sistema', true) = 'si');
