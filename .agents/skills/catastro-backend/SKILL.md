---
name: catastro-backend
description: Convenciones del backend del Catastro (C# .NET 10, ASP.NET Core Minimal APIs, Npgsql + Dapper, PostgreSQL 17 + PostGIS, xUnit). Úsala al crear o modificar cualquier cosa bajo backend/ o db/migrations - módulos de dominio, endpoints, transacciones, value objects, errores, RLS, permisos, auditoría, contrato OpenAPI, integraciones (Openpay, R2, correo), PDF con Typst, datos sintéticos o pruebas.
---

# Backend del Catastro

Reglas accionables. El porqué está en `docs/requerimientos/ERS.md` (secciones 4, 9 y 11) y en `docs/adr/` (ADR-0005: el backend pasó de Rust a C# en la v0.4.0).

## Dónde va cada cosa

```
backend/
  global.json                      SDK fijado (el CI usa el mismo: un SDK nuevo trae reglas del analizador nuevas)
  Directory.Build.props            .NET 10, nullable, analizadores latest-recommended, avisos = errores
  Dockerfile                       imagen de staging/producción: API + datagen + Typst 0.15.0
  src/Catastro.Core/               dominio SIN IO
    Valores/                       value objects: Dinero, Curp, Rfc, ClaveCatastral, Correo, Celular, Contrasena
    Compartido.cs                  ids tipados, Rol, Permiso, Actor, Contexto, EnumBd, Paginacion y Pagina<T>
    Errores.cs                     ErrorDominio y sus casos (Validacion, NoEncontrado, Prohibido, Conflicto…)
    Puertos.cs                     IAlmacen/ITransaccion, IColaTrabajo, Trabajo, IReloj, servicios externos
    <Modulo>/                      entidades, máquina de estados (Aplicar/Transicionar), IRepo<Modulo>
  src/Catastro.Api/
    Program.cs                     arranque y comandos (migrar, demo, llave); descubre los módulos solo
    Dominio/IModulo.cs             contrato de un módulo
    Dominio/<Modulo>/              <Modulo>Modulo.cs (rutas), Servicio.cs, Modelo.cs (DTOs)
    Infra/Postgres/Pg.cs           transacción con set_config (RLS) y cola
    Infra/Postgres/<Modulo>.cs     partial class PgTx : IRepo<Modulo>  ← ÚNICO lugar con SQL del módulo
    Infra/                         Argon, Totp, Firma (Ed25519), Archivos (R2), Pdf (Typst), Openpay
    Sesiones/Sesion.cs             cookie → sesión → Contexto; Exigir("recurso:accion:alcance")
    Errores.cs                     excepción → application/problem+json
    Idempotencia.cs                Idempotency-Key
    Auditoria/                     registro de solicitudes (patrón observer)
    Trabajos/Worker.cs             outbox; un IManejadorTrabajo por tipo
    Plantillas/                    plantillas Typst de los PDF, fuentes y logotipo
  src/Catastro.Datagen/            cartografía de INEGI y datos sintéticos (make datos / make sembrar)
  tests/Catastro.Core.Tests/       unitarias del dominio y de datagen
  tests/Catastro.Api.Tests/        unitarias, contrato OpenAPI e Integracion/ contra PostGIS real
```

Módulos: `Cuentas`, `Tramites` (incluye documentos y emisión), `Pagos`, `Recibos`, `Predios`, `Ordenes` (editor, movimientos, cambio de propietario y de zona), `Estadisticas`, `Administracion`, `Verificador`, `Trabajos`, `Salud`.

- Capas: ruta → servicio → repo. Las rutas no tocan SQL; los repos no conocen HTTP.
- Un módulo no llama al repo de otro: lo que cruza dominios lo orquesta el servicio. Lo compartido (abrir orden de trabajo, plazo de oposición) vive en una interfaz común (`IRepoAperturaMovimientos`).
- Lógica pura → `Catastro.Core`, con pruebas. Las interfaces (puertos) las declara el dominio; las implementa `Infra/` y un doble falso en pruebas.
- Los `IRepo…` los implementa la TRANSACCIÓN (`PgTx`), no la conexión: así nadie consulta fuera de la transacción del trámite.
- Todos los repos viven en la misma clase parcial `PgTx`: los métodos llevan el sustantivo (`CrearSesion`, no `Crear`) y los `record` privados de filas el módulo (`FilaPredioFicha`, no `FilaResumen`), o no compila.
- Cada cambio de estado pasa por `Aplicar`/`Transicionar` del módulo en core (quién, separación de funciones y par estado-evento). El repo solo persiste.
- Orden por cambio: migración → core (con pruebas) → repo → servicio → rutas → pruebas de integración → contrato.

## Transacciones: cada trámite, una transacción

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

- `Iniciar` hace `set_config` de `app.usuario_id`, `app.rol` y `app.request_id` (solo dura la transacción). Las lecturas también van en transacción para que RLS aplique.
- **Nada externo con la transacción abierta** (Openpay, R2, correo): se encola con `tx.Encolar(...)` en `auditoria.cola_trabajo` (outbox) y el worker lo ejecuta después del commit.
- Cambios de estado con `SELECT … FOR UPDATE` de la fila antes de validar la transición.
- **Correos**: siempre con la plantilla de `Correos.cs` (logo en línea, HTML + texto, leyenda académica). Solo enlaces e identificadores, jamás CURP, RFC ni datos del predio.
- Prueba obligatoria por trámite: si un paso intermedio falla, nada quedó escrito.

## Value objects

Un dato con reglas es un tipo, no un `string` ni un `double`. Viven en `Catastro.Core/Valores`, con pruebas.

- `Dinero`: no negativo, 2 decimales, `Multiplicar` redondea a centavos, JSON como texto `"969.98"`. **Nunca `double` para dinero**, ni `decimal` suelto en un DTO.
- Constructor que valida (`Nuevo`/`Nueva`) y lanza `ErrorValor`: si el valor existe, es válido. Los DTOs reciben el value object directo; un valor inválido responde 422 con su campo.

## JSON y errores

- JSON en **snake_case** (`Json.Opciones`); enums como texto snake_case; si la BD usa otra etiqueta, `[Etiqueta("CIU")]` y `EnumBd`. Fechas UTC con `Z`.
- Un campo obligatorio que falta responde 422 con `campos: {"<campo>": "Este dato es obligatorio"}`; un campo nullable es opcional.
- Errores `application/problem+json` (RFC 9457) con la extensión `campos`. Se lanzan las excepciones de `Catastro.Core` y `ManejadorErrores` las traduce. Tipos estables: `validacion-fallida`, `no-autenticado`, `prohibido`, `no-encontrado`, `conflicto-estado`, `demasiadas-solicitudes`, `no-disponible`, `interno`. Nunca mensajes de Npgsql ni stacks al cliente.

## Base de datos y RLS

- La app se conecta como `catastro_app`, que NO es dueño de las tablas. El verificador usa `catastro_publico`. El dueño solo migra y siembra.
- Migraciones solo hacia adelante en `db/migrations/`: **una migración aplicada no se edita**, lo nuevo va en la siguiente. Las nuevas se crean con `make migracion NOMBRE=<qué_cambia>` (`AAAAMMDDHHMM_<qué_cambia>.sql`, fecha y hora UTC): así dos PR en paralelo no toman el mismo número. Las de 4 cifras (hasta la 0140) se quedan como están; la prueba `LasMigracionesNuevasLlevanFecha` rechaza una 0141. `catastro-api migrar` lleva la cuenta en `_sqlx_migrations` (SHA-384 del archivo con LF).
- SQL plano con Dapper y parámetros `@nombre`. Nunca concatenar datos del cliente al SQL.
- **UUID v7**: `uuidv7()` en la BD, `Guid.CreateVersion7()` en C#. Las PK internas son `bigint identity`; el UUID es el identificador público.
- Lecturas pesadas por vistas; las materializadas se refrescan con `auditoria.refrescar_vistas(grupo)`. Fechas legales en hora de Coatzacoalcos; lo demás UTC.

## Endpoints y contrato

- REST bajo `/api/v1`, recursos en español y plural. Cada endpoint exige su permiso (`s.Exigir("tramite:emitir:todos")`) y tiene prueba de autorización por cada rol que lo usa.
- `Idempotency-Key` en todo lo que cobra o emite (`Idempotencia.UnaVez`).
- **`docs/api/openapi.json` es el contrato.** La prueba `CadaOperacionCoincideConElContrato` compara cada operación de la API (ruta, método, `operationId` con `.WithName`, respuestas y campos) contra ese archivo. Un endpoint nuevo o cambiado se describe en el contrato en el mismo PR, y la web regenera su cliente con `make openapi` (orval). Swagger UI en `/api/v1/docs`.

## Integraciones

- Openpay SOLO sandbox. Webhook con Basic Auth, re-consulta el cargo antes de cambiar estados, idempotente por `transaction_id`. Nunca se guardan datos de tarjeta. En pruebas, `PASARELA=falsa`.
- Firmas Ed25519 sobre la carga canónica; llave privada fuera de la BD (`FIRMA_LLAVE_PRIVADA_PATH`).
- PDF con el CLI de Typst 0.15.0 (`TYPST_BIN` o la imagen Docker); datos en `datos.json` y QR en `qr.svg`.
- Archivos en R2; en pruebas, `ARCHIVOS=memoria`.

## Registros y salud

- Solo identificadores: nunca CURP, RFC, nombres, correos, teléfonos ni tokens en un log.
- `/api/v1/salud` no toca nada; `/api/v1/salud/lista` verifica la BD. Ninguno consulta Openpay.

## Pruebas

- Integración en `tests/Catastro.Api.Tests/Integracion/<Modulo>Pruebas.cs` con `[Trait("Category", "Integracion")]`, contra PostGIS real. Helpers en `Escenario`: `Usuario`, `Sesion`, `ClienteCon(api, Rol.X)`, `CurpUnica`, `Predio`, `AsignarClave`, `Sql`.
- Corren como `Production` (`ApiDePrueba`): ASP.NET se porta distinto en `Development`.
- El nombre lleva el RF: `Rf_Vin_02_CiudadanoNoVePrediosAjenos`.

```
make up AMBIENTE=test && set -a && . ./.env.test && set +a
cd backend && dotnet run --project src/Catastro.Api -- migrar
dotnet format --verify-no-changes && dotnet build && dotnet test     # antes de cada commit
```

## Antipatrones

| No hagas | Por qué |
| --- | --- |
| SQL fuera de `Infra/Postgres/` | Un solo lugar por módulo |
| Un trámite repartido en varias transacciones | Cada trámite es una sola transacción |
| Llamar a Openpay/R2/correo con la transacción abierta | Se encola en `cola_trabajo` (outbox) |
| `string`/`double` para CURP, RFC, clave o dinero | Value object de `Catastro.Core` |
| Consultar sin `Iniciar` | Sin `set_config`, RLS no aplica |
| Conectar la app con el dueño de las tablas | RLS no aplica al dueño |
| Editar una migración aplicada | Se agrega la siguiente |
| `Guid.NewGuid()` o `gen_random_uuid()` | Todo UUID es v7 |
| Cambiar un estado con un `UPDATE` directo | Pasa por `Aplicar`/`Transicionar` del dominio |
| Endpoint que no está en `docs/api/openapi.json` | La web genera su cliente del contrato |
| Health check que llama a Openpay | Una caída del proveedor tumba el contenedor |
