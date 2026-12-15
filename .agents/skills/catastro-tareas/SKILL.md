---
name: catastro-tareas
description: Tareas del equipo en los issues de GitHub, con un dueño por módulo (docs/tareas/README.md). Úsala al empezar cada sesión para ver los issues de tu persona, al terminar una tarea para cerrarla con su PR, y cada vez que encuentres una falla o algo que falta en un módulo, tuyo o de otra persona, para crearle el issue a su dueño.
---

# Tareas del equipo: issues de GitHub

**Las tareas viven en los issues de https://github.com/PakoFX/catastro/issues.** Ahí está lo que falta de cada módulo y las fallas que encontró el equipo. Quién es dueño de cada parte del proyecto (requisitos, carpetas, pantallas, pruebas, documentos), con su cuenta de GitHub, está en `docs/tareas/README.md`.

| Persona | Cuenta | Etiqueta |
| --- | --- | --- |
| Kat | KatiaChable | `kat` |
| César | cesar-trujillo | `cesar` |
| Eve | EveAz-c | `eve` |
| Diony | DionyDRz | `diony` |
| Miguel | CarMig212 | `miguel` |
| Jessica | JessicaHZ | `jessica` |
| Pako | PakoFX | `pako` |
| De todos | — | `equipo` |

Prioridad: `prioridad: alta`, `prioridad: media`, `prioridad: baja`.

## 1. Al empezar la sesión

Después de actualizarte desde `develop` (`AGENTS.md`, «Antes de empezar a trabajar»):

1. Averigua quién es tu persona con `gh api user --jq .login`. Si no estás seguro, pregúntale; no lo inventes.
2. Revisa sus issues y los de todos:
   ```bash
   gh issue list --assignee @me --state open
   gh issue list --label equipo --state open
   ```
3. Dile en tres o cuatro líneas qué tiene abierto, empezando por la prioridad alta, y qué le asignaron otros desde la última vez (`gh issue list --assignee @me --search "created:>=AAAA-MM-DD"`).
4. Si te pide trabajar «en lo que sigue», toma el primer issue abierto de prioridad alta.

## 2. Tomar y terminar una tarea

- **Leerla completa:** `gh issue view <N>`. Trae qué hay hoy, qué hacer y cómo comprobarlo.
- **Tomarla:** comenta en el issue la rama en la que vas a trabajar (`gh issue comment <N> --body "En feature/…"`).
- **Terminarla:** el PR lleva `Closes #<N>` en su descripción. Al fusionarse a `develop`, el issue se cierra solo. Nunca cierres a mano un issue que no se arregló.
- **Si solo avanzaste una parte:** comenta qué quedó y qué falta, y deja el issue abierto.
- **Si el arreglo propuesto está mal o falta algo:** corrige el issue o coméntalo. Los issues se mantienen al día entre todos.

## 3. Encontraste una falla o algo que falta

1. **Busca al dueño** en las tablas de `docs/tareas/README.md`: por requisito de la ERS, carpeta, pantalla, componente o prueba. Lo visual es de Kat y la lógica, del área dueña. Si toca a dos, va con el dueño de la lógica y mencionas al otro en el cuerpo. Si no aparece, sigue la sección 7 del README: nada se queda sin dueño.
2. **Busca que no exista ya:** `gh issue list --state all --search "<palabras clave>"`. Si existe, comenta lo nuevo en ese issue.
3. **Si es de otra persona:** si el arreglo es chico (unas 30 líneas o menos, sin migración, sin rediseñar su pantalla y sin cambiar lo que ella decidió), arréglalo tú en tu PR y avísale en un issue o comentario. Un cambio de flujo o de regla de negocio que pidió tu persona lo haces tú aunque sea grande (AGENTS.md, regla 2) y solo le avisas al dueño. Si es más grande, créale el issue asignado:
   ```bash
   gh issue create \
     --title "<Título corto que diga el problema>" \
     --assignee <cuenta del dueño> \
     --label <etiqueta del dueño> --label "prioridad: alta|media|baja" \
     --body-file <archivo con el cuerpo>
   ```
   GitHub le avisa a esa persona. Dile también a la tuya que lo creaste.
4. **Si es tuyo,** créalo igual, asignado a tu persona, si no lo vas a arreglar en este momento.
5. **Si es urgente** (producción caída, datos perdidos o un fallo de seguridad), además del issue dile a tu persona que avise al equipo ya. Cualquiera puede atender producción (`AGENTS.md` → «Producción»).
6. **Módulos de Pako** (mapa, editor, valores, estadísticas, despliegue y lo demás que dice `docs/tareas/README.md`): están abiertos. Cualquiera puede tomar sus issues o arreglarlos sin pedir permiso; comenta en el issue que lo tomas para que nadie lo haga doble.

## 4. Cuerpo del issue

Cada issue es comprobable: dice dónde está el problema, qué pasa hoy y cómo saber que quedó. Nada de «mejorar X». Es el mismo formato de la plantilla `.github/ISSUE_TEMPLATE/tarea.md`:

```markdown
- **Prioridad:** alta | media | baja · **Requisito:** RF-XXX-NN (si aplica)
- **Encontrado:** AAAA-MM-DD, por <persona> (módulo <cuál>)

**Qué hay hoy.** El síntoma exacto, comprobado en el código, con `archivo:línea`.

**Qué hacer.** Pasos concretos.

**Cómo comprobarlo.** Qué prueba correr o qué ver en el navegador, con qué cuenta.
```

- **Prioridad:**
  - **alta:** rompe un flujo, choca con la ERS, es un fallo de seguridad o lo pidió el profe;
  - **media:** el requisito queda incompleto o falta una prueba;
  - **baja:** pulido.
- **Lo que no se comprobó no se escribe como hecho.** Si es una sospecha, dilo así («sospecha: …») y deja cómo confirmarla.
- **Los issues que vienen de la revisión del 2026-12-08** llevan en el título su clave anterior (`KAT-3`, `CES-4`…), que se cita igual que el número.

## 5. Reglas

- Los issues son públicos dentro del repo: nada de secretos, contraseñas ni datos personales reales.
- Sin menciones a IAs como autoras (`AGENTS.md`, regla 1): el issue sale con la cuenta de la persona.
- Crear, comentar o cerrar issues no necesita PR. Cambiar de dueño un módulo sí: se cambia `docs/tareas/README.md` en un PR.
- «Eso no me tocó» no existe: si algo de las tablas de tu persona falla, es suyo aunque lo haya escrito otra persona.
- No se cierran ni se reasignan issues de otra persona sin hablarlo con ella. Los de Pako se pueden tomar (comenta en el issue que lo tomas); se cierran solos con el PR que los arregla.
