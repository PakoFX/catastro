Closes #

## Qué cambia

-

## Cómo se probó

- [ ] `make check` (formato, compilación, unitarias y web)
- [ ] `make test` (integración contra PostGIS), si toca backend o migraciones
- [ ] e2e de las pantallas tocadas, si toca la web
- [ ] Si cambia la API: `docs/api/openapi.json` y `make openapi`

## Si se revierte

- No toca datos. <!-- o: qué queda escrito en la base y cómo se limpia -->

Se fusiona con **«Rebase and merge»** cuando los dos checks del CI están en verde.
