using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Catastro.Api.Infra;
using Catastro.Core;
using Dapper;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// BPMN G7 y D2 (cambio a la ERS §8.1): la cédula pagada se queda con el Gestor, que la captura y la envía a
/// firma; el Director la firma o se la devuelve con motivo, y el Gestor corrige y la vuelve a enviar.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class CedulaG7Pruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static Uri U(string r) => new(r, UriKind.Relative);

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Leer(HttpResponseMessage r)
    {
        var t = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, t.Length > 0 && t[0] == '{' ? JsonElement.Parse(t) : default);
    }

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Post(HttpClient h, string ruta, object? c = null) =>
        await Leer(await h.PostAsync(U(ruta), c is null ? null : JsonContent.Create(c)));

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Get(HttpClient h, string ruta) => await Leer(await h.GetAsync(U(ruta)));

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Put(HttpClient h, string ruta, object c) =>
        await Leer(await h.PutAsync(U(ruta), JsonContent.Create(c)));

    private static string? Estado(JsonElement t) => t.GetProperty("estado").GetString();

    [Fact]
    public async Task LaCedulaPagadaSeCapturaSeEnviaSeDevuelveYSeFirma()
    {
        var dueno = Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!);
        await using var conexion = new NpgsqlConnection(dueno);
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cGes, ges) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (cOtro, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (cDir, dir) = await Escenario.ClienteCon(api, Rol.Director);
        await Escenario.LlaveDe(dir);

        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(ciu));
        await Escenario.AsignarClave(predioId);
        var (_, t) = await Post(cCiu, "/api/v1/tramites", new { tipo = "cedula", predio });
        var folio = t.GetProperty("folio").GetString()!;
        // Expediente aprobado por el Gestor y pago confirmado (cada uno tiene sus propias pruebas).
        await conexion.ExecuteAsync(
            """
            UPDATE tramites.tramite SET estado = 'pagado', asignado_a = @ges, atendido_por = @ges WHERE folio = @folio;
            INSERT INTO tramites.tramite_evento (tramite_id, de_estado, a_estado) SELECT tramite_id, 'por_pagar', 'pagado' FROM tramites.tramite WHERE folio = @folio;
            """,
            new { folio, ges = ges.Valor });

        var enviar = $"/api/v1/tramites/{folio}/enviar-a-firma";
        var captura = $"/api/v1/tramites/{folio}/captura";
        var firmar = $"/api/v1/tramites/{folio}/firmar";
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cDir, enviar)).Estado); // no es del Director
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cCiu, enviar)).Estado);
        var (e, sinCaptura) = await Post(cGes, enviar);
        Assert.Equal(HttpStatusCode.Conflict, e);
        Assert.Contains("captura", sinCaptura.GetProperty("detail").GetString(), StringComparison.Ordinal);

        var (_, vista) = await Get(cGes, captura);
        Assert.Equal((true, false), (vista.GetProperty("editable").GetBoolean(), vista.GetProperty("enviable").GetBoolean()));
        var datos = vista.GetProperty("datos");
        // Las construcciones caben en el terreno: 99,999 m² de planta en un lote chico se rechaza.
        // La tipología es propia: en una base nueva el catálogo puede estar vacío.
        var tipologia = await conexion.ExecuteScalarAsync<short>(
            """
            INSERT INTO catalogo.tipologia_construccion (clave, descripcion) VALUES ('PRU-G7', 'Prueba de la cédula G7') ON CONFLICT DO NOTHING;
            SELECT tipologia_id FROM catalogo.tipologia_construccion WHERE clave = 'PRU-G7';
            """);
        var enorme = JsonNode.Parse(datos.GetRawText())!.AsObject();
        enorme["construcciones"] = new JsonArray(new JsonObject
        {
            ["tipologia_id"] = tipologia,
            ["estado"] = vista.GetProperty("conservaciones")[0].GetProperty("clave").GetString(),
            ["terminacion"] = vista.GetProperty("terminaciones")[0].GetProperty("clave").GetString(),
            ["anio"] = 2000,
            ["area_m2"] = 99_999,
            ["niveles"] = 1,
        });
        var (en, sobra) = await Put(cGes, captura, enorme);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, en);
        Assert.Contains("de planta", sobra.GetProperty("campos").GetProperty("construcciones").GetString(), StringComparison.Ordinal);
        var (eg, guardada) = await Put(cGes, captura, datos);
        Assert.Equal((HttpStatusCode.OK, true), (eg, guardada.GetProperty("enviable").GetBoolean()));
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cOtro, enviar)).Estado); // la lleva otro Gestor

        var (ee, enviada) = await Post(cGes, enviar);
        Assert.Equal((HttpStatusCode.OK, "por_autorizar"), (ee, Estado(enviada)));
        Assert.False((await Get(cGes, captura)).Cuerpo.GetProperty("editable").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await Put(cGes, captura, datos)).Estado); // ya en firma, no se toca

        // D2: el Director se la devuelve al Gestor con motivo; el ciudadano no ve observaciones que corregir.
        var (ed, devuelta) = await Post(cDir, $"/api/v1/tramites/{folio}/regresar", new { motivo = "Falta un demérito por esquina" });
        Assert.Equal((HttpStatusCode.OK, "pagado"), (ed, Estado(devuelta)));
        Assert.Equal("Falta un demérito por esquina", devuelta.GetProperty("eventos").EnumerateArray().Last().GetProperty("motivo").GetString());
        // MIG-9 (#308): la devolución queda en el historial del caso hasta que la cédula vuelve a firma.
        Assert.Equal("Falta un demérito por esquina", (await Get(cGes, $"/api/v1/tramites/{folio}/caso")).Cuerpo.GetProperty("devolucion").GetString());
        var (_, otraVez) = await Get(cGes, captura);
        Assert.Equal((true, true), (otraVez.GetProperty("editable").GetBoolean(), otraVez.GetProperty("enviable").GetBoolean()));
        Assert.Equal(HttpStatusCode.OK, (await Put(cGes, captura, datos)).Estado);
        Assert.Equal("por_autorizar", Estado((await Post(cGes, enviar)).Cuerpo));
        var (_, caso) = await Get(cGes, $"/api/v1/tramites/{folio}/caso");
        Assert.Equal(JsonValueKind.Null, caso.GetProperty("devolucion").ValueKind);
        Assert.Equal(["devolver", "reenviar"], caso.GetProperty("movimientos").EnumerateArray().Select(m => m.GetProperty("tipo").GetString()!)
            .Where(x => x is "devolver" or "reenviar").ToArray());

        var (ef, firmada) = await Post(cDir, firmar);
        Assert.Equal((HttpStatusCode.OK, "emitido"), (ef, Estado(firmada)));
        Assert.True(await conexion.ExecuteScalarAsync<bool>(
            "SELECT aplicada_en IS NOT NULL FROM tramites.captura_cedula c JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio", new { folio }));
    }

    [Fact]
    public async Task LaCedulaExentaVuelveARevisionYLaConstanciaAObservaciones()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cDir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var (cGes, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(ciu));

        // Cédula exenta: nunca pasó por el pago, así que vuelve a revisión con el Gestor.
        var (_, cedula) = await Post(cCiu, "/api/v1/tramites", new { tipo = "cedula", predio });
        var folioCedula = cedula.GetProperty("folio").GetString()!;
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'por_autorizar' WHERE folio = @folio", new { folio = folioCedula });
        var (e1, c1) = await Post(cDir, $"/api/v1/tramites/{folioCedula}/regresar", new { motivo = "Revisa la tipología de la construcción" });
        Assert.Equal((HttpStatusCode.OK, "en_revision"), (e1, Estado(c1)));

        // La constancia va al solicitante y dice qué documento corrige (RF-CAS-04; el recorrido, en DevolucionConstanciaPruebas).
        var (_, constancia) = await Post(cCiu, "/api/v1/tramites", new { tipo = "no_adeudo", predio });
        var folioConstancia = constancia.GetProperty("folio").GetString()!;
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'por_autorizar' WHERE folio = @folio", new { folio = folioConstancia });
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cGes, $"/api/v1/tramites/{folioConstancia}/enviar-a-firma")).Estado); // solo la cédula
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(cDir, $"/api/v1/tramites/{folioConstancia}/regresar", new { motivo = "El INE no es legible" })).Estado);
    }
}
