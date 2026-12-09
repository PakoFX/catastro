# Tareas de Kat

**Módulo:** portal y pantallas. Le toca **todo lo visual de todas las pantallas**, del ciudadano y del personal:
- diseño, acomodo y botones;
- responsive;
- estados vacíos, de carga y de error;
- textos y accesibilidad.

La lógica de cada pantalla es del área dueña (tabla en [README.md](README.md)).

**Cómo se usa:** skill `catastro-tareas`. Toma primero las de prioridad alta y, al terminar una, márcala en el mismo PR.

**Revisión general:** se hizo el 2026-12-08, leyendo el código contra la ERS, `catastro-diseno` y `catastro-frontend`. Fue una lectura estática: confirma cada tarea en el navegador antes de cambiar algo. Para reproducir los errores, simúlalos en Playwright con `page.route`.

---

## Abiertas

### Ciudadano

### KAT-1. Portada: contraste de las fichas, modo oscuro y el verificador de folio que no funciona

- [ ] **Prioridad:** alta
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `components/inicio/FichaServicio.tsx:24-38`:
  - pone `text-white` sobre `bg-ficha-dorado`, con un contraste de unos 3.1:1 (pide 4.5:1);
  - usa primitivos `--snd-*` y clases arbitrarias (`w-47`, `rounded-[10px]`);
  - deja guinda en modo oscuro.
- `components/inicio/VerificarFolio.tsx:5-16` manda el formulario a `/verificar?folio=…`, pero `routes/_publico/verificar.tsx` no lee `folio`. El folio escrito se pierde.
- `components/inicio/PasosTramite.tsx`: textos viejos y `<span>` en lugar de `<h3>`.

**Qué hacer.**
- Usar colores del tema con 4.5:1 o más, sin guinda en `.dark`, y `<Button asChild>` en los enlaces.
- Hacer que el verificador de la portada lleve a `/v/$uuid` o que `/verificar` lea `?folio`.
- Corregir los encabezados y textos de los pasos.

**Cómo comprobarlo.** Revisar `/` en claro y oscuro a 360 y 1440 px. Escribir un folio en la portada debe mostrar su resultado. Deben pasar `e2e/portada.spec.ts` y axe sin `color-contrast`.

### KAT-2. Ayuda: el buscador no filtra y los textos contradicen la ERS

- [ ] **Prioridad:** alta
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `routes/_publico/ayuda.tsx:337`: si la respuesta es JSX, `enRespuesta` vale `true` siempre, así que una palabra que no existe no oculta nada.
- Los encabezados saltan de h1 a h3 (líneas 356, 410 y 452).
- Usa `text-sh2`, y `<input>` y `<button>` crudos (líneas 370 a 423).
- Los íconos no llevan `aria-hidden`.
- Los enlaces internos son `<a href>` (líneas 206 y 248).
- Textos que contradicen la ERS:
  - la vigencia sale como 31 de diciembre y la ERS dice 90 días;
  - el tiempo del código sale como 1 hora y la ERS dice 30 minutos;
  - menciona «Notarios Públicos» como rol;
  - la clave dice 30-039 y la ERS dice 040.

**Qué hacer.**
- Agregar a cada pregunta un `textoBusqueda` plano para filtrar.
- Usar `<Input>`, `<Button>` y `<Link>`, y ordenar los encabezados h1 → h2 → h3.
- Alinear los textos con la ERS y con `lib/fichas-servicios.ts`.

**Cómo comprobarlo.** Una palabra que no existe muestra el estado vacío y «SPEI» filtra solo lo de pagos. Correr axe en claro y oscuro.

### KAT-3. Las 6 pantallas de acceso con el mismo `LayoutAcceso`, sin brincos ni faltas de ortografía

- [ ] **Prioridad:** alta
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `components/cuentas/LayoutAcceso.tsx:7-45` tiene la prop booleana `panelAmplio`:
  - `restablecer.tsx` y `verificar-correo.tsx` quedan con el diseño viejo y guinda en oscuro;
  - la proporción está invertida respecto a la guía visual;
  - `text-progress` sobre `bg-brand-wine` da unos 2.6:1.
