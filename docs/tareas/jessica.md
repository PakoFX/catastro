# Tareas de Jessica

**Módulo:** pagos (RF-PAG, RF-COB): tarjeta, SPEI y tienda con Openpay (solo sandbox), conciliación, predial, desglose, cobros propuestos, recibos y verificador por QR.
- **Backend:** `Dominio/Pagos`, `Dominio/Recibos` y `Dominio/Verificador`.
- **Pantallas:** `_publico/recibos` y `personal/{conciliacion,webhooks}`. Lo visual es de Kat.

**Cómo se usa:** skill `catastro-tareas`.

**Revisión general:** se hizo el 2026-12-08, leyendo el código contra la ERS. Fue una lectura estática: confirma cada falla con una prueba antes de arreglarla.
- **Hechos:** RF-PAG-03, 04, 05, 06, 09 y 11, y RF-COB-01.
- **Parciales:** RF-PAG-01, 02, 07, 08 y 10.
- No se encontraron llamadas externas con la transacción abierta ni dinero en `double`.

---

## Abiertas

### JES-1. El webhook guarda el JSON completo de Openpay, con los datos de tarjeta si vienen

- [ ] **Prioridad:** alta · **Requisito:** RF-PAG-02
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `Infra/Postgres/Pagos.cs:23` hace `INSERT INTO pagos.webhook_evento (…, cuerpo)` con el cuerpo crudo que llega a `Dominio/Pagos/PagosModulo.cs:238` y `:270`. Comprobado.
- El adaptador de cargos descarta esos campos, pero aquí no se filtran.
- La muestra `tests/fixtures/openpay/cargo_tarjeta_completado.json` trae los datos de la tarjeta.

**Qué hacer.**
- Guardar solo los campos permitidos (id, tipo, estado, monto y `order_id`).
- Revisar los registros que ya existen y limpiarlos con una migración.

**Cómo comprobarlo.** Una prueba manda el fixture de tarjeta al webhook y la fila guardada no tiene `card` ni los dígitos de la tarjeta.

### JES-2. La conciliación no recupera cargos que no se registraron ni revisa devoluciones

- [ ] **Prioridad:** alta · **Requisito:** RF-PAG-07
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- El cargo se registra después de que responde Openpay (`Dominio/Pagos/Servicio.cs:88`).
- Si esa respuesta se pierde, el webhook cierra el evento como desconocido (`Servicio.cs:471` y `:486`).
- La corrida diaria solo vuelve a consultar los cargos abiertos que ya están en la base (`db/migrations/0017_conciliacion.sql:29`).

**Qué hacer.** Conciliar por intervalo contra la pasarela, cruzando por `order_id` y el id del cargo, e incluir las devoluciones.

**Cómo comprobarlo.** Simular una respuesta perdida y una devolución posterior: al final queda un solo recibo por pago y la devolución aparece en la bandeja.

### JES-3. El predial abre órdenes para predios exentos que luego no se pueden cobrar

- [ ] **Prioridad:** alta · **Requisito:** RF-PAG-08
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** Al abrir la orden (`Dominio/Predios/Predial.cs:101`) no se revisa la exención, pero el cobro sí la revisa y lo rechaza (`Dominio/Pagos/Servicio.cs:412`).

**Qué hacer.** Aplicar la exención antes de crear o reutilizar la orden.

**Cómo comprobarlo.** Un predio exento con saldo histórico no genera ni orden ni cargo.

### JES-4. Una tarifa en UMA deja el trámite sin forma de pagar

- [ ] **Prioridad:** media · **Requisito:** RF-PAG-01
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- Administración acepta tarifas en UMA (`Dominio/Administracion/Modelo.cs:383`) y la web muestra el recuadro (`components/pagos/seCobra.ts:7`).
- Core rechaza el total (`Catastro.Core/Pagos/Pagos.cs:199`).

**Qué hacer.** Hacer coincidir lo que se puede publicar con lo que se puede cobrar: convertir de UMA a MXN con el valor vigente, o no dejar publicar en UMA. El formulario de tarifas es de Miguel: avísale.

**Cómo comprobarlo.** Una prueba con una tarifa en UMA y otra en MXN: las dos se cobran, o la de UMA no se deja guardar.

### JES-5. El Gestor no puede emitir una orden con referencia para alguien sin cuenta

