---
name: catastro-diseno
description: Aplicar la guía visual del Catastro de Coatzacoalcos al diseñar o modificar pantallas React, encabezado, tarjetas, formularios, accesos y flujos de trámites del proyecto.
---

# Diseño de la webapp Catastro

Lee `docs/diseno/guia-visual.md` y `.agents/skills/catastro-frontend/SKILL.md` antes de modificar la interfaz. La guía contiene paleta, espaciado, movimiento, accesibilidad y el flujo de trámites.

Para el portal externo y sus correos aplica [la guía de redacción ciudadana](../../../docs/redaccion-ciudadana.md). Revisa el orden de los pasos, los errores y la ayuda con el texto ampliado antes de abrir el PR.

## Procedimiento

1. Identifica el marco, la ruta y los componentes que comparten el patrón. Conserva el comportamiento de sus llamadas al API y los permisos por rol.
2. Usa los tokens de `apps/web/src/styles/theme.css`. Mantén el encabezado blanco con líneas guinda y dorada, superficies blancas sobre gris y el hero guinda con foto aérea cuando la pantalla incluya portada.
3. Diseña primero la versión móvil. Escala el contenedor de la pantalla a un máximo fluido de 1800 px, pero mantén el ancho de lectura de formularios y párrafos. Usa las columnas solo si el contenido cabe.
4. Para trámites, emplea un grupo de opciones excluyentes accesible y una sola acción principal. Lleva el tipo seleccionado por URL validada con Zod y no lo pierdas durante ingreso o selección de predio.
5. Añade estados de hover y foco visibles y movimiento discreto. Respeta `prefers-reduced-motion` y evita saltos de diseño al cargar datos, validar campos o cambiar pestañas.
6. Revisa navegación con teclado, foco, contraste, móvil y escritorio. Ejecuta `bun run typecheck`, `bun run test` y las pruebas visuales del área si la infraestructura está disponible.

## Referencia

- [Guía de diseño](../../../docs/diseno/guia-visual.md)
- [Tokens](../../../apps/web/src/styles/theme.css)
- [Patrón de acceso](../../../apps/web/src/components/acceso/LayoutAcceso.tsx)
- [Patrón de selección](../../../apps/web/src/routes/_publico/index.tsx)