- `registro.tsx` (líneas 141-178, 288-290, 323 y 341):
  - `role="tablist"` sin `tabpanel` ni manejo de teclado;
  - la etiqueta dice «(Opcional)… (opcional)»;
  - «Minimo» sin tilde;
  - jerga «RF-AUT-01».
- `recuperar.tsx:48-57` no tiene `ErrorFormulario`.
- `segundo-factor.tsx` (líneas 175, 179, 247 y 249): «abrela», «telefono» y «codigo» sin tilde, y la jerga «PKCS8 (demo)».
- `verificar-correo.tsx:31,41-50`: el error usa `role="status"` y brinca.
- `ingreso.tsx:98,108` usa `<a href>`.

**Qué hacer.**
- Dejar un solo `LayoutAcceso` sin la prop booleana.
- Pasar el selector de registro a `<Tabs>`.
- Corregir ortografía y textos, mostrar los errores en un espacio reservado y usar `<Link>`.

**Cómo comprobarlo.** Recorrer las 6 rutas a 360 y 1280 px, en claro y oscuro, forzando errores 4xx y 5xx. No debe haber brincos y axe debe pasar limpio.

### KAT-4. Páginas legales (privacidad, términos y accesibilidad): responsive y encabezados

- [ ] **Prioridad:** alta
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `privacidad.tsx:92` usa `grid-cols-2 md:grid-cols-4` sobre un `TabsList` de `h-9` fijo, que se recorta en móvil.
- `privacidad.tsx:567` tiene una URL sin `break-all`.
- Usan `text-sh2` y saltan de h2 a h4.
- Hay más de 20 íconos sin `aria-hidden`.
- `terminos.tsx:56` usa `<a href="/privacidad">`.
- `accesibilidad.tsx:47-54` duplica el `Seccion` de `terminos.tsx:302-309`.

**Qué hacer.** Hacer un solo componente de sección (`bg-card rounded-2xl`) para las tres páginas, con `TabsList` flexible en móvil, encabezados en orden, `aria-hidden` en los íconos y `<Link>`.

**Cómo comprobarlo.** A 360 px con zoom al 125 % no debe haber scroll horizontal, y axe debe pasar limpio.

### KAT-5. Mis predios: el botón tapa los controles del mapa en móvil, faltan errores y encabezados

- [ ] **Prioridad:** alta
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `components/predios/AccionesMisPredios.tsx:25-26` pone `bg-brand-wine-accent text-white` en `top-3 left-3` y choca con los controles de `components/mapa/MapaPredios.tsx:115-131`.
- `routes/_mapa/mis-predios.tsx:51-57` no muestra error si falla la lista, la geometría o la ficha.
- Los encabezados saltan de h1 a h3 (`mis-predios.tsx:92`, `TramitesDelPredio.tsx:42,50,57` y `HistorialDelPredio.tsx:64`).
- `DialogoAlta.tsx:57` y `DialogoMovimiento.tsx:26` mencionan roles que ya no existen (ventanilla y editor).

**Qué hacer.**
- Usar tokens del tema y mover el botón en móvil.
- Mostrar `isError` con un botón de reintento.
- Ordenar los encabezados h1 → h2 → h3 y escribir «Gestor» en los textos.
- Agregar `overflow-x-auto` a las pestañas de las personas morales.

**Cómo comprobarlo.** Probar a 360 y 1280 px, en claro y oscuro, con `ciu@` y una cuenta moral, simulando un 500 en `/predios/mios`. Debe pasar `e2e/accesibilidad-predios.spec.ts`.

### KAT-6. Mis trámites, pago, Recibos e Identidad: errores que dejan un skeleton eterno y superficies invisibles

- [ ] **Prioridad:** alta
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- No manejan `isError`: `mis-tramites/$folio.tsx:58-59`, `mis-tramites/$folio_.pago.tsx:39-40` y `recibos.tsx:35-40`.
- `identidad.tsx:55-62` muestra el error y el skeleton al mismo tiempo.
- `text-h3` en `PanelPago.tsx:42` y `ResumenOrden.tsx:51`.
- Superficies que se pierden contra el fondo #F3F3F3 en `FichaTramite.tsx:46`, `PasosTramite.tsx:16`, `OpcionPago.tsx:30` e `InstruccionesCargo.tsx:19`.
- `PaginaPago.tsx:71-78`: el `aria-labelledby` queda roto cuando la orden ya se pagó.
- `identidad.tsx:89-112` duplica `SubirDocumento` sin el límite de 15 MB ni el aviso «Subiendo…».

