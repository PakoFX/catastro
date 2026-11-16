# Imagen de la web para staging y producción: compila apps/web con Bun y la sirve
# con Caddy (que además hace de proxy a la API y a Martin, ver infra/caddy/Caddyfile).
# Contexto: raíz del repo. Lo que entra lo decide Dockerfile.dockerignore (al lado).
FROM oven/bun:1.4 AS compilacion
WORKDIR /web
COPY apps/web/package.json apps/web/bun.lock ./
RUN bun install --frozen-lockfile
COPY apps/web ./
# Solo llaves PÚBLICAS de Openpay: terminan en el JavaScript del navegador.
ARG VITE_OPENPAY_MERCHANT_ID=""
ARG VITE_OPENPAY_PUBLIC_KEY=""
ENV VITE_OPENPAY_MERCHANT_ID=$VITE_OPENPAY_MERCHANT_ID \
    VITE_OPENPAY_PUBLIC_KEY=$VITE_OPENPAY_PUBLIC_KEY
RUN bun run build

FROM caddy:2.10-alpine
COPY infra/caddy/Caddyfile /etc/caddy/Caddyfile
COPY --from=compilacion /web/dist /srv
