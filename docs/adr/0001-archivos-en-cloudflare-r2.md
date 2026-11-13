# ADR-0001 · Archivos en Cloudflare R2

**Estado:** aceptada · 12 nov 2026

## Contexto

La ERS (§3.1, §9.1) proponía almacenamiento compatible con S3 con MinIO en desarrollo. MinIO dejó de publicar imágenes comunitarias de Docker, y el equipo ya usa Cloudflare.

## Decisión

Expedientes y PDFs emitidos viven en **Cloudflare R2**, en todos los ambientes, a través de su API compatible con S3 (`https://<cuenta>.r2.cloudflarestorage.com`).

- Un bucket por ambiente: `catastro-local`, `catastro-staging`, `catastro-produccion`; cada token de API solo tiene permiso sobre su bucket.
- La API usa un cliente S3 detrás del trait `Almacenamiento` (`integraciones/almacenamiento`), con dos implementaciones: R2 y un falso en memoria para las pruebas automáticas (sin red).
- Subidas y descargas con URL firmadas de vida corta; la base guarda la llave del objeto (`storage_key`) y su SHA-256, nunca el archivo.
- No hay contenedor de almacenamiento en `docker-compose.yml`.

## Consecuencias

- Desarrollo local necesita credenciales de R2 en `.env` para probar subidas reales; las pruebas no.
- Sin costo de salida de datos (egress) en R2.
- `make borrar` no toca el bucket: los objetos se limpian desde el panel de Cloudflare o con la API.
