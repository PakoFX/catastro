# =====================================================================
#  Catastro Coatzacoalcos · todo pasa por aquí.   make  (sin nada) = ayuda
#
#  AMBIENTE=local (por omisión) | test | staging | produccion
#    local       servicios en Docker, API en tu terminal (dotnet run)   .env
#    test        base desechable en :5433 para las pruebas              .env.test
#    staging     todo en Docker con imágenes de release                 .env.staging
#    produccion  igual que staging, con confirmación en lo peligroso    .env.produccion
#  Cada ambiente es un proyecto de compose aparte (catastro-<ambiente>):
#  sus volúmenes y puertos no se mezclan.
# =====================================================================
.DEFAULT_GOAL := ayuda
SHELL := /bin/bash
.SHELLFLAGS := -eu -o pipefail -c

AMBIENTE ?= local
AMBIENTES := local test staging produccion
ifeq ($(filter $(AMBIENTE),$(AMBIENTES)),)
$(error AMBIENTE debe ser uno de: $(AMBIENTES))
endif

ENV_FILE := $(if $(filter local,$(AMBIENTE)),.env,.env.$(AMBIENTE))
CARGA_ENV := set -a; . ./$(ENV_FILE); set +a;
GDAL := ghcr.io/osgeo/gdal:alpine-small-3.10.3

# staging/produccion corren la API en contenedor; local y test la corren con dotnet (backend/, ADR-0005).
ifneq ($(filter staging produccion,$(AMBIENTE)),)
COMPOSE_ARCHIVOS := -f docker-compose.yml -f infra/docker-compose.despliegue.yml
else
COMPOSE_ARCHIVOS := -f docker-compose.yml
endif
COMPOSE := ENV_FILE=$(ENV_FILE) docker compose -p catastro-$(AMBIENTE) --env-file $(ENV_FILE) $(COMPOSE_ARCHIVOS)

# Pide escribir el nombre del ambiente antes de destruir algo. En produccion, SIEMPRE,
# salvo que se pase CONFIRMAR=<ambiente> (lo hace el workflow de despliegue, sin terminal).
define confirmar
	@if [ "$(CONFIRMAR)" != "$(AMBIENTE)" ] && { [ "$(AMBIENTE)" = produccion ] || [ "$(SI)" != 1 ]; }; then \
	  read -rp "  $(1) en '$(AMBIENTE)'. Escribe '$(AMBIENTE)' para continuar: " ok; \
	  [ "$$ok" = "$(AMBIENTE)" ] || { echo "  Cancelado."; exit 1; }; \
	fi
endef

.PHONY: ayuda env up down reiniciar logs ps borrar reconstruir migrar psql all dev test check fmt openapi estres desplegar respaldar sembrar mapa demo pagar datos llave inegi osm ajustar capturas

ayuda: ## Muestra esta ayuda
	@echo "  Uso: make <comando> [AMBIENTE=local|test|staging|produccion]"
	@echo ""
	@grep -E '^[a-zA-Z_-]+:.*?## .*$$' $(MAKEFILE_LIST) | awk 'BEGIN {FS = ":.*?## "}; {printf "  \033[1m%-12s\033[0m %s\n", $$1, $$2}'
	@echo ""
	@echo "  Ejemplos:  make dev                      make test"
	@echo "             make up AMBIENTE=staging      make estres PERFIL=carga AMBIENTE=staging"

# ---------------------------------------------------------------------
#  Ambiente
# ---------------------------------------------------------------------
env: ## Crea el .env del ambiente (local/test desde .env.example; staging/produccion a mano)
	@if [ -f $(ENV_FILE) ]; then echo "  $(ENV_FILE) listo"; \
	elif [ "$(AMBIENTE)" = local ]; then cp .env.example .env && echo "  .env creado desde .env.example"; \
	else echo "  Falta $(ENV_FILE): cópialo de .env.example y pon secretos REALES (nunca va a git)."; exit 1; fi

