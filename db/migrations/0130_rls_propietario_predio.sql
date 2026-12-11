-- #813 (ERS §3.2): quién es dueño de qué predio también lo cuida la base. Si a una consulta le falta su WHERE, cada
-- cuenta sigue viendo solo lo suyo. Las funciones SECURITY DEFINER corren como la dueña de la tabla y no pasan por
-- aquí: por eso no hay recursión con las políticas de cartografia.predio.
ALTER TABLE padron.propietario_predio ENABLE ROW LEVEL SECURITY;

-- Rol y dueño como subconsultas: se evalúan una vez por consulta, no por renglón (184 mil).
CREATE POLICY propietario_personal ON padron.propietario_predio FOR SELECT
    USING ((SELECT seguridad.rol_actual()) IN ('GES', 'DIR', 'ADM'));

-- El ciudadano y la persona moral: sus renglones, y los dueños de los predios que pueden ver (propios, vinculados con
-- permiso, de su instrumento o seguidos).
CREATE POLICY propietario_mio ON padron.propietario_predio FOR SELECT
    USING ((SELECT seguridad.rol_actual()) IN ('CIU', 'MOR')
           AND (persona_id = (SELECT seguridad.dueno_actual())
                OR predio_id IN (SELECT cartografia.mis_predios_ids())));

-- El worker (PgSistema), al emitir recibos y documentos. Una petición sin sesión no ve nada.
CREATE POLICY propietario_sistema ON padron.propietario_predio FOR SELECT
    USING (coalesce((SELECT seguridad.rol_actual()), '') = '' AND current_setting('app.sistema', true) = 'si');

-- Solo el Director cambia dueños: los movimientos se aplican cuando los autoriza. Nadie borra (RF-MOV-05).
CREATE POLICY propietario_alta ON padron.propietario_predio FOR INSERT
    WITH CHECK ((SELECT seguridad.rol_actual()) = 'DIR');
CREATE POLICY propietario_cambio ON padron.propietario_predio FOR UPDATE
    USING ((SELECT seguridad.rol_actual()) = 'DIR') WITH CHECK ((SELECT seguridad.rol_actual()) = 'DIR');
