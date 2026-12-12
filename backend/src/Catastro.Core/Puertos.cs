using System.Text.Json.Serialization;
using Catastro.Core.Valores;

namespace Catastro.Core.Puertos;

// ---------------------------------------------------------------------
// Unidad de trabajo: cada trámite, una transacción.
//
// Los repositorios de cada módulo (IRepoTramites, IRepoPagos…) viven en su módulo y
// los implementa la MISMA transacción (PgTx, clase parcial: un archivo por módulo).
// Un caso de uso pide justo los que usa con restricciones genéricas:
//
//   async Task<Folio> SolicitarCedula<TTx>(IAlmacen<TTx> almacen, Contexto ctx, …)
//       where TTx : ITransaccion, IRepoTramites, IRepoPredios, IColaTrabajo
//   {
//       await using var tx = await almacen.Iniciar(ctx);   // BEGIN + set_config (RLS, bitácora)
//       …                                                  // todo el trámite con tx
//       await tx.Confirmar();                              // COMMIT; una excepción antes = ROLLBACK
//   }
// ---------------------------------------------------------------------

/// <summary>Abre transacciones. En la API: el pool de Postgres.</summary>
public interface IAlmacen<TTx> where TTx : ITransaccion
{
    /// <summary><c>BEGIN</c> y fija <c>app.usuario_id</c>, <c>app.rol</c> y <c>app.request_id</c> para RLS y bitácora.</summary>
    Task<TTx> Iniciar(Contexto ctx, CancellationToken ct = default);
}

/// <summary>Una transacción abierta. Desecharla sin <see cref="Confirmar"/> hace ROLLBACK.</summary>
public interface ITransaccion : IAsyncDisposable
{
    Task Confirmar(CancellationToken ct = default);
}

/// <summary>
/// Outbox: lo externo (correo, Openpay, PDF) se encola DENTRO de la transacción y el worker
/// lo ejecuta después del commit (<c>auditoria.cola_trabajo</c>).
/// </summary>
public interface IColaTrabajo
{
    Task Encolar(Trabajo trabajo, DateTimeOffset? ejecutarEn = null, CancellationToken ct = default);
}

/// <summary>
/// Trabajos en segundo plano. Se guardan como JSON en <c>cola_trabajo.payload</c> con el MISMO
/// formato que la API de Rust (<c>{"tipo": "enviar_correo", …}</c>), para que ambos workers
/// entiendan la cola durante la migración.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "tipo")]
[JsonDerivedType(typeof(EnviarCorreo), "enviar_correo")]
[JsonDerivedType(typeof(ValidarDocumento), "validar_documento")]
[JsonDerivedType(typeof(ConsultarCargo), "consultar_cargo")]
[JsonDerivedType(typeof(EmitirDocumento), "emitir_documento")]
[JsonDerivedType(typeof(EmitirAcuse), "emitir_acuse")]
[JsonDerivedType(typeof(VencerDocumento), "vencer_documento")]
[JsonDerivedType(typeof(VencerObservaciones), "vencer_observaciones")]
[JsonDerivedType(typeof(VencerDiferencia), "vencer_diferencia")]
[JsonDerivedType(typeof(Vencimientos), "vencimientos")]
[JsonDerivedType(typeof(Conciliar), "conciliar")]
[JsonDerivedType(typeof(EmitirRecibo), "emitir_recibo")]
[JsonDerivedType(typeof(AvisarTramite), "avisar_tramite")]
[JsonDerivedType(typeof(AvisarCaso), "avisar_caso")]
[JsonDerivedType(typeof(AvisarReciboCancelado), "avisar_recibo_cancelado")]
[JsonDerivedType(typeof(AvisarDevolucion), "avisar_devolucion")]
[JsonDerivedType(typeof(DevolverCargo), "devolver_cargo")]
[JsonDerivedType(typeof(RefrescarAdeudos), "refrescar_adeudos")]
[JsonDerivedType(typeof(RefrescarServicios), "refrescar_servicios")]
[JsonDerivedType(typeof(RepartirCasos), "repartir_casos")]
[JsonDerivedType(typeof(LimpiarArchivo), "limpiar_archivo")]
[JsonDerivedType(typeof(ConsultarCurp), "consultar_curp")]
public abstract record Trabajo;

/// <summary>Solo identificadores y enlaces: nunca CURP, RFC ni datos del predio.</summary>
public sealed record EnviarCorreo(Correo Para, string Asunto, string Html, string Texto = "") : Trabajo
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ClaveEnvio { get; init; }
}

