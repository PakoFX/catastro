using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Trabajos;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;

namespace Catastro.Api.Dominio.Tramites;

/// <summary>
/// Worker: genera, firma, sube y registra el acuse de recibo de una solicitud de cédula o constancia
/// (RF-TRA-03, RF-43, RF-44). Mismo camino que el recibo oficial: lo encola la solicitud y lo firma la llave
/// del sistema. Idempotente por trámite: si ya hay acuse, lo devuelve.
/// </summary>
public sealed partial class EmisorAcuses(PgSistema pg, IFirmador firmador, IArchivos archivos, Typst typst, Configuracion config, ILogger<EmisorAcuses> log)
{
    private static readonly string[] Meses =
        ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    public async Task<AcuseTramite> Emitir(TramiteId tramite, CancellationToken ct = default)
    {
        var ctx = Contexto.Sistema();
        DatosAcuse datos;
        IReadOnlyList<Requisito> requisitos;
        IReadOnlyList<DocumentoExpediente> vigentes;
        (short Id, UsuarioId Titular) llave;
        await using (var tx = await pg.Iniciar(ctx, ct))
        {
            if (await tx.AcuseDelTramite(tramite, ct) is { } ya)
            {
                return ya;
            }
            datos = await tx.DatosAcuse(tramite, ct) ?? throw new NoEncontrado("trámite");
            (requisitos, vigentes) = await tx.Expediente(datos.TramiteFolio, ct);
            llave = await tx.LlaveVigente(firmador.Kid, ct) ?? throw new ErrorInfra($"la llave {firmador.Kid} no está vigente en seguridad.llave_firma");
            await tx.Confirmar(ct);
        }

        var folio = Acuses.Folio(datos.TramiteFolio);
        var uuid = Guid.CreateVersion7();
        var url = $"{config.UrlPublica.TrimEnd('/')}/v/{uuid}";
        var bytes = await typst.Acuse(Formato(datos, requisitos, folio, url, firmador.Kid, vigentes), ct);
        var sha = SHA256.HashData(bytes);
        var carga = new CargaFirmada(uuid, "acuse", folio, datos.Clave, Convert.ToHexStringLower(sha), null, firmador.Kid);
        var firma = await firmador.Firmar(carga.Canonica(), ct);
        var pdfLlave = $"emitidos/acuses/{uuid}.pdf";
        await archivos.Guardar(pdfLlave, "application/pdf", bytes, ct);

        await using var tx2 = await pg.Iniciar(ctx, ct);
        if (!await tx2.GuardarAcuse(tramite, datos.PredioId, uuid, folio, pdfLlave, sha, carga, firma, llave.Id, llave.Titular, ct))
        {
            // Otra corrida ganó: el PDF subido queda huérfano (igual que en la cédula y el recibo).
            return await tx2.AcuseDelTramite(tramite, ct) ?? throw new NoEncontrado("acuse");
        }
        await tx2.Confirmar(ct);
        Emitido(log, folio, tramite.Valor);
        return new AcuseTramite(folio, uuid, pdfLlave);
    }

    /// <summary>Lo que imprime <c>acuse.typ</c>, todo ya en texto.</summary>
    internal static JsonObject Formato(DatosAcuse d, IReadOnlyList<Requisito> requisitos, string folio, string url, string kid, IReadOnlyList<DocumentoExpediente>? vigentes = null)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(requisitos);
        var recibido = d.FechaSolicitud.ToOffset(EmisorDocumentos.HoraLocal);
        return new JsonObject
        {
            ["folio"] = folio,
            ["ejercicio"] = recibido.Year.ToString(CultureInfo.InvariantCulture),
            ["tramite"] = d.TramiteFolio,
            ["tipo"] = Nombre(d.Tipo),
            ["recibido"] = $"{Fecha(recibido.Day, recibido.Month, recibido.Year)}, {recibido.ToString("HH:mm", CultureInfo.InvariantCulture)} h",
            ["fecha_limite"] = Fecha(d.FechaLimite.Day, d.FechaLimite.Month, d.FechaLimite.Year),
            ["plazo"] = $"{DiasHabiles.PlazoTramite} días hábiles a partir de la solicitud. El plazo cuenta solo días hábiles: no cuenta sábados, domingos ni días inhábiles.",
            ["solicitante"] = d.Solicitante,
            ["identificador"] = d.Identificador ?? "—",
            ["titular"] = d.Titular,
            ["clave"] = d.Clave ?? "Sin clave asignada",
            ["ubicacion"] = Ubicacion(d.Direccion, d.Colonia),
            ["requisitos"] = new JsonArray([.. requisitos.Select(r => (JsonNode)new JsonObject
            {
                ["nombre"] = r.Nombre,
                ["estado"] = vigentes?.FirstOrDefault(doc => doc.Clave == r.Clave)?.Estado switch
                {
                    null => "Sin anexar",
                    EstadoDocumento.Pendiente => "Anexado, sin enviar",
                    EstadoDocumento.Rechazado => "Rechazado",
                    EstadoDocumento.Vencido => "Vencido",
                    EstadoDocumento.AprobadoAutomatico or EstadoDocumento.AprobadoManual => "Aprobado",
                    _ => "En revisión",
                },
                ["se_pide"] = r.Obligatorio ? "Obligatorio" : r.Condicion is { Length: > 0 } c ? $"Opcional: {c}" : "Opcional",
            })]),
            ["url_verificacion"] = url,
            ["kid"] = kid,
        };
    }

    private static string Nombre(TipoTramite t) => t switch
    {
        TipoTramite.Cedula => "Cédula catastral",
        TipoTramite.NoAdeudo => "Constancia de no adeudo",
        TipoTramite.Alta => "Alta de predio",
        TipoTramite.CambioPropietario => "Cambio de propietario",
        TipoTramite.Fusion => "Fusión de predios",
        TipoTramite.Subdivision => "Subdivisión de predio",
        TipoTramite.Baja => "Baja de predio",
        _ => t.Texto(),
    };

    private static string Fecha(int dia, int mes, int anio) => $"{dia} de {Meses[mes - 1]} de {anio}";

    private static string Ubicacion(string? direccion, string? colonia) =>
        (direccion, colonia) switch
        {
            (null, null) => "—",
            ({ } dir, null) => $"{dir}, Coatzacoalcos, Ver.",
            (null, { } col) => $"Col. {col}, Coatzacoalcos, Ver.",
            ({ } dir, { } col) => $"{dir}, Col. {col}, Coatzacoalcos, Ver.",
        };

    [LoggerMessage(Level = LogLevel.Information, Message = "acuse emitido {Folio} (trámite {Tramite})")]
    private static partial void Emitido(ILogger log, string folio, long tramite);
}

/// <summary>Trabajo <c>emitir_acuse</c>: lo encola toda solicitud que lleva acuse (RF-TRA-03, <see cref="Acuses.LlevaAcuse"/>).</summary>
public sealed class ManejadorEmitirAcuse(EmisorAcuses emisor) : IManejadorTrabajo
{
    public string Tipo => "emitir_acuse";

    public Task Ejecutar(Trabajo trabajo, CancellationToken ct) => emisor.Emitir(((EmitirAcuse)trabajo).TramiteId, ct);
}
