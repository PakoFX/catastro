using System.Net;
using System.Text.Json;
using Catastro.Core;
using Dapper;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// Portadas de crates/api/tests/estadisticas.rs (RF-EST-01..03). Rust usaba los datos de datagen (miles de
/// predios); aquí cada prueba arma sus colonias, calles y servicios con nombres únicos y revisa los números
/// exactos de lo suyo, más las propiedades generales del total (otras pruebas pueden dejar predios activos).
/// </summary>
[Trait("Category", "Integracion")]
public sealed class EstadisticasPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private const string Ruta = "/api/v1/estadisticas/servicios";

    private static Uri U(string ruta) => new(ruta, UriKind.Relative);

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Get(HttpClient http, string ruta)
    {
        var r = await http.GetAsync(U(ruta));
        var texto = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, texto.Length > 0 && texto[0] is '{' or '[' ? JsonElement.Parse(texto) : default);
    }

    private sealed record Datos(string ColoniaUrbana, string ColoniaSuburbana, string CalleCompleta, string CalleSoloAgua);

    /// <summary>
    /// Dos colonias propias: una urbana habitacional con 3 predios sobre una calle con los 9 servicios y otra
    /// suburbana comercial con 2 predios sobre una calle que solo tiene agua. Refresca las vistas al final.
    /// </summary>
    private static async Task<Datos> Preparar()
    {
        var marca = Guid.CreateVersion7().ToString("N")[^10..];
        var d = new Datos($"Urbana {marca}", $"Suburbana {marca}", $"Completa {marca}", $"Solo agua {marca}");
        var url = Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!);
        static Task<long> Uno(NpgsqlConnection c, string sql, object args) => c.ExecuteScalarAsync<long>(sql, args);
        long coloniaU, coloniaS, tramoU, tramoS;
        await using (var c = new NpgsqlConnection(url))
        {
            await c.OpenAsync();
            const string colonia = """
                INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
                VALUES (@nombre, 'Colonia', '96400', ST_Multi(ST_Transform(ST_MakeEnvelope(329000, 1999000, 334000, 2004000, 32615), 4326)))
                RETURNING colonia_id
                """;
            const string tramo = """
                WITH ca AS (INSERT INTO cartografia.calle (codigo_calle, tipo_vialidad, nombre) VALUES (@codigo, 'Calle', @nombre) RETURNING calle_id)
                INSERT INTO cartografia.tramo_calle (calle_id, colonia_id, geom)
                SELECT calle_id, @colonia, ST_Transform(ST_SetSRID(ST_MakeLine(ST_MakePoint(330000, 2000000), ST_MakePoint(330100, 2000000)), 32615), 4326) FROM ca
                RETURNING tramo_id
                """;
            coloniaU = await Uno(c, colonia, new { nombre = d.ColoniaUrbana });
            coloniaS = await Uno(c, colonia, new { nombre = d.ColoniaSuburbana });
            tramoU = await Uno(c, tramo, new { codigo = $"EST-U-{marca}", nombre = d.CalleCompleta, colonia = coloniaU });
            tramoS = await Uno(c, tramo, new { codigo = $"EST-S-{marca}", nombre = d.CalleSoloAgua, colonia = coloniaS });
            await c.ExecuteAsync(
                """
                INSERT INTO cartografia.servicio_tramo (tramo_id, servicio, disponible, fecha)
                SELECT @tramoU, s, true, current_date FROM unnest(enum_range(NULL::catalogo.servicio)) s
                UNION ALL
                SELECT @tramoS, s, s = 'agua_potable', current_date FROM unnest(enum_range(NULL::catalogo.servicio)) s
                """,
                new { tramoU, tramoS });
        }
        foreach (var (colonia, tramo, zona, uso, n) in new[]
                 {
                     (coloniaU, tramoU, "urbana", "habitacional", 3),
                     (coloniaS, tramoS, "suburbana", "comercial", 2),
                 })
        {
            for (var i = 0; i < n; i++)
            {
                var (id, _) = await Escenario.Predio(null);
                await Escenario.AsignarClave(id);
                await Escenario.Sql(
                    """
                    UPDATE cartografia.predio
                       SET colonia_id = @colonia, tramo_frente_id = @tramo,
                           tipo_zona = @zona::catalogo.tipo_zona, uso = @uso::catalogo.uso_predio
                     WHERE predio_id = @id
                    """,
                    new { id, colonia, tramo, zona, uso });
            }
        }
        await Escenario.Sql("SELECT auditoria.refrescar_vistas('servicios')");
        return d;
    }

    private static JsonElement? Colonia(JsonElement t, string nombre) =>
        t.GetProperty("colonias").EnumerateArray().Where(c => c.GetProperty("colonia").GetString() == nombre)
            .Select(c => (JsonElement?)c).FirstOrDefault();

    private static double[] Porcentajes(JsonElement colonia) =>
        [.. colonia.GetProperty("porcentajes").EnumerateArray().Select(p => p.GetDouble())];

    [Fact]
    public async Task Rf_Est_01_02_03_ServiciosPorColoniaYCalle()
    {
        var d = await Preparar();
        var (dir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var (ciu, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);

        Assert.Equal(HttpStatusCode.Forbidden, (await Get(ciu, Ruta)).Estado);
        var (e, t) = await Get(dir, Ruta);
        Assert.Equal(HttpStatusCode.OK, e);
        var predios = t.GetProperty("predios").GetInt64();
        Assert.True(predios >= 5, $"{predios}");
        var cobertura = t.GetProperty("cobertura").EnumerateArray().ToList();
        Assert.Equal(9, cobertura.Count);
        Assert.Equal(9, t.GetProperty("total_servicios").GetInt32());
        Assert.Equal(5, t.GetProperty("umbral").GetInt64());
        Assert.Equal(("agua_potable", "Agua potable"), (cobertura[0].GetProperty("servicio").GetString(), cobertura[0].GetProperty("nombre").GetString()));
        Assert.Equal(
            predios,
            t.GetProperty("colonias").EnumerateArray().Sum(c => c.GetProperty("predios").GetInt64())); // las colonias suman el total

        // Números exactos de lo propio: 3 predios con todo y 2 solo con agua.
        var urbana = Colonia(t, d.ColoniaUrbana)!.Value;
        Assert.Equal(3, urbana.GetProperty("predios").GetInt64());
        Assert.Equal(JsonValueKind.Number, urbana.GetProperty("colonia_id").ValueKind);
        Assert.All(Porcentajes(urbana), p => Assert.Equal(100.0, p));
        var suburbana = Colonia(t, d.ColoniaSuburbana)!.Value;
        Assert.Equal([100.0, 0, 0, 0, 0, 0, 0, 0, 0], Porcentajes(suburbana));

        // Calles: a lo más 10, de menos a más servicios; la de solo agua (1 < umbral) cuenta en el mosaico.
        var calles = t.GetProperty("calles").EnumerateArray().Select(c => c.GetProperty("servicios").GetInt64()).ToList();
        Assert.InRange(calles.Count, 1, 10);
        Assert.Equal(calles.Order(), calles);
        Assert.True(calles[0] <= 1, "la calle con solo agua o una peor va primero");
        Assert.True(t.GetProperty("calles_bajo_umbral").GetInt32() >= 1);

        // Filtros: la zona suburbana es una parte; vacío = sin filtro; un valor desconocido es 422.
        var (_, s) = await Get(dir, $"{Ruta}?zona=suburbana&uso=");
        var sub = s.GetProperty("predios").GetInt64();
        Assert.True(sub > 0 && sub < predios, $"{sub} de {predios}");
        Assert.NotNull(Colonia(s, d.ColoniaSuburbana));
        Assert.Null(Colonia(s, d.ColoniaUrbana));
        var (_, h) = await Get(dir, $"{Ruta}?uso=habitacional&zona=urbana");
        Assert.Equal(3, Colonia(h, d.ColoniaUrbana)!.Value.GetProperty("predios").GetInt64());
        var (e2, p) = await Get(dir, $"{Ruta}?uso=hotel");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e2);
        Assert.Equal("Uso desconocido", p.GetProperty("campos").GetProperty("uso").GetString());
        var (e3, z) = await Get(dir, $"{Ruta}?zona=marte");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e3);
        Assert.Equal("Zona desconocida", z.GetProperty("campos").GetProperty("zona").GetString());

        // RF-EST-03: CSV (con BOM para Excel) y PDF.
        var csv = await dir.GetAsync(U($"{Ruta}/csv?zona=urbana"));
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
        Assert.Contains("servicios-por-colonia.csv", csv.Content.Headers.ContentDisposition?.ToString() ?? "", StringComparison.Ordinal);
        var texto = System.Text.Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync());
        Assert.StartsWith("﻿Colonia,Predios,Agua potable (%)", texto, StringComparison.Ordinal);
        Assert.Contains($"\r\n{d.ColoniaUrbana},3,100.0,100.0,100.0,100.0,100.0,100.0,100.0,100.0,100.0\r\n", texto, StringComparison.Ordinal);
        Assert.DoesNotContain(d.ColoniaSuburbana, texto, StringComparison.Ordinal);

        var pdf = await dir.GetAsync(U($"{Ruta}/pdf"));
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(await pdf.Content.ReadAsByteArrayAsync())[..5], StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await ciu.GetAsync(U($"{Ruta}/pdf"))).StatusCode);
    }

    /// <summary>Solo DIR y ANA tienen <c>estadistica:ver:todos</c>: los demás roles reciben 403 en las tres rutas.</summary>
    [Theory]
    [InlineData(Rol.Director, HttpStatusCode.OK)]
    [InlineData(Rol.Analista, HttpStatusCode.OK)]
    [InlineData(Rol.Ciudadano, HttpStatusCode.Forbidden)]
    [InlineData(Rol.Notaria, HttpStatusCode.Forbidden)]
    [InlineData(Rol.Ventanilla, HttpStatusCode.Forbidden)]
    [InlineData(Rol.Editor, HttpStatusCode.Forbidden)]
    [InlineData(Rol.Cajero, HttpStatusCode.Forbidden)]
    [InlineData(Rol.Administrador, HttpStatusCode.Forbidden)]
    public async Task Rf_Est_01_SoloDirYAnaVenEstadisticas(Rol rol, HttpStatusCode esperado)
    {
        var (http, _) = await Escenario.ClienteCon(api, rol);
        Assert.Equal(esperado, (await http.GetAsync(U(Ruta))).StatusCode);
        Assert.Equal(esperado, (await http.GetAsync(U($"{Ruta}/csv"))).StatusCode);
        if (esperado != HttpStatusCode.OK)
        {
            // El PDF se prueba completo arriba (compilar con Typst es lento); aquí solo que se niega.
            Assert.Equal(esperado, (await http.GetAsync(U($"{Ruta}/pdf"))).StatusCode);
        }
    }

    [Fact]
    public async Task Rf_Est_01_SinSesionEs401()
    {
        using var http = api.CreateClient();
        foreach (var r in new[] { Ruta, $"{Ruta}/csv", $"{Ruta}/pdf" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(U(r))).StatusCode);
        }
    }
}
