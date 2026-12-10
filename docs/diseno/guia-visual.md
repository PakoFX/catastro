# Guía visual de Catastro Municipal de Coatzacoalcos

## Paleta

| Uso | Color | Token y aplicación |
| --- | --- | --- |
| Encabezado y superficies | `#FFFFFF` | Blanco para navegación, formularios y tarjetas. |
| Fondo de la aplicación | `#F3F3F3` | `--snd-neutro-300`, separa las tarjetas del lienzo. |
| Guinda principal | `#611232` | `--snd-pguinda-900`, hero, CTA, foco y selección. |
| Guinda de interacción | `#9B2247` | `--snd-pguinda-600`, estado hover sobre el guinda. |
| Dorado de acento | `#A57F2C` | `--snd-dorado-600`, líneas y detalles decorativos. |
| Dorado para texto | `#846623` | `--snd-dorado-700`, acento sobre fondo claro cuando se requiere mayor contraste. |
| Texto principal | `#161A1D` | `--snd-neutro-800`, cuerpo y navegación sobre blanco. |

Los componentes usan los tokens de `apps/web/src/styles/theme.css`. Se mantiene el modo oscuro existente en las vistas de datos. En el encabezado y el hero se conserva la identidad guinda en ambos modos. La imagen aérea del hero procede del sitio del H. Ayuntamiento de Coatzacoalcos y se carga desde su URL pública. Si el proveedor deja de servirla, se conserva el fondo guinda.

## Composición y espaciado

- Encabezado blanco con dos líneas consecutivas de 2 px, primero guinda y después dorado.
- Hero mínimo de una pantalla visible menos la cabecera, fotografía a tamaño completo, capa guinda gradual y texto blanco legible.
- Lienzo gris con tarjetas blancas. Espacio entre tarjetas de 20–32 px, padding interior de 24–32 px, radio de 16 px.
- Contenedor fluido con límite de 1800 px y laterales de 20 px en móvil, 32 px en tablet, 48 px en escritorio y 64 px en pantallas grandes. Mantener los párrafos en torno a 60–75 caracteres por línea.
- En el personal, el ancho lo da `AnchoPagina`: `datos` (1800 px) para listas, tablas y tableros; `detalle` (`max-w-6xl`) para un solo registro. El visor y el editor cartográfico usan todo el ancho.
- En el portal (encabezado, pie y pantallas públicas), el ancho y los márgenes laterales los da `Contenedor` (`components/marco/Contenedor.tsx`): hasta 1800 px, con el mismo margen en cada tamaño.
- En acceso, reservar un panel guinda compacto y un formulario de ancho mayor. Apilar a una columna en móvil y omitir el panel lateral cuando el espacio no permita leer ambos.
- Preferir `grid` de una columna en móvil, dos en tableta (`sm`) y tres desde `lg` en los servicios de la portada: tarjetas blancas con icono, título, descripción y su enlace; no crear botones por tarjeta.

## Interacción

- Mostrar una selección exclusiva mediante radios etiquetados y un solo botón «Iniciar trámite». Conservar el tipo elegido en la URL al ir a ingreso y a Mis predios. En la ficha de predio se puede cambiar de tipo antes de enviarlo a la API.
- Mostrar estados activos con guinda y un borde o anillo que no cambie las dimensiones. El dorado indica jerarquía, progreso o separación. No usar solo el color para comunicar selección.
- Dar foco visible a navegación, controles y tarjetas. Mantener textos y controles utilizables con teclado y lector de pantalla.
- Transiciones de hover, foco y selección de 150–300 ms. Entrada de la vista de 480 ms con desplazamiento de 12 px. Aparición por scroll de bloques de la portada cuando el navegador soporte `animation-timeline`.
- Respetar `prefers-reduced-motion` y desactivar desplazamientos y animaciones en ese caso. Los datos y errores conservan su espacio reservado para evitar saltos en la página.

## Aplicación a nuevas pantallas

Reutilizar `Marco`, `Encabezado`, tokens de `theme.css`, `Button` y los patrones de campos existentes. Ajustar la anchura de páginas con datos al contenedor amplio y dejar los formularios con un ancho de lectura menor. Validar cualquier parámetro de búsqueda con Zod y conservarlo al navegar. Verificar móvil, laptop, escritorio amplio y preferencia de movimiento reducido antes de publicar.
