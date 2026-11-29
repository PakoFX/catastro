using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Api.Infra;
using Catastro.Core;
using Catastro.Core.Valores;
using Dapper;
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
        var a = JsonDocument.Parse(g!).RootElement.GetProperty("coordinates")[0].Deserialize<double[][]>()!;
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

    private static string Texto(JsonElement e, string p) => e.GetProperty(p).GetString()!;

    /// <summary>RF-MOV-01 / RF-EDI-01..04 (editor.rs): alta de punta a punta, con validación en vivo, dueño de la OT y regreso.</summary>
    [Fact]
    public async Task Rf_Edi_AltaDePuntaAPunta()
    {
        var (cc, _, ciu) = await Con(api, Rol.Ciudadano);
        var (ven, _, _) = await Con(api, Rol.Gestor);
        var (edi, editor, _) = await Con(api, Rol.Gestor);
        var (otroEdi, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (aut, _, _) = await Con(api, Rol.Autorizador);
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
        var (e2, t) = await Pedir(cc, "POST", "/api/v1/tramites/alta", new { tipo_predio = "urbano", superficie_m2 = "64", domicilio = "Calle Prueba 12" });
        Assert.True(e2 == HttpStatusCode.Created, t.ToString());
        Assert.Equal("alta", Texto(t, "tipo"));
        var folio = Texto(t, "folio");
        var predioUuid = t.GetProperty("predio_uuid").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await Pedir(cc, "GET", $"/api/v1/tramites/{folio}")).Estado); // el ciudadano ve su trámite de alta

        // --- Expediente: al aprobar el último documento se abre la OT ----------------
        var claves = t.GetProperty("requisitos").EnumerateArray().Where(r => r.GetProperty("obligatorio").GetBoolean())
            .Select(r => Texto(r, "clave")).ToList();
        Assert.Contains("CROQUIS", claves);
        t = await ExpedienteAprobado(cc, ven, t);
        Assert.True(Texto(t, "estado") == "por_autorizar", t.ToString());
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(dir, "POST", $"/api/v1/tramites/{folio}/firmar")).Estado); // el alta se autoriza desde su OT

        var (e3, l) = await Pedir(edi, "GET", "/api/v1/ordenes-trabajo");
        Assert.True(e3 == HttpStatusCode.OK, l.ToString());
        var ot = l.EnumerateArray().First(o => Texto(o, "tramite_folio") == folio);
        Assert.Equal(("abierta", "alta"), (Texto(ot, "estado"), Texto(ot, "tipo")));
        var id = ot.GetProperty("id").GetInt64();
        string Ruta(string s) => $"/api/v1/ordenes-trabajo/{id}{s}";
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(cc, "GET", "/api/v1/ordenes-trabajo")).Estado);

        // --- Validación en vivo ---------------------------------------------------------
        async Task<JsonElement> Validar(double[][] v)
        {
            var (ev, r) = await Pedir(edi, "POST", Ruta("/validar"), new { poligonos = new[] { v } });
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

        // --- Trazo, dueño de la OT, envío -------------------------------------------------
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir(edi, "POST", Ruta("/enviar"))).Estado); // sin borrador no se envía
        (e, p) = await Pedir(edi, "PUT", Ruta("/trazo"), new { poligonos = new[] { encima } });
        Assert.True(e == HttpStatusCode.UnprocessableEntity, p.ToString());
        var (e4, d) = await Pedir(edi, "PUT", Ruta("/trazo"), new { poligonos = new[] { libre } });
        Assert.True(e4 == HttpStatusCode.OK, d.ToString());
        Assert.Equal(("en_trazo", editor.Valor), (Texto(d, "estado"), d.GetProperty("editor_id").GetInt64()));
        Assert.True(d.GetProperty("validacion").GetProperty("valida").GetBoolean(), d.ToString());
        // Además de Rust: descartar el borrador regresa la OT a «abierta» sin lotes; se vuelve a trazar.
        (e, d) = await Pedir(edi, "DELETE", Ruta("/trazo"));
        Assert.Equal((HttpStatusCode.OK, "abierta", 0), (e, Texto(d, "estado"), d.GetProperty("lotes").GetArrayLength()));
        Assert.Equal(HttpStatusCode.OK, (await Pedir(edi, "PUT", Ruta("/trazo"), new { poligonos = new[] { libre } })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(otroEdi, "PUT", Ruta("/trazo"), new { poligonos = new[] { libre } })).Estado); // la OT ya es de otro editor
        (e, d) = await Pedir(edi, "POST", Ruta("/enviar"));
        Assert.True((e, Texto(d, "estado")) == (HttpStatusCode.OK, "por_autorizar"), d.ToString());

        // --- El Autorizador regresa y luego autoriza; el Director no (RF-ROL-02) --------------------
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(dir, "POST", Ruta("/autorizar"))).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(edi, "POST", Ruta("/autorizar"))).Estado); // el editor no autoriza
        // La base tampoco deja escribir al Director como autorizador de un alta.
        await using (var c = Dueno())
        {
            var x = await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync(
                "UPDATE tramites.orden_trabajo SET autorizada_por = (SELECT max(usuario_id) FROM seguridad.usuario JOIN seguridad.rol USING (rol_id) WHERE clave = 'DIR') WHERE ot_id = @id", new { id }));
            Assert.Equal("P0020", x.SqlState);
        }
        (e, d) = await Pedir(aut, "POST", Ruta("/regresar"), new { motivo = "Ajusta el frente" });
        Assert.True((e, Texto(d, "estado")) == (HttpStatusCode.OK, "en_trazo"), d.ToString());
        Assert.Equal("Ajusta el frente", Texto(d, "observaciones"));
        Assert.Equal(HttpStatusCode.OK, (await Pedir(edi, "POST", Ruta("/enviar"))).Estado);
        (e, d) = await Pedir(aut, "POST", Ruta("/autorizar"));
        Assert.True(e == HttpStatusCode.OK, d.ToString());
        Assert.Equal("cerrada", Texto(d, "estado"));
        var clave = Texto(d.GetProperty("predios")[0], "clave");
        ClaveCatastral.Nueva(clave);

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
        }
        var (_, tr) = await Pedir(cc, "GET", $"/api/v1/tramites/{folio}");
        Assert.True(Texto(tr, "estado") == "emitido", tr.ToString());
        Assert.Equal(clave, Texto(tr, "clave"));
    }

    /// <summary>RF-MOV-03/04, RF-EDI-05 (movimientos.rs): fusión de dos predios y subdivisión del resultado.</summary>
    [Fact]
    public async Task Rf_Mov_03_04_FusionYSubdivision()
    {
        var (cc, _, ciu) = await Con(api, Rol.Ciudadano);
        var (ven, _, _) = await Con(api, Rol.Gestor);
        var (edi, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (aut, _, _) = await Con(api, Rol.Autorizador);
        // El Autorizador solo ve altas: ninguna orden de otro movimiento (RLS).
        Assert.All((await Pedir(aut, "GET", "/api/v1/ordenes-trabajo")).Cuerpo.EnumerateArray(), o => Assert.Equal("alta", Texto(o, "tipo")));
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

        // La OT llega con la unión propuesta: un lote de 200 m² que valida.
        var id = await OtDe(edi, folio);
        string Ruta(string s) => $"/api/v1/ordenes-trabajo/{id}{s}";
        var (_, d) = await Pedir(edi, "GET", Ruta(""));
        Assert.True(d.GetProperty("lotes").GetArrayLength() == 1, d.ToString());
        Assert.True(d.GetProperty("validacion").GetProperty("valida").GetBoolean(), d.ToString());
        Assert.Equal(new[] { "resultado", "origen" }, d.GetProperty("predios").EnumerateArray().Select(x => Texto(x, "rol")).ToArray());
        var conserva = Texto(d.GetProperty("predios")[0], "clave");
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

        // --- Subdivisión del predio fusionado -----------------------------------------
        var madre = await Escalar<Guid>("SELECT uuid_publico FROM cartografia.predio WHERE clave_catastral = @conserva", new { conserva });
        (e2, t) = await PedirMov("subdivision", madre);
        Assert.True(e2 == HttpStatusCode.Created, t.ToString());
        folio = Texto(t, "folio");
        Assert.Contains("PLANO_LOTIFICACION", t.GetProperty("requisitos").ToString(), StringComparison.Ordinal);
        await ExpedienteAprobado(cc, ven, t);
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
        Assert.StartsWith("La suma de los lotes", await Validar(izq, media), StringComparison.Ordinal);
        var fuera = await Rect(cx, cy - 5, cx + 12, cy + 5);
        Assert.Equal("Los lotes salen del predio madre", await Validar(izq, fuera));
        Assert.Null(await Validar(izq, der)); // los lotes de la madre no son traslape

        (e, d) = await Pedir(edi, "PUT", Ruta("/trazo"), new { poligonos = new[] { izq, der } });
        Assert.True(e == HttpStatusCode.OK, d.ToString());
        await Pedir(edi, "POST", Ruta("/enviar"));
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
        var (_, tr) = await Pedir(cc, "GET", $"/api/v1/tramites/{folio}");
        Assert.True(Texto(tr, "estado") == "emitido", tr.ToString());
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
        Task<(HttpStatusCode, JsonElement)> PedirBaja() => Pedir(cc, "POST", "/api/v1/tramites/movimiento", new { tipo = "baja", predios = new[] { uuid } });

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

    private sealed record Caso(long Predio, string Folio, long Ot, PersonaId Vendedor, HttpClient VendedorHttp, PersonaId Comprador, HttpClient CompradorHttp);

    /// <summary>Predio con clave del vendedor; el comprador pide el cambio y ventanilla aprueba (cambio_propietario.rs::caso).</summary>
    private async Task<Caso> CasoCambio(HttpClient ven)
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
        (e, p) = await PedirCambio(vc, clave);
        Assert.True(e == HttpStatusCode.Conflict, p.ToString());
        Assert.Contains("Ya eres propietario", p.ToString(), StringComparison.Ordinal);
        var (e2, t) = await PedirCambio(cc, clave);
        Assert.True(e2 == HttpStatusCode.Created, t.ToString());
        (e, p) = await PedirCambio(cc, clave);
        Assert.True(e == HttpStatusCode.Conflict, $"movimiento en curso: {p}");
        var claves = t.GetProperty("requisitos").EnumerateArray().Select(r => Texto(r, "clave")).ToList();
        Assert.True(claves.Contains("INE") && claves.Contains("ESCRITURA"), t.ToString());

        var folio = Texto(t, "folio");
        await ExpedienteAprobado(cc, ven, t);
        var ot = await Escalar<long>(
            """
            SELECT o.ot_id FROM tramites.orden_trabajo o JOIN tramites.tramite t USING (tramite_id)
             WHERE t.folio = @folio AND o.estado = 'por_autorizar'
            """,
            new { folio });
        return new Caso(predio, folio, ot, v, vc, c, cc);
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
        Assert.Equal("comprador", Texto(d.GetProperty("oposicion"), "a_favor"));
        Assert.Equal("activo", (await PredioCambio(k.Predio)).Estado);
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
        await Escenario.Sql(
            """
            UPDATE tramites.oposicion SET plazo = current_date - 1
             WHERE tramite_id = (SELECT tramite_id FROM tramites.tramite WHERE folio = @folio)
            """,
            new { folio = k.Folio });
        (e, p) = await Oponer(k.VendedorHttp, k.Folio, "Llegué tarde pero me opongo");
        Assert.True(e == HttpStatusCode.Conflict, p.ToString());
        (e, d) = await Pedir(dir, "POST", $"/api/v1/ordenes-trabajo/{k.Ot}/autorizar");
        Assert.True((e, Texto(d, "estado")) == (HttpStatusCode.OK, "cerrada"), d.ToString());
        Assert.Equal(new[] { k.Comprador.Valor }, (await PredioCambio(k.Predio)).Propietarios);
    }

    /// <summary>Cambio de zona (cambio_zona.rs): ventanilla lo abre de oficio y el Director lo autoriza.</summary>
    [Fact]
    public async Task CambioDeZonaDeOficioLoAutorizaElDirector()
    {
        var (cc, _, ciu) = await Con(api, Rol.Ciudadano);
        var (ven, _, _) = await Con(api, Rol.Gestor);
        var (dir, _, _) = await Con(api, Rol.Director);
        var (predio, _) = await Escenario.Predio(ciu);
        await Escenario.AsignarClave(predio);
        var clave = await Escalar<string>("SELECT clave_catastral::text FROM cartografia.predio WHERE predio_id = @predio", new { predio });
        Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Abrir(HttpClient http, string zona, string motivo) =>
            Pedir(http, "POST", "/api/v1/ordenes-trabajo/cambio-zona", new { clave, tipo_zona = zona, motivo });
        const string Motivo = "Dictamen de desarrollo urbano 2026/114";

        Assert.Equal(HttpStatusCode.Forbidden, (await Abrir(cc, "suburbana", Motivo)).Estado); // solo ventanilla
        var (e, p) = await Abrir(ven, "suburbana", "corto");
        Assert.True(e == HttpStatusCode.UnprocessableEntity, p.ToString());
        var (e2, d) = await Abrir(ven, "suburbana", Motivo);
        Assert.True(e2 == HttpStatusCode.Created, d.ToString());
        Assert.Equal(("por_autorizar", "suburbana", Motivo), (Texto(d, "estado"), Texto(d.GetProperty("zona"), "propuesta"), Texto(d.GetProperty("zona"), "motivo")));
        Assert.Equal(HttpStatusCode.Conflict, (await Abrir(ven, "rural", Motivo)).Estado); // ya tiene un movimiento en curso

        var ruta = $"/api/v1/ordenes-trabajo/{d.GetProperty("id").GetInt64()}/autorizar";
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(ven, "POST", ruta)).Estado);
        (e, d) = await Pedir(dir, "POST", ruta);
        Assert.True((e, Texto(d, "estado")) == (HttpStatusCode.OK, "cerrada"), d.ToString());

        await using (var c = Dueno())
        {
            var r = await c.QuerySingleAsync<(string, long, string)>(
                """
                SELECT (SELECT tipo_zona::text FROM cartografia.predio WHERE predio_id = @predio),
                       (SELECT count(*) FROM tramites.ficha_catastral WHERE predio_id = @predio AND causa LIKE 'Cambio de zona a suburbana%'),
                       (SELECT t.estado::text FROM tramites.tramite t JOIN tramites.tramite_predio tp USING (tramite_id)
                         WHERE tp.predio_id = @predio AND t.tipo = 'cambio_zona')
                """,
                new { predio });
            Assert.Equal(("suburbana", 1L, "emitido"), r);
        }
        (e, p) = await Abrir(ven, "suburbana", Motivo);
        Assert.True(e == HttpStatusCode.UnprocessableEntity, $"ya está en esa zona: {p}");
    }
}
