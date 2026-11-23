# Imagen de la API en C# (.NET 10) para staging y producción (ADR-0005). Reemplaza a crates/api/Dockerfile.
# El mismo binario aplica migraciones (`migrar`, compatible con _sqlx_migrations), crea usuarios demo (`demo`)
# y registra la llave de firma (`llave`). Lleva también catastro-datagen (sigue en Rust) para `make sembrar`,
# y el CLI de Typst 0.15.0 para los PDF.

# --- API en C# ---------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
# Primero solo los proyectos: el restore queda en su propia capa (cambia poco).
COPY backend/global.json backend/Directory.Build.props backend/Catastro.slnx backend/
COPY backend/src/Catastro.Core/Catastro.Core.csproj backend/src/Catastro.Core/
COPY backend/src/Catastro.Api/Catastro.Api.csproj backend/src/Catastro.Api/
RUN dotnet restore backend/src/Catastro.Api/Catastro.Api.csproj
COPY backend/src backend/src
RUN dotnet publish backend/src/Catastro.Api/Catastro.Api.csproj -c Release --no-restore -o /app

# --- catastro-datagen (Rust) -------------------------------------------------------------------
FROM rust:1-slim-trixie AS chef
RUN cargo install cargo-chef --locked
WORKDIR /src

FROM chef AS receta
COPY Cargo.toml Cargo.lock ./
COPY crates crates
RUN cargo chef prepare --recipe-path receta.json

FROM chef AS datagen
ENV SQLX_OFFLINE=true
COPY --from=receta /src/receta.json receta.json
RUN cargo chef cook --release --recipe-path receta.json -p catastro-datagen
COPY Cargo.toml Cargo.lock ./
COPY .sqlx .sqlx
COPY crates crates
COPY db db
RUN cargo build --release -p catastro-datagen && cp target/release/catastro-datagen /

# --- Typst 0.15.0: la misma versión con la que se diseñaron las plantillas ---------------------
FROM ghcr.io/typst/typst:0.15.0 AS typst

# --- Imagen final ------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates curl \
    && rm -rf /var/lib/apt/lists/* && useradd --system --uid 10001 catastro
COPY --from=api /app /app
COPY --from=datagen /catastro-datagen /usr/local/bin/
COPY --from=typst /bin/typst /usr/local/bin/typst
COPY db/migrations /app/db/migrations
RUN printf '#!/bin/sh\nexec dotnet /app/Catastro.Api.dll "$@"\n' > /usr/local/bin/catastro-api && chmod +x /usr/local/bin/catastro-api
ENV MIGRACIONES_DIR=/app/db/migrations \
    TYPST_BIN=/usr/local/bin/typst \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    ASPNETCORE_ENVIRONMENT=Production
WORKDIR /app
USER catastro
EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=3s --retries=5 CMD curl -fsS http://localhost:8080/api/v1/salud/lista || exit 1
ENTRYPOINT ["catastro-api"]
