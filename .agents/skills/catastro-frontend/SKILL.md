---
name: catastro-frontend
description: Convenciones del frontend del Catastro (React + TypeScript + Vite, Tailwind 4, shadcn/ui, Zod, TanStack Router y Query, MapLibre). Úsala al crear o modificar cualquier cosa bajo apps/web - componentes, pantallas, formularios, estilos, estado, mapa o accesibilidad. También al pasar una pantalla del prototipo (docs/prototipo/) a código.
---

# Frontend del Catastro

Reglas accionables. Diseño de referencia: `docs/prototipo/*.dc.html`. Tokens: `apps/web/src/styles/theme.css` (SND: claro guinda, oscuro verde).

## Dónde va cada cosa

```
apps/web/src/
  components/ui/          primitivos de shadcn/ui (Button, Input, Dialog…), tematizados
  components/<dominio>/   composiciones propias: tramites/, mapa/, pagos/, recibos/…
  routes/                 pantallas (TanStack Router, rutas por archivo)
  lib/api/                GENERADO por orval desde docs/api/openapi.json: hooks de TanStack Query + esquemas Zod
  lib/esquemas/           esquemas Zod propios (formularios que el API no cubre tal cual)
  lib/entorno.ts          import.meta.env validado con Zod al arrancar
  lib/textos.ts           textos de UI centralizados (es-MX)
  styles/theme.css        ÚNICO archivo de CSS
```

Nombres propios en español (`TarjetaPredio.tsx`, `useMisPredios`). Los primitivos de shadcn conservan su nombre (`Button`). Los campos que vienen del API conservan su nombre.

## Estilos: solo Tailwind, cero clases propias

- **Nada de CSS propio ni clases inventadas** (`.cat-btn`, `.tarjeta`…). Todo estilo son utilidades de Tailwind dentro del componente.
- Variantes con `cva` (como shadcn) y `cn()` para mezclar. Si un estilo se repite, se vuelve **componente**, no clase.
- Solo tokens de `theme.css` (`bg-primary`, `text-muted-foreground`, `rounded-md`…). Nada de hex sueltos ni `bg-[#9B2247]`. Un valor nuevo va a `theme.css` primero.
- `referencia-bundle.css` y las clases `cat-*` del prototipo son **referencia visual**, nunca se importan: se traducen a utilidades.
- Botón 48 px de alto, radio 8, peso 600. Input radio 4.
- Chips de estado de ANCHO FIJO (168×26; chica 112×22), texto centrado con elipsis.

## Composición: el patrón para todo

El componente es la unidad mínima. Todo se arma componiendo piezas pequeñas y reutilizables.

1. **`children` y slots antes que props de configuración.**
   ```tsx
   // Mal: props que crecen sin fin
   <Tarjeta titulo="Cédula" precio="$969.98" mostrarBoton botonTexto="Iniciar" />
   // Bien: compuesto
   <Tarjeta>
     <Tarjeta.Encabezado>
       <Tarjeta.Titulo>Cédula catastral</Tarjeta.Titulo>
       <Precio monto={tarifa.monto} />
     </Tarjeta.Encabezado>
     <Tarjeta.Pie><Button asChild><Link to="/tramites/nuevo">Iniciar trámite</Link></Button></Tarjeta.Pie>
   </Tarjeta>
   ```
2. **Padre ↔ hijo = props + composición.** El estado vive en el padre que lo necesita y baja como `value` + `onChange` (componente controlado). El hijo avisa con callbacks; nunca lee un contexto para hablar con su padre.
3. **Context API SOLO entre hermanos** de un mismo compuesto (p. ej. `Pasos.Lista` y `Pasos.Panel`, `Mapa.Capas` y `Mapa.Leyenda`). El contexto es privado del compuesto: se crea en su archivo, se expone con un hook que truena fuera del proveedor, y no se exporta para otra cosa.
4. **Nada de Context global** para datos del servidor: eso es TanStack Query. Nada de stores globales copiando respuestas del API.
5. Sin booleanos de modo (`esCompacto`, `modoAdmin`): se compone otra pieza o se usa una variante `cva`.
6. Un componente = un archivo = una responsabilidad. Si pasa de ~150 líneas, se parte.
7. Antes de crear uno, busca en `components/` si ya existe. Reutiliza; no copies.

