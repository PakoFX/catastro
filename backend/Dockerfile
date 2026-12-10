# Imagen de la API (.NET 10) para staging y producción (ADR-0005).
# El mismo binario aplica migraciones (`migrar`, compatible con _sqlx_migrations), crea usuarios demo (`demo`)
# y registra la llave de firma (`llave`). Lleva también catastro-datagen (cartografía de INEGI para
# `make sembrar`, con la cartografía dentro del binario) y el CLI de Typst 0.15.0 para los PDF.

# --- Compilación -------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS compilacion
WORKDIR /src
# Primero solo los proyectos: el restore queda en su propia capa (cambia poco).
COPY backend/global.json backend/Directory.Build.props backend/Catastro.slnx backend/
COPY backend/src/Catastro.Core/Catastro.Core.csproj backend/src/Catastro.Core/
COPY backend/src/Catastro.Api/Catastro.Api.csproj backend/src/Catastro.Api/
COPY backend/src/Catastro.Datagen/Catastro.Datagen.csproj backend/src/Catastro.Datagen/
RUN dotnet restore backend/src/Catastro.Api/Catastro.Api.csproj \
    && dotnet restore backend/src/Catastro.Datagen/Catastro.Datagen.csproj
COPY backend/src backend/src
# datagen embebe la cartografía del repo (db/*.geojson).
COPY db/predios_coatza_poligonos.geojson db/
COPY db/inegi/*.geojson db/inegi/
COPY db/colonias/osm_poligonos.geojson db/colonias/osm_puntos.geojson db/colonias/sepomex.csv db/colonias/
RUN dotnet publish backend/src/Catastro.Api/Catastro.Api.csproj -c Release --no-restore -o /app/api \
    && dotnet publish backend/src/Catastro.Datagen/Catastro.Datagen.csproj -c Release --no-restore -o /app/datagen

# --- Typst 0.15.0: la misma versión con la que se diseñaron las plantillas ---------------------
FROM ghcr.io/typst/typst:0.15.0 AS typst

# --- Imagen final ------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates curl \
    && rm -rf /var/lib/apt/lists/* && useradd --system --uid 10001 catastro
COPY --from=compilacion /app /app
COPY --from=typst /bin/typst /usr/local/bin/typst
COPY db/migrations /app/db/migrations
RUN printf '#!/bin/sh\nexec dotnet /app/api/Catastro.Api.dll "$@"\n' > /usr/local/bin/catastro-api \
    && printf '#!/bin/sh\nexec dotnet /app/datagen/catastro-datagen.dll "$@"\n' > /usr/local/bin/catastro-datagen \
    && chmod +x /usr/local/bin/catastro-api /usr/local/bin/catastro-datagen
ENV MIGRACIONES_DIR=/app/db/migrations \
    TYPST_BIN=/usr/local/bin/typst \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    ASPNETCORE_ENVIRONMENT=Production
WORKDIR /app/api
USER catastro
EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=3s --retries=5 CMD curl -fsS http://localhost:8080/api/v1/salud/lista || exit 1
ENTRYPOINT ["catastro-api"]