up: env ## Levanta el ambiente (y migra en staging/produccion)
	$(COMPOSE) up -d --wait --wait-timeout 180
	@$(CARGA_ENV) echo ""; \
	echo "  [$(AMBIENTE)]  PostGIS localhost:$${POSTGRES_PUERTO}"; \
	if [ "$(AMBIENTE)" = local ] || [ "$(AMBIENTE)" = test ]; then \
	  echo "  Archivos: Cloudflare R2 (bucket $${R2_BUCKET})   Correo: Resend"; \
	  echo "  La API corre fuera de Docker: make dev"; \
	else echo "  API     http://localhost:$${API_PUERTO}/api/v1/docs"; fi

down: ## Detiene el ambiente, conservando sus datos
	$(COMPOSE) down

reiniciar: ## Reinicia los contenedores del ambiente (S=servicio para uno solo)
	$(COMPOSE) restart $(S)

logs: ## Sigue los logs (S=servicio para uno solo)
	$(COMPOSE) logs -f --tail 200 $(S)

ps: ## Estado de los contenedores del ambiente
	$(COMPOSE) ps

borrar: ## BORRA el ambiente: contenedores y volúmenes de la base (el bucket de R2 no se toca). Pide confirmación
	$(call confirmar,Se borrarán TODOS los datos)
	$(COMPOSE) --profile mapa down -v --remove-orphans
	@echo "  Ambiente $(AMBIENTE) borrado."

reconstruir: ## Borra y vuelve a levantar desde cero (migraciones incluidas)
	$(call confirmar,Se borrarán TODOS los datos y se recreará)
	$(MAKE) --no-print-directory borrar SI=1 AMBIENTE=$(AMBIENTE)
	$(MAKE) --no-print-directory up AMBIENTE=$(AMBIENTE)
	@if [ "$(AMBIENTE)" = local ] || [ "$(AMBIENTE)" = test ]; then $(MAKE) --no-print-directory migrar AMBIENTE=$(AMBIENTE); fi

mapa: ## Levanta Martin (teselas públicas); requiere cartografía cargada
	$(COMPOSE) --profile mapa up -d martin

# ---------------------------------------------------------------------
#  Base de datos
# ---------------------------------------------------------------------
migracion: ## Crea una migración nueva con fecha y hora UTC: make migracion NOMBRE=algo_que_cambia
	@[ -n "$(NOMBRE)" ] || { echo "  Falta el nombre: make migracion NOMBRE=algo_que_cambia"; exit 1; }
	@f="db/migrations/$$(date -u +%Y%m%d%H%M)_$(NOMBRE).sql"; \
	  [ ! -e "$$f" ] || { echo "  Ya existe $$f"; exit 1; }; \
	  printf -- '-- %s\n' "$(NOMBRE)" > "$$f" && echo "  $$f"

migrar: ## Aplica las migraciones pendientes (con el dueño de las tablas)
ifneq ($(filter staging produccion,$(AMBIENTE)),)
	$(COMPOSE) run --rm migraciones
else
	@$(CARGA_ENV) dotnet run --project backend/src/Catastro.Api -- migrar
endif

psql: ## Consola SQL como la API (catastro_app). DUENO=1 para entrar como dueño
	@$(CARGA_ENV) if [ "$(DUENO)" = 1 ]; then u="$$POSTGRES_USER"; p="$$POSTGRES_PASSWORD"; else u=catastro_app; p="$$CATASTRO_APP_PASSWORD"; fi; \
	$(COMPOSE) exec -e PGPASSWORD="$$p" postgis psql -h localhost -U "$$u" -d catastro

# ---------------------------------------------------------------------
#  Desarrollo y pruebas
# ---------------------------------------------------------------------
all: up migrar datos mapa ## Local completo: servicios, datos, Martin, API (:8080) y web (:5173). Ctrl+C para ambos
ifneq ($(AMBIENTE),local)
	$(error all solo corre en local)
endif
	@[ -d apps/web/node_modules ] || (cd apps/web && bun install)
	@$(CARGA_ENV) trap 'kill 0' EXIT; (cd apps/web && bun dev) & dotnet run --project backend/src/Catastro.Api

