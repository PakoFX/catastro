#!/usr/bin/env bash
# Solo lee: lista las ramas de GitHub de la persona de este equipo de cómputo (AGENTS.md, regla 4).
# Una rama es «tuya» si todos los commits que tiene y develop no tiene son tuyos (correo de git), o, si no tiene
# ninguno, si su PR lo abriste tú (cuenta de gh). Columnas: rama · PR · pendientes · último commit · SHA.
# PENDIENTES: commits que no han entrado a develop (git cherry: reconoce los que entraron con «Rebase and merge»).
# «revisar» = la rama tiene merges o algo no se pudo consultar: no se borra sin mirarla a mano.
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"
yo=$(git config user.email || true)
[ -n "$yo" ] || { echo "  git no tiene correo: git config --global user.email <tu correo de GitHub>" >&2; exit 1; }
cuenta=$(gh api user --jq .login 2>/dev/null || true)
[ -n "$cuenta" ] || { echo "  gh no tiene sesión: gh auth login" >&2; exit 1; }
git fetch --quiet --prune origin
minus() { tr '[:upper:]' '[:lower:]'; }
yo=$(printf '%s' "$yo" | minus)

printf '%-48s %-14s %-10s %-14s %s\n' RAMA PR PENDIENTES "ÚLTIMO COMMIT" SHA
git for-each-ref refs/remotes/origin --format='%(refname:strip=3)' | while read -r rama; do
  case "$rama" in HEAD|main|develop) continue ;; esac
  ref="origin/$rama"
  autores=$(git log --no-merges --format='%ae' "origin/develop..$ref" | minus | sort -u) || continue
  # «número estado autor» del PR más reciente de esa rama; «?» si GitHub no respondió.
  if pr_info=$(gh pr list --head "$rama" --state all --limit 1 --json number,state,author \
      --jq '.[0] | if . == null then "" else "#\(.number) \(.state) \(.author.login)" end' 2>/dev/null); then
    pr=$(printf '%s' "$pr_info" | cut -d' ' -f1-2); pr_autor=$(printf '%s' "$pr_info" | cut -d' ' -f3)
  else
    pr="?"; pr_autor=""
  fi
  if [ -n "$autores" ]; then
    [ "$autores" = "$yo" ] || continue
  else
    [ "$pr_autor" = "$cuenta" ] || continue     # sin commits propios: solo si el PR es tuyo
  fi
  if ! cherry=$(git cherry origin/develop "$ref" 2>/dev/null); then
    pendientes="revisar"
  elif [ -n "$(git rev-list --merges "origin/develop..$ref")" ] || [ "$pr" = "?" ]; then
    pendientes="revisar"
  else
    pendientes=$(printf '%s\n' "$cherry" | grep -c '^+' || true)
  fi
  printf '%-48s %-14s %-10s %-14s %s\n' "$rama" "${pr:-sin PR}" "$pendientes" \
    "$(git log -1 --format=%cs "$ref")" "$(git rev-parse --short "$ref")"
done
