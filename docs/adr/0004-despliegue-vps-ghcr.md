# ADR-0004 · Despliegue en una VPS con imágenes de GHCR

**Estado:** aceptada · 15 nov 2026

## Contexto

El prototipo se publica en una sola VPS. Compilar la API en Rust (release) en la VPS pide más memoria y minutos de los que tiene una máquina chica, y deja el despliegue dependiendo de que la VPS tenga Rust y Bun. La cookie de sesión es `Secure; SameSite=Strict`, así que hace falta HTTPS y un solo origen para la web y la API.

## Decisión

- **GitHub Actions compila, la VPS solo corre.** Al fusionar a `main` (release o hotfix), `.github/workflows/desplegar.yml` (las pruebas ya pasaron en el PR a `main`) compila las imágenes `catastro-api` y `catastro-web`, las sube a GHCR con etiqueta = SHA del commit, y un **runner self-hosted instalado en la VPS** hace checkout de ese SHA y corre `make desplegar AMBIENTE=produccion` con esas imágenes. Compilar sigue en los runners de GitHub; la VPS solo baja y corre.
- **Los secretos viven solo en la VPS**, en una carpeta fija (`~/catastro`: `.env.produccion` y `secrets/firma.key`) que el job enlaza dentro del workspace en cada despliegue. GitHub no guarda ningún secreto de producción.
- **Caddy** sirve la web compilada y es proxy de `/api` y `/martin` en el mismo dominio, con HTTPS automático. Afuera solo se publican 80 y 443; la base, Martin y la API viven en la red de Docker.
- **Regreso a una versión anterior:** volver a correr el workflow con la etiqueta (SHA) vieja; la imagen sigue en GHCR.
- **Datos:** producción no lleva padrón sintético. `make sembrar` (a mano, una vez) crea un usuario por rol con `DEMO_CONTRASENA` y la llave de firma.

## Consecuencias

- `make desplegar` funciona igual a mano en la VPS: sin `IMAGEN_API` compila localmente (y en producción corre `make check` antes).
- Las migraciones solo avanzan: regresar a una imagen vieja no deshace el esquema. Una migración que rompa la versión anterior obliga a corregir hacia adelante.
- Sin SSH ni deploy key: el runner usa el `GITHUB_TOKEN` del job para el checkout y para bajar de GHCR (la sesión se cierra al terminar).
- El runner self-hosted ejecuta código del repo con acceso a Docker (equivale a root en la VPS). Solo lo usa el job de despliegue, que corre en `main` y en el environment `produccion`; CI y PRs corren en runners de GitHub. El repo debe seguir privado.
- Respaldos de la base: pendientes (no están automatizados).
- El despliegue no repite las pruebas: `main` debe estar protegida para exigir CI en verde en el PR. Las dependencias de Rust van en su propia capa (cargo-chef), cacheada en GitHub Actions: un cambio de código recompila en ~2 min.
