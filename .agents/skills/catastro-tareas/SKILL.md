---
name: catastro-tareas
description: Lista de tareas del equipo por módulo y persona (docs/tareas/). Úsala al empezar cada sesión para leer qué le toca a tu persona, al terminar una tarea para marcarla, y cada vez que encuentres una falla o algo que falta en un módulo, sea tuyo o de otra persona, para anotarla en la lista de su dueño.
---

# Tareas por módulo

Cada persona tiene su lista en `docs/tareas/<persona>.md`. Quién lleva cada módulo está en la tabla de `docs/tareas/README.md`. Las tareas de todos (documentación, configuración y accesibilidad) están en `docs/tareas/equipo.md`.

| Persona | Archivo |
| --- | --- |
| Kat | `docs/tareas/kat.md` |
| César | `docs/tareas/cesar.md` |
| Eve | `docs/tareas/eve.md` |
| Diony | `docs/tareas/diony.md` |
| Miguel | `docs/tareas/miguel.md` |
| Jessica | `docs/tareas/jessica.md` |
| Pako | `docs/tareas/pako.md` |

## 1. Al empezar la sesión

Después de actualizarte desde `develop` (`AGENTS.md`, «Antes de empezar a trabajar»):

1. Pregunta a tu persona quién es, si no lo sabes. Puedes deducirlo de `git config user.name`, pero no lo inventes.
2. Lee su archivo completo y también `equipo.md`.
3. Dile en tres o cuatro líneas qué tiene abierto, empezando por la prioridad alta, y si alguien le agregó algo nuevo: está en «Reportado por otros», con fecha.
4. Si te pide trabajar «en lo que sigue», toma la primera tarea abierta de prioridad alta.

## 2. Tomar y terminar una tarea

- **Tomarla:** en «Quién la toma» pon el nombre de tu persona y la rama (`Eve, feature/RF-VIN-05-sugerencias`). Va en el mismo PR del arreglo o en uno chico antes, si el arreglo va a tardar.
- **Terminarla:** en el PR que la arregla, marca la casilla (`- [x]`), agrega `Hecha en #<PR>` y muévela a «Hechas», al final del archivo. Pasada una versión, las hechas se pueden borrar: el registro de cambios ya guarda qué se hizo.
- **Si solo avanzaste una parte**, deja la casilla vacía y escribe en «Qué hay hoy» lo que ya quedó y lo que falta.
- **Si al trabajarla descubres que el arreglo propuesto está mal o falta algo**, corrige la tarea. La lista se mantiene al día entre todos.

## 3. Encontraste una falla o algo que falta

- **Es de tu módulo:** agrégala a tu archivo, en «Abiertas», con su prioridad.
- **Es de otro módulo:** no la arregles tú: agrégala en el archivo de su dueño, en la sección «Reportado por otros», en un PR chico (`docs(tareas): <qué>`). Avísale a tu persona para que le avise a esa persona. Busca primero que no esté ya anotada.
- **No sabes de quién es:** búscalo en las tablas de `docs/tareas/README.md`. Ahí cada requisito de la ERS, carpeta del backend, pantalla, componente, migración, prueba y documento tiene dueño. Si toca a dos, va con el dueño de la lógica, con una nota para el otro. Lo visual es de Kat; la lógica, del área dueña. Si no aparece, sigue la sección 7 del README: no se deja sin dueño.
- **«Eso no me tocó» no existe:** si algo de las tablas de tu persona falla, es suyo aunque lo haya escrito otra persona. Díselo así.
- **Es urgente** (producción caída, datos perdidos o un fallo de seguridad): además de anotarla, dile a tu persona que avise a Pako ya.

## 4. Formato de una tarea

Cada tarea es comprobable: dice dónde está, qué pasa hoy y cómo saber que quedó. Nada de «mejorar X».

```markdown
### <ID>. <Título corto que diga el problema>

- [ ] **Prioridad:** alta | media | baja · **Requisito:** RF-XXX-NN (si aplica)
- **Encontrado:** AAAA-MM-DD, por <persona> (área <n>)
- **Quién la toma:** —

**Qué hay hoy.** El síntoma exacto, comprobado en el código, con `archivo:línea`.

**Qué hacer.** Pasos concretos.

**Cómo comprobarlo.** Qué prueba correr o qué ver en el navegador, con qué cuenta.
```

- **ID:** iniciales de la persona y un número que no se reutiliza (`KAT-12`, `CES-3`, `EVE-7`, `DIO-4`, `MIG-2`, `JES-5`, `PAK-1`, `EQ-3`). La siguiente lleva el número más alto del archivo más uno.
- **Prioridad:**
  - **alta:** rompe un flujo, choca con la ERS, es un fallo de seguridad o lo pidió el profe;
  - **media:** el requisito queda incompleto o falta una prueba;
  - **baja:** pulido.
- **Lo que no se comprobó no se anota como hecho.** Si es una sospecha, dilo así («sospecha: …») y deja cómo confirmarla.

## 5. Reglas

- Los archivos de tareas no llevan secretos, contraseñas ni datos personales reales.
- Un cambio a una lista de tareas va por PR, como todo (`develop` está protegida), y agrega su entrada en `docs/registro-cambios.md` solo si cambia de dueño un módulo o la forma de trabajar. Agregar, tomar o cerrar una tarea no necesita entrada.
- No se borran tareas de otra persona. Si crees que una ya no aplica, escribe por qué en la misma tarea y deja que su dueño la cierre.