/// <summary>Validación automática de un documento (RF-DOC-03).</summary>
public sealed record ValidarDocumento(DocumentoId DocumentoId) : Trabajo;

/// <summary>Re-consulta a Openpay antes de cambiar estados (webhook sin firma).</summary>
public sealed record ConsultarCargo(string OpenpayId) : Trabajo;

/// <summary>Generar, firmar y guardar el PDF del trámite (RF-TRA-05, RF-43).</summary>
public sealed record EmitirDocumento(TramiteId TramiteId) : Trabajo;

/// <summary>Generar, firmar y guardar el acuse de recibo de la solicitud (RF-TRA-03, RF-43).</summary>
public sealed record EmitirAcuse(TramiteId TramiteId) : Trabajo;

/// <summary>
/// DIO-5: revisa si un documento con vigencia ya venció. Lo encola el registro del documento para el día siguiente
/// a su vigencia; si todavía no toca, se vuelve a programar.
/// </summary>
public sealed record VencerDocumento(DocumentoId DocumentoId) : Trabajo;

/// <summary>
/// DIO-5: revisa si un trámite en observaciones agotó sus 15 días hábiles para corregir. Lo encola la entrada a
/// observaciones; si todavía no toca, se vuelve a programar para el día siguiente al límite.
/// </summary>
public sealed record VencerObservaciones(TramiteId TramiteId) : Trabajo;

/// <summary>#490 (RF-MOV-08): revisa si el alta pagó la diferencia en sus 15 días hábiles; si no, vence.</summary>
public sealed record VencerDiferencia(TramiteId TramiteId) : Trabajo;

/// <summary>Vencimientos diarios: órdenes, documentos, plazos de observaciones.</summary>
public sealed record Vencimientos : Trabajo;

/// <summary>Conciliación diaria contra Openpay (RF-PAG-07); se agenda sola cada día.</summary>
public sealed record Conciliar : Trabajo;

/// <summary>RF-CAS-05: reparte lo que nadie tomó en un día hábil; cada corrida agenda la siguiente.</summary>
public sealed record RepartirCasos : Trabajo;

/// <summary>Recibo oficial firmado de un cargo completado (RF-PAG-06).</summary>
public sealed record EmitirRecibo(PagoId PagoId) : Trabajo;

/// <summary>Correo al solicitante: su trámite llegó a <paramref name="Estado"/>. Solo ids; el worker arma el mensaje.</summary>
public sealed record AvisarTramite(TramiteId TramiteId, Tramites.EstadoTramite Estado) : Trabajo;

/// <summary>#683: correo al Gestor que recibe un caso y al que lo pierde. Lo encola la base (0120).</summary>
public sealed record AvisarCaso(long MovimientoId) : Trabajo;

/// <summary>Tras aprobar servicios o zonas, las estadísticas se recalculan (RF-VAL-01).</summary>
public sealed record RefrescarServicios : Trabajo;

/// <summary>Tras abonar predial, los saldos de la ficha se recalculan.</summary>
public sealed record RefrescarAdeudos : Trabajo;

/// <summary>Devuelve en Openpay un cobro cuya devolución ya se pidió (RF-MOV-08).</summary>
public sealed record DevolverCargo(PagoId PagoId) : Trabajo;

/// <summary>Aviso al solicitante: se canceló el recibo oficial de su trámite. Solo el id; el correo se busca al enviar.</summary>
public sealed record AvisarReciboCancelado(long ReciboId) : Trabajo;

public sealed record AvisarDevolucion(PagoId PagoId) : Trabajo;

/// <summary>
/// Se encola antes de subir un archivo: si al correr ninguna fila usa <paramref name="Llave"/> (la carga
/// falló o la API se cayó a la mitad), el worker borra el objeto. Si la carga terminó, no hace nada.
/// </summary>
public sealed record LimpiarArchivo(string Llave) : Trabajo;

/// <summary>
/// RF-CTA-05: confirma con RENAPO (vía proveedor) la CURP que declaró la cuenta <paramref name="UsuarioId"/>
/// al registrarse. Solo el id: la CURP y el nombre se leen al correr.
/// </summary>
public sealed record ConsultarCurp(long UsuarioId) : Trabajo;

// ---------------------------------------------------------------------
// Reloj y aleatoriedad: fuera del dominio para que las pruebas sean deterministas.
// ---------------------------------------------------------------------

public interface IReloj
{
    DateTimeOffset Ahora();

