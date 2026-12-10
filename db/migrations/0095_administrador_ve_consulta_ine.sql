-- =====================================================================
-- 0095 · El Administrador ve las consultas de la INE del expediente
-- (DIO-16, #538; ADR-0011)
-- Desde la 0086 y la 0094, el ADM ve trámites, expedientes, mapa y recibos
-- como el Director, solo para leer. La 0088 dejó la lectura de
-- tramites.consulta_ine en GES y DIR, así que al ADM la INE le salía «Sin
-- consultar» aunque un Gestor ya la hubiera consultado. Consultar sigue
-- siendo solo del Gestor (consulta_ine_alta no cambia).
-- =====================================================================

DROP POLICY consulta_ine_ver ON tramites.consulta_ine;
CREATE POLICY consulta_ine_ver ON tramites.consulta_ine FOR SELECT
    USING (seguridad.rol_actual() IN ('GES', 'DIR', 'ADM')
           AND EXISTS (SELECT 1 FROM tramites.documento d WHERE d.documento_id = consulta_ine.documento_id));
