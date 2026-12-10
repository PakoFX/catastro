# ADR-0011 · El Administrador administra: ve todo y reasigna casos, y el control es la bitácora

**Estado:** aceptada · 10 dic 2026 (Miguel, área 6; issues #451 a #454).
- Reemplaza al [ADR-0010](0010-reparto-y-reasignacion-de-casos.md) en lo que toca al Administrador. El reparto automático y la liberación siguen igual.
- Cambia la línea «ADM no toca trámites ni dinero» del [ADR-0007](0007-tres-roles-y-flujos-corregidos.md) en lo que toca a ver trámites y reasignar casos.

## Contexto

El ADR-0007 y el ADR-0010 separaban del todo al Administrador de los trámites:
- `fn_permiso_prohibido` le negaba todo `tramite:` y `caso:`;
- la RLS no le dejaba ver trámites ni casos;
- el BPMN M2 lo limitaba a usuarios, roles, catálogos y trabajos.

En la revisión, el profe pidió que el Administrador **administre de verdad**: que vea lo que hace cada quien y pueda mover el trabajo entre Gestores. El equipo lo acordó. Así como estaba, el Administrador podía bloquear a un Gestor y no podía ver qué casos llevaba ni a quién pasárselos.

## Decisión

- **El rol se sigue llamando «Administrador» (ADM).** No se crea otro rol.
- **Ve todo lo que hacen los demás:** la bandeja, todos los trámites y casos, su historial, la bitácora y la actividad de cada usuario.
  - Recibe los permisos `tramite:ver:todos` y `caso:reasignar:todos`.
  - La RLS de lectura de `tramites.tramite`, `cartografia.predio`, `tramites.caso_movimiento`, `tramites.captura_cedula` y `tramites.documento_revision` lo incluye (migración 0086).
  - Solo lectura: no tiene las políticas de escritura de esas tablas.
- **Asigna y reasigna casos con motivo (RF-CAS-06), igual que el Director.**
  - `tramites.reasignar_caso` y `tramites.gestores_activos` aceptan DIR y ADM.
  - El motivo es obligatorio: al menos 2 palabras y 10 caracteres (`MotivoCaso`).
  - Un caso sin Gestor queda «asignado»; uno con Gestor, «reasignado».
- **El control es la bitácora, no la prohibición.**
  - Cada asignación queda en `tramites.caso_movimiento` (de quién, a quién, quién, cuándo y motivo).
  - Por el disparador `aud_caso_movimiento` también queda en `auditoria.bitacora`, encadenada con hash.
  - El Director y el propio Administrador la consultan en «Bitácora» y en el historial del caso.
- **Lo que sigue siendo del Director:** firmar cédulas y constancias, autorizar movimientos, planos, precios y valores, resolver controversias, devolver y rechazar.
- **Lo que el ADM sigue sin recibir:** `tramite:solicitar`, `cedula`, `movimiento`, `controversia`, `pago`, `recibo`, `cobro`, `identidad` ni `valor`. Lo revisan `fn_permiso_prohibido` en la base y su espejo `ReglasAdministracion.Prohibidos` en Core, que deben coincidir.
- **Lo que sigue siendo del Gestor:** tomar, soltar y trabajar el caso.
- **Ve el mapa del personal y los recibos del predio, como el Director** (MIG-19, migración 0094). Miguel lo pidió el 2026-12-10: recibe `predio:ver:todos` (búsqueda, fichas, teselas e historial de recibos del predial). Solo lectura: no tiene predios propios ni vincula, traza, autoriza o cobra.
  - Al principio quedó fuera para no cambiar predios ni pagos. Lo que toca a otros módulos va en sus issues: las pruebas del mapa (Pako, #501), las de recibos y la lectura de cobros (Jessica, #502) y la portada con tablero (Kat, #503).

## Alternativas descartadas

- **Un rol nuevo («Supervisor») con base DIR.** Le daría también firmar y autorizar, y el equipo quiere que el Administrador conserve su nombre.
- **Que el Administrador también tome o trabaje casos.** Mezcla administrar con atender; eso sigue siendo del Gestor.
- **Seguir prohibiéndoselo.** Es lo que el profe pidió cambiar.

## Consecuencias

- La separación de funciones de 14.1 se mantiene en lo que importa: nadie autoriza lo que capturó, y el Administrador no firma, autoriza ni cobra. Mover casos queda a la vista de todos en la bitácora.
- En la web, la Bandeja aparece en el menú del Administrador por su permiso, con «Reasignar» y sin firma ni captura. La pantalla es temporal y su diseño lo decide Kat.
- El tablero de trámites de la portada sigue siendo solo de GES y DIR: es diseño de Kat.
