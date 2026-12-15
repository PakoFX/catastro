using Catastro.Core.Pagos;

namespace Catastro.Api.Infra;

/// <summary>
/// Decide qué pasarela usa la API y lo deja en el log (Program.cs la resuelve al arrancar). Nunca escribe las
/// llaves, solo los nombres de las variables que faltan o el motivo por el que no se aceptaron.
/// <list type="bullet">
/// <item><c>PASARELA=falsa</c>: el doble, aunque haya llaves (pruebas).</item>
/// <item>Falta <c>OPENPAY_BASE_URL</c>, <c>OPENPAY_MERCHANT_ID</c> u <c>OPENPAY_PRIVATE_KEY</c>: el doble, con un aviso.</item>
/// <item>Las tres están pero alguna no tiene el formato esperado: <see cref="PasarelaNoConfigurada"/>. Las rutas de
/// pago siguen respondiendo y solo cobrar o re-consultar un cargo da 503, en lugar de un 500 en todas.</item>
/// </list>
/// </summary>
public static partial class ElegirPasarela
{
    public static readonly IReadOnlyList<string> Variables = ["OPENPAY_BASE_URL", "OPENPAY_MERCHANT_ID", "OPENPAY_PRIVATE_KEY"];

    public static IPasarelaPago Desde(Func<string, string?> leer, ILoggerFactory logs, string ambiente)
    {
        ArgumentNullException.ThrowIfNull(leer);
        ArgumentNullException.ThrowIfNull(logs);
        var log = logs.CreateLogger(typeof(ElegirPasarela));
        PasarelaFalsa Falsa()
        {
            // Los despliegues usan Production. Activar la opción no cambia la selección de pasarela.
            var completar = leer("PASARELA_COMPLETAR") == "1"
                && (string.Equals(ambiente, Environments.Development, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ambiente, "Test", StringComparison.OrdinalIgnoreCase));
            if (completar)
            {
                DemoActivada(log);
            }
            return new PasarelaFalsa { CompletarReferenciasAlCrear = completar };
        }
        if (leer("PASARELA") == "falsa")
        {
            FalsaForzada(log);
            return Falsa();
        }
        string? V(string n) => leer(n) is { Length: > 0 } v ? v : null;
        var faltan = Variables.Where(n => V(n) is null).ToList();
        if (faltan.Count > 0)
        {
            FalsaPorFaltantes(log, string.Join(", ", faltan));
            return Falsa();
        }
        try
        {
            var openpay = Openpay.Nuevo(V("OPENPAY_BASE_URL")!, V("OPENPAY_MERCHANT_ID")!, V("OPENPAY_PRIVATE_KEY")!, logs.CreateLogger<Openpay>());
            Real(log, Openpay.HostSandbox);
            return openpay;
        }
        catch (InvalidOperationException e)
        {
            // Los mensajes de Openpay.Nuevo nombran la variable, nunca su valor.
            MalConfigurada(log, e.Message);
            return new PasarelaNoConfigurada(e.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "pasarela de pago: Openpay real en {Host}")]
    private static partial void Real(ILogger log, string host);

    [LoggerMessage(Level = LogLevel.Warning, Message = "pasarela de pago: FALSA porque PASARELA=falsa. Ningún cargo llega a Openpay")]
    private static partial void FalsaForzada(ILogger log);

    [LoggerMessage(Level = LogLevel.Warning, Message = "pasarela de pago: FALSA porque faltan {Variables}. Ningún cargo llega a Openpay")]
    private static partial void FalsaPorFaltantes(ILogger log, string variables);

    [LoggerMessage(Level = LogLevel.Warning, Message = "modo de demostración de pagos: los cargos nuevos de SPEI y tienda se completan al crearse")]
    private static partial void DemoActivada(ILogger log);

    [LoggerMessage(Level = LogLevel.Error, Message = "pasarela de pago: Openpay mal configurado ({Motivo}). Cobrar y verificar pagos responde 503 hasta corregir OPENPAY_*")]
    private static partial void MalConfigurada(ILogger log, string motivo);
}

/// <summary>
/// Pasarela cuando <c>OPENPAY_*</c> trae un formato inválido. Un cobro falla antes de la red y
/// la consulta indica indisponibilidad. El motivo de configuración se registra al arrancar.
/// </summary>
internal sealed class CargoNoEnviado(Exception? interno = null) : Exception("El cargo no se envió a Openpay.", interno);

public sealed class PasarelaNoConfigurada(string motivo) : IPasarelaPago
{
    public string Motivo { get; } = motivo;

    public Task<CargoPasarela> CrearCargo(SolicitudCargo solicitud, CancellationToken ct = default) => throw new CargoNoEnviado();

    public Task<CargoPasarela> ConsultarCargo(string openpayId, CancellationToken ct = default) => throw Error();
    public Task<CargoListado?> BuscarCargoPorOrden(string orderId, CancellationToken ct = default) => throw Error();

    public Task<IReadOnlyList<CargoListado>> ListarCargos(DateOnly desde, DateOnly hasta, CancellationToken ct = default) => throw Error();

    public Task<CargoPasarela> Devolver(string openpayId, CancellationToken ct = default) => throw Error();

    private NoDisponible Error() => new(new InvalidOperationException($"pasarela de pago mal configurada: {Motivo}"));
}
