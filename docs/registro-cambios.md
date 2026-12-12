# Registro de cambios

Un renglón por cada cambio que llega a `develop`, el más reciente arriba: fecha, qué cambió, por qué, el commit y cómo revertirlo. Las notas de cada versión publicada siguen en [versiones/](versiones/).

- **Fechas** en hora de Coatzacoalcos (UTC−6).
- **Commit:** el hash corto del **último** commit del cambio en `develop`.
  - Hasta #69 los PR se fusionaron con squash: un solo commit por cambio, que se revierte con `git revert <hash>`.
  - Desde #70 se fusionan con «Rebase and merge»: cada commit pequeño llega por separado y un cambio de varios commits se revierte con `git revert <primero>^..<último>`. Si se anota «N commits», el primero es el que está N−1 commits antes del último (`git log --oneline -N <último>`).
- **Revertir código no revierte datos.** Si un cambio escribió en la base (estados, filas en la cola), se dice aparte qué queda.
- Una entrada no puede llevar el hash de su propio commit, y GitHub los reescribe al fusionar: queda `pendiente` y se completa con el siguiente cambio.
- `develop` está protegida: cada cambio va en una rama corta con PR, espera los dos checks de CI en verde y se fusiona con `gh pr merge --rebase`. Cada commit compila y pasa las pruebas por sí solo.

---

## 2026-12-11 · El verificador público limita las consultas por IP (#644)

- **Qué cambió:** la API admite 60 consultas por IP por minuto, con una cuota compartida si falta la IP. Los rechazos devuelven 429 y quedan en consola. Los 404 admitidos conservan su auditoría. La web indica que conviene esperar antes de reintentar.
- **Despliegue:** Caddy tiene una IP fija en la red que comparte con la API. Si conviven varios despliegues o la subred coincide con otra, asigna a `CADDY_RED_IPV4` un prefijo distinto de tres octetos en el ambiente que corresponda.
- **Pruebas:** integración del verificador y de la auditoría en PostGIS, contrato OpenAPI y Playwright del verificador.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>` y volver a desplegar las imágenes de la API y la web. No hay migración.

## 2026-12-11 · Devolución manual de pagos SPEI y tienda al rechazar un trámite: cancela el recibo y conserva el historial para el ciudadano (#693)

- **Qué cambió:**
  - **Base (`0140_devolucion_manual.sql`):** agrega `pagos.registrar_devolucion_manual(p_pago, p_nota)` (`SECURITY DEFINER`) y ajusta `pagos.fn_pago_solo_sistema()` para permitir que el Director registre la devolución externa de un pago `bank_account` o `store` con devolución pedida y propuesta de otra persona, pasando el pago a `refunded`, cancelando su recibo oficial y documento emitido.
  - **API y correos (`Dominio/Pagos/*`, `Infra/Postgres/Pagos.cs`, `Correos.cs`, `docs/api/openapi.json`):** `ResolverDiscrepancia` registra la devolución manual y encola el aviso al ciudadano; el historial de pagos sigue visible en el trámite rechazado con estado de devolución.
  - **Web (`HistorialPago.tsx`, `mis-tramites/$folio.tsx`, `conciliacion.tsx`, modelos Zod):** muestra el historial del pago y estado de devolución en el expediente del ciudadano, y permite al Director registrar la devolución manual desde conciliación.
- **Por qué:** al rechazar un trámite ya pagado por SPEI o tienda (#693), el recibo oficial seguía vigente y el ciudadano dejaba de ver el rastro de su pago y devolución.
- **Pruebas:** `OrdenesPruebas`, `InfraCuentasPruebas` y e2e `cancelar-recibo.spec.ts` y `recuadro-pago.spec.ts`.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`. La función `pagos.registrar_devolucion_manual` de la 0140 queda sin uso si se revierte.

## 2026-12-11 · CI: el formato del backend solo revisa el espaciado y el despliegue compila las dos imágenes a la vez

- **Qué cambió:**
  - En el trabajo del backend, el paso «Formato» corre `dotnet format whitespace --verify-no-changes --folder` antes de compilar (~7 s, antes ~35 s). Los analizadores y el estilo ya los revisa la compilación (`EnforceCodeStyleInBuild` y `TreatWarningsAsErrors`), y `backend/.editorconfig` no sube ninguna regla a aviso: el `dotnet format` completo no encontraba nada más. `make fmt` y `make check` siguen con el completo.
  - En «Desplegar», las imágenes de la API y la web se compilan en dos máquinas a la vez (`matrix`) en vez de una tras otra. Mismas etiquetas y misma caché (`scope=api` y `scope=web`).
- **Por qué:** el formato tardaba ~35 s antes de poder empezar las pruebas, en el trabajo más largo del CI. Se probó correrlo en segundo plano, pero le quitaba CPU a las pruebas de integración (de 73 s a 123 s). Las imágenes tardaban ~45 s cada una, en fila. La caché de NuGet no se agregó: el restore tarda 2 s.
- **Pruebas:** el CI de este PR. «Desplegar» se comprueba en el siguiente release a `main`.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-11 · CI: solo corre lo que el cambio toca y Playwright sin apt-get

- **Qué cambió:**
  - El trabajo «¿Cambia código?» decide por separado si corre el backend (`backend/`, `db/`) y la web (`apps/web/`). `docs/api/` y cualquier otro archivo de código o configuración corren los dos; los documentos, ninguno. Aplica al PR y al push a `develop`, que se compara contra el push anterior (antes corría todo siempre).
  - Playwright instala el navegador sin `--with-deps`: la imagen `ubuntu-24.04` ya trae las bibliotecas de Chrome. Ese paso bajó de 18–46 s a 4–7 s por parte. Se probó con 6 partes en vez de 8, pero la más lenta tardó 226 s en pruebas: se quedan las 8.
- **Por qué:** GitHub da 20 máquinas a la vez para todo el repo y cada corrida usaba 12: con dos PR al mismo tiempo, uno esperaba más de 4 minutos en cola antes de empezar. Un PR solo de backend ahora usa 3 máquinas y uno solo de web, 11. El `apt-get` de `--with-deps` tardaba unos 30 s en cada parte; compilar el build en cada parte solo tarda unos 6 s, así que no vale la pena compartirlo.
- **Pruebas:** el CI de este PR (toca `.github/`, así que corre todo).
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-11 · Migraciones: la 0137 de «Accesos» pasa a ser la 0139 (número repetido)

- **Qué cambió:** `0137_intento_acceso_se_bloqueo.sql` se renombra a `0139_intento_acceso_se_bloqueo.sql`. El contenido no cambia.
- **Por qué:** dos PR tomaron el número 0137 casi a la vez (`0137_bitacora_con_rls`, que entró antes, y la de «Accesos»). La prueba `NingunNumeroDeMigracionSeRepite` dejó a `develop` en rojo, y en las bases donde ya estaba la de bitácora, la de «Accesos» nunca se aplicaba (al bloquear una cuenta, el intento `se_bloqueo` no cabía en el `CHECK`).
- **Qué hacer en local:** `make migrar`. Si tu base aplicó la de «Accesos» como 0137, el migrador va a decir que la 0137 cambió: `make borrar` y `make all` (borra tus datos locales). La 0139 es idempotente: borra y vuelve a crear el mismo `CHECK`.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** no se revierte: volvería a dejar dos 0137.

## 2026-12-11 · Catálogos: agregar un día inhábil avisa que quedó guardado

- **Qué cambió:** al agregar un día inhábil sale el aviso «Día inhábil agregado: <motivo>», como en las demás ediciones de catálogos. Antes el diálogo se cerraba sin decir nada.
- **Por qué:** en el recorrido de hoy con `adm@` no quedaba claro si el día se había guardado.
- **Pruebas:** e2e `dia-inhabil.spec.ts`.
- **Commit:** `c6caf70`.
- **Cómo revertirlo:** `git revert c6caf70`. Solo web.

## 2026-12-11 · Tarifas: un renglón por concepto, cambiar precio, historial y corregir el cambio programado (#860)

- **Qué cambió:**
  - **Pantalla «Tarifas»:** un renglón por concepto con el precio de hoy, desde cuándo rige y una nota del próximo cambio («Cambia a $330.00 el 10 ene 2027») o de cuándo deja de cobrarse. Antes salía un renglón por versión.
  - **Acciones del renglón:** «Cambiar precio» (pide solo el monto y la fecha; publica la versión nueva y cierra la anterior, como antes), «Ver historial» (solo consulta), «Corregir» y «Cancelar» el cambio programado, y «Retirar» con una casilla de confirmación. El botón de arriba ahora dice «Nuevo concepto».
  - **API:** `GET /tarifas/conceptos` (un renglón por concepto), `PUT /tarifas/{id}` (corrige monto y primer día de una versión que no ha empezado y mueve el fin de la anterior), filtro `concepto` en `GET /tarifas`, y `retirar` en `POST /tarifas/{id}/fin`: sin `retirar: true` responde 422, porque la versión sin fin es la última y el concepto se quedaría sin precio.
  - **Migración 0138:** el trigger de `catalogo.tarifa` deja cambiar el monto y el primer día solo si la versión todavía no empieza y no se mueve al pasado. La vigente y las anteriores siguen sin editarse; el cambio queda en la bitácora (`aud_tarifa`).
- **Por qué:** la lista se llenaba de versiones viejas, una versión programada no se podía corregir sin cancelarla y volverla a publicar, y «ponerle fin» podía dejar un trámite sin precio sin avisar (#860, de Eve).
- **Lo que no cambia:** los recibos y las órdenes siguen apuntando a su versión, con el precio de su fecha.
- **Pruebas:** unitarias `ReglasTarifaPruebas`; integración `AdministracionPruebas.Rf_Adm_01_TarifaProgramadaSeEditaEnSuLugar` (adelantar y atrasar, límites, 404, 409, trigger directo en la base, bitácora, permisos) y `Rf_Adm_01_TarifaFuturaSeCancelaYUnConceptoSeCierra` (ahora exige `retirar`); e2e `tarifas.spec.ts`; contrato.
- **Commit:** `a5b8e09` (2 commits).
- **Cómo revertirlo:** `git revert <primero>^..<último>` (`566cccc^..a5b8e09`) y una migración nueva que vuelva a poner `catalogo.fn_tarifa_historial()` como en la 0102. La 0138 no se edita. Las correcciones hechas a versiones programadas se quedan como están.

## 2026-12-11 · La captura de la cédula no acepta construcciones más grandes que el terreno

- **Qué cambió:** al guardar la captura, la planta de las construcciones (el área de cada una entre sus niveles, sumada) no puede pasar la superficie del terreno, con 1 % de margen por redondeo (`Catastro.Core/Tramites/PlantaConstruida.cs`). Si se pasa, la API responde 422 en `campos.construcciones` con las dos cifras («Las construcciones ocupan 99,999.00 m² de planta… y el terreno mide 49.93 m²…»), y la pantalla lo muestra como ya mostraba los demás errores de la captura.
- **Por qué:** en el recorrido de hoy, la captura aceptó 99,999 m² de construcción en un lote de 49.93 m² y el avalúo de construcción salió en $485 millones. De los 171,159 predios con construcciones de la base local, solo uno se pasa de su terreno, por 0.3 %.
- **Pruebas:** unitarias `PlantaConstruidaPruebas`; integración `CedulaG7Pruebas` (99,999 m² → 422 con el mensaje). En `OrdenesPruebas.Rf_Tra_11_CapturaDeLaCedula`, la segunda construcción pasa de 80.5 a 40.5 m² en dos niveles, porque la de antes no cabía en el lote de prueba de 64 m².
- **Commit:** `bd2bba7` (2 commits).
- **Cómo revertirlo:** `git revert b18b93b^..bd2bba7`. No toca datos.

## 2026-12-11 · La bitácora tiene RLS (#769)

- **Qué cambió:** migración 0137: `auditoria.bitacora` tiene RLS.
  - **Leer:** solo quien tiene `bitacora:leer:todos` en su rol, con `auditoria.fn_lee_bitacora()`.
  - **Registrar un evento de dominio:** solo a nombre de quien hace la petición, o del sistema.
  - **Lo que no cambia:** los disparadores de auditoría son del dueño de la tabla y no pasan por la RLS, así que la cadena de hashes sigue completa. UPDATE y DELETE siguen prohibidos.
- **Por qué:** la bitácora solo la protegían los filtros de la API; la ERS pide RLS en las tablas con datos de personas (#769). La prueba que la leía sin usuario ya la corrigió Eve en #817.
- **Pruebas:** `AdministracionPruebas.Rf_Adm_02_BitacoraConRls` (el ADM la lee, el Gestor no, y nadie inserta a nombre de otro) y la verificación íntegra de la bitácora.
- **Commit:** `7392dca`.
- **Cómo revertirlo:** `git revert <primero>^..<último>` (2 commits) y una migración nueva con `ALTER TABLE auditoria.bitacora DISABLE ROW LEVEL SECURITY`. La 0137 no se edita.

## 2026-12-11 · El ingreso dice cuántos intentos quedan y, bloqueada la cuenta, cuenta los minutos en el botón

- **Qué cambió:**
  - Al fallar la contraseña, junto al botón sale «Te quedan N intentos antes de que la cuenta se bloquee 15 minutos» (4, 3, 2 y «Te queda 1 intento»). Antes salía siempre el mismo texto fijo, «Tras 5 intentos fallidos…».
  - Al quinto fallo, un aviso dice que ya no se puede intentar y a qué hora sí. El botón se desactiva con un candado y la cuenta regresiva («Bloqueada · 14:19»); al acabarse vuelve a «Iniciar sesión» con los 5 intentos. Recargar no lo quita y otro correo sí puede intentar.
  - La API responde igual a una contraseña mal escrita, a una cuenta que no existe y a una bloqueada (RF-CTA-10), así que no dice cuántos intentos quedan. La pantalla lleva la cuenta en el navegador (`lib/intentos-ingreso.ts`, en `localStorage`) con la misma regla del servidor: 5 fallos seguidos bloquean 15 minutos y luego vuelve a contar desde cero. Pasa igual exista la cuenta o no, y guarda solo una huella del correo, CURP o RFC, no el texto. El bloqueo de verdad lo sigue haciendo el servidor.
- **Por qué:** comentario de revisión: al poner una contraseña incorrecta seguía marcando el mismo número de intentos y no decía que la cuenta ya estaba bloqueada.
- **Pruebas:** unitarias `intentos-ingreso.test.ts` (los intentos bajan, al quinto se bloquea 15 minutos, cada cuenta aparte, no guarda el correo y la cuenta regresiva); e2e `intentos-ingreso.spec.ts` (con reloj simulado: los cuatro avisos, el bloqueo con «Bloqueada · 15:00» → «13:55», recargar, otra cuenta y el fin del bloqueo).
- **Commit:** `de380c1`.
- **Cómo revertirlo:** `git revert <hash>`. Solo web; lo guardado en `localStorage` (`catastro.intentos-ingreso`) se ignora.

## 2026-12-11 · «Accesos» muestra el intento con el que se bloqueó la cuenta (RF-CTA-06)

- **Qué cambió:** el intento fallido que completa los 5 fallos seguidos queda en `seguridad.intento_acceso` con el motivo nuevo `se_bloqueo` (migración 0137), con su IP y navegador. En Administrador → Bitácora → «Accesos» y en la ficha de la cuenta sale como «Se bloqueó la cuenta». Cuenta igual si el bloqueo lo provocó una contraseña o un código del segundo factor (TOTP o e.firma); los demás códigos equivocados siguen sin anotarse en «Accesos».
- **Por qué:** el bloqueo solo se veía como un cambio de `bloqueado_hasta` en el JSON de «Cambios en datos»; en «Accesos» el quinto fallo era una «Contraseña incorrecta» más, y un bloqueo por códigos del segundo factor no aparecía.
- **Pruebas:** integración `AccesosPruebas` (el quinto fallo es `se_bloqueo`) y `CuentasPruebas` (cinco códigos TOTP malos dejan un solo `se_bloqueo`); e2e `accesos.spec.ts`.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`. La migración 0137 solo amplía el `CHECK`; si ya hay filas `se_bloqueo`, hay que cambiarlas a `contrasena` antes de volver al `CHECK` anterior.

## 2026-12-11 · Versión 1.1.1 a producción

- **Qué cambió:**
  - Se libera la 1.1.1 (`release/1.1.1` → `main`) con lo que entró a `develop` después de la 1.1.0: #837, #812, #811, #704, #815, #817, #766 y las entre calles del alta. Migraciones de la `0131` a la `0136`.
  - Notas en [versiones/v1.1.1.md](versiones/v1.1.1.md).
  - La versión sube en los `.csproj`, `package.json`, `openapi.json` y el cliente generado.
- **Por qué:** Pako pidió subir todo a producción.
- **Commit:** `d075845`.
- **Cómo revertirlo:** volver a desplegar el SHA de la 1.1.0. Si no arranca sobre el esquema nuevo, restaurar el respaldo que `make desplegar` saca antes de migrar.

---

## 2026-12-11 · `pagos.recibo_oficial` protegido con RLS por rol y lista blanca de columnas (#811)

- **Qué cambió:**
  - **Base (`0136_rls_recibo_oficial.sql`):** activa `ENABLE ROW LEVEL SECURITY` en `pagos.recibo_oficial` con políticas por operación: lectura para `GES`/`DIR`/`ADM` (todos), `CIU`/`MOR` (solo recibos de sus trámites vía RLS de `pagos.pago`) y sistema (`app.sistema = 'si'`), sin acceso sin sesión; `INSERT` solo para sistema; `UPDATE` para sistema, `DIR` y `GES` (solo recibos vigentes); `DELETE` bloqueado para todos. Agrega el trigger `BEFORE UPDATE` `pagos.fn_recibo_campos_permitidos()` con lista blanca sobre `to_jsonb` (`GES` solo puede modificar `cancelacion_motivo`, `cancelacion_pedida_por`, `cancelacion_pedida_en`; `DIR` solo cancelación, rechazo de solicitud y `observaciones`; cualquier otro cambio lanza `P0020`). Los disparadores y funciones `SECURITY DEFINER` quedan fuera de la RLS.
  - **Worker (`Dominio/Pagos/AvisoRecibo.cs`):** `ManejadorAvisarReciboCancelado` pasa a usar `PgSistema` (`Contexto.Sistema()`) en lugar de `NpgsqlDataSource` directo, para ejecutar su consulta dentro del contexto de sistema sujeto a RLS.
- **Por qué:** auditoría de permisos (ERS §11, RF-PAG-06, #811): `pagos.recibo_oficial` carecía de RLS y dependía solo de los filtros de la API.
- **Pruebas:** `PagosPruebas.Rls_ReciboOficial` contra `DATABASE_URL` (`catastro_app`) con `set_config(..., true)` por transacción (verifica `SELECT`, `INSERT`, `UPDATE` con lista blanca `P0020`, `DELETE` e intentos de evasión con `app.sistema = 'si'`) y regresión completa de `PagosPruebas` (32/32 contra PostGIS).
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`. La política y el trigger de la migración `0136` se pueden revertir con `DROP TRIGGER`/`DROP POLICY`/`DISABLE ROW LEVEL SECURITY`.

## 2026-12-11 · Aprobar un documento y pedir uno ya tienen vuelta (#766)

- **Qué cambió:**
  - **Rechazar lo aprobado:** un documento aprobado (a mano o por el sistema) se puede rechazar con su motivo mientras el trámite siga «en revisión» (`Documentos.Aplicar` acepta `Rechazar` desde `aprobado_*`). No se puede si los cobros están con el Director. Al terminar de revisar, el trámite pasa a observaciones como con cualquier rechazo.
  - **Retirar lo pedido:** `DELETE /api/v1/tramites/{folio}/documentos-solicitados/{clave}` (`retirar_documento`) borra la petición del Gestor mientras el solicitante no haya subido nada de ese tipo desde que se pidió (409 si ya lo subió). Si el trámite quedó en observaciones por esa petición y no queda otra cosa que corregir, vuelve a «en revisión» con el evento nuevo `RetirarPeticion`. La migración 0135 da el permiso de borrar y la política `solicitado_retirar` (solo el Gestor, solo sin entrega). `CasoTramite` trae `retirables`.
  - **Web:** «Aprobar» abre una confirmación; lo aprobado muestra «Rechazar» mientras el trámite está en revisión; el caso tiene «Retirar documento pedido».
- **Por qué:** aprobar era un clic sin confirmar y sin regreso, y un documento pedido por error dejaba al solicitante obligado a subir algo o al trámite vencido.
- **Pruebas:** `DocumentosPruebas.LoAprobadoSeRechazaConMotivo`, `DocumentosPruebas.RetirarLaPeticionRegresaARevision`, `TramitesPruebas.Doc_766_LoAprobadoSeRechazaMientrasSigaEnRevision` y `TramitesPruebas.Doc_766_LoPedidoPorErrorSeRetiraYVuelveARevision`.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert` del commit. La migración 0135 se deshace con otra que quite la política `solicitado_retirar` y el `GRANT DELETE`; las peticiones ya retiradas no regresan.

## 2026-12-11 · En el alta, las «entre calles» ya no ofrecen la calle que ya se eligió

- **Qué cambió:** en «Dar de alta un predio» (`components/predios/DialogoAlta.tsx`), «Entre la calle» y «Y la calle» ya no listan la calle del predio ni la que se eligió en la otra. Si después se elige como calle del predio una que ya estaba como «entre calle», esa vuelve a «Sin especificar». La regla «Elige calles distintas» se queda como respaldo.
- **Por qué:** las tres listas ofrecían las mismas calles. Se podía elegir la misma tres veces y el error salía hasta enviar, siempre en «Y la calle», aunque la que se repetía fuera la otra.
- **Pruebas:** e2e `mis-predios-mapa.spec.ts` (RF-MOV-01): las «entre calles» no ofrecen las ya elegidas, y cambiar la calle del predio quita la «entre calle» repetida.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-11 · Cancelar el recibo de una cédula también cancela la cédula (#704)

- **Qué cambió:** al autorizar la cancelación de un recibo oficial (`CancelarReciboOficial`, `Infra/Postgres/Pagos.cs`), en la misma transacción se cancela, además del PDF del recibo, la cédula o constancia vigente del trámite que se pagó con él, con el mismo motivo. El verificador público y el QR la muestran «cancelado». El trámite y el pago no cambian.
- **Por qué:** lo encontró Pako en la segunda revisión de QA (#704, RF-PAG-11): el recibo quedaba cancelado, pero la cédula seguía «vigente» en el verificador. La ERS dice que cancelar el recibo cancela el documento ligado.
- **Pruebas:** `PagosPruebas.Rf_Pag_11_CancelarElReciboCancelaLaCedulaQueSePagoConEl`: la cédula pagada con ese recibo sale «cancelado» y la de otro trámite sigue «vigente».
- **Commit:** `0af4d99`.
- **Cómo revertirlo:** `git revert <hash>`. Las cédulas que ya se cancelaron se quedan canceladas.

## 2026-12-11 · La base cuida quién ve la CURP, el RFC y el nombre de cada persona (#812)

- **Qué cambió:** la migración 0134 activa RLS en `padron.persona`.
  - **Ver:** el ciudadano y la persona moral, sus datos y los de quienes aparecen en sus predios y trámites (dueño, titular, quien vende, quien se opuso, el Gestor que lo lleva); el personal (GES, DIR, ADM), todos; el worker, todos. Sin sesión, nada.
  - **Cambiar:** el Administrador y el sistema. El registro, la prueba de identidad y los movimientos escriben por funciones de la base.
  - Entrar y registrarse buscan la CURP o el RFC con `padron.buscar_persona`, que solo regresa ids; las personas provisionales se crean con `padron.crear_persona_provisional`.
- **Por qué:** solo la protegían los filtros de la API; si a una consulta le faltaba uno, la base no la detenía.
- **Ojo:** una prueba que lea `padron.persona` con `api.Fuente` sin usuario ve 0 filas; se lee como dueña de la base.
- **Pruebas:** `CuentasPruebas.Rls_Personas`.
- **Commit:** `pendiente`
- **Cómo revertirlo:** una migración nueva con `ALTER TABLE padron.persona DISABLE ROW LEVEL SECURITY`.

## 2026-12-11 · Roles: la pantalla ya no ofrece permisos que la API rechaza (#815, #817)

- **Qué cambió:**
  - `GET /permisos` y `GET /roles` dicen, por permiso, qué bases no lo reciben (`no_lo_reciben`). La pantalla de permisos filtra con eso y ya no lleva su propia lista, que se había quedado atrás.
  - Un rol del personal (base GES, DIR o ADM) ya no recibe permisos `…:propios` ni `…:instrumento`, como pagar en línea. La migración 0131 lo prohíbe en la base y borra los que hubiera.
  - El texto de `/personal/roles` dice lo que el Administrador sí ve desde ADR-0011.
  - La prueba de la ráfaga de contraseñas lee la bitácora como dueña de la base, para cuando la bitácora tenga RLS (#817).
- **Por qué:** se marcaba una casilla y al guardar salía «Separación de funciones».
- **Pruebas:** `AdministracionPruebas` (unitarias e integración: la API y la base prohíben lo mismo, permiso por permiso) y e2e en `permisos-ui.spec.ts`.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>` y una migración que devuelva `seguridad.fn_permiso_prohibido` a la de la 0086.

## 2026-12-11 · El ciudadano elimina su cuenta y puede registrarse otra vez con los mismos datos (#837)

- **Qué cambió:**
  - **Base (0133):** `seguridad.usuario.eliminada_en`; `persona_id` ya solo es único entre las cuentas no eliminadas. `seguridad.eliminar_cuenta()` (SECURITY DEFINER, solo su dueño con rol CIU o MOR) la pasa a `baja`, cambia su correo por `eliminada-<id>@cuentas.invalid`, borra contraseña y TOTP y anula sus enlaces; si tiene trámites abiertos, responde cuáles. `probar_identidad` une la cuenta nueva a la persona del padrón aunque la eliminada la tuviera, y `v_usuario_admin` lleva `eliminada_en`.
  - **API:** `POST /cuentas/actual/eliminacion` con la contraseña (y segundo factor reciente si tiene TOTP): revoca sus sesiones, borra la cookie, deja el evento `ELIMINAR_CUENTA` en la bitácora y le manda un correo. Las búsquedas por CURP, RFC, celular e identificador ya no ven las cuentas eliminadas.
  - **Administración:** el detalle del usuario trae `eliminada_en`; reactivar una cuenta eliminada responde 409.
  - **Web:** panel «Eliminar mi cuenta» al final de «Mi identidad», con diálogo de contraseña; en Administración → Usuarios, la ficha dice «Su dueño eliminó esta cuenta» y no ofrece «Reactivar».
  - **ERS:** RF-CTA-14 nuevo; RF-CTA-13 dice que la CURP probada vuelve a abrir cuenta si su dueño eliminó la anterior.
- **Módulo de César (Cuentas):** `Dominio/Cuentas/{CuentasModulo,Servicio,Modelo}.cs`, `Infra/Postgres/Cuentas.cs`, `IRepoCuentas`, `Correos.cs`, `_publico/identidad.tsx` y `seguridad.probar_identidad`. Lo tomó Miguel porque César estaba con otros flujos (pedido de Pako).
- **Por qué:** Evelyn pidió que una persona pueda eliminar su cuenta y crear otra con los mismos datos; la baja del Administrador es reversible y no libera la CURP ni el correo (#837).
- **Pruebas:** `EliminarCuentaPruebas` (trámite abierto → 409; contraseña errónea → 422 y cuenta el intento; elimina, cierra sesión, ya no entra, llega el correo y la bitácora; el Administrador la ve eliminada y no la reactiva; se registra otra vez con el mismo correo, CURP y celular y, al probar su identidad, queda con la misma persona; con TOTP pide segundo factor; el personal no se elimina), `AdministracionPruebas.Reactivacion` y e2e `eliminar-cuenta.spec.ts`.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <primero>^..<último>` (3 commits). La migración 0133 no se revierte sola: las cuentas ya eliminadas siguen en `baja` con el correo cambiado.

---

## 2026-12-11 · Versión 1.1.0 a producción, con las colonias del INE

- **Qué cambió:**
  - Se libera la 1.1.0 (`release/1.1.0` → `main`) con todo lo que entró a `develop` desde la 1.0.0: 116 commits y las migraciones `0097` a `0130`.
  - Notas en [versiones/v1.1.0.md](versiones/v1.1.0.md).
  - La versión sube en los `.csproj`, `package.json`, `openapi.json` y el cliente generado.
  - Nuevo `db/scripts/reasignar_colonias.sql`: cambia, en una base con datos, las colonias por las de `db/colonias/colonias.geojson` en tres pasos (los predios por lotes de 2 000, para que la bitácora no se vuelva cuadrática). Cada predio toma la colonia de su manzana y cada tramo la más cercana, igual que `make datos`, y después se borran las anteriores.
- **Por qué:** Pako pidió subir todo a producción, con las colonias nuevas. `make datos` no regenera una base que ya tiene datos.
- **Pruebas:** las 30 migraciones y el script se ensayaron sobre una copia de la base de producción del 11 de diciembre.
- **Commit:** `9444a8a`.
- **Cómo revertirlo:** volver a desplegar el SHA de la 1.0.0. Las colonias anteriores, y el esquema si hiciera falta, vuelven con el respaldo `/root/respaldos/catastro-antes-1.1.0-20261211-0959.dump` de la VPS.

---

## 2026-12-11 · El Director ve todos sus cobros por autorizar, no solo los de 8 casos recientes (#826)

- **Qué cambió:**
  - **Inicio del Director:** «Cobros por autorizar» sale de una sola consulta, `GET /tramites?caso=cobros&abiertos=true`: lista los primeros 5 y enlaza a «Ver los N cobros por autorizar» con el `total`. Antes consultaba `GET /tramites/{folio}/cobros` de solo 8 casos recientes: un cobro más viejo no aparecía y la pantalla decía «Se verificaron hasta 8 casos recientes».
  - **Bandeja:** pestaña «Cobros por autorizar» (`caso=cobros`) para quien tiene `cobro:autorizar:todos`; `caso` acepta `cobros` en la URL.
- **Usa:** el filtro `caso=cobros` de `GET /tramites` que agregó Miguel en #705 (`8c91247`).
- **Por qué:** RF-COB-01; viene de #705 (#826).
- **Pruebas:** e2e `inicio-personal.spec.ts` (con 12 cobros simulados, el tablero dice 12, ya no consulta caso por caso y la pestaña los lista todos) y `administrador-bandeja.spec.ts` (la pestaña la ve el Director, no el Gestor).
- **Commit:** `c40389c`.

## 2026-12-11 · La Bandeja filtra todos los trámites con cobros por autorizar (#705)

- **Qué cambió:** `GET /tramites` acepta `caso=cobros`: devuelve los trámites con una orden de pago «por autorizar», todos y paginados, con su `total`.
- **Por qué:** el tablero del Director solo revisaba los cobros de los 8 casos más recientes; un cobro propuesto más viejo nunca le aparecía (RF-COB-01).
- **Falta (Kat, #826):** que el tablero y las pestañas de la Bandeja usen el filtro.
- **Pruebas:** `RepartoCasosPruebas.Rf_Cob_01_LaBandejaFiltraTodosLosCobrosPorAutorizar`: 12 cobros propuestos → aparecen los 12, y el que ya se autorizó no.
- **Commit:** `c6de1ff`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-11 · El Gestor rechaza con motivo un trámite en «observaciones» o «por pagar» (#764)

- **Qué cambió:**
  - **Máquina de estados:** el rechazo con motivo del Gestor (RF-CAS-04) también vale desde «observaciones» y «por pagar». Ya pagado, sigue siendo cosa del Director.
  - **API:** al rechazar desde «por pagar», la orden de pago pendiente expira en la misma transacción (`ExpirarOrdenes`): la CLABE SPEI o la referencia de tienda deja de cobrarse.
  - **Cancelación del solicitante (DIO-12):** sigue sin poder cancelar en esos estados, pero `cancelacion.motivo` ahora dice por qué y que acuda a la ventanilla. Ya pagado, dice que está en proceso.
  - **Web:** el botón «Rechazar trámite» del caso aparece en esos estados; desde «por pagar» avisa que la referencia se cancela.
- **Por qué:** la ERS §8.1 dice que, pasado el plazo de cancelación, «lo resuelve el Gestor con un rechazo con motivo». En esos dos estados nadie podía cerrar el trámite, y bloqueaba pedir otro del mismo tipo para el predio hasta que venciera.
- **Pruebas:** `TramitesPruebas.SoloLasTransicionesDeLaErs`, `CancelacionPruebas.Dio_12_EnLosDemasEstadosNuncaYDiceQueHacer` (Core), `RepartoCasosPruebas.Rf_Cas_04_ElGestorRechazaDesdeObservacionesYPorPagar` (integración) y e2e `caso-rechazo-764.spec.ts`.
- **Commit:** `2488c86` (4 commits).
- **Cómo revertirlo:** `git revert <primero>^..<último>`. Los trámites ya rechazados y las órdenes ya expiradas se quedan así.

## 2026-12-11 · El Administrador encuentra «Órdenes de trabajo» en el menú (#816)

- **Qué cambió:** el menú del personal tiene la entrada «Órdenes de trabajo» (`/personal/ordenes`, icono de portapapeles) para quien tenga cualquiera de `PERMISOS_LISTA_ORDENES`, los mismos con que la ruta deja entrar. Se omite si otra entrada ya lleva ahí: el Gestor sigue viendo solo «Editor cartográfico» y el Director solo «Autorización de trazos». En `MenuPersonal`, `permiso` acepta una lista (cualquiera de ellos) y la entrada `respaldo` cede ante otra de la misma ruta.
- **Por qué:** el Administrador podía leer las órdenes (la API le da 200), pero el menú no se lo ofrecía. Punto 2 de la auditoría de Pako (#769 → #816).
- **Pruebas:** e2e `permisos-ui.spec.ts`: el menú del ADM incluye «Órdenes de trabajo» y los de GES y DIR quedan igual; el ADM entra desde el menú, la entrada queda marcada y la lista no le ofrece «Cambiar clasificación» ni el alta de bien municipal.
- **Commit:** `f8481931`.
- **Cómo revertirlo:** `git revert <hash>`. Solo web.

## 2026-12-11 · Avisos del trámite: «ya puedes descargar» sale con el archivo, textos exactos y sin cuentas de baja (#770)

- **Qué cambió:**
  - El aviso de «emitido» de la cédula y la constancia ya no se encola al firmar: lo encola el worker en cuanto guarda el documento, en la misma transacción. El del predial pagado, igual: sale con su recibo.
  - Al guardarse el recibo oficial de cualquier otro trámite se avisa «Recibimos tu pago» (antes, pagar una cédula no mandaba ningún correo).
  - «Tu trámite tiene observaciones» ya no dice que Ventanilla revisó la solicitud (también llega cuando vence un documento) y «Tu orden de pago está lista» ya no dice que Ventanilla aprobó el expediente (en el alta autoriza el Director).
  - Los avisos del trámite, del recibo cancelado y los de casos (`CorreoSolicitante`) ya no van a cuentas dadas de baja o bloqueadas, como los de oposición y vínculo.
- **Por qué:** el correo podía llegar antes que el PDF (y si el PDF fallaba y se reintentaba, el aviso ya había salido), y los textos culpaban a Ventanilla de cambios que no hizo.
- **Pruebas:** `PagosPruebas.Pak_770_ElPagoSeAvisaCuandoElReciboYaExiste`, `Pak_770_ElPredialPagadoSeAvisaConSuRecibo` y `EmisionPruebas.Rf_Tra_05_CedulaYConstanciaFirmadasPorElDirector`.
- **Commit:** `3c12f21`.
- **Cómo revertirlo:** `git revert <hash>`. Los avisos que ya estén en la cola se mandan igual.

## 2026-12-11 · La base cuida quién ve y quién cambia a los dueños de los predios (#813)

- **Qué cambió:** la migración 0130 activa RLS en `padron.propietario_predio`.
  - **Ver:** el ciudadano y la persona moral, sus predios y los que tienen autorizados, vinculados o de su instrumento; el personal (GES, DIR, ADM), todos; el worker, todos para emitir recibos. Sin sesión, nada.
  - **Cambiar:** solo el Director, que es quien autoriza los movimientos. Nadie borra.
- **Por qué:** solo la protegían los filtros de la API; si a una consulta le faltaba uno, la base no la detenía.
- **Pruebas:** `PrediosPruebas.Rls_DuenosDePredios`.
- **Commit:** `d8de76fe`
- **Cómo revertirlo:** una migración nueva con `ALTER TABLE padron.propietario_predio DISABLE ROW LEVEL SECURITY`.

## 2026-12-11 · Un trámite cancelado por perder el acceso al predio expira su orden de pago (#762)

- **Qué cambió:**
  - **API:** cuando un trámite «por pagar» se cancela porque quien lo pidió ya no ve el predio (`ExigirAccesoAlPredio`, #634), su orden de pago expira en la misma transacción (`ExpirarOrdenes`), como en las demás cancelaciones. `ExpirarOrdenes` pasa a la interfaz `IRepoTramites`.
  - **Web:** la pantalla de pago de un trámite cancelado, rechazado o vencido dice «Este trámite está «cancelado»: ya no hay nada que pagar.» en lugar de «primero se revisan tus documentos».
- **Por qué:** la CLABE SPEI o la referencia de tienda seguían vivas; si la persona pagaba, Openpay cobraba, la orden se quedaba «pendiente» y había que devolver el dinero a mano.
- **Pruebas:** `TramitesPruebas.Tramite_762_SinAccesoAlPredioExpiraLaOrden` (integración) y `e2e/errores-y-envios.spec.ts` («#762 · un trámite cancelado no dice que falta revisar los documentos»).
- **Commit:** `930ceb4a`.
- **Cómo revertirlo:** `git revert <hash>`. Las órdenes que ya expiraron se quedan expiradas.

## 2026-12-11 · Administración: catálogos piden permiso antes que datos, «Cerrar sesiones», «Actualizar» que se nota y la ERS al día con ADR-0011 (#769)

- **Qué cambió:**
  - Catálogos: `POST`/`PUT`/`DELETE` de días inhábiles, tipos de documento y requisitos revisan el permiso antes de validar el cuerpo. Quien no administra recibe 403, no 422.
  - Ficha del usuario: ya no dice «Celular verificado», que siempre decía «No» (el celular no se verifica desde RF-CTA-11). El dato sigue en la API.
  - «Cerrar sesiones» en la ficha del usuario (`DELETE /usuarios/{id}/sesiones`, con segundo factor reciente): saca a la persona de todos lados sin bloquearla y queda en la bitácora como `CERRAR_SESIONES`. Nadie cierra las suyas por aquí (409).
  - Trabajos en cola: «Actualizar» se deshabilita mientras consulta, dice «Actualizando…» y luego «Actualizado a las hh:mm:ss».
  - ERS §14.1: el Administrador ve el expediente completo, con la INE y sus consultas, solo para leer (ADR-0011 manda).
  - La prueba de catálogos ya se puede correr dos veces sobre la misma base (el nombre del tipo de documento es único).
- **Por qué:** auditoría de permisos de Pako (#769).
- **Lo que no entra aquí:** la lista de permisos que la web no ofrece y los permisos de ciudadano en roles del personal son de César (roles y permisos): #815. El menú «Órdenes de trabajo» del Administrador es de Kat: #816. La RLS de la bitácora espera a que César ajuste una prueba suya: #817.
- **Pruebas:** `AdministracionPruebas.Rf_Adm_01_CatalogosEditables` (403 antes que 422), `Rf_Adm_01_CerrarSesionesSinBloquear` y la lista de 403 del ciudadano; e2e `usuario-baja.spec.ts` y `trabajos-actualizar.spec.ts`.
- **Commit:** `724abaa5` (6 commits; el registro llegó aparte en `da1ba5d8`)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. No escribe datos.

## 2026-12-11 · El Administrador genera la llave de firma de un Director nuevo (#703)

- **Qué cambió:**
  - En la ficha de un Director en Usuarios, el Administrador ve si tiene llave de firma y la genera con un botón (`POST /usuarios/{id}/llave-firma`, con segundo factor reciente). Queda en la bitácora y vale 2 años.
  - `GET /sesiones/actual` trae `tiene_llave_firma`: sin llave, «Firmar y emitir» sale deshabilitado y explica qué hacer. Devolver el trámite sigue disponible.
- **Por qué:** un Director dado de alta desde la app no podía firmar (409) y la llave solo se creaba con `make llave` en el servidor.
- **Ojo en producción:** la llave privada va en un archivo del servidor, nunca en la base. Ahí la carpeta de secretos se monta de **solo lectura**, así que el botón responde «El servidor no puede guardar llaves de firma» hasta que Pako le dé una carpeta con escritura (`FIRMA_LLAVES_DIR`).
- **Pruebas:** `EmisionPruebas.Rf_43_ElAdministradorGeneraLaLlaveDelDirector` y `Rf_43_SinCarpetaDeLlavesNoSeGenera`; e2e en `emision.spec.ts` y `usuario-baja.spec.ts`.
- **Commit:** `b0596f46`
- **Cómo revertirlo:** `git revert <hash>`. Las llaves ya generadas siguen sirviendo.

## 2026-12-11 · Identidades por validar: la tarjeta dice qué Gestor decidió la última vez y cuándo (#721)

- **Qué cambió:** `GET /identidades` y `GET /identidades/{id}` traen `decidio` (nombre del Gestor) y `decidida_en`. La tarjeta de `/personal/identidades` lo muestra: «Pidió corrección Demo GES · 10 dic 2026».
- **Por qué:** faltaba para el #685; la API no lo mandaba.
- **Detalle:** si la identidad se probó por otro camino (un trámite o el folio de un recibo), no se muestra la última decisión del Gestor, porque ya no es la que cuenta.
- **Pruebas:** `CuentasPruebas.Rf_Cta_13_DosGestoresNoDecidenEncimaUnoDelOtro` y e2e `identidad-reabrir.spec.ts`.
- **Commit:** `5883f80d`

## 2026-12-11 · Registro e inicio de sesión: límites de avisos e intentos y salidas para quien no podía entrar (#621, #622, #623, #680, #767, #779)

- **Qué cambió:**
  - **CURP repetida (#621):** las cuentas dadas de baja ya no estorban al entrar o recuperar con CURP o RFC. Si dos cuentas en uso declaran la misma, cada quien entra con su correo, y `/ingreso` lo sugiere siempre, exista o no la cuenta.
  - **Correo sin confirmar (#622):** restablecer la contraseña también confirma el correo, y `/ingreso` ofrece reenviar el enlace.
  - **Datos del registro (#623):** nombres de hasta 100 caracteres y razón social de hasta 200, sin caracteres ocultos ni renglones; el celular no empieza con 0 y la contraseña no es un solo carácter repetido. Igual en la API y en la web.
  - **Cuenta de baja (#680):** recuperar manda el enlace para pedir que la reactiven.
  - **Límites (#767):** un aviso cada 15 minutos por cuenta cuando alguien se registra con su correo o su CURP; 30 registros cada 10 minutos y 60 inicios de sesión por minuto por IP (429). La API ya lee la IP real detrás de Caddy (`X-Forwarded-For`), también para la bitácora y los accesos.
  - **Ráfagas (#779):** la contraseña se revisa sin transacción abierta y con un tope de cálculos a la vez; si se acaban las conexiones, la API responde 503 y no 500.
- **Por qué:** auditorías de Pako del 10 y 11 dic y una prueba que fallaba a veces en el CI.
- **Qué no entra:** cuando la CURP es ambigua no se prueba la contraseña contra cada cuenta: habría que decidir a cuál se le cuenta el fallo. El límite por IP vive en memoria: se reinicia con la API.
- **Pruebas:** `CuentasPruebas` (nuevas para cada ticket), `ValoresPruebas` y e2e en `acceso.spec.ts`.
- **Commit:** `67c13578`
- **Cómo revertirlo:** `git revert <hash>`. La columna de la migración 0129 se queda, sin uso.

## 2026-12-11 · Acuse de recibo también en alta, cambio de propietario, fusión, subdivisión y baja (#677)

- **Qué cambió:**
  - **API:** al pedir un alta, cambio de propietario, fusión, subdivisión o baja se encola `emitir_acuse` en la misma transacción, como en la cédula y la constancia (`Acuses.LlevaAcuse`). El acuse dice el nombre del trámite («Alta de predio», «Subdivisión de predio»…) y «Sin clave asignada» si el predio aún no la tiene. El cambio de zona y el predial no llevan acuse: los abre el propio Catastro.
  - **Migración `0128`:** encola el acuse de los trámites de esos tipos que ya se habían pedido sin acuse. No cambia tablas.
  - **Web:** «Descargar acuse de recibo» sale en la ficha de todos esos trámites (`FichaTramite.tsx`).
  - **Archivos de otros:** no se tocaron los de movimientos; la regla vive en `Catastro.Core/Tramites/Acuse.cs`, que usa la solicitud de todos los trámites.
- **Por qué:** `GET /tramites/{folio}/acuse/pdf` daba 404 en esos trámites y la ficha no ofrecía el acuse (RF-TRA-03).
- **Pruebas:** `AcusePruebas.Rf_Tra_03_AltaYSubdivisionTambienLlevanAcuse` (integración: el alta y la subdivisión encolan su acuse, se emite, se descarga y el verificador lo reconoce), `AcuseFormatoPruebas` y `Catastro.Core.Tests/Tramites/AcusePruebas` (unitarias) y `e2e/acuse-recibo.spec.ts`.
- **Commit:** `0b60c5b3`.
- **Cómo revertirlo:** `git revert <hash>`. Los acuses que ya se emitieron se quedan.

## 2026-12-11 · Pago: al generar una referencia se oculta el selector, se muestra en pantalla y se permite cambiar de método (#690)

- **Qué cambió:**
  - `PaginaPago.tsx`: cuando existe un cargo vivo (`in_progress` o `charge_pending`) y la orden no está pagada, se ocultan el selector *«¿Cómo quieres pagar?»* y el botón «Pagar», y se muestra «Pago en curso» en el bloque principal (arriba en escritorio y móvil) con las instrucciones del cargo activo (`cargoActivoId`, respetando el orden `pago_id DESC` del backend), «Ya pagué: verificar», enlace PDF «Orden de pago» y el botón **«Usar otra forma de pago»**.
  - Al pulsar «Usar otra forma de pago» se preselecciona un método distinto al actual, se muestra un aviso breve indicando que la referencia anterior se cancelará localmente al completarse el nuevo pago (apoyado en #642) y se ofrece «Volver al pago en curso» sin llamar al backend ni duplicar notificaciones. Si se vuelve a elegir un método que ya tiene cargo abierto, se reutiliza sin enviar otro `POST /pagos`.
  - Al crear una referencia SPEI o de tienda se muestra un aviso (`toast.success`) una sola vez y se desplaza la vista suavemente hacia «Pago en curso».
  - `FormularioTarjeta.tsx` y `PaginaPago.tsx`: `onPagado()` solo se dispara cuando el backend confirma `orden.estado === 'pagada'`; si la tarjeta queda en `charge_pending`, se muestra «Pago en curso» sin recargar prematuramente el trámite ni mostrar «Pago confirmado».
- **Por qué:** lo encontró Pako en QA (#690, RF-PAG-02, RF-PAG-03): la referencia SPEI aparecía al final fuera de la vista y el botón «Pagar» seguía activo, permitiendo abrir hasta tres formas de pago vivas a la vez.
- **Pruebas:** `e2e/pago.spec.ts` y `e2e/recuadro-pago.spec.ts` en escritorio y teléfono (42/42): generación de SPEI y tienda en pantalla (incluyendo móvil), cambio/regreso y reutilización de referencias sin POST extra, selección determinista con varios cargos abiertos, cambio a tarjeta con confirmación y tarjeta en `charge_pending`. `tsc --noEmit` en 0 (`tsc -b` local no completó por dependencias `tesseract.js` y `zxing-wasm` ausentes en `node_modules` local; se valida completo en CI).
- **Commit:** `251f80cb`.
- **Cómo revertirlo:** `git revert <hash>`. Solo web.

## 2026-12-11 · Código de la constancia: no se da por enviado y un doble clic no gasta dos envíos (#676)

- **Qué cambió:**
  - **Texto:** al abrir una constancia recién pedida, el panel dice «Pide tu código de 6 dígitos con «Enviar código»; te llega al correo». «Te mandamos un código…» aparece solo después de enviarlo.
  - **Web:** «Enviar código» se desactiva en el mismo clic y queda así 60 s, con la cuenta regresiva, como en el registro (`AceptarConstancia.tsx`).
  - **API:** `POST /tramites/{folio}/aceptacion/codigo` responde 409 si el código vigente se mandó hace menos de 60 s; no manda otro correo, no cambia el código ni gasta un envío. El trámite ya se bloquea (`FOR UPDATE`), así que dos envíos simultáneos se forman y el segundo ve el primero. Sin migración: la hora del envío sale de `vence` (envío + 30 min).
- **Por qué:** antes el panel decía que ya se había mandado el código sin mandarlo, y un doble clic mandaba dos correos: el primer código dejaba de servir y con 3 envíos gastados había que cancelar el trámite (RF-TRA-12).
- **Pruebas:** `OrdenesPruebas.Rf_Tra_12_DobleEnvioDelCodigoNoGastaDosEnvios` (integración: dos envíos a la vez dan 202 y 409 con un solo correo; pasado el minuto sí manda otro y el código acepta) y la e2e «#676 · …» en `e2e/expediente-tramite.spec.ts`.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-11 · Códigos y enlaces: «Enviar código» espera 60 s, un enlace nuevo anula el anterior y la pantalla dice la verdad (#772)

- **Qué cambió:**
  - **Código de recuperación (RF-CTA-11):**
    - Entre dos envíos con el mismo enlace se esperan 60 s (`ReglasCuentas.SegundosEntreCodigos`). Un doble clic o cinco clics a la vez mandan un solo código.
    - `POST /cuentas/restablecer/codigo` ahora responde `202 { enviado, espera_segundos }`. Da 409 si el enlace ya gastó sus 3 envíos y 422 si ya no sirve (venció, se usó o se pidió otro). Antes respondía siempre 202. Solo quien tiene el enlace, que es un secreto, puede preguntar, así que no revela nada de la cuenta.
  - **Enlaces (RF-CTA-04 y 07):**
    - Al crear un enlace de verificación, recuperación o reactivación, se anulan los anteriores sin usar del mismo propósito y cuenta.
    - Ya verificada la cuenta, un enlace viejo de verificación responde «Tu correo ya está confirmado» (#681).
    - En la ficha del usuario (#598), el enlace anulado sale como vencido desde que se anuló.
    - Migración 0127: `anulado_en` y `codigo_enviado_en` en `seguridad.token_un_uso`.
  - **Web:**
    - `/restablecer`: «Enviar código» se apaga con un contador («Otro en 00:59»). Dice si se mandó o si ya había uno reciente, y con 409 o 422 lleva a pedir un enlace nuevo.
    - `/recuperar`: después del éxito hay un botón «Pedir otro enlace», con espera de 1 minuto.
    - La espera de los reenvíos se guarda en la pestaña (`useEspera`): recargar ya no la reinicia.
    - `/registro`: «Revisa tu correo» sigue ahí al recargar, con «Crear otra cuenta» para salir.
    - Los avisos dicen que el enlace nuevo anula el anterior.
- **Por qué:** lo encontró Pako en la auditoría del 11 dic (#772):
  - tres clics en 3 s gastaban los 3 códigos del enlace;
  - el enlace de verificación viejo seguía sirviendo después de reenviarlo;
  - la web decía «te llegará» aunque la API no mandara nada.
- **Pruebas:**
  - `CuentasPruebas.Rf_Cta_11_TresEnviosYCodigoLigadoASuEnlace`: ajustada a la espera. Ahora el enlace viejo y su código dejan de servir al pedir otro.
  - `Rf_Cta_11_ClicsSeguidosMandanUnSoloCodigo` y `Rf_Cta_04_ReenviarAnulaElEnlaceAnterior` (nuevas).
  - `RepoAltaBusquedaBloqueoYTokens`: crea el token vencido antes que el bueno.
  - e2e `codigos-y-enlaces.spec.ts` (nueva) y `acceso.spec.ts`.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`. Las columnas de la 0127 se quedan; los enlaces que ya se anularon siguen anulados.

## 2026-12-11 · Pagar una orden cancela en local las referencias abiertas y registra cualquier cobro tardío como discrepancia (#642)

- **Qué cambió:**
  - `CancelarOtrosCargosAbiertos` (`Infra/Postgres/Pagos.cs`) marca como `cancelled` los demás cargos en `in_progress` o `charge_pending` de la misma orden cuando se paga por otro método.
  - `PagarOrden` (`Dominio/Pagos/Servicio.cs`) invoca `CancelarOtrosCargosAbiertos` dentro de la misma transacción en ambos puntos donde guarda la orden pagada (flujo normal/predial y retorno temprano de la diferencia del alta).
  - `EstadoCargo.PuedePasarA` (`Catastro.Core/Pagos/Pagos.cs`) permite `cancelled → completed` para que, si Openpay confirma después un pago tardío sobre una referencia cerrada localmente (Openpay no expone cancelación de referencias SPEI/tienda), el cobro no se ignore y aparezca en `pagos.v_discrepancia` como cobro duplicado.
- **Por qué:** segunda parte pendiente del #642 (RF-PAG-03, RF-PAG-05): tras el candado de `bcdf497`, al pagar con tarjeta una orden con referencias SPEI o tienda abiertas, esas referencias seguían apareciendo como cargos abiertos en conciliación.
- **Pruebas:** unitarias en `Catastro.Core.Tests/Pagos/PagosPruebas.cs` (`CargoSoloAvanzaYMontoExacto`, 12/12) e integración en `PagosPruebas` (3 nuevas contra PostGIS, 29/29): cancelación de referencias SPEI/tienda al pagar con tarjeta + pago tardío como discrepancia sin duplicar abono ni recibo, concurrencia entre tarjeta y SPEI, y retorno temprano de la diferencia del alta.
- **Commit:** `920ec40`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-11 · El visor cabe con el teléfono acostado, sus controles toman el tema oscuro y nada tapa los créditos (#719, #773)

- **Qué cambió:**
  - **Menú del personal:** pasa a la izquierda desde 1024 px (`lg`) y no desde 768 px. Con el teléfono acostado (844×390) el menú va arriba y la página ya no se desplaza: antes medía 622 px y el panel del visor empezaba en y=336.
  - **Visor en horizontal:** el panel ya iba a la izquierda (`max-lg:landscape:`, de un cambio anterior); con el menú arriba ahora cabe completo y «Ocultar» queda libre del botón de Ayuda.
  - **Créditos del mapa (#773, punto 4):** suben 40 px para que el botón flotante de Ayuda no tape la ⓘ, y el aviso «Inclina el mapa…» va arriba de ellos sin encimarse.
  - **Controles de MapLibre en oscuro:** los +/−, la brújula y los créditos toman `--card`, `--border` y `--foreground` (reglas `.dark .maplibregl-…` en `theme.css`, fuera de `@layer` para ganarle a `maplibre-gl.css`).
  - **Plano/Satelital:** el botón no elegido va en `--muted-foreground` y se resalta al pasar el ratón; el elegido sigue en `--primary`.
  - **Líneas sobre satelital:** límites, bordes de lote y nombres van en blanco fijo (`--snd-neutro-100`) con halo oscuro (`--snd-neutro-800`) en los dos temas. Antes usaban `--background`, que en oscuro es verde casi negro (`components/mapa/estilo.ts`, `MapaPredios`, `MapaMunicipalDirector` y `MapaEditor`).
- **Por qué:** lo encontró Pako en la segunda revisión de QA (#719) y en su auditoría en vivo (#773; los puntos 1 a 3 ya entraron en `df4cd94`).
- **Pruebas:** e2e `visor-horizontal.spec.ts` (a 844×390 no hay desplazamiento, el panel cabe a la izquierda y la Ayuda no tapa «Ocultar»; en oscuro los controles no son blancos y Plano/Satelital se distinguen; a 1280 y 390 px ni el aviso ni la Ayuda tapan los créditos, que a 1280 fallaba sin el cambio). Las e2e de las pantallas del personal y del mapa pasan (559).
- **Commit:** `7b05292`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-11 · Devolver un cobro duplicado del predial ya no revierte el abono y emitir recibo sustituto si se devuelve el primero (#761)

- **Qué cambió:**
  - `AnularPorReembolso` (`Infra/Postgres/Pagos.cs`) ahora limpia `folio_recibo` cuando se cancela su recibo, pero solo revierte `padron.historial_predial` si el pago devuelto cubría la orden (`p.monto = o.monto`) y ya no queda otro pago `completed` por el monto de la orden ni un recibo vigente. Si otro pago completado sigue cubriendo la orden sin recibo vigente, devuelve ese `PagoId` para emitir su recibo sustituto.
  - `ActualizarCargo` (`Dominio/Pagos/Servicio.cs`) bloquea `pagos.orden_pago` (`OrdenParaActualizar`) antes de anular por reembolso para serializar devoluciones simultáneas sobre la misma orden, encola `RefrescarAdeudos` cuando el predial sí se revierte y encola `EmitirRecibo` cuando queda un pago sustituto sin recibo.
- **Por qué:** regresión detectada tras #643 (#761, RF-PAG-11): al devolver en Openpay un cobro duplicado del predial, los bimestres volvían a aparecer con adeudo aunque el primer pago y su recibo seguían vigentes.
- **Pruebas:** `PagosPruebas` (3 nuevas contra PostGIS): devolución de cobro duplicado sin revertir predial ni cancelar recibo vigente; secuencia completa devolviendo el primer pago, emitiendo el recibo sustituto del segundo y devolviendo después el segundo; y conciliaciones simultáneas de ambos reembolsos sobre la misma orden.
- **Commit:** `a6e98cb`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-11 · Una identidad rechazada por error ya tiene salida: el Gestor la reabre con motivo (#763)

- **Qué cambió:**
  - **API:** `POST /identidades/{id}/decision` acepta `observa` y `valida` sobre una identidad rechazada; `rechaza` otra vez sigue dando 409. Reabrir pide siempre un motivo de al menos 5 caracteres, también al validar en ventanilla.
  - **Rastro:** el cambio de «rechazada» a «observada» o «validada» queda en la bitácora (trigger de `seguridad.validacion_identidad`) con el motivo nuevo. A la persona le llega el correo de siempre («Corrige tus documentos» o «Validamos tu identidad»).
  - **Web:**
    - El Gestor ve en `personal/identidades` que la solicitud fue rechazada y cómo reabrirla. Tiene «Pedir corrección» y «Validar», sin «Rechazar».
    - El aviso a la persona dice qué hacer: acudir al Catastro con su identificación, donde la pueden validar o pedirle otros documentos.
- **Por qué:** lo encontró Pako en la auditoría del 11 dic (#763, RF-MOR-02, RF-CTA-13). Un rechazo por error dejaba la cuenta sin validar para siempre: la persona no podía subir nada y el Gestor recibía «La solicitud ya fue rechazada». Se reabre con la misma decisión de siempre, sin endpoint nuevo, para que la revisión de #678 y el motivo funcionen igual.
- **Pruebas:**
  - `CuentasPruebas.Rf_Cta_13_UnRechazoPorErrorSeReabreConMotivo`: rechazada no sube y no se rechaza dos veces; reabrir sin motivo da 422; con motivo queda «observada», sale el correo, la persona vuelve a subir y la bitácora guarda el cambio con el motivo; otra rechazada se valida en ventanilla.
  - e2e `identidad-reabrir.spec.ts` con axe, más las otras de identidad.
- **Commit:** `07ad1bb`.
- **Cómo revertirlo:** `git revert <hash>`. Las identidades que ya se reabrieron se quedan como estén.

## 2026-12-11 · El cambio de propietario de un predio exento también avisa a quien se puede oponer (#760)

- **Qué cambió:** al aprobar un cambio de propietario exento, el dueño vigente y los vecinos colindantes con cuenta reciben el correo de que pueden oponerse, igual que cuando el cambio se paga. Los dos caminos usan ahora el mismo método (`ServicioTramites.AbrirOposicion`).
- **Por qué:** el plazo de oposición se abría sin avisar a nadie y podía vencer sin que se enteraran (RF-MOV-02).
- **Qué no entra:** los cambios exentos aprobados antes no reciben el aviso.
- **Pruebas:** `Eve_12_AvisoDeOposicionPorCorreo` corre ahora con el predio pagado y con el exento. Backend completo: 330 + 425 en verde.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Sin migración; los correos ya enviados no se deshacen.

## 2026-12-11 · El Administrador ve los intentos de inicio de sesión y las ráfagas, y el dueño sabe cuando se bloquea su cuenta (#768)

- **Qué cambió:**
  - **Historial de accesos:** cada intento de iniciar sesión queda en `seguridad.intento_acceso` (migración 0126, solo inserción), con la cuenta, la IP, el navegador, la hora y el resultado. Un fallo puede ser `contrasena` (incorrecta), `bloqueada` (llegó durante el bloqueo de 15 min y no se revisó), `inexistente` (el correo, CURP o RFC no tiene cuenta) o `inactiva` (la contraseña es correcta, pero la cuenta está pendiente, bloqueada o de baja). Antes, el contador volvía a 0 al bloquear y no quedaba rastro.
  - **Sesiones:** `seguridad.sesion` ya guarda `ip` y `user_agent`.
  - **API:** `GET /accesos?usuario&ip&exito&desde&hasta` y `GET /accesos/sospechosos`, que lista las cuentas e IP con 10 o más fallos en la última hora. Las dos piden `bitacora:leer:todos`.
  - **Web:**
    - Bitácora: pestaña nueva «Accesos», con filtros por resultado, IP, fechas y usuario. Arriba aparecen las ráfagas de la última hora, con enlaces a sus intentos y a la ficha de la cuenta para bloquearla.
    - Ficha del usuario: panel «Últimos accesos» con los 10 intentos más recientes; avisa si 5 o más fallaron.
    - Las pestañas de la Bitácora ya tienen su panel: el `aria-controls` apuntaba a nada.
  - **Correo al dueño:** cuando la cuenta se bloquea por 5 fallos, le llega «Bloqueamos tu cuenta por 15 minutos» con la hora en que puede volver a entrar y un botón para elegir contraseña nueva. Es un solo correo por bloqueo. El ingreso responde lo mismo a todos (RF-CTA-10): solo agrega que llega un aviso al correo.
- **Por qué:** lo pidió el profe (#768, RF-CTA-10, RF-ADM-01). El Administrador debe ver los intentos fallidos por cuenta, IP y fecha, detectar cuando una cuenta recibe muchos y bloquearla. El bloqueo manual ya existía en la ficha del usuario.
- **Qué no entra:** bloquear IP (opcional en el issue) y que el bloqueo crezca con cada reincidencia. El correo sale solo al bloquear por el inicio de sesión, no por el segundo factor.
- **Pruebas:**
  - `AccesosPruebas` (4, contra PostGIS): el motivo de cada intento, el navegador en el intento y en la sesión, un solo correo por bloqueo, los correos sin cuenta y las cuentas de baja, las ráfagas de la última hora por cuenta y por IP (sin contar las viejas), el filtro por IP, 403 a otros roles y 422 con una IP inválida.
  - `CadaOperacionCoincideConElContrato` y las de RF-CTA-03, 06 y 10.
  - e2e `accesos.spec.ts` con axe, más `bitacora-usuario`, `correos-cuenta` y las de acceso.
- **Commit:** `85d374c`.
- **Cómo revertirlo:** `git revert <hash>`. La tabla de la 0126 y sus filas se quedan, sin uso.

## 2026-12-11 · Interfaz en teléfono: el menú «Agregar predios» cabe, el encabezado ocupa dos renglones y «Verificar» habla español (#773)

- **Qué cambió:**
  - **Menú «Agregar predios» (Mis predios):** mide hasta 20 rem sin pasar del ancho de la pantalla, y sus botones bajan de renglón en vez de cortarse por la derecha (escritorio y 360 px).
  - **Encabezado del ciudadano en teléfono:** sigue el patrón de la barra del personal. Logotipo (más bajo) y cuenta en un renglón; los enlaces, en una tira de abajo que se desliza de lado. Antes ocupaba tres renglones. En teléfono la cuenta va sin el círculo del avatar y con el nombre más corto (se corta con «…»); también en la barra del personal. Desde 768 px se ve igual que antes.
  - **«Verificar» en la portada:** el formulario lleva `noValidate` y el campo ya no es `required` nativo, así que vacío muestra el mensaje propio («Pega el enlace o el código del QR.») en vez del globo del navegador en inglés.
  - El punto 4 del issue (aviso «Inclina el mapa» y botón de Ayuda en el visor) queda para otra rama.
- **Por qué:** lo encontró la auditoría en vivo de Pako (#773).
- **Pruebas:** e2e nueva `interfaz-telefono.spec.ts` (8 de 8; las 8 fallan sin el cambio): botones del menú dentro de la pantalla y sin texto cortado a 360 y 1280 px, encabezado de máximo 160 px a 360 px con logotipo y cuenta en un renglón y los enlaces en otro, sin desbordamiento horizontal, y «Verificar» vacío con el mensaje propio y `validationMessage` vacío. Specs existentes del encabezado, Mis predios, verificador, portada, segundo factor, marco del personal y accesibilidad: 291 de 292 en la primera corrida (`iniciar-tramite` esperaba ver el nombre de la cuenta en teléfono; se corrigió el encabezado para mostrarlo) y 190 de 190 al repetir las afectadas.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Solo web.

## 2026-12-11 · Cuentas: abrir otra vez el enlace de verificación dice que el correo ya está confirmado (#681)

- **Qué cambió:**
  - **API:** `POST /api/v1/cuentas/verificar-correo` responde `200` con `{ "ya_verificado": bool }` en lugar de `204`. Si el token ya se usó y el correo de su cuenta está verificado, responde `ya_verificado: true` sin cambiar nada ni repetir la bienvenida. Un token inventado o vencido sin usarse sigue dando `422`, así que no revela si un correo tiene cuenta.
  - **Web:** `/verificar-correo` muestra «Tu correo ya está confirmado» y el botón «Iniciar sesión» cuando el enlace ya se usó, en lugar de «No pudimos verificar tu correo».
  - Contrato (`CorreoVerificado`) y cliente regenerado con orval.
- **Por qué:** recargar la página o abrir otra vez el enlace del correo mostraba un error aunque la cuenta ya estaba activa (QA de Pako).
- **Pruebas:** integración nueva `Rf_Cta_04_ElEnlaceYaUsadoDiceQueElCorreoYaEstaConfirmado` (falla sin el cambio: `204` en lugar de `200`); `CuentasPruebas` y `CadaOperacionCoincideConElContrato`: 51 de 51. e2e nuevas en `acceso.spec.ts` para el enlace nuevo y el ya usado.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Sin migración; API, contrato y web van juntos.

## 2026-12-11 · El recibo del predial dice «Impuesto predial» y /verificar ya no promete verificar órdenes (#645)

- **Qué cambió:**
  - **Tipo de recibo:** el recibo oficial del predial dice «Tipo de recibo: Impuesto predial», en el PDF y en `pagos.recibo_oficial.tipo_recibo` (lo que lista «Recibos del trámite»). Los demás cobros siguen diciendo «Derechos catastrales». Los recibos ya emitidos no cambian.
  - **/verificar:** el texto dice «cédula, constancia o recibo de pago». Antes prometía también órdenes, pero una orden de pago no se registra como documento y su QR lleva a pagar.
  - Quedan pendientes del issue la marca de CANCELADO en el PDF y la prescripción al abonar el predial.
- **Por qué:** issue #645, revisión de QA de pagos y recibos.
- **Pruebas:** `Rf_Pag_07_DevolucionEnOpenpayCancelaElReciboYRegresaElAdeudo` revisa que el recibo del predial diga «Impuesto predial»; `Rf_Pag_06_ListaYDescargaCadaReciboDelTramite` (cédula) sigue en «Derechos catastrales»; `Rf_Pag_06_ReciboPdfIncluyeDesgloseDeDerechos` revisa el dato del PDF. `PagosPruebas`, `PdfPruebas` y el contrato: 28 de 28. e2e nueva en `verificador.spec.ts`: 14 de 14.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Sin migración.

## 2026-12-11 · Alta: el detalle del trámite muestra lo que se declaró (#774)

- **Qué cambió:**
  - **API:** `GET /tramites/{folio}` trae `alta` en las altas, con lo que se declaró al pedirla: colonia, calle y número, calle del mapa, entre calles, tipo de predio, superficie según escritura, lo que hay en el terreno y si marcó la ubicación. En los demás trámites es `null`.
  - **Web:** la ficha del trámite agrega el panel «Lo que declaraste» para el ciudadano y «Lo que declaró el solicitante» para el personal.
- **Por qué:** después de enviar el alta, nadie podía revisar lo que había escrito (#774).
- **Pruebas:**
  - `Rf_Mov_01_LaColoniaDelAltaSaleDelPuntoYNoSeContradice` revisa el campo `alta`.
  - e2e del panel para el ciudadano y el Gestor, en escritorio y teléfono.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. No toca la base.

## 2026-12-11 · Estadísticas en teléfono: la cobertura enseña los cuatro servicios y no hace una página de 9,000 px

- **Qué cambió:**
  - **Cobertura por colonia:**
    - En teléfono, cada colonia va en su renglón con sus cuatro servicios abajo, cada uno con su nombre. Antes había que desplazar a lo ancho y solo se veían dos.
    - Se muestran las primeras 20 colonias y «Ver las N colonias restantes» trae las demás. Antes salían las ~200, una página de unos 9,000 px.
  - **«Calles con menos servicios»:** en teléfono, cada calle es una tarjeta y la columna de servicios ya no se corta.
- **Por qué:** lo encontró la auditoría en vivo del módulo de Pako.
- **Pruebas:** e2e nueva a 360 px. Revisa que los cuatro servicios quepan sin desplazar, que no haya desbordamiento horizontal, que «Ver las 10 colonias restantes» funcione y que la tarjeta de la calle quepa. `estadisticas.spec.ts`, `estados-personal.spec.ts`, `accesibilidad-mapa.spec.ts` y `tablas-personal.spec.ts`: 59 de 59.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Solo web.

## 2026-12-11 · Editor de trazo: dos pestañas sobre la misma orden ya no se pisan el borrador

- **Qué cambió:**
  - **API:**
    - El detalle de la orden trae `version_borrador`, una huella del trazo guardado.
    - `PUT /ordenes-trabajo/{id}/trazo` acepta `version`. Si el borrador guardado ya es otro, responde 409 en vez de reemplazarlo.
    - La comparación se hace con la OT bloqueada (`FOR UPDATE`), así que dos guardados no se cruzan.
    - Sin `version`, guarda como antes.
  - **Web:** el editor manda la versión que cargó. Ante el 409 avisa «cambió en otra pestaña o por otra persona» y ofrece «Recargar la orden».
- **Por qué:** con dos pestañas (o dos personas) sobre la misma orden, el segundo guardado borraba el trazo del primero sin aviso. Lo encontró la auditoría del módulo de Pako.
- **Pruebas:**
  - `Rf_Edi_AltaDePuntaAPunta`: guardar con la versión vieja da 409 y con la nueva guarda. Sin el cambio de la API, falla.
  - e2e del aviso y de «Recargar la orden».
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos ni migraciones.

## 2026-12-11 · Editor de trazo: Supr y deshacer coinciden con la tabla, un doble clic no envía dos veces y lo que falta se avisa al abrir

- **Qué cambió:**
  - **Supr:** borrar el polígono elegido actualiza la tabla, el área y el botón «Enviar». Antes, el mapa quedaba vacío y la tabla conservaba el trazo, que era lo que se habría enviado.
  - **Deshacer:**
    - Mientras se traza, Retroceso o Ctrl+Z quitan el último punto; Esc sigue cancelando.
    - Fuera del trazo, Ctrl+Z y el botón «Deshacer» regresan el último cambio: borrar, mover, editar en la tabla, importar o descartar.
    - Un texto sobre el mapa explica los atajos.
  - **Revisiones:**
    - Un contorno cruzado (en moño) marca «El contorno no se cruza consigo mismo» y deja pendientes las demás revisiones, en vez de marcar en rojo el municipio y la manzana.
    - Una diferencia de más de 10 % contra la referencia se avisa; no bloquea el envío.
  - **Lo que falta para enviar:** la API devuelve `falta_para_enviar` en el detalle de la orden a quien traza (la visita o la captura que falten), y el editor lo avisa desde que se abre. Es la misma regla que usa «Enviar», que se movió a un solo lugar.
  - **«Enviar a autorización»:** un doble clic ya no manda dos PUT y dos envíos.
  - **Textos:**
    - El Gestor que consulta una orden por autorizar ya no ve «antes de autorizar».
    - La cabecera dice «Manzana 003» fuera del trazo, y «El trazo no cae dentro de una manzana» en vez de la manzana cercana al punto.
    - El diálogo del Director dice el folio OT-AAAA-NNNN.
  - **Tabla de vértices:** acepta solo coordenadas de la región de Coatzacoalcos (la misma caja que la API) escritas como decimales; «1e1» ya no se acepta.
  - **Mapa y teléfono:**
    - El primer trazo dibujado ya no hace brincar el zoom.
    - En teléfono, el folio no se parte y el texto de la tabla vacía no se corta.
- **Por qué:** lo encontró la auditoría en vivo del módulo de Pako, que pidió dejar el editor «mega pulido».
- **Pruebas:**
  - e2e nueva que traza en el mapa con Retroceso, Supr, Ctrl+Z y «Deshacer». Sin el arreglo de Supr falla: la tabla sigue con los vértices.
  - e2e nueva del contorno cruzado y del aviso de lo que falta.
  - `Rf_Edi_AltaDePuntaAPunta` compara `falta_para_enviar` con cada 409 de «Enviar».
  - `editor.spec.ts`: 40 de 40.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos ni migraciones.

## 2026-12-11 · Visor, Zonas y valores y Estadísticas: búsqueda tolerante, el Director compara contra lo vigente y los conteos cuadran

- **Qué cambió:**
  - **Visor:**
    - «Hidalgo #152», «Hidalgo, 152» y «Hidalgo No. 152» se buscan como calle y número.
    - «Col. Centro», «Colonia …» y «Fracc. …» encuentran la colonia.
    - El mínimo de 3 cuenta solo letras y números: dos emojis ya no buscan.
    - Con el teléfono acostado, el panel va a la izquierda y el predio elegido queda a la vista.
    - «Dominio público municipal» se llama «Bien municipal», como en el resto del sistema.
  - **Zonas y valores:**
    - Junto a cada propuesta por autorizar, el Director ve lo que rige hoy («Hoy: $100.00 por m²», «zona urbana», «44 de 53 tramos con el servicio») y quién la propuso y cuándo.
    - La misma propuesta dos veces da 409.
    - La vigencia llega a lo más al 31 de diciembre del año siguiente: 31/12/9999 era un error de dedo.
    - El servicio se describe «Servicio en la colonia X: con …».
    - La migración `0125` cambia «Predios que cambian» de un servicio: cuenta solo los predios cuyo tramo hoy no lo tiene como se propone. Antes contaba toda la colonia. Las propuestas por autorizar se recalculan.
  - **Estadísticas:**
    - El adeudo por colonia cuenta solo predios activos, como «Predios activos». Antes sumaba los que están en trámite y los dados de baja.
    - Los CSV de recaudación y de trámites dicen «Transferencia SPEI», «Alta de predio» o «Por autorizar», como el PDF, en vez de los códigos.
  - **Importar trazo:** un cuadro con coma de miles (344,618.31) explica que hay que quitarla, en vez de «Encabezado inválido».
- **Por qué:** lo encontró la auditoría en vivo del módulo de Pako (mapa, visor, valores y estadísticas).
- **Pruebas:**
  - Unitarias de la búsqueda: calle y número con «#», «,» o «No.», y la colonia sin su prefijo.
  - `Rf_Val_01`: valor vigente, quién propuso, duplicado, vigencia lejana y descripción del servicio.
  - `Rf_Est_04_AdeudoPorColonia`: un predio en trámite en la colonia no cuenta.
  - Recaudación: el CSV con «Transferencia SPEI».
  - Unitaria del cuadro con coma de miles.
  - e2e del visor, valores, estadísticas y accesibilidad: 69 de 69.
- **Commit:** `pendiente`
- **Cómo revertirlo:**
  - `git revert <hash>`.
  - Para la función de la migración `0125`: una migración nueva que vuelva a crear `catalogo.impacto_propuesta` como en `0043` y borre `catalogo.valor_actual_propuesta`.

## 2026-12-11 · «Mi identidad»: subir otra vez reemplaza el archivo y no te manda al final de la fila (#679)

- **Qué cambió:**
  - **Reemplazo:** subir de nuevo un documento de identidad reemplaza el anterior. Queda una sola fila por documento y el archivo viejo se encola para borrarse (`limpiar_archivo`). Migración 0124: la persona puede borrar sus propias filas de `seguridad.documento_identidad`.
  - **Lugar en la fila:** en «En revisión», cambiar un archivo ya no mueve `enviada_en`. La persona conserva su lugar. Si un Gestor estaba viendo la versión anterior, su decisión recibe 409 «Los documentos cambiaron» (#678).
  - **Pantalla:** la INE se sube por los dos lados con el mismo diálogo de los trámites (`DialogoIne`). Un archivo rechazado dice el motivo real, por ejemplo «Solo se aceptan PDF, JPG o PNG», en vez de «Hay datos por corregir». En revisión, la pantalla avisa que cambiar un archivo conserva el lugar.
- **Por qué:** lo encontró la segunda revisión de QA del 10 dic (#679, RF-CTA-13). 30 subidas seguidas dejaban 30 filas y 30 archivos, y cada una mandaba a la persona al final de la cola del Gestor. Se eligió reemplazar en vez de bloquear la subida en revisión: si se le pide corrección a una persona moral, que tiene 4 documentos, el primer archivo corregido ya la regresa a revisión, y con el bloqueo no podría corregir los demás.
- **Pruebas:**
  - `CuentasPruebas.Rf_Cta_13_SubirDeNuevoEnRevisionReemplazaSinPerderElLugar`: una sola fila, la misma `enviada_en`, la limpieza del archivo viejo encolada, 409 para el Gestor y 422 con el motivo para un archivo que no es PDF, JPG ni PNG. Sin el arreglo, quedan 2 filas.
  - e2e `identidad-reemplazo.spec.ts`.
- **Commit:** `20d4f80`.
- **Cómo revertirlo:** `git revert <hash>`. El permiso de borrar de la migración 0124 se queda en la base, sin uso.
## 2026-12-11 · El alta del ciudadano: el mapa va primero, la colonia sale del punto y el número va aparte (RF-MOV-01)

- **Qué cambió:**
  - **API:**
    - `GET /colonias/en-punto?lng&lat` (público) devuelve la colonia que contiene el punto, o la que pasa a 50 m o menos.
    - `POST /tramites/alta` sin `colonia_id` la saca del punto. Si se manda una colonia que no le queda a 50 m o menos al punto, responde 422 en `punto` con el nombre de la colonia correcta. En la orilla se respeta la elegida.
  - **Web (`DialogoAlta`):**
    - Tres secciones: «¿Dónde está tu terreno?», «Domicilio» y «El terreno».
    - Marcar el punto llena la colonia y lo dice; si la persona había elegido otra, avisa que la cambió. «No puedo marcarlo en el mapa» quita el mapa y deja escribir la calle.
    - La calle se elige de las cercanas (una vez cada nombre, con el tipo de vialidad) o se escribe. Ya no se escribe dos veces.
    - Número exterior aparte, con al menos un dígito (12, 12-A, Mz 3 Lt 5) o «Sin número», e interior opcional. El `domicilio` se arma con la calle y el número.
    - La superficie acepta la coma decimal y tiene el mismo tope que la API (10,000,000 m²).
    - Sin el hueco vacío arriba del formulario.
  - **ERS:** se actualizó RF-MOV-01.
- **Por qué:** la auditoría del flujo encontró varios problemas:
  - la calle se escribía en «Calle y número» y luego se volvía a elegir del mapa, sin aviso si no coincidían;
  - «aaaaa» pasaba como domicilio;
  - la colonia elegida y el punto podían contradecirse;
  - las calles salían repetidas;
  - «120,5» se rechazaba sin decir por qué.
- **Pruebas:**
  - `Rf_Mov_01_LaColoniaDelAltaSaleDelPuntoYNoSeContradice`, que falla sin el cambio de la API.
  - e2e `mis-predios-mapa.spec.ts` (el alta completo, más uno nuevo de número, colonia corregida y punto sin colonia) y `cambio-propietario.spec.ts` (sin mapa).
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos ni migraciones.

## 2026-12-11 · El worker de correos ya no apaga la API si Resend tarda, ni manda correos dobles

- **Qué cambió:**
  - `Trabajos/Worker.cs`: un tiempo de espera de HttpClient (`TaskCanceledException`) cuenta como falla del trabajo, que se registra en `ultimo_error` y se reintenta. Solo se deja pasar la cancelación cuando la API se está apagando. El bucle principal ya no deja escapar ninguna excepción.
  - `Correos.cs`: cada envío a Resend lleva un `Idempotency-Key` sacado del destinatario, el asunto y el cuerpo.
- **Por qué:** auditoría de correos.
  - Si Resend tardaba más de 5 s, la excepción salía del `BackgroundService` y .NET apagaba la API entera (`StopHost`). El trabajo se quedaba sin `ultimo_error` y el correo podía salir dos veces al reiniciar.
  - Si Resend aceptaba pero la respuesta se perdía, el reintento mandaba el correo otra vez. Resend recuerda la llave 24 h.
- **Pruebas:** `SiResendTardaElTrabajoSeReintentaYElWorkerNoSeCae` falla sin el arreglo con el mismo `TaskCanceledException`. `LaLlaveDeIdempotenciaEsLaMismaSoloParaElMismoCorreo`, y `ResendMandaLoQueEspera` ahora exige el encabezado.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-11 · Administración: catálogos, cuentas y validaciones (#629, #631, #632)

- **Qué cambió:**
  - **Catálogos (#629):** cada trámite guarda los requisitos que había al crearse; un cambio del catálogo solo alcanza a los nuevos. Un día inhábil nuevo dentro del plazo recorre la fecha límite de los trámites abiertos; quitarlo no la acorta.
  - **Cuentas (#631):** una cuenta bloqueada que se da de baja vuelve bloqueada al reactivarla, y el correo lo dice. Bloquear, desbloquear, reiniciar el TOTP o la e.firma y borrar un rol piden un segundo factor de los últimos 30 minutos. La bitácora ya no guarda el hash de la contraseña ni el secreto TOTP.
  - **Validaciones (#632):** `/trabajos` rechaza páginas fuera de rango; no se repite el nombre de un tipo de documento; un sábado o domingo no se agrega como inhábil; al editar una cuenta, el nombre solo lleva letras y va en mayúsculas, y guardar lo mismo no deja evento; un filtro con otro tipo de dato (`gestor=abc`) se señala en su campo.
- **Por qué:** cambiar un catálogo alteraba trámites en curso, un bloqueo se perdía con la baja y quedaban secretos en una tabla que no se borra.
- **Notas:** lo que la bitácora ya guardaba no se toca (no se reescribe). «Tomar caso» en el trámite propio ya no se ofrecía: no hizo falta cambiarlo.
- **Migraciones:** `0122_requisitos_y_plazos_del_tramite.sql` y `0123_bloqueo_y_secretos.sql`.
- **Pruebas:** `AdministracionPruebas`, `ReactivacionPruebas`, `RepartoCasosPruebas` y `CatalogosPruebas`.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>` y una migración que quite los disparadores `guardar_requisitos` y `recorrer_plazos`.

## 2026-12-11 · Casos: avisos al reasignar, el reparto no se detiene y reglas de las visitas (#683, #630, #628)

- **Qué cambió:**
  - **Avisos (#683):** al repartir o reasignar un caso se manda un correo al Gestor que lo recibe y otro al que lo pierde, y el inicio del Gestor tiene «Asignaciones recientes» (`GET /casos/avisos`, los últimos 3 días). Al trabajar un caso ajeno se dice quién lo lleva.
  - **Reparto (#630):** se confirmó que una corrida que falla deja el reparto sin agenda. El worker comprueba cada 10 minutos que haya una corrida viva y, si no, la agenda.
  - **Visitas (#628):** solo en días hábiles de 8:00 a 15:00 (el horario que publica el portal); antes de su fecha se pueden mover, pero no registrar el resultado. Si una visita no procede, se avisa al solicitante y el trámite conserva su estado, pero no va al Director hasta que otra proceda.
- **Por qué:** los Gestores no se enteraban de sus casos, una sola falla apagaba el reparto para siempre y se registraban visitas antes de hacerlas.
- **Decisión:** una visita que no procede no manda a observaciones: un trámite ya pagado quedaría con un plazo de 15 días que lo vence sin devolución, por algo que el ciudadano no corrige subiendo un documento.
- **Migraciones:** `0120_avisos_de_casos.sql` y `0121_reparto_no_se_detiene.sql`.
- **Pruebas:** `RepartoCasosPruebas`, `OrdenesPruebas` y `casos-conflictos.spec.ts` (e2e).
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>` y una migración que quite el disparador `avisar_caso`.

## 2026-12-11 · Dos personas sobre el mismo trámite: se dice qué pasó y la pantalla se actualiza (#682, #684, #706)

- **Qué cambió:**
  - al tomar, soltar o trabajar un caso y al revisar un documento, un 409 muestra el detalle del servidor (antes, «La operación no es posible en el estado actual»), cierra el diálogo y vuelve a cargar el trámite;
  - si dos Directores deciden a la vez, el segundo lee «Otro Director ya firmó este trámite» y el botón desaparece;
  - al revisar un documento de un caso libre, sale «El caso estaba libre: ahora lo llevas tú»;
  - los conflictos de documentos se dicen sin nombres internos («Ese documento ya está aprobado»).
- **Por qué:** el aviso no decía qué había pasado y la pantalla seguía con datos viejos y botones que ya no servían.
- **Pruebas:** `casos-conflictos.spec.ts` (e2e).
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-10 · Dos Gestores ya no deciden uno encima del otro sobre la misma identidad (#678)

- **Qué cambió:**
  - **Revisión de la identidad:** la que manda «Validar», «Pedir corrección» o «Rechazar» ahora también cambia con cada envío y cada decisión, no solo al subir un documento. Columna nueva `seguridad.validacion_identidad.version` (migración 0116). La revisión es el último documento más esa versión.
  - **Decisión vieja:** quien decide sobre algo que ya cambió recibe 409. El mensaje es «Otro Gestor ya decidió sobre esta identidad; vuelve a revisarla», o «Los documentos cambiaron», si lo que cambió fueron los documentos.
  - **Pantalla:** `/personal/identidades` se recarga con el 409 para mostrar lo que se decidió.
- **Por qué:** lo encontró la segunda revisión de QA del 10 dic (#678, RF-CTA-13). Si un Gestor pedía corrección y otro, sin recargar, validaba, la cuenta quedaba validada y se mandaban dos correos contradictorios.
- **Pruebas:**
  - `CuentasPruebas.Rf_Cta_13_DosGestoresNoDecidenEncimaUnoDelOtro`: la segunda decisión da 409, la identidad sigue observada y sale un solo correo. Con la revisión nueva ya se puede decidir.
  - e2e `identidad-decision-doble.spec.ts`.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`. La columna `version` se queda en la base, sin efecto.
## 2026-12-11 · El editor valida el trazo aunque el mapa dibuje por software (#746)

- **Qué cambió:** la validación en vivo del trazo (`routes/personal/ordenes/$id.tsx`) espera 250 ms sin cambios con un temporizador, en vez de `useDeferredValue`. La e2e del sector rural previsto espera la respuesta de `/validar` antes de revisar la pantalla.
- **Por qué:** en el CI (teléfono, WebGL por software) la traza mostró que `/validar` nunca se pedía. El render diferido se reiniciaba sin fin mientras el mapa dibujaba, y las revisiones se quedaban en «pendiente». Le podía pasar también a una persona con un equipo lento.
- **Pruebas:** la e2e pasó 16 de 16 con `--repeat-each=8`, y el resto de `editor.spec.ts` pasa. «Proponer su perímetro» (línea 249) ya fallaba a veces con tres workers, con y sin este cambio.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-11 · La prueba del detalle 3D de edificios ya no falla a veces por un uuid nulo (#743)

- **Qué cambió:** `Rf_Map_07_DetalleMedioEnSatelitalDesdeZ16` busca el `uuid_publico` de la torre entre 4 096 candidatos (antes 256), espaciados ×10 000 por predio para que no choquen entre predios.
- **Por qué:** con `torre` solo sirve más o menos 1 de cada 48. Medido sobre 3 000 predios, 13 se quedaban sin candidato (0.43 %): la subconsulta daba `NULL` y la prueba fallaba en el CI según el predio que le tocara. Con 4 096, ninguno se queda sin candidato (el que menos tiene, 49).
- **Pruebas:** la misma prueba, sus 4 variantes, tres veces seguidas.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Solo toca la prueba.

## 2026-12-11 · Para ligar el predio de otra persona, el dueño tiene que aceptar (#638)

- **Qué cambió:**
  - en «Vincular predio», si la CURP o el RFC no son de quien lo pide, la API responde 202, le manda un correo al dueño y no muestra nada; el dueño acepta, rechaza o retira desde «Quién puede ver tus predios»;
  - quien fue rechazado espera 30 días para volver a pedirlo;
  - con los datos propios funciona igual que antes.
- **Por qué:** con una CURP ajena y el folio de un recibo (un papel que se presta o se pierde) se veía el predio de otra persona sin que se enterara. Se usa la misma regla que al seguir un predio ajeno (RF-MOR-03).
- **Límite:** si el dueño no tiene cuenta con identidad probada, nadie puede aceptar y el predio no se liga por esta vía.
- **Migración:** `0112_vincular_con_permiso.sql`. Los vínculos que ya existían se quedan.
- **Pruebas:** `Rf_Vin_01_ConDatosAjenosElDuenoDebeAceptar` y `mis-predios-mapa.spec.ts` (e2e).
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Las solicitudes pendientes se quedan en `padron.seguimiento` y no estorban.

## 2026-12-11 · El trámite dice «Pagado» hasta que se envía el trazo, y el Director ve qué espera oposición (#702)

- **Qué cambió:**
  - el alta, la fusión y la subdivisión se quedan en `pagado` al pagarse y pasan a `por_autorizar` cuando el Gestor envía el trazo; si el Director lo regresa, vuelven a `pagado`;
  - en el tablero del Director, «Trazos por autorizar» se llama «Órdenes por autorizar» y dice hasta cuándo se espera la oposición de un cambio de propietario (campo `orden.oposicion_hasta`);
  - al autorizar una fusión, la superficie del predio (`superficie_m2`) pasa a ser la del trazo.
- **Por qué:** el ciudadano leía «Por autorizar» antes de la visita y del trazo; el Director intentaba autorizar cambios que aún no se podían; y «Mis predios» mostraba la superficie del lote original.
- **Migración:** `0115_movimientos_por_trazar.sql` regresa a `pagado` lo que ya estaba pagado y sin trazo enviado, y deja que envíe su trazo el Gestor que lo hizo aunque otro lleve el caso (en la fusión y la subdivisión ya podía trazarlo).
- **Pruebas:** `OrdenesPruebas` (alta, fusión y cambio de propietario) e `inicio-personal.spec.ts` (e2e).
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Los trámites que la migración regresó a `pagado` se quedan así; con el código anterior habría que pasarlos a `por_autorizar` a mano.

## 2026-12-11 · El alta muestra el domicilio que se declaró y le pone límites (#689)

- **Qué cambió:**
  - mientras el predio no tenga calle oficial, `direccion` del trámite (detalle, «Mis trámites» y bandeja) es el domicilio que declaró quien pidió el alta;
  - `domicilio` lleva al menos 5 caracteres visibles y a lo más 200 (422);
  - en la fusión, la lista se llama «Tus otros predios»: son todos los del ciudadano, y si colindan lo comprueba el servidor al solicitar.
- **Por qué:** las altas salían como «— —» y no se distinguían; la API aceptaba 20 000 caracteres o puros espacios de ancho cero; y la lista llamaba colindantes a predios de otras colonias.
- **Pruebas:** la prueba del alta en `OrdenesPruebas` y `movimiento.spec.ts` (e2e).
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-11 · Movimientos: nadie se transmite a sí mismo, el folio acepta minúsculas y no se ofrecen acciones que se rechazan (#641)

- **Qué cambió:**
  - `POST /tramites/cambio-propietario` responde 422 en `transmite` si la CURP o el RFC son de quien lo pide;
  - el folio del recibo se busca en mayúsculas al ligar un predio (por CURP/RFC o por nombre);
  - `GET /predios/mios` trae `movimiento_folio`, y con una fusión, subdivisión o baja abierta la web muestra su folio en lugar de los botones.
- **Decisión:** en copropiedad, la baja la puede pedir cualquiera de los dueños, como hasta ahora. Solo procede por una causa administrativa (duplicado, error, vía pública o sentencia) y la autoriza el Director. Queda en la ERS (RF-MOV-05).
- **Pruebas:** `Rf_Mov_11_TransmiteSoloUnaParteYQuitaAccesos`, `Rf_Vin_02_VincularConCurpYFolio`, `Rf_Mov_03_LaFusionCierraElHuecoEntreVecinos` y e2e en `movimiento.spec.ts`.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-11 · El cambio de propietario con predial pendiente ya no se atora (#701)

- **Qué cambió:** al aprobar el último documento de un predio con adeudo, el Gestor recibe qué hacer: rechazarlo con ese motivo, que manda el trámite a observaciones y le avisa al solicitante (migración `0114_aviso_de_predial_en_cambio.sql`). La ventana «Cambio de propietario» avisa desde el inicio que el predial debe estar pagado. La regla queda en la ERS (RF-MOV-11).
- **Por qué:** el 409 decía solo «Hay predial pendiente» y el trámite se quedaba en revisión sin que nadie le dijera nada al comprador. Al pedirlo no se dice si *ese* predio debe, porque RF-MOV-11 no deja mostrarle datos de un predio ajeno.
- **Pruebas:** `OrdenesPruebas.Rf_Mov_11_ConPredialPendienteVaAObservaciones`.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>` y una migración que regrese `motivo_no_cambio` a la versión de 0048. No toca datos.

## 2026-12-11 · La fusión acepta vecinos separados por unos centímetros (#700)

- **Qué cambió:** la migración `0113_fusion_tolera_huecos.sql` agrega `cartografia.union_predios`, que une los predios y cierra los huecos de hasta 0.1 m sin encimarse con otros vecinos. La usan la regla de colindancia (`motivo_no_movimiento`), la unión que se le propone al Gestor y la validación del trazo (`DiferenciaConUnion`).
- **Por qué:** en la cartografía casi todos los predios quedan a 2–5 cm del vecino y solo se toleraba 1 cm: ninguna fusión pasaba de «Los predios no colindan».
- **Pruebas:** `OrdenesPruebas.Rf_Mov_03_LaFusionCierraElHuecoEntreVecinos` (3 cm: se fusiona y queda un polígono sin huecos; 15 cm: no colindan). Con la cartografía local, 600 pares de vecinos al azar: todos dan un solo polígono válido y sin traslapes.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>` y una migración que regrese `motivo_no_movimiento` a la versión de 0048. Lo ya fusionado no cambia.

## 2026-12-11 · Zonas y valores: la región de la manzana se deduce del polígono y el Director anula un valor futuro aprobado (#696)

- **Qué cambió:**
  - **Región de la manzana:** en `POST /valores/propuestas`, `objetivo` ya es opcional en una manzana; sin él, la API toma la región que cubre un punto del polígono (`PgTx.RegionDePoligono`). El diálogo «Nueva manzana» ya no pide la región.
  - **Anular un valor futuro:** `POST /valores/propuestas/{id}/anulacion` (`anular_valor`, Director con segundo factor reciente). Anula un valor de suelo o de construcción aprobado que aún no entra en vigor. La migración `0111` agrega el estado `anulada` (con quién, cuándo y por qué) y `catalogo.anular_propuesta`. Esta borra el valor futuro y alarga el anterior hasta donde llegaba el anulado, sin huecos.
  - **En la web:** el Director ve «Anular» en esas filas (`anulable` en `PropuestaValor`). El aviso de fecha al proponer sugiere pedir la anulación.
- **Por qué:** lo que quedó pendiente del #696. Había que elegir la región entre unas 150 sin mapa, y no había forma de corregir un valor futuro ya aprobado. Se anula de forma explícita, y no reemplazándolo al aprobar otro, para que aprobar en desorden dos propuestas no borre en silencio un valor aprobado.
- **Pruebas:**
  - `Rf_Val_01_ProponeElGestorYApruebaElDirector`: anulación de suelo y de construcción, permisos, lo que no se puede anular (vigente, ya anulada, sin aprobar), proponer de nuevo la misma fecha y la región deducida.
  - e2e en `valores-propuestas.spec.ts`.
- **Commit:** `3c336d92`
- **Cómo revertirlo:** `git revert <hash>` y una migración que quite `anular_propuesta`, las columnas `anulada_*` y `motivo_anulacion`, y el estado `anulada` (antes, pasar las anuladas a `rechazada`).

## 2026-12-11 · Capas del visor: cada casilla apaga lo suyo y dice si se ve a este zoom; leyenda y número de lote sin repetir (#718)

- **Qué cambió:**
  - «Lotes / Casas» apaga también los números y el contorno del lote seleccionado.
  - «Calles» se llama «Nombres de calles», como en Mis predios: el trazo de calles es del fondo.
  - Una casilla fuera de su rango de zoom se atenúa y dice «se ve al acercar» o «se ve al alejar».
  - Leyenda plegable con los colores por categoría.
  - La pista «Inclina el mapa…» sube sobre los créditos.
  - Migración `0110`: las teselas de predios traen la capa `numeros` desde z18, con un punto por lote (`ST_PointOnSurface`) solo en la tesela que lo contiene. El número de lote se rotula desde ahí.
- **Por qué:** QA de Pako del 10 dic. El número se repetía en los lotes partidos entre teselas, y las casillas no hacían nada fuera de su zoom.
- **Migración:** `0110`, porque la `0109` la usa el PR #736. Solo reemplaza `cartografia.mvt_predios`; no toca datos. Las teselas en caché se regeneran al reiniciar la API.
- **Pruebas:**
  - `Rf_Map_02_ElNumeroDeLoteSaleUnaVezEntreDosTeselas`: falla con la función de la 0072.
  - e2e de las casillas y la leyenda en `visor-mapa.spec.ts`.
- **Commit:** `9392c63f`
- **Cómo revertirlo:** `git revert <hash>` y una migración nueva con el cuerpo de `mvt_predios` de la 0072.

## 2026-12-11 · Editor y valores: el Director rechaza una OT abierta, la manzana se importa con vista previa y la fecha se valida al proponer (#696)

- **Qué cambió:**
  - **OT abierta o en trazo:** el Director ve «Rechazar» (`RechazarOrden`, sacado de `AccionesDirector`). El servidor ya lo permitía.
  - **Nueva manzana:** el `<input type="file">` se cambió por «Importar manzana (KML o CSV)», que abre `DialogoImportarTrazo` (ahora sin `ordenId` obligatorio), con vista previa y la opción de pegar el cuadro de construcción.
  - **Colonia y región:** en los diálogos de Zonas y valores se eligen con `ListaBuscable` (campo `buscable` de `DialogoFormulario`).
  - **Fecha:** `POST /valores/propuestas` responde 422 en `desde` si ya hay un valor aprobado que empieza ese día o después (`PgTx.UltimoInicioValor`). Antes, eso daba 409 hasta aprobar.
  - **Cambiar clasificación:** con la clave completa, el diálogo muestra la clasificación de hoy y el titular.
  - **Ficha:** dice de qué tipo es el exento («Exento · Bien municipal»).
- **Por qué:** QA de Pako del 10 dic. Un alta exenta abierta por error se quedaba atorada; el selector de archivo no parecía botón; 150 opciones sin buscador; la fecha fallaba hasta el final.
- **Queda fuera:** deducir la región de la manzana desde el polígono y corregir un valor futuro ya aprobado. Las dos necesitan cambiar el contrato de la API.
- **Pruebas:**
  - `Rf_Val_01_ProponeElGestorYApruebaElDirector` revisa el 422 al proponer y conserva el 409 de dos propuestas pendientes. Falla sin la corrección.
  - e2e en `editor.spec.ts`, `clasificacion.spec.ts` y el nuevo `valores-propuestas.spec.ts`.
- **Commit:** `36a6baf9`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-11 · Visor: el predio elegido queda en la parte libre del mapa, la ficha a la vista y el clic lejos acerca (#716)

- **Qué cambió:**
  - `MapaMunicipalDirector` recibe `margen` (lo que tapa el panel), como `MapaPredios`. Encuadra el predio en lo libre y solo da por «ya se ve» el lote que cabe ahí.
  - Antes de z16.5, un clic acerca el mapa a ese punto y el panel dice «Ya se ven los lotes…»; se quitó «z≥16.5» del texto.
  - Al elegir un resultado, el panel baja hasta la ficha.
  - «Buscar» sin texto ni filtros dice «Escribe una clave, calle, colonia o titular».
- **Por qué:** en el teléfono el panel tapaba el lote elegido; la ficha aparecía debajo de la lista sin moverse; un clic lejos y «Buscar» en vacío no hacían nada.
- **Pruebas:** cuatro e2e en `visor-mapa.spec.ts`, a 390 y 1280 px.
- **Commit:** `524b3988`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-11 · La búsqueda de predios encuentra la clave con espacios o guiones y «calle + número» (#717)

- **Qué cambió:** `FiltroPredios` (Core) da `PrefijoClave`, la clave sin separadores si el texto solo trae dígitos, espacios y guiones, y `CalleYNumero`, si el texto termina en un número (como «Magnolia 114» o «27B»). La búsqueda (`Infra/Postgres/Predios.cs`) usa el prefijo limpio y agrega la rama de calle con ese número de casa (`numero_postal`).
- **Por qué:** la clave como la muestra la ficha (`01 040 0001 65 …`) o con guiones daba «No se encontraron predios», y «Magnolia 114» comparaba el texto entero contra calle, colonia y persona.
- **Pruebas:** unitarias del filtro (12 casos) y `Rf_Map_04_BusquedaPaginadaDelPersonal` con la clave con espacios, con guiones y «calle + número». La de integración falla sin la corrección.
- **Commit:** `c32107f1`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-11 · Un carácter NUL en el texto da 422 «Hay caracteres no válidos» en toda la API, no 500 (#691)

- **Qué cambió:** el convertidor `TextoSinNul` (en las opciones JSON de toda la API) rechaza cualquier texto del cuerpo con `\u0000`: 422 con el campo donde viene y el mensaje «Hay caracteres no válidos». Un middleware hace lo mismo con la consulta (`?q=%00`).
- **Por qué:** PostgreSQL no acepta ese carácter en `text`; el inicio de sesión, el registro, la recuperación, la vinculación y el alta respondían 500. #651 solo lo había arreglado en el buscador de predios.
- **Pruebas:** `CaracterNulPruebas` (6): los cinco endpoints del issue y una consulta. Fallan sin la corrección.
- **Commit:** `d80104d6`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-10 · CI más rápido: e2e en 8 partes con 3 workers y la base de pruebas arranca mientras se compila

- **Qué cambió:**
  - Las e2e corren en 8 partes (antes 6), con 3 workers cada una (antes 2, la mitad de las 4 CPU del runner).
  - En el backend, la base de pruebas arranca en segundo plano al inicio, y el formato va después de compilar, con `--no-restore`.
- **Por qué:** las pruebas e2e suman unos 1 200 s y se reparten disparejas: la parte más lenta tardaba 163 s en pruebas contra 66 s la más rápida. El tiempo fijo de cada parte (dependencias, navegador y build) es de unos 30 s.
- **Pruebas:** el CI de este PR.
- **Commit:** `bd5ace65`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-10 · Pantallas del Gestor más ordenadas: bandeja por plazo, caso arriba y un solo historial (#685)

- **Qué cambió:**
  - **Bandeja:** cuatro columnas (Plazo, Folio y trámite, Estado, Lo lleva) que caben a 1280 px y en filas de tarjeta en el teléfono; el plazo se pinta en rojo a 3 días hábiles o menos. El filtro «Caso» pasa a pestañas arriba de la tabla (Míos, Libres, Devueltos, Todos; `PestanasCaso`).
  - **Detalle del trámite:** la barra del caso (estado, plazo y acciones: tomar, soltar, pedir documento, visita, rechazar) va arriba, fija al bajar en tableta y escritorio; en el teléfono, justo debajo del estado y no al final. Un solo «Historial» junta los pasos del trámite y los movimientos del caso. El Gestor ya no se repite en «Datos de la solicitud» mientras el caso está abierto.
  - **Cédula:** la captura va en su pestaña junto al expediente y abre primero cuando todo lo obligatorio ya está aprobado.
  - **Inicio del Gestor:** «Vencen pronto o ya vencieron» va primero; «Pendientes del equipo» cuenta casos libres e identidades por validar; «Mis casos abiertos» se ordena por plazo.
  - **Identidades:** cada tarjeta dice su estado y cuándo la mandó.
  - **Detalles:** el diálogo de motivo deja el espacio del error general bajo el campo (en el cotejo de la escritura quedaba un hueco arriba); «Consulta INE» no deja un panel vacío cuando no hay nada que mostrar.
  - «Revisión de documentos» del menú sigue siendo la bandeja filtrada por `en_revision`, con las mismas columnas.
- **Por qué:** lo encontró Pako en la segunda revisión de QA (#685). Quién decidió una identidad necesita la API: #721 (César).
- **Pruebas:** e2e `pantallas-gestor.spec.ts` (bandeja a 390 y 1280 px sin desplazamiento lateral, pestañas, barra del caso antes del historial y un solo historial, pestaña de captura, inicio del Gestor, identidades y el menú «Agregar predios» a 1280 px); se ajustaron `accesibilidad-personal`, `fases-bpmn`, `seguimiento-tramite`, `administrador-bandeja`, `caso-devuelto` e `inicio-personal`.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Estadísticas → Contribuyentes carga en 1.4 s en vez de cortarse a los 30 (#698)

- **Qué cambió:** `ContribuyentesPredialEstadisticas` (`Infra/Postgres/Estadisticas.cs`) arma una sola vez por petición los predios activos con su titular y su adeudo, en una tabla temporal que se borra al terminar la transacción. Las tres consultas del reporte (resumen, colonias y lista) leen de ahí. El titular de cada predio sale con un `DISTINCT ON (predio_id)` en vez de un `JOIN LATERAL … LIMIT 1` por predio.
- **Por qué:** con los 184 mil predios de Datagen, el LATERAL tomaba el índice de exclusión de `propietario_predio` (que empieza por `persona_id`) y cada consulta pasaba de 120 s: la API cortaba a los 30 con 408 y la pestaña nunca cargaba.
- **Pruebas:** `EstadisticasPruebas` (15). Con los datos de Datagen en local, `EXPLAIN ANALYZE` de la lista: antes se cancela a los 120 s, ahora 0.98 s. El endpoint completo (tabla + tres consultas): 1.4 s.
- **Commit:** `pendiente`
## 2026-12-10 · La API encuentra la llave de firma del `.env` aunque arranque desde la carpeta del proyecto (#699)

- **Qué cambió:** `FIRMA_LLAVE_PRIVADA_PATH` relativa (`./secrets/firma_dev.key`, la del `.env.example`) se busca primero desde el directorio de trabajo, como antes, y si ahí no está, desde la raíz del repo (la carpeta con `db/migrations`). Lo usan la API, el llavero, `catastro-api llave` (que ahora crea la llave nueva en la raíz) y el aviso de arranque, que además dice que `make llave` la crea.
- **Por qué:** `dotnet run --project` arranca en `backend/src/Catastro.Api`, así que la ruta del `.env` no encontraba la llave de la raíz: sin aviso claro no se emitían recibos, acuses ni cédulas, y firmar decía «No tienes una llave de firma vigente en el servidor».
- **Pruebas:** `RutaLlavePruebas` (5): desde el proyecto encuentra la de la raíz, la del directorio de trabajo sigue mandando, la absoluta no cambia y fuera de un repo se queda como viene. En local, la API con la ruta relativa dice «firma: llave lista».
- **Si ya tenías llave:** quien corrió `make llave` antes la tiene en `backend/src/Catastro.Api/secrets/`; se sigue usando esa.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-10 · La captura de la cédula rechaza construcciones vacías y estados fuera de la lista (#627)

- **Qué cambió:** `PUT /tramites/{folio}/captura` responde 422 si una construcción viene vacía (`null`) o si su estado de conservación o su terminación no están entre las opciones que ve el Gestor. Esas opciones son la lista de `EtiquetasCaptura` más los valores que ya tenían el predio o la captura guardada (datos viejos, como «Completa»).
- **Por qué:** una construcción `null` daba 500, y cualquier texto (incluso `<script>`) se guardaba y aparecía después como opción nueva en la captura.
- **Pruebas:** `OrdenesPruebas.Rf_Tra_11_CapturaDeLaCedula` manda los tres cuerpos malos, comprueba que den 422 y que no cambie lo guardado. Falla sin la corrección.
- **Commit:** `4620ec1b`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-10 · Un cargo devuelto en Openpay cancela su recibo y regresa el adeudo (#643)

- **Qué cambió:** cuando la conciliación (webhook, «Ya pagué» o la corrida periódica) ve que un cargo completado pasó a `refunded` en Openpay:
  - se cancelan el recibo y su documento, con el motivo «Cargo devuelto en Openpay»;
  - si la orden ya había abonado predial, esos bimestres vuelven a deber;
  - el folio del recibo deja de servir para vincular el predio.

  La migración 0106 permite que esa cancelación no tenga a una persona en `cancelado_por`; el motivo sigue siendo obligatorio.
- **Por qué:** lo encontró la revisión de QA del 10 dic (#643). Un reembolso hecho en el sandbox dejaba el recibo `vigente` en el verificador y el predial en $0.00, aunque la conciliación lo mostraba como discrepancia. La devolución hecha desde el sistema sí cancelaba el recibo.
- **Pruebas:**
  - `PagosPruebas.Rf_Pag_07_DevolucionEnOpenpayCancelaElReciboYRegresaElAdeudo`. Sin el arreglo, falla.
  - `Rf_Pag_07_RecuperaLaRespuestaPerdidaYDetectaLaDevolucionDeUnCargoAntiguo` ahora espera el recibo cancelado; antes fijaba el comportamiento viejo.
- **Commit:** `6e72e639`.
- **Cómo revertirlo:** `git revert <hash>` y volver a poner la restricción `cancelacion_justificada` de la 0001, después de revisar que ningún recibo quedó cancelado sin `cancelado_por`.
## 2026-12-10 · Colonias reales del INE: 205 con su contorno verdadero, en todo el municipio

- **Qué cambió:** `make datos` carga las colonias de `db/colonias/colonias.geojson`.
  - 195 son polígonos de la Base Geográfica Digital del INE (capa `COLONIA` de Veracruz, corte de febrero de 2021). Las otras 10 son orillas que el INE no dibuja, armadas con las localidades y el DENUE del INEGI.
  - Cubren las 5 463 manzanas sin traslaparse. `ColoniasReales.cs` ya no agrupa manzanas por k-means: valida el archivo, recorta cada colonia al municipio y asigna cada manzana a la que la contiene (o a la más cercana, si el ajuste a las calles la sacó).
  - Se quitan `osm_poligonos.geojson`, `osm_puntos.geojson` y `sepomex.csv`; el crédito del mapa pasa a «Colonias: INE e INEGI». Cómo se armó: `db/colonias/LEEME.md`.
- **Por qué:** OSM solo tenía el contorno de 36 colonias y el resto eran grupos de manzanas con nombres de SEPOMEX puestos por cercanía: el mapa mostraba colonias en lugares equivocados. Además, la licencia del catálogo de SEPOMEX no permite redistribuirlo.
- **Pruebas:** `ColoniasRealesPruebas` (lectura y validación del archivo, y que el del repo sea válido); `make datos` en una base limpia; `make test` completo.
- **Producción:** no cambia sola. `make datos` no regenera si ya hay datos; reasignar las colonias de una base con datos pide un paso aparte (y un respaldo antes).
- **Commit:** `48724124`
- **Cómo revertirlo:** `git revert` del commit; en local, `make borrar` y `make all` para volver a las colonias anteriores.
## 2026-12-11 · El personal tiene su propia Ayuda y la del ciudadano dice los requisitos reales (#686)

- **Qué cambió:**
  - **`/personal/ayuda`:** diez dudas del personal, sacadas de los flujos que existen: tomar, soltar y el reparto tras un día hábil; revisar documentos de un caso ajeno; «Cotejar escritura»; «Pedir documento»; rechazar un documento o el trámite; estados y los 15 días hábiles; validar una identidad (RENAPO y «cuenta previa»); un caso devuelto por el Director; y la «Verificación de seguridad».
  - **Botón de Ayuda:** en el backoffice lleva a `/personal/ayuda` sin salir de él y es el círculo de 48 px en todos los anchos; a 1280 px la palabra tapaba texto de los paneles. Fuera del backoffice queda como en #649.
  - **Ayuda del ciudadano:** los requisitos de la cédula salen de `FICHAS_SERVICIOS` (INE, acta y poder para morales, escritura y representación notariada); ya no pide predial, croquis ni fotos. «¿Tienen validez oficial?» ahora dice que no: es un prototipo académico con datos ficticios.
  - **Fichas de cédula y constancia:** quitan «Último recibo de predial pagado», que el catálogo dejó de pedir en las migraciones 0061 y 0074 (RF-DOC-04).
  - `PreguntaFrecuente` (`components/ayuda/`) es la pregunta que se abre, compartida por las dos Ayudas.
- **Por qué:** lo encontró Pako en la segunda revisión de QA (#686): la Ayuda del personal era la del ciudadano, sacaba al Gestor del backoffice y contradecía el sistema.
- **Pruebas:** e2e `ayuda-personal.spec.ts` (el botón del Gestor abre `/personal/ayuda` con el menú del backoffice; la Ayuda del ciudadano lista los requisitos del catálogo y no promete validez oficial). `marco-personal.spec.ts` y `flotantes-responsive.spec.ts` siguen el botón nuevo, con el círculo de 48 px a 1280 px en el backoffice.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · En un cambio de propietario se puede oponer más de una persona, y el plazo se respeta completo (#639)

- **Qué cambió:**
  - Cada dueño o vecino se opone una vez; antes, la primera oposición les cerraba el paso a los demás.
  - El Director no autoriza hasta que venza el plazo y todas las oposiciones estén resueltas a favor del comprador. Antes, resolver una bastaba para autorizar el mismo día.
  - El Director resuelve cada oposición por separado. El predio sigue en controversia mientras quede una; si una se resuelve a favor del propietario, el trámite se rechaza.
  - **API:** en `GET /ordenes-trabajo/{id}`, `oposicion` trae la lista `oposiciones`; `controversia` y `controversia/espera` aceptan `oposicion_id`, obligatorio si hay varias sin resolver.
- **Datos:** la migración 0108 pasa las oposiciones a `tramites.oposicion_presentada`; `tramites.oposicion` se queda con el plazo.
- **Por qué:** RF-MOV-02 y RF-MOV-09; lo encontró Pako en la revisión de QA.
- **Pruebas:** unitarias e integración `Rf_Mov_02_*`; e2e `oposiciones.spec.ts`.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>` no basta: la migración quita columnas. Hay que regresarlas con otra migración, y solo cabría una oposición por trámite.

## 2026-12-10 · Los plazos de oposición terminan a medianoche de México, no a las 18:00 (#640)

- **Qué cambió:**
  - La base calculaba «hoy» en UTC. Ahora usa `catalogo.hoy()`, la fecha en México (migración 0107): plazos de oposición, historial de propietarios, altas, bajas, valores vigentes y días restantes.
  - El historial de recibos del predial decide qué prescribió con la fecha de México.
- **Por qué:** el último día, después de las 18:00, se rechazaba la oposición y el Director ya podía autorizar; un cambio autorizado a esa hora quedaba con la fecha de mañana.
- **Datos:** las fechas de mañana que ya se guardaron no se corrigen.
- **Pruebas:** integración `Rf_Mov_02_ElPlazoTerminaAMedianocheDeMexico`, que además falla si algo en la base vuelve a usar `current_date`.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`; la función `catalogo.hoy()` puede quedarse.

## 2026-12-10 · El alta de un bien municipal, ejido o institución espera su trazo y se puede cancelar (#692)

- **Qué cambió:**
  - **Estados (ERS §14.3):** con el documento, el alta exenta pasa a `pagado` mientras el Gestor la traza, y a `por_autorizar` cuando envía el trazo. Si el Director lo regresa, vuelve a `pagado`. Antes saltaba a `por_autorizar` sin nada que autorizar.
  - **Documento:** el Director lo aprueba al autorizar el trazo y queda en el historial de revisiones (migración 0105).
  - **Cancelar:** el Gestor que la abrió la cancela desde el detalle mientras el trazo no esté con el Director; se cierran la orden y el borrador del predio. `cancelacion.puede` dice lo mismo que el servidor.
  - **Reparto:** las altas exentas no se reparten a otro Gestor.
  - **Pantalla:** sin «Cobros», sin «El ciudadano declaró» y sin los botones del caso que daban 403 a quien la abrió; el diálogo ya pide la colonia (opcional).
- **Datos:** la migración 0105 regresa a `pagado` las altas exentas atoradas en `por_autorizar` sin trazo enviado (CAT-2026-000031).
- **Por qué:** lo encontró Pako en la segunda revisión de QA.
- **Pruebas:** integración `Rf_Mov_10_*`; e2e `alta-exenta.spec.ts`.
- **Commit:** `86bec3b`.
- **Cómo revertirlo:** `git revert <hash>`; las altas que la migración regresó a `pagado` hay que pasarlas a mano.

## 2026-12-10 · CI más rápido: las e2e prueban el build y se reparten en 6

- **Qué cambió:**
  - En el CI, Playwright levanta `vite build` + `vite preview` en vez del servidor de desarrollo. En local sigue el de desarrollo.
  - Las e2e se reparten en 6 máquinas en vez de 4.
  - Se instala solo el Chromium sin interfaz.
  - Dos pruebas dependían del servidor de desarrollo y se corrigieron:
    - `consulta-ine` importaba `/src/lib/…` desde el navegador. Ahora toma la imagen unida del envío y se la da al diálogo del Gestor.
    - `recuadro-pago #490` pasaba por una carrera: leía el recuadro del expediente antes de navegar, y su fixture no tenía el evento `pagado` que pide la página de pago.
- **Por qué:** las partes de e2e tardaban de 4.5 a 6.5 minutos y eran lo más lento del CI. El servidor de desarrollo sirve cientos de módulos sueltos a cada contexto nuevo; el build, unos cuantos archivos. En local, la misma parte con 2 workers bajó de 8.3 a 5.9 minutos.
- **Pruebas:** la suite completa pasó contra el build (714 pruebas). `consulta-ine` y `recuadro-pago` pasan con los dos servidores.
- **Commit:** `729928b`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-11 · «Mi identidad» en el menú, con «Regresar», y su aviso en «Mis trámites» y en el inicio (#687)

- **Qué cambió:**
  - **Menú:** «Mi identidad» aparece en el menú principal de ciudadanos y personas morales.
  - **`/identidad`:** tiene «Regresar» (o «Mis predios» si se abrió directo). Ya enviada, la página dice qué sigue según el estado («Los revisa un Gestor y te avisamos por correo…», validada o rechazada) en vez de repetir «vincula uno… o valida tu identidad aquí».
  - **`AvisoIdentidad`:** también sale arriba de «Mis trámites» y en el inicio. En revisión dice «los revisa un Gestor y te avisamos por correo». Solo consulta la identidad con una sesión de ciudadano o persona moral; antes del cambio, ponerlo en el inicio habría pedido `/cuentas/identidad` también al personal (403).
  - **Mis trámites:** una página fuera de rango (`?pagina=99999`) lleva a la última válida en vez de decir «Aún no has solicitado trámites» y «Página 99999 de 1».
- **Por qué:** lo notó Pako en la segunda revisión de QA (#687): después de subir los documentos no había forma de regresar y el estado no se veía fuera de `/identidad`. La validación de identidad es un estado de la cuenta y no un trámite (sin folio, plazo ni cobro, RF-CTA-13), así que no va en la lista de trámites: va como aviso.
- **Pruebas:** e2e `identidad-navegacion.spec.ts`: el aviso de «Mis trámites» lleva a «Mi identidad» y «Regresar» vuelve; el menú tiene «Mi identidad»; el inicio muestra el aviso; el personal no lo ve ni consulta la identidad; `?pagina=99999` lleva a la página 1. `permisos-ui.spec.ts` ya cuenta «Mi identidad» en el menú del ciudadano.
- **Commit:** `0b08e64`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-11 · Conciliación y Zonas y valores muestran el estado y los botones sin desplazar la tabla (#695)

- **Qué cambió:**
  - **Conciliación** (`/personal/conciliacion`): de ocho columnas a cinco. «Trámite y cargo» junta el folio, el cargo de Openpay y el método; «Cobrado» lleva debajo el monto de la orden. «Motivo» tiene ancho mínimo y parte sus renglones, así que «Proponer solución» ya no se le encima. En teléfono cada cobro es una tarjeta con sus etiquetas.
  - **Zonas y valores** (`/personal/valores`): «Cambio» parte sus renglones y en teléfono cada propuesta es una tarjeta con Desde, Predios que cambian, Estado y los botones del Director.
- **Por qué:** lo encontró Pako en la segunda revisión de QA (#695). A 390 px solo se veía «Cambio» y quedaban fuera el estado y Aprobar, Devolver y Rechazar; a 1280 px la conciliación cortaba «Motivo» y escondía Aceptar y Devolver.
- **Pruebas:** e2e `tablas-personal.spec.ts`: a 390 y 1280 px los botones del Director de las dos pantallas caben en la ventana sin desplazar la tabla, «Proponer solución» no se encima sobre el motivo y el «Todo cuadra…» se lee completo en teléfono. Sin el arreglo fallan todas.
- **Commit:** `dc55999`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · «Mis predios» carga en milisegundos (#688)

- **Qué cambió:**
  - **Consulta:** «Mis predios» y su mapa buscan por llave primaria los predios de la cuenta (`cartografia.mis_predios_ids()`, migración 0104). Antes las políticas RLS obligaban a recorrer los 184 mil. RLS sigue decidiendo qué se ve: la función solo da candidatos. En local, `EXPLAIN ANALYZE` como ciudadano con 3 predios bajó de 4,454 ms a 8 ms.
  - **Sugerencias de vinculación:** la CURP se compara en su tipo y usa su índice (1,303 ms → 20 ms).
  - **Aviso «valida tu identidad»:** al vincular un predio se vuelve a consultar; antes se quedaba hasta recargar.
- **Ojo:** si cambia o se agrega una política de lectura de `cartografia.predio` para CIU o MOR, se cambia también `mis_predios_ids()`. Una prueba compara las dos.
- **Por qué:** lo encontró Pako en la segunda revisión de QA.
- **Pruebas:** integración `Rf_Vin_01_MisPrediosSonLosQueDejaVerRls`; e2e en `mis-predios-mapa.spec.ts`.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`; la migración 0104 se queda aplicada y no estorba.

## 2026-12-11 · Sin «Reintentar» en 404 y 403, el pago de un folio que no existe avisa y un doble clic pide un solo trámite (#650)

- **Qué cambió:**
  - **`ErrorConsulta`:** un 404 (no existe) o un 403 (no es tuyo) ya no ofrece «Reintentar», que no servía: repetir la consulta da lo mismo. Los demás errores (500, sin conexión) lo conservan.
  - **Pago** (`/mis-tramites/{folio}/pago`): si el trámite no carga, el aviso va en lugar de los pasos y del pago. Antes los 4 recuadros de pasos se quedaban en esqueleto para siempre.
  - **Doble clic:** `useEnvioUnico` (`lib/envio.ts`) es un candado que se cierra en el mismo clic; «Solicitar cédula catastral» y «Constancia de no adeudo» lo usan. `disabled={isPending}` no bastaba: TanStack Query avisa el cambio después del evento y el segundo clic llegaba con el botón activo, así que se pedían dos trámites. El backend ya rechaza el segundo desde #633; ahora la web ni lo manda.
  - **Campo de archivo en inglés:** los envíos de archivos del ciudadano (documentos, INE, verificador) ya usan su propio botón en español. Solo quedan nativos el «Importar archivo» del editor y la carga de manzanas en valores, en el backoffice. Su texto lo pone el navegador en el idioma de su interfaz: el Chromium sin interfaz de las pruebas siempre lo muestra en inglés, aun con `--lang=es-MX`.
- **Por qué:** lo encontró Pako en la revisión de QA.
- **Pruebas:** e2e `errores-y-envios.spec.ts`: expediente y pago con 404 y 403 sin «Reintentar» y sin esqueletos; un 500 en el pago deja reintentar; un doble clic en «Solicitar cédula catastral» manda una sola petición y el botón espera la respuesta. KAT-6 (`errores-consulta.spec.ts`) ahora va de 500 con reintento a 404 sin él.
- **Commit:** `f0d4b69`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Subidas con aviso claro, fichas de servicio desde el catálogo y «y copropietario» en el trámite (#636)

- **Qué cambió:**
  - Subidas: un envío de más de 16 MB (Kestrel lo corta con 413) responde «El archivo debe pesar hasta 15 MB» en lugar de «No se pudo leer el envío», y uno vacío dice «El archivo está vacío; elige otro» en lugar de «Solo se aceptan PDF, JPG o PNG». El expediente del trámite usa la misma lectura del envío que «Mi identidad» (`Subida.Leer`), y la web avisa del archivo vacío antes de subirlo.
  - `GET /tramites/requisitos?tipo=…` (público): los documentos que el catálogo pide hoy para un tipo de trámite, sin los que dependen del motivo ni los que el sistema consulta solo. Las fichas de `/servicios/{tipo}` y la pregunta de requisitos de la Ayuda los listan de ahí (`DocumentosDelCatalogo`); en `lib/fichas-servicios.ts` solo queda lo que no es un documento.
  - RF-VIN-04: en la cédula y la constancia de un predio en copropiedad, el titular del trámite (detalle, listas y acuse) lleva «y copropietario(s)», como la ficha.
- **Por qué:** issue #636 (RF-DOC-01, RF-DOC-04, RF-VIN-04).
- **Fuera de este cambio:** «Reintentar» en un 404 ya lo quitó Kat en #650; la alta exenta atorada es de Pako; aceptar un `%PDF-` seguido de basura queda igual (revisar el final de cada formato rompería los archivos de prueba de todo el backend).
- **Toca archivos de otros:** `Dominio/Cuentas/Identidad.cs` (César: el aviso de 15 MB en `Subida.Leer`), `lib/fichas-servicios.ts`, `routes/_publico/servicios.$tipo.tsx`, `routes/_publico/ayuda.tsx`, su prueba unitaria, `e2e/portada.spec.ts` y `e2e/ayuda-personal.spec.ts` (Kat: la lista de documentos sale del catálogo; el diseño no cambia).
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Sin migración.

## 2026-12-11 · En celular y tableta, Ayuda, los créditos del mapa y el aviso del editor ya no tapan contenido (#649)

- **Qué cambió:**
  - **Botón de Ayuda:** sigue flotando abajo a la derecha (#323), pero en teléfono es solo el ícono, un círculo de 48 px; desde 640 px conserva la palabra «Ayuda». En el backoffice la pantalla deja espacio abajo para que lo último suba por encima del botón, y en teléfono el pie «PROTOTIPO…» se aparta a su izquierda.
  - **Créditos del mapa:** `plegarCreditos` (`components/mapa/creditos.ts`) pliega los créditos en su «i» la primera vez que aparecen si el mapa mide 640 px o menos. MapLibre los dejaba abiertos hasta arrastrar el mapa y en teléfono tapaban cerca del 40 %. Aplica a todos los mapas; el selector de punto (#523) los pliega siempre, como antes.
  - **Editor:** las herramientas, «Ver el trazado» y Plano/Satelital van en un renglón que deja libre la columna de acercar; si no caben, el fondo baja. El aviso de la orden («Abierta · Sin manzana todavía») va en su propio renglón y ya no queda debajo de Plano/Satelital. Lo vacío de ese renglón deja pasar los clics al mapa.
  - **Tabla de vértices:** un solo contenedor con scroll en los dos sentidos y el encabezado fijo. Antes la barra horizontal quedaba al fondo del scroll vertical y en teléfono la Longitud se veía cortada.
- **Por qué:** lo encontró Pako en la revisión de QA a 360, 768 y 1280 px.
- **Pruebas:** e2e `flotantes-responsive.spec.ts`: a 360, 768 y 1280 px el aviso y las herramientas del editor no se enciman con Plano/Satelital ni con los botones de acercar; los créditos empiezan plegados en un mapa angosto y la «i» los abre; la tabla de vértices se desliza de lado hasta la columna de quitar; en teléfono Ayuda mide 48 × 48 y no tapa lo último de la pantalla ni el pie.
- **Commit:** `942cc76`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · El cotejo de la escritura ya no se traba en «El motivo es obligatorio» (#675)

- **Qué cambió:**
  - `Situacion.Observaciones` (Core) incluye lo obligatorio que falta («Carta poder: falta entregarlo») y usa el nombre del documento en lugar de su clave, también en lo rechazado. Si todo se revisó sin rechazos pero falta un obligatorio (se agregó un requisito con el trámite abierto, la carta poder se volvió obligatoria), el trámite pasa a «con observaciones» con ese motivo en lugar de responder 422.
  - Web: `DialogoMotivo` acepta `campo`, el nombre con que la API llama al texto (`titular_documento` en el cotejo). Solo ese error va debajo del campo; cualquier otro, como un `motivo` que el diálogo no pide, va arriba del formulario.
- **Por qué:** issue #675 (RF-DOC-05, RF-DOC-06). Con el nombre correcto, el diálogo del cotejo mostraba «El motivo es obligatorio» debajo del titular y no dejaba avanzar.
- **Pendiente de decidir con el equipo:** guardar el nombre cotejado en la revisión del documento y si el diálogo debe mostrar el nombre esperado.
- **Toca archivos de otros:** `components/datos/DialogoMotivo.tsx` (prop opcional `campo`, compatible; los demás diálogos se comportan igual).
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Sin migración.

## 2026-12-10 · Siempre queda un Administrador activo (#626)

- **Qué cambió:** antes de quitarle el rol de Administrador a una cuenta, bloquearla o darla de baja, se revisa con un candado (`pg_advisory_xact_lock`) que no sea el único Administrador activo. Si lo es, la respuesta es 409: «Es el único Administrador activo; antes de …, asigna el rol a otra cuenta».
- **Por qué:** lo encontró la revisión de QA del 10 dic (#626). Dos administradores que se quitaban el rol el uno al otro al mismo tiempo recibían 204 los dos, y no quedaba ningún Administrador.
- **Pruebas:** `UltimoAdministradorPruebas.DosAdministradoresNoSeQuitanElRolAlMismoTiempo`: uno da 204 y el otro 409. Sin el arreglo, falla. Corre sin otras clases a la vez, porque aparta a los demás administradores mientras dura.
- **Commit:** `106fdb7`.
- **Cómo revertirlo:** `git revert <hash>`. No hay migración.

## 2026-12-10 · Tarifas: cancelar una versión programada, ponerle fin a un concepto y montos que caben (#625)

- **Qué cambió:**
  - `DELETE /tarifas/{id}` cancela una versión que todavía no entra en vigor. La versión anterior del concepto vuelve a quedar como estaba antes de publicarla. Con la migración 0102, el trigger deja borrar solo las versiones futuras, y la bitácora registra también los borrados.
  - `POST /tarifas/{id}/fin` con `ultimo_dia` le pone fin a una versión que no lo tiene: después de ese día el concepto deja de sumarse a los cobros nuevos.
  - Al publicar, el mismo concepto con otras mayúsculas o espacios toma la forma ya registrada: es una versión más, no un renglón nuevo en el cobro.
  - Un monto que no cabe en `numeric(12,2)` es 422 en `monto` (antes, 500).
  - En `/personal/tarifas`, cada fila programada tiene «Cancelar versión» y cada una sin fin tiene «Ponerle fin».
- **Por qué:** lo encontró la revisión de QA del 10 dic (#625). Una tarifa con la fecha o el monto equivocados no tenía arreglo: la versión correcta chocaba con la equivocada (409) y no había forma de borrarla ni cerrarla. Un concepto con otra mayúscula agregaba para siempre un renglón al cobro de cada trámite de ese tipo.
- **Pruebas:**
  - `AdministracionPruebas.Rf_Adm_01_TarifaFuturaSeCancelaYUnConceptoSeCierra`.
  - e2e `tarifas.spec.ts`.
  - Contrato: `cancelar_tarifa` y `cerrar_tarifa` en `docs/api/openapi.json`, con el cliente regenerado.
- **Commit:** `c8d64c6`.
- **Cómo revertirlo:** `git revert <hash>` y volver a correr la definición de `catalogo.fn_tarifa_historial` de la 0008. Quitar el `GRANT DELETE` y el `DELETE` del trigger `aud_tarifa`.

## 2026-12-10 · Los casos solo van a Gestores que ya entraron y pueden revisar (#624)

- **Qué cambió:** con la migración 0101, el reparto automático, la reasignación y la lista de `/casos/gestores` solo consideran a quien cumple las tres condiciones (`tramites.atiende_casos`):
  - su cuenta está verificada;
  - ya inició sesión alguna vez;
  - su rol tiene `documento:revisar:todos`.
- **Por qué:** lo encontró la revisión de QA del 10 dic (#624).
  - Un Gestor recién dado de alta, con la invitación pendiente, recibía el siguiente caso del reparto, porque nunca había recibido uno. Si su invitación vencía, el caso se quedaba ahí.
  - Un rol personalizado con base GES sin el permiso de revisar recibía casos por reasignación y luego no podía ni soltarlos (403).
- **Pruebas:** `RepartoCasosPruebas.SoloRecibeCasosQuienYaEntroYPuedeRevisar`: ninguno de los dos sale en la lista, la reasignación da 422 en `gestor` y el reparto no les da nada. Sin la 0101, falla. En `RepartoCasosPruebas`, el ayudante `Activos` ahora también abre una sesión.
- **Commit:** `34a8481`.
- **Cómo revertirlo:** `git revert <hash>` y volver a correr las definiciones de la 0052 (`repartir_casos`) y la 0086 (`reasignar_caso`, `gestores_activos`).

## 2026-12-10 · Volver a registrarse con la CURP de una cuenta dada de baja lleva a reactivarla (#619)

- **Qué cambió:**
  - **Registro:** con la CURP de una cuenta dada de baja, el campo dice «Esta CURP es de una cuenta dada de baja. Enviamos al correo de esa cuenta un enlace para pedir que la reactiven.» Al correo de esa cuenta le llega el enlace de reactivación (#592), en lugar de «ya tienes cuenta, recupera tu contraseña».
  - **Validación de identidad:** si la identidad ya es de una cuenta dada de baja, la validación responde «Esa identidad es de una cuenta dada de baja; la persona debe pedir que la reactiven con el correo de esa cuenta», en vez de «hay que entrar con ella o recuperarla». Migración 0100.
- **Decisión:** no se libera la identidad para una cuenta nueva: los predios, trámites y recibos son de esa persona y siguen en la cuenta vieja. El camino es reactivarla. Así no quedan dos cuentas sobre la misma persona.
- **Por qué:** es el caso que preguntó el profe (#619): darse de baja y volver a registrarse. Desde el #606 el registro se detenía con «ya está registrada, recupera tu contraseña», que no sirve en una cuenta dada de baja.
- **Pruebas:** `ReactivacionPruebas.RegistrarseOtraVezConLaCurpDeUnaCuentaDadaDeBajaLlevaAReactivarla`.
- **Commit:** `a0fc68e`.
- **Cómo revertirlo:** `git revert <hash>`. La 0100 solo redefine `seguridad.probar_identidad`; revertirla es volver a correr la definición de la 0083.

## 2026-12-10 · Pagos: dos SPEI a la vez ya no dejan dos CLABE vivas (#642)

- **Qué cambió:** los cargos de un trámite se crean de uno en uno, con un candado de sesión de PostgreSQL por folio (`pg_advisory_lock`) en una conexión aparte. El candado se toma antes de revisar si hay una referencia viva y se suelta después de registrar el cargo. No deja ninguna transacción abierta mientras se llama a Openpay.
- **Por qué:** lo encontró la revisión de QA del 10 dic (#642). Cinco pagos en paralelo daban dos SPEI con el mismo `order_id` en Openpay; el sandbox no rechaza el repetido. Si el ciudadano pagaba las dos CLABE, se cobraba doble.
- **Pendiente:** cancelar en Openpay las referencias que sigan vivas cuando la orden se paga por otro método. La pasarela no tiene esa operación; queda en el issue.
- **Pruebas:** `PagosPruebas.Rf_Pag_03_SpeiEnParaleloDejaUnaSolaReferencia`: 5 SPEI a la vez dan la misma referencia. Sin el candado, falla.
- **Commit:** `bcdf497`.
- **Cómo revertirlo:** `git revert <hash>`. No hay migración.
## 2026-12-10 · La búsqueda por calle de `Rf_Map_04` ya no recibe predios de otras pruebas

- **Qué cambió:** la calle de prueba de `PrediosPruebas.Rf_Map_04` pasa al mismo cuadro de 10 m, lejos de la ciudad, donde ya estaba su colonia (#572, #651).
- **Por qué:** con la calle en el centro, los predios que otras pruebas activan cerca la tomaban como frente, y la búsqueda por calle daba 4 en vez de 3. Falló así el CI de `develop` al fusionar el #660.
- **Pruebas:** `PrediosPruebas`, 28 de 28.
- **Commit:** `dad4765`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Una ráfaga de contraseñas ya no brinca el bloqueo de cuenta (#620)

- **Qué cambió:** al iniciar sesión, el usuario se vuelve a leer con su fila bloqueada (`FOR UPDATE`) antes de revisar el bloqueo y la contraseña. Los intentos simultáneos de una cuenta se forman, y cada uno ve los fallos y el bloqueo que dejó el anterior.
- **Por qué:** lo encontró la revisión de QA del 10 dic (#620). Con 60 contraseñas en paralelo se evaluaban 23, y en una ráfaga de 12 malas y la buena, la buena entraba (RF-CTA-06). #206 había arreglado que se perdieran fallos, pero el bloqueo se seguía revisando sobre una lectura vieja.
- **Pruebas:** `CuentasPruebas.Rf_Cta_06_RafagaEnParaleloEvaluaSoloCinco`: 30 malas a la vez evalúan exactamente 5 y luego la buena da 401. Sin el arreglo, falla.
- **Commit:** `7a34ebd`.
- **Cómo revertirlo:** `git revert <hash>`. No hay migración.
## 2026-12-10 · Un doble clic ya no crea dos trámites del mismo predio (#633, #637)

- **Qué cambió:**
  - Pedir cédula, no adeudo, fusión, subdivisión, baja o cambio de propietario toma un candado por predio (`pg_advisory_xact_lock`) dentro de la transacción, antes de revisar si ya hay uno abierto.
  - En fusión y subdivisión los predios se bloquean en orden de id, para que dos solicitudes con los mismos predios no se esperen entre sí.
  - El cambio de propietario se bloquea por clave catastral.
- **Por qué:** lo encontró la revisión de QA del 10 dic.
  - Dos solicitudes iguales a la vez (doble clic, dos pestañas) pasaban las dos la revisión de «ya hay uno abierto» antes de que existiera alguno, y se creaban dos trámites con dos cobros (#633, #637).
  - De paso: las colonias de prueba de `EstadisticasPruebas` se mueven lejos de la ciudad (como en #572). Con un cuadro de 5 km junto al centro, los predios que otras pruebas activan en paralelo caían ahí y `Rf_Est_01_02_03` fallaba a veces.
- **Pruebas:**
  - `OrdenesPruebas.SolicitudesSimultaneasCreanUnSoloTramite`: 6 cédulas, 5 bajas y 4 cambios de propietario a la vez dan un 201 y lo demás 409. Sin el candado, falla.
- **Commit:** `77d1c64`.
- **Cómo revertirlo:** `git revert <hash>`. No hay migración.

## 2026-12-11 · Un id inválido en la URL muestra 404 dentro del backoffice (#648)

- **Qué cambió:**
  - **Rutas con `$id`:** `/personal/ordenes/$id` y `/personal/usuarios/$id` validan el id con `idDeRuta` (`lib/parametros.ts`). Si no es entero positivo (`abc`, `-1`, `0`, `1.5`) lanzan `notFound()` y se ve «No encontramos esta página». Antes, el `params.parse` lanzaba un error, salía `PathParamError` en la consola y la pantalla «Algo salió mal» (500) en el marco público.
  - **Dentro del backoffice:** cada ruta con `$id` tiene su propio 404, que va en el lugar de la pantalla, y `/personal` tiene el suyo para las rutas que no existen (como `/personal/no-existe`). Así el aviso se ve con la barra y el menú del personal, una sola vez. Sin el 404 de la ruta hija, el `notFound()` subía a `/personal` y su aviso reemplazaba el marco completo.
  - **Las demás rutas con parámetro ya estaban bien:** `servicios.$tipo` ya lanzaba `notFound()`, `error.$codigo` cae en 404, `v.$uuid` limpia el código y los `$folio` no validan: un folio que no existe lo contesta la API y la pantalla lo dice.
- **Por qué:** lo encontró Pako en la revisión de QA.
- **Pruebas:** e2e `parametro-invalido.spec.ts`: las URL del issue y otras con id inválido muestran 404 con el menú del personal y sin `PathParamError`; un id válido sigue abriendo la ficha.
- **Commit:** `7198b60`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-11 · Las pantallas del personal sin permiso mandan a «Sin permiso» (#647)

- **Qué cambió:**
  - **Pantallas del personal:** abiertas por URL sin su permiso, ahora mandan a `/error/403` en vez de armarse con «No tienes permiso para esta operación» adentro, botones CSV y PDF y un «Reintentar» que no servía. Con eso el Gestor ya no ve «Nueva cuenta de personal».
  - **Cada una pide el mismo permiso que su API:** estadísticas (`estadistica:ver:todos`), bitácora (`bitacora:leer:todos`), catálogos y tarifas (`catalogo:administrar:todos`), usuarios, ficha de usuario y roles (`usuario:administrar:todos`), trabajos (`trabajo:administrar:todos`), webhooks (`webhook:leer:todos`), zonas y valores (proponer o autorizar), identidades (`identidad:validar:todos`), bandeja y expediente (`tramite:ver:todos`) y orden de trabajo (los cinco permisos de `OrdenesModulo.Ver`, en `PERMISOS_ORDENES`). La lista de órdenes acepta además abrir o autorizar altas exentas y validar identidades, porque ahí también se hacen esas tareas (`PERMISOS_LISTA_ORDENES`).
  - La bandeja, las órdenes y la ficha de usuario no estaban en el issue, pero tenían el mismo problema.
  - **Pruebas que simulaban sesiones irreales:** `estados-personal` usaba permisos que no existen (`usuario:ver:todos`, `catalogo:ver:todos`…) y `reasignar-caso` abría el expediente sin `tramite:ver:todos`, que la API exige. Ahora usan permisos reales.
- **Por qué:** lo encontró Pako en la revisión de QA. Así ya lo hacían conciliación y el visor catastral.
- **Pruebas:** e2e `permisos-pantallas-personal.spec.ts`: cada ruta con un rol sin permiso termina en `/error/403` (Gestor, Director, Administrador y un rol creado sin trámites), y con permiso se abre, incluida la lista de órdenes solo con permisos de altas exentas o de identidades. Suite e2e completa en local.
- **Commit:** `11b3a35`.
- **Cómo revertirlo:** `git revert <hash>`.
## 2026-12-10 · Antes de enviar el expediente, el ciudadano cambia o quita lo que subió (#635)

- **Qué cambió:**
  - En «recibido», lo que sube el solicitante queda en «pendiente» (la web dice «Sin enviar») y ya no en «en revisión manual». Pasa a revisión hasta que lo envía con «Enviar a revisión».
  - Mientras tanto lo puede **reemplazar** (subir otro del mismo tipo borra el anterior y queda solo el último) o **quitar**: `DELETE /tramites/{folio}/documentos/{id}`, con botón «Quitar» en el renglón. El archivo que sobra lo borra `limpiar_archivo`.
  - Ya enviado, o en lo que abre el Gestor de oficio, todo sigue como antes: se sube directo a revisión y no se quita.
  - Migración **0103**: políticas `documento_envio` (el solicitante pasa sus documentos a revisión al enviar) y `documento_quitar` (borrar solo lo propio en «pendiente» de un trámite en «recibido»), la bitácora registra también los borrados, y los documentos de trámites que siguen en «recibido» vuelven a «pendiente».
- **Por qué:** issue #635 (RF-DOC-01, RF-DOC-02). Si el ciudadano subía el archivo equivocado, el documento quedaba «en revisión» sin que nadie lo hubiera mandado y la única salida era cancelar y empezar de nuevo.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. La 0103 se queda: antes de revertir, pasar a `en_revision_manual` los documentos en «pendiente» de trámites en «recibido», porque con el código anterior el envío no los mueve.

## 2026-12-10 · Datos sintéticos: el bimestre en curso ya no trae recargos (#646)

- **Qué cambió:** Datagen contaba el bimestre en curso (2026-6, que vence el 31 dic) como un bimestre de atraso y le ponía 2 % de recargo. Ahora el atraso del último bimestre es 0, y cada bimestre anterior lleva un bimestre menos de recargo que antes.
- **Por qué:** lo encontró la revisión de QA del 10 dic (#646). En la base había 36,885 bimestres 2026-6 con recargo antes de vencer (RF-PAG-09).
- **Pruebas:** `DatagenPruebas.ReservadosYAdeudo`: el último bimestre sin recargo y el anterior adeudado con recargo.
- **Commit:** `2c4a6dc`.
- **Cómo revertirlo:** `git revert <hash>`. Solo cambia las bases que se generen después; las que ya tienen datos se quedan igual.

## 2026-12-10 · Sin acceso al predio, la cédula o la constancia se cancela (#634)

- **Qué cambió:** al subir un documento, enviar a revisión o pagar una cédula o una constancia, se revisa que quien la pidió siga viendo el predio. Si le retiraron el seguimiento o el predio cambió de dueño, el trámite pasa a «cancelado» con el motivo «Quien lo pidió ya no tiene acceso al predio» (evento nuevo `PerderAcceso`, del sistema) y la respuesta es 404. Aplica antes de pagar; lo ya pagado no se cancela solo. Se documenta en la ERS (§8.1).
- **Toca archivos de otros:** una llamada en `Dominio/Pagos/Servicio.cs` (Jessica), antes de crear el cargo. Movimientos y cambio de propietario (Eve) no cambian.
- **Por qué:** issue #634. Antes seguían abiertos y aceptaban documentos.
- **Pruebas:** `Tramite_634_SinAccesoAlPredioSeCancela` y `Tramite_634_PagadoNoSeCancelaSolo`.
- **Commit:** `8165c73`
- **Cómo revertirlo:** `git revert <hash>`. No hay migración.

## 2026-12-10 · Editor: vértices inválidos, salir sin guardar y vértices en línea (#652)

- **Qué cambió:**
  - **Tabla de vértices:** si se escribe algo que no es una coordenada (`abc`, `NaN`, `99999`, `-1e400`), la celda vuelve al valor anterior y avisa debajo de la tabla. Antes se quedaba con el texto mientras el mapa y el área usaban el valor viejo. Acepta coma decimal.
  - **Salir sin guardar:** con cambios al trazo que no se han guardado, salir del editor (enlace, Atrás o cerrar la pestaña) pide confirmación: «Seguir editando» o «Salir sin guardar». El servidor solo guarda trazos válidos, así que antes el trazo a medias se perdía sin avisar.
  - **Importar:** tres o más vértices casi en línea (menos de 1 m²) dicen «Los vértices están casi en línea: el trazo no encierra un área.», en vez de pasar en el cliente y que el servidor dijera «se cruza consigo mismo».
- **Por qué:** lo encontró la revisión de QA del 10 dic (#652).
- **Pruebas:**
  - e2e `editor.spec.ts`: vértice inválido, «Seguir editando» y «Salir sin guardar».
  - Unitaria en `importar-trazo.test.ts`.
- **Commit:** `02a16f2`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Estadísticas de trámites con rango de fechas y sin cancelados en los tiempos (#653)

- **Qué cambió:**
  - **Rango de fechas:** la pestaña Trámites tiene «Solicitados desde» y «Hasta» (RF-EST-06). La API ya los aceptaba; ahora también las descargas CSV y PDF llevan el rango.
  - **Tiempos de atención:** la mediana y el promedio solo cuentan los trámites emitidos, rechazados o vencidos. Los cancelados se cerraban sin atención y dejaban la mediana en 0 días.
  - **Servicios por colonia:** la clave de cada renglón es `colonia_id`. Las colonias con el mismo nombre (La Esperanza, Francisco Villa…) se distinguen por su número de predios, y la consola ya no avisa de claves repetidas.
  - **Contrato:** se corrigieron acentos rotos («Tr?mites», «padr?n», «omisi?n»…) en las descripciones de `docs/api/openapi.json`, y se regeneró el cliente.
- **Por qué:** lo encontró la revisión de QA del 10 dic (#653).
- **Pruebas:**
  - `EstadisticasPruebas.Rf_Est_06`: el cancelado no cuenta; mediana y promedio de 1.5.
  - e2e `estadisticas.spec.ts`: rango inválido, aplicar, quitar y enlaces de descarga.
- **Commit:** `08a2556`.
- **Cómo revertirlo:** `git revert <hash>` y `make openapi`.
## 2026-12-10 · Textos del editor y de valores, y 404 con problem+json (#654)

- **Qué cambió:**
  - **Importar trazo:** el traslape ya no se dice dos veces, y con un solo trazo los avisos empiezan con mayúscula («El polígono se cruza consigo mismo.», «El trazo tiene menos de 3 vértices distintos.»).
  - **Editor:** el Director ya no ve «No puedes autorizar tus propios trazos»; ve «Revisa el área y las revisiones antes de autorizar el trazo».
  - **Valores:** las propuestas de servicios dicen «con energía eléctrica» o «sin alumbrado», con los nombres de Estadísticas.
  - **API:** una ruta que no existe, o un id que no cumple la restricción (`/ordenes-trabajo/abc`), responde 404 con `application/problem+json` en vez de un cuerpo vacío (`UseStatusCodePages`).
- **Por qué:** lo encontró la revisión de QA del 10 dic (#654).
- **Pruebas:**
  - `OrdenesPruebas.RutaInexistenteDaProblemJson`.
  - Unitaria en `importar-trazo.test.ts`.
- **Commit:** `59c8d43`.
- **Cómo revertirlo:** `git revert <hash>`.
## 2026-12-10 · El buscador de predios no distingue acentos y el visor avisa y pagina (#651)

- **Qué cambió:**
  - **Sin acentos:** «Garcia», «Hernandez» o «Malecon» encuentran «García», «Hernández» y «Malecón», en titular, calle y colonia. La migración `0099` agrega `cartografia.sin_acentos(text)` con `translate()`, sin la extensión `unaccent`, para no pedir superusuario al migrar.
  - **Validación de `q`:** hasta 100 caracteres y sin caracteres de control. Antes, `q=%00` daba 500 y 3,000 caracteres tardaban unos 2 s; ahora dan 422 en `campos.q`.
  - **Visor:**
    - con menos de 3 letras avisa en vez de no hacer nada;
    - «Ver más resultados» de 10 en 10, hasta 100;
    - la búsqueda queda en la URL (`?q=`), así que sobrevive a recargar.
- **Por qué:** lo encontró la revisión de QA del 10 dic (#651).
- **Pruebas:**
  - `PrediosPruebas.Rf_Map_04` busca sin acentos y con acentos de más, y `q=a%00b` da 422.
  - Unitarias de `FiltroPredios` en `Catastro.Core.Tests`.
  - e2e `visor-mapa.spec.ts` (búsqueda corta, URL y «Ver más»).
- **Commit:** `68323af`.
- **Cómo revertirlo:** `git revert <hash>` y `make openapi`. La función de la `0099` se queda; no estorba.

## 2026-12-10 · El registro avisa si el correo, la CURP o el celular ya tienen cuenta (#606)

- **Qué cambió:**
  - **Correo con cuenta:** la pantalla de registro lo dice en el campo («Este correo ya está registrado en otra cuenta…»), no se crea otra y a la dueña le llega «Ya tienes una cuenta». Si esa cuenta está dada de baja, le llega el enlace para pedir la reactivación (#592).
  - **CURP ya probada por otra cuenta:** igual, en el campo de la CURP, y a la dueña le llega «Intentaron crear otra cuenta con tu CURP».
  - **CURP solo declarada (sin probar):** el registro sigue (RF-CTA-13: nadie aparta una CURP ajena), pero la pantalla lo señala y a la otra cuenta le llega el aviso.
  - **Persona moral:** la CURP del representante no cuenta.
  - **Celular o RFC con cuenta:** tampoco dejan seguir; la pantalla lo dice en su campo para que se escriba otro. No se manda correo. El RFC cuenta igual el de la persona física que el de la empresa.
  - **API:** `POST /cuentas` responde 422 con `campos.correo`, `campos.curp`, `campos.celular` o `campos.rfc`. `CuentaCreada` trae `curp_en_otra_cuenta`.
  - **ERS:** RF-CTA-01 y RF-CTA-13 lo dicen.
  - **Formularios:** `aplicarErrorApi` pone el foco solo en el primer campo con error de la API. Antes lo ponía en cada uno, y al pasar al siguiente el anterior se revalidaba y perdía su error.
- **Por qué:** lo pidió el profe. Antes el registro respondía igual exista o no el correo, para no revelar qué cuentas existen. Lo de la CURP solo declarada se decidió con Eve para que un impostor no pueda bloquearle la cuenta a la dueña. Lo toma Eve con el acuerdo de César.
- **Pruebas:**
  - `CuentasPruebas` (nueva `Registro_CurpCelularYRfcRepetidos`; ajustadas RF-CTA-01, 02, 13 y la del RFC repetido, que antes esperaba 201), `ReactivacionPruebas` y `CorreosCuentaPruebas`: 107 de 107 con identidad, administración y contrato. Las pruebas que registran usan `Escenario.CelularUnico()`.
  - e2e `registro-duplicados.spec.ts` (con axe), `acceso` y `accesibilidad-publico`.
- **Commit:** `94132a0` (2 commits).
- **Cómo revertirlo:** `git revert <hash>`; el registro vuelve a responder igual exista o no la cuenta.

## 2026-12-10 · Contribuyentes por estado de pago del predial en Estadísticas (#597)

- **Qué cambió:** agrega `GET /api/v1/estadisticas/contribuyentes-predial` (JSON, `/csv` y `/pdf`) y la pestaña **Contribuyentes** en `/personal/estadisticas` con tarjetas por grupo (*Al corriente*, *Vencidos (< 1 año)*, *1 año*, *2 a 4 años* y *5 años*), mapa temático por colonia y tabla paginada filtrable. El cálculo agrupa por contribuyente titular y aplica la regla de prescripción de 30 bimestres (RF-PAG-09).
- **Por qué:** petición del profe (RF-EST-04 y RF-PAG-09) para ver cuántos contribuyentes, predios y monto hay en cada nivel de atraso del predial con exportación CSV/PDF y vista en mapa.
- **Pruebas:** unitarias en `Catastro.Core.Tests` (`Rf_Est_04_ClasificaGrupoPorAntiguedadEnBimestres`), integración en `EstadisticasPruebas` (agrupación, prescripción, CSV, PDF y 422) y e2e en `estadisticas.spec.ts`.
- **Commit:** `e6132a4` (2 commits, desde `ddc0377`).
- **Cómo revertirlo:** `git revert <hash>` y `make openapi`. No requiere migración.

## 2026-12-10 · El Administrador ve los correos de cada cuenta y los intentos de registro con su correo (#598)

- **Qué cambió:**
  - **Ficha de cada usuario:** nueva sección «Correos de la cuenta» con los últimos 50 correos que le mandó el sistema (fecha, asunto, tipo y si se envió) y sus enlaces de un solo uso (verificar el correo, restablecer la contraseña, pedir la reactivación), con si se usaron o vencieron.
  - **Intentos de registro:** se marcan los correos de «Ya tienes una cuenta» y un aviso dice cuántas veces alguien intentó crear otra cuenta con ese correo.
  - **Qué no se muestra:** el cuerpo de los correos ni los enlaces y códigos, solo el asunto. El registro público sigue respondiendo igual exista o no el correo; eso lo cambia #606.
  - **API:** `GET /usuarios/{id}/correos` (permiso `usuario:administrar:todos`).
  - **Migración `0098`:** índice para buscar en la cola los correos por destinatario.
- **Por qué:** lo pidió el profe: que el Administrador vea lo que pasa con las cuentas, desde los correos de verificación hasta quien intenta registrarse con un correo que ya tiene cuenta. Lo toma Eve con el acuerdo de Miguel y de César.
- **Pruebas:**
  - `CorreosCuentaPruebas` (2, contra PostGIS): tipos, estados de enlaces, que no salga el token ni el html, 403 a otros roles y 404.
  - e2e `correos-cuenta.spec.ts` con axe, más `usuario-baja`, `reactivar-cuenta` y `bitacora-usuario`.
- **Commit:** `2473bf2`.
- **Cómo revertirlo:** `git revert <hash>`. El índice de la `0098` se queda; no estorba.

## 2026-12-10 · El Administrador ve los trámites cancelados en la bandeja (#607)

- **Qué cambió:** en la bandeja, al filtrar por un estado (por ejemplo «Cancelado») ya no se ocultan los trámites cerrados; antes la API seguía aplicando «solo abiertos» y el filtro salía vacío. Sin filtro de estado, la bandeja sigue mostrando solo los abiertos.
- **Por qué:** lo pidió el profe: si el ciudadano cancela, el Administrador lo debe ver, con quién y cuándo lo canceló (RF-TRA-07, RF-ADM-01, ADR-0011). El permiso `tramite:ver:todos` y la lectura (RLS) del ADM ya existían desde la 0086 y la 0087; no hace falta migración.
- **Pruebas:** `AdministradorVeTramitesPruebas`: un ciudadano pide y cancela, y el Administrador ve los dos estados en la bandeja y en el detalle el evento de cancelación con nombre y fecha.
- **Commit:** `428d88f`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Accesos y acciones según los permisos de la sesión (#604)

- **Qué cambió:** los menús, las fichas de servicio y las acciones en predios, expedientes y conciliación muestran los controles permitidos. Al editar un rol solo se ofrecen los permisos que se pueden cambiar. Las acciones que esperan un requisito o un paso del trámite conservan su explicación.
- **Por qué:** el menú del Administrador mostraba secciones con candado y algunas pantallas ofrecían acciones que la API rechazaría por falta de permiso.
- **Pruebas:** `e2e/permisos-ui.spec.ts` cubre los cinco roles y distingue las restricciones de permisos de las del estado del trámite. `e2e/fases-bpmn.spec.ts` verifica envío a firma, devolución, reasignación y trabajo sobre casos.
- **Commit:** `45c6210`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Regreso a la misma posición del listado (#605)

- **Qué cambió:** el enlace compartido de regreso usa el historial interno y el enrutador restaura el desplazamiento. Los filtros y la página se recuperan de la URL. Una entrada por enlace directo conserva un destino de regreso dentro de la aplicación.
- **Por qué:** al volver de un detalle, la ruta fija perdía los filtros, la página y la posición del listado.
- **Pruebas:** `e2e/regresar.spec.ts` verifica un regreso a la bandeja filtrada y el destino alterno al entrar desde un enlace externo.
- **Commit:** `eaba4cd`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · «Agregar solicitud de predio» en lugar de «Agregar predio» (#594)

- **Qué cambió:** en Mis predios, la opción que abre la solicitud de alta ahora dice «Agregar solicitud de predio». El menú «Agregar predios» no cambia, porque también tiene «Vincular» y «Compré un predio».
- **Por qué:** lo pidió el profe. El ciudadano no da de alta el predio: lo solicita, y el Director lo autoriza después de la visita y el trazo. Es solo el nombre; el flujo no cambia.
- **Pruebas:** `mis-predios-mapa`, `cambio-propietario` y `accesibilidad-movimientos` (44) y `tsc -b`.
- **Commit:** `e0a01af`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Los trámites de la portada, en tarjetas de tres columnas

- **Qué cambió:**
  - Las seis fichas de «Trámites en línea» ya no son bloques de pantalla completa con foto y fondo de color. Ahora son tarjetas blancas con su icono en un círculo guinda, título, descripción y «ver más...».
  - **Acomodo:** una columna en el teléfono, dos en tableta y tres en escritorio.
  - **Título visible:** la sección muestra «Trámites en línea», que antes solo leían los lectores de pantalla.
  - **Lo que no cambia:** los textos, los iconos y los enlaces de cada ficha.
  - **Imágenes:** se quitan las nueve que solo usaban las fichas, y la guía visual dice ahora tres columnas desde `lg` para estos servicios.
- **Por qué:** el profe pidió que la portada se viera más ordenada y clara, sin tanto espacio por trámite. Lo toma Eve con el acuerdo de Kat (portal).
- **Pruebas:** `portada.spec.ts` (la de los colores dorado y guinda ahora comprueba las tres columnas y el contraste en claro y oscuro), `iniciar-tramite.spec.ts` y `accesibilidad-publico.spec.ts`, en escritorio y teléfono; `tsc -b`.
- **Commit:** `94e17bb`.
- **Cómo revertirlo:** `git revert <hash>`; regresan las fotos y los fondos.

## 2026-12-10 · Una cuenta dada de baja se puede reactivar: la persona la pide y el Administrador decide (#592)

- **Qué cambió:**
  - **La persona:**
    - en `/reactivar-cuenta` escribe su correo, CURP o RFC y le llega un enlace de 24 h;
    - con el enlace cuenta por qué quiere su cuenta de vuelta y queda una solicitud pendiente (una por cuenta);
    - el enlace también llega si se registra otra vez con ese correo (en vez de «Ya tienes una cuenta»), y el inicio de sesión ofrece pedirlo cuando la cuenta está dada de baja.
  - **El Administrador:**
    - en Usuarios ve las solicitudes y las aprueba o rechaza con motivo;
    - en la ficha de una cuenta dada de baja tiene «Reactivar cuenta» con motivo.
    - Las dos acciones piden segundo factor reciente, como la baja, y a la persona le llega la decisión por correo.
  - **Al reactivarla,** la cuenta vuelve a `verificada`, o a `pendiente` si nunca confirmó su correo. Si era Gestor, sus casos no regresan.
  - **Migración `0097`:** tabla `seguridad.solicitud_reactivacion` y el propósito `reactivar_cuenta` en `token_un_uso`.
  - **API:**
    - `POST /cuentas/reactivacion/enlace` y `POST /cuentas/reactivacion`;
    - `GET /usuarios/reactivaciones`, `POST /usuarios/reactivaciones/{id}/decision` y `POST /usuarios/{id}/reactivar`.
- **Por qué:** una cuenta real quedó dada de baja en producción y no había forma de recuperarla: el correo es único, el inicio de sesión la rechazaba y el Administrador no podía desbloquearla ni editarla. Lo toma Eve con el acuerdo de Miguel (usuarios) y de César (cuentas).
- **Pruebas:**
  - `ReactivacionPruebas` (3, de punta a punta contra PostGIS), `Reactivacion` en Core, el contrato y las de baja y registro.
  - e2e `reactivar-cuenta.spec.ts` (5, con axe), más `usuario-baja` y `acceso`.
- **Commit:** `6880d92`.
- **Cómo revertirlo:** `git revert <hash>`. La migración `0097` se queda (no se editan las aplicadas); sin el código, la tabla no se usa.

## 2026-12-10 · La imagen de la API vuelve a compilar: copia las colonias que embebe el Datagen

- **Qué cambió:** `backend/Dockerfile` copia `db/colonias/` (`osm_poligonos.geojson`, `osm_puntos.geojson` y `sepomex.csv`) antes de compilar.
- **Por qué:**
  - Desde el #521, `Catastro.Datagen.csproj` embebe esos archivos, pero la imagen no los copiaba.
  - Por eso el despliegue de la 1.0.0 falló en «Imágenes a GHCR» (`CS1566 … /src/db/colonias/osm_poligonos.geojson`) y no llegó a la VPS: producción siguió en la 0.11.1.
  - El CI no lo detectó porque compila sin Docker.
- **Pruebas:** `docker build` de `backend/Dockerfile` y de `infra/web/Dockerfile` en local, los dos sin errores.
- **Commit:** `9dcab6c` (merge del #590). Desplegado en producción el 10 dic 2026, etiqueta `v1.0.0`.
- **Cómo revertirlo:** `git revert <hash>`, aunque sin este cambio la imagen no compila.

## 2026-12-10 · Versión 1.0.0 a producción

- **Qué cambió:**
  - Se libera la 1.0.0 (`release/1.0.0` → `main`) con todo lo que entró a `develop` desde la 0.11.1: 188 PR y las migraciones `0059` a `0096`.
  - Notas en [versiones/v1.0.0.md](versiones/v1.0.0.md).
  - La versión sube en los `.csproj`, `package.json`, `openapi.json` y el cliente generado.
- **Por qué:** Pako pidió sacar la 1.0.0 a producción. Antes del release se cerraron todos los issues abiertos.
- **Commit:** `fb864a2` (merge del #588).
- **Cómo revertirlo:** volver a desplegar el SHA de la 0.11.1. Si no arranca sobre el esquema nuevo, restaurar el respaldo que `make desplegar` saca antes de migrar.

---

## 2026-12-10 · Las gráficas usan los mismos colores por serie en claro y en oscuro (#197)

- **Qué cambió:** en el tema oscuro, `--chart-1` y `--chart-2` se intercambian. La serie 1 queda guinda y la 2 verde, igual que en claro, en su versión clara.
- **Por qué:** el #197 (KAT-15) lo pedía (`--chart-2` era guinda en oscuro y verde en claro). El #585 cerró el resto del issue.
- **Pruebas:** `tsc` y unitarias de la web. Contraste: pguinda-300 y pverde-300 ya se usaban en oscuro.
- **Commit:** `33f4f94`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Encabezado, pie y márgenes del portal con tokens y un contenedor compartido (KAT-15, #197)

- **Qué cambió:**
  - `Contenedor.tsx` (nuevo) da el mismo ancho y margen al encabezado, el pie, la portada, Mis trámites y Recibos. Va en la guía visual junto a `AnchoPagina` (el del personal).
  - El encabezado usa tokens y `<Button asChild>`.
  - El tema es un interruptor con `aria-pressed`.
  - El pie usa `<Link>` y lleva a `/servicios/cedula` y `/servicios/no_adeudo`.
  - Tamaños reales del logo y del banner; `Panel` y `MarcoTabla` con `rounded-2xl` (radio de 16 px, como pide la guía). El padding de `Panel` se queda en `p-5`: con `p-6` el texto de «Tu cédula» pasaba a dos renglones y los botones brincaban al terminar (`emision.spec.ts`).
- **Por qué:** issue #197. `--chart-2` en oscuro se deja: es la paleta invertida y separa las series. Lo tomó Eve con el acuerdo de Kat.
- **Commit:** `b58b077` (2 commits, desde `688da2f`).
- **Cómo revertirlo:** `git revert <hash>`. Solo web.

## 2026-12-10 · «¿Qué hay en el terreno?» del alta con tarjetas, íconos y descripción (KAT-26, #306)

- **Qué cambió:**
  - `OpcionesTerreno.tsx` (nuevo) reemplaza el menú desplegable del formulario del alta (`DialogoAlta.tsx`) por tarjetas con radio nativo, como las de `OpcionPago`. Cada opción lleva ícono, nombre y una descripción corta.
  - «No sé» va primero y viene elegida. El grupo dice que el catastro lo verifica en la visita.
  - `lib/terreno.ts` agrega la descripción de cada opción.
  - La e2e del alta (`mis-predios-mapa.spec.ts`) elige con los radios y revisa que «No sé» venga elegida.
- **Por qué:** issue #306. Pide opciones claras para alguien que no sabe de catastro y que diga que el catastro lo verifica. El valor que se manda a la API no cambia. Lo tomó Eve con el acuerdo de Kat.
- **Commit:** `0835112`.
- **Cómo revertirlo:** `git revert <hash>`. Solo web.

## 2026-12-10 · Las e2e locales ya no dependen de lo que corra en el 8080 o el 3001

- **Qué cambió:** `playwright.config.ts` manda el proxy de `/api` y `/martin` del Vite de las e2e a un puerto cerrado (`PROXY_API` y `PROXY_MARTIN`, leídos en `vite.config.ts`). Lo que una prueba no simula falla igual que en el CI. `bun dev` sigue igual.
- **Por qué:** KAT-13 fallaba solo en algunas máquinas.
  - La pantalla pide `/api/v1/predios/clasificaciones`, que la prueba no simula. En local la petición llegaba a lo que hubiera en el 8080 (aquí, otro programa que respondía HTML), Zod lo rechazaba y salía «Error 500». En el CI responde 502 y la pantalla lo tolera.
  - Además, con la API o Martin de desarrollo encendidos, las e2e locales veían datos reales que el CI no tiene. Por eso la del #524 pasaba aquí y fallaba en el CI.
- **Pruebas:** suite e2e completa, 578 pasan. Las 2 restantes eran la del #524, ya arreglada con el #579.
- **Commit:** `307a9f6`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · El editor se arma con el estilo del mapa, sin esperar a que se dibuje (#572)

- **Qué cambió:** `MapaEditor.tsx` monta el punto del ciudadano, el dibujo (Terra Draw) y el encuadre en `style.load`, como `SelectorPunto`, y ya no en `load`.
- **Por qué:** issue #572. `load` de MapLibre sale hasta que se dibujan todas las teselas.
  - En el CI, con el WebGL por software, a veces el mapa no llegaba a dibujar nada (la traza del job muestra el lienzo negro) y la e2e «#524» no veía el marcador en 15 s.
  - En una red lenta pasaba lo mismo: el editor quedaba sin punto ni herramientas hasta que cargaban todas las teselas.
  - Marcadores y `fitBounds` no necesitan que el mapa ya esté dibujado.
- **Pruebas:**
  - En `develop`, «#524» en teléfono falló en una corrida local del editor. Con el cambio pasa 8 de 8 con el comando del issue.
  - `editor.spec.ts` en teléfono pasa 60 de 60 con `--repeat-each 4 --workers 4`.
  - Editor y accesibilidad pasan 76. KAT-13 falla igual en `develop` en esta máquina, sin relación con este cambio.
- **Además, `Rf_Map_04_BusquedaPaginadaDelPersonal`:** su colonia de prueba era un cuadro de 5 km en el centro. Al activar un predio se le pone la colonia que cubre su trazo, así que las altas de otras pruebas en paralelo caían ahí y la búsqueda por nombre daba 4 en vez de 3 (tumbó el backend del PR). Ahora es un cuadro de 10 m lejos de la ciudad. `PrediosPruebas` y `OrdenesPruebas` juntas pasan 72.
- **Commit:** `63f10f6` (2 commits).
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Orden de pago para un expediente sin cuenta (#245)

- **Qué cambió:** el detalle de la bandeja permite al Gestor generar una referencia SPEI o Paynet en expedientes de ventanilla sin cuenta solicitante. Los casos disponibles se toman al generar la referencia. El PDF conserva la referencia vigente y el vencimiento. La confirmación y la emisión del recibo usan la conciliación y la cola existentes.
- **Toca archivos de otros (una línea):** `backend/tests/Catastro.Api.Tests/Integracion/AdministracionPruebas.cs` agrega `pago:referencia:todos` a la matriz esperada de permisos del `GES`.
- **Por qué:** RF-PAG-10 permite que una persona sin cuenta pague con una orden impresa. El titular permanece en el padrón. El correo capturado es el contacto del cargo de Openpay.
- **Commit:** `9313b4a`.
- **Cómo revertirlo:** `git revert <hash>` y `make openapi`. La migración `0096_orden_sin_cuenta.sql` admite expedientes sin usuario solicitante. Si se requiere volver a exigir una cuenta en base, prepara una migración posterior tras resolver los expedientes registrados sin ella.

## 2026-12-10 · Desglose de impuestos al pagar (#247)

- **Qué cambió:** la API, la pantalla de pago, la orden y los recibos recién emitidos muestran subtotal, impuestos y total. El IVA figura como no aplicable en los derechos municipales y en el predial del prototipo. El predial conserva su detalle por bimestre. Las tablas extensas de los PDF se dividen entre páginas.
- **Por qué:** el desglose de RF-PAG-01 y RF-PAG-06 identifica el tratamiento del IVA y conserva el importe cobrado.
- **Commit:** `9b7399f`.
- **Cómo revertirlo:** `git revert <hash>` y `make openapi`.

## 2026-12-10 · El editor de trazos tiene satelital y botón para volver al trazo (RF-EDI-01, #564)

- **Qué cambió:** `MapaEditor` tiene el mismo selector «Plano / Satelital» del visor; sobre la foto, manzanas y predios existentes se pintan en claro y el relleno de las manzanas queda transparente (sigue sirviendo para iluminar la manzana bajo el cursor y la destino). Nuevo botón «Ver el trazado» que regresa el mapa al trazo (o a los predios de la orden si aún no hay trazo). El satelital de Esri (`estilo.ts`, también en el visor) tiene tope en z18: en z19 Esri responde «Map data not yet available» en todo el municipio, y con el tope el mapa amplía la foto de z18.
- **Por qué:** Pako pidió ubicar el terreno con la foto y no perder el trazo al moverse.
- **Commit:** `5e99a9a`.
- **Cómo revertirlo:** `git revert <hash>`. Solo toca la web.

## 2026-12-10 · El editor lleva el mapa al trazo escrito y muestra lo autorizado (#524)

- **Qué cambió:**
  - `MapaEditor.tsx`: si los vértices cambian desde la tabla (o al descartar, o los manda el servidor) y el trazo queda fuera de la vista o tan chico que no se ve, el mapa lo encuadra. Lo que se dibuja con el ratón no mueve el mapa.
  - `ResumenTrazo.tsx` (`TrazoAutorizado`) y `personal/ordenes/$id.tsx`: con la orden cerrada, el panel muestra cada predio resultante con su clave y la superficie autorizada, y avisa que el trazo pasó las revisiones al autorizarse.
  - `e2e/editor.spec.ts`: prueba nueva del encuadre con vértices escritos, y la de RF-EDI-04 revisa el panel tras autorizar.
- **Por qué:** issue #524 (Eve, al probar un alta completa en el navegador). El mapa encuadraba una sola vez, así que los vértices escritos en la tabla no lo movían. Tras autorizar, la API ya no manda validación (solo valida con la orden abierta), y el panel salía con «Área calculada —», las revisiones vacías y la superficie trazada rotulada como «Área en escritura». Autorizar vuelve a validar el trazo (`ServicioOrdenes.Autorizar`), así que el aviso es cierto. Lo tomó Eve con el acuerdo de Pako.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`. Solo web.

## 2026-12-10 · El trazo importado de Google Earth ya se dibuja en el editor (RF-EDI-02, #558)

- **Qué cambió:** `MapaEditor` redondea cada vértice a 8 decimales (`redondearVertice` en `lib/ordenes.ts`, ~1 mm) antes de dárselo a TerraDraw. Nueva prueba en `ordenes.test.ts`.
- **Por qué:** Google Earth exporta KML con ~15 decimales y TerraDraw rechaza en silencio los polígonos con más de 9: la tabla mostraba los vértices y el servidor validaba el trazo, pero el mapa no pintaba nada.
- **Commit:** `57a1a48`.
- **Cómo revertirlo:** `git revert <hash>`. Solo toca la web.

## 2026-12-10 · Envío y devolución de la cédula en la firma (KAT-18, #200)

- **Qué cambió:** la confirmación usa «Devolver al Gestor», igual que el botón de la cédula. Las e2e de los pasos G7 y D2 comprueban que el envío requiere autorización de la API y guardar los cambios, y que la devolución deja la captura editable para el Gestor y muestra el motivo.
- **Por qué:** el rediseño debe conservar el flujo de entrega entre el Gestor y el Director.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Pantallas del personal: un ancho por tipo, estados que faltaban y contraste (KAT-12, #194)

- **Qué cambió:**
  - `components/datos/AnchoPagina.tsx` da el ancho: `datos` (1800 px) en listas, tablas y tableros, y `detalle` (`max-w-6xl`) en el usuario. El expediente de la bandeja ya medía eso y no se tocó.
  - Si la consulta falla, catálogos, roles, identidades, estadísticas y la orden muestran el error con «Reintentar». La cobertura por colonia avisa si no hay predios.
  - El catálogo elegido se distingue en tema oscuro, el esqueleto de identidades ya no va dentro de `<ul>` y la leyenda del mapa de cobertura cabe en teléfono. Tildes en «próxima», «dará» y «deberá».
- **Toca archivos de otros:** las rutas de `personal/` de Miguel, César, Eve, Jessica y Pako (en la mayoría, solo el contenedor) y `components/estadisticas/`. Los permisos y las llamadas al API no cambian.
- **Por qué:** issue #194. Lo hizo Diony, con el acuerdo de Kat.
- **Pruebas:** `e2e/estados-personal.spec.ts`: anchos a 1920 y 360 px, errores 500 con reintento, vacío y axe en los dos temas.
- **Commit:** `aa37cbf`.
- **Cómo revertirlo:** `git revert <hash>`. No hay migración.

## 2026-12-10 · Enter en un campo deja abierto el formulario (#595)

- **Qué cambió:** el campo compartido evita el envío implícito con Enter. Los botones se activan con el teclado, las áreas de texto mantienen el salto de línea y los filtros de búsqueda conservan su atajo. Las e2e verifican el alta de predio, la captura del Gestor y el diálogo para soltar un caso.
- **Por qué:** una pulsación sobre un campo podía mandar una captura o cerrar un diálogo antes de terminar.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Señal de coincidencia de contraseñas al crear la cuenta (RF-CTA-01, RF-CTA-02)

- **Qué cambió:** la confirmación de contraseña muestra una marca cuando coinciden y una X cuando son distintas, con un mensaje accesible que se actualiza al editar cualquiera de los campos.
- **Por qué:** antes la coincidencia solo se podía deducir cuando aparecía o se quitaba el error del formulario.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Cuenta regresiva para reenviar el correo de verificación (RF-CTA-04)

- **Qué cambió:** después del registro y de cada solicitud de reenvío aceptada, la pantalla muestra cuánto falta de los dos minutos de espera. El botón vuelve a estar disponible al terminar el tiempo de ese correo.
- **Por qué:** la pantalla hacía esperar dos minutos sin indicar cuánto faltaba ni impedir otra solicitud desde el formulario durante ese plazo.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Bienvenida por correo al activar la cuenta (RF-CTA-04, #547)

- **Qué cambió:** al verificar su correo, el ciudadano recibe «Tu cuenta está activa»: qué ya puede hacer (pedir, pagar y seguir trámites) y que, para ver sus predios, falta ligar su CURP con el padrón (folio de un recibo o un Gestor), con el botón a `/identidad`. La persona moral recibe otra versión que le pide sus documentos, porque no tramita hasta que la validen. `MarcarCorreoVerificado` ahora devuelve la cuenta solo si con eso se activó (estaba `pendiente`) y es `CIU` o `MOR`: la bienvenida sale una sola vez y nunca al personal ni a las cuentas demo. Nueva plantilla `Correos.Bienvenida`; la prueba `Rf_Cta_01` comprueba que llega. No cambia el contrato.
- **Por qué:** Pako pidió que el ciudadano sepa qué sigue después de crear su cuenta.
- **Commit:** `23d378d`.
- **Cómo revertirlo:** `git revert <hash>`. No requiere migración.

## 2026-12-10 · El Administrador ve las consultas de la INE del expediente (DIO-16, #538)

- **Qué cambió:** migración `0095_administrador_ve_consulta_ine.sql`: la política `consulta_ine_ver` de `tramites.consulta_ine` admite también al `ADM`. Consultar sigue siendo solo del Gestor (`consulta_ine_alta` no cambia). `ConsultaInePruebas` revisa que el Administrador vea el historial y que no pueda consultar (403).
- **Por qué:** issue #538. La 0088 dejó la lectura en `GES` y `DIR`, así que al Administrador la INE le salía «Sin consultar» aunque un Gestor ya la hubiera consultado. Desde la 0086 y la 0094 (ADR-0011), el Administrador ve trámites, expedientes, mapa y recibos como el Director, solo para leer. La web no cambia: el botón «Consultar» solo sale para quien revisa documentos. Lo tomó Eve con el acuerdo de Diony.
- **Commit:** `1829b7c5`.
- **Cómo revertirlo:** `git revert <hash>` y una migración nueva que deje `consulta_ine_ver` solo con `GES` y `DIR` (una migración aplicada no se edita).

## 2026-12-10 · La captura de un caso que lleva otro Gestor se ve en solo lectura (MIG-20, #534)

- **Qué cambió:**
  - `GET /tramites/{folio}/captura` devuelve `editable=false` si el caso lo lleva otro Gestor. Guardar ya daba 409 «Este caso lo lleva otro Gestor».
  - La pantalla lo explica: «Lo lleva otro Gestor: solo lectura. La captura la edita <nombre>, que lleva el caso».
  - Pruebas: `CadaGestorTieneSusCasosYNadieTocaLosDelOtro` revisa la captura de los dos lados, y una e2e nueva en `captura-alta.spec.ts`.
- **Por qué:** en la prueba con dos Gestores (pedida por Pako para la revisión final), `ges2@` veía «Guardar captura» activo en la cédula de `ges@`, pero al guardar le salía un error.
- **Commit:** `pendiente` (3 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`.

## 2026-12-10 · El aviso «Las contraseñas no coinciden» se quita al corregir la contraseña (CES)

- **Qué cambió:** en «Crear cuenta» y «Restablecer contraseña», al cambiar la contraseña se vuelve a revisar la confirmación (si ya tiene algo escrito), con el hook nuevo `acceso/useRevalidarConfirmacion.ts`. Nuevas e2e en `acceso.spec.ts` para las dos pantallas.
- **Por qué:** el formulario solo revisaba el campo que cambiaba. Si la confirmación se escribía antes o se corregía la contraseña después, el aviso «no coinciden» se quedaba aunque ya coincidieran, y solo se quitaba al volver a escribir o pegar la confirmación. Las e2e fallan sin el cambio.
- **Commit:** `de8d18a`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Los PNG ya se aceptan al subir documentos (DIO-15, #532)

- **Qué cambió:** `Documentos.TipoArchivo` (`Catastro.Core/Tramites/Documentos.cs`) reconoce el PNG comparando sus 8 bytes de firma (`89 50 4E 47 0D 0A 1A 0A`) directamente. La prueba `ArchivoPorContenido` agrega el caso del PNG.
- **Por qué:** issue #532. La firma se comparaba con un literal `u8` que empezaba con el escape del byte 0x89; en un literal `u8` eso es el carácter U+0089, que en UTF-8 son dos bytes (`C2 89`). Ningún PNG coincidía y el servidor lo rechazaba con «Solo se aceptan PDF, JPG o PNG». Afectaba el expediente de los trámites y «Mi identidad». Venía desde la migración a C# (#42). Comprobado en local: como `ciu@`, la INE en PNG de una cédula ahora entra (`image/png`, en revisión). Lo tomó Eve con el acuerdo de Diony.
- **Commit:** `c3f5127`.
- **Cómo revertirlo:** `git revert <hash>`. No hay migración.

## 2026-12-10 · El verificador va en una tarjeta y se puede reintentar (KAT-7, #189)

- **Qué cambió:** en `/verificar` y `/v/$uuid`, el formulario va dentro de una tarjeta. En `/verificar` el campo dice «Código o enlace del QR»; en `/v/$uuid`, donde ya se consulta un documento, sigue «Verificar otro documento». Si el servidor falla, el error sale en una tarjeta con «Reintentar», del mismo alto que el resultado. La carga lleva `aria-busy` y un nombre para lectores de pantalla.
- **Por qué:** issue #189. Lo hizo Diony, con el acuerdo de Kat.
- **Pruebas:** `e2e/verificador.spec.ts` revisa la etiqueta, la carga, el error 500 y el reintento a 360 y 1280 px, sin brincos.
- **Commit:** `3e74a747`
- **Cómo revertirlo:** `git revert <hash>`. No hay migración.

## 2026-12-10 · Prueba de que el encabezado de un alta no deja «· —» sueltos (KAT-28, #488)

- **Qué cambió:** e2e nueva `apps/web/e2e/encabezado-tramite.spec.ts` con la API simulada. Revisa que bajo el título de un alta sin dirección ni clave no salgan «·» ni «—», como ciudadano y como personal; que un alta con solo la dirección muestre la dirección sin el punto; y que un trámite con predio siga mostrando dirección y clave.
- **Por qué:** issue #488. El arreglo ya estaba en `develop` (`70a9831`, de Kat: `FichaTramite.tsx` solo pinta el renglón si hay dirección o clave), pero sin prueba. Con el encabezado de antes, las tres pruebas del alta fallan. Lo tomó Eve con el acuerdo de Kat.
- **Commit:** `044e66b`.
- **Cómo revertirlo:** `git revert <hash>`. Solo es una prueba.

## 2026-12-10 · El mapa del alta abre con los créditos plegados (#523)

- **Qué cambió:** en `SelectorPunto.tsx` (el mapa para marcar el terreno en «Dar de alta un predio»), los créditos de INEGI y OpenStreetMap arrancan plegados: solo se ve la «i», y con un clic se despliegan. Siguen ahí; solo cambia que no abren solos. Nueva e2e en `mis-predios-mapa.spec.ts`.
- **Por qué:** issue #523 (Eve). MapLibre despliega los créditos compactos al llenarlos y, en un mapa de 224 px de alto, tapaban cerca de la mitad. La e2e falla sin el cambio.
- **Commit:** `5760690`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Pruebas de reasignación, liberación y plazo de la Bandeja (KAT-19, #201)

- **Qué cambió:** las e2e de RF-CAS-01 y RF-CAS-06 verifican el cambio de Gestor y su motivo en el historial, la visibilidad de «Reasignar caso» según permiso y estado, el motivo obligatorio al soltar y la alerta a partir de tres días hábiles.
- **Por qué:** al rediseñar el expediente y la Bandeja, estas pruebas aseguran que se conserven los controles del personal y los plazos calculados por la API.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Asignación de casos desde el tablero del Administrador (KAT-27, #456)

- **Qué cambió:** el tablero enlaza a los casos sin asignar y la Bandeja muestra la carga de cada Gestor en el filtro. La ficha usa «Asignar» cuando el caso está libre y «Reasignar» cuando ya tiene Gestor. Al confirmar con motivo, se actualizan la Bandeja, la carga por Gestor y el historial del caso.
- **Por qué:** el Administrador puede localizar un caso libre y asignarlo con la acción que corresponde al estado del caso. Las pruebas de RF-CAS-06 verifican la asignación desde la portada y la reasignación de casos ocupados.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Tablero de trámites para el Administrador (KAT-29, #503)

- **Qué cambió:** la portada del Administrador muestra los casos abiertos más recientes y los vencidos con las tarjetas del tablero del personal. Desde ahí puede consultar los expedientes y la bandeja general. Los paneles de firma y autorización siguen reservados al Director con el permiso correspondiente.
- **Por qué:** el Administrador necesita consultar el trabajo de todos los Gestores desde la portada.
- **Commit:** `33bc173`.
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · La prueba del reparto ya no falla con otras pruebas en paralelo (#522)

- **Qué cambió:** `RepartoCasosPruebas` corre en una colección de xUnit con `DisableParallelization = true` (`RepartoSinParalelo`): ninguna otra clase corre mientras tanto. No cambia el código del reparto.
- **Por qué:** `LoQueNadieTomaEnUnDiaHabilVaAlGestorConMenosCasos` da de baja a los demás Gestores en su transacción y luego llama a `tramites.repartir_casos()`. Con READ COMMITTED, si otra clase activaba un Gestor entre esas dos sentencias, ese Gestor (con 0 casos) se llevaba el caso que se esperaba para g1. Falló así en el CI de #521.
- **Commit:** `8bbab3b`.
- **Cómo revertirlo:** `git revert <commit>`.

## 2026-12-10 · Las tarifas ya no se publican en UMA (JES-4, #244)

- **Qué cambió:** `POST /tarifas` responde 422 en `unidad_cobro` si la tarifa viene en UMA: la regla está en `NuevaTarifa.Nueva` (`Catastro.Core/Administracion`). Las tarifas en pesos siguen igual. En el contrato y en el cliente de la web solo cambia la descripción de `unidad_cobro`. Pruebas: `Jes_4_TarifaEnUmaNoSePublica` (Core) y un caso más en `Rf_Adm_01_TarifaNuevaConservaHistorial` (integración).
- **Por qué:** issue #244. El Administrador podía publicar una tarifa en UMA, pero el cobro en línea solo suma pesos (`Cobro.MontoOrden` la rechaza) y no hay un valor vigente de la UMA para convertir; el trámite de esa tarifa se quedaba sin forma de pagar. De las dos salidas del issue se eligió no dejar publicarla, que no inventa un catálogo nuevo. Si un día se cobra en UMA, se agrega el valor vigente y se quita esta regla. Lo tomó Eve con el acuerdo de Jessica y Miguel.
- **Commit:** `a68ad8e`.
- **Cómo revertirlo:** `git revert <hash>`. No hay migración; las tarifas ya publicadas no cambian.

## 2026-12-10 · Las e2e del editor en teléfono ya no fallan por lentitud del mapa (#484)

- **Qué cambió:**
  - **`e2e/sinBrincos.ts`:** ya no usa `expect.poll`. En teléfono, con el mapa dibujado por software, una sola medición tardaba unos 7 s justo cuando el mapa se redibuja, y `expect.poll` cuenta sus 5 s con la medición adentro. Fallaba con «Timeout … waiting on the predicate» aunque nada se moviera. Ahora el plazo corre entre mediciones, y si algo se mueve, el error dice qué elemento fue y de dónde a dónde.
  - **`playwright.config.ts`:** en el proyecto `telefono`, las aserciones esperan hasta 15 s en vez de 5.
  - **`editor.spec.ts`:** en teléfono, cada prueba del editor tiene el triple de tiempo (`test.slow()`). Con varios navegadores en paralelo, como en el CI, el mapa por software tarda en dibujar y en validar.
- **Por qué:** issue #484. RF-EDI-03 fallaba 6 de 8 en teléfono, y PAK-19 y otras del editor fallaban de vez en cuando en el CI.
  - Ahora `editor.spec.ts` en teléfono pasa 60 de 60 con 2 navegadores (como el CI) y RF-EDI-03 pasa 24 de 24.
  - La suite completa pasa (528).
  - Una prueba temporal con un brinco real comprobó que `sinBrincos` lo sigue detectando.
- **Commit:** `8b81dee`.
- **Cómo revertirlo:** `git revert <hash>`. Solo toca pruebas.

## 2026-12-10 · El Administrador ve el mapa del personal y los recibos del predio (MIG-19, #499)

- **Qué cambió:** la migración `0094_administrador_ve_el_mapa.sql` le da `predio:ver:todos` al ADM. La RLS de `cartografia.predio` ya lo incluía (0086).
  - Ve la búsqueda de predios, las fichas y geometrías ajenas, las teselas, el «Visor cartográfico» (sin candado) y el historial de recibos del predial.
  - Solo lectura: sin predios propios, y no vincula, traza, autoriza ni cobra.
  - Prueba nueva: `AdministradorVePruebas`. ADR-0011, ERS (matriz y §4.2) y guía actualizados.
  - Lo de otros módulos: los cobros y recibos ya entraron con #513 (Jessica, #502); Pako ajustó las pruebas del mapa en esta misma rama (#501), y queda pendiente la portada con tablero (Kat, #503).
- **Por qué:** Miguel pidió que el Administrador vea todo igual que el Director (solo ver).
- **Commit:** `985e772` (4 commits, desde `b48344f`; uno de Pako)
- **Cómo revertirlo:** `git revert <primero>^..<último>` y una migración nueva con `DELETE FROM seguridad.rol_permiso` de `predio:ver:todos` para el ADM. La 0094 aplicada no se edita.

## 2026-12-10 · Colonias reales de Coatzacoalcos en el mapa: OSM y SEPOMEX (#495)

- **Qué cambió:** `make datos` ya no inventa colonias. El paso nuevo `Catastro.Datagen/ColoniasReales.cs` las arma con los datos de `db/colonias/`, que van dentro del binario:
  - **Con polígono de OSM:** la colonia es ese contorno, recortado al municipio, con su nombre. Si dos se enciman, el más chico se queda el área común. No se cargan los polígonos sin manzanas.
  - **El resto de la mancha urbana:** las manzanas se agrupan por zona, unas 35 por grupo. Cada grupo toma un nombre y un CP reales de SEPOMEX: primero los puntos de OSM de la mancha y luego el asentamiento cuyo CP está ubicado más cerca. Su dibujo es aproximado.
  - **Limpieza de SEPOMEX:** sin repetidos de mismo nombre y CP, y sin los tipos que no son colonias. El CP de cada colonia de OSM sale de SEPOMEX comparando nombres sin acentos ni prefijos. Si el nombre no está en SEPOMEX, toma el CP ubicado más cerca.
  - Cada manzana queda en una sola colonia, y `Planes.Colonias` (los 30 nombres inventados) se quitó.
  - **Web:** la fuente `colonias` del mapa lleva «Colonias: © colaboradores de OpenStreetMap (ODbL) y SEPOMEX».
- **Por qué:** issue #495. Las colonias eran ficticias, con CP `96400 + 5·n`. No hay migración ni cambio de esquema.
- **Commit:** `f47c434` (2 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. Las colonias de una base ya cargada no cambian solas: para volver a las de antes, o para ver las nuevas, hay que rehacer la base (`make borrar` y `make all`, que borra los datos locales).

## 2026-12-10 · Prueba: cada Gestor tiene sus casos y nadie toca los del otro

- **Qué cambió:** nueva prueba de integración `CadaGestorTieneSusCasosYNadieTocaLosDelOtro` en `RepartoCasosPruebas.cs`. Dos Gestores toman un caso cada uno. Ninguno puede tomar, pedir documentos, programar visita, rechazar ni soltar el del otro (409 «Este caso lo lleva otro Gestor»), y el caso sigue con su dueño y en su estado. Después, el Administrador reasigna un caso: el nuevo Gestor lo trabaja y el anterior ya no lo toca. No cambia código de la API.
- **Por qué:** en la revisión del equipo se pidió comprobar que los Gestores no se roban los trabajos entre sí y que el Administrador puede asignarlos (RF-CAS-01, RF-CAS-06). Ya había pruebas sueltas; esta cubre todo en un solo recorrido.
- **Commit:** `ad3a807`.
- **Cómo revertirlo:** `git revert <hash>`. No hay migración ni cambio de contrato.

## 2026-12-10 · El Administrador ve las órdenes de trabajo, solo lectura (EVE-15, #472)

- **Qué cambió:** `GET /ordenes-trabajo` y `GET /ordenes-trabajo/{id}` aceptan también `tramite:ver:todos` (`Ver` en `OrdenesModulo.cs`), así que el Administrador ve la lista y el detalle de las órdenes (con su trazo). Trazar, descartar, enviar, autorizar y regresar siguen pidiendo sus permisos de siempre: el ADM recibe 403. Las tablas que leen esas consultas no tienen RLS que lo impida (`tramite_ver` ya incluye al ADM) y no se bloquea ninguna fila. Nueva prueba `Eve_15_ElAdministradorVeLasOrdenesSinTocarlas`. Solo cambia el texto del permiso en el contrato.
- **Por qué:** con `adm@`, la baja `CAT-2026-000011` se veía en la bandeja, pero su orden daba 403 (ADR-0011: el Administrador ve todo, no autoriza).
- **Commit:** `27bc484`.
- **Cómo revertirlo:** `git revert <hash>` y `make openapi`. No hay migración.

## 2026-12-10 · La calle del alta sale del mapa, con sus «entre calles», y el Gestor ve si coincide con el trazo (#506)

- **Qué cambió:**
  - **API:** `GET /calles/cercanas?lng&lat` (público) da las calles del catálogo (`cartografia.calle` y `tramo_calle`, las mismas con las que se asigna `tramo_frente_id` al activar el predio) a 400 m o menos del punto. `POST /tramites/alta` acepta `calle_id` y `entre_calles` (hasta dos, distintas de la propia). El servidor rechaza con 422 una calle a más de 500 m del punto marcado.
  - **Migración 0093:** `cartografia.predio.calle_declarada_id` y `entre_calles_declaradas`. Se guardan en el mismo INSERT del predio en trámite porque la RLS no deja al ciudadano actualizarlo.
  - **Orden de trabajo:** el detalle trae `calle_declarada` (calle, entre calles, la calle del trazo y si coinciden).
  - **Web:** en «Dar de alta un predio», con el punto marcado se elige la calle (con su distancia) o «No aparece: uso la que escribí», y las dos «entre calles». En la orden, el Gestor ve la calle declarada y un aviso si el lote trazado da a otra; el aviso no bloquea.
- **Por qué:** issue #506. La calle del alta era texto libre; el mapa ya tiene las calles y se le asigna una al predio al activarlo. Lo tomamos nosotros a petición de Pako.
- **Commit:** `927a651`.
- **Cómo revertirlo:** `git revert <hash>` y `make openapi`. Las columnas de la 0093 se quedan (una migración aplicada no se edita); si estorban, una migración nueva las quita.

## 2026-12-10 · El tablero del Director avisa de las propuestas de zonas y valores por autorizar (#496)

- **Qué cambió:** en `TableroTramites.tsx`, quien tiene `valor:autorizar:todos` ve el bloque «Zonas y valores por autorizar» con las propuestas pendientes (`GET /valores/propuestas?estado=por_autorizar`, sin las que propuso él mismo porque no las puede decidir; hasta 5 y cuántas más) y el enlace «Revisar las N propuestas» a `/personal/valores` filtrado. Sin pendientes dice «No hay propuestas por autorizar».
- **Por qué:** issue #496. Las propuestas de manzana del Gestor (#490) se quedaban esperando porque el Director no tenía aviso al entrar. Lo tomamos nosotros a petición de Pako.
- **Commit:** `eb92324` (2 commits)
- **Cómo revertirlo:** `git revert <hash>`. No hay migración ni cambio de contrato.

## 2026-12-10 · Consulta de cobros y recibos para el Administrador (#502)

- **Qué cambió:** el Administrador puede consultar las tarifas y la propuesta de un trámite por su permiso `tramite:ver:todos`. Las consultas de cobros y de recibos del trámite leen las filas sin bloquearlas para escritura. La prueba de recibos del predio cubre al Administrador con `predio:ver:todos`, permiso de MIG-19 (#499).
- **Por qué:** el tablero necesita leer los cobros de los casos recientes. La separación de funciones conserva la propuesta y la autorización en sus permisos respectivos.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>` y `make openapi`.

## 2026-12-10 · Propuesta de manzana: «Otra región» y «Otra manzana» con buscador, y contorno de la región (#490)

- **Qué cambió:** el diálogo de la propuesta muestra arriba la región y el número que sugiere el sistema; «Otra región» y «Otra manzana» despliegan una lista con buscador integrado (`ListaBuscable`). La de manzanas ofrece solo los números libres, porque `regiones-manzana` ahora devuelve `ocupados`. Mientras se traza la manzana, el mapa dibuja con línea punteada el contorno de la región elegida. El detalle de la orden trae `propuesta_manzana` (la pendiente): el editor la muestra en lugar de «Proponer manzana nueva» y ya no deja proponer otra. En «Zonas y valores», cada propuesta de manzana trae `poligono`, `lote` y `region_id`, y el Director tiene «Ver en el mapa» para ver la manzana, el lote de la orden y el límite de la región antes de decidir. Martin corre sin caché de teselas (`cache_size_mb: 0`): con caché, la manzana aprobada no se veía en el mapa hasta reiniciarlo. En la tarjeta «Cobros» del caso, el Director tiene «Ver el trazo en el mapa» y un detector de discrepancias (`RevisionCobro` en Core; `ot_id` y `avisos` en `GET /tramites/{folio}/cobros`): avisa si el lote trazado se aleja más de 25 % de la escritura o si los bloques del cobro no son los del trazo actual. Solo sugiere; no impide autorizar. Al ciudadano, la orden de la diferencia le explica por qué se le cobra («Por qué se te cobra»: superficie medida, la de la escritura y los bloques; `explicacion` en `GET /tramites/{folio}/pago`, armada por `RevisionCobro.Explicacion`), y el correo de «por pagar» de esa diferencia dice «Falta pagar una diferencia», sin cifras como los demás avisos. Pago con tarjeta: el CVV acepta solo 3 dígitos (Visa y Mastercard; Openpay rechazaba 4) y lo que rechaza Openpay.js se muestra en español (`ErrorTarjeta`, `mensajeRechazo`) en vez de «No hay conexión con el servidor». El número de tarjeta se limita a 16 dígitos y se valida antes de tokenizar (Visa o Mastercard y dígito verificador de Luhn, `problemaNumero`). El vencimiento solo admite 4 dígitos (MM/AA) y pone la diagonal solo. Plazo de la diferencia: 15 días hábiles (`PlazoDiferencia`); el trabajo `vencer_diferencia` vence el alta sin pagarla (`por_autorizar` → `vencido`, ERS §8.1), cancela la orden de pago, la de trabajo y el borrador del predio, sin devolución. La migración 0092 deja al sistema pasar un predio de «en_tramite» a «baja». Para revertir: quitar el trabajo y la transición, y `DROP POLICY predio_sistema_cierra_borrador ON cartografia.predio` en una migración nueva.
- **Por qué:** en la prueba del alta, Pako pidió que la lista no estuviera en la vista principal sino detrás de «Otra…», y no se veía dónde terminaba la región; por eso el servidor la rechazaba («La manzana sale de su región»).
- **Commit:** `007112d` (10 commits, desde `f56a231`).
- **Cómo revertirlo:** `git revert <hash>` y `make openapi`. No hay migración.

## 2026-12-10 · La captura y los cobros del alta ya no se duplican en la bandeja (MIG-12)

- **Qué cambió:** en `personal/bandeja/$folio.tsx`, `CapturaCedula` y `CobrosMovimiento` llevaban la misma clave (`key={t.estado}`). Desde MIG-12 los dos se muestran juntos en un alta pagada, y React repetía los paneles en cada refresco: en local llegaron a verse más de 50 «Uso y construcciones del predio». Ahora cada uno tiene su clave (`captura-…` y `cobros-…`).
  - La e2e `captura-alta.spec.ts` suma una prueba con los dos paneles: falla sin la corrección (57 paneles) y pasa con ella.
- **Por qué:** lo encontré al revisar en el navegador un alta real (CAT-2026-000013) después de fusionar MIG-12.
- **Commit:** `36a3d1d` (2 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`.

## 2026-12-10 · El Gestor captura uso y construcciones en la visita del alta (MIG-12, #311)

- **Qué cambió:** el alta usa la misma captura de la cédula (`tramites.captura_cedula`).
  - `GET` y `PUT /tramites/{folio}/captura` aceptan el alta. La primera vez se precarga con lo que declaró el ciudadano (`terreno_declarado`, 0079): solo el destino y el estado físico, porque las construcciones las mide el Gestor. La respuesta trae `declarado`.
  - Se edita en la visita: con la orden abierta o en trazo. Antes del pago no se muestra, y con el plano en manos del Director ya no se edita.
  - **Reglas del alta (módulo de Eve, `Dominio/Ordenes/Servicio.cs`):** el trazo de un alta con visita no se envía sin captura ni con el destino «Indefinido»; el alta de oficio no lleva visita y queda igual. Al autorizar el alta, el Director aplica la captura al predio nuevo con `tramites.aplicar_captura`, que la migración `0091_captura_del_alta.sql` amplía de la cédula al alta.
  - **Web:** el caso del alta muestra «Uso y construcciones del predio» con lo declarado.
- **Por qué:** issue #311. Un alta terminaba en uso «Indefinido» y sin construcciones. Decisión de Pako (2026-12-09): solo vale lo que captura el Gestor.
- **Commit:** `00e12b62` (10 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. En la base, una migración nueva que devuelva `aplicar_captura` al texto de la 0043; la 0091 aplicada no se edita.

## 2026-12-10 · Alcance de los cobros del alta (#313)

- **Qué cambió:** la API exige una unidad de plano base en la propuesta inicial del alta no exenta. La [ERS](requerimientos/ERS.md#alcance-de-los-cobros-del-alta) precisa el cálculo de bloques adicionales por superficie declarada y el ajuste por el trazo validado con descuento de lo ya pagado. La cédula conserva su trámite independiente. El deslinde y el número oficial quedan fuera del cobro automático del alta.
- **Por qué:** fijar el alcance del alta conforme a RF-COB-01, RF-MOV-08 y las tarifas vigentes del catálogo.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** `git revert <hash>`. El cambio no requiere migración.

## 2026-12-10 · La propuesta de manzana elige sola la región y el número (#490)

- **Qué cambió:** en el editor de la orden de alta, «Agregar vértice» pone el primero en el punto que marcó el ciudadano o, si no marcó, en el centro de lo que se ve en el mapa (antes iba al centro de la ciudad). La propuesta de manzana usa la operación nueva `GET /ordenes-trabajo/{id}/regiones-manzana`, que devuelve las regiones de la más cercana al lote a la más lejana, con su distancia y el siguiente número libre. El diálogo llega con la región del lote elegida y ese número, tiene buscador de regiones y deja escribir el número a mano. `aplicarErrorApi` manda a la parte de arriba del formulario los errores de campos que el formulario no tiene (como `poligono`), así que «La manzana sale de su región» ya se ve.
- **Por qué:** al probar el alta, el Gestor no podía terminar la propuesta: había que buscar la región entre todas y adivinar el número, y cuando el servidor la rechazaba el diálogo no decía por qué.
- **Commit:** `ae126c57`.
- **Cómo revertirlo:** `git revert <hash>` y `make openapi`. No hay migración.

## 2026-12-10 · Recuperación de cargos y devoluciones de Openpay (#242)

- **Qué cambió:** RF-PAG-07 recupera cargos por intervalo de creación y consulta por identificador los pagos completados, además de los abiertos. La bandeja identifica devoluciones externas y el flujo de emisión conserva un recibo por pago. [Ejecución y pruebas](conciliacion-pagos.md).
- **Por qué:** una respuesta perdida podía dejar la orden pendiente aunque Openpay hubiera cobrado, y una devolución posterior podía pasar inadvertida.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** revertir el código y crear una migración que restablezca la función de la 0017 y la vista de la 0040. Los pagos, recibos y estados registrados durante las corridas se conservan.

## 2026-12-10 · Se cierra la Fase 10 (estrés y cierre)

- **Qué cambió:** se marca «10. Estrés y cierre» en `PLAN.md` y se anota la decisión en `docs/pruebas-de-carga.md`. Todas sus subtareas ya estaban hechas (k6, corrida de carga documentada, accesibilidad con axe en #483, README).
- **Por qué:** decisión de Pako: la corrida en un staging aparte, con hardware parecido al de la VPS, no urge. Con 200 usuarios o más los umbrales de la ERS §10.2 siguen sin cumplirse en la máquina donde se midió.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Solo es documentación.

## 2026-12-10 · La respuesta del sandbox de Didit ya es real (CES-1, #212)

- **Qué cambió:** `tests/fixtures/didit/sandbox.json` se grabó del sandbox de Didit con una llave `sk_test_` y una CURP ficticia (HTTP 200 en ~1 s, `full_match`). La respuesta real trae `validations` como objeto por campo, no la lista con `outcome_code` de la documentación; `RenapoDidit.Interpretar` ya la resolvía por `match_type`, así que no cambia código. La prueba del adaptador ya no exige un `request_id` inventado, solo que sea un UUID. `LEEME.md` dice cuál está grabada y cuáles siguen armadas con la documentación.
- **Por qué:** ERS §9.3 pide respuestas grabadas de los sandboxes. Comprueba que la llave, el encabezado `x-api-key` y el cuerpo que mandamos funcionan contra Didit.
- **Qué falta:** los demás casos (CURP inexistente, dada de baja, nombre distinto) no salen del sandbox: siguen armados con la documentación.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Solo son pruebas y su fixture.

## 2026-12-10 · axe en las pantallas públicas, del ciudadano y del personal (EQ-3, #254)

- **Qué cambió:** tres pruebas nuevas de accesibilidad (WCAG 2.1 AA con axe), en los dos temas, en escritorio y en teléfono:
  - `apps/web/e2e/accesibilidad-publico.spec.ts`: ingreso, registro (física y moral), recuperar contraseña, verificar (`/verificar` y `/v/$uuid`), ayuda, privacidad, términos y accesibilidad.
  - `accesibilidad-ciudadano.spec.ts`: Mis trámites, seguimiento, iniciar trámite (predio, documentos y diálogo de la INE) y pago con sus tres métodos.
  - `accesibilidad-personal.spec.ts`: bandejas del Gestor y del Director, caso abierto, cobros propuestos y autorizados, conciliación y emisión.
- **Dos arreglos de contraste que salieron:**
  - El botón con contorno, al pasar el mouse en tema oscuro, quedaba en 4.17:1. Ahora usa `hover:text-secondary-foreground` (`components/ui/button.tsx`); en tema claro es el mismo guinda.
  - En el pago con SPEI o en tienda, el formulario de tarjeta atenuado con `opacity-60` dejaba su texto de ayuda en 3.27:1. Ahora se atenúan solo las cajas (`components/pagos/OpcionPago.tsx`).
- **Toca archivos de otros:** `button.tsx` y `OpcionPago.tsx` (Kat, en lo visual), una clase en cada uno.
- **Por qué:** issue #254 (EQ-3), casilla de la Fase 10 del `PLAN.md`. Con esto todas las áreas tienen su revisión con axe.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-10 · El ciudadano entra a la portada al iniciar sesión

- **Qué cambió:** al iniciar sesión sin un destino previo, el ciudadano y la persona moral se quedan en la portada (que los saluda por su nombre) en vez de ir directo a Mis predios. Con `volver` (por ejemplo, al elegir un trámite) siguen llegando a donde iban; el personal sigue entrando a su tablero.
- **Por qué:** decisión de Pako; revierte la parte del ciudadano de PAK-14 (#272).
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <commit>`. No escribe en la base.

## 2026-12-10 · Pago de demostración desde la web (#246)

- **Qué cambió:** `PASARELA_COMPLETAR=1` completa cargos nuevos de SPEI y tienda al crearlos, solo con la pasarela ficticia en `Development` o `Test`. El pago, el avance del trámite y la emisión del recibo siguen el flujo habitual. En la confirmación de pago de cédula se informa que el Gestor continúa con la captura.
- **Por qué:** completar una demostración desde «Mis trámites» sin llaves de Openpay.
- **Commit:** `pendiente`.
- **Cómo revertirlo:** reiniciar la API con `PASARELA_COMPLETAR=0`. Los pagos y recibos ya registrados en la base ficticia se conservan.

## 2026-12-10 · La e2e de la persona moral corrige un documento observado (CES-12, #211)

- **Qué cambió:** prueba nueva en `apps/web/e2e/fases-bpmn.spec.ts`: con la identidad observada («El poder no se lee»), la persona moral vuelve a subir el poder y la pantalla pasa a «En revisión», sin el motivo y con la fecha de recibido. También revisa que el envío lleve `tipo=PODER` y el archivo. Corre en escritorio y en teléfono. La de antes solo revisaba que aparecieran los botones.
- **Por qué:** issue #211 (CES-12, RF-MOR-02). La regla del servidor (observada → subir → `por_revisar`) ya la cubre `CuentasPruebas`; faltaba la pantalla.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Solo es una prueba.

## 2026-12-10 · Recibos oficiales en el expediente del ciudadano

- **Qué cambió:** el detalle del trámite muestra folio, tipo, fecha de emisión y estado de los recibos oficiales. Cada recibo con archivo disponible permite descargar su PDF original. La lista se refresca al detectar un recibo nuevo en la confirmación de pago y conserva la altura al pasar de carga a estado vacío para evitar brincos.
- **Toca archivos de otros (una línea cada uno, mock de `/recibos` en pruebas del expediente):** `apps/web/e2e/emision.spec.ts`, `apps/web/e2e/expediente-tramite.spec.ts` y `apps/web/e2e/seguimiento-tramite.spec.ts` (Diony).
- **Por qué:** permitir consultar y descargar todos los recibos del trámite desde el portal con los permisos existentes.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · El alta recibe el plano topográfico con cuadro de construcción (DIO-15, #471)

- **Qué cambió:** requisito nuevo `PLANO_TOPOGRAFICO` en el alta, con la migración **0089**. Es **opcional** y su condición dice qué debe traer (vértices UTM, rumbos, distancias y colindancias) y que, sin plano, las medidas se toman en la visita. El ciudadano lo sube en su expediente; el Gestor lo ve en el caso, lo revisa y lo puede pedir. El croquis no cambia: también lo pide la fusión.
- **Por qué:** issue #471. El editor ya importa el cuadro de construcción (RF-EDI-06), pero el ciudadano no tenía dónde subirlo.
- **Pruebas:** `Dio_15_ElAltaRecibeElPlanoTopograficoSinExigirlo` (no bloquea el envío, se pide, se sube y se aprueba; la fusión conserva su croquis) y e2e del expediente.
- **Commit:** `0e08d57`
- **Cómo revertirlo:** `git revert <hash>` y, si la 0089 ya se aplicó, una migración que borre el renglón de `requisito_tramite`. El tipo de documento se queda si algún expediente ya lo usa.

## 2026-12-10 · El Administrador ve el documento emitido y el acuse (DIO-14, #466)

- **Qué cambió:** `documento-emitido`, su PDF y el PDF del acuse buscan el trámite con `TramiteVisible`, sin `FOR UPDATE`. RLS sigue decidiendo quién lo ve: una cuenta ajena recibe 404.
- **Por qué:** issue #466. Desde el ADR-0011 el Administrador lee todos los trámites, pero `FOR UPDATE` también exige la política de UPDATE: recibía 404 y la pantalla se quedaba en «Generando y firmando el documento…».
- **Pruebas:** el Administrador obtiene 200 en las tres rutas (`EmisionPruebas` y `AcusePruebas`) y un ciudadano ajeno, 404.
- **Commit:** `101cee7`
- **Cómo revertirlo:** `git revert <hash>`. No hay migración.

## 2026-12-10 · El Administrador ve quién atendió y quién firmó el trámite (MIG-18, #467)

- **Qué cambió:** la migración `0087_administrador_ve_responsables.sql` reemplaza `tramites.actores_eventos` y `tramites.responsables_tramite` (de la 0051) para que den nombres también al `ADM`, no solo a GES y DIR. El ciudadano sigue viendo solo el rol. `ElPersonalVeNombresYElCiudadanoSoloRoles` ahora incluye al ADM.
- **Por qué:** issue #467. Al recorrer en local, el detalle de un trámite le salía al ADM con «Gestor —», «Autorizó —» y un historial sin nombres.
- **Commit:** `2a5b5689` (2 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>` y, en la base, una migración nueva que devuelva las dos funciones al texto de la 0051. La 0087 aplicada no se edita.

## 2026-12-10 · El Administrador ve quién lleva el caso y su historial (MIG-17, #463)

- **Qué cambió:** las columnas que la bandeja, el detalle y el caso solo daban a GES y DIR ahora también las ve el ADM: `asignado`, `devolucion`, `orden`, `mio` y el historial del caso (`datos_de_personal`), en `Infra/Postgres/Tramites.cs` y `Infra/Postgres/Casos.cs`. Son solo de lectura; las acciones siguen protegidas por permisos.
- **Por qué:** issue #463. Al recorrer en local, el ADM asignaba un caso y la respuesta decía `"asignado": null`, sin historial ni Gestor en la bandeja.
- **Commit:** `338b783` (2 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. No hay migración.

## 2026-12-10 · La INE se sube por los dos lados y el Gestor la comprueba (DIO-8, #232)

- **Qué cambió:**
  - El ciudadano sube el frente y el reverso de su INE; la web une las dos fotos en un solo archivo. También puede subir un PDF que ya traiga los dos lados. La API sigue recibiendo un archivo por documento.
  - En la Bandeja, el Gestor usa «Comprobar INE». El diálogo lee el CIC y el identificador del ciudadano del QR pequeño del reverso; si es un PDF o no se lee, se escriben. La CURP y el nombre no vienen en ningún QR: el diálogo los lee del frente con OCR y los propone; la CURP solo se propone si su dígito verificador cuadra. El Gestor los compara con la credencial y corrige, y el sistema dice si son los de la cuenta que pidió el trámite (los del titular, si la cuenta es de una empresa).
  - El resultado solo informa: el Gestor aprueba o rechaza como antes.
  - `GET /tramites/{folio}/documentos/consultas-ine` y `POST /tramites/{folio}/documentos/{id}/consulta-ine`, con la migración **0088** (`tramites.consulta_ine`): guarda quién consultó, cuándo, la vigencia y si la CURP y el nombre coincidieron. Los datos de la credencial no se guardan.
  - La vigencia la responde `VerificadorIneSimulado`, detrás de `IVerificadorIne`. Solo acepta los CIC inventados 900000001 (vigente), 900000002 (no vigente), 900000003 (no encontrada) y 900000004 (sin respuesta), y la pantalla lo avisa.
  - Dependencia nueva en la web: `zxing-wasm` (MIT), porque Chrome y Edge en Windows no leen QR y el reverso trae tres. Se baja de nuestro servidor solo al abrir el diálogo; la foto no sale del navegador para leerla. Y `tesseract.js` (Apache 2.0) para el OCR del frente: el motor sale de nuestro servidor y el modelo de español, `spa.traineddata.gz` (2 MB, Apache 2.0), vive en `apps/web/public/ocr` en lugar de bajarse de un CDN.
- **Por qué:** issue #232, RF-DOC-03. No había lectura del QR, consulta de vigencia ni comparación con la cuenta. Falta elegir proveedor y su llave para consultar credenciales reales. Que la CURP exista en RENAPO es CES-1 (#212).
- **Toca archivos de otros:** `apps/web/vite.config.ts` (la librería en `optimizeDeps`) y `routes/personal/bandeja/$folio.tsx` (la muestra en el renglón de la INE).
- **También:** la prueba de #430 cambiaba el nivel del predio sin recalcular el dígito de su clave y a veces hacía fallar `Rf_Map_PermisosPorRol` en el CI. Ahora `Escenario.AsignarClave` recibe el nivel (ayudante compartido; sin cambios para quien no lo pasa).
- **Commit:** `52d818c` (2 commits)
- **Cómo revertirlo:** `git revert <hash>` sin borrar la 0088 si ya se aplicó: la tabla puede quedarse sin uso.

## 2026-12-10 · La migración del Administrador pasa a 0086: dos 0085 rompían el migrador

- **Qué cambió:** `0085_administrador_administra.sql` se renombra a `0086_administrador_administra.sql`, sin cambiar su contenido. La 0085 de EVE-9 (`0085_aviso_de_vecino_sin_comprador.sql`) entró a `develop` minutos antes. Cada PR pasó su CI por separado, pero juntos una base nueva fallaba al migrar (dos versiones 85: `_bt_check_unique` o «la migración 85 cambió después de aplicarse»), y `NingunNumeroDeMigracionSeRepite` fallaba. ADR-0011, la guía y la entrada de MIG-13 ya dicen 0086.
- **Si ya aplicaste la del Administrador como 85** (solo quien migró entre las 02:20 y este cambio): `make psql` y luego `UPDATE _sqlx_migrations SET version = 86 WHERE version = 85 AND description = 'administrador administra';`, y después `make migrar`, que aplica la 0085 de Eve.
- **Por qué:** `develop` no migraba desde cero.
- **Commit:** `c6254cf` (2 commits)
- **Cómo revertirlo:** no se revierte: volvería a haber dos 0085. Si hiciera falta, se renombra otra vez a un número libre.

## 2026-12-10 · El Administrador administra: ve trámites y casos y los asigna o reasigna (MIG-13 a MIG-16, #451 a #454)

- **Qué cambió:** lo pidió el profe y lo acordó el equipo; el rol se sigue llamando «Administrador».
  - **Migración `0086_administrador_administra.sql`:**
    - el ADM recibe `tramite:ver:todos` y `caso:reasignar:todos`;
    - `fn_permiso_prohibido` y su espejo en Core (`ReglasAdministracion.Prohibidos`) ya no se los niegan, pero le siguen negando `tramite:solicitar`, `cedula`, `movimiento`, `controversia`, `pago`, `recibo`, `cobro`, `identidad` y `valor`;
    - la RLS de lectura de trámites, predios, movimientos del caso, capturas y revisiones lo incluye;
    - `reasignar_caso` y `gestores_activos` aceptan DIR y ADM.
  - **API:** `Reasignar` y `Gestores` aceptan al ADM, con motivo obligatorio. Cada asignación queda en el historial y en la bitácora (`aud_caso_movimiento`).
  - **Web:**
    - la Bandeja aparece en el menú del Administrador, con «Reasignar»;
    - el historial dice «se lo asignó» cuando el caso estaba libre;
    - pantalla temporal, sin cambios de estilo (Kat decide).
  - **Documentos:** ADR-0011 (reemplaza al ADR-0010 en lo del Administrador), ERS, BPMN M2 y guía del equipo.
  - **Al Director no se le quita nada.**
- **Por qué:** que el Administrador administre de verdad, con la bitácora como control en lugar de prohibírselo.
- **Commit:** `925e02e` (5 commits, con el hash de los PDF)
- **Cómo revertirlo:** `git revert <primero>^..<último>` y una migración nueva que restaure `fn_permiso_prohibido` de la 0075, `reasignar_caso` y `gestores_activos` de la 0052, las políticas de la 0086 sin `'ADM'`, y borre de `seguridad.rol_permiso` los dos permisos del ADM.

## 2026-12-10 · La cédula valúa con la superficie del plano autorizado (#430)

- **Qué cambió:** la cédula valúa el terreno con la superficie del plano autorizado (`superficie_calc_m2`) y es la que imprime; la captura del Gestor calcula el avalúo con la misma, y la constancia de no adeudo también la muestra. Sin plano sigue la de la escritura. En un departamento (nivel distinto de `00`) también: comparte el polígono del terreno, y el plano mediría el lote completo.
- **Cambian importes:** las cédulas nuevas de predios cuyo plano no mide lo mismo que la escritura salen con otro valor. Las ya emitidas no cambian.
- **Por qué:** issue #430, RF-TRA-06. Desde EVE-14 (#316) la ficha muestra la superficie del plano, y la cédula seguía con la de la escritura: 123 m² contra 91 m².
- **Pruebas:** `Rf_Tra_06_LaCedulaValuaConLaSuperficieDelPlano`: con plano, departamento y sin plano; compara la captura, la superficie impresa y el valor guardado.
- **Commit:** `51ec91d`
- **Cómo revertirlo:** `git revert <hash>`. No hay migración.

## 2026-12-10 · Formatos PDF al estilo de las constancias de gob.mx: Montserrat, franja guinda y secciones grises

- **Qué cambió:**
  - `Plantillas/comun.typ` (la base de todos los PDF), con las constancias del IMSS y el ISSSTE como referencia: letra Montserrat regular en todo el documento (OFL, en `fuentes/` con su licencia), también en cifras y folios, que ya no usan letra monoespaciada; franja guinda con el logotipo, barra gris con la dependencia, título centrado sin mayúsculas forzadas, secciones con título centrado en barra gris dentro de un recuadro fino y etiquetas en gris con dos puntos. La marca «SIN VALIDEZ OFICIAL» pasa a gris y más discreta, y se conserva la leyenda del pie. Nueva pieza `tabla` (encabezado gris claro y renglones con línea fina).
  - Cédula, constancia de no adeudo y acuse usan la base nueva. En lugar de los espacios de firma y sello a mano queda la firma electrónica del Director con su QR; la cédula conserva el renglón del acta de notificación (DGCV-015). La tabla de construcciones de la cédula lleva títulos completos (Estado, Terminación, Año, Demérito) y ya no se encima; con dos construcciones cabe en una hoja.
  - Los nombres y parámetros de las piezas de `comun.typ` no cambian: la orden de pago y el recibo (Jessica) y los reportes de estadísticas (Pako) toman el diseño nuevo sin tocar sus plantillas; los cinco siguen cabiendo en una hoja.
- **Por qué:** que los documentos se vean como formatos oficiales y no como un borrador; la sombra roja de la marca de agua y los recuadros de firma estorbaban.
- **Commit:** `eade724`
- **Cómo revertirlo:** `git revert <hash>`. No hay migración; los PDF ya emitidos no cambian.

## 2026-12-10 · El aviso de cambio de propietario ya no se corta en el panel de Mis predios

- **Qué cambió:** los títulos del aviso quedan en «Cambio de propietario de tu predio» (dueño) y «Cambio de propietario junto a tu predio» (vecino).
- **Por qué:** `AlertTitle` es de un renglón (`line-clamp-1`) y en el panel de Mis predios el título largo salía cortado («…sobre un pred…»). Se vio al revisar contra el sistema real el cambio de EVE-9.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-10 · El Administrador edita los datos de una cuenta y la da de baja (MIG-5, #237)

- **Qué cambió:** `PATCH /usuarios/{id}` (`editar_usuario`) cambia el nombre de una persona física y el celular, que vuelve a quedar sin verificar; queda en la bitácora como `EDITAR_DATOS`. `POST /usuarios/{id}/baja` (`dar_de_baja`, con segundo factor reciente) es una baja lógica con motivo: `estado = 'baja'`, cierra sus sesiones, queda en la bitácora como `BAJA` y, si es Gestor, el disparador `liberar_casos` (0052) devuelve sus casos al reparto. Nadie se da de baja a sí mismo; una baja no se repite, no se edita y un desbloqueo ya no la deshace. En la web, la ficha del usuario tiene «Editar datos» y «Dar de baja»; dada de baja, la ficha ya no ofrece acciones. Pantalla temporal, sin cambios de estilo; el diseño lo decide Kat. Sin migración.
- **Por qué:** issue #237. Solo se podía cambiar el rol, bloquear y reiniciar factores.
- **Commit:** `f142dd2` (4 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. Las cuentas dadas de baja mientras tanto se reactivan a mano con `UPDATE seguridad.usuario SET estado = 'verificada' WHERE usuario_id = …`.

## 2026-12-10 · Al vecino, el aviso del cambio de propietario solo le dice qué predio y el plazo (EVE-9, área 4)

- **Qué cambió:**
  - Migración `0085_aviso_de_vecino_sin_comprador.sql`: `tramites.oposiciones_pendientes()` devuelve `vecino` y deja `comprador` en `NULL` cuando quien pregunta no es dueño del predio, sino de uno colindante.
  - Contrato: `OposicionAbierta.comprador` puede ser `null` y se agrega `vecino`. Cliente regenerado.
  - Mis predios: al dueño le sigue saliendo «Fulano pidió poner a su nombre el predio … (trámite CAT-…)»; al vecino, «Cambio de propietario junto a tu predio: pidieron poner a otro nombre el predio …, junto al tuyo», con el plazo y el botón «Oponerme». Sin nombre ni folio.
  - El folio sigue en la respuesta porque es con lo que se opone (`POST /tramites/{folio}/oposicion`); no le abre el trámite.
- **Por qué:** en el recorrido a mano del área 4 se vio que el vecino colindante recibía el nombre completo de quien compra y el folio. Evelyn decidió que el vecino solo vea la clave y el plazo; el correo (EVE-12) ya los omitía.
- **Commit:** `081d917`
- **Cómo revertirlo:** `git revert <hash>` y una migración que regrese `oposiciones_pendientes()` a la de 0078 (sin `vecino`). No escribe en la base.
## 2026-12-10 · El editor propone la manzana más cercana al punto del ciudadano (PAK-18, #299)

- **Qué cambió:** `GET /ordenes-trabajo/{id}` agrega `manzana_cercana` (`id` de las teselas, `numero` y `distancia_m`): en un alta sin manzana, la más cercana al punto que marcó el ciudadano, si está a 100 m o menos. El editor la ilumina mientras la validación no da otra y escribe «Manzana más cercana al punto: 012 (a 8 m)» en lugar de «Sin manzana todavía».
- **Por qué:** issue #299. El Gestor abría la orden sin saber en qué manzana trazar. Lo demás del issue (punto, expediente en el editor, ayuda y ejemplos de importación, contorno de manzanas) ya había entrado el 9 de diciembre.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <commit>`. No escribe en la base.

## 2026-12-10 · La bandeja filtra por Gestor y por persona (MIG-4, #239)

- **Qué cambió:** `GET /tramites` (bandeja) acepta `gestor` (los casos que lleva ese usuario) y `persona` (CURP o RFC exactos del titular o de quien lo pidió; si no es válido, 422 en `persona`). En la web, el Director tiene el filtro «Gestor» (la lista de `/casos/gestores` es suya; el Gestor ya tiene «Míos») y los dos roles tienen «CURP o RFC», validado con Zod; los dos viajan en la URL. Con `EXPLAIN` sobre el padrón completo, la búsqueda usa los índices únicos de CURP y RFC. Pantalla temporal, sin cambios de estilo; el diseño lo decide Kat.
- **Por qué:** issue #239. No se podían ver todos los trámites de un ciudadano ni los que lleva un Gestor.
- **Commit:** `cc7a822` (4 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. No escribe en la base.

## 2026-12-10 · El Administrador ve la actividad de un usuario en la bitácora (MIG-7, #240)

- **Qué cambió:** solo la web. La bitácora acepta `?usuario=<id>` y lo manda a `GET /bitacora` y `GET /solicitudes`; el filtro se conserva al cambiar de pestaña. Arriba de la tabla, un renglón reservado (sin brincos) dice «Actividad de …» con «Quitar filtro». Hay un buscador de usuario (`GET /usuarios?q=`, desde 3 letras), el correo de cada renglón lleva a su actividad, y la ficha del usuario tiene «Ver su actividad». Pantalla temporal, sin cambios de estilo; el diseño lo decide Kat.
- **Por qué:** issue #240. La API ya filtraba por usuario, pero la pantalla no lo usaba.
- **Commit:** `700b16c` (4 commits)

## 2026-12-10 · La bitácora ya no se bifurca y el verificador marca las ramas (MIG-6, #238)

- **Qué cambió:** migración `0084_bitacora_sin_ramas.sql`. El disparador `fn_bitacora_hash` enlazaba cada fila con la de id más alto, pero el id se asigna antes del candado: con transacciones concurrentes dos filas quedaban enlazadas a la misma (una rama en la operación normal). Ahora la nueva tabla `auditoria.bitacora_cabeza` guarda el hash de la última fila insertada y el disparador la mueve bajo el mismo candado. `verificar_bitacora()` marca rota toda fila posterior a la migración que no sea el primer sucesor de su hash anterior; las filas viejas se encadenaron con la regla anterior y sus ramas no cuentan.
- **Por qué:** issue #238. Una rama insertada a mano pasaba como válida.
- **Commit:** `441a173` (2 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>` y una migración nueva que restaure `fn_bitacora_hash` de la 0001 (con `SET TimeZone = 'UTC'`) y `verificar_bitacora` de la 0032, y borre `auditoria.bitacora_cabeza`. Las filas escritas mientras tanto siguen siendo válidas.

## 2026-12-10 · «Pedir documento» ofrece solo lo que aplica al trámite (MIG-10, #309)

- **Qué cambió:** la lista `tipos_documento` del caso (y lo que acepta `POST /documentos-solicitados`) son ahora los requisitos de ese tipo de trámite según el catálogo `requisito_tramite` y el tipo de persona que lo pidió, sin los que consulta el sistema (DIO-13), sin los ya pedidos y sin los que ya están en el expediente. Con la orden devuelta (MIG-3) sí aparecen los aprobados, para reabrirlos. Un documento que no aplica responde 422 en `clave`; uno ya entregado sigue respondiendo 409. Sin cambios de pantalla.
- **Por qué:** issue #309. La lista traía todo el catálogo, incluido el recibo predial y documentos ya aprobados.
- **Toca archivos de otros:** `TramitesPruebas.cs` (DIO-13, Diony): la cédula ya no ofrece el croquis, así que la prueba espera la carta poder.
- **Commit:** `5f3a959` (3 commits, desde `d0f8a45`)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. No escribe en la base.

## 2026-12-10 · Las tablas de clasificación y vinculaciones por nombre caben sin desplazarse

- **Qué cambió:** en Personal → Órdenes, «Cambios de clasificación» y «Vinculaciones por nombre» pasan de 6 a 5 columnas. La fecha («Propuesta el…», «Pedida el…») va debajo del estado, los textos largos (motivo, cuenta, dueño, cambio) bajan de renglón y «Aprobar» y «Rechazar» quedan uno encima del otro. En teléfono siguen como fichas.
- **Por qué:** en el recorrido a mano contra el sistema real (área 4), a 1280 px las dos tablas se pasaban 70 a 85 px a la derecha cuando había algo por decidir, y los botones de la decisión quedaban fuera de la vista. Con datos simulados no se notaba.
- **Commit:** `9c0ee12`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-10 · La CURP del registro se confirma con RENAPO (CES-1, #212)

- **Qué cambió:**
  - Al registrarse, la cuenta encola `consultar_curp`. El worker consulta la CURP declarada (la de la persona o la del representante de la moral) en RENAPO vía Didit (ERS §9.1), sin transacción abierta y fuera de la petición (ERS §9.2). Timeout de 5 s.
  - Resultados, en `seguridad.consulta_curp` (lo último de cada CURP) y en `tramites.validacion_externa` (cada llamada):
    - `coincide`: queda `padron.persona.curp_verificada_en`.
    - `nombre_distinto`: no bloquea; el Gestor decide con la identificación.
    - `no_encontrada` o `dada_de_baja`: la identidad **no se puede validar**. Lo revisa `seguridad.probar_identidad`, así que vale para el Gestor y para el ciudadano que se prueba con su recibo. El Gestor sí puede pedir corrección.
    - Proveedor caído: `sin_respuesta` y la cola reintenta con backoff. Nunca pisa una respuesta real ni bloquea.
  - Migración `0083_consulta_curp.sql`: tabla con RLS (escribe el worker, lee el Gestor), resultados nuevos en `validacion_externa` y el candado en `probar_identidad`.
  - `DIDIT_API_KEY` en `.env.example` (vacía). Sin llave, `RenapoFalso`: toda CURP coincide, salvo las de prueba de `Infra/Renapo.cs` (`NEXI…`, `BAJA…`, `NOMB…`, `TIEM…`), que reproducen cada caso.
  - API y web: `GET /identidades/{id}` trae `renapo`. La pantalla «Validar identidades» lo muestra, avisa y oculta «Validar» cuando RENAPO niega la CURP.
  - Pruebas: el adaptador con respuestas de `tests/fixtures/didit/` (armadas con la documentación; se graban del sandbox cuando haya llave), el doble, y la integración (registro encola, cada resultado, proveedor caído, candado en la base). Web: `identidad.test.ts`.
- **Por qué:** issue #212 (CES-1, RF-CTA-05). Una CURP inventada con formato y dígito correctos pasaba sin que nada confirmara que existe.
- **Qué falta:** la llave de sandbox de Didit (la crea César en la consola de Didit, solo en `.env`) y grabar con ella las respuestas reales. La parte de la INE es de Diony (#232).
- **Commit:** `ff0daca`
- **Cómo revertirlo:** `git revert <hash>` y una migración que vuelva a la `probar_identidad` de 0039 y quite `seguridad.consulta_curp`. Los trabajos `consultar_curp` pendientes se quedan en la cola sin manejador.

## 2026-12-09 · Bandeja de trabajo en Inicio del personal (KAT-24, #304)

- **Qué cambió:** Inicio muestra casos y órdenes del Gestor, devoluciones con motivo y vencimientos. Dirección ve cobros, trazos y documentos pendientes, además de los casos vencidos. Los enlaces llevan al expediente o al editor.
- **Por qué:** ubicar el trabajo pendiente desde Inicio. Se usa la primera página de la bandeja y se verifican hasta ocho candidatos recientes para cobros, porque la bandeja no incluye el estado de sus propuestas.
- **Commit:** `6f05201`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Accesibilidad de lo nuevo en predios y movimientos (EQ-3, #254, área 4)

- **Qué cambió:** `apps/web/e2e/accesibilidad-movimientos.spec.ts` corre axe (WCAG 2.1 A y AA), en tema claro y oscuro, en escritorio y teléfono, sobre lo que se agregó después de #123: Mis predios con el aviso de oposición y la superficie del plano; el diálogo «Vincular un predio» con sugerencias y la revisión por nombre; y Personal → Órdenes con las tablas de cambios de clasificación (Gestor y Director) y de vinculaciones por nombre.
- **Por qué:** EQ-3 pide que cada área cubra sus pantallas antes de marcar la casilla de accesibilidad del `PLAN.md`. No apareció ninguna falla: no hubo que cambiar pantallas.
- **Pruebas:** 16/16 en local.
- **Commit:** `5191855`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Si el predio solo coincide por nombre, lo decide un Gestor (EVE-8 parte 2, #220)

- **Qué cambió:**
  - Migración **0082**: tabla `padron.solicitud_vinculacion` (RLS: la cuenta ve las suyas, el Gestor todas; bitácora por trigger), `padron.duenos_por_folio`, `padron.solicitudes_vinculacion` (el ciudadano solo recibe colonia, tipo y los últimos 4 dígitos; los datos de las personas, solo el Gestor) y `padron.decidir_vinculacion`. El vínculo aprobado lleva `medio = 'gestor'`.
  - API: `POST /predios/vinculaciones` (el ciudadano da el folio del último recibo de un predio cuyo dueño en el padrón tiene su mismo nombre, pero otra CURP o RFC; cuenta para el límite de intentos si no hay coincidencia), `GET /predios/vinculaciones` y `POST /predios/vinculaciones/{id}/decision` (el Gestor aprueba o rechaza con motivo; permiso `identidad:validar:todos`). Al aprobar se vincula solo si esa persona sigue siendo dueña. Contrato y cliente regenerado.
  - Web: en «Vincular un predio», la sección «¿Está a tu nombre, pero con otra CURP o RFC?» pide la revisión con el folio escrito y muestra el estado de la última solicitud. En Personal → Órdenes, la tabla «Vinculaciones por nombre» compara a la persona de la cuenta con el dueño del padrón.
- **Por qué:** RF-VIN-05 (G10): las coincidencias solo por nombre las decide un Gestor. Antes la cuenta solo veía «Los datos no coinciden».
- **Pruebas:** integración `Eve_8_CoincidenciaPorNombreLaDecideUnGestor` (folio ajeno y nombre distinto dan 422; la solicitud no da acceso ni datos de personas al ciudadano; no se duplica; solo el Gestor decide; rechazar pide motivo y el ciudadano lo ve; aprobar vincula con medio «gestor»; bitácora). e2e en `mis-predios-mapa.spec.ts` y `vinculacion-por-nombre.spec.ts`, escritorio y teléfono, sin brincos. Integración 305/305; Core 265/265; web 93 unitarias y build.
- **Commit:** `f5b20b9`
- **Cómo revertirlo:** `git revert <hash>` y una migración nueva que borre las tres funciones y la tabla, y regrese `predio_vinculado_medio_check` a `('curp', 'rfc')` (antes, quitar los vínculos con medio `gestor`).

## 2026-12-10 · La ficha del predio muestra la superficie del plano y, si difiere, la de la escritura (EVE-14, #316)

- **Qué cambió:** la ficha del predio (Mis predios y visor) muestra la superficie del plano autorizado (`superficie_calc_m2`, calculada del polígono). Si difiere de la escritura más que la tolerancia de los trazos (0.5 % o 1 m², lo que sea mayor), dice «Superficie del plano» y debajo «Escritura … · diferencia …». Sin plano, sigue la de la escritura. Regla en `lib/superficie.ts`. Sin cambios en la API, el contrato ni la base.
- **Por qué:** un alta declaró 123 m² y el plano autorizado mide 91 m²; la ficha decía 123 m² sin avisar.
- **Valuación:** la cédula valúa con la superficie de la escritura (`Infra/Postgres/Emision.cs`). No se cambia aquí: es de Trámites (RF-TRA-06) y movería los importes; queda en un issue para su dueña.
- **Pruebas:** unitarias de `superficies` (sin plano, con diferencia en los dos sentidos y dentro de la tolerancia); e2e en `mis-predios-mapa.spec.ts`, escritorio y teléfono: 100 m² sin aviso, y 91 m² del plano con «Escritura 123.00 m² · diferencia −32.00 m²».
- **Commit:** `c7f9dfa`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Recorte del adorno del menú de Personal

- **Qué cambió:** el motivo decorativo se recorta dentro de su propia capa para que solo el contenido del menú determine si necesita desplazamiento.
- **Por qué:** eliminar las barras que aparecían por el adorno fuera del panel.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Logo neutro del proyecto para el comercio de Openpay sandbox

- **Qué cambió:** `docs/identidad/proyecto/logo-comercio.png` (210×120 px, el tamaño que pide Openpay): pin de mapa en el guinda del tema con «Catastro · Coatzacoalcos · Prototipo académico». Sin el escudo ni el logotipo del Ayuntamiento.
- **Por qué:** #298. El comercio de Openpay sandbox lleva el nombre y el logo del proyecto en lugar de los datos personales del titular; Openpay pide la URL pública de la imagen (la del repositorio en `raw.githubusercontent.com`).
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <commit>` (antes, quitar la URL del logo en el panel de Openpay).

## 2026-12-10 · Al dueño y al vecino les llega un correo cuando piden el cambio de propietario (EVE-12, #224)

- **Qué cambió:**
  - Migración **0081**: `tramites.correos_aviso_oposicion(tramite)` dice a quién avisar: a quien se puede oponer (el dueño vigente o el de un predio colindante, EVE-9) y tiene cuenta con el correo verificado, que no esté bloqueada ni de baja, y que vea sus predios en la web (identidad probada o un predio vinculado). El comprador no recibe aviso; los dueños sin cuenta se saltan.
  - Al pagar el cambio de propietario y abrir el plazo de oposición, se encola en la misma transacción un correo para cada uno (`Correos.AvisoOposicion`). Dice que pidieron un cambio de propietario sobre su predio o uno colindante, la clave, la fecha límite y el enlace a Mis predios; sin el folio ni el nombre del comprador.
- **Por qué:** el dueño solo se enteraba si entraba a Mis predios dentro de los 15 días hábiles (RF-MOV-02, RF-MOV-11).
- **Pruebas:** integración `Eve_12_AvisoDeOposicionPorCorreo`: correo para el dueño («sobre tu predio») y para el vecino con su predio vinculado («junto a tu predio»); nada para el comprador, para un vecino que no ve sus predios en la web ni para un copropietario sin cuenta; el texto lleva el enlace y no el folio. Falla sin el cambio en el pago. Toda la integración: 304/304; Core: 265/265.
- **Commit:** `25f4ab9`
- **Cómo revertirlo:** `git revert <hash>` y una migración nueva con `DROP FUNCTION tramites.correos_aviso_oposicion(bigint)`.

## 2026-12-09 · Confirmación de pago del alta y vencimiento de tarjeta (#314)

- **Qué cambió:** el mensaje de pago confirmado identifica el trazo y la autorización del plano en un alta, tanto en el expediente como en la página de pago. La cédula y la constancia conservan el mensaje de firma. El formulario escribe el vencimiento como `MM/AA` y comprueba el formato y la vigencia antes de tokenizar.
- **Por qué:** informar el siguiente paso del trámite y detectar fechas inválidas antes de contactar a la pasarela.
- **Commit:** `6a3035c`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Formato de tarjeta y avance del alta (KAT-25, #305)

- **Qué cambió:** el número de tarjeta se muestra en grupos de cuatro y se tokeniza solo con dígitos. El avance del alta indica visita y trazo, seguidos de la autorización del plano.
- **Por qué:** facilitar la captura y explicar qué sigue después del pago de un alta.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Cambio de clasificación de un predio: el Gestor propone y el Director autoriza (EVE-11, #223)

- **Qué cambió:**
  - Migración **0080**: tabla `padron.propuesta_clasificacion` (con bitácora y RLS: la ven Gestor y Director; solo el Gestor propone), una sola propuesta pendiente por predio y la función `padron.decidir_clasificacion`. El permiso nuevo `movimiento:autorizar:exento` es del Director.
  - El predio cambia de clasificación (privado, bien municipal, ejido o institución) solo cuando el Director aprueba, y solo si sigue con la clasificación que tenía al proponerse. Rechazar pide motivo.
  - API: `POST /predios/{uuid}/clasificacion`, `GET /predios/clasificaciones` y `POST /predios/clasificaciones/{id}/decision`. Decidir pide segundo factor reciente.
  - Web, en Órdenes de trabajo: el Gestor tiene el botón «Cambiar clasificación» (por clave catastral) y los dos ven la tabla «Cambios de clasificación». El Director aprueba o rechaza ahí.
  - ERS RF-MOV-06 dice cómo se modifica.
- **Por qué:** RF-MOV-06 pide que la modificación de estos bienes la autorice el Director, y la clasificación solo se podía fijar en el alta de oficio.
- **Pruebas:**
  - Integración `Eve_11_CambioDeClasificacion`: permisos por rol (ciudadano y Director no proponen; Gestor no decide), validaciones, una pendiente por predio, aprobar cambia el predio y queda en la bitácora, rechazar con motivo lo deja igual. Toda la integración y el contrato pasan.
  - e2e `clasificacion.spec.ts`, escritorio y teléfono: el Gestor propone (y una clave que no existe se marca en su campo); el Director aprueba y rechaza; la lista no brinca al cargar.
- **Commit:** `dee623f`
- **Cómo revertirlo:** `git revert <hash>` y una migración nueva que borre `padron.decidir_clasificacion`, la tabla y el permiso.

## 2026-12-09 · Reasignar sin el mismo Gestor y motivos con sentido (MIG-8, #307)

- **Qué cambió:** `GET /casos/gestores` acepta `folio` y entonces no lista a quien ya lleva ese caso ni a quien lo pidió; reasignar al mismo Gestor responde 422 con `campos.gestor` (antes 409). El motivo de reasignar, soltar, rechazar el trámite o la orden y devolver una orden pide al menos 10 caracteres y dos palabras (`MotivoCaso` en Core; la web usa la misma regla en `lib/motivo.ts` y `DialogoMotivo` acepta una `regla`). Pedir documento, el resultado de la visita, la oposición y la espera siguen igual. Pantalla temporal, sin cambios de estilo; el diseño lo decide Kat.
- **Por qué:** issue #307. La lista ofrecía al mismo Gestor y los motivos aceptaban texto como «aafwqf».
- **Toca archivos de otros:** `components/datos/DialogoMotivo.tsx` (prop opcional `regla`, compatible), `components/editor/AccionesOrden.tsx` (la regla en «Devolver al Gestor» y «Rechazar en definitiva», que llaman a la API de casos) y el mock de `e2e/fases-bpmn.spec.ts` (la lista ahora lleva `?folio=`).
- **Commit:** `d1df4a1` (4 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. No escribe en la base.

## 2026-12-09 · El límite de intentos al vincular aguanta solicitudes simultáneas (EVE-10, #222)

- **Qué cambió:** antes de contar los intentos fallidos, la vinculación toma un candado por cuenta (`pg_advisory_xact_lock`) que dura hasta el fin de la transacción. Los intentos simultáneos de una misma cuenta se forman y el máximo de 5 por hora se respeta. Sin migración ni cambios en el contrato.
- **Por qué:** el conteo y el registro iban por separado; varios intentos al mismo tiempo leían el mismo conteo y pasaban todos (RF-VIN-02).
- **Pruebas:** integración `Eve_10_IntentosSimultaneosNoPasanDelMaximo`: 20 intentos fallidos a la vez dan 5 respuestas 422 y 15 respuestas 429, y quedan 5 intentos registrados. Sin el arreglo pasaban 16 y 18. Toda la integración: 300/300.
- **Commit:** `a7e0296`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-10 · Aviso de derechos: sin licencia de uso y el logotipo es del Ayuntamiento

- **Qué cambió:** `LICENSE` con «Todos los derechos reservados» y sección «Derechos» en el README. El repositorio es público solo para consulta; el nombre, escudo, logotipo e identidad del H. Ayuntamiento de Coatzacoalcos son de sus titulares y se usan solo con fines académicos.
- **Por qué:** decisión de Pako: que nadie reutilice el proyecto y que quede claro qué no es del equipo.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <commit>`.

## 2026-12-10 · Controles de cuenta y Ayuda

- **Qué cambió:** el encabezado ciudadano muestra el avatar, el nombre de la cuenta y el icono de salida. Ayuda flota abajo a la derecha en Personal. Tras iniciar sesión, el personal vuelve a su área si el enlace de origen pedía una pantalla exclusiva del ciudadano.
- **Por qué:** unificar los controles de cuenta y evitar el acceso denegado al terminar el segundo factor desde Mis predios.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Acceso directo a Ayuda para el personal (#323)

- **Qué cambió:** la barra del personal suma un enlace de 44 px a Ayuda con nombre accesible y foco visible. El portal y Mis predios conservan sus botones de Ayuda fuera del menú principal.
- **Por qué:** encontrar las preguntas frecuentes desde el área de trabajo.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Tablas accesibles por teclado y en móvil (KAT-14, #196)

- **Qué cambió:** las tablas comparten un contenedor enfocable con nombre y desplazamiento por teclado. Mis trámites, Bandeja y Órdenes muestran filas con etiquetas en móvil. Se agregó un estado de error anunciado y se ajustaron los filtros.
- **Por qué:** poder leer y recorrer los resultados a 375 px y distinguir una consulta fallida de una tabla vacía.
- **Commit:** `940be4b`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Cada devolución del Director queda en el historial del caso (MIG-9, #308)

- **Qué cambió:** migración `0077_devoluciones_en_el_caso.sql`. `tramites.caso_movimiento` acepta `devolver` (el Director, con motivo) y `reenviar` (el caso vuelve a esperarlo). La API registra la devolución en los cuatro caminos: cobros devueltos, trazo regresado, cédula o constancia regresada, y baja o cambio de propietario devuelto (MIG-3). El reenvío lo registran disparadores, venga de donde venga: el trámite vuelve a «por autorizar», la orden de trabajo vuelve a «por autorizar» o hay cobros nuevos. `devolucion` en la lista, en el detalle y en el caso ahora es el motivo de la última devolución sin reenviar (`tramites.devolucion_pendiente`), y la bandeja tiene el filtro `caso=devueltos` («Devueltos por el Director»). El historial del caso dice quién lo devolvió, a quién, por qué y cuándo volvió al Director. Pantalla temporal, sin cambios de estilo; el diseño lo decide Kat.
- **Por qué:** issue #308. Un caso devuelto no se distinguía en la bandeja ni guardaba el motivo en su historial; MIG-3 (#236) solo cubría la orden devuelta de una baja o un cambio de propietario.
- **Toca archivos de otros (una línea cada uno, para registrar la devolución):** `Dominio/Pagos/CobrosModulo.cs` (Jessica), `Dominio/Ordenes/Servicio.cs` (Eve y Pako) y `Dominio/Tramites/Servicio.cs` (Diony).
- **Commit:** `192253e` (4 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>` y una migración nueva que quite los disparadores `reenvio_*`, las funciones de 0077 y los tipos `devolver`/`reenviar` (antes, borrar esas filas de `caso_movimiento`). Las devoluciones anteriores a 0077 no aparecen en el historial.

## 2026-12-09 · Un vecino también se puede oponer al cambio de propietario (EVE-9, #221)

- **Qué cambió:**
  - Migración **0078**: nueva `tramites.puede_oponerse(predio, persona)`. Se pueden oponer el dueño vigente del predio y el dueño vigente de un predio colindante (a 1 m o menos). El comprador y un tercero sin predio al lado, no.
  - `oposiciones_pendientes`, `oponerse` y `oponerse_en_ventanilla` usan esa regla. El plazo de 15 días hábiles y una sola oposición por trámite no cambian.
  - El aviso de Mis predios dice «sobre tu predio o uno colindante» y, con una oposición ya hecha, «Ya hay una oposición registrada», porque pudo hacerla otra persona.
  - ERS RF-MOV-02 dice quién se puede oponer. En el contrato solo cambian dos descripciones.
- **Por qué:** RF-MOV-02 habla de oposición vecinal, pero solo se podía oponer el dueño del predio.
- **Pruebas:** integración `Eve_9_OposicionDeUnVecino`: el tercero no ve el aviso ni se opone (404), el comprador tampoco, el vecino fuera de plazo da 409 y dentro de plazo se opone y el predio pasa a controversia; después nadie más se opone. Falla sin la migración. Toda la integración: 299/299. e2e de cambio de propietario y Mis predios.
- **Commit:** `d20bc4f`
- **Cómo revertirlo:** `git revert <hash>` y una migración nueva que restaure las tres funciones de 0076 y borre `tramites.puede_oponerse`.

## 2026-12-10 · Distribución del expediente del personal (KAT-22, #302)

- **Qué cambió:** Desde 768 px, Expediente y Caso quedan juntos en una columna, con el Historial en la otra. En teléfono, el Historial aparece antes de las tarjetas de trabajo y conserva su posición al confirmar la firma. Reasignar se ajusta al ancho de su tarjeta, el encabezado omite datos ausentes y Caso indica si hay un Gestor asignado.
- **Por qué:** mantener visibles los controles y el contexto del alta en las vistas de Gestor y Dirección.
- **Commit:** `pendiente` (2 commits).
- **Cómo revertirlo:** `git revert <primero>^..<último>`.

## 2026-12-09 · Expediente del personal y acciones del caso (KAT-11, #193)

- **Qué cambió:** se movieron las acciones del caso, la reasignación, la captura y la firma a la columna ancha. El detalle tiene reintento, los datos de la solicitud tienen una tarjeta y los avisos usan texto para el personal.
- **Por qué:** dar espacio a los formularios del expediente, conservar las acciones y evitar una carga permanente cuando falla la consulta.
- **Commit:** `b258fea`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · La Bandeja dice el paso real de un movimiento con plano (MIG-11, #310)

- **Qué cambió:** el resumen del trámite (lista y detalle) trae para el personal `orden` (`id` y `estado` de su orden de trabajo más reciente) y `mio` (el caso lo lleva quien consulta); para el ciudadano los dos son `null`. Con eso la Bandeja muestra «Por trazar» en un alta, fusión o subdivisión pagada cuya orden está abierta o en trazo, y «Plano por autorizar» cuando el Gestor ya la envió; baja, cambio de propietario y de zona siguen en «Por autorizar». Son los datos que pide el tablero de KAT-24 (mis casos, órdenes por trazar con enlace al editor). Pantalla temporal, sin cambios de estilo; el diseño lo decide Kat.
- **Por qué:** issue #310. El alta pagada decía «Por autorizar» y el Gestor creía que alguien más tenía que autorizar, cuando le tocaba trazar.
- **Commit:** `8870473` (4 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. No escribe en la base.

## 2026-12-09 · Búsqueda y controles del visor catastral (KAT-10, #192)

- **Qué cambió:** el visor muestra estados de carga, resultados vacíos y errores con reintento. Se centró el ícono de búsqueda y las capas se pueden plegar en móvil sin tapar el panel.
- **Por qué:** aclarar el resultado de la búsqueda y dejar accesibles los controles del mapa. Se comprobó que la ficha usa la cédula que ya devuelve la API.
- **Commit:** `57985d6`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · El Director devuelve al Gestor la baja o el cambio de propietario (MIG-3, #236)

- **Qué cambió:** en la orden de trabajo de una baja o un cambio de propietario, el Director tiene «Devolver al Gestor» con motivo obligatorio (`POST /ordenes-trabajo/{id}/devolver`). La orden pasa al estado nuevo `devuelta` (migración 0076) y el trámite regresa con el Gestor: la baja o lo exento a `en_revision`, y el cambio de propietario pagado a `pagado`, sin otro cobro (§8.1 de la ERS, flecha nueva `pagado → observaciones`). El Gestor ve el motivo en su bandeja y en el panel «Caso», pide al solicitante un documento nuevo (también uno ya aprobado, que se reabre) y, con el expediente aprobado, usa «Reenviar a autorización» (`POST /tramites/{folio}/caso/reenviar`): la misma orden vuelve a `por_autorizar` y no se abre otra. Con una oposición sin resolver no se puede devolver. Si el trámite vence en `observaciones` mientras la orden está devuelta, la orden se cancela con el motivo del vencimiento. Las pantallas son temporales, con componentes existentes y sin cambios de estilo; el diseño lo decide Kat.
- **Por qué:** issue #236. Antes el Director solo podía autorizar o rechazar estos movimientos, porque no tienen trazo que regresar al editor. Reglas acordadas con Evelyn el 9 dic 2026. Alta, fusión, subdivisión y cambio de zona siguen igual.
- **Commit:** `9edd81b` (9 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. La migración 0076 se queda en la base: el valor `devuelta` del enum no se puede quitar sin rehacer el tipo, y las funciones de oposición y `reabrir_documento` siguen aceptando la orden devuelta. Antes de revertir, autoriza, cancela o reenvía las órdenes que estén en `devuelta`.

## 2026-12-09 · Cantidades y total de cobros propuestos (KAT-23, #303)

- **Qué cambió:** las cantidades empiezan vacías y cada concepto muestra su subtotal. El formulario muestra el total estimado, pide confirmación desde $10,000 MXN y presenta el motivo cuando la API lo devuelve en una propuesta cancelada que admite corrección.
- **Por qué:** detectar cantidades accidentales antes de enviar la propuesta. El importe definitivo y los topes del trámite los aplica la API.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Sugerencia de cobros del alta por superficie declarada (#313)

- **Qué cambió:** el Gestor puede consultar el plano base y los bloques adicionales sugeridos a partir de la superficie declarada y las tarifas vigentes. Puede cargar esas cantidades en el formulario y revisarlas antes del envío. El panel explica que una fracción de bloque cuenta como un bloque completo. El servidor admite hasta un plano base y valida el máximo de bloques que resulta de la superficie declarada. La consulta preserva el estado, la asignación y la posibilidad de cancelación. Al volver a proponer, la orden devuelta conserva su motivo y sus conceptos.
- **Por qué:** facilitar la propuesta inicial de cobros del prototipo y conservar su trazabilidad.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Dos migraciones 0074: la de los permisos de administrar pasa a 0075

- **Qué cambió:**
  - `0074_administrar_solo_adm.sql` (#204) se llama ahora `0075_administrar_solo_adm.sql`. El SQL no cambia.
  - Prueba unitaria `MigradorPruebas.NingunNumeroDeMigracionSeRepite`: el CI falla si dos archivos de `db/migrations` llevan el mismo número.
- **Por qué:** #390 y #389 (DIO-13, `0074_documentos_que_consulta_el_sistema.sql`) se fusionaron con un minuto de diferencia y los dos tomaron la 0074. El migrador identifica cada migración por su número: en una base nueva la segunda 0074 choca con la primera, y en una base que ya tenía una de las dos, la otra sale como «cambió después de aplicarse». Se renumeró la de #204 porque es nuestra y es idempotente (`CREATE OR REPLACE` y un `DELETE`): volver a correrla no cambia nada.
- **Si tu base local ya aplicó la 0074 de los permisos** (`migrar` dice «la migración 74 cambió después de aplicarse»): `DELETE FROM _sqlx_migrations WHERE version = 74;` con el usuario dueño (`make psql`) y otra vez `migrar`. Aplica la 0074 de Diony y la 0075, sin perder datos. Si aplicaste la de Diony, no hay que hacer nada.
- **Commit:** `73d803d`
- **Cómo revertirlo:** `git revert <hash>`. No lo reviertas solo: vuelve a dejar dos 0074.

## 2026-12-10 · Colonia, punto y terreno declarado en el alta (RF-MOV-01, #315)

- **Qué cambió:**
  - El ciudadano busca y elige la colonia. También puede marcar un punto en el mapa y declarar qué hay en el terreno. El Gestor captura los datos oficiales.
  - La orden de trabajo muestra la declaración y el marcador. El editor abre centrado en el punto cuando existe (parte 1 de #299).
  - La migración `0079_alta_punto_y_terreno.sql` agrega `punto_referencia` y `terreno_declarado` al predio para conservar lo que indicó el ciudadano.
- **Por qué:** #315. El alta podía dejar el predio en borrador sin colonia. La declaración y el punto de referencia ayudan al Gestor a preparar la captura oficial.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Los datos guardados por la migración 0079 quedan en la base.

## 2026-12-09 · Solo el ADM recibe permisos de administrar (CES-3, #204)

- **Qué cambió:**
  - `usuario:administrar`, `catalogo:administrar` y `trabajo:administrar` solo van en roles con base ADM. Un rol con base GES o DIR (de sistema o personalizado) que los pida recibe 422 al crearse o al cambiar sus permisos (`ReglasAdministracion.Prohibidos`).
  - Migración `0075_administrar_solo_adm.sql` (llegó como 0074; ver la entrada de arriba): `seguridad.fn_permiso_prohibido` también los rechaza para cualquier base distinta de ADM, así que el disparador `adm_sin_tramites` no los deja entrar aunque alguien escriba directo en la base. Lo que ya estuviera asignado así se quita.
  - Pruebas: Core por base, la base de datos (GES y DIR con cada permiso) y la API (crear rol y fijar permisos dan 422).
- **Por qué:** issue #204 (CES-3, RF-ROL-02, ERS §14.1). Las rutas revisaban el permiso, pero un GES o DIR podía tenerlo y administrar usuarios, roles, catálogos o trabajos.
- **Commit:** `bd157cc`
- **Cómo revertirlo:** `git revert <hash>` y una migración que vuelva a la `fn_permiso_prohibido` de 0052. Los permisos que la 0075 quitó (si había) no regresan solos.

## 2026-12-09 · Las pruebas de TOTP ya no dependen de la hora (CES, #330)

- **Qué cambió:** las cuatro pruebas `Rf_Cta_08_*` que usan códigos TOTP corren contra la API con un `IReloj` fijo (`FijarReloj` en `CuentasPruebas`), y arman sus códigos con esa misma hora. Solo cambian las pruebas; la API no.
- **Por qué:** issue #330. Con la hora real, si la ventana de 30 s cambiaba a media prueba, el código «del paso anterior» ya no era el usado y la API lo aceptaba: `Rf_Cta_08_ElMismoCodigoEntraUnaSolaVez` fallaba a veces en el CI de PR ajenos. Comprobado: pasan 15 de 15 corridas seguidas, y también con la hora de la API atrasada 10 minutos (prueba de que la API usa el reloj fijo).
- **Commit:** `6566f19`
- **Cómo revertirlo:** `git revert <hash>`. No toca la base.

## 2026-12-09 · Optimiza fotos de las fichas de servicios (KAT-21, #203)

- **Qué cambió:** las fotos de playa, letras de Coatzacoalcos y festival se convirtieron a WebP, con un máximo de 1500 px y menos de 250 KB cada una. Se actualizaron sus importaciones y se quitaron los originales.
- **Por qué:** aligerar las fichas que aparecen en la portada, especialmente en teléfonos.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Optimización de banners y fichas de servicio (KAT-17, #199)

- **Qué cambió:** seis imágenes JPG se convirtieron a WebP, se actualizaron sus imports y se retiraron los originales; cada WebP queda por debajo de 250 KB.
- **Por qué:** reducir el peso de descarga de banners y fotografías del portal.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Requisitos de representación en textos públicos (KAT-23, #368)

- **Qué cambió:** fichas de servicios, Ayuda y aviso de privacidad especifican instrumento público o carta poder notariada para trámites de predios ajenos.
- **Por qué:** alinear la información pública con los requisitos del expediente y evitar que el ciudadano presente una carta poder simple.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · El recibo predial se consulta y ya no se puede pedir (DIO-13)

- **Qué cambió:**
  - Migración 0074: `catalogo.tipo_documento.consulta_sistema` marca los documentos que el sistema consulta por su cuenta. Hoy, solo el recibo predial (`PREDIAL`). Se quita de cualquier requisito que quedara.
  - El Gestor ya no lo ve en «Pedir documento» y la API lo rechaza (422). El Administrador tampoco puede volverlo requisito: no sale en la lista y la API responde 422.
  - El detalle del trámite trae `predial` (`al_corriente`, `con_adeudo` o `exento`) y el expediente lo muestra, al ciudadano y al personal. Usa la misma regla de adeudo que la constancia (lo prescrito no cuenta).
  - No sale en el alta (el predio es nuevo) ni a quien no puede ver el predio: quien pide un cambio de propietario no se entera de si el dueño actual debe.
  - Los expedientes viejos conservan su archivo, y si un Gestor ya había pedido el recibo, se puede entregar.
  - Contrato, cliente generado y ERS (RF-DOC-04) al día. Pruebas: integración (`Dio_13_…`) y e2e.
- **Por qué:** RF-DOC-01 y RF-DOC-04. El catastro ya tiene el predial en su base; pedir el papel era redundante. Cierra DIO-13 (#312).
- **Commit:** `3f2f0b5`
- **Cómo revertirlo:** `git revert <hash>` sin borrar la 0074 si ya se aplicó: la columna puede quedarse sin uso. Para volver a pedir el recibo, una migración nueva con `UPDATE catalogo.tipo_documento SET consulta_sistema = false WHERE clave = 'PREDIAL'`.

## 2026-12-09 · La sesión ya no se escribe en cada request

- **Qué cambió:** `TocarSesion` renueva `seguridad.sesion.ultimo_uso` a lo más una vez por minuto (`AND ultimo_uso < @ahora - interval '1 minute'`). La inactividad de 30 minutos puede cumplirse hasta un minuto antes.
- **Por qué:** primer arreglo del #265 (PAK-8). Cada GET con sesión actualizaba la misma fila; las cuatro teselas que pide el mapa a la vez, y cualquier ráfaga de una misma sesión, se formaban en el candado de esa fila con la conexión del pool ocupada. Falta medir en staging con k6 el resto de sospechas (pool, conteo de `cambio_mapa` por tesela, RLS de la bandeja), anotadas en el issue.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <commit>`.

## 2026-12-09 · Componentes compartidos de interfaz (KAT-16, #198)

- **Qué cambió:** se unificaron el regreso entre pantallas, el selector de archivos, las secciones informativas, los selectores con etiqueta y el formato de direcciones. Se eliminó la implementación duplicada de cada caso.
- **Por qué:** reducir componentes y formatos repetidos sin alterar los flujos ni los datos que muestran.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Áreas del equipo en el README y captura 3D que sí muestra los edificios

- **Qué cambió:** la tabla «Equipo» del README lleva el área de cada quien (Frontend, Cartografía e infraestructura, Seguridad y acceso, Padrón y movimientos, Trámites y documentos, Operación del personal y Pagos). La captura 3D (`docs/capturas/03-vista-3d.jpg`, antes `03-mis-predios-3d.jpg`) se toma en el visor del personal, acercada a un predio con edificio con `CAPTURA_3D_BUSCAR`: los predios del ciudadano demo son baldíos y la vista salía sin volúmenes.
- **Por qué:** pedido de Pako al revisar la portada del repositorio.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <commit>`.

## 2026-12-09 · Responsable de la orden de alta y lotes vacíos en 3D (PAK-20, #317)

- **Qué cambió:** las órdenes de alta activas muestran al responsable del caso y permiten que continúe el trazo tras una reasignación. La migración 0072 muestra como lote vacío los predios sin construcciones vigentes y actualiza sus piezas 3D al cambiar la captura.
- **Por qué:** el Gestor necesita identificar la orden que le corresponde desde que se abre, y la vista 3D debe basarse en las construcciones registradas en el padrón.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Si ya se aplicó la migración 0072, restaurar las funciones y reconstruir la caché de piezas 3D en una migración posterior.
## 2026-12-09 · El ciudadano puede cancelar hasta una hora después de enviar su trámite (DIO-12)

- **Qué cambió:**
  - `POST /tramites/{folio}/cancelar` también funciona en «En revisión», hasta una hora después del envío y mientras ningún Gestor lleve el caso ni haya cobros propuestos. Si ya no se puede, responde 409 con el motivo. En «Recibido» se cancela siempre, como antes.
  - La regla está en `Cancelacion.Evaluar` (`Catastro.Core`). La hora sale del historial (el paso de «Recibido» a «En revisión»), sin campo nuevo ni migración. Lo que volvió a revisión desde otro estado ya no se cancela.
  - El detalle del trámite trae `cancelacion` (`puede`, `hasta`, `motivo`), solo para quien lo solicitó.
  - Web: el botón dice la hora límite («Puedes cancelarlo hasta las 13:12…») y la pantalla vuelve a consultar cada 30 segundos; si vence o un Gestor toma el caso, en su lugar sale el motivo.
  - El borrador del predio de un alta queda igual que al cancelar en «Recibido»: sigue `en_tramite`.
  - Contrato, cliente generado y ERS §8.1 al día. Pruebas: core, integración (`Dio_12_…`) y e2e.
- **Por qué:** RF-TRA (cancelación). Al pasar a revisión ya no se podía cancelar, aunque nadie lo hubiera visto. Cierra DIO-12 (#294).
- **Commit:** `3983fe3`
- **Cómo revertirlo:** `git revert <hash>`. No hay migración; lo cancelado sigue cancelado.

## 2026-12-09 · Estados del tablero del personal (KAT-9, #191)

- **Qué cambió:** Inicio muestra indicadores en carga, errores con reintento y accesos para el Gestor según sus permisos. Se ajustó la fecha en móvil y el mensaje cuando no hay indicadores.
- **Por qué:** evitar que una consulta pendiente o fallida se muestre como un tablero vacío.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Vista 3D: el detalle precalculado va completo en todo zoom (#271)

- **Qué cambió:** documentación: la regla de nivel de la caché 3D ahora coincide en ADR-0009 y ERS RF-MAP-07 con el comportamiento real (los conjuntos precalculados se envían completos en nivel `alto` en todo zoom, con nota sobre las filas `medio` sin uso en `cartografia.pieza_3d`); sin cambio de código.
- **Por qué:** el issue #271 se revisó contra ADR-0009 y se decidió conservar el comportamiento medido.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Vincular sugiere los predios que están a tu CURP o RFC (EVE-8, parte 1 de #220)

- **Qué cambió:**
  - Nuevo `GET /api/v1/predios/vincular/sugerencias`, con la migración **0073** (`padron.predios_sugeridos`). Devuelve los predios cuyo dueño vigente tiene la CURP o el RFC que declaró la cuenta.
  - Solo da datos mínimos: colonia, tipo y los últimos 4 dígitos de la clave. No da acceso: para ver el predio hay que vincularlo con el folio del último recibo (RF-VIN-02).
  - No sugiere lo que la cuenta ya ve, ni los predios de un dueño que ya probó su identidad con otra cuenta.
  - El diálogo «Vincular un predio» muestra debajo «Predios a tu nombre». Al elegir uno se llena la CURP o el RFC y el cursor pasa al folio.
  - La sección mide lo mismo cargando, vacía o con datos, así que el diálogo no se mueve.
  - El contrato (`openapi.json`) agrega la operación `sugerencias_vinculacion` y los esquemas `SugerenciasVinculacion` y `PredioSugerido`.
- **Por qué:** RF-VIN-05: «los predios se sugieren por CURP o RFC y se vinculan con el folio».
- **Falta (parte 2 de #220):** que las coincidencias solo por nombre las decida un Gestor (G10).
- **Pruebas:**
  - Integración `Eve_8_SugerenciasPorCurpYRfc`: por CURP y por RFC; sin acceso al predio sugerido; deja de sugerirse al vincularlo; nada si el dueño ya probó su identidad; 403 para el personal. También pasa la prueba del contrato.
  - e2e en `mis-predios-mapa.spec.ts`: lista, elegir llena el dato, sin brincos al cargar y aviso sin sugerencias, en escritorio y teléfono.
  - Toda la integración: 277/277. Web: typecheck, 83 unitarias y build.
- **Commit:** `165f4c9`
- **Cómo revertirlo:** `git revert <hash>` y una migración nueva con `DROP FUNCTION padron.predios_sugeridos()`. No toca datos.

## 2026-12-09 · Presentación del repositorio: insignias, equipo, plantilla de PR y política de seguridad

- **Qué cambió:** el README lleva insignias (CI, versión, sitio en línea y stack), un enlace a todas las versiones y la sección «Equipo» con el dueño de cada módulo. Nuevos `.github/pull_request_template.md` (lo que se revisa antes de fusionar) y `SECURITY.md` (las fallas se reportan en privado). En GitHub, fuera del repo: descripción, sitio y temas del «About», y los releases de la v0.5.0 a la v0.11.1 con sus notas de `docs/versiones/`.
- **Por qué:** el repositorio es público y no tenía descripción ni releases después de la v0.4.1.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <commit>`. El «About» y los releases se editan en GitHub.

## 2026-12-09 · Navegación y apariencia del personal (KAT-8, #190)

- **Qué cambió:** la barra del personal incorpora los controles de accesibilidad. El menú usa la paleta oscura del tema, recibe foco visible y distingue la bandeja de sus accesos filtrados.
- **Por qué:** mantener visible el foco al navegar con teclado e identificar una sola sección activa.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Altas rurales y propuestas de manzana desde el editor (PAK-19, #300)

- **Qué cambió:** las altas rurales sin manzana validan con un sector 900–999. El Director lo registra al autorizar, en la misma transacción que asigna la clave. Desde el editor, el Gestor puede guardar el lote y proponer su manzana para aprobación en Zonas y valores.
- **Por qué:** registrar predios fuera de la mancha urbana y continuar el alta cuando falta cartografía en el padrón.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Si ya se aplicó la migración 0070, revertir sus funciones en una migración posterior. Los sectores, predios y propuestas registrados se conservan.

## 2026-12-09 · La representación pide instrumento público o carta poder notariada (EVE-7, #219)

- **Qué cambió:**
  - Migración **0071**: el documento `CARTA_PODER` deja de llamarse «Carta poder simple con copia de INE de testigos» y ahora se llama «Instrumento público o carta poder notariada».
  - La condición en la cédula y en la constancia ahora dice «Solo si el predio es de otra persona: instrumento público o carta poder notariada».
  - La clave no cambia y acepta cualquiera de los dos documentos. El Gestor rechaza, con motivo, una carta simple o sin notariar.
  - El expediente del alta de otra persona, la cédula y la constancia de un predio ajeno ya la piden como obligatoria. Sin ella no se pueden mandar a revisión.
- **Por qué:** RF-MOR-04 y RF-MOR-05 piden instrumento público o carta poder notariada, no una carta simple.
- **Pruebas:**
  - `Rf_Mor_03_SeguirConPermisoDelDueno` revisa que la cédula, la constancia y el alta de otra persona pidan «Instrumento público o carta poder notariada» como obligatorio. Falla sin la migración.
  - La misma prueba revisa que, sin ella, «enviar a revisión» responda 409 y el trámite se quede en «recibido», y que una carta simple se rechace.
  - Toda la integración: 276/276.
- **Pendiente de otra área:** los textos públicos de la Ayuda y de las fichas de trámites todavía dicen «carta poder simple» (#368, Kat).
- **Commit:** `9493216`
- **Cómo revertirlo:** `git revert <hash>` y una migración nueva que regrese el nombre y las condiciones. No borra datos.

## 2026-12-09 · Proporciones de las pantallas de acceso

- **Qué cambió:** se recuperaron el panel institucional más ancho, el fondo con patrón y las columnas de igual altura. Los errores generales aparecen al final del formulario para mantener los campos cerca del encabezado.
- **Por qué:** recuperar la composición anterior del acceso sin perder la navegación por teclado ni desplazar los campos al mostrar un error.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Inicio directo en el mapa para ciudadanos y guarda en el visor municipal (PAK-14, #272)

- **Qué cambió:**
  - `destinoConSesion` (`apps/web/src/lib/roles.ts`): sin `volver`, `CIU` y `MOR` entran directo a `/mis-predios`; `GES`, `DIR` y `ADM` siguen entrando a `/personal`.
  - `segundo-factor.tsx` refresca la sesión con `fetchQuery(consultaSesion())` y navega con `destinoConSesion` y `{ href }`, respetando `volver` con parámetros de consulta en lugar de usar un destino fijo.
  - `exigirPermiso` (`apps/web/src/lib/sesion-guardia.ts`) protege `/personal/visor-catastral` en `beforeLoad`: sin `predio:ver:todos` redirige a `/error/403`.
- **Por qué:** al iniciar sesión como ciudadano o persona moral no se abría el mapa de «Mis predios», el segundo factor perdía los parámetros de `volver` y el visor municipal no validaba el permiso al abrir la URL directa (#272, PAK-14).
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos, contrato ni migraciones.
## 2026-12-09 · Consultas con reintento en trámites, pago, recibos e identidad (KAT-6, #188)

- **Qué cambió:** las pantallas muestran un error con reintento cuando falla la consulta. Identidad y trámites comparten el selector de archivos de hasta 15 MB. Se ajustaron las superficies del pago, el nombre accesible del pago confirmado y el espacio del pago predial.
- **Por qué:** las consultas fallidas dejaban indicadores de carga permanentes y el selector de Identidad carecía del límite del expediente.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Seguir un predio ajeno ya no se traba cuando cambia de dueño (EVE-6, #218)

- **Qué cambió:**
  - Migración **0069**: `padron.retirar_seguimientos_de_exduenos` pasa a «retirado» la aceptación de quien ya no es dueño.
  - Se llama al transmitir el predio, desde `quitar_vinculos_de_exduenos`, y también al volver a pedir el seguimiento, por si el dueño cambió por otro camino.
  - Antes, la aceptación seguía en «aceptado»: ya no daba acceso, pero tampoco dejaba pedirlo otra vez («Ya pediste seguir ese predio»).
  - Las solicitudes pendientes se quedan; el dueño nuevo las ve y decide.
- **Por qué:** RF-MOR-03: se sigue un predio ajeno solo con permiso de su dueño, y el dueño de ahora es quien decide.
- **Pruebas:** `Eve_6_SeguirUnPredioQueCambiaDeDueno` falla sin la migración y pasa con ella. Revisa que, tras el cambio de dueño, la notaría pierde el acceso y puede pedirlo otra vez, que el acceso vuelve solo cuando acepta el dueño nuevo, y que un cambio de dueño por otro camino también se destraba al volver a pedir. Toda la integración: 272/272.
- **Commit:** `c2e1cad`
- **Cómo revertirlo:** `git revert <hash>` y una migración nueva que regrese `pedir_seguimiento` y `quitar_vinculos_de_exduenos` a como estaban en la 0042 y la 0068. No borra datos.

## 2026-12-09 · Quien vende su parte pierde también el acceso que tenía por vínculo (EVE-5, #217)

- **Qué cambió:**
  - Migración **0068**: `padron.quitar_vinculos_de_exduenos`, que corre al autorizar un cambio de propietario, ahora revisa **quién vinculó** (`persona_id`, que es lo que mira la RLS) y no solo **con los datos de quién** (`propietario_id`).
  - Si quien vinculó sigue siendo dueño, conserva su vínculo.
  - Si no lo es, se borra cuando el dueño cuyos datos probó dejó de serlo, o cuando quien vinculó fue dueño y vendió.
  - El familiar que nunca fue dueño conserva el acceso mientras el dueño cuyos datos probó lo siga siendo, como antes.
  - Antes, un cotitular que vendía y se había vinculado con los datos de otro cotitular que se quedaba seguía viendo el predio. Y un dueño que se quedaba, vinculado con los datos de quien vendió, perdía su vínculo.
- **Por qué:** RF-MOV-11: al transmitir, quien deja de ser dueño pierde el acceso.
- **Pruebas:** `Rf_Mov_11_TransmiteSoloUnaParteYQuitaAccesos` agrega los dos vínculos cruzados. Falla sin la migración (Ana sigue viendo el predio) y pasa con ella. Toda la integración: 266/266.
- **Commit:** `34edb3d`
- **Cómo revertirlo:** `git revert <hash>` y una migración nueva que regrese la función a la versión de la 0036. No borra datos al aplicarse; solo cambia qué vínculos se quitan en las transferencias siguientes.

## 2026-12-09 · El plano del alta no va al Director sin una visita procedente (EVE-4, #216)

- **Qué cambió:**
  - `POST /ordenes-trabajo/{id}/enviar` de un alta revisa la **visita más reciente** del trámite (`IRepoOrdenes.UltimaVisita`). Sin visita, con la visita pendiente o si resultó improcedente, responde 409 con el motivo (`ReglasOrdenes.MotivoVisita`). Si fue procedente, avanza como antes.
  - Después de una visita improcedente se puede programar otra; cuenta la última.
  - El alta de oficio de un bien municipal, ejido o institución (RF-MOV-10) no lleva visita y no cambia.
  - Antes, el trazo y el envío no revisaban la visita, así que el plano llegaba al Director aunque nadie hubiera ido al predio.
- **Por qué:** RF-MOV-08: «se paga, GES visita y traza, y DIR autoriza el plano».
- **Pruebas:**
  - Core: `Eve_4_ElPlanoDelAltaEsperaLaVisita`, con los cuatro casos;
  - integración `Rf_Edi_AltaDePuntaAPunta`: sin visita, pendiente e improcedente dan 409; con otra visita procedente se envía. `AltaPagada` ahora registra su visita;
  - toda la integración: 266/266.
- **Commit:** `cc124d1`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos, contrato ni migraciones.

## 2026-12-09 · Controles y errores de Mis predios (KAT-5, #187)

- **Qué cambió:** Agregar predios se ubica debajo de los controles superiores del mapa en móvil. La lista, el mapa y la ficha muestran su propio error con reintento. Se ajustaron los encabezados, las pestañas y los textos de los diálogos.
- **Por qué:** mantener los controles disponibles y permitir recuperarse de una consulta fallida.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · El ciudadano manda su trámite a revisión con un botón (DIO-11)

- **Qué cambió:**
  - Subir el último documento obligatorio ya no pasa el trámite a «En revisión»: sigue en «Recibido», se pueden subir los opcionales (la carta poder) y se puede cancelar.
  - `POST /tramites/{folio}/enviar-revision` (`enviar_a_revision`, permiso `documento:subir:propios`): solo quien lo solicitó; 409 con los documentos que faltan, o si la constancia no se ha aceptado. El historial lo registra a nombre del solicitante (evento `EnviarARevision`).
  - Vale para todos los trámites con expediente del ciudadano y de la persona moral. Aceptar la constancia con su código tampoco la manda sola. Siguen avanzando solos la corrección de observaciones y los bienes exentos que abre el Gestor (RF-MOV-10).
  - El reparto automático (RF-CAS-05) cuenta desde el envío, sin cambios en la base. La fecha límite (RF-TRA-04) sigue contando desde la solicitud, como dice el acuse firmado.
  - Web: panel «Enviar a revisión» en el detalle del trámite; el aviso de arriba dice cuándo ya se puede enviar.
  - Contrato, cliente generado y ERS §8.1 al día. Pruebas: core, integración (`Dio_11_…`), unitaria web y e2e. Las pruebas de otros módulos que daban por hecho el paso automático ahora envían el trámite con `Escenario.EnviarARevision`.
- **Por qué:** RF-DOC-01 y RF-MOR-04. Quien tramita el predio de otra persona ya no podía subir la carta poder. Cierra DIO-11 (#293).
- **Commit:** `f814f16`
- **Cómo revertirlo:** `git revert <hash>`. No hay migración. Al revertir, lo que siga en «Recibido» con todo entregado no avanza solo: hay que subir otro documento o cancelarlo.

## 2026-12-09 · Páginas legales accesibles en móvil (KAT-4, #186)

- **Qué cambió:** Privacidad, Términos y Accesibilidad comparten un componente de sección. Las pestañas y los enlaces largos se adaptan al ancho disponible y los encabezados conservan su jerarquía.
- **Por qué:** mantener el contenido legible a 360 px con el texto ampliado al 125 %.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Diseño unificado de las pantallas de acceso (KAT-3, #185)

- **Qué cambió:** las seis pantallas comparten un panel lateral compacto y un formulario amplio. El selector de registro funciona con teclado y los errores de recuperación tienen espacio reservado.
- **Por qué:** dar un comportamiento consistente al cambiar de pantalla, tema o tipo de persona.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.
## 2026-12-09 · Un archivo con formato no válido dice qué corregir (DIO-10)

- **Qué cambió:**
  - `SubirDocumento.tsx`: si la API rechaza el archivo, el aviso muestra el motivo del campo (`campos.archivo`, o el primero de `campos`), por ejemplo «Solo se aceptan PDF, JPG o PNG». Sin campos (409) muestra el detalle, y el título solo si no hay nada más.
  - El selector de archivos declara también las extensiones (`.pdf,.jpg,.jpeg,.png`), para que no ofrezca HEIC ni WebP.
  - Pruebas: `e2e/expediente-tramite.spec.ts` (422 con `campos.archivo` y 409 sin campos).
- **Por qué:** RF-DOC-01. El aviso decía solo «Hay datos por corregir». Cierra DIO-10 (#292).
- **Commit:** `8c24fad`
- **Cómo revertirlo:** `git revert <hash>`. No hay migración ni cambia datos.

## 2026-12-09 · El diálogo de «Regresar» nombra el documento que se corrige (MIG-1, #234)

- **Qué cambió:** en `FirmaDirector.tsx`, al regresar una constancia, el diálogo dice «volverá a subir: <documento elegido>» en vez de «el documento elegido». Sigue siendo la pantalla temporal; el diseño final es de Kat.
- **Por qué:** en la prueba en el navegador del #234, el Director no veía en la confirmación cuál documento iba a reabrir.
- **Commit:** `533b78d`
- **Cómo revertirlo:** `git revert <hash>`. No escribe en la base.

## 2026-12-09 · Contraste y verificación desde la portada (KAT-1, #183)

- **Qué cambió:** las fichas mejoran el contraste, los pasos usan encabezados y el formulario de portada abre el documento con el código del QR.
- **Por qué:** el verificador público usa un código de verificación y la portada enviaba un folio que se perdía al navegar.
- **Commit:** `6d88e0a` (fusionado con merge commit `3f2d5e7`)
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Las pruebas del mapa aguantan correr dos veces sobre la misma base (#335)

- **Qué cambió:** en `PrediosPruebas.cs`, `Rf_Map_03_CacheDeTeselasDelPersonal` coloca su predio según el id (antes, posición fija: traslape en la segunda corrida) y compara la tesela guardada con la versión del mapa del momento en que se guardó, repitiendo si otra prueba en paralelo la cambia a la mitad (así falló en el CI de `develop`). `Rf_Map_03_TeselaFiltradaPorRolConCache` también coloca su pareja según el id; `Rf_Map_07_VolumenIlustrativoPorCategoria` no reusa un `uuid_publico` ya tomado; `Rf_Map_07_DetalleMedioEnSatelitalDesdeZ16` recalcula el dígito verificador al pasar el predio a nivel 01 (dejaba claves inválidas y la búsqueda del Gestor respondía 422 en la corrida siguiente).
- **Por qué:** issue #335. El CI de `develop` falló por la primera; las otras tres fallaban al repetir `make test` sin borrar la base.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <commit>`. Solo cambia pruebas.

## 2026-12-09 · Componentes base accesibles (KAT-13, #195)

- **Qué cambió:** los badges destructivos usan el texto del tema, los diálogos se desplazan en pantallas bajas y anuncian «Cerrar», las pestañas pueden crecer y los campos multilínea usan el estilo del resto del formulario.
- **Por qué:** mantener el contraste y los controles visibles en móvil, y reservar espacio para el error de ingreso.
- **Commit:** `39a412e` (fusionado con merge commit `d58eab9`)
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Filtro y textos de Ayuda (KAT-2, #184)

- **Qué cambió:** el buscador revisa las preguntas y el contenido de las respuestas. Se actualizaron los controles, encabezados, enlaces y textos de vigencia, recuperación, clave catastral y cuentas de notarías.
- **Por qué:** las respuestas con formato aparecían incluso cuando no coincidían con la consulta.
- **Commit:** `31d5a08` (fusionado con merge commit `21a4d3a`)
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · El predial de un predio exento no abre una orden (JES-3)

- **Qué cambió:** la consulta predial responde sin bimestres cobrables ni pago en curso cuando el padrón marca el predio como exento. Al intentar iniciar el pago se informa de la exención antes de crear o reutilizar una orden. Recibos toma la exención de la ficha existente para distinguirla de un saldo al corriente.
- **Por qué:** issue #243 (RF-PAG-08). El ciudadano podía abrir una orden que el cobro rechazaría.
- **Orden anterior:** si el predio se vuelve exento, la orden se conserva y el cobro existente impide crear intentos nuevos. Queda por definir qué hacer con referencias externas generadas antes de la exención.
- **Commit:** `pendiente`
- **Cómo revertirlo:** revertir el cambio de código. No requiere migración.

## 2026-12-09 · Una carga fallida en un trámite ya no deja el archivo huérfano (DIO-6)

- **Qué cambió:**
  - `ServicioTramites.SubirDocumento` usa la misma limpieza que «Mi identidad» (CES-11): antes de guardar el archivo encola `limpiar_archivo` con su llave, para dentro de 15 minutos, en la transacción que valida la subida.
  - Si algo falla después de guardarlo y antes de confirmar (la segunda validación, el `INSERT`, la red), borra el archivo de inmediato y deja que el error siga. Si falla al confirmar, decide el trabajo con lo que diga la base.
  - Prueba: `Dio_6_UnaCargaFallidaNoDejaArchivosSinFila` (integración).
- **Por qué:** el archivo se subía antes de la segunda validación y del `INSERT`; si algo fallaba, quedaba un objeto sin fila en R2. Cierra DIO-6 (#230).
- **Commit:** `9e21718`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · La fusión solo se autoriza si el trazo es la unión de los predios (EVE-3, #215)

- **Qué cambió:**
  - Al validar el trazo de una fusión, en el editor y otra vez al autorizar, se compara con la **unión real de las geometrías** de los predios que se fusionan: cuánto deja fuera y cuánto agrega fuera de ella, en m² (UTM 15N). Lo hace `IRepoOrdenes.DiferenciaConUnion`.
  - Si cualquiera de las dos cosas pasa la tolerancia, la orden no valida y no se puede autorizar. La tolerancia es la misma de la subdivisión: 0.5 % de la superficie, y al menos 1 m² (`ReglasOrdenes.Tolerancia`). El mensaje dice, por ejemplo, «El trazo deja fuera 100 m² de los predios que se fusionan» o «El trazo agrega 10 m² fuera de los predios que se fusionan».
  - Antes solo se revisaba que fuera un polígono válido y sin traslapes, así que se podía autorizar un perímetro editado distinto a la unión.
- **Por qué:** RF-MOV-03: la fusión une predios colindantes; no puede ganar ni perder terreno.
- **Pruebas:**
  - Core: `Eve_3_*`;
  - integración `Rf_Mov_03_04_FusionYSubdivision`: medio trazo y uno 1 m más ancho se rechazan, y la unión exacta valida;
  - toda la integración: 265/265.
- **Commit:** `e71b669`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos, contrato ni migraciones.

## 2026-12-09 · La subdivisión ya no repite claves cuando la manzana llega al lote 999 (EVE-2, #214)

- **Qué cambió:**
  - Al asignar la clave de un predio nuevo, `UbicacionParaClave` (`Infra/Postgres/Ordenes.cs`) devuelve el siguiente número de lote sin recortarlo. Antes, `lpad(…, 3, '0')` convertía el lote 1000 en «100», una clave que ya existía.
  - `UbicacionClave` (Core) dice si alcanzan las claves (`Alcanzan`, máximo 999) y por qué no (`SinClaves`).
  - La subdivisión revisa, **antes de dar de baja al madre**, que en cada manzana alcancen las claves para todos sus lotes. Si no alcanzan, el Director recibe 409 con el motivo y no cambia nada: el madre sigue activo y no se crea ningún lote. El alta revisa lo mismo para su predio.
- **Por qué:** RF-MOV-04 asigna claves consecutivas; repetir una rompe la clave catastral.
- **Pruebas:**
  - Core: `Eve_2_*`;
  - integración `Rf_Mov_03_04_FusionYSubdivision`: con el lote 999 ocupado, autorizar responde 409, el madre sigue activo y no hay lotes; sin él, se autoriza.
- **Commit:** `b60fe4d`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos ni migraciones.

## 2026-12-09 · El trazo queda dentro de la manzana y el editor da datos para trazar (PAK-9, PAK-18)

- **Qué cambió:**
  - Migración `0067`: `cartografia.validar_trazo` y el trigger `cartografia.fn_predio_geom` aceptan el trazo solo si la manzana lo cubre con 1 cm de margen (antes, 0.5 m). Lo mismo en `Infra/Postgres/Ordenes.cs` al asignar la clave y al revisar los lotes de una subdivisión contra el predio madre. El centímetro es la precisión de las coordenadas (7 decimales); se midió que ninguno de los 184 mil lotes sintéticos sale de su manzana ni 0.1 mm.
  - Editor: el contorno de las manzanas es más grueso y se ve desde el zoom 14; se iluminan la manzana bajo el cursor y la que dio la validación.
  - Editor: la tabla de vértices muestra 7 decimales (≈ 1 cm) y no reescribe un vértice que no se editó; antes, al pasar por la celda, lo redondeaba a 6 (hasta ~5 cm).
  - Editor: «Expediente del trámite» lista los documentos (croquis, escritura) y los abre encima del mapa (imagen o PDF) o en otra pestaña. `infra/caddy/Caddyfile` deja `X-Frame-Options DENY` en todo el sitio salvo en `/api/v1/tramites/*/documentos/*/archivo`, que pasa a `SAMEORIGIN` para que el PDF se pueda mostrar.
  - Importar trazo: además del archivo, se puede pegar el cuadro de construcción del plano (de Excel o del PDF). El CSV acepta tabulador, espacios, coma decimal con tabulador o «;», encabezados `este`/`norte`, y renglones sin encabezado de dos columnas (o tres con el número de vértice): deduce UTM 15N o grados y el orden por la magnitud y lo avisa. Un renglón con más o menos columnas es error (antes corría el vértice sin avisar), y con más de 500 vértices se corta antes de buscar cruces. La ayuda explica de dónde salen las coordenadas y trae ejemplos descargables en `apps/web/public/ejemplos/` (CSV en UTM, CSV en grados y KML).
  - Pruebas: integración (pegado al lindero pasa; 30 cm afuera lo rechazan la validación, el trigger y la subdivisión contra el predio madre), unitarias del importador (cuadro pegado, columnas de más, PDF, Excel en español, ejemplos) y e2e (expediente y pegado).
- **Por qué:** issues #267 (PAK-9, RF-EDI-03) y #299 (PAK-18, RF-EDI-01 y 06), del recorrido de un alta en local.
- **Commit:** `2a9caf6`
- **Cómo revertirlo:** `git revert <primero>^..<último>`. La función y el trigger viejos vuelven con una migración nueva que copie los de `0056`; no cambia datos.
## 2026-12-09 · Los adjuntos con vigencia vencen y el trámite en observaciones vence a los 15 días hábiles (DIO-5)

- **Qué cambió:**
  - Al registrar un documento cuyo tipo tiene vigencia (`catalogo.tipo_documento.vigencia_dias`; hoy solo el recibo predial, 365 días), se guarda su último día válido en `tramites.documento.fecha_vigencia` y se encola `vencer_documento` para el día siguiente.
  - `ManejadorVencerDocumento`: si el documento está aprobado y ya pasó su vigencia mientras se arma o revisa el expediente, queda «vencido» y hay que reemplazarlo. Si el trámite estaba en revisión, pasa a observaciones (evento nuevo `VencerDocumento`, del sistema), con su correo; si ya estaba en observaciones, se le vuelve a avisar. Si todavía no toca o el documento sigue en revisión, se reprograma.
  - Cada entrada a observaciones encola `vencer_observaciones`. `ManejadorVencerObservaciones` cuenta 15 días hábiles (con `Vencimiento`, DIO-7) desde la última entrada; si ya pasaron y no corrigió, el trámite vence (`VencerPlazo`) y el aviso «Tu trámite venció» va a la cola. Si no, se reprograma para el día siguiente al límite.
  - Los manejadores usan `IReloj`, así que las pruebas adelantan el reloj.
  - Pruebas: `Dio_5_AdjuntoVencidoPideReemplazoYObservacionesSinRespuestaVencen` (integración) y `PlazosPruebas` (core).
- **Por qué:** RF-DOC-02 y RF-TRA-04 (ERS §8): Core ya definía las transiciones a «vencido», pero nada las ejecutaba. Cierra DIO-5 (#229).
- **Commit:** `ab79ccf`
- **Cómo revertirlo:** `git revert <hash>`. Los trabajos `vencer_documento` y `vencer_observaciones` que queden en la cola se quedan sin manejador.

## 2026-12-09 · Solo el dueño abre fusión, subdivisión o baja (EVE-1, #213)

- **Qué cambió:**
  - `POST /tramites/movimiento` revisa, predio por predio, que quien lo pide sea **dueño vigente** con identidad probada (`IRepoOrdenes.EsDuenoVigente`). Si no lo es, responde 403 «Solo el dueño del predio puede pedir este movimiento». Antes bastaba con poder ver el predio, así que una notaría que lo sigue (RF-MOR-03) o lo tiene por instrumento, o alguien que lo vinculó y ya lo vendió, podía abrirle una baja o una fusión.
  - `GET /predios/mios` agrega `propio` (contrato y cliente generado).
  - En Mis predios, un predio que no es propio no ofrece movimientos y lo explica, aunque la cédula y la constancia siguen como antes (RF-MOR-05). La fusión solo lista los predios propios.
- **Por qué:** RF-MOV-03/04/05 piden al propietario, y RF-MOR-03/05 solo dejan ver el predio o pedir sus documentos.
- **Pruebas:**
  - integración `Rf_Mor_03_SeguirConPermisoDelDueno`: la notaría que sigue el predio pide la cédula, pero baja, subdivisión y fusión le dan 403; `propio` es falso para ella y verdadero para el dueño;
  - e2e `EVE-1 ·` en `movimiento.spec.ts`;
  - todo el backend (195 de Core y 262 de integración).
- **Commit:** `513105e`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos ni migraciones.

## 2026-12-09 · La constancia devuelta dice qué documento corrige el solicitante (MIG-1)

- **Qué cambió:**
  - Al regresar una constancia, el Director elige el documento que hay que corregir (`requisito` en `POST /tramites/{folio}/regresar`, cuerpo nuevo `RegresoDirector`). Sin él, o si ese documento no está aprobado, responde 422 y el trámite no se mueve.
  - Ese documento pasa a «rechazado» con el motivo del Director, y la revisión queda a su nombre. El solicitante ya puede volver a subir un documento rechazado, así que su pantalla no cambia. Al corregirlo, el trámite vuelve a revisión, el Gestor lo aprueba y, como ya estaba pagado, regresa a firma sin otra orden de pago.
  - La cédula no cambia: vuelve al Gestor y no acepta `requisito`.
  - Migración `0066_reabrir_documento.sql`: función `tramites.reabrir_documento` (SECURITY DEFINER). Por RLS solo el Gestor cambia documentos; la función deja al Director reabrir uno solo, el vigente y aprobado, con el trámite «por autorizar».
  - `Devolucion.DocumentoAReabrir` (Core) decide qué documento se reabre.
  - `FirmaDirector.tsx`: selector del documento para la constancia. Es temporal y usa componentes que ya existen; Kat decide el diseño final.
  - Pruebas: recorrido completo (devolver, corregir, aprobar y firmar sin otro cobro), la cédula sin `requisito` y las reglas en Core.
- **Por qué:** issue #234 (MIG-1, RF-CAS-04). La constancia regresada quedaba en observaciones con todo el expediente aprobado y el solicitante no tenía nada que corregir.
- **Commit:** `e7be5d1` (4 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. La función queda en la base (para quitarla, una migración con `DROP FUNCTION tramites.reabrir_documento(bigint, text)`). Los documentos que se reabrieron siguen «rechazados» hasta que el solicitante suba otro.

## 2026-12-09 · El plazo de 15 días hábiles respeta los periodos inhábiles largos (DIO-7)

- **Qué cambió:**
  - `DiasHabiles.SumarPorTramos` (`Catastro.Core`) pide los días inhábiles al calendario por tramos de 45 días, sin huecos, hasta completar los días hábiles. Antes se pedía una sola ventana de 45 días naturales y, con un periodo vacacional largo, los inhábiles que caían después se contaban como hábiles.
  - `IRepoTramites.Vencimiento(desde, dias)` lo usa con `catalogo.dia_inhabil`. La solicitud de cédula y constancia (fecha límite) y el plazo de oposición de un cambio de propietario exento ya lo usan.
  - Si el calendario no deja ningún día hábil en tres años, responde 409 en vez de quedarse en un ciclo.
  - Pendiente para sus dueños: `Predios/Ajenos.cs`, `Pagos/Servicio.cs` y `Ordenes/Servicio.cs` siguen con la ventana de 45 días; el cambio es una línea con `tx.Vencimiento(...)`.
  - Pruebas: `Dio_7_PeriodoVacacionalLargoCaeEnElDiaHabilCorrecto`, `Dio_7_SinVacacionesDaLoMismoQueAntes` y `Dio_7_UnCalendarioSinDiasHabilesNoSeCuelga` (core).
- **Por qué:** RF-TRA-04 (plazo de 15 días hábiles). Cierra DIO-7 (#231).
- **Commit:** `5d2b5ae`
- **Cómo revertirlo:** `git revert <hash>`. Los trámites ya creados conservan su fecha límite.

## 2026-12-09 · El webhook de Openpay conserva solo datos de auditoría (JES-1)

- **Qué cambió:** las notificaciones nuevas conservan tipo e identificador en sus columnas habituales. El JSON guarda únicamente el estado reconocido, el importe numérico y la referencia de orden válidos, cuando estén presentes. El aviso de verificación conserva su código en `openpay_id` y guarda un JSON vacío.
- **Datos anteriores:** la migración 0065 conserva las filas y sus metadatos y reduce únicamente el JSON a los mismos campos. La prueba SQL la aplica dos veces y comprueba que la segunda ejecución no reescribe filas.
- **Por qué:** issue #241. El JSON completo podía incluir datos de tarjeta y del cliente que la conciliación no usa. El aviso todavía encola la consulta a la pasarela y la confirmación se basa en esa consulta.
- **Commit:** `fe165ff`
- **Cómo revertirlo:** revertir el cambio de código no recupera el JSON descartado por la migración 0065. Coordinar el saneamiento con la actualización de la API para que solo se registren eventos minimizados.

## 2026-12-09 · El Director firma y el worker emite con la misma llave, la suya (MIG-2)

- **Qué cambió:**
  - `Llavero` (`Infra/Llavero.cs`): las llaves privadas que tiene el servidor, por `kid`. La principal (`FIRMA_LLAVE_PRIVADA_PATH` + `FIRMA_KID`) y un `<kid>.key` por Director en la carpeta de llaves (`FIRMA_LLAVES_DIR`; vacía, la carpeta de la principal). `Llavero.De(usuario)` da la llave con la que firma esa persona: vigente en `seguridad.llave_firma` y con su privada en el servidor (la más reciente si hay varias).
  - Autorizar (`ServicioTramites.Firmar`) y emitir (`EmisorDocumentos`, el worker) usan esa misma regla. La API ya no deja firmar con una llave que el worker no puede usar (409), y el worker firma con la llave de quien autorizó, no con la única del servidor.
  - `IRepoEmision.TieneLlave` pasa a `LlavesVigentes` (id y kid).
  - `make llave CORREO=<correo> KID=<kid>` crea y registra la llave de otro Director en la carpeta de llaves. `make llave` solo sigue igual.
  - Pruebas: dos Directores con llave vigente firman y cada documento sale con su llave y su firma verificable; quien no tiene su llave en el servidor no puede firmar; una emisión que falló porque faltaba la llave termina bien al reintentarla. Las pruebas que daban llave al Director usan `Escenario.LlaveDe`.
- **Por qué:** issue #235 (MIG-2, RF-TRA-10). La API aceptaba al Director con cualquier llave vigente y pasaba el trámite a «emitido», pero el worker solo tenía una llave y fallaba si era de otra persona: el trámite se quedaba sin cédula.
- **Commit:** `e32e0f4` (4 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. No hay migración. Las llaves creadas con `make llave CORREO=… KID=…` quedan en `seguridad.llave_firma` y en la carpeta de llaves.

## 2026-12-09 · Una carga fallida en «Mi identidad» no deja el archivo huérfano (CES-11)

- **Qué cambió:**
  - Antes de subir, `ServicioIdentidad.Subir` confirma la intención: encola `limpiar_archivo` con la llave, para dentro de 15 minutos. Si algo falla después de subir y antes de confirmar, borra el archivo en ese momento.
  - Trabajo nuevo `limpiar_archivo` (`ManejadorLimpiarArchivo`): si ninguna fila usa la llave, borra el objeto; si la carga terminó, no hace nada. Cubre también que la API se caiga a la mitad.
  - Migración `0064_archivo_en_uso.sql`: función `seguridad.archivo_en_uso(llave)` (SECURITY DEFINER) que revisa `seguridad.documento_identidad` y `tramites.documento`, porque el worker no tiene usuario en RLS. Sirve igual para DIO-6 (#230).
  - `IArchivos.Borrar` en memoria, disco y R2 (idempotente).
  - Pruebas: con el almacenamiento simulado, un fallo después de subir no deja archivo ni fila y sí deja la limpieza agendada; la limpieza borra lo huérfano y respeta lo que está en uso.
- **Por qué:** issue #210 (CES-11, RF-MOR-01).
- **Commit:** `60e549d`
- **Cómo revertirlo:** `git revert <hash>`. La función queda en la base (para quitarla, una migración con `DROP FUNCTION seguridad.archivo_en_uso(text)`); los trabajos `limpiar_archivo` pendientes se quedan en la cola sin manejador.

## 2026-12-09 · La recuperación manda un enlace por minuto (CES-8)

- **Qué cambió:**
  - `SolicitarRecuperacion` crea el enlace con `CrearTokenSiYaEspero`: bloquea la fila de la cuenta y solo crea el token (y encola el correo) si la cuenta no recibió otro en el último minuto (`ReglasCuentas.SegundosEntreRecuperaciones`). La respuesta sigue siendo 202 siempre.
  - Como `seguridad.token_un_uso` no guarda la fecha de creación, se deduce de `expira − vigencia`; no hay migración.
  - `recuperar.tsx`: la confirmación dice que otro enlace pedido antes de un minuto no se manda.
  - Pruebas: diez solicitudes seguidas (y diez simultáneas) responden 202 y encolan un solo correo; pasado el minuto, sale otro. `Rf_Cta_11_TresEnviosYCodigoLigadoASuEnlace` adelanta la ventana antes de pedir el segundo enlace.
- **Por qué:** issue #209 (CES-8, RF-CTA-07).
- **Commit:** `778d956`
- **Cómo revertirlo:** `git revert <hash>`. No hay migración ni cambia datos.

## 2026-12-09 · Las operaciones sensibles piden un segundo factor reciente (CES-6)

- **Qué cambió:**
  - `Sesion.ExigirReciente(permiso)`: además del permiso, pide un segundo factor de los últimos 30 minutos. Si venció, responde 403 con tipo `segundo-factor-reciente` (error `SegundoFactorVencido`).
  - Lo usan las operaciones sensibles: firmar trámites, autorizar órdenes, valores y cobros, alta de personal, cambiar rol, crear rol, fijar permisos y cancelar recibos. Lo demás sigue pidiendo solo el segundo factor de la sesión.
  - Web: ante ese error, cualquier mutación lleva a «Verificación de seguridad» con un aviso del porqué, y al confirmar regresa a la misma pantalla para repetir la operación.
  - `AGENTS.md` y `guia-equipo.md` agregan la fila del síntoma.
  - Pruebas: integración (vencido → 403 `segundo-factor-reciente`; reciente pasa; sin permiso, el 403 de siempre; lo no sensible sigue funcionando), unitaria web del reconocimiento del error y e2e del regreso.
- **Por qué:** issue #207 (CES-6, RF-CTA-08).
- **Commit:** `c53513f`
- **Cómo revertirlo:** `git revert <hash>`. No hay migración ni cambia datos.

## 2026-12-09 · Un código TOTP vale una sola vez y los fallos al enrolar bloquean (CES-4)

- **Qué cambió:**
  - Migración `0063_totp_ultimo_paso.sql`: columna `seguridad.usuario.totp_ultimo_paso` con el último paso de 30 s aceptado.
  - `Totp.Paso` dice a qué paso corresponde un código. `VerificarSegundoFactor` lo marca usado con un `UPDATE` atómico (`UsarPasoTotp`) y rechaza uno igual o anterior como código incorrecto, que suma al bloqueo de 5. Dos peticiones simultáneas con el mismo código: solo una entra.
  - `ConfirmarTotp` (enrolamiento) guarda el paso del código que lo confirmó, así que ese código ya no sirve para verificar otra sesión; además, sus códigos malos suman al bloqueo de 5 y una cuenta bloqueada no puede enrolar (403).
  - Reiniciar el TOTP desde administración limpia también `totp_ultimo_paso`.
  - Pruebas: el mismo código entra una sola vez, el simultáneo entra una vez, cinco fallos al enrolar bloquean, y `Totp.Paso` con el vector del RFC 6238.
- **Por qué:** issue #205 (CES-4, RF-CTA-08).
- **Commit:** `afdc8fc`
- **Cómo revertirlo:** `git revert <hash>`. La columna queda en la base; para quitarla, una migración nueva con `ALTER TABLE seguridad.usuario DROP COLUMN totp_ultimo_paso`.

## 2026-12-09 · El ingreso no revela el bloqueo y los fallos simultáneos sí cuentan (CES-5 y CES-7)

- **Qué cambió:**
  - `RegistrarFalloAcceso` suma el fallo en la base con un solo `UPDATE` (`intentos_fallidos + 1`, y al quinto bloquea 15 minutos y reinicia el contador). Lo usan el ingreso, el TOTP y la e.firma; se quita `Usuario.RegistrarFallo`, que leía el contador y guardaba un valor absoluto.
  - Una contraseña demasiado corta ya cuenta como fallo (antes salía antes de contarse).
  - Con datos incorrectos, una cuenta bloqueada por el administrador, dada de baja o bloqueada por intentos responde igual que una que no existe (401). El bloqueo del administrador y la baja solo se dicen a quien ya dio la contraseña correcta (403).
  - Durante el bloqueo temporal no se revisa la contraseña y siempre responde 401: si respondiera distinto al acertar, el bloqueo no frenaría a quien adivina.
  - `ingreso.tsx`: el aviso de datos incorrectos dice además que cinco fallos bloquean la cuenta 15 minutos. `AGENTS.md` y `guia-equipo.md` actualizan la fila de «cuenta bloqueada».
  - Pruebas: cinco fallos simultáneos bloquean, cinco contraseñas cortas bloquean, y bloqueada/baja/bloqueo temporal responden como una cuenta inexistente.
- **Por qué:** issues #206 (CES-5, RF-CTA-06) y #208 (CES-7, RF-CTA-10).
- **Commit:** `66d6788`
- **Cómo revertirlo:** `git revert <hash>`. No hay migración ni cambia datos.

## 2026-12-09 · El avalúo aplica el demérito de las construcciones (DIO-3)

- **Qué cambió:**
  - `Valuar.Calcular` (`Catastro.Core`) multiplica cada construcción por su demérito: valor = área × valor de la tipología × conservación × edad. Recibe el año del avalúo: la emisión usa el año en que se emite y la captura del Gestor, el año en curso, así que la captura y el PDF dan el mismo valor.
  - `DemeritoConstruccion`: conservación bueno 1.00, regular 0.85 y malo 0.70 (un código que no está en el catálogo no castiga); edad, 1 % menos por año, sin bajar de 0.60. Son valores provisionales: el catálogo de E sigue «por confirmar con el ingeniero» en la descripción del proyecto.
  - La cédula imprime el factor de cada construcción en la columna «DEM.» (`cedula.typ`); las cédulas ya emitidas no lo traen y muestran «—».
  - Pruebas: `Rf_Tra_06_MismaAreaYTipologiaConDistintoDemeritoValenDistinto`, `Rf_Tra_06_DemeritoPorConservacion` y `Rf_Tra_06_DemeritoPorEdad` (core).
- **Por qué:** RF-TRA-06 (construcción = Σ área × valor por tipo × deméritos). Antes solo se aplicaban los coeficientes del terreno. Cierra DIO-3 (#227).
- **Commit:** `b71cc6b`
- **Cómo revertirlo:** `git revert <hash>`. No hay migración; las cédulas emitidas guardan su valor y no cambian.

## 2026-12-09 · La escritura se coteja con el titular del trámite (DIO-4)

- **Qué cambió:**
  - Al aprobar la escritura de una cédula, ventanilla escribe el nombre del titular tal como aparece en ella (`titular_documento` en `POST /api/v1/tramites/{folio}/documentos/{id}/revision`). El servidor lo compara con el titular del trámite y, si no coincide o falta, responde 422 con el motivo y el documento sigue en revisión.
  - La comparación (`CotejoTitular`, en `Catastro.Core`) ignora mayúsculas, acentos, signos y el orden de las palabras: «NÚÑEZ PÉREZ, MARÍA JOSÉ» coincide con «María José Núñez Pérez»; una palabra de más o de menos no.
  - Aplica a la cédula (la constancia no pide escritura, pero si un día la pide, también se coteja); en los movimientos la escritura puede nombrar a otra persona y su revisión no cambia. La INE y los demás documentos se aprueban igual que antes.
  - En la bandeja, «Aprobar» la escritura abre un diálogo de cotejo que muestra el titular del trámite y pide el nombre del documento (`RevisarDocumento.tsx`). `DialogoMotivo` acepta otra etiqueta para el campo y pinta arriba los errores de otros campos.
  - Pruebas: `Rf_Doc_06_EscrituraSeCotejaConElTitular` (integración) y `CotejoPruebas` (core). Las pruebas que aprueban la escritura mandan el titular.
- **Por qué:** RF-DOC-06 (el titular del documento de propiedad debe coincidir con el del trámite). Cierra DIO-4 (#228).
- **Commit:** `ce4ae40`
- **Cómo revertirlo:** `git revert <hash>`. No hay migración.

## 2026-12-09 · La constancia de no adeudo comprueba los últimos 30 bimestres antes de cobrar y al firmar

- **Qué cambió:** la constancia de no adeudo ahora verifica el adeudo predial no prescrito (últimos 30 bimestres / 5 años con `padron.predial_prescrito`) al solicitar el trámite, al aprobar el expediente antes de pasar a pago, antes de abrir la orden de pago en `ServicioPagos.Pagar` y en `DatosEmision` / `Firmar` (antes `DatosEmision` solo revisaba los últimos 3 años y el adeudo no se comprobaba antes del cobro). Se agrega la prueba de integración `Rf_Tra_02_ConstanciaCompruebaAdeudo30BimestresAntesDeCobrarYFirmar`.
- **Por qué:** evitar cobrar la constancia a predios con adeudo y alinear la verificación con la regla de prescripción de 30 bimestres (RF-TRA-02, #225).
- **Commit:** `cb2b192`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Acuse de recibo firmado de la solicitud (migración 0062, DIO-2)

- **Qué cambió:**
  - Al pedir una cédula o una constancia de no adeudo se encola `emitir_acuse`. El worker genera el PDF (`Plantillas/acuse.typ`), lo firma con la llave del sistema, como el recibo oficial, y lo registra en `tramites.documento_emitido` con tipo `acuse` y sin vencimiento (RF-44). `tramites.acuse_solicitud` apunta a ese documento y guarda la firma como sello.
  - El acuse lleva folio `ACU-<folio del trámite>`, fecha y hora de recepción, fecha límite (15 días hábiles), solicitante con su CURP o RFC, titular, predio y los documentos que pide el expediente, con su QR al verificador público.
  - La migración `0062` liga `acuse_solicitud` con `documento_emitido` y deja un solo acuse por trámite aunque el worker reintente.
  - `GET /api/v1/tramites/{folio}/acuse/pdf` (`pdf_acuse`): lo descarga quien ve el trámite; 404 si es ajeno o si aún no se emite. En la ficha del trámite, el botón «Descargar acuse de recibo» (`AcuseRecibo.tsx`).
  - Pruebas: `Rf_Tra_03_AcuseFirmadoUnoPorTramiteYSoloParaQuienLoVe` (integración) y las de `AcusePruebas` en core.
- **Por qué:** RF-TRA-03 (folio y acuse de recibido con sello digital) y ERS §7.2: la solicitud devuelve «folio + acuse + lista de requisitos». Cierra DIO-2 (#226).
- **Commit:** `ad95e51`
- **Cómo revertirlo:** `git revert <hash>`. La migración aplicada y los acuses ya emitidos se quedan; sin el trabajo, los `emitir_acuse` encolados quedan sin manejador.

## 2026-12-09 · La cédula y la constancia ya no piden el recibo predial (migración 0061, DIO-9)

- **Qué cambió:**
  - La migración `0061` quita el «Último recibo de predial pagado» (`PREDIAL`) de los requisitos de `cedula` y `no_adeudo` en `catalogo.requisito_tramite`. El tipo de documento se queda, y también el folio del recibo que se pide al vincular un predio (RF-VIN-02).
  - `Documentos.Situacion` (`Catastro.Core`) solo cuenta los documentos que el trámite pide hoy. Un recibo predial subido antes, rechazado o todavía en revisión, ya no deja atorado un trámite en curso: la pantalla no lo muestra y el ciudadano ya no lo puede volver a subir. Lo mismo aplica si el Administrador quita un requisito desde Catálogos.
  - Pruebas: `Rf_Doc_04_ExpedienteNoPideReciboPredial` (integración) y `Rf_Doc_04_DocumentoQueYaNoSePideNoDetieneElTramite` (core). `Rf_Doc_05`, `Rf_Doc_07` y `Rf_Pag_08` usan la escritura donde antes usaban el recibo predial.
  - Cierra DIO-9 (#233, antes tarea 17 de `pendientes.md`). Un trámite que ya estuviera en «observaciones» solo por el recibo predial no se mueve solo: queda en un issue aparte.
- **Por qué:** RF-DOC-04 (lo que el sistema ya tiene se consulta, no se pide). El predial de cada predio ya está en `padron.historial_predial` y la constancia revisa el adeudo por su cuenta; la tarjeta de la portada ya decía «Tu recibo predial lo consultamos nosotros». Lo encontró Eve.
- **Commit:** `e884653`
- **Cómo revertirlo:** `git revert <hash>` no deshace la migración aplicada; para volver a pedirlo, el Administrador lo agrega en Catálogos (requisito de trámite) o una migración nueva con el `INSERT` de la 0010.

## 2026-12-09 · El frente se mide en UTM y la espiral desempata por distancia al centro

- **Qué cambió:** al activar un predio, el tramo de frente se elige entre los 10 tramos más cercanos según el índice, pero midiendo en UTM 15N y no en grados. En la numeración en espiral, los lotes con el mismo azimut van del más cercano al centro de la manzana al más lejano, en lugar de seguir el orden de captura.
- **Por qué:** RF-EDI-02 pide UTM 15N para distancias y RF-EDI-05, una espiral desde el centroide (#273).
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`. Los predios ya activados conservan su frente y su número.

## 2026-12-09 · Zona, servicio y manzana quedan fechados el día en que se aprueban

- **Qué cambió:** con la migración 0060, `catalogo.decidir_propuesta` guarda como fecha de zona, servicio y manzana el día de la aprobación, tanto en la propuesta como en `servicio_tramo`. Antes guardaba el día de la propuesta. Mientras está pendiente, la tabla de Valores dice «Al aprobarse». Suelo y construcción conservan la vigencia que eligió el Gestor.
- **Por qué:** esos cambios se aplican al aprobarse, y la fecha mostraba otra cosa (RF-VAL-01, #268).
- **Commit:** `f140fa9`
- **Cómo revertirlo:** `git revert <hash>`. La función queda como en la 0043 solo con una migración nueva que la reponga. Las propuestas ya aprobadas conservan su fecha.

## 2026-12-09 · Números de manzana desde z15.5 y de lote en el visor municipal

- **Qué cambió:** el número de manzana aparece junto con las manzanas, desde z15.5 (antes, desde z16.5). El visor catastral del personal muestra el número de lote desde z18, como ya lo hacía Mis predios.
- **Por qué:** RF-MAP-02 pide números de manzana desde z15.5 y de lote desde z18 (#270). Regiones y colonias se dejan sin traslape (12.5 a 14 y 14 a 15.5): la ERS da rangos que se enciman y la pirámide escalonada es lo que se eligió desde #21.
- **Commit:** `3cd6d52`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Filtros por zona, uso y tipo de registro en la búsqueda del personal

- **Qué cambió:** `GET /predios` acepta `zona`, `uso` y `tipo_registro`, que se combinan con la búsqueda por texto. Un valor desconocido responde 422 con su campo. Si el predio no tiene zona propia, toma la de su región. El visor catastral agrega tres selectores que se guardan en la URL y permiten buscar sin texto.
- **Por qué:** completar RF-MAP-04 (#269).
- **Commit:** `64c3074`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Documentación al día con los cinco roles y los BPMN definitivos

- **Qué cambió:**
  - `guia-equipo.md`: se quita «El Director no puede autorizar un alta: entra con `aut@`», porque `aut@` está bloqueada y el Director sí autoriza altas. Las migraciones van hasta la 0059 y la siguiente libre es la 0060.
  - Datagen y `PLAN.md` dicen `mor@demo` en lugar de `not@demo`.
  - En la ERS §14.2, la columna «BPMN» usa los códigos de `bpmn-roles.drawio`: RF-ROL-02 → M2, RF-CAS-02 → G2 y S6, RF-CAS-04 → S7 y sin la C8, que no existe, y RF-COB-01 → D6.
- **Por qué:** la documentación seguía con los roles y la numeración viejos (#252).
- **Commit:** `5d74dbb`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Al importar un trazo, «Usar este trazo» espera la validación

- **Qué cambió:** en `DialogoImportarTrazo.tsx`, el botón «Usar este trazo» queda deshabilitado mientras el servidor revisa traslapes y manzana. Se agrega la e2e `RF-EDI-06` en `editor.spec.ts`.
- **Por qué:** se podía aceptar el trazo antes de ver lo que decía el servidor, aunque el guardado sí volvía a validar (#274).
- **Commit:** `33236a3`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Resultados de las pruebas de carga en staging

- **Qué cambió:** `docs/pruebas-de-carga.md` resume las corridas de k6 en staging, antes y después de la caché de teselas: cómo se midió, una tabla por perfil y qué dicen los números. Se enlaza desde la Fase 10 del `PLAN.md`.
- **Por qué:** la Fase 10 pedía correr y documentar `carga`, `estres` y `pico` (#250).
- **Commit:** `ae452be`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Estadísticas de adeudo, recaudación y trámites

- **Qué cambió:**
  - Rutas nuevas bajo `/api/v1/estadisticas`, cada una con `/csv` y `/pdf` y el permiso `estadistica:ver:todos`:
    - `adeudo`: adeudo por colonia, de `padron.mv_adeudo_predio`, ya sin los bimestres prescritos;
    - `recaudacion?desde&hasta`: pagos `completed` por mes y método, en hora de Coatzacoalcos;
    - `tramites?desde&hasta`: trámites por tipo y estado, con la mediana y el promedio de días de los terminados.
  - Plantilla Typst `reporte-estadisticas.typ` para los tres PDF.
  - En la web, `personal/estadisticas` tiene las pestañas Servicios, Adeudo (con su mapa coroplético por colonia), Recaudación y Trámites. La pestaña va en la URL (`?pestana=`).
  - La ERS suma RF-EST-04, 05 y 06.
  - Las pestañas inactivas (`ui/tabs.tsx`) pasan a `text-muted-foreground`: en el tema claro no pasaban el contraste AA (#263).
  - Sin migración: las consultas usan las vistas y la RLS que ya existían.
- **Por qué:** el módulo solo mostraba cobertura de servicios (#248).
- **Commit:** `c2f5f2e`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Caché de teselas para Gestor y Director

- **Qué cambió:**
  - La API guarda en memoria, hasta 128 MB, las teselas de Gestor y Director: por RLS ven todos los predios y reciben la misma tesela. Si la tesela ya está guardada, solo cuenta la versión del mapa y responde sin armarla en PostGIS. El ETag también sale de ahí, así que un `304` ya no cuesta lo mismo que un `200`.
  - La migración 0059 agrega `cartografia.cambio_mapa`: cada transacción que cambia predios, construcciones, tramos de calle o piezas 3D agrega una fila (trigger por sentencia). La versión del mapa es cuántas filas hay. Se lee en la misma sentencia que arma la tesela, así que nunca se guarda una tesela vieja con una versión nueva, y como nadie actualiza una fila compartida, no hay bloqueos entre transacciones.
  - El ciudadano y la persona moral siguen igual: sus teselas son solo suyas y no se guardan.
- **Por qué:** en staging, con 184 mil predios, las teselas del personal tardaban 1.5 s en p95; la ERS §10.2 pide 150 ms (#260).
- **Commit:** `5f581a9`
- **Cómo revertirlo:** `git revert <hash>` y una migración nueva que borre los triggers `*_cambio_mapa`, la función `cartografia.fn_cambio_mapa` y la tabla `cartografia.cambio_mapa`.

## 2026-12-08 · CI más rápido: e2e en 4 partes y sin pruebas para cambios de documentos

- **Qué cambió:**
  - Las e2e corren repartidas en 4 máquinas (`--shard`).
  - Un PR que solo cambia documentos (`docs/` sin `docs/api`, y archivos `.md`) no corre pruebas; un push a `develop` siempre corre todo.
  - Los checks obligatorios conservan su nombre: el de la web espera a las partes y falla si alguna falló.
  - `bunx` pasa a `bun x`.
- **Por qué:** cada PR tardaba unos 10 minutos, 9 de ellos en las e2e. Con el cambio, la web tarda unos 3.6 minutos y el backend unos 2.4 (#257).
- **Commit:** `077e26a`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-08 · El visor catastral muestra la cédula vigente del predio

- **Qué cambió:**
  - `GET /api/v1/predios/{uuid}` devuelve `cedula_folio` y `cedula_vence` de la cédula vigente.
  - `FichaPredio.tsx` los lee de la ficha y ya no de la lista de Mis predios. Compara la vigencia con la fecha de Coatzacoalcos, no con la UTC.
- **Por qué:** en el visor del personal la ficha decía «Este predio aún no tiene cédula catastral» aunque sí tuviera (#249).
- **Commit:** `d623bc0`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-08 · Las tareas pasan a issues de GitHub

- **Qué cambió:**
  - Las 72 tareas de `docs/tareas/<persona>.md` son ahora los issues #183 a #254, asignados a su dueño y con etiqueta por persona (`kat`, `cesar`…) y por prioridad. Las listas por persona se borraron.
  - `docs/tareas/README.md` se queda con la tabla de dueños y la revisión del profe.
  - La skill `catastro-tareas` explica cómo ver los issues propios, cerrarlos con `Closes #N` y crearle un issue al dueño cuando se encuentra una falla. Hay una plantilla nueva en `.github/ISSUE_TEMPLATE/tarea.md`.
  - `AGENTS.md`, `guia-equipo.md`, `pendientes.md` y el ADR-0010 apuntan a los issues.
- **Por qué:** cada quien recibe el aviso de GitHub y se puede anotar una tarea sin abrir un PR.
- **Commit:** `2b308f9`
- **Cómo revertirlo:** `git revert <hash>`. Los issues siguen en GitHub; se cierran a mano si hace falta.

## 2026-12-08 · Administración y bitácora pasan de César a Miguel

- **Qué cambió:**
  - Miguel recibe usuarios del personal, catálogos, tarifas, calendario de días inhábiles, cola de trabajos y bitácora, con sus pantallas y tareas: CES-10, CES-9 y CES-2 pasan a ser MIG-5, MIG-6 y MIG-7.
  - César se queda con cuentas, segundo factor y e.firma, roles y permisos (RBAC, RLS y separación de funciones), firma de documentos y el modelo de datos.
  - Se actualizaron `docs/tareas/` y la tabla de áreas de `guia-equipo.md`.
- **Por qué:** César tenía la carga más pesada.
- **Commit:** `7ca7243`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-08 · Cada parte del proyecto tiene dueño

- **Qué cambió:**
  - `docs/tareas/README.md` asigna dueño, con sus cuentas de GitHub, a cada requisito de la ERS (RF-40 a 47 incluidos), integración, carpeta y archivo del backend, plantilla PDF, pantalla, componente y utilidad de la web, esquema de la base, prueba e2e, documento y pieza de infraestructura.
  - Agrega reglas para lo compartido y para lo que no aparezca en la tabla.
  - La skill `catastro-tareas` y `guia-equipo.md` remiten a esa tabla.
- **Por qué:** que ninguna parte quede sin responsable.
- **Commit:** `4a33812`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-08 · Tareas por persona y por módulo

- **Qué cambió:**
  - `docs/tareas/` tiene una lista por persona (Kat, César, Eve, Diony, Miguel, Jessica y Pako), otra de todos (`equipo.md`) y la tabla de quién lleva cada módulo de la ERS.
  - Las listas salen de una revisión general del código contra la ERS y traen las tareas de `docs/pendientes.md`. Ese archivo queda solo como aviso de dónde quedó cada una.
  - La skill nueva `catastro-tareas` dice cómo leer la lista al empezar, cómo tomar y cerrar una tarea y cómo anotar una falla en la lista del dueño del módulo.
  - `AGENTS.md` y `guia-equipo.md` apuntan a las listas.
  - `guia-equipo.md` vuelve a UTF-8: tenía 25 letras con acento en Latin-1 desde `873f5a4`.
- **Por qué:** que cada quien sepa qué le toca y que las IAs del equipo alimenten las listas de los demás cuando encuentren algo.
- **Commit:** `a099832`
- **Cómo revertirlo:** `git revert <hash>`; `docs/pendientes.md` vuelve con su contenido anterior.

## 2026-12-08 · Pendiente para Kat: optimizar las fichas de servicios

- **Qué cambió:** tarea 21 en `docs/pendientes.md` (hoy KAT-21): completar los hashes de sus 4 entradas del registro y pasar a webp las fotos pesadas de la portada.
- **Por qué:** el #177 entró con `Commit: pendiente` y una foto de 1.1 MB que hace lenta la portada en celular.
- **Commit:** `a0bb14c`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-08 · Versión 0.11.1 a producción

- **Qué cambió:** se libera la 0.11.1 (`release/0.11.1` → `main`) con la migración `0058`, para que los respaldos automáticos de producción se restauren completos. Notas en [versiones/v0.11.1.md](versiones/v0.11.1.md).
- **Por qué:** sin ella, restaurar un respaldo de producción falla en el disparador `tramo_piezas_3d_au`.
- **Commit:** `24f4829` (merge de `release/0.11.1` a `main`, etiqueta `v0.11.1`)
- **Cómo revertirlo:** volver a desplegar el SHA de la 0.11.0; la 0058 puede quedarse.

## 2026-12-08 · Ayuda fuera del encabezado del portal

- **Qué cambió:** Ayuda aparece en un botón flotante en el portal y junto a los controles en el mapa de Mis predios. El buscador y las categorías se alinean con las preguntas. El contacto usa un fondo dorado tenue y dos botones del mismo ancho.
- **Por qué:** mantener el acceso a la ayuda sin ocupar espacio en la navegación principal.
- **Commit:** `4eb39d5` (merge `6056603`)
- **Cómo revertirlo:** `git revert -m 1 6056603`.

## 2026-12-08 · Bienvenida y tarjetas alineadas en el inicio del personal

- **Qué cambió:** el inicio del personal saluda con el nombre de la cuenta y presenta la fecha y el clima juntos, arriba a la derecha, en dos fichas compactas separadas por una línea dorada. Las tarjetas del panel tienen la misma altura y el pie se une al contenido sin una línea clara.
- **Por qué:** identificar la cuenta activa y alinear el panel de indicadores.
- **Commit:** `4eb39d5` (merge `6056603`)
- **Cómo revertirlo:** `git revert -m 1 6056603`.

## 2026-12-08 · Selector de método de verificación alineado

- **Qué cambió:** el panel de segundo factor muestra el título junto al escudo y usa dos opciones del mismo ancho. La opción e.firma explica cómo hacer el primer registro y la de TOTP indica cuándo la app ya está configurada. El encabezado permite cancelar el ingreso y cerrar la sesión pendiente.
- **Por qué:** facilitar la elección de TOTP o e.firma en escritorio y teléfono.
- **Commit:** `4eb39d5` (merge `6056603`)
- **Cómo revertirlo:** `git revert -m 1 6056603`.

## 2026-12-08 · Bienvenida en la portada al iniciar sesión

- **Qué cambió:** la sesión devuelve el nombre o la razón social de la propia cuenta y la portada lo muestra sobre la fotografía.
- **Por qué:** identificar la cuenta activa desde Inicio.
- **Commit:** `4eb39d5` (merge `6056603`)
- **Cómo revertirlo:** `git revert -m 1 6056603`.

## 2026-12-08 · Seis fichas de servicios en la portada

- **Qué cambió:** «Inicio» presenta seis servicios con fotografías y motivos municipales, adaptados al tema oscuro. Cada «ver más...» abre una ficha pública con requisitos e instrucciones. Al elegir un predio desde esa ficha, el mapa muestra solo la acción del servicio solicitado.
- **Por qué:** cada ficha explica qué se puede hacer y orienta a la persona hacia el trámite o la consulta.
- **Commit:** `pendiente`
- **Cómo revertirlo:** aplicar `git revert <hash>`.

## 2026-12-08 · Los respaldos de la base se restauran completos (migración 0058)

- **Qué cambió:** la migración `0058` vuelve a crear el disparador `cartografia.tramo_piezas_3d_au` comparando la geometría como `bytea` en lugar de `OLD.geom IS DISTINCT FROM NEW.geom`.
- **Por qué:** `pg_restore` restaura con `search_path` vacío y la condición anterior no encontraba el `=` de PostGIS («operator is not unique»): ningún respaldo de `pg_dump` (ni los automáticos de producción) se restauraba completo, faltaba ese disparador. Salió al pasar el mapa nuevo a producción. Comprobado: `pg_dump` y `pg_restore --exit-on-error` de la base local terminan sin errores.
- **Producción:** ese mismo 8 de diciembre se cambió el mapa de producción por el de la 0.11.0 (184,235 predios) conservando cuentas, trámites, contratos, vínculos y las altas de los usuarios. Respaldo previo en la VPS: `/root/copias/antes-mapa-20261208-1726.dump`.
- **Commit:** `9569875`
- **Cómo revertirlo:** `git revert <hash>` no deshace la migración aplicada; para volver a la condición anterior, otra migración con el `CREATE TRIGGER` de la 0053.

## 2026-12-08 · Pendientes nuevos: CURP contra RENAPO (César y Diony), trámites por persona (Miguel) y botón de Ayuda (Kat)

- **Qué cambió:** `docs/pendientes.md` suma dos tareas:
  - **18 (César, con Diony para la INE):** la CURP solo se revisa por su formato. Hay que conectar la interfaz `IValidadorCurp`, que ya existe pero nadie la usa, con un proveedor con sandbox, y leer el QR de la INE.
  - **19 (Miguel):** la bandeja no filtra por Gestor ni por CURP o RFC de una persona.
  - **20 (Kat):** «Ayuda» sale de la barra principal y queda como botón en una esquina o como ícono.
- **Por qué:** lo pidió Eve al revisar cómo se valida la identidad, quién puede ver los trámites de cada persona y dónde está la Ayuda.
- **Commit:** `90cb4ca` (3 commits)
- **Cómo revertirlo:** `git revert <hash>`. Solo documentación.

## 2026-12-08 · Pendientes nuevos: actividad por usuario en la bitácora (César) y recibo predial en el expediente (Diony)

- **Qué cambió:** `docs/pendientes.md` suma dos tareas:
  - **16 (César):** el Administrador debe poder ver todo lo que hizo un usuario. La API y el contrato ya filtran por usuario; falta la pantalla.
  - **17 (Diony):** el expediente de la cédula y de la constancia sigue pidiendo el «Último recibo de predial pagado», aunque el sistema ya consulta el predial.
- **Por qué:** lo pidió Eve al revisar los permisos del Administrador y los requisitos del trámite.
- **Commit:** `a1ea71e`
- **Cómo revertirlo:** `git revert <hash>`. Solo documentación.

## 2026-12-09 · La IA de Pako puede operar producción cuando él se lo pide

- **Qué cambió:** `AGENTS.md`, sección «Producción», agrega una excepción. La IA de Pako, cuando él se lo pide de forma explícita en la conversación, puede:
  - desplegar y correr `make … AMBIENTE=produccion|staging`;
  - entrar a la VPS y consultar o escribir la base de producción, con un respaldo antes;
  - borrar ramas ya fusionadas.

  Para las IAs del resto del equipo todo sigue igual. Force push y subir secretos siguen prohibidos para todos.
- **Por qué:** Pako es el dueño del repo y de la VPS; la regla era para los demás colaboradores.
- **Commit:** `e4acbe8`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Los paquetes de ASP.NET Core se fijan en 10.0.15

- **Qué cambió:** `Microsoft.AspNetCore.OpenApi` (API) y `Microsoft.AspNetCore.Mvc.Testing` (pruebas) pasan de `10.0.*` a `10.0.15`.
- **Por qué:** al publicarse la 10.0.16 en NuGet, sus dependencias aún no estaban todas disponibles. La restauración avisaba (NU1603 y NU1605) y, como los avisos cuentan como error, el CI del backend falló en `develop` y en el release. Con versión fija, una publicación nueva ya no rompe la compilación; se sube a mano cuando convenga.
- **Commit:** `3af104b`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-09 · Versión 0.11.0 a producción

- **Qué cambió:** se libera la 0.11.0 (`release/0.11.0` → `main`):
  - el rediseño del portal y del Personal;
  - e.firma del personal;
  - desglose del cobro predial y recibos por trámite;
  - bandeja con plazos en días hábiles;
  - visor del Director a pantalla completa con buscador rápido;
  - cartografía ajustada al satelital;
  - pruebas de carga y de accesibilidad.

  Notas en [versiones/v0.11.0.md](versiones/v0.11.0.md). También se completan los hashes del rediseño de Katia y de las capturas.
- **Por qué:** Pako lo pidió.
- **Ojo:** el despliegue no cambia los predios ni las manzanas que ya están en producción. La cartografía ajustada solo se ve al regenerar el padrón, y eso borra los trámites de prueba. Lo decide Pako aparte.
- **Commit:** `7c21b33` (merge de `release/0.11.0` a `main`, etiqueta `v0.11.0`)
- **Cómo revertirlo:** volver a desplegar el SHA de la 0.10.0 (`9a33ccd`). Las migraciones 0054 a 0057 no se deshacen (ver las notas).

## 2026-12-09 · Las capturas del README muestran el rediseño de Katia

- **Qué cambió:** `docs/capturas/` se vuelve a tomar con `make capturas` después de que entró el #166: portada con fecha y clima, Mis predios con sus pestañas y el menú del Personal con el motivo.
- **Por qué:** las capturas anteriores eran del diseño de antes.
- **Commit:** `b247de4`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · Entra el rediseño de Katia (#154) con sus imágenes comprimidas

- **Qué cambió:** llegan a `develop` los cuatro commits de Katia del #154 (portada, acceso, Personal, Mis predios y banners), con su autoría, sobre un `develop` nuevo. El #154 traía un commit de merge y no se podía fusionar con «Rebase and merge», así que se cierra y lo reemplaza este PR.
  - Conflicto en `segundo-factor.tsx`: queda el diseño de Katia para el certificado y la llave, con la condición de César (#158) que no deja entrar con e.firma sin el TOTP en el primer registro.
  - `banner-tramites-logotipo` y `motivo-coatzacoalcos` pasan de PNG (4 MB cada uno) a WebP de unos 100 KB, al doble del tamaño en que se muestran y con su transparencia. El cambio va dentro del commit que los agrega, para que los PNG no queden en la historia. Su prueba `banner-mis-tramites.spec.ts` ahora espera el ancho nuevo del logotipo (1,800 px).
  - `feature/fecha-portada` (fecha y clima en la portada) no entra: no tiene PR.
  - Hashes pendientes del README y del buscador del visor.
- **Por qué:** Pako pidió dejar todo junto en `develop`; Katia es la encargada del front y su diseño entra como lo hizo.
- **Pruebas:** typecheck, pruebas de la web y todas las e2e.
- **Commit:** `9edddb5` (5 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. No toca datos.

## 2026-12-08 · Mis predios, verificación y franja de la portada

- **Qué cambió:** Mis predios usa un selector compacto y vistas independientes para ficha, trámites e historial. El panel se puede ocultar para ampliar la vista del mapa. Las acciones para agregar predios se abren desde otra esquina.
- **Portada y verificación:** la fecha y el clima aparecen encima de la imagen del inicio. Verificar documento incorpora un banner compacto con una fotografía aérea.
- **Por qué:** facilitar la búsqueda de acciones en el panel lateral.
- **Commit:** `099d3b9` (2 commits)
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-07 · Diseño del acceso, la portada y el área de Personal

- **Qué cambió:** el panel institucional se comparte entre las pantallas de acceso, incluido el segundo factor. Los archivos de e.firma muestran su estado debajo del selector. La portada y el inicio de Personal muestran la fecha y el clima de Coatzacoalcos. Ayuda y Recibos tienen banners con sus propias fotos. Personal actualiza su encabezado, menú y pie, y el título de capas queda dentro de su recuadro en el visor.
- **Por qué:** mantener una presentación coherente en el portal y facilitar la lectura de los controles.
- **Commit:** `714ad0a`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-07 · Tarjetas de trámites en el inicio

- **Qué cambió:** las tarjetas de Cédula catastral y Constancia de no adeudo incorporan el motivo de Coatzacoalcos como marca de agua.
- **Por qué:** integrar el motivo municipal en la sección de trámites de la página principal.
- **Commit:** `b8d9b7a`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-07 · Banner de Mis trámites

- **Qué cambió:** al inicio de Mis trámites aparece una fotografía del faro de Coatzacoalcos con el logotipo municipal superpuesto.
- **Por qué:** dar identidad a la pantalla de seguimiento.
- **Commit:** `b8d9b7a`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-09 · El buscador del visor responde con el padrón completo y el mapa va al predio elegido (RF-MAP)

- **Qué cambió:**
  - `Infra/Postgres/Predios.cs` (`BuscarPredios`, `GET /api/v1/predios?q=`): primero busca los ids de la página en las tablas base (clave, calles, colonias y nombres de propietarios vigentes) y después lee la ficha solo de esos. Antes filtraba sobre `v_predio_ficha`, que calcula titular, adeudo y valor de suelo de los 184,000 predios antes de descartar. Con el padrón completo tardaba más de 5 minutos y la API la cancelaba; ahora responde en 0.2 a 0.7 s, con RLS. El contrato no cambia.
  - Una diferencia: el nombre ahora encuentra también a los copropietarios vigentes, no solo al titular principal.
  - `MapaMunicipalDirector.tsx`: al elegir un predio en la búsqueda o con `?predio=` en la URL, el mapa va hasta él. Si ya se ve entero a nivel de lotes, porque se eligió con un clic en el mapa, no se mueve. Con el mapa inclinado se proyectan las esquinas del predio a la pantalla, porque el rectángulo de `getBounds()` abarca más de lo que se ve.
  - `e2e/visor-mapa.spec.ts`: prueba que el visor pide la tesela que contiene el predio de la URL; falla sin el arreglo.
  - `personal/visor-catastral.tsx`: el título del panel pasa a «Visor cartográfico», igual que en el menú; el largo ocupaba tres líneas. Decisión de Pako.
  - Revisión de Codex: lo de la vista inclinada y la prueba más estricta se aplicaron. Se descartó volver a buscar solo por el titular principal, porque encontrar el predio de un copropietario es útil.
- **Por qué:** al tomar las capturas del README, el buscador del visor no respondía y elegir un resultado no movía el mapa.
- **Pruebas:** las 23 de integración de predios, las e2e del visor y el typecheck pasan; se probó en local contra los 184,235 predios.
- **Commit:** `750a96c` (3 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. No toca datos.

## 2026-12-09 · README con capturas y `make capturas` (Fase 10)

- **Qué cambió:**
  - `README.md`: sección de capturas (portada, Mis predios, el predio en 3D sobre el satelital y el visor municipal), cartografía al día (INEGI ajustado a OpenStreetMap, 1,254 polígonos del levantamiento, 184,235 predios), la Fase 9 ya sin pendiente de e.firma y cómo levantar en Windows sin `make`.
  - `docs/capturas/`: las cuatro capturas en JPEG, de 100 a 210 KB cada una.
  - `make capturas` (`apps/web/playwright.capturas.config.ts` y `apps/web/capturas/`): las vuelve a tomar desde la app local real. No es parte de las e2e ni del CI. El Gestor demo enrola su TOTP la primera vez y el secreto queda en `apps/web/capturas/.totp-ges`, que git ignora.
  - `PLAN.md`: se marca hecha la casilla del README.
- **Por qué:** era lo que faltaba del área 3 para cerrar la Fase 10. Con el script, las capturas se rehacen cuando entre el rediseño de Katia (#154).
- **Commit:** `f4c03f5`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos. En local, el Gestor demo queda con TOTP; `make demo` no lo quita, un Administrador sí.

## 2026-12-09 · Se quitan del levantamiento los 10 lotes duplicados y se completan hashes

- **Qué cambió:**
  - `db/predios_coatza_poligonos.geojson`: se quitan las claves 30-039-001-0272 a 0281. Su polígono era idéntico al de los lotes 0262 a 0271, en el mismo lugar; solo cambiaban el número exterior y el lote. Se conservan los originales. Quedan 1,254 polígonos.
  - `Reales.cs`: el comentario dice 1,254 polígonos.
  - `PLAN.md`: se marca hecha la casilla de k6 (`6e34d2d`).
  - Hashes pendientes del registro: desglose predial, e.firma y cartografía.
- **Por qué:** el generador ya los descartaba por encimarse; así el archivo dice lo mismo que el mapa. Decisión de Pako: quedarse con los originales.
- **Pruebas:** el generador ya no los cargaba, así que la cartografía generada no cambia; se comprobó que el archivo sigue siendo GeoJSON válido y que los 0262 a 0271 siguen ahí.
- **Commit:** `7541107`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-08 · Desglose persistido del saldo predial (RF-PAG-01, RF-PAG-06, RF-PAG-09)

- **Qué cambió:** las órdenes prediales nuevas conservan la base, los recargos, los descuentos y los abonos anteriores de cada bimestre. El resumen de pago, la orden y el recibo muestran esos importes junto al saldo cobrado.
- **Por qué:** el padrón cambia al abonar el pago. El desglose consultado después debe seguir correspondiendo a los importes de la orden original.
- **Alcance:** la migración 0057 añade campos opcionales. Las órdenes anteriores conservan sus importes guardados y los recibos emitidos conservan su PDF. La clasificación fiscal de las tarifas de trámites sigue pendiente.
- **Commit:** `c331671`.
- **Cómo revertirlo:** revertir el código de presentación y persistencia. Las columnas nuevas pueden conservarse junto con los desgloses ya registrados.

## 2026-12-08 · e.firma: TOTP en el primer registro, bloqueo, ECDSA y RFC

- **Qué cambió:**
  - `ConfirmarEfirma` exige una sesión con TOTP ya confirmado para registrar una e.firma nueva; si la cuenta ya tiene una, la e.firma eleva la sesión sin pedir TOTP. Así la contraseña sola ya no salta el segundo factor.
  - Respeta el bloqueo por intentos: `PuedeIntentar` al inicio y cada certificado, firma o RFC inválido cuenta como fallo y consume el reto; el quinto fallo bloquea 15 minutos como el TOTP.
  - Las firmas ECDSA se verifican con el hash de su curva (SHA-256/384/512) y la web convierte `r||s` de Web Crypto a DER antes de enviarlas.
  - Si la cuenta tiene RFC, el certificado debe traerlo y coincidir; un `.cer` ilegible ya responde 422.
  - El alta es insert-only (`ON CONFLICT (usuario_id) DO NOTHING`): dos altas simultáneas dejan una sola e.firma.
  - `segundo-factor.tsx` valida el cuerpo con el esquema Zod generado, muestra el 422/403 y no ofrece el primer registro si la sesión aún no tiene TOTP; el campo `.cer` rechaza llaves privadas. El contrato declara 401/403 y la descripción de la firma.
  - Pruebas de integración de e.firma y pruebas web de la conversión DER y del rechazo de llaves privadas.
- **Por qué:** cierra la tarea 15 de `docs/pendientes.md` antes de la siguiente versión a `main`.
- **Commit:** `873f5a4`
- **Cómo revertirlo:** `git revert <hash>`. No hay migración nueva ni se tocan datos; las e.firmas ya registradas siguen funcionando.

## 2026-12-08 · La cartografía cuadra con el satelital: INEGI ajustado a OpenStreetMap y el levantamiento sin recortes

- **Qué cambió:**
  - `db/inegi/ajustar.sql` y `make ajustar`: mueven la cartografía de INEGI hasta que cuadre con la imagen satelital. Usan como referencia las calles de OpenStreetMap (`db/osm/`, de `make osm`).
    - Cada zona se mueve distinto: es un campo de desplazamientos armado con 116 mil puntos de control, cada 10 m de calle, en una malla de 100 m.
    - El original de INEGI queda en `db/inegi/crudo/` y `make inegi` ahora escribe ahí.
    - `db/inegi/LEEME.md` y `db/osm/LEEME.md` explican la fuente y la licencia: lo ajustado no es dato oficial de INEGI y va bajo ODbL.
    - La atribución del mapa enlaza a OpenStreetMap.
  - `backend/src/Catastro.Datagen/Reales.cs`:
    - Cada predio del levantamiento de Paraíso va completo a la manzana con la que más se encima (con encimado real, no solo un borde), y esa manzana crece hasta cubrirlo. Las vecinas ceden lo que cubrían de él. Antes el predio se recortaba a la manzana de INEGI.
    - Los 131 terrenos `INDEFINIDO` del levantamiento se registran como baldíos de uso indefinido. Antes quedaban como huecos para las altas del editor; la ERS (§10.3) se actualiza.
    - Donde el levantamiento cubre al menos el 60 % de una manzana de INEGI, la manzana se arma con sus lotes (cerrando rendijas de menos de 6 m), porque INEGI la dibuja hasta media calle. En las 32 manzanas de Paraíso solo el 0.9 % de su área queda fuera de algún lote.
    - Los lotes sintéticos se recortan contra lo que le quedó a su manzana tras ceder, no contra la manzana entera, y guardan 2 cm con los predios del levantamiento. Antes, en algunos bordes, el redondeo los hacía chocar y la validación de traslape abortaba la generación.
- **Por qué:** las manzanas de INEGI quedaban corridas de 5 a 20 m respecto al satelital, y la UV perdía 3,461 m² en su entrada al recortarla a la manzana de INEGI.
- **Pruebas:**
  - Distancia típica de las calles de INEGI a las de OSM: de 3.9 m a 1.8 m (p90 de 11.9 a 8.8 m). Comparado visualmente sobre el satelital en el centro y en Paraíso.
  - La UV queda idéntica al levantamiento: 162,035 m², 0 m de diferencia, antes 75 m.
  - Los polígonos recortados más de 1 % bajan de 554 a 133, que son traslapes del propio CAD, y el área perdida de 41,049 a 717 m².
  - El ajuste no crea manzanas encimadas: hay los mismos 125 pares que en el original.
  - Sin geometrías inválidas, nulas ni Multi*. Pasan las 5 pruebas del generador.
  - Revisado por Codex y Gemini.
- **Lo que no se integró:** 10 polígonos del CAD (claves 30-039-001-0272 a 0281) son copias exactas de los lotes 0262 a 0271, en el mismo lugar y con otro número. Se quitaron del archivo en la entrada siguiente.
- **Commit:** `c73d3f5` (4 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. Las bases ya generadas no cambian solas: el cambio se ve hasta regenerar la cartografía (`make borrar` y `make all` en local, que borra los datos locales).

## 2026-12-08 · El visor del Director a pantalla completa, con panel plegable y clic que respeta los edificios 3D

- **Qué cambió:**
  - `personal/visor-catastral.tsx`: el mapa llena todo el espacio del personal, como en Mis predios. El título, la búsqueda y la ficha van en un panel flotante que se pliega con el mismo botón «Ocultar / Mostrar» que Katia puso en Mis predios. Al elegir un predio con el panel plegado, se abre solo.
  - `personal/route.tsx`: el `main` es `relative` para que el visor lo llene. Lleva ya el fondo y el pie del diseño nuevo de Katia (#154), igual que en su rama, para que no choquen.
  - `MapaMunicipalDirector.tsx`: 3D, Plano/Satelital y las capas pasan arriba a la derecha, junto al zoom, para que no los tape el panel. Las capas llevan el estilo de Katia.
  - `vista3d.ts` (`predioEnPunto`): con el mapa inclinado, el clic y el cursor preguntan primero a los volúmenes 3D. Antes atravesaban el edificio y seleccionaban el lote del suelo que queda detrás. Aplica al visor y a Mis predios.
  - `e2e/visor-mapa.spec.ts`: el mapa llena el `main`, el panel queda dentro y se pliega y despliega.
- **Por qué:** lo pidió Pako para el Director: más espacio de mapa y que el clic en un edificio no seleccione otro predio.
- **Pruebas:** las 152 e2e pasan y el typecheck también.
- **Commit:** `a64cbcd` (3 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. No toca datos.

## 2026-12-07 · Consulta de recibos oficiales por trámite (RF-PAG-06)

- **Qué cambió:** la API lista todos los recibos oficiales visibles de un trámite y permite descargar el PDF original por folio. Conserva la descarga del último recibo y muestra si cada documento está cancelado y si su PDF está disponible.
- **Por qué:** un trámite puede tener más de un recibo, por ejemplo cuando existe una orden adicional.
- **Commit:** `7c0cc53`
- **Cómo revertirlo:** revertir los cambios de API y cliente generado. No requiere revertir datos ni migraciones.

## 2026-12-07 · La consulta conserva los importes de la orden (RF-PAG-01)

- **Qué cambió:** el resumen y el PDF leen los conceptos guardados en la orden. El PDF muestra el importe de cada renglón y el total.
- **Por qué:** un cambio de tarifa podía dejar conceptos vigentes junto a un total anterior. La creación y renovación siguen las reglas vigentes del trámite.
- **Commit:** `7bfb9de`
- **Cómo revertirlo:** revertir el cambio de código. No requiere revertir datos ni migraciones.

## 2026-12-07 · La línea del tiempo dice quién hizo cada paso, y la ficha del personal su Gestor y quién autorizó (tarea 6, puntos 2 y 4 del profe)

- **Qué cambió:**
  - `Historial.tsx`: debajo de la fecha de cada paso, «por <quien>» (el nombre para el personal; «Solicitante», «Gestor de casos», «Director» o «Sistema» para los demás), o «—» si no viene. El renglón está siempre para que la línea del tiempo no brinque.
  - `FichaTramite.tsx`: hueco nuevo `responsables`, como el de `revisionesDocumento`. Solo lo llena la pantalla del personal (`routes/personal/bandeja/$folio.tsx`) con `Responsables.tsx`: «Gestor» y «Autorizó», siempre presentes y con «—» sin nombre, para que tomar o soltar el caso no mueva el panel Caso. El ciudadano no los ve.
  - e2e `seguimiento-tramite.spec.ts`: el ciudadano ve roles y no ve Gestor ni Autorizó; el personal ve nombres y los dos responsables; ni el renglón de quién ni los responsables mueven nada al llegar (`sinBrincos`).
  - `docs/pendientes.md`: se borra la tarea 6 y los puntos 2 y 4 del profe quedan hechos.
- **Por qué:** el profe pidió ver quién hizo y quién validó cada paso. La API ya lo daba (Miguel, 0051); faltaba mostrarlo.
- **Pruebas:** typecheck y las 8 e2e nuevas (escritorio y teléfono). Del e2e completo, en local solo fallan las 4 de pago sin llaves de Openpay (tarea 1).
- **Commit:** `1f1f7bd`
- **Cómo revertirlo:** `git revert <primero>^..<último>` (2 commits). No toca datos ni migraciones.

## 2026-12-07 · Accesibilidad con axe en las pantallas del área 3 (Fase 10)

- **Qué cambió:**
  - `apps/web/e2e/accesibilidad-mapa.spec.ts` revisa con axe (WCAG 2.1 AA), en los dos temas y en escritorio y teléfono, el visor municipal con búsqueda y ficha, el editor de trazos validando, zonas y valores con una propuesta de cada estado, y estadísticas con el mapa de cobertura.
  - Lo que marcó axe y se corrigió:
    - El logotipo de la barra del personal tenía un `aria-label` distinto a su texto visible. Ahora lleva un `sr-only`.
    - En tema oscuro, la sección activa del menú del personal no tenía contraste suficiente. Ahora usa `text-secondary-foreground`, que en tema claro es el mismo guinda.
    - En teléfono, la tabla de cobertura por colonia se desplazaba de lado sin poder alcanzarse con el teclado. Ahora es una región con `tabIndex`.
  - `docs/pendientes.md`: la tarea 3 marca el área 3 como hecha y suma esos dos hallazgos a su tabla. Se borra la tarea 4, que ya salió en la 0.10.0.
- **Por qué:** tarea 3 de pendientes y casilla de accesibilidad de la Fase 10.
- **Pruebas:** las 142 e2e pasan, incluidas las 16 nuevas, y el typecheck también.
- **Commit:** `f1e68dc`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos.

## 2026-12-07 · Las teselas y el editor vuelven a usar el índice espacial con RLS (migración 0056)

- **Qué cambió:** la migración `0056_predios_en_caja.sql` agrega `cartografia.predios_en_caja(caja)`, que es `SECURITY DEFINER` y devuelve los `predio_id` de una caja usando el índice GiST. `mvt_predios`, `validar_trazo` y el trigger de traslape `fn_predio_geom` buscan cada uno de esos ids por `predio_pkey` (`CROSS JOIN LATERAL … OFFSET 0`), y RLS se sigue aplicando a cada fila.
- **Por qué:** con RLS, PostgreSQL aplica las políticas antes que los filtros que no son `LEAKPROOF`, y el `&&` de PostGIS no lo es. Cada tesela recorría los 184 mil predios: un ciudadano tardaba unos 270 ms aunque su tesela saliera vacía. Lo encontró la primera corrida de k6.
- **Resultado (local):**
  - Ciudadano: z16 de 270 a 14 ms y z17 de 250 a 11 ms.
  - Personal: z15 de 300 a 100 ms y z17 de 330 a 156 ms.
  - z13 casi no cambia: ahí el tiempo se va en armar la tesela.
  - k6 `humo`: el p95 de las teselas bajó de 1.3 s a 187 ms, con 0 errores en 4102 peticiones.
  - Contenido de las teselas: se decodificaron tres teselas con la función vieja y la nueva y traen los mismos elementos. Solo cambia el orden, así que pueden variar unos bytes y el ETag.
- **Riesgo aceptado:** `predios_en_caja` no aplica RLS. Quien ejecute SQL como `catastro_app` puede ver qué `predio_id` caen en una caja (solo los ids, sin datos). La API no la expone. Está documentado en la migración.
- **Commit:** `e90d2d8`
- **Cómo revertirlo:** `git revert <hash>` y una migración nueva que vuelva a crear las tres funciones como estaban (0053 y 0020/0021) y borre `predios_en_caja`. No toca datos.

## 2026-12-07 · Escenarios de k6: mapa, ficha, verificador, trámites y ráfaga de webhooks (Fase 10)

- **Qué cambió:**
  - `tests/k6/catastro.js` ya no solo pide `salud`: hace la mezcla de la ERS §10.4 con 70 % teselas (recorridos de 4 teselas vecinas de z15 a z17 en colonias al azar, plano o satelital), 15 % ficha de predio, 5 % verificador público y 10 % trámites (los propios o la bandeja). Todo es lectura. Los umbrales de §10.2 van por tipo (`tesela`, `lectura`, `webhook`).
  - La sesión se abre una vez en `setup()` con `K6_CORREO` y `K6_CONTRASENA` (por omisión, el ciudadano demo). `K6_TOTP` saca el código del segundo factor para medir con una cuenta del personal. `K6_DOCUMENTO` es el uuid real para el verificador.
  - Ráfaga de webhooks (§10.4), solo con `K6_WEBHOOKS=1`: 500 por minuto (20 en `humo`) y 20 % repetidos, sin iteraciones perdidas. Escribe en `pagos.webhook_evento` y en la cola; como los cargos no son nuestros, el worker los cierra como «pago desconocido» sin llamar a Openpay. Mide la respuesta y los repetidos, no «cero recibos duplicados», que pide cargos reales.
  - `make estres` pasa esas variables al contenedor y funciona en Git Bash (Windows), que antes convertía `/k6/catastro.js` en `C:/Program Files/Git/k6/...`. En Windows, la API local se alcanza con `K6_BASE_URL=http://host.docker.internal:8080`.
- **Por qué:** casilla de k6 de la Fase 10 del `PLAN.md`. La casilla sigue abierta hasta que se corra en staging con la ráfaga de webhooks.
- **Primera corrida (local, Windows, `humo`, 5 usuarios, ciudadano demo, con webhooks):** 0 errores en 695 peticiones, sin iteraciones perdidas y ninguna tesela > 500 KB. No cumplen §10.2: teselas p95 1.1 s (pide 150 ms; una sola tesela vacía tarda unos 300 ms sin carga), webhook p95 210 ms (pide 100 ms) y lecturas p99 576 ms (pide 500 ms). En local, API, base, Docker y k6 comparten la misma PC: es solo referencia.
- **Commit:** `6e34d2d`
- **Cómo revertirlo:** `git revert <hash>`. No toca datos. Lo que escribió una ráfaga de webhooks se queda en `pagos.webhook_evento` y en `auditoria.cola_trabajo`.

## 2026-12-07 · Pendiente para César: fallas de la e.firma (tarea 15)

- **Qué cambió:** `docs/pendientes.md` suma la tarea 15 con cuatro fallas comprobadas de la e.firma (RF-46, `216915a`): con la contraseña basta para registrar una e.firma y pasar el segundo factor; no respeta el bloqueo por intentos; ECDSA nunca verifica; un certificado sin RFC pasa. Más cinco menores sin comprobar a fondo.
- **Por qué:** salió en una revisión del código; el módulo es de César (área 2) y debe quedar antes de la siguiente versión.
- **Commit:** `cc6f9fc`
- **Cómo revertirlo:** `git revert <hash>`. Solo documentación.

## 2026-12-07 · Hashes pendientes del registro

- **Qué cambió:** se completan los `pendiente` de seis entradas: demo local sin llaves (`5efecd0`), e.firma (`216915a`), versiones 0.10.0, 0.8.0 y 0.7.0, y el cierre de los flujos del BPMN (`c062cbe`, 10 commits).
- **Por qué:** la convención pide completarlos con el cambio siguiente y se habían quedado sin hash.
- **Commit:** `1d3902e`
- **Cómo revertirlo:** `git revert <hash>`. Solo toca este archivo.

## 2026-12-07 · Demo local sin llaves: `make pagar FOLIO=…` y `ARCHIVOS=disco`

- **Qué cambió:**
  - **`make pagar FOLIO=CAT-…`** (`catastro-api pagar`, solo local y test con `PERMITIR_DEMO=1`; en staging y producción el Makefile se niega): confirma el SPEI o la tienda que el ciudadano ya pidió. Usa la conciliación de siempre con una pasarela falsa propia, así que el pago, la orden, el trámite y el recibo avanzan igual que cuando Openpay confirma el cargo. Nunca llama a Openpay.
  - **`ARCHIVOS=disco`** (solo local, sin R2): los documentos subidos y los PDF emitidos se guardan en `.archivos-local/`, junto al `.env` (ignorada por git). Sin la variable todo sigue en memoria, como antes.
  - **Pruebas:** integración de `PagoSimulado` y unitarias de `ArchivosEnDisco`.
- **Por qué:** plan B para la revisión del profe si la demo es en local. Sin llaves de Openpay ninguna cédula pasaba de «Por pagar» (pendientes, tarea 10), y sin R2 los PDF y documentos se perdían al reiniciar la API (la descarga daba 500).
- **Commit:** `5efecd0` (4 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. No toca datos; lo que ya se guardó en `.archivos-local/` se queda en disco.

## 2026-12-07 — e.firma simulada del personal como segundo factor (RF-46)

- **Qué cambió:**
  - Migración `0055_efirma_personal.sql`: guarda el certificado público (DER, huella SHA-256, RFC/CURP/serie/sujeto/vigencia) en `seguridad.efirma_personal` y retos de un solo uso en `seguridad.efirma_reto`; la vista `seguridad.v_usuario_admin` expone `tiene_efirma`. La `.key` nunca se guarda.
  - API: `POST /api/v1/sesiones/actual/efirma/reto` y `POST /api/v1/sesiones/actual/efirma` (firma en el navegador, el servidor verifica y eleva la sesión de segundo factor; TOTP sigue disponible). `SesionActual` reporta `tiene_efirma`. Admin: `DELETE /api/v1/usuarios/{id}/efirma` (`reiniciar_efirma`, revoca sesiones, bitácora `REINICIAR_EFIRMA`).
  - Contrato `docs/api/openapi.json` y cliente web regenerado. Web: `/segundo-factor` ofrece TOTP o e.firma (`apps/web/src/lib/efirma.ts` lee `.cer/.key` y firma el reto sin subir la llave); ficha de usuario muestra y puede reiniciar e.firma.
  - Script de apoyo `scripts/efirma-demo.sh` para generar un par de prueba PKCS8 sin cifrar (un certificado por cuenta).
- **Por qué:** RF-46 (e.firma del personal como alternativa a TOTP, simulada y sin validez SAT). Es la casilla abierta del área 2 en PLAN/pendientes.
- **Commit:** `216915a`
- **Cómo revertirlo:** `git revert <hash>`. La migración 0055 crea tablas/vista; en una base ya migrada se revierten con una migración nueva (`DROP TABLE seguridad.efirma_reto, seguridad.efirma_personal` y restaurar la vista). Los certificados/retos registrados quedan en la base.

## 2026-12-07 · Soltar con motivo, historial del caso y plazo en días hábiles en la bandeja (RF-CAS-01, punto 4 del área 6)

- **Qué cambió:**
  - **Migración 0054:** el Gestor escribe en `caso_movimiento` solo sus propios `tomar` y `soltar`; `soltar` exige motivo. `tramites.dias_habiles_hasta(fecha)` cuenta los días hábiles que faltan (0 si vence hoy, negativo si ya pasó).
  - **API:** `POST /caso/soltar` pide motivo y solo lo hace quien lleva el caso. Tomar, o empezar a trabajar un caso libre, queda como `tomar`. `CasoTramite.movimientos` (solo personal). `ResumenTramite` y `DetalleTramite` suman `asignado` (solo GES y DIR) y `dias_habiles`. Contrato y cliente regenerado.
  - **Web**, en pantallas de Kat (tarea 13 de `docs/pendientes.md`): «Soltar caso» abre el diálogo de motivo; panel nuevo «Historial del caso»; la bandeja suma «Lo lleva» y los días hábiles bajo «Vence» (en rojo con 3 o menos); «Firma de cédulas» del menú abre la bandeja con las cédulas por autorizar.
  - **Pruebas:** `BandejaCasoPruebas` y dos e2e en `fases-bpmn.spec.ts`.
  - **ERS** RF-CAS-01 y ADR-0010.
- **Por qué:** el punto 4 del plan del área 6. La alerta de la bandeja contaba días naturales en el navegador; nadie sabía quién llevaba cada caso sin abrirlo, ni por qué se soltó; y «Firma de cédulas» no llevaba a ningún lado.
- **Commit:** `9be1cb4` (8 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. La 0054 no se revierte sola: una migración nueva borra la regla `caso_movimiento_gestor`, la restricción `soltar_con_motivo`, el `GRANT INSERT` y la función. Los movimientos ya escritos se quedan.

## 2026-12-10 · Nombres completos en la captura de cédula (KAT-20, #202)

- **Qué cambió:** los selectores de captura crecen cuando un nombre de la API ocupa más de una línea, incluso en modo de solo lectura.
- **Por qué:** leer completas las opciones de construcción sin que los campos se encimen.
- **Commit:** `pendiente`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-07 · La captura de la cédula se lee bien: nombres, ancho y solo lectura (RF-TRA-11)

- **Qué cambió:**
  - **Core:** `EtiquetasCaptura` da el nombre legible de la conservación (`bueno` → «Bueno»), la terminación (`obra_negra` → «Obra negra») y las causas de méritos y deméritos (`topografia` → «Topografía»). No hay catálogo de esos códigos en la base (0001 lo deja pendiente); un código desconocido sale sin guiones bajos y con mayúscula.
  - **API:** `GET /tramites/{folio}/captura` manda `conservaciones` y `terminaciones` (clave y nombre; al final, los valores capturados que no están en la lista) y los coeficientes con nombre legible. El PDF de la cédula usa los mismos nombres. Contrato y cliente regenerado.
  - **Web:** Conservación y Terminación son listas; Tipología ocupa todo el ancho y nada se encima ni se corta en escritorio ni en teléfono; aviso «Cédula emitida: solo lectura» (o «En firma») cuando no se puede editar. Cambio mínimo en la pantalla de Kat (pendientes, tarea 14).
  - **Pruebas:** unitarias de `EtiquetasCaptura`, integración de la captura con los nombres, y dos e2e (nombres y ancho con `sinBrincos` al guardar; aviso de solo lectura).
- **Por qué:** en la demo de la cédula, «Habitacional popular» se encimaba con Conservación, se veían códigos crudos y la captura emitida se veía gris sin explicación.
- **Commit:** `6ab96ae` (5 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. No toca datos.

## 2026-12-07 · Versión 0.10.0 a producción

- **Qué cambió:** se libera la 0.10.0 (`release/0.10.0` → `main`): portada y acceso renovados, historial de cada predio, quién hizo cada paso del trámite, reparto y reasignación de casos, captura de la cédula por el Gestor, prescripción del predial y modelos 3D por categoría. Notas en [versiones/v0.10.0.md](versiones/v0.10.0.md).
- **Por qué:** Pako lo pidió.
- **Commit:** `1227765`
- **Cómo revertirlo:** volver a desplegar el SHA de la 0.9.0 (`b9e1b95`) y borrar de `auditoria.cola_trabajo` los trabajos `refrescar_adeudos` y `repartir_casos` pendientes; las migraciones 0048 a 0053 no se deshacen (ver las notas).

## 2026-12-07 · Modelos 3D ilustrativos por categoría, con caché y fondo (RF-MAP-07, ADR-0009)

- **Qué cambió:**
  - **Migración 0053** (`0053_modelos_3d.sql`): cada predio construye dentro de su lote según su categoría (casa, edificio, comercio, industria, bien público, obra; baldío plano). Escuelas y campus (incluye lotes `indefinido` de más de 50 000 m²) con barda, pabellones, rectoría, biblioteca, patios, canchas, pasillos y estacionamiento; plazas comerciales con hileras de locales. `mvt_predios(z, x, y, fondo)`: Plano manda cuerpos y Satelital piezas, ambos desde z13; en z16 y z17 el detalle en vivo tiene un cupo de 96 y 128 lotes por tesela.
  - **Caché parcial** `cartografia.pieza_3d` (escuelas, campus, plazas, fraccionamientos y lotes de más de 5 000 m²; ~200 predios), al día por disparadores. Se lee con `leer_piezas_3d`, que revalida con la RLS del predio; `catastro_app` no puede leer la tabla directo. Se arma en segundos.
  - **API:** parámetro `fondo` (`plano` | `satelital`) en `GET /tiles/predios/{z}/{x}/{y}`. Contrato y cliente regenerado.
  - **Web:** ambos visores piden la tesela según el fondo y pintan cuerpos o piezas con los colores del tema.
  - **Pruebas:** integración de RF-MAP-07 (detalle por zoom, caché, aislamiento por ciudadano en ambos fondos) y e2e de la vista 3D.
  - **ERS** RF-MAP-07 con los límites de tamaño y tiempo; ADR-0009 con el diseño y cómo medir (`tests/medir-pantalla.sql`).
- **Por qué:** los lotes grandes se veían vacíos o como un solo cubo y el mapa del Director tardaba más de 10 s por tesela. Medido con el Director en una pantalla de 15 teselas: máximo 0.71 s por tesela de z13 a z18 en Satelital y 0.37 s en Plano.
- **Commit:** `5085bf2` (3 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. La 0053 no se revierte sola: una migración nueva debe restaurar `volumen_3d`, `partes_3d` y `mvt_predios` de la 0047 y borrar `pieza_3d`, sus disparadores y las funciones nuevas. No escribe en tablas del padrón.

## 2026-12-06 · Reparto de casos que nadie toma y reasignación del Director (RF-CAS-05, RF-CAS-06, ADR-0010)

- **Qué cambió:**
  - **Migración 0052:**
    - `tramites.caso_movimiento`: historial de tomar, soltar, reparto, reasignar y liberar, con quién y por qué.
    - `tramites.repartir_casos()`: lo que está en `en_revision` o `pagado` sin Gestor desde hace un día hábil va al Gestor activo con menos casos abiertos; en empate, al que lleva más sin recibir. Nunca al solicitante. Solo el sistema la corre, y cada corrida agenda la siguiente en una hora (trabajo `repartir_casos`).
    - `tramites.reasignar_caso()` y `tramites.gestores_activos()` para el Director, y el permiso `caso:reasignar:todos` (DIR).
    - Disparador `liberar_casos`: si un Gestor queda bloqueado, de baja o con otro rol, sus casos abiertos vuelven al reparto; la liberación no reinicia el día hábil de espera.
    - `fn_permiso_prohibido`: ADM no recibe nada de `caso:`; GES no recibe `caso:reasignar`. Igual en `ReglasAdministracion`.
  - **API:** `POST /tramites/{folio}/caso/reasignar` y `GET /casos/gestores`. Contrato y cliente regenerado.
  - **Web**, mínimo, en la pantalla del trámite del personal (de Kat): panel «Reasignar caso» con el Gestor y sus casos abiertos, y el motivo. Sin tocar `CasoTramite` (tarea 13 de `docs/pendientes.md`).
  - **Pruebas:** `RepartoCasosPruebas` (carga, empate, día hábil, solo el sistema; solo el Director reasigna; el bloqueo suelta los casos), permisos prohibidos y una e2e.
  - **ERS:** RF-CAS-05, RF-CAS-06 y la matriz de 14.1. ADR-0010.
- **Por qué:** la ERS y el BPMN G1 decían que el Gestor toma casos, pero no qué pasa con lo que nadie toma ni con los casos de un Gestor que se va. Miguel decidió el reparto por carga y la reasignación del Director, sin darle permisos de trámites al ADM (M2).
- **Commit:** `7c7b0a1` (8 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. La 0052 no se revierte sola: hay que escribir una migración nueva que borre el trabajo `repartir_casos` de la cola, el disparador `liberar_casos` y el permiso. Los casos que ya se repartieron se quedan con su Gestor.
- **Al desplegar (Pako):** la primera corrida reparte de una vez todo lo que esté en `en_revision` o `pagado` sin Gestor desde hace más de un día hábil.

---

## 2026-12-06 · La cédula pasa por la captura del Gestor antes de la firma (BPMN G7 y D2)

- **Qué cambió:**
  - **Pago** (`Dominio/Pagos/Servicio.cs`, área de Jessica): al confirmarse el pago, la cédula se queda en `pagado` con el Gestor. Los demás trámites siguen pasando solos a firma.
  - **Envío a firma:** `POST /tramites/{folio}/enviar-a-firma` (Gestor, `cedula:editar:todos`). Pide captura, y la cédula pagada, o exenta con el expediente aprobado; la exenta ya no pasa sola a firma. `CapturaCedula` suma `enviable`.
  - **Firma:** firmar una cédula exige su captura.
  - **Regresar** una cédula la devuelve al Gestor: a `pagado`, o a `en_revision` si es exenta, con la captura editable de nuevo. La constancia sigue yendo a `observaciones`.
  - **Captura:** ya no se edita en `por_autorizar`.
  - **Corregido tras pagar:** lo que se corrige después de pagarse vuelve a firma sin otro cobro (antes regresaba a `por_pagar`).
  - **Core:** eventos `EnviarAFirma`, `DevolverAlGestor`, `DevolverAlGestorExento` y `AprobarPagado`.
  - **Web**, mínimo, en pantallas de Kat: «Enviar a firma» en la captura y «Devolver al Gestor» en la firma (tarea 12 de `docs/pendientes.md`).
  - **ERS:** §8.1, RF-TRA-11 y §14.3.
- **Por qué:** los BPMN definitivos (G7: «Revisa y envía a firma»; D2: «la cédula al Gestor») lo piden, y Miguel decidió seguirlos. Antes una cédula se podía firmar sin que nadie la hubiera capturado, y una constancia regresada y corregida se volvía a cobrar.
- **Commit:** `2ac7264` (7 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. No hay migración. Las cédulas que se queden en `pagado` o `en_revision` esperando al Gestor se pasan a firma con `UPDATE tramites.tramite SET estado = 'por_autorizar'` y su renglón en `tramite_evento`.

## 2026-12-06 · Quién hizo cada paso del trámite, y su Gestor y Director (puntos 2 y 4 del profe)

- **Qué cambió:**
  - Migración 0051: `tramites.actores_eventos` y `tramites.responsables_tramite`, SECURITY DEFINER como las de 0050. La API las llama después de resolver el trámite con su RLS, y solo dan nombres si quien consulta es GES o DIR.
  - `Catastro.Core`: `ReglasActores.Quien` decide la etiqueta: el nombre para el personal; para los demás, el rol («Gestor de casos», «Director»), «Solicitante» o «Sistema».
  - Contrato: `EventoTramite.quien` y `DetalleTramite.gestor` y `director`, opcionales y anulables (los fixtures de las e2e siguen pasando). Cliente regenerado.
  - Pruebas: unitarias de la regla y `ActoresTramitePruebas` (Director y Gestor ven nombres; el ciudadano, solo roles; otro ciudadano, nada).
  - `docs/pendientes.md`: la tarea 6 queda solo con la parte web, para Diony. `docs/guia-equipo.md`: la siguiente migración libre es la 0052.
- **Por qué:** la base ya guardaba quién hacía cada cosa, pero no se podía ver. Que el ciudadano solo vea roles lo decidió Miguel (área 6).
- **Commit:** `8ac9e97` (7 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. En una base ya migrada, la 0051 se quita con una migración nueva (`DROP FUNCTION tramites.actores_eventos(bigint), tramites.responsables_tramite(bigint)`); no escribe datos.

## 2026-12-06 · BPMN por rol y modelo de datos definitivos en el repo; pendientes de otras áreas

- **Qué cambió:** entran `docs/diagramas/bpmn-roles.drawio` (51 BPMN con los cinco roles) y `docs/diagramas/modelo-bd-definitivo.drawio` (ER y modelo relacional), versión definitiva de Evelyn, enlazados desde `docs/README.md`. En `docs/pendientes.md`, Miguel toma la API de la tarea 6 y se agregan la 10 (en local no se puede terminar un pago sin llaves) y la 11 (documentación vieja).
- **Por qué:** los BPMN solo estaban en la PC de cada quien y la ERS §14 los cita. Las tareas nuevas salieron al probar de punta a punta el área 6 (Atención del personal).
- **Commit:** `946ecd3` (3 commits, solo documentación)
- **Cómo revertirlo:** `git revert <primero>^..<último>`.

## 2026-12-06 · Estabilidad y contraste del rediseño web

- **Qué cambió:** se retiraron las animaciones y desplazamientos en botones y vistas que movían el diseño al navegar o validar, se fijaron las dimensiones intrínsecas del logotipo en el encabezado, se corrigió el contraste en modo oscuro en encabezado, barra de accesibilidad, portada y panel de ingreso, se restauró el enlace «Ir a mis predios» en la portada y se convirtió `fondo-guinda-acceso` a `.webp` (55 KB).
- **Por qué:** las pruebas de estabilidad, accesibilidad y navegación del PR detectaron movimientos y colores que impedían pasar el CI.
- **Commit:** `455bf7a`
- **Cómo revertirlo:** `git revert <hash>`; no modifica datos.

## 2026-12-06 · Fondo ilustrado en el panel de ingreso

- **Qué cambió:** `/ingreso` muestra la imagen guinda con el patrón municipal en el panel lateral, conservando el texto y el formulario. Las demás páginas de acceso mantienen el fondo anterior.
- **Por qué:** se solicitó utilizar la imagen proporcionada en el panel guinda de ingreso.
- **Commit:** `311e989`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-06 · Portada renovada e integrada con la selección de trámites

- **Qué cambió:** la portada usa la fotografía aérea de Coatzacoalcos y el título «El Catastro de Coatzacoalcos a tu alcance». El encabezado blanco muestra el logotipo institucional, «Ayuda» queda antes de «Cerrar sesión», el pie usa gris oscuro y los botones no llevan flechas. El selector de cédula o constancia conserva el trámite al pasar por el ingreso y al llegar a «Mis predios», con un nombre accesible para el enlace.
- **Por qué:** presentar los trámites con el diseño solicitado sin perder el flujo de selección incorporado en `develop`.
- **Commit:** `4c9ba2c`
- **Cómo revertirlo:** `git revert <hash>`; no modifica datos.

## 2026-12-06 · Cada «Iniciar trámite» de la portada lleva su trámite (punto 3 del profe)

- **Qué cambió:** `TarjetaTramite` recibe `tipo` y lo manda a Mis predios. Con sesión va directo (`/mis-predios?tipo=…`); sin ella, pasa por el ingreso (`volver=/mis-predios?tipo=…`). El enlace se oye «Iniciar trámite de cédula catastral» en un lector de pantalla. Se termina la tarea 7 de `docs/pendientes.md`, y en la 9 se avisa a Kat del choque con su rama `front`.
- **Por qué:** los dos botones llevaban al mismo lugar sin decir cuál se eligió. Lo hizo Eve, con permiso, para ayudar con la parte de Kat.
- **Commit:** `218f4f9`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-06 · Mis predios recibe el trámite elegido en la portada (punto 3 del profe)

- **Qué cambió:** `/mis-predios` acepta `?tipo=cedula` o `?tipo=no_adeudo`. Muestra un aviso con el trámite elegido, deja su botón de la ficha como principal y conserva el tipo al cambiar de predio. Un tipo desconocido se ignora y el trámite no se inicia solo. La tarea 7 de `docs/pendientes.md` queda solo con la parte de la portada (Kat).
- **Por qué:** los dos «Iniciar trámite» de la portada llevaban al mismo lugar sin decir cuál se eligió.
- **Commit:** `3ed1ee7`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-06 · Historial de cada predio: dueños y movimientos (RF-MOV-12)

- **Qué cambió:**
  - Endpoint `GET /api/v1/predios/{uuid}/historial` (`historial_predio`) con los dueños, vigentes y anteriores (porcentaje, desde, hasta y folio), y los movimientos catastrales del predio (tipo, estado, rol, fechas y folio).
  - La migración 0050 agrega `padron.duenos_predio` y `padron.movimientos_predio` (SECURITY DEFINER; la API las llama solo después de resolver el predio con el RLS de `cartografia.predio`).
  - Qué ve el ciudadano es regla de `Catastro.Core` (`ReglasHistorial`): nombre abreviado de los demás dueños, folio solo en sus trámites y, de lo ajeno, solo lo emitido.
  - En la web, «Historial del predio» se despliega bajo la ficha en Mis predios y en el visor del personal, y solo consulta al abrirlo.
  - RF-MOV-12 queda en la ERS. Se quita la tarea 5 de `docs/pendientes.md`.
- **Por qué:** era el punto «Historial de cada predio: dueños anteriores y movimientos» del área 4, sin endpoint ni pantalla.
- **Commit:** `293a4ae`
- **Cómo revertirlo:** `git revert <hash>`. La 0050 solo agrega dos funciones; en una base ya migrada se quitan con una migración nueva (`DROP FUNCTION padron.duenos_predio(bigint), padron.movimientos_predio(bigint)`).

## 2026-12-06 · Quién lleva cada área y los puntos del profe en los pendientes

- **Qué cambió:** `docs/guia-equipo.md` agrega la tabla de las 7 áreas, con su persona y lo que abarca. `docs/pendientes.md` agrega los 6 puntos del profe revisados contra el código (1 hecho; 2 y 4 juntos en la tarea 6, para Miguel y Diony; 3 en la 7, para Kat y Eve; 5 en la 8, para Jessica; 6 en la 9, para Kat, con los choques de la rama `front`) y la tarea 5, el historial de dueños y movimientos de cada predio (Eve).
- **Por qué:** para que la IA de cada quien sepa qué es de su área y qué le toca del profe, sin preguntar.
- **Commit:** `39d5a9f`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-06 · Pendientes del equipo en `docs/pendientes.md`

- **Qué cambió:** archivo nuevo `docs/pendientes.md` con las fallas abiertas que le tocan a otra persona o área, cada una con síntoma, causa comprobada, arreglo y cómo comprobarlo. `AGENTS.md` lo agrega a lo que toda IA lee al empezar. Arranca con cuatro: e2e de pago sin llaves de Openpay en local, `bunx` en Windows con winget, accesibilidad de las demás pantallas y el release de la prescripción.
- **Por qué:** lo que una persona encuentra en el área de otra se quedaba en su conversación; así lo ve la IA de quien lo tiene que arreglar.
- **Commit:** `a9679c0`
- **Cómo revertirlo:** `git revert <hash>`.

## 2026-12-06 · Accesibilidad de Mis predios y Recibos del predial (axe, ambos temas)

- **Qué cambió:** prueba e2e nueva (`e2e/accesibilidad-predios.spec.ts`, con `@axe-core/playwright`) que revisa WCAG 2.1 A y AA en Mis predios con la ficha abierta y en Recibos del predial con un bimestre de cada estado, en tema claro y oscuro, en escritorio y teléfono. Corrige lo que encontró: el enlace del logotipo del encabezado ya nombra lo que se ve («Ir al inicio:» solo para lectores de pantalla, en lugar de un `aria-label` distinto al texto), el mapa del pie de página va dentro de un `<li>` de su lista, y la tabla de recibos, que en el teléfono se desplaza de lado, se alcanza con el teclado (`Table` acepta `contenedor` para eso; las demás tablas no cambian).
- **Por qué:** casilla de accesibilidad de la Fase 10 del `PLAN.md`, para las pantallas de predios. El contraste ya pasaba en los dos temas. Las demás áreas pueden copiar la prueba para sus pantallas; la casilla sigue abierta hasta que las cubran.
- **Commit:** `a35b7a7`
- **Cómo revertirlo:** `git revert <hash>` y `bun install` en `apps/web`.

## 2026-12-06 · El adeudo de la ficha se refresca al empezar cada bimestre (RF-PAG-09)

- **Qué cambió:** el trabajo `refrescar_adeudos` ya no corre solo después de un pago: la migración 0049 agrega `padron.siguiente_bimestre` y `padron.agendar_refresco_adeudos`, y cada refresco deja agendado uno para el inicio del siguiente bimestre (00:05 en Coatzacoalcos), como la conciliación diaria. La migración agenda el primero.
- **Por qué:** con la prescripción, un bimestre deja de cobrarse al cambiar de bimestre aunque nadie pague; sin refresco, la ficha y «mis predios» seguían mostrando ese saldo y «no al corriente».
- **Commit:** `6faed3c`
- **Cómo revertirlo:** `git revert <hash>`. En una base ya migrada queda el trabajo agendado en `auditoria.cola_trabajo`: se descarta desde `/api/v1/trabajos` o con una migración que lo marque terminado y borre las dos funciones.

## 2026-12-06 · El predial prescribe a los 5 años (RF-PAG-09, RF-40)

- **Qué cambió:** del predial sin pagar solo se cobran los últimos 30 bimestres contando el actual, de hoy hacia atrás; lo anterior prescribe. La migración 0048 agrega `padron.predial_prescrito` (la misma regla que `ReglasRecibos.Prescrito` en Core) y con ella rehace `padron.mv_adeudo_predio` (con `v_predio_ficha` y `v_mis_predios`, iguales) y las funciones `motivo_no_movimiento` y `motivo_no_cambio`: lo prescrito ya no suma al saldo, no se cobra en línea y no detiene fusión, subdivisión, baja ni cambio de propietario. El historial lo muestra como «Prescrito» (estado `prescrito`; en el contrato solo cambia la descripción de `estado`). La constancia de no adeudo no cambia: ya solo revisa los últimos 3 años. La regla queda en la ERS.
- **Por qué:** así se cobra en el municipio; Pako aprobó agregarlo.
- **Commit:** `d56cb3c` (3 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. La 0048 no escribe datos, pero una base ya migrada necesita una migración nueva que regrese la vista y las dos funciones a las de la 0036 y borre `padron.predial_prescrito`.

## 2026-12-06 · Versión 0.9.0 a producción

- **Qué cambió:** se libera la 0.9.0 (`release/0.9.0` → `main`): vista 3D del mapa, historial de revisión de documentos e historial del predial por año. Notas en [versiones/v0.9.0.md](versiones/v0.9.0.md).
- **Por qué:** Pako lo pidió.
- **Commit:** `b9e1b95`
- **Cómo revertirlo:** volver a desplegar el SHA de la 0.8.2 (`42dbf90`); las migraciones 0045 a 0047 solo agregan una tabla y funciones, no hace falta deshacerlas.

## 2026-12-06 · Cada quien fusiona su PR a develop y reglas obligatorias para las IAs

- **Qué cambió:** a `develop` se sigue entrando solo por PR con los dos checks del CI en verde, pero ya no espera a Pako: cada quien fusiona el suyo; `main` sigue igual. AGENTS.md, la skill `catastro-flujo`, el README y la guía del equipo lo dicen, y la guía pasa la siguiente migración libre a la 0048. AGENTS.md agrega reglas obligatorias para toda IA: nunca firmar como coautora (`Co-Authored-By`) y actualizarse desde `develop` antes de trabajar. También les da autonomía: lo que puedan resolver y comprobar con lo que ya hicieron los demás lo hacen sin preguntarle a Pako. Y una sección «Si algo falla» con los errores de git, GitHub, migraciones y local que ya le han salido al equipo y qué hacer con cada uno.
- **Por qué:** Pako lo pidió para que el equipo no dependa de él para subir a `develop` sin dejar que entre código que no pasa las pruebas, que ninguna IA aparezca como colaboradora y que nadie trabaje sobre una copia vieja.
- **Commit:** `50ac22b` (5 commits)
- **Cómo revertirlo:** `git revert` de estos commits; solo documentación. La protección de `develop` en GitHub no cambió (PR, dos checks, 0 aprobaciones).

## 2026-12-05 · Historial del predial por año, con descarga en CSV (RF-40)

- **Qué cambió:** en «Recibos del predial», el historial se elige por año (selector «Año», del más reciente al más viejo, en la URL como `?anio=`) en vez de páginas de 6, y el botón «Descargar CSV» baja los bimestres de ese año (periodo, importe tal como lo manda la API, fecha límite, estado y fecha de pago; sin folios). La web pide todo el historial de 100 en 100 con el endpoint que ya existía. En el backend, el historial empieza donde empieza el adeudo: si los dueños de hoy llegaron por un trámite, solo desde el bimestre en que adquirieron. Sin cambios en el contrato ni en la base.
- **Por qué:** el profe pidió que el ciudadano pueda descargar el historial del predial de su predio, también de años anteriores.
- **Commit:** `d603d17` (2 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`; no toca datos.

## 2026-12-04 · Vista 3D ilustrativa del mapa (RF-MAP-07)

- **Qué cambió:** al inclinar la cámara, «Mis predios» y el visor catastral levantan cada predio sobre su polígono con una altura inventada por categoría (baldío plano, casa, edificio, comercio, industria, bien público, escuela con barda y salones, y obra): bloques sólidos de color en plano y la fachada piso por piso en satelital, con un botón «3D»; al elegir un predio el mapa acerca más. La migración 0046 agrega `cartografia.volumen_3d` y la tesela y el GeoJSON de predios llevan `categoria`, `niveles` y `variante`. La 0047 agrega la escuela y `cartografia.partes_3d` (barda y salones, capa `partes` de la tesela). El visor colorea los lotes por categoría con los tokens del tema (antes todos salían verdes). RF-MAP-01 ya no dice «sin 3D» (ADR-0009).
- **Por qué:** Pako lo propuso para que la ciudad se lea de un vistazo, como en Google Maps.
- **Commit:** `87d557a` (10 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`. La 0046 y la 0047 solo crean funciones y reemplazan `cartografia.mvt_predios`; no escriben datos. En una base ya migrada hace falta una migración nueva que regrese `mvt_predios` a la de la 0001 y borre `cartografia.volumen_3d` y `cartografia.partes_3d`.

## 2026-12-03 · Versión 0.8.2 a producción

- **Qué cambió:** se libera la 0.8.2 (`release/0.8.2` → `main`). Notas en [versiones/v0.8.2.md](versiones/v0.8.2.md).
- **Por qué:** Pako lo pidió.
- **Commit:** `42dbf90`
- **Cómo revertirlo:** volver a desplegar el SHA de la 0.8.1 (`71f118a`); no hay migraciones.

## 2026-12-03 · Mis predios con el mapa a pantalla completa

- **Qué cambió:** en «Mis predios», el mapa ocupa toda la pantalla bajo el encabezado, sin pie de página, y la lista, la ficha y las acciones flotan encima: panel a la izquierda en escritorio y hoja abajo en el teléfono. La ruta pasa al grupo `_mapa` (la URL no cambia) y se parte en piezas por módulo (`AccionesMisPredios`, `TramitesDelPredio`).
- **Por qué:** el profe pidió dar más espacio al mapa; partir la pantalla evita que cuatro módulos editen el mismo archivo.
- **Commit:** `6d841b9` (4 commits)
- **Cómo revertirlo:** `git revert <primero>^..<último>`; solo web, no toca datos.

## 2026-12-03 · Historial de revisión de documentos (RF-DOC-07)

- **Qué cambió:** cada aprobación o rechazo manual de un documento queda en `tramites.documento_revision` con el Gestor, la fecha y el motivo (migración 0045). Varios Gestores pueden revisar documentos de un caso que lleva otro sin reasignarlo; el trigger de casos ajenos solo permite el cambio de estado si en la misma transacción se registró esa revisión. Se agrega `GET /api/v1/tramites/{folio}/documentos/revisiones` y el panel «Revisión de documentos» en la ficha, visible solo para GES y DIR.
- **Por qué:** un caso tomado por un Gestor no podía ser revisado por otro, aunque el expediente estuviera listo; además no quedaba registro de quién había aprobado o rechazado cada documento (RF-DOC-07, ajuste a RF-CAS-01, ADR-0008).
- **Commit:** `c5a9244`
- **Cómo revertirlo:** `git revert`; la migración 0045 y las revisiones ya guardadas quedan. Para retirar la tabla y volver al trigger de 0040 hace falta una migración nueva. El resto de pasos del caso sigue igual.

## 2026-12-01 · Versión 0.8.1 a producción

- **Qué cambió:** se libera la 0.8.1 (`release/0.8.1` → `main`). Notas en [versiones/v0.8.1.md](versiones/v0.8.1.md).
- **Por qué:** Pako lo pidió.
- **Commit:** `71f118a`
- **Cómo revertirlo:** volver a desplegar el SHA de la 0.8.0 (`cc502e2`); no hay migraciones.

## 2026-12-01 · README al día con la 0.8.0

- **Qué cambió:** README y el índice de `docs/`: versión, roles, funciones, migraciones, despliegue con respaldo y avance.
- **Por qué:** seguía en la 0.3.0 y con roles que ya no existen.
- **Commit:** `3452823`
- **Cómo revertirlo:** `git revert`; solo documentación.

## 2026-12-01 · Versión 0.8.0 a producción

- **Qué cambió:** se libera la 0.8.0 (`release/0.8.0` → `main`). Notas en [versiones/v0.8.0.md](versiones/v0.8.0.md).
- **Por qué:** Pako lo pidió.
- **Commit:** `d9cfc74`
- **Cómo revertirlo:** hotfix hacia adelante; ver las notas.

## 2026-12-01 · Se cierran los flujos del BPMN

- **Qué cambió:** registro que no aparta identidades y validación de personas morales; casos, documentos pedidos, visitas y rechazos; cobro de la diferencia y devolución por Openpay; predial en línea; bienes exentos; predios de otra persona; zonas y valores con propuesta y aprobación; captura de la cédula; importación KML y CSV; aceptación de la constancia con código; un solo cobro por orden. El despliegue respalda la base antes de migrar. Migraciones 0038 a 0044. Se retira abrir cambios de zona por predio.
- **Por qué:** Pako pidió resolver lo que faltaba del BPMN corregido (ADR-0007) y los riesgos que encontró la revisión.
- **Commit:** `c062cbe` (10 commits)
- **Cómo revertirlo:** hacia adelante con un hotfix. Las migraciones agregan columnas, tablas y funciones y no borran datos, pero el código anterior no conoce el trámite `predial` ni las personas provisionales.

## 2026-12-01 · Versión 0.7.0 a producción

- **Qué cambió:** se libera la 0.7.0 (`release/0.7.0` → `main`). Notas en [versiones/v0.7.0.md](versiones/v0.7.0.md).
- **Por qué:** Pako lo pidió.
- **Commit:** `36417ed`
- **Cómo revertirlo:** hotfix hacia adelante; ver las notas.

## 2026-12-01 · Registro de quien ya está en el padrón

- **Qué cambió:** se puede crear la cuenta aunque la persona ya esté en el padrón (migración 0037): no cambia sus datos y no ve predios hasta dar el folio de un recibo suyo. Se puede pedir otro enlace de verificación y el registro ya no dice si una CURP, RFC o correo tiene cuenta.
- **Por qué:** esas personas, y los representantes de empresas, no podían registrarse; un enlace vencido las dejaba atoradas (RF-CTA-13).
- **Commit:** `247ad5b` (1 commit)
- **Cómo revertirlo:** `git revert` y una migración que regrese la política `predio_ciudadano`.

## 2026-12-01 · Se paga antes de trazar y se corrige el cambio de propietario

- **Qué cambió:** el Gestor propone los cobros de alta, fusión y subdivisión y el Director los autoriza, devuelve o rechaza; la orden de trabajo se abre al confirmarse el pago (migraciones 0035 y 0036). El cambio de propietario se paga, no bloquea el predio hasta que se valida el documento, da 15 días hábiles, respeta porcentajes, revisa el adeudo y quita accesos.
- **Por qué:** se hacía el plano sin pago; el cambio quitaba a todos los copropietarios y dejaba el acceso de quien ya no era dueño (ADR-0007).
- **Commit:** `0cad32c` (1 commit)
- **Cómo revertirlo:** `git revert`; el valor nuevo del ENUM se queda. Las tarifas nuevas se cierran en Catálogos. Los montos son de referencia.

## 2026-12-01 · Tres roles de personal

- **Qué cambió:** se retiran Autorizador y Cajero (migración 0034). El Director autoriza también altas; el Gestor propone resolver discrepancias y cancelar recibos, y el Director decide. Un disparador impide marcar pagos a mano.
- **Por qué:** Pako lo decidió al corregir los BPMN (ADR-0007).
- **Commit:** `277c6fa` (1 commit)
- **Cómo revertirlo:** `git revert` y una migración nueva que recree los roles. Las cuentas AUT y CAJ quedaron bloqueadas y con rol CIU: hay que devolverles el suyo a mano.

## 2026-12-01 · Solo recibos del predial

- **Qué cambió:** se quitan los recibos de luz y agua de la API, la web, el contrato y los datos demo: contratos, carga, convenio y sus permisos (migración 0033). Queda el historial del predial.
- **Por qué:** Pako lo pidió; RF-RET-01.
- **Commit:** `6c2ac52` (1 commit)
- **Cómo revertirlo:** `git revert` y una migración nueva que devuelva los permisos y los `GRANT`. No se borró ningún contrato ni recibo.

## 2026-11-29 · Versión 0.6.1 a producción

- **Qué cambió:** se libera la 0.6.1 (`release/0.6.1` → `main`) con #96. Notas en [versiones/v0.6.1.md](versiones/v0.6.1.md).
- **Por qué:** Pako lo pidió.
- **Commit:** `32808c3` (`release: 0.6.1`)
- **Cómo revertirlo:** plan de regreso en las notas; no hace falta restaurar la base.

## 2026-11-29 · Verificar la bitácora tarda segundos

- **Qué cambió:** la migración 0032 reescribe `auditoria.verificar_bitacora()` con un solo cruce; las pruebas que hace por fila son las mismas.
- **Por qué:** con 184 000 filas pasaba de 5 minutos, más de lo que espera la API. Medido en local con 184 358 filas: 3.7 s.
- **Commit:** `a4aaa94` (1 commit)
- **Cómo revertirlo:** una migración nueva con la función de la 0013. No cambia datos.

## 2026-11-29 · El correo con espacios al inicio ya no se rechaza

- **Qué cambió:** en la web, el correo quita los espacios de los lados antes de validarse (ingreso, recuperación, registro y alta de personal).
- **Por qué:** al pegar un correo con un espacio, la página decía «Escribe un correo válido».
- **Commit:** `9e2bad7` (1 commit)
- **Cómo revertirlo:** `git revert 9e2bad7`. Sin migración.

## 2026-11-29 · Migrar bases viejas de Windows y `demo` que no miente

- **Qué cambió:** el migrador reconoce la huella de una migración guardada con saltos de línea de Windows (así la calculaba la versión en Rust). Crear una cuenta con un rol que no está en la base falla en vez de decir «creado».
- **Por qué:** una base local de noviembre respondía «la migración 9 cambió después de aplicarse», y `demo` sin migrar decía que creó `mor@`, `ges@` y `aut@` pero dejaba personas sin cuenta.
- **Commit:** `dfb3008` (1 commit)
- **Cómo revertirlo:** `git revert dfb3008`. Sin migración. Quien corrió `demo` antes de migrar debe borrar esas personas: ver la guía del equipo.

## 2026-11-29 · Versión 0.6.0 a producción

- **Qué cambió:** se libera la 0.6.0 (`release/0.6.0` → `main`) con #86, #90 y #91. Notas en [versiones/v0.6.0.md](versiones/v0.6.0.md).
- **Por qué:** Pako lo pidió. Antes se respaldó la base, se restauró el respaldo en una base temporal y ahí se ensayaron las migraciones.
- **Commit:** `c5e96fe` (`release: 0.6.0`). Además se creó la cuenta `aut@demo.catastro.example` en producción, sin TOTP todavía
- **Cómo revertirlo:** plan de regreso en las notas: exige restaurar el respaldo, porque la 0030 convierte los roles.

## 2026-11-29 · Guía del equipo

- **Qué cambió:** `docs/guia-equipo.md` con la actualización de la copia local, las cuentas locales, lo que no va en git y lo que cambió; `AGENTS.md`, `README.md` y `docs/README.md` la enlazan.
- **Por qué:** que el equipo y sus IAs trabajen con los roles nuevos.
- **Commit:** `08f3b3e` (1 commit)
- **Cómo revertirlo:** `git revert 08f3b3e`. Solo documentos.

## 2026-11-28 · Entrar con CURP o RFC y código para recuperar la contraseña (fase 12)

- **Qué cambió:** se inicia sesión y se recupera la contraseña con correo, CURP o RFC (RF-CTA-10). El enlace de recuperación pide además un código de 6 dígitos que llega al correo: 3 envíos y 5 intentos por enlace (RF-CTA-11, migración 0031, `POST /cuentas/restablecer/codigo`). El registro ya no actualiza a nadie del padrón ni en una carrera, y un RFC repetido responde 409 en vez de 500.
- **Por qué:** ERS §14.2 y lo que encontró la revisión de #86.
- **Commit:** `570bf0f` (1 commit)
- **Cómo revertirlo:** `git revert <hash>`; las columnas de la 0031 quedan sin uso. Los enlaces ya enviados siguen sirviendo, con código.

## 2026-11-28 · Roles de los BPMN (fase 11)

- **Qué cambió:** migración 0030 y código con los roles CIU, MOR, GES, AUT, DIR, CAJ y ADM (RF-ROL-01). El alta la autoriza AUT (permiso nuevo `movimiento:autorizar:alta`) y los demás movimientos, DIR. La base y la API impiden dar a cada rol los permisos que su separación de funciones prohíbe, y la base rechaza a un autorizador que no corresponda al trámite (RF-ROL-02). AUT solo ve y cambia trámites de alta. Un movimiento ya no se regresa por la ruta de cédulas, que lo separaba de su orden. El registro de persona moral entra como MOR. Las cuentas demo nuevas son `mor@`, `ges@` y `aut@`.
- **Por qué:** ERS §14.1 y ADR-0006.
- **Commit:** `e10886d` (2 commits, el primero `1a7adea`)
- **Antes de producción:** hace falta una cuenta AUT; sin ella nadie autoriza altas, tampoco las que ya esperan. Quien cambia de rol vuelve a iniciar sesión.
- **Cómo revertirlo:** el código solo no basta: el anterior no conoce los roles nuevos. Se restaura el respaldo de la base previo a la 0030 junto con la imagen anterior. La conversión no guarda quién era VEN o EDI; las cuentas ANA quedan bloqueadas.

## 2026-11-28 · La ERS recoge los roles y flujos de los BPMN

- **Qué cambió:** ERS §14 (roles, matriz, 28 requerimientos y estados), ADR-0006 y fases 11 a 16 en `PLAN.md`. Solo documentos; el sistema todavía funciona como antes.
- **Por qué:** los BPMN cambian los roles, agregan módulos y se contradicen en varios puntos; Pako decidió cómo queda cada uno.
- **Commit:** `22f5c1f` (1 commit)
- **Cómo revertirlo:** `git revert <hash>`. Sin migración.

## 2026-11-28 · El registro de persona moral ya no cambia el nombre de alguien del padrón

- **Qué cambió:** en `CrearCuenta`, si la CURP del representante ya está en `padron.persona`, se usa ese registro sin tocarlo; si no está, se da de alta como antes.
- **Por qué:** el registro es anónimo y la CURP no se verifica. Desde la 0.5.0, registrar una persona moral con la CURP de otra persona le sobrescribía nombre y apellidos en el padrón. No daba acceso a sus predios. La prueba lo reproduce.
- **Commit:** `80aacc3` (1 commit)
- **Cómo revertirlo:** `git revert <hash>` (vuelve el hueco). Sin migración. No corrige nombres que se hayan cambiado antes, y `padron.persona` no tiene trigger de bitácora: los posibles afectados son los representantes con `creado_en` anterior al de una persona moral que tenga cuenta en `seguridad.usuario`, y el nombre original solo está en un respaldo.

## 2026-11-28 · Versión 0.5.2 a producción

- **Qué cambió:** se libera la 0.5.2 (`release/0.5.2` → `main`) con #83. Antes se reinició el TOTP de `ven@`, `edi@`, `dir@` y `adm@demo.catastro.example` en producción (queda en la bitácora como `REINICIAR_TOTP`). Notas en [versiones/v0.5.2.md](versiones/v0.5.2.md).
- **Por qué:** Pako lo pidió; la firma del Director se cortaba con el padrón completo.
- **Commit:** `7fb979c` (back-merge de `release: 0.5.2` `67b3ece` a `develop`)
- **Cómo revertirlo:** Actions → *Desplegar* → *Run workflow* con la etiqueta de la 0.5.1 (`3ff225299bcbf2d5683ef482907b48a06f234f24`). Sin migraciones; el TOTP borrado no se recupera.

## 2026-11-28 · La firma del Director ya no se corta a los 30 segundos

- **Qué cambió:** `DatosEmision` arma la ficha (`v_predio_ficha`) solo para el predio del trámite, con `JOIN LATERAL … LIMIT 1`.
- **Por qué:** con el padrón completo, firmar una cédula o constancia tardaba más de 30 s y respondía 408: el planificador, por RLS, calculaba la ficha de los 184 mil predios. Se encontró al hacer un pago completo en local; la consulta pasó a 4 ms.
- **Commit:** `6161ded` (1 commit)
- **Cómo revertirlo:** `git revert 6161ded`. Sin migración; no escribe datos.

## 2026-11-28 · El registro de solicitudes ya no anota como 500 lo que el navegador cancela

- **Qué cambió:** en `MiddlewareAuditoria`, una solicitud que el navegador canceló se anota como 499 (lo que ASP.NET ya daba) y una que agotó su tiempo, como 408. Los errores reales siguen como 500.
- **Por qué:** en producción había 399 «errores 500» en `tiles/predios` y `predios/mios` entre el 25 y el 28 de noviembre. PostgreSQL tiene 357 «canceling statement due to user request» de esas horas: eran teselas canceladas al mover el mapa y páginas que se dejaron antes de cargar. Escondían los errores de verdad.
- **Commit:** `269433a` (2 commits, el primero `30e59d8`)
- **Cómo revertirlo:** `git revert 30e59d8^..269433a`. No cambia las filas ya registradas.

## 2026-11-28 · Versión 0.5.1 a producción

- **Qué cambió:** se libera la 0.5.1 (`release/0.5.1` → `main`) con #75, #78, #79 y #80. Notas en [versiones/v0.5.1.md](versiones/v0.5.1.md).
- **Por qué:** Pako pidió juntar lo que funciona y subirlo a producción.
- **Commit:** `44a3968` (back-merge de `release: 0.5.1` `3ff2252` a `develop`)
- **Cómo revertirlo:** Actions → *Desplegar* → *Run workflow* con la etiqueta de la 0.5.0 (`d0f08c1051a97bd2d9f62f849f23737d983fe3f9`). Sin migraciones: la base no cambia.

## 2026-11-28 · Contexto de las IAs: trabajo en local y PR que acepta Pako

- **Qué cambió:** `AGENTS.md` explica el flujo local → rama → PR → Pako acepta (las IAs ya no fusionan sus PR) y cómo levantar el sistema en local, con `make` o con `cmd` de Windows, más los errores comunes. La skill `catastro-flujo` apunta ahí.
- **Por qué:** entra gente nueva; Pako quiere que todo se pruebe en local y revisar cada PR antes de aceptarlo.
- **Commit:** `4da79b9` (1 commit)
- **Cómo revertirlo:** `git revert 4da79b9`. Solo es documentación.

## 2026-11-28 · «Iniciar trámite» ya no regresa al login con la sesión abierta (#79)

- **Qué cambió:**
  - «Iniciar trámite» (cédula y no adeudo, en la portada) lleva:
    - con sesión, a «Mis predios», donde se elige el predio;
    - sin sesión, a `/ingreso?volver=/mis-predios`;
    - al personal, a su backoffice.
  - `/ingreso` y `/registro` no muestran el formulario si ya hay sesión: van a `volver` o al inicio del rol, y el personal sin segundo factor pasa antes por él. Se pregunta al servidor, no a la caché.
  - La portada ofrece «Ir a mis predios» en lugar de «Crear mi cuenta» con sesión abierta, y «Consultar mi predio» del pie regresa a «Mis predios».
  - `esPersonal`, `destinoConSesion` e `inicioTramite` viven en `apps/web/src/lib/roles.ts`, sin dependencias del API.
- **Por qué:** era el «bucle» que reportó Pako. El botón era un enlace fijo a `/ingreso`: con sesión mandaba al login otra vez y, al entrar sin «volver», se regresaba a la portada.
- **Commit:** `d902c04` (5 commits: ingreso/registro, enlaces, e2e, este registro y el número del PR)
- **Cómo revertirlo:** `git revert 1f4882c^..d902c04`. Solo web; no escribe datos.

## 2026-11-27 · El pago ya no se queda «Generando tu recibo oficial…» sin fin (#78)

- **Qué cambió:**
  - **Web:** con el pago confirmado y sin recibo, la página pregunta cada 3 s solo durante ~2 minutos. Después dice «Tu pago ya quedó. El recibo está tardando.» y ofrece «Volver a consultar». Aplica en la página de pago y en el expediente (componente `PagoConfirmado`), sin mover nada en pantalla.
  - **API:** al arrancar, el log dice si falta la llave de firma (`FIRMA_LLAVE_PRIVADA_PATH`/`FIRMA_KID` o el archivo), si faltan `OPENPAY_WEBHOOK_USER`/`OPENPAY_WEBHOOK_PASSWORD` (cada aviso de Openpay recibe 401) o si `WORKER=0` apaga la cola. Solo nombres de variables, nunca valores.
  - Sin cambios en el contrato ni migraciones.
- **Por qué:** Pako reportó un «bucle» al pagar una cédula en producción. Se reprodujo en local:
  - **Sin llave de firma:** el pago se confirma, pero el trabajo `emitir_recibo` se queda en la cola sin que nadie lo tome. La página preguntaba cada 3 s para siempre.
  - **Con la llave:** el worker emite el recibo y la misma página lo muestra.
  - La ruta del webhook es la misma que en Rust (`/api/v1/openpay/webhook`).
  - Lo de `charge_pending` (3D Secure abandonado) queda pendiente de decisión, sin tocar.
- **Commit:** `15fc0ba` (5 commits: API, web, e2e, este registro y el número del PR; el primero es `ffb258a`)
- **Cómo revertirlo:** `git revert ffb258a^..15fc0ba`. No escribe datos.

## 2026-11-27 · Contexto de las IAs al día: producción intocable

- **Qué cambió:**
  - `AGENTS.md` (lo leen Claude, Codex, Gemini y Antigravity) tiene la sección «Producción: lo que una IA NUNCA hace»: nada de push, merge o PR a `main`, ni despliegues, ni VPS, ni base de producción, ni force push, ni secretos. Releases y hotfixes, solo Pako.
  - La skill `catastro-flujo`, `README.md` y ADR-0003 dicen «Rebase and merge» en lugar de squash, piden la entrada en este registro y explican el back-merge con rama temporal (nunca `--head main`).
  - `README.md` ya no dice que producción solo tiene cartografía.
- **Por qué:** entra gente nueva al proyecto y sus IAs seguían instrucciones viejas; `main` despliega solo a https://pakofx.online.
- **Commit:** `936a61e` (1 commit)
- **Cómo revertirlo:** `git revert 936a61e`. Solo es documentación.

## 2026-11-26 · Versión 0.5.0 a producción

- **Qué cambió:** se libera la 0.5.0 (`release/0.5.0` → `main`) con todo lo de arriba desde la 0.4.1. Notas en [versiones/v0.5.0.md](versiones/v0.5.0.md).
- **Por qué:** Pako pidió juntar el trabajo del equipo y subirlo a producción.
- **Commit:** `ec01117` (back-merge de `release: 0.5.0` `d0f08c1` a `develop`)
- **Cómo revertirlo:** Actions → *Desplegar* → *Run workflow* con la etiqueta de la 0.4.1 (`f4d65d8fbeffeda11621b5d61bb1dd90ba006b6a`). Sin migraciones: la base no cambia.

## 2026-11-26 · Registro por tipo de persona y QR para el 2FA (Katia)

- **Qué cambió:**
  - El registro pide el tipo de persona (física o moral) y valida sus datos según el tipo.
  - Al configurar el segundo factor se muestra un QR para la app autenticadora, además de la clave.
  - Se quita el botón «Verificar un documento» de la portada y Vite deduplica `react`/`react-dom`.
  - Cambian el contrato (`docs/api/openapi.json`) y el cliente generado. Sin migración.
- **Por qué:** trabajo de Katia (PR #71, cerrado por un conflicto en `apps/web/vite.config.ts`). Se reaplicó su commit sobre `develop` y el conflicto se resolvió conservando las dos cosas: la lectura de llaves de Openpay de `develop` y el `dedupe` de Katia.
- **Commit:** `a922492` (3 commits, el primero `790f7bd`: el de Katia, este registro y el ajuste de la prueba `ElCampoObligatorioQueFaltaVaEnCampos`, que esperaba CURP y apellido obligatorios en el contrato)
- **Cómo revertirlo:** `git revert 790f7bd^..a922492`. Las cuentas que se hayan registrado con el formulario nuevo se quedan.

## 2026-11-25 · El registro sigue el flujo con «Rebase and merge» (#70)

- **Qué cambió:** el encabezado de este registro explica el flujo nuevo (rama corta, PR, checks y `gh pr merge --rebase`), que el hash anotado es el del último commit del cambio y cómo revertir un cambio de varios commits. Se completa el hash de #69.
- **Por qué:** Pako pidió fusionar con «Rebase and merge» en lugar de squash, para que cada commit pequeño llegue a `develop` por separado.
- **Commit:** `8f1cff8` (1 commit)
- **Cómo revertirlo:** `git revert 8f1cff8`. Solo es documentación.

## 2026-11-25 · Registro de cambios (#69)

- **Qué cambió:** se crea este archivo con lo ya fusionado (#64, #66, #67 y #68) y se enlaza desde `AGENTS.md`.
- **Por qué:** regla nueva de Pako: cada cambio en `develop` queda registrado con la forma de revertirlo.
- **Commit:** `0e81371`
- **Cómo revertirlo:** `git revert 0e81371`. Solo es documentación.

## 2026-11-25 · Caja cancela recibos oficiales y se avisa al ciudadano (#68)

- **Qué cambió:**
  - Dos operaciones nuevas en el contrato y la API (permiso `recibo:cancelar:todos`, solo CAJ): `GET /api/v1/recibos-oficiales/{folio}` y `POST /api/v1/recibos-oficiales/{folio}/cancelar` con `{ "motivo" }`, obligatorio y de al menos 5 caracteres.
  - Al cancelar se marcan el recibo y su documento firmado, y el verificador muestra «cancelado».
  - Se encola `avisar_recibo_cancelado`, un correo al solicitante (solo si su correo está verificado) sin el motivo.
  - En la web, el panel «Cancelar un recibo oficial» en «Pagos y conciliación», y «· cancelado» en el botón del recibo del ciudadano.
  - No cambia el trámite, la cédula ni el pago. Sin migración.
- **Por qué:** ERS §4.1, §4.2 y RF-PAG-07, y el documento de descripción: el Cajero cancela recibos con justificación. El permiso existía, pero no había ruta ni pantalla. El aviso se pidió según el diagrama J3 de Evelyn.
- **Pendiente de definir:** si cancelar debe afectar algo más (trámite, cédula, reembolso), y si el J3 pide otro texto o destinatario para el correo.
- **Commit:** `a6f1aa8`
- **Cómo revertirlo:** `git revert a6f1aa8`. Quita las rutas, los esquemas del contrato, el cliente generado, la pantalla y el aviso.
  - **Datos que quedan:** los recibos ya cancelados siguen cancelados en la base. Los avisos `avisar_recibo_cancelado` que estén en la cola se quedan sin procesar, porque el worker solo toma los tipos que conoce. Si hiciera falta, se borran a mano desde `/api/v1/trabajos`.

## 2026-11-24 · Documentación sin referencias a Rust (#67)

- **Qué cambió:**
  - `AGENTS.md` y la skill `catastro-flujo` apuntan al repo `PakoFX/catastro`.
  - Las skills `catastro-docs` y `catastro-frontend` y el comentario de `orval.config.ts` dicen que `openapi.json` es el contrato.
  - Se quitó `RUST_LOG` de `.env.example` y `.env.test`.
  - `docs/README.md` enlaza los ADR 0003–0005 y las notas de v0.4.0 y v0.4.1.
  - La ERS §1, §3 y §4.3 describe el stack en C# y los roles en `seguridad.rol` con la columna `base`.
  - Ninguna regla de negocio ni la matriz de permisos cambió.
- **Por qué:** desde la v0.4.0 el backend es C# (ADR-0005), y esos textos seguían describiendo Rust.
- **Pendiente:** el resto de la ERS (§2, la introducción de §4, RF-ADM-01, §7–§12), `ERS.tex`, `arquitectura.md`/`.tex` y los comentarios «portado de Rust» del código.
- **Commit:** `c328f54`
- **Cómo revertirlo:** `git revert c328f54`. Solo textos; `.env.test` vuelve a traer `RUST_LOG`, que nadie lee.

## 2026-11-24 · El recuadro de pago solo en trámites que se cobran (#66)

- **Qué cambió:** el expediente del ciudadano (`/mis-tramites/{folio}`) solo muestra «Pago» si el tipo de trámite tiene tarifa vigente según `GET /tarifas/vigentes` (hoy cédula y no adeudo), sin lista fija. Mientras cargan las tarifas se ve el esqueleto; si no cargan, el recuadro se muestra como antes.
- **Por qué:** el recuadro salía en todos los trámites, y en el alta (sin tarifa) pintaba «No hay tarifa vigente» en rojo.
- **Commit:** `e0dd868`
- **Cómo revertirlo:** `git revert e0dd868`. Puede chocar con #68 en `apps/web/e2e/recuadro-pago.spec.ts`, porque #68 agregó un caso al final: se conserva ese caso.

## 2026-11-24 · Pasarela de pago visible en el log y sin 500 por configuración (#64)

- **Qué cambió:**
  - Al arrancar, el log dice qué pasarela se usa (Openpay real o falsa) y qué variables `OPENPAY_*` faltan, sin escribir llaves.
  - Un `OPENPAY_*` con formato inválido ya no da 500 en todas las rutas de pago: registra el error y solo cobrar o verificar responden 503.
  - El cargo se manda con `Content-Type: application/json` exacto.
  - En local, Vite toma las llaves **públicas** de Openpay del `.env` de la raíz, nunca la privada.
  - Integra el #65 de Pako (aviso como `Warning` y resolución de la pasarela al arrancar en `Program.cs`).
- **Por qué:** el pago de cédula y no adeudo fallaba en la web. Se sospechó que el servidor usaba la pasarela falsa sin avisar; Pako confirmó después que no era eso, sino el recuadro de #66.
- **Commit:** `43ceeb0`
- **Cómo revertirlo:** `git revert 43ceeb0`. Puede chocar con #68 en `backend/src/Catastro.Api/Dominio/Pagos/PagosModulo.cs`, que agregó las rutas de recibos: se conservan esas rutas y la constante `CancelarReciboPermiso`. Al revertir vuelve el comportamiento del #65, que ya está en `develop` por separado.