## Validación con Zod (obligatoria)

Todo dato que cruza una frontera se valida con Zod. Sin excepción.

| Frontera | Cómo |
| --- | --- |
| Formularios | `react-hook-form` + `zodResolver(esquema)` con el `Form` de shadcn. El tipo sale de `z.infer`, nunca se escribe aparte |
| Respuestas del API | Esquemas Zod **generados** por orval desde `openapi.json`; el cliente hace `.parse()` en la frontera. Si el contrato cambia, truena ahí y no en un componente |
| Parámetros de ruta y búsqueda | `validateSearch` / `params.parse` de TanStack Router con Zod |
| Variables de entorno | `lib/entorno.ts`: `z.object({...}).parse(import.meta.env)` al arrancar |
| `localStorage`, `postMessage`, archivos | `safeParse`; si falla, se ignora el dato |

- Los esquemas de formulario **parten del generado** (`.extend`, `.pick`, `.refine`) en vez de reescribir campos. Así la regla del API y la del formulario no se separan.
- Reglas compartidas en `lib/esquemas/comunes.ts`: CURP, RFC, clave catastral de 22 dígitos, teléfono MX, montos. Las mismas reglas que `Catastro.Core` en el backend (C#); si cambia una, cambian las dos (con prueba de los mismos casos).
- Mensajes de error en español, en el esquema (`z.string().min(12, 'Mínimo 12 caracteres')`), no en el componente.
- Validación al salir del campo (`mode: 'onTouched'`), revalidación al escribir. Errores del servidor (`problem+json` → `campos`) se pasan con `setError` al mismo campo.
- Zod en el cliente es experiencia de usuario: la regla real vive en la API.

## Datos y formularios

- Estado del servidor solo en TanStack Query, con los hooks generados (`bun run api:generar` corre orval). Nada del API se escribe a mano.
- La validación del cliente es experiencia de usuario; la regla real vive en la API.
- Errores del API llegan como `application/problem+json` con `campos`; se pintan por campo.
- **Formularios sin brincos:** ver la sección «Cero brincos». Cada campo reserva su fila de ayuda/error (`min-h-[19px]`).
- Lo capturado se conserva si el envío falla. Listas de más de 8 opciones se pueden buscar.
- Montos: los manda el API; el navegador nunca calcula precios. Formato con `Intl.NumberFormat('es-MX', {style:'currency',currency:'MXN'})`.
- Tarjetas: solo Openpay.js tokeniza; al API va `source_id` + `device_session_id`.

## Cero brincos (toda la UI, no solo formularios)

Nada que ya está en pantalla se mueve porque algo cargó, cambió de estado o apareció. Antes de dar por buena una pantalla, recórrela en TODOS sus estados (cargando, vacío, con datos, error, tras cada acción, al cambiar cada opción) y verifica que lo de arriba y lo de al lado no se desplaza.

| Situación | Cómo se hace | Nunca |
| --- | --- | --- |
| Cargando | Esqueleto con el MISMO acomodo y alturas parecidas al contenido final (mismas columnas) | Un `Skeleton` genérico de otra altura |
| Texto que llega después (título, tipo, folio) | Renglón reservado (`min-h-6`) o texto fijo + dato en su propio renglón | Concatenar el dato al título |
| Fila que solo existe en un estado («Pagar antes de») | La fila siempre está; cambia solo su valor (texto de reemplazo) | Montarla y desmontarla |
| Mensaje de error de un campo | Corto: cabe en UN renglón a ancho de teléfono (el renglón reservado mide 19 px) | Mensajes largos que pasan a dos renglones |
| Errores y avisos tras una acción | Espacio reservado (`min-h-…`) donde caben 1–2 renglones | `Alert` que aparece encima de los campos |
| Elegido / foco / error | Borde con `shadow-[inset_0_0_0_1px_…]` o `ring` | `border-2`, cambiar padding o peso de fuente en hover/selección |
| Opciones con detalle (radio cards, acordeones de método) | Detalle siempre renderizado, atenuado si no está elegido | Mostrar/ocultar bloques en medio de una lista |
| Resultado de una acción (instrucciones, recibo) | Se agrega DEBAJO de lo que el usuario estaba viendo, o reemplaza algo de la misma altura | Insertarlo arriba y empujar todo |
| Botón que cambia de texto («Procesando…») | Ancho fijo o `w-full`; mismo alto | Que el botón cambie de tamaño |
| Placeholder que se vuelve otra pieza (aviso → botón) | Misma altura (`h-12` del botón) | Alturas distintas |

Cómo se prueba (obligatorio en toda pantalla nueva o que cambie): Playwright en `apps/web/e2e/`, con el API simulado por `page.route` (fixtures que pasan el Zod generado; sin base ni Openpay). El helper `sinBrincos(page, {nombre: locator…}, transicion)` mide las cajas antes y después de cada transición (carga, cambio de opción, error, resultado de una acción) y falla si algo se movió. Corre en escritorio y teléfono (`bun run test:e2e`, también dentro de `make check`). Ejemplo: `e2e/pago.spec.ts`.

## Mapa

MapLibre GL JS (+ Terra Draw en el editor). Capas públicas por Martin; capas con permisos por `/api/v1/tiles/predios/{z}/{x}/{y}.mvt`. Nunca GeoJSON completo.

## Accesibilidad

- `<label>` real para cada campo; `aria-invalid` + `aria-describedby` en errores; `role="alert"` en errores tras una acción, `role="status"` en avisos.
- `<button>`/`<a>` reales, nunca `onClick` en un `div`. `aria-label` en botones de solo ícono, en español.
- Foco visible y contraste AA en ambos temas. Encabezados sin saltos.
- Se revisa a ancho de teléfono.
- Logotipo: el del H. Ayuntamiento de Coatzacoalcos (`docs/identidad/assets/Logo-26-29-1536x312.png.webp`, versión para fondo oscuro: va sobre la barra guinda/verde). Documentos con "PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL".

## Pruebas

Vitest junto al archivo para lógica que duele si se rompe (formatos, reglas de visibilidad). Playwright para flujos y "sin brincos"; axe en Playwright para accesibilidad. Una prueba que cubre un requisito lo nombra: `RF-PAG-03 · …`.

## Antipatrones

| No hagas | Por qué |
| --- | --- |
| Clases CSS propias o `@apply` | Todo es utilidad de Tailwind; lo repetido se vuelve componente |
| Hex o valores arbitrarios fuera de `theme.css` | Rompe el tema claro/oscuro y el contraste verificado |
| Context para comunicar padre e hijo | Para eso están props y callbacks |
| Context o store global con datos del API | TanStack Query ya es la caché |
| Componentes con 10 props de configuración | Se compone con `children` y subcomponentes |
| Escribir tipos del API a mano | Se generan del OpenAPI |
| Un formulario o una respuesta sin esquema Zod | Todo lo que cruza una frontera se valida |
| Tipos de formulario escritos aparte del esquema | Se sacan con `z.infer` |
| `as` para forzar el tipo de una respuesta | Se valida con `.parse()` |
| Importar `referencia-bundle.css` | Es referencia visual del prototipo |
| Mezclar guinda y verde en una vista | SND: un tema, una paleta |
| `number` para dinero o cálculos con montos | El monto llega como texto del API y solo se formatea |
