using System.Text.Json.Nodes;
using Catastro.Api.Dominio.Pagos;
using Catastro.Api.Infra;
using Catastro.Core;
using Catastro.Core.Pagos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Microsoft.Extensions.Logging.Abstractions;

namespace Catastro.Api.Tests.Tramites;

/// <summary>
/// Portadas de los #[cfg(test)] de infra/pdf.rs: las plantillas Typst generan un PDF con los mismos datos.
/// Usan Docker (imagen ghcr.io/typst/typst:0.15.0) o TYPST_BIN. <c>GUARDAR_PDF_DIR</c> deja los PDF para verlos.
/// </summary>
[Trait("Category", "Integracion")]
public class PdfPruebas
{
    private static readonly Typst Motor = new(NullLogger<Typst>.Instance);

    private static JsonObject Comunes() => new()
    {
        ["ejercicio"] = "2026",
        ["fecha"] = "12/11/2026",
        ["vigente_hasta"] = "10/02/2027",
        ["lugar_fecha"] = "Coatzacoalcos, Ver., 12 de noviembre de 2026",
        ["tramite"] = "CAT-2026-000131",
        ["titular"] = "Ana Pérez García",
        ["curp"] = "PEGA900101MVZRRN09",
        ["domicilio"] = "Hidalgo 214, Col. Centro, C.P. 96400, Coatzacoalcos, Ver.",
        ["superficie"] = "200.00 m²",
        ["tipo_registro"] = "Privado",
        ["kid"] = "dev-2026-01",
        ["url_verificacion"] = "http://localhost:5173/v/01a1d405-582f-7a5c-aa4b-0cc1dec0070d",
    };

    private static JsonObject Con(JsonObject extra)
    {
        var b = Comunes();
        foreach (var (k, v) in extra.ToList())
        {
            extra.Remove(k);
            b[k] = v;
        }
        return b;
    }

    private static void Guardar(string nombre, byte[] pdf)
    {
        if (Environment.GetEnvironmentVariable("GUARDAR_PDF_DIR") is { Length: > 0 } dir)
        {
            File.WriteAllBytes(Path.Combine(dir, nombre), pdf);
        }
    }

