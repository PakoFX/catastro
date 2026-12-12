#!/usr/bin/env bash
# Respaldo de la base de producción fuera de la VPS, en Cloudflare R2 (docs/despliegue.md, «Respaldos»).
#
#   catastro-respaldo.sh respaldar   # diario: pg_dump → verificado → R2; borra de R2 lo de más de 30 días
#   catastro-respaldo.sh probar      # semanal: baja el último de R2, lo restaura en un PostGIS desechable y cuenta filas
#   catastro-respaldo.sh bajar [archivo]  # baja de R2 el último (o ese) a $LOCAL, para restaurarlo a mano
#   catastro-respaldo.sh lista       # lo que hay en R2
#
# Corre en la VPS como root (cron) y solo necesita Docker: rclone va en su imagen. Configuración en
# /etc/catastro-respaldo.env (chmod 600), ver catastro-respaldo.env.ejemplo. Si algo falla, avisa por correo con Resend.
set -euo pipefail

CONFIG=${CATASTRO_RESPALDO_CONFIG:-/etc/catastro-respaldo.env}
[ -r "$CONFIG" ] || { echo "Falta $CONFIG (ver catastro-respaldo.env.ejemplo)" >&2; exit 1; }
set -a; . "$CONFIG"; set +a
: "${R2_ACCOUNT_ID:?}" "${R2_ACCESS_KEY_ID:?}" "${R2_SECRET_ACCESS_KEY:?}"
R2_BUCKET=${R2_BUCKET:-catastro-respaldos}
CONTENEDOR=${CONTENEDOR:-catastro-produccion-postgis-1}
LOCAL=${LOCAL:-/root/respaldos/r2}
DIAS=${DIAS:-30}
RCLONE_IMAGEN=${RCLONE_IMAGEN:-rclone/rclone:1.69}
paso=${1:-}

# Correo con Resend; las llaves salen del .env de producción si no están en la configuración.
avisar() {
  local asunto=$1 cuerpo=$2 llave=${RESEND_API_KEY:-} de=${CORREO_REMITENTE:-}
  if [ -z "$llave" ] && [ -r "${ENV_PRODUCCION:-}" ]; then
    llave=$(sed -n 's/^RESEND_API_KEY=//p' "$ENV_PRODUCCION" | tr -d '"' | tail -1)
    de=${de:-$(sed -n 's/^CORREO_REMITENTE=//p' "$ENV_PRODUCCION" | sed 's/^"//; s/"$//' | tail -1)}
  fi
  [ -n "$llave" ] && [ -n "${AVISAR:-}" ] && [ -n "$de" ] || { echo "Sin correo configurado: $asunto" >&2; return 0; }
  local para; para=$(printf '%s' "$AVISAR" | sed 's/[[:space:]]//g; s/,/","/g')
  local texto; texto=$(printf '%s' "$cuerpo" | tail -c 4000 | sed 's/\\/\\\\/g; s/"/\\"/g' | awk '{printf "%s\\n", $0}')
  curl -fsS --max-time 20 https://api.resend.com/emails -H "Authorization: Bearer $llave" -H 'Content-Type: application/json' \
    -d "{\"from\":\"$de\",\"to\":[\"$para\"],\"subject\":\"$asunto\",\"text\":\"$texto\"}" >/dev/null || true
}

bitacora=$(mktemp)
trap 'rc=$?; if [ $rc -ne 0 ]; then avisar "Catastro: falló el respaldo ($paso)" "$(cat "$bitacora")"; fi; rm -f "$bitacora"' EXIT
exec > >(tee -a "$bitacora") 2>&1

rclone() {
  docker run --rm -v "$LOCAL:/datos" \
    -e RCLONE_CONFIG_R2_TYPE=s3 -e RCLONE_CONFIG_R2_PROVIDER=Cloudflare \
    -e RCLONE_CONFIG_R2_ACCESS_KEY_ID="$R2_ACCESS_KEY_ID" -e RCLONE_CONFIG_R2_SECRET_ACCESS_KEY="$R2_SECRET_ACCESS_KEY" \
    -e RCLONE_CONFIG_R2_ENDPOINT="https://$R2_ACCOUNT_ID.r2.cloudflarestorage.com" -e RCLONE_CONFIG_R2_NO_CHECK_BUCKET=true \
    "$RCLONE_IMAGEN" "$@"
}

umask 077
mkdir -p "$LOCAL"
echo "$(date -u +%FT%TZ) $paso"

case "$paso" in
respaldar)
  archivo="catastro-produccion-$(date -u +%Y%m%d-%H%M%S).dump"
  docker exec "$CONTENEDOR" sh -c 'pg_dump -Fc -U "$POSTGRES_USER" catastro' > "$LOCAL/$archivo.parcial"
  docker exec -i "$CONTENEDOR" pg_restore --list < "$LOCAL/$archivo.parcial" >/dev/null   # se puede leer completo
  mv "$LOCAL/$archivo.parcial" "$LOCAL/$archivo"
  rclone copyto "/datos/$archivo" "r2:$R2_BUCKET/produccion/$archivo"
  rclone check "/datos" "r2:$R2_BUCKET/produccion" --one-way --include "$archivo" >/dev/null   # llegó igual
  rclone delete "r2:$R2_BUCKET/produccion" --min-age "${DIAS}d"
  ls -1t "$LOCAL"/catastro-produccion-*.dump | tail -n +4 | xargs -r rm --   # en la VPS solo los 3 últimos
  echo "Respaldo: r2:$R2_BUCKET/produccion/$archivo ($(du -h "$LOCAL/$archivo" | cut -f1))"
  ;;
