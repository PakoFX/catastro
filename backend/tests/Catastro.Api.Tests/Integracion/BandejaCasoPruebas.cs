using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Core;
using Catastro.Core.Tramites;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// RF-CAS-01 (ADR-0010, 0054): soltar pide motivo, tomar y soltar quedan en el historial del caso, y la bandeja
/// dice quién lleva cada caso y cuántos días hábiles le quedan.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class BandejaCasoPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static Uri U(string r) => new(r, UriKind.Relative);

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Leer(HttpResponseMessage r)
    {
        var t = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, t.Length > 0 && t[0] is '{' or '[' ? JsonElement.Parse(t) : default);
    }

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Post(HttpClient h, string ruta, object? c = null) =>
        await Leer(await h.PostAsync(U(ruta), c is null ? null : JsonContent.Create(c)));

    private static async Task<JsonElement> Get(HttpClient h, string ruta)
    {
        var (e, c) = await Leer(await h.GetAsync(U(ruta)));
        Assert.Equal(HttpStatusCode.OK, e);
        return c;
    }

    private static async Task<(string Folio, long Id)> Cedula(HttpClient ciudadano, UsuarioId dueno)
    {
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(dueno));
        var (e, t) = await Post(ciudadano, "/api/v1/tramites", new { tipo = "cedula", predio });
        Assert.Equal(HttpStatusCode.Created, e);
        var folio = t.GetProperty("folio").GetString()!;
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'en_revision' WHERE folio = @folio", new { folio });
        return (folio, await Escenario.Escalar<long>("SELECT tramite_id FROM tramites.tramite WHERE folio = @folio", new { folio }));
    }

    private static JsonElement Fila(JsonElement pagina, string folio) =>
        pagina.GetProperty("elementos").EnumerateArray().Single(t => t.GetProperty("folio").GetString() == folio);

    /// <summary>#926: soltar ya no deja el caso libre; el Gestor lo pide y lo sigue llevando hasta que el Director decide.</summary>
    [Fact]
    public async Task SoltarPideMotivoYTomarYSoltarQuedanEnElHistorial()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cGes, ges) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (cOtro, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (folio, _) = await Cedula(cCiu, ciu);
        string R(string s) => $"/api/v1/tramites/{folio}{s}";

        Assert.Equal(HttpStatusCode.OK, (await Post(cGes, R("/caso/tomar"))).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(cGes, R("/caso/soltar"), new { motivo = "no" })).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cOtro, R("/caso/soltar"), new { motivo = "No es mi caso" })).Estado);

        var (e, caso) = await Post(cGes, R("/caso/soltar"), new { motivo = "Me toca ventanilla" });
        Assert.Equal(HttpStatusCode.OK, e);
        Assert.True(caso.GetProperty("mio").GetBoolean()); // sigue siendo suyo
        Assert.Equal("Me toca ventanilla", caso.GetProperty("soltar_pedido").GetProperty("motivo").GetString());
        var movimientos = caso.GetProperty("movimientos").EnumerateArray().ToList();
        Assert.Equal(["tomar", "pedir_soltar"], movimientos.Select(m => m.GetProperty("tipo").GetString() ?? "(null)").ToArray());
        Assert.Equal("Prueba Integración", movimientos[0].GetProperty("por").GetString());
        Assert.Equal("Me toca ventanilla", movimientos[1].GetProperty("motivo").GetString());
        Assert.Equal(ges.Valor, await Escenario.Escalar<long>("SELECT asignado_a FROM tramites.tramite WHERE folio = @folio", new { folio }));

        // Ya pedido: no se pide dos veces.
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cGes, R("/caso/soltar"), new { motivo = "Lo suelto otra vez" })).Estado);
        // El ciudadano no ve el historial del caso.
        Assert.Equal(JsonValueKind.Null, (await Get(cCiu, R("/caso"))).GetProperty("movimientos").ValueKind);
    }

    /// <summary>MIG-4 (#239): el personal (y desde MIG-13 el Administrador) filtra la bandeja por el Gestor que lleva el caso y por la CURP o RFC de la persona.</summary>
    [Fact]
    public async Task LaBandejaFiltraPorGestorYPorPersona()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cOtro, otro) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cGes, ges) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (cDir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var (cAdm, _) = await Escenario.ClienteCon(api, Rol.Administrador);
        var (suyo, id) = await Cedula(cCiu, ciu);
        var (ajeno, _) = await Cedula(cOtro, otro);
        await Escenario.Sql("UPDATE tramites.tramite SET asignado_a = @ges, asignado_en = now() WHERE tramite_id = @id", new { ges = ges.Valor, id });
        var curp = await Escenario.Escalar<string>(
            "SELECT p.curp FROM seguridad.usuario u JOIN padron.persona p USING (persona_id) WHERE u.usuario_id = @u", new { u = ciu.Valor });
        async Task<List<string>> Folios(HttpClient h, string q) =>
            [.. (await Get(h, $"/api/v1/tramites?{q}&abiertos=false&por_pagina=100")).GetProperty("elementos").EnumerateArray().Select(x => x.GetProperty("folio").GetString()!)];

        foreach (var personal in new[] { cGes, cDir, cAdm }) // MIG-13 (#451): el Administrador también ve la bandeja
        {
            var dePersona = await Folios(personal, $"persona={curp.ToLowerInvariant()}");
            Assert.Contains(suyo, dePersona);
            Assert.DoesNotContain(ajeno, dePersona);
            var delGestor = await Folios(personal, $"gestor={ges.Valor}");
            Assert.Contains(suyo, delGestor);
            Assert.DoesNotContain(ajeno, delGestor);
        }
        var (e, p) = await Leer(await cDir.GetAsync(U("/api/v1/tramites?persona=XYZ123")));
        Assert.True(e == HttpStatusCode.UnprocessableEntity && p.GetProperty("campos").TryGetProperty("persona", out _), p.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await cCiu.GetAsync(U($"/api/v1/tramites?persona={curp}"))).StatusCode);
    }

    [Fact]
    public async Task TrabajarUnCasoLibreLoTomaYQuedaEnElHistorial()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cGes, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (folio, _) = await Cedula(cCiu, ciu);

        var (e, _) = await Post(cGes, $"/api/v1/tramites/{folio}/documentos-solicitados", new { clave = "CARTA_PODER", motivo = "Falta la carta poder" });
        Assert.Equal(HttpStatusCode.OK, e);
        var caso = await Get(cGes, $"/api/v1/tramites/{folio}/caso");
        Assert.True(caso.GetProperty("mio").GetBoolean());
        Assert.Equal("tomar", Assert.Single(caso.GetProperty("movimientos").EnumerateArray()).GetProperty("tipo").GetString());
    }

    [Fact]
    public async Task LaBandejaDiceQuienLoLlevaYLosDiasHabilesQueQuedan()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cGes, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (cDir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var (folio, id) = await Cedula(cCiu, ciu);
        var (vencido, idVencido) = await Cedula(cCiu, ciu);
        var (cerrado, idCerrado) = await Cedula(cCiu, ciu);
        Assert.Equal(HttpStatusCode.OK, (await Post(cGes, $"/api/v1/tramites/{folio}/caso/tomar")).Estado);

        // El plazo lo cuenta la base como el Core: sin fines de semana ni días inhábiles.
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        var inhabiles = (await Escenario.Escalar<DateTime[]>(
            "SELECT coalesce(array_agg(fecha::timestamp), '{}') FROM catalogo.dia_inhabil WHERE fecha BETWEEN @a::date AND @b::date",
            new { a = hoy.AddDays(-30).ToDateTime(TimeOnly.MinValue), b = hoy.AddDays(60).ToDateTime(TimeOnly.MinValue) }))
            .Select(DateOnly.FromDateTime).ToHashSet();
        var limite = DiasHabiles.Sumar(hoy, 4, inhabiles);
        var pasado = hoy.AddDays(-10);
        var atraso = Enumerable.Range(1, 10).Select(pasado.AddDays)
            .Count(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !inhabiles.Contains(d));
        await Escenario.Sql(
            """
            UPDATE tramites.tramite SET fecha_limite = @limite WHERE tramite_id = @id;
            UPDATE tramites.tramite SET fecha_limite = @pasado WHERE tramite_id = @idVencido;
            UPDATE tramites.tramite SET estado = 'emitido' WHERE tramite_id = @idCerrado;
            """,
            new { limite = limite.ToDateTime(TimeOnly.MinValue), pasado = pasado.ToDateTime(TimeOnly.MinValue), id, idVencido, idCerrado });

        var bandeja = await Get(cDir, "/api/v1/tramites?abiertos=false&por_pagina=100");
        var fila = Fila(bandeja, folio);
        Assert.Equal("Prueba Integración", fila.GetProperty("asignado").GetString());
        Assert.Equal(4, fila.GetProperty("dias_habiles").GetInt32());
        Assert.Equal(-atraso, Fila(bandeja, vencido).GetProperty("dias_habiles").GetInt32());
        Assert.Equal(JsonValueKind.Null, Fila(bandeja, vencido).GetProperty("asignado").ValueKind);
        Assert.Equal(JsonValueKind.Null, Fila(bandeja, cerrado).GetProperty("dias_habiles").ValueKind);
        Assert.Equal(4, (await Get(cGes, $"/api/v1/tramites/{folio}")).GetProperty("dias_habiles").GetInt32());

        // El ciudadano ve su plazo, pero no quién lleva el caso.
        var mios = Fila(await Get(cCiu, "/api/v1/tramites/mios?por_pagina=100"), folio);
        Assert.Equal(JsonValueKind.Null, mios.GetProperty("asignado").ValueKind);
        Assert.Equal(4, mios.GetProperty("dias_habiles").GetInt32());
    }
}
