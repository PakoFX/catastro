-- #815 (RF-ROL-02, ERS §14.1): un rol del personal no recibe permisos de una cuenta sobre lo suyo (:propios,
-- :instrumento), como pagar en línea. Lo demás queda igual que en la 0086. Espejo de ReglasAdministracion.NoLoRecibe.
CREATE OR REPLACE FUNCTION seguridad.fn_permiso_prohibido(p_base char(3), p_permiso text) RETURNS boolean
LANGUAGE sql IMMUTABLE AS $$
    SELECT (p_base IN ('GES', 'DIR', 'ADM') AND p_permiso ~ ':(propios|instrumento)$')
        OR CASE p_base
        WHEN 'ADM' THEN p_permiso ~ '^(tramite:solicitar|cedula|movimiento|controversia|pago|recibo|cobro|identidad|valor):'
        ELSE p_permiso ~ '^(usuario|catalogo|trabajo):administrar:'
          OR CASE p_base
                WHEN 'GES' THEN p_permiso ~ '^(pago:resolver|recibo:cancelar|cobro:autorizar|valor:autorizar|movimiento:autorizar|cedula:firmar|controversia:resolver|caso:reasignar):'
                WHEN 'DIR' THEN p_permiso ~ '^(pago:proponer|recibo:pedir_cancelacion|cobro:proponer|valor:proponer|movimiento:abrir|predio:trazar|ot:abrir|cedula:editar):'
                ELSE false END
        END
$$;

-- Lo ya asignado que ahora queda prohibido.
DELETE FROM seguridad.rol_permiso rp USING seguridad.rol r
 WHERE r.rol_id = rp.rol_id AND seguridad.fn_permiso_prohibido(r.base, rp.permiso);
