# ADR-0003 · Git Flow como metodología de ramas

**Estado:** aceptada · 13 nov 2026 · sustituye la regla «trunk-based» de `AGENTS.md`

## Contexto

Con 7 personas trabajando en paralelo, `main` recibía cada PR en cuanto se fusionaba y quedaban ramas colgadas después de los merges. Se necesita una rama de integración donde se junte el trabajo antes de liberar, y que `main` sea siempre una versión entregable.

## Decisión

Se adopta **Git Flow**:

| Rama | Sale de | Entra a | Para qué |
| --- | --- | --- | --- |
| `main` | — | — | Solo versiones liberadas, cada merge con etiqueta `vX.Y.Z` |
| `develop` | `main` | — | Integración: aquí llega todo lo terminado |
| `feature/<RF>-<tema>` | `develop` | `develop` | Un requisito o fase (`feature/RF-PAG-06-recibo`) |
| `bugfix/<tema>` | `develop` | `develop` | Error encontrado en `develop` |
| `release/X.Y.Z` | `develop` | `main` y `develop` | Congelar una entrega: solo correcciones, versión y notas |
| `hotfix/X.Y.Z` | `main` | `main` y `develop` | Error urgente en una versión liberada |

Reglas:

- Nadie hace push directo a `main` ni a `develop`: todo entra por PR con CI/pruebas en verde y una revisión. *Actualización 2026-12-11: ya no se exige revisión humana; basta el CI en verde. Hacia `main`, la IA de quien despliega revisa migraciones, contrato y lo que entra (AGENTS.md, «Producción»).*
- `feature/*` y `bugfix/*` se fusionan a `develop` con **squash** (un commit Conventional por PR). *Actualización 2026-11-25 (#70): desde entonces con «Rebase and merge»; cada commit llega por separado y debe pasar las pruebas solo.*
- `release/*` y `hotfix/*` se fusionan a `main` con **merge commit** (sin squash), se etiqueta `vX.Y.Z` en `main` y se regresa el mismo merge a `develop`.
- La rama se borra al fusionarse (local y remota).
- Versionado semántico: una fase de `PLAN.md` cerrada = versión menor; un hotfix = parche.

## Consecuencias

- `main` deja de ser la base de los PR del día a día; la base es `develop`.
- Hay que hacer el «back-merge» de cada release/hotfix a `develop` para no perder correcciones.
- Hay más ramas vivas, pero de vida corta; las fusionadas se borran siempre.
