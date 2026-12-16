# Guía del equipo: qué cambió y cómo entrar

Estado de la versión 0.8.0 (1 dic 2026). Sirve para las personas y para sus IAs. Detalle: [ERS §14](requerimientos/ERS.md), [ADR-0006](adr/0006-roles-y-flujos-bpmn.md), `git log` y los PR.

> **Producción (https://pakofx.online) tiene esto desde la 0.6.0.** Las cuentas de la sección 2 son solo las locales; las de producción las tiene el equipo (pídelas por privado).

## 1. Actualizar tu copia local

Con Docker Desktop abierto, en la raíz del repo. En `cmd` de Windows:

```bat
git switch develop
git pull
docker compose -p catastro-local --env-file .env up -d --wait
dotnet run --project backend\src\Catastro.Api -- migrar
set PERMITIR_DEMO=1
dotnet run --project backend\src\Catastro.Api -- demo
cd apps\web && bun install
```

Con `make` (Git Bash, Linux, macOS): `git switch develop && git pull && make up && make migrar && make demo && (cd apps/web && bun install)`.

Si corres la API dentro de Docker (`catastro-local-api-1`), detenla antes o reconstruye su imagen: la versión vieja no conoce los roles nuevos.

**Subir cambios a `develop`:** no se sube directo. Trabaja en una rama (`feature/<RF>-<tema>` o `bugfix/<tema>`), súbela y abre un PR hacia `develop`. Cuando los dos checks del CI salgan en verde, **tú misma o tú mismo lo fusionas** con «Rebase and merge». Si el CI falla, corrige con commits nuevos en la misma rama. Cualquiera puede liberar una versión a `main` (skill `catastro-flujo`, «Liberar una versión»). Nadie puede hacer force push ni borrar `develop` o `main`.

Para que `mor@` quede ligada a la notaría de prueba, corre después los datos (si ya los tienes, no se regeneran):

- `cmd`: `for /f "tokens=1,* delims==" %a in ('findstr /b "DATABASE_URL_MIGRACIONES=" .env') do set "%a=%b"`, luego `set PERMITIR_DATOS=1` y `dotnet run --project backend\src\Catastro.Datagen`.
- `make`: `make datos`.

Instalación desde cero: [AGENTS.md](../AGENTS.md), «Levantar en local».

## 2. Cuentas locales

La contraseña de todas es `demo-catastro-2026`. Es pública a propósito: **solo sirve en local y test**, con datos ficticios. Si tu `.env` define `DEMO_CONTRASENA`, las cuentas que crees usan esa.

| Rol | Correo | Segundo factor |
| --- | --- | --- |
| Ciudadano | `ciu@demo.catastro.example` | No |
| Persona moral o notaría | `mor@demo.catastro.example` | No |
| Gestor de casos | `ges@demo.catastro.example` | Sí |
| Director | `dir@demo.catastro.example` | Sí |
| Administrador | `adm@demo.catastro.example` | Sí |
| Ciudadano que aún no entrega su INE: solo ve «Mi identidad» (#973) | `sinine@demo.catastro.example` | No |

**Segundo factor (TOTP):** la primera vez, la página muestra un QR. Escanéalo con una app autenticadora o copia el secreto, y guárdalo: se pide en cada sesión. Con `make` (necesita `python3`), `make totp CLAVE="EL SECRETO"` da el código sin la app. Si lo pierdes, el Administrador lo reinicia en Usuarios. Para probar flujos en local sin el código: `SIN_SEGUNDO_FACTOR=1` en tu `.env` y reinicia la API; la API no arranca con él si `URL_PUBLICA` no es localhost, así que en staging y producción el TOTP sigue siendo obligatorio.

**Cuentas viejas en una base local que ya tenías:**

| Antes | Ahora |
| --- | --- |
| `ven@`, `edi@` | Entran igual, como Gestor |
| `not@` | Entra igual, como Persona moral o notaría |
| `aut@`, `caj@` | Bloqueadas desde la 0034 (ADR-0007); el Administrador puede darles otro rol y desbloquearlas |
| `ana@` | Bloqueada; el Administrador puede darle otro rol y desbloquearla |

Quien cambió de rol tiene que volver a iniciar sesión.

## 3. Contraseñas y llaves que NO van en git

Este archivo, el repo, los issues y los PR son visibles para más gente y **git no olvida**: una contraseña subida sigue en el historial aunque se borre.

| Qué | Dónde está | Cómo se comparte |
| --- | --- | --- |
| Contraseña de las cuentas de producción | `DEMO_CONTRASENA`, en el `.env` del servidor | Entre el equipo, por privado |
| `.env` con llaves de sandbox (Openpay, Resend, R2) | Tu PC, ignorado por git | Entre el equipo, por privado |
| Secretos TOTP | La app autenticadora de cada quien | No se comparten |
| Llave de firma | `secrets/`, ignorado por git | No se comparte |

Cada quien genera sus propios `TOTP_LLAVE` y `SESION_SECRETO` con `openssl rand -hex 32`.

## 4. Qué cambió

**Roles.** Ahora son cinco:

| Rol | Clave | Antes |
| --- | --- | --- |
| Ciudadano | CIU | Igual |
| Persona moral o notaría | MOR | Notaría y empresas |
| Gestor de casos | GES | Ventanilla y Editor |
| Director | DIR | Autoriza, firma y decide; no traza ni captura |
| Administrador | ADM | Igual, y desde la 0086 ve trámites y casos y los asigna o reasigna (ADR-0011); desde la 0094 también ve el mapa del personal y los recibos del predio |

- **Altas, baja, fusión, subdivisión, cambio de propietario y de zona:** solo el Director, que además firma cédulas y constancias.
- **El Administrador administra (ADR-0011, desde la 0086):** ve la Bandeja, todos los trámites y casos, la bitácora y la actividad de cada usuario; asigna y reasigna casos con motivo, y queda en la bitácora. No pide, firma ni autoriza trámites, ni toca dinero, identidades o valores.
- Nadie autoriza lo que capturó o trazó. Cada rol tiene permisos prohibidos (`seguridad.fn_permiso_prohibido` y `ReglasAdministracion`, que deben coincidir).

**Acceso.** Se entra y se recupera la contraseña con correo, CURP o RFC. El enlace de recuperación pide además un código de 6 dígitos del correo (3 envíos, 5 intentos). Las personas físicas y morales usan cuentas separadas, cada una con su correo.

**e.firma (segundo factor del personal, simulada).** Es alternativa a TOTP en `/segundo-factor` (no es SAT/FIEL real). El certificado y la llave se generan en tu maquina y la firma ocurre en el navegador: la `.key` **nunca** se sube al servidor ni a git. El **primer registro** exige una sesion con TOTP ya confirmado; despues la e.firma sustituye al codigo. Genera **un par por cuenta** (la huella queda ligada a esa cuenta en el primer uso y es unica; si la cuenta tiene RFC, debe coincidir con el del certificado):

```bash
bash scripts/efirma-demo.sh <cuenta>   # ej: bash scripts/efirma-demo.sh adm
```

Genera `efirma-<cuenta>.cer` y `efirma-<cuenta>.key` (PKCS8 **sin cifrar**; FIEL real cifrada no es compatible). No subas `.cer/.key/.pem` a git (`.gitignore` ya los ignora). Para cambiar la e.firma de una cuenta, un admin usa "Reiniciar e.firma".

**Registro.** Registrar una persona moral ya no cambia el nombre de alguien del padrón.

**Desde la 0.8.0.**

- Registrarse ya no aparta la CURP o el RFC de nadie. La cuenta nace provisional y se une al padrón con su recibo, con un Gestor («Identidades por validar») o al autorizarse su alta.
- La persona moral nueva sube sus documentos en «Mi identidad» y no ve predios ni tramita hasta que el Gestor la valida. Las que ya existían siguen igual.
- El Gestor toma casos, pide documentos, programa visitas y rechaza. Un caso tomado no lo toca otro Gestor, salvo para aprobar o rechazar sus documentos: esa revisión no cambia al responsable (ADR-0008).
- Si el alta mide más, se cobra la diferencia antes de autorizar. Si se rechaza sin plano, la tarjeta se devuelve sola; SPEI y tienda salen en Conciliación para devolverlos a mano.
- El predial se paga en Recibos. El Gestor abre altas sin cobro desde Órdenes de trabajo.
- Zonas, manzanas, servicios y valores: los propone el Gestor y los aprueba el Director.
- El cambio de zona por predio ya no se abre; las órdenes que existían se pueden terminar.

**Base de datos.** Migraciones hasta la `0059` (la 0045 llegó después de la 0046 y la 0047 y se aplica igual; 0048-0049 prescripción predial y refresco por bimestre; 0050 historial del predio; 0051 actores del trámite; 0052 reparto y reasignación de casos; 0053 modelos 3D; 0054 historial del caso y días hábiles de la bandeja; 0055 e.firma del personal; 0056 a 0058 teselas en caja, desglose del predial y respaldo restaurable; 0059 versión del mapa para la caché de teselas).

## 5. Qué falta

Las tareas de cada quien son los [issues de GitHub](https://github.com/PakoFX/catastro/issues), asignados a su dueño. Quién es dueño de cada parte está en [tareas/README.md](tareas/README.md).

**Quién lleva qué.** Si algo es del área de otra persona y el arreglo es chico (unas 30 líneas o menos, sin migración ni rediseño), arréglalo y avísale; si es más grande, créale un issue asignado. Lo de Pako está abierto: cualquiera puede trabajarlo. El detalle completo, pieza por pieza (requisitos, carpetas, pantallas, pruebas y documentos), está en [tareas/README.md](tareas/README.md): si choca con esta tabla, manda el README.

| Área | Persona | Qué abarca |
| --- | --- | --- |
| 1. Portal y pantallas | Kat | Imagen del sitio (colores, inicio con foto y menos vino); pantallas del ciudadano (inicio, Mis predios, Mis trámites, Recibos, pago, perfil) y del personal (bandeja, visor, usuarios, roles, bitácora, estadísticas, catálogos, valores, tarifas); el flujo de iniciar un trámite; tablero por rol; Ayuda con guía por trámite y preguntas frecuentes |
| 2. Seguridad y control | César | Cuentas (registro, ingreso, recuperación, segundo factor, e.firma); roles y permisos en la base y la API; separación de funciones; firma y validez de documentos; modelo de datos y revisión de seguridad |
| 3. Mapa y cartografía | Pako (abierto: cualquiera puede trabajarlo) | Mapa del ciudadano y visor municipal; editor de predios; zonas, valores del suelo y estadísticas en el mapa; despliegue, servidor y pruebas de carga |
| 4. Predios y movimientos | Eve | Vincular predios (con copropiedad); altas, bajas, fusiones y subdivisiones; cambio de propietario con oposición; predios de terceros (notarías, cartas poder); bienes públicos, ejidos e instituciones; estado del predial por predio; historial de dueños y movimientos de cada predio |
| 5. Trámites del ciudadano | Diony | Cédula y constancia de no adeudo; expediente y documentos; revisión automática (QR de la INE); folio, acuse y fecha límite en días hábiles; aceptación de la constancia por correo; seguimiento y cancelación; avisos por correo |
| 6. Atención del personal y administración | Miguel | Bandeja de los gestores; reparto automático y reasignación; revisión, autorización y emisión de la cédula; usuarios del personal, catálogos, tarifas, calendario, cola de trabajos y bitácora |
| 7. Pagos y recibos | Jessica | Cobro en línea (tarjeta, SPEI, tienda) y conciliación; desglose del cobro (conceptos, impuestos, total); recibos y documentos, también de años anteriores; verificador por QR |

Las pantallas son de Kat en lo visual y del área dueña en lo que hacen: si Kat rediseña Mis predios, la lógica sigue siendo de Eve. Se ponen de acuerdo antes de tocar el mismo archivo.

Las fases 11 a 16 de [PLAN.md](../PLAN.md) están cerradas. Siguen abiertas las casillas anteriores (RENAPO, e.firma del personal, estrés). Si nadie la tiene tomada (revisa las ramas y los PR abiertos), tómala y avisa al equipo. No entran el chat ni la asesoría.

## 6. Para las IAs

- Lee [AGENTS.md](../AGENTS.md) primero y cumple sus «Reglas obligatorias para toda IA»: nunca aparecer como coautora (`Co-Authored-By`) y, antes de trabajar, bajar lo último de `develop`. Trabaja en local, en una rama desde `develop`, y detente al abrir el PR. Lo fusiona su persona cuando el CI está en verde; la IA solo lo hace si su persona se lo pide. Al empezar, limpia las ramas de su persona (regla 4).
- Los roles `VEN`, `EDI`, `NOT`, `ANA`, `AUT` y `CAJ` **ya no existen**: no los uses en código, pruebas ni SQL. En C#: `Rol.Gestor`, `Rol.Moral`.
- Las migraciones nuevas se crean con `make migracion NOMBRE=<qué_cambia>`: llevan la fecha y hora UTC en el nombre (`AAAAMMDDHHMM_<qué_cambia>.sql`), así dos personas no toman el mismo número. Las de 4 cifras (hasta la 0140) se quedan como están y no se editan.
- Los pasos del Gestor sobre un trámite llaman a `ServicioCasos.Llevar`; no lo saltes. La revisión de documentos usa `LlevarDocumento`, que no reasigna el caso.
- Si la ERS §14 contradice otra sección, manda la 14 en las fases ya cerradas.
- Nunca escribas en git contraseñas de producción, `.env`, llaves ni secretos TOTP. Si te las dan, no las repitas en commits, PR ni documentos.
- Producción y `main`: cualquiera del equipo puede desplegar y operar la base; la IA solo lo hace cuando su persona se lo pide, con las reglas de [AGENTS.md](../AGENTS.md) («Producción»).

## 7. Si algo falla


| Síntoma | Solución |
| --- | --- |
| «la migración 9 cambió después de aplicarse» | Tu base se migró con la versión vieja en Windows: `git pull` y vuelve a correr `migrar` |
| `demo` dijo «creado» antes de migrar y ahora «ya existía», pero la cuenta no entra | Después de migrar, en tu base **local**: `DELETE FROM padron.persona p WHERE p.nombres = 'DEMO' AND NOT EXISTS (SELECT 1 FROM seguridad.usuario u WHERE u.persona_id = p.persona_id);` y corre `demo` otra vez |
| Error al entrar o `valor desconocido de Rol` | Código y base de distinta versión: `git pull`, `migrar` y reiniciar la API |
| «Los datos de acceso no coinciden» con `ges@` o `mor@` | Falta crear las cuentas: comando `demo` del paso 1 |
| «Los datos de acceso no coinciden» aunque la contraseña sea la correcta | Cinco intentos fallidos bloquean la cuenta 15 minutos, y mientras tanto el ingreso responde lo mismo que con datos incorrectos; espera 15 minutos |
| Al firmar, autorizar, cambiar un rol o cancelar un recibo te manda a «Verificación de seguridad» | Esas operaciones piden confirmar el segundo factor si pasaron más de 30 minutos; da el código y repite la operación |
| No llega el código o el enlace | Sin llaves de Resend en tu `.env` no sale correo |
