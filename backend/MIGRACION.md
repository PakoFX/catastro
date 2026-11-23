# Migración del backend a C#

Plan de trabajo de la migración de `crates/` (Rust) a `backend/` (C# .NET 10). La decisión y su porqué están en `docs/adr/0005-migracion-backend-csharp.md`. **Si eres un agente (Claude, Codex, Gemini), lee este archivo completo antes de tocar `backend/`.**

## Referencia

`INVENTARIO-RUST.md` (generado por Gemini y revisado): por módulo, endpoints, permisos, consultas, trabajos que encola y dependencias de core; además las trampas de compatibilidad byte a byte (firma Ed25519, TOTP con AES-GCM, Argon2, cookie, idempotencia, QR) y las pruebas de Rust por archivo. Úsalo como mapa, pero ante cualquier duda manda el código de Rust.

## Ramas

```
develop ──> feature/migracion-csharp          rama de integración de la migración (no se despliega)
                ├── feature/cs-cuentas        una rama por módulo; sale de feature/migracion-csharp
                ├── feature/cs-predios        y vuelve a ella por PR (squash)
                └── …
```

- Antes de empezar un módulo: `git switch feature/migracion-csharp && git pull && git switch -c feature/cs-<modulo>`.
- PR siempre hacia `feature/migracion-csharp`, **nunca** hacia `develop` ni `main`. Solo `main` despliega a producción.
- Mantén tu rama al día: `git fetch && git rebase origin/feature/migracion-csharp` antes de abrir el PR.
- CI (`.github/workflows/ci-csharp.yml`) corre formato, compilación, pruebas unitarias y de integración en cada push a `feature/cs-*`.

## Reparto

Cada módulo es de UNA persona. Si necesitas algo del módulo de otro, pídelo; no lo edites.

| Módulo | Responsable | Rust de origen | Estado |
| --- | --- | --- | --- |
| Base compartida (errores, roles, sesión, RLS, auditoría, idempotencia, worker, migrador) | Pako | `core/src/{compartido,puertos}.rs`, `api/src/{app,error,sesion,idempotencia,trabajos,config}.rs`, `api/src/auditoria/` | ✅ hecho |
| Value objects (`Dinero`, CURP, RFC, clave catastral, correo, celular, contraseña) | Pako | `core/src/valores/` | ✅ hecho |
| `cuentas`: registro, login, verificación, recuperación, TOTP (AES-GCM), Argon2, correos (Resend), demo | Pako | `api/src/dominio/cuentas`, `core/src/cuentas.rs`, `infra/{argon,totp,resend}.rs`, `correos.rs`, `demo.rs` | ✅ hecho |
| `tramites`: solicitud, bandeja, detalle, cancelar, expediente, firmar, regresar, documento emitido | Pako | `api/src/dominio/tramites`, `core/src/{tramites,documentos,emision}.rs`, `infra/{archivos,r2}.rs` | ✅ hecho |
| `emision`: worker que genera y firma la cédula/constancia (Ed25519, Typst), aviso por correo, comando `llave` | Pako | `dominio/tramites/emision.rs`, `core/src/firmas.rs`, `infra/{firma,pdf}.rs` | ✅ hecho |
| `pagos`: Openpay, webhook, recibo oficial, conciliación | Pako | `api/src/dominio/pagos`, `core/src/pagos.rs`, `infra/openpay.rs` | ✅ hecho |
| `verificador`: QR público | Pako | `api/src/dominio/verificador.rs` | ✅ hecho |
| `trabajos`: administración de la cola | Pako | `api/src/dominio/trabajos`, `core/src/trabajos.rs` | ✅ hecho |
| `predios`: mis predios, ficha, búsqueda, vinculación, teselas MVT | Amigo | `api/src/dominio/predios`, `core/src/{predios,propiedad}.rs`, `infra/postgres/{predios,propiedad}.rs` |✅ hecho (`propiedad` va con `ordenes`, que usa sus rutas) |
| `ordenes`: alta en línea, editor cartográfico, fusión/subdivisión, baja, cambio de zona y de propietario | Amigo | `api/src/dominio/ordenes`, `core/src/ordenes.rs`, `infra/postgres/ordenes.rs` | ✅ hecho (con `propiedad`) |
| `recibos`: luz, agua y predial por vivienda; archivos de convenio | Amigo | `api/src/dominio/recibos`, `core/src/recibos.rs`, `infra/postgres/recibos_servicio.rs` |✅ hecho |
| `estadisticas`: cobertura por colonia y calle, CSV | Amigo | `api/src/dominio/estadisticas`, `core/src/estadisticas.rs` | ✅ hecho |
| `administracion`: usuarios, roles y permisos, tarifas, catálogos, bitácora, panel | Amigo (lo terminó Pako) | `api/src/dominio/administracion`, `core/src/{administracion,catalogos}.rs`, `infra/postgres/{administracion,catalogos}.rs` | ✅ hecho |

**Para `ordenes`:** abrir la orden de trabajo y el plazo de oposición al aprobar un expediente ya existe en `IRepoAperturaMovimientos` (Core/Tramites/Tramites.cs, SQL en Infra/Postgres/Tramites.cs). Reutilízalo; no lo dupliques en tu repo.

**PDF:** `Infra/Pdf.cs` (`Typst`) compila las plantillas de `Plantillas/` con el CLI de Typst 0.15.0: `TYPST_BIN` o, si no, Docker con `ghcr.io/typst/typst:0.15.0`. Estadísticas tiene ya `Typst.Estadisticas(datos)`.

**Para todos:** `Escenario.Predio(persona)` crea un predio (sin geometría) con su propietario, y `Escenario.AsignarClave(predioId)` le pone clave y geometría (y crea el municipio si falta), y `Escenario.Sql(...)` corre SQL de preparación como dueño. No hace falta `datagen`.

**Para `administracion`:** el alta de personal (RF-ADM-01) ya existe como `ServicioCuentas.AltaPersonal` (Dominio/Cuentas/Servicio.cs); la ruta de administración solo la llama.

Orden sugerido para el amigo: `estadisticas` (el más chico, sirve para aprender el patrón) → `predios` → `recibos` → `administracion` → `ordenes`. No depende de nada de Pako: las pruebas crean usuarios y sesiones con `Escenario` sin pasar por el login.

Cuando un módulo se fusione, cambia su estado a ✅ en esta tabla en el mismo PR.

## Dónde va cada cosa

```
backend/
  Directory.Build.props            .NET 10, nullable, analizadores, avisos = errores
  src/Catastro.Core/               dominio SIN IO (= crates/core)
    Valores/                       value objects
    Compartido.cs                  ids tipados, Rol, Permiso, Actor, Contexto, EnumBd, Paginacion
                                   (lo que pide el cliente; 422 fuera de rango) y Pagina<T> ({elementos, total})
    Errores.cs                     ErrorDominio y sus casos (Validacion, NoEncontrado, Prohibido…)
    Puertos.cs                     IAlmacen/ITransaccion, IColaTrabajo, Trabajo, IReloj, servicios externos
    <Modulo>/                      entidades, máquina de estados, IRepo<Modulo>
  src/Catastro.Api/                (= crates/api)
    Program.cs                     arranque; descubre los módulos solo (no se edita para agregar uno)
    Dominio/IModulo.cs             contrato de un módulo
    Dominio/<Modulo>/              <Modulo>Modulo.cs (rutas), Servicio.cs, Modelo.cs (DTOs)
    Infra/Postgres/Pg.cs           transacción con set_config (RLS) y cola
    Infra/Postgres/<Modulo>.cs     partial class PgTx : IRepo<Modulo>  ← ÚNICO lugar con SQL del módulo
    Sesiones/Sesion.cs             cookie → sesión → Contexto; Exigir("recurso:accion:alcance")
    Errores.cs                     excepción → application/problem+json
    Idempotencia.cs                Idempotency-Key
    Auditoria/                     registro de solicitudes (observer)
    Trabajos/Worker.cs             outbox; IManejadorTrabajo por tipo
  tests/Catastro.Core.Tests/       unitarias del dominio (portadas de los #[cfg(test)] de Rust)
  tests/Catastro.Api.Tests/        unitarias + Integracion/ contra PostGIS real
```

Cada módulo toca SOLO sus archivos: `Core/<Modulo>/`, `Api/Dominio/<Modulo>/`, `Api/Infra/Postgres/<Modulo>.cs` y sus pruebas. Así no hay conflictos. Si un cambio a la base compartida es necesario, va en un PR chico aparte y se avisa.

## Cómo portar un módulo

1. **Lee el Rust completo** del módulo (tabla de arriba) y sus pruebas en `crates/api/tests/`.
2. **Core**: tipos, máquina de estados (`aplicar`/`transicionar`) y la interfaz `IRepo<Modulo>`. Porta sus pruebas unitarias con los MISMOS casos.
3. **Repo**: `public sealed partial class PgTx : IRepo<Modulo>` en `Infra/Postgres/<Modulo>.cs`. Copia el SQL de Rust; cambia `$1` por `@nombre`. Los nombres de método llevan el sustantivo (`CrearSesion`, no `Crear`) porque todos los repos viven en la misma clase. Por lo mismo, los `record` privados de filas llevan el módulo en el nombre (`FilaPredioFicha`, no `FilaResumen`): dos archivos con el mismo nombre de fila no compilan.
4. **Servicio**: genérico sobre lo que usa, una transacción por trámite:
   ```csharp
   public static async Task<Ficha> Ficha<TTx>(IAlmacen<TTx> almacen, Contexto ctx, Guid predio, CancellationToken ct)
       where TTx : ITransaccion, IRepoPredios
   {
       await using var tx = await almacen.Iniciar(ctx, ct);   // BEGIN + set_config (RLS)
       var f = await tx.FichaPredio(predio, ct) ?? throw new NoEncontrado("predio");
       await tx.Confirmar(ct);                                 // una excepción antes = ROLLBACK
       return f;
   }
   ```
5. **Rutas**: una clase `<Modulo>Modulo : IModulo` con `Mapear(RouteGroupBuilder api)`. Misma ruta, método, `operationId` (`.WithName`) y tag que en `docs/api/openapi.json`. La sesión se pide como parámetro: `(Sesion s, Pg pg, …) => { s.Exigir("predio:leer:propios"); … }`.
6. **Pruebas de integración** en `tests/Catastro.Api.Tests/Integracion/<Modulo>Pruebas.cs`, con el RF en el nombre, usando `Escenario.ClienteCon(api, Rol.X)`. Porta los casos de `crates/api/tests/<modulo>.rs`.
7. Todo en verde antes del commit (ver abajo).

## Reglas que no se negocian (las mismas que en Rust)

- JSON en **snake_case** (ya configurado en `Json.Opciones`). Enums como texto snake_case; si la BD usa otra etiqueta, `[Etiqueta("CIU")]` y `EnumBd`.
- **Dinero** siempre `Dinero`, nunca `double` ni `decimal` suelto en DTOs. Viaja como texto `"969.98"`.
- **Nada de SQL fuera de `Infra/Postgres/`**. Nada de consultas fuera de una transacción abierta con `Iniciar` (si no, RLS no aplica).
- **Nada externo con la transacción abierta**: correo, Openpay, R2 se encolan con `tx.Encolar(...)` y los ejecuta el worker.
- **UUID v7**: `Guid.CreateVersion7()`; en la BD, `uuidv7()`.
- **Errores**: lanza las excepciones de `Catastro.Core` (`Validacion`, `NoEncontrado`, `Prohibido`, `Conflicto`, `TransicionInvalida`…). El middleware las convierte en `problem+json`. Nunca devuelvas mensajes de Npgsql al cliente.
- **Registros**: solo identificadores. Nunca CURP, RFC, nombres, correos ni tokens en un log.
- Nombres en **español**, como la BD y el Rust.
- `Idempotency-Key` en todo lo que cobra o emite (`Idempotencia.UnaVez`).

## Comandos

```
make up AMBIENTE=test                                              # PostGIS de pruebas en :5433
set -a; . ./.env.test; set +a                                      # variables de la base de pruebas
cd backend
dotnet run --project src/Catastro.Api -- migrar                    # aplica db/migrations (compatible con sqlx)
dotnet build                                                       # avisos = errores
dotnet format                                                      # formato (CI exige --verify-no-changes)
dotnet test                                                        # unitarias + integración
dotnet test --filter "Category!=Integracion"                       # solo unitarias (sin base)
dotnet run --project src/Catastro.Api                              # API en API_DIRECCION; Swagger en /api/v1/docs
```

SDK: .NET 10.0.301 o más nuevo (`backend/global.json`; el CI usa exactamente esa versión para que las reglas del analizador sean las mismas). En Windows, `git config core.symlinks true` antes de clonar. `.gitattributes` fuerza LF en `*.sh` y `*.sql`: si `infra/postgres/00_roles.sh` tiene CRLF, el contenedor no crea los roles.

## Antes de cada commit

```
dotnet format --verify-no-changes && dotnet build && dotnet test
```

Conventional Commits en español con el alcance del módulo: `feat(predios): porta la ficha del predio a C#`.

## Avance

La prueba `CadaOperacionDeCSharpCoincideConElContratoDeRust` compara cada operación de C# con `docs/api/openapi.json`: misma ruta, `operationId`, códigos de respuesta y campos de entrada y salida. Imprime el avance:

```
dotnet test --filter CadaOperacion --logger "console;verbosity=detailed"
```

## Corte a producción

- Imagen: `backend/Dockerfile` (API en C#, `catastro-datagen` en Rust para `make sembrar` y Typst 0.15.0). `desplegar.yml` y `infra/docker-compose.despliegue.yml` ya apuntan a ella; el `Makefile` corre la API local con `dotnet`.
- Migraciones: `catastro-api migrar` usa la misma tabla `_sqlx_migrations`; en la base de producción no aplica nada nuevo.
- Ensayo en local (`make desplegar` y `make sembrar AMBIENTE=staging`): 29 migraciones desde cero, usuarios demo, llave, cartografía, login, Martin, Caddy y PDF con Typst dentro del contenedor.
- Lo que destapó el ensayo: fuera de `Development`, ASP.NET devolvía un 400 vacío ante un cuerpo inválido. Ahora `ThrowOnBadRequest` está activo y las pruebas corren con `UseEnvironment("Production")`.
- Regreso: Actions → *Desplegar* → *Run workflow* con `etiqueta = 8f2d6c38a2ce4271af423828197b997a5c88db7c` (la última imagen de Rust, v0.3.1). La base no cambia, así que el regreso es inmediato.
- `crates/` se queda en el repo hasta que C# lleve un tiempo estable en producción; después se borra en un PR aparte.
