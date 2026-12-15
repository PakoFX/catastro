# Despliegue en la VPS

Cómo funciona y por qué: `docs/adr/0004-despliegue-vps-ghcr.md`. Resumen: el CI corre en el PR hacia `main`; al fusionar, GitHub Actions compila las imágenes y las sube a GHCR; luego el runner self-hosted de la VPS baja esas imágenes y corre `make desplegar AMBIENTE=produccion`.

```
 push a main ──> imágenes a GHCR (etiqueta = SHA) ──> runner en la VPS: checkout SHA + make desplegar
   (runners de GitHub)                                              │
                                     Internet :80/:443 ──> Caddy (web) ──> /api ──> api ──> postgis
                                                                       └─> /martin ──> martin ─┘
```

## 1. Preparar la VPS (una vez)

Ubuntu/Debian con 2 GB de RAM o más.

```bash
# Docker + compose plugin (https://docs.docker.com/engine/install/)
curl -fsSL https://get.docker.com | sh
sudo apt-get install -y make git openssl curl

# Firewall: solo SSH y web
sudo ufw allow OpenSSH && sudo ufw allow 80,443/tcp && sudo ufw allow 443/udp && sudo ufw enable
```

> Docker publica puertos por encima de ufw. Por eso el compose de despliegue no publica PostGIS ni Martin y la API solo en `127.0.0.1`.

### Runner self-hosted

Repo → *Settings → Actions → Runners → New self-hosted runner* (Linux x64) y sigue los comandos que da GitHub, **como un usuario normal, no root**. Luego:

```bash
sudo usermod -aG docker "$USER"        # el runner necesita Docker
cd ~/actions-runner && sudo ./svc.sh install && sudo ./svc.sh start   # que arranque con la VPS
```

Si agregaste el usuario al grupo `docker` con el runner ya corriendo, reinícialo (`sudo ./svc.sh stop && sudo ./svc.sh start`).

El runner usa las etiquetas por omisión `self-hosted, Linux, X64`. Solo lo usa el job de despliegue; CI corre en los runners de GitHub. > **Riesgo aceptado:** el repo es público y el runner vive en la VPS, así que un workflow con `runs-on: self-hosted` corre en ella y puede leer `.env.produccion`. Para gente de fuera está cerrado: el repo pide aprobación manual a cualquier colaborador externo antes de correr sus workflows (*Settings → Actions → Fork pull request workflows*). Dentro del equipo se acepta (decisión de Pako, 11 dic 2026): revisa cualquier cambio a `.github/workflows/` y nunca agregues otro trabajo `self-hosted`.
>
> Si se quiere quitar el runner y desplegar por SSH desde GitHub: la VPS está en la red de Tailscale de WanderTheWeeb, compartida solo con Pako. Un dispositivo con etiqueta de la red de Pako **no la ve** (probado), así que tendría que hacerse en la red de WanderTheWeeb: `tagOwners` con `tag:ci`, una regla de `tag:ci` al puerto 22 de la VPS y una credencial OAuth con *Auth Keys: Write* para esa etiqueta, guardada en el ambiente `produccion` limitado a `main`. Lo mismo para dar acceso al equipo: solo él puede compartir la máquina (*Machines → Share…*).

### Secretos del ambiente

Viven en una carpeta fija, fuera del workspace del runner (que se limpia en cada despliegue). Por omisión `~/catastro` del usuario del runner; puede ser un clon del repo, así ahí mismo corres `make logs`, `make sembrar`, etc.:

```bash
git clone https://github.com/PakoFX/catastro.git ~/catastro
cd ~/catastro
cp .env.example .env.produccion && chmod 600 .env.produccion
```

En cada despliegue el workflow enlaza `~/catastro/.env.produccion` y `~/catastro/secrets/` dentro de su checkout.

Edita `.env.produccion`. Lo mínimo:

