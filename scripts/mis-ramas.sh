#!/usr/bin/env bash
# Solo lee: lista las ramas de GitHub de la persona de este equipo de cómputo (AGENTS.md, regla 4).
# Una rama es «tuya» si todos los commits que tiene y develop no tiene son tuyos (correo de git).
# Columnas: rama · PR (número y estado) · commits sin entrar a develop · último commit · SHA
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"
yo=$(git config user.email || true)
[ -n "$yo" ] || { echo "  git no tiene correo: git config --global user.email <tu correo de GitHub>" >&2; exit 1; }
git fetch --quiet --prune origin

printf '%-48s %-14s %-9s %-16s %s\n' RAMA PR PENDIENTES "ÚLTIMO COMMIT" SHA
git for-each-ref refs/remotes/origin --format='%(refname:strip=3)' | while read -r rama; do
  case "$rama" in HEAD|main|develop) continue ;; esac
  autores=$(git log --format='%ae' "origin/develop..origin/$rama" | sort -u)
  # Sin commits propios (ya entró todo): es tuya si el último commit es tuyo.
  [ -n "$autores" ] || autores=$(git log -1 --format='%ae' "origin/$rama")
  [ "$autores" = "$yo" ] || continue
  pendientes=$(git cherry origin/develop "origin/$rama" | grep -c '^+' || true)
  pr=$(gh pr list --head "$rama" --state all --limit 1 --json number,state --jq '.[0] | "#\(.number) \(.state)"' 2>/dev/null || true)
  printf '%-48s %-14s %-9s %-16s %s\n' "$rama" "${pr:-sin PR}" "$pendientes" \
    "$(git log -1 --format=%cs "origin/$rama")" "$(git rev-parse --short "origin/$rama")"
done