dev: up migrar ## Local: levanta servicios, migra y corre la API con logs (Ctrl+C para)
	@$(CARGA_ENV) dotnet run --project backend/src/Catastro.Api

totp: ## Código TOTP actual para pruebas, sin app autenticadora: make totp CLAVE="ABCD EFGH ..."
	@python3 -c 'import base64,hmac,hashlib,struct,sys,time; k=base64.b32decode(sys.argv[1].replace(" ","").upper()); h=hmac.new(k,struct.pack(">Q",int(time.time())//30),hashlib.sha1).digest(); o=h[-1]&15; print("%06d  (vence en %ds)"%((struct.unpack(">I",h[o:o+4])[0]&0x7fffffff)%10**6,30-int(time.time())%30))' "$(CLAVE)"

demo: ## Crea un usuario de demostración por rol (solo local/test)
ifneq ($(filter staging produccion,$(AMBIENTE)),)
	$(error demo no corre en $(AMBIENTE))
endif
	@$(CARGA_ENV) PERMITIR_DEMO=1 dotnet run --project backend/src/Catastro.Api -- demo

pagar: ## Sin llaves de Openpay: confirma el SPEI o la tienda que ya pidió el ciudadano (solo local/test): make pagar FOLIO=CAT-2026-000001
ifneq ($(filter staging produccion,$(AMBIENTE)),)
	$(error pagar no corre en $(AMBIENTE): ahí paga Openpay)
endif
	@[ -n "$(FOLIO)" ] || { echo "  Falta el folio: make pagar FOLIO=CAT-2026-000001"; exit 1; }
	@# #866: con la API corriendo sus DLL están ocupados; se usa lo ya compilado y solo se compila si no hay nada.
	@[ -f backend/src/Catastro.Api/bin/Debug/net10.0/Catastro.Api.dll ] || dotnet build backend/src/Catastro.Api -v q
	@$(CARGA_ENV) PERMITIR_DEMO=1 dotnet run --no-build --project backend/src/Catastro.Api -- pagar "$(FOLIO)"

vencer-plazo: ## Termina el plazo de oposición de un cambio de propietario para poder autorizarlo (solo local/test): make vencer-plazo FOLIO=CAT-2026-000001
ifneq ($(filter staging produccion,$(AMBIENTE)),)
	$(error vencer-plazo no corre en $(AMBIENTE): ahí se respeta el plazo)
endif
	@[ -n "$(FOLIO)" ] || { echo "  Falta el folio: make vencer-plazo FOLIO=CAT-2026-000001"; exit 1; }
	@[ -f backend/src/Catastro.Api/bin/Debug/net10.0/Catastro.Api.dll ] || dotnet build backend/src/Catastro.Api -v q
	@$(CARGA_ENV) PERMITIR_DEMO=1 dotnet run --no-build --project backend/src/Catastro.Api -- vencer-plazo "$(FOLIO)"

llave: ## Llave Ed25519 de desarrollo (secrets/, fuera del repo) del Director demo; otro Director: make llave CORREO=... KID=...
ifneq ($(filter staging produccion,$(AMBIENTE)),)
	$(error llave no corre en $(AMBIENTE): en producción la llave vive en un KMS)
endif
	@$(CARGA_ENV) dotnet run --project backend/src/Catastro.Api -- llave $(if $(CORREO),"$(CORREO)" "$(KID)")

datos: demo ## Predios del levantamiento (GeoJSON) con padrón e historial sintéticos (solo local/test). Si ya hay, no regenera
ifneq ($(filter staging produccion,$(AMBIENTE)),)
	$(error datos no corre en $(AMBIENTE))
endif
	@$(CARGA_ENV) PERMITIR_DATOS=1 dotnet run --project backend/src/Catastro.Datagen

