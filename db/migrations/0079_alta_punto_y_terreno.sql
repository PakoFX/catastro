-- RF-MOV-01 / BPMN C4 (#315): lo que el ciudadano declara al pedir el alta. Lo oficial lo captura el Gestor en la visita.
ALTER TABLE cartografia.predio
    ADD COLUMN punto_referencia geometry(Point, 4326),
    ADD COLUMN terreno_declarado text
        CONSTRAINT ck_predio_terreno_declarado CHECK (terreno_declarado IN
            ('baldio', 'casa_1', 'casa_2', 'casa_3', 'local', 'casa_con_local', 'en_construccion', 'bodega_taller', 'otro'));
