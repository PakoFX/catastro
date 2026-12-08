# Pendientes del equipo

Fallas y tareas abiertas que alguien encontró y que **le tocan a otra persona o área**. Cada IA lee este archivo al empezar (`AGENTS.md`, «Antes de empezar a trabajar»). Si una tarea es de tu área, tómala.

**Cómo se usa:**
- **Tomar una tarea:** pon tu nombre en **Quién la toma**, en el mismo PR donde la arreglas o en uno chico antes.
- **Al terminar:** borra la tarea de aquí en el PR que la arregla. El registro de cambios ya guarda qué se hizo.
- **Algo nuevo que no es tuyo:** agrégalo con el mismo formato: dónde, síntoma exacto, causa comprobada (no supuesta), cómo arreglarlo y cómo comprobarlo.

Lo más nuevo va arriba. Quién lleva cada área: [guia-equipo.md](guia-equipo.md), sección 5.

---

## Revisión del profe (diciembre 2026)

Lo que pidió el profe, revisado contra el código el 2026-12-06:

| # | Lo que dijo el profe | Estado | Tarea |
| --- | --- | --- | --- |
| 1 | «Descargar historial de predial y que pueda ser del año pasado» | **Hecho** (#115, Eve): selector de año y CSV en Recibos del predial | — |
| 2 | «¿Línea del tiempo necesitará modificación?» | **Sí**: la API ya dice quién hizo cada paso (Miguel); falta mostrarlo (Diony) | 6 |
| 3 | «Los dos botones de trámites llevan al mismo sitio, ¿está bien?» | **Hecho** (#127 y #128, Eve): cada «Iniciar trámite» lleva a Mis predios con su trámite ya elegido; respuesta al profe: «sí, a propósito: primero eliges el predio» | — |
| 4 | «Registrar qué gestor valida cada uno de los trámites» | Se guarda y la API ya lo da: Gestor y Director en el detalle (Miguel); falta mostrarlo (Diony) | 6 |
| 5 | «Agregar qué se está cobrando al momento del pago, impuestos, etc.» | Hay conceptos y total; faltan subtotal e impuestos | 8 |
| 6 | «Bastante morenista: quitar en el inicio, donde dice tus predios, el color» | **Hecho** (Kat): fotografía aérea y encabezado blanco en `feature/portada-sin-vino` | — |

---

## 15. La e.firma deja saltarse el segundo factor y no respeta el bloqueo (César)

- **Área:** 2, seguridad y control (César). Commit `216915a` (RF-46), en `develop`, todavía no en producción.
- **Encontrado:** 2026-12-07, por Pako, en una revisión del código.
- **Quién la toma:** César. Debe quedar antes de la siguiente versión a `main`.

**1. Grave: con la contraseña basta para pasar el segundo factor.**
- **Síntoma.** Alguien con la contraseña de un Gestor (que tiene TOTP y aún no tiene e.firma) genera un certificado con `scripts/efirma-demo.sh`, lo presenta en `/segundo-factor` y entra sin el código TOTP.
- **Causa (comprobada).** `ConfirmarEfirma` (`backend/src/Catastro.Api/Dominio/Cuentas/Servicio.cs:343`): si `CertificadoEfirma` es `null`, guarda el certificado que llegue y en la misma operación llama a `ElevarSesion`. Registrar el factor y usarlo son el mismo paso.
- **Arreglo.** Separar el alta del uso: el primer registro de la e.firma exige una sesión que ya pasó el segundo factor (TOTP), o una autorización de un solo uso del administrador (por ejemplo, después de `reiniciar_efirma`). `ConfirmarEfirma` solo eleva si el certificado ya estaba registrado.

**2. No respeta el bloqueo por intentos.**
- **Causa (comprobada).** `VerificarSegundoFactor` (línea 289) llama a `u.PuedeIntentar(ahora)` y, si falla, a `u.RegistrarFallo` + `GuardarAcceso` + `Confirmar` antes de lanzar el error. `ConfirmarEfirma` no hace ninguna de las dos cosas: con la cuenta bloqueada se puede seguir intentando, y las firmas malas no cuentan.
- **Arreglo.** Igual que el TOTP: `PuedeIntentar` al inicio y registrar el fallo (confirmando la transacción) cuando la firma o el reto no sirven.

**3. Las llaves de curva elíptica (ECDSA) nunca pasan.**
- **Causa (comprobada).** `apps/web/src/lib/efirma.ts` firma con Web Crypto, que entrega ECDSA como `r||s` y con SHA-384/512 en P-384/P-521. `Infra/Efirma.cs:74` verifica con `SHA-256withECDSA` de BouncyCastle, que espera DER y siempre SHA-256. Con RSA (lo que genera el script) sí funciona, por eso no se ve.
- **Arreglo.** Convertir `r||s` a DER (en la web o en la API) y verificar con el hash que corresponde a la curva; o aceptar solo RSA y decirlo en el mensaje de error.

**4. Se puede omitir el RFC.**
- **Causa (comprobada).** Línea 383: si `cert.Rfc` viene vacío, la comparación con el RFC de la cuenta se salta.
- **Arreglo.** Si la cuenta tiene RFC, exigir que el certificado lo traiga y coincida.

**Menores (de la misma revisión, no comprobados a fondo):** un `.cer` vacío o inválido da 500 en vez de 422 (`Infra/Efirma.cs:22`, el parser puede devolver `null`); dos altas simultáneas de la misma cuenta pueden pisarse (`Infra/Postgres/Cuentas.cs:292`); `segundo-factor.tsx` no valida con los esquemas Zod generados y el 422 de firma inválida no se ve en la pantalla de e.firma; el contrato no declara el 401 de `POST /sesiones/actual/efirma`; el campo `.cer` manda cualquier archivo, así que una llave privada elegida por error llegaría a la API.

**Cómo comprobarlo.** Pruebas de integración: (1) una cuenta con TOTP y sin e.firma, con sesión sin segundo factor, presenta un certificado nuevo y recibe error, y la sesión no se eleva; (2) con la cuenta bloqueada, `ConfirmarEfirma` responde como el TOTP, y cinco firmas malas bloquean la cuenta; (3) un par P-256 generado con `openssl ecparam` firma desde la web y pasa; (4) un certificado sin RFC en una cuenta con RFC es rechazado.

---

## 14. El rediseño de la captura debe conservar sus nombres legibles, su ancho y el aviso de solo lectura (Kat)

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

---

## 13. El rediseño del trámite del personal y de la bandeja debe conservar reasignar, soltar con motivo, historial del caso y plazo (Kat)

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

---

## 12. El rediseño de la captura y la firma debe conservar «Enviar a firma» y «Devolver al Gestor» (Kat)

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

---

## 11. Documentación que quedó vieja con los cinco roles y los BPMN definitivos

- **Área:** de todos (documentación). La línea de `Catastro.Datagen` es de quien lleve los datos sintéticos.
- **Encontrado:** 2026-12-06, por Miguel, al revisar el área 6 contra `docs/diagramas/bpmn-roles.drawio`.
- **Quién la toma:** —

**Qué está mal (comprobado):**

| Dónde | Dice | Lo correcto |
| --- | --- | --- |
| `docs/guia-equipo.md`, sección 7, último renglón | «El Director no puede autorizar un alta: es correcto, entra con `aut@`» | `aut@` está bloqueada desde la 0034 (ADR-0007) y el Director sí autoriza altas (RF-MOV-08, D5). Quitar el renglón. |
| `docs/guia-equipo.md`, sección 4 | «Migraciones hasta la `0045`» | Hasta la `0050` (la sección 6 ya lo dice bien). |
| `backend/src/Catastro.Datagen/Program.cs:43` | Imprime `not@demo → notaría 7` | La cuenta es `mor@demo.catastro.example` (`Carga.cs:38`) y sí queda ligada; solo el mensaje está viejo. |
| `docs/requerimientos/ERS.md` §14.2, columna «BPMN» | Usa la numeración vieja: S7 para pedir documentos, S8 para la separación de funciones, A2 para los cobros | En `bpmn-roles.drawio`, S7 es «Autorizar una propuesta», S8 es «Predial de un predio» y no hay páginas A; los cobros son D6. Revisar la columna completa contra el archivo. |

**Cómo comprobarlo.** `git grep -n "aut@\|hasta la .0045\|not@demo"` ya no encuentra esas líneas, y cada código de la columna «BPMN» de la §14.2 existe en `bpmn-roles.drawio` con el mismo tema.

---

## 10. En local, sin las llaves de sandbox, ningún pago se puede terminar

- **Área:** 7, pagos y recibos (Jessica).
- **Encontrado:** 2026-12-06, por Miguel, al probar de punta a punta la cédula con las cuentas demo.
- **Quién la toma:** —

**Síntoma.** Con un `.env` salido de `.env.example` (sin `OPENPAY_*`), el ciudadano paga una cédula con SPEI, el cargo queda `in_progress` y el trámite se queda para siempre en «Por pagar». Nadie del equipo sin las llaves de Pako puede probar en local lo que va después del pago (captura, firma, emisión, recibo).

**Causa (comprobada):**
- Sin `OPENPAY_BASE_URL`, `OPENPAY_MERCHANT_ID` u `OPENPAY_PRIVATE_KEY`, la API usa `PasarelaFalsa` (`backend/src/Catastro.Api/Infra/Pasarela.cs:31`).
- `PasarelaFalsa.CrearCargo` deja SPEI y tienda en `in_progress` y la tarjeta en `charge_pending` (`Infra/Openpay.cs:300-307`). Solo se completan llamando `FijarEstado` o con `CompletarTarjetasAlCrear`, y eso solo lo hacen las pruebas (`PagosPruebas.cs:141`): no hay forma de activarlo desde el `.env`.
- `POST /tramites/{folio}/pagos/{id}/verificar` vuelve a consultar la misma pasarela, así que sigue `in_progress`.
- El webhook exige `OPENPAY_WEBHOOK_USER` y `OPENPAY_WEBHOOK_PASSWORD`, vacíos en `.env.example` (responde 401), y además también vuelve a consultar la pasarela.
- En la web, sin llaves públicas ni siquiera sale la opción de tarjeta (tarea 1).

**Cómo arreglarlo (propuesta):** una variable solo para local y test, por ejemplo `PASARELA_COMPLETAR=1`, que haga que `PasarelaFalsa` devuelva `completed` al crear cualquier cargo (lo que hoy hace `CompletarTarjetasAlCrear` solo con tarjeta). Así `verificar_pago` confirma por el camino normal: orden pagada, recibo y avance del trámite. Que solo cuente cuando ya se usa `PasarelaFalsa` (sin llaves), para que nunca toque Openpay de verdad, igual que `PERMITIR_DEMO` solo existe en local y test. Documentarla en `.env.example` y en AGENTS.md («Levantar en local»).

**Mientras tanto (2026-12-07, Miguel):** `make pagar FOLIO=CAT-…` (solo local y test) confirma el SPEI o la tienda que el ciudadano ya pidió, por la conciliación normal. Sirve para demos y para probar lo que va después del pago, pero no cierra esta tarea: la web y las e2e siguen sin poder pagar solas.

**Cómo comprobarlo.** Con `PASARELA_COMPLETAR=1` y sin llaves, el ciudadano paga una cédula con SPEI y el trámite pasa solo de «Por pagar» a «Por autorizar», con su recibo. Sin la variable, todo sigue igual que hoy.

---

## 8. Desglose del cobro con impuestos al pagar (punto 5 del profe)

- **Área:** 7, pagos y recibos (Jessica).
- **Encontrado:** 2026-12-06, revisando los puntos del profe.
- **Quién la toma:** —

**Qué hay.**
- La API ya manda `PagoTramite.conceptos` (`ConceptoPago`: `descripcion`, `monto`) y `monto`.
- La pantalla de pago (`apps/web/src/components/pagos/ResumenOrden.tsx`) pinta cada concepto y el **Total**.
- No hay subtotal, impuestos ni fundamento de cada cobro.
- La ERS (RF-PAG-01, RF-PAG-06) no dice qué impuestos aplican. La tabla `tarifa` solo guarda `concepto` y `monto`.

**Lo que falta decidir (con tu persona y, si cambia la ERS, con Pako):**
- **Qué impuestos o cargos se muestran.** Los derechos municipales por cédula o constancia normalmente no causan IVA, y entonces el desglose diría «IVA: no aplica (derecho municipal)». Si hay un adicional, se indica con su porcentaje y su fundamento.
- **Para el predial:** si el desglose va por bimestre (importe de cada uno) y si se separan recargos.

**Cómo arreglarlo (orden del repo):**
1. Anota la regla en la ERS (RF-PAG-01 y RF-PAG-06).
2. Si hay un impuesto o adicional que calcular: hazlo en `Catastro.Core` con `Dinero` (nunca `double`) y con pruebas, y agrégalo a los conceptos en el backend. El navegador nunca calcula montos.
3. Contrato: agrega a `PagoTramite` lo que haga falta (por ejemplo `subtotal` e `impuestos: ConceptoPago[]`), o deja que los impuestos lleguen como conceptos con una marca. Después, `make openapi`.
4. Web: en `ResumenOrden.tsx`, pon «Subtotal», cada impuesto y el «Total», sin brincos: las filas siempre están. Haz lo mismo en el recibo oficial (RF-PAG-06), que es tuyo.
5. e2e: `pago.spec.ts` con un fixture que traiga impuesto. Arregla antes la tarea 1, o no te correrá en local.

**Cómo comprobarlo.** Al pagar una cédula se ve qué se cobra, el subtotal, el impuesto (o «no aplica») y el total, igual que en el recibo.

---

## 6. La línea del tiempo del trámite no dice quién validó cada paso (puntos 2 y 4 del profe)

- **Área:** 5, trámites del ciudadano (Diony): la línea del tiempo y la ficha. La API y el contrato (área 6, Miguel) ya están.
- **Encontrado:** 2026-12-06, revisando los puntos del profe.
- **Quién la toma:** Diony, la web. Miguel ya hizo la API y el contrato (registro de cambios: «Quién hizo cada paso del trámite»).

**Qué ya da la API (`GET /api/v1/tramites/{folio}` y todo lo que devuelve `DetalleTramite`):**
- `eventos[].quien`: quién hizo cada paso.
  - Personal (GES, DIR): el nombre de la persona.
  - Ciudadano o persona moral: «Solicitante», «Gestor de casos», «Director» o «Sistema». Nunca nombres del personal (decisión de Miguel, 6 dic 2026).
  - Puede venir `null` o faltar en respuestas viejas: el esquema Zod lo tiene como `nullish`.
- `gestor` y `director`: nombres del Gestor del caso y del Director que firmó. Solo para el personal; para los demás, `null`.
- Quién tomó, soltó o recibió el caso por reparto no va en `eventos`: el personal lo ve en el panel «Historial del caso» (`HistorialCaso.tsx`, #142). La línea del tiempo solo necesita `eventos[].quien`.
- Prueba: `backend/tests/Catastro.Api.Tests/Integracion/ActoresTramitePruebas.cs`.

**Revisado el 2026-12-07 (Miguel):** sigue igual. `Historial.tsx` pinta estado, fecha y motivo, pero no `quien`, y `FichaTramite.tsx` no pinta `gestor` ni `director`. La API ya los manda.

**Lo que falta (web, Diony):**
1. En `apps/web/src/components/tramites/Historial.tsx`, un renglón «por <quien>» debajo de la fecha, siempre presente («—» si viene vacío), para que no brinque.
2. En la ficha del trámite del personal (`FichaTramite.tsx`), «Gestor: …» y «Autorizó: …», solo si vienen.
3. e2e: un fixture con `quien`, `gestor` y `director`, y `sinBrincos` al cargar.

**Cómo comprobarlo.** Con las cuentas demo, en un trámite emitido: `ges@` y `dir@` ven el nombre de quien hizo cada paso y los dos responsables; `ciu@` ve «Solicitante», «Gestor de casos», «Director» y «Sistema». Eso responde los puntos 2 y 4 del profe.

---

## 1. Las e2e de pago fallan en local sin llaves de Openpay (RF-PAG-01, RF-PAG-02)

- **Área:** pagos (Jessica). Toca `apps/web/playwright.config.ts`, que es de todos.
- **Encontrado:** 2026-12-06, por Evelyn, al correr el e2e completo para #121, #122 y #123.
- **Quién la toma:** —

**Síntoma.** En local fallan 4 pruebas, en escritorio y teléfono. En el CI pasan:

```
e2e/pago.spec.ts:79  RF-PAG-01 · cambiar de método no mueve nada
e2e/pago.spec.ts:96  RF-PAG-02 · los errores de la tarjeta no empujan nada
  Test timeout of 30000ms exceeded.
  waiting for locator('div.rounded-md.border').filter({ has: getByRole('radio', { name: /Tarjeta de crédito/ }) })
  waiting for getByLabel('Número de tarjeta')
```

**Causa (comprobada).** La opción «Tarjeta de crédito» solo se pinta si hay llaves públicas de Openpay:
- `apps/web/src/lib/openpay.ts:20` → `tarjetaDisponible = Boolean(VITE_OPENPAY_MERCHANT_ID && VITE_OPENPAY_PUBLIC_KEY)`.
- `vite.config.ts` las toma de `OPENPAY_MERCHANT_ID` y `OPENPAY_PUBLIC_KEY` del `.env` de la raíz.
- El CI pone unas falsas en `.github/workflows/ci.yml:93-94`: `mprueba0000000000000` y `pk_prueba00000000000000000000000`.
- En local, quien no tiene las llaves de sandbox de Pako (el `.env` sale de `.env.example` con esas dos vacías) no tiene la opción de tarjeta. Las pruebas la buscan hasta agotar el tiempo.

Las pruebas dependen del `.env` de cada quien, aunque `playwright.config.ts` dice que «no necesitan base ni Openpay».

**Cómo arreglarlo.** Que el servidor de Playwright arranque siempre con las mismas llaves falsas que el CI, sin leerlas del `.env`. En `apps/web/playwright.config.ts`:

```ts
webServer: {
  command: 'bun x vite --port 5174 --strictPort',
  url: 'http://localhost:5174',
  reuseExistingServer: !process.env.CI,
  // Las mismas llaves falsas que el CI: las e2e no dependen del .env de cada quien.
  env: { VITE_OPENPAY_MERCHANT_ID: 'mprueba0000000000000', VITE_OPENPAY_PUBLIC_KEY: 'pk_prueba00000000000000000000000' },
},
```

- `vite.config.ts` ya deja que `process.env` gane sobre el `.env` (`...process.env`), así que no hace falta tocarlo.
- Con eso, las dos líneas de `ci.yml` sobran, pero pueden quedarse.
- Ojo con `reuseExistingServer`: si ya hay un Vite en el 5174 levantado sin llaves, Playwright lo reutiliza y sigue fallando. Ciérralo antes de probar.

**Cómo comprobarlo.** Con un `.env` de la raíz sin llaves de Openpay y nada corriendo en el 5174:

```
cd apps/web && bun run test:e2e
```

Pasan las 4. El resto del e2e sigue igual (hoy: 98 pasan).

---

## 2. `bunx` no existe si bun se instaló con winget (Windows)

- **Área:** de todos: configuración de la web y documentación.
- **Encontrado:** 2026-12-06, por Evelyn.
- **Quién la toma:** —

**Síntoma.** En Windows, con bun instalado con `winget install Oven-sh.Bun`, `bun run test:e2e` no arranca porque Playwright no puede levantar su Vite: `bunx` no se reconoce como comando.

**Causa (comprobada).** Esa instalación trae `bun.exe` pero no el atajo `bunx`. Lo usan:
- `apps/web/playwright.config.ts`: `command: 'bunx vite --port 5174 --strictPort'`.
- `.github/workflows/ci.yml:86`: `bunx playwright install`. En el CI no falla, porque allá sí existe.

**Cómo arreglarlo.** Usar `bun x …` en lugar de `bunx …`. Es lo mismo y funciona en todas las instalaciones.
- En `playwright.config.ts` va junto con la tarea 1.
- En `ci.yml` es opcional.
- Si algún documento dice `bunx`, cámbialo también. Para encontrarlos: `git grep -n bunx`.

**Mientras tanto.** Levanta el servidor a mano antes de las pruebas; Playwright lo reutiliza:

```
cd apps/web && bun x vite --port 5174 --strictPort
```

**Cómo comprobarlo.** Con nada corriendo en el 5174, `bun run test:e2e` arranca solo en una PC con bun de winget.

---

## 3. Revisión de accesibilidad con axe en las demás pantallas (Fase 10)

- **Área:** cada quien, sus pantallas.
- **Encontrado:** 2026-12-06. Las de predios ya están cubiertas (#123).
- **Quién la toma:** una persona por área. Pon aquí tu nombre y tus pantallas.

**Qué falta.** La casilla del `PLAN.md` «Revisión de accesibilidad (axe en Playwright) y contraste en ambos temas» sigue abierta. Solo están cubiertas Mis predios y Recibos del predial (`apps/web/e2e/accesibilidad-predios.spec.ts`). Faltan, por lo menos:
- **Público:** portada (`/`), ingreso, registro, recuperar contraseña, verificar documento (`/verificar` y `/v/$uuid`), ayuda, privacidad, términos y accesibilidad.
- **Ciudadano:** Mis trámites, iniciar trámite y pago (la pantalla de pago necesita antes la tarea 1).
- **Personal:** bandejas del Gestor y del Director, cobros, emisión, estadísticas, visor municipal y editor de trazos.

**Cómo se hace (5 a 15 minutos por pantalla):**
1. Copia `apps/web/e2e/accesibilidad-predios.spec.ts` a `accesibilidad-<área>.spec.ts`. Ya trae:
   - `conTema(page, 'claro' | 'oscuro')`: pone el tema antes de cargar.
   - `revisar(page)`: corre axe con WCAG 2.1 A/AA y, si falla, imprime cada regla con su selector.
2. Cambia `simularApi` por lo que pide tu pantalla. Copia los `page.route` de su prueba e2e; sus fixtures ya pasan el Zod generado.
3. Abre la pantalla en el estado más completo (con datos, con un error visible si se puede) y espera a que cargue antes de `revisar`.
4. Corre `bun x playwright test e2e/accesibilidad-<área>.spec.ts`. Corrige y repite hasta que pase en los dos temas y en teléfono.

**Lo que ya se encontró y cómo se resolvió** (por si te sale lo mismo):

| Regla de axe | Qué era | Arreglo |
| --- | --- | --- |
| `label-content-name-mismatch` | Un `aria-label` distinto al texto visible (el logotipo del encabezado) | Quitar el `aria-label` y agregar el texto extra con `<span className="sr-only">` |
| `list` | Un `<div>` directo dentro de `<ul>` (el mapa del pie de página) | Que sea `<li>` |
| `scrollable-region-focusable` | Tabla que en el teléfono se desplaza de lado y no se alcanza con el teclado | `<Table contenedor={{ tabIndex: 0, role: 'region', 'aria-label': '…', className: 'rounded-md outline-none focus-visible:ring-[3px] focus-visible:ring-ring/50' }}>` (ejemplo en `TablaRecibos.tsx`) |

- **Encabezado y pie de página** ya pasan: si axe marca algo ahí, es nuevo.
- **El contraste de los dos temas** ya pasó en estas pantallas. Si marca contraste en la tuya, revisa que uses tokens de `theme.css` y no colores sueltos.
- **El lienzo del mapa** se excluye con `.exclude('.maplibregl-canvas')`: es una imagen y lo nombra su región.

**Cómo comprobarlo.** Tu prueba pasa en local y en el CI. Cuando todas las áreas tengan la suya, quien cierre la última marca la casilla del `PLAN.md`.

---

## 4. Pasar a producción la prescripción del predial y su refresco (Pako)

- **Área:** releases (solo Pako, ver `AGENTS.md` → «Producción»).
- **Encontrado:** 2026-12-06.
- **Quién la toma:** Pako.

**Qué hay en `develop` y no en `main`:**
- #121: la prescripción del predial a 5 años (RF-PAG-09, RF-40), con la migración **0048**.
- #122: el refresco del adeudo al empezar cada bimestre, con la migración **0049**.
- #123: la accesibilidad de predios.

**Al liberar:**
- La 0048 rehace `padron.mv_adeudo_predio` y las vistas `v_predio_ficha` y `v_mis_predios`. En la base local, con 184 mil predios, corrió sin errores.
- La 0049 agenda el primer `refrescar_adeudos` para el 1 de enero a las 00:05 (hora de Coatzacoalcos).

**Para el equipo:** quien baje `develop` corre `make migrar` (0048 y 0049) y `bun install` en `apps/web` (llegó `@axe-core/playwright`).