inegi: ## Convierte los zips del Marco Geoestadístico de INEGI (db/inegi/*.zip) a db/inegi/crudo/*.geojson; luego `make ajustar`
	@set -e; for capa in "ageb CVEGEO" "frentes CVEGEO" "vialidades CVE_LOC,CVEVIAL,NOMVIAL,TIPOVIAL"; do set -- $$capa; \
	  docker run --rm -u $$(id -u):$$(id -g) -v $(CURDIR)/db/inegi:/d $(GDAL) ogr2ogr -f GeoJSON \
	    --config SHAPE_ENCODING CP1252 -select $$2 -lco COORDINATE_PRECISION=7 -lco RFC7946=YES \
	    /d/crudo/$$1.geojson /vsizip//d/$$1.zip && echo "  db/inegi/crudo/$$1.geojson"; done

OVERPASS := [out:xml][timeout:240];(way["highway"~"^(motorway|trunk|primary|secondary|tertiary|unclassified|residential|living_street|service|pedestrian|motorway_link|trunk_link|primary_link|secondary_link|tertiary_link)$$"](18.07,-94.61,18.20,-94.25);>;);out;
osm: ## Baja las calles de OpenStreetMap del municipio (db/osm/vialidades.geojson), la referencia de `make ajustar`
	@curl -sf --retry 4 --retry-delay 30 -A "catastro-academico/1.0" --max-time 300 --data-urlencode 'data=$(OVERPASS)' 	  https://overpass-api.de/api/interpreter | MSYS_NO_PATHCONV=1 docker run --rm -i -v "$$(pwd -W 2>/dev/null || pwd)/db/osm:/d" $(GDAL) 	  sh -c 'cat > /tmp/o.osm && ogr2ogr -f GeoJSON -select osm_id,highway -lco COORDINATE_PRECISION=7 -lco RFC7946=YES /tmp/v.geojson /tmp/o.osm lines && cp /tmp/v.geojson /d/vialidades.geojson' 	  && echo "  db/osm/vialidades.geojson"

ajustar: ## Ajusta db/inegi/crudo a OpenStreetMap (db/inegi/ajustar.sql) y escribe db/inegi/*.geojson, los que usa datagen
	@docker rm -f catastro-ajuste >/dev/null 2>&1; MSYS_NO_PATHCONV=1 docker run -d --name catastro-ajuste -e POSTGRES_HOST_AUTH_METHOD=trust 	  -v "$$(pwd -W 2>/dev/null || pwd)/db:/db:ro" postgis/postgis:17-3.5 >/dev/null
	@trap 'docker rm -f catastro-ajuste >/dev/null' EXIT; 	  until docker exec catastro-ajuste psql -h 127.0.0.1 -U postgres -qtAc 'SELECT 1' >/dev/null 2>&1; do sleep 1; done; 	  MSYS_NO_PATHCONV=1 docker exec catastro-ajuste sh -c 'mkdir -p /tmp/ajuste && cp -r /db/inegi/crudo /tmp/ajuste/ && cp /db/osm/vialidades.geojson /tmp/ajuste/osm.geojson' && 	  docker exec catastro-ajuste psql -U postgres -qc 'CREATE EXTENSION IF NOT EXISTS postgis' && 	  MSYS_NO_PATHCONV=1 docker exec catastro-ajuste psql -U postgres -q -f /db/inegi/ajustar.sql && 	  for c in vialidades frentes ageb; do MSYS_NO_PATHCONV=1 docker exec catastro-ajuste cat /tmp/ajuste/$$c.geojson > db/inegi/$$c.geojson.nuevo 	    && test -s db/inegi/$$c.geojson.nuevo || exit 1; done && 	  for c in vialidades frentes ageb; do mv db/inegi/$$c.geojson.nuevo db/inegi/$$c.geojson; echo "  db/inegi/$$c.geojson"; done

test: ## Pruebas completas sobre una base de test desechable (se borra al final)
	@$(MAKE) --no-print-directory AMBIENTE=test up
	@$(MAKE) --no-print-directory AMBIENTE=test migrar
	@set -a; . ./.env.test; set +a; r=0; dotnet test backend || r=$$?; \
	  $(MAKE) --no-print-directory AMBIENTE=test borrar SI=1 >/dev/null; exit $$r

