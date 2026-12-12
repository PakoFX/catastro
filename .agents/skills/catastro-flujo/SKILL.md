---
name: catastro-flujo
description: Flujo de trabajo del Catastro de punta a punta - cómo tomar una fase o un requisito, ramas, orden de implementación (BD → core → API → OpenAPI → web), pruebas, documentación, commits y PR. Úsala al arrancar cualquier tarea ("haz la fase N", "implementa RF-XXX-NN"), antes de commitear o abrir un PR, o cuando alguien del equipo pregunte cómo se trabaja aquí.
---

# Flujo de trabajo

Repo: https://github.com/PakoFX/catastro · Git Flow (`docs/adr/0003-git-flow.md`): integración en `develop`, versiones en `main` · 7 personas.

> **`main` es producción** (https://pakofx.online se despliega solo con cada commit en `main`). Cualquiera del equipo puede liberar una versión; la IA solo toca `main` cuando su persona le pide desplegar en esa conversación, y antes revisa lo que entra. Reglas completas: `AGENTS.md` → «Producción».

## 1. Tomar el trabajo

- Se trabaja **en local** (cómo levantarlo: `AGENTS.md` → «Levantar en local») y lo terminado sube en una rama con PR y, con el CI en verde, **lo fusiona quien lo hizo** (no se espera a nadie).
- La unidad es una **fase de `PLAN.md`** o un **requisito de la ERS** (`RF-PAG-03`). Una a la vez.
- Lee el requisito en `docs/requerimientos/ERS.md` (criterio de aceptación, roles, estados) y la pantalla en `docs/prototipo/` si tiene UI.
- Carga la skill del área: `catastro-backend`, `catastro-frontend`, `catastro-docs`.
- Si algo de la ERS es ambiguo o choca con el código, **busca primero** en los ADR, `git log` y lo que ya hicieron los demás, y sigue ese patrón. Si aun así no está claro, decide lo más simple coherente con lo existente y explícalo en el PR (o en la ERS o un ADR). No preguntes lo que puedes resolver y comprobar tú (ver `AGENTS.md` → «Autonomía»).

## 2. Rama (Git Flow)

```
git switch develop && git pull
git switch -c feature/RF-PAG-03-spei     # bugfix/<tema> para errores en develop
```

Ramas cortas (1–3 días). Una rama = un requisito o una fase. Docs, chore y pruebas también van en `feature/…`.

| Rama | Sale de | PR hacia | Cómo se fusiona |
| --- | --- | --- | --- |
| `feature/*`, `bugfix/*` | `develop` | `develop` | «Rebase and merge» (`gh pr merge --rebase`) |
| `release/X.Y.Z` | `develop` | `main` | merge commit + etiqueta `vX.Y.Z` + back-merge a `develop` · cualquiera, cuando su persona lo pide |
| `hotfix/X.Y.Z` | `main` | `main` | merge commit + etiqueta `vX.Y.Z` + back-merge a `develop` · cualquiera, cuando su persona lo pide |

- Nunca push directo a `main` ni a `develop`: las dos están protegidas (PR y los dos checks de CI, también para admins; sin force push ni borrado).
- A `develop`, cada quien fusiona su propio PR con «Rebase and merge» cuando el CI está en verde. Una IA solo fusiona si su persona se lo pide. A `main`, solo cuando su persona le pide desplegar (`AGENTS.md` → «Producción»).
- Nunca `git push --force` ni `--force-with-lease`, ni reescribir commits ya subidos. Si hay que corregir algo después de subir, va en un commit nuevo.
- No se borran ramas ajenas. Las propias se limpian al empezar cada sesión (`AGENTS.md`, regla 4).
- En `release/*` solo entran correcciones, número de versión y notas; nada nuevo.
- Cerrar una fase de `PLAN.md` = abrir `release/X.Y.0`. Un hotfix sube el parche.

## 3. Orden de implementación (de abajo hacia arriba)

1. **Migración** si cambia el modelo: `make migracion NOMBRE=<qué_cambia>` crea `db/migrations/AAAAMMDDHHMM_<qué_cambia>.sql` con la fecha y hora UTC. Una migración ya subida no se edita. UUID v7, RLS y GRANT para `catastro_app`.
2. **`Catastro.Core`**: reglas puras con sus pruebas unitarias.
3. **API**: repo (`Infra/Postgres/<Modulo>.cs`) → `Servicio.cs` → `<Modulo>Modulo.cs` con `.WithName(...)` y `s.Exigir(...)`.
4. **Pruebas de la API**: integración contra PostGIS real + una prueba de autorización por cada rol que usa el endpoint. Nombradas con el RF.
5. **Contrato**: el endpoint descrito en `docs/api/openapi.json` (la prueba de contrato lo exige) y `make openapi` (orval → hooks + Zod).
6. **Web**: componentes por composición, formularios con Zod, sin brincos. Vitest y Playwright.
7. **Docs**: diagrama (diagram-design) si cambió un flujo o estado, ADR si hubo decisión, casillas de `PLAN.md`.

## 4. Antes de commitear (todo en verde)

```
make check     # formato, compilación sin avisos, unitarias y web (lo mismo que el CI sin base)
make test      # integración contra PostGIS, si tocaste backend o migraciones
```

Con «Rebase and merge» **cada commit** llega solo a `develop`: cada uno debe compilar y pasar las pruebas por sí mismo. Si un commit intermedio rompe algo, se arregla *antes* de subir la rama (reordenar o juntar commits en local está bien; después de subirlos, no).

Las pruebas de integración (`make test`) necesitan Docker. Si no puedes correrlas, dilo en el PR: el CI las corre igual.

Definición de terminado (ERS §11.6):
- [ ] Pruebas unitarias + prueba de autorización por cada rol que usa el RF
- [ ] Si toca una integración, la prueba de contrato contra el sandbox (o fixture grabado) pasa
- [ ] Si toca datos, las migraciones corren limpias desde cero
- [ ] El endpoint aparece en OpenAPI y el cliente TS/Zod se regeneró
- [ ] La bitácora registra el cambio cuando el RF lo exige
- [ ] Docs y diagramas al día
- [ ] El PR dice qué cambia, cómo se probó y, si escribe en la base, qué queda al revertirlo

## 5. Commit

Conventional Commits, descripción en español, imperativo, con el RF en el cuerpo:

```
feat(pagos): agrega cargo por SPEI

Implementa RF-PAG-03. Orden de pago con vigencia de 72 h y conciliación por webhook.
```

Tipos: `feat`, `fix`, `docs`, `test`, `refactor`, `chore`, `ci`, `perf`. Alcance = módulo (`pagos`, `mapa`, `web`, `db`, `core`). Commits pequeños; nada de secretos (`.env`, `*.key`, `*.pem`).

## 6. Pull request

```
git push -u origin HEAD
gh pr create --base develop --title "feat(pagos): cargo por SPEI (RF-PAG-03)" --body-file -
```

Cuerpo (plantilla `.github/pull_request_template.md`): qué requisito cubre, cómo se probó (comandos y resultado), capturas si hay UI, qué queda en la base si se revierte y la casilla de definición de terminado. El PR es el registro del cambio: no hay otro archivo que llenar. Cuando los dos checks de CI están en verde, se fusiona con «Rebase and merge» (`gh pr merge --rebase --delete-branch`): lo hace la persona, o su IA si ella se lo pidió. Si el CI falla, se corrige con commits nuevos en la misma rama. Ya fusionado, se borra la rama local:

```
git switch develop && git pull && git branch -d feature/RF-PAG-03-spei
git fetch --prune                        # limpia las remotas ya borradas
```

## 6b. Liberar una versión

Esto despliega a producción. Lo hace cualquiera del equipo; una IA, solo si su persona se lo pide en esa conversación, y antes de fusionar hace la revisión de `AGENTS.md` → «Producción».

```
make liberar VERSION=1.2.0          # rama release/1.2.0 desde develop: versión en los 5 archivos, cliente regenerado,
                                    # notas en docs/versiones/v1.2.0.md (PR y migraciones que entran) y PR hacia main
gh pr checks <N> --watch            # CI en verde
# revisión de AGENTS.md → «Producción»: migraciones que entran, contrato, qué PR van
gh pr merge <N> --merge             # merge commit, sin squash ni rebase: aquí arranca el despliegue
make liberar-cerrar VERSION=1.2.0   # etiqueta v1.2.0, release en GitHub y PR de back-merge a develop
gh pr merge <back-merge> --merge    # con el CI en verde; también con merge commit
```

- Para ensayar sin subir nada: `SIN_SUBIR=1 scripts/liberar.sh preparar 1.2.0` (deja el commit en la rama local; bórrala después).
- Las notas que genera traen la lista de PR; si quieres, agrégale arriba un resumen de «Lo principal» antes de fusionar.
- Después: «Desplegar» en verde (`gh run list --workflow desplegar.yml -L 1`) y https://pakofx.online/api/v1/salud/lista responde. Para regresar: Actions → «Desplegar» → *Run workflow* con el SHA de la versión anterior.
- **Hotfix:** `git switch -c hotfix/1.2.1 origin/main`, el arreglo y el cambio de versión a mano (los mismos 5 archivos y `make openapi`), `git push -u origin HEAD`, `gh pr create --base main`, fusionar con `gh pr merge <N> --merge` y luego `make liberar-cerrar VERSION=1.2.1`.

## 7. Cerrar una fase

Todas las casillas de la fase marcadas, su "Listo cuando" verificado con el comando o prueba que lo demuestra, y un commit `chore(plan): cierra fase N` en `develop`; después se abre `release/X.Y.0` (§6b). No se arranca la siguiente fase con pruebas en rojo.