**Qué hacer.**
- Agregar una vista de error con reintento.
- Usar `text-sh1` y `bg-card` con `border-border`.
- Usar un solo botón para subir archivos.
- Reservar el espacio de `PagarPredial`.

**Cómo comprobarlo.** Simular 404 y 500 en las 4 rutas y revisar el contraste en claro y oscuro. Deben pasar `e2e/pago.spec.ts` y `e2e/accesibilidad-predios.spec.ts`.

### KAT-7. Verificador (`/verificar` y `/v/$uuid`): tarjeta, skeleton y reintento

- [ ] **Prioridad:** media
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- El formulario queda suelto, sin tarjeta (`verificar.tsx:10-20` y `v.$uuid.tsx:23-37`).
- `FormularioVerificar.tsx:66` dice «Verificar otro documento» desde la primera vez.
- `v.$uuid.tsx:28,34`: el error no tiene fondo ni reintento y el skeleton no lleva `aria-busy`.

**Qué hacer.**
- Poner el formulario en una tarjeta `bg-card rounded-2xl`.
- Que la etiqueta diga «Código o enlace del QR» cuando todavía no hay resultado.
- Agregar reintento y `aria-busy`.

**Cómo comprobarlo.** Revisar los estados de carga, vigente, 404 y 500 a 360 px y en escritorio, sin brincos.

### Personal

### KAT-8. Marco del personal: modo oscuro, foco y menú activo

- [ ] **Prioridad:** alta
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `components/marco/MenuPersonal.tsx:68` pone `bg-brand-wine text-white` sin variante `dark:`.
- El scroll de la línea 71 no recibe foco y los enlaces de las líneas 83 a 88 no muestran foco visible.
- `activeOptions` no distingue el `search`, así que se marcan dos opciones a la vez (Bandeja y Firma de cédulas).
- `BarraPersonal.tsx:23,32` usa `bg-white` y no tiene la barra de accesibilidad ni el cambio de tema.

**Qué hacer.**
- Usar `dark:bg-sidebar` y `focus-visible`.
- Activar `includeSearch: true`.
- Poner la doble línea dorada y los controles de tema y de tamaño de texto.

**Cómo comprobarlo.** Revisar `/personal` con `ges@`, `dir@` y `adm@`, en claro y oscuro. Con Tab se recorre todo el menú y solo se marca una opción a la vez.

### KAT-9. Inicio del personal: carga, error y estado vacío

- [ ] **Prioridad:** alta
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `routes/personal/index.tsx:23-24,45-77,100-106` ignora `isPending` e `isError`.
- Al Gestor le dice «Todavía no hay trámites» siempre, aunque tenga.
- Pinta un `<ul>` vacío.
- `components/inicio/Portada.tsx:56`: la fecha queda desalineada en móvil.

**Qué hacer.**
- Agregar skeletons a los indicadores y una alerta con reintento.
- Mostrar accesos reales para el Gestor.
- Usar `lg:justify-self-end` en la fecha.

**Cómo comprobarlo.** Probar con `adm@`, `dir@` y `ges@`, con la red lenta y simulando un 500, a 360 y 1280 px.

### KAT-10. Visor catastral: dice «aún no tiene cédula» siempre y se encima en móvil

- [ ] **Prioridad:** alta
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `routes/personal/visor-catastral.tsx:153` llama a `<FichaPredio ficha={…} />` sin `fila`. Por eso `components/predios/FichaPredio.tsx:44-51` dice «Este predio aún no tiene cédula catastral» aunque sí tenga. Comprobado en el código.
- El ícono `<Search>` sale desalineado.
- Usa clases sueltas (`text-[11px]`, `h-7` y `bg-gold text-white`).
- La búsqueda no tiene estados de carga, vacío ni error.
- En móvil se encima con `MapaMunicipalDirector.tsx:195`.
- Las líneas 179-180 usan `<p>` en lugar de `<legend>`.

**Qué hacer.**
- Pasarle a la ficha el dato de la cédula u ocultar ese aviso en el visor; esto se arregla junto con Pako, dueño del mapa.
- Centrar el ícono, quitar las clases arbitrarias y agregar los estados de la búsqueda.
- Usar `<legend>` y resolver el encime en móvil.

