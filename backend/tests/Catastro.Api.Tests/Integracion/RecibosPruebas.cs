using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Catastro.Core;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// Portadas de crates/api/tests/recibos_vivienda.rs (RF-40..42): el ciudadano vincula su RPU/cuenta y sube su recibo;
/// ventanilla carga el archivo de convenio; cada recibo guarda su origen y solo lo ve quien ve el predio.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class RecibosPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static readonly byte[] Pdf = "%PDF-1.4\n% recibo de prueba\n"u8.ToArray();

    private static Uri U(string ruta) => new(ruta, UriKind.Relative);

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Leer(HttpResponseMessage r)
    {
        var texto = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, texto.Length > 0 && texto[0] is '{' or '[' ? JsonElement.Parse(texto) : default);
    }

    private static async Task<(HttpStatusCode, JsonElement)> Get(HttpClient http, string ruta) => await Leer(await http.GetAsync(U(ruta)));

    private static async Task<(HttpStatusCode, JsonElement)> Post(HttpClient http, string ruta, object cuerpo) =>
        await Leer(await http.PostAsync(U(ruta), JsonContent.Create(cuerpo)));

    /// <summary>Multipart con campos de texto y, si viene, el archivo.</summary>
    private static async Task<(HttpStatusCode, JsonElement)> Multipart(HttpClient http, string ruta, (string, string)[] campos, byte[]? archivo)
    {
        using var form = new MultipartFormDataContent("XLIMITEX");
        foreach (var (k, v) in campos)
        {
            form.Add(new StringContent(v), k);
        }
        if (archivo is not null)
        {
            var a = new ByteArrayContent(archivo);
            a.Headers.ContentType = new("application/octet-stream");
            form.Add(a, "archivo", "r");
        }
        return await Leer(await http.PostAsync(U(ruta), form));
    }

    /// <summary>RPU de 12 dígitos que no choca con otras corridas.</summary>
    private static string RpuUnico() => (Guid.CreateVersion7().GetHashCode() & 0x7FFFFFFF).ToString("D10", System.Globalization.CultureInfo.InvariantCulture)
        + Random.Shared.Next(100).ToString("D2", System.Globalization.CultureInfo.InvariantCulture);

    private static string CmasUnica()
    {
        var r = Random.Shared;
        return $"{r.Next(100):D2}-{r.Next(1000):D3}-{r.Next(10000):D4}";
    }

    [Fact]
    public async Task Rf_40_41_42_RecibosDeLaVivienda()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cb, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (ven, _) = await Escenario.ClienteCon(api, Rol.Ventanilla);
        var (id, uuid) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(id);
        var ruta = $"/api/v1/predios/{uuid}/recibos";

        // RF-40: sin contratos, las tres tarjetas vacías; otro ciudadano no ve el predio.
        var (e, t) = await Get(ca, ruta);
        Assert.Equal(HttpStatusCode.OK, e);
        Assert.Equal(["luz", "agua", "predial"], t.GetProperty("servicios").EnumerateArray().Select(s => s.GetProperty("servicio").GetString()));
        Assert.Equal(0, t.GetProperty("total").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await Get(cb, ruta)).Item1);

        // RF-41: vincular. Formato por proveedor, espacios fuera, y una cuenta en un solo predio.
        var contratos = $"/api/v1/predios/{uuid}/contratos";
        var rpu = RpuUnico();
        var conEspacios = $"{rpu[..4]} {rpu[4..8]} {rpu[8..]}";
        var (e1, p1) = await Post(ca, contratos, new { proveedor = "CFE", numero_cuenta = "123" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e1);
        Assert.Equal(JsonValueKind.String, p1.GetProperty("campos").GetProperty("numero_cuenta").ValueKind);
        var (e2, c) = await Post(ca, contratos, new { proveedor = "CFE", numero_cuenta = conEspacios });
        Assert.Equal(HttpStatusCode.Created, e2);
        Assert.Equal(rpu, c.GetProperty("numero_cuenta").GetString());
        var contrato = c.GetProperty("id").GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ca, contratos, new { proveedor = "CFE", numero_cuenta = rpu })).Item1);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(cb, contratos, new { proveedor = "CFE", numero_cuenta = RpuUnico() })).Item1); // un predio ajeno no existe para él
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(ca, contratos, new { proveedor = "OTRO", numero_cuenta = rpu })).Item1);

        // RF-41: el ciudadano sube su recibo; sin archivo no se acepta.
        (string, string)[] campos =
        [
            ("contrato", contrato),
            ("periodo_inicio", "2026-09-15"),
            ("periodo_fin", "2026-11-14"),
            ("fecha_emision", "2026-11-15"),
            ("fecha_limite", "2099-11-30"),
            ("consumo", "412"),
            ("importe", "689.50"),
        ];
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Multipart(ca, ruta, campos, null)).Item1);
        var (e3, p3) = await Multipart(ca, ruta, campos, Pdf);
        Assert.Equal(HttpStatusCode.Created, e3);
        var recibo = p3.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Conflict, (await Multipart(ca, ruta, campos, Pdf)).Item1); // mismo periodo

        var (_, t2) = await Get(ca, $"{ruta}?servicio=luz");
        var luz = t2.GetProperty("servicios")[0];
        Assert.Equal("CFE", luz.GetProperty("cuentas")[0].GetProperty("proveedor").GetString());
        var ultimo = luz.GetProperty("ultimo");
        Assert.Equal("carga_ciudadano", ultimo.GetProperty("origen").GetString());
        Assert.Equal("2026-11-14", ultimo.GetProperty("periodo_fin").GetString()); // el último día, no el exclusivo
        Assert.Equal("689.50", ultimo.GetProperty("importe").GetString());
        Assert.Equal("412.00", ultimo.GetProperty("consumo").GetString()); // decimal como texto
        Assert.Equal("kWh", ultimo.GetProperty("unidad").GetString());
        Assert.True(ultimo.GetProperty("con_archivo").GetBoolean());
        Assert.Equal("pendiente", ultimo.GetProperty("estado").GetString());

        // El archivo lo ve quien ve el predio.
        var archivo = $"{ruta}/{recibo}/archivo";
        var r = await ca.GetAsync(U(archivo));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/pdf", r.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Pdf, await r.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await cb.GetAsync(U(archivo))).StatusCode);

        // RF-42: convenio. Solo ventanilla; filas malas con su línea; el mismo archivo una vez.
        var csv = Encoding.UTF8.GetBytes(
            "cuenta,periodo_inicio,periodo_fin,fecha_emision,fecha_limite,consumo,importe,estado,pagado_en\n"
            + $"{rpu},2026-07-15,2026-09-14,2026-09-15,2026-09-30,498,842.00,pagado,2026-09-20\n"
            + $"{rpu},2026-05-15,2026-07-14,2026-07-15,2026-07-30,377,598.10,pendiente,\n"
            + $"{rpu},2026-10-01,2026-10-31,2026-11-01,2026-11-15,1,1.00,pendiente,\n"
            + "000000000000,2026-07-15,2026-09-14,2026-09-15,2026-09-30,1,1.00,pendiente,\n"
            + $"{rpu},2026-07-15,2026-09-14,2026-09-15,2026-09-30,1,1.00,pendiente,\n");
        const string convenio = "/api/v1/recibos/convenio";
        Assert.Equal(HttpStatusCode.Forbidden, (await Multipart(ca, convenio, [("proveedor", "CFE")], csv)).Item1);
        var (e4, rc) = await Multipart(ven, convenio, [("proveedor", "CFE")], csv);
        Assert.Equal(HttpStatusCode.OK, e4);
        Assert.Equal(2, rc.GetProperty("aceptados").GetInt32());
        Assert.Equal([4, 5, 6], rc.GetProperty("rechazados").EnumerateArray().Select(x => x.GetProperty("linea").GetInt32()));
        Assert.Equal(HttpStatusCode.Conflict, (await Multipart(ven, convenio, [("proveedor", "CFE")], csv)).Item1); // el mismo archivo no entra dos veces
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Multipart(ven, convenio, [("proveedor", "CFE")], "a,b\n1,2\n"u8.ToArray())).Item1);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Multipart(ven, convenio, [("proveedor", "CFE")], null)).Item1);

        // Historial: más reciente primero, con su origen; el pendiente vencido se ve vencido.
        var (_, h1) = await Get(ca, $"{ruta}?servicio=luz&por_pagina=2");
        Assert.Equal(3, h1.GetProperty("total").GetInt64());
        var h = h1.GetProperty("elementos").EnumerateArray().ToList();
        Assert.Equal(2, h.Count);
        Assert.Equal("carga_ciudadano", h[0].GetProperty("origen").GetString());
        Assert.Equal(("convenio_archivo", "pagado"), (h[1].GetProperty("origen").GetString(), h[1].GetProperty("estado").GetString()));
        var (_, h2) = await Get(ca, $"{ruta}?servicio=luz&pagina=2&por_pagina=2");
        Assert.Equal("vencido", h2.GetProperty("elementos")[0].GetProperty("estado").GetString());
        var (e5, p5) = await Get(ca, $"{ruta}?servicio=gas");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e5);
        Assert.True(p5.GetProperty("campos").TryGetProperty("servicio", out _));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Get(ca, $"{ruta}?pagina=x")).Item1);

        // Ventanilla ve todos los predios y captura sin archivo (origen captura_ventanilla).
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(ven, contratos, new { proveedor = "CMAS", numero_cuenta = "00-118-4402x" })).Item1);
        var (e6, c6) = await Post(ven, contratos, new { proveedor = "CMAS", numero_cuenta = CmasUnica() });
        Assert.Equal(HttpStatusCode.Created, e6);
        var agua = c6.GetProperty("id").GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var (e7, _) = await Multipart(ven, ruta,
        [
            ("contrato", agua),
            ("periodo_inicio", "2026-09-01"),
            ("periodo_fin", "2026-10-31"),
            ("fecha_emision", "2026-11-01"),
            ("fecha_limite", "2026-11-20"),
            ("importe", "214.00"),
            ("estado", "pagado"),
            ("pagado_en", "2026-11-08"),
        ], null);
        Assert.Equal(HttpStatusCode.Created, e7);
        var (_, ta) = await Get(ca, $"{ruta}?servicio=agua");
        Assert.Equal("captura_ventanilla", ta.GetProperty("servicios")[1].GetProperty("ultimo").GetProperty("origen").GetString());
        Assert.Equal("m³", ta.GetProperty("servicios")[1].GetProperty("ultimo").GetProperty("unidad").GetString());
        Assert.False(ta.GetProperty("elementos")[0].GetProperty("con_archivo").GetBoolean());
        // Un contrato de otro predio no se acepta en este.
        var (e8, p8) = await Multipart(ven, ruta, [("contrato", "-1"), ("periodo_inicio", "2026-01-01"), ("periodo_fin", "2026-01-31"),
            ("fecha_emision", "2026-02-01"), ("fecha_limite", "2026-02-20"), ("importe", "1.00")], null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e8);
        Assert.True(p8.GetProperty("campos").TryGetProperty("contrato", out _));
    }

    /// <summary>
    /// Autorización por rol: ver recibos es de quien ve el predio (CIU propios, NOT instrumento, VEN/EDI/DIR/ANA todos);
    /// vincular y subir, de CIU (propios) y VEN (captura); el convenio, solo de VEN. CAJ y ADM no entran.
    /// </summary>
    [Theory]
    [InlineData(Rol.Ciudadano, 404, 404, 422, 403)]
    [InlineData(Rol.Notaria, 404, 403, 403, 403)]
    [InlineData(Rol.Ventanilla, 200, 422, 422, 422)]
    [InlineData(Rol.Editor, 200, 403, 403, 403)]
    [InlineData(Rol.Director, 200, 403, 403, 403)]
    [InlineData(Rol.Analista, 200, 403, 403, 403)]
    [InlineData(Rol.Cajero, 403, 403, 403, 403)]
    [InlineData(Rol.Administrador, 403, 403, 403, 403)]
    public async Task Rf_40_PermisosPorRol(Rol rol, int ver, int vincular, int subir, int convenio)
    {
        // Predio ajeno a todos los usuarios de prueba: CIU y NOT no lo ven (404); el personal sí.
        var (id, uuid) = await Escenario.Predio(null);
        await Escenario.AsignarClave(id);
        var (http, _) = await Escenario.ClienteCon(api, rol);
        Assert.Equal((HttpStatusCode)ver, (await Get(http, $"/api/v1/predios/{uuid}/recibos")).Item1);
        Assert.Equal((HttpStatusCode)(ver == 200 ? 404 : ver), (await http.GetAsync(U($"/api/v1/predios/{uuid}/recibos/1/archivo"))).StatusCode);
        // Proveedor inválido: quien tiene el permiso y ve el predio llega a la regla (422).
        Assert.Equal((HttpStatusCode)vincular, (await Post(http, $"/api/v1/predios/{uuid}/contratos", new { proveedor = "OTRO", numero_cuenta = "1" })).Item1);
        // Subir valida el formulario antes que el predio (como Rust): con permiso, un envío vacío es 422.
        Assert.Equal((HttpStatusCode)subir, (await Multipart(http, $"/api/v1/predios/{uuid}/recibos", [], null)).Item1);
        Assert.Equal((HttpStatusCode)convenio, (await Multipart(http, "/api/v1/recibos/convenio", [("proveedor", "CFE")], null)).Item1);
    }
}
