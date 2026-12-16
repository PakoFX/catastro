# Si algo falla: qué significa y qué hacer

Antes de decirle a su persona «no se puede», la IA busca el síntoma aquí. Casi todo lo que le sale al equipo ya pasó y tiene solución.

## El flujo correcto, en corto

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

## Subir cambios (git y GitHub)

| Síntoma o mensaje | Por qué pasa | Qué hacer |
| --- | --- | --- |
| «No me deja hacer push a `develop`», `protected branch hook declined`, `GH006: Protected branch update failed`, `Changes must be made through a pull request` | **No es un problema de permisos.** `develop` y `main` están protegidas: nadie sube directo, ni Pako. Todo entra por rama + PR + CI en verde. | Llevar los commits a una rama y abrir PR: `git switch -c feature/<RF>-<tema>` (la rama nueva se lleva los commits), `git push -u origin HEAD`, `gh pr create --base develop --fill`. Después, con la rama ya subida, dejar el `develop` local igual al remoto: `git branch -f develop origin/develop`. |
| `git pull` en `develop` dice que las ramas divergieron | Hiciste commits en tu `develop` local. | Igual que la fila de arriba: pasa los commits a una rama y alinea `develop` con `git branch -f develop origin/develop` (desde la rama nueva). |
| El botón de fusionar está gris: «Required statuses must pass» o checks en amarillo | El CI sigue corriendo. | Esperar: `gh pr checks <número> --watch`. |
| CI en rojo | Algo no compila, no tiene formato o falla una prueba. | Abrir el log (enlace en `gh pr checks`), reproducir en local (`make check`, `make test`), corregir con un commit nuevo en la misma rama y `git push`. Nunca se borran ni se saltan pruebas. |
| «This branch has conflicts that must be resolved» | Alguien fusionó antes y tocó lo mismo. | No hagas `git merge origin/develop` en tu rama: deja commits de merge y «Rebase and merge» ya no funciona. Rama nueva desde `origin/develop`, `git cherry-pick <commit>...` de tus commits, resolver ahí, probar, PR nuevo y cerrar el viejo con un comentario que diga cuál lo reemplaza. |
| «This branch cannot be rebased due to conflicts» o «Rebase and merge» no disponible | La rama tiene merge commits que GitHub no sabe rebasar. | Rama nueva desde `origin/develop`, pasarle tus commits con `git cherry-pick <commit>...`, PR nuevo y cerrar el viejo con un comentario que diga cuál lo reemplaza. |
| `! [rejected] ... (fetch first)` o `non-fast-forward` al subir tu rama | El remoto tiene commits que tú no (otra PC, otra persona en tu rama). | `git pull` y otra vez `git push`. **Nunca** `--force` ni `--force-with-lease`. |
| `Permission to PakoFX/catastro.git denied`, error 403, o el repo da 404 | La cuenta no es colaboradora, no aceptó la invitación, o git usa otra cuenta. | `gh auth status` para ver qué cuenta usa; aceptar la invitación en https://github.com/PakoFX/catastro/invitations. Si no hay invitación, esa sí se le pide a Pako. |
| `Authentication failed` o pide contraseña en cada push | GitHub ya no acepta la contraseña de la cuenta. | `gh auth login` (HTTPS) y luego `gh auth setup-git`. |
| `Please tell me who you are` o `Author identity unknown` | Git no tiene nombre ni correo. | `git config --global user.name "Nombre Apellido"` y `git config --global user.email "<correo de su cuenta de GitHub>"`. Nunca la identidad de una IA. |
| Los commits salen con `Co-Authored-By` de una IA | La herramienta lo agrega sola. | Si no se ha subido: `git commit --amend` (último commit) y quitar la línea. Si ya se subió, el CI marca el PR en rojo («Sin IA como autora»): rama nueva desde `develop`, `git cherry-pick` de los commits, `git commit --amend` para quitar la línea, PR nuevo y cerrar el viejo (nunca force push). Claude Code ya viene configurado en el repo (`.claude/settings.json`); en otras IAs, quitar la línea antes de cada commit. |
| La rama desapareció después de fusionar | Normal: se borra al fusionar. | `git switch develop && git pull && git fetch --prune && git branch -d <rama>`. |
| `apps/web/src/routeTree.gen.ts` sale modificado sin que lo tocaras | Vite lo regenera solo. | `git checkout -- apps/web/src/routeTree.gen.ts` antes del commit. Solo se sube si agregaste, quitaste o moviste rutas. |
| Archivos sin seguimiento que no son tuyos (`.drawio`, `.tanstack/tmp`, capturas) | Son locales. | No se suben. `git add` solo de tus archivos, nunca `git add -A` o `git add .` a ciegas. |
| `warning: LF will be replaced by CRLF` | Windows. | Normal. `.sh` y `.sql` van siempre con LF (`.gitattributes`); no se cambia. |
| `.claude/skills`, `.agent` o `GEMINI.md` aparecen como archivos de texto con una ruta adentro | Windows clonó los enlaces simbólicos como texto. | `git config --global core.symlinks true`, activar el Modo de desarrollador de Windows y volver a clonar. |

## Levantar, migrar y probar en local

| Síntoma o mensaje | Por qué pasa | Qué hacer |
| --- | --- | --- |
| `couldn't find env file` | Falta `.env` en la raíz (o se guardó como `.env.txt`). | Copiar `.env.example` a `.env` y llenar `TOTP_LLAVE` y `SESION_SECRETO` con `openssl rand -hex 32`. Las llaves de sandbox reales las tiene el equipo: pídeselas a cualquiera por privado. Nunca se inventan ni se suben. |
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
| Al firmar, autorizar, cambiar un rol o cancelar un recibo, la web manda a «Verificación de seguridad» (403 `segundo-factor-reciente`) | Esas operaciones piden un segundo factor de los últimos 30 minutos (RF-CTA-08). | Dar el código TOTP (o un código de recuperación) y repetir la operación. En pruebas, la sesión de `Escenario.Sesion` ya trae `mfa_en = now()`. |
| Al validar una identidad sale «RENAPO no reconoce esa CURP» (409) y no aparece el botón «Validar» | El worker consultó la CURP y RENAPO dijo que no existe o está dada de baja (RF-CTA-05). Sin `DIDIT_API_KEY` responde el doble: solo las CURP de prueba de `Infra/Renapo.cs` (`NEXI…`, `BAJA…`) dan eso. | «Pedir corrección» para que la persona revise su CURP. En pruebas, usa una CURP de `Escenario.CurpUnica()`. |
| El mapa sale vacío | Sin sesión, sin cartografía o Martin apagado. | Iniciar sesión con un rol que vea predios (el ciudadano solo ve los suyos; Gestor y Director, todos), `make datos` si la base no tiene cartografía y `make mapa` para Martin. |
| Procesos que se cierran solos o la PC muy lenta | Poca memoria (Docker + API + Vite + navegador). | Cerrar programas y pestañas; levantar solo lo que se usa. |

Si después de esto algo sigue sin salir, la IA lo intenta resolver con lo que hay en el repo (código, ADR, `git log`, PR anteriores). Si no sale, su persona le pregunta al equipo con el error exacto y lo que ya se intentó. Los permisos del repositorio en GitHub (invitaciones, protección de ramas) solo los puede cambiar Pako, que es el administrador.