**Cómo comprobarlo.** Probar a 360 y 1280 px: una búsqueda sin resultados, un predio con cédula y un 500. Debe pasar `e2e/accesibilidad-mapa.spec.ts`.

### KAT-11. Trámite del personal (`bandeja/$folio`): distribución y estados

- [ ] **Prioridad:** alta
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `routes/personal/bandeja/$folio.tsx:55,59-86` no maneja `isError` y deja un skeleton eterno.
- `FichaTramite.tsx:37,50,66-76` mete hasta 8 paneles en la columna angosta, que ahoga la captura y la reasignación.
- Hay un `<dl>` sin `Panel`.
- `lib/tramites.ts:18-27` y `DocumentoEmitido.tsx:34` le hablan al ciudadano, no al personal.
- `CasoTramite.tsx:83` y `HistorialCaso.tsx:34` brincan.

**Qué hacer.**
- Mover el trabajo a la columna ancha y agregar el estado de error.
- Escribir textos para el personal y agregar `min-w-0` y `@container`.
- Respetar KAT-18, KAT-19 y KAT-20.

**Cómo comprobarlo.** Revisar una cédula en `en_revision`, `pagado`, `por_autorizar` y `emitido` con `ges@` y `dir@`, a 360 y 1280 px. Debe pasar `e2e/fases-bpmn.spec.ts`.

### KAT-12. El resto del personal: un solo ancho, estados que faltan y contraste

- [ ] **Prioridad:** media
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- **Anchos mezclados:** `max-w-6xl` en casi todas, pero `usuarios/$id.tsx:57` usa `max-w-4xl`, `catalogos.tsx:48` y `bitacora.tsx:39` usan `max-w-[1800px]`, y `estadisticas.tsx:46` no tiene tope.
- **`catalogos.tsx`:** el elemento activo (`bg-secondary text-primary`, línea 63) no se ve en oscuro, y `colSpan={1}` en el error (línea 90).
- **`identidades.tsx:50-51`:** un skeleton dentro de `<ul>`, que no es HTML válido.
- **Sin estado de error:** `ordenes/$id.tsx:56`, `estadisticas.tsx:40,89`, `roles.tsx:39-42` y `catalogos.tsx:52`.
- **Sin estado vacío:** `CoberturaColonias.tsx`.
- **`usuarios/$id.tsx:134,143`:** «proxima», «dara» y «debera» sin tilde.
- **`MapaCobertura.tsx`:** la leyenda se corta en móvil.

**Qué hacer.**
- Un ancho estándar por tipo de pantalla.
- Agregar los estados que faltan y corregir el contraste y la ortografía.

**Cómo comprobarlo.** Recorrer las rutas `/personal/*` en claro y oscuro, a 360 y 1920 px, con errores 500. axe no debe marcar `color-contrast` ni `list`.

### Transversal

### KAT-13. Componentes base (`components/ui`) y `ErrorFormulario`

- [ ] **Prioridad:** alta
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `ui/badge.tsx:15` pone `text-white` sobre `--destructive`, que en oscuro es claro.
- `ui/dialog.tsx:62,74,112`:
  - dice «Close» en inglés;
  - le falta `max-h-[90dvh] overflow-y-auto`, así que `DialogoAltaExenta` se corta en un teléfono.
- `ui/tabs.tsx:28` tiene `h-9` fijo.
- `ui/textarea.tsx:9` no se parece a `ui/input.tsx`.
- `ErrorFormulario.tsx:5-13` monta la alerta arriba y empuja todo.

**Qué hacer.**
- Badge con `text-destructive-foreground`.
- Diálogo con «Cerrar» y scroll.
- Pestañas con `min-h-9`.
- Igualar `Textarea` con `Input`.
- Reservar la altura de `ErrorFormulario`.

**Cómo comprobarlo.** Abrir `DialogoAltaExenta` a 360×640 y un badge destructivo en oscuro. Un error 500 en `/ingreso` no debe mover nada.

### KAT-14. Tablas accesibles por teclado y legibles en móvil

