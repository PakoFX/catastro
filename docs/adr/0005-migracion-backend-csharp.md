# ADR-0005 · Migración del backend de Rust a C# (.NET 10)

**Estado:** aceptada · 22 nov 2026

**Resultado:** completada. La v0.4.0 (23 nov 2026) puso la API en C# en producción con las 98 operaciones del contrato. Después se borró el código de Rust del repo, `datagen` incluido (portado a `backend/src/Catastro.Datagen`, que genera exactamente los mismos datos con la misma semilla). El Rust queda en la etiqueta `v0.3.1`, y su imagen en GHCR (`8f2d6c3`) sirve de plan de regreso.

## Contexto

El backend en Rust (Axum 0.8, SQLx 0.8) funciona y está en producción, pero al equipo le cuesta mantenerlo: el sistema de préstamos, el código asíncrono y los tiempos de compilación frenan a quien no domina el lenguaje. El front, la base de datos y el contrato OpenAPI no tienen ese problema. La base hace buena parte del trabajo (RLS, triggers de bitácora encadenada, vistas, PostGIS), así que la lógica que hay que reescribir es acotada: unas 24 mil líneas entre `crates/core` y `crates/api`.

## Decisión

- **El backend se reescribe en C# con .NET 10 (LTS)**, en `backend/`, con la misma arquitectura: `Catastro.Core` (dominio sin IO, value objects, puertos) y `Catastro.Api` (ASP.NET Core Minimal APIs, rutas, servicios, repos, worker). Rebanadas verticales por módulo, como en Rust.
- **Acceso a datos con Npgsql + Dapper y SQL plano**: las consultas de `sqlx::query!` se copian casi tal cual. No se usa Entity Framework: el modelo vive en las migraciones SQL y RLS necesita controlar cada transacción.
- **La base no cambia.** Mismas migraciones (`db/migrations`), mismos roles (`catastro_app` sin ser dueño), misma tabla `_sqlx_migrations`: el migrador de C# es compatible con el de sqlx (checksum SHA-384 del archivo con LF).
- **El contrato no cambia.** `docs/api/openapi.json` de Rust es la referencia: mismas rutas, mismos esquemas en snake_case, mismos errores `problem+json`, misma cookie de sesión. Una prueba verifica que C# no publique rutas que el contrato no tenga.
- **Lo que debe quedar idéntico byte a byte**: el JSON canónico de las firmas Ed25519 (si cambia, los QR ya emitidos dejan de verificarse), el cifrado AES-GCM de los secretos TOTP (si cambia, el personal pierde su segundo factor), los hashes Argon2id (formato PHC, m=19456, t=2, p=1), la cookie `catastro_sesion` con el UUID de la sesión, el SHA-256 de los tokens de un solo uso (verificación y recuperación), `Dinero` como texto con dos decimales y el payload de la cola de trabajos (`{"tipo": …}`).
- **Migración por partes, sin apagar producción.** Se trabaja en `feature/migracion-csharp` y en ramas `feature/cs-<modulo>` que vuelven a ella por PR. Producción sigue en Rust hasta que C# cubra el contrato completo; después Caddy puede mandar prefijos de ruta a C# uno por uno, con los dos backends sobre la misma base. Los workers solo toman los tipos de trabajo que saben ejecutar, así que pueden convivir.

## Consecuencias

- Durante la migración hay dos backends que mantener. Un cambio de reglas en Rust a mitad de la migración se repite en C#.
- Se pierde la verificación de SQL en compilación que daba `sqlx::query!`: la cubren las pruebas de integración contra PostGIS real, que pasan a ser obligatorias por módulo.
- `TreatWarningsAsErrors` y los analizadores de .NET hacen el papel de `clippy -D warnings`; `dotnet format --verify-no-changes`, el de `cargo fmt --check`.
- El despliegue (ADR-0004) cambia cuando C# reemplace a Rust: otra imagen de la API (`mcr.microsoft.com/dotnet/aspnet:10.0`) y `catastro-api migrar` del binario de C#. Caddy, la web y la base no cambian.
- Los PDFs con Typst se rehacen (Typst como proceso externo o QuestPDF): los documentos nuevos se firman con el PDF nuevo, así que eso no rompe las firmas viejas.
