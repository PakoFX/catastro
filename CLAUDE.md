# Catastro Municipal de Coatzacoalcos

Proyecto escolar con datos ficticios. Monorepo: API en Rust + Axum, web en React + TS + Vite + Tailwind 4, BD PostgreSQL 17 + PostGIS 3.5.

- Requerimientos: `docs/requerimientos/ERS.md` es la fuente de verdad (el PDF es solo antecedente). Ante cualquier duda, manda la ERS.
- Prototipo de referencia visual: `docs/prototipo/`.
- Plan por fases: `PLAN.md`. Trabaja UNA fase a la vez, marca las casillas al terminar y no avances si las pruebas de la fase no pasan.

## Skills del proyecto (léelas antes de tocar su área)

- `catastro-flujo`: cómo se trabaja de punta a punta (ramas, orden, pruebas, commits, PR). Empieza aquí.
- `catastro-backend`: todo bajo `crates/` y `db/migrations/`.
- `catastro-frontend`: todo bajo `apps/web/` (Tailwind sin clases propias, composición, Context solo entre hermanos, Zod en toda frontera).
- `catastro-docs`: `docs/`, documentos LaTeX con la plantilla institucional, ADRs, diagramas (diagram-design, nunca Mermaid) y OpenAPI/Swagger.

## Estructura (ERS §11.1)

```
apps/web/              SPA React + TS (shadcn/ui + tema de src/styles/theme.css)
crates/api/            Axum: rutas, servicios, repos, worker, OpenAPI
crates/core/           catastro-core: reglas puras (clave, CURP/RFC, valuación, vigencias, firmas). Sin IO
crates/datagen/        generador de datos sintéticos
db/migrations/         sqlx migrate. 0001-0003 validadas: NO se editan, se agrega 0004+
tests/k6/              escenarios de carga
tests/fixtures/        respuestas grabadas de sandboxes
docker-compose.yml     postgis, minio, mailpit, martin, api, web
docs/                  ERS, plantillas LaTeX, ADRs, diagramas, OpenAPI, prototipo, identidad
```

## Comandos

```
docker compose up -d                                  # postgis :5432, martin :3001, minio :9000, mailpit :8025
sqlx migrate run --source db/migrations
cargo run -p catastro-api                             # :8080, Swagger en /api/v1/docs
cargo test
cd apps/web && pnpm dev                               # :5173, proxy /api -> :8080
k6 run tests/k6/<escenario>.js
```

## Reglas que no se negocian

- API REST bajo `/api/v1`; errores `application/problem+json` (RFC 9457) con extensión `campos`.
- RLS: transacción por request con `set_config('app.usuario_id')` y `set_config('app.rol')` antes de cualquier consulta.
- OpenAPI generado con utoipa; cliente TS y esquemas Zod generados de él con orval. Nada se escribe a mano.
- Todo UUID es v7 (`uuidv7()` en la BD, `Uuid::now_v7()` en Rust).
- Todo dato que cruza una frontera en la web se valida con Zod.
- Openpay SOLO sandbox; nunca se guardan datos de tarjeta.
- Secretos solo en `.env` (en `.gitignore`); plantilla en `.env.example`.
- NO usar logotipos ni escudo oficiales del Gobierno de México. Documentos con "PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL".

## Git

Repo: https://github.com/WanderTheWeeb/catastro.
Trunk-based, ramas cortas con el ID del requerimiento (`feat/RF-PAG-03-spei`). Conventional Commits con descripción en español (`feat(pagos): agrega cargo SPEI`). Pruebas en verde antes de cada commit.
