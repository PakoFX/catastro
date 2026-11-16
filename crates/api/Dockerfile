# Imagen de la API para staging y producción. Compila sin base de datos
# (SQLX_OFFLINE con .sqlx/). El mismo binario aplica migraciones: `migrar`.
FROM rust:1-slim-trixie AS compilacion
WORKDIR /src
ENV SQLX_OFFLINE=true
COPY Cargo.toml Cargo.lock rustfmt.toml clippy.toml ./
COPY .sqlx .sqlx
COPY crates crates
COPY db db
RUN --mount=type=cache,target=/usr/local/cargo/registry \
    --mount=type=cache,target=/src/target \
    cargo build --release -p catastro-api -p catastro-datagen \
    && cp target/release/catastro-api /catastro-api \
    && cp target/release/catastro-datagen /catastro-datagen

FROM debian:trixie-slim
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates curl \
    && rm -rf /var/lib/apt/lists/* && useradd --system --uid 10001 catastro
COPY --from=compilacion /catastro-api /usr/local/bin/catastro-api
COPY --from=compilacion /catastro-datagen /usr/local/bin/catastro-datagen
USER catastro
EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=3s --retries=5 CMD curl -fsS http://localhost:8080/api/v1/salud/lista || exit 1
ENTRYPOINT ["catastro-api"]
