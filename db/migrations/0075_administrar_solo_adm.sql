-- #204 (RF-ROL-02, ERS §14.1): usuarios, roles, catálogos y trabajos solo los administra el ADM.
-- Hasta aquí un rol personalizado con base GES o DIR podía recibir `usuario:administrar:todos`,
-- `catalogo:administrar:todos` o `trabajo:administrar:todos`. Ninguna base distinta de ADM los recibe;
-- lo demás queda igual que en 0052. Las mismas reglas están en ReglasAdministracion (Catastro.Core).
CREATE OR REPLACE FUNCTION seguridad.fn_permiso_prohibido(p_base char(3), p_permiso text) RETURNS boolean
LANGUAGE sql IMMUTABLE AS $$
    SELECT CASE p_base
        WHEN 'ADM' THEN p_permiso ~ '^(tramite|cedula|movimiento|controversia|pago|recibo|cobro|identidad|valor|caso):'
        ELSE p_permiso ~ '^(usuario|catalogo|trabajo):administrar:'
          OR CASE p_base
                WHEN 'GES' THEN p_permiso ~ '^(pago:resolver|recibo:cancelar|cobro:autorizar|valor:autorizar|movimiento:autorizar|cedula:firmar|controversia:resolver|caso:reasignar):'
                WHEN 'DIR' THEN p_permiso ~ '^(pago:proponer|recibo:pedir_cancelacion|cobro:proponer|valor:proponer|movimiento:abrir|predio:trazar|ot:abrir|cedula:editar):'
                ELSE false END
        END
$$;

-- Lo que ya se hubiera asignado así se quita (el disparador adm_sin_tramites solo revisa lo nuevo).
DELETE FROM seguridad.rol_permiso rp USING seguridad.rol r
 WHERE r.rol_id = rp.rol_id AND seguridad.fn_permiso_prohibido(r.base, rp.permiso);
