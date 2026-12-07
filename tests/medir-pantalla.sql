-- Mide 15 teselas consecutivas de Satelital por zoom como Director.
\set ON_ERROR_STOP on
BEGIN;
SET LOCAL ROLE catastro_app;
SELECT set_config('app.rol', 'DIR', true);

DO $$
DECLARE
    centro geometry := ST_Transform(ST_SetSRID(ST_MakePoint(-94.4706, 18.1447), 4326), 3857);
    mundo geometry := ST_TileEnvelope(0, 0, 0);
    x_centro integer;
    y_centro integer;
    inicio timestamptz;
    segundos double precision;
    bytes integer;
    total_s double precision;
    max_s double precision;
    max_bytes integer;
BEGIN
    FOR z IN 16..18 LOOP
        x_centro := floor((ST_X(centro) - ST_XMin(mundo)) * (1 << z) / (ST_XMax(mundo) - ST_XMin(mundo)));
        y_centro := floor((ST_YMax(mundo) - ST_Y(centro)) * (1 << z) / (ST_YMax(mundo) - ST_YMin(mundo)));
        total_s := 0;
        max_s := 0;
        max_bytes := 0;
        FOR y IN y_centro - 1..y_centro + 1 LOOP
            FOR x IN x_centro - 2..x_centro + 2 LOOP
                inicio := clock_timestamp();
                bytes := octet_length(cartografia.mvt_predios(z, x, y, 'satelital'));
                segundos := extract(epoch FROM clock_timestamp() - inicio);
                total_s := total_s + segundos;
                max_s := greatest(max_s, segundos);
                max_bytes := greatest(max_bytes, bytes);
                RAISE NOTICE 'z%/%/%: % s, % bytes', z, x, y, round(segundos::numeric, 3), bytes;
            END LOOP;
        END LOOP;
        RAISE NOTICE 'z% pantalla: % s acumulados, máximo % s y % bytes',
            z, round(total_s::numeric, 3), round(max_s::numeric, 3), max_bytes;
    END LOOP;
END;
$$;
ROLLBACK;
