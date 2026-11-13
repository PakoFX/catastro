#!/usr/bin/env bash
# Compila un .tex a PDF usando la imagen Docker texlive (no requiere LaTeX instalado en el host).
# Uso:   ./compilar.sh propuesta_cliente.tex
#        ./compilar.sh contracts/contrato_servicios.tex
# La imagen texlive/texlive queda cacheada en Docker (se baja una sola vez).
set -e
cd "$(dirname "$0")"
TEX="${1:?Uso: ./compilar.sh archivo.tex}"
IMG="${TEX_IMAGE:-texlive/texlive:latest}"

OUT="$(dirname "$TEX")"   # el PDF sale junto al .tex, aunque este en subcarpeta

ENGINE=-pdf
grep -qE "fontspec|estilo_catastro" "$TEX" && ENGINE=-lualatex

docker run --rm -v "$PWD":/w -w /w "$IMG" \
  latexmk $ENGINE -outdir="$OUT" -interaction=nonstopmode -halt-on-error "$TEX"

# limpieza de auxiliares
docker run --rm -v "$PWD":/w -w /w "$IMG" latexmk -c -outdir="$OUT" "$TEX" >/dev/null 2>&1 || true
echo "OK -> ${TEX%.tex}.pdf"
