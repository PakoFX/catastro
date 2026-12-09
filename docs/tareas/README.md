# Tareas del equipo por módulo

Cada persona tiene su lista de tareas, con lo que falta de sus módulos según la ERS y las fallas que encontró el equipo. Cómo se usa (tomar, terminar y reportar): skill `catastro-tareas` (`.agents/skills/catastro-tareas/SKILL.md`).

| Persona | Lista |
| --- | --- |
| Kat | [kat.md](kat.md) |
| César | [cesar.md](cesar.md) |
| Eve | [eve.md](eve.md) |
| Diony | [diony.md](diony.md) |
| Miguel | [miguel.md](miguel.md) |
| Jessica | [jessica.md](jessica.md) |
| Pako | [pako.md](pako.md) |
| De todos | [equipo.md](equipo.md) |

## Quién lleva cada módulo

| Módulo (ERS) | Qué abarca | Backend | Pantallas | Dueño |
| --- | --- | --- | --- | --- |
| **Portal y pantallas** | Todo lo visual de **todas** las pantallas, del ciudadano y del personal: diseño, acomodo, botones, responsive, estados vacíos y de carga, textos, accesibilidad; portada, Ayuda y fichas de servicios | — | `apps/web/src/routes/**`, `components/**`, `styles/theme.css` | **Kat** |
| Cuentas y acceso (RF-CTA) | Registro, inicio de sesión, recuperación, segundo factor (TOTP), e.firma del personal; registro de persona moral (RF-MOR-01, RF-MOR-02) | `Dominio/Cuentas` | `_publico/{registro,ingreso,recuperar,restablecer,segundo-factor,verificar-correo}` | **César** |
| Administración y bitácora (RF-ADM, RF-ROL) | Usuarios, roles y permisos, catálogos, tarifas, trabajos en segundo plano, bitácora | `Dominio/Administracion`, `Dominio/Catalogos`, `Dominio/Trabajos` | `personal/{usuarios,roles,bitacora,catalogos,tarifas,trabajos,identidades}` | **César** |
| Vinculación de predios (RF-VIN) | Ligar predios a una cuenta, copropiedad, folio del recibo, validar identidad | `Dominio/Predios` | `_mapa/mis-predios`, `components/predios` | **Eve** |
| Movimientos catastrales (RF-MOV, RF-MOR-03 a 05) | Altas, bajas, fusiones, subdivisiones, cambio de propietario con oposición, historial del predio, predios de terceros (notarías, cartas poder) | `Dominio/Ordenes`, `Dominio/Predios` | `personal/ordenes`, `components/predios` | **Eve** |
| Trámites (RF-TRA) | Cédula y constancia de no adeudo: folio, plazos, seguimiento, cancelación, correos | `Dominio/Tramites` | `_publico/mis-tramites`, `components/tramites` | **Diony** |
| Documentos y validación (RF-DOC) | Expediente de cada trámite, requisitos, revisión de la INE | `Dominio/Tramites` | `components/tramites` (expediente) | **Diony** |
| Casos / bandeja (RF-CAS) | Bandeja del Gestor, reparto, reasignación, captura y firma de la cédula | `Dominio/Tramites` (casos) | `personal/bandeja`, `CapturaCedula`, `FirmaDirector` | **Miguel** |
| Pagos (RF-PAG, RF-COB) | Tarjeta, SPEI y tienda (Openpay), conciliación, predial, desglose, cobros propuestos | `Dominio/Pagos`, `Dominio/Recibos`, `Dominio/Verificador` | `_publico/recibos`, `personal/{conciliacion,webhooks}`, `_publico/v.$uuid` | **Jessica** |
| Mapa (RF-MAP) | Mapa del ciudadano, visor del personal, 3D, buscador, teselas | `Dominio/Predios` (teselas), Martin | `_mapa`, `personal/visor-catastral`, `components/mapa` | **Pako** |
| Editor cartográfico (RF-EDI) | Dibujar, importar y corregir predios | `Dominio/Ordenes` | `personal/ordenes/$id`, `components/editor` | **Pako** |
| Valores (RF-VAL) | Zonas, manzanas, servicios y valores del suelo: GES propone, DIR aprueba | `Dominio/Catalogos/Valores.cs` | `personal/valores` | **Pako** |
| Estadísticas (RF-EST) | Adeudo, recaudación y trámites, también sobre el mapa | `Dominio/Estadisticas` | `personal/estadisticas` | **Pako** |
| Despliegue y carga | Servidor, despliegue, respaldos, pruebas de estrés (k6) | `docker-compose.yml`, `.github/workflows` | — | **Pako** |

**Lo visual es de Kat y la lógica es del área dueña.** Si Kat rediseña Mis predios, la lógica sigue siendo de Eve. Antes de tocar el mismo archivo, se ponen de acuerdo.