probar)
  ultimo=$(rclone lsf "r2:$R2_BUCKET/produccion" --include 'catastro-produccion-*.dump' | sort | tail -1)
  [ -n "$ultimo" ] || { echo "No hay respaldos en r2:$R2_BUCKET/produccion"; exit 1; }
  edad=$(( ( $(date -u +%s) - $(date -u -d "$(echo "$ultimo" | sed -E 's/.*-([0-9]{8})-([0-9]{2})([0-9]{2})([0-9]{2})\.dump/\1 \2:\3:\4/')" +%s) ) / 3600 ))
  [ "$edad" -le 48 ] || { echo "El último respaldo ($ultimo) tiene $edad horas: el diario no está corriendo"; exit 1; }
  mkdir -p "$LOCAL/prueba" && rm -f "$LOCAL/prueba"/*.dump
  rclone copyto "r2:$R2_BUCKET/produccion/$ultimo" "/datos/prueba/$ultimo"
  imagen=$(docker inspect -f '{{.Config.Image}}' "$CONTENEDOR")
  prueba=catastro-prueba-respaldo
  docker rm -f "$prueba" >/dev/null 2>&1 || true
  trap 'rc=$?; docker rm -f '"$prueba"' >/dev/null 2>&1; rm -rf "'"$LOCAL"'/prueba"; if [ $rc -ne 0 ]; then avisar "Catastro: falló la prueba de restauración" "$(cat "$bitacora")"; fi; rm -f "$bitacora"' EXIT
  docker run -d --name "$prueba" --network none -e POSTGRES_PASSWORD=prueba -e POSTGRES_DB=catastro "$imagen" >/dev/null
  # Por TCP: mientras se inicializa, la imagen levanta un servidor temporal que solo escucha en el socket.
  for _ in $(seq 1 90); do docker exec "$prueba" pg_isready -h 127.0.0.1 -U postgres -d catastro >/dev/null 2>&1 && break; sleep 2; done
  docker exec "$prueba" pg_isready -h 127.0.0.1 -U postgres -d catastro >/dev/null
  # Las políticas de RLS nombran a estos roles (infra/postgres/00_roles.sh); dueños y permisos no hacen falta.
  docker exec "$prueba" psql -U postgres -d catastro -qc \
    "CREATE ROLE catastro_app; CREATE ROLE catastro_publico; CREATE ROLE catastro_martin;"
  docker exec -i "$prueba" pg_restore --no-owner --no-privileges -U postgres -d catastro < "$LOCAL/prueba/$ultimo" \
    > "$LOCAL/prueba/restore.log" 2>&1 || true
  errores=$(grep -c '^pg_restore: error' "$LOCAL/prueba/restore.log" || true)
  conteos=$(docker exec "$prueba" psql -U postgres -d catastro -At -F' ' -c "
    SELECT 'seguridad.usuario', count(*) FROM seguridad.usuario UNION ALL
    SELECT 'padron.persona', count(*) FROM padron.persona UNION ALL
    SELECT 'cartografia.predio', count(*) FROM cartografia.predio UNION ALL
    SELECT 'tramites.tramite', count(*) FROM tramites.tramite UNION ALL
    SELECT 'pagos.recibo_oficial', count(*) FROM pagos.recibo_oficial UNION ALL
    SELECT 'auditoria.bitacora', count(*) FROM auditoria.bitacora")
  echo "Restaurado $ultimo ($edad h), errores de pg_restore: $errores"
  echo "$conteos"
  [ "$errores" -eq 0 ] || { grep '^pg_restore: error' "$LOCAL/prueba/restore.log" | head -20; exit 1; }
  echo "$conteos" | awk '$1=="seguridad.usuario" && $2>0 {ok=1} END {exit !ok}' || { echo "La restauración no trae usuarios"; exit 1; }
  echo "Prueba de restauración correcta."
  ;;
bajar)
  archivo=${2:-$(rclone lsf "r2:$R2_BUCKET/produccion" --include 'catastro-produccion-*.dump' | sort | tail -1)}
  [ -n "$archivo" ] || { echo "No hay respaldos en r2:$R2_BUCKET/produccion"; exit 1; }
  rclone copyto "r2:$R2_BUCKET/produccion/$archivo" "/datos/$archivo"
  echo "Bajado: $LOCAL/$archivo"
  ;;
lista)
  rclone lsl "r2:$R2_BUCKET/produccion" | sort -k2,3
  ;;
*)
  echo "Uso: catastro-respaldo.sh respaldar|probar|bajar [archivo]|lista" >&2; exit 2 ;;
esac
