#!/usr/bin/env bash
# Respaldo de la base de producción fuera de la VPS, en Cloudflare R2 (docs/despliegue.md, «Respaldos»).
#
#   catastro-respaldo respaldar        # diario: pg_dump → leído completo → R2; borra de R2 los automáticos de más de 30 días
#   catastro-respaldo probar           # semanal: baja el último de R2, lo restaura en un PostGIS desechable y cuenta filas
#   catastro-respaldo bajar [archivo]  # baja de R2 el último (o ese) a $LOCAL, para restaurarlo a mano
#   catastro-respaldo lista            # lo que hay en R2
#
# Corre en la VPS como root (cron) y solo necesita Docker y python3: rclone va en su imagen. Configuración en
# /etc/catastro-respaldo.env (chmod 600), ver catastro-respaldo.env.ejemplo. Si algo falla, avisa por correo con Resend.
set -euo pipefail
set +x   # nunca trazar: la configuración trae llaves

paso=${1:-}
arg=${2:-}
bitacora=$(mktemp /tmp/catastro-respaldo.XXXXXX)
prueba=catastro-prueba-respaldo
exec 3>&1                      # salida original (el log de cron)
exec >>"$bitacora" 2>&1        # todo va a la bitácora, sin procesos de por medio

# Correo con Resend. La llave va por un descriptor (no aparece en `ps`) y el JSON lo arma python3.
avisar() {
  local asunto=$1 llave=${RESEND_API_KEY:-} de=${CORREO_REMITENTE:-}
  if [ -z "$llave" ] && [ -r "${ENV_PRODUCCION:-}" ]; then
    llave=$(sed -n 's/^RESEND_API_KEY=//p' "$ENV_PRODUCCION" | tr -d '"' | tail -1)
    [ -n "$de" ] || de=$(sed -n 's/^CORREO_REMITENTE=//p' "$ENV_PRODUCCION" | sed 's/^"//; s/"$//' | tail -1)
  fi
  if [ -z "$llave" ] || [ -z "${AVISAR:-}" ] || [ -z "$de" ]; then
    echo "Sin correo configurado (RESEND_API_KEY, CORREO_REMITENTE, AVISAR): $asunto"; return 0
  fi
  local json
  json=$(DE="$de" PARA="$AVISAR" ASUNTO="$asunto" python3 -c '
import json, os, sys
texto = open(sys.argv[1], encoding="utf-8", errors="replace").read()[-4000:]
print(json.dumps({"from": os.environ["DE"], "to": [p.strip() for p in os.environ["PARA"].split(",") if p.strip()],
                  "subject": os.environ["ASUNTO"], "text": texto}))' "$bitacora") || { echo "No pude armar el correo"; return 0; }
  curl -sS --max-time 20 -o /dev/null -w '%{http_code}\n' https://api.resend.com/emails \
    -H @<(printf 'Authorization: Bearer %s\n' "$llave") -H 'Content-Type: application/json' --data-binary @- <<<"$json" \
    | grep -q '^2' || echo "Resend rechazó el aviso"
}

terminar() {
  local rc=$?
  set +e
  docker rm -fv "$prueba" >/dev/null 2>&1
  [ -n "${LOCAL:-}" ] && rm -rf "$LOCAL/prueba"
  if [ "$rc" -ne 0 ]; then
    echo "FALLÓ ($rc)"
    avisar "Catastro: falló «catastro-respaldo $paso» en $(hostname)"
  fi
  cat "$bitacora" >&3
  rm -f "$bitacora"
  exit "$rc"
}
trap terminar EXIT

echo "$(date -u +%FT%TZ) catastro-respaldo $paso"
CONFIG=${CATASTRO_RESPALDO_CONFIG:-/etc/catastro-respaldo.env}
[ -r "$CONFIG" ] || { echo "Falta $CONFIG (ver catastro-respaldo.env.ejemplo)"; exit 1; }
set -a; . "$CONFIG"; set +a
: "${R2_ACCOUNT_ID:?falta en $CONFIG}" "${R2_ACCESS_KEY_ID:?falta en $CONFIG}" "${R2_SECRET_ACCESS_KEY:?falta en $CONFIG}"
R2_BUCKET=${R2_BUCKET:-catastro-respaldos}
CONTENEDOR=${CONTENEDOR:-catastro-produccion-postgis-1}
LOCAL=${LOCAL:-/root/respaldos/r2}
DIAS=${DIAS:-30}
RCLONE_IMAGEN=${RCLONE_IMAGEN:-rclone/rclone:1.69}
[[ "$DIAS" =~ ^[1-9][0-9]*$ ]] || { echo "DIAS debe ser un entero positivo: $DIAS"; exit 1; }
patron='catastro-produccion-[0-9]{8}-[0-9]{6}\.dump'

# rclone en su imagen; las llaves pasan por nombre de variable (-e NOMBRE), no por valor en la línea de comandos.
export RCLONE_CONFIG_R2_TYPE=s3 RCLONE_CONFIG_R2_PROVIDER=Cloudflare RCLONE_CONFIG_R2_NO_CHECK_BUCKET=true
export RCLONE_CONFIG_R2_ACCESS_KEY_ID="$R2_ACCESS_KEY_ID" RCLONE_CONFIG_R2_SECRET_ACCESS_KEY="$R2_SECRET_ACCESS_KEY"
export RCLONE_CONFIG_R2_ENDPOINT="https://$R2_ACCOUNT_ID.r2.cloudflarestorage.com"
rclone() {
  docker run --rm -v "$LOCAL:/datos" -e RCLONE_CONFIG=/dev/null -e RCLONE_CONFIG_R2_TYPE -e RCLONE_CONFIG_R2_PROVIDER -e RCLONE_CONFIG_R2_NO_CHECK_BUCKET \
    -e RCLONE_CONFIG_R2_ACCESS_KEY_ID -e RCLONE_CONFIG_R2_SECRET_ACCESS_KEY -e RCLONE_CONFIG_R2_ENDPOINT "$RCLONE_IMAGEN" "$@"
}
remoto="r2:$R2_BUCKET/produccion"
ultimo_remoto() { rclone lsf "$remoto" --max-depth 1 --files-only | { grep -E "^$patron$" || true; } | sort | tail -1; }

umask 077
mkdir -p "$LOCAL"

case "$paso" in
respaldar)
  archivo="catastro-produccion-$(date -u +%Y%m%d-%H%M%S).dump"
  docker exec "$CONTENEDOR" sh -c 'pg_dump -Fc -U "$POSTGRES_USER" catastro' > "$LOCAL/$archivo.parcial"
  # Lee el archivo completo, datos incluidos: uno truncado falla aquí y no se sube.
  docker exec -i "$CONTENEDOR" pg_restore --exit-on-error -f /dev/null < "$LOCAL/$archivo.parcial"
  mv "$LOCAL/$archivo.parcial" "$LOCAL/$archivo"
  rclone copyto "/datos/$archivo" "$remoto/$archivo"
  rclone check /datos "$remoto" --one-way --include "/$archivo"
  # Retención: solo los automáticos (por su nombre) del primer nivel.
  rclone delete "$remoto" --max-depth 1 --min-age "${DIAS}d" --include '/catastro-produccion-[0-9]*-[0-9]*.dump'
  # En la VPS, los 3 más nuevos según la fecha del nombre.
  find "$LOCAL" -maxdepth 1 -type f -name 'catastro-produccion-*.dump' -printf '%f\n' | grep -E "^$patron$" | sort | head -n -3 \
    | while read -r f; do rm -f -- "$LOCAL/$f"; done
  echo "Respaldo: $remoto/$archivo ($(du -h "$LOCAL/$archivo" | cut -f1))"
  ;;
