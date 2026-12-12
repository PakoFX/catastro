---
name: catastro-flujo
description: Flujo de trabajo del Catastro de punta a punta - cómo tomar una fase o un requisito, ramas, orden de implementación (BD → core → API → OpenAPI → web), pruebas, documentación, commits y PR. Úsala al arrancar cualquier tarea ("haz la fase N", "implementa RF-XXX-NN"), antes de commitear o abrir un PR, o cuando alguien del equipo pregunte cómo se trabaja aquí.
---

# Flujo de trabajo

Repo: https://github.com/PakoFX/catastro · Git Flow (`docs/adr/0003-git-flow.md`): integración en `develop`, versiones en `main` · 7 personas.

> **`main` es producción** (https://pakofx.online se despliega solo con cada commit en `main`). Una IA nunca hace push, merge ni PR hacia `main`, ni toca la VPS, la base de producción o el despliegue. Releases y hotfixes: solo Pako, o una IA a la que él se lo pida explícitamente en esa conversación. Lista completa en `AGENTS.md` → «Producción: lo que una IA NUNCA hace».

## 1. Tomar el trabajo

- Se trabaja **en local** (cómo levantarlo: `AGENTS.md` → «Levantar en local») y lo terminado sube en una rama con PR y, con el CI en verde, **lo fusiona quien lo hizo** (no se espera a Pako).
- La unidad es una **fase de `PLAN.md`** o un **requisito de la ERS** (`RF-PAG-03`). Una a la vez.
- Lee el requisito en `docs/requerimientos/ERS.md` (criterio de aceptación, roles, estados) y la pantalla en `docs/prototipo/` si tiene UI.
- Carga la skill del área: `catastro-backend`, `catastro-frontend`, `catastro-docs`.
- Si algo de la ERS es ambiguo o choca con el código, **busca primero** en los ADR, el registro de cambios y lo que ya hicieron los demás, y sigue ese patrón. Si aun así no está claro, decide lo más simple coherente con lo existente y explícalo en el PR (o en la ERS o un ADR). No le preguntes a Pako lo que puedes resolver y comprobar tú (ver `AGENTS.md` → «Autonomía»).

## 2. Rama (Git Flow)

```
git switch develop && git pull
git switch -c feature/RF-PAG-03-spei     # bugfix/<tema> para errores en develop
```

Ramas cortas (1–3 días). Una rama = un requisito o una fase. Docs, chore y pruebas también van en `feature/…`.

| Rama | Sale de | PR hacia | Cómo se fusiona |
| --- | --- | --- | --- |
| `feature/*`, `bugfix/*` | `develop` | `develop` | «Rebase and merge» (`gh pr merge --rebase`) |
| `release/X.Y.Z` | `develop` | `main` | merge commit + etiqueta `vX.Y.Z` + back-merge a `develop` · **solo Pako** |
| `hotfix/X.Y.Z` | `main` | `main` | merge commit + etiqueta `vX.Y.Z` + back-merge a `develop` · **solo Pako** |

- Nunca push directo a `main` ni a `develop`: las dos están protegidas (PR y los dos checks de CI, también para admins; sin force push ni borrado).
- A `develop`, cada quien fusiona su propio PR con «Rebase and merge» cuando el CI está en verde (desde el 6 dic 2026); no hace falta esperar a Pako. Una IA solo fusiona si su persona se lo pide. A `main` solo fusiona Pako.
- Nunca `git push --force` ni `--force-with-lease`, ni reescribir commits ya subidos. Si hay que corregir algo después de subir, va en un commit nuevo.
- No se borran ramas ajenas; cada quien borra la suya al fusionar.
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
cd backend && dotnet format --verify-no-changes && dotnet build && dotnet test
cd apps/web && bun run typecheck && bun run build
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
- [ ] Entrada nueva en `docs/registro-cambios.md` (fecha, qué, por qué, commit `pendiente`, cómo revertirlo)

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

Cuerpo: qué requisito cubre, cómo se probó (comandos y resultado), capturas si hay UI, y la casilla de definición de terminado. Cuando los dos checks de CI están en verde, se fusiona con «Rebase and merge» (`gh pr merge --rebase --delete-branch`): lo hace la persona, o su IA si ella se lo pidió. Si el CI falla, se corrige con commits nuevos en la misma rama. Ya fusionado, se borra la rama local:

```
git switch develop && git pull && git branch -d feature/RF-PAG-03-spei
git fetch --prune                        # limpia las remotas ya borradas
```

## 6b. Liberar una versión (solo Pako)

Esto despliega a producción. Una IA solo lo hace si Pako se lo pide explícitamente en esa conversación; si no, se detiene y le pasa estos pasos.

```
git switch develop && git pull && git switch -c release/0.6.0
# versión en Catastro.Api.csproj, Catastro.Datagen.csproj, package.json, openapi.json y cliente (make openapi);
# notas en docs/versiones/v0.6.0.md y entrada en docs/registro-cambios.md
gh pr create --base main --title "release: 0.6.0"            # CI en verde; merge commit, sin squash
gh pr merge --merge                                           # aquí arranca el despliegue
git fetch && git tag -a v0.6.0 -m "v0.6.0" origin/main && git push origin v0.6.0
# back-merge desde una rama TEMPORAL, nunca con --head main (el repo borra la rama de origen al fusionar)
git push origin origin/main:refs/heads/chore/back-merge-v0.6.0
gh pr create --base develop --head chore/back-merge-v0.6.0 --title "chore: back-merge de v0.6.0 a develop"
```

Después: revisar que «Desplegar» terminó en verde y que https://pakofx.online/api/v1/openapi.json diga la versión nueva. Para regresar: Actions → «Desplegar» → *Run workflow* con el SHA de la versión anterior.

Hotfix igual, pero sale de `main` (`hotfix/0.6.1`).

## 7. Cerrar una fase

Todas las casillas de la fase marcadas, su "Listo cuando" verificado con el comando o prueba que lo demuestra, y un commit `chore(plan): cierra fase N` en `develop`; después se abre `release/X.Y.0` (§6b). No se arranca la siguiente fase con pruebas en rojo.
