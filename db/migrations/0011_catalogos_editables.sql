-- =====================================================================
-- 0011 · Catálogos editables por el administrador (RF-ADM-01)
-- Días inhábiles, tipos de documento y requisitos por trámite. Cada cambio
-- queda en la bitácora. Los demás catálogos siguen de solo lectura.
-- =====================================================================
GRANT INSERT, DELETE ON catalogo.dia_inhabil TO catastro_app;
GRANT INSERT, UPDATE ON catalogo.tipo_documento TO catastro_app;
GRANT USAGE ON SEQUENCE catalogo.tipo_documento_tipo_documento_id_seq TO catastro_app;
GRANT INSERT, UPDATE, DELETE ON catalogo.requisito_tramite TO catastro_app;

CREATE TRIGGER aud_dia_inhabil AFTER INSERT OR UPDATE OR DELETE ON catalogo.dia_inhabil
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('fecha');
CREATE TRIGGER aud_tipo_documento AFTER INSERT OR UPDATE ON catalogo.tipo_documento
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('clave');
-- entidad_id = el documento; el trámite va en valor_anterior/valor_nuevo.
CREATE TRIGGER aud_requisito_tramite AFTER INSERT OR UPDATE OR DELETE ON catalogo.requisito_tramite
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('tipo_documento_id');
