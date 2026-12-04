# ADR-0008 · Revisión de documentos por varios Gestores

**Estado:** propuesta · 3 dic 2026. Ajusta [RF-CAS-01](../requerimientos/ERS.md) sin cambiar la regla del caso.

## Contexto

RF-CAS-01 dice que un caso tomado no lo toca otro Gestor. Eso protege el trabajo del responsable, pero también impedía que otro Gestor aprobara o rechazara documentos del expediente cuando el responsable no estaba. La revisión manual es una tarea corta y no debería obligar a reasignar el caso completo.

## Decisión

- Cualquier Gestor con `documento:revisar:todos` puede aprobar o rechazar documentos de un trámite que lleva otro Gestor.
- La revisión **no cambia** al responsable del caso. Si el caso está libre, se asigna a quien revisa.
- Cada aprobación o rechazo manual se guarda en `tramites.documento_revision`: documento, Gestor, resultado, motivo y fecha. La tabla es append-only y no se reconstruye el historial anterior a la migración 0045.
- Solo GES y DIR ven el historial; el ciudadano no ve nombres de revisores ni motivos internos. El historial se muestra en la ficha del trámite.
- El trigger de 0040 sigue bloqueando los demás pasos de un caso ajeno. La única excepción es el cambio de estado que ocurre en la misma transacción en la que el Gestor registró una revisión de ese trámite.
- Los demás pasos del Gestor siguen usando `ServicioCasos.Llevar`; la revisión usa `LlevarDocumento`.

## Consecuencias

- Se destraba la revisión de documentos sin perder la noción de responsable del caso.
- El historial permite auditar quién decidió cada documento y con qué motivo.
- La excepción del trigger es acotada: sin una revisión insertada por el usuario actual en esa transacción, el trigger sigue rechazando el cambio.
- Migración 0045; el contrato suma `GET /api/v1/tramites/{folio}/documentos/revisiones` (`revisiones_documentos`).
- La regla de RF-CAS-01 cambia solo para documentos; tomar, pedir, visitar, rechazar o soltar el caso siguen siendo del responsable.
