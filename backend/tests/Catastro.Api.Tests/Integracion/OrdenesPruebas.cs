using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Catastro.Api.Dominio.Ordenes;
using Catastro.Api.Dominio.Pagos;
using Catastro.Api.Dominio.Tramites;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Catastro.Core.Pagos;
using Catastro.Core.Predios;
using Catastro.Core.Puertos;
using Catastro.Core.Valores;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// RF-MOV-01..05 y RF-EDI-01..05: alta en línea, editor cartográfico, fusión, subdivisión, baja, cambio de propietario y
/// cambio de zona por la orden de trabajo. Portadas de crates/api/tests/{editor,movimientos,cambio_propietario,cambio_zona}.rs.
/// <para>
/// Rust tomaba manzanas al azar de <c>datagen</c>; aquí no hay datagen, así que cada prueba que traza crea su propia
/// manzana de 50×50 m en una franja del municipio de pruebas que ni <c>Escenario.AsignarClave</c> ni datagen usan, en
/// la primera casilla sin predios vivos (la base de pruebas se acumula entre corridas).
/// </para>
/// </summary>
[Trait("Category", "Integracion")]
public sealed class OrdenesPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static readonly byte[] Pdf = "%PDF-1.4\n% prueba\n"u8.ToArray();

    private static string UrlDueno => Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!);

    private static NpgsqlConnection Dueno() => new(UrlDueno);

    private static Uri U(string ruta) => new(ruta, UriKind.Relative);

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Leer(HttpResponseMessage r)
    {
        var texto = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, texto.Length > 0 && texto[0] is '{' or '[' ? JsonElement.Parse(texto) : default);
    }

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Pedir(HttpClient http, string metodo, string ruta, object? cuerpo = null)
    {
        using var req = new HttpRequestMessage(new HttpMethod(metodo), U(ruta)) { Content = cuerpo is null ? null : JsonContent.Create(cuerpo) };
        return await Leer(await http.SendAsync(req));
    }

    private static async Task<(HttpClient Http, UsuarioId Usuario, PersonaId Persona)> Con(ApiDePrueba api, Rol rol)
    {
        var (http, u) = await Escenario.ClienteCon(api, rol);
        return (http, u, await Escenario.PersonaDe(u));
    }

    /// <summary>#654: un id que no cumple la restricción de la ruta da 404 con <c>problem+json</c>, no un cuerpo vacío.</summary>
    [Theory]
    [InlineData("/api/v1/ordenes-trabajo/abc")]
    [InlineData("/api/v1/ordenes-trabajo/1.5")]
    [InlineData("/api/v1/no-existe")]
    [InlineData("/api/v1/documentos/abc/archivo")]
    public async Task RutaInexistenteDaProblemJson(string ruta)
    {
        var (http, _, _) = await Con(api, Rol.Gestor);
        using var r = await http.GetAsync(U(ruta));
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType?.MediaType);
        var cuerpo = JsonElement.Parse(await r.Content.ReadAsStringAsync());
        Assert.Equal(404, cuerpo.GetProperty("status").GetInt32());
        // #873: el mismo `type` que los 404 de la API.
        Assert.Equal("no-encontrado", cuerpo.GetProperty("type").GetString());
    }

    private static async Task<JsonElement> Subir(HttpClient http, string folio, string tipo)
    {
        using var form = new MultipartFormDataContent("XLIMITEX") { { new StringContent(tipo), "tipo" } };
        var archivo = new ByteArrayContent(Pdf);
        archivo.Headers.ContentType = new("application/pdf");
        form.Add(archivo, "archivo", "doc.pdf");
        var (e, t) = await Leer(await http.PostAsync(U($"/api/v1/tramites/{folio}/documentos"), form));
        Assert.True(e == HttpStatusCode.OK, t.ToString());
        return t;
    }

    /// <summary>Sube todos los requisitos obligatorios y ventanilla los aprueba; devuelve el trámite (comun::expediente_aprobado).</summary>
    private static async Task<JsonElement> ExpedienteAprobado(HttpClient ciudadano, HttpClient ventanilla, JsonElement t)
    {
        var folio = t.GetProperty("folio").GetString()!;
        var claves = t.GetProperty("requisitos").EnumerateArray()
            .Where(r => r.GetProperty("obligatorio").GetBoolean())
            .Select(r => r.GetProperty("clave").GetString()!)
            .ToList();
        foreach (var c in claves)
        {
            t = await Subir(ciudadano, folio, c);
        }
        t = await Escenario.EnviarARevision(ciudadano, folio);
        foreach (var r in t.GetProperty("requisitos").EnumerateArray().ToList())
        {
            if (r.GetProperty("documento") is not { ValueKind: JsonValueKind.Object } d)
            {
                continue;
            }
            var (e, x) = await Pedir(ventanilla, "POST", $"/api/v1/tramites/{folio}/documentos/{d.GetProperty("id").GetInt64()}/revision", new { aprobar = true });
            Assert.True(e == HttpStatusCode.OK, x.ToString());
            t = x;
        }
        return t;
    }

    /// <summary>El solicitante paga por SPEI y Openpay (falso) lo confirma.</summary>
    private async Task Pagar(HttpClient ciudadano, string folio, string metodo = "bank_account")
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/tramites/{folio}/pagos")) { Content = JsonContent.Create(new { metodo }) };
        req.Headers.Add("Idempotency-Key", Guid.CreateVersion7().ToString());
        var (e, c) = await Leer(await ciudadano.SendAsync(req));
        Assert.True(e == HttpStatusCode.Created, c.ToString());
        var id = Texto(c, "openpay_id");
        Assert.True(((PasarelaFalsa)api.Services.GetRequiredService<IPasarelaPago>()).FijarEstado(id, EstadoCargo.Completed));
        await api.Services.GetRequiredService<ServicioPagos>().ConciliarCargo(Contexto.Sistema(), id, CancellationToken.None);
    }

    /// <summary>RF-COB-01: el Gestor propone una unidad de la primera tarifa, el Director autoriza y el ciudadano paga.</summary>
    private async Task Cobrar(HttpClient ciudadano, HttpClient gestor, HttpClient director, string folio)
    {
        var ruta = $"/api/v1/tramites/{folio}/cobros";
        var (_, v) = await Pedir(gestor, "GET", ruta);
        Assert.True(v.GetProperty("listo").GetBoolean(), v.ToString());
        var tarifa = v.GetProperty("tarifas")[0].GetProperty("tarifa_id").GetInt64();
        var (e, x) = await Pedir(gestor, "POST", ruta, new { renglones = new[] { new { tarifa_id = tarifa, cantidad = 1 } } });
        Assert.True(e == HttpStatusCode.OK, x.ToString());
        (e, x) = await Pedir(director, "POST", $"{ruta}/decision", new { decision = "autoriza" });
        Assert.True(e == HttpStatusCode.OK, x.ToString());
        await Pagar(ciudadano, folio);
    }

    /// <summary>Id de la OT abierta del trámite, como la ve el editor en su lista.</summary>
    private static async Task<long> OtDe(HttpClient editor, string folio)
    {
        var (_, l) = await Pedir(editor, "GET", "/api/v1/ordenes-trabajo");
        return l.EnumerateArray().First(o => o.GetProperty("tramite_folio").GetString() == folio).GetProperty("id").GetInt64();
    }

    /// <summary>
    /// Manzana de prueba de 50×50 m (UTM 15N) en la primera casilla libre de la franja x 332 100–333 900,
    /// y 1 999 100–2 003 900 (fuera de la de <c>Escenario.AsignarClave</c>); región 09-9x. Devuelve su id y su esquina suroeste.
    /// </summary>
    private static async Task<(long Id, double X, double Y)> Manzana()
    {
        await using var c = Dueno();
        await c.ExecuteAsync(
            """
            INSERT INTO cartografia.municipio (municipio_id, nombre, geom)
            SELECT '040', 'Coatzacoalcos (pruebas)',
                   ST_Multi(ST_Transform(ST_MakeEnvelope(329000, 1999000, 334000, 2004000, 32615), 4326))
             ON CONFLICT (municipio_id) DO NOTHING
            """);
        var (k, x, y) = await c.QuerySingleAsync<(int, double, double)>(
            """
            SELECT k, x, y
              FROM (SELECT k, (332100 + (k % 30) * 60)::float8 AS x, (1999100 + (k / 30) * 60)::float8 AS y FROM generate_series(0, 2399) k) s,
                   LATERAL (SELECT ST_Transform(ST_MakeEnvelope(x, y, x + 50, y + 50, 32615), 4326) AS e) e
             WHERE EXISTS (SELECT 1 FROM cartografia.municipio m WHERE m.municipio_id = '040' AND ST_CoveredBy(e.e, m.geom))
               AND NOT EXISTS (SELECT 1 FROM cartografia.predio p WHERE p.estado <> 'baja' AND p.geom && e.e AND ST_Intersects(p.geom, e.e))
               AND NOT EXISTS (SELECT 1 FROM cartografia.manzana z JOIN cartografia.region r USING (region_id)
                                WHERE z.geom && e.e AND ST_Intersects(z.geom, e.e)
                                  AND NOT (r.zona = '09' AND r.numero::int = 90 + k / 1000 AND z.numero::int = k % 1000))
             ORDER BY k LIMIT 1
            """);
        var region = (90 + k / 1000).ToString(CultureInfo.InvariantCulture);
        var numero = (k % 1000).ToString("000", CultureInfo.InvariantCulture);
        await c.ExecuteAsync(
            """
            INSERT INTO cartografia.region (zona, numero, nombre, tipo_zona, geom)
            VALUES ('09', @region, 'Pruebas de órdenes', 'urbana',
                    ST_Multi(ST_Transform(ST_MakeEnvelope(332000, 1999000, 334000, 2004000, 32615), 4326)))
            ON CONFLICT (zona, numero) DO NOTHING
            """,
            new { region });
        var id = await c.ExecuteScalarAsync<long>(
            """
            WITH r AS (SELECT region_id FROM cartografia.region WHERE zona = '09' AND numero = @region),
                 n AS (INSERT INTO cartografia.manzana (region_id, numero, geom)
                       SELECT region_id, @numero, ST_Multi(ST_Transform(ST_MakeEnvelope(@x, @y, @x + 50, @y + 50, 32615), 4326)) FROM r
                       ON CONFLICT (region_id, numero) DO NOTHING RETURNING manzana_id)
            SELECT manzana_id FROM n
            UNION ALL
            SELECT manzana_id FROM cartografia.manzana WHERE region_id = (SELECT region_id FROM r) AND numero = @numero
            LIMIT 1
            """,
            new { region, numero, x, y });
        return (id, x, y);
    }

    /// <summary>Rectángulo en UTM 15N como anillo <c>[lng, lat]</c> sin cierre.</summary>
    private static async Task<double[][]> Rect(double x0, double y0, double x1, double y1)
    {
        await using var c = Dueno();
        var g = await c.ExecuteScalarAsync<string>(
            "SELECT ST_AsGeoJSON(ST_Transform(ST_MakeEnvelope(@x0, @y0, @x1, @y1, 32615), 4326), 9)",
            new { x0, y0, x1, y1 });
        var a = JsonElement.Parse(g!).GetProperty("coordinates")[0].Deserialize<double[][]>()!;
        return a[..^1];
    }

    /// <summary>Predio activo con clave del propietario dado, con geometría y manzana (movimientos.rs::predio).</summary>
    private static async Task<(long Id, Guid Uuid)> PredioEn(long manzana, PersonaId persona, double x0, double y0, double x1, double y1)
    {
        await using var c = Dueno();
        var (id, uuid) = await c.QuerySingleAsync<(long, Guid)>(
            """
            INSERT INTO cartografia.predio (tipo_predio, superficie_m2, geom, manzana_id)
            VALUES ('urbano', round((@x1 - @x0) * (@y1 - @y0))::numeric,
                    ST_Multi(ST_Transform(ST_MakeEnvelope(@x0, @y0, @x1, @y1, 32615), 4326)), @manzana)
            RETURNING predio_id, uuid_publico
            """,
            new { x0, y0, x1, y1, manzana });
        await c.ExecuteAsync(
            "INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje) VALUES (@p, @id, 'propietario', 100)",
            new { p = persona.Valor, id });
        await Escenario.AsignarClave(id);
        return (id, uuid);
    }

    private static async Task<T> Escalar<T>(string sql, object? args = null)
    {
        await using var c = Dueno();
        return (await c.ExecuteScalarAsync<T>(sql, args))!;
    }

    private static Task<long> Colonia() => Escalar<long>(
        """
        INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
        VALUES (@nombre, 'colonia', '96400', ST_Multi(ST_Transform(ST_MakeEnvelope(330000, 2000000, 331000, 2001000, 32615), 4326)))
        RETURNING colonia_id
        """,
        new { nombre = $"Colonia prueba {Guid.CreateVersion7():N}" });

    /// <summary>#1139: la franja de pruebas queda al oeste del límite real del municipio; aquí se le agrega.</summary>
    private static Task<int> LimiteConFranjaDePruebas() => Escalar<int>(
        """
        UPDATE cartografia.limite_municipal
           SET geom = ST_Multi(ST_Union(geom, ST_Transform(ST_MakeEnvelope(329000, 1999000, 334000, 2004000, 32615), 4326)))
         WHERE municipio_id = '040' RETURNING 1
        """);

    private static string Texto(JsonElement e, string p) => e.GetProperty(p).GetString()!;

    [Fact]
    public async Task Rf_Cob_01_ConsultarCobrosDeAltaNoTomaElCasoNiCreaOrden()
    {
        var (cc, _, _) = await Con(api, Rol.Ciudadano);
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (administrador, _) = await Escenario.ClienteCon(api, Rol.Administrador);
        using var adm = administrador;
        using var anonimo = api.CreateClient();
        var (creada, alta) = await Pedir(cc, "POST", "/api/v1/tramites/alta", new { tipo_predio = "urbano", superficie_m2 = "123", colonia_id = await Colonia(), domicilio = "Calle Prueba 12" });
        Assert.Equal(HttpStatusCode.Created, creada);
        var folio = Texto(alta, "folio");
        var ruta = $"/api/v1/tramites/{folio}";
        foreach (var requisito in alta.GetProperty("requisitos").EnumerateArray().Where(r => r.GetProperty("obligatorio").GetBoolean()))
        {
            await Subir(cc, folio, Texto(requisito, "clave"));
        }
        var enviado = await Escenario.EnviarARevision(cc, folio);
        Assert.Equal("en_revision", Texto(enviado, "estado"));
        Assert.True(enviado.GetProperty("cancelacion").GetProperty("puede").GetBoolean());

        await using var db = Dueno();
        const string consulta = """
            SELECT t.estado::text, t.asignado_a, t.asignado_en,
                   (SELECT count(*) FROM pagos.orden_pago o WHERE o.tramite_id = t.tramite_id),
                   (SELECT count(*) FROM tramites.caso_movimiento m WHERE m.tramite_id = t.tramite_id),
                   (SELECT count(*) FROM tramites.tramite_evento e WHERE e.tramite_id = t.tramite_id)
              FROM tramites.tramite t WHERE t.folio = @folio
            """;
        var datos = new { folio };
        var antes = await db.QuerySingleAsync<(string Estado, long? AsignadoA, DateTimeOffset? AsignadoEn, long Ordenes, long Movimientos, long Eventos)>(consulta, datos);
        Assert.Null(antes.AsignadoA);
        Assert.Equal(0L, antes.Ordenes);

        var cobros = $"{ruta}/cobros";
        Assert.Equal(HttpStatusCode.Unauthorized, (await Pedir(anonimo, "GET", cobros)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(cc, "GET", cobros)).Estado);
        foreach (var lector in new[] { ges, ges, dir, adm })
        {
            var (estado, vista) = await Pedir(lector, "GET", cobros);
            Assert.Equal(HttpStatusCode.OK, estado);
            Assert.NotEmpty(vista.GetProperty("tarifas").EnumerateArray());
            Assert.Equal(JsonValueKind.Null, vista.GetProperty("propuesta").ValueKind);
            Assert.Equal(antes, await db.QuerySingleAsync<(string, long?, DateTimeOffset?, long, long, long)>(consulta, datos));
        }
        var (consultado, detalle) = await Pedir(cc, "GET", ruta);
        Assert.Equal(HttpStatusCode.OK, consultado);
        Assert.True(detalle.GetProperty("cancelacion").GetProperty("puede").GetBoolean());
    }

    [Fact]
    public async Task Rf_Cob_01_ConsultarCobrosDeAltaDevueltosConservaElMotivoYLaPropuesta()
    {
        var (cc, _, _) = await Con(api, Rol.Ciudadano);
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (administrador, _) = await Escenario.ClienteCon(api, Rol.Administrador);
        using var adm = administrador;
        var (creada, alta) = await Pedir(cc, "POST", "/api/v1/tramites/alta", new { tipo_predio = "urbano", superficie_m2 = "123", colonia_id = await Colonia(), domicilio = "Calle Prueba 12" });
        Assert.Equal(HttpStatusCode.Created, creada);
        await ExpedienteAprobado(cc, ges, alta);
        var folio = Texto(alta, "folio");
        var ruta = $"/api/v1/tramites/{folio}/cobros";
        var (consultada, inicial) = await Pedir(ges, "GET", ruta);
        Assert.Equal(HttpStatusCode.OK, consultada);
        Assert.True(inicial.GetProperty("listo").GetBoolean());
        var tarifa = inicial.GetProperty("tarifas").EnumerateArray()
            .First(x => Texto(x, "concepto").StartsWith("Plano catastral", StringComparison.Ordinal));
        var renglon = new { tarifa_id = tarifa.GetProperty("tarifa_id").GetInt64(), cantidad = 1 };
        // #1119: el plano se propone con importe; lo que se cobra por bloque de superficie, con cantidad.
        Assert.False(tarifa.GetProperty("por_unidad").GetBoolean());
        Assert.Contains(inicial.GetProperty("tarifas").EnumerateArray(), x => x.GetProperty("por_unidad").GetBoolean());
        var plano = tarifa.GetProperty("tarifa_id").GetInt64();
        object Importe(string importe, int? cantidad = null) => new { renglones = new[] { new { tarifa_id = plano, cantidad, importe } } };
        object[] solicitudesInvalidas =
        [
            new { },
            new { renglones = (object?)null },
            new { renglones = new object?[] { null } },
            new { renglones = new object?[] { renglon, null } },
            Importe("abc"),
            Importe("0"),
            Importe("-5"),
            Importe("10.555"),
            Importe("1000000"),
            Importe("100", cantidad: 2),
        ];
        foreach (var invalida in solicitudesInvalidas)
        {
            var (estado, problema) = await Pedir(ges, "POST", ruta, invalida);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, estado);
            Assert.Equal("validacion-fallida", Texto(problema, "type"));
            Assert.False(string.IsNullOrWhiteSpace(Texto(problema.GetProperty("campos"), "renglones")));
        }
        Assert.Equal(JsonValueKind.Null, (await Pedir(ges, "GET", ruta)).Cuerpo.GetProperty("propuesta").ValueKind);
        await using var db = Dueno();
        Assert.Equal(0L, await db.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio", new { folio }));

        var solicitud = Importe("735.50");
        var (propuesta, primera) = await Pedir(ges, "POST", ruta, solicitud);
        Assert.Equal(HttpStatusCode.OK, propuesta);
        Assert.Equal("por_autorizar", Texto(primera.GetProperty("propuesta"), "estado"));
        Assert.Equal("735.50", Texto(primera.GetProperty("propuesta"), "monto"));
        Assert.Equal(735.50m, await db.ExecuteScalarAsync<decimal>(
            "SELECT c.monto FROM pagos.orden_pago_concepto c JOIN pagos.orden_pago o USING (orden_pago_id) JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio",
            new { folio }));
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(adm, "POST", ruta, solicitud)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(adm, "POST", $"{ruta}/decision", new { decision = "autoriza" })).Estado);
        var (estadoAdm, cobrosAdm) = await Pedir(adm, "GET", ruta);
        Assert.Equal(HttpStatusCode.OK, estadoAdm);
        Assert.Equal(primera.GetProperty("propuesta").GetRawText(), cobrosAdm.GetProperty("propuesta").GetRawText());

        const string motivo = "Corrige el concepto del plano";
        var (decision, _) = await Pedir(dir, "POST", $"{ruta}/decision", new { decision = "devuelve", motivo });
        Assert.Equal(HttpStatusCode.OK, decision);
        var (recargada, devuelta) = await Pedir(ges, "GET", ruta);
        Assert.Equal(HttpStatusCode.OK, recargada);
        Assert.True(devuelta.GetProperty("listo").GetBoolean());
        var anterior = devuelta.GetProperty("propuesta");
        Assert.Equal(("cancelada", motivo), (Texto(anterior, "estado"), Texto(anterior, "observaciones")));

        const string historial = """
            SELECT o.orden_pago_id, o.estado::text, o.observaciones, o.monto, c.descripcion, c.monto
              FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id)
              JOIN pagos.orden_pago_concepto c USING (orden_pago_id)
             WHERE t.folio = @folio ORDER BY o.orden_pago_id, c.renglon
            """;
        var datos = new { folio };
        var original = await db.QuerySingleAsync<(long Id, string Estado, string? Motivo, decimal Total, string Concepto, decimal Importe)>(historial, datos);
        Assert.Equal(("cancelada", motivo), (original.Estado, original.Motivo));

        var (reenviada, vigente) = await Pedir(ges, "POST", ruta, solicitud);
        Assert.Equal(HttpStatusCode.OK, reenviada);
        Assert.Equal("por_autorizar", Texto(vigente.GetProperty("propuesta"), "estado"));
        var ordenes = (await db.QueryAsync<(long Id, string Estado, string? Motivo, decimal Total, string Concepto, decimal Importe)>(historial, datos)).AsList();
        Assert.Equal(2, ordenes.Count);
        Assert.Equal(original, ordenes[0]);
        Assert.NotEqual(original.Id, ordenes[1].Id);
        Assert.Equal("por_autorizar", ordenes[1].Estado);
        Assert.Null(ordenes[1].Motivo);
    }

    [Theory]
    [InlineData("123", 0)]
    [InlineData("1000", 0)]
    [InlineData("1000.01", 1)]
    [InlineData("1250", 3)]
    [InlineData(null, 0)]
    public async Task Rf_Cob_01_SugerirCobrosDeAltaUsaSuperficieDeclaradaSinCrearOrden(string? superficie, int bloques)
    {
        var (cc, _, _) = await Con(api, Rol.Ciudadano);
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (creada, alta) = await Pedir(cc, "POST", "/api/v1/tramites/alta", new { tipo_predio = "urbano", superficie_m2 = superficie, colonia_id = await Colonia(), domicilio = "Calle Prueba 12" });
        Assert.Equal(HttpStatusCode.Created, creada);
        await ExpedienteAprobado(cc, ges, alta);
        var folio = Texto(alta, "folio");
        var ruta = $"/api/v1/tramites/{folio}/cobros";
        var (consultada, vista) = await Pedir(ges, "GET", ruta);
        Assert.Equal(HttpStatusCode.OK, consultada);
        var sugerencia = vista.GetProperty("sugerencia");
        var tarifas = vista.GetProperty("tarifas").EnumerateArray().ToDictionary(t => Texto(t, "concepto"));
        var plano = tarifas["Plano catastral (hasta 1,000 m²)"].GetProperty("tarifa_id").GetInt64();
        var adicional = tarifas["Plano: cada 100 m² adicionales"].GetProperty("tarifa_id").GetInt64();
        var renglones = sugerencia.GetProperty("renglones").EnumerateArray().ToArray();
        // #1139: sin superficie declarada se sugiere solo el plano base.
        Assert.Equal(
            superficie is null ? null : decimal.Parse(superficie, CultureInfo.InvariantCulture),
            sugerencia.GetProperty("superficie_declarada_m2").GetString() is { } dicha ? decimal.Parse(dicha, CultureInfo.InvariantCulture) : (decimal?)null);
        void Renglon(JsonElement r, string concepto, int cantidad)
        {
            var tarifa = tarifas[concepto];
            Assert.Equal(tarifa.GetProperty("tarifa_id").GetInt64(), r.GetProperty("tarifa_id").GetInt64());
            Assert.Equal(cantidad, r.GetProperty("cantidad").GetInt32());
            Assert.Equal(Dinero.Parse(Texto(tarifa, "monto")).Multiplicar(cantidad), Dinero.Parse(Texto(r, "importe")));
        }
        Assert.Equal(bloques == 0 ? 1 : 2, renglones.Length);
        Renglon(renglones[0], "Plano catastral (hasta 1,000 m²)", 1);
        if (bloques > 0)
        {
            Renglon(renglones[1], "Plano: cada 100 m² adicionales", bloques);
        }
        Assert.Equal(Dinero.Sumar(renglones.Select(r => Dinero.Parse(Texto(r, "importe")))), Dinero.Parse(Texto(sugerencia, "total")));
        var (_, repetida) = await Pedir(ges, "GET", ruta);
        Assert.True(JsonElement.DeepEquals(sugerencia, repetida.GetProperty("sugerencia")));
        var (excesoPlano, problemaPlano) = await Pedir(ges, "POST", ruta, new { renglones = new[] { new { tarifa_id = plano, cantidad = 500 } } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, excesoPlano);
        Assert.Contains("un plano catastral base", Texto(problemaPlano.GetProperty("campos"), "renglones"), StringComparison.Ordinal);
        var (excesoBloques, problemaBloques) = await Pedir(ges, "POST", ruta, new
        {
            renglones = new[] { new { tarifa_id = plano, cantidad = 1 }, new { tarifa_id = adicional, cantidad = bloques + 1 } },
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, excesoBloques);
        var mensaje = Texto(problemaBloques.GetProperty("campos"), "renglones");
        Assert.Contains(superficie is null ? "No se declaró la superficie" : bloques == 0 ? "no admite bloques" : $"{bloques} bloques adicionales", mensaje, StringComparison.Ordinal);

        if (bloques > 0)
        {
            var (sinPlano, problemaSinPlano) = await Pedir(ges, "POST", ruta, new
            {
                renglones = new[] { new { tarifa_id = adicional, cantidad = 1 } },
            });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, sinPlano);
            Assert.Equal("La propuesta del alta debe incluir un plano catastral base", Texto(problemaSinPlano.GetProperty("campos"), "renglones"));
        }

        Assert.Equal(0L, await Escalar<long>(
            "SELECT count(*) FROM pagos.orden_pago JOIN tramites.tramite USING (tramite_id) WHERE folio = @folio", new { folio }));

        var solicitud = new { renglones = renglones.Select(r => new { tarifa_id = r.GetProperty("tarifa_id").GetInt64(), cantidad = r.GetProperty("cantidad").GetInt32() }) };
        var (propuesta, guardada) = await Pedir(ges, "POST", ruta, solicitud);
        Assert.Equal(HttpStatusCode.OK, propuesta);
        Assert.Equal(Texto(sugerencia, "total"), Texto(guardada.GetProperty("propuesta"), "monto"));
        Assert.Equal(JsonValueKind.Null, guardada.GetProperty("sugerencia").ValueKind);
    }

    /// <summary>RF-MOV-01 / RF-EDI-01..04 (editor.rs): alta de punta a punta, con validación en vivo, dueño de la OT y regreso.</summary>
    [Fact]
    public async Task Rf_Edi_AltaDePuntaAPunta()
    {
        var (cc, _, ciu) = await Con(api, Rol.Ciudadano);
        var (ges, gestor, _) = await Con(api, Rol.Gestor);
        var (otroEdi, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (manzana, mx, my) = await Manzana();
        // Un predio vivo en la esquina suroeste de la manzana (para el traslape); el resto está libre.
        await PredioEn(manzana, ciu, mx + 5, my + 5, mx + 13, my + 13);

        // --- El ciudadano pide el alta -------------------------------------------------
        var (e, p) = await Pedir(cc, "POST", "/api/v1/tramites/alta", new { tipo_predio = "urbano", superficie_m2 = "0", domicilio = "Calle 1" });
        Assert.True(e == HttpStatusCode.UnprocessableEntity, p.ToString());
        // Regla de la migración: un campo obligatorio que falta es 422 con su nombre.
        (e, p) = await Pedir(cc, "POST", "/api/v1/tramites/alta", new { tipo_predio = "urbano", superficie_m2 = "64" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e);
        Assert.True(p.GetProperty("campos").TryGetProperty("domicilio", out _), p.ToString());
        var colonia = await Colonia();
        // #689: ni 20 000 caracteres ni uno hecho de espacios de ancho cero.
        foreach (var domicilio in new[] { new string('x', 20_000), new string('x', 201), "Ca 1" + new string('​', 20) })
        {
            (e, p) = await Pedir(cc, "POST", "/api/v1/tramites/alta", new { tipo_predio = "urbano", superficie_m2 = "64", colonia_id = colonia, domicilio });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, e);
            Assert.True(p.GetProperty("campos").TryGetProperty("domicilio", out _), p.ToString());
        }
        // #1173: el número exterior va aparte y con la misma regla de la pantalla.
        foreach (var malo in new[] { "abc", "-12", "12; x", new string('1', 21) })
        {
            (e, p) = await Pedir(cc, "POST", "/api/v1/tramites/alta", new { tipo_predio = "urbano", superficie_m2 = "64", colonia_id = colonia, domicilio = "Calle Prueba 12", numero_exterior = malo });
            Assert.True(e == HttpStatusCode.UnprocessableEntity, p.ToString());
            Assert.True(p.GetProperty("campos").TryGetProperty("numero_exterior", out _), p.ToString());
        }
        var (e2, t) = await Pedir(cc, "POST", "/api/v1/tramites/alta", new { tipo_predio = "urbano", superficie_m2 = "64", colonia_id = colonia, domicilio = "Calle Prueba 12 int. B", terreno = "casa_2", numero_exterior = " 12 " });
        Assert.True(e2 == HttpStatusCode.Created, t.ToString());
        Assert.Equal("Calle Prueba 12 int. B", Texto(t, "direccion"));
        Assert.Equal("alta", Texto(t, "tipo"));
        var folio = Texto(t, "folio");
        var predioUuid = t.GetProperty("predio_uuid").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await Pedir(cc, "GET", $"/api/v1/tramites/{folio}")).Estado); // el ciudadano ve su trámite de alta

        // --- Expediente: al aprobar el último documento se abre la OT ----------------
        var claves = t.GetProperty("requisitos").EnumerateArray().Where(r => r.GetProperty("obligatorio").GetBoolean())
            .Select(r => Texto(r, "clave")).ToList();
        Assert.Contains("CROQUIS", claves);
        t = await ExpedienteAprobado(cc, ges, t);
        // MIG-10 (#309): «Pedir documento» no ofrece el recibo predial ni lo que ya está aprobado.
        var aprobados = t.GetProperty("requisitos").EnumerateArray()
            .Where(r => r.GetProperty("documento").ValueKind == JsonValueKind.Object).Select(r => Texto(r, "clave")).ToList();
        var pedibles = (await Pedir(ges, "GET", $"/api/v1/tramites/{folio}/caso")).Cuerpo.GetProperty("tipos_documento").EnumerateArray().Select(d => Texto(d, "clave")).ToList();
        Assert.NotEmpty(aprobados);
        Assert.Empty(pedibles.Intersect(aprobados.Append("PREDIAL")));
        // RF-COB-01: con el expediente completo nadie traza hasta que se autoriza y se paga.
        Assert.True(Texto(t, "estado") == "en_revision", t.ToString());
        async Task<long> Ordenes() => await Escalar<long>(
            "SELECT count(*) FROM tramites.orden_trabajo o JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio", new { folio });
        Assert.Equal(0L, await Ordenes());
        var cobros = $"/api/v1/tramites/{folio}/cobros";
        var (_, vista) = await Pedir(ges, "GET", cobros);
        // Otras pruebas publican tarifas del alta: aquí cuentan las de la migración.
        var tarifas = vista.GetProperty("tarifas").EnumerateArray().Where(x => Texto(x, "concepto").StartsWith("Plano", StringComparison.Ordinal))
            .Select(x => x.GetProperty("tarifa_id").GetInt64()).ToArray();
        Assert.Equal(2, tarifas.Length);
        object Propuesta(params (long Id, int N)[] r) => new { renglones = r.Select(x => new { tarifa_id = x.Id, cantidad = x.N }) };
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(cc, "GET", cobros)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(dir, "POST", cobros, Propuesta((tarifas[0], 1)))).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(ges, "POST", $"{cobros}/decision", new { decision = "autoriza" })).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", $"{cobros}/decision", new { decision = "autoriza" })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(ges, "POST", cobros, Propuesta())).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(ges, "POST", cobros, Propuesta((-1, 1)))).Estado);
        // Devuelta: el Gestor corrige y vuelve a proponer.
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", cobros, Propuesta((tarifas[0], 1)))).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ges, "POST", cobros, Propuesta((tarifas[0], 1)))).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(dir, "POST", $"{cobros}/decision", new { decision = "devuelve" })).Estado);
        var (_, devuelta) = await Pedir(dir, "POST", $"{cobros}/decision", new { decision = "devuelve", motivo = "Es un solo plano" });
        Assert.Equal(("cancelada", "Es un solo plano"), (Texto(devuelta.GetProperty("propuesta"), "estado"), Texto(devuelta.GetProperty("propuesta"), "observaciones")));
        // MIG-9 (#308): la devolución queda en el historial del caso y la bandeja la distingue.
        Assert.Equal(("Es un solo plano", "devolver: Es un solo plano"), await Devuelto(ges, folio));
        Assert.True(await EnDevueltos(dir, folio));
        var (_, propuesta) = await Pedir(ges, "POST", cobros, Propuesta((tarifas[0], 1)));
        Assert.Equal(((string?)null, "devolver: Es un solo plano | reenviar"), await Devuelto(ges, folio));
        Assert.False(await EnDevueltos(dir, folio));
        Assert.Equal("500.00", Texto(propuesta.GetProperty("propuesta"), "monto"));
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", $"{cobros}/decision", new { decision = "autoriza" })).Estado);
        (_, t) = await Pedir(cc, "GET", $"/api/v1/tramites/{folio}");
        Assert.True(Texto(t, "estado") == "por_pagar", t.ToString());
        var (_, porPagar) = await Pedir(cc, "GET", $"/api/v1/tramites/{folio}/pago");
        Assert.Equal("500.00", Texto(porPagar, "monto"));
        Assert.Equal(0L, await Ordenes());
        await Pagar(cc, folio);
        (_, t) = await Pedir(cc, "GET", $"/api/v1/tramites/{folio}");
        Assert.True(Texto(t, "estado") == "pagado", t.ToString()); // #702: falta la visita y el trazo
        Assert.Equal(1L, await Ordenes());
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", $"/api/v1/tramites/{folio}/firmar")).Estado); // el alta se autoriza desde su OT

        var (e3, l) = await Pedir(ges, "GET", "/api/v1/ordenes-trabajo");
        Assert.True(e3 == HttpStatusCode.OK, l.ToString());
        var ot = l.EnumerateArray().First(o => Texto(o, "tramite_folio") == folio);
        Assert.Equal(("abierta", "alta"), (Texto(ot, "estado"), Texto(ot, "tipo")));
        var id = ot.GetProperty("id").GetInt64();
        string Ruta(string s) => $"/api/v1/ordenes-trabajo/{id}{s}";
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(cc, "GET", "/api/v1/ordenes-trabajo")).Estado);
        // MIG-11 (#310): la bandeja sabe que el alta pagada espera el trazo; el ciudadano no ve la orden.
        async Task<JsonElement> OrdenEnBandeja()
        {
            var (eb, b) = await Pedir(ges, "GET", "/api/v1/tramites?tipo=alta");
            Assert.True(eb == HttpStatusCode.OK, b.ToString());
            var o = b.GetProperty("elementos").EnumerateArray().Single(x => Texto(x, "folio") == folio).GetProperty("orden");
            Assert.Equal(id, o.GetProperty("id").GetInt64());
            return o;
        }
        Assert.Equal("abierta", Texto(await OrdenEnBandeja(), "estado"));
        Assert.Equal(JsonValueKind.Null, (await Pedir(cc, "GET", $"/api/v1/tramites/{folio}")).Cuerpo.GetProperty("orden").ValueKind);

        // --- Validación en vivo ---------------------------------------------------------
        async Task<JsonElement> Validar(double[][] v)
        {
            var (ev, r) = await Pedir(ges, "POST", Ruta("/validar"), new { poligonos = new[] { v } });
            Assert.True(ev == HttpStatusCode.OK, r.ToString());
            return r;
        }
        double[][] mar = [[-95.6, 18.6], [-95.59, 18.6], [-95.59, 18.61]];
        Assert.False((await Validar(mar)).GetProperty("dentro_municipio").GetBoolean());
        var libre = await Rect(mx + 30, my + 30, mx + 38, my + 38);
        double[][] mono = [libre[0], libre[2], libre[1], libre[3]];
        Assert.False((await Validar(mono)).GetProperty("valida").GetBoolean());
        var encima = await Rect(mx + 8, my + 8, mx + 10, my + 10);
        var r1 = await Validar(encima);
        Assert.True(r1.GetProperty("traslape").ValueKind == JsonValueKind.String, r1.ToString());
        var r2 = await Validar(libre);
        Assert.True(r2.GetProperty("problema").ValueKind == JsonValueKind.Null, r2.ToString());
        var area = double.Parse(Texto(r2, "area_m2"), CultureInfo.InvariantCulture);
        Assert.True(Math.Abs(area - 64.0) < 1.0, r2.ToString());
        // RF-EDI-03: la manzana cubre el trazo entero. Pegado al lindero vale; 30 cm afuera, ya no (antes pasaba hasta 0.5 m).
        var orilla = await Validar(await Rect(mx + 42, my + 20, mx + 50, my + 28));
        Assert.True(orilla.GetProperty("manzana").ValueKind == JsonValueKind.String, orilla.ToString());
        var fuera = await Validar(await Rect(mx + 42, my + 10, mx + 50.3, my + 18));
        Assert.True(fuera.GetProperty("manzana").ValueKind == JsonValueKind.Null && !fuera.GetProperty("valida").GetBoolean(), fuera.ToString());
        await using (var c = Dueno())
        {
            var x = await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync(
                """
                INSERT INTO cartografia.predio (tipo_predio, superficie_m2, geom, manzana_id)
                VALUES ('urbano', 66, ST_Multi(ST_Transform(ST_MakeEnvelope(@x0, @y0, @x1, @y1, 32615), 4326)), @manzana)
                """,
                new { x0 = mx + 42, y0 = my + 10, x1 = mx + 50.3, y1 = my + 18, manzana }));
            Assert.Equal("P0002", x.SqlState); // el trigger tampoco lo guarda
        }

        // --- Trazo, dueño de la OT, envío -------------------------------------------------
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ges, "POST", Ruta("/enviar"))).Estado); // sin borrador no se envía
        // #1054 (RF-MOV-08): el alta se traza con lo visto en campo: hasta que una visita procede. El detalle de la orden lo dice.
        async Task<string> SinTrazo()
        {
            var (et, r) = await Pedir(ges, "PUT", Ruta("/trazo"), new { poligonos = new[] { libre } });
            Assert.True(et == HttpStatusCode.Conflict, r.ToString());
            Assert.Equal(Texto(r, "detail"), Texto((await Pedir(ges, "GET", Ruta(""))).Cuerpo, "falta_para_trazar"));
            return Texto(r, "detail");
        }
        Assert.StartsWith("Primero programa la visita", await SinTrazo(), StringComparison.Ordinal);
        await Visita(ges, folio, procede: null);
        Assert.StartsWith("Primero registra el resultado de la visita", await SinTrazo(), StringComparison.Ordinal);
        var pendiente = (await Pedir(ges, "GET", $"/api/v1/tramites/{folio}/caso")).Cuerpo.GetProperty("visitas")[0].GetProperty("id").GetInt64();
        await Escenario.Sql("UPDATE tramites.visita SET programada = now() - interval '1 hour' WHERE visita_id = @pendiente", new { pendiente });
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", $"/api/v1/tramites/{folio}/visitas/{pendiente}/resultado", new { procede = false, resultado = "No había nadie" })).Estado);
        Assert.StartsWith("La visita al predio resultó improcedente", await SinTrazo(), StringComparison.Ordinal);
        // #1055: una visita capturada después pero con fecha anterior, aunque procediera, no tapa la improcedente más reciente.
        await Escenario.Sql(
            """
            INSERT INTO tramites.visita (tramite_id, programada, programada_por, procede, resultado, realizada_por, realizada_en)
            SELECT tramite_id, programada - interval '1 day', programada_por, true, 'Visita anterior', programada_por, programada - interval '1 day'
              FROM tramites.visita WHERE visita_id = @pendiente
            """, new { pendiente });
        Assert.StartsWith("La visita al predio resultó improcedente", await SinTrazo(), StringComparison.Ordinal);
        await Visita(ges, folio, procede: true); // otra visita, ahora procedente
        Assert.Equal(JsonValueKind.Null, (await Pedir(ges, "GET", Ruta(""))).Cuerpo.GetProperty("falta_para_trazar").ValueKind);
        (e, p) = await Pedir(ges, "PUT", Ruta("/trazo"), new { poligonos = new[] { encima } });
        Assert.True(e == HttpStatusCode.UnprocessableEntity, p.ToString());
        var (e4, d) = await Pedir(ges, "PUT", Ruta("/trazo"), new { poligonos = new[] { libre } });
        Assert.True(e4 == HttpStatusCode.OK, d.ToString());
        Assert.Equal(("en_trazo", gestor.Valor), (Texto(d, "estado"), d.GetProperty("editor_id").GetInt64()));
        Assert.True(d.GetProperty("validacion").GetProperty("valida").GetBoolean(), d.ToString());
        // Además de Rust: descartar el borrador regresa la OT a «abierta» sin lotes; se vuelve a trazar.
        (e, d) = await Pedir(ges, "DELETE", Ruta("/trazo"));
        Assert.Equal((HttpStatusCode.OK, "abierta", 0), (e, Texto(d, "estado"), d.GetProperty("lotes").GetArrayLength()));
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "PUT", Ruta("/trazo"), new { poligonos = new[] { libre } })).Estado);
        // Dos pestañas: las dos cargaron la misma versión; la primera guarda otro trazo y la segunda ya no lo pisa.
        var version = Texto((await Pedir(ges, "GET", Ruta(""))).Cuerpo, "version_borrador");
        var otroTrazo = await Rect(mx + 42, my + 20, mx + 50, my + 28);
        var (ep, dp) = await Pedir(ges, "PUT", Ruta("/trazo"), new { poligonos = new[] { otroTrazo }, version });
        Assert.True(ep == HttpStatusCode.OK, dp.ToString());
        Assert.NotEqual(version, Texto(dp, "version_borrador"));
        var (vieja, pv) = await Pedir(ges, "PUT", Ruta("/trazo"), new { poligonos = new[] { libre }, version });
        Assert.True(vieja == HttpStatusCode.Conflict, pv.ToString());
        Assert.Contains("otra pestaña", pv.GetProperty("detail").GetString(), StringComparison.Ordinal);
        // Con la versión al día sí guarda.
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "PUT", Ruta("/trazo"), new { poligonos = new[] { libre }, version = Texto(dp, "version_borrador") })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(otroEdi, "PUT", Ruta("/trazo"), new { poligonos = new[] { libre } })).Estado); // la OT ya es de otro editor

        // EVE-4 (RF-MOV-08): la visita ya procedió; ahora falta la captura.
        async Task<string> EnviarSinVisita()
        {
            var (ev, r) = await Pedir(ges, "POST", Ruta("/enviar"));
            Assert.True(ev == HttpStatusCode.Conflict, r.ToString());
            var motivo = r.GetProperty("detail").GetString()!;
            // El detalle de la orden lo dice desde que se abre, igual que el envío.
            Assert.Equal(motivo, Texto((await Pedir(ges, "GET", Ruta(""))).Cuerpo, "falta_para_enviar"));
            return motivo;
        }
        // MIG-12 (#311): sin captura, o con el destino «Indefinido», el plano tampoco va. Lo declarado solo es el punto de partida.
        Assert.StartsWith("Falta capturar el uso", await EnviarSinVisita(), StringComparison.Ordinal);
        var (ec, cap) = await Pedir(ges, "GET", $"/api/v1/tramites/{folio}/captura");
        Assert.True(ec == HttpStatusCode.OK, cap.ToString());
        Assert.Equal((false, true, false, "casa_2", "habitacional"), (cap.GetProperty("capturada").GetBoolean(), cap.GetProperty("editable").GetBoolean(),
            cap.GetProperty("enviable").GetBoolean(), Texto(cap, "declarado"), Texto(cap.GetProperty("datos"), "uso")));
        Assert.Equal(HttpStatusCode.OK, (await CapturaAlta(ges, folio, uso: "indefinido")).Estado);
        Assert.StartsWith("Confirma el destino", await EnviarSinVisita(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await CapturaAlta(ges, folio)).Estado);
        var lista = (await Pedir(ges, "GET", Ruta(""))).Cuerpo;
        Assert.Equal(("en_trazo", JsonValueKind.Null), (Texto(lista, "estado"), lista.GetProperty("falta_para_enviar").ValueKind));
        (e, d) = await Pedir(ges, "POST", Ruta("/enviar"));
        Assert.True((e, Texto(d, "estado")) == (HttpStatusCode.OK, "por_autorizar"), d.ToString());
        Assert.Equal("por_autorizar", Texto(await OrdenEnBandeja(), "estado")); // plano por autorizar
        Assert.Equal("por_autorizar", Texto((await Pedir(cc, "GET", $"/api/v1/tramites/{folio}")).Cuerpo, "estado"));
        Assert.Equal(HttpStatusCode.Conflict, (await CapturaAlta(ges, folio)).Estado); // con el plano en manos del Director ya no se captura

        // --- El Director regresa y luego autoriza (RF-ROL-02) --------------------
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(ges, "POST", Ruta("/autorizar"))).Estado); // el editor no autoriza
        // La base tampoco deja escribir al Administrador como autorizador.
        await using (var c = Dueno())
        {
            var x = await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync(
                "UPDATE tramites.orden_trabajo SET autorizada_por = (SELECT max(usuario_id) FROM seguridad.usuario JOIN seguridad.rol USING (rol_id) WHERE clave = 'ADM') WHERE ot_id = @id", new { id }));
            Assert.Equal("P0020", x.SqlState);
        }
        (e, d) = await Pedir(dir, "POST", Ruta("/regresar"), new { motivo = "Ajusta el frente" });
        Assert.True((e, Texto(d, "estado")) == (HttpStatusCode.OK, "en_trazo"), d.ToString());
        Assert.Equal("Ajusta el frente", Texto(d, "observaciones"));
        Assert.Equal("Ajusta el frente", (await Devuelto(ges, folio)).Devolucion); // MIG-9 (#308)
        Assert.Equal("pagado", Texto((await Pedir(cc, "GET", $"/api/v1/tramites/{folio}")).Cuerpo, "estado"));
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", Ruta("/enviar"))).Estado);
        Assert.Equal(((string?)null, "devolver: Es un solo plano | reenviar | devolver: Ajusta el frente | reenviar"), await Devuelto(ges, folio));
        // #1054: con otra visita programada después del envío, el Director espera su resultado.
        var tardia = await Escalar<long>(
            """
            INSERT INTO tramites.visita (tramite_id, programada, programada_por)
            SELECT tramite_id, now() + interval '1 day', programada_por FROM tramites.visita WHERE visita_id = @pendiente
            RETURNING visita_id
            """, new { pendiente });
        (e, d) = await Pedir(dir, "POST", Ruta("/autorizar"));
        Assert.True(e == HttpStatusCode.Conflict, d.ToString());
        Assert.Equal("La visita al predio aún no tiene resultado", Texto(d, "detail"));
        await Escenario.Sql("DELETE FROM tramites.visita WHERE visita_id = @tardia", new { tardia });
        (e, d) = await Pedir(dir, "POST", Ruta("/autorizar"));
        Assert.True(e == HttpStatusCode.OK, d.ToString());
        Assert.Equal("cerrada", Texto(d, "estado"));
        var clave = Texto(d.GetProperty("predios")[0], "clave");
        ClaveCatastral.Nueva(clave);

        // #1173: el número declarado queda en la ficha del predio (sin el interior).
        Assert.Equal("12", await Escalar<string>("SELECT numero_postal FROM cartografia.predio WHERE uuid_publico = @uuid", new { uuid = predioUuid }));

        // #1168: el predio nace con su predial del año, del bimestre en curso al último, todo por pagar.
        var hoy = DateTime.UtcNow.AddHours(-6);
        var actual = (hoy.Month + 1) / 2;
        await using (var c = Dueno())
        {
            var predial = (await c.QueryAsync<(int Ejercicio, int Periodo, bool Importe)>(
                """
                SELECT h.ejercicio::int, h.periodo::int,
                       h.saldo = h.importe_base AND h.importe_base = greatest(round(coalesce(p.superficie_m2 * vs.valor_m2, 0) * 0.00025, 2), 120)
                  FROM padron.historial_predial h JOIN cartografia.predio p USING (predio_id)
                  LEFT JOIN cartografia.valor_suelo vs ON vs.tramo_id = p.tramo_frente_id AND vs.vigencia @> catalogo.hoy()
                 WHERE p.uuid_publico = @uuid ORDER BY 1, 2
                """,
                new { uuid = predioUuid })).ToList();
            Assert.Equal(Enumerable.Range(actual, 7 - actual).Select(x => (hoy.Year, x, true)), predial);
        }
        await using (var c = Dueno())
        {
            var (estado, duenoOk, ficha) = await c.QuerySingleAsync<(string, bool, bool)>(
                """
                SELECT p.estado::text,
                       EXISTS (SELECT 1 FROM padron.propietario_predio pp WHERE pp.predio_id = p.predio_id AND pp.persona_id = @persona),
                       EXISTS (SELECT 1 FROM tramites.ficha_catastral f WHERE f.predio_id = p.predio_id)
                  FROM cartografia.predio p WHERE p.uuid_publico = @uuid
                """,
                new { uuid = predioUuid, persona = ciu.Valor });
            Assert.Equal(("activo", true, true), (estado, duenoOk, ficha));
            // MIG-12 (#311): el predio nuevo queda con el destino y la construcción que capturó el Gestor.
            var (uso, construcciones) = await c.QuerySingleAsync<(string, int)>(
                """
                SELECT p.uso::text, (SELECT count(*)::int FROM cartografia.construccion x WHERE x.predio_id = p.predio_id AND x.vigente)
                  FROM cartografia.predio p WHERE p.uuid_publico = @uuid
                """,
                new { uuid = predioUuid });
            Assert.Equal(("habitacional", 1), (uso, construcciones));
        }
        var (_, tr) = await Pedir(cc, "GET", $"/api/v1/tramites/{folio}");
        Assert.True(Texto(tr, "estado") == "emitido", tr.ToString());
        Assert.Equal(clave, Texto(tr, "clave"));
    }

    /// <summary>#700: la fusión cierra separaciones de hasta un metro entre vecinos.</summary>
    [Theory]
    [InlineData(0.03)]
    [InlineData(0.15)]
    [InlineData(0.6)]
    [InlineData(1.0)]
    public async Task Rf_Mov_03_LaFusionCierraElHuecoEntreVecinos(double separacion)
    {
        var (cc, _, ciu) = await Con(api, Rol.Ciudadano);
        var (ven, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (manzana, mx, my) = await Manzana();
        var (cx, cy) = (mx + 25, my + 25);
        var (_, a) = await PredioEn(manzana, ciu, cx - 10, cy - 5, cx, cy + 5);
        var (_, b) = await PredioEn(manzana, ciu, cx + separacion, cy - 5, cx + 10, cy + 5);
        var (cId, c) = await PredioEn(manzana, ciu, cx + 11.2, cy - 5, cx + 20, cy + 5); // a 1.2 m de b
        Task<(HttpStatusCode, JsonElement)> Fusionar(params Guid[] predios) =>
            Pedir(cc, "POST", "/api/v1/tramites/movimiento", new { tipo = "fusion", predios });

        var (e, t) = await Fusionar(b, c);
        Assert.True(e == HttpStatusCode.UnprocessableEntity, t.ToString());
        Assert.Contains("no colindan", t.ToString(), StringComparison.Ordinal);
        (e, t) = await Fusionar(a, b);
        Assert.True(e == HttpStatusCode.Created, t.ToString());
        // #641: «Mis predios» dice cuáles ya están en un movimiento, para no ofrecer otro.
        var mios = (await Pedir(cc, "GET", "/api/v1/predios/mios")).Cuerpo.EnumerateArray().ToDictionary(x => x.GetProperty("uuid").GetGuid(), x => x.GetProperty("movimiento_folio").GetString());
        Assert.Equal((Texto(t, "folio"), Texto(t, "folio"), null), (mios[a], mios[b], mios[c]));
        await ExpedienteAprobado(cc, ven, t);
        await Cobrar(cc, ven, dir, Texto(t, "folio"));

        // #702: pagada, sigue en «pagado» hasta que se envía el trazo.
        async Task<string> Estado() => Texto((await Pedir(cc, "GET", $"/api/v1/tramites/{Texto(t, "folio")}")).Cuerpo, "estado");
        Assert.Equal("pagado", await Estado());

        // La unión propuesta es un solo polígono y se puede autorizar tal cual.
        var id = await OtDe(ven, Texto(t, "folio"));
        string Ruta(string s) => $"/api/v1/ordenes-trabajo/{id}{s}";
        var (_, d) = await Pedir(ven, "GET", Ruta(""));
        Assert.True(d.GetProperty("lotes").GetArrayLength() == 1, d.ToString());
        Assert.True(d.GetProperty("validacion").GetProperty("valida").GetBoolean(), d.ToString());
        Assert.Equal(200m, decimal.Parse(Texto(d.GetProperty("validacion"), "referencia_m2"), CultureInfo.InvariantCulture));
        Assert.True(await Escalar<bool>(
            """
            SELECT ST_Covers(lotes[1], ST_Transform(ST_SetSRID(ST_MakePoint(@x, @cy), 32615), 4326))
              FROM tramites.ot_predio WHERE ot_id = @id AND rol = 'resultado'
            """,
            new { id, x = cx + separacion / 2, cy }));
        (e, d) = await Pedir(ven, "PUT", Ruta("/trazo"), new { poligonos = d.GetProperty("lotes") });
        Assert.True(e == HttpStatusCode.OK, d.ToString());
        (e, d) = await Pedir(ven, "POST", Ruta("/enviar"));
        Assert.True(e == HttpStatusCode.OK, d.ToString());
        Assert.Equal("por_autorizar", await Estado());
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", Ruta("/regresar"), new { motivo = "Revisa el frente" })).Estado);
        Assert.Equal("pagado", await Estado());
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ven, "POST", Ruta("/enviar"))).Estado);
        (e, d) = await Pedir(dir, "POST", Ruta("/autorizar"));
        Assert.True(e == HttpStatusCode.OK, d.ToString());
        await using var dueno = Dueno();
        var (partes, huecos, area) = await dueno.QuerySingleAsync<(int, int, double)>(
            """
            SELECT ST_NumGeometries(p.geom), ST_NumInteriorRings(ST_GeometryN(p.geom, 1)), p.superficie_calc_m2::float8
              FROM cartografia.predio p JOIN tramites.ot_predio x USING (predio_id)
             WHERE x.ot_id = @id AND p.estado = 'activo'
            """,
            new { id });
        Assert.Equal((1, 0), (partes, huecos));
        Assert.Equal(area, await Escalar<double>("SELECT superficie_m2::float8 FROM cartografia.predio p JOIN tramites.ot_predio x USING (predio_id) WHERE x.ot_id = @id AND p.estado = 'activo'", new { id })); // #702
        Assert.Equal(200.0, area, 0.5); // los 20 m de frente; el trazo viaja redondeado a 1 cm
        Assert.Equal("activo", await Escalar<string>("SELECT estado::text FROM cartografia.predio WHERE predio_id = @cId", new { cId }));
    }

    [Fact]
    public async Task Rf_Mov_03_LaFusionRespetaLaMuescaDeLaCalle()
    {
        var (_, _, ciu) = await Con(api, Rol.Ciudadano);
        var (manzana, mx, my) = await Manzana();
        var (cx, cy) = (mx + 25, my + 25);
        // La calle entra por el norte hasta la mitad del hueco de 60 cm.
        await Escenario.Sql(
            """
            UPDATE cartografia.manzana
               SET geom = ST_Multi(ST_Difference(geom, ST_Transform(
                   ST_MakeEnvelope(@cx + 0.1, @cy, @cx + 0.5, @cy + 26, 32615), 4326)))
             WHERE manzana_id = @manzana
            """,
            new { manzana, cx, cy });
        var (a, _) = await PredioEn(manzana, ciu, cx - 10, cy - 5, cx, cy + 5);
        var (b, _) = await PredioEn(manzana, ciu, cx + 0.6, cy - 5, cx + 10, cy + 5);
        Assert.True(await Escalar<bool>(
            """
            WITH u AS (SELECT ST_Transform(cartografia.union_predios(ARRAY[@a, @b]), 32615) AS g)
            SELECT ST_NumGeometries(g) = 1
               AND ST_Covers(g, ST_SetSRID(ST_MakePoint(@cx + 0.3, @cy - 2), 32615))
               AND NOT ST_Covers(g, ST_SetSRID(ST_MakePoint(@cx + 0.3, @cy + 2), 32615))
              FROM u
            """,
            new { a, b, cx, cy }));
    }

    /// <summary>RF-MOV-03/04, RF-EDI-05 (movimientos.rs): fusión de dos predios y subdivisión del resultado.</summary>
    [Fact]
    public async Task Rf_Mov_03_04_FusionYSubdivision()
    {
        var (cc, _, ciu) = await Con(api, Rol.Ciudadano);
        var (ven, _, _) = await Con(api, Rol.Gestor);
        var (edi, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        // Centro (UTM) de la manzana: hueco de 24×12 m libre alrededor.
        var (manzana, mx, my) = await Manzana();
        var (cx, cy) = (mx + 25, my + 25);
        var (aId, a) = await PredioEn(manzana, ciu, cx - 10, cy - 5, cx, cy + 5);
        var (bId, b) = await PredioEn(manzana, ciu, cx, cy - 5, cx + 10, cy + 5);
        var (lejosId, lejos) = await Escenario.Predio(ciu);
        await Escenario.AsignarClave(lejosId);

        // --- Fusión: se valida al pedir ------------------------------------------------
        Task<(HttpStatusCode, JsonElement)> PedirMov(string tipo, params Guid[] predios) =>
            Pedir(cc, "POST", "/api/v1/tramites/movimiento", new { tipo, predios });
        var (e, p) = await PedirMov("fusion", a, lejos);
        Assert.True(e == HttpStatusCode.UnprocessableEntity, p.ToString());
        Assert.Contains("no colindan", p.ToString(), StringComparison.Ordinal);
        await Escenario.Sql(
            "INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado) VALUES (@bId, 2026, 1, 300, 0)", new { bId });
        (e, p) = await PedirMov("fusion", a, b);
        Assert.True(e == HttpStatusCode.UnprocessableEntity, p.ToString());
        Assert.Contains("predial pendiente", p.ToString(), StringComparison.Ordinal);
        await Escenario.Sql("UPDATE padron.historial_predial SET pagado = 300 WHERE predio_id = @bId", new { bId });
        var (e2, t) = await PedirMov("fusion", a, b);
        Assert.True(e2 == HttpStatusCode.Created, t.ToString());
        Assert.Equal(HttpStatusCode.Conflict, (await PedirMov("subdivision", a)).Item1); // ya está en una fusión
        var folio = Texto(t, "folio");
        await ExpedienteAprobado(cc, ven, t);
        await Cobrar(cc, ven, dir, folio);

        // La OT llega con la unión propuesta: un lote de 200 m² que valida.
        var id = await OtDe(edi, folio);
        string Ruta(string s) => $"/api/v1/ordenes-trabajo/{id}{s}";
        var (_, d) = await Pedir(edi, "GET", Ruta(""));
        Assert.True(d.GetProperty("lotes").GetArrayLength() == 1, d.ToString());
        Assert.True(d.GetProperty("validacion").GetProperty("valida").GetBoolean(), d.ToString());
        Assert.Equal(new[] { "resultado", "origen" }, d.GetProperty("predios").EnumerateArray().Select(x => Texto(x, "rol")).ToArray());
        var conserva = Texto(d.GetProperty("predios")[0], "clave");
        // EVE-3: el trazo de la fusión es la unión de los dos predios, ni menos ni más.
        async Task<string?> ProblemaFusion(double[][] trazo)
        {
            var (ev, r) = await Pedir(edi, "POST", Ruta("/validar"), new { poligonos = new[] { trazo } });
            Assert.True(ev == HttpStatusCode.OK, r.ToString());
            return r.GetProperty("problema").GetString();
        }
        Assert.Equal("El trazo deja fuera 100 m² de los predios que se fusionan", await ProblemaFusion(await Rect(cx - 10, cy - 5, cx, cy + 5)));
        Assert.Equal("El trazo agrega 10 m² fuera de los predios que se fusionan", await ProblemaFusion(await Rect(cx - 11, cy - 5, cx + 10, cy + 5)));
        Assert.Null(await ProblemaFusion(await Rect(cx - 10, cy - 5, cx + 10, cy + 5)));
        (e, d) = await Pedir(edi, "PUT", Ruta("/trazo"), new { poligonos = d.GetProperty("lotes") });
        Assert.True(e == HttpStatusCode.OK, d.ToString());
        Assert.Equal(HttpStatusCode.OK, (await Pedir(edi, "POST", Ruta("/enviar"))).Estado);
        (e, d) = await Pedir(dir, "POST", Ruta("/autorizar"));
        Assert.True((e, Texto(d, "estado")) == (HttpStatusCode.OK, "cerrada"), d.ToString());

        await using (var c = Dueno())
        {
            var estados = (await c.QueryAsync<(string Clave, string Estado, bool Vigente)>(
                """
                SELECT p.clave_catastral::text, p.estado::text,
                       EXISTS (SELECT 1 FROM padron.propietario_predio pp WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia))
                  FROM cartografia.predio p WHERE p.predio_id IN (@aId, @bId) ORDER BY p.estado
                """,
                new { aId, bId })).ToList();
            Assert.Equal(conserva, estados[0].Clave); // conserva la clave del lote menor
            Assert.Equal(("activo", true), (estados[0].Estado, estados[0].Vigente));
            Assert.Equal(("baja", false), (estados[1].Estado, estados[1].Vigente)); // baja sin borrar; propiedad cerrada
            var (areaFusion, fichas) = await c.QuerySingleAsync<(double, long)>(
                """
                SELECT (SELECT superficie_calc_m2::float8 FROM cartografia.predio WHERE clave_catastral = @conserva),
                       (SELECT count(*) FROM tramites.ficha_catastral f JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio)
                """,
                new { conserva, folio });
            Assert.True(Math.Abs(areaFusion - 200.0) < 0.5, areaFusion.ToString(CultureInfo.InvariantCulture));
            Assert.Equal(2, fichas);
        }

        // #1158: el predio que resulta recibe su predial desde el bimestre en curso; el que ya es baja, nada nuevo.
        var hoy = DateTime.UtcNow.AddHours(-6);
        var actual = (hoy.Month + 1) / 2;
        async Task<List<(int Ejercicio, int Periodo, decimal Importe, decimal Saldo)>> Predial(Guid predio)
        {
            await using var c = Dueno();
            return (await c.QueryAsync<(int, int, decimal, decimal)>(
                """
                SELECT h.ejercicio::int, h.periodo::int, h.importe_base, h.saldo FROM padron.historial_predial h
                  JOIN cartografia.predio p USING (predio_id)
                 WHERE p.uuid_publico = @predio AND (h.ejercicio, h.periodo) <> (2026, 1) ORDER BY 1, 2
                """,
                new { predio })).AsList();
        }
        var madre = await Escalar<Guid>("SELECT uuid_publico FROM cartografia.predio WHERE clave_catastral = @conserva", new { conserva });
        var debe = await Predial(madre);
        Assert.Equal(Enumerable.Range(actual, 7 - actual).Where(x => (hoy.Year, x) != (2026, 1)), debe.Select(x => x.Periodo));
        Assert.All(debe, x => Assert.Equal((hoy.Year, x.Importe), (x.Ejercicio, x.Saldo)));
        Assert.All(debe, x => Assert.True(x.Importe >= 120m));
        Assert.Empty(await Predial(madre == a ? b : a));
        Assert.True(await Escalar<long>("SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'refrescar_adeudos' AND ejecutar_en <= now()") > 0);

        // --- Subdivisión del predio fusionado -----------------------------------------
        // Con ese predial pendiente no se subdivide (RF-MOV-04): ni se pide ni, si aparece después, se autoriza.
        async Task Saldar(Guid predio) => await Escenario.Sql(
            "UPDATE padron.historial_predial SET pagado = importe_base WHERE predio_id = (SELECT predio_id FROM cartografia.predio WHERE uuid_publico = @predio)",
            new { predio });
        (e, p) = await PedirMov("subdivision", madre);
        Assert.True(e == HttpStatusCode.UnprocessableEntity, p.ToString());
        Assert.Contains("predial pendiente", p.ToString(), StringComparison.Ordinal);
        await Saldar(madre);
        (e2, t) = await PedirMov("subdivision", madre);
        Assert.True(e2 == HttpStatusCode.Created, t.ToString());
        folio = Texto(t, "folio");
        Assert.Contains("PLANO_LOTIFICACION", t.GetProperty("requisitos").ToString(), StringComparison.Ordinal);
        await ExpedienteAprobado(cc, ven, t);
        await Cobrar(cc, ven, dir, folio);
        id = await OtDe(edi, folio);
        async Task<string?> Validar(params double[][][] lotes)
        {
            var (ev, r) = await Pedir(edi, "POST", Ruta("/validar"), new { poligonos = lotes });
            Assert.True(ev == HttpStatusCode.OK, r.ToString());
            return r.GetProperty("problema").GetString();
        }
        var izq = await Rect(cx - 10, cy - 5, cx, cy + 5);
        var der = await Rect(cx, cy - 5, cx + 10, cy + 5);
        var media = await Rect(cx, cy - 5, cx + 5, cy + 5);
        var todo = await Rect(cx - 10, cy - 5, cx + 10, cy + 5);
        Assert.Equal("La subdivisión necesita al menos dos lotes", await Validar(todo));
        Assert.Equal("Los lotes se enciman entre sí", await Validar(izq, todo));
        // #1067: la API mide el hueco que los lotes dejan en la madre (la mitad derecha sin la mitad de «media»).
        Assert.StartsWith("Los lotes dejan sin cubrir ", await Validar(izq, media), StringComparison.Ordinal);
        var fuera = await Rect(cx, cy - 5, cx + 12, cy + 5);
        Assert.Equal("Los lotes salen del predio madre", await Validar(izq, fuera));
        // RF-EDI-03: la misma superficie corrida 30 cm ya sale de la madre (antes pasaba hasta 0.5 m).
        var corrida = await Rect(cx + 0.3, cy - 5, cx + 10.3, cy + 5);
        Assert.Equal("Los lotes salen del predio madre", await Validar(izq, corrida));
        Assert.Null(await Validar(izq, der)); // los lotes de la madre no son traslape

        (e, d) = await Pedir(edi, "PUT", Ruta("/trazo"), new { poligonos = new[] { izq, der } });
        Assert.True(e == HttpStatusCode.OK, d.ToString());
        await Pedir(edi, "POST", Ruta("/enviar"));

        // EVE-2: con el lote 999 ocupado en la manzana, el siguiente sería 1000, que no cabe en la clave. Antes se
        // recortaba a «100». Se rechaza toda la subdivisión y la madre sigue activa.
        var loteB = await Escalar<string>("SELECT lote FROM cartografia.predio WHERE predio_id = @bId", new { bId });
        await Escenario.Sql("UPDATE cartografia.predio SET lote = '999' WHERE predio_id = @bId", new { bId });
        (e, d) = await Pedir(dir, "POST", Ruta("/autorizar"));
        Assert.True(e == HttpStatusCode.Conflict, d.ToString());
        Assert.Contains("ya no tiene claves de lote libres para 2 lotes nuevos", d.ToString(), StringComparison.Ordinal);
        Assert.Equal("activo", await Escalar<string>("SELECT estado::text FROM cartografia.predio WHERE uuid_publico = @madre", new { madre }));
        Assert.Equal(0L, await Escalar<long>("SELECT count(*) FROM tramites.ot_predio WHERE ot_id = @id AND rol = 'resultado'", new { id }));
        await Escenario.Sql("UPDATE cartografia.predio SET lote = @loteB WHERE predio_id = @bId", new { bId, loteB });

        // #1158: si la madre vuelve a deber mientras tanto, el Director no puede autorizar.
        await Escenario.Sql(
            "UPDATE padron.historial_predial SET pagado = 0 WHERE predio_id = (SELECT predio_id FROM cartografia.predio WHERE uuid_publico = @madre)", new { madre });
        (e, d) = await Pedir(dir, "POST", Ruta("/autorizar"));
        Assert.True(e == HttpStatusCode.Conflict && d.ToString().Contains("predial pendiente", StringComparison.Ordinal), d.ToString());
        await Saldar(madre);

        // La calle del frente vale $8,000 por m²: un lote de 100 m² paga 100 × 8,000 × 0.025 % = $200 por bimestre.
        await Calle($"Frente {Guid.CreateVersion7():N}", cx - 30, cy - 6, cx + 30, cy - 6);
        await Escenario.Sql(
            """
            INSERT INTO cartografia.valor_suelo (tramo_id, valor_m2, vigencia, autorizado)
            SELECT x.tramo_id, 8000, daterange('2020-01-01', NULL), true
              FROM (SELECT tramo_id FROM cartografia.tramo_calle ORDER BY tramo_id DESC LIMIT 1) x
            """,
            new { });
        (e, d) = await Pedir(dir, "POST", Ruta("/autorizar"));
        Assert.True(e == HttpStatusCode.OK, d.ToString());
        var nuevos = d.GetProperty("predios").EnumerateArray().Where(x => Texto(x, "rol") == "resultado").ToList();
        Assert.True(nuevos.Count == 2, d.ToString());
        foreach (var n in nuevos)
        {
            ClaveCatastral.Nueva(Texto(n, "clave"));
            Assert.Equal("activo", Texto(n, "estado"));
        }
        Assert.NotEqual(Texto(nuevos[0], "clave"), Texto(nuevos[1], "clave"));
        // RF-EDI-05: el lote menor es el primero en espiral horaria desde el noroeste de la manzana.
        Assert.True(await Escalar<bool>(
            """
            SELECT array_agg(p.lote ORDER BY CASE WHEN a >= 315 THEN a - 360 ELSE a END) = array_agg(p.lote ORDER BY p.lote)
              FROM tramites.ot_predio op JOIN cartografia.predio p USING (predio_id)
              JOIN cartografia.manzana z USING (manzana_id),
              LATERAL degrees(ST_Azimuth(ST_Centroid(ST_Transform(z.geom, 32615)), ST_Centroid(ST_Transform(p.geom, 32615)))) a
             WHERE op.ot_id = @id AND op.rol = 'resultado'
            """,
            new { id }), "lotes en espiral horaria");
        await using (var c = Dueno())
        {
            var (madreEstado, duenosNuevos) = await c.QuerySingleAsync<(string, long)>(
                """
                SELECT (SELECT estado::text FROM cartografia.predio WHERE uuid_publico = @madre),
                       (SELECT count(*) FROM padron.propietario_predio pp JOIN tramites.ot_predio op USING (predio_id)
                         WHERE op.ot_id = @id AND op.rol = 'resultado' AND pp.persona_id = @persona AND upper_inf(pp.vigencia))
                """,
                new { madre, id, persona = ciu.Valor });
            Assert.Equal(("baja", 2L), (madreEstado, duenosNuevos));
        }
        // #1158: cada lote nace con su propio predial, calculado con su superficie y el valor de su calle.
        foreach (var n in nuevos)
        {
            var bimestres = await Predial(n.GetProperty("uuid").GetGuid());
            Assert.Equal(Enumerable.Range(actual, 7 - actual).Where(x => (hoy.Year, x) != (2026, 1)), bimestres.Select(x => x.Periodo));
            Assert.All(bimestres, x => Assert.InRange(x.Importe, 199m, 201m));
        }
        // Ninguna sesión puede escribir el historial por su cuenta, ni generarlo fuera de la autorización.
        var tramiteId = await Escalar<long>("SELECT tramite_id FROM tramites.tramite WHERE folio = @folio", new { folio });
        foreach (var sql in new[]
        {
            "SELECT padron.generar_predial(@tramiteId)",
            "INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base) VALUES (@bId, 2020, 1, 1)",
        })
        {
            await using var c = await api.Fuente.OpenConnectionAsync();
            await using var sesion = await c.BeginTransactionAsync();
            await c.ExecuteAsync("SELECT set_config('app.rol', 'DIR', true)", transaction: sesion);
            var rechazo = await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync(sql, new { tramiteId, bId }, sesion));
            Assert.Equal("P0020", rechazo.SqlState);
        }
        var (_, tr) = await Pedir(cc, "GET", $"/api/v1/tramites/{folio}");
        Assert.True(Texto(tr, "estado") == "emitido", tr.ToString());
    }

    /// <summary>#633/#637: varias solicitudes iguales a la vez (doble clic) crean un solo trámite; las demás, 409.</summary>
    [Fact]
    public async Task SolicitudesSimultaneasCreanUnSoloTramite()
    {
        var (cc, _, ciu) = await Con(api, Rol.Ciudadano);
        var (compradorHttp, _, _) = await Con(api, Rol.Ciudadano);
        async Task<HttpStatusCode[]> AlMismoTiempo(int n, Func<Task<(HttpStatusCode Estado, JsonElement Cuerpo)>> pedir) =>
            [.. (await Task.WhenAll(Enumerable.Range(0, n).Select(_ => pedir()))).Select(r => r.Estado)];
        void UnoYElRestoConflicto(HttpStatusCode[] estados)
        {
            Assert.Equal(1, estados.Count(e => e == HttpStatusCode.Created));
            Assert.All(estados.Where(e => e != HttpStatusCode.Created), e => Assert.Equal(HttpStatusCode.Conflict, e));
        }

        var (cedulaId, cedula) = await Escenario.Predio(ciu);
        await Escenario.AsignarClave(cedulaId);
        UnoYElRestoConflicto(await AlMismoTiempo(6, () => Pedir(cc, "POST", "/api/v1/tramites", new { tipo = "cedula", predio = cedula })));

        var (bajaId, baja) = await Escenario.Predio(ciu);
        await Escenario.AsignarClave(bajaId);
        UnoYElRestoConflicto(await AlMismoTiempo(5, () =>
            Pedir(cc, "POST", "/api/v1/tramites/movimiento", new { tipo = "baja", predios = new[] { baja }, causa = "duplicado" })));

        var (vendidoId, _) = await Escenario.Predio(ciu);
        await Escenario.AsignarClave(vendidoId);
        var clave = await Escalar<string>("SELECT clave_catastral::text FROM cartografia.predio WHERE predio_id = @vendidoId", new { vendidoId });
        UnoYElRestoConflicto(await AlMismoTiempo(4, () => Pedir(compradorHttp, "POST", "/api/v1/tramites/cambio-propietario", new { clave })));

        // #1130: el alta crea su propio predio; se compara con las altas abiertas de la misma cuenta.
        var colonia = await Colonia();
        Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Alta(HttpClient http, string domicilio) =>
            Pedir(http, "POST", "/api/v1/tramites/alta", new { tipo_predio = "urbano", superficie_m2 = "123", colonia_id = colonia, domicilio });
        UnoYElRestoConflicto(await AlMismoTiempo(5, () => Alta(cc, "Calle Prueba 12")));
        var repetida = await Alta(cc, " calle prueba 12 ");
        Assert.Equal(HttpStatusCode.Conflict, repetida.Estado);
        var folio = await Escalar<string>("SELECT t.folio FROM tramites.tramite t JOIN seguridad.usuario u ON u.usuario_id = t.solicitante_id WHERE t.tipo = 'alta' AND u.persona_id = @p", new { p = ciu.Valor });
        Assert.Contains(folio, Texto(repetida.Cuerpo, "detail"), StringComparison.Ordinal);
        // Otro domicilio u otra persona no chocan; cancelada, se puede volver a pedir.
        Assert.Equal(HttpStatusCode.Created, (await Alta(cc, "Calle Prueba 14")).Estado);
        Assert.Equal(HttpStatusCode.Created, (await Alta(compradorHttp, "Calle Prueba 12")).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(cc, "POST", $"/api/v1/tramites/{folio}/cancelar")).Estado);
        Assert.Equal(HttpStatusCode.Created, (await Alta(cc, "Calle Prueba 12")).Estado);
    }

    /// <summary>
    /// #913 (RF-CTA-16): sin la identidad validada, el ciudadano y la persona moral no inician ningún trámite: cédula,
    /// constancia, alta, movimiento, cambio de propietario ni pago de predial. Todos responden 403 con el motivo (no un
    /// 404 por el predio que la RLS oculta) y no queda nada. Validada, la misma cédula procede.
    /// </summary>
    [Theory]
    [InlineData(Rol.Ciudadano)]
    [InlineData(Rol.Moral)]
    public async Task Rf_Cta_16_SinIdentidadNoSeIniciaNingunTramite(Rol rol)
    {
        var (cc, usuario, persona) = await Con(api, rol);
        var (predioId, predio) = await Escenario.Predio(persona);
        await Escenario.AsignarClave(predioId);
        var clave = await Escalar<string>("SELECT clave_catastral::text FROM cartografia.predio WHERE predio_id = @predioId", new { predioId });
        await Escenario.Sql("UPDATE seguridad.usuario SET identidad_probada = false WHERE usuario_id = @u", new { u = usuario.Valor });
        async Task<long> Tramites() => await Escalar<long>("SELECT count(*) FROM tramites.tramite WHERE solicitante_id = @u", new { u = usuario.Valor });

        foreach (var (ruta, cuerpo) in new (string, object)[]
        {
            ("/api/v1/tramites", new { tipo = "cedula", predio }),
            ("/api/v1/tramites", new { tipo = "no_adeudo", predio }),
            ("/api/v1/tramites/alta", new { tipo_predio = "urbano", superficie_m2 = "123", colonia_id = await Colonia(), domicilio = "Calle Prueba 12" }),
            ("/api/v1/tramites/movimiento", new { tipo = "baja", predios = new[] { predio }, causa = "duplicado" }),
            ("/api/v1/tramites/cambio-propietario", new { clave }),
            ($"/api/v1/predios/{predio}/predial/pago", new { cuantos = 1 }),
        })
        {
            var (e, p) = await Pedir(cc, "POST", ruta, cuerpo);
            Assert.True(e == HttpStatusCode.Forbidden && p.GetProperty("detail").GetString() == IdentidadPrimero.Motivo, $"{ruta}: {e} {p}");
        }
        Assert.Equal(0L, await Tramites());

        await Escenario.Sql("UPDATE seguridad.usuario SET identidad_probada = true WHERE usuario_id = @u", new { u = usuario.Valor });
        Assert.Equal(HttpStatusCode.Created, (await Pedir(cc, "POST", "/api/v1/tramites", new { tipo = "cedula", predio })).Estado);
    }

    /// <summary>
    /// #871: un predio no tiene a la vez un movimiento (baja, fusión o subdivisión) y una cédula o constancia en curso.
    /// Con uno abierto, el otro responde 409; cancelado el primero, el otro procede.
    /// </summary>
    [Theory]
    [InlineData("baja", "cedula")]
    [InlineData("baja", "no_adeudo")]
    [InlineData("subdivision", "cedula")]
    [InlineData("subdivision", "no_adeudo")]
    public async Task Rf_Mov_871_MovimientoYDocumentoNoConvivenEnUnPredio(string movimiento, string documento)
    {
        var (cc, _, ciu) = await Con(api, Rol.Ciudadano);
        Task<(HttpStatusCode, JsonElement)> PedirMovimiento(Guid predio) =>
            Pedir(cc, "POST", "/api/v1/tramites/movimiento", new { tipo = movimiento, predios = new[] { predio }, causa = movimiento == "baja" ? "duplicado" : null });
        Task<(HttpStatusCode, JsonElement)> PedirDocumento(Guid predio) => Pedir(cc, "POST", "/api/v1/tramites", new { tipo = documento, predio });

        // Movimiento abierto → no hay cédula ni constancia; cancelado, sí.
        var (aId, a) = await Escenario.Predio(ciu);
        await Escenario.AsignarClave(aId);
        var (e1, m) = await PedirMovimiento(a);
        Assert.True(e1 == HttpStatusCode.Created, m.ToString());
        // #1072: «Mis predios» dice qué movimiento lo frena, para avisarlo antes de que el ciudadano pida el documento.
        var mio = (await Pedir(cc, "GET", "/api/v1/predios/mios")).Cuerpo.EnumerateArray().Single(x => x.GetProperty("uuid").GetGuid() == a);
        Assert.Equal((Texto(m, "folio"), movimiento), (Texto(mio, "movimiento_folio"), Texto(mio, "movimiento_tipo")));
        var (e2, p2) = await PedirDocumento(a);
        Assert.True(e2 == HttpStatusCode.Conflict, p2.ToString());
        Assert.Contains(Texto(m, "folio"), p2.ToString(), StringComparison.Ordinal);
        var (e3, c3) = await Pedir(cc, "POST", $"/api/v1/tramites/{Texto(m, "folio")}/cancelar");
        Assert.True(e3 == HttpStatusCode.OK, c3.ToString());
        var (e4, p4) = await PedirDocumento(a);
        Assert.True(e4 == HttpStatusCode.Created, p4.ToString());

        // Cédula o constancia abierta → no hay movimiento.
        var (bId, b) = await Escenario.Predio(ciu);
        await Escenario.AsignarClave(bId);
        var (e5, d) = await PedirDocumento(b);
        Assert.True(e5 == HttpStatusCode.Created, d.ToString());
        var (e6, p6) = await PedirMovimiento(b);
        Assert.True(e6 == HttpStatusCode.Conflict, p6.ToString());
        Assert.Contains(Texto(d, "folio"), p6.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// #1135: un predio que aún no está a nombre de nadie no admite trámites. «Mis predios» dice por qué y la API
    /// responde 409 con el motivo (no un 404), sin crear nada.
    /// </summary>
    [Theory]
    [InlineData(Rol.Ciudadano)]
    [InlineData(Rol.Moral)]
    public async Task Rf_Vin_03_PredioSinAdjudicarNoAdmiteTramites(Rol rol)
    {
        var (cc, usuario, persona) = await Con(api, rol);
        var (creada, alta) = await Pedir(cc, "POST", "/api/v1/tramites/alta", new { tipo_predio = "urbano", superficie_m2 = "123", colonia_id = await Colonia(), domicilio = "Calle Prueba 12" });
        Assert.True(creada == HttpStatusCode.Created, alta.ToString());
        var enAlta = (await Pedir(cc, "GET", "/api/v1/predios/mios")).Cuerpo.EnumerateArray().Single();
        Assert.Equal(("alta", Texto(alta, "folio"), "alta"), (Texto(enAlta, "impedimento"), Texto(enAlta, "movimiento_folio"), Texto(enAlta, "movimiento_tipo")));

        // Vinculado, pero su dueño dejó de serlo y nadie lo reemplazó.
        var (sinDuenoId, sinDueno) = await Escenario.Predio(persona);
        await Escenario.AsignarClave(sinDuenoId);
        await Escenario.Sql(
            """
            INSERT INTO padron.predio_vinculado (persona_id, predio_id, propietario_id, medio) VALUES (@p, @id, @p, 'gestor');
            UPDATE padron.propietario_predio SET vigencia = daterange(lower(vigencia), lower(vigencia)) WHERE predio_id = @id;
            """,
            new { p = persona.Valor, id = sinDuenoId });
        var huerfano = (await Pedir(cc, "GET", "/api/v1/predios/mios")).Cuerpo.EnumerateArray().Single(x => x.GetProperty("uuid").GetGuid() == sinDueno);
        Assert.Equal("sin_dueno", Texto(huerfano, "impedimento"));

        foreach (var (predio, motivo) in new[] { (enAlta.GetProperty("uuid").GetGuid(), "cuando se autorice su alta"), (sinDueno, "no tiene dueño en el padrón") })
        {
            foreach (var (ruta, cuerpo) in new (string, object)[]
            {
                ("/api/v1/tramites", new { tipo = "cedula", predio }),
                ("/api/v1/tramites", new { tipo = "no_adeudo", predio }),
                ("/api/v1/tramites/movimiento", new { tipo = "baja", predios = new[] { predio }, causa = "duplicado" }),
                ("/api/v1/tramites/movimiento", new { tipo = "subdivision", predios = new[] { predio } }),
                ($"/api/v1/predios/{predio}/predial/pago", new { cuantos = 1 }),
            })
            {
                var (e, p) = await Pedir(cc, "POST", ruta, cuerpo);
                Assert.True(e == HttpStatusCode.Conflict && Texto(p, "detail").Contains(motivo, StringComparison.Ordinal), $"{ruta}: {e} {p}");
            }
        }
        Assert.Equal(1L, await Escalar<long>("SELECT count(*) FROM tramites.tramite WHERE solicitante_id = @u", new { u = usuario.Valor }));

        // Quien no ve el predio sigue sin saber que existe.
        var (otro, _, _) = await Con(api, Rol.Ciudadano);
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir(otro, "POST", "/api/v1/tramites", new { tipo = "cedula", predio = sinDueno })).Estado);
    }

    /// <summary>#1135: el cambio de propietario en curso que pidió otra persona frena los movimientos del dueño, que lo sabe de entrada y sin el folio.</summary>
    [Fact]
    public async Task Rf_Vin_03_CambioDePropietarioAjenoFrenaMovimientosSinMostrarElFolio()
    {
        var (cc, _, dueno) = await Con(api, Rol.Ciudadano);
        var (_, comprador, compradorPersona) = await Con(api, Rol.Ciudadano);
        var (id, predio) = await Escenario.Predio(dueno);
        await Escenario.AsignarClave(id);
        async Task<JsonElement> Mio() => (await Pedir(cc, "GET", "/api/v1/predios/mios")).Cuerpo.EnumerateArray().Single();
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), ((await Mio()).GetProperty("movimiento_tipo").ValueKind, (await Mio()).GetProperty("impedimento").ValueKind));

        await Escenario.Sql(
            """
            WITH t AS (INSERT INTO tramites.tramite (folio, tipo, estado, solicitante_id, titular_id, fecha_limite)
                       VALUES (@folio, 'cambio_propietario', 'por_autorizar', @u, @p, catalogo.hoy() + 15) RETURNING tramite_id)
            INSERT INTO tramites.tramite_predio (tramite_id, predio_id) SELECT tramite_id, @id FROM t
            """,
            new { folio = $"CAT-2026-{Random.Shared.Next(700_000, 999_999)}", u = comprador.Valor, p = compradorPersona.Valor, id });
        var mio = await Mio();
        Assert.Equal("cambio_propietario", Texto(mio, "movimiento_tipo"));
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (mio.GetProperty("movimiento_folio").ValueKind, mio.GetProperty("impedimento").ValueKind));
        var (e, p) = await Pedir(cc, "POST", "/api/v1/tramites/movimiento", new { tipo = "baja", predios = new[] { predio }, causa = "duplicado" });
        Assert.True(e == HttpStatusCode.UnprocessableEntity, p.ToString());
        // Sigue siendo el dueño: sus documentos no se frenan.
        Assert.Equal(HttpStatusCode.Created, (await Pedir(cc, "POST", "/api/v1/tramites", new { tipo = "cedula", predio })).Estado);
    }

    /// <summary>RF-MOV-05 (movimientos.rs): baja sin adeudo y sin trazo; quien abrió la OT no la autoriza.</summary>
    [Fact]
    public async Task Rf_Mov_05_BajaSinAdeudoYSinTrazo()
    {
        var (cc, _, ciu) = await Con(api, Rol.Ciudadano);
        var (ven, venU, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (predioId, uuid) = await Escenario.Predio(ciu);
        await Escenario.AsignarClave(predioId);
        Task<(HttpStatusCode, JsonElement)> PedirBaja() => Pedir(cc, "POST", "/api/v1/tramites/movimiento", new { tipo = "baja", predios = new[] { uuid }, causa = "duplicado" });

        await Escenario.Sql(
            "INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado) VALUES (@predioId, 2026, 1, 300, 0)", new { predioId });
        var (e, p) = await PedirBaja();
        Assert.True(e == HttpStatusCode.UnprocessableEntity, p.ToString());
        Assert.Contains("predial pendiente", p.ToString(), StringComparison.Ordinal);
        await Escenario.Sql("UPDATE padron.historial_predial SET pagado = 300 WHERE predio_id = @predioId", new { predioId });
        var (e2, t) = await PedirBaja();
        Assert.True(e2 == HttpStatusCode.Created, t.ToString());
        var folio = Texto(t, "folio");
        await ExpedienteAprobado(cc, ven, t);

        // Sin trazo: la OT nace por autorizar y ventanilla (quien la abrió) no la autoriza.
        long otId;
        await using (var c = Dueno())
        {
            var (id, estado, abiertaPor) = await c.QuerySingleAsync<(long, string, long)>(
                """
                SELECT o.ot_id, o.estado::text, o.abierta_por FROM tramites.orden_trabajo o
                  JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio
                """,
                new { folio });
            Assert.Equal(("por_autorizar", venU.Valor), (estado, abiertaPor));
            otId = id;
        }
        var (e3, d) = await Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{otId}/autorizar");
        Assert.True(e3 == HttpStatusCode.OK, d.ToString());
        Assert.Equal("cerrada", Texto(d, "estado"));

        // Nada se borra: el predio queda en baja, la propiedad cerrada y la ficha con su causa.
        await using (var c = Dueno())
        {
            var r = await c.QuerySingleAsync<(string, long, long)>(
                """
                SELECT p.estado::text,
                       (SELECT count(*) FROM padron.propietario_predio pp WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia)),
                       (SELECT count(*) FROM tramites.ficha_catastral f WHERE f.predio_id = p.predio_id AND f.causa LIKE 'Baja de predio%')
                  FROM cartografia.predio p WHERE p.predio_id = @predioId
                """,
                new { predioId });
            Assert.Equal(("baja", 0L, 1L), r);
        }
        var (_, tr) = await Pedir(cc, "GET", $"/api/v1/tramites/{folio}");
        Assert.True(Texto(tr, "estado") == "emitido", tr.ToString());
    }

    /// <summary>EVE-15 (#472, ADR-0011): el Administrador ve la lista y el detalle de las órdenes, pero no las traza ni las autoriza.</summary>
    [Fact]
    public async Task Eve_15_ElAdministradorVeLasOrdenesSinTocarlas()
    {
        var (cc, _, ciu) = await Con(api, Rol.Ciudadano);
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (adm, _, _) = await Con(api, Rol.Administrador);
        var (predioId, uuid) = await Escenario.Predio(ciu);
        await Escenario.AsignarClave(predioId);
        var (e, t) = await Pedir(cc, "POST", "/api/v1/tramites/movimiento", new { tipo = "baja", predios = new[] { uuid }, causa = "duplicado" });
        Assert.True(e == HttpStatusCode.Created, t.ToString());
        var folio = Texto(t, "folio");
        await ExpedienteAprobado(cc, ges, t);

        var (e2, l) = await Pedir(adm, "GET", "/api/v1/ordenes-trabajo");
        Assert.True(e2 == HttpStatusCode.OK, l.ToString());
        var ot = l.EnumerateArray().First(o => Texto(o, "tramite_folio") == folio);
        var id = ot.GetProperty("id").GetInt64();
        string Ruta(string s) => $"/api/v1/ordenes-trabajo/{id}{s}";
        var (e3, d) = await Pedir(adm, "GET", Ruta(""));
        Assert.True(e3 == HttpStatusCode.OK, d.ToString());
        Assert.Equal(("por_autorizar", folio), (Texto(d, "estado"), Texto(d, "tramite_folio")));

        // Solo lectura: ni traza, ni descarta, ni autoriza, ni regresa.
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(adm, "PUT", Ruta("/trazo"), new { poligonos = Array.Empty<object>() })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(adm, "DELETE", Ruta("/trazo"))).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(adm, "POST", Ruta("/autorizar"))).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(adm, "POST", Ruta("/regresar"), new { motivo = "no debería poder" })).Estado);
        var (e4, d2) = await Pedir(dir, "POST", Ruta("/autorizar"));
        Assert.True(e4 == HttpStatusCode.OK, d2.ToString()); // la orden sigue intacta para el Director
    }

    // --- MIG-9 (#308): cada devolución del Director queda en el historial del caso ------------------------------------

    /// <summary>El motivo pendiente del caso y sus devoluciones y reenvíos, en orden.</summary>
    private static async Task<(string? Devolucion, string Movimientos)> Devuelto(HttpClient personal, string folio)
    {
        var (_, caso) = await Pedir(personal, "GET", $"/api/v1/tramites/{folio}/caso");
        var devolucion = caso.GetProperty("devolucion").ValueKind == JsonValueKind.Null ? null : Texto(caso, "devolucion");
        return (devolucion, string.Join(" | ", caso.GetProperty("movimientos").EnumerateArray()
            .Where(m => Texto(m, "tipo") is "devolver" or "reenviar")
            .Select(m => Texto(m, "tipo") == "devolver" ? $"devolver: {Texto(m, "motivo")}" : "reenviar")));
    }

    private static async Task<bool> EnDevueltos(HttpClient personal, string folio)
    {
        var (e, pagina) = await Pedir(personal, "GET", "/api/v1/tramites?caso=devueltos&por_pagina=100");
        Assert.Equal(HttpStatusCode.OK, e);
        return pagina.GetProperty("elementos").EnumerateArray().Any(x => Texto(x, "folio") == folio);
    }

    // --- RF-CAS-04 (#236, MIG-3): el Director devuelve al Gestor la baja o el cambio de propietario -----------------

    private static Task<long> OrdenesDe(string folio) => Escalar<long>(
        "SELECT count(*) FROM tramites.orden_trabajo o JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio", new { folio });

    private static Task<string> EstadoOt(long ot) =>
        Escalar<string>("SELECT estado::text FROM tramites.orden_trabajo WHERE ot_id = @ot", new { ot });

    private static long DocumentoDe(JsonElement t, string clave) =>
        t.GetProperty("requisitos").EnumerateArray().First(r => Texto(r, "clave") == clave).GetProperty("documento").GetProperty("id").GetInt64();

    /// <summary>
    /// El Gestor pide al solicitante que corrija <paramref name="clave"/> (ya aprobado), el solicitante lo vuelve a subir
    /// y el Gestor lo aprueba: el trámite se queda con el Gestor y no se abre otra orden.
    /// </summary>
    private static async Task CorregirDocumento(HttpClient solicitante, HttpClient gestor, string folio, string clave, long ot)
    {
        var (e, c) = await Pedir(gestor, "POST", $"/api/v1/tramites/{folio}/documentos-solicitados", new { clave, motivo = "La copia no se lee; súbela otra vez" });
        Assert.True(e == HttpStatusCode.OK, c.ToString());
        var (_, t) = await Pedir(solicitante, "GET", $"/api/v1/tramites/{folio}");
        Assert.True(Texto(t, "estado") == "observaciones", t.ToString());
        var doc = t.GetProperty("requisitos").EnumerateArray().First(r => Texto(r, "clave") == clave).GetProperty("documento");
        Assert.Equal("rechazado", Texto(doc, "estado"));
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(gestor, "POST", $"/api/v1/tramites/{folio}/caso/reenviar")).Estado); // espera al solicitante

        await Subir(solicitante, folio, clave);
        t = await Escenario.EnviarARevision(solicitante, folio);
        (e, t) = await Pedir(gestor, "POST", $"/api/v1/tramites/{folio}/documentos/{DocumentoDe(t, clave)}/revision", new { aprobar = true });
        Assert.True(e == HttpStatusCode.OK, t.ToString());
        Assert.True(Texto(t, "estado") == "en_revision", $"espera el reenvío del Gestor: {t}");
        Assert.Equal(1L, await OrdenesDe(folio));
        Assert.Equal("devuelta", await EstadoOt(ot));
    }

    [Fact]
    public async Task Rf_Cas_04_LaBajaDevueltaSeCorrigeYSeReenvia()
    {
        var (cc, _, ciu) = await Con(api, Rol.Ciudadano);
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (predioId, uuid) = await Escenario.Predio(ciu);
        await Escenario.AsignarClave(predioId);
        var (e, t) = await Pedir(cc, "POST", "/api/v1/tramites/movimiento", new { tipo = "baja", predios = new[] { uuid }, causa = "duplicado" });
        Assert.True(e == HttpStatusCode.Created, t.ToString());
        var folio = Texto(t, "folio");
        t = await ExpedienteAprobado(cc, ges, t);
        var clave = t.GetProperty("requisitos").EnumerateArray().First(r => r.GetProperty("documento").ValueKind == JsonValueKind.Object).GetProperty("clave").GetString()!;
        var ot = await Escalar<long>(
            "SELECT o.ot_id FROM tramites.orden_trabajo o JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio", new { folio });
        string Ruta(string s) => $"/api/v1/ordenes-trabajo/{ot}{s}";
        const string motivo = "La identificación no coincide con el propietario";

        // Sin trazo no se regresa al editor; solo el Director devuelve, y con motivo.
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", Ruta("/regresar"), new { motivo })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(ges, "POST", Ruta("/devolver"), new { motivo })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(dir, "POST", Ruta("/devolver"), new { motivo = " " })).Estado);
        var (e2, p) = await Pedir(dir, "POST", Ruta("/devolver"), new { motivo });
        Assert.True(e2 == HttpStatusCode.NoContent, p.ToString());
        Assert.Equal("devuelta", await EstadoOt(ot));

        // Vuelve con el Gestor y el motivo se ve en su bandeja y en el caso.
        var (_, d) = await Pedir(ges, "GET", $"/api/v1/tramites/{folio}");
        Assert.True(Texto(d, "estado") == "en_revision", d.ToString());
        var (_, caso) = await Pedir(ges, "GET", $"/api/v1/tramites/{folio}/caso");
        Assert.Equal(motivo, Texto(caso, "devolucion"));
        var (_, bandeja) = await Pedir(ges, "GET", "/api/v1/tramites?caso=mios");
        var renglon = bandeja.GetProperty("elementos").EnumerateArray().Single(x => Texto(x, "folio") == folio);
        Assert.Equal(motivo, Texto(renglon, "devolucion"));
        Assert.True(renglon.GetProperty("mio").GetBoolean()); // MIG-11 (#310)
        Assert.Equal("devuelta", Texto(renglon.GetProperty("orden"), "estado"));
        var (_, suyo) = await Pedir(cc, "GET", $"/api/v1/tramites/{folio}/caso");
        Assert.Equal(JsonValueKind.Null, suyo.GetProperty("devolucion").ValueKind); // el solicitante no ve el motivo interno
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ges, "POST", $"/api/v1/tramites/{folio}/rechazar", new { motivo = "No procede" })).Estado);

        await CorregirDocumento(cc, ges, folio, clave, ot);
        var (e3, c) = await Pedir(ges, "POST", $"/api/v1/tramites/{folio}/caso/reenviar");
        Assert.True(e3 == HttpStatusCode.OK, c.ToString());
        Assert.Equal(JsonValueKind.Null, c.GetProperty("devolucion").ValueKind);
        Assert.Equal(((string?)null, $"devolver: {motivo} | reenviar"), await Devuelto(ges, folio)); // MIG-9 (#308)
        Assert.Equal("por_autorizar", await EstadoOt(ot));
        (_, d) = await Pedir(ges, "GET", $"/api/v1/tramites/{folio}");
        Assert.True(Texto(d, "estado") == "por_autorizar", d.ToString());
        Assert.Equal(1L, await OrdenesDe(folio));

        (e, d) = await Pedir(dir, "POST", Ruta("/autorizar"));
        Assert.True((e, Texto(d, "estado")) == (HttpStatusCode.OK, "cerrada"), d.ToString());
    }

    [Fact]
    public async Task Rf_Cas_04_ElCambioDePropietarioDevueltoNoSeCobraOtraVez()
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var k = await CasoCambio(ges);
        string Ruta(string s) => $"/api/v1/ordenes-trabajo/{k.Ot}{s}";
        var cobros = await Escalar<long>(
            "SELECT count(*) FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio", new { k.Folio });

        var (e, p) = await Pedir(dir, "POST", Ruta("/devolver"), new { motivo = "La escritura no trae el sello del registro" });
        Assert.True(e == HttpStatusCode.NoContent, p.ToString());
        var (_, d) = await Pedir(ges, "GET", $"/api/v1/tramites/{k.Folio}");
        Assert.True(Texto(d, "estado") == "pagado", d.ToString());
        // El plazo de oposición sigue corriendo: el dueño todavía ve el cambio y se puede oponer.
        var (_, l) = await Pedir(k.VendedorHttp, "GET", "/api/v1/predios/mios/oposiciones");
        Assert.Contains(l.EnumerateArray(), x => Texto(x, "folio") == k.Folio);

        await CorregirDocumento(k.CompradorHttp, ges, k.Folio, "ESCRITURA", k.Ot);
        var (e2, c) = await Pedir(ges, "POST", $"/api/v1/tramites/{k.Folio}/caso/reenviar");
        Assert.True(e2 == HttpStatusCode.OK, c.ToString());
        (_, d) = await Pedir(ges, "GET", $"/api/v1/tramites/{k.Folio}");
        Assert.True(Texto(d, "estado") == "por_autorizar", d.ToString());
        Assert.Equal(cobros, await Escalar<long>(
            "SELECT count(*) FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio", new { k.Folio }));
        Assert.Equal(1L, await OrdenesDe(k.Folio));

        // Con una oposición sin resolver no se devuelve.
        (e, p) = await Oponer(k.VendedorHttp, k.Folio, "Nunca vendí este predio a nadie");
        Assert.True(e == HttpStatusCode.NoContent, p.ToString());
        (e, p) = await Pedir(dir, "POST", Ruta("/devolver"), new { motivo = "Otra vez la escritura" });
        Assert.True(e == HttpStatusCode.Conflict, p.ToString());
        Assert.Contains("controversia", p.ToString(), StringComparison.Ordinal);
    }

    private sealed class RelojFijo(DateTimeOffset ahora) : IReloj
    {
        public DateTimeOffset Ahora() => ahora;
    }

    [Fact]
    public async Task Rf_Cas_04_SiElTramiteDevueltoVenceLaOrdenSeCancela()
    {
        var (cc, _, ciu) = await Con(api, Rol.Ciudadano);
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (predioId, uuid) = await Escenario.Predio(ciu);
        await Escenario.AsignarClave(predioId);
        var (e, t) = await Pedir(cc, "POST", "/api/v1/tramites/movimiento", new { tipo = "baja", predios = new[] { uuid }, causa = "duplicado" });
        Assert.True(e == HttpStatusCode.Created, t.ToString());
        var folio = Texto(t, "folio");
        await ExpedienteAprobado(cc, ges, t);
        var ot = await Escalar<long>(
            "SELECT o.ot_id FROM tramites.orden_trabajo o JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio", new { folio });
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{ot}/devolver", new { motivo = "La identificación no coincide" })).Estado);
        var (e2, c) = await Pedir(ges, "POST", $"/api/v1/tramites/{folio}/documentos-solicitados", new { clave = "ESCRITURA", motivo = "La copia no se lee; súbela otra vez" });
        Assert.True(e2 == HttpStatusCode.OK, c.ToString());

        // El solicitante no responde: a los 60 días naturales ya pasaron los 15 hábiles.
        var tramite = new TramiteId(await Escalar<long>("SELECT tramite_id FROM tramites.tramite WHERE folio = @folio", new { folio }));
        var pg = api.Services.GetRequiredService<PgSistema>();
        await new ManejadorVencerObservaciones(pg, new RelojFijo(DateTimeOffset.UtcNow.AddDays(60))).Ejecutar(new VencerObservaciones(tramite), CancellationToken.None);
        var (_, d) = await Pedir(ges, "GET", $"/api/v1/tramites/{folio}");
        Assert.True(Texto(d, "estado") == "vencido", d.ToString());
        Assert.Equal("cancelada", await EstadoOt(ot));
        Assert.Contains("Venció el plazo", await Escalar<string>("SELECT observaciones FROM tramites.orden_trabajo WHERE ot_id = @ot", new { ot }), StringComparison.Ordinal);
        Assert.Equal(1L, await OrdenesDe(folio));
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ges, "POST", $"/api/v1/tramites/{folio}/caso/reenviar")).Estado);
        // El predio no se dio de baja.
        Assert.Equal("activo", await Escalar<string>("SELECT estado::text FROM cartografia.predio WHERE predio_id = @predioId", new { predioId }));
    }

    private sealed record Caso(long Predio, string Folio, long Ot, PersonaId Vendedor, HttpClient VendedorHttp, PersonaId Comprador, HttpClient CompradorHttp);

    /// <summary>Predio con clave del vendedor; el comprador pide el cambio y ventanilla aprueba (cambio_propietario.rs::caso).</summary>
    /// <param name="antesDePagar">Se llama con el predio y su dueño justo antes de que se abra el plazo de oposición.</param>
    /// <param name="exento">El predio no paga: el plazo se abre al aprobar el expediente.</param>
    private async Task<Caso> CasoCambio(HttpClient ven, Func<long, PersonaId, Task>? antesDePagar = null, bool exento = false)
    {
        var (vc, _, v) = await Con(api, Rol.Ciudadano);
        var (cc, _, c) = await Con(api, Rol.Ciudadano);
        var (predio, _) = await Escenario.Predio(v);
        await Escenario.AsignarClave(predio);
        var clave = await Escalar<string>("SELECT clave_catastral::text FROM cartografia.predio WHERE predio_id = @predio", new { predio });
        Task<(HttpStatusCode, JsonElement)> PedirCambio(HttpClient http, string k) =>
            Pedir(http, "POST", "/api/v1/tramites/cambio-propietario", new { clave = k });

        var (e, p) = await PedirCambio(cc, "123");
        Assert.True(e == HttpStatusCode.UnprocessableEntity, p.ToString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(cc, "POST", "/api/v1/tramites/cambio-propietario", new { clave, porcentaje = 50 })).Estado); // falta quién transmite
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(cc, "POST", "/api/v1/tramites/cambio-propietario", new { clave, porcentaje = 99.999, transmite = "X" })).Estado); // no se redondea a 100
        (e, p) = await PedirCambio(vc, clave);
        Assert.True(e == HttpStatusCode.Conflict, p.ToString());
        Assert.Contains("Ya eres propietario", p.ToString(), StringComparison.Ordinal);
        var (e2, t) = await PedirCambio(cc, clave);
        Assert.True(e2 == HttpStatusCode.Created, t.ToString());
        (e, p) = await PedirCambio(cc, clave);
        Assert.True(e == HttpStatusCode.Conflict, $"ya la pidió: {p}");
        // RF-MOV-11: pedirlo no enseña el predio ni le estorba al dueño, y una clave que no existe responde igual.
        Assert.Equal(JsonValueKind.Null, t.GetProperty("predio_uuid").ValueKind);
        var (otro, _, _) = await Con(api, Rol.Ciudadano);
        Assert.Equal(HttpStatusCode.Created, (await PedirCambio(otro, clave)).Item1);
        var inventada = clave[..21] + (clave[21] == '0' ? '1' : '0');
        Assert.True((await PedirCambio(otro, inventada)).Item1 is HttpStatusCode.Created or HttpStatusCode.UnprocessableEntity);
        Assert.Null(await Escalar<string?>("SELECT cartografia.motivo_no_movimiento('baja', ARRAY[@predio]::bigint[])", new { predio }));
        var claves = t.GetProperty("requisitos").EnumerateArray().Select(r => Texto(r, "clave")).ToList();
        Assert.True(claves.Contains("ESCRITURA") && !claves.Contains("INE"), t.ToString());

        var folio = Texto(t, "folio");
        if (exento)
        {
            await Escenario.Sql("UPDATE cartografia.predio SET tipo_registro = 'ejido' WHERE predio_id = @predio", new { predio });
            if (antesDePagar is not null)
            {
                await antesDePagar(predio, v);
            }
        }
        t = await ExpedienteAprobado(cc, ven, t);
        Assert.True(Texto(t, "estado") == (exento ? "por_autorizar" : "por_pagar"), t.ToString());
        Assert.Equal("Hay un cambio de propietario en curso", await Escalar<string?>("SELECT cartografia.motivo_no_movimiento('baja', ARRAY[@predio]::bigint[])", new { predio }));
        if (!exento)
        {
            if (antesDePagar is not null)
            {
                await antesDePagar(predio, v);
            }
            await Pagar(cc, folio);
        }
        Assert.True(await Escalar<int>(
            "SELECT plazo - catalogo.hoy() FROM tramites.oposicion JOIN tramites.tramite USING (tramite_id) WHERE folio = @folio", new { folio }) >= 19, "15 días hábiles");
        var ot = await Escalar<long>(
            """
            SELECT o.ot_id FROM tramites.orden_trabajo o JOIN tramites.tramite t USING (tramite_id)
             WHERE t.folio = @folio AND o.estado = 'por_autorizar'
            """,
            new { folio });
        // #702: la bandeja dice hasta cuándo se espera la oposición; al solicitante no le llega la orden.
        (_, t) = await Pedir(ven, "GET", $"/api/v1/tramites/{folio}");
        Assert.Equal(await Escalar<string>("SELECT max(plazo)::text FROM tramites.oposicion JOIN tramites.tramite USING (tramite_id) WHERE folio = @folio", new { folio }),
            Texto(t.GetProperty("orden"), "oposicion_hasta"));
        return new Caso(predio, folio, ot, v, vc, c, cc);
    }

    /// <summary>#701 (RF-MOV-11): con predial pendiente el trámite no se atora; el Gestor lo manda a observaciones con el motivo.</summary>
    [Fact]
    public async Task Rf_Mov_11_ConPredialPendienteVaAObservaciones()
    {
        var (_, _, v) = await Con(api, Rol.Ciudadano);
        var (cc, _, _) = await Con(api, Rol.Ciudadano);
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (predio, _) = await Escenario.Predio(v);
        await Escenario.AsignarClave(predio);
        var clave = await Escalar<string>("SELECT clave_catastral::text FROM cartografia.predio WHERE predio_id = @predio", new { predio });
        await Escenario.Sql(
            "INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado) VALUES (@predio, 2026, 1, 300, 0)", new { predio });

        // Al pedirlo no se dice si el predio debe: eso es del dueño.
        var (e, t) = await Pedir(cc, "POST", "/api/v1/tramites/cambio-propietario", new { clave });
        Assert.True(e == HttpStatusCode.Created, t.ToString());
        Assert.DoesNotContain("predial pendiente", t.ToString(), StringComparison.OrdinalIgnoreCase);

        var folio = Texto(t, "folio");
        var claves = t.GetProperty("requisitos").EnumerateArray().Where(r => r.GetProperty("obligatorio").GetBoolean()).Select(r => Texto(r, "clave")).ToList();
        foreach (var c in claves)
        {
            await Subir(cc, folio, c);
        }
        t = await Escenario.EnviarARevision(cc, folio);
        var documentos = t.GetProperty("requisitos").EnumerateArray()
            .Where(r => r.GetProperty("documento") is { ValueKind: JsonValueKind.Object })
            .Select(r => r.GetProperty("documento").GetProperty("id").GetInt64()).ToList();
        string Revision(long d) => $"/api/v1/tramites/{folio}/documentos/{d}/revision";
        foreach (var d in documentos[..^1])
        {
            Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", Revision(d), new { aprobar = true })).Estado);
        }
        var (ea, aprobar) = await Pedir(ges, "POST", Revision(documentos[^1]), new { aprobar = true });
        Assert.True(ea == HttpStatusCode.Conflict, aprobar.ToString());
        Assert.Contains("Hay predial pendiente: rechaza el documento", aprobar.ToString(), StringComparison.Ordinal);
        (e, t) = await Pedir(ges, "POST", Revision(documentos[^1]), new { aprobar = false, motivo = "El predio tiene predial pendiente" });
        Assert.True((e, Texto(t, "estado")) == (HttpStatusCode.OK, "en_revision"), t.ToString());
        await Escenario.EnviarObservaciones(ges, folio);
        (_, t) = await Pedir(cc, "GET", $"/api/v1/tramites/{folio}");
        Assert.Contains("El predio tiene predial pendiente", t.ToString(), StringComparison.Ordinal);
    }

    private static async Task<(string Estado, long[] Propietarios)> PredioCambio(long id)
    {
        await using var c = Dueno();
        var estado = await c.ExecuteScalarAsync<string>("SELECT estado::text FROM cartografia.predio WHERE predio_id = @id", new { id });
        var duenos = (await c.QueryAsync<long>(
            "SELECT persona_id FROM padron.propietario_predio WHERE predio_id = @id AND upper_inf(vigencia) ORDER BY persona_id", new { id })).ToArray();
        return (estado!, duenos);
    }

    private static Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Oponer(HttpClient http, string folio, string motivo) =>
        Pedir(http, "POST", $"/api/v1/tramites/{folio}/oposicion", new { motivo });

    /// <summary>#640 (RF-MOV-02): el último día para oponerse termina a medianoche de México, no a las 18:00 (medianoche UTC).</summary>
    [Fact]
    public async Task Rf_Mov_02_ElPlazoTerminaAMedianocheDeMexico()
    {
        // Las 23:00 y las 00:00 de Coatzacoalcos: la base ya va en el 5 de enero en las dos.
        Assert.Equal("2027-01-04", await Escalar<string>("SELECT catalogo.hoy('2027-01-05 05:00+00')::text"));
        Assert.Equal("2027-01-05", await Escalar<string>("SELECT catalogo.hoy('2027-01-05 06:00+00')::text"));
        // Nada en la base usa la fecha UTC: ni funciones, ni vistas, ni valores por omisión.
        Assert.Equal("", await Escalar<string>(
            """
            SELECT coalesce(string_agg(x, ', '), '') FROM (
                SELECT p.oid::regprocedure::text AS x FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
                 WHERE n.nspname IN ('auditoria', 'cartografia', 'catalogo', 'padron', 'pagos', 'seguridad', 'tramites') AND p.prosrc ILIKE '%current_date%'
                UNION ALL SELECT viewname FROM pg_views WHERE schemaname NOT IN ('pg_catalog', 'information_schema') AND definition ILIKE '%current_date%'
                UNION ALL SELECT adrelid::regclass::text FROM pg_attrdef WHERE pg_get_expr(adbin, adrelid) ILIKE '%current_date%') y
            """));

        // El último día, la oposición se acepta y el Director todavía no autoriza.
        var (ven, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var k = await CasoCambio(ven);
        await Escenario.Sql(
            "UPDATE tramites.oposicion SET plazo = catalogo.hoy() WHERE tramite_id = (SELECT tramite_id FROM tramites.tramite WHERE folio = @folio)", new { folio = k.Folio });
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{k.Ot}/autorizar")).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Oponer(k.VendedorHttp, k.Folio, "No firmé esa escritura")).Estado);

        // Al autorizar, el nuevo dueño entra con la fecha de hoy en México.
        k = await CasoCambio(ven);
        await Escenario.Sql(
            "UPDATE tramites.oposicion SET plazo = catalogo.hoy() - 1 WHERE tramite_id = (SELECT tramite_id FROM tramites.tramite WHERE folio = @folio)", new { folio = k.Folio });
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{k.Ot}/autorizar")).Estado);
        Assert.True(await Escalar<bool>(
            "SELECT lower(vigencia) = catalogo.hoy() FROM padron.propietario_predio WHERE predio_id = @predio AND persona_id = @nuevo AND upper_inf(vigencia)",
            new { predio = k.Predio, nuevo = k.Comprador.Valor }));
    }

    /// <summary>#1064 (RF-MOV-02): solo se opone el dueño vigente, dentro del plazo. El de un predio colindante no ve el aviso ni se opone, en la web ni en ventanilla.</summary>
    [Fact]
    public async Task Rf_Mov_02_SoloSeOponeElDueno()
    {
        var (ven, _, _) = await Con(api, Rol.Gestor);
        var k = await CasoCambio(ven);
        var (manzana, mx, my) = await Manzana();
        await Escenario.Sql(
            "UPDATE cartografia.predio SET manzana_id = @manzana, geom = ST_Multi(ST_Transform(ST_MakeEnvelope(@x0, @y0, @x1, @y1, 32615), 4326)) WHERE predio_id = @predio",
            new { predio = k.Predio, manzana, x0 = mx + 5, y0 = my + 5, x1 = mx + 15, y1 = my + 15 });
        var (vecino, _, vecinoId) = await Con(api, Rol.Ciudadano);
        await PredioEn(manzana, vecinoId, mx + 15, my + 5, mx + 25, my + 15); // comparte el borde este
        async Task<JsonElement[]> Avisos(HttpClient http) =>
            [.. (await Pedir(http, "GET", "/api/v1/predios/mios/oposiciones")).Cuerpo.EnumerateArray().Where(o => Texto(o, "folio") == k.Folio)];
        Task Plazo(int dias) => Escenario.Sql(
            "UPDATE tramites.oposicion SET plazo = catalogo.hoy() + @dias WHERE tramite_id = (SELECT tramite_id FROM tramites.tramite WHERE folio = @folio)",
            new { dias, folio = k.Folio });

        // El vecino no ve el aviso ni se puede oponer; el comprador tampoco.
        Assert.Empty(await Avisos(vecino));
        Assert.Equal(HttpStatusCode.NotFound, (await Oponer(vecino, k.Folio, "El terreno invade mi predio por el lado este")).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Oponer(k.CompradorHttp, k.Folio, "Me opongo a mi propia compra")).Estado);
        Assert.False(await Escalar<bool>("SELECT tramites.puede_oponerse(@predio, @p)", new { predio = k.Predio, p = vecinoId.Valor }));
        Assert.Equal("activo", (await PredioCambio(k.Predio)).Estado);

        // El dueño ve quién compra; fuera de plazo no se opone.
        Assert.False(string.IsNullOrWhiteSpace(Texto(Assert.Single(await Avisos(k.VendedorHttp)), "comprador")));
        await Plazo(-1);
        Assert.Equal(HttpStatusCode.Conflict, (await Oponer(k.VendedorHttp, k.Folio, "Nunca vendí este predio a nadie")).Estado);
        Assert.Equal("activo", (await PredioCambio(k.Predio)).Estado);

        // Dentro del plazo sí, una sola vez, y el predio pasa a controversia.
        await Plazo(5);
        Assert.Equal(HttpStatusCode.NoContent, (await Oponer(k.VendedorHttp, k.Folio, "Nunca vendí este predio a nadie")).Estado);
        Assert.Equal("en_controversia", (await PredioCambio(k.Predio)).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Oponer(k.VendedorHttp, k.Folio, "Nunca vendí este predio a nadie")).Estado);
        Assert.True(Assert.Single(await Avisos(k.VendedorHttp)).GetProperty("opuesta").GetBoolean());
    }

    /// <summary>
    /// #639 (RF-MOV-02, RF-MOV-09): se oponen los dos copropietarios. Resolver la de uno no corta el plazo del otro, y solo
    /// con las dos a favor del comprador y el plazo vencido se autoriza.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Rf_Mov_02_VariasOposicionesYElPlazoCompleto(bool ganaElComprador)
    {
        var (ven, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (otra, _, otraId) = await Con(api, Rol.Ciudadano);
        var k = await CasoCambio(ven, (predio, _) => Escenario.Sql(
            """
            UPDATE padron.propietario_predio SET porcentaje = 50, tipo_vinculo = 'copropietario' WHERE predio_id = @predio;
            INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje) VALUES (@otra, @predio, 'copropietario', 50);
            """,
            new { predio, otra = otraId.Valor }));
        string Ruta(string s) => $"/api/v1/ordenes-trabajo/{k.Ot}{s}";
        Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Resolver(string aFavor, long? id = null) =>
            Pedir(dir, "POST", Ruta("/controversia"), new { a_favor = aFavor, motivo = "Revisé la escritura inscrita", oposicion_id = id });
        async Task<HttpStatusCode> Autorizar() => (await Pedir(dir, "POST", Ruta("/autorizar"))).Estado;

        // Uno se opone y el Director resuelve a favor del comprador: el plazo de la otra sigue corriendo.
        Assert.Equal(HttpStatusCode.NoContent, (await Oponer(k.VendedorHttp, k.Folio, "Nunca vendí este predio a nadie")).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Resolver("comprador")).Estado);
        Assert.Equal("activo", (await PredioCambio(k.Predio)).Estado);
        Assert.Equal(HttpStatusCode.Conflict, await Autorizar());
        // Quien ya se opuso no lo intenta otra vez; la otra copropietaria sí se opone.
        Assert.Equal(HttpStatusCode.Conflict, (await Oponer(k.VendedorHttp, k.Folio, "Nunca vendí este predio a nadie")).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Oponer(otra, k.Folio, "Yo tampoco firmé esa venta")).Estado);
        Assert.Equal("en_controversia", (await PredioCambio(k.Predio)).Estado);

        // Con dos sin resolver hay que decir cuál.
        await Escenario.Sql(
            "UPDATE tramites.oposicion_presentada SET a_favor = NULL, resuelta_en = NULL WHERE tramite_id = (SELECT tramite_id FROM tramites.tramite WHERE folio = @folio)",
            new { folio = k.Folio });
        Assert.Equal(HttpStatusCode.Conflict, (await Resolver("comprador")).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", Ruta("/controversia/espera"), new { tipo = "juez", motivo = "Juicio 12/2026" })).Estado);
        var (_, d) = await Pedir(dir, "GET", Ruta(""));
        var ids = d.GetProperty("oposicion").GetProperty("oposiciones").EnumerateArray().Select(o => o.GetProperty("id").GetInt64()).ToArray();
        Assert.Equal(2, ids.Length);
        Assert.Equal(HttpStatusCode.Conflict, (await Resolver("comprador", long.MaxValue)).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Resolver("comprador", ids[0])).Estado);
        // Vencido el plazo, la otra sigue sin resolver: ni el predio sale de controversia ni se autoriza.
        await Escenario.Sql(
            "UPDATE tramites.oposicion SET plazo = catalogo.hoy() - 1 WHERE tramite_id = (SELECT tramite_id FROM tramites.tramite WHERE folio = @folio)", new { folio = k.Folio });
        Assert.Equal("en_controversia", (await PredioCambio(k.Predio)).Estado);
        Assert.Equal(HttpStatusCode.Conflict, await Autorizar());

        (var e, d) = await Resolver(ganaElComprador ? "comprador" : "propietario", ids[1]);
        Assert.True((e, Texto(d, "estado")) == (HttpStatusCode.OK, ganaElComprador ? "por_autorizar" : "cancelada"), d.ToString());
        Assert.Equal("activo", (await PredioCambio(k.Predio)).Estado);
        Assert.Equal(ganaElComprador ? HttpStatusCode.OK : HttpStatusCode.Conflict, await Autorizar());
        Assert.Equal(ganaElComprador ? "emitido" : "rechazado", Texto((await Pedir(k.CompradorHttp, "GET", $"/api/v1/tramites/{k.Folio}")).Cuerpo, "estado"));
    }

    /// <summary>
    /// EVE-12 (RF-MOV-02): al abrir el plazo se encola un correo para el dueño con cuenta; ninguno para el
    /// comprador, para el dueño de un predio colindante (#1064) ni para un copropietario sin cuenta.
    /// #760: igual si el cambio se pagó que si el predio es exento.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Eve_12_AvisoDeOposicionPorCorreo(bool exento)
    {
        var (ven, _, _) = await Con(api, Rol.Gestor);
        var (_, _, vecinoId) = await Con(api, Rol.Ciudadano);
        var k = await CasoCambio(ven, async (predio, dueno) =>
        {
            var (manzana, mx, my) = await Manzana();
            await Escenario.Sql(
                "UPDATE cartografia.predio SET manzana_id = @manzana, geom = ST_Multi(ST_Transform(ST_MakeEnvelope(@x0, @y0, @x1, @y1, 32615), 4326)) WHERE predio_id = @predio",
                new { predio, manzana, x0 = mx + 5, y0 = my + 5, x1 = mx + 15, y1 = my + 15 });
            // El dueño ya probó su identidad: ve su predio en Mis predios.
            await Escenario.Sql("UPDATE seguridad.usuario SET identidad_probada = true WHERE persona_id = @dueno", new { dueno = dueno.Valor });
            // El vecino ve su predio en la web, pero el cambio de al lado ya no le toca.
            var (alLado, _) = await PredioEn(manzana, vecinoId, mx + 15, my + 5, mx + 25, my + 15);
            await Escenario.Sql(
                "INSERT INTO padron.predio_vinculado (persona_id, predio_id, propietario_id, medio) VALUES (@p, @predio, @p, 'curp')",
                new { p = vecinoId.Valor, predio = alLado });
            // Copropietario sin cuenta: se salta sin error.
            await Escenario.Sql(
                """
                UPDATE padron.propietario_predio SET porcentaje = 60 WHERE predio_id = @predio AND upper_inf(vigencia);
                WITH p AS (INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, curp)
                           VALUES ('fisica', 'Sin', 'Cuenta', @curp) RETURNING persona_id)
                INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje)
                SELECT persona_id, @predio, 'copropietario', 40 FROM p
                """,
                new { curp = Escenario.CurpUnica().Valor, predio });
        }, exento);
        async Task<string[]> Asuntos(PersonaId persona)
        {
            await using var c = Dueno();
            return [.. await c.QueryAsync<string>(
                """
                SELECT c.payload ->> 'asunto' FROM auditoria.cola_trabajo c
                  JOIN seguridad.usuario u ON c.payload ->> 'para' = u.correo::text
                 WHERE c.tipo = 'enviar_correo' AND u.persona_id = @persona AND c.payload ->> 'asunto' LIKE 'Pidieron un cambio de propietario%'
                """,
                new { persona = persona.Valor })];
        }

        Assert.Equal(["Pidieron un cambio de propietario sobre tu predio"], await Asuntos(k.Vendedor));
        Assert.Empty(await Asuntos(vecinoId));
        Assert.Empty(await Asuntos(k.Comprador));
        var cuerpo = await Escalar<string>(
            """
            SELECT c.payload ->> 'texto' FROM auditoria.cola_trabajo c JOIN seguridad.usuario u ON c.payload ->> 'para' = u.correo::text
             WHERE c.tipo = 'enviar_correo' AND u.persona_id = @persona AND c.payload ->> 'asunto' LIKE 'Pidieron un cambio%'
            """,
            new { persona = k.Vendedor.Valor });
        Assert.Contains("/mis-predios", cuerpo, StringComparison.Ordinal);
        Assert.DoesNotContain(k.Folio, cuerpo, StringComparison.Ordinal); // sin folio ni nombre del comprador
    }

    /// <summary>RF-MOV-02 (cambio_propietario.rs): con oposición resuelta a favor de cada parte y sin oposición.</summary>
    [Fact]
    public async Task Rf_Mov_02_CambioDePropietarioConOposicion()
    {
        var (ven, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        static object Resolucion(string aFavor) => new { a_favor = aFavor, motivo = "La escritura está inscrita en el RPP" };

        // --- A favor del comprador ---------------------------------------------------
        var k = await CasoCambio(ven);
        string Ruta(string s) => $"/api/v1/ordenes-trabajo/{k.Ot}{s}";
        var (_, d) = await Pedir(dir, "GET", Ruta(""));
        Assert.False(d.GetProperty("oposicion").GetProperty("plazo_vencido").GetBoolean(), d.ToString());
        // #1065: la pantalla del Director cuenta los días hábiles que faltan y dice qué parte recibe el comprador.
        Assert.Equal(15, d.GetProperty("oposicion").GetProperty("dias_habiles_restantes").GetInt32());
        var cambio = d.GetProperty("cambio");
        Assert.Equal(("compra", JsonValueKind.Null), (Texto(cambio, "motivo"), cambio.GetProperty("transmite").ValueKind));
        Assert.Equal(100m, decimal.Parse(Texto(cambio, "porcentaje"), CultureInfo.InvariantCulture));
        var (e, p) = await Pedir(dir, "POST", Ruta("/autorizar"));
        Assert.True(e == HttpStatusCode.Conflict, $"dentro del plazo: {p}");

        var (e2, l) = await Pedir(k.VendedorHttp, "GET", "/api/v1/predios/mios/oposiciones");
        Assert.True(e2 == HttpStatusCode.OK, l.ToString());
        Assert.Equal((k.Folio, false), (Texto(l[0], "folio"), l[0].GetProperty("opuesta").GetBoolean()));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Oponer(k.VendedorHttp, k.Folio, "no")).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Oponer(k.CompradorHttp, k.Folio, "Yo no soy el dueño pero me opongo")).Estado); // solo el propietario vigente
        (e, p) = await Oponer(k.VendedorHttp, k.Folio, "Nunca vendí este predio a nadie");
        Assert.True(e == HttpStatusCode.NoContent, p.ToString());
        Assert.Equal(HttpStatusCode.Conflict, (await Oponer(k.VendedorHttp, k.Folio, "Nunca vendí este predio a nadie")).Estado); // una sola vez
        Assert.Equal("en_controversia", (await PredioCambio(k.Predio)).Estado);

        (e, p) = await Pedir(dir, "POST", Ruta("/autorizar"));
        Assert.True(e == HttpStatusCode.Conflict, $"controversia sin resolver: {p}");
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(ven, "POST", Ruta("/controversia"), Resolucion("comprador"))).Estado); // solo el Director
        (e, d) = await Pedir(dir, "POST", Ruta("/controversia"), Resolucion("comprador"));
        Assert.True(e == HttpStatusCode.OK, d.ToString());
        Assert.Equal("comprador", Texto(d.GetProperty("oposicion").GetProperty("oposiciones")[0], "a_favor"));
        Assert.Equal("activo", (await PredioCambio(k.Predio)).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", Ruta("/autorizar"))).Estado); // #639: falta que venza el plazo
        await Escenario.Sql(
            "UPDATE tramites.oposicion SET plazo = catalogo.hoy() - 1 WHERE tramite_id = (SELECT tramite_id FROM tramites.tramite WHERE folio = @folio)", new { folio = k.Folio });
        (e, d) = await Pedir(dir, "POST", Ruta("/autorizar"));
        Assert.True((e, Texto(d, "estado")) == (HttpStatusCode.OK, "cerrada"), d.ToString());
        var despues = await PredioCambio(k.Predio);
        Assert.Equal("activo", despues.Estado);
        Assert.Equal(new[] { k.Comprador.Valor }, despues.Propietarios);
        var historial = await Escalar<long>(
            "SELECT count(*) FROM padron.propietario_predio WHERE predio_id = @predio AND persona_id = @persona AND NOT upper_inf(vigencia)",
            new { predio = k.Predio, persona = k.Vendedor.Valor });
        Assert.True(historial == 1, "la propiedad anterior se cierra, no se borra");
        var (_, t) = await Pedir(k.CompradorHttp, "GET", $"/api/v1/tramites/{k.Folio}");
        Assert.True(Texto(t, "estado") == "emitido", t.ToString());

        // --- A favor del propietario: la orden se cancela y el trámite se rechaza ------
        k = await CasoCambio(ven);
        var controversia = $"/api/v1/ordenes-trabajo/{k.Ot}/controversia";
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", controversia, Resolucion("propietario"))).Estado); // no hay oposición
        Assert.Equal(HttpStatusCode.NoContent, (await Oponer(k.VendedorHttp, k.Folio, "La firma de la escritura es falsa")).Estado);
        (e, d) = await Pedir(dir, "POST", controversia, Resolucion("propietario"));
        Assert.True((e, Texto(d, "estado")) == (HttpStatusCode.OK, "cancelada"), d.ToString());
        despues = await PredioCambio(k.Predio);
        Assert.Equal("activo", despues.Estado);
        Assert.Equal(new[] { k.Vendedor.Valor }, despues.Propietarios);
        (_, t) = await Pedir(k.CompradorHttp, "GET", $"/api/v1/tramites/{k.Folio}");
        Assert.True(Texto(t, "estado") == "rechazado", t.ToString());

        // --- Sin oposición: vencido el plazo se autoriza y ya no hay oposición posible --
        k = await CasoCambio(ven);
        // #1065: `make vencer-plazo`, para demos; la segunda vez ya no hay plazo corriendo.
        using var salida = new StringWriter();
        Assert.True(await PlazoSimulado.Vencer(api.Fuente, k.Folio, salida), salida.ToString());
        Assert.False(await PlazoSimulado.Vencer(api.Fuente, k.Folio, salida));
        (_, d) = await Pedir(dir, "GET", $"/api/v1/ordenes-trabajo/{k.Ot}");
        Assert.Equal((true, 0), (d.GetProperty("oposicion").GetProperty("plazo_vencido").GetBoolean(), d.GetProperty("oposicion").GetProperty("dias_habiles_restantes").GetInt32()));
        (e, p) = await Oponer(k.VendedorHttp, k.Folio, "Llegué tarde pero me opongo");
        Assert.True(e == HttpStatusCode.Conflict, p.ToString());
        (e, d) = await Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{k.Ot}/autorizar");
        Assert.True((e, Texto(d, "estado")) == (HttpStatusCode.OK, "cerrada"), d.ToString());
        Assert.Equal(new[] { k.Comprador.Valor }, (await PredioCambio(k.Predio)).Propietarios);
        // #921: el dueño de antes se entera por correo de que se autorizó; el comprador ya recibe el aviso de su trámite.
        async Task<long> Autorizados(PersonaId persona) => await Escalar<long>(
            """
            SELECT count(*) FROM auditoria.cola_trabajo c JOIN seguridad.usuario u ON c.payload ->> 'para' = u.correo::text
             WHERE c.tipo = 'enviar_correo' AND u.persona_id = @persona AND c.payload ->> 'asunto' = 'Se autorizó el cambio de propietario de tu predio'
            """,
            new { persona = persona.Valor });
        Assert.Equal((1L, 0L), (await Autorizados(k.Vendedor), await Autorizados(k.Comprador)));
    }

    /// <summary>RF-MOV-11: solo se cierra la parte que se transmite; quien ya no es dueño deja de ver el predio.</summary>
    [Fact]
    public async Task Rf_Mov_11_TransmiteSoloUnaParteYQuitaAccesos()
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (ana, _, anaId) = await Con(api, Rol.Ciudadano);
        var (_, _, luisId) = await Con(api, Rol.Ciudadano);
        var (eva, _, evaId) = await Con(api, Rol.Ciudadano);
        var (vin, _, vinId) = await Con(api, Rol.Ciudadano);
        var (predio, uuid) = await Escenario.Predio(anaId);
        await Escenario.AsignarClave(predio);
        await Escenario.Sql(
            """
            UPDATE padron.propietario_predio SET porcentaje = 50, tipo_vinculo = 'copropietario' WHERE predio_id = @predio;
            INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje) VALUES (@luis, @predio, 'copropietario', 50);
            INSERT INTO padron.predio_vinculado (persona_id, predio_id, propietario_id, medio) VALUES (@vin, @predio, @ana, 'curp');
            -- EVE-5: Ana (vende) se vinculó con los datos de Luis (sigue); Luis, con los de Ana.
            INSERT INTO padron.predio_vinculado (persona_id, predio_id, propietario_id, medio) VALUES (@ana, @predio, @luis, 'curp');
            INSERT INTO padron.predio_vinculado (persona_id, predio_id, propietario_id, medio) VALUES (@luis, @predio, @ana, 'curp');
            """,
            new { predio, luis = luisId.Valor, ana = anaId.Valor, vin = vinId.Valor });
        Assert.Equal(HttpStatusCode.OK, (await Pedir(vin, "GET", $"/api/v1/predios/{uuid}")).Estado);
        var clave = await Escalar<string>("SELECT clave_catastral::text FROM cartografia.predio WHERE predio_id = @predio", new { predio });
        var curpAna = await Escalar<string>("SELECT curp::text FROM padron.persona WHERE persona_id = @p", new { p = anaId.Valor });
        // #641: un copropietario no se transmite su parte a sí mismo.
        var (es, mismo) = await Pedir(ana, "POST", "/api/v1/tramites/cambio-propietario", new { clave, porcentaje = 50, transmite = $" {curpAna.ToLowerInvariant()} " });
        Assert.True(es == HttpStatusCode.UnprocessableEntity, mismo.ToString());
        Assert.True(mismo.GetProperty("campos").TryGetProperty("transmite", out _), mismo.ToString());
        var (e, t) = await Pedir(eva, "POST", "/api/v1/tramites/cambio-propietario", new { clave, motivo = "herencia", porcentaje = 50, transmite = curpAna });
        Assert.True(e == HttpStatusCode.Created, t.ToString());
        var folio = Texto(t, "folio");
        await ExpedienteAprobado(eva, ges, t);
        await Pagar(eva, folio);
        await Escenario.Sql("UPDATE tramites.oposicion SET plazo = catalogo.hoy() - 1 WHERE tramite_id = (SELECT tramite_id FROM tramites.tramite WHERE folio = @folio)", new { folio });
        var ot = await Escalar<long>("SELECT ot_id FROM tramites.orden_trabajo JOIN tramites.tramite USING (tramite_id) WHERE folio = @folio", new { folio });

        // #1063: el Director ve el motivo, la parte, quién transmite, quién recibe y los dueños vigentes.
        var cambio = (await Pedir(dir, "GET", $"/api/v1/ordenes-trabajo/{ot}")).Cuerpo.GetProperty("cambio");
        Assert.Equal(("herencia", 50m), (Texto(cambio, "motivo"), decimal.Parse(Texto(cambio, "porcentaje"), CultureInfo.InvariantCulture)));
        Assert.Equal(curpAna, Texto(cambio.GetProperty("transmite"), "identificador"));
        Assert.Equal(await Escalar<string>("SELECT curp::text FROM padron.persona WHERE persona_id = @p", new { p = evaId.Valor }), Texto(cambio.GetProperty("recibe"), "identificador"));
        Assert.Equal([50m, 50m], cambio.GetProperty("duenos").EnumerateArray().Select(x => decimal.Parse(Texto(x, "porcentaje"), CultureInfo.InvariantCulture)));

        // Con adeudo no se autoriza.
        await Escenario.Sql("INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado) VALUES (@predio, 2026, 2, 10, 0)", new { predio });
        var (e2, p2) = await Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{ot}/autorizar");
        Assert.True(e2 == HttpStatusCode.Conflict, p2.ToString());
        await Escenario.Sql("UPDATE padron.historial_predial SET pagado = 10 WHERE predio_id = @predio", new { predio });
        (e2, p2) = await Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{ot}/autorizar");
        Assert.True(e2 == HttpStatusCode.OK, p2.ToString());

        await using var c = Dueno();
        var duenos = (await c.QueryAsync<(long, decimal)>(
            "SELECT persona_id, porcentaje FROM padron.propietario_predio WHERE predio_id = @predio AND upper_inf(vigencia) ORDER BY persona_id", new { predio })).ToArray();
        Assert.Equal([(luisId.Valor, 50m), (evaId.Valor, 50m)], duenos);
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir(ana, "GET", $"/api/v1/predios/{uuid}")).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir(vin, "GET", $"/api/v1/predios/{uuid}")).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(eva, "GET", $"/api/v1/predios/{uuid}")).Estado);
        // EVE-5: Ana pierde también el vínculo que hizo con los datos de Luis; el de Luis (sigue de dueño) se queda.
        var vinculos = (await c.QueryAsync<long>(
            "SELECT persona_id FROM padron.predio_vinculado WHERE predio_id = @predio ORDER BY persona_id", new { predio })).ToArray();
        Assert.Equal([luisId.Valor], vinculos);
    }

    /// <summary>#1064 (RF-MOV-11): varios herederos tramitan a la vez su parte, sin pasar entre todos de la de quien transmite.</summary>
    [Fact]
    public async Task Rf_Mov_11_VariosHerederosALaVez()
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (ana, _, anaId) = await Con(api, Rol.Ciudadano);
        var (eva, _, evaId) = await Con(api, Rol.Ciudadano);
        var (leo, _, leoId) = await Con(api, Rol.Ciudadano);
        var (max, _, _) = await Con(api, Rol.Ciudadano);
        var (predio, uuid) = await Escenario.Predio(anaId);
        await Escenario.AsignarClave(predio);
        var clave = await Escalar<string>("SELECT clave_catastral::text FROM cartografia.predio WHERE predio_id = @predio", new { predio });
        var transmite = await Escalar<string>("SELECT curp::text FROM padron.persona WHERE persona_id = @p", new { p = anaId.Valor });
        async Task<JsonElement> Solicitar(HttpClient http, string motivo, decimal porcentaje)
        {
            var (e, t) = await Pedir(http, "POST", "/api/v1/tramites/cambio-propietario", new { clave, motivo, porcentaje, transmite });
            Assert.True(e == HttpStatusCode.Created, t.ToString());
            return t;
        }
        Task<string?> MotivoNo(JsonElement t) => Escalar<string?>(
            "SELECT tramites.motivo_no_cambio(tramite_id) FROM tramites.tramite WHERE folio = @folio", new { folio = Texto(t, "folio") });
        async Task<long> PorAutorizar(HttpClient http, JsonElement t)
        {
            var folio = Texto(t, "folio");
            await ExpedienteAprobado(http, ges, t);
            await Pagar(http, folio);
            return await Escalar<long>("SELECT ot_id FROM tramites.orden_trabajo JOIN tramites.tramite USING (tramite_id) WHERE folio = @folio", new { folio });
        }
        Task<string> EstadoPredioAhora() => Escalar<string>("SELECT estado::text FROM cartografia.predio WHERE predio_id = @predio", new { predio });

        var (tEva, tLeo) = (await Solicitar(eva, "herencia", 60), await Solicitar(leo, "herencia", 40));
        var otEva = await PorAutorizar(eva, tEva);
        // Otro heredero que pide de más, una compra y la herencia completa no van junto con la de Eva.
        var deMas = await Solicitar(max, "herencia", 40.01m);
        Assert.Equal("Entre todos los herederos piden más de lo que tiene quien transmite", await MotivoNo(deMas));
        foreach (var (motivo, porcentaje) in new[] { ("compra", 10m), ("herencia", 100m) })
        {
            await Escenario.Sql("UPDATE tramites.tramite SET motivo_cambio = @motivo, porcentaje = @porcentaje WHERE folio = @folio",
                new { motivo, porcentaje, folio = Texto(deMas, "folio") });
            Assert.Equal("El predio ya tiene un movimiento en curso", await MotivoNo(deMas));
        }
        // Leo sí avanza sin esperar a que se autorice la de Eva.
        var otLeo = await PorAutorizar(leo, tLeo);

        // Ana se opone a las dos: resolver una no quita la controversia de la otra.
        foreach (var t in new[] { tEva, tLeo })
        {
            var (eo, o) = await Pedir(ana, "POST", $"/api/v1/tramites/{Texto(t, "folio")}/oposicion", new { motivo = "No reconozco a este heredero" });
            Assert.True(eo is HttpStatusCode.OK or HttpStatusCode.NoContent or HttpStatusCode.Created, o.ToString());
        }
        Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Resolver(long ot) =>
            Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{ot}/controversia", new { a_favor = "comprador", motivo = "La adjudicación lo acredita" });
        Assert.Equal(HttpStatusCode.OK, (await Resolver(otEva)).Estado);
        Assert.Equal("en_controversia", await EstadoPredioAhora());
        Assert.Equal(HttpStatusCode.OK, (await Resolver(otLeo)).Estado);
        Assert.Equal("activo", await EstadoPredioAhora());

        // Con los plazos vencidos se autorizan las dos, aunque sea a la vez, y el predio queda en copropiedad.
        await Escenario.Sql("UPDATE tramites.oposicion SET plazo = catalogo.hoy() - 1 WHERE tramite_id IN (SELECT tramite_id FROM tramites.tramite_predio WHERE predio_id = @predio)", new { predio });
        foreach (var (e, x) in await Task.WhenAll(new[] { otEva, otLeo }.Select(ot => Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{ot}/autorizar"))))
        {
            Assert.True(e == HttpStatusCode.OK, x.ToString());
        }
        await using var c = Dueno();
        var duenos = (await c.QueryAsync<(long, decimal)>(
            "SELECT persona_id, porcentaje FROM padron.propietario_predio WHERE predio_id = @predio AND upper_inf(vigencia) ORDER BY porcentaje DESC", new { predio })).ToArray();
        Assert.Equal([(evaId.Valor, 60m), (leoId.Valor, 40m)], duenos);
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir(ana, "GET", $"/api/v1/predios/{uuid}")).Estado);
    }

    /// <summary>RF-COB-01: rechazar los cobros de un alta cierra el trámite y su borrador.</summary>
    [Fact]
    public async Task Rf_Cob_01_RechazarCierraElBorrador()
    {
        var (cc, _, _) = await Con(api, Rol.Ciudadano);
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var colonia = await Colonia();
        var (_, t) = await Pedir(cc, "POST", "/api/v1/tramites/alta", new { tipo_predio = "urbano", superficie_m2 = "64", colonia_id = colonia, domicilio = "Calle Prueba 99" });
        var folio = Texto(t, "folio");
        await ExpedienteAprobado(cc, ges, t);
        var ruta = $"/api/v1/tramites/{folio}/cobros";
        var tarifa = (await Pedir(ges, "GET", ruta)).Cuerpo.GetProperty("tarifas")[0].GetProperty("tarifa_id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", ruta, new { renglones = new[] { new { tarifa_id = tarifa, cantidad = 1 } } })).Estado);
        var (e, x) = await Pedir(dir, "POST", $"{ruta}/decision", new { decision = "rechaza", motivo = "El terreno es vía pública" });
        Assert.True(e == HttpStatusCode.OK, x.ToString());
        (_, t) = await Pedir(cc, "GET", $"/api/v1/tramites/{folio}");
        Assert.Equal("rechazado", Texto(t, "estado"));
        Assert.Equal("baja", await Escalar<string>(
            "SELECT p.estado::text FROM cartografia.predio p JOIN tramites.tramite_predio USING (predio_id) JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio", new { folio }));
    }

    // MIG-12 (#311): en la visita del alta, el Gestor confirma el destino y captura una construcción.
    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> CapturaAlta(HttpClient ges, string folio, string tipoPredio = "urbano", string uso = "habitacional")
    {
        // Una tipología propia, como en Rf_Tra_11: en el CI el catálogo empieza vacío.
        await Escenario.Sql("INSERT INTO catalogo.tipologia_construccion (clave, descripcion) VALUES ('PRU-CAP', 'Prueba de captura') ON CONFLICT DO NOTHING");
        var tipologia = await Escalar<short>("SELECT tipologia_id FROM catalogo.tipologia_construccion WHERE clave = 'PRU-CAP'");
        var rural = tipoPredio == "rural";
        return await Pedir(ges, "PUT", $"/api/v1/tramites/{folio}/captura", new
        {
            uso,
            estado_fisico = rural ? null : "construido",
            tipo_suelo = rural ? "temporal" : null,
            coeficientes = Array.Empty<short>(),
            construcciones = new[] { new { tipologia_id = tipologia, estado = "regular", terminacion = "terminada", anio = 2010, area_m2 = 48.5m, niveles = 1 } },
        });
    }

    /// <summary>RF-CAS-03: el Gestor del caso programa una visita y, si <paramref name="procede"/> no es null, registra su resultado.</summary>
    private static async Task Visita(HttpClient ges, string folio, bool? procede)
    {
        var r = $"/api/v1/tramites/{folio}";
        var (e, v) = await Pedir(ges, "POST", $"{r}/visitas", new { fecha = Escenario.HoraHabil(1), nota = "Medición en sitio" });
        Assert.True(e == HttpStatusCode.OK, v.ToString());
        if (procede is { } p)
        {
            var id = (await Pedir(ges, "GET", $"{r}/caso")).Cuerpo.GetProperty("visitas").EnumerateArray().Max(x => x.GetProperty("id").GetInt64());
            await Escenario.Sql("UPDATE tramites.visita SET programada = now() - interval '1 hour' WHERE visita_id = @id", new { id }); // ya llegó el día
            (e, v) = await Pedir(ges, "POST", $"{r}/visitas/{id}/resultado", new { procede = p, resultado = p ? "Coincide con la escritura" : "El terreno no coincide" });
            Assert.True(e == HttpStatusCode.OK, v.ToString());
        }
    }

    private async Task<(HttpClient Ciudadano, string Folio, long Ot)> AltaPagada(HttpClient ges, HttpClient dir, object? metodo = null, string tipoPredio = "urbano", string superficie = "64", long? calleId = null, long[]? entreCalles = null, string metodoReferencia = "bank_account")
    {
        var (cc, _, _) = await Con(api, Rol.Ciudadano);
        var colonia = await Colonia();
        var (_, t) = await Pedir(cc, "POST", "/api/v1/tramites/alta", new { tipo_predio = tipoPredio, superficie_m2 = superficie, colonia_id = colonia, domicilio = "Calle Prueba 7", calle_id = calleId, entre_calles = entreCalles });
        var folio = Texto(t, "folio");
        await ExpedienteAprobado(cc, ges, t);
        var ruta = $"/api/v1/tramites/{folio}/cobros";
        var (consulta, vista) = await Pedir(ges, "GET", ruta);
        Assert.Equal(HttpStatusCode.OK, consulta);
        var renglones = vista.GetProperty("sugerencia").GetProperty("renglones").EnumerateArray()
            .Select(r => new { tarifa_id = r.GetProperty("tarifa_id").GetInt64(), cantidad = r.GetProperty("cantidad").GetInt32() });
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", ruta, new { renglones })).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", $"{ruta}/decision", new { decision = "autoriza" })).Estado);
        if (metodo is null)
        {
            await Pagar(cc, folio, metodoReferencia);
        }
        else
        {
            var falsa = (PasarelaFalsa)api.Services.GetRequiredService<IPasarelaPago>();
            falsa.CompletarTarjetasAlCrear = true;
            using var req = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/tramites/{folio}/pagos")) { Content = JsonContent.Create(metodo) };
            req.Headers.Add("Idempotency-Key", Guid.CreateVersion7().ToString());
            var (e, c) = await Leer(await cc.SendAsync(req));
            falsa.CompletarTarjetasAlCrear = false;
            Assert.True(e == HttpStatusCode.Created, c.ToString());
        }
        await Visita(ges, folio, procede: true); // RF-MOV-08: el Gestor visita antes de trazar
        var (capturada, captura) = await CapturaAlta(ges, folio, tipoPredio); // MIG-12 (#311): y en la visita captura
        Assert.True(capturada == HttpStatusCode.OK, captura.ToString());
        return (cc, folio, await OtDe(ges, folio));
    }

    [Fact]
    public async Task Rf_Edi_01_OtDeAltaSigueAlResponsableDelCaso()
    {
        var (ges, responsable, _) = await Con(api, Rol.Gestor);
        var (relevo, nuevo, persona) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        await Escenario.Sql(
            """
            UPDATE seguridad.usuario SET estado = 'verificada' WHERE usuario_id = @nuevo;
            UPDATE padron.persona SET nombres = 'Relevo' WHERE persona_id = @persona;
            """, new { nuevo = nuevo.Valor, persona = persona.Valor });
        var (_, folio, ot) = await AltaPagada(ges, dir);
        var ruta = $"/api/v1/ordenes-trabajo/{ot}";

        var (estado, abierta) = await Pedir(ges, "GET", ruta);
        Assert.Equal(HttpStatusCode.OK, estado);
        Assert.Equal(responsable.Valor, abierta.GetProperty("editor_id").GetInt64());
        Assert.False(string.IsNullOrWhiteSpace(Texto(abierta, "editor")));
        var (_, x, y) = await Manzana();
        var trazo = new { poligonos = new[] { await Rect(x + 5, y + 5, x + 13, y + 13) } };
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(relevo, "PUT", $"{ruta}/trazo", trazo)).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "PUT", $"{ruta}/trazo", trazo)).Estado);

        var reasignacion = new { gestor = nuevo.Valor, motivo = "Cambio de responsable del caso" };
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", $"/api/v1/tramites/{folio}/caso/reasignar", reasignacion)).Estado);
        var (_, reasignada) = await Pedir(relevo, "GET", ruta);
        Assert.Equal(nuevo.Valor, reasignada.GetProperty("editor_id").GetInt64());
        Assert.Single(reasignada.GetProperty("lotes").EnumerateArray());
        var (_, ordenes) = await Pedir(relevo, "GET", "/api/v1/ordenes-trabajo");
        var orden = Assert.Single(ordenes.EnumerateArray(), o => o.GetProperty("id").GetInt64() == ot);
        Assert.StartsWith("Relevo", Texto(orden, "editor"), StringComparison.Ordinal);
        Assert.Equal(responsable.Valor, await Escalar<long>("SELECT editor_id FROM tramites.orden_trabajo WHERE ot_id = @ot", new { ot }));
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(ges, "PUT", $"{ruta}/trazo", trazo)).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(relevo, "PUT", $"{ruta}/trazo", trazo)).Estado);
    }

    [Fact]
    public async Task Pak_19_AltaRuralAsignaSectorYClaveAlAutorizar()
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (_, folio, ot) = await AltaPagada(ges, dir, tipoPredio: "rural");
        var (_, mx, my) = await Manzana();
        var ruta = $"/api/v1/ordenes-trabajo/{ot}";
        var enRegionUrbana = new { poligonos = new[] { await Rect(mx + 45, my + 10, mx + 55, my + 18) } };
        var (_, urbano) = await Pedir(ges, "POST", $"{ruta}/validar", enRegionUrbana);
        Assert.False(urbano.GetProperty("valida").GetBoolean(), urbano.ToString());

        var (x, y) = await BuscarClaroRural();
        var trazo = new { poligonos = new[] { await Rect(x, y, x + 8, y + 8) } };
        var (estado, validacion) = await Pedir(ges, "POST", $"{ruta}/validar", trazo);
        Assert.Equal(HttpStatusCode.OK, estado);
        Assert.True(validacion.GetProperty("valida").GetBoolean(), validacion.ToString());
        Assert.Null(validacion.GetProperty("manzana").GetString());
        var sector = Texto(validacion, "sector_rural");
        Assert.Matches("^9[0-9]{2}$", sector);
        const string consulta = """
            SELECT count(*) FROM cartografia.manzana z
            WHERE ST_Covers(z.geom, ST_Transform(ST_SetSRID(ST_MakePoint(@px, @py), 32615), 4326))
            """;
        var punto = new { px = x + 4, py = y + 4 };
        Assert.Equal(0L, await Escalar<long>(consulta, punto));
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "PUT", $"{ruta}/trazo", trazo)).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", $"{ruta}/enviar")).Estado);
        Assert.Equal(0L, await Escalar<long>(consulta, punto));
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(ges, "POST", $"{ruta}/autorizar")).Estado);
        var (autorizada, detalle) = await Pedir(dir, "POST", $"{ruta}/autorizar");
        Assert.True(autorizada == HttpStatusCode.OK, detalle.ToString());
        Assert.Equal(1L, await Escalar<long>(consulta, punto));
        var clave = await Escalar<string>(
            """
            SELECT p.clave_catastral::text
              FROM tramites.tramite t JOIN tramites.tramite_predio USING (tramite_id)
              JOIN cartografia.predio p USING (predio_id) JOIN cartografia.manzana z USING (manzana_id)
              JOIN cartografia.region r ON r.region_id = z.region_id
             WHERE t.folio = @folio AND p.estado = 'activo' AND r.tipo_zona = 'rural'
               AND z.numero = @sector
               -- El mismo centímetro de margen que el trigger (0067): el exacto falla por redondeo.
               AND ST_CoveredBy(p.geom, ST_Buffer(z.geom::geography, 0.01)::geometry)
            """, new { folio, sector });
        Assert.Equal(sector, ClaveCatastral.Nueva(clave).Valor.Substring(11, 3));
    }

    private static async Task<(double X, double Y)> BuscarClaroRural()
    {
        await using var c = Dueno();
        return await c.QuerySingleAsync<(double, double)>(
            """
            SELECT x::float8, y::float8
              FROM generate_series(329100, 331900, 10) s(x), generate_series(1999100, 2003900, 50) f(y),
                   LATERAL (SELECT ST_Transform(ST_MakeEnvelope(x, y, x + 8, y + 8, 32615), 4326) AS g) e
             WHERE EXISTS (SELECT 1 FROM cartografia.candidato_sector_rural(e.g))
               AND NOT EXISTS (SELECT 1 FROM cartografia.predio p WHERE p.geom && e.g AND ST_Intersects(p.geom, e.g))
             ORDER BY x, y LIMIT 1
            """);
    }

    [Fact]
    public async Task Pak_18_ElEditorProponeLaManzanaMasCercanaAlPuntoDelCiudadano()
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (_, _, ot) = await AltaPagada(ges, dir);
        var (manzana, mx, my) = await Manzana();
        var ruta = $"/api/v1/ordenes-trabajo/{ot}";

        var (_, sinPunto) = await Pedir(ges, "GET", ruta);
        Assert.Equal(JsonValueKind.Null, sinPunto.GetProperty("manzana_cercana").ValueKind);

        await using (var c = Dueno())
        {
            await c.ExecuteAsync(
                """
                UPDATE cartografia.predio SET punto_referencia = ST_Transform(ST_SetSRID(ST_MakePoint(@x, @y), 32615), 4326)
                 WHERE predio_id = (SELECT predio_id FROM tramites.ot_predio WHERE ot_id = @ot)
                """,
                new { x = mx + 25, y = my + 53, ot }); // 3 m al norte; la vecina del norte, si existe, queda a 7 m
        }
        var (estado, conPunto) = await Pedir(ges, "GET", ruta);
        Assert.True(estado == HttpStatusCode.OK, conPunto.ToString());
        var cercana = conPunto.GetProperty("manzana_cercana");
        Assert.Equal(manzana, cercana.GetProperty("id").GetInt64());
        Assert.Equal(3, cercana.GetProperty("distancia_m").GetInt32());
        Assert.Matches("^[0-9]{3}$", Texto(cercana, "numero"));
    }

    [Fact]
    public async Task Pak_19_ElGestorProponeManzanaYRetomaElLoteDespuesDeLaAprobacion()
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (cc, _, ot) = await AltaPagada(ges, dir);
        var (manzana, mx, my) = await Manzana();
        var objetivo = await Escalar<long>("SELECT region_id FROM cartografia.manzana WHERE manzana_id = @manzana", new { manzana });
        var numero = await Escalar<int>(
            """
            SELECT min(n) FROM generate_series(800, 899) n WHERE NOT EXISTS (
                SELECT 1 FROM cartografia.manzana WHERE region_id = @objetivo AND numero = n::text)
            """, new { objetivo });
        var y = await Escalar<double>(
            """
            SELECT y
              FROM generate_series(0, 299) k,
                   LATERAL (SELECT @my + 8 + k * 13 AS y) f,
                   LATERAL (SELECT ST_Transform(ST_MakeEnvelope(@mx + 50.5, y, @mx + 59.5, y + 12, 32615), 4326) AS g) e
             WHERE EXISTS (SELECT 1 FROM cartografia.region r WHERE r.region_id = @objetivo AND ST_CoveredBy(e.g, r.geom))
               AND NOT EXISTS (SELECT 1 FROM cartografia.manzana z WHERE z.geom && e.g AND ST_Intersects(z.geom, e.g))
               AND NOT EXISTS (SELECT 1 FROM cartografia.predio p WHERE p.geom && e.g AND ST_Intersects(p.geom, e.g))
             ORDER BY k LIMIT 1
            """, new { mx, my, objetivo });
        var lote = await Rect(mx + 51, y + 2, mx + 59, y + 10);
        var poligono = await Rect(mx + 50.5, y, mx + 59.5, y + 12);
        var propuesta = new { objetivo, numero, lote, poligono, motivo = "El croquis muestra una manzana por incorporar" };
        var ruta = $"/api/v1/ordenes-trabajo/{ot}";
        var trazo = new { poligonos = new[] { lote } };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(ges, "PUT", $"{ruta}/trazo", trazo)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(cc, "POST", $"{ruta}/propuestas-manzana", propuesta)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(dir, "POST", $"{ruta}/propuestas-manzana", propuesta)).Estado);
        var menor = await Rect(mx + 52, y + 2, mx + 58, y + 10);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Pedir(ges, "POST", $"{ruta}/propuestas-manzana", propuesta with { poligono = menor })).Estado);
        var (creada, detalle) = await Pedir(ges, "POST", $"{ruta}/propuestas-manzana", propuesta);
        Assert.True(creada == HttpStatusCode.OK, detalle.ToString());
        Assert.Equal("en_trazo", Texto(detalle, "estado"));
        Assert.Single(detalle.GetProperty("lotes").EnumerateArray());
        // #490: la orden muestra la propuesta pendiente para no volver a proponer.
        var pendiente = detalle.GetProperty("propuesta_manzana");
        Assert.Contains($"orden {ot}", Texto(pendiente, "descripcion"), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ges, "POST", $"{ruta}/propuestas-manzana", propuesta)).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ges, "POST", $"{ruta}/enviar")).Estado);
        var id = await Escalar<long>(
            "SELECT propuesta_id FROM catalogo.propuesta_valor WHERE datos ->> 'ot_id' = @ot::text", new { ot });
        // #490: el Director ve en el mapa la manzana, el lote y la región antes de decidir.
        var (listada, lista) = await Pedir(dir, "GET", "/api/v1/valores/propuestas?estado=por_autorizar");
        Assert.True(listada == HttpStatusCode.OK, lista.ToString());
        var vista = lista.EnumerateArray().Single(p => p.GetProperty("id").GetInt64() == id);
        Assert.True(vista.GetProperty("poligono").GetArrayLength() >= 4);
        Assert.True(vista.GetProperty("lote").GetArrayLength() >= 4);
        Assert.Equal(objetivo, vista.GetProperty("region_id").GetInt64());
        var (aprobada, valor) = await Pedir(dir, "POST", $"/api/v1/valores/propuestas/{id}/decision", new { decision = "aprueba" });
        Assert.True(aprobada == HttpStatusCode.OK, valor.ToString());
        var (_, actual) = await Pedir(ges, "GET", ruta);
        Assert.True(actual.GetProperty("validacion").GetProperty("valida").GetBoolean(), actual.ToString());
        Assert.Equal(JsonValueKind.Null, actual.GetProperty("propuesta_manzana").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", $"{ruta}/enviar")).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", $"{ruta}/autorizar")).Estado);
    }

    private const string PropuestasManzana = "/api/v1/valores/propuestas-manzana";

    [Theory]
    [InlineData("existente", 332020)]
    [InlineData("ampliar", 331850)]
    [InlineData("nueva", 331700)]
    public async Task Rf_Val_01_ManzanaSinOrdenSeAplicaConSuRegion(string region, int x)
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (manzana, _, _) = await Manzana();
        var objetivo = await Escalar<long>("SELECT region_id FROM cartografia.manzana WHERE manzana_id = @manzana", new { manzana });
        var y = await Escalar<double>(
            """
            SELECT y::float8 FROM generate_series(2002100, 2003900, 20) y,
                   LATERAL (SELECT ST_Transform(ST_MakeEnvelope(@x, y, @x + 15, y + 15, 32615), 4326) AS g) e
             WHERE NOT EXISTS (SELECT 1 FROM cartografia.manzana z WHERE ST_Intersects(z.geom, e.g))
             ORDER BY y LIMIT 1
            """, new { x });
        var poligono = await Rect(x, y, x + 15, y + 15);
        var ruta = FormattableString.Invariant($"/api/v1/valores/regiones-manzana?lon={poligono[0][0]}&lat={poligono[0][1]}");
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(dir, "GET", ruta)).Estado);
        var (consulta, regiones) = await Pedir(ges, "GET", ruta);
        Assert.Equal(HttpStatusCode.OK, consulta);
        var elegida = regiones.EnumerateArray().Single(r => r.GetProperty("id").GetInt64() == objetivo);
        Assert.DoesNotContain(elegida.GetProperty("siguiente_numero").GetInt32(), elegida.GetProperty("ocupados").Deserialize<int[]>()!);
        // Como en AltaSinRegion: del 800 al 899, para no ganarle a Manzana() los números que reparte a las demás pruebas.
        var numero = await Escalar<int>(
            """
            SELECT min(n) FROM generate_series(800, 899) n WHERE NOT EXISTS (
                SELECT 1 FROM cartografia.manzana WHERE region_id = @objetivo AND numero = n::text)
            """, new { objetivo });
        if (region == "ampliar")
        {
            Assert.InRange(elegida.GetProperty("distancia_m").GetInt32(), 1, 1000);
        }
        var propuesta = new { objetivo, numero, region, poligono, motivo = "Manzana sin orden", tipo_zona = "suburbana", nombre_region = "El Prado" };
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(dir, "POST", PropuestasManzana, propuesta)).Estado);
        var (estado, pendiente) = await Pedir(ges, "POST", PropuestasManzana, propuesta);
        Assert.True(estado == HttpStatusCode.Created, pendiente.ToString());
        Assert.Equal("por_autorizar", Texto(pendiente, "estado"));
        var id = pendiente.GetProperty("id").GetInt64();
        Assert.True(await Escalar<bool>(
            """
            SELECT NOT (datos ? 'ot_id') AND NOT EXISTS (
                SELECT 1 FROM cartografia.manzana z WHERE ST_Equals(z.geom, ST_GeomFromGeoJSON(datos ->> 'geojson')))
            FROM catalogo.propuesta_valor WHERE propuesta_id = @id
            """, new { id }));
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ges, "POST", PropuestasManzana, propuesta)).Estado);

        if (region == "existente")
        {
            var otra = propuesta with { poligono = await Rect(x + 20, y, x + 30, y + 10) };
            Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ges, "POST", PropuestasManzana, otra)).Estado);
        }
        var (decision, aprobada) = await Pedir(dir, "POST", $"/api/v1/valores/propuestas/{id}/decision", new { decision = "aprueba" });
        Assert.True(decision == HttpStatusCode.OK, aprobada.ToString());
        Assert.Equal("aprobada", Texto(aprobada, "estado"));
        Assert.True(await Escalar<bool>(
            """
            SELECT ST_Equals(z.geom, ST_GeomFromGeoJSON(v.datos ->> 'geojson')) AND ST_Covers(r.geom, z.geom)
               AND CASE WHEN @region = 'nueva' THEN r.region_id <> @objetivo AND r.nombre = 'El Prado'
                        AND r.tipo_zona = 'suburbana' AND z.numero = '001'
                   ELSE r.region_id = @objetivo AND z.numero::int = @numero
                        AND (v.datos ? 'region_anterior') = (@region = 'ampliar') END
              FROM catalogo.propuesta_valor v JOIN cartografia.region r ON r.region_id = (v.datos ->> 'region_id')::bigint
              JOIN cartografia.manzana z ON z.region_id = r.region_id AND z.numero = v.datos ->> 'numero'
             WHERE v.propuesta_id = @id
            """, new { id, objetivo, numero, region }));
    }

    [Fact]
    public async Task Rf_Val_01_ManzanaSinOrdenRechazaTraslapeNumeroOcupadoYRegionLejana()
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (manzana, x, y) = await Manzana();
        var objetivo = await Escalar<long>("SELECT region_id FROM cartografia.manzana WHERE manzana_id = @manzana", new { manzana });
        var numero = await Escalar<int>(
            """
            SELECT min(n) FROM generate_series(800, 899) n WHERE NOT EXISTS (
                SELECT 1 FROM cartografia.manzana WHERE region_id = @objetivo AND numero = n::text)
            """, new { objetivo });
        var propuesta = new { objetivo, numero, region = "existente", poligono = await Rect(x + 5, y + 5, x + 20, y + 20), motivo = "Verificar límites" };
        var (estado, error) = await Pedir(ges, "POST", PropuestasManzana, propuesta);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, estado);
        Assert.Equal("Se encima con otra manzana", Texto(error.GetProperty("campos"), "poligono"));

        var v = propuesta.poligono;
        var cruzada = propuesta with { poligono = new[] { v[0], v[2], v[1], v[3] } };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(ges, "POST", PropuestasManzana, cruzada)).Estado);
        var lejos = propuesta with { region = "ampliar", poligono = await Rect(330100, 2003200, 330115, 2003215) };
        var (rechazo, problema) = await Pedir(ges, "POST", PropuestasManzana, lejos);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rechazo);
        Assert.Contains("más de 1 km", Texto(problema.GetProperty("campos"), "poligono"), StringComparison.Ordinal);

        var fuera = lejos with { poligono = await Rect(335000, 2003200, 335015, 2003215) };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(ges, "POST", PropuestasManzana, fuera)).Estado);
        var libre = propuesta with { poligono = await Rect(332050, 2003000, 332060, 2003010) };
        // Del 800 al 899, como los demás: un número más alto se lo puede tocar a Manzana() en otra prueba.
        var ocupada = libre with { numero = numero + 1 };
        await Escenario.Sql(
            """
            INSERT INTO cartografia.manzana (region_id, numero, geom)
            VALUES (@objetivo, @ocupado::text, ST_Multi(ST_Transform(ST_MakeEnvelope(332070, 2003000, 332080, 2003010, 32615), 4326)))
            ON CONFLICT (region_id, numero) DO NOTHING
            """, new { objetivo, ocupado = numero + 1 });
        var (ocupado, mensaje) = await Pedir(ges, "POST", PropuestasManzana, ocupada);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, ocupado);
        Assert.Contains("ese número", Texto(mensaje.GetProperty("campos"), "poligono"), StringComparison.Ordinal);
    }

    // Al oeste de la región de Manzana(), en una casilla aún sin cartografía.
    private async Task<(HttpClient Ges, HttpClient Dir, long Ot, SolicitudManzanaOt Solicitud)> AltaSinRegion(string region, bool encimada = false)
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (_, _, ot) = await AltaPagada(ges, dir);
        var (manzana, _, _) = await Manzana();
        var objetivo = await Escalar<long>("SELECT region_id FROM cartografia.manzana WHERE manzana_id = @manzana", new { manzana });
        var numero = await Escalar<int>(
            """
            SELECT min(n) FROM generate_series(800, 899) n WHERE NOT EXISTS (
                SELECT 1 FROM cartografia.manzana WHERE region_id = @objetivo AND numero = n::text)
            """, new { objetivo });
        var y = await Escalar<double>(
            """
            SELECT y::float8 FROM generate_series(2002100, 2003900, 20) y,
                   LATERAL (SELECT ST_Transform(ST_MakeEnvelope(331950, y, 331965, y + 15, 32615), 4326) AS g) e
             WHERE NOT EXISTS (SELECT 1 FROM cartografia.region r WHERE ST_Intersects(r.geom, e.g))
               AND NOT EXISTS (SELECT 1 FROM cartografia.predio p WHERE ST_Intersects(p.geom, e.g))
             ORDER BY y LIMIT 1
            """);
        var lote = await Rect(331952, y + 2, 331960, y + 10);
        var poligono = await Rect(331950, y, encimada ? 332010 : 331965, y + 15);
        return (ges, dir, ot, new SolicitudManzanaOt(objetivo, numero, lote, poligono, "Manzana sin cobertura", region, "suburbana", "  Los Pinos  "));
    }

    private static async Task<long> ProponerRegion(HttpClient ges, long ot, SolicitudManzanaOt solicitud)
    {
        var (estado, detalle) = await Pedir(ges, "POST", $"/api/v1/ordenes-trabajo/{ot}/propuestas-manzana", JsonSerializer.SerializeToElement(solicitud, Json.Opciones));
        Assert.True(estado == HttpStatusCode.OK, detalle.ToString());
        return detalle.GetProperty("propuesta_manzana").GetProperty("id").GetInt64();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rf_Val_01_AmpliacionYManzanaSeAplicanJuntas(bool numeroOcupadoAlAprobar)
    {
        var (ges, dir, ot, solicitud) = await AltaSinRegion("ampliar");
        var id = await ProponerRegion(ges, ot, solicitud);
        var region = solicitud.Objetivo;
        var anterior = await Escalar<string>("SELECT ST_AsGeoJSON(geom) FROM cartografia.region WHERE region_id = @region", new { region });
        if (numeroOcupadoAlAprobar)
        {
            // Otra manzana obtuvo ese número después de proponer. El conflicto ocurre después del UPDATE de región.
            await Escenario.Sql(
                """
                INSERT INTO cartografia.manzana (region_id, numero, geom)
                VALUES (@region, @numero::text, ST_Multi(ST_Transform(ST_MakeEnvelope(333950, 2002100, 333965, 2002115, 32615), 4326)))
                """, new { region, numero = solicitud.Numero });
        }
        var (estado, valor) = await Pedir(dir, "POST", $"/api/v1/valores/propuestas/{id}/decision", new { decision = "aprueba" });
        if (numeroOcupadoAlAprobar)
        {
            Assert.Equal(HttpStatusCode.Conflict, estado);
            Assert.Equal("Esa región ya tiene una manzana con ese número", Texto(valor, "detail"));
            Assert.Equal(anterior, await Escalar<string>("SELECT ST_AsGeoJSON(geom) FROM cartografia.region WHERE region_id = @region", new { region }));
            Assert.Equal("por_autorizar", await Escalar<string>("SELECT estado FROM catalogo.propuesta_valor WHERE propuesta_id = @id", new { id }));
            return;
        }
        Assert.True(estado == HttpStatusCode.OK, valor.ToString());
        Assert.True(await Escalar<bool>(
            """
            SELECT v.datos ->> 'region_anterior' = @anterior AND ST_Covers(r.geom, z.geom)
              FROM catalogo.propuesta_valor v JOIN cartografia.region r ON r.region_id = @region
              JOIN cartografia.manzana z ON z.region_id = r.region_id AND z.numero = @numero::text
             WHERE v.propuesta_id = @id
            """, new { id, anterior, region, numero = solicitud.Numero }));
    }

    [Theory]
    [InlineData("aprueba")]
    [InlineData("rechaza")]
    public async Task Rf_Val_01_RegionNuevaSoloSeCreaAlAprobarLaManzana(string decision)
    {
        var (ges, dir, ot, solicitud) = await AltaSinRegion("nueva");
        var antes = await Escalar<long>("SELECT count(*) FROM cartografia.region");
        var id = await ProponerRegion(ges, ot, solicitud with { Numero = 0 });
        var (_, lista) = await Pedir(dir, "GET", "/api/v1/valores/propuestas?estado=por_autorizar");
        var pendiente = lista.EnumerateArray().Single(p => p.GetProperty("id").GetInt64() == id);
        Assert.Equal(JsonValueKind.Null, pendiente.GetProperty("region_id").ValueKind);
        Assert.Equal(0, pendiente.GetProperty("afectados").GetInt32());
        Assert.Equal(antes, await Escalar<long>("SELECT count(*) FROM cartografia.region"));
        var (estado, valor) = await Pedir(dir, "POST", $"/api/v1/valores/propuestas/{id}/decision", new { decision, motivo = "Revisión del plano" });
        Assert.True(estado == HttpStatusCode.OK, valor.ToString());
        if (decision == "rechaza")
        {
            Assert.Equal("rechazada", Texto(valor, "estado"));
            Assert.Equal(antes, await Escalar<long>("SELECT count(*) FROM cartografia.region"));
            return;
        }
        var region = valor.GetProperty("region_id").GetInt64();
        Assert.True(await Escalar<bool>(
            """
            SELECT r.zona = '09' AND r.numero <> '00' AND r.tipo_zona = 'suburbana' AND r.nombre = 'Los Pinos'
                   AND v.datos ->> 'region_creada' = r.zona || '-' || r.numero AND ST_Equals(r.geom, z.geom)
              FROM catalogo.propuesta_valor v JOIN cartografia.region r ON r.region_id = @region
              JOIN cartografia.manzana z ON z.region_id = r.region_id AND z.numero = '001'
             WHERE v.propuesta_id = @id
            """, new { id, region }));
    }

    [Fact]
    public async Task Rf_Val_01_RegionNuevaNoPuedeEncimarseConOtra()
    {
        // El lote sigue libre, pero el borde este de la manzana cruza la región de referencia.
        var (ges, _, ot, solicitud) = await AltaSinRegion("nueva", encimada: true);
        var (estado, problema) = await Pedir(ges, "POST", $"/api/v1/ordenes-trabajo/{ot}/propuestas-manzana", JsonSerializer.SerializeToElement(solicitud, Json.Opciones));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, estado);
        Assert.Equal("La manzana se encima con otra región", Texto(problema.GetProperty("campos"), "poligono"));
    }

    /// <summary>#490: la región de la manzana propuesta se sugiere sola: primero la que contiene el punto, con su siguiente número libre.</summary>
    [Fact]
    public async Task Pak_24_LasRegionesDeLaManzanaVanDeLaMasCercanaYTraenElSiguienteNumero()
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (cc, _, ot) = await AltaPagada(ges, dir);
        var (manzana, mx, my) = await Manzana();
        var region = await Escalar<long>("SELECT region_id FROM cartografia.manzana WHERE manzana_id = @manzana", new { manzana });
        var lon = await Escalar<double>("SELECT ST_X(ST_Transform(ST_SetSRID(ST_MakePoint(@mx + 1, @my + 1), 32615), 4326))", new { mx, my });
        var lat = await Escalar<double>("SELECT ST_Y(ST_Transform(ST_SetSRID(ST_MakePoint(@mx + 1, @my + 1), 32615), 4326))", new { mx, my });
        var maximo = await Escalar<int>(
            "SELECT coalesce(max(numero::int), 0) FROM cartografia.manzana WHERE region_id = @region AND numero ~ '^[0-9]{1,3}$'", new { region });
        var ruta = string.Create(CultureInfo.InvariantCulture, $"/api/v1/ordenes-trabajo/{ot}/regiones-manzana?lon={lon}&lat={lat}");

        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(cc, "GET", ruta)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(dir, "GET", ruta)).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Pedir(ges, "GET", $"/api/v1/ordenes-trabajo/{ot}/regiones-manzana?lon=-94.5&lat=91")).Estado);
        var (estado, cuerpo) = await Pedir(ges, "GET", ruta);
        Assert.True(estado == HttpStatusCode.OK, cuerpo.ToString());
        var regiones = cuerpo.EnumerateArray().ToList();
        Assert.Equal(await Escalar<int>("SELECT count(*)::int FROM cartografia.region"), regiones.Count);
        var primera = regiones[0];
        Assert.Equal(region, primera.GetProperty("id").GetInt64());
        Assert.Equal(0, primera.GetProperty("distancia_m").GetInt32());
        Assert.StartsWith("Región ", Texto(primera, "nombre"), StringComparison.Ordinal);
        if (maximo < 999)
        {
            Assert.Equal(maximo + 1, primera.GetProperty("siguiente_numero").GetInt32());
        }
        var ocupados = primera.GetProperty("ocupados").EnumerateArray().Select(n => n.GetInt32()).ToList();
        Assert.Equal(ocupados.Order(), ocupados);
        if (maximo > 0)
        {
            Assert.Contains(maximo, ocupados);
        }
        var distancias = regiones.Select(r => r.GetProperty("distancia_m").GetInt32()).ToList();
        Assert.Equal(distancias.Order(), distancias);
    }

    /// <summary>RF-MOV-08: si mide más de lo pagado, la diferencia se propone, se autoriza y se paga antes de activar.</summary>
    [Theory]
    [InlineData("64", "300.00", "400.00")]
    [InlineData("1250", "150.00", "250.00")]
    [InlineData("", "300.00", "400.00")] // #1139: no declaró la superficie; pagó solo el plano base.
    public async Task Rf_Mov_08_SeCobraLaDiferenciaSiMideMas(string declarada, string primeraDiferencia, string diferenciaCorregida)
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (cc, folio, ot) = await AltaPagada(ges, dir, superficie: declarada);
        var (_, mx, my) = await Manzana();
        var grande = await Rect(mx + 2, my + 2, mx + 42, my + 42); // 1,600 m²: 6 bloques de 100 sobre los 1,000
        string Ruta(string s) => $"/api/v1/ordenes-trabajo/{ot}{s}";
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "PUT", Ruta("/trazo"), new { poligonos = new[] { grande } })).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", Ruta("/enviar"))).Estado);
        var cobros = $"/api/v1/tramites/{folio}/cobros";
        var vista = (await Pedir(dir, "GET", cobros)).Cuerpo;
        var p = vista.GetProperty("propuesta");
        Assert.Equal(("por_autorizar", primeraDiferencia), (Texto(p, "estado"), Texto(p, "monto")));
        // #490: el Director tiene a la mano el trazo, y el detector avisa (sin bloquear) que el lote no mide lo de la escritura.
        // Los bloques sí cuadran con el trazo, así que de eso no avisa.
        Assert.Equal(ot.ToString(), vista.GetProperty("ot_id").GetRawText());
        if (declarada.Length == 0)
        {
            Assert.Empty(vista.GetProperty("avisos").EnumerateArray());
        }
        else
        {
            var aviso = Assert.Single(vista.GetProperty("avisos").EnumerateArray());
            Assert.Equal("superficie", Texto(aviso, "clave"));
            Assert.Contains("1,600.00 m²", Texto(aviso, "mensaje"), StringComparison.Ordinal);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", Ruta("/autorizar"))).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", $"{cobros}/decision", new { decision = "rechaza", motivo = "no procede" })).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", $"{cobros}/decision", new { decision = "autoriza" })).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", Ruta("/autorizar"))).Estado);
        // #490: el solicitante ve por qué se le cobra la diferencia, y el correo se lo dice sin cifras.
        var explicacion = Texto((await Pedir(cc, "GET", $"/api/v1/tramites/{folio}/pago")).Cuerpo, "explicacion");
        Assert.Contains(declarada.Length == 0 ? "tiene 1,600 m². El plano" : $"tiene 1,600 m²; tu escritura dice {(declarada == "64" ? "64" : "1,250")} m²", explicacion, StringComparison.Ordinal);
        Assert.Contains($"se cobran {(declarada == "1250" ? 3 : 6)} bloques más", explicacion, StringComparison.Ordinal);
        await Escalar<int>("UPDATE seguridad.usuario SET correo_verificado_en = now() WHERE usuario_id = (SELECT solicitante_id FROM tramites.tramite WHERE folio = @folio) RETURNING 1", new { folio });
        var correos = new CorreosEnMemoria();
        var tramiteId = await Escalar<long>("SELECT tramite_id FROM tramites.tramite WHERE folio = @folio", new { folio });
        await new ManejadorAvisarTramite(api.Fuente, correos, api.Services.GetRequiredService<Configuracion>())
            .Ejecutar(new AvisarTramite(new TramiteId(tramiteId), Core.Tramites.EstadoTramite.PorPagar), CancellationToken.None);
        var correo = Assert.Single(correos.Enviados);
        Assert.Equal($"Falta pagar una diferencia · {folio}", correo.Asunto);
        Assert.DoesNotContain("1,600", correo.Texto, StringComparison.Ordinal);
        // Regresado y corregido: la diferencia sin pagar se sustituye por la del trazo nuevo.
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", Ruta("/regresar"), new { motivo = "Ajusta el fondo" })).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "PUT", Ruta("/trazo"), new { poligonos = new[] { await Rect(mx + 2, my + 2, mx + 46, my + 42) } })).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", Ruta("/enviar"))).Estado);
        Assert.Equal(diferenciaCorregida, Texto((await Pedir(dir, "GET", cobros)).Cuerpo.GetProperty("propuesta"), "monto"));
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", $"{cobros}/decision", new { decision = "autoriza" })).Estado);
        await Pagar(cc, folio);
        Assert.Equal("por_autorizar", Texto((await Pedir(cc, "GET", $"/api/v1/tramites/{folio}")).Cuerpo, "estado"));
        Assert.Equal(1L, await Escalar<long>("SELECT count(*) FROM tramites.orden_trabajo JOIN tramites.tramite USING (tramite_id) WHERE folio = @folio", new { folio }));
        var (e, d) = await Pedir(dir, "POST", Ruta("/autorizar"));
        Assert.True((e, Texto(d, "estado")) == (HttpStatusCode.OK, "cerrada"), d.ToString());
        if (declarada.Length == 0)
        {
            // Queda la superficie del trazo, sin decir que la declaró el ciudadano.
            Assert.True(await Escalar<bool>(
                """
                SELECT p.superficie_m2 = p.superficie_calc_m2 AND p.superficie_medida FROM tramites.tramite t
                  JOIN tramites.tramite_predio USING (tramite_id) JOIN cartografia.predio p USING (predio_id) WHERE t.folio = @folio
                """,
                new { folio }));
            var (_, detalle) = await Pedir(cc, "GET", $"/api/v1/tramites/{folio}");
            Assert.Equal(JsonValueKind.Null, detalle.GetProperty("alta").GetProperty("superficie_m2").ValueKind);
        }
    }

    /// <summary>#490 (RF-MOV-08): la diferencia se paga en 15 días hábiles; si no, el alta vence sin devolución.</summary>
    [Fact]
    public async Task Pak_24_SiNoPagaLaDiferenciaEnSuPlazoElAltaVence()
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (cc, folio, ot) = await AltaPagada(ges, dir, superficie: "64");
        var (_, mx, my) = await Manzana();
        string Ruta(string s) => $"/api/v1/ordenes-trabajo/{ot}{s}";
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "PUT", Ruta("/trazo"), new { poligonos = new[] { await Rect(mx + 2, my + 2, mx + 42, my + 42) } })).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", Ruta("/enviar"))).Estado);

        // #1037: la diferencia por autorizar le llega al Director en la campana hasta que abre el trámite; el Gestor no la ve.
        JsonElement? CobroDe(JsonElement l) => l.EnumerateArray().Where(c => Texto(c, "folio") == folio).Cast<JsonElement?>().SingleOrDefault();
        var (ec, cobrosDir) = await Pedir(dir, "GET", "/api/v1/casos/cobros-por-autorizar");
        Assert.Equal(HttpStatusCode.OK, ec);
        Assert.False(Assert.NotNull(CobroDe(cobrosDir)).GetProperty("leido").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(ges, "GET", "/api/v1/casos/cobros-por-autorizar")).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir(dir, "POST", $"/api/v1/tramites/{folio}/avisos/leido")).Estado);
        (_, cobrosDir) = await Pedir(dir, "GET", "/api/v1/casos/cobros-por-autorizar");
        Assert.True(Assert.NotNull(CobroDe(cobrosDir)).GetProperty("leido").GetBoolean());

        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", $"/api/v1/tramites/{folio}/cobros/decision", new { decision = "autoriza" })).Estado);
        (_, cobrosDir) = await Pedir(dir, "GET", "/api/v1/casos/cobros-por-autorizar");
        Assert.Null(CobroDe(cobrosDir));

        // El plazo es de 15 días hábiles (más de 14 días naturales), no las 72 h de una orden normal, y queda programado.
        var limite = await Escalar<DateTime>(
            "SELECT o.fecha_limite FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio ORDER BY o.orden_pago_id DESC LIMIT 1", new { folio });
        Assert.True(limite > DateTime.UtcNow.AddDays(14), limite.ToString("O", CultureInfo.InvariantCulture));
        var tramiteId = await Escalar<long>("SELECT tramite_id FROM tramites.tramite WHERE folio = @folio", new { folio });
        Assert.Equal(1L, await Escalar<long>(
            "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'vencer_diferencia' AND (payload ->> 'tramite_id')::bigint = @tramiteId", new { tramiteId }));
        var vencer = new ManejadorVencerDiferencia(api.Services.GetRequiredService<PgSistema>(), api.Services.GetRequiredService<IReloj>());

        // Antes del límite no hace nada.
        await vencer.Ejecutar(new VencerDiferencia(new TramiteId(tramiteId)), CancellationToken.None);
        Assert.Equal("por_autorizar", Texto((await Pedir(cc, "GET", $"/api/v1/tramites/{folio}")).Cuerpo, "estado"));

        // Pasado el límite sin pagar: vence, no se puede pagar y se cancelan la orden de trabajo y el borrador.
        await Escalar<int>(
            "UPDATE pagos.orden_pago SET fecha_limite = now() - interval '1 minute' WHERE tramite_id = @tramiteId AND estado = 'pendiente' RETURNING 1", new { tramiteId });
        using (var req = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/tramites/{folio}/pagos")) { Content = JsonContent.Create(new { metodo = "bank_account" }) })
        {
            req.Headers.Add("Idempotency-Key", Guid.CreateVersion7().ToString());
            var (e, c) = await Leer(await cc.SendAsync(req));
            Assert.True(e == HttpStatusCode.Conflict && c.ToString().Contains("Venció el plazo de 15 días hábiles", StringComparison.Ordinal), c.ToString());
        }
        await vencer.Ejecutar(new VencerDiferencia(new TramiteId(tramiteId)), CancellationToken.None);
        Assert.Equal("vencido", Texto((await Pedir(cc, "GET", $"/api/v1/tramites/{folio}")).Cuerpo, "estado"));
        Assert.Equal("cancelada", await Escalar<string>("SELECT estado::text FROM tramites.orden_trabajo WHERE ot_id = @ot", new { ot }));
        Assert.Equal(0L, await Escalar<long>(
            "SELECT count(*) FROM tramites.tramite_predio tp JOIN cartografia.predio p USING (predio_id) WHERE tp.tramite_id = @tramiteId AND p.estado = 'en_tramite'", new { tramiteId }));
        // Sin devolución: el pago del plano sigue completado y nadie pidió devolverlo.
        Assert.Equal(0L, await Escalar<long>(
            "SELECT count(*) FROM pagos.pago p JOIN pagos.orden_pago o USING (orden_pago_id) WHERE o.tramite_id = @tramiteId AND (p.estado <> 'completed' OR p.devolucion_pedida_en IS NOT NULL)", new { tramiteId }));
    }

    /// <summary>Calle del catálogo con un tramo recto entre dos puntos UTM 15N.</summary>
    private static async Task<long> Calle(string nombre, double x0, double y0, double x1, double y1) => await Escalar<long>(
        """
        WITH c AS (INSERT INTO cartografia.calle (codigo_calle, tipo_vialidad, nombre)
                   VALUES (@codigo, 'Calle', @nombre) RETURNING calle_id)
        INSERT INTO cartografia.tramo_calle (calle_id, geom)
        SELECT calle_id, ST_Transform(ST_SetSRID(ST_MakeLine(ST_MakePoint(@x0, @y0), ST_MakePoint(@x1, @y1)), 32615), 4326) FROM c
        RETURNING calle_id
        """,
        new { codigo = $"P{Guid.CreateVersion7():N}", nombre, x0, y0, x1, y1 });

    /// <summary>
    /// El alta llena sola la manzana del punto: la que lo contiene o, si cayó en la calle, la que queda a 15 m o menos.
    /// Más lejos no hay manzana (404) y fuera del municipio es un error de validación.
    /// </summary>
    [Fact]
    public async Task LaManzanaDelAltaSaleDelPunto()
    {
        var (id, x, y) = await Manzana();
        var numero = await Escalar<string>("SELECT numero::text FROM cartografia.manzana WHERE manzana_id = @id", new { id });
        var dentro = (await Rect(x + 25, y + 25, x + 26, y + 26))[0];
        var enLaCalle = (await Rect(x + 52, y + 25, x + 52.5, y + 25.5))[0];
        // Fuera de la cuadrícula de manzanas de prueba (que deja 10 m entre una y otra).
        var lejos = (await Rect(329050, 2003900, 329051, 2003901))[0];

        using var anonimo = api.CreateClient();
        string EnPunto(double[] p) => string.Create(CultureInfo.InvariantCulture, $"/api/v1/manzanas/en-punto?lng={p[0]}&lat={p[1]}");
        var (estado, manzana) = await Pedir(anonimo, "GET", EnPunto(dentro));
        Assert.Equal(HttpStatusCode.OK, estado);
        Assert.Equal(numero, Texto(manzana, "numero"));
        Assert.Equal(numero, Texto((await Pedir(anonimo, "GET", EnPunto(enLaCalle))).Cuerpo, "numero"));
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir(anonimo, "GET", EnPunto(lejos))).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(anonimo, "GET", "/api/v1/manzanas/en-punto?lng=0&lat=0")).Estado);
    }

    /// <summary>
    /// RF-MOV-01: la colonia del alta sale del punto que marca el ciudadano. Si elige otra que no le queda cerca, se le
    /// dice cuál es; en la orilla (50 m o menos) se respeta la que eligió. Las dos colonias van en una franja al oeste
    /// donde ninguna otra prueba marca puntos.
    /// </summary>
    [Fact]
    public async Task Rf_Mov_01_LaColoniaDelAltaSaleDelPuntoYNoSeContradice()
    {
        await LimiteConFranjaDePruebas();
        var sufijo = Guid.CreateVersion7().ToString("N")[^6..];
        Task<long> ColoniaEn(double x0, double y0, double x1, double y1, string nombre) => Escalar<long>(
            """
            INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
            VALUES (@nombre, 'colonia', '96400', ST_Multi(ST_Transform(ST_MakeEnvelope(@x0, @y0, @x1, @y1, 32615), 4326)))
            RETURNING colonia_id
            """,
            new { nombre, x0, y0, x1, y1 });
        var y = 2001000 + (Random.Shared.Next(0, 60) * 40);
        var a = await ColoniaEn(329100, y, 329400, y + 30, $"Norte {sufijo}");
        var b = await ColoniaEn(329500, y, 329800, y + 30, $"Sur {sufijo}");
        var enA = (await Rect(329250, y + 15, 329251, y + 16))[0];
        var orillaDeA = (await Rect(329430, y + 15, 329431, y + 16))[0];
        var lejos = (await Rect(329050, 2003900, 329051, 2003901))[0];

        using var anonimo = api.CreateClient();
        string EnPunto(double[] p) => string.Create(CultureInfo.InvariantCulture, $"/api/v1/colonias/en-punto?lng={p[0]}&lat={p[1]}");
        var (estado, colonia) = await Pedir(anonimo, "GET", EnPunto(enA));
        Assert.Equal(HttpStatusCode.OK, estado);
        Assert.Equal(a, colonia.GetProperty("id").GetInt64());
        Assert.Equal($"Norte {sufijo}", Texto(colonia, "nombre"));
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir(anonimo, "GET", EnPunto(lejos))).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(anonimo, "GET", "/api/v1/colonias/en-punto?lng=0&lat=0")).Estado);

        var (cc, _, _) = await Con(api, Rol.Ciudadano);
        object Alta(long? coloniaId, double[]? punto) =>
            new { tipo_predio = "urbano", superficie_m2 = "64", colonia_id = coloniaId, domicilio = $"Calle {sufijo} 12", punto };

        // Sin colonia, sale del punto.
        var (creada, tramite) = await Pedir(cc, "POST", "/api/v1/tramites/alta", Alta(null, enA));
        Assert.True(creada == HttpStatusCode.Created, tramite.ToString());
        Assert.Equal(a, await Escalar<long>(
            """
            SELECT p.colonia_id FROM tramites.tramite t JOIN tramites.tramite_predio tp USING (tramite_id)
              JOIN cartografia.predio p USING (predio_id) WHERE t.folio = @folio
            """,
            new { folio = Texto(tramite, "folio") }));
        // #774: quien lo pidió ve en el detalle lo que declaró.
        var (vista, detalle) = await Pedir(cc, "GET", $"/api/v1/tramites/{Texto(tramite, "folio")}");
        Assert.True(vista == HttpStatusCode.OK, detalle.ToString());
        var alta = detalle.GetProperty("alta");
        Assert.Equal($"Norte {sufijo}", Texto(alta, "colonia"));
        Assert.Equal($"Calle {sufijo} 12", Texto(alta, "domicilio"));
        Assert.Equal("urbano", Texto(alta, "tipo_predio"));
        Assert.Equal("64.00", Texto(alta, "superficie_m2"));
        Assert.True(alta.GetProperty("con_punto").GetBoolean());

        // Otra colonia que no le queda cerca: 422 en el punto, con el nombre de la suya.
        var (otra, error) = await Pedir(cc, "POST", "/api/v1/tramites/alta", Alta(b, enA));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, otra);
        Assert.Contains($"Norte {sufijo}", Texto(error.GetProperty("campos"), "punto"), StringComparison.Ordinal);

        // En la orilla (30 m fuera de A, 70 m de B) se respeta la que eligió.
        Assert.Equal(HttpStatusCode.Created, (await Pedir(cc, "POST", "/api/v1/tramites/alta", Alta(a, orillaDeA))).Estado);

        // Ni colonia ni punto: se pide la colonia. #1139: con un punto que no cae en ninguna, la colonia queda por definir.
        var (sinNada, e1) = await Pedir(cc, "POST", "/api/v1/tramites/alta", Alta(null, null));
        Assert.True(sinNada == HttpStatusCode.UnprocessableEntity && e1.GetProperty("campos").TryGetProperty("colonia_id", out _), e1.ToString());
        var (sinColonia, porDefinir) = await Pedir(cc, "POST", "/api/v1/tramites/alta", Alta(null, lejos));
        Assert.True(sinColonia == HttpStatusCode.Created, porDefinir.ToString());
        Assert.Equal(JsonValueKind.Null, porDefinir.GetProperty("alta").GetProperty("colonia").ValueKind);
    }

    /// <summary>#1139: en el mar o en otro municipio no se pide el alta, aunque el punto caiga en el rectángulo del mapa.</summary>
    [Theory]
    [InlineData(-94.45, 18.165, false)] // mar, frente al malecón
    [InlineData(-94.40, 18.07, false)] // Nanchital
    [InlineData(-94.30, 18.09, true)] // zona rural de Coatzacoalcos, sin colonia
    public async Task Rf_Mov_01_ElPuntoDelAltaVaDentroDelMunicipio(double lng, double lat, bool dentro)
    {
        var (cc, _, _) = await Con(api, Rol.Ciudadano);
        var (consulta, _) = await Pedir(cc, "GET", string.Create(CultureInfo.InvariantCulture, $"/api/v1/colonias/en-punto?lng={lng}&lat={lat}"));
        Assert.Equal(dentro ? HttpStatusCode.NotFound : HttpStatusCode.UnprocessableEntity, consulta);
        var colonia = dentro ? (long?)null : await Colonia();
        var alta = new { tipo_predio = "rural", colonia_id = colonia, domicilio = "Camino vecinal S/N", punto = new[] { lng, lat } };
        var (e, t) = await Pedir(cc, "POST", "/api/v1/tramites/alta", alta);
        if (!dentro)
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, e);
            Assert.Contains("fuera del municipio", Texto(t.GetProperty("campos"), "punto"), StringComparison.Ordinal);
            return;
        }
        Assert.True(e == HttpStatusCode.Created, t.ToString());
        Assert.Equal(JsonValueKind.Null, t.GetProperty("alta").GetProperty("superficie_m2").ValueKind);
        // #1130: sin superficie ni colonia también se reconoce la solicitud repetida.
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(cc, "POST", "/api/v1/tramites/alta", alta)).Estado);
        // «Mis predios» la muestra sin inventar una superficie.
        var (lista, predios) = await Pedir(cc, "GET", "/api/v1/predios/mios");
        Assert.True(lista == HttpStatusCode.OK, predios.ToString());
        Assert.All(predios.EnumerateArray(), p => Assert.Equal(JsonValueKind.Null, p.GetProperty("superficie_m2").ValueKind));
    }

    /// <summary>#506: la calle del alta sale del catálogo cercano y el Gestor ve si coincide con la del trazo.</summary>
    [Fact]
    public async Task Pak_506_LaCalleDelAltaSaleDelCatalogoYElGestorVeSiCoincide()
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        await LimiteConFranjaDePruebas();
        var (_, mx, my) = await Manzana();
        var sufijo = Guid.CreateVersion7().ToString("N")[^6..];
        // Una calle sobre el frente sur del lote, otra a 30 m al norte y otra a varios kilómetros.
        var frente = await Calle($"Frente {sufijo}", mx - 10, my + 2, mx + 60, my + 2);
        var fondo = await Calle($"Fondo {sufijo}", mx - 10, my + 75, mx + 60, my + 75);
        var lejana = await Calle($"Lejana {sufijo}", mx - 3000, my + 3000, mx - 2900, my + 3000);
        var punto = (await Rect(mx + 20, my + 20, mx + 21, my + 21))[0];

        using var anonimo = api.CreateClient();
        var (consulta, calles) = await Pedir(anonimo, "GET", string.Create(CultureInfo.InvariantCulture, $"/api/v1/calles/cercanas?lng={punto[0]}&lat={punto[1]}"));
        Assert.Equal(HttpStatusCode.OK, consulta);
        var ids = calles.EnumerateArray().Select(c => c.GetProperty("id").GetInt64()).ToList();
        Assert.True(ids.IndexOf(frente) is >= 0 and var i && i < ids.IndexOf(fondo), calles.ToString());
        Assert.DoesNotContain(lejana, ids);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(anonimo, "GET", "/api/v1/calles/cercanas?lng=0&lat=0")).Estado);

        // La calle tiene que estar cerca del punto; las «entre calles», dos como máximo y distintas de la propia.
        var (cc, _, _) = await Con(api, Rol.Ciudadano);
        var colonia = await Colonia();
        var (lejos, error) = await Pedir(cc, "POST", "/api/v1/tramites/alta",
            new { tipo_predio = "urbano", superficie_m2 = "64", colonia_id = colonia, domicilio = "Calle Prueba 12", punto, calle_id = lejana });
        Assert.True(lejos == HttpStatusCode.UnprocessableEntity && error.ToString().Contains("calle_id", StringComparison.Ordinal), error.ToString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(cc, "POST", "/api/v1/tramites/alta",
            new { tipo_predio = "urbano", superficie_m2 = "64", colonia_id = colonia, domicilio = "Calle Prueba 12", calle_id = frente, entre_calles = new[] { frente } })).Estado);

        // Declara la calle del fondo; el trazo da a la del frente: el Gestor ve que no coinciden.
        var (_, _, ot) = await AltaPagada(ges, dir, calleId: fondo, entreCalles: [frente]);
        string Ruta(string s) => $"/api/v1/ordenes-trabajo/{ot}{s}";
        var (_, sinTrazo) = await Pedir(ges, "GET", Ruta(""));
        var declarada = sinTrazo.GetProperty("calle_declarada");
        Assert.Equal($"Fondo {sufijo}", Texto(declarada, "calle"));
        Assert.Equal([$"Frente {sufijo}"], declarada.GetProperty("entre_calles").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(JsonValueKind.Null, declarada.GetProperty("coincide").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "PUT", Ruta("/trazo"), new { poligonos = new[] { await Rect(mx + 2, my + 2, mx + 42, my + 42) } })).Estado);
        var (_, conTrazo) = await Pedir(ges, "GET", Ruta(""));
        declarada = conTrazo.GetProperty("calle_declarada");
        Assert.Equal($"Frente {sufijo}", Texto(declarada, "calle_del_trazo"));
        Assert.False(declarada.GetProperty("coincide").GetBoolean());
    }

    /// <summary>RF-CAS-04 / RF-MOV-08: rechazado sin plano se devuelve (la tarjeta, sola); con plano, no.</summary>
    [Fact]
    public async Task Rf_Cas_04_RechazarSinPlanoDevuelveElPago()
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (cc, folio, ot) = await AltaPagada(ges, dir, new { metodo = "card", source_id = "token-prueba", device_session_id = "sesion-prueba" });
        var ruta = $"/api/v1/ordenes-trabajo/{ot}/rechazar";
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(ges, "POST", ruta, new { motivo = "No procede" })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(dir, "POST", ruta, new { motivo = " " })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir(dir, "POST", ruta, new { motivo = "El terreno es vía pública" })).Estado);
        Assert.Equal("rechazado", Texto((await Pedir(cc, "GET", $"/api/v1/tramites/{folio}")).Cuerpo, "estado"));
        var pago = await Escalar<long>("SELECT pago_id FROM pagos.pago JOIN pagos.orden_pago USING (orden_pago_id) JOIN tramites.tramite USING (tramite_id) WHERE folio = @folio", new { folio });
        Assert.Equal("Se rechazó sin hacer el plano: devolver", await Escalar<string>("SELECT motivo FROM pagos.v_discrepancia WHERE pago_id = @pago", new { pago }));
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir(ges, "POST", $"/api/v1/pagos/{pago}/propuesta", new { nota = "Esperar la devolución automática" })).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", $"/api/v1/pagos/{pago}/resolucion", new { acepta = true, nota = "Cerrar devolución de tarjeta" })).Estado);
        var devolver = api.Services.GetServices<Catastro.Api.Trabajos.IManejadorTrabajo>().Single(m => m.Tipo == "devolver_cargo");
        await devolver.Ejecutar(new Catastro.Core.Puertos.DevolverCargo(new PagoId(pago)), CancellationToken.None);
        await devolver.Ejecutar(new Catastro.Core.Puertos.DevolverCargo(new PagoId(pago)), CancellationToken.None);
        Assert.Equal("refunded", await Escalar<string>("SELECT estado::text FROM pagos.pago WHERE pago_id = @pago", new { pago }));
        Assert.Equal(0L, await Escalar<long>("SELECT count(*) FROM pagos.v_discrepancia WHERE pago_id = @pago", new { pago }));

        // SPEI no se devuelve solo: queda por resolver. Con un trazo ya guardado no se devuelve nada.
        var (_, folio2, ot2) = await AltaPagada(ges, dir);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{ot2}/rechazar", new { motivo = "No procede" })).Estado);
        var pago2 = await Escalar<long>("SELECT pago_id FROM pagos.pago JOIN pagos.orden_pago USING (orden_pago_id) JOIN tramites.tramite USING (tramite_id) WHERE folio = @f", new { f = folio2 });
        await devolver.Ejecutar(new Catastro.Core.Puertos.DevolverCargo(new PagoId(pago2)), CancellationToken.None);
        Assert.Equal(1L, await Escalar<long>("SELECT count(*) FROM pagos.v_discrepancia WHERE pago_id = @pago2", new { pago2 }));
        var (_, folio3, ot3) = await AltaPagada(ges, dir);
        var (_, mx, my) = await Manzana();
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "PUT", $"/api/v1/ordenes-trabajo/{ot3}/trazo", new { poligonos = new[] { await Rect(mx + 2, my + 2, mx + 10, my + 10) } })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{ot3}/rechazar", new { motivo = "No procede" })).Estado);
        Assert.Equal(0L, await Escalar<long>("SELECT count(*) FROM pagos.pago JOIN pagos.orden_pago USING (orden_pago_id) JOIN tramites.tramite USING (tramite_id) WHERE folio = @f AND devolucion_pedida_en IS NOT NULL", new { f = folio3 }));
    }

    [Theory]
    [InlineData("bank_account", true, false)]
    [InlineData("store", false, false)]
    [InlineData("store", true, true)]
    public async Task Issue693_RegistroManualDevolucion(string metodo, bool emitirAntes, bool openpayPrimero)
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, director, persona) = await Con(api, Rol.Director);
        var (cc, folio, ot) = await AltaPagada(ges, dir, metodoReferencia: metodo);
        var pago = await Escalar<long>("""
            SELECT p.pago_id FROM pagos.pago p JOIN pagos.orden_pago o USING (orden_pago_id)
              JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio
            """, new { folio });
        var pagoId = new PagoId(pago);
        var servicios = api.Services;
        var emisor = new EmisorRecibos(servicios.GetRequiredService<PgSistema>(), await Escenario.LlaveDe(director),
            servicios.GetRequiredService<IArchivos>(), servicios.GetRequiredService<Typst>(),
            servicios.GetRequiredService<Configuracion>(), NullLogger<EmisorRecibos>.Instance);
        var recibo = emitirAntes ? await emisor.Emitir(pagoId) : null;
        var rechazo = await Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{ot}/rechazar", new { motivo = "No se realizó el plano" });
        Assert.Equal(HttpStatusCode.NoContent, rechazo.Estado);

        var rutaPago = $"/api/v1/tramites/{folio}/pago";
        var (_, pendiente) = await Pedir(cc, "GET", rutaPago);
        var cargo = Assert.Single(pendiente.GetProperty("historial").EnumerateArray());
        Assert.Equal(metodo, Texto(cargo, "metodo"));
        Assert.Equal("en_proceso", Texto(cargo, "devolucion"));
        var monto = Texto(cargo, "monto");
        var ruta = $"/api/v1/pagos/{pago}";
        var confirmacion = new { acepta = true, confirma_devolucion = true, nota = "Devolución externa verificada" };
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", $"{ruta}/resolucion", confirmacion)).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir(ges, "POST", $"{ruta}/propuesta", new { nota = "Se realizó la devolución" })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(ges, "POST", $"{ruta}/resolucion", confirmacion)).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(dir, "POST", $"{ruta}/resolucion", new { acepta = true, confirmacion.nota })).Estado);
        var contexto = new Contexto(new Actor(director, persona, Rol.Director), Guid.CreateVersion7());
        await using (var tx = await api.Pg.Iniciar(contexto))
        {
            var bloqueo = await Assert.ThrowsAsync<PostgresException>(() => tx.Conexion.ExecuteAsync(tx.Cmd(
                "UPDATE pagos.pago SET estado = 'refunded' WHERE pago_id = @pago", new { pago })));
            Assert.Equal("P0020", bloqueo.SqlState);
        }
        await using (var tx = await api.Pg.Iniciar(contexto))
        {
            Assert.True(await tx.ConfirmarDevolucionManual(pagoId, confirmacion.nota, CancellationToken.None));
            // Sin commit, todos los efectos de la operación se revierten.
        }
        Assert.Equal("completed", await Escalar<string>("SELECT estado::text FROM pagos.pago WHERE pago_id = @pago", new { pago }));
        if (recibo is not null)
        {
            var (_, antes) = await Pedir(cc, "GET", $"/api/v1/verificar/{recibo.Uuid}");
            Assert.Equal("vigente", Texto(antes, "resultado"));
        }

        var cargoExterno = await Escalar<string>("SELECT openpay_id FROM pagos.pago WHERE pago_id = @pago", new { pago });
        var pasarela = (PasarelaFalsa)servicios.GetRequiredService<IPasarelaPago>();
        var conciliacion = servicios.GetRequiredService<ServicioPagos>();
        if (openpayPrimero)
        {
            Assert.True(pasarela.FijarEstado(cargoExterno, EstadoCargo.Refunded));
            Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Refunded),
                await conciliacion.ConciliarCargo(Contexto.Sistema(), cargoExterno, CancellationToken.None));
        }
        var decisiones = await Task.WhenAll(
            Pedir(dir, "POST", $"{ruta}/resolucion", confirmacion),
            Pedir(dir, "POST", $"{ruta}/resolucion", confirmacion));
        Assert.Equal(openpayPrimero ? 0 : 1, decisiones.Count(d => d.Estado == HttpStatusCode.NoContent));
        Assert.Equal(openpayPrimero ? 2 : 1, decisiones.Count(d => d.Estado == HttpStatusCode.Conflict));
        var quienConfirmo = await Escalar<long?>("SELECT resuelto_por FROM pagos.pago WHERE pago_id = @pago AND resuelto_en IS NOT NULL", new { pago });
        Assert.Equal(openpayPrimero ? null : director.Valor, quienConfirmo);
        Assert.True(pasarela.FijarEstado(cargoExterno, EstadoCargo.Refunded));
        Assert.IsType<Conciliacion.SinCambio>(await conciliacion.ConciliarCargo(Contexto.Sistema(), cargoExterno, CancellationToken.None));
        Assert.Equal(1L, await Escalar<long>("""
            SELECT count(*) FROM auditoria.cola_trabajo
             WHERE tipo = 'avisar_devolucion' AND payload->>'pago_id' = @pago::text
            """, new { pago }));

        var (_, final) = await Pedir(cc, "GET", rutaPago);
        var devuelto = Assert.Single(final.GetProperty("historial").EnumerateArray());
        Assert.Equal("refunded", Texto(devuelto, "estado"));
        Assert.Equal("hecha", Texto(devuelto, "devolucion"));
        Assert.Equal(monto, Texto(devuelto, "monto"));
        if (recibo is not null)
        {
            var (estado, verificacion) = await Pedir(cc, "GET", $"/api/v1/verificar/{recibo.Uuid}");
            Assert.Equal(HttpStatusCode.OK, estado);
            Assert.Equal("cancelado", Texto(verificacion, "resultado"));
            Assert.True(await Escalar<bool>("SELECT cancelado_en IS NOT NULL FROM pagos.recibo_oficial WHERE pago_id = @pago", new { pago }));
        }
        else
        {
            await new ManejadorEmitirRecibo(emisor).Ejecutar(new EmitirRecibo(pagoId), CancellationToken.None);
            Assert.Equal(0L, await Escalar<long>("SELECT count(*) FROM pagos.recibo_oficial WHERE pago_id = @pago", new { pago }));
        }
    }

    [Theory]
    [InlineData("alta", "pagado")]
    [InlineData("fusion", "pagado")]
    [InlineData("subdivision", "pagado")]
    [InlineData("cedula", "en_revision")]
    public async Task Rf_Cas_03_VisitaPasadaDesdeQueElTramiteQuedoListo(string tipo, string estado)
    {
        var (_, ciudadano, titular) = await Con(api, Rol.Ciudadano);
        var (ges, gestor, persona) = await Con(api, Rol.Gestor);
        var desde = Escenario.HoraHabil(-10);
        var folio = await Escalar<string>(
            """
            WITH t AS (
                INSERT INTO tramites.tramite (tipo, estado, solicitante_id, titular_id, fecha_solicitud, fecha_limite)
                VALUES (@tipo::catalogo.tipo_tramite, @estado::catalogo.estado_tramite, @u, @p, @desde - interval '1 day', catalogo.hoy() + 15)
                RETURNING tramite_id, folio, estado
            ), evento AS (
                INSERT INTO tramites.tramite_evento (tramite_id, a_estado, creado_en)
                SELECT tramite_id, estado, @desde FROM t
            )
            SELECT folio FROM t
            """,
            new { tipo, estado, u = ciudadano.Valor, p = titular.Valor, desde = desde.ToUniversalTime() });
        var ruta = $"/api/v1/tramites/{folio}/visitas";
        Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Programar(DateTimeOffset fecha) => Pedir(ges, "POST", ruta, new { fecha });
        Task<long> Avisos() => Escalar<long>("SELECT count(*) FROM auditoria.cola_trabajo WHERE payload ->> 'asunto' = @asunto", new { asunto = $"Programamos una visita · {folio}" });

        // Un minuto antes todavía no se podía visitar, aunque la solicitud ya existía.
        var (error, problema) = await Programar(desde.AddMinutes(-1));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, error);
        Assert.Contains(desde.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), Texto(problema.GetProperty("campos"), "fecha"), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Programar(Escenario.HoraHabil(91))).Estado);

        var (e, caso) = await Programar(desde);
        Assert.True(e == HttpStatusCode.OK, caso.ToString());
        var id = Assert.Single(caso.GetProperty("visitas").EnumerateArray()).GetProperty("id").GetInt64();
        var corregida = desde.AddHours(1);
        var (movida, actualizado) = await Programar(corregida);
        Assert.Equal(HttpStatusCode.OK, movida);
        var visita = Assert.Single(actualizado.GetProperty("visitas").EnumerateArray());
        Assert.Equal(id, visita.GetProperty("id").GetInt64());
        Assert.Equal(corregida, visita.GetProperty("programada").GetDateTimeOffset());
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", $"{ruta}/{id}/resultado", new { procede = true, resultado = "Coincide con la escritura" })).Estado);

        // A la hora exacta también se registra sin esperar y sin correo de programación.
        var ahora = desde.AddHours(2);
        var casos = new ServicioCasos(api.Pg, new RelojFijo(ahora), api.Services.GetRequiredService<Configuracion>());
        var ctx = new Contexto(new Actor(gestor, persona, Rol.Gestor), Guid.CreateVersion7());
        var nueva = await casos.ProgramarVisita(ctx, folio, ahora, null, CancellationToken.None);
        var pendiente = Assert.Single(nueva.Visitas, v => v.Procede is null);
        var registrado = await casos.RegistrarVisita(ctx, folio, pendiente.Id, true, "Linderos correctos", CancellationToken.None);
        Assert.True(registrado.Visitas.Single(v => v.Id == pendiente.Id).Procede);
        Assert.Equal(0L, await Avisos());
        Assert.Equal(HttpStatusCode.OK, (await Programar(Escenario.HoraHabil(2))).Estado);
        Assert.Equal(1L, await Avisos());
    }

    /// <summary>RF-CAS-01..03: un caso lo lleva un Gestor; pide documentos, programa la visita y registra su resultado.</summary>
    [Fact]
    public async Task Rf_Cas_01_ElCasoLoLlevaUnGestorYRegistraLaVisita()
    {
        var (cc, u, persona) = await Con(api, Rol.Ciudadano);
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (otro, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (predio, uuid) = await Escenario.Predio(persona);
        await Escenario.AsignarClave(predio);
        var (_, t) = await Pedir(cc, "POST", "/api/v1/tramites", new { tipo = "cedula", predio = uuid });
        var folio = Texto(t, "folio");
        string R(string s) => $"/api/v1/tramites/{folio}{s}";
        foreach (var c in t.GetProperty("requisitos").EnumerateArray().Where(r => r.GetProperty("obligatorio").GetBoolean()).Select(r => Texto(r, "clave")).ToList())
        {
            await Subir(cc, folio, c);
        }
        await Escenario.EnviarARevision(cc, folio);
        Assert.Contains(folio, (await Pedir(ges, "GET", "/api/v1/tramites?caso=libres&por_pagina=100")).Cuerpo.ToString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(cc, "POST", R("/caso/tomar"))).Estado);
        Assert.True((await Pedir(ges, "POST", R("/caso/tomar"))).Cuerpo.GetProperty("mio").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(otro, "POST", R("/caso/tomar"))).Estado);
        Assert.Contains(folio, (await Pedir(ges, "GET", "/api/v1/tramites?caso=mios&por_pagina=100")).Cuerpo.ToString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(ges, "GET", "/api/v1/tramites?caso=otros")).Estado);
        Assert.Equal(JsonValueKind.Null, (await Pedir(cc, "GET", R("/caso"))).Cuerpo.GetProperty("asignado").ValueKind); // el ciudadano no ve quién
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(otro, "POST", R("/documentos-solicitados"), new { clave = "PLANO_TOPOGRAFICO", motivo = "Falta el plano" })).Estado);
        // #926: pedir soltarlo no lo libera; el caso sigue con quien lo lleva.
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", R("/caso/soltar"), new { motivo = "Me voy de vacaciones" })).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(otro, "POST", R("/caso/tomar"))).Estado);

        // RF-CAS-02
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(ges, "POST", R("/documentos-solicitados"), new { clave = "NO_EXISTE", motivo = "Falta algo" })).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ges, "POST", R("/documentos-solicitados"), new { clave = "ESCRITURA", motivo = "Ya está" })).Estado);
        // MIG-10 (#309): solo se piden requisitos del trámite; el croquis no lo es. #989: la carta poder tampoco, para una persona física.
        await Escenario.AgregarOpcional(folio, "PLANO_TOPOGRAFICO");
        var pedibles = (await Pedir(ges, "GET", R("/caso"))).Cuerpo.GetProperty("tipos_documento").EnumerateArray().Select(d => Texto(d, "clave")).ToList();
        Assert.Equal(["PLANO_TOPOGRAFICO"], pedibles); // la escritura ya está
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(ges, "POST", R("/documentos-solicitados"), new { clave = "CROQUIS", motivo = "Para ubicar la colindancia" })).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", R("/documentos-solicitados"), new { clave = "PLANO_TOPOGRAFICO", motivo = "Para ubicar la colindancia" })).Estado);
        (_, t) = await Pedir(cc, "GET", R(""));
        Assert.Equal("observaciones", Texto(t, "estado"));
        Assert.Contains("Para ubicar la colindancia", t.GetProperty("requisitos").ToString(), StringComparison.Ordinal);
        Assert.Equal("observaciones", Texto(await Subir(cc, folio, "PLANO_TOPOGRAFICO"), "estado")); // #993: no se envía solo
        await Escenario.EnviarARevision(cc, folio);

        // RF-CAS-03
        var (e, v) = await Pedir(ges, "POST", R("/visitas"), new { fecha = Escenario.HoraHabil(3), nota = "Por la mañana" });
        Assert.True(e == HttpStatusCode.OK, v.ToString());
        // #628: ni fuera del horario ni en fin de semana; antes de su fecha se mueve, pero no se registra el resultado.
        var habil = Escenario.HoraHabil(4);
        foreach (var fuera in new[] { habil.AddHours(-3), habil.AddHours(5), habil.AddDays(6 - (int)habil.DayOfWeek) })
        {
            var (ef, vf) = await Pedir(ges, "POST", R("/visitas"), new { fecha = fuera });
            Assert.True(ef == HttpStatusCode.UnprocessableEntity && vf.GetProperty("campos").TryGetProperty("fecha", out _), $"{fuera}: {vf}");
        }
        (e, v) = await Pedir(ges, "POST", R("/visitas"), new { fecha = habil });
        Assert.True(e == HttpStatusCode.OK, v.ToString());
        Assert.Equal(habil, Assert.Single(v.GetProperty("visitas").EnumerateArray()).GetProperty("programada").GetDateTimeOffset());
        var id = (await Pedir(cc, "GET", R("/caso"))).Cuerpo.GetProperty("visitas")[0].GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ges, "POST", R($"/visitas/{id}/resultado"), new { procede = false, resultado = "No se ha ido" })).Estado);
        await Escenario.Sql("UPDATE tramites.visita SET programada = now() - interval '1 hour' WHERE visita_id = @id", new { id });
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", R($"/visitas/{id}/resultado"), new { procede = true, resultado = "Coincide con la escritura" })).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir(ges, "POST", R($"/visitas/{id}/resultado"), new { procede = true, resultado = "Otra vez" })).Estado);

        // RF-CAS-04: rechazo definitivo con motivo.
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", R("/rechazar"), new { motivo = "Todavía no" })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(ges, "POST", R("/rechazar"), new { motivo = "" })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir(ges, "POST", R("/rechazar"), new { motivo = "La escritura es de otro predio" })).Estado);
        Assert.Equal("rechazado", Texto((await Pedir(cc, "GET", R(""))).Cuerpo, "estado"));
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ges, "POST", R("/caso/tomar"))).Estado);
        _ = u;
    }

    /// <summary>RF-PAG-09: se pagan los bimestres más viejos, quedan abonados una sola vez y el personal no los toca.</summary>
    [Fact]
    public async Task Rf_Pag_09_PredialEnLinea()
    {
        var (cc, _, persona) = await Con(api, Rol.Ciudadano);
        var (ajeno, _, _) = await Con(api, Rol.Ciudadano);
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (predio, uuid) = await Escenario.Predio(persona);
        await Escenario.AsignarClave(predio);
        await Escenario.Sql(
            """
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, recargos, descuentos, pagado)
            SELECT @predio, 2026, p, 100, 5.50, CASE WHEN p = 2 THEN 3 ELSE 0 END,
                   CASE p WHEN 1 THEN 105.50 WHEN 2 THEN 20 ELSE 0 END
              FROM generate_series(1, 4) p
            """,
            new { predio });
        var ruta = $"/api/v1/predios/{uuid}/predial";
        var (e, a) = await Pedir(cc, "GET", ruta);
        Assert.True(e == HttpStatusCode.OK, a.ToString());
        Assert.Equal((3, "293.50"), (a.GetProperty("bimestres").GetArrayLength(), Texto(a, "total")));
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "GET", ruta)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(ges, "POST", $"{ruta}/pago", new { cuantos = 1 })).Estado); // el personal solo consulta
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir(ajeno, "GET", ruta)).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir(ajeno, "POST", $"{ruta}/pago", new { cuantos = 1 })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(cc, "POST", $"{ruta}/pago", new { cuantos = 4 })).Estado);
        var (e2, t) = await Pedir(cc, "POST", $"{ruta}/pago", new { cuantos = 2 });
        Assert.True(e2 == HttpStatusCode.OK, t.ToString());
        var folio = Texto(t, "folio");
        Assert.Equal(("predial", "por_pagar"), (Texto(t, "tipo"), Texto(t, "estado")));
        Assert.Equal(folio, Texto((await Pedir(cc, "POST", $"{ruta}/pago", new { cuantos = 2 })).Cuerpo, "folio")); // mismos bimestres: no se abre otro
        var rutaPago = $"/api/v1/tramites/{folio}/pago";
        var (estadoPago, pago) = await Pedir(cc, "GET", rutaPago);
        Assert.Equal(HttpStatusCode.OK, estadoPago);
        Assert.Equal("188.00", Texto(pago, "monto"));
        Assert.Equal("188.00", Texto(pago, "subtotal"));
        var impuestos = pago.GetProperty("impuestos");
        var iva = Assert.Single(impuestos.EnumerateArray());
        Assert.Equal("IVA", Texto(iva, "nombre"));
        Assert.Equal("impuesto predial", Texto(iva, "motivo"));
        Assert.Equal(JsonValueKind.Null, iva.GetProperty("monto").ValueKind);
        var conceptos = pago.GetProperty("conceptos");
        Assert.Equal(new[] { "82.50", "105.50" }, conceptos.EnumerateArray().Select(c => Texto(c, "monto")));
        Assert.Equal(Dinero.Parse(Texto(pago, "monto")), Dinero.Sumar(conceptos.EnumerateArray().Select(c => Dinero.Parse(Texto(c, "monto")))));
        var desglose = conceptos[0].GetProperty("desglose_predial");
        Assert.Equal(("100.00", "5.50", "3.00", "20.00"), (Texto(desglose, "importe_base"), Texto(desglose, "recargos"),
            Texto(desglose, "descuentos"), Texto(desglose, "abonos_anteriores")));

        var servicio = api.Services.GetRequiredService<ServicioPagos>();
        var quien = await Escenario.Usuario(Rol.Gestor); // #812: sin sesión no se ve el nombre del contribuyente
        var (_, ordenPdf) = await servicio.DatosOrdenPdf(new Contexto(new Actor(quien, await Escenario.PersonaDe(quien), Rol.Gestor), Guid.CreateVersion7()), folio, CancellationToken.None);
        using var respuestaPdf = await cc.GetAsync(U($"/api/v1/tramites/{folio}/orden-pago"));
        Assert.Equal(HttpStatusCode.OK, respuestaPdf.StatusCode);
        Assert.True((await respuestaPdf.Content.ReadAsByteArrayAsync()).AsSpan().StartsWith("%PDF-"u8));

        await Pagar(cc, folio);
        Assert.Equal("emitido", Texto((await Pedir(cc, "GET", $"/api/v1/tramites/{folio}")).Cuerpo, "estado"));
        Assert.Equal("105.50", Texto((await Pedir(cc, "GET", ruta)).Cuerpo, "total"));
        Assert.Equal(2L, await Escalar<long>("SELECT count(*) FROM padron.historial_predial WHERE predio_id = @predio AND saldo = 0 AND fecha_pago IS NOT NULL", new { predio }));
        Assert.Equal(102.50m, await Escalar<decimal>("SELECT pagado FROM padron.historial_predial WHERE predio_id = @predio AND periodo = 2", new { predio }));
        var (_, pagado) = await Pedir(cc, "GET", rutaPago);
        Assert.Equal(conceptos.GetRawText(), pagado.GetProperty("conceptos").GetRawText());

        var pagoId = new PagoId(await Escalar<long>(
            """
            SELECT p.pago_id FROM pagos.pago p JOIN pagos.orden_pago o USING (orden_pago_id)
              JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio
            """, new { folio }));
        var sistema = api.Services.GetRequiredService<PgSistema>();
        await using (var tx = await sistema.Iniciar(Contexto.Sistema()))
        {
            var datos = await tx.DatosRecibo(pagoId);
            Assert.NotNull(datos);
            await tx.Confirmar();
            var reciboPdf = EmisorRecibos.DatosParaPdf(datos, "REC-2026-0000001", $"http://localhost:5173/v/{Guid.CreateVersion7()}", "prueba");
            var totalImpreso = Dinero.Parse(Texto(pago, "monto")).ToString();
            Assert.Equal(totalImpreso, ordenPdf["total"]!.GetValue<string>());
            Assert.Equal(totalImpreso, reciboPdf["total"]!.GetValue<string>());
            Assert.Equal(totalImpreso, ordenPdf["subtotal"]!.GetValue<string>());
            Assert.Equal(totalImpreso, reciboPdf["subtotal"]!.GetValue<string>());
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(impuestos.GetRawText()), ordenPdf["impuestos"]));
            Assert.True(JsonNode.DeepEquals(ordenPdf["impuestos"], reciboPdf["impuestos"]));
            for (var i = 0; i < conceptos.GetArrayLength(); i++)
            {
                var detalle = JsonNode.Parse(conceptos[i].GetProperty("desglose_predial").GetRawText());
                var importe = Dinero.Parse(Texto(conceptos[i], "monto")).ToString();
                Assert.True(JsonNode.DeepEquals(detalle, ordenPdf["conceptos"]![i]!["desglose_predial"]));
                Assert.True(JsonNode.DeepEquals(detalle, reciboPdf["conceptos"]![i]!["desglose_predial"]));
                Assert.Equal(importe, ordenPdf["conceptos"]![i]!["importe"]!.GetValue<string>());
                Assert.Equal(importe, reciboPdf["conceptos"]![i]!["importe"]!.GetValue<string>());
            }
            var pdf = await api.Services.GetRequiredService<Typst>().Recibo(reciboPdf);
            Assert.True(pdf.AsSpan().StartsWith("%PDF-"u8));
        }

        // Si la deuda cambió mientras llegaba el pago, no se abona dos veces: queda por devolver.
        (_, t) = await Pedir(cc, "POST", $"{ruta}/pago", new { cuantos = 1 });
        folio = Texto(t, "folio");
        // Simula una orden creada antes de incorporar el desglose.
        await Escenario.Sql(
            """
            UPDATE pagos.orden_pago_concepto c
               SET predial_importe_base = NULL, predial_recargos = NULL, predial_descuentos = NULL, predial_abonos_anteriores = NULL
              FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id)
             WHERE c.orden_pago_id = o.orden_pago_id AND t.folio = @folio
            """, new { folio });
        await Escenario.Sql("UPDATE padron.historial_predial SET pagado = 105.50 WHERE predio_id = @predio AND periodo = 4", new { predio });
        var anterior = (await Pedir(cc, "GET", $"/api/v1/tramites/{folio}/pago")).Cuerpo.GetProperty("conceptos")[0];
        Assert.Equal("105.50", Texto(anterior, "monto"));
        Assert.False(anterior.TryGetProperty("desglose_predial", out _));
        await Pagar(cc, folio);
        Assert.Equal("por_pagar", Texto((await Pedir(cc, "GET", $"/api/v1/tramites/{folio}")).Cuerpo, "estado"));
        Assert.Equal(1L, await Escalar<long>("SELECT count(*) FROM pagos.v_discrepancia WHERE folio = @folio", new { folio }));
        Assert.Equal(105.50m, await Escalar<decimal>("SELECT pagado FROM padron.historial_predial WHERE predio_id = @predio AND periodo = 4", new { predio }));
    }

    [Theory]
    [InlineData("dominio_publico_municipal", true)]
    [InlineData("ejido", true)]
    [InlineData("institucion", true)]
    [InlineData("privado", false)]
    public async Task Rf_Pag_08_PredialSinCobroNoAbreTramite(string registro, bool exento)
    {
        var (cc, _, persona) = await Con(api, Rol.Ciudadano);
        using var ciudadano = cc;
        var (predio, uuid) = await Escenario.Predio(persona);
        await Escenario.AsignarClave(predio);
        await Escenario.Sql(
            """
            UPDATE cartografia.predio SET tipo_registro = @registro::catalogo.tipo_registro WHERE predio_id = @predio;
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado)
            VALUES (@predio, extract(year FROM catalogo.hoy())::smallint, 1, 100, @pagado)
            """, new { predio, registro, pagado = exento ? 0 : 100 });
        var ruta = $"/api/v1/predios/{uuid}";
        var (estadoFicha, ficha) = await Pedir(ciudadano, "GET", ruta);
        Assert.Equal(HttpStatusCode.OK, estadoFicha);
        Assert.Equal(exento, ficha.GetProperty("exento").GetBoolean());

        var (estadoAdeudo, adeudo) = await Pedir(ciudadano, "GET", $"{ruta}/predial");
        Assert.Equal(HttpStatusCode.OK, estadoAdeudo);
        Assert.Equal(0, adeudo.GetProperty("bimestres").GetArrayLength());
        Assert.Equal("0.00", Texto(adeudo, "total"));
        Assert.Equal(JsonValueKind.Null, adeudo.GetProperty("folio_en_curso").ValueKind);
        var (estadoPago, problema) = await Pedir(ciudadano, "POST", $"{ruta}/predial/pago", new { cuantos = 1 });
        Assert.Equal(HttpStatusCode.Conflict, estadoPago);
        Assert.Equal(exento ? "Este predio está exento del pago predial" : "No hay predial por pagar", Texto(problema, "detail"));
        Assert.Equal(0L, await Escalar<long>(
            """
            SELECT count(*) FROM tramites.tramite_predio tp JOIN tramites.tramite t USING (tramite_id)
             WHERE tp.predio_id = @predio AND t.tipo = 'predial'
            """, new { predio })); // Sin trámite no se puede guardar ninguna orden ni cargo asociado.
    }

    [Fact]
    public async Task Rf_Pag_08_PredialQueSeVuelveExentoConservaLaOrdenAnteriorSinNuevosCargos()
    {
        var (cc, _, persona) = await Con(api, Rol.Ciudadano);
        using var ciudadano = cc;
        var (predio, uuid) = await Escenario.Predio(persona);
        await Escenario.AsignarClave(predio);
        await Escenario.Sql(
            """
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base)
            VALUES (@predio, extract(year FROM catalogo.hoy())::smallint, 1, 100)
            """, new { predio });
        var ruta = $"/api/v1/predios/{uuid}/predial";
        var (estado, tramite) = await Pedir(ciudadano, "POST", $"{ruta}/pago", new { cuantos = 1 });
        Assert.Equal(HttpStatusCode.OK, estado);
        var folio = Texto(tramite, "folio");
        await Escenario.Sql("UPDATE cartografia.predio SET tipo_registro = 'ejido' WHERE predio_id = @predio", new { predio });

        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ciudadano, "POST", $"{ruta}/pago", new { cuantos = 1 })).Estado);
        Assert.Equal(JsonValueKind.Null, (await Pedir(ciudadano, "GET", ruta)).Cuerpo.GetProperty("folio_en_curso").ValueKind);
        using var solicitud = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/tramites/{folio}/pagos"))
        {
            Content = JsonContent.Create(new { metodo = "bank_account" }),
        };
        solicitud.Headers.Add("Idempotency-Key", Guid.CreateVersion7().ToString());
        using var respuesta = await ciudadano.SendAsync(solicitud);
        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        Assert.Equal("pendiente", await Escalar<string>(
            "SELECT o.estado::text FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio", new { folio }));
        Assert.Equal(0L, await Escalar<long>(
            """
            SELECT count(*) FROM pagos.pago p JOIN pagos.orden_pago o USING (orden_pago_id)
              JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio
            """, new { folio }));
    }

    /// <summary>RF-MOV-10: el Gestor abre y traza un bien municipal; el Director lo autoriza; no hay cobro.</summary>
    [Fact]
    public async Task Rf_Mov_10_BienMunicipal()
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (cc, _, _) = await Con(api, Rol.Ciudadano);
        var rfc = Escenario.RfcMoralUnico();
        object Alta(string? registro) => new
        {
            tipo_predio = "urbano",
            superficie_m2 = "64",
            domicilio = "Parque central",
            tipo_registro = registro,
            titular = new { razon_social = "Municipio de Coatzacoalcos", rfc, nombre = "Síndica", primer_apellido = "Única", curp = Escenario.CurpUnica().Valor },
        };
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(cc, "POST", "/api/v1/tramites/alta-exenta", Alta("ejido"))).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(ges, "POST", "/api/v1/tramites/alta-exenta", Alta("privado"))).Estado);
        var (e, t) = await Pedir(ges, "POST", "/api/v1/tramites/alta-exenta", Alta("dominio_publico_municipal"));
        Assert.True(e == HttpStatusCode.Created, t.ToString());
        var folio = Texto(t, "folio");
        Assert.Equal("DOCUMENTO_EXENTO", Texto(Assert.Single(t.GetProperty("requisitos").EnumerateArray()), "clave"));
        // #692: con el documento espera el trazo en «pagado»; aún no hay nada que autorizar.
        Assert.Equal("pagado", Texto(await Subir(ges, folio, "DOCUMENTO_EXENTO"), "estado"));
        var ot = await OtDe(ges, folio);
        var (_, mx, my) = await Manzana();
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "PUT", $"/api/v1/ordenes-trabajo/{ot}/trazo", new { poligonos = new[] { await Rect(mx + 2, my + 2, mx + 10, my + 10) } })).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", $"/api/v1/ordenes-trabajo/{ot}/enviar")).Estado);
        Task<string> Estado() => Escalar<string>("SELECT estado::text FROM tramites.tramite WHERE folio = @folio", new { folio });
        Assert.Equal("por_autorizar", await Estado());
        // El Director lo regresa: vuelve con el Gestor, que lo reenvía. Con el trazo enviado ya no se cancela.
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ges, "POST", $"/api/v1/tramites/{folio}/cancelar")).Estado);
        var (er, regreso) = await Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{ot}/regresar", new { motivo = "Corrige el lindero norte" });
        Assert.True(er == HttpStatusCode.OK, regreso.ToString());
        Assert.Equal("pagado", await Estado());
        Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "POST", $"/api/v1/ordenes-trabajo/{ot}/enviar")).Estado);
        var (e2, d) = await Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{ot}/autorizar");
        Assert.True(e2 == HttpStatusCode.OK, d.ToString());
        // Al autorizar, el Director aprueba el documento; queda en el historial de revisiones.
        Assert.True(await Escalar<bool>(
            """
            SELECT doc.estado = 'aprobado_manual' AND EXISTS (SELECT 1 FROM tramites.documento_revision r WHERE r.documento_id = doc.documento_id)
              FROM tramites.documento doc JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio
            """, new { folio }));
        Assert.True(await Escalar<bool>(
            """
            SELECT p.exento AND p.estado = 'activo' AND NOT pe.provisional AND pe.rfc = @rfc
              FROM tramites.tramite t JOIN tramites.tramite_predio USING (tramite_id) JOIN cartografia.predio p USING (predio_id)
              JOIN padron.propietario_predio pp USING (predio_id) JOIN padron.persona pe ON pe.persona_id = pp.persona_id
             WHERE t.folio = @folio
            """,
            new { folio, rfc }));
        // #1168: exento, no recibe predial.
        Assert.Equal(0L, await Escalar<long>(
            "SELECT count(*) FROM padron.historial_predial JOIN tramites.tramite_predio USING (predio_id) JOIN tramites.tramite USING (tramite_id) WHERE folio = @folio", new { folio }));
        Assert.Equal(0L, await Escalar<long>("SELECT count(*) FROM pagos.orden_pago JOIN tramites.tramite USING (tramite_id) WHERE folio = @folio", new { folio }));
    }

    /// <summary>#692 (RF-MOV-10): el Gestor que abrió el alta exenta la cancela antes de enviar el trazo; nadie más.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rf_Mov_10_ElGestorCancelaSuAltaExenta(bool conTrazo)
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (otro, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        async Task<string> Abrir()
        {
            var (e, t) = await Pedir(ges, "POST", "/api/v1/tramites/alta-exenta", new
            {
                tipo_predio = "urbano",
                superficie_m2 = "64",
                domicilio = "Parque central",
                tipo_registro = "ejido",
                titular = new { razon_social = "Ejido de prueba", rfc = Escenario.RfcMoralUnico(), nombre = "Comisaria", primer_apellido = "Ejidal", curp = Escenario.CurpUnica().Valor },
            });
            Assert.True(e == HttpStatusCode.Created, t.ToString());
            return Texto(await Subir(ges, Texto(t, "folio"), "DOCUMENTO_EXENTO"), "folio");
        }
        var folio = await Abrir();
        var ot = await OtDe(ges, folio);
        if (conTrazo)
        {
            var (_, mx, my) = await Manzana();
            Assert.Equal(HttpStatusCode.OK, (await Pedir(ges, "PUT", $"/api/v1/ordenes-trabajo/{ot}/trazo", new { poligonos = new[] { await Rect(mx + 2, my + 2, mx + 10, my + 10) } })).Estado);
        }
        // Lo que dice el detalle es lo que hace el servidor.
        Assert.True((await Pedir(ges, "GET", $"/api/v1/tramites/{folio}")).Cuerpo.GetProperty("cancelacion").GetProperty("puede").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(otro, "POST", $"/api/v1/tramites/{folio}/cancelar")).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(dir, "POST", $"/api/v1/tramites/{folio}/cancelar")).Estado);
        var (c, cancelado) = await Pedir(ges, "POST", $"/api/v1/tramites/{folio}/cancelar");
        Assert.True(c == HttpStatusCode.OK, cancelado.ToString());
        Assert.Equal("cancelado", Texto(cancelado, "estado"));
        Assert.True(await Escalar<bool>(
            """
            SELECT o.estado = 'cancelada' AND p.estado = 'baja'
              FROM tramites.tramite t JOIN tramites.orden_trabajo o USING (tramite_id)
              JOIN tramites.tramite_predio USING (tramite_id) JOIN cartografia.predio p USING (predio_id)
             WHERE t.folio = @folio
            """, new { folio }));

        // El Director todavía puede rechazarla antes de que llegue el trazo.
        var rechazada = await Abrir();
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{await OtDe(ges, rechazada)}/rechazar", new { motivo = "No es un bien ejidal" })).Estado);
        Assert.Equal("rechazado", await Escalar<string>("SELECT estado::text FROM tramites.tramite WHERE folio = @folio", new { folio = rechazada }));
    }

    /// <summary>RF-MOR-03..05: se sigue un predio solo con permiso del dueño; la cédula de un predio ajeno pide carta poder.</summary>
    [Fact]
    public async Task Rf_Mor_03_SeguirConPermisoDelDueno()
    {
        var (duenoHttp, _, dueno) = await Con(api, Rol.Ciudadano);
        var (mor, morId, _) = await Con(api, Rol.Moral);
        var (predio, uuid) = await Escenario.Predio(dueno);
        await Escenario.AsignarClave(predio);
        var clave = await Escalar<string>("SELECT clave_catastral::text FROM cartografia.predio WHERE predio_id = @predio", new { predio });
        object Pedido(string c) => new { clave = c, motivo = "Trámite notarial 123" };
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(duenoHttp, "POST", "/api/v1/seguimientos", Pedido(clave))).Estado);
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir(mor, "POST", "/api/v1/seguimientos", Pedido(clave))).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(mor, "POST", "/api/v1/seguimientos", Pedido(clave))).Estado);
        // Una clave que no existe responde igual.
        var inexistente = ClaveCatastral.Componer(new PartesClave("01", "040", "0098", "98", "998", "997", "00", "00")).Valor;
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir(mor, "POST", "/api/v1/seguimientos", Pedido(inexistente))).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir(mor, "GET", $"/api/v1/predios/{uuid}")).Estado);
        var id = Assert.Single((await Pedir(duenoHttp, "GET", "/api/v1/predios/mios/seguimientos")).Cuerpo.EnumerateArray()).GetProperty("id").GetInt64();
        var ruta = $"/api/v1/seguimientos/{id}/decision";
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir(mor, "POST", ruta, new { decision = "acepta" })).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(duenoHttp, "POST", ruta, new { decision = "retira" })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir(duenoHttp, "POST", ruta, new { decision = "acepta" })).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(mor, "GET", $"/api/v1/predios/{uuid}")).Estado);
        const string Acreditacion = "Instrumento público o carta poder notariada"; // EVE-7: no una carta simple
        bool PideAcreditacion(JsonElement tr) => tr.GetProperty("requisitos").EnumerateArray()
            .Any(r => Texto(r, "clave") == "CARTA_PODER" && Texto(r, "nombre") == Acreditacion && r.GetProperty("obligatorio").GetBoolean());
        var (e, t) = await Pedir(mor, "POST", "/api/v1/tramites", new { tipo = "cedula", predio = uuid });
        Assert.True(e == HttpStatusCode.Created, t.ToString());
        Assert.True(PideAcreditacion(t), t.ToString());
        var (eNa, constancia) = await Pedir(mor, "POST", "/api/v1/tramites", new { tipo = "no_adeudo", predio = uuid });
        Assert.True(eNa == HttpStatusCode.Created, constancia.ToString());
        Assert.True(PideAcreditacion(constancia), constancia.ToString());

        // EVE-7: sin acreditación no se puede mandar a revisión, y el Gestor rechaza una carta simple.
        {
            var (ges, _, _) = await Con(api, Rol.Gestor);
            var folio = Texto(t, "folio");
            string Doc(JsonElement tr, string clave) => tr.GetProperty("requisitos").EnumerateArray()
                .Single(r => Texto(r, "clave") == clave).GetProperty("documento").GetProperty("id").GetInt64().ToString(CultureInfo.InvariantCulture);
            var otros = t.GetProperty("requisitos").EnumerateArray()
                .Where(r => r.GetProperty("obligatorio").GetBoolean() && Texto(r, "clave") != "CARTA_PODER").Select(r => Texto(r, "clave")).ToList();
            foreach (var c in otros)
            {
                t = await Subir(mor, folio, c);
            }
            async Task<string> Estado() => Texto((await Pedir(mor, "GET", $"/api/v1/tramites/{folio}")).Cuerpo, "estado");
            string EstadoDoc(JsonElement tr, string clave) => Texto(tr.GetProperty("requisitos").EnumerateArray()
                .Single(r => Texto(r, "clave") == clave).GetProperty("documento"), "estado");
            var (es, sinAcreditar) = await Pedir(mor, "POST", $"/api/v1/tramites/{folio}/enviar-revision");
            Assert.True(es == HttpStatusCode.Conflict, sinAcreditar.ToString()); // sin acreditación no llega a revisión
            Assert.Equal("recibido", await Estado());
            t = await Subir(mor, folio, "CARTA_PODER");
            await Escenario.EnviarARevision(mor, folio);
            var (er, rechazo) = await Pedir(ges, "POST", $"/api/v1/tramites/{folio}/documentos/{Doc(t, "CARTA_PODER")}/revision", new { aprobar = false, motivo = "Es una carta simple: falta notariarla" });
            Assert.True(er == HttpStatusCode.OK, rechazo.ToString());
            Assert.Equal("rechazado", EstadoDoc(rechazo, "CARTA_PODER"));
            Assert.Equal("en_revision", await Estado()); // con la acreditación rechazada el trámite no sigue
        }
        // EVE-1: verlo no basta para moverlo. Quien lo sigue no abre fusión, subdivisión ni baja, y «mis predios» se lo marca.
        foreach (var mov in new object[]
                 {
                     new { tipo = "baja", predios = new[] { uuid }, causa = "duplicado" },
                     new { tipo = "subdivision", predios = new[] { uuid } },
                     new { tipo = "fusion", predios = new[] { uuid } },
                 })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(mor, "POST", "/api/v1/tramites/movimiento", mov)).Estado);
        }
        Assert.Equal(0L, await Escalar<long>("SELECT count(*) FROM tramites.tramite_predio tp JOIN tramites.tramite t USING (tramite_id) WHERE tp.predio_id = @predio AND t.tipo IN ('fusion', 'subdivision', 'baja')", new { predio }));
        bool Propio(JsonElement lista) => lista.EnumerateArray().Single(p => p.GetProperty("uuid").GetGuid() == uuid).GetProperty("propio").GetBoolean();
        Assert.False(Propio((await Pedir(mor, "GET", "/api/v1/predios/mios")).Cuerpo));
        Assert.True(Propio((await Pedir(duenoHttp, "GET", "/api/v1/predios/mios")).Cuerpo));
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir(duenoHttp, "POST", ruta, new { decision = "retira" })).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir(mor, "GET", $"/api/v1/predios/{uuid}")).Estado);

        // RF-MOR-04: alta a nombre de otra persona, con carta poder; la persona no toca el padrón hasta autorizarse.
        var curp = Escenario.CurpUnica().Valor;
        var alta = new { tipo_predio = "urbano", superficie_m2 = "64", domicilio = "Calle Ajena 5", titular = new { nombre = "Rosa", primer_apellido = "Cruz", curp } };
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(duenoHttp, "POST", "/api/v1/tramites/alta-de-otro", alta)).Estado);
        (e, t) = await Pedir(mor, "POST", "/api/v1/tramites/alta-de-otro", alta);
        Assert.True(e == HttpStatusCode.Created, t.ToString());
        Assert.Equal("ROSA CRUZ", Texto(t, "titular"));
        Assert.True(PideAcreditacion(t), t.ToString());
        Assert.Equal(0L, await Escalar<long>("SELECT count(*) FROM padron.persona WHERE curp = @curp", new { curp }));

        // Sin validar, una persona moral no sigue predios.
        await Escenario.Sql("UPDATE seguridad.usuario SET identidad_probada = false WHERE usuario_id = @u", new { u = morId.Valor });
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(mor, "POST", "/api/v1/seguimientos", Pedido(clave))).Estado);
    }

    /// <summary>EVE-6 (RF-MOR-03): si el predio cambia de dueño, el permiso de seguirlo se retira y se puede pedir otra vez.</summary>
    [Fact]
    public async Task Eve_6_SeguirUnPredioQueCambiaDeDueno()
    {
        var (anterior, _, duenoAnterior) = await Con(api, Rol.Ciudadano);
        var (nuevo, _, duenoNuevo) = await Con(api, Rol.Ciudadano);
        var (mor, _, _) = await Con(api, Rol.Moral);
        var (predio, uuid) = await Escenario.Predio(duenoAnterior);
        await Escenario.AsignarClave(predio);
        var clave = await Escalar<string>("SELECT clave_catastral::text FROM cartografia.predio WHERE predio_id = @predio", new { predio });
        var pedido = new { clave, motivo = "Trámite notarial 456" };
        async Task<long> Solicitud(HttpClient dueno) =>
            Assert.Single((await Pedir(dueno, "GET", "/api/v1/predios/mios/seguimientos")).Cuerpo.EnumerateArray()).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir(mor, "POST", "/api/v1/seguimientos", pedido)).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir(anterior, "POST", $"/api/v1/seguimientos/{await Solicitud(anterior)}/decision", new { decision = "acepta" })).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(mor, "GET", $"/api/v1/predios/{uuid}")).Estado);

        // Se transmite el predio completo, como lo hace la autorización del cambio de propietario.
        await Escenario.Sql(
            """
            UPDATE padron.propietario_predio SET vigencia = daterange(lower(vigencia), catalogo.hoy()) WHERE predio_id = @predio AND upper_inf(vigencia);
            INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje) VALUES (@nuevo, @predio, 'propietario', 100);
            SELECT padron.quitar_vinculos_de_exduenos(@predio);
            """,
            new { predio, nuevo = duenoNuevo.Valor });
        Assert.Equal("retirado", await Escalar<string>("SELECT estado FROM padron.seguimiento WHERE predio_id = @predio", new { predio }));
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir(mor, "GET", $"/api/v1/predios/{uuid}")).Estado);
        Assert.Empty((await Pedir(nuevo, "GET", "/api/v1/predios/mios/seguimientos")).Cuerpo.EnumerateArray());

        // Ya no se traba: se pide de nuevo y el acceso vuelve solo cuando acepta el dueño nuevo.
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir(mor, "POST", "/api/v1/seguimientos", pedido)).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir(mor, "GET", $"/api/v1/predios/{uuid}")).Estado);
        Assert.Empty((await Pedir(anterior, "GET", "/api/v1/predios/mios/seguimientos")).Cuerpo.EnumerateArray());
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir(nuevo, "POST", $"/api/v1/seguimientos/{await Solicitud(nuevo)}/decision", new { decision = "acepta" })).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(mor, "GET", $"/api/v1/predios/{uuid}")).Estado);

        // Si el dueño cambió por otro camino (sin pasar por la transmisión), volver a pedir también destraba.
        await Escenario.Sql(
            """
            UPDATE padron.propietario_predio SET vigencia = daterange(lower(vigencia), catalogo.hoy()) WHERE predio_id = @predio AND upper_inf(vigencia);
            INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje) VALUES (@otro, @predio, 'propietario', 100);
            """,
            new { predio, otro = duenoAnterior.Valor });
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir(mor, "GET", $"/api/v1/predios/{uuid}")).Estado);
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir(mor, "POST", "/api/v1/seguimientos", pedido)).Estado);
        Assert.Equal(2L, await Escalar<long>("SELECT count(*) FROM padron.seguimiento WHERE predio_id = @predio AND estado = 'retirado'", new { predio }));
    }

    /// <summary>RF-VAL-01: nada cambia hasta que el Director aprueba; un valor rechazado no mueve ningún avalúo.</summary>
    [Fact]
    public async Task Rf_Val_01_ElGestorCorrigeSuPropuestaDevueltaYLaProponeDeNuevo()
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (otro, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        await using var c = Dueno();
        var colonia = await c.ExecuteScalarAsync<long>(
            "INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom) VALUES ('Colonia devuelta', 'colonia', '96400', ST_Multi(ST_Transform(ST_MakeEnvelope(2000, 2000, 2010, 2010, 32615), 4326))) RETURNING colonia_id");
        var tramo = await c.ExecuteScalarAsync<long>(
            """
            WITH x AS (INSERT INTO cartografia.calle (codigo_calle, tipo_vialidad, nombre) VALUES (@codigo, 'calle', 'Devuelta') RETURNING calle_id)
            INSERT INTO cartografia.tramo_calle (calle_id, colonia_id, geom)
            SELECT calle_id, @colonia, ST_Transform(ST_SetSRID(ST_MakeLine(ST_MakePoint(2000, 2000), ST_MakePoint(2010, 2000)), 32615), 4326) FROM x RETURNING tramo_id
            """,
            new { colonia, codigo = Guid.CreateVersion7().ToString("N") });
        await c.ExecuteAsync("INSERT INTO cartografia.valor_suelo (tramo_id, valor_m2, vigencia, autorizado) VALUES (@tramo, 100, daterange('2026-01-01', NULL), true)", new { tramo });
        const string Ruta = "/api/v1/valores/propuestas";
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        async Task<long> ProponerYDevolver(object propuesta)
        {
            var (e, p) = await Pedir(ges, "POST", Ruta, propuesta);
            Assert.True(e == HttpStatusCode.Created, p.ToString());
            var id = p.GetProperty("id").GetInt64();
            Assert.Equal(JsonValueKind.Null, p.GetProperty("correccion").ValueKind);
            var (d, dp) = await Pedir(dir, "POST", $"{Ruta}/{id}/decision", new { decision = "devuelve", motivo = "Falta el estudio de mercado" });
            Assert.True(d == HttpStatusCode.OK, dp.ToString());
            return id;
        }
        static JsonElement De(JsonElement lista, long id) => lista.EnumerateArray().Single(p => p.GetProperty("id").GetInt64() == id);

        // Por colonia: solo quien la propuso recibe lo que propuso, para corregirlo.
        var id = await ProponerYDevolver(new { tipo = "suelo", objetivo = colonia, valor_m2 = "250.50", desde = hoy, motivo = "Estudio de mercado" });
        var (_, suyas) = await Pedir(ges, "GET", $"{Ruta}?estado=devuelta");
        var correccion = De(suyas, id).GetProperty("correccion");
        Assert.Equal(colonia, correccion.GetProperty("objetivo").GetInt64());
        Assert.Equal(250.50m, decimal.Parse(Texto(correccion, "valor_m2"), CultureInfo.InvariantCulture));
        Assert.Equal(JsonValueKind.Null, correccion.GetProperty("calle").ValueKind);
        Assert.Equal(JsonValueKind.Null, De((await Pedir(otro, "GET", $"{Ruta}?estado=devuelta")).Cuerpo, id).GetProperty("correccion").ValueKind);
        Assert.Equal(JsonValueKind.Null, De((await Pedir(dir, "GET", $"{Ruta}?estado=devuelta")).Cuerpo, id).GetProperty("correccion").ValueKind);
        // La devuelta ya no está por autorizar: la misma propuesta, o la corregida, se manda de nuevo.
        Assert.Equal(HttpStatusCode.Created, (await Pedir(ges, "POST", Ruta, new { tipo = "suelo", objetivo = colonia, valor_m2 = "260", desde = hoy, motivo = "Con el estudio de mercado" })).Estado);

        // Por calle: también trae la calle, como la da la búsqueda, para elegirla otra vez en el mapa.
        var porCalle = await ProponerYDevolver(new { tipo = "suelo", tramo, valor_m2 = "300", desde = hoy.AddDays(1), motivo = "La calle se pavimentó" });
        var calle = De((await Pedir(ges, "GET", $"{Ruta}?estado=devuelta")).Cuerpo, porCalle).GetProperty("correccion").GetProperty("calle");
        Assert.Equal(tramo, calle.GetProperty("tramo").GetInt64());
        Assert.Equal(colonia, calle.GetProperty("colonia_id").GetInt64());
        Assert.Equal("Devuelta", Texto(calle, "nombre"));
        Assert.Equal(4, calle.GetProperty("caja").GetArrayLength());
    }

    [Fact]
    public async Task Rf_Val_01_ProponeElGestorYApruebaElDirector()
    {
        var (ges, gestor, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (adm, _, _) = await Con(api, Rol.Administrador);
        await using var c = Dueno();
        var colonia = await c.ExecuteScalarAsync<long>(
            "INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom) VALUES ('Colonia valores', 'colonia', '96400', ST_Multi(ST_Transform(ST_MakeEnvelope(1000, 1000, 1010, 1010, 32615), 4326))) RETURNING colonia_id");
        var tramo = await c.ExecuteScalarAsync<long>(
            """
            WITH x AS (INSERT INTO cartografia.calle (codigo_calle, tipo_vialidad, nombre) VALUES (@codigo, 'calle', 'Valores') RETURNING calle_id)
            INSERT INTO cartografia.tramo_calle (calle_id, colonia_id, geom)
            SELECT calle_id, @colonia, ST_Transform(ST_SetSRID(ST_MakeLine(ST_MakePoint(1000, 1000), ST_MakePoint(1010, 1000)), 32615), 4326) FROM x RETURNING tramo_id
            """,
            new { colonia, codigo = Guid.CreateVersion7().ToString("N") });
        await c.ExecuteAsync("INSERT INTO cartografia.valor_suelo (tramo_id, valor_m2, vigencia, autorizado) VALUES (@tramo, 100, daterange('2026-01-01', NULL), true)", new { tramo });
        const string Ruta = "/api/v1/valores/propuestas";
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        object Suelo(string valor, DateOnly desde) => new { tipo = "suelo", objetivo = colonia, valor_m2 = valor, desde, motivo = "Estudio de mercado" };
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(dir, "POST", Ruta, Suelo("250", hoy))).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(adm, "GET", Ruta)).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(ges, "POST", Ruta, Suelo("0", hoy))).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(ges, "POST", Ruta, Suelo("250", hoy.AddDays(-1)))).Estado);
        async Task<decimal> Valor(DateOnly f) => await c.ExecuteScalarAsync<decimal>("SELECT valor_m2 FROM cartografia.valor_suelo WHERE tramo_id = @tramo AND vigencia @> @f", new { tramo, f });

        var (e, p) = await Pedir(ges, "POST", Ruta, Suelo("250.50", hoy));
        Assert.True(e == HttpStatusCode.Created, p.ToString());
        var id = p.GetProperty("id").GetInt64();
        // El Director compara contra lo que rige hoy y ve quién la propuso.
        Assert.Equal("$100.00 por m²", Texto(p, "actual"));
        Assert.False(string.IsNullOrWhiteSpace(Texto(p, "propuesta_por")), p.ToString());
        // La misma propuesta otra vez (doble clic, dos personas) no se duplica; una fecha absurda tampoco pasa.
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ges, "POST", Ruta, Suelo("250.50", hoy))).Estado);
        var (lejana, pl) = await Pedir(ges, "POST", Ruta, Suelo("250.50", new DateOnly(9999, 12, 31)));
        Assert.True(lejana == HttpStatusCode.UnprocessableEntity, pl.ToString());
        Assert.Contains($"31/12/{hoy.Year + 1}", pl.GetProperty("campos").GetProperty("desde").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(ges, "POST", $"{Ruta}/{id}/decision", new { decision = "aprueba" })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(dir, "POST", $"{Ruta}/{id}/decision", new { decision = "rechaza" })).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", $"{Ruta}/{id}/decision", new { decision = "rechaza", motivo = "Sin sustento" })).Estado);
        Assert.Equal(100m, await Valor(hoy));
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", $"{Ruta}/{id}/decision", new { decision = "aprueba" })).Estado);

        var manana = hoy.AddDays(1);
        id = (await Pedir(ges, "POST", Ruta, Suelo("250.50", manana))).Cuerpo.GetProperty("id").GetInt64();
        var deManana = id;
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", $"{Ruta}/{id}/decision", new { decision = "aprueba" })).Estado);
        Assert.Equal((100m, 250.50m), (await Valor(hoy), await Valor(manana)));
        // #696: otra que empieza antes que una ya aprobada se encimaría; se avisa al proponer, no hasta aprobar.
        var (antes, problema) = await Pedir(ges, "POST", Ruta, Suelo("300", manana));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, antes);
        Assert.Contains($"{manana:dd/MM/yyyy}", problema.GetProperty("campos").GetProperty("desde").GetString(), StringComparison.Ordinal);
        Assert.Contains("anule", problema.GetProperty("campos").GetProperty("desde").GetString(), StringComparison.Ordinal);
        // Si dos están pendientes y se aprueba primero la posterior, la anterior aún da 409 al aprobarse.
        var primera = (await Pedir(ges, "POST", Ruta, Suelo("300", manana.AddDays(1)))).Cuerpo.GetProperty("id").GetInt64();
        id = (await Pedir(ges, "POST", Ruta, Suelo("310", manana.AddDays(2)))).Cuerpo.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", $"{Ruta}/{id}/decision", new { decision = "aprueba" })).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", $"{Ruta}/{primera}/decision", new { decision = "aprueba" })).Estado);

        // #696: el Director anula un valor aprobado que aún no entra en vigor; el anterior vuelve a valer.
        object Anulacion(string motivo) => new { motivo };
        var pasado = manana.AddDays(2);
        Assert.Equal((100m, 250.50m, 310m), (await Valor(hoy), await Valor(manana), await Valor(pasado)));
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(ges, "POST", $"{Ruta}/{id}/anulacion", Anulacion("Se capturó mal"))).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(dir, "POST", $"{Ruta}/{id}/anulacion", Anulacion("no"))).Estado);
        var (anulada, a) = await Pedir(dir, "POST", $"{Ruta}/{id}/anulacion", Anulacion("Se capturó mal el valor"));
        Assert.True(anulada == HttpStatusCode.OK, a.ToString());
        Assert.Equal(("anulada", "Se capturó mal el valor", false), (Texto(a, "estado"), Texto(a, "motivo_decision"), a.GetProperty("anulable").GetBoolean()));
        Assert.Equal((250.50m, 250.50m), (await Valor(manana), await Valor(pasado)));
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", $"{Ruta}/{id}/anulacion", Anulacion("Otra vez"))).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", $"{Ruta}/{primera}/anulacion", Anulacion("No está aprobada"))).Estado);
        // La de mañana también: vuelve a valer el de hoy, sin huecos, y se puede proponer otra vez esa fecha.
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", $"{Ruta}/{deManana}/anulacion", Anulacion("El estudio cambió"))).Estado);
        Assert.Equal((100m, 100m), (await Valor(manana), await Valor(pasado)));
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT count(*) FROM cartografia.valor_suelo WHERE tramo_id = @tramo", new { tramo }));
        id = (await Pedir(ges, "POST", Ruta, Suelo("260", manana))).Cuerpo.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", $"{Ruta}/{id}/decision", new { decision = "aprueba" })).Estado);
        Assert.Equal((100m, 260m), (await Valor(hoy), await Valor(manana)));
        var (_, lista) = await Pedir(dir, "GET", $"{Ruta}?estado=anulada");
        Assert.Contains(lista.EnumerateArray(), p => p.GetProperty("id").GetInt64() == deManana);
        // Construcción: igual, por tipología.
        var tipologia = await c.ExecuteScalarAsync<short>(
            "INSERT INTO catalogo.tipologia_construccion (clave, descripcion) VALUES (@clave, 'Prueba de anulación') RETURNING tipologia_id",
            new { clave = $"ANU-{Guid.CreateVersion7().ToString("N")[^6..]}" });
        await c.ExecuteAsync("INSERT INTO catalogo.valor_construccion (tipologia_id, valor_m2, vigencia) VALUES (@tipologia, 500, daterange('2026-01-01', NULL))", new { tipologia });
        async Task<decimal> ValorConstruccion(DateOnly f) =>
            await c.ExecuteScalarAsync<decimal>("SELECT valor_m2 FROM catalogo.valor_construccion WHERE tipologia_id = @tipologia AND vigencia @> @f", new { tipologia, f });
        var construccion = (await Pedir(ges, "POST", Ruta, new { tipo = "construccion", objetivo = tipologia, valor_m2 = "600", desde = manana, motivo = "Estudio de costos" })).Cuerpo.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", $"{Ruta}/{construccion}/decision", new { decision = "aprueba" })).Estado);
        Assert.Equal(600m, await ValorConstruccion(manana));
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", $"{Ruta}/{construccion}/anulacion", Anulacion("Costo mal capturado"))).Estado);
        Assert.Equal((500m, 1), (await ValorConstruccion(manana), await c.ExecuteScalarAsync<int>("SELECT count(*) FROM catalogo.valor_construccion WHERE tipologia_id = @tipologia", new { tipologia })));

        // Lo que ya está vigente no se anula: hay que proponer otro valor.
        await c.ExecuteAsync("UPDATE catalogo.propuesta_valor SET desde = @hoy WHERE propuesta_id = @id", new { id, hoy });
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", $"{Ruta}/{id}/anulacion", Anulacion("Ya está vigente"))).Estado);

        // Servicio y manzana.
        var servicio = (await Pedir(ges, "POST", Ruta, new { tipo = "servicio", objetivo = colonia, servicio = "pavimento", disponible = true, desde = hoy, motivo = "Obra terminada" })).Cuerpo;
        id = servicio.GetProperty("id").GetInt64();
        Assert.Equal(("Servicio en la colonia Colonia valores: con pavimento", "0 de 1 tramos con el servicio"), (Texto(servicio, "descripcion"), Texto(servicio, "actual")));
        // Propuesta de días atrás: al aprobarse vale desde la aprobación, no desde que se propuso.
        await c.ExecuteAsync("UPDATE catalogo.propuesta_valor SET desde = desde - 5 WHERE propuesta_id = @id", new { id });
        Assert.Equal(HttpStatusCode.OK, (await Pedir(dir, "POST", $"{Ruta}/{id}/decision", new { decision = "aprueba" })).Estado);
        const string HoyBd = "(now() AT TIME ZONE 'America/Mexico_City')::date";
        Assert.True(await c.ExecuteScalarAsync<bool>($"SELECT disponible FROM cartografia.servicio_tramo WHERE tramo_id = @tramo AND servicio = 'pavimento' AND fecha = {HoyBd}", new { tramo }));
        Assert.True(await c.ExecuteScalarAsync<bool>($"SELECT desde = {HoyBd} FROM catalogo.propuesta_valor WHERE propuesta_id = @id", new { id }));
        var (manzana, mx, my) = await Manzana();
        var region = await c.ExecuteScalarAsync<long>("SELECT region_id FROM cartografia.manzana WHERE manzana_id = @manzana", new { manzana });
        var (e2, p2) = await Pedir(ges, "POST", Ruta, new { tipo = "manzana", objetivo = region, numero = 7, poligono = await Rect(mx + 5, my + 5, mx + 20, my + 20), desde = hoy, motivo = "Nueva manzana" });
        Assert.True(e2 == HttpStatusCode.UnprocessableEntity, p2.ToString()); // se encima
        // #696: sin región, se deduce del polígono (aquí, la misma, y por eso dice que se encima, no que falta la región).
        var (e3, p3) = await Pedir(ges, "POST", Ruta, new { tipo = "manzana", numero = 7, poligono = await Rect(mx + 5, my + 5, mx + 20, my + 20), desde = hoy, motivo = "Nueva manzana" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e3);
        Assert.Equal(p2.GetProperty("campos").GetProperty("poligono").GetString(), p3.GetProperty("campos").GetProperty("poligono").GetString());
        var (e4, p4) = await Pedir(ges, "POST", Ruta, new { tipo = "manzana", numero = 7, poligono = await Rect(100, 100, 120, 120), desde = hoy, motivo = "Nueva manzana" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e4);
        Assert.Equal("La manzana queda fuera de las regiones del municipio", p4.GetProperty("campos").GetProperty("poligono").GetString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(ges, "POST", Ruta, new { tipo = "suelo", valor_m2 = "250", desde = hoy, motivo = "Sin colonia" })).Estado); // solo la manzana deduce

        // La base tampoco deja cambiar un valor a mano desde una sesión.
        await using var tx = await api.Pg.Iniciar(new Contexto(new Actor(gestor, new PersonaId(1), Rol.Gestor), Guid.CreateVersion7()));
        var x = await Assert.ThrowsAsync<PostgresException>(() => tx.Conexion.ExecuteAsync(tx.Cmd("UPDATE cartografia.valor_suelo SET valor_m2 = 1")));
        Assert.Equal("42501", x.SqlState);
    }

    /// <summary>
    /// RF-VAL-01: una propuesta de valor de suelo por calle cambia solo los tramos de esa calle en esa colonia, cierra su
    /// vigencia anterior, rechaza fechas iguales o anteriores al último inicio de esa calle y cuenta solo sus predios; la
    /// propuesta por colonia completa sigue aplicando a todos sus tramos y predios.
    /// </summary>
    [Fact]
    public async Task Rf_Val_01_LaCalleSeBuscaPorNombreSinAcentosUnaPorColonia()
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        await using var c = Dueno();
        var marca = Guid.CreateVersion7().ToString("N")[^8..];
        var calle = await c.ExecuteScalarAsync<long>(
            "INSERT INTO cartografia.calle (codigo_calle, tipo_vialidad, nombre) VALUES (@codigo, 'calle', @nombre) RETURNING calle_id",
            new { codigo = Guid.CreateVersion7().ToString("N"), nombre = $"Ignacio Zaragoza Pérez {marca}" });
        var colonias = new List<long>();
        foreach (var (nombre, x) in new[] { ($"Búsqueda Norte {marca}", 340000), ($"Búsqueda Sur {marca}", 340100) })
        {
            var colonia = await c.ExecuteScalarAsync<long>(
                """
                INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
                VALUES (@nombre, 'colonia', '96400', ST_Multi(ST_Transform(ST_MakeEnvelope(@x, 2000000, @x + 50, 2000050, 32615), 4326)))
                RETURNING colonia_id
                """, new { nombre, x });
            colonias.Add(colonia);
            for (var k = 0; k < 2; k++)
            {
                await c.ExecuteAsync(
                    """
                    INSERT INTO cartografia.tramo_calle (calle_id, colonia_id, geom)
                    VALUES (@calle, @colonia, ST_Transform(ST_SetSRID(ST_MakeLine(ST_MakePoint(@x0, 2000010), ST_MakePoint(@x0 + 10, 2000010)), 32615), 4326))
                    """, new { calle, colonia, x0 = x + k * 10 });
            }
        }

        // Sin acentos y sin importar mayúsculas: «perez» encuentra «Pérez».
        var (estado, calles) = await Pedir(ges, "GET", $"/api/v1/valores/calles?buscar=zaragoza%20perez%20{marca}");
        Assert.Equal(HttpStatusCode.OK, estado);
        var halladas = calles.EnumerateArray().ToList();
        Assert.Equal(2, halladas.Count);
        Assert.All(halladas, h =>
        {
            Assert.Equal(calle, h.GetProperty("calle_id").GetInt64());
            Assert.Equal(2, h.GetProperty("tramos").GetInt32());
            Assert.Equal(4, h.GetProperty("caja").GetArrayLength());
        });
        Assert.Equal(colonias.Order(), halladas.Select(h => h.GetProperty("colonia_id").GetInt64()).Order());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(ges, "GET", "/api/v1/valores/calles?buscar=ab")).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(dir, "GET", $"/api/v1/valores/calles?buscar={marca}")).Estado);
    }

    [Fact]
    public async Task Rf_Val_01_PropuestaDeSueloPorCalleSoloCambiaEsaCalleEnSuColonia()
    {
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        await using var c = Dueno();
        var marca = Guid.CreateVersion7().ToString("N")[^8..];
        var nombreColonia1 = $"Colonia Calle {marca}";
        var nombreColonia2 = $"Colonia Vecina {marca}";
        var nombreCalleA = $"Juárez {marca}";
        var nombreCalleB = $"Hidalgo {marca}";

        Task<long> CrearColonia(string nombre, int x0, int y0) => c.ExecuteScalarAsync<long>(
            """
            INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
            VALUES (@nombre, 'colonia', '96400', ST_Multi(ST_Transform(ST_MakeEnvelope(@x0, @y0, @x0 + 20, @y0 + 20, 32615), 4326)))
            RETURNING colonia_id
            """,
            new { nombre, x0, y0 });

        Task<long> CrearCalle(string nombre) => c.ExecuteScalarAsync<long>(
            "INSERT INTO cartografia.calle (codigo_calle, tipo_vialidad, nombre) VALUES (@codigo, 'calle', @nombre) RETURNING calle_id",
            new { codigo = Guid.CreateVersion7().ToString("N"), nombre });

        async Task<long> CrearTramo(long calleId, long coloniaId, decimal valorInicial, int x0, int y0)
        {
            var tramoId = await c.ExecuteScalarAsync<long>(
                """
                INSERT INTO cartografia.tramo_calle (calle_id, colonia_id, geom)
                VALUES (@calleId, @coloniaId, ST_Transform(ST_SetSRID(ST_MakeLine(ST_MakePoint(@x0, @y0), ST_MakePoint(@x0 + 10, @y0)), 32615), 4326))
                RETURNING tramo_id
                """,
                new { calleId, coloniaId, x0, y0 });
            await c.ExecuteAsync(
                "INSERT INTO cartografia.valor_suelo (tramo_id, valor_m2, vigencia, autorizado) VALUES (@tramoId, @valorInicial, daterange('2026-01-01', NULL), true)",
                new { tramoId, valorInicial });
            return tramoId;
        }

        async Task CrearPredioEn(long coloniaId, long tramoId)
        {
            var (predio, _) = await Escenario.Predio(null);
            await Escenario.AsignarClave(predio);
            await c.ExecuteAsync(
                "UPDATE cartografia.predio SET colonia_id = @coloniaId, tramo_frente_id = @tramoId WHERE predio_id = @predio",
                new { coloniaId, tramoId, predio });
        }

        var colonia1 = await CrearColonia(nombreColonia1, 1100, 1100);
        var colonia2 = await CrearColonia(nombreColonia2, 1200, 1200);
        var calleA = await CrearCalle(nombreCalleA);
        var calleB = await CrearCalle(nombreCalleB);

        var tramoA1 = await CrearTramo(calleA, colonia1, 100m, 1100, 1100);
        var tramoA2 = await CrearTramo(calleA, colonia1, 120m, 1100, 1110);
        var tramoB1 = await CrearTramo(calleB, colonia1, 150m, 1110, 1100);
        var tramoAOtra = await CrearTramo(calleA, colonia2, 180m, 1200, 1200);

        // 3 predios sobre calleA en colonia1 (2 en tramoA1 + 1 en tramoA2), 2 sobre calleB en colonia1 y 1 sobre calleA en colonia2.
        await CrearPredioEn(colonia1, tramoA1);
        await CrearPredioEn(colonia1, tramoA1);
        await CrearPredioEn(colonia1, tramoA2);
        await CrearPredioEn(colonia1, tramoB1);
        await CrearPredioEn(colonia1, tramoB1);
        await CrearPredioEn(colonia2, tramoAOtra);

        const string Ruta = "/api/v1/valores/propuestas";
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        var desdeCalle = hoy.AddDays(2);
        var desdeColonia = hoy.AddDays(5);

        Task<decimal> Valor(long tramoId, DateOnly f) => c.ExecuteScalarAsync<decimal>(
            "SELECT valor_m2 FROM cartografia.valor_suelo WHERE tramo_id = @tramoId AND vigencia @> @f",
            new { tramoId, f });

        Task<int> Vigencias(long tramoId) => c.ExecuteScalarAsync<int>(
            "SELECT count(*)::int FROM cartografia.valor_suelo WHERE tramo_id = @tramoId",
            new { tramoId });

        Task<bool> VigenciaCerradaEn(long tramoId, DateOnly inicio, DateOnly fin) => c.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM cartografia.valor_suelo WHERE tramo_id = @tramoId AND lower(vigencia) = @inicio AND upper(vigencia) = @fin)",
            new { tramoId, inicio, fin });

        Task<bool> VigenciaAbiertaDesde(long tramoId, DateOnly inicio, decimal valor) => c.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM cartografia.valor_suelo WHERE tramo_id = @tramoId AND lower(vigencia) = @inicio AND upper_inf(vigencia) AND valor_m2 = @valor)",
            new { tramoId, inicio, valor });

        // Propuesta por calle: afectados cuenta solo los 3 predios de calleA en colonia1 y la descripción indica calle y colonia.
        var (creadaCalle, pCalle) = await Pedir(ges, "POST", Ruta, new
        {
            tipo = "suelo",
            tramo = tramoA1,
            valor_m2 = "350.00",
            desde = desdeCalle,
            motivo = "Revaluación por pavimentación en la calle",
        });
        Assert.True(creadaCalle == HttpStatusCode.Created, pCalle.ToString());
        Assert.Equal($"Suelo en la calle {nombreCalleA} en la colonia {nombreColonia1}: $350.00 por m²", Texto(pCalle, "descripcion"));
        Assert.Equal(3, pCalle.GetProperty("afectados").GetInt32());
        var idCalle = pCalle.GetProperty("id").GetInt64();

        // Al aprobar: cambian tramoA1 y tramoA2 (misma calle y colonia); tramoB1 y tramoAOtra quedan intactos.
        var (aprobadaCalle, _) = await Pedir(dir, "POST", $"{Ruta}/{idCalle}/decision", new { decision = "aprueba" });
        Assert.Equal(HttpStatusCode.OK, aprobadaCalle);
        Assert.Equal((100m, 120m, 150m, 180m), (await Valor(tramoA1, hoy), await Valor(tramoA2, hoy), await Valor(tramoB1, hoy), await Valor(tramoAOtra, hoy)));
        Assert.Equal((350m, 350m, 150m, 180m), (await Valor(tramoA1, desdeCalle), await Valor(tramoA2, desdeCalle), await Valor(tramoB1, desdeCalle), await Valor(tramoAOtra, desdeCalle)));

        // Se cerró la vigencia anterior solo de los tramos de esa calle en esa colonia.
        var inicioOriginal = new DateOnly(2026, 1, 1);
        Assert.Equal((2, 2, 1, 1), (await Vigencias(tramoA1), await Vigencias(tramoA2), await Vigencias(tramoB1), await Vigencias(tramoAOtra)));
        Assert.True(await VigenciaCerradaEn(tramoA1, inicioOriginal, desdeCalle));
        Assert.True(await VigenciaCerradaEn(tramoA2, inicioOriginal, desdeCalle));
        Assert.True(await VigenciaAbiertaDesde(tramoA1, desdeCalle, 350m));
        Assert.True(await VigenciaAbiertaDesde(tramoA2, desdeCalle, 350m));
        Assert.True(await VigenciaAbiertaDesde(tramoB1, inicioOriginal, 150m));
        Assert.True(await VigenciaAbiertaDesde(tramoAOtra, inicioOriginal, 180m));

        // Fecha igual o anterior al último inicio de esa calle se rechaza (en cualquiera de sus tramos en la colonia).
        var (igual, errIgual) = await Pedir(ges, "POST", Ruta, new
        {
            tipo = "suelo",
            tramo = tramoA1,
            valor_m2 = "360.00",
            desde = desdeCalle,
            motivo = "Misma fecha que el último inicio",
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, igual);
        Assert.Contains($"{desdeCalle:dd/MM/yyyy}", errIgual.GetProperty("campos").GetProperty("desde").GetString(), StringComparison.Ordinal);

        var (anterior, errAnterior) = await Pedir(ges, "POST", Ruta, new
        {
            tipo = "suelo",
            tramo = tramoA2,
            valor_m2 = "360.00",
            desde = hoy.AddDays(1),
            motivo = "Fecha anterior al último inicio",
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, anterior);
        Assert.Contains($"{desdeCalle:dd/MM/yyyy}", errAnterior.GetProperty("campos").GetProperty("desde").GetString(), StringComparison.Ordinal);

        // La misma calle en otra colonia no se bloquea por el inicio en colonia1 y cuenta solo su predio.
        var (otraColonia, pOtra) = await Pedir(ges, "POST", Ruta, new
        {
            tipo = "suelo",
            tramo = tramoAOtra,
            valor_m2 = "220.00",
            desde = hoy.AddDays(1),
            motivo = "Ajuste independiente en colonia vecina",
        });
        Assert.True(otraColonia == HttpStatusCode.Created, pOtra.ToString());
        Assert.Equal(1, pOtra.GetProperty("afectados").GetInt32());

        // Propuesta por colonia completa sigue igual: cuenta los 5 predios de colonia1 y aplica a todos sus tramos.
        var (creadaColonia, pColonia) = await Pedir(ges, "POST", Ruta, new
        {
            tipo = "suelo",
            objetivo = colonia1,
            valor_m2 = "500.00",
            desde = desdeColonia,
            motivo = "Actualización anual de toda la colonia",
        });
        Assert.True(creadaColonia == HttpStatusCode.Created, pColonia.ToString());
        Assert.Equal($"Suelo en la colonia {nombreColonia1}: $500.00 por m²", Texto(pColonia, "descripcion"));
        Assert.Equal(5, pColonia.GetProperty("afectados").GetInt32());
        var idColonia = pColonia.GetProperty("id").GetInt64();

        var (aprobadaColonia, _) = await Pedir(dir, "POST", $"{Ruta}/{idColonia}/decision", new { decision = "aprueba" });
        Assert.Equal(HttpStatusCode.OK, aprobadaColonia);
        Assert.Equal((350m, 350m, 150m), (await Valor(tramoA1, desdeCalle), await Valor(tramoA2, desdeCalle), await Valor(tramoB1, desdeCalle)));
        Assert.Equal((500m, 500m, 500m, 180m), (await Valor(tramoA1, desdeColonia), await Valor(tramoA2, desdeColonia), await Valor(tramoB1, desdeColonia), await Valor(tramoAOtra, desdeColonia)));
        Assert.True(await VigenciaCerradaEn(tramoA1, desdeCalle, desdeColonia));
        Assert.True(await VigenciaCerradaEn(tramoA2, desdeCalle, desdeColonia));
        Assert.True(await VigenciaCerradaEn(tramoB1, inicioOriginal, desdeColonia));
        Assert.True(await VigenciaAbiertaDesde(tramoA1, desdeColonia, 500m));
        Assert.True(await VigenciaAbiertaDesde(tramoA2, desdeColonia, 500m));
        Assert.True(await VigenciaAbiertaDesde(tramoB1, desdeColonia, 500m));
        Assert.True(await VigenciaAbiertaDesde(tramoAOtra, inicioOriginal, 180m));
    }

    /// <summary>RF-TRA-11: lo capturado se aplica al predio solo cuando el Director firma.</summary>
    [Fact]
    public async Task Rf_Tra_11_CapturaDeLaCedula()
    {
        var (cc, _, persona) = await Con(api, Rol.Ciudadano);
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, director, _) = await Con(api, Rol.Director);
        var (predio, uuid) = await Escenario.Predio(persona);
        await Escenario.AsignarClave(predio);
        await Escenario.Sql("INSERT INTO catalogo.tipologia_construccion (clave, descripcion) VALUES ('PRU-CAP', 'Prueba de captura') ON CONFLICT DO NOTHING");
        var tipologia = await Escalar<short>("SELECT tipologia_id FROM catalogo.tipologia_construccion WHERE clave = 'PRU-CAP'");
        var construccion = await Escalar<long>(
            "INSERT INTO cartografia.construccion (predio_id, tipologia_id, estado_conservacion, terminacion_obra, anio_construccion, area_m2) VALUES (@predio, @tipologia, 'Bueno', 'Completa', 1990, 40) RETURNING construccion_id",
            new { predio, tipologia });
        var coeficiente = await Escalar<short>("SELECT min(coeficiente_id) FROM catalogo.coeficiente WHERE aplica_a = 'terreno'");
        var (_, t) = await Pedir(cc, "POST", "/api/v1/tramites", new { tipo = "cedula", predio = uuid });
        var folio = Texto(t, "folio");
        var ruta = $"/api/v1/tramites/{folio}/captura";
        object Datos(string uso, string? suelo = null) => new
        {
            uso,
            estado_fisico = "construido",
            tipo_suelo = suelo,
            coeficientes = new[] { coeficiente },
            construcciones = new object[] { new { id = construccion, tipologia_id = tipologia, estado = "Bueno", terminacion = "Completa", anio = 1990, area_m2 = 40, niveles = 1 }, new { tipologia_id = tipologia, estado = "Bueno", terminacion = "Completa", anio = 2010, area_m2 = 40.5, niveles = 2 } },
        };
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ges, "PUT", ruta, Datos("comercial"))).Estado); // sin expediente
        foreach (var k in t.GetProperty("requisitos").EnumerateArray().Where(r => r.GetProperty("obligatorio").GetBoolean()).Select(r => Texto(r, "clave")).ToList())
        {
            await Subir(cc, folio, k);
        }
        await Escenario.EnviarARevision(cc, folio);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(cc, "GET", ruta)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(dir, "PUT", ruta, Datos("comercial"))).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(ges, "PUT", ruta, Datos("iglesia"))).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(ges, "PUT", ruta, Datos("comercial", "riego"))).Estado); // urbano
        var (e, v) = await Pedir(ges, "PUT", ruta, Datos("comercial"));
        Assert.True(e == HttpStatusCode.OK, v.ToString());
        Assert.True(v.GetProperty("capturada").GetBoolean());
        // Nombres legibles: los códigos de la base no llegan crudos a la pantalla.
        string[] Claves(string lista) => [.. v.GetProperty(lista).EnumerateArray().Select(o => o.GetProperty("clave").GetString()!)];
        Assert.Equal(["bueno", "regular", "malo"], Claves("conservaciones")); // «Bueno» ya está en la lista
        Assert.Equal(["terminada", "obra_negra", "Completa"], Claves("terminaciones")); // «Completa» es un valor viejo
        Assert.Contains(v.GetProperty("terminaciones").EnumerateArray(), o => o.GetProperty("nombre").GetString() == "Obra negra");
        Assert.Contains(v.GetProperty("coeficientes").EnumerateArray(), o => o.GetProperty("nombre").GetString() == "Topografía: pendiente fuerte");

        // #627: una construcción vacía o un estado o terminación fuera de la lista dan 422 y no cambian lo guardado.
        var antes = await Escalar<string>("SELECT datos::text FROM tramites.captura_cedula c JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio", new { folio });
        object Construccion(string estado, string terminacion) => new { tipologia_id = tipologia, estado, terminacion, anio = 2010, area_m2 = 10, niveles = 1 };
        foreach (var mala in new object?[] { null, Construccion("<script>alert(1)</script>", "terminada"), Construccion("bueno", "a medias") })
        {
            var (em, pm) = await Pedir(ges, "PUT", ruta, new { uso = "habitacional", estado_fisico = "construido", coeficientes = Array.Empty<short>(), construcciones = new[] { mala } });
            Assert.True(em == HttpStatusCode.UnprocessableEntity, pm.ToString());
        }
        Assert.Equal(antes, await Escalar<string>("SELECT datos::text FROM tramites.captura_cedula c JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio", new { folio }));
        // Lo que ya estaba (como «Completa») se puede seguir guardando.
        var (eg, pr) = await Pedir(ges, "PUT", ruta, Datos("comercial"));
        Assert.True(eg == HttpStatusCode.OK, pr.ToString());
        Assert.Equal("indefinido", await Escalar<string>("SELECT uso::text FROM cartografia.predio WHERE predio_id = @predio", new { predio }));

        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'por_autorizar' WHERE folio = @folio", new { folio });
        await Escenario.LlaveDe(director); // #235: con su privada en el servidor, como en producción
        var (e2, f) = await Pedir(dir, "POST", $"/api/v1/tramites/{folio}/firmar");
        Assert.True(e2 == HttpStatusCode.OK, f.ToString());
        Assert.Equal("comercial", await Escalar<string>("SELECT uso::text FROM cartografia.predio WHERE predio_id = @predio", new { predio }));
        Assert.Equal((1L, 1L), (await Escalar<long>("SELECT count(*) FROM cartografia.construccion WHERE predio_id = @predio AND vigente AND area_m2 = 40.5", new { predio }),
            await Escalar<long>("SELECT count(*) FROM cartografia.predio_coeficiente WHERE predio_id = @predio", new { predio })));
        Assert.True(await Escalar<bool>("SELECT vigente FROM cartografia.construccion WHERE construccion_id = @construccion", new { construccion })); // la que no cambió sigue igual
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ges, "PUT", ruta, Datos("industrial"))).Estado);
    }

    /// <summary>RF-TRA-12: la constancia no pasa a revisión hasta aceptarla con el código del correo.</summary>
    [Fact]
    public async Task Rf_Tra_12_LaConstanciaSeAceptaConCodigo()
    {
        var (cc, u, persona) = await Con(api, Rol.Ciudadano);
        var (otro, _, _) = await Con(api, Rol.Ciudadano);
        var (predio, uuid) = await Escenario.Predio(persona);
        await Escenario.AsignarClave(predio);
        var (_, t) = await Pedir(cc, "POST", "/api/v1/tramites", new { tipo = "no_adeudo", predio = uuid });
        var folio = Texto(t, "folio");
        var ruta = $"/api/v1/tramites/{folio}/aceptacion";
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir(otro, "POST", $"{ruta}/codigo")).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(cc, "POST", ruta, new { codigo = "000000" })).Estado); // todavía no hay código
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir(cc, "POST", $"{ruta}/codigo")).Estado);
        var texto = await Escalar<string>("SELECT c.payload->>'texto' FROM auditoria.cola_trabajo c JOIN seguridad.usuario x ON x.correo::text = c.payload->>'para' WHERE x.usuario_id = @u ORDER BY trabajo_id DESC LIMIT 1", new { u = u.Valor });
        var codigo = System.Text.RegularExpressions.Regex.Match(texto, @"(?m)^\d{6}$").Value;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(cc, "POST", ruta, new { codigo = codigo == "111111" ? "222222" : "111111" })).Estado);
        var (e, d) = await Pedir(cc, "POST", ruta, new { codigo });
        Assert.True((e, Texto(d, "estado")) == (HttpStatusCode.OK, "recibido"), d.ToString());
        await Escenario.EnviarARevision(cc, folio, queda: "por_pagar"); // #986: sin documentos que revisar
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(cc, "POST", $"{ruta}/codigo")).Estado);
    }

    /// <summary>#676: dos envíos seguidos del código (doble clic) mandan un solo correo y el primer código sigue sirviendo.</summary>
    [Fact]
    public async Task Rf_Tra_12_DobleEnvioDelCodigoNoGastaDosEnvios()
    {
        var (cc, u, persona) = await Con(api, Rol.Ciudadano);
        var (predio, uuid) = await Escenario.Predio(persona);
        await Escenario.AsignarClave(predio);
        var (_, t) = await Pedir(cc, "POST", "/api/v1/tramites", new { tipo = "no_adeudo", predio = uuid });
        var folio = Texto(t, "folio");
        var ruta = $"/api/v1/tramites/{folio}/aceptacion";
        const string correos = "SELECT count(*) FROM auditoria.cola_trabajo c JOIN seguridad.usuario x ON x.correo::text = c.payload->>'para' WHERE x.usuario_id = @u";

        // Los dos a la vez, como un doble clic: el trámite se bloquea y el segundo espera al primero.
        var envios = await Task.WhenAll(Pedir(cc, "POST", $"{ruta}/codigo"), Pedir(cc, "POST", $"{ruta}/codigo"));
        Assert.Equal([HttpStatusCode.Accepted, HttpStatusCode.Conflict], envios.Select(e => e.Estado).Order());
        Assert.Equal(1L, await Escalar<long>(correos, new { u = u.Valor }));
        Assert.Equal(1, await Escalar<int>("SELECT a.envios FROM tramites.aceptacion a JOIN tramites.tramite t ON t.tramite_id = a.tramite_id WHERE t.folio = @folio", new { folio }));

        // Pasado el minuto sí manda otro (cuenta como segundo envío).
        await Escenario.Sql(
            "UPDATE tramites.aceptacion a SET vence = vence - interval '61 seconds' FROM tramites.tramite t WHERE t.tramite_id = a.tramite_id AND t.folio = @folio",
            new { folio });
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir(cc, "POST", $"{ruta}/codigo")).Estado);
        Assert.Equal(2L, await Escalar<long>(correos, new { u = u.Valor }));

        // El código del último correo acepta la constancia.
        var texto = await Escalar<string>("SELECT c.payload->>'texto' FROM auditoria.cola_trabajo c JOIN seguridad.usuario x ON x.correo::text = c.payload->>'para' WHERE x.usuario_id = @u ORDER BY trabajo_id DESC LIMIT 1", new { u = u.Valor });
        var codigo = System.Text.RegularExpressions.Regex.Match(texto, @"(?m)^\d{6}$").Value;
        var (e, d) = await Pedir(cc, "POST", ruta, new { codigo });
        Assert.True(e == HttpStatusCode.OK, d.ToString());
    }

    /// <summary>RF-MOV-09: el dueño se opone en ventanilla y la controversia puede esperar pruebas o a un juez.</summary>
    [Fact]
    public async Task Rf_Mov_09_OposicionEnVentanillaYEspera()
    {
        var (ven, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var k = await CasoCambio(ven);
        var curp = await Escalar<string>("SELECT curp::text FROM padron.persona WHERE persona_id = @p", new { p = k.Vendedor.Valor });
        var ruta = $"/api/v1/tramites/{k.Folio}/oposicion-ventanilla";
        var espera = $"/api/v1/ordenes-trabajo/{k.Ot}/controversia/espera";
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", espera, new { tipo = "juez", motivo = "Juicio 12/2026" })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(dir, "POST", ruta, new { identificador = curp, motivo = "Es falso" })).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(ven, "POST", ruta, new { identificador = Escenario.CurpUnica().Valor, motivo = "No es dueño" })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir(ven, "POST", ruta, new { identificador = curp, motivo = "No firmé esa escritura" })).Estado);
        Assert.Equal("en_controversia", (await PredioCambio(k.Predio)).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir(dir, "POST", espera, new { tipo = "pruebas", motivo = "Falta la escritura" })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir(dir, "POST", espera, new { tipo = "juez", motivo = "Juicio 12/2026" })).Estado);
        var (_, d) = await Pedir(dir, "GET", $"/api/v1/ordenes-trabajo/{k.Ot}");
        Assert.Equal("juez", Texto(d.GetProperty("oposicion").GetProperty("oposiciones")[0], "espera"));
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{k.Ot}/rechazar", new { motivo = "No procede" })).Estado);
    }

    [Fact]
    public async Task Rf_Mov_01_AltaGuardaColoniaPuntoYTerreno()
    {
        var (cc, _, _) = await Con(api, Rol.Ciudadano);
        var (ges, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var colonia = await Colonia();
        double[] punto = [-94.43, 18.14];

        var (e, t) = await Pedir(cc, "POST", "/api/v1/tramites/alta", new
        {
            tipo_predio = "urbano",
            superficie_m2 = "120",
            colonia_id = colonia,
            domicilio = "Av. Universidad 1200",
            punto,
            terreno = "casa_2",
        });
        Assert.True(e == HttpStatusCode.Created, t.ToString());
        var folio = Texto(t, "folio");
        await ExpedienteAprobado(cc, ges, t);
        await Cobrar(cc, ges, dir, folio);

        var ot = await OtDe(ges, folio);
        var (ed, d) = await Pedir(ges, "GET", $"/api/v1/ordenes-trabajo/{ot}");
        Assert.True(ed == HttpStatusCode.OK, d.ToString());
        var puntoOt = d.GetProperty("punto").Deserialize<double[]>()!;
        Assert.Equal(2, puntoOt.Length);
        Assert.Equal(punto[0], puntoOt[0], 6);
        Assert.Equal(punto[1], puntoOt[1], 6);
        Assert.Equal("casa_2", Texto(d, "terreno"));
        var caja = d.GetProperty("caja_colonia").Deserialize<double[]>()!;
        Assert.Equal(4, caja.Length);
        Assert.True(caja[0] < punto[0] && punto[0] < caja[2] && caja[1] < punto[1] && punto[1] < caja[3], d.ToString());
    }

    [Fact]
    public async Task Rf_Mov_01_AltaRechazaPuntoFueraTerrenoInvalidoYSinColonia()
    {
        var (cc, _, _) = await Con(api, Rol.Ciudadano);
        var colonia = await Colonia();

        var (e1, p1) = await Pedir(cc, "POST", "/api/v1/tramites/alta", new
        {
            tipo_predio = "urbano",
            superficie_m2 = "120",
            colonia_id = colonia,
            domicilio = "Av. Universidad 1200",
            punto = new[] { -99.13, 19.43 },
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e1);
        Assert.True(p1.GetProperty("campos").TryGetProperty("punto", out _), p1.ToString());

        var (e2, p2) = await Pedir(cc, "POST", "/api/v1/tramites/alta", new
        {
            tipo_predio = "urbano",
            superficie_m2 = "120",
            colonia_id = colonia,
            domicilio = "Av. Universidad 1200",
            terreno = "castillo",
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e2);
        Assert.True(p2.GetProperty("campos").TryGetProperty("terreno", out _), p2.ToString());

        var (e3, p3) = await Pedir(cc, "POST", "/api/v1/tramites/alta", new
        {
            tipo_predio = "urbano",
            superficie_m2 = "120",
            domicilio = "Av. Universidad 1200",
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e3);
        Assert.True(p3.GetProperty("campos").TryGetProperty("colonia_id", out _), p3.ToString());
    }

    private sealed class CorreosEnMemoria : ICorreos
    {
        public List<EnviarCorreo> Enviados { get; } = [];

        public Task Enviar(EnviarCorreo mensaje, CancellationToken ct = default)
        {
            Enviados.Add(mensaje);
            return Task.CompletedTask;
        }
    }
}
