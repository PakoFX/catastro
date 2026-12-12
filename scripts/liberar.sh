#!/usr/bin/env bash
# Libera una versión a producción en dos pasos (skill catastro-flujo, «Liberar una versión»):
#
#   scripts/liberar.sh preparar 1.2.0   # rama release/1.2.0 desde develop: versión en todos lados, cliente
#                                       # regenerado, notas con los PR que entran, y PR hacia main
#   (CI en verde, revisión de AGENTS.md → «Producción», y `gh pr merge <N> --merge`: aquí arranca el despliegue)
#   scripts/liberar.sh cerrar 1.2.0     # etiqueta v1.2.0, release en GitHub y PR de back-merge a develop
#
# Ensayo sin subir nada: SIN_SUBIR=1 scripts/liberar.sh preparar 1.2.0 (deja el commit en la rama local).
#
# Corre en local con la cuenta de git y de gh de la persona (así el CI corre en los PR y los commits son suyos).
# Hotfix: a mano, igual que antes (rama hotfix/X.Y.Z desde main); `cerrar` sirve también para él.
set -euo pipefail

paso=${1:-}
version=${2:-}
uso() { echo "Uso: scripts/liberar.sh preparar|cerrar X.Y.Z" >&2; exit 1; }
falla() { echo "  $*" >&2; exit 1; }
[[ "$paso" =~ ^(preparar|cerrar)$ ]] || uso
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || uso
cd "$(git rev-parse --show-toplevel)"
gh auth status >/dev/null 2>&1 || falla "gh no tiene sesión: gh auth login"
git fetch --quiet --tags origin

anterior=$(git describe --tags --abbrev=0 --match 'v[0-9]*' origin/main)
notas="docs/versiones/v$version.md"

