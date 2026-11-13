---
name: catastro-flujo
description: Flujo de trabajo del Catastro de punta a punta - cómo tomar una fase o un requisito, ramas, orden de implementación (BD → core → API → OpenAPI → web), pruebas, documentación, commits y PR. Úsala al arrancar cualquier tarea ("haz la fase N", "implementa RF-XXX-NN"), antes de commitear o abrir un PR, o cuando alguien del equipo pregunte cómo se trabaja aquí.
---

# Flujo de trabajo

Repo: https://github.com/WanderTheWeeb/catastro · rama principal `main` · 7 personas.

## 1. Tomar el trabajo

- La unidad es una **fase de `PLAN.md`** o un **requisito de la ERS** (`RF-PAG-03`). Una a la vez.
- Lee el requisito en `docs/requerimientos/ERS.md` (criterio de aceptación, roles, estados) y la pantalla en `docs/prototipo/` si tiene UI.
- Carga la skill del área: `catastro-backend`, `catastro-frontend`, `catastro-docs`.
- Si algo de la ERS es ambiguo o choca con el código, **pregunta antes de inventar**; la respuesta se anota en la ERS o en un ADR.

## 2. Rama

```
git switch main && git pull
git switch -c feat/RF-PAG-03-spei        # fix/…, docs/…, chore/…, test/…
```

Ramas cortas (1–3 días). Una rama = un requisito o una fase.

## 3. Orden de implementación (de abajo hacia arriba)

1. **Migración** `db/migrations/000N_*.sql` si cambia el modelo (nunca editar 0001–0003). UUID v7, RLS y GRANT para `catastro_app`.
2. **`catastro-core`**: reglas puras con sus pruebas unitarias.
3. **API**: `repo.rs` → `servicio.rs` → `rutas.rs` con `#[utoipa::path]` y `RequierePermiso`.
4. **Pruebas de la API**: integración contra PostGIS real + una prueba de autorización por cada rol que usa el endpoint. Nombradas con el RF.
5. **Contrato**: `cargo run -p catastro-api -- openapi > docs/api/openapi.json` y `pnpm api:generar` (orval → hooks + Zod).
6. **Web**: componentes por composición, formularios con Zod, sin brincos. Vitest y Playwright.
7. **Docs**: diagrama (diagram-design) si cambió un flujo o estado, ADR si hubo decisión, casillas de `PLAN.md`.

## 4. Antes de commitear (todo en verde)

```
cargo fmt --check && cargo clippy --all-targets -- -D warnings && cargo test
cd apps/web && pnpm lint && pnpm typecheck && pnpm test && pnpm build
```

Definición de terminado (ERS §11.6):
- [ ] Pruebas unitarias + prueba de autorización por cada rol que usa el RF
- [ ] Si toca una integración, la prueba de contrato contra el sandbox (o fixture grabado) pasa
- [ ] Si toca datos, las migraciones corren limpias desde cero
- [ ] El endpoint aparece en OpenAPI y el cliente TS/Zod se regeneró
- [ ] La bitácora registra el cambio cuando el RF lo exige
- [ ] Docs y diagramas al día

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
gh pr create --base main --title "feat(pagos): cargo por SPEI (RF-PAG-03)" --body-file -
```

Cuerpo: qué requisito cubre, cómo se probó (comandos y resultado), capturas si hay UI, y la casilla de definición de terminado. Al menos una revisión y CI en verde para hacer merge (squash). Se borra la rama al fusionar.

## 7. Cerrar una fase

Todas las casillas de la fase marcadas, su "Listo cuando" verificado con el comando o prueba que lo demuestra, y un commit `chore(plan): cierra fase N`. No se arranca la siguiente fase con pruebas en rojo.