- [ ] **Prioridad:** alta · **Requisito:** RF-PAG-10
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- El PDF de la orden solo muestra una referencia que ya existe, y crear el cargo exige la sesión del solicitante (`Dominio/Pagos/Servicio.cs:346`, `PagosModulo.cs:326`).
- El enlace solo aparece en la página de pago del ciudadano (`components/pagos/PaginaPago.tsx:135`).

**Qué hacer.** Que desde la bandeja el Gestor genere el cargo SPEI o de tienda e imprima la orden con su referencia y vencimiento (ERS §14.2). La bandeja es de Miguel: acuérdense dónde va el botón.

**Cómo comprobarlo.** Recorrido completo con un solicitante sin cuenta: el Gestor imprime la orden y el pago simulado genera el recibo.

---

## Reportado por otros

### JES-6. En local, sin las llaves de sandbox, ningún pago se puede terminar

- [ ] **Prioridad:** media · antes tarea 10 de `pendientes.md`
- **Área:** 7, pagos y recibos (Jessica).
- **Encontrado:** 2026-12-06, por Miguel, al probar de punta a punta la cédula con las cuentas demo.
- **Quién la toma:** —

**Síntoma.** Con un `.env` salido de `.env.example` (sin `OPENPAY_*`), el ciudadano paga una cédula con SPEI, el cargo queda `in_progress` y el trámite se queda para siempre en «Por pagar». Nadie del equipo sin las llaves de Pako puede probar en local lo que va después del pago (captura, firma, emisión, recibo).

**Causa (comprobada):**
- Sin `OPENPAY_BASE_URL`, `OPENPAY_MERCHANT_ID` u `OPENPAY_PRIVATE_KEY`, la API usa `PasarelaFalsa` (`backend/src/Catastro.Api/Infra/Pasarela.cs:31`).
- `PasarelaFalsa.CrearCargo` deja SPEI y tienda en `in_progress` y la tarjeta en `charge_pending` (`Infra/Openpay.cs:300-307`). Solo se completan llamando `FijarEstado` o con `CompletarTarjetasAlCrear`, y eso solo lo hacen las pruebas (`PagosPruebas.cs:141`): no hay forma de activarlo desde el `.env`.
- `POST /tramites/{folio}/pagos/{id}/verificar` vuelve a consultar la misma pasarela, así que sigue `in_progress`.
- El webhook exige `OPENPAY_WEBHOOK_USER` y `OPENPAY_WEBHOOK_PASSWORD`, vacíos en `.env.example` (responde 401), y además también vuelve a consultar la pasarela.
- En la web, sin llaves públicas ni siquiera sale la opción de tarjeta (en las e2e ya no pasa: `playwright.config.ts` pone llaves de prueba).

**Cómo arreglarlo (propuesta):** una variable solo para local y test, por ejemplo `PASARELA_COMPLETAR=1`, que haga que `PasarelaFalsa` devuelva `completed` al crear cualquier cargo (lo que hoy hace `CompletarTarjetasAlCrear` solo con tarjeta). Así `verificar_pago` confirma por el camino normal: orden pagada, recibo y avance del trámite. Que solo cuente cuando ya se usa `PasarelaFalsa` (sin llaves), para que nunca toque Openpay de verdad, igual que `PERMITIR_DEMO` solo existe en local y test. Documentarla en `.env.example` y en AGENTS.md («Levantar en local»).

**Mientras tanto (2026-12-07, Miguel):** `make pagar FOLIO=CAT-…` (solo local y test) confirma el SPEI o la tienda que el ciudadano ya pidió, por la conciliación normal. Sirve para demos y para probar lo que va después del pago, pero no cierra esta tarea: la web y las e2e siguen sin poder pagar solas.

**Cómo comprobarlo.** Con `PASARELA_COMPLETAR=1` y sin llaves, el ciudadano paga una cédula con SPEI y el trámite pasa solo de «Por pagar» a «Por autorizar», con su recibo. Sin la variable, todo sigue igual que hoy.

### JES-7. Desglose del cobro con impuestos al pagar (punto 5 del profe)

- [ ] **Prioridad:** alta · antes tarea 8 de `pendientes.md`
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
5. e2e: `pago.spec.ts` con un fixture que traiga impuesto.

**Cómo comprobarlo.** Al pagar una cédula se ve qué se cobra, el subtotal, el impuesto (o «no aplica») y el total, igual que en el recibo.

---

## Hechas

- [x] **Las e2e de pago fallaban en local sin llaves de Openpay** (antes tarea 1 de `pendientes.md`). Resuelta: `apps/web/playwright.config.ts` arranca Vite con llaves públicas de prueba, así que la opción de tarjeta sale sin `.env`.
