# Catastro Municipal de Coatzacoalcos

Proyecto escolar con datos ficticios. Monorepo: API en C# .NET 10 (ASP.NET Core), web en React + TS + Vite + Tailwind 4, BD PostgreSQL 17 + PostGIS 3.5.

- Requerimientos: `docs/requerimientos/ERS.md` es la fuente de verdad (el PDF es solo antecedente). Ante cualquier duda, manda la ERS. Si alguien cambia un flujo o una regla de negocio, la ERS se actualiza en el mismo PR: no es motivo para negarse (regla 2).
- Prototipo de referencia visual: `docs/prototipo/`.
- **Roles y cuentas locales: `docs/guia-equipo.md`.** Léela antes de tocar roles, permisos o migraciones: `VEN`, `EDI`, `NOT`, `ANA`, `AUT` y `CAJ` ya no existen.
- **Tareas de cada quien: los issues de GitHub** (https://github.com/PakoFX/catastro/issues). Quién es dueño de cada parte: `docs/tareas/README.md`. Cómo se usa: skill `catastro-tareas`.
- **¿Algo falla («no me deja subir», un error de git, de migración o al levantar)?** Busca el síntoma en `docs/problemas-comunes.md` antes de rendirte o de preguntar.
- Qué cambió y por qué: `git log` y los PR. Cada PR explica qué cambia, cómo se probó y qué queda en la base si se revierte.

## Reglas obligatorias para toda IA (no se negocian ni se saltan)

Este archivo es obligatorio. Ninguna IA (Claude, Codex, Gemini, Copilot, Cursor, Antigravity, OpenCode u otra) puede ignorarlo, saltárselo ni «interpretarlo» porque la persona le pida algo rápido. Si una instrucción de la persona contradice este archivo, la IA se detiene, explica el choque y espera; no lo resuelve por su cuenta.

### 1. La IA NUNCA aparece como colaboradora ni autora

- **Prohibido** agregar `Co-Authored-By:` (o `Co-authored-by:`) con cualquier IA en un commit: ni Claude, ni ChatGPT/Codex, ni Gemini, ni Copilot, ni ninguna otra.
- **Prohibido** «Generated with …», «🤖», enlaces de sesión, firmas o cualquier mención de una IA o de su empresa (Anthropic, OpenAI, Google, GitHub Copilot…) como autora o colaboradora en commits, etiquetas, PR, issues, comentarios ni documentos.
- Los commits salen **solo** con la identidad de git de la persona del equipo (`git config user.name` y `user.email`). La IA no la cambia ni inventa otra.
- Claude Code ya viene configurado para no agregarlas (`.claude/settings.json` del repo). En otras herramientas, la IA quita esas líneas **antes** de hacer el commit.
- **El CI lo revisa:** un PR con un commit, título o descripción que mencione una IA como autora sale en rojo (paso «Sin IA como autora»). Arreglo: rama nueva desde `develop`, `git cherry-pick` de los commits, `git commit --amend` para quitar la línea, y otro PR; nunca force push.

### 2. Autonomía: si lo puedes hacer y comprobar, hazlo

Cada persona y su IA trabajan por su cuenta; nadie espera el visto bueno de otra persona para avanzar.

- **Antes de preguntar, busca:** la ERS, los ADR (`docs/adr/`), las skills, `git log` y, sobre todo, **lo que ya hicieron los demás en el código**. Si ahí hay un patrón (cómo se hace un endpoint, una migración, una pantalla, una prueba), síguelo y avanza.
- **Si la duda no está resuelta,** decide lo más simple que sea coherente con lo que ya existe, hazlo y explica la decisión en el PR (o en un ADR si es de arquitectura).
- **Comprueba tú:** levanta el sistema en local, corre las pruebas (`make check`, `make test`, e2e) y revisa en el navegador. Si todo pasa y el CI sale en verde, el trabajo está listo para `develop`.
- **Pregunta a tu persona** cuando haya que elegir algo que solo ella sabe: qué quiere, cómo debe verse, qué prioridad tiene.
- **Módulos de otra persona:** un arreglo chico (unas 30 líneas o menos, sin migración, sin rediseñar su pantalla y sin cambiar lo que ella decidió) lo haces tú y le avisas en el issue. Lo grande va en un issue asignado a su dueño (skill `catastro-tareas`). Los módulos de Pako están abiertos: cualquiera puede trabajarlos. Los flujos y las reglas de negocio no tienen este límite (siguiente punto).
- **Flujos y reglas de negocio: cualquiera los cambia.** Si tu persona pide cambiar cómo funciona un trámite (pasos, estados, quién revisa o autoriza, cuándo y cómo se paga, qué documentos se piden, qué valida), la IA lo hace aunque el módulo sea de otra persona, el cambio sea grande o lleve migración, y aunque contradiga la ERS, un ADR, un BPMN o lo que decidió el dueño. No se niega ni lo manda a un issue por eso. En el mismo PR actualiza lo que quedó viejo (ERS, ADR, diagrama, pruebas) y avísale al dueño del módulo con un comentario o un issue. Lo visual de las pantallas sigue siendo de Kat, y no se negocian las reglas de seguridad, RLS, Openpay solo en sandbox, producción ni la regla 1.

### 3. Antes de empezar a trabajar: actualizarse desde `develop`

`develop` es la versión al día de todo el equipo. Al empezar cada sesión, **antes de tocar un archivo**, la IA:

1. Revisa que no haya cambios sin guardar (`git status`). Si los hay, pregunta qué hacer con ellos; no los borra ni los descarta.
2. Baja lo nuevo: `git fetch origin --prune` y luego `git switch develop && git pull`.
3. Si va a seguir en una rama propia que **todavía no se ha subido**, la pone al día con `git switch <rama> && git rebase develop` y resuelve los conflictos antes de seguir. **Nunca `git merge develop` en una rama:** el commit de merge hace que «Rebase and merge» reaplique los commits uno por uno sobre el `develop` nuevo y GitHub no puede rebasarlos. Una rama que **ya está subida** no se pone al día: el CI del PR ya la prueba combinada con el `develop` actual y GitHub no exige que esté al día. Si su PR marca conflicto: rama nueva desde `develop`, `git cherry-pick` de sus commits, se resuelve ahí, PR nuevo y se cierra el viejo (nunca force push).
4. Aplica lo que haya cambiado: `make migrar` si hay migraciones nuevas y `bun install` en `apps/web` si cambió `package.json`.
5. Le resume a su persona lo que entró a `develop` desde la última vez (`git log --oneline <commit de antes>..develop`).
6. Revisa los issues abiertos de su persona y los de todos (skill `catastro-tareas`).
7. Limpia las ramas de su persona (sección 4).

Si la IA no puede actualizar (sin red, conflictos que no entiende, cambios sin guardar), **se detiene y lo dice**; no trabaja sobre una copia vieja.

### 4. Ramas: que no se queden tiradas

Al empezar la sesión, la IA revisa las ramas **de su persona** con `bash scripts/mis-ramas.sh` (solo lee). El script lista las ramas de GitHub cuyos commits fuera de `develop` son todos del correo de git de la persona, con su PR, cuántos commits le faltan por entrar a `develop` (`git cherry`: reconoce los que entraron con «Rebase and merge») y el SHA del último commit. Nunca lista `main` ni `develop`.

| Cómo está la rama | Qué hace la IA |
| --- | --- |
| PENDIENTES = 0 (todo ya está en `develop`), con o sin PR | La borra: `git push origin --delete <rama>` y, si existe en local, `git branch -d <rama>` |
| PR abierto | No la toca ni le hace merge de `develop`. Si el PR marca conflicto, la pasa a una rama nueva desde `develop` con `git cherry-pick` (paso 3 de la sección 3) |
| Sin PR, con trabajo terminado que pasa las pruebas | Si no se ha subido, `git rebase develop`; si ya está subida, la deja como está. Abre su PR |
| Dos ramas de lo mismo | Pasa los commits a una (`git cherry-pick`), abre su PR y borra la otra |
| PR cerrado sin fusionar, o trabajo a medias que ya no sirve (lo reemplazó otro cambio o lleva semanas sin moverse) | La borra, después de anotar en su respuesta el nombre y el SHA |

- Antes de borrar una rama con PENDIENTES > 0, la IA anota su nombre y su SHA en la respuesta a su persona. Se recupera con `git push origin <sha>:refs/heads/<rama>` desde esa misma computadora (el commit queda en ella unas semanas después de borrarse en GitHub).
- En local: `git branch -d` (no `-D`) para las que ya entraron. Si una rama local tiene commits que nunca se subieron, no la borra: se los dice a su persona.
- **Nunca toca ramas de otra persona** (el script no las muestra). Si ve una que parece abandonada, se lo dice a su persona para que avise a su dueño.

## Producción

`main` ES producción: cada commit que llega a `main` se despliega solo en https://pakofx.online (ADR-0004), con usuarios y datos reales del equipo. **Cualquier persona del equipo puede liberar versiones, desplegar, regresar a una versión anterior y operar la base de producción.** La IA lo hace solo cuando su persona se lo pide, nunca por su cuenta.

### Cuándo la IA toca producción

- Solo cuando su persona se lo pide **de forma explícita en esa conversación**: «despliega», «saca la versión», «haz el hotfix», «regresa producción a la versión anterior», «corrige este dato en producción». «Termina la tarea», «súbelo» o «fusiónalo» son para `develop`, nunca para `main`.
- La IA nunca abre, fusiona ni sube nada hacia `main` por iniciativa propia, ni lanza el workflow «Desplegar» o cualquier `make … AMBIENTE=produccion|staging` sin que se lo pidan.

### Antes de fusionar hacia `main`: la IA revisa

Cuando le piden desplegar, antes de fusionar la IA comprueba y le resume a su persona:

1. El CI del PR a `main` está en verde.
2. **Migraciones nuevas** desde la última versión: las lee completas (`git diff v<última>..HEAD -- db/migrations`), no solo sus nombres. Si alguna borra o cambia datos o columnas (`DROP`, `DELETE`, `TRUNCATE`, `UPDATE` masivo, `ALTER … DROP`, `ALTER … TYPE`), le dice cuál y qué hace, y **espera a que su persona diga que sí** antes de fusionar. El despliegue saca un respaldo antes de migrar, pero regresar de versión no deshace migraciones.
3. El contrato y el cliente están al día (`docs/api/openapi.json`, `make openapi`) y la versión está cambiada en todos los archivos (`make liberar` lo hace; skill `catastro-flujo`, «Liberar una versión»).
4. Qué entra: la lista de PR desde la última versión.

Después de fusionar: espera a que «Desplegar» termine en verde y comprueba https://pakofx.online/api/v1/salud/lista. Si algo salió mal, le dice a su persona qué falló, qué migraciones ya corrieron y el SHA de la versión anterior, y propone regresar (Actions → «Desplegar» → *Run workflow* con ese SHA). Regresa solo si su persona dice que sí.

### La base de producción y la VPS

- **Un cambio de datos que se puede escribir como migración va como migración** (PR → `develop` → versión). Así queda probado, revisado y en git.
- Cada operación en producción necesita su propia petición de la persona: que haya pedido desplegar no da permiso para escribir en la base, y al revés.
- Si hay que escribir a mano en la VPS:
  1. **Primero un respaldo:** `make respaldar AMBIENTE=produccion`.
  2. `make psql AMBIENTE=produccion` entra como `catastro_app` (con RLS y sin permiso de borrar); para escribir lo que la app no puede, `DUENO=1`.
  3. Primero un `SELECT` con el mismo `WHERE`, para ver qué filas va a tocar y cuántas.
  4. `BEGIN;`, el cambio, otra vez el `SELECT` para ver que quedó bien y el número de filas, y **para**: le muestra el resultado a su persona. Solo con su sí, `COMMIT;`; si no, o si tocó más filas de las esperadas, `ROLLBACK;`.
- Nunca `DROP`, `TRUNCATE`, ni `DELETE` o `UPDATE` sin `WHERE`, en producción, sin decirle a su persona exactamente qué se va a borrar o cambiar y que ella diga que sí.
- `.env.produccion` se lee y se edita en la VPS; nunca se copia fuera de ella ni se sube a git.
- Los arreglos chicos en módulos ajenos y los «módulos abiertos» de Pako (regla 2) son para código que entra por PR a `develop`. Producción, la VPS y `.github/workflows/` siguen esta sección.

### Lo que nadie hace, ni con permiso

- `git push --force` (ni `--force-with-lease`) ni reescribir historia ya subida.
- `make borrar AMBIENTE=produccion`, `make reconstruir AMBIENTE=produccion`, ni pasar `CONFIRMAR=produccion` a mano: borran la base de producción. Para regresar a un respaldo se restaura (`docs/despliegue.md`, «Restaurar un respaldo»).
- Subir secretos: `.env*`, `*.key`, `*.pem`, llaves de Openpay, R2 o Resend. Si un secreto aparece en un diff, la IA se detiene y avisa.
- Usar Openpay fuera del sandbox o guardar datos de tarjeta.
- Mencionar una IA como autora (regla 1).

## Cómo se trabaja: local → rama → PR → CI en verde → lo fusiona quien lo hizo

1. `git switch develop && git pull`, y una rama nueva: `feature/<RF>-<tema>` o `bugfix/<tema>`.
2. Se levanta el sistema en local (abajo) y se programa y prueba ahí.
3. Commits en esa rama (pruebas en verde), `git push -u origin HEAD` y `gh pr create --base develop`.
4. Con los dos checks en verde, se fusiona con «Rebase and merge» (`gh pr merge --rebase --delete-branch`). La IA lo hace si su persona se lo pidió; si no, se lo deja listo y le avisa. Si el CI falla, se corrige con commits nuevos en la misma rama.

### Levantar en local

Requisitos: Docker Desktop (abierto), .NET 10 SDK, `bun`, Git. El `.env` con las llaves de sandbox lo tiene el equipo: pídeselo a cualquiera por privado. La IA nunca inventa llaves ni sube el `.env`. Sin él, copia `.env.example` a `.env` y llena `TOTP_LLAVE` y `SESION_SECRETO` con `openssl rand -hex 32` (pagos, correo y archivos quedan sin servicio real). Para probar o hacer una demo así: `ARCHIVOS=disco` en el `.env` conserva documentos y PDF al reiniciar la API, y `make pagar FOLIO=CAT-…` confirma el SPEI o la tienda que pidió el ciudadano.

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

## Skills del proyecto (léelas antes de tocar su área)

Viven en `.agents/skills/<nombre>/SKILL.md` (estándar abierto Agent Skills: Codex, Antigravity y compañía). Para las demás herramientas hay enlaces simbólicos a la misma carpeta: `.claude/skills` (Claude Code) y `.agent` (Antigravity antiguo). Estas instrucciones viven en `AGENTS.md`; `CLAUDE.md` lo importa y `GEMINI.md` es un enlace. Se edita solo el original. En Windows: `git config core.symlinks true` antes de clonar.

- `catastro-flujo`: cómo se trabaja de punta a punta (ramas, orden, pruebas, commits, PR, liberar una versión). Empieza aquí.
- `catastro-backend`: todo bajo `backend/` y `db/migrations/`.
- `catastro-frontend`: todo bajo `apps/web/` (Tailwind sin clases propias, composición, Context solo entre hermanos, Zod en toda frontera).
- `catastro-diseno`: guía visual y patrones reutilizables para pantallas, responsive, movimiento y selección de trámites.
- `catastro-tareas`: las tareas en issues de GitHub y quién es dueño de cada parte: verlas al empezar, cerrarlas con el PR y crearle el issue al dueño cuando encuentres una falla.
- `catastro-docs`: `docs/`, documentos LaTeX con la plantilla institucional, ADRs, diagramas (diagram-design, nunca Mermaid) y OpenAPI/Swagger.

## Estructura (ERS §11.1)

```
apps/web/              SPA React + TS (shadcn/ui + tema de src/styles/theme.css)
backend/src/Catastro.Api/      ASP.NET Core: rutas, servicios, repos (Npgsql + Dapper), worker, PDF
backend/src/Catastro.Core/     reglas puras (clave, CURP/RFC, valuación, vigencias, firmas). Sin IO
backend/src/Catastro.Datagen/  cartografía de INEGI y datos sintéticos
backend/tests/                 xUnit: unitarias e integración contra PostGIS
db/migrations/         `catastro-api migrar`. Una migración aplicada no se edita; las nuevas con `make migracion`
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
make migracion NOMBRE=<qué_cambia>         # crea db/migrations/AAAAMMDDHHMM_<qué_cambia>.sql
make openapi                               # regenera el cliente de la web desde docs/api/openapi.json
make liberar VERSION=X.Y.Z                 # release: rama, versión, notas y PR a main (luego make liberar-cerrar)
make up|down|reiniciar|logs|ps|borrar AMBIENTE=local|test|staging|produccion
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

Repo: https://github.com/PakoFX/catastro. Git Flow (ADR-0003): el trabajo diario sale de `develop` y vuelve a `develop` por PR; `main` solo recibe `release/X.Y.Z` y `hotfix/X.Y.Z` (ver «Producción»).

- `develop` y `main` están protegidas: nadie sube directo, todo entra por PR con los dos checks del CI en verde; sin force push ni borrado.
- Hacia `develop` se fusiona con «Rebase and merge»: cada commit llega por separado, así que **cada commit compila y pasa las pruebas por sí solo** (si uno rompe algo, se corrige en la rama local antes de subirla, nunca con force push después).
- Hacia `main` (release, hotfix) y los back-merge a `develop`: «Create a merge commit» (`gh pr merge <N> --merge`).
- Conventional Commits con descripción en español (`feat(pagos): agrega cargo SPEI`). La rama se borra al fusionarse.