- [ ] **Prioridad:** alta
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- Solo `TablaRecibos.tsx:17-23` tiene un contenedor enfocable (`tabIndex`, `role="region"` y `aria-label`). Les falta a las tablas de:
  - mis trámites, bandeja y órdenes;
  - valores, estadísticas, conciliación y webhooks;
  - usuarios, catálogos, tarifas y trabajos;
  - `TablaCambios` y `TablaSolicitudes`.
- Ninguna tiene versión para móvil.
- `FilaMensaje` (`EstadoTabla.tsx:20-27`) no tiene variante de error.
- `Filtro.tsx:21,27,51` usa un `id` fijo y `w-48`.

**Qué hacer.**
- Poner el contenedor por defecto en `ui/table.tsx`.
- Agregar una prop `error` a `FilaMensaje`.
- Usar `useId()` y `w-full sm:w-48` en los filtros.
- Hacer una vista móvil de las tablas principales.

**Cómo comprobarlo.** Recorrer todas las tablas con Tab y flechas a 375 px. axe no debe marcar `scrollable-region-focusable`.

### KAT-15. Encabezado, pie y banners del portal

- [ ] **Prioridad:** media
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `Encabezado.tsx:14,35,37,57`: usa `bg-white` y `text-white`, y el botón principal está hecho a mano, de unos 36 px.
- `BarraAccesibilidad.tsx:17,25`: al botón de tema le falta `aria-pressed`.
- `PiePagina.tsx:20-21`: «Cédula catastral» y «Constancia de no adeudo» llevan a `/`; deberían llevar a `/servicios/cedula` y `/servicios/no_adeudo`. Comprobado en el código. Además:
  - usa `<a href>` nativos;
  - el logo no tiene `width` ni `height`.
- `BannerMunicipal.tsx:16-17` declara `width={4082}`.
- Los márgenes laterales no son iguales entre pantallas.
- `Panel` y `MarcoTabla` usan `rounded-xl p-5`, pero la guía pide `rounded-2xl p-6`.
- `theme.css:190`: `--chart-2` es guinda en oscuro.

**Qué hacer.**
- Usar tokens del tema, `<Button asChild>` y `<Link>`, y corregir las rutas del pie.
- Hacer un contenedor compartido y alinear los radios.

**Cómo comprobarlo.** Los enlaces del pie navegan sin recargar a las fichas, y axe pasa en claro y oscuro.

### KAT-16. Juntar componentes duplicados

- [ ] **Prioridad:** baja
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `BotonArchivo` (`identidad.tsx:89-112`) duplica `SubirDocumento`.
- Hay tres envolturas de Select con Label: `CapturaCedula.tsx:22-59`, `Filtro.tsx:37-68` y `CampoOpciones.tsx`.
- `Seccion` está duplicada en accesibilidad y en términos.
- El enlace de regreso se repite en 6 pantallas, unas con `ArrowLeft` y otras con `ChevronLeft`.
- El formato de la dirección se repite en 4 archivos.

**Qué hacer.** Crear `EnlaceRegreso`, `SelectorArchivo` y `SeccionInformativa`, y mover el formato de la dirección a `lib/formato.ts`.

**Cómo comprobarlo.** Pasan `bun run typecheck`, `bun run build` y las e2e.

### KAT-17. Pasar a webp el resto de las fotos y banners pesados

- [ ] **Prioridad:** media
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** Además de las tres de KAT-21, siguen en JPG:

| Archivo | Peso |
| --- | --- |
| `banner-ayuda-escollera.jpg` | 318 KB |
| `ficha-ciudad-dia.jpg` | 280 KB |
| `banner-tramites-faro.jpg` | 278 KB |
| `coatzacoalcos-aereo.jpg` | 222 KB |
| `banner-verificar-coatzacoalcos.jpg` | 102 KB |
| `ficha-bandera.jpg` | 84 KB |

**Qué hacer.** Convertirlas a `.webp`, actualizar los `import` y borrar las fotos que ya no se usen.

**Cómo comprobarlo.** `ls -l apps/web/src/assets` muestra todo por debajo de 250 KB, y pasan `e2e/banner-mis-tramites.spec.ts` y `e2e/portada.spec.ts`.

---

## Reportado por otros

### KAT-18. El rediseño de la captura y la firma debe conservar «Enviar a firma» y «Devolver al Gestor»

