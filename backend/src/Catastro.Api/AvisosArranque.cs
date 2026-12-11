namespace Catastro.Api;

/// <summary>
/// Al arrancar, deja en el log si falta algo que hace que un pago «no termine» sin dar error: la llave de firma
/// (sin ella no se emiten recibos ni cédulas), la contraseña del webhook de Openpay (sin ella cada aviso se
/// rechaza con 401) o el worker (sin él la cola no se procesa). Solo nombres de variables, nunca sus valores.
/// </summary>
public static partial class AvisosArranque
{
    private static readonly string[] VariablesFirma = ["FIRMA_LLAVE_PRIVADA_PATH", "FIRMA_KID"];

    public static void Revisar(Func<string, string?> leer, Func<string, bool> existe, Configuracion config, ILogger log)
    {
        ArgumentNullException.ThrowIfNull(leer);
        ArgumentNullException.ThrowIfNull(existe);
        ArgumentNullException.ThrowIfNull(config);
        bool Falta(string n) => leer(n) is not { Length: > 0 };

        // Misma condición que LlaveLocal.DesdeEntorno, que decide si se registran los emisores.
        var faltan = VariablesFirma.Where(Falta).ToList();
        if (faltan.Count > 0)
        {
            SinFirma(log, string.Join(", ", faltan));
        }
        else if (!existe(Infra.LlaveLocal.Resolver(leer("FIRMA_LLAVE_PRIVADA_PATH")!)))
        {
            SinArchivoFirma(log);
        }
        else
        {
            FirmaLista(log);
        }

        if (config.WebhookOpenpay is null)
        {
            SinWebhook(log);
        }
        else
        {
            WebhookListo(log);
        }

        if (leer("WORKER") == "0")
        {
            WorkerApagado(log);
        }
        else
        {
            WorkerEncendido(log);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "firma: faltan {Variables}. No se emitirán recibos oficiales ni cédulas: sus trabajos se quedan en la cola y el ciudadano espera su recibo sin que llegue")]
    private static partial void SinFirma(ILogger log, string variables);

    [LoggerMessage(Level = LogLevel.Warning, Message = "firma: FIRMA_LLAVE_PRIVADA_PATH apunta a un archivo que no existe (ni desde la raíz del repo). No se emitirán recibos oficiales ni cédulas: sus trabajos se quedan en la cola. En local, `make llave` la crea")]
    private static partial void SinArchivoFirma(ILogger log);

    [LoggerMessage(Level = LogLevel.Information, Message = "firma: llave lista; se emiten recibos y cédulas")]
    private static partial void FirmaLista(ILogger log);

    [LoggerMessage(Level = LogLevel.Warning, Message = "webhook de Openpay: faltan OPENPAY_WEBHOOK_USER u OPENPAY_WEBHOOK_PASSWORD; cada aviso se rechaza con 401 (los pagos solo se confirman al volver del 3D Secure, con «Ya pagué» o en la conciliación diaria)")]
    private static partial void SinWebhook(ILogger log);

    [LoggerMessage(Level = LogLevel.Information, Message = "webhook de Openpay: con Basic Auth")]
    private static partial void WebhookListo(ILogger log);

    [LoggerMessage(Level = LogLevel.Warning, Message = "worker APAGADO (WORKER=0): la cola no se procesa; no salen correos ni recibos y los avisos de Openpay no se re-consultan")]
    private static partial void WorkerApagado(ILogger log);

    [LoggerMessage(Level = LogLevel.Information, Message = "worker: encendido")]
    private static partial void WorkerEncendido(ILogger log);
}
