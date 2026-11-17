# Imagen de la API para staging y producción. Compila sin base de datos
# (SQLX_OFFLINE con .sqlx/). El mismo binario aplica migraciones: `migrar`.
# Lleva también catastro-datagen, para cargar la cartografía de INEGI (make sembrar).
#
# cargo-chef parte la compilación en dos capas: las dependencias (cambian poco y quedan
# en la caché de capas, también en GitHub Actions) y nuestro código. Así un cambio en
# crates/ solo recompila los crates del proyecto.
FROM rust:1-slim-trixie AS chef
RUN cargo install cargo-chef --locked
WORKDIR /src

FROM chef AS receta
COPY Cargo.toml Cargo.lock ./
COPY crates crates
RUN cargo chef prepare --recipe-path receta.json

FROM chef AS compilacion
ENV SQLX_OFFLINE=true
COPY --from=receta /src/receta.json receta.json
RUN cargo chef cook --release --recipe-path receta.json
COPY Cargo.toml Cargo.lock rustfmt.toml clippy.toml ./
COPY .sqlx .sqlx
COPY crates crates
COPY db db
RUN cargo build --release -p catastro-api -p catastro-datagen \
    && cp target/release/catastro-api target/release/catastro-datagen /

FROM debian:trixie-slim
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates curl \
    && rm -rf /var/lib/apt/lists/* && useradd --system --uid 10001 catastro
COPY --from=compilacion /catastro-api /catastro-datagen /usr/local/bin/
USER catastro
EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=3s --retries=5 CMD curl -fsS http://localhost:8080/api/v1/salud/lista || exit 1
ENTRYPOINT ["catastro-api"]