check: ## Lo mismo que CI sin base de datos: formato, compilación sin avisos, pruebas unitarias y web
	cd backend && dotnet format --verify-no-changes && dotnet build -warnaserror
	cd backend && dotnet test tests/Catastro.Api.Tests --filter "Category!=Integracion"
	cd apps/web && bun run api:generar >/dev/null && git diff --exit-code --stat -- src/lib/api
	cd apps/web && bun run typecheck && bun run test && bun run test:e2e && bun run build

fmt: ## Formatea el código
	cd backend && dotnet format

openapi: ## Regenera el cliente de la web (orval) desde el contrato docs/api/openapi.json
	cd apps/web && bun run api:generar

# ---------------------------------------------------------------------
#  Carga (k6 en Docker, sin instalar nada)
capturas: ## Capturas del README desde la app local (antes: make all); escriben en docs/capturas/
	cd apps/web && bun x playwright test -c playwright.capturas.config.ts

# ---------------------------------------------------------------------
PERFIL ?= humo
liberar: ## Prepara una versión: rama release, versión, notas y PR a main. make liberar VERSION=1.2.0
	@[ -n "$(VERSION)" ] || { echo "  Falta la versión: make liberar VERSION=1.2.0"; exit 1; }
	@bash scripts/liberar.sh preparar $(VERSION)

liberar-cerrar: ## Tras fusionar el release a main: etiqueta, release en GitHub y back-merge. make liberar-cerrar VERSION=1.2.0
	@[ -n "$(VERSION)" ] || { echo "  Falta la versión: make liberar-cerrar VERSION=1.2.0"; exit 1; }
	@bash scripts/liberar.sh cerrar $(VERSION)

estres: ## Prueba de carga k6: PERFIL=humo|carga|estres|pico|resistencia (ERS §10.4)
	@if [ "$(AMBIENTE)" = produccion ]; then echo "  No se estresa producción. Usa AMBIENTE=staging."; exit 1; fi
	@mkdir -p tests/k6/resultados
	@# MSYS_NO_PATHCONV y `pwd -W`: en Git Bash (Windows) las rutas del contenedor no se convierten a C:/Program Files/Git/...
	@$(CARGA_ENV) MSYS_NO_PATHCONV=1 docker run --rm -i --network host -u "$$(id -u):$$(id -g)" \
	  -e BASE_URL="$${K6_BASE_URL:-http://localhost:$$API_PUERTO}" -e PERFIL=$(PERFIL) \
	  -e K6_CORREO -e K6_CONTRASENA -e K6_TOTP -e K6_DOCUMENTO -e K6_WEBHOOKS -e DEMO_CONTRASENA \
	  -e OPENPAY_WEBHOOK_USER -e OPENPAY_WEBHOOK_PASSWORD \
	  -v "$$(pwd -W 2>/dev/null || pwd)/tests/k6:/k6" grafana/k6:1.3.0 run \
	  --summary-export /k6/resultados/$(AMBIENTE)-$(PERFIL)-$$(date +%Y%m%d-%H%M%S).json /k6/catastro.js

# ---------------------------------------------------------------------
#  Despliegue (staging/produccion en este servidor)
# ---------------------------------------------------------------------
RESPALDOS ?= $(if $(CATASTRO_DIR),$(CATASTRO_DIR),$(HOME)/catastro)/respaldos
respaldar: ## Copia la base (pg_dump) en RESPALDOS, solo legible por su dueño; conserva las 5 últimas
	@if [ -z "$$($(COMPOSE) ps -q --status running postgis)" ]; then echo "  Sin base corriendo: no hay nada que respaldar"; exit 0; fi; \
	umask 077; mkdir -p "$(RESPALDOS)"; f="$(RESPALDOS)/catastro-$(AMBIENTE)-$$(date -u +%Y%m%d-%H%M%S).dump"; \
	$(COMPOSE) exec -T postgis sh -c 'pg_dump -Fc -U "$$POSTGRES_USER" catastro' > "$$f.parcial"; \
	$(COMPOSE) exec -T postgis pg_restore --list < "$$f.parcial" >/dev/null; \
	mv "$$f.parcial" "$$f"; echo "  Respaldo: $$f ($$(du -h "$$f" | cut -f1))"; \
	ls -1t "$(RESPALDOS)"/catastro-$(AMBIENTE)-*.dump | tail -n +6 | xargs -r rm --

