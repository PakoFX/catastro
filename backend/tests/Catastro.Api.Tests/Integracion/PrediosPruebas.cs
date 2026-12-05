using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Catastro.Core;
using Dapper;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// Portadas de crates/api/tests/predios.rs (RF-VIN, RF-MAP). Las de Rust que dependían de datagen (miles de
/// predios, claves fijas, folios de Tesorería) aquí arman sus propios predios, colonias y recibos.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class PrediosPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static Uri U(string ruta) => new(ruta, UriKind.Relative);

    private sealed record Respuesta(HttpStatusCode Estado, System.Net.Http.Headers.HttpResponseHeaders Cabeceras, string? Tipo, byte[] Cuerpo)
    {
        public JsonElement Json => Cuerpo.Length > 0 && Cuerpo[0] is (byte)'{' or (byte)'[' ? JsonElement.Parse(Cuerpo) : default;
    }

    private static async Task<Respuesta> Pedir(HttpClient http, HttpMethod metodo, string ruta, object? cuerpo = null, string? etag = null)
    {
        using var req = new HttpRequestMessage(metodo, U(ruta));
        if (cuerpo is not null)
        {
            req.Content = JsonContent.Create(cuerpo);
        }
        if (etag is not null)
        {
            req.Headers.TryAddWithoutValidation("If-None-Match", etag);
        }
        var r = await http.SendAsync(req);
        return new(r.StatusCode, r.Headers, r.Content.Headers.ContentType?.MediaType, await r.Content.ReadAsByteArrayAsync());
    }

    private static Task<Respuesta> Get(HttpClient http, string ruta, string? etag = null) => Pedir(http, HttpMethod.Get, ruta, null, etag);

    private static Task<Respuesta> Post(HttpClient http, string ruta, object cuerpo) => Pedir(http, HttpMethod.Post, ruta, cuerpo);

    private static string UrlDueno => Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!);

    private static async Task<T> Uno<T>(string sql, object? args = null)
    {
        await using var c = new NpgsqlConnection(UrlDueno);
        return await c.ExecuteScalarAsync<T>(sql, args) ?? throw new InvalidOperationException(sql);
    }

    private async Task<(HttpClient Http, PersonaId Persona)> Con(Rol rol)
    {
        var (http, u) = await Escenario.ClienteCon(api, rol);
        return (http, await Escenario.PersonaDe(u));
    }

    /// <summary>Predio activo de 8×8 m con clave y, si se da, su propietario al 100 % (como comun::predio_de_prueba).</summary>
    private static async Task<(long Id, Guid Uuid)> PredioActivo(PersonaId? dueno)
    {
        var p = await Escenario.Predio(dueno);
        await Escenario.AsignarClave(p.Id);
        return p;
    }

    /// <summary>Tesela XYZ que contiene el centroide del predio.</summary>
    private static async Task<string> TeselaDe(long predio, int z)
    {
        await using var c = new NpgsqlConnection(UrlDueno);
        var (lon, lat) = await c.QuerySingleAsync<(double, double)>(
            "SELECT ST_X(c), ST_Y(c) FROM (SELECT ST_Centroid(geom) c FROM cartografia.predio WHERE predio_id = @predio) t",
            new { predio });
        var n = (double)(1 << z);
        var x = Math.Floor((lon + 180.0) / 360.0 * n);
        var r = lat * Math.PI / 180.0;
        var y = Math.Floor((1.0 - Math.Log(Math.Tan(r) + 1.0 / Math.Cos(r)) / Math.PI) / 2.0 * n);
        return $"/api/v1/tiles/predios/{z}/{x}/{y}.mvt";
    }

    private static bool Contiene(byte[] bytes, Guid uuid) =>
        bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(uuid.ToString())) >= 0;

    /// <summary>RF-VIN-03 / RF-MAP-03: el ciudadano solo ve lo suyo; lo ajeno es 404.</summary>
    [Fact]
    public async Task Rf_Vin_03_CiudadanoVeSoloSusPredios()
    {
        var (ca, a) = await Con(Rol.Ciudadano);
        var (_, b) = await Con(Rol.Ciudadano);
        var (_, pa) = await PredioActivo(a);
        var (_, pb) = await PredioActivo(b);

        var r = await Get(ca, "/api/v1/predios/mios");
        Assert.Equal(HttpStatusCode.OK, r.Estado);
        Assert.Equal([pa], r.Json.EnumerateArray().Select(p => p.GetProperty("uuid").GetGuid()));

        var ficha = await Get(ca, $"/api/v1/predios/{pa}");
        Assert.Equal(HttpStatusCode.OK, ficha.Estado);
        Assert.Equal("64.00", ficha.Json.GetProperty("superficie_m2").GetString());
        Assert.Equal("64.00", ficha.Json.GetProperty("superficie_calc_m2").GetString());
        Assert.Equal("0.00", ficha.Json.GetProperty("saldo_predial").GetString());
        var ajena = await Get(ca, $"/api/v1/predios/{pb}");
        Assert.Equal(HttpStatusCode.NotFound, ajena.Estado);
        Assert.Equal("application/problem+json", ajena.Tipo);

        var geo = await Get(ca, $"/api/v1/predios/{pa}/geometria");
        Assert.Equal((HttpStatusCode.OK, "Feature"), (geo.Estado, geo.Json.GetProperty("type").GetString()));
        Assert.Equal("application/geo+json", geo.Tipo);
        Assert.Equal("MultiPolygon", geo.Json.GetProperty("geometry").GetProperty("type").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await Get(ca, $"/api/v1/predios/{pb}/geometria")).Estado);
        var todas = await Get(ca, "/api/v1/predios/mios/geometria");
        Assert.Equal(1, todas.Json.GetProperty("features").GetArrayLength());
        var props = todas.Json.GetProperty("features")[0].GetProperty("properties");
        Assert.False(string.IsNullOrEmpty(props.GetProperty("categoria").GetString())); // RF-MAP-07
        Assert.InRange(props.GetProperty("variante").GetInt32(), 0, 3);
        Assert.Equal(4, todas.Json.GetProperty("bbox").GetArrayLength());

        Assert.Equal(HttpStatusCode.Forbidden, (await Get(ca, "/api/v1/predios")).Estado); // la búsqueda es del personal
        using var anonimo = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get(anonimo, "/api/v1/predios/mios")).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(ca, "/api/v1/predios/no-es-uuid")).Estado);

        // Sin predios: colección vacía con bbox null.
        var (cc, _) = await Con(Rol.Ciudadano);
        var vacia = await Get(cc, "/api/v1/predios/mios/geometria");
        Assert.Equal(0, vacia.Json.GetProperty("features").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, vacia.Json.GetProperty("bbox").ValueKind);
    }

    /// <summary>
    /// RF-MAP-07: el volumen 3D sale del tipo de predio y es fijo por predio. El baldío queda plano, el lote
    /// enorme se queda bajo y la altura de cada categoría cae en su rango.
    /// </summary>
    [Fact]
    public async Task Rf_Map_07_VolumenIlustrativoPorCategoria()
    {
        var (baldio, _) = await Escenario.Predio(null);
        var (comercio, _) = await Escenario.Predio(null);
        var (publico, _) = await Escenario.Predio(null);
        var (obra, _) = await Escenario.Predio(null);
        var (enorme, _) = await Escenario.Predio(null);
        var (escuela, _) = await Escenario.Predio(null);
        await Escenario.Sql(
            """
            UPDATE cartografia.predio SET estado_fisico = 'baldio' WHERE predio_id = @baldio;
            UPDATE cartografia.predio SET estado_fisico = 'construido', uso = 'comercial' WHERE predio_id = @comercio;
            UPDATE cartografia.predio SET estado_fisico = 'construido', tipo_registro = 'institucion', superficie_m2 = 300 WHERE predio_id = @publico;
            UPDATE cartografia.predio SET estado_fisico = 'en_construccion' WHERE predio_id = @obra;
            UPDATE cartografia.predio SET estado_fisico = 'construido', superficie_m2 = 50000 WHERE predio_id = @enorme;
            UPDATE cartografia.predio SET estado_fisico = 'construido', tipo_registro = 'dominio_publico_municipal', superficie_m2 = 3000 WHERE predio_id = @escuela;
            """,
            new { baldio, comercio, publico, obra, enorme, escuela });

        await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
        async Task<Dictionary<long, (string Categoria, short Niveles, short Variante)>> Leer() =>
            (await c.QueryAsync<(long, string, short, short)>(
                """
                SELECT p.predio_id, v.categoria, v.niveles, v.variante
                  FROM cartografia.predio p CROSS JOIN LATERAL cartografia.volumen_3d(p) v
                 WHERE p.predio_id = ANY(@ids)
                """,
                new { ids = new[] { baldio, comercio, publico, obra, enorme, escuela } }))
            .ToDictionary(f => f.Item1, f => (f.Item2, f.Item3, f.Item4));

        var v = await Leer();
        Assert.Equal(("baldio", (short)0), (v[baldio].Categoria, v[baldio].Niveles));
        Assert.Equal("comercio", v[comercio].Categoria);
        Assert.InRange(v[comercio].Niveles, (short)1, (short)4);
        Assert.Equal("publico", v[publico].Categoria);
        Assert.InRange(v[publico].Niveles, (short)1, (short)3);
        Assert.Equal(("obra", (short)1), (v[obra].Categoria, v[obra].Niveles));
        Assert.Equal(("casa", (short)1), (v[enorme].Categoria, v[enorme].Niveles));
        Assert.Equal("escuela", v[escuela].Categoria);
        Assert.InRange(v[escuela].Niveles, (short)1, (short)2);
        // La escuela lleva barda y salones. El predio de prueba no tiene geometría y la manzana no dejaría ponerle
        // una grande: se calcula sobre una copia con un lote de 60 × 50 m dentro del municipio de pruebas.
        var partes = (await c.QueryAsync<(long, string)>(
            """
            SELECT p.predio_id, t.parte
              FROM cartografia.predio p
             CROSS JOIN LATERAL cartografia.partes_3d(jsonb_populate_record(p, jsonb_build_object('geom',
                   ST_AsEWKT(ST_Multi(ST_Transform(ST_MakeEnvelope(331000, 2001000, 331060, 2001050, 32615), 4326)))))) t
             WHERE p.predio_id = @escuela
            """,
            new { escuela })).ToList();
        Assert.Single(partes, x => x.Item2 == "barda");
        Assert.Contains(partes, x => x.Item2 == "salon");
        Assert.All(v.Values, x => Assert.InRange(x.Variante, (short)0, (short)3));
        Assert.Equal(v, await Leer()); // fijo: la segunda lectura da lo mismo
    }

    /// <summary>RF-MAP-03: la tesela del ciudadano no trae predios ajenos; la del personal sí.</summary>
    [Fact]
    public async Task Rf_Map_03_TeselaFiltradaPorRolConCache()
    {
        var (sa, a) = await Con(Rol.Ciudadano);
        var (sb, b) = await Con(Rol.Ciudadano);
        var (sv, _) = await Con(Rol.Gestor);
        var (ia, pa) = await PredioActivo(a);
        var (ib, pb) = await PredioActivo(b);
        // Predios contiguos: casi siempre en la misma tesela, a veces en la vecina.
        var (ruta, rutaB) = (await TeselaDe(ia, 17), await TeselaDe(ib, 17));

        var ta = await Get(sa, ruta);
        Assert.Equal(HttpStatusCode.OK, ta.Estado);
        Assert.Equal("application/vnd.mapbox-vector-tile", ta.Tipo);
        Assert.Equal("private, max-age=60", ta.Cabeceras.NonValidated["Cache-Control"].ToString());
        Assert.Contains("Cookie", ta.Cabeceras.Vary);
        Assert.True(Contiene(ta.Cuerpo, pa));
        foreach (var (sesion, ajeno, tesela) in new[] { (sa, pb, rutaB), (sb, pa, ruta) })
        {
            Assert.False(Contiene((await Get(sesion, tesela)).Cuerpo, ajeno), "un ciudadano no recibe predios ajenos en la tesela");
        }
        Assert.True(Contiene((await Get(sb, rutaB)).Cuerpo, pb));
        Assert.True(Contiene((await Get(sv, ruta)).Cuerpo, pa) && Contiene((await Get(sv, rutaB)).Cuerpo, pb), "ventanilla ve todo");

        var etag = ta.Cabeceras.ETag!.ToString();
        var otraVez = await Get(sa, ruta, etag);
        Assert.Equal(HttpStatusCode.NotModified, otraVez.Estado);
        Assert.Empty(otraVez.Cuerpo);
        Assert.Equal(HttpStatusCode.OK, (await Get(sa, ruta, "\"otro\"")).Estado);

        var lejos = await Get(sv, await TeselaDe(ia, 14));
        Assert.Equal(HttpStatusCode.OK, lejos.Estado);
        Assert.Empty(lejos.Cuerpo); // debajo de z15 no se dibujan predios
        var mala = await Get(sv, "/api/v1/tiles/predios/2/9/0.mvt");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mala.Estado);
        Assert.True(mala.Json.GetProperty("campos").TryGetProperty("x", out _));
        Assert.True((await Get(sv, "/api/v1/tiles/predios/23/0/0")).Json.GetProperty("campos").TryGetProperty("z", out _));
        Assert.True((await Get(sv, "/api/v1/tiles/predios/300/0/0")).Json.GetProperty("campos").TryGetProperty("z", out _));
        Assert.True((await Get(sv, "/api/v1/tiles/predios/15/0/abc.mvt")).Json.GetProperty("campos").TryGetProperty("y", out _));
        using var anonimo = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get(anonimo, ruta)).Estado);
    }

    /// <summary>RF-MAP-04: búsqueda del personal paginada, por clave, por colonia y por titular.</summary>
    [Fact]
    public async Task Rf_Map_04_BusquedaPaginadaDelPersonal()
    {
        // Tres predios propios en una colonia nueva, sobre una calle con valor de suelo vigente.
        var marca = Guid.CreateVersion7().ToString("N")[^10..];
        var coloniaNombre = $"Colonia {marca}";
        var colonia = await Uno<long>(
            """
            INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
            VALUES (@nombre, 'Colonia', '96400', ST_Multi(ST_Transform(ST_MakeEnvelope(329000, 1999000, 334000, 2004000, 32615), 4326)))
            RETURNING colonia_id
            """,
            new { nombre = coloniaNombre });
        var tramo = await Uno<long>(
            """
            WITH ca AS (INSERT INTO cartografia.calle (codigo_calle, tipo_vialidad, nombre) VALUES (@codigo, 'Calle', @calle) RETURNING calle_id),
                 t AS (INSERT INTO cartografia.tramo_calle (calle_id, colonia_id, geom)
                       SELECT calle_id, @colonia, ST_Transform(ST_SetSRID(ST_MakeLine(ST_MakePoint(330000, 2000000), ST_MakePoint(330100, 2000000)), 32615), 4326) FROM ca
                       RETURNING tramo_id),
                 v AS (INSERT INTO cartografia.valor_suelo (tramo_id, valor_m2, vigencia, autorizado)
                       SELECT tramo_id, 1850.00, daterange(current_date - 1, NULL), true FROM t)
            SELECT tramo_id FROM t
            """,
            new { codigo = $"PRE-{marca}", calle = $"Calle {marca}", colonia });
        var claves = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            var (_, persona) = await Con(Rol.Ciudadano);
            var (id, _) = await PredioActivo(persona);
            await Escenario.Sql(
                "UPDATE cartografia.predio SET colonia_id = @colonia, tramo_frente_id = @tramo WHERE predio_id = @id",
                new { colonia, tramo, id });
            claves.Add(await Uno<string>("SELECT clave_catastral::text FROM cartografia.predio WHERE predio_id = @id", new { id }));
        }
        var (sv, _) = await Con(Rol.Gestor);

        // Paginación: dos páginas distintas y un total que las abarca.
        var p1 = await Get(sv, "/api/v1/predios?pagina=1&por_pagina=1");
        var p2 = await Get(sv, "/api/v1/predios?pagina=2&por_pagina=1");
        Assert.Equal(HttpStatusCode.OK, p2.Estado);
        Assert.Equal(1, p2.Json.GetProperty("elementos").GetArrayLength());
        Assert.True(p2.Json.GetProperty("total").GetInt64() >= 3);
        Assert.NotEqual(p1.Json.GetProperty("elementos")[0].GetProperty("uuid").GetGuid(), p2.Json.GetProperty("elementos")[0].GetProperty("uuid").GetGuid());

        // Por clave completa: exactamente uno; por prefijo (sin los últimos dígitos): al menos ese.
        var porClave = await Get(sv, $"/api/v1/predios?q={claves[0]}");
        Assert.Equal(1, porClave.Json.GetProperty("total").GetInt64());
        Assert.Equal(claves[0], porClave.Json.GetProperty("elementos")[0].GetProperty("clave").GetString());
        var prefijo = await Get(sv, $"/api/v1/predios?q={claves[0][..14]}&por_pagina=100");
        Assert.True(prefijo.Json.GetProperty("total").GetInt64() >= 1);
        Assert.All(prefijo.Json.GetProperty("elementos").EnumerateArray(), e => Assert.StartsWith(claves[0][..14], e.GetProperty("clave").GetString(), StringComparison.Ordinal));

        // Colonias (público) y filtro por colonia: exactamente los tres.
        using var anonimo = api.CreateClient();
        var colonias = await Get(anonimo, "/api/v1/colonias");
        Assert.Equal(HttpStatusCode.OK, colonias.Estado);
        Assert.Equal("public, max-age=3600", colonias.Cabeceras.NonValidated["Cache-Control"].ToString());
        var mia = colonias.Json.EnumerateArray().Single(c => c.GetProperty("id").GetInt64() == colonia);
        Assert.Equal((coloniaNombre, "96400", 4), (mia.GetProperty("nombre").GetString(), mia.GetProperty("codigo_postal").GetString(), mia.GetProperty("bbox").GetArrayLength()));
        var porColonia = await Get(sv, $"/api/v1/predios?colonia={colonia}");
        Assert.Equal(3, porColonia.Json.GetProperty("total").GetInt64());
        var porNombre = await Get(sv, $"/api/v1/predios?q={Uri.EscapeDataString(coloniaNombre)}");
        Assert.Equal(3, porNombre.Json.GetProperty("total").GetInt64());
        var porCalle = await Get(sv, $"/api/v1/predios?q=calle%20{marca}");
        Assert.Equal(3, porCalle.Json.GetProperty("total").GetInt64()); // ILIKE: sin importar mayúsculas
        // `%` y `_` del usuario se buscan literales.
        Assert.Equal(0, (await Get(sv, $"/api/v1/predios?q=%25{marca}%25%25")).Json.GetProperty("total").GetInt64());

        var uuid = porColonia.Json.GetProperty("elementos")[0].GetProperty("uuid").GetGuid();
        var ficha = await Get(sv, $"/api/v1/predios/{uuid}");
        Assert.Equal(HttpStatusCode.OK, ficha.Estado);
        Assert.Equal("Prueba Integración", ficha.Json.GetProperty("titular").GetString());
        Assert.Equal("1850.00", ficha.Json.GetProperty("valor_suelo_m2").GetString()); // dinero como texto
        Assert.True(ficha.Json.GetProperty("valor_autorizado").GetBoolean());
        Assert.Equal((coloniaNombre, $"Calle {marca}"), (ficha.Json.GetProperty("colonia").GetString(), ficha.Json.GetProperty("calle_frente").GetString()));
        Assert.False(ficha.Json.GetProperty("exento").GetBoolean());

        var mucho = await Get(sv, "/api/v1/predios?por_pagina=101");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mucho.Estado);
        Assert.True(mucho.Json.GetProperty("campos").TryGetProperty("por_pagina", out _));
        var mal = await Get(sv, "/api/v1/predios?pagina=x");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mal.Estado);
        Assert.True(mal.Json.GetProperty("campos").TryGetProperty("q", out _));
        var (caja, _) = await Con(Rol.Administrador);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(caja, "/api/v1/predios")).Estado); // el administrador no ve predios
    }

    /// <summary>La notaría ve los predios de sus instrumentos y nada más.</summary>
    [Fact]
    public async Task NotariaVePrediosDeSuInstrumento()
    {
        var (http, usuario) = await Escenario.ClienteCon(api, Rol.Moral);
        var persona = await Escenario.PersonaDe(usuario);
        var (dentroId, dentro) = await PredioActivo(null);
        var (_, fuera) = await PredioActivo(null);
        await Escenario.Sql(
            """
            WITH n AS (INSERT INTO padron.notaria (numero, entidad, titular_id) VALUES (@numero, 'Pruebas', @persona)
                       RETURNING notaria_id),
                 u AS (UPDATE seguridad.usuario SET notaria_id = (SELECT notaria_id FROM n) WHERE usuario_id = @usuario),
                 i AS (INSERT INTO padron.instrumento_publico (notaria_id, numero, fecha)
                       SELECT notaria_id, '1', current_date FROM n RETURNING instrumento_id)
            INSERT INTO padron.instrumento_predio (instrumento_id, predio_id) SELECT instrumento_id, @predio FROM i
            """,
            new { numero = (int)(dentroId + 1000), persona = persona.Valor, usuario = usuario.Valor, predio = dentroId });

        var mios = await Get(http, "/api/v1/predios/mios");
        Assert.Equal([dentro], mios.Json.EnumerateArray().Select(p => p.GetProperty("uuid").GetGuid()));
        Assert.Equal(HttpStatusCode.OK, (await Get(http, $"/api/v1/predios/{dentro}")).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(http, $"/api/v1/predios/{fuera}")).Estado);
    }

    /// <summary>
    /// Predio de una persona física (con CURP) y dos recibos prediales; el último lleva el folio que vale.
    /// Regresa (CURP, folio del último recibo, uuid). En Rust salía de datagen.
    /// </summary>
    private static async Task<(string Curp, string Folio, Guid Uuid)> PredioVinculable()
    {
        var curp = Escenario.CurpUnica().Valor;
        var persona = await Uno<long>(
            """
            INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, apellido_materno, curp, rfc)
            VALUES ('fisica', 'Dueña', 'Vinculable', NULL, @curp, NULL) RETURNING persona_id
            """,
            new { curp });
        var (id, uuid) = await PredioActivo(new PersonaId(persona));
        var folio = $"TES-2026-{id:0000000}";
        await Escenario.Sql(
            """
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, folio_recibo, importe_base, pagado)
            VALUES (@id, 2025, 6, @viejo, 350, 350), (@id, 2026, 1, @folio, 350, 350)
            """,
            new { id, viejo = $"TES-2025-{id:0000000}", folio });
        return (curp, folio, uuid);
    }

    /// <summary>RF-VIN-01/02: vincular exige CURP/RFC del propietario + folio; repetir no duplica.</summary>
    [Fact]
    public async Task Rf_Vin_02_VincularConCurpYFolio()
    {
        var (sc, _) = await Con(Rol.Ciudadano);
        var (curp, folio, uuid) = await PredioVinculable();

        var mal = await Post(sc, "/api/v1/predios/vincular", new { curp, folio_recibo = "TES-1999-0000000" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mal.Estado);
        Assert.Equal(JsonValueKind.String, mal.Json.GetProperty("campos").GetProperty("folio_recibo").ValueKind);
        // El folio de un recibo anterior tampoco: solo el del último.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(sc, "/api/v1/predios/vincular", new { curp, folio_recibo = folio.Replace("2026", "2025", StringComparison.Ordinal) })).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(sc, $"/api/v1/predios/{uuid}")).Estado); // sin vincular no se ve

        var cuerpo = new { curp, folio_recibo = $"  {folio} " };
        var ok = await Post(sc, "/api/v1/predios/vincular", cuerpo);
        Assert.Equal(HttpStatusCode.OK, ok.Estado);
        Assert.Equal(uuid, ok.Json.GetProperty("uuid").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await Post(sc, "/api/v1/predios/vincular", cuerpo)).Estado); // repetir no duplica
        Assert.Equal(1, (await Get(sc, "/api/v1/predios/mios")).Json.GetArrayLength());
        Assert.Equal(HttpStatusCode.OK, (await Get(sc, $"/api/v1/predios/{uuid}")).Estado);

        var invalida = await Post(sc, "/api/v1/predios/vincular", new { curp = "NO-ES-CURP", folio_recibo = folio });
        Assert.Equal(JsonValueKind.String, invalida.Json.GetProperty("campos").GetProperty("curp").ValueKind);
        var ambos = await Post(sc, "/api/v1/predios/vincular", new { curp, rfc = "XAXX010101000", folio_recibo = folio });
        Assert.Equal(JsonValueKind.String, ambos.Json.GetProperty("campos").GetProperty("curp").ValueKind); // solo uno
        var sinFolio = await Post(sc, "/api/v1/predios/vincular", new { curp });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, sinFolio.Estado); // obligatorio (String en Rust)

        var (sv, _) = await Con(Rol.Gestor);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(sv, "/api/v1/predios/vincular", new { curp, folio_recibo = folio })).Estado);
    }

    /// <summary>RF-VIN-02: el folio es corto; 5 intentos fallidos en una hora bloquean (429).</summary>
    [Fact]
    public async Task Rf_Vin_02_BloqueoTrasCincoIntentos()
    {
        var (sc, _) = await Con(Rol.Ciudadano);
        var (curp, folio, _) = await PredioVinculable();
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(sc, "/api/v1/predios/vincular", new { curp, folio_recibo = "TES-0000-0000001" })).Estado);
        }
        var bloqueado = await Post(sc, "/api/v1/predios/vincular", new { curp, folio_recibo = folio });
        Assert.Equal(HttpStatusCode.TooManyRequests, bloqueado.Estado);
        Assert.Equal("demasiadas-solicitudes", bloqueado.Json.GetProperty("type").GetString());
    }

    /// <summary>
    /// Autorización por rol en cada ruta, con los permisos de la BD: ver propios (CIU, MOR), instrumento (MOR),
    /// todos (GES y DIR); ADM no ve predios. La ficha de un predio ajeno es 404 para CIU y MOR.
    /// </summary>
    [Theory]
    [InlineData(Rol.Ciudadano, 200, 403, 404, 422, 200)]
    [InlineData(Rol.Moral, 200, 403, 404, 422, 200)]
    [InlineData(Rol.Gestor, 403, 200, 200, 403, 200)]
    [InlineData(Rol.Director, 403, 200, 200, 403, 200)]
    [InlineData(Rol.Administrador, 403, 403, 403, 403, 403)]
    public async Task Rf_Map_PermisosPorRol(Rol rol, int mios, int buscar, int fichaAjena, int vincular, int tesela)
    {
        var (_, predio) = await PredioActivo(null);
        var (http, _) = await Con(rol);
        Assert.Equal((HttpStatusCode)mios, (await Get(http, "/api/v1/predios/mios")).Estado);
        Assert.Equal((HttpStatusCode)mios, (await Get(http, "/api/v1/predios/mios/geometria")).Estado);
        Assert.Equal((HttpStatusCode)buscar, (await Get(http, "/api/v1/predios")).Estado);
        Assert.Equal((HttpStatusCode)fichaAjena, (await Get(http, $"/api/v1/predios/{predio}")).Estado);
        Assert.Equal((HttpStatusCode)fichaAjena, (await Get(http, $"/api/v1/predios/{predio}/geometria")).Estado);
        // Vincular con un folio que no existe: CIU llega a la regla (422); los demás no pasan del permiso.
        Assert.Equal((HttpStatusCode)vincular, (await Post(http, "/api/v1/predios/vincular", new { curp = Escenario.CurpUnica().Valor, folio_recibo = "TES-0000-0000000" })).Estado);
        Assert.Equal((HttpStatusCode)tesela, (await Get(http, "/api/v1/tiles/predios/15/7000/14000")).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Get(http, "/api/v1/colonias")).Estado); // público
    }
}
