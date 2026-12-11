-- =====================================================================
-- #651: el buscador de predios no distingue acentos («Garcia» encuentra
-- «García», «Nunez» encuentra «Núñez»). Sin la extensión unaccent: con
-- translate() basta para el español y no pide superusuario al migrar.
-- =====================================================================

CREATE FUNCTION cartografia.sin_acentos(t text) RETURNS text
LANGUAGE sql IMMUTABLE PARALLEL SAFE STRICT AS $$
    SELECT translate(t, 'ÁÉÍÓÚÜÑáéíóúüñ', 'AEIOUUNaeiouun')
$$;
