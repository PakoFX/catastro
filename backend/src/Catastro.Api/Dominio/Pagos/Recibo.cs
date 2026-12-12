using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Trabajos;
using Catastro.Core;
using Catastro.Core.Pagos;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;

namespace Catastro.Api.Dominio.Pagos;

/// <summary>
/// Recibo oficial firmado de un cargo completado (RF-PAG-06). Portado de dominio/pagos/recibo.rs:
/// genera el PDF con Typst, lo firma con Ed25519, lo sube y lo registra. Idempotente por pago.
/// </summary>
public sealed partial class EmisorRecibos(PgSistema pg, IFirmador firmador, IArchivos archivos, Typst typst, Configuracion config, ILogger<EmisorRecibos> log)
{
    public async Task<ReciboEmitido> Emitir(PagoId pago, CancellationToken ct = default) =>
        await EmitirSiCorresponde(pago, ct) ?? throw new NoEncontrado("pago completado");

    internal async Task<ReciboEmitido?> EmitirSiCorresponde(PagoId pago, CancellationToken ct)
    {
        var ctx = Contexto.Sistema();
        DatosRecibo datos;
        string folio;
        (short Id, UsuarioId Titular) llave;
        await using (var tx = await pg.Iniciar(ctx, ct))
        {
            var estado = await tx.BloquearEstadoPago(pago, ct);
            if (await tx.ReciboDePago(pago, ct) is { } ya)
            {
                return ya;
            }
            if (estado == "refunded")
            {
                return null;
            }
            datos = await tx.DatosRecibo(pago, ct) ?? throw new NoEncontrado("pago completado");
            llave = await tx.LlaveVigente(firmador.Kid, ct) ?? throw new ErrorInfra($"la llave {firmador.Kid} no está vigente en seguridad.llave_firma");
            folio = await tx.ReservarFolioRecibo(ct);
            await tx.Confirmar(ct);
        }

        var uuid = Guid.CreateVersion7();
        var url = $"{config.UrlPublica.TrimEnd('/')}/v/{uuid}";
        var impreso = DatosParaPdf(datos, folio, url, firmador.Kid);
        var bytes = await typst.Recibo(impreso, ct);
        var sha = SHA256.HashData(bytes);
        var carga = new CargaFirmada(uuid, "recibo_oficial", folio, datos.Clave, Convert.ToHexStringLower(sha), null, firmador.Kid);
        var firma = await firmador.Firmar(carga.Canonica(), ct);
        var pdfLlave = $"emitidos/recibos/{uuid}.pdf";
        await archivos.Guardar(pdfLlave, "application/pdf", bytes, ct);

        await using var tx2 = await pg.Iniciar(ctx, ct);
        if (!await tx2.GuardarRecibo(pago, datos.TramiteId, datos.PredioId, uuid, folio, TipoRecibo(datos.TipoTramite), pdfLlave, sha, carga, firma, llave.Id, llave.Titular, ct))
        {
            // Otra corrida emitió el recibo o el cargo se devolvió mientras se generaba el PDF.
            if (await tx2.ReciboDePago(pago, ct) is { } existente)
            {
                return existente;
            }
            if (await tx2.BloquearEstadoPago(pago, ct) == "refunded")
            {
                return null;
            }
            throw new NoEncontrado("recibo");
        }
        // #770: con el recibo ya guardado se avisa del pago: el predial termina con él; lo demás sigue su curso.
        await tx2.Encolar(new AvisarTramite(datos.TramiteId, datos.TipoTramite == TipoTramite.Predial ? EstadoTramite.Emitido : EstadoTramite.Pagado), null, ct);
        await tx2.Confirmar(ct);
        Emitido(log, folio, pago.Valor);
        return new ReciboEmitido(folio, uuid, pdfLlave, false);
    }

    /// <summary>El predial es un impuesto; lo demás que se cobra son derechos (#645).</summary>
    internal static string TipoRecibo(TipoTramite tipo) =>
        tipo == TipoTramite.Predial ? "Impuesto predial" : "Derechos catastrales";

    internal static JsonObject DatosParaPdf(DatosRecibo datos, string folio, string url, string kid)
    {
        var pagado = datos.PagadoEn.ToOffset(Tramites.EmisorDocumentos.HoraLocal);
        return new JsonObject
        {
            ["folio"] = folio,
            ["tipo_recibo"] = TipoRecibo(datos.TipoTramite),
            ["ejercicio"] = pagado.ToString("yyyy", CultureInfo.InvariantCulture),
            ["fecha"] = pagado.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
            ["tramite"] = datos.TramiteFolio,
            ["total"] = datos.Total.ToString(),
            ["subtotal"] = datos.Total.ToString(),
            ["impuestos"] = ImpuestoPago.ParaPdf(datos.TipoTramite),
            ["estado"] = "Pagado",
            ["clave"] = datos.Clave ?? "—",
            ["contribuyente"] = datos.Contribuyente,
            ["curp"] = datos.Curp ?? "—",
            ["domicilio"] = datos.Direccion is { } d ? $"{d}, Coatzacoalcos, Ver." : "—",
            ["conceptos"] = new JsonArray([.. datos.Conceptos.Select(c => (JsonNode)new JsonObject
            {
                ["descripcion"] = c.Descripcion,
                ["clave"] = c.Clave,
                ["importe"] = c.Importe.ToString(),
                ["desglose_predial"] = c.DesglosePredial is { } d ? DatosPdf.Objeto(DesglosePredialPago.De(d)) : null,
            })]),
            ["con_letra"] = datos.Total.ConLetra(),
            ["forma_pago"] = datos.Metodo.FormaPagoSat(),
            ["operacion"] = datos.OpenpayId,
            ["autorizacion"] = datos.Autorizacion ?? "—",
            ["observaciones"] = $"Ampara el trámite {datos.TramiteFolio}.",
            ["url_verificacion"] = url,
            ["kid"] = kid,
        };
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "recibo oficial emitido {Folio} (pago {Pago})")]
    private static partial void Emitido(ILogger log, string folio, long pago);
}

/// <summary>Trabajo <c>emitir_recibo</c>: lo encola la conciliación al completarse un pago.</summary>
public sealed class ManejadorEmitirRecibo(EmisorRecibos emisor) : IManejadorTrabajo
{
    public string Tipo => "emitir_recibo";

    public Task Ejecutar(Trabajo trabajo, CancellationToken ct) =>
        emisor.EmitirSiCorresponde(((EmitirRecibo)trabajo).PagoId, ct);
}

/// <summary>Trabajo <c>consultar_cargo</c>: lo encola el webhook; re-consulta a Openpay y aplica.</summary>
public sealed class ManejadorConsultarCargo(ServicioPagos pagos) : IManejadorTrabajo
{
    public string Tipo => "consultar_cargo";

    public Task Ejecutar(Trabajo trabajo, CancellationToken ct) =>
        pagos.ConciliarCargo(Contexto.Sistema(), ((ConsultarCargo)trabajo).OpenpayId, ct);
}

/// <summary>Trabajo <c>conciliar</c>: conciliación diaria (se agenda sola la siguiente).</summary>
public sealed class ManejadorConciliar(ServicioPagos pagos) : IManejadorTrabajo
{
    public string Tipo => "conciliar";

    public Task Ejecutar(Trabajo trabajo, CancellationToken ct) => pagos.ConciliacionDiaria(Contexto.Sistema(), comoSistema: true, ct);
}
