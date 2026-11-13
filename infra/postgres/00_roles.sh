#!/usr/bin/env bash
# Crea los roles de la aplicación al iniciar el contenedor por primera vez.
# Son del clúster, por eso no viven en db/migrations. Contraseñas de .env.
set -euo pipefail
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<SQL
CREATE ROLE catastro_app     LOGIN PASSWORD '${CATASTRO_APP_PASSWORD}';
CREATE ROLE catastro_publico LOGIN PASSWORD '${CATASTRO_PUBLICO_PASSWORD}';
CREATE ROLE catastro_martin  LOGIN PASSWORD '${CATASTRO_MARTIN_PASSWORD}';
SQL
