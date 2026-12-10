# ADR-0010 · Reparto de casos que nadie toma y reasignación del Director

**Estado:** reemplazada por [ADR-0011](0011-el-administrador-administra.md) · 10 dic 2026, en lo que toca al Administrador (que ahora ve y reasigna casos). El reparto automático y la liberación siguen igual. Aceptada el 6 dic 2026 (Miguel, área 6). Agrega [RF-CAS-05 y RF-CAS-06](../requerimientos/ERS.md) sin cambiar RF-CAS-01.

## Contexto

RF-CAS-01 y el BPMN G1 dicen que el Gestor toma los casos libres y los suelta. No dicen qué pasa con un caso que ningún Gestor toma, ni con los casos de un Gestor que se va (vacaciones, baja, bloqueo). En la práctica, un trámite podía quedarse sin dueño hasta vencer el plazo de 15 días hábiles. El BPMN M2 dice además que el Administrador maneja usuarios y roles, pero no trámites.

## Decisión

- **El Gestor sigue tomando casos (G1).** El reparto solo cubre lo que nadie toma.
- **Reparto automático (RF-CAS-05).** El trabajo `repartir_casos` corre cada hora como sistema. Un caso en `en_revision` o `pagado`, sin Gestor, que lleva un día hábil esperando, se asigna al Gestor activo con menos casos abiertos. En empate gana el que lleva más tiempo sin recibir uno. Nunca se asigna a quien pidió el trámite.
  - El día hábil se cuenta desde lo último que le pasó al caso, o desde que lo soltaron. Se saltan sábados, domingos y los días inhábiles del catálogo, en hora de Coatzacoalcos.
  - Activo quiere decir: rol de base `GES` y cuenta `verificada`.
- **Reasignación del Director (RF-CAS-06).** El Director pasa un caso abierto a otro Gestor activo, con motivo, viendo cuántos casos lleva cada uno. Permiso `caso:reasignar:todos`.
- **Un Gestor que deja de estar activo suelta sus casos.** Si queda bloqueado, de baja o con otro rol, sus casos abiertos se liberan y vuelven al reparto. La liberación no reinicia la espera: un caso que ya llevaba un día hábil sin movimiento se reparte en la siguiente corrida.
  - Lo hace un disparador sobre `seguridad.usuario`. Así el Administrador no recibe ningún permiso de casos (M2): `fn_permiso_prohibido` le niega todo `caso:`, y al Gestor le niega `caso:reasignar`.
- **Historial.** `tramites.caso_movimiento` guarda cada reparto, reasignación y liberación: de quién, a quién, quién lo hizo y por qué.
- **Solo SQL privilegiado lo cambia.** Las funciones SECURITY DEFINER son `repartir_casos` (solo el sistema), `reasignar_caso` (solo el Director) y `gestores_activos`. La API llama a `reasignar_caso` después de resolver el trámite con su propia RLS.

## Alternativas descartadas

- **Reparto en cuanto entra el caso.** Le quita al Gestor la decisión de G1 y reparte casos que alguien iba a tomar.
- **Por turno (round-robin).** Ignora cuánto lleva cada Gestor.
- **Que el Administrador reasigne.** Choca con M2 y con la separación de funciones de 14.1.

## Consecuencias

- Mientras haya Gestores activos, ningún caso en revisión o pagado se queda más de un día hábil (más una hora) sin Gestor.
- Al desplegar, la primera corrida reparte de una vez todo lo que esté libre desde hace más de un día hábil.
- Desde la 0054 el historial también guarda lo que hace el Gestor: `tomar` (al tomarlo o al empezar a trabajar un caso libre) y `soltar`, que pide motivo. Lo ve el personal en «Historial del caso».
- La pantalla es mínima, porque es de Kat (tarea 13 de `docs/pendientes.md`, hoy el issue #201).
