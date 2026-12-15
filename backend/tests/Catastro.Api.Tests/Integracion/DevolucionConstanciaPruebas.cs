using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Core;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// RF-CAS-04 (#234, MIG-1): el Director regresa una constancia ya pagada diciendo qué documento debe corregir el
/// solicitante. Ese documento se reabre, el solicitante lo vuelve a subir, el Gestor lo aprueba y la constancia
/// vuelve a firma sin otro cobro. Antes quedaba en observaciones con todo aprobado y nada que corregir.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class DevolucionConstanciaPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static readonly byte[] Pdf = "%PDF-1.4\n%prueba\n"u8.ToArray();

    private static Uri U(string r) => new(r, UriKind.Relative);

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Leer(HttpResponseMessage r)
    {
        var t = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, t.Length > 0 && t[0] is '{' or '[' ? JsonElement.Parse(t) : default);
    }

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Post(HttpClient h, string ruta, object? c = null) =>
        await Leer(await h.PostAsync(U(ruta), c is null ? null : JsonContent.Create(c)));

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Subir(HttpClient h, string folio, string tipo)
    {
        using var form = new MultipartFormDataContent { { new StringContent(tipo), "tipo" } };
        var archivo = new ByteArrayContent(Pdf);
        archivo.Headers.ContentType = new("application/pdf");
        form.Add(archivo, "archivo", "doc.pdf");
        return await Leer(await h.PostAsync(U($"/api/v1/tramites/{folio}/documentos"), form));
    }

    private static JsonElement Requisito(JsonElement t, string clave) =>
        t.GetProperty("requisitos").EnumerateArray().Single(r => r.GetProperty("clave").GetString() == clave);

    private static string? EstadoDocumento(JsonElement t, string clave) =>
        Requisito(t, clave).GetProperty("documento") is { ValueKind: JsonValueKind.Object } d ? d.GetProperty("estado").GetString() : null;

    [Fact]
    public async Task Rf_Cas_04_LaConstanciaDevueltaSeCorrigeYVuelveAFirmaSinPagarOtraVez()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cGes, ges) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (cDir, dir) = await Escenario.ClienteCon(api, Rol.Director);
        await Escenario.LlaveDe(dir);
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(ciu));
        await Escenario.AsignarClave(predioId);

        // Constancia con el expediente entregado y aprobado, pagada y enviada a firma.
        var (e0, t) = await Post(cCiu, "/api/v1/tramites", new { tipo = "no_adeudo", predio });
        Assert.True(e0 == HttpStatusCode.Created, t.ToString());
        var folio = t.GetProperty("folio").GetString()!;
        // #986: una constancia de antes del cambio; la nueva de una persona física no lleva documentos que reabrir.
        await Escenario.ConIne(folio);
        (_, t) = await Leer(await cCiu.GetAsync(U($"/api/v1/tramites/{folio}")));
        var obligatorios = t.GetProperty("requisitos").EnumerateArray()
            .Where(r => r.GetProperty("obligatorio").GetBoolean()).Select(r => r.GetProperty("clave").GetString()!).ToList();
        Assert.NotEmpty(obligatorios);
        foreach (var c in obligatorios)
        {
            var (e, s) = await Subir(cCiu, folio, c);
            Assert.True(e == HttpStatusCode.OK, s.ToString());
        }
        await Escenario.Sql(
            """
            UPDATE tramites.documento d SET estado = 'aprobado_manual', revisado_por = @ges FROM tramites.tramite t WHERE t.tramite_id = d.tramite_id AND t.folio = @folio;
            UPDATE tramites.tramite SET estado = 'por_autorizar' WHERE folio = @folio;
            INSERT INTO tramites.tramite_evento (tramite_id, de_estado, a_estado) SELECT tramite_id, 'por_pagar', 'pagado' FROM tramites.tramite WHERE folio = @folio;
            """,
            new { folio, ges = ges.Valor });
        var clave = obligatorios[0];
        const string sqlOrdenes = "SELECT count(*) FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio";
        var ordenes = await Escenario.Escalar<long>(sqlOrdenes, new { folio });
        var regresar = $"/api/v1/tramites/{folio}/regresar";

        // El Director dice qué documento se reabre: sin él, o con uno que no se reabre, 422 y nada cambia.
        var (e1, p1) = await Post(cDir, regresar, new { motivo = "La identificación no es legible" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e1);
        Assert.True(p1.GetProperty("campos").TryGetProperty("requisito", out _), p1.ToString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(cDir, regresar, new { motivo = "La identificación no es legible", requisito = "NO_EXISTE" })).Estado);
        Assert.Equal("por_autorizar", await Escenario.Escalar<string>("SELECT estado::text FROM tramites.tramite WHERE folio = @folio", new { folio }));

        var (e2, devuelta) = await Post(cDir, regresar, new { motivo = "La identificación no es legible", requisito = clave });
        Assert.True(e2 == HttpStatusCode.OK, devuelta.ToString());
        Assert.Equal("observaciones", devuelta.GetProperty("estado").GetString());
        Assert.Equal("rechazado", EstadoDocumento(devuelta, clave));
        Assert.Equal("La identificación no es legible", Requisito(devuelta, clave).GetProperty("documento").GetProperty("motivo_rechazo").GetString());
        Assert.Equal(dir.Valor, await Escenario.Escalar<long>(
            """
            SELECT r.revisado_por FROM tramites.documento_revision r JOIN tramites.documento d USING (documento_id)
              JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio AND r.resultado = 'rechazado'
            """,
            new { folio })); // la reapertura queda a nombre del Director en el historial de revisiones

        // El solicitante corrige: solo ese documento se puede volver a subir, y el trámite vuelve a revisión cuando lo envía (#993).
        foreach (var aprobado in obligatorios.Skip(1))
        {
            Assert.Equal(HttpStatusCode.Conflict, (await Subir(cCiu, folio, aprobado)).Estado);
        }
        var (e3, corregida) = await Subir(cCiu, folio, clave);
        Assert.True(e3 == HttpStatusCode.OK, corregida.ToString());
        Assert.Equal("observaciones", corregida.GetProperty("estado").GetString());
        corregida = await Escenario.EnviarARevision(cCiu, folio);

        // El Gestor aprueba lo nuevo y la constancia vuelve a firma, sin otra orden de pago.
        var nuevo = Requisito(corregida, clave).GetProperty("documento").GetProperty("id").GetInt64();
        var (e4, aprobada) = await Post(cGes, $"/api/v1/tramites/{folio}/documentos/{nuevo}/revision", new { aprobar = true });
        Assert.True(e4 == HttpStatusCode.OK, aprobada.ToString());
        Assert.Equal("por_autorizar", aprobada.GetProperty("estado").GetString());
        Assert.Equal(ordenes, await Escenario.Escalar<long>(sqlOrdenes, new { folio }));

        var (e5, firmada) = await Post(cDir, $"/api/v1/tramites/{folio}/firmar");
        Assert.True(e5 == HttpStatusCode.OK, firmada.ToString());
        Assert.Equal("emitido", firmada.GetProperty("estado").GetString());
    }

    [Fact]
    public async Task Rf_Cas_04_LaCedulaVuelveAlGestorSinReabrirDocumentos()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cDir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(ciu));
        var (_, t) = await Post(cCiu, "/api/v1/tramites", new { tipo = "cedula", predio });
        var folio = t.GetProperty("folio").GetString()!;
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'por_autorizar' WHERE folio = @folio", new { folio });

        var regresar = $"/api/v1/tramites/{folio}/regresar";
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(cDir, regresar, new { motivo = "Revisa la tipología", requisito = "INE" })).Estado);
        var (e, d) = await Post(cDir, regresar, new { motivo = "Revisa la tipología" });
        Assert.Equal((HttpStatusCode.OK, "en_revision"), (e, d.GetProperty("estado").GetString()));
    }
}
