-- #859 (RF-DOC-05): el Gestor deshace un rechazo hecho por error. El documento vuelve a «en revisión manual» para
-- revisarlo otra vez, y el historial de revisiones (RF-DOC-07) lo registra a su nombre, sin motivo, con ese resultado.
ALTER TABLE tramites.documento_revision DROP CONSTRAINT documento_revision_resultado;
ALTER TABLE tramites.documento_revision ADD CONSTRAINT documento_revision_resultado
    CHECK (resultado IN ('aprobado_manual', 'rechazado', 'en_revision_manual'));
ALTER TABLE tramites.documento_revision ADD CONSTRAINT documento_revision_deshecho_sin_motivo
    CHECK (resultado <> 'en_revision_manual' OR motivo IS NULL);
