# Guía del equipo: qué cambió y cómo entrar

Estado de la versión 0.6.1 (29 nov 2026). Sirve para las personas y para sus IAs. Detalle: [ERS §14](requerimientos/ERS.md), [ADR-0006](adr/0006-roles-y-flujos-bpmn.md) y [registro de cambios](registro-cambios.md).

> **Producción (https://pakofx.online) tiene esto desde la 0.6.0.** Las cuentas de la sección 2 son solo las locales; las de producción las da Pako por privado.

## 1. Actualizar tu copia local

Con Docker Desktop abierto, en la raíz del repo. En `cmd` de Windows:

```bat
git switch develop
git pull
docker compose -p catastro-local --env-file .env up -d --wait
dotnet run --project backend\src\Catastro.Api -- migrar
set PERMITIR_DEMO=1
dotnet run --project backend\src\Catastro.Api -- demo
cd apps\web && bun install
```

Con `make` (Git Bash, Linux, macOS): `git switch develop && git pull && make up && make migrar && make demo && (cd apps/web && bun install)`.

Si corres la API dentro de Docker (`catastro-local-api-1`), detenla antes o reconstruye su imagen: la versión vieja no conoce los roles nuevos.

Para que `mor@` quede ligada a la notaría de prueba, corre después los datos (si ya los tienes, no se regeneran):

- `cmd`: `for /f "tokens=1,* delims==" %a in ('findstr /b "DATABASE_URL_MIGRACIONES=" .env') do set "%a=%b"`, luego `set PERMITIR_DATOS=1` y `dotnet run --project backend\src\Catastro.Datagen`.
- `make`: `make datos`.

Instalación desde cero: [AGENTS.md](../AGENTS.md), «Levantar en local».

## 2. Cuentas locales

La contraseña de todas es `demo-catastro-2026`. Es pública a propósito: **solo sirve en local y test**, con datos ficticios. Si tu `.env` define `DEMO_CONTRASENA`, las cuentas que crees usan esa.

| Rol | Correo | Segundo factor |
| --- | --- | --- |
| Ciudadano | `ciu@demo.catastro.example` | No |
| Persona moral o notaría | `mor@demo.catastro.example` | No |
| Gestor de casos | `ges@demo.catastro.example` | Sí |
| Autorizador | `aut@demo.catastro.example` | Sí |
| Director | `dir@demo.catastro.example` | Sí |
| Cajero | `caj@demo.catastro.example` | Sí |
| Administrador | `adm@demo.catastro.example` | Sí |

**Segundo factor (TOTP):** la primera vez, la página muestra un QR. Escanéalo con una app autenticadora o copia el secreto, y guárdalo: se pide en cada sesión. Con `make` (necesita `python3`), `make totp CLAVE="EL SECRETO"` da el código sin la app. Si lo pierdes, el Administrador lo reinicia en Usuarios.

**Cuentas viejas en una base local que ya tenías:**

| Antes | Ahora |
| --- | --- |
| `ven@`, `edi@` | Entran igual, como Gestor |
| `not@` | Entra igual, como Persona moral o notaría |
| `ana@` | Bloqueada; el Administrador puede darle otro rol y desbloquearla |

Quien cambió de rol tiene que volver a iniciar sesión.

## 3. Contraseñas y llaves que NO van en git

Este archivo, el repo, los issues y los PR son visibles para más gente y **git no olvida**: una contraseña subida sigue en el historial aunque se borre.

| Qué | Dónde está | Cómo se comparte |
| --- | --- | --- |
| Contraseña de las cuentas de producción | `DEMO_CONTRASENA`, en el `.env` del servidor | Pako, por privado |
| `.env` con llaves de sandbox (Openpay, Resend, R2) | Tu PC, ignorado por git | Pako, por privado |
| Secretos TOTP | La app autenticadora de cada quien | No se comparten |
| Llave de firma | `secrets/`, ignorado por git | No se comparte |

Cada quien genera sus propios `TOTP_LLAVE` y `SESION_SECRETO` con `openssl rand -hex 32`.

## 4. Qué cambió

**Roles.** Ahora son siete:

| Rol | Clave | Antes |
| --- | --- | --- |
| Ciudadano | CIU | Igual |
| Persona moral o notaría | MOR | Notaría y empresas |
| Gestor de casos | GES | Ventanilla y Editor |
| Autorizador | AUT | Nuevo |
| Director | DIR | Igual, pero ya no autoriza altas |
| Cajero | CAJ | Igual |
| Administrador | ADM | Igual |

- **Altas:** las autoriza solo el Autorizador. **Baja, fusión, subdivisión, cambio de propietario y de zona:** solo el Director, que además firma cédulas y constancias.
- Nadie autoriza lo que capturó o trazó. Cada rol tiene permisos prohibidos (`seguridad.fn_permiso_prohibido` y `ReglasAdministracion`, que deben coincidir).
- El Autorizador solo ve trámites de alta.

**Acceso.** Se entra y se recupera la contraseña con correo, CURP o RFC. El enlace de recuperación pide además un código de 6 dígitos del correo (3 envíos, 5 intentos). Las personas físicas y morales usan cuentas separadas, cada una con su correo.

**Registro.** Registrar una persona moral ya no cambia el nombre de alguien del padrón.

**Base de datos.** Migraciones `0030_roles_bpmn.sql` y `0031_codigo_recuperacion.sql`.

## 5. Qué falta

Fases 12 a 16 de [PLAN.md](../PLAN.md): resto de cuentas y persona moral, trámites y cobros, predial y caja, cartografía y valores, y retirar recibos de luz y agua. **Antes de empezar una, pregunta a Pako** para que no la hagan dos personas. No entran el chat ni la asesoría.

## 6. Para las IAs

- Lee [AGENTS.md](../AGENTS.md) primero. Trabaja en local, en una rama desde `develop`, y detente al abrir el PR: Pako lo acepta.
- Los roles `VEN`, `EDI`, `NOT` y `ANA` **ya no existen**: no los uses en código, pruebas ni SQL. En C#: `Rol.Gestor`, `Rol.Autorizador`, `Rol.Moral`.
- La siguiente migración libre es la **0032** (revisa `db/migrations`). Las anteriores no se editan.
- Quién autoriza cada trámite sale de `TipoTramite.QuienAutoriza()`; no lo repitas en otro lado.
- Si la ERS §14 contradice otra sección, manda la 14 en las fases ya cerradas.
- Nunca escribas en git contraseñas de producción, `.env`, llaves ni secretos TOTP. Si te las dan, no las repitas en commits, PR ni documentos.
- No entres a producción ni publiques a `main`.

## 7. Si algo falla

| Síntoma | Solución |
| --- | --- |
| «la migración 9 cambió después de aplicarse» | Tu base se migró con la versión vieja en Windows: `git pull` y vuelve a correr `migrar` |
| `demo` dijo «creado» antes de migrar y ahora «ya existía», pero la cuenta no entra | Después de migrar, en tu base **local**: `DELETE FROM padron.persona p WHERE p.nombres = 'DEMO' AND NOT EXISTS (SELECT 1 FROM seguridad.usuario u WHERE u.persona_id = p.persona_id);` y corre `demo` otra vez |
| Error al entrar o `valor desconocido de Rol` | Código y base de distinta versión: `git pull`, `migrar` y reiniciar la API |
| «Los datos de acceso no coinciden» con `ges@`, `aut@` o `mor@` | Falta crear las cuentas: comando `demo` del paso 1 |
| Cuenta bloqueada temporalmente | Cinco intentos fallidos; espera 15 minutos |
| El Director no puede autorizar un alta | Es correcto: entra con `aut@` |
| No llega el código o el enlace | Sin llaves de Resend en tu `.env` no sale correo |