    /// <summary>
    /// Fecha legal en Coatzacoalcos (America/Mexico_City). Desde 2022 no hay horario de verano: UTC−6 fijo.
    /// </summary>
    DateOnly Hoy() => DateOnly.FromDateTime(Ahora().UtcDateTime.AddHours(-6));
}

public interface IAleatorio
{
    /// <summary>Token de un solo uso, url-safe, ≥ 256 bits (verificación, recuperación).</summary>
    string Token();

    /// <summary>Código numérico de 6 dígitos para el celular (RF-CTA-04).</summary>
    string Codigo6();

    /// <summary>Bytes aleatorios (retos/llaves efimeras).</summary>
    byte[] Bytes(int n) => System.Security.Cryptography.RandomNumberGenerator.GetBytes(n);
}

// ---------------------------------------------------------------------
// Servicios externos (cada uno con su implementación real y un falso).
// Los de pagos (IPasarelaPago) los declara el módulo de pagos.
// ---------------------------------------------------------------------

/// <summary>Argon2id (RF-CTA-03). Es CPU pesado: la implementación lo corre fuera del hilo de la petición.</summary>
public interface IHashContrasenas
{
    Task<string> Hashear(Contrasena contrasena);

    Task<bool> Verificar(Contrasena contrasena, string hash);
}

/// <summary>
/// Qué dijo RENAPO de una CURP (RF-CTA-05). <see cref="Clave"/> es el valor que se guarda en
/// <c>seguridad.consulta_curp.resultado</c>.
/// </summary>
public abstract record RespuestaRenapo(string Clave)
{
    /// <summary>Existe, está vigente y el nombre coincide con el declarado.</summary>
    public sealed record Coincide() : RespuestaRenapo("coincide");

    /// <summary>Existe, pero el nombre no coincide (o solo en parte): lo decide el Gestor.</summary>
    public sealed record NombreDistinto() : RespuestaRenapo("nombre_distinto");

    /// <summary>RENAPO no la tiene: la CURP es inventada o tiene un error.</summary>
    public sealed record NoEncontrada() : RespuestaRenapo("no_encontrada");

    /// <summary>Existió, pero está dada de baja (defunción o sustituida por otra).</summary>
    public sealed record DadaDeBaja() : RespuestaRenapo("dada_de_baja");

    /// <summary>¿Impide probar la identidad? Solo lo que RENAPO niega; un nombre distinto lo decide una persona.</summary>
    public bool Rechaza => this is NoEncontrada or DadaDeBaja;
}

/// <summary>
/// RENAPO vía proveedor (RF-CTA-05, ERS §9.1). Un timeout o una falla del proveedor es excepción,
/// nunca «no existe»: la cola reintenta y, si se agota, la CURP queda sin confirmar para revisión manual.
/// </summary>
public interface IValidadorCurp
{
    /// <summary>Nombre del proveedor que se guarda con cada consulta (<c>didit</c>, <c>falso</c>).</summary>
    string Proveedor { get; }

    Task<ConsultaRenapo> Consultar(Curp curp, string nombreDeclarado, CancellationToken ct = default);
}

/// <param name="Respuesta">Lo que dijo RENAPO.</param>
/// <param name="RequestId">Id de la consulta en el proveedor, para rastrearla.</param>
/// <param name="Crudo">La respuesta del proveedor tal cual, para <c>tramites.validacion_externa</c>.</param>
public sealed record ConsultaRenapo(RespuestaRenapo Respuesta, string? RequestId, string Crudo);

/// <summary>Correo transaccional: Resend (ADR-0002).</summary>
public interface ICorreos
{
    Task Enviar(EnviarCorreo mensaje, CancellationToken ct = default);
}

/// <summary>Archivos: Cloudflare R2 vía API S3 (ADR-0001).</summary>
public interface IAlmacenamiento
{
    /// <summary>URL firmada para que el navegador suba directo al bucket.</summary>
    Task<string> UrlSubida(string llave, string mime, TimeSpan vigencia, CancellationToken ct = default);

    Task<string> UrlDescarga(string llave, TimeSpan vigencia, CancellationToken ct = default);

    /// <summary>Para lo que genera el servidor (PDF emitidos).</summary>
    Task Guardar(string llave, string mime, byte[] datos, CancellationToken ct = default);
}

/// <summary>Firma Ed25519 sobre JSON canónico (RF-43). La llave privada vive fuera de la BD.</summary>
public interface IFirmador
{
    /// <summary>Identificador de la llave (<c>seguridad.llave_firma</c>).</summary>
    string Kid { get; }

    Task<byte[]> Firmar(byte[] cargaCanonica, CancellationToken ct = default);
}