desplegar: ## Migra y (re)levanta todo en contenedores. AMBIENTE=staging|produccion. Con IMAGEN_API/IMAGEN_WEB baja de GHCR; sin ellas compila aquí
	@if [ "$(AMBIENTE)" != staging ] && [ "$(AMBIENTE)" != produccion ]; then echo "  desplegar es para staging o produccion"; exit 1; fi
	@# Imágenes de GHCR = ya pasaron CI. Compilando aquí, produccion corre el check antes.
	@if [ "$(AMBIENTE)" = produccion ] && [ -z "$(IMAGEN_API)" ]; then $(MAKE) --no-print-directory check; fi
	$(if $(filter produccion,$(AMBIENTE)),$(call confirmar,Se desplegará a producción))
	@# Si no existe, Docker la crearía como root al montarla y `make sembrar` no podría escribir.
	@mkdir -p secrets
ifeq ($(IMAGEN_API),)
	$(COMPOSE) build migraciones web
else
	$(COMPOSE) pull --quiet
endif
	@# Antes de migrar; si el respaldo falla, no se despliega.
	@$(MAKE) --no-print-directory respaldar
	$(COMPOSE) up -d --wait --wait-timeout 300 --remove-orphans api web martin
	@# Martin lee infra/martin/config.yaml solo al arrancar: sin esto, una fuente nueva (p. ej. valores_calle, #1000) no se publica.
	$(COMPOSE) restart martin
	docker image prune -f >/dev/null
	$(COMPOSE) ps

sembrar: ## Con la API ya desplegada: usuarios demo (DEMO_CONTRASENA), llave de firma y cartografía de INEGI. Sin predios. Idempotente
	@if [ "$(AMBIENTE)" != staging ] && [ "$(AMBIENTE)" != produccion ]; then echo "  sembrar es para staging o produccion (en local: make demo llave)"; exit 1; fi
	@$(CARGA_ENV) [ -n "$${DEMO_CONTRASENA:-}" ] || { echo "  Falta DEMO_CONTRASENA en $(ENV_FILE) (la del repo es pública)"; exit 1; }
	$(call confirmar,Se crearán los usuarios demo y la llave de firma)
	@# La API corre como uid 10001: la llave es suya y nadie más la lee.
	@mkdir -p secrets && if [ ! -e secrets/firma.key ]; then (umask 077; openssl rand -hex 32 > secrets/firma.key) && echo "  llave nueva en secrets/firma.key (respáldala)"; fi
	$(COMPOSE) run --rm --no-deps --user 0 --entrypoint chown -v "$(CURDIR)/secrets:/llave" postgis 10001:10001 /llave/firma.key
	@# exec en la API ya desplegada: usa su misma imagen, sea de GHCR o compilada aquí.
	@$(CARGA_ENV) $(COMPOSE) exec -e PERMITIR_DEMO=1 -e DEMO_CONTRASENA api catastro-api demo
	@$(CARGA_ENV) $(COMPOSE) exec \
	  -e DATABASE_URL_MIGRACIONES="postgres://$${POSTGRES_USER}:$${POSTGRES_PASSWORD}@postgis:5432/catastro" api catastro-api llave
	@echo "  Cartografía de INEGI (la primera vez tarda ~1 min)..."
	@$(CARGA_ENV) $(COMPOSE) exec -e PERMITIR_DATOS=1 -e SOLO_CARTOGRAFIA=1 \
	  -e DATABASE_URL_MIGRACIONES="postgres://$${POSTGRES_USER}:$${POSTGRES_PASSWORD}@postgis:5432/catastro" api catastro-datagen
	$(COMPOSE) restart api
