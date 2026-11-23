using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Catastro.Api.Dominio.Pagos;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Catastro.Core.Pagos;
using Catastro.Core.Tramites;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// Portadas de crates/api/tests/{pago_tramite,webhook,conciliacion,recibo}.rs (RF-PAG-01..07): cobro en sandbox
/// con la pasarela falsa, webhook con Basic Auth, conciliación que nunca retrocede, discrepancias y recibo firmado.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class PagosPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private PasarelaFalsa Falsa => (PasarelaFalsa)api.Services.GetRequiredService<IPasarelaPago>();

    private ServicioPagos Pagos => api.Services.GetRequiredService<ServicioPagos>();

    private static Uri U(string r) => new(r, UriKind.Relative);

    private static string Nueva() => Guid.CreateVersion7().ToString();

    private static NpgsqlConnection Dueno() => new(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));

    private static async Task<(HttpStatusCode, JsonElement)> Leer(HttpResponseMessage r)
    {
        var t = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, t.Length > 0 && t[0] == '{' ? JsonElement.Parse(t) : default);
    }

    private static async Task<(HttpStatusCode, JsonElement)> Get(HttpClient h, string ruta) => await Leer(await h.GetAsync(U(ruta)));

    private static async Task<(HttpStatusCode, JsonElement)> Post(HttpClient h, string ruta, object? c = null) =>
        await Leer(await h.PostAsync(U(ruta), c is null ? null : JsonContent.Create(c)));

    /// <summary>POST con <c>Idempotency-Key</c> (obligatorio en lo que cobra).</summary>
    private static async Task<(HttpStatusCode, JsonElement)> Pagar(HttpClient h, string ruta, string clave, object cuerpo)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, U(ruta)) { Content = JsonContent.Create(cuerpo) };
        req.Headers.Add("Idempotency-Key", clave);
        return await Leer(await h.SendAsync(req));
    }

    /// <summary>Ciudadano con un trámite de cédula ya «por pagar».</summary>
    private async Task<(HttpClient Http, string Folio, long PredioId)> TramitePorPagar()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        var (_, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
        var folio = t.GetProperty("folio").GetString()!;
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'por_pagar' WHERE folio = @folio", new { folio });
        return (ca, folio, predioId);
    }

    [Fact]
    public async Task Rf_Pag_02_PagarYConfirmar()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cb, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (ven, _) = await Escenario.ClienteCon(api, Rol.Ventanilla);
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        var (_, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
        var folio = t.GetProperty("folio").GetString()!;
        var pago = $"/api/v1/tramites/{folio}/pago";
        var pagos = $"/api/v1/tramites/{folio}/pagos";

        // Monto desde la tarifa vigente; antes de «por pagar» no se cobra.
        var (e, p) = await Get(ca, pago);
        Assert.Equal((HttpStatusCode.OK, "969.98"), (e, p.GetProperty("monto").GetString()));
        Assert.Equal(JsonValueKind.Null, p.GetProperty("orden").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await Pagar(ca, pagos, Nueva(), new { metodo = "bank_account" })).Item1);

        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'por_pagar' WHERE folio = @folio", new { folio });
        Assert.Equal(HttpStatusCode.NotFound, (await Pagar(cb, pagos, Nueva(), new { metodo = "bank_account" })).Item1); // ajeno
        Assert.Equal(HttpStatusCode.Forbidden, (await Pagar(ven, pagos, Nueva(), new { metodo = "bank_account" })).Item1); // ventanilla no paga
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pagar(ca, pagos, Nueva(), new { metodo = "card" })).Item1); // tarjeta sin token
        var (e2, tienda) = await Pagar(ca, pagos, Nueva(), new { metodo = "store" });
        Assert.Equal((HttpStatusCode.Created, "in_progress"), (e2, tienda.GetProperty("estado").GetString()));
        Assert.Equal(JsonValueKind.String, tienda.GetProperty("referencia").ValueKind);
        var (e3, spei) = await Pagar(ca, pagos, Nueva(), new { metodo = "bank_account" });
        Assert.Equal(HttpStatusCode.Created, e3);
        Assert.Equal(2, (await Get(ca, pago)).Item2.GetProperty("cargos").GetArrayLength());

        // ERS §11.2 Idempotency-Key: sin ella no se cobra; mismo cuerpo → misma respuesta; otro cuerpo → 422.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(ca, pagos, new { metodo = "store" })).Item1);
        var clave = Nueva();
        var r1 = await Pagar(ca, pagos, clave, new { metodo = "store" });
        var r2 = await Pagar(ca, pagos, clave, new { metodo = "store" });
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (r1.Item1, r2.Item1));
        // Misma respuesta (jsonb reordena las llaves al guardarla: se compara el contenido, como en Rust).
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(r1.Item2.GetRawText()), System.Text.Json.Nodes.JsonNode.Parse(r2.Item2.GetRawText())));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pagar(ca, pagos, clave, new { metodo = "bank_account" })).Item1);
        (_, p) = await Get(ca, pago);
        Assert.Equal(3, p.GetProperty("cargos").GetArrayLength()); // el reintento no cobró otra vez
        Assert.Equal("pendiente", p.GetProperty("orden").GetProperty("estado").GetString());

        // RF-PAG-01: la orden pendiente se imprime; ajeno no la ve.
        var pdf = await ca.GetAsync(U($"/api/v1/tramites/{folio}/orden-pago"));
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..5]), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.GetAsync(U($"/api/v1/tramites/{folio}/orden-pago"))).StatusCode);

        // Llega la transferencia: el navegador no decide, se re-consulta a Openpay.
        var id = spei.GetProperty("openpay_id").GetString()!;
        var verificar = $"{pagos}/{id}/verificar";
        Assert.Equal("pendiente", (await Post(ca, verificar)).Item2.GetProperty("orden").GetProperty("estado").GetString());
        Assert.True(Falsa.FijarEstado(id, EstadoCargo.Completed));
        Assert.Equal(HttpStatusCode.NotFound, (await Post(cb, verificar)).Item1); // pago ajeno
        var (e4, p2) = await Post(ca, verificar);
        Assert.Equal((HttpStatusCode.OK, "pagada"), (e4, p2.GetProperty("orden").GetProperty("estado").GetString()));
        Assert.Equal("por_autorizar", (await Get(ca, $"/api/v1/tramites/{folio}")).Item2.GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Pagar(ca, pagos, Nueva(), new { metodo = "store" })).Item1); // ya no hay nada por pagar
        Assert.Equal(HttpStatusCode.NotFound, (await ca.GetAsync(U($"/api/v1/tramites/{folio}/orden-pago"))).StatusCode); // pagada
        Assert.True(await Dueno().ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM auditoria.cola_trabajo WHERE tipo = 'emitir_recibo')"), "el recibo se encola al pagarse");
    }

    private HttpClient Webhook(string? autorizacion)
    {
        var h = api.CreateClient();
        if (autorizacion is not null)
        {
            h.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", autorizacion);
        }
        return h;
    }

    private static string Buena() => "Basic " + Convert.ToBase64String("openpay:secreto-de-prueba"u8.ToArray());

    private static async Task<long> Eventos(string openpayId) =>
        await Dueno().ExecuteScalarAsync<long>("SELECT count(*) FROM pagos.webhook_evento WHERE openpay_id = @openpayId", new { openpayId });

    private static async Task<long> Trabajos(string openpayId) =>
        await Dueno().ExecuteScalarAsync<long>("SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'consultar_cargo' AND payload->>'openpay_id' = @openpayId", new { openpayId });

    [Fact]
    public async Task Rf_Pag_05_WebhookExigeBasicAuthYEsIdempotente()
    {
        var id = $"tr{Guid.CreateVersion7():N}"[..20];
        var cuerpo = new { type = "charge.succeeded", transaction = new { id } };
        using var sin = Webhook(null);
        var r = await sin.PostAsJsonAsync(U("/api/v1/openpay/webhook"), cuerpo);
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Equal("Basic realm=\"openpay\"", r.Headers.WwwAuthenticate.ToString());
        using var mala = Webhook("Basic " + Convert.ToBase64String("openpay:otra"u8.ToArray()));
        Assert.Equal(HttpStatusCode.Unauthorized, (await mala.PostAsJsonAsync(U("/api/v1/openpay/webhook"), cuerpo)).StatusCode);
        Assert.Equal(0, await Eventos(id));

        using var buena = Webhook(Buena());
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await buena.PostAsJsonAsync(U("/api/v1/openpay/webhook"), cuerpo)).StatusCode);
        }
        Assert.Equal((1L, 1L), (await Eventos(id), await Trabajos(id))); // repetido no duplica
        Assert.Equal(HttpStatusCode.OK, (await buena.PostAsJsonAsync(U("/api/v1/openpay/webhook"), new { type = "charge.updated", transaction = new { id } })).StatusCode);
        Assert.Equal(2, await Eventos(id));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await buena.PostAsJsonAsync(U("/api/v1/openpay/webhook"), new { type = "charge.succeeded", transaction = new { id = "../x" } })).StatusCode);

        // Ping de verificación: queda procesado y no encola nada.
        var codigo = $"V{Guid.CreateVersion7():N}"[..10];
        Assert.Equal(HttpStatusCode.OK, (await buena.PostAsJsonAsync(U("/api/v1/openpay/webhook"), new { type = "verification", verification_code = codigo })).StatusCode);
        Assert.True(await Dueno().ExecuteScalarAsync<bool>("SELECT procesado_en IS NOT NULL FROM pagos.webhook_evento WHERE openpay_id = @codigo", new { codigo }));
        Assert.Equal(0, await Trabajos(codigo));

        // Un cargo que no es nuestro se cierra sin llamar a Openpay.
        Assert.IsType<Conciliacion.PagoDesconocido>(await Pagos.ConciliarCargo(Contexto.Sistema(), id, CancellationToken.None));
        Assert.Equal("pago desconocido", await Dueno().ExecuteScalarAsync<string>(
            "SELECT error FROM pagos.webhook_evento WHERE openpay_id = @id LIMIT 1", new { id }));
    }

    [Fact]
    public async Task Rf_Pag_05_ConciliacionAvanzaYNuncaRetrocede()
    {
        var (ca, folio, _) = await TramitePorPagar();
        var (_, spei) = await Pagar(ca, $"/api/v1/tramites/{folio}/pagos", Nueva(), new { metodo = "bank_account" });
        var id = spei.GetProperty("openpay_id").GetString()!;
        var ctx = Contexto.Sistema();
        Assert.IsType<Conciliacion.SinCambio>(await Pagos.ConciliarCargo(ctx, id, CancellationToken.None));
        Falsa.FijarEstado(id, EstadoCargo.Completed);
        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Completed), await Pagos.ConciliarCargo(ctx, id, CancellationToken.None));
        Assert.Equal("pagada", await Dueno().ExecuteScalarAsync<string>(
            "SELECT o.estado::text FROM pagos.orden_pago o JOIN pagos.pago p USING (orden_pago_id) WHERE p.openpay_id = @id", new { id }));
        // Openpay "regresa" a in_progress (evento viejo): el pago no retrocede.
        Falsa.FijarEstado(id, EstadoCargo.InProgress);
        Assert.IsType<Conciliacion.Ignorado>(await Pagos.ConciliarCargo(ctx, id, CancellationToken.None));
        Assert.Equal("completed", await Dueno().ExecuteScalarAsync<string>("SELECT estado::text FROM pagos.pago WHERE openpay_id = @id", new { id }));
    }

    [Fact]
    public async Task Rf_Pag_07_ConciliacionYDiscrepancias()
    {
        var (ca, folio, _) = await TramitePorPagar();
        var pagos = $"/api/v1/tramites/{folio}/pagos";
        var (_, spei) = await Pagar(ca, pagos, Nueva(), new { metodo = "bank_account" });
        var (_, tienda) = await Pagar(ca, pagos, Nueva(), new { metodo = "store" });
        var (caja, _) = await Escenario.ClienteCon(api, Rol.Cajero);
        var (ven, _) = await Escenario.ClienteCon(api, Rol.Ventanilla);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(ven, "/api/v1/pagos/conciliacion")).Item1); // solo caja concilia
        var (e, r) = await Get(caja, "/api/v1/pagos/conciliacion");
        Assert.Equal(HttpStatusCode.OK, e);
        Assert.True(r.GetProperty("cargos_abiertos").GetInt64() >= 2);
        var (e2, corrida) = await Post(caja, "/api/v1/pagos/conciliacion");
        Assert.Equal(HttpStatusCode.OK, e2);
        Assert.True(corrida.GetProperty("cargos_por_consultar").GetInt32() >= 2);

        // Los dos se pagan: el primero cubre la orden; el segundo es cobro duplicado.
        foreach (var c in new[] { spei, tienda })
        {
            var id = c.GetProperty("openpay_id").GetString()!;
            Falsa.FijarEstado(id, EstadoCargo.Completed);
            await Pagos.ConciliarCargo(Contexto.Sistema(), id, CancellationToken.None);
        }
        Assert.Equal("por_autorizar", (await Get(ca, $"/api/v1/tramites/{folio}")).Item2.GetProperty("estado").GetString());
        (_, r) = await Get(caja, "/api/v1/pagos/conciliacion");
        var duplicado = tienda.GetProperty("openpay_id").GetString();
        var d = r.GetProperty("discrepancias").EnumerateArray().Single(x => x.GetProperty("openpay_id").GetString() == duplicado);
        Assert.StartsWith("Cobro duplicado", d.GetProperty("motivo").GetString(), StringComparison.Ordinal);
        Assert.Equal(folio, d.GetProperty("folio").GetString());
        Assert.DoesNotContain(r.GetProperty("discrepancias").EnumerateArray(), x => x.GetProperty("openpay_id").GetString() == spei.GetProperty("openpay_id").GetString());

        var resolucion = $"/api/v1/pagos/{d.GetProperty("pago_id").GetInt64()}/resolucion";
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(caja, resolucion, new { nota = "ok" })).Item1);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ven, resolucion, new { nota = "Devuelto en el panel" })).Item1);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(caja, resolucion, new { nota = "Devuelto en el panel de Openpay" })).Item1);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(caja, resolucion, new { nota = "Devuelto en el panel de Openpay" })).Item1); // ya no está abierta
    }

    [Fact]
    public async Task Rf_Pag_06_ReciboFirmadoAlPagar()
    {
        var (ca, folio, predioId) = await TramitePorPagar();
        await Escenario.AsignarClave(predioId);
        var (cb, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        Assert.Equal(HttpStatusCode.NotFound, (await ca.GetAsync(U($"/api/v1/tramites/{folio}/recibo"))).StatusCode); // sin pago no hay recibo
        var (_, spei) = await Pagar(ca, $"/api/v1/tramites/{folio}/pagos", Nueva(), new { metodo = "bank_account" });
        var id = spei.GetProperty("openpay_id").GetString()!;
        Falsa.FijarEstado(id, EstadoCargo.Completed);
        await Pagos.ConciliarCargo(Contexto.Sistema(), id, CancellationToken.None);
        var (_, p) = await Get(ca, $"/api/v1/tramites/{folio}/pago");
        Assert.Equal(JsonValueKind.Null, p.GetProperty("recibo").ValueKind); // el recibo lo emite el worker

        // Llave del Director (titular) y emisión como la haría el worker.
        var (_, dir) = await Escenario.ClienteCon(api, Rol.Director);
        await using var c = Dueno();
        var correo = await c.ExecuteScalarAsync<string>("SELECT correo::text FROM seguridad.usuario WHERE usuario_id = @u", new { u = dir.Valor });
        var kid = $"prueba-{Guid.CreateVersion7():N}";
        var ruta = Path.Combine(Path.GetTempPath(), $"{kid}.key");
        await LlaveLocal.Registrar(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!), ruta, kid, correo!, TextWriter.Null);
        var firmador = LlaveLocal.DesdeArchivo(ruta, kid);
        File.Delete(ruta);
        var emisor = new EmisorRecibos(api.Services.GetRequiredService<PgSistema>(), firmador, api.Services.GetRequiredService<IArchivos>(),
            new Typst(NullLogger<Typst>.Instance), api.Services.GetRequiredService<Configuracion>(), NullLogger<EmisorRecibos>.Instance);
        var pagoId = new PagoId(await c.ExecuteScalarAsync<long>("SELECT pago_id FROM pagos.pago WHERE openpay_id = @id", new { id }));
        var primero = await emisor.Emitir(pagoId);
        Assert.Equal(primero, await emisor.Emitir(pagoId)); // idempotente
        Assert.StartsWith("REC-", primero.Folio, StringComparison.Ordinal);

        (_, p) = await Get(ca, $"/api/v1/tramites/{folio}/pago");
        Assert.Equal(primero.Folio, p.GetProperty("recibo").GetProperty("folio").GetString());
        var pdf = await ca.GetAsync(U($"/api/v1/tramites/{folio}/recibo"));
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        var bytes = await pdf.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(bytes[..5]), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.GetAsync(U($"/api/v1/tramites/{folio}/recibo"))).StatusCode); // ajeno

        // La firma cubre el SHA-256 del PDF y el verificador lo reconoce.
        var (cargaJson, firma) = await c.QuerySingleAsync<(string, byte[])>(
            "SELECT carga_firmada::text, firma FROM tramites.documento_emitido WHERE uuid_publico = @u", new { u = primero.Uuid });
        var carga = CargaFirmada.DesdeJson(cargaJson);
        Assert.Equal(("recibo_oficial", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes))), (carga.Tipo, carga.Sha256));
        Assert.True(Ed25519.Verificar(firmador.ClavePublica, carga.Canonica(), firma));
        using var anonimo = api.CreateClient();
        var (ev, v) = await Get(anonimo, $"/api/v1/verificar/{primero.Uuid}");
        Assert.Equal((HttpStatusCode.OK, "vigente", "recibo_oficial"), (ev, v.GetProperty("resultado").GetString(), v.GetProperty("tipo").GetString()));
    }

    [Fact]
    public async Task BandejaDeWebhooksPorRol()
    {
        using var buena = Webhook(Buena());
        await buena.PostAsJsonAsync(U("/api/v1/openpay/webhook"), new { type = "charge.succeeded", transaction = new { id = $"tr{Guid.CreateVersion7():N}"[..20] } });
        foreach (var rol in new[] { Rol.Cajero, Rol.Administrador })
        {
            var (h, _) = await Escenario.ClienteCon(api, rol);
            var (e, cuerpo) = await Get(h, "/api/v1/webhooks?por_pagina=5");
            Assert.Equal(HttpStatusCode.OK, e);
            Assert.True(cuerpo.GetProperty("total").GetInt64() >= 1);
            Assert.All(cuerpo.GetProperty("elementos").EnumerateArray(), x => Assert.False(x.TryGetProperty("cuerpo", out _)));
        }
        var (ciudadano, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(ciudadano, "/api/v1/webhooks")).Item1);
    }
}