probar)
  ultimo=$(ultimo_remoto)
  [ -n "$ultimo" ] || { echo "No hay respaldos en $remoto"; exit 1; }
  fecha=$(echo "$ultimo" | sed -E 's/^catastro-produccion-([0-9]{4})([0-9]{2})([0-9]{2})-([0-9]{2})([0-9]{2})([0-9]{2})\.dump$/\1-\2-\3 \4:\5:\6/')
  edad=$(( $(date -u +%s) - $(date -u -d "$fecha" +%s) ))
  [ "$edad" -ge 0 ] && [ "$edad" -le 172800 ] || { echo "El último respaldo ($ultimo) no es de las últimas 48 h: el diario no está corriendo"; exit 1; }
  mkdir -p "$LOCAL/prueba"
  rclone copyto "$remoto/$ultimo" "/datos/prueba/$ultimo"
  imagen=$(docker inspect -f '{{.Config.Image}}' "$CONTENEDOR")
  docker rm -fv "$prueba" >/dev/null 2>&1 || true
  docker run -d --name "$prueba" --network none -e POSTGRES_PASSWORD=prueba "$imagen" >/dev/null
  # Por TCP: mientras se inicializa, la imagen levanta un servidor temporal que solo escucha en el socket.
  for _ in $(seq 1 90); do docker exec "$prueba" pg_isready -h 127.0.0.1 -U postgres >/dev/null 2>&1 && break; sleep 2; done
  docker exec "$prueba" pg_isready -h 127.0.0.1 -U postgres >/dev/null
  # Base limpia desde template0 (sin las extensiones que la imagen pone en template1) y los roles que nombra el RLS.
  docker exec "$prueba" psql -v ON_ERROR_STOP=1 -U postgres -qc "CREATE DATABASE catastro TEMPLATE template0"
  docker exec "$prueba" psql -v ON_ERROR_STOP=1 -U postgres -qc \
    "CREATE ROLE catastro_app; CREATE ROLE catastro_publico; CREATE ROLE catastro_martin;"
  docker exec -i "$prueba" pg_restore --exit-on-error --no-owner --no-privileges -U postgres -d catastro < "$LOCAL/prueba/$ultimo"
  conteos=$(docker exec "$prueba" psql -v ON_ERROR_STOP=1 -U postgres -d catastro -At -F' ' -c "
    SELECT 'seguridad.usuario', count(*) FROM seguridad.usuario UNION ALL
    SELECT 'padron.persona', count(*) FROM padron.persona UNION ALL
    SELECT 'cartografia.predio', count(*) FROM cartografia.predio UNION ALL
    SELECT 'tramites.tramite', count(*) FROM tramites.tramite UNION ALL
    SELECT 'pagos.recibo_oficial', count(*) FROM pagos.recibo_oficial UNION ALL
    SELECT 'auditoria.bitacora', count(*) FROM auditoria.bitacora")
  echo "Restaurado $ultimo ($(( edad / 3600 )) h)"
  echo "$conteos"
  echo "$conteos" | awk '$1=="seguridad.usuario" && $2>0 {ok=1} END {exit !ok}' || { echo "La restauración no trae usuarios"; exit 1; }
  echo "Prueba de restauración correcta."
  ;;
bajar)
  archivo=${arg:-$(ultimo_remoto)}
  [ -n "$archivo" ] || { echo "No hay respaldos en $remoto"; exit 1; }
  rclone copyto "$remoto/$archivo" "/datos/$archivo"
  echo "Bajado: $LOCAL/$archivo"
  ;;
lista)
  rclone lsl "$remoto" --max-depth 1 | sort -k2,3
  ;;
*)
  echo "Uso: catastro-respaldo respaldar|probar|bajar [archivo]|lista"; exit 2 ;;
esac
