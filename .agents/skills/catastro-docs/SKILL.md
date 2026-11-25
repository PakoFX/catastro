---
name: catastro-docs
description: Dónde y cómo se documenta el Catastro - docs/ (ERS, documentos LaTeX con la plantilla institucional, ADRs, diagramas con diagram-design, OpenAPI/Swagger, prototipo). Úsala al terminar una fase o feature, al tomar una decisión de arquitectura, al dibujar un diagrama, al redactar un documento formal o al actualizar la documentación de la API.
---

# Documentación del Catastro

Todo vive en `docs/`. Índice en `docs/README.md`: cada archivo nuevo se agrega ahí.

```
docs/
  requerimientos/ERS.md   fuente de verdad (copia local; original en claude.ai)
  plantillas/             estilo_catastro.tex, documento_base.tex, compilar.sh, assets/
  especificacion/         documentos formales .tex (especificación, plan de pruebas, manuales…)
  adr/NNNN-titulo.md      una decisión por archivo
  diagramas/              diagramas de diagram-design (.html fuente + .svg/.png exportados)
  api/openapi.json        el contrato de la API; una prueba exige que la API coincida con él
  prototipo/              pantallas .dc.html de referencia visual
  identidad/              guía y assets de identidad gráfica
```

## Documentos formales: plantilla institucional (LaTeX)

Branding SND del Gobierno de México: guinda #9B2247, dorado #A57F2C, Patria en títulos, Noto Sans en texto, tamaño carta, leyenda "PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL" en cada página.

1. `cp docs/plantillas/documento_base.tex docs/<carpeta>/<nombre>.tex` y cambia `\input{estilo_catastro.tex}` por la ruta relativa (`\input{../plantillas/estilo_catastro.tex}`), o compílalo dentro de `docs/plantillas/`.
2. Sobrescribe los datos con `\renewcommand` al inicio: `\doctag`, `\versiondoc`, `\fechadoc` (y `\dependencia` si aplica). **Nunca** se editan los valores por omisión de `estilo_catastro.tex`.
3. Compila: `cd docs/plantillas && ./compilar.sh <archivo>.tex` (Docker con texlive, sin LaTeX instalado). Los PDF no se versionan.

Piezas disponibles: `\portada{título}{subtítulo}`, `\separador{etiqueta}{título}{texto}`, `\nota{etiqueta}{texto}` (dorada), `\aviso{etiqueta}{texto}` (guinda), `\cifra{etiqueta}{valor}{texto}`, entorno `codigo{lenguaje}` con `lstlisting[style=plano]`, tablas `xltabular` con `\filasalternas` + `\cabecera` y `\hd{…}`, `\rf{RF-PAG-03}` para citar requisitos, `\fuente{url}{texto}`, entorno `anchapag` para tablas acostadas.

Logotipo: el del H. Ayuntamiento de Coatzacoalcos (`assets/logo-coatzacoalcos.png`, versión para fondo oscuro), en la portada y en la banda guinda.

Tono: registro formal, títulos nominales, sin emojis ni superlativos. Un requisito se cita por su ID, nunca se copia su criterio de aceptación (vive en la ERS).

## Diagramas: skill `diagram-design`

**No se usa Mermaid.** Todo diagrama se hace con la skill `diagram-design` (https://github.com/cathrynlavery/diagram-design):

- Se guarda en `docs/diagramas/<nombre>.html` (fuente) y se exporta con `diagram-design:export-diagram` a `.svg` y `.png` junto a ella. Los documentos LaTeX incluyen el `.png`/`.pdf`; el Markdown enlaza el `.svg`.
- Paleta: guinda, dorado y neutros del SND (guarda el perfil con `diagram-design:profile` como `catastro` y úsalo siempre).
- Diagramas que el proyecto debe tener y mantener al día: arquitectura, modelo ER (por esquema: cartografía, padrón, trámites, pagos, seguridad), secuencia del pago con Openpay, cédula de punta a punta, alta de predio y las máquinas de estado de la sección 8 de la ERS (trámite, documento, orden de pago, predio).
- Si un cambio de código altera un flujo o un estado, el diagrama se actualiza en el mismo commit.

## API: OpenAPI / Swagger

La documentación de la API es el contrato `docs/api/openapi.json` (ADR-0005): una prueba de integración exige que cada operación que publica la API exista en él con sus mismas respuestas. Swagger UI en `/api/v1/docs`. Cada endpoint describe permiso, errores y ejemplo donde se registra (`WithSummary`, `WithDescription`, `Produces` de las Minimal APIs), no en un documento aparte. Si un cambio toca el contrato, `docs/api/openapi.json` se actualiza en el mismo PR y el cliente de la web se regenera con `make openapi`.

## Reglas

- **ERS:** si una decisión cambia un requisito, se actualiza `ERS.md` (y el original en claude.ai) en el mismo commit.
- **ADR** (`docs/adr/0001-...md`): Contexto · Decisión · Consecuencias · Estado. Numeración consecutiva; uno nuevo reemplaza a otro, no lo edita.
- Artefactos de claude.ai (ERS, prototipo, design system): enlazados en `docs/README.md`; si se actualizan allá, se baja la copia local.
- Al cerrar una fase de `PLAN.md`: casillas marcadas, diagramas y ADRs que la fase tocó, y `openapi.json` regenerado.