if [ "$paso" = preparar ]; then
  [ -z "$(git status --porcelain --untracked-files=no)" ] || falla "Hay cambios sin guardar: guárdalos o descártalos primero."
  git rev-parse -q --verify "refs/tags/v$version" >/dev/null && falla "La etiqueta v$version ya existe."
  [ "$(printf '%s\n%s\n' "${anterior#v}" "$version" | sort -V | tail -1)" = "$version" ] && [ "${anterior#v}" != "$version" ] \
    || falla "La versión $version no es mayor que la última ($anterior)."

  git switch --quiet -c "release/$version" origin/develop
  viejo=${anterior#v}

  # La versión vive en estos archivos (y en el encabezado del cliente generado).
  sed -i "s|<Version>$viejo</Version>|<Version>$version</Version>|" \
    backend/src/Catastro.Api/Catastro.Api.csproj backend/src/Catastro.Datagen/Catastro.Datagen.csproj
  sed -i "0,/\"version\": \"$viejo\"/s//\"version\": \"$version\"/" apps/web/package.json docs/api/openapi.json
  sed -i "s|\`$viejo\` (\[notas\](docs/versiones/v$viejo.md)|\`$version\` ([notas](docs/versiones/v$version.md)|" README.md
  for f in backend/src/Catastro.Api/Catastro.Api.csproj backend/src/Catastro.Datagen/Catastro.Datagen.csproj \
           apps/web/package.json docs/api/openapi.json README.md; do
    grep -q "$version" "$f" || falla "No pude cambiar la versión en $f: revísalo a mano."
  done
  (cd apps/web && bun install --frozen-lockfile >/dev/null && bun run api:generar >/dev/null)

  desde=$(git log -1 --format=%cI "$anterior")
  prs=$(gh pr list --base develop --state merged --search "merged:>$desde" --limit 300 \
    --json number,title,author --jq '.[] | select(.title | test("^chore: back-merge") | not) | "- \(.title) (#\(.number), \(.author.login))"')
  migraciones=$(git diff --name-only --diff-filter=A "$anterior" HEAD -- db/migrations | sed 's|db/migrations/||; s|\.sql$||')
  num_migraciones=$(printf '%s' "$migraciones" | grep -c . || true)
  {
    echo "# Versión $version"
    echo
    echo "| Dato | Valor |"
    echo "| --- | --- |"
    echo "| Etiqueta | \`v$version\` |"
    echo "| Versión anterior | \`$anterior\` |"
    echo "| Despliegue | Automático desde \`main\` (\`.github/workflows/desplegar.yml\`, ADR-0004). \`make desplegar\` saca un respaldo antes de migrar y no despliega si falla |"
    if [ "$num_migraciones" -gt 0 ]; then
      echo "| Migraciones | $num_migraciones: $(printf '%s\n' "$migraciones" | sed 's/.*/`&`/' | paste -sd, - | sed 's/,/, /g') |"
    else
      echo "| Migraciones | Ninguna |"
    fi
    echo
    echo "## Qué entra"
    echo
    printf '%s\n' "${prs:-- Sin PR nuevos}"
    echo
    echo "## Cómo revertir"
    echo
    echo "Volver a desplegar el SHA de la $anterior (Actions → «Desplegar» → *Run workflow* con \`etiqueta\`). No deshace migraciones: si la API vieja no arranca sobre el esquema nuevo, hay que restaurar el respaldo que \`make desplegar\` saca antes de migrar."
  } > "$notas"

  git add -A backend/src/Catastro.Api/Catastro.Api.csproj backend/src/Catastro.Datagen/Catastro.Datagen.csproj \
    apps/web/package.json docs/api/openapi.json README.md apps/web/src/lib/api "$notas"
  git commit --quiet -m "release: $version"
  if [ "${SIN_SUBIR:-}" = 1 ]; then
    echo "  SIN_SUBIR=1: quedó el commit en release/$version, sin subir ni abrir PR. Notas: $notas"
    exit 0
  fi
  git push --quiet -u origin HEAD
  gh pr create --base main --head "release/$version" --title "release: $version" --body-file "$notas"
  echo
  echo "  Siguiente: espera el CI (gh pr checks --watch), revisa lo que entra (AGENTS.md → «Producción»),"
  echo "  fusiona con «Create a merge commit» (gh pr merge <N> --merge) y luego: scripts/liberar.sh cerrar $version"
  exit 0
fi

# cerrar: el PR a main ya se fusionó (release/X.Y.Z o hotfix/X.Y.Z).
sha=$(gh pr list --base main --state merged --limit 30 \
  --json headRefName,mergeCommit --jq "[.[] | select(.headRefName==\"release/$version\" or .headRefName==\"hotfix/$version\")][0].mergeCommit.oid // empty")
[ -n "$sha" ] || falla "No encuentro el PR de release/$version (o hotfix/$version) fusionado a main."

if git rev-parse -q --verify "refs/tags/v$version" >/dev/null; then
  echo "  La etiqueta v$version ya existe; sigo con lo demás."
else
  git tag -a "v$version" -m "v$version" "$sha"
  git push --quiet origin "v$version"
fi

if ! gh release view "v$version" >/dev/null 2>&1; then
  if git cat-file -e "$sha:$notas" 2>/dev/null; then
    gh release create "v$version" --verify-tag --title "Versión $version" --notes "$(git show "$sha:$notas")"
  else
    gh release create "v$version" --verify-tag --title "Versión $version" --generate-notes
  fi
fi

rama="chore/back-merge-v$version"
if git merge-base --is-ancestor "$sha" origin/develop; then
  echo "  develop ya tiene v$version: no hace falta back-merge."
elif gh pr list --head "$rama" --state open --json number --jq '.[0].number' | grep -q .; then
  echo "  El PR de back-merge ya está abierto."
else
  git push --quiet origin "$sha:refs/heads/$rama"
  gh pr create --base develop --head "$rama" --title "chore: back-merge v$version" \
    --body "Trae a \`develop\` el merge de la v$version en \`main\`. Se fusiona con «Create a merge commit» (\`gh pr merge <N> --merge\`), no con rebase."
fi

echo
echo "  Despliegue: gh run list --workflow desplegar.yml -L 1 (debe terminar en verde)"
echo "  Salud:      curl -fsS https://pakofx.online/api/v1/salud/lista"