- [ ] **Prioridad:** media · antes tarea 12 de `pendientes.md`
- **Área:** 1, pantallas del personal (Kat). Lo dejó Miguel (área 6) al llevar la cédula a G7 y D2.
- **Encontrado:** 2026-12-06.
- **Quién la toma:** Kat, cuando rediseñe `CapturaCedula.tsx` y `FirmaDirector.tsx`.

**Qué cambió (mínimo, para no estorbar el rediseño):**
- `CapturaCedula.tsx`: botón «Enviar a firma» (`POST /tramites/{folio}/enviar-a-firma`). Solo sale si la API manda `enviable: true`, y se deshabilita mientras haya cambios sin guardar.
- `FirmaDirector.tsx`: en la cédula, «Devolver al Gestor» en vez de «Regresar con observaciones». Es el mismo `POST /regresar`, pero la API la devuelve al Gestor.
- `lib/tramites.ts`: la ayuda de «Pagado» ya no dice que pasa sola a firma.

**Qué conservar en el rediseño:**
1. El paso «Enviar a firma» en la captura, guiado por `enviable` (no por el estado: la API decide).
2. El aviso de guardar antes de enviar.
3. El texto de la devolución en la cédula.
4. La e2e «BPMN G7 · el Gestor envía a firma la cédula pagada ya capturada» en `fases-bpmn.spec.ts`.

**Cómo comprobarlo.** Con `ges@`, una cédula pagada: se guarda la captura, aparece «Enviar a firma» y pasa a «Por autorizar». Con `dir@`, «Devolver al Gestor» la regresa a «Pagado» con la captura editable.

### KAT-19. El rediseño del trámite del personal y de la bandeja debe conservar reasignar, soltar con motivo, historial del caso y plazo

- [ ] **Prioridad:** media · antes tarea 13 de `pendientes.md`
- **Área:** 1, pantallas del personal (Kat). Lo dejó Miguel (área 6) con el reparto y la reasignación (RF-CAS-05, RF-CAS-06, ADR-0010).
- **Encontrado:** 2026-12-06.
- **Quién la toma:** Kat, cuando rediseñe `routes/personal/bandeja/$folio.tsx` o `CasoTramite.tsx`.

**Qué cambió (mínimo, para no estorbar el rediseño):**
- Componente nuevo `components/tramites/ReasignarCaso.tsx`: elige un Gestor activo (`GET /casos/gestores`, con sus casos abiertos) y pide el motivo (`POST /tramites/{folio}/caso/reasignar`).
- `routes/personal/bandeja/$folio.tsx`: una línea que lo muestra debajo de `CasoTramite`, solo con el permiso `caso:reasignar:todos` (Director) y con el trámite abierto.
- Después (punto 4, 0054): componente nuevo `components/tramites/HistorialCaso.tsx` debajo de los anteriores; en `CasoTramite.tsx` solo el botón «Soltar caso», que ahora abre el diálogo de motivo (la API lo exige); en `routes/personal/bandeja/index.tsx` la columna «Lo lleva» y los días hábiles bajo «Vence» (`dias_habiles` de la API, en rojo con 3 o menos); en `MenuPersonal.tsx`, «Firma de cédulas» lleva a la bandeja con `estado=por_autorizar&tipo=cedula`.

**Qué conservar en el rediseño:**
1. Que solo lo vea quien tiene `caso:reasignar:todos` (no basta el rol: la API decide).
2. La carga de cada Gestor al elegir y el motivo obligatorio (5 caracteres o más).
3. El motivo al soltar, el historial del caso (solo personal) y que el plazo de la bandeja venga de `dias_habiles` (la API cuenta los inhábiles; no se calcula en el navegador).
4. Las e2e «RF-CAS-06 · el Director reasigna…», «RF-CAS-01 · el Gestor suelta su caso…» y «RF-CAS-01 · la bandeja dice quién lleva…» en `fases-bpmn.spec.ts`.

**Cómo comprobarlo.** Con `dir@`, un trámite en revisión que lleve `ges@`: «Reasignar caso», elegir a otro Gestor, escribir el motivo y confirmar. El caso dice «Lo lleva <otro Gestor>».

### KAT-20. El rediseño de la captura debe conservar sus nombres legibles, su ancho y el aviso de solo lectura