| Variable | Valor |
| --- | --- |
| `DOMINIO` | el dominio con registro A a la IP de la VPS. Sin dominio: `203.0.113.10.sslip.io` |
| `URL_PUBLICA`, `DOMINIO_VERIFICADOR`, `API_ORIGENES_CORS` | `https://<DOMINIO>` |
| `ETIQUETA` | `produccion` |
| `POSTGRES_PASSWORD`, `CATASTRO_APP_PASSWORD`, `CATASTRO_PUBLICO_PASSWORD`, `CATASTRO_MARTIN_PASSWORD` | `openssl rand -hex 24` cada una (hex: van dentro de URLs) |
| `SESION_SECRETO`, `TOTP_LLAVE` | `openssl rand -hex 32` cada una |
| `DEMO_CONTRASENA` | la que usarán los usuarios demo (12+ caracteres) |
| `FIRMA_KID` | `prod-2026-01` |
| `R2_*` | token de R2 con acceso solo al bucket `catastro-produccion` |
| `RESEND_API_KEY`, `CORREO_REMITENTE` | dominio verificado en Resend |
| `OPENPAY_*` | **solo sandbox** |

Las `DATABASE_URL*` del archivo no se usan en la VPS: el compose arma las suyas con las contraseñas de arriba.

> Las contraseñas de la base se aplican solo al **crear** el volumen. Si las cambias después, hay que cambiarlas también dentro de PostgreSQL (`make psql AMBIENTE=produccion DUENO=1`).

## 2. GitHub (una vez)

*Settings → Environments → New environment* `produccion`. Hoy no tiene reglas; lo correcto es limitarlo a `main` en *Deployment branches* (pendiente, junto con el arreglo del runner). El dominio lo toma del `.env.produccion` de la VPS. Variable opcional del environment:

| Nombre | Valor |
| --- | --- |
| `CATASTRO_DIR` | ruta de la carpeta con `.env.produccion` si no es `~/catastro` del usuario del runner |

`OPENPAY_MERCHANT_ID` y `OPENPAY_PUBLIC_KEY` del repositorio (*Settings → Secrets and variables → Actions*), como variables o como secrets: se compilan dentro de la web (son las públicas del sandbox; la privada solo en `.env.produccion`).

No hace falta ningún secret: el job usa el `GITHUB_TOKEN` para el checkout y para GHCR.

## 3. Primer despliegue

1. Fusiona un `release/X.Y.Z` a `main` (o *Actions → Desplegar → Run workflow* sobre `main`).
2. Cuando termine, en la VPS, **una sola vez**:

   ```bash
   cd ~/catastro && git pull && make sembrar AMBIENTE=produccion
   ```

   Crea `secrets/firma.key` (respáldala fuera de la VPS: `sudo cat secrets/firma.key`), un usuario por rol (`dir@demo.catastro.example`, `ges@…`, etc.) con `DEMO_CONTRASENA`, registra la llave a nombre del Director, carga la cartografía de INEGI (regiones, colonias, manzanas, calles) y reinicia la API. El personal enrola su TOTP al primer ingreso. No carga predios ni personas. Es idempotente: correrlo otra vez no duplica nada.
3. Abre `https://<DOMINIO>`.

## Día a día

| Qué | Cómo |
| --- | --- |
| Desplegar | fusionar a `main` (release/hotfix) |
| Regresar a una versión anterior | *Actions → Desplegar → Run workflow*, `etiqueta` = SHA de un despliegue que funcionó. No deshace migraciones |
| Respaldo de la base | Diario en R2 (sección «Respaldos»). Además, cada despliegue hace uno antes de migrar, en `~/catastro/respaldos` de la VPS (quedan los 5 últimos); si falla, no se despliega. A mano: `make respaldar AMBIENTE=produccion` o `catastro-respaldo respaldar` |
| Restaurar un respaldo | Con la API detenida: `docker compose … exec -T postgis pg_restore --clean --if-exists -U <dueño> -d catastro < archivo.dump` |
| Ver logs | `make logs AMBIENTE=produccion S=api` (o `S=web`), desde `~/catastro`. Los del despliegue: pestaña Actions |
| Estado | `make ps AMBIENTE=produccion` |
| Consola SQL | `make psql AMBIENTE=produccion` |
| Desplegar a mano (sin GHCR) | `make desplegar AMBIENTE=produccion` en la VPS: compila ahí, corre `make check` antes (necesita el SDK de .NET 10 y Bun) |
| Webhook de Openpay | `https://<DOMINIO>/api/v1/...` con `OPENPAY_WEBHOOK_USER`/`_PASSWORD` |

### Reversión de una versión con intentos de pago (#1038)