    [Fact]
    public async Task GeneraCedulaYConstancia()
    {
        var cedula = Con(new JsonObject
        {
            ["folio"] = "CED-2026-000123",
            ["clave"] = new JsonArray(
                new JsonArray("Z.CAT", "01"), new JsonArray("MPIO", "040"), new JsonArray("LOC", "0001"), new JsonArray("REG", "01"),
                new JsonArray("MANZ", "001"), new JsonArray("LOTE", "001"), new JsonArray("NIV", "00"), new JsonArray("DEPTO", "00"),
                new JsonArray("D.V.", "7")),
            ["motivo"] = "Actualización de la información catastral, a instancia del propietario",
            ["apellido_paterno"] = "PÉREZ",
            ["apellido_materno"] = "GARCÍA",
            ["nombres"] = "ANA",
            ["destino"] = "Habitacional",
            ["calle"] = "Hidalgo 214",
            ["colonia"] = "Centro",
            ["codigo_postal"] = "96400",
            ["tipo_predio"] = "Urbano",
            ["tipo_suelo"] = "No aplica (urbano)",
            ["tipo_avaluo"] = "Catastral",
            ["coeficientes"] = "Frente 1.00 · Profundidad 1.00",
            ["construcciones"] = new JsonArray(new JsonObject
            {
                ["tipo"] = "Habitacional media (HMB)",
                ["estado"] = "B",
                ["terminacion"] = "C",
                ["anio"] = "2008",
                ["demerito"] = "0.82",
                ["area"] = "75.00 m²",
            }),
            ["valor_terreno"] = "$300,000.00",
            ["valor_construcciones"] = "$112,500.00",
            ["valor_total"] = "$412,500.00",
            ["fundamento"] = "Ley de Catastro del Estado de Veracruz, Arts. 5 fracc. XXVII, 6 inciso q y 24. Valor determinado desde el 12/11/2026.",
        });
        var pdf = await Motor.Cedula(cedula);
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5), StringComparison.Ordinal);
        Guardar("cedula.pdf", pdf);

        var constancia = Con(new JsonObject
        {
            ["folio"] = "NAD-2026-000088",
            ["clave"] = "0104000101001001000007",
            ["recibo"] = "REC-2026-0000459",
            ["vigente_hasta"] = "11/01/2027",
            ["hace_constar"] = "Que, de acuerdo con el padrón de contribuyentes del impuesto predial, el predio descrito no presenta adeudos del impuesto predial ni de derechos municipales al día 12 de noviembre de 2026.",
            ["periodos"] = new JsonArray(new JsonObject
            {
                ["ejercicio"] = "2025",
                ["bimestres"] = "1 a 6",
                ["importe"] = "$1,950.00",
                ["pagado"] = "$1,950.00",
                ["saldo"] = "$0.00",
            }),
        });
        pdf = await Motor.NoAdeudo(constancia);
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5), StringComparison.Ordinal);
        Guardar("no_adeudo.pdf", pdf);
    }

    [Fact]
    public async Task Rf_Pag_01_OrdenPdfAdmiteImportesPorConcepto()
    {
        var datos = new JsonObject
        {
            ["folio"] = "OP-2026-000131",
            ["ejercicio"] = "2026",
            ["linea"] = "0401 2026 0000 0131",
            ["emision"] = "12/11/2026",
            ["limite"] = "15/11/2026 12:00",
            ["tramite"] = "CAT-2026-000131",
            ["contribuyente"] = "Ana Pérez García",
            ["curp"] = "—",
            ["clave"] = "0104000101001001000007",
            ["total"] = "$151.75",
            ["subtotal"] = "$151.75",
            ["impuestos"] = new JsonArray(new JsonObject { ["nombre"] = "IVA", ["monto"] = null, ["motivo"] = "derecho municipal" }),
            ["paynet"] = "—",
            ["clabe"] = "—",
            ["url_pago"] = "http://localhost:5173/mis-tramites/CAT-2026-000131/pago",
            ["conceptos"] = new JsonArray(
                new JsonObject { ["descripcion"] = "Derechos de la orden anterior", ["importe"] = "101.25" },
                new JsonObject { ["descripcion"] = "Segundo concepto de la orden", ["importe"] = "50.50" }),
        };

        var pdf = await Motor.OrdenPago(datos);
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5), StringComparison.Ordinal);
        Guardar("orden_pago.pdf", pdf);
    }

    [Fact]
    public async Task Rf_Pag_06_ReciboPdfIncluyeDesgloseDeDerechos()
    {
        var fecha = new DateTimeOffset(2026, 11, 12, 18, 0, 0, TimeSpan.Zero);
        var importe = Dinero.Parse("151.75");
        var recibo = new DatosRecibo
        {
            TramiteId = new TramiteId(131),
            TramiteFolio = "CAT-2026-000131",
            TipoTramite = TipoTramite.Cedula,
            Contribuyente = "Ana Pérez García",
            Conceptos = [new("Derechos catastrales", "TAR-CED-2026", importe, null)],
            Total = importe,
            Metodo = MetodoPago.Spei,
            OpenpayId = "trprueba",
            OrderId = "orden-prueba",
            PagadoEn = fecha,
        };
        var datos = EmisorRecibos.DatosParaPdf(recibo, "REC-2026-0000459",
            "http://localhost:5173/v/01a1d405-582f-7a5c-aa4b-0cc1dec0070d", "pruebas");
        Assert.Equal(importe.ToString(), datos["subtotal"]!.GetValue<string>());
        Assert.Equal("derecho municipal", Assert.Single(datos["impuestos"]!.AsArray())!["motivo"]!.GetValue<string>());
        Assert.Equal("Derechos catastrales", datos["tipo_recibo"]!.GetValue<string>());
        Assert.Equal("Impuesto predial", EmisorRecibos.TipoRecibo(TipoTramite.Predial));

        var pdf = await Motor.Recibo(datos);
        Assert.True(pdf.AsSpan().StartsWith("%PDF-"u8));
        Guardar("recibo_desglose.pdf", pdf);
    }

    [Fact]
    public void QrEsSvg()
    {
        var svg = Typst.QrSvg("http://localhost:5173/v/01a1d405-582f-7a5c-aa4b-0cc1dec0070d");
        Assert.Contains("<svg", svg, StringComparison.Ordinal);
    }
}
