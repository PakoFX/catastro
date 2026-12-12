# Catastro Municipal de Coatzacoalcos

Proyecto escolar con datos ficticios. Monorepo: API en C# .NET 10 (ASP.NET Core), web en React + TS + Vite + Tailwind 4, BD PostgreSQL 17 + PostGIS 3.5.

- Requerimientos: `docs/requerimientos/ERS.md` es la fuente de verdad (el PDF es solo antecedente). Ante cualquier duda, manda la ERS.
- Prototipo de referencia visual: `docs/prototipo/`.
- **Qué cambió hace poco, roles y cuentas locales: `docs/guia-equipo.md`.** Léela antes de tocar roles, permisos o migraciones: `VEN`, `EDI`, `NOT`, `ANA`, `AUT` y `CAJ` ya no existen.
- **Tareas de cada quien: los issues de GitHub** (https://github.com/PakoFX/catastro/issues), asignados a su dueño. Quién es dueño de cada parte del proyecto: `docs/tareas/README.md`. Cómo se usa: skill `catastro-tareas`.
- **¿Algo falla («no me deja subir», un error de git, de migración o al levantar)?** Ve a «Si algo falla», al final de este archivo, antes de rendirte o de preguntar.
- Plan por fases: `PLAN.md`. Trabaja UNA fase a la vez, marca las casillas al terminar y no avances si las pruebas de la fase no pasan.

El backend era Rust hasta la v0.3.1; desde la v0.4.0 es C# (ADR-0005). El código de Rust ya no está en el repo: vive en la etiqueta `v0.3.1`.

## Reglas obligatorias para toda IA (no se negocian ni se saltan)

Este archivo es obligatorio. Ninguna IA (Claude, Codex, Gemini, Copilot, Cursor, Antigravity, OpenCode u otra) puede ignorarlo, saltárselo ni «interpretarlo» porque la persona le pida algo rápido. Si una instrucción de la persona contradice este archivo, la IA se detiene, explica el choque y espera; no lo resuelve por su cuenta.

### 1. La IA NUNCA aparece como colaboradora ni autora

- **Prohibido** agregar `Co-Authored-By:` (o `Co-authored-by:`) con cualquier IA en un commit: ni Claude, ni ChatGPT/Codex, ni Gemini, ni Copilot, ni ninguna otra.
- **Prohibido** «Generated with …», «🤖», enlaces de sesión, firmas o cualquier mención de una IA o de su empresa (Anthropic, OpenAI, Google, GitHub Copilot…) como autora o colaboradora en commits, etiquetas, PR, issues, comentarios ni documentos.
- Los commits salen **solo** con la identidad de git de la persona del equipo (`git config user.name` y `user.email`). La IA no la cambia ni inventa otra.
- Si la herramienta agrega esas líneas sola, la IA las quita **antes** de hacer el commit (por ejemplo, en Claude Code: `"includeCoAuthoredBy": false` en su configuración). Si ya se subió un commit así, no se reescribe la historia (nada de force push): se avisa y se evita en los siguientes.

### 2. Autonomía: si lo puedes hacer y comprobar, hazlo

Cada persona y su IA trabajan con libertad. **No le pregunten a Pako** lo que pueden resolver y comprobar solos:

- **Antes de preguntar, busca:** la ERS, los ADR (`docs/adr/`), `docs/registro-cambios.md`, las skills y, sobre todo, **lo que ya hicieron los demás en el código**. Si ahí hay un patrón (cómo se hace un endpoint, una migración, una pantalla, una prueba), síguelo y avanza.
- **Si la duda no está resuelta,** decide lo más simple que sea coherente con lo que ya existe, hazlo, y explica la decisión en el PR (o en un ADR si es de arquitectura). No se queda parado esperando respuesta.
- **Comprueba tú:** levanta el sistema en local, corre las pruebas (`make test`, `make check`, e2e) y revisa en el navegador. Si todo pasa y el CI sale en verde, el trabajo está listo; no necesita el visto bueno de nadie para entrar a `develop`.
- **Pregunta a su persona** (no a Pako) cuando haya que elegir algo que solo ella sabe: qué quiere, cómo debe verse, qué prioridad tiene.
- **Solo se va con Pako** lo que nadie más puede hacer: producción y `main`, el `.env` y las llaves, permisos del repositorio en GitHub, o cambiar algo que otra persona ya construyó en su módulo de forma que se lo rompa (ahí, primero se habla con esa persona).

Los límites de abajo (producción, secretos, force push, coautoría) siguen igual: la libertad es para trabajar, no para saltárselos.

### 3. Antes de empezar a trabajar: actualizarse desde `develop`

`develop` es la versión al día de todo el equipo: de ahí baja todo el mundo. Al empezar cada sesión, **antes de tocar un archivo**, la IA:

1. Revisa que no haya cambios sin guardar (`git status`). Si los hay, pregunta qué hacer con ellos; no los borra ni los descarta.
2. Baja lo nuevo: `git fetch origin` y luego `git switch develop && git pull`.
3. Si va a seguir en una rama propia, la pone al día con `develop` (`git switch <rama> && git merge develop`) y resuelve los conflictos antes de seguir.
4. Aplica lo que haya cambiado: `make migrar` (o `dotnet run --project backend/src/Catastro.Api -- migrar`) si hay migraciones nuevas, y `bun install` en `apps/web` si cambió `package.json`.
5. Lee `docs/registro-cambios.md` (las entradas nuevas) para saber qué cambió desde la última vez.
6. Revisa los issues abiertos de tu persona (`gh issue list --assignee @me`) y los de todos (`--label equipo`), y dile qué tiene abierto y qué le asignaron otros (skill `catastro-tareas`). Al terminar una tarea, el PR lleva `Closes #N`. Si encuentras una falla o algo que falta en el módulo de otra persona, no lo arregles tú: créale el issue asignado a su dueño (tabla en `docs/tareas/README.md`).

Si la IA no puede actualizar (sin red, conflictos que no entiende, cambios sin guardar), **se detiene y lo dice**; no trabaja sobre una copia vieja.

## Producción: lo que una IA NUNCA hace

`main` ES producción: cada commit que llega a `main` se despliega solo en https://pakofx.online (ADR-0004), con usuarios y datos reales del equipo. Ninguna IA, en ningún caso:

- Hace push, merge ni abre PR hacia `main`. Los releases (`release/X.Y.Z` → `main`) y hotfixes los hace **solo Pako** (dueño del repo) o una IA a la que él se lo pida explícitamente en esa misma conversación. "Termina la tarea" o "súbelo" no es permiso para tocar `main`.
- Lanza el workflow «Desplegar», ni corre `make desplegar`, `make sembrar` o cualquier `make … AMBIENTE=produccion|staging` (en local y test, `make migrar`, `make borrar`, etc. sí se usan).
- Entra a la VPS (SSH, Tailscale), lee o edita `.env.produccion`, ni consulta o escribe la base de producción.
- Hace `git push --force` (ni `--force-with-lease`), reescribe historia ya subida, ni borra ramas que no creó en esa sesión.
- Sube secretos: `.env*`, `*.key`, `*.pem`, llaves de Openpay, R2 o Resend. Si un secreto aparece en un diff, se detiene y avisa.

**Excepción: la IA de Pako.** Estas reglas son para las IAs del resto del equipo. Cuando Pako, dueño del repo, se lo pide de forma explícita a su IA en esa misma conversación, esa IA sí puede:
- desplegar y correr `make … AMBIENTE=produccion|staging`;
- entrar a la VPS y consultar o escribir la base de producción;
- borrar ramas ya fusionadas o revisadas.

Antes de escribir en la base de producción, saca un respaldo.

Aun así, nadie hace force push ni sube secretos.

Si una tarea parece necesitar algo de esta lista, la IA se detiene y se lo dice a la persona, con el comando exacto para que Pako lo corra o lo autorice.

## Cómo se trabaja: local → rama → PR → CI en verde → lo fusiona quien lo hizo

La idea principal: todo se desarrolla y se prueba **en local**; lo terminado se sube en una rama con PR y, cuando los dos checks del CI están en verde, **lo fusiona quien lo hizo**. No se espera a Pako.

1. `git switch develop && git pull`, y una rama nueva: `feature/<RF>-<tema>` o `bugfix/<tema>`.
2. Se levanta el sistema en local (abajo) y se programa y prueba ahí.
3. Commits en esa rama (pruebas en verde), `git push -u origin HEAD` y `gh pr create --base develop`.
4. Con los dos checks en verde, se fusiona con «Rebase and merge» (`gh pr merge --rebase --delete-branch`). La IA lo hace si su persona se lo pidió; si no, se lo deja listo y le avisa. Si el CI falla, se corrige con commits nuevos en la misma rama.

### Levantar en local

Requisitos: Docker Desktop (abierto), .NET 10 SDK, `bun`, Git. El `.env` con las llaves de sandbox **lo pasa Pako por privado**: la IA nunca inventa llaves ni sube el `.env`. Sin él, solo copia `.env.example` a `.env` y llena `TOTP_LLAVE` y `SESION_SECRETO` con `openssl rand -hex 32` (pagos, correo y archivos quedan sin servicio real). Para probar o hacer una demo así: `ARCHIVOS=disco` en el `.env` conserva documentos y PDF al reiniciar la API, y `make pagar FOLIO=CAT-…` confirma el SPEI o la tienda que pidió el ciudadano.

Con `make` (Linux, macOS o **Git Bash** en Windows; `make` usa bash y no funciona en `cmd`):

```
make llave     # solo la primera vez: llave de firma de desarrollo
make all       # PostGIS, migraciones, usuarios demo, datos (la 1.ª vez tarda minutos), Martin, API :8080 y web :5173
```

En `cmd` de Windows (sin `make`), desde la raíz del repo. Primera vez:

```bat
docker compose -p catastro-local --env-file .env up -d --wait
dotnet run --project backend\src\Catastro.Api -- migrar
set PERMITIR_DEMO=1
dotnet run --project backend\src\Catastro.Api -- demo
dotnet run --project backend\src\Catastro.Api -- llave
for /f "tokens=1,* delims==" %a in ('findstr /b "DATABASE_URL_MIGRACIONES=" .env') do set "%a=%b"
set PERMITIR_DATOS=1
dotnet run --project backend\src\Catastro.Datagen
```

Cada día (dos ventanas): en una `docker compose -p catastro-local --env-file .env up -d --wait`, luego `docker compose -p catastro-local --env-file .env --profile mapa up -d martin` y `dotnet run --project backend\src\Catastro.Api`; en otra `cd apps\web && bun install && bun dev`. Tras un `git pull`, correr también `dotnet run --project backend\src\Catastro.Api -- migrar`.

Web en http://localhost:5173, Swagger en http://localhost:8080/api/v1/docs. Usuarios demo con contraseña `demo-catastro-2026`: `ciu@`, `mor@`, `ges@`, `dir@` y `adm@` `@demo.catastro.example` (lista completa en el README).

Errores comunes: «couldn't find env file» = falta `.env` en la raíz (o se guardó como `.env.txt`); «A compatible .NET SDK was not found» = falta el SDK 10.0.3xx o superior; enlaces simbólicos rotos en Windows = `git config --global core.symlinks true` y Modo de desarrollador antes de clonar.

## Skills del proyecto (léelas antes de tocar su área)

Viven en `.agents/skills/<nombre>/SKILL.md` (estándar abierto Agent Skills: Codex, Antigravity y compañía). Para las demás herramientas hay enlaces simbólicos a la misma carpeta: `.claude/skills` (Claude Code) y `.agent` (Antigravity antiguo). Estas instrucciones viven en `AGENTS.md`; `CLAUDE.md` lo importa y `GEMINI.md` es un enlace. Se edita solo el original. En Windows: `git config core.symlinks true` antes de clonar.

- `catastro-flujo`: cómo se trabaja de punta a punta (ramas, orden, pruebas, commits, PR). Empieza aquí.
- `catastro-backend`: todo bajo `backend/` y `db/migrations/`.
- `catastro-frontend`: todo bajo `apps/web/` (Tailwind sin clases propias, composición, Context solo entre hermanos, Zod en toda frontera).
- `catastro-diseno`: guía visual y patrones reutilizables para pantallas, responsive, movimiento y selección de trámites.
- `catastro-tareas`: las tareas en issues de GitHub y quién es dueño de cada parte (`docs/tareas/README.md`): verlas al empezar, cerrarlas con el PR y crearle el issue al dueño cuando encuentres una falla.
- `catastro-docs`: `docs/`, documentos LaTeX con la plantilla institucional, ADRs, diagramas (diagram-design, nunca Mermaid) y OpenAPI/Swagger.

## Estructura (ERS §11.1)

```
apps/web/              SPA React + TS (shadcn/ui + tema de src/styles/theme.css)
backend/src/Catastro.Api/      ASP.NET Core: rutas, servicios, repos (Npgsql + Dapper), worker, PDF
backend/src/Catastro.Core/     reglas puras (clave, CURP/RFC, valuación, vigencias, firmas). Sin IO
backend/src/Catastro.Datagen/  cartografía de INEGI y datos sintéticos
backend/tests/                 xUnit: unitarias e integración contra PostGIS
db/migrations/         `catastro-api migrar`. Una migración aplicada no se edita; lo nuevo va en la siguiente
tests/k6/              escenarios de carga
tests/fixtures/        respuestas grabadas de sandboxes
docker-compose.yml     postgis, martin (+ api en staging/produccion); archivos en R2, correo con Resend
docs/                  ERS, plantillas LaTeX, ADRs, diagramas, OpenAPI, prototipo, identidad
```

## Comandos (todo por `make`; `make` sin nada muestra la ayuda)

```
make all                                   # local completo: PostGIS, datos, Martin, API (:8080) y web (:5173)
make dev                                   # local: PostGIS en Docker, migra y corre la API (:8080, Swagger en /api/v1/docs)
make test                                  # pruebas sobre una base desechable en :5433 (se borra al final)
make check                                 # lo que corre CI sin base: formato, compilación, unitarias y web
make openapi                               # regenera el cliente de la web desde docs/api/openapi.json
make up|down|reiniciar|logs|ps|borrar AMBIENTE=local|test|staging|produccion
make desplegar AMBIENTE=staging            # imagen release + migraciones + API en Docker
make estres PERFIL=humo|carga|estres|pico|resistencia AMBIENTE=staging
cd apps/web && bun dev                    # :5173, proxy /api -> :8080
```

## Reglas que no se negocian

- API REST bajo `/api/v1`; errores `application/problem+json` (RFC 9457) con extensión `campos`.
- RLS: transacción por request con `set_config('app.usuario_id')` y `set_config('app.rol')` antes de cualquier consulta.
- `docs/api/openapi.json` es el contrato: una prueba exige que cada operación de la API coincida con él, y el cliente TS y los esquemas Zod se generan de él con orval. Los tipos TS no se escriben a mano.
- Todo UUID es v7 (`uuidv7()` en la BD, `Guid.CreateVersion7()` en C#).
- Todo dato que cruza una frontera en la web se valida con Zod.
- Openpay SOLO sandbox; nunca se guardan datos de tarjeta.
- Secretos solo en `.env` (en `.gitignore`); plantilla en `.env.example`.
- Cada trámite corre completo en UNA transacción; nada externo (Openpay, S3, correo) con la transacción abierta: outbox en `auditoria.cola_trabajo`.
- Value objects en `Catastro.Core` (`Dinero`, CURP, RFC, clave catastral…); nunca `double` para dinero.
- Auditoría: `auditoria.bitacora` (triggers) + `auditoria.registro_solicitud` (middleware con patrón observer).
- Logotipo: el del H. Ayuntamiento de Coatzacoalcos. Documentos con "PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL".

## Git

Repo: https://github.com/PakoFX/catastro.
Registro de cambios: [`docs/registro-cambios.md`](docs/registro-cambios.md) (fecha, qué cambió, por qué, commit y cómo revertirlo); cada cambio que llega a `develop` agrega su entrada.
Git Flow (ADR-0003): el trabajo diario sale de `develop` y vuelve a `develop` por PR, en ramas `feature/RF-PAG-03-spei` o `bugfix/<tema>`. Desde el 6 dic 2026, **cada quien fusiona su propio PR** a `develop` con **«Rebase and merge»** en cuanto los dos checks del CI están en verde, sin esperar a Pako (una IA solo lo fusiona si su persona se lo pide en esa conversación): cada commit llega por separado, así que **cada commit debe compilar y pasar las pruebas por sí solo** (si uno rompe algo, se corrige reescribiendo la rama local antes de subirla, nunca con force push después). `develop` y `main` están protegidas: **no se puede subir directo**, todo entra por PR desde una rama y solo con los dos checks de CI en verde (también para administradores); sin force push ni borrado. `main` además solo la fusiona Pako. Cada cambio agrega su entrada en `docs/registro-cambios.md` dentro del mismo PR (crear, comentar o cerrar issues no lo necesita). `main` solo recibe `release/X.Y.Z` y `hotfix/X.Y.Z` (ver «Producción» arriba). La rama se borra al fusionarse. Conventional Commits con descripción en español (`feat(pagos): agrega cargo SPEI`). Pruebas en verde antes de cada commit.

## Si algo falla: qué significa y qué hacer

Antes de decirle a su persona «no se puede» o de ir con Pako, la IA busca el síntoma aquí. Casi todo lo que le sale al equipo ya pasó y tiene solución.

### El flujo correcto, en corto

```bash
git switch develop && git pull                 # 1. al día
git switch -c feature/<RF>-<tema>              # 2. rama propia (o bugfix/<tema>)
# ... programar, probar en local (make check, make test, e2e) ...
git add <tus archivos> && git commit -m "feat(<área>): <qué hace>"
git push -u origin HEAD                        # 3. subir la RAMA, nunca develop
gh pr create --base develop --fill             # 4. PR hacia develop
gh pr checks --watch                           # 5. esperar el CI (3 a 7 min)
gh pr merge --rebase --delete-branch           # 6. con los dos checks en verde
git switch develop && git pull                 # 7. de vuelta al día
```

### Subir cambios (git y GitHub)

| Síntoma o mensaje | Por qué pasa | Qué hacer |
| --- | --- | --- |
| «No me deja hacer push a `develop`», `protected branch hook declined`, `GH006: Protected branch update failed`, `Changes must be made through a pull request` | **No es un problema de permisos.** `develop` y `main` están protegidas: nadie sube directo, ni Pako. Todo entra por rama + PR + CI en verde. | Llevar los commits a una rama y abrir PR: `git switch -c feature/<RF>-<tema>` (la rama nueva se lleva los commits), `git push -u origin HEAD`, `gh pr create --base develop --fill`. Después, con la rama ya subida, dejar el `develop` local igual al remoto: `git branch -f develop origin/develop`. |
| `git pull` en `develop` dice que las ramas divergieron | Hiciste commits en tu `develop` local. | Igual que la fila de arriba: pasa los commits a una rama y alinea `develop` con `git branch -f develop origin/develop` (desde la rama nueva). |
| El botón de fusionar está gris: «Required statuses must pass» o checks en amarillo | El CI sigue corriendo. | Esperar: `gh pr checks <número> --watch`. |
| CI en rojo | Algo no compila, no tiene formato o falla una prueba. | Abrir el log (enlace en `gh pr checks`), reproducir en local (`make check`, `make test`), corregir con un commit nuevo en la misma rama y `git push`. Nunca se borran ni se saltan pruebas. |
| «This branch has conflicts that must be resolved» | Alguien fusionó antes y tocó lo mismo. | En tu rama: `git fetch origin && git merge origin/develop`, resolver, probar y `git push` (sin force). En `docs/registro-cambios.md` se quedan las dos entradas, la más nueva arriba. |
| «This branch cannot be rebased due to conflicts» o «Rebase and merge» no disponible | La rama tiene merge commits que GitHub no sabe rebasar. | Rama nueva desde `origin/develop`, pasarle tus commits con `git cherry-pick <commit>...`, PR nuevo y cerrar el viejo con un comentario que diga cuál lo reemplaza. |
| `! [rejected] ... (fetch first)` o `non-fast-forward` al subir tu rama | El remoto tiene commits que tú no (otra PC, otra persona en tu rama). | `git pull` y otra vez `git push`. **Nunca** `--force` ni `--force-with-lease`. |
| `Permission to PakoFX/catastro.git denied`, error 403, o el repo da 404 | La cuenta no es colaboradora, no aceptó la invitación, o git usa otra cuenta. | `gh auth status` para ver qué cuenta usa; aceptar la invitación en https://github.com/PakoFX/catastro/invitations. Si no hay invitación, esa sí se le pide a Pako. |
| `Authentication failed` o pide contraseña en cada push | GitHub ya no acepta la contraseña de la cuenta. | `gh auth login` (HTTPS) y luego `gh auth setup-git`. |
| `Please tell me who you are` o `Author identity unknown` | Git no tiene nombre ni correo. | `git config --global user.name "Nombre Apellido"` y `git config --global user.email "<correo de su cuenta de GitHub>"`. Nunca la identidad de una IA. |
| Los commits salen con `Co-Authored-By` de una IA | La herramienta lo agrega sola. | Si no se ha subido: `git commit --amend` (último commit) y quitar la línea. Si ya se subió: no se reescribe; se evita en los siguientes. En Claude Code: `~/.claude/settings.json` con `"includeCoAuthoredBy": false` o `"attribution": {"commit": "", "pr": ""}`. En otras IAs, quitar la línea antes de cada commit. |
| La rama desapareció después de fusionar | Normal: se borra al fusionar. | `git switch develop && git pull && git fetch --prune && git branch -d <rama>`. |
| `apps/web/src/routeTree.gen.ts` sale modificado sin que lo tocaras | Vite lo regenera solo. | `git checkout -- apps/web/src/routeTree.gen.ts` antes del commit. Solo se sube si agregaste, quitaste o moviste rutas. |
| Archivos sin seguimiento que no son tuyos (`.drawio`, `.tanstack/tmp`, capturas) | Son locales. | No se suben. `git add` solo de tus archivos, nunca `git add -A` o `git add .` a ciegas. |
| `warning: LF will be replaced by CRLF` | Windows. | Normal. `.sh` y `.sql` van siempre con LF (`.gitattributes`); no se cambia. |
| `.claude/skills`, `.agent` o `GEMINI.md` aparecen como archivos de texto con una ruta adentro | Windows clonó los enlaces simbólicos como texto. | `git config --global core.symlinks true`, activar el Modo de desarrollador de Windows y volver a clonar. |

### Levantar, migrar y probar en local

| Síntoma o mensaje | Por qué pasa | Qué hacer |
| --- | --- | --- |
| `couldn't find env file` | Falta `.env` en la raíz (o se guardó como `.env.txt`). | Copiar `.env.example` a `.env` y llenar `TOTP_LLAVE` y `SESION_SECRETO` con `openssl rand -hex 32`. Las llaves de sandbox reales las pasa Pako por privado; nunca se inventan ni se suben. |
| `failed to connect to the docker API`, `dockerDesktopLinuxEngine`, `The system cannot find the file specified` | Docker Desktop está cerrado. | Abrir Docker Desktop, esperar a que diga «running» y repetir. |
| `port is already allocated` o `address already in use` en el 5432 | Otro PostgreSQL (por ejemplo, el de Windows) ocupa el puerto. | En tu `.env` local cambiar `POSTGRES_PUERTO` (por ejemplo, a `5434`) y el puerto de las URLs de base que lo usan; luego `make up`. |
| `make: command not found` o `make` no funciona en `cmd` | `make` necesita bash. | Usar Git Bash, o los comandos de `cmd` de «Levantar en local». |
| `bun: command not found` | Falta bun. | Instalarlo desde https://bun.sh y `cd apps/web && bun install`. |
| `A compatible .NET SDK was not found` | Falta el SDK 10.0.3xx o superior. | Instalar el .NET 10 SDK. |
| `MSB3026`/`MSB3027`, `The process cannot access the file ... because it is being used by another process` al compilar o en `make migrar` | La API sigue corriendo y tiene los DLL abiertos. | Detener la API (Ctrl+C en su ventana o cerrar el proceso `Catastro.Api`), migrar o compilar, y volver a levantarla. |
| `la migración N cambió después de aplicarse` | Se editó una migración ya aplicada (prohibido). | No se editan migraciones aplicadas: lo nuevo va en la siguiente. Si el cambio vino de `develop`, avisar a quien la cambió. En local se puede reconstruir la base con `make borrar` y `make all` (borra tus datos locales). |
| `la migración N quedó a medias` | Falló a la mitad. | Ver el error con `make psql`. En local, `make borrar` y `make all`. |
| Llega una migración más vieja que las que ya tienes | Dos personas trabajaron en paralelo. | Normal: `make migrar` aplica las que falten. Las nuevas se crean con `make migracion NOMBRE=<qué_cambia>` (fecha y hora UTC en el nombre), nunca con el número siguiente a mano. |
| Falla la prueba `CadaOperacionCoincideConElContrato` | La API en C# y `docs/api/openapi.json` no coinciden. | Actualizar `docs/api/openapi.json` con la operación nueva o cambiada (ruta, `operationId`, respuestas, esquemas) y luego `make openapi` para regenerar el cliente. Los tipos TS nunca se escriben a mano. |
| CI: `dotnet format --verify-no-changes` falla | Formato. | `make fmt` y commit. |
| Playwright no arranca o `port 5174 is already in use` | Las e2e levantan su propio Vite en el 5174. | Cerrar lo que use el 5174 o dejar uno corriendo ahí (`reuseExistingServer`). |
| No entra con las cuentas demo | No se crearon o se usa otra contraseña. | `make demo`; la contraseña es `demo-catastro-2026` salvo que tu `.env` defina `DEMO_CONTRASENA`. |
| «Los datos de acceso no coinciden» con la contraseña correcta | Cinco intentos fallidos bloquean la cuenta 15 minutos; mientras tanto el ingreso responde lo mismo que con datos incorrectos (RF-CTA-10). | Esperar 15 minutos. |
| Al firmar, autorizar, cambiar un rol o cancelar un recibo, la web manda a «Verificación de seguridad» (403 `segundo-factor-reciente`) | Esas operaciones piden un segundo factor de los últimos 30 minutos (RF-CTA-08). | Dar el código TOTP (o la e.firma) y repetir la operación. En pruebas, la sesión de `Escenario.Sesion` ya trae `mfa_en = now()`. |
| Al validar una identidad sale «RENAPO no reconoce esa CURP» (409) y no aparece el botón «Validar» | El worker consultó la CURP y RENAPO dijo que no existe o está dada de baja (RF-CTA-05). Sin `DIDIT_API_KEY` responde el doble: solo las CURP de prueba de `Infra/Renapo.cs` (`NEXI…`, `BAJA…`) dan eso. | «Pedir corrección» para que la persona revise su CURP. En pruebas, usa una CURP de `Escenario.CurpUnica()`. |
| El mapa sale vacío | Sin sesión, sin cartografía o Martin apagado. | Iniciar sesión con un rol que vea predios (el ciudadano solo ve los suyos; Gestor y Director, todos), `make datos` si la base no tiene cartografía y `make mapa` para Martin. |
| Procesos que se cierran solos o la PC muy lenta | Poca memoria (Docker + API + Vite + navegador). | Cerrar programas y pestañas; levantar solo lo que se usa. |

Si después de esto algo sigue sin salir, la IA lo intenta resolver con lo que hay en el repo (código, ADR, registro de cambios). Solo si es de producción, de secretos o de permisos del repositorio se le pasa a Pako, con el error exacto y lo que ya se intentó.