1. Pausa la creación de cargos y referencias de ciudadano y ventanilla en todos los puntos de entrada, incluidos los clientes que llaman directamente a la API. Pausa también las confirmaciones simuladas. Mantén una instancia de la versión actual para procesar webhooks y verificar intentos. Espera a que terminen las solicitudes de cobro que ya estaban en curso.
2. Haz un respaldo y revisa `pagos.intento_cargo`. Consulta en Openpay los estados `enviado`, `revision` y `pendiente` por su `order_id` original. Usa la versión actual para conciliar los cargos recuperados y verifica sus pagos y recibos. Un intento `preparado` puede cerrarse mediante el flujo actual después de drenar los emisores. Conserva los intentos inciertos, incluso cuando la búsqueda esté vacía.
3. Regresa a la versión anterior solo cuando puedas proteger los intentos activos y los cargos que aún puedan liquidarse. Si hace falta regresar antes de resolverlos, mantén los cobros y las confirmaciones simuladas deshabilitados. Conserva la base, la tabla de intentos y un medio de conciliación con la versión actual. Habilita los cobros de nuevo únicamente después de verificar los resultados pendientes.

La reversión de la API conserva las migraciones. El binario anterior ignora el bloqueo de `pagos.intento_cargo` y su conciliación por listado no reconoce los nuevos `order_id`. Pausar la API tampoco invalida enlaces 3D Secure ni referencias emitidas que aún se puedan pagar en Openpay. Este procedimiento requiere control operativo de los puntos de entrada y confirmación del proveedor para los resultados inciertos.

## Respaldos

Fuera de la VPS, en el bucket de R2 `catastro-respaldos`, con `infra/respaldo/catastro-respaldo.sh` (corre en la VPS como root, solo necesita Docker):

| Qué | Cuándo | Qué hace |
| --- | --- | --- |
| `catastro-respaldo respaldar` | Diario, 3:30 (hora de Coatzacoalcos) | `pg_dump` del contenedor de PostGIS, comprueba que se lee completo, lo sube a `r2:catastro-respaldos/produccion/`, comprueba que llegó igual y borra de R2 lo de más de 30 días. En la VPS deja los 3 últimos en `/root/respaldos/r2` |
| `catastro-respaldo probar` | Domingos, 5:00 | Baja el último de R2 (falla si tiene más de 48 h), lo restaura en un PostGIS desechable sin red, cuenta filas de usuarios, personas, predios, trámites, recibos y bitácora, y borra el contenedor |

Si cualquiera de los dos falla, manda un correo con Resend a `AVISAR`. Bitácora: `/var/log/catastro-respaldo.log`.

### Instalarlo (una vez)

1. **Cloudflare → R2:** crea el bucket `catastro-respaldos` y un token en *Manage API tokens* con permiso *Object Read & Write* **solo para ese bucket**. Anota el Account ID, el Access Key ID y el Secret Access Key (el secreto se ve una sola vez).
2. **En la VPS**, desde una copia del repo:

   ```bash
   install -m 755 infra/respaldo/catastro-respaldo.sh /usr/local/bin/catastro-respaldo
   install -m 644 infra/respaldo/crontab /etc/cron.d/catastro-respaldo
   install -m 600 infra/respaldo/catastro-respaldo.env.ejemplo /etc/catastro-respaldo.env
   nano /etc/catastro-respaldo.env          # llaves del token de R2 y AVISAR
   catastro-respaldo respaldar && catastro-respaldo probar
   ```

### Restaurar desde R2

1. Saca antes un respaldo de lo que hay (`catastro-respaldo respaldar`).
2. Bájalo de R2: `catastro-respaldo lista` muestra los que hay y `catastro-respaldo bajar` trae el último (o `bajar <archivo>`) a `/root/respaldos/r2`.
3. Con la API detenida (`docker stop catastro-produccion-api-1`): `docker exec -i catastro-produccion-postgis-1 sh -c 'pg_restore --clean --if-exists -U "$POSTGRES_USER" -d catastro' < archivo.dump`, y vuelve a levantar la API.

## Pendiente

- Staging: cabe en la misma VPS con `.env.staging`, otro `DOMINIO` y otros `HTTP_PUERTO`/`HTTPS_PUERTO`, pero dos Caddy no comparten 80/443; haría falta un proxy al frente.