- [ ] **Prioridad:** media · antes tarea 14 de `pendientes.md`
- **Área:** 1, pantallas del personal (Kat). Lo dejó Miguel (área 6) para la demo de la cédula.
- **Encontrado:** 2026-12-07.
- **Quién la toma:** Kat, cuando rediseñe `CapturaCedula.tsx`.

**Qué cambió (mínimo, para no estorbar el rediseño):**
- Conservación y Terminación son listas con los nombres que manda la API (`conservaciones` y `terminaciones` en `GET /tramites/{folio}/captura`); los méritos y deméritos ya llegan como «Topografía: pendiente fuerte». La web no tiene textos propios para esos códigos: los nombres viven en `Catastro.Core/Tramites/EtiquetasCaptura.cs` (no hay catálogo en la base) y el PDF usa los mismos.
- Cada construcción es un contenedor (`@container`): Tipología ocupa todo el ancho y los demás campos van en dos columnas solo si caben. Las listas llevan `min-w-0` para que el texto no se salga.
- Con la captura en solo lectura sale un aviso con candado: «Cédula emitida: solo lectura», «En firma: solo lectura» o «Solo lectura» con el motivo. Los campos deshabilitados ya no se ven apagados (`disabled:opacity-100`).

**Qué conservar en el rediseño:**
1. Usar las listas de la API, no textos escritos en la web.
2. Que ningún campo se encime ni se corte en escritorio ni en teléfono.
3. El aviso de solo lectura.
4. Las e2e «RF-TRA-11 · la captura se lee con nombres y sin encimarse» y «RF-TRA-11 · la captura de la cédula emitida dice que es solo lectura» en `fases-bpmn.spec.ts` (corren en escritorio y teléfono).

**Cómo comprobarlo.** Con `dir@`, una cédula emitida en la bandeja: la captura dice «Cédula emitida: solo lectura», «Habitacional popular» se lee completo, y Conservación y Terminación dicen «Bueno» y «Obra negra».

### KAT-21. Optimizar lo que entró con las fichas de servicios: registro sin hashes y una foto de 1.1 MB

- [ ] **Prioridad:** media · antes tarea 21 de `pendientes.md`
- **Área:** 1, portal y pantallas (Kat). Viene de su PR #177 (`feature/fichas-tramites-portada`).
- **Encontrado:** 2026-12-08.
- **Quién la toma:** Kat

**Qué se pide.** Dejar completo y ligero lo que entró con el #177.

**Lo que hay hoy (comprobado).**
- **Registro sin hashes.** Sus 4 entradas en `docs/registro-cambios.md` («Ayuda fuera del encabezado del portal», «Bienvenida y tarjetas alineadas en el inicio del personal», «Selector de método de verificación alineado» y «Bienvenida en la portada al iniciar sesión») dicen `Commit: pendiente`. El commit del cambio es `4eb39d5`. El PR se fusionó con merge commit (`6056603`), no con «Rebase and merge», así que se revierte con `git revert -m 1 6056603`.
- **Foto pesada.** `apps/web/src/assets/ficha-playa.jpg` pesa 1.1 MB, más del doble que cualquier otra de las fichas. Se importa en `components/inicio/ServiciosDelPredio.tsx` (línea 9) y en celular hace lenta la portada. También pesan `ficha-letras-coatza.jpeg` (460 KB) y `ficha-festival.jpg` (413 KB).

**Cómo arreglarlo.**
1. En las 4 entradas, cambiar `pendiente` por `4eb39d5 (merge 6056603)` y el «Cómo revertirlo» por `git revert -m 1 6056603`.
2. Pasar `ficha-playa.jpg`, `ficha-letras-coatza.jpeg` y `ficha-festival.jpg` a `.webp` con un ancho máximo de unos 1600 px (por ejemplo, `cwebp -q 78 -resize 1600 0`). Cada una debe quedar por debajo de 250 KB. Actualizar los `import` y borrar los originales.
3. Los próximos PR se fusionan con `gh pr merge --rebase --delete-branch` (AGENTS.md, «Git»).

**Cómo comprobarlo.** `ls -l apps/web/src/assets/ficha-*`: ninguna pasa de 250 KB. La portada se ve igual en escritorio y teléfono, y `e2e/portada.spec.ts` pasa. `grep -n pendiente docs/registro-cambios.md` ya no muestra esas 4 entradas.

---

## Hechas

Nada todavía.
