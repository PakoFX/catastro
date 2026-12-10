using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using QRCoder;

namespace Catastro.Api.Infra;

/// <summary>
/// PDF de los documentos con el CLI de Typst 0.15.0 (la misma versión que la API de Rust usaba embebida,
/// así el diseño sale igual). Las plantillas son las de crates/api/plantillas sin cambios: en Rust los
/// datos llegaban por <c>sys.inputs</c>; el CLI solo pasa texto, así que aquí se escriben en
/// <c>datos.json</c> (y el QR en <c>qr.svg</c>) y se cambia la línea <c>#import sys: inputs as d</c>.
///
/// Modos: <c>TYPST_BIN</c> (ruta del ejecutable; en la imagen de producción) o, si no hay, Docker con la
/// imagen oficial <c>ghcr.io/typst/typst:0.15.0</c> (local y CI).
/// </summary>
public sealed partial class Typst(ILogger<Typst> log)
{
    public const string Imagen = "ghcr.io/typst/typst:0.15.0";

    private static readonly string Plantillas = Path.Combine(AppContext.BaseDirectory, "Plantillas");

    /// <summary>Cédula (<c>cedula.typ</c>) desde sus datos de formato; el QR sale de <c>url_verificacion</c>.</summary>
    public Task<byte[]> Cedula(JsonObject datos, CancellationToken ct = default) =>
        Compilar("cedula.typ", datos, Texto(datos, "url_verificacion"), ct);

    /// <summary>Constancia de no adeudo (<c>no_adeudo.typ</c>).</summary>
    public Task<byte[]> NoAdeudo(JsonObject datos, CancellationToken ct = default) =>
        Compilar("no_adeudo.typ", datos, Texto(datos, "url_verificacion"), ct);

    /// <summary>Acuse de recibo de la solicitud (<c>acuse.typ</c>, RF-TRA-03).</summary>
    public Task<byte[]> Acuse(JsonObject datos, CancellationToken ct = default) =>
        Compilar("acuse.typ", datos, Texto(datos, "url_verificacion"), ct);

    /// <summary>Recibo oficial (<c>recibo.typ</c>).</summary>
    public Task<byte[]> Recibo(JsonObject datos, CancellationToken ct = default) =>
        Compilar("recibo.typ", datos, Texto(datos, "url_verificacion"), ct);

    /// <summary>Orden de pago (<c>orden_pago.typ</c>): el QR lleva a <c>url_pago</c>.</summary>
    public Task<byte[]> OrdenPago(JsonObject datos, CancellationToken ct = default) =>
        Compilar("orden_pago.typ", datos, datos["url_pago"]?.GetValue<string>(), ct);

    /// <summary>Reporte de servicios por colonia (<c>estadisticas.typ</c>), sin QR.</summary>
    public Task<byte[]> Estadisticas(JsonObject datos, CancellationToken ct = default) =>
        Compilar("estadisticas.typ", datos, null, ct);

    /// <summary>Reporte de adeudo, recaudación o trámites, sin QR.</summary>
    public Task<byte[]> ReporteEstadisticas(JsonObject datos, CancellationToken ct = default) =>
        Compilar("reporte-estadisticas.typ", datos, null, ct);

    private static string Texto(JsonObject d, string campo) => d[campo]?.GetValue<string>() ?? "";

    /// <summary>QR en SVG sin zona de silencio (como el crate qrcode, nivel de corrección M).</summary>
    public static string QrSvg(string url)
    {
        using var g = new QRCodeGenerator();
        using var datos = g.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
        return new SvgQRCode(datos).GetGraphic(4, "#000000", "#ffffff", drawQuietZones: false);
    }

    private async Task<byte[]> Compilar(string plantilla, JsonObject datos, string? urlQr, CancellationToken ct)
    {
        var dir = Directory.CreateTempSubdirectory("catastro-typst-");
        try
        {
            foreach (var archivo in Directory.EnumerateFiles(Plantillas, "*", SearchOption.AllDirectories))
            {
                var destino = Path.Combine(dir.FullName, Path.GetRelativePath(Plantillas, archivo));
                Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
                File.Copy(archivo, destino);
            }
            var entrada = urlQr is null
                ? "#let d = json(\"datos.json\")"
                : "#let d = json(\"datos.json\") + (qr: read(\"qr.svg\", encoding: none))";
            var principal = (await File.ReadAllTextAsync(Path.Combine(Plantillas, plantilla), ct))
                .Replace("#import sys: inputs as d", entrada, StringComparison.Ordinal);
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "principal.typ"), principal, ct);
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "datos.json"), datos.ToJsonString(), ct);
            if (urlQr is not null)
            {
                await File.WriteAllTextAsync(Path.Combine(dir.FullName, "qr.svg"), QrSvg(urlQr), ct);
            }

            var bin = Environment.GetEnvironmentVariable("TYPST_BIN");
            var (programa, args, raiz) = string.IsNullOrEmpty(bin)
                ? ("docker", new List<string> { "run", "--rm", "-v", $"{dir.FullName}:/trabajo", Imagen }, "/trabajo")
                : (bin, new List<string>(), dir.FullName);
            args.AddRange(["compile", "--root", raiz, "--font-path", $"{raiz}/fuentes", "--ignore-system-fonts",
                $"{raiz}/principal.typ", $"{raiz}/salida.pdf"]);
            var inicio = new ProcessStartInfo(programa) { RedirectStandardError = true, RedirectStandardOutput = true };
            args.ForEach(inicio.ArgumentList.Add);
            using var p = Process.Start(inicio) ?? throw new InvalidOperationException($"no se pudo ejecutar {programa}");
            var error = await p.StandardError.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            if (p.ExitCode != 0)
            {
                FalloTypst(log, plantilla, error);
                throw new InvalidOperationException($"typst no pudo generar {plantilla}");
            }
            return await File.ReadAllBytesAsync(Path.Combine(dir.FullName, "salida.pdf"), ct);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "typst falló con {Plantilla}: {Error}")]
    private static partial void FalloTypst(ILogger log, string plantilla, string error);
}

/// <summary>Atajo para armar los datos de las plantillas (todo texto, como en Rust).</summary>
public static class DatosPdf
{
    public static JsonObject Objeto(object datos) =>
        JsonSerializer.SerializeToNode(datos, Json.Opciones)?.AsObject() ?? throw new ArgumentException("no es un objeto", nameof(datos));
}
