# Tareas del equipo y dueños de cada parte

**Las tareas viven en los issues de GitHub:** https://github.com/PakoFX/catastro/issues. Cada issue está asignado a su dueño y lleva su etiqueta y su prioridad. Este archivo dice **quién es dueño de cada parte** del proyecto, para saber a quién asignarle un issue nuevo. Cómo se trabaja con los issues (verlos, tomarlos, cerrarlos con el PR y crearle uno a otra persona): skill `catastro-tareas` (`.agents/skills/catastro-tareas/SKILL.md`).

| Persona | GitHub | Sus tareas |
| --- | --- | --- |
| Kat | KatiaChable | [issues abiertos](https://github.com/PakoFX/catastro/issues?q=is%3Aissue+is%3Aopen+label%3Akat) |
| César | cesar-trujillo | [issues abiertos](https://github.com/PakoFX/catastro/issues?q=is%3Aissue+is%3Aopen+label%3Acesar) |
| Eve | EveAz-c | [issues abiertos](https://github.com/PakoFX/catastro/issues?q=is%3Aissue+is%3Aopen+label%3Aeve) |
| Diony | DionyDRz | [issues abiertos](https://github.com/PakoFX/catastro/issues?q=is%3Aissue+is%3Aopen+label%3Adiony) |
| Miguel | CarMig212 | [issues abiertos](https://github.com/PakoFX/catastro/issues?q=is%3Aissue+is%3Aopen+label%3Amiguel) |
| Jessica | JessicaHZ | [issues abiertos](https://github.com/PakoFX/catastro/issues?q=is%3Aissue+is%3Aopen+label%3Ajessica) |
| Pako | PakoFX | [issues abiertos](https://github.com/PakoFX/catastro/issues?q=is%3Aissue+is%3Aopen+label%3Apako) |
| De todos | — | [issues abiertos](https://github.com/PakoFX/catastro/issues?q=is%3Aissue+is%3Aopen+label%3Aequipo) |

> **Los módulos de Pako están abiertos.** Mientras Pako tenga poco tiempo, cualquiera puede trabajar lo que dice «Pako» en estas tablas sin pedir permiso: comenta en el issue que lo tomas. Pako sigue siendo su dueño y de vez en cuando arregla alguno.

> **Los flujos y las reglas de negocio están abiertos.** Cualquiera puede cambiar cómo funciona un trámite aunque su módulo sea de otra persona, sea un cambio grande o contradiga la ERS, un ADR o un BPMN: en el mismo PR actualiza esos documentos y las pruebas, y le avisa al dueño (AGENTS.md, regla 2). El dueño sigue respondiendo por su módulo.

> **Todo el proyecto tiene dueño.** Estas tablas cubren cada requisito de la ERS, cada carpeta del backend, cada pantalla y componente de la web, las migraciones, las pruebas, la documentación y la infraestructura. Si algo de tu lista falla, es tuyo aunque lo haya escrito otra persona. Si crees que algo no está aquí, revisa primero la sección 7. Si de verdad no está, se agrega en un PR antes de seguir. Nadie puede decir «eso no me tocó».

---

## 1. Módulos de la ERS

| Módulo | Requisitos | Qué abarca | Dueño |
| --- | --- | --- | --- |
| **Portal y pantallas** | RF-47 en lo visual, todo el §13.4 y la parte de accesibilidad y usabilidad | Todo lo visual de **todas** las pantallas, del ciudadano y del personal: diseño, acomodo, botones, responsive, estados vacíos y de carga, textos, accesibilidad. También la portada, la Ayuda, las fichas de servicios, el tablero del personal y las páginas legales | **Kat** |
| Cuentas y acceso | RF-CTA-01 a 13, RF-46, RF-MOR-01 y 02 | Registro, inicio de sesión, recuperación, segundo factor (TOTP), e.firma del personal, registro y validación de la persona moral, cuentas demo | **César** |
| Roles y permisos | RF-ROL-01 y 02, RF-ADM-01 en roles personalizados, ERS §4 | Roles y permisos (RBAC, RLS), separación de funciones, roles personalizados, validación de identidad de personas morales | **César** |
| Administración y bitácora | RF-ADM-01 en usuarios, catálogos y tarifas; RF-ADM-02 | Alta, edición y baja de usuarios del personal, catálogos, tarifas con vigencia, calendario de días inhábiles, cola de trabajos en segundo plano, bitácora y su verificador | **Miguel** |
| Firma de documentos | RF-43 | Firma Ed25519 de todo documento emitido y las llaves de firma | **César** |
| Vinculación de predios | RF-VIN-01 a 05 | Ligar predios a una cuenta, copropiedad, folio del recibo, sugerencias | **Eve** |
| Movimientos catastrales | RF-MOV-01 a 12, RF-MOR-03 a 05, ERS §7.3 y §8.4 | Altas, bajas, fusiones, subdivisiones, cambio de propietario con oposición, bienes exentos, historial del predio, predios de terceros (notarías, cartas poder) | **Eve** |
| Trámites | RF-TRA-01 a 10 y 12 a 13, RF-44 en cédula y no adeudo, ERS §7.2 y §8.1 | Cédula y constancia de no adeudo: folio, acuse, plazos, valuación, vigencias, seguimiento, cancelación y avisos por correo | **Diony** |
| Documentos y validación | RF-DOC-01 a 07, ERS §8.2 | Expediente, requisitos, revisión de documentos, QR de la INE, cotejo del titular | **Diony** |
| Casos y bandeja | RF-CAS-01 a 06, RF-TRA-11, RF-47 en la lógica | Bandeja del Gestor, reparto, reasignación, visitas, devoluciones, captura y firma de la cédula | **Miguel** |
| Pagos y recibos | RF-PAG-01 a 11, RF-COB-01, RF-40, RF-44 en recibo y orden, ERS §7.1 y §8.3 | Tarjeta, SPEI y tienda (Openpay solo sandbox), webhook, conciliación, predial, desglose, cobros propuestos, recibos oficiales, historial de recibos | **Jessica** |
| Verificador público | RF-ADM-03, RF-45 | Verificar un documento por QR o folio, sin sesión | **Jessica** |
| Mapa | RF-MAP-01 a 07 | Mapa del ciudadano, visor del personal, 3D, buscador, teselas (Martin) | **Pako** |
| Editor cartográfico | RF-EDI-01 a 06 | Dibujar, importar (KML y CSV) y validar trazos, órdenes de trabajo | **Pako** |
| Valores | RF-VAL-01 | Zonas, manzanas, servicios y valores del suelo: GES propone, DIR aprueba | **Pako** |
| Estadísticas | RF-EST-01 a 03 y lo que pide el módulo | Cobertura de servicios, adeudo, recaudación y trámites, también sobre el mapa | **Pako** |
| Rendimiento, despliegue y datos | ERS §10 y §11, objetivos de servicio | Servidor, despliegue, respaldos, pruebas de estrés (k6), datos sintéticos, CI, releases | **Pako** |
| Retirados | RF-41, RF-42, RF-RET-01 (y RF-MOV-07) | Ya no se construyen, pero se conservan los datos históricos. Si algo retirado reaparece en una pantalla, es del dueño de esa pantalla | — |

**Integraciones (ERS §9):** cada una es del dueño del módulo que la usa.

| Integración | Dueño |
| --- | --- |
| Openpay | Jessica |
| RENAPO (CURP) | César |
| INE (QR y Lista Nominal) | Diony |
| Correo (Resend) | Diony en el envío y la plantilla base; cada correo, del dueño de su aviso |
| Almacenamiento de archivos (R2) | Diony |
| Teselas (Martin) | Pako |

---

## 2. Backend (`backend/src`)

| Parte | Dueño |
| --- | --- |
| `Catastro.Api/Dominio/Cuentas` y `Sesiones/` | César |
| `Dominio/Administracion`: roles y permisos | César |
| `Dominio/Administracion`: usuarios, bitácora y calendario; `Dominio/Catalogos` (menos `Valores.cs`); `Dominio/Trabajos` | Miguel |
| `Dominio/Catalogos/Valores.cs` | Pako |
| `Dominio/Predios`: vinculación, `Ajenos.cs`, `Historial.cs` | Eve |
| `Dominio/Predios`: teselas, colonias y geometría del mapa | Pako |
| `Dominio/Predios/Predial.cs` | Jessica |
| `Dominio/Ordenes`: movimientos (alta, baja, fusión, subdivisión, cambio de propietario) | Eve |
| `Dominio/Ordenes`: trazo y validación espacial (editor) | Pako |
| `Dominio/Tramites`: trámites, documentos, emisión y aceptación | Diony |
| `Dominio/Tramites/Casos.cs` y `Captura.cs` (bandeja, reparto y captura) | Miguel |
| `Dominio/Pagos`, `Dominio/Recibos`, `Dominio/Verificador` | Jessica |
| `Dominio/Estadisticas`, `Dominio/Salud` | Pako |
| `Auditoria/Auditor.cs` (registro de solicitudes) | Miguel |
| `Trabajos/Worker.cs` (la cola en sí) | Miguel; cada trabajo, del dueño de su módulo |
| `Infra/Argon.cs`, `Totp.cs`, `Efirma.cs`, `Firma.cs` | César |
| `Infra/Openpay.cs`, `Pasarela.cs` | Jessica |
| `Infra/Archivos.cs`, `Pdf.cs`, `Correos.cs` (envío y plantilla base) | Diony |
| `Infra/Sistema.cs`, `Program.cs`, `Configuracion.cs`, `Errores.cs`, `Idempotencia.cs`, `AvisosArranque.cs`, `IModulo.cs` | Pako |
| `Infra/Postgres/<archivo>.cs` | El dueño del módulo con el mismo nombre (`Pagos.cs` es de Jessica, `Cuentas.cs` de César…) |
| `Infra/Postgres/` con otro nombre | `Pg.cs` (transacción y `set_config` de RLS), `Identidad.cs` y `Sesiones.cs`: César. `Administracion.cs`: César en roles y permisos, Miguel en usuarios y bitácora. `Catalogos.cs` y `Trabajos.cs`: Miguel. `HistorialPredio.cs`: Eve. `Documentos.cs` y `Emision.cs`: Diony. `Casos.cs`: Miguel. `RecibosPredial.cs` y `Predial.cs`: Jessica. `Migrador.cs`, `Valores.cs` y `Estadisticas.cs`: Pako |
| `Plantillas/cedula.typ`, `no_adeudo.typ`, `comun.typ`, `logo.png`, `fuentes/` | Diony |
| `Plantillas/recibo.typ`, `orden_pago.typ` | Jessica |
| `Plantillas/estadisticas.typ` | Pako |
| `Catastro.Core/<Módulo>` | El dueño de ese módulo |
| `Catastro.Core/Valores`: CURP y RFC (`Identidad.cs`), correo y contraseña (`Contacto.cs`) | César |
| `Catastro.Core/Valores/Dinero.cs` | Jessica |
| `Catastro.Core/Valores`: `ClaveCatastral` (está en `Contacto.cs`) | Eve |
| `Catastro.Core/Compartido.cs`, `Errores.cs`, `Puertos.cs` | Pako (cada puerto, del dueño de su integración) |
| `Catastro.Datagen` (cartografía y padrón sintético) | Pako |
| `Recursos/logo-correo.png` | Diony, junto con la plantilla de los correos |
| `appsettings.json`, los `.csproj` y `secrets/` (solo en local; nunca se sube) | Pako |

---

## 3. Web (`apps/web/src`)

**Toda la parte visual de las pantallas es de Kat.** La lógica de cada pantalla (qué datos pide, qué valida y qué permite) es del dueño que aparece aquí.

| Pantallas (`routes/`) | Dueño de la lógica |
| --- | --- |
| `_publico/{index,servicios.$tipo,ayuda,accesibilidad,privacidad,terminos,error.$codigo}`, `personal/index` (tablero) | Kat |
| `_publico/{registro,ingreso,recuperar,restablecer,segundo-factor,verificar-correo,identidad}` | César |
| `personal/{roles,identidades}` | César |
| `personal/{usuarios,bitacora,catalogos,tarifas,trabajos}` | Miguel |
| `_mapa/mis-predios` | Eve; el mapa dentro de la pantalla es de Pako |
| `_publico/mis-tramites` (lista, detalle y pago) | Diony; el pago es de Jessica |
| `personal/bandeja` | Miguel |
| `_publico/{recibos,verificar,v.$uuid}`, `personal/{conciliacion,webhooks}` | Jessica |
| `personal/{visor-catastral,valores,estadisticas}`, `personal/ordenes` (editor) | Pako |
| `personal/ordenes` (los movimientos y sus diálogos) | Eve |

| Componentes (`components/`) | Dueño |
| --- | --- |
| `ui/`, `datos/`, `errores/`, `inicio/`, `marco/`, `personal/` | Kat |
| `acceso/`, `usuarios/DialogoNuevoRol` y `usuarios/DialogoPermisos` | César |
| `usuarios/DialogoAltaPersonal`, `bitacora/`, `catalogos/` | Miguel |
| `predios/` | Eve (la ficha del predio en el visor va con Pako) |
| `tramites/`: `CapturaCedula`, `FirmaDirector`, `CasoTramite`, `ReasignarCaso`, `HistorialCaso`, `Responsables` | Miguel |
| `tramites/`: los demás (expediente, requisitos, seguimiento, aceptación, emisión, cobros del movimiento) | Diony |
| `pagos/`, `recibos/`, `verificador/` | Jessica |
| `mapa/`, `editor/`, `estadisticas/` | Pako |

| Utilidades (`lib/`) | Dueño |
| --- | --- |
| `api/` (generado con `make openapi`, no se edita a mano) | Nadie lo edita; cada quien regenera lo suyo |
| `sesion.ts`, `sesion-guardia.ts`, `roles.ts`, `identidad.ts`, `efirma.ts` | César |
| `usuarios.ts` | Miguel |
| `ordenes.ts` | Eve |
| `importar-trazo.ts` | Pako |
| `tramites.ts` | Diony |
| `openpay.ts`, `llaves-openpay.ts`, `recibos.ts`, `historial-predial.ts` | Jessica |
| `formato.ts`, `formulario.ts`, `utils.ts`, `esquemas/`, `pantalla.ts`, `preferencias.ts`, `tema.ts`, `entorno.ts`, `fichas-servicios.ts`, `styles/`, `assets/` | Kat |

---

## 4. Base de datos

| Parte | Dueño |
| --- | --- |
| Cada migración nueva | Quien la escribe, dentro de su módulo |
| Tablas, funciones y políticas RLS de un esquema o módulo | El dueño de ese módulo (por ejemplo, `pagos.*` es de Jessica) |
| El marco de RLS (`set_config`, roles de la base y permisos por rol) y el modelo de datos completo (ERS §6, diagramas ER) | César |
| El ejecutor de migraciones (`catastro-api migrar`) y la numeración | Pako |
| `cartografia.*` (geometrías, vistas materializadas del mapa) | Pako |
| `db/inegi`, `db/osm`, `db/predios_coatza_poligonos.geojson`, `db/MapQGIS.qgz` (cartografía de origen) | Pako |

---

## 5. Pruebas

| Parte | Dueño |
| --- | --- |
| Pruebas unitarias y de integración de un módulo (`backend/tests`) | El dueño del módulo |
| e2e (`apps/web/e2e/*.spec.ts`) | Kat: `portada`, `banner-mis-tramites`, `inicio-personal`, `accesibilidad-predios` y `accesibilidad-mapa`. César: `segundo-factor`. Eve: `mis-predios-mapa`, `movimiento`, `cambio-propietario` e `historial-predio`. Diony: `iniciar-tramite`, `seguimiento-tramite` y `emision`. Jessica: `pago`, `recuadro-pago`, `cobros`, `recibos`, `espera-recibo`, `cancelar-recibo` y `verificador`. Pako: `editor`, `estadisticas`, `visor-mapa` y `vista-3d`. Una e2e nueva es de quien la escribe |
| `fases-bpmn.spec.ts` | Cada quien, el bloque de su módulo |
| Accesibilidad (axe) | Kat la configura y cada quien la corre en sus pantallas (#254) |
| `playwright.config.ts`, `e2e/sinBrincos.ts` | Kat |
| `tests/k6` y `tests/medir-pantalla.sql` | Pako |
| `tests/fixtures/openpay` | Jessica |
| La prueba del contrato (`CadaOperacionCoincideConElContrato`) | Quien agrega o cambia una operación |

---

## 6. Documentación e infraestructura

| Parte | Dueño |
| --- | --- |
| `docs/requerimientos/ERS.md` | Cada quien, la sección de su módulo. Las secciones generales (1 a 3 y 9 a 12) son de Pako |
| `docs/api/openapi.json` | Cada quien, sus operaciones |
| `docs/adr/` | Quien toma la decisión |
| `docs/diagramas/`: ER y modelo de la base | César |
| `docs/diagramas/`: BPMN (`bpmn-roles.drawio`) | Miguel, que coordina; cada quien revisa los flujos de su módulo |
| `docs/prototipo/`, `docs/diseno/`, `docs/identidad/`, `docs/capturas/` | Kat |
| `docs/especificacion/`, `docs/plantillas/` (LaTeX), `docs/arquitectura.md`, `docs/despliegue.md` | Pako |
| `docs/versiones/`, `docs/README.md`, `PLAN.md`, `README.md`, `AGENTS.md`, `docs/guia-equipo.md`, `.agents/skills/` | Pako |
| `.github/workflows/`, `docker-compose.yml`, `infra/` (Caddy, Martin, Postgres, web), `Makefile`, `.env.example`, la VPS y los respaldos | Pako |
| `scripts/efirma-demo.sh` | César |
| `docs/pendientes.md` (solo es un aviso de a dónde se movieron las tareas) | Pako |

---

## 7. Lo compartido y lo que no aparezca aquí

- **Un archivo con partes de varios** (`openapi.json`, `Correos.cs`, `fases-bpmn.spec.ts`, la ERS): cada quien responde por **su parte**. Quien rompe la parte de otra persona la arregla.
- **Algo que falla entre dos módulos** (por ejemplo, el pago de un trámite): es del dueño del módulo donde está el error. Si no se sabe, del dueño del módulo que **llama**. Lo apuntan en su lista y avisan al otro.
- **Algo que no aparece en estas tablas:**
  1. Es del dueño del requisito de la ERS que lo pide.
  2. Si ninguno lo pide, es del dueño de la carpeta donde está.
  3. Si tampoco, quien lo encontró crea el issue con la etiqueta `equipo` y abre un PR que lo agregue a estas tablas con su dueño.

  Mientras no tenga dueño, **lo que hay que hacer es anotarlo**, no ignorarlo.
- **Para cambiar de dueño** una parte hace falta el acuerdo de las dos personas y un PR que cambie esta tabla.

---

## 8. Lo que pidió el profe (diciembre 2026)

Lo que pidió el profe, revisado contra el código el 2026-12-06:

| # | Lo que dijo el profe | Estado | Tarea |
| --- | --- | --- | --- |
| 1 | «Descargar historial de predial y que pueda ser del año pasado» | **Hecho** (#115, Eve): selector de año y CSV en Recibos del predial | — |
| 2 | «¿Línea del tiempo necesitará modificación?» | **Hecho** (Miguel la API, Diony la web): cada paso dice quién lo hizo; el personal ve el nombre y el ciudadano el rol | — |
| 3 | «Los dos botones de trámites llevan al mismo sitio, ¿está bien?» | **Hecho** (#127 y #128, Eve): cada «Iniciar trámite» lleva a Mis predios con su trámite ya elegido; respuesta al profe: «sí, a propósito: primero eliges el predio» | — |
| 4 | «Registrar qué gestor valida cada uno de los trámites» | **Hecho** (Miguel la API, Diony la web): la ficha del personal dice el Gestor y quién autorizó | — |
| 5 | «Agregar qué se está cobrando al momento del pago, impuestos, etc.» | Hay conceptos y total; faltan subtotal e impuestos | #247 |
| 6 | «Bastante morenista: quitar en el inicio, donde dice tus predios, el color» | **Hecho** (Kat): fotografía aérea y encabezado blanco en `feature/portada-sin-vino` | — |
