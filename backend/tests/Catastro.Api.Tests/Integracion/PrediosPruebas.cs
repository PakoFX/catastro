using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Catastro.Core;
using Catastro.Core.Valores;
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

    private static Task CapturarConstrucciones(params long[] ids) => Escenario.Sql(
        """
        INSERT INTO catalogo.tipologia_construccion (clave, descripcion)
        VALUES ('PRU-3D', 'Prueba de volumen') ON CONFLICT DO NOTHING;
        INSERT INTO cartografia.construccion
            (predio_id, tipologia_id, estado_conservacion, terminacion_obra, anio_construccion, area_m2, niveles)
        SELECT p.id, t.tipologia_id, 'bueno', 'terminada', 2020, 40, 1
          FROM catalogo.tipologia_construccion t CROSS JOIN unnest(@ids) p(id)
         WHERE t.clave = 'PRU-3D';
        """, new { ids });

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

    /// <summary>
    /// #915: el Administrador elige una cuenta y ve sus predios (suyos y vinculados, con la caja para el mapa) y, de
    /// cada uno, lo que pidió: los trámites abiertos primero, la línea de tiempo (solicitud, se le pidió pagar, pagó
    /// con medio) y el total pagado. Ni el Gestor ni el ciudadano lo ven; una cuenta del personal o un predio que no
    /// existe son 404.
    /// </summary>
    [Fact]
    public async Task Eve_915_ElAdministradorVeLosPrediosDeUnaCuentaYLoQuePidio()
    {
        var (ciu, usuario) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var persona = await Escenario.PersonaDe(usuario);
        var (_, propio) = await PredioActivo(persona);
        var (_, otro) = await Con(Rol.Ciudadano);
        var (_, ajeno) = await PredioActivo(otro);
        await Escenario.Sql(
            """
            INSERT INTO padron.predio_vinculado (persona_id, predio_id, propietario_id, medio)
            SELECT @p, pp.predio_id, pp.persona_id, 'gestor' FROM cartografia.predio pr JOIN padron.propietario_predio pp USING (predio_id)
             WHERE pr.uuid_publico = @ajeno AND upper_inf(pp.vigencia) LIMIT 1
            """,
            new { p = persona.Valor, ajeno });

        // Dos cédulas del predio propio: la primera pagada con tarjeta y emitida; la segunda, abierta.
        var primera = await Post(ciu, "/api/v1/tramites", new { tipo = "cedula", predio = propio });
        Assert.Equal(HttpStatusCode.Created, primera.Estado);
        var folio1 = primera.Json.GetProperty("folio").GetString()!;
        await Escenario.Sql(
            """
            WITH o AS (INSERT INTO pagos.orden_pago (tramite_id, order_id, monto, fecha_limite, estado)
                       SELECT tramite_id, @orden, 250.00, now() + interval '72 hours', 'pagada' FROM tramites.tramite WHERE folio = @folio
                       RETURNING orden_pago_id)
            INSERT INTO pagos.pago (orden_pago_id, openpay_id, metodo, estado, monto, completado_en)
            SELECT orden_pago_id, @op, 'card', 'completed', 250.00, now() FROM o;
            UPDATE tramites.tramite SET estado = 'emitido' WHERE folio = @folio;
            """,
            new { folio = folio1, orden = $"CAT-915-{Guid.CreateVersion7():N}", op = $"tr{Guid.CreateVersion7():N}" });
        var segunda = await Post(ciu, "/api/v1/tramites", new { tipo = "cedula", predio = propio });
        Assert.Equal(HttpStatusCode.Created, segunda.Estado);
        var folio2 = segunda.Json.GetProperty("folio").GetString()!;

        var (adm, _) = await Escenario.ClienteCon(api, Rol.Administrador);
        var lista = await Get(adm, $"/api/v1/usuarios/{usuario.Valor}/predios");
        Assert.Equal(HttpStatusCode.OK, lista.Estado);
        var predios = lista.Json.GetProperty("predios").EnumerateArray().ToDictionary(x => x.GetProperty("uuid").GetGuid());
        Assert.Equal(("titular", "100.00"), (predios[propio].GetProperty("relacion").GetString(), predios[propio].GetProperty("porcentaje").GetString()));
        Assert.Equal(("vinculado", "gestor"), (predios[ajeno].GetProperty("relacion").GetString(), predios[ajeno].GetProperty("medio").GetString()));
        Assert.Equal(4, lista.Json.GetProperty("caja").GetArrayLength());

        var r = await Get(adm, $"/api/v1/usuarios/{usuario.Valor}/predios/{propio}/tramites");
        Assert.Equal(HttpStatusCode.OK, r.Estado);
        var tramites = r.Json.GetProperty("tramites").EnumerateArray().ToList();
        Assert.Equal([folio2, folio1], tramites.Select(t => t.GetProperty("folio").GetString()));
        Assert.True(tramites[0].GetProperty("abierto").GetBoolean());
        Assert.False(tramites[1].GetProperty("abierto").GetBoolean());
        var linea = tramites[1].GetProperty("linea").EnumerateArray().ToList();
        Assert.Equal("solicitud", linea[0].GetProperty("tipo").GetString());
        Assert.Contains(linea, p => p.GetProperty("tipo").GetString() == "orden" && p.GetProperty("monto").GetString() == "250.00");
        Assert.Contains(linea, p => p.GetProperty("tipo").GetString() == "pago" && p.GetProperty("medio").GetString() == "tarjeta");
        Assert.Equal(("250.00", "0.00"), (tramites[1].GetProperty("total_pagado").GetString(), tramites[0].GetProperty("total_pagado").GetString()));
        Assert.Equal("250.00", r.Json.GetProperty("total_pagado").GetString());

        // Del predio vinculado no pidió nada. Un predio inexistente o una cuenta del personal: 404.
        Assert.Empty((await Get(adm, $"/api/v1/usuarios/{usuario.Valor}/predios/{ajeno}/tramites")).Json.GetProperty("tramites").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await Get(adm, $"/api/v1/usuarios/{usuario.Valor}/predios/{Guid.CreateVersion7()}/tramites")).Estado);
        var (ges, gestor) = await Escenario.ClienteCon(api, Rol.Gestor);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(adm, $"/api/v1/usuarios/{gestor.Valor}/predios")).Estado);

        // Solo quien administra usuarios.
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(ges, $"/api/v1/usuarios/{usuario.Valor}/predios")).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(ciu, $"/api/v1/usuarios/{usuario.Valor}/predios/{propio}/tramites")).Estado);
    }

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

    private sealed record Pieza3D(string Caso, int Zoom, string Parte, double Base, double Alto, string Material,
        short Variante, bool Contenida, int Huecos, bool SinCruces, string Huella);

    /// <summary>#718: un lote partido por el borde de dos teselas lleva su número (capa «numeros») en una sola.</summary>
    [Fact]
    public async Task Rf_Map_02_ElNumeroDeLoteSaleUnaVezEntreDosTeselas()
    {
        var (http, dueno) = await Con(Rol.Ciudadano);
        using var cliente = http;
        var (id, uuid) = await PredioActivo(dueno);
        // El borde vertical de tesela z22 (cada ~10 m) más cercano al centro del predio: el lote se reduce a un metro
        // sobre ese borde, dentro de su propio terreno (sin salir del municipio ni encimarse con otro).
        const int Z = 22;
        var n = (double)(1 << Z);
        var lon = await Uno<double>("SELECT ST_X(ST_Centroid(geom)) FROM cartografia.predio WHERE predio_id = @id", new { id });
        var lat = await Uno<double>("SELECT ST_Y(ST_Centroid(geom)) FROM cartografia.predio WHERE predio_id = @id", new { id });
        var columna = Math.Round((lon + 180.0) / 360.0 * n);
        var borde = columna / n * 360.0 - 180.0;
        await Escenario.Sql(
            "UPDATE cartografia.predio SET uso = 'indefinido', geom = ST_Multi(ST_MakeEnvelope(@oeste, @sur, @este, @norte, 4326)) WHERE predio_id = @id",
            new { id, oeste = borde - 0.000004, este = borde + 0.000006, sur = lat - 0.000003, norte = lat + 0.000003 });
        var r = lat * Math.PI / 180.0;
        var fila = Math.Floor((1.0 - Math.Log(Math.Tan(r) + 1.0 / Math.Cos(r)) / Math.PI) / 2.0 * n);
        var izquierda = await Get(cliente, $"/api/v1/tiles/predios/{Z}/{columna - 1}/{fila}.mvt");
        var derecha = await Get(cliente, $"/api/v1/tiles/predios/{Z}/{columna}/{fila}.mvt");
        Assert.True(Contiene(izquierda.Cuerpo, uuid) && Contiene(derecha.Cuerpo, uuid)); // el polígono está en las dos
        static bool Numeros(byte[] mvt) => Encoding.ASCII.GetString(mvt).Contains("numeros", StringComparison.Ordinal);
        // El punto del lote (ST_PointOnSurface) cae a la derecha del borde: el número solo va ahí.
        Assert.Equal((false, true), (Numeros(izquierda.Cuerpo), Numeros(derecha.Cuerpo)));
    }

    [Fact]
    public async Task Rf_Map_03_LoteSinConstruccionVigenteNoTieneVolumen()
    {
        var (http, dueno) = await Con(Rol.Ciudadano);
        using var cliente = http;
        var (id, uuid) = await PredioActivo(dueno);
        await Escenario.Sql("UPDATE cartografia.predio SET uso = 'indefinido', superficie_m2 = 6000 WHERE predio_id = @id", new { id });
        var tesela = await TeselaDe(id, 18);

        async Task LoteVacio()
        {
            var geo = await Get(cliente, $"/api/v1/predios/{uuid}/geometria");
            Assert.Equal(HttpStatusCode.OK, geo.Estado);
            var p = geo.Json.GetProperty("properties");
            Assert.Equal("baldio", p.GetProperty("categoria").GetString());
            Assert.Equal(0, p.GetProperty("niveles").GetInt32());
            foreach (var fondo in new[] { "plano", "satelital" })
            {
                var mvt = await Get(cliente, $"{tesela}?fondo={fondo}");
                Assert.Equal(HttpStatusCode.OK, mvt.Estado);
                Assert.True(Contiene(mvt.Cuerpo, uuid));
                var capas = Encoding.ASCII.GetString(mvt.Cuerpo);
                Assert.Contains("baldio", capas, StringComparison.Ordinal);
                Assert.DoesNotContain("cuerpos", capas, StringComparison.Ordinal);
                Assert.DoesNotContain("partes", capas, StringComparison.Ordinal);
            }
            Assert.False(await Uno<bool>("SELECT EXISTS (SELECT 1 FROM cartografia.pieza_3d WHERE predio_id = @id)", new { id }));
        }

        await LoteVacio();
        await CapturarConstrucciones(id);
        var construida = await Get(cliente, $"/api/v1/predios/{uuid}/geometria");
        Assert.Equal(HttpStatusCode.OK, construida.Estado);
        Assert.Equal("casa", construida.Json.GetProperty("properties").GetProperty("categoria").GetString());
        Assert.Contains("cuerpos", Encoding.ASCII.GetString((await Get(cliente, $"{tesela}?fondo=plano")).Cuerpo), StringComparison.Ordinal);
        Assert.True(await Uno<bool>("SELECT EXISTS (SELECT 1 FROM cartografia.pieza_3d WHERE predio_id = @id)", new { id }));

        await Escenario.Sql("UPDATE cartografia.construccion SET vigente = false WHERE predio_id = @id", new { id });
        await LoteVacio();
    }

    /// <summary>RF-MAP-07: piezas ilustrativas dentro del lote, con detalle por zoom y fijas por predio.</summary>
    [Fact]
    public async Task Rf_Map_07_VolumenIlustrativoPorCategoria()
    {
        var (baldio, _) = await Escenario.Predio(null);
        var (comercio, _) = await Escenario.Predio(null);
        var (publico, _) = await Escenario.Predio(null);
        var (obra, _) = await Escenario.Predio(null);
        var (enorme, _) = await Escenario.Predio(null);
        var (escuela, _) = await Escenario.Predio(null);
        var (industria, _) = await Escenario.Predio(null);
        var (edificio, _) = await Escenario.Predio(null);
        await Escenario.Sql(
            """
            UPDATE cartografia.predio SET estado_fisico = 'baldio' WHERE predio_id = @baldio;
            UPDATE cartografia.predio SET estado_fisico = 'construido', uso = 'comercial' WHERE predio_id = @comercio;
            UPDATE cartografia.predio SET estado_fisico = 'construido', tipo_registro = 'institucion', superficie_m2 = 300 WHERE predio_id = @publico;
            UPDATE cartografia.predio SET estado_fisico = 'en_construccion' WHERE predio_id = @obra;
            UPDATE cartografia.predio SET estado_fisico = 'construido', superficie_m2 = 50000 WHERE predio_id = @enorme;
            UPDATE cartografia.predio SET estado_fisico = 'construido', tipo_registro = 'dominio_publico_municipal', superficie_m2 = 3000 WHERE predio_id = @escuela;
            UPDATE cartografia.predio SET estado_fisico = 'construido', uso = 'industrial' WHERE predio_id = @industria;
            UPDATE cartografia.predio
               SET estado_fisico = 'construido', superficie_m2 = 300, uuid_publico = (
                   SELECT u FROM (SELECT ('01932457-7800-7000-8000-' || lpad(i::text, 12, '0'))::uuid AS u
                                    FROM generate_series(1, 4096) i) candidatos
                    -- Sin los que ya usó otra corrida en la misma base (#335).
                    WHERE abs(hashtext(u::text)::bigint) % 12 = 0
                      AND NOT EXISTS (SELECT 1 FROM cartografia.predio q WHERE q.uuid_publico = candidatos.u)
                    ORDER BY u LIMIT 1)
             WHERE predio_id = @edificio;
            """,
            new { baldio, comercio, publico, obra, enorme, escuela, industria, edificio });
        await CapturarConstrucciones(comercio, publico, obra, enorme, escuela, industria, edificio);

        await using var c = new NpgsqlConnection(UrlDueno);
        async Task<Dictionary<long, (string Categoria, short Niveles, short Variante)>> Leer() =>
            (await c.QueryAsync<(long, string, short, short)>(
                """
                SELECT p.predio_id, v.categoria, v.niveles, v.variante
                  FROM cartografia.predio p CROSS JOIN LATERAL cartografia.volumen_3d(p) v
                 WHERE p.predio_id = ANY(@ids)
                """,
                new { ids = new[] { baldio, comercio, publico, obra, enorme, escuela, industria, edificio } }))
            .ToDictionary(f => f.Item1, f => (f.Item2, f.Item3, f.Item4));

        var v = await Leer();
        Assert.Equal(("baldio", (short)0), (v[baldio].Categoria, v[baldio].Niveles));
        Assert.Equal(("comercio", (short)1), (v[comercio].Categoria, v[comercio].Niveles));
        Assert.Equal("publico", v[publico].Categoria);
        Assert.InRange(v[publico].Niveles, (short)1, (short)3);
        Assert.Equal(("obra", (short)1), (v[obra].Categoria, v[obra].Niveles));
        Assert.Equal(("casa", (short)1), (v[enorme].Categoria, v[enorme].Niveles));
        Assert.Equal("escuela", v[escuela].Categoria);
        Assert.InRange(v[escuela].Niveles, (short)1, (short)2);
        Assert.Equal(("industria", (short)1), (v[industria].Categoria, v[industria].Niveles));
        Assert.Equal("edificio", v[edificio].Categoria);
        Assert.InRange(v[edificio].Niveles, (short)4, (short)12);
        Assert.All(v.Values, x => Assert.InRange(x.Variante, (short)0, (short)3));
        Assert.Equal(v, await Leer());

        // Se modelan copias con geometrías UTM controladas sin modificar la cartografía de pruebas.
        async Task<Pieza3D[]> LeerPiezas() => (await c.QueryAsync<Pieza3D>(
            """
            WITH lotes(caso, id, z, geom) AS (
                SELECT d.caso, d.id, d.z, ST_MakeEnvelope(0, 0, d.ancho, d.largo, 32615)
                  FROM (VALUES ('escuela', @escuela, 18, 50, 60), ('escuela', @escuela, 16, 50, 60),
                               ('longitudinal', @escuela, 18, 13, 60),
                               ('baldio', @baldio, 18, 10, 24), ('angosto', @enorme, 18, 0.7, 40),
                               ('minimo', @enorme, 18, 0.2, 40), ('casa', @enorme, 18, 12, 24),
                               ('industria', @industria, 18, 32, 50), ('obra', @obra, 18, 12, 24),
                               ('comercio', @comercio, 18, 12, 24), ('comercio', @comercio, 16, 12, 24),
                               ('publico', @publico, 18, 18, 30), ('edificio', @edificio, 18, 18, 30),
                               ('edificio', @edificio, 17, 18, 30), ('casa', @enorme, 17, 12, 24)) d(caso, id, z, ancho, largo)
                UNION ALL
                SELECT 'escuela_concava', @escuela, 18,
                       ST_GeomFromText('POLYGON((0 0,120 0,120 18,62 22,56 48,120 56,120 80,0 80,0 0))', 32615)
                UNION ALL
                SELECT 'irregular', @enorme, 18, ST_GeomFromText('POLYGON((0 0,16 0,16 5,5 5,5 27,0 27,0 0))', 32615)
                UNION ALL
                SELECT 'multiple', @enorme, 18, ST_GeomFromText('MULTIPOLYGON(((0 0,10 0,10 20,0 20,0 0)),((12 0,20 0,20 8,12 8,12 0)))', 32615)
                UNION ALL SELECT 'sin_geometria', @enorme, 18, NULL
            ), entradas AS (
                SELECT l.caso, l.z, p AS predio, ST_Multi(ST_Transform(ST_Translate(l.geom, 331000, 2001000), 4326)) AS lote
                  FROM lotes l JOIN cartografia.predio p ON p.predio_id = l.id
            ), piezas AS MATERIALIZED (
                SELECT e.caso, e.z, e.lote, t.*, row_number() OVER () AS n
                  FROM entradas e CROSS JOIN LATERAL cartografia.partes_3d(
                      jsonb_populate_record(e.predio, jsonb_build_object('geom', ST_AsEWKT(e.lote))), e.z) t
            )
            SELECT a.caso, a.z AS Zoom, a.parte, a.base, a.alto, a.material, a.variante,
                   ST_CoveredBy(a.geom, ST_Buffer(a.lote, 1e-9)) AND
                       (a.parte <> 'pabellon' OR ST_CoveredBy(ST_Transform(a.geom, 32615),
                           ST_Buffer(ST_Transform(a.lote, 32615), -3.999))) AND
                       (a.caso <> 'multiple' OR ST_CoveredBy(a.geom, ST_Buffer(ST_GeometryN(a.lote, 1), 1e-9))) AS Contenida,
                   ST_NumInteriorRings(ST_GeometryN(a.geom, 1)) AS Huecos,
                   NOT EXISTS (SELECT 1 FROM piezas b WHERE b.caso = a.caso AND b.z = a.z AND b.n <> a.n
                       AND greatest(a.base, b.base) + 1e-7 < least(a.alto, b.alto)
                       AND ST_Area(ST_Transform(ST_Intersection(a.geom, b.geom), 32615)) > 0.001) AS SinCruces,
                   ST_AsEWKT(a.geom) AS Huella
              FROM piezas a ORDER BY a.caso, a.z, a.parte, a.base, Huella
            """,
            new { baldio, comercio, publico, obra, enorme, escuela, industria, edificio })).ToArray();
        var piezas = await LeerPiezas();
        Assert.All(piezas, p =>
        {
            Assert.True(p.Contenida, $"{p.Caso}: {p.Parte} dentro del lote");
            Assert.True(p.SinCruces, $"{p.Caso}: {p.Parte} sin volumen superpuesto");
            Assert.True(p.Base >= 0 && p.Alto > p.Base);
            Assert.InRange(p.Variante, (short)0, (short)3);
        });
        Assert.Equal(piezas, await LeerPiezas());
        Assert.DoesNotContain(piezas, p => p.Caso is "baldio" or "minimo" or "sin_geometria");
        foreach (var caso in new[] { "casa", "angosto", "irregular", "multiple", "industria", "obra", "comercio", "publico", "edificio" })
        {
            Assert.Contains(piezas, p => p.Caso == caso);
        }
        foreach (var caso in new[] { "escuela", "escuela_concava" })
        {
            var campus = piezas.Where(p => p.Caso == caso && p.Zoom == 18).ToArray();
            var barda = Assert.Single(campus, p => p.Parte == "barda");
            Assert.Equal(2.4, barda.Alto);
            Assert.Equal(0, barda.Huecos); // el hueco de acceso abre el anillo de la barda
            Assert.True(campus.Count(p => p.Parte == "pabellon" && p.Base == 0) >= 3, caso);
            foreach (var parte in new[] { "marquesina", "patio", "pasillo", "cancha" })
            {
                Assert.Contains(campus, p => p.Parte == parte);
            }
        }
        Assert.Single(piezas, p => p.Caso == "longitudinal" && p.Parte == "pabellon" && p.Base == 0);
        Assert.Contains(piezas, p => p.Caso == "escuela" && p.Zoom == 16 && p.Parte == "pabellon");
        Assert.Contains(piezas, p => p.Caso == "escuela" && p.Zoom == 16 && p.Parte == "barda");
        Assert.Single(piezas, p => p.Caso == "edificio" && p.Zoom == 17 && p.Parte == "podio");
        Assert.Contains(piezas, p => p.Caso == "edificio" && p.Zoom == 17 && p.Parte == "torre" && p.Material == "vidrio");
        Assert.All(piezas.Where(p => p.Zoom < 18), p =>
            Assert.Contains(p.Parte, new[] { "cuerpo", "cubierta", "barda", "pabellon", "toldo", "techo_alto", "podio",
                "torre", "pretil", "tinaco", "puerta", "ventana", "aparador", "letrero" }));
        Assert.Contains(piezas, p => p.Caso == "casa" && p.Parte == "barda" && p.Alto == 1.8);
        Assert.Contains(piezas, p => p.Caso == "casa" && p.Parte == "ventana" && p.Material == "vidrio");
        Assert.Contains(piezas, p => p.Caso == "casa" && p.Parte == "puerta");
        Assert.Contains(piezas, p => p.Caso == "comercio" && p.Parte == "aparador" && p.Alto - p.Base > 2.8);
        Assert.Contains(piezas, p => p.Caso == "comercio" && p.Parte == "toldo" && p.Zoom == 16);
    }

    [Theory]
    [InlineData("indefinido", "institucion", "escuela", 158543, "POLYGON((0 0,430 0,430 430,270 430,270 166.43,170 166.43,170 430,0 430,0 0))")]
    [InlineData("comercial", "privado", "comercio", 26400, "POLYGON((0 0,180 0,180 130,150 130,150 150,0 150,0 0))")]
    [InlineData("comercial", "privado", "comercio", 497882, "POLYGON((0 0,700 0,700 658.82,600 658.82,600 720,0 720,0 0))")]
    [InlineData("indefinido", "privado", "escuela", 70000, "POLYGON((0 0,700 0,700 100,0 100,0 0))")]
    [InlineData("habitacional", "privado", "casa", 70000, "POLYGON((0 0,350 0,350 200,0 200,0 0))")]
    public async Task Rf_Map_07_ConjuntoDeLoteGrandeRecortado(string uso, string registro, string categoria,
        int superficie, string wkt)
    {
        var (id, _) = await PredioActivo(null);
        await CapturarConstrucciones(id);
        await using var c = new NpgsqlConnection(UrlDueno);
        await c.OpenAsync();
        await using var tx = await c.BeginTransactionAsync();
        await c.ExecuteAsync(
            """
            UPDATE cartografia.predio
               SET geom = ST_Multi(ST_Transform(ST_Translate(ST_GeomFromText(@wkt, 32615), 331000, 2001000), 4326)),
                   uso = @uso::catalogo.uso_predio, superficie_m2 = @superficie,
                   tipo_registro = @registro::catalogo.tipo_registro, estado_fisico = 'construido',
                   tramo_frente_id = NULL, nivel = '01'
             WHERE predio_id = @id
            """, new { id, uso, registro, superficie, wkt }, tx);
        var piezas = (await c.QueryAsync<(int Zoom, string Categoria, string Parte, int Huellas, bool Valida, bool SinCruces)>(
            """
            WITH entrada AS (
                SELECT p.geom, p AS predio FROM cartografia.predio p WHERE p.predio_id = @id
            ), piezas AS MATERIALIZED (
                SELECT z, v.categoria, t.*, e.geom AS lote, row_number() OVER () AS n
                  FROM entrada e CROSS JOIN (VALUES (15), (16), (17), (18)) AS zoom(z)
                 CROSS JOIN LATERAL cartografia.volumen_3d(e.predio) v
                 CROSS JOIN LATERAL cartografia.partes_3d(e.predio, z) t
            )
            SELECT a.z, a.categoria, a.parte, ST_NumGeometries(a.geom),
                   a.base >= 0 AND a.alto > a.base AND ST_CoveredBy(a.geom, ST_Buffer(a.lote, 1e-9))
                       AND (a.parte NOT IN ('pabellon', 'rectoria', 'biblioteca') OR
                           ST_CoveredBy(ST_Transform(a.geom, 32615), ST_Buffer(ST_Transform(a.lote, 32615), -5.999, 'join=mitre')))
                       AND NOT EXISTS (SELECT 1 FROM ST_Dump(a.geom) d
                           WHERE ST_Area(ST_Transform(d.geom, 32615)) + 1e-6 < CASE WHEN a.z < 18 THEN 8 ELSE 2 END),
                   NOT EXISTS (SELECT 1 FROM piezas b WHERE b.z = a.z AND b.n <> a.n
                       AND greatest(a.base, b.base) + 1e-7 < least(a.alto, b.alto)
                       AND ST_Area(ST_Transform(ST_Intersection(a.geom, b.geom), 32615)) > 0.001)
              FROM piezas a
            """, new { id }, tx)).ToArray();
        Assert.DoesNotContain(piezas, p => p.Zoom == 15);
        foreach (var z in new[] { 16, 17, 18 })
        {
            var delZoom = piezas.Where(p => p.Zoom == z).ToArray();
            Assert.InRange(delZoom.Length, 2, z < 18 ? 16 : 40);
            Assert.True(delZoom.Where(p => p.Parte is "pabellon" or "rectoria" or "biblioteca" or "cuerpo").Sum(p => p.Huellas) > 1);
            if (superficie == 158543)
            {
                Assert.InRange(delZoom.Where(p => p.Parte == "pabellon").Sum(p => p.Huellas), 6, 11);
            }
            if (z < 18)
            {
                Assert.All(delZoom, p => Assert.Contains(p.Parte,
                    new[] { "rectoria", "biblioteca", "pabellon", "cuerpo", "cubierta", "barda", "toldo" }));
            }
            else if (superficie == 158543)
            {
                Assert.InRange(delZoom.Length, 24, 40);
            }
            else if (superficie == 497882)
            {
                Assert.InRange(delZoom.Length, 32, 40);
            }
        }
        Assert.All(piezas, p =>
        {
            Assert.Equal(categoria, p.Categoria);
            Assert.True(p.Valida && p.SinCruces, p.Parte);
        });
        foreach (var parte in categoria switch
        {
            "escuela" => new[] { "rectoria", "biblioteca", "pabellon", "barda", "patio", "cancha", "estacionamiento", "ventana" },
            "comercio" => new[] { "cuerpo", "toldo", "plaza", "estacionamiento", "pasillo", "aparador" },
            _ => new[] { "cuerpo", "calle", "patio", "ventana" },
        })
        {
            Assert.Contains(piezas, p => p.Zoom == 18 && p.Parte == parte);
        }

        var cache = await c.QueryAsync<(int Zoom, int Filas, int Aulas, bool Validas)>(
            """
            SELECT CASE t.nivel WHEN 'medio' THEN 17 ELSE 18 END, count(*)::int,
                   coalesce(sum(ST_NumGeometries(t.geom)) FILTER (WHERE t.parte = 'pabellon'), 0)::int,
                   bool_and(t.base >= 0 AND t.alto > t.base AND NOT ST_IsEmpty(t.geom) AND ST_IsValid(t.geom)
                            AND ST_CoveredBy(t.geom, ST_Buffer(ST_Transform(p.geom, 3857), 0.01)))
              FROM cartografia.pieza_3d t JOIN cartografia.predio p USING (predio_id)
             WHERE t.predio_id = @id AND t.parte <> 'plano'
             GROUP BY t.nivel ORDER BY 1
            """, new { id }, tx);
        Assert.Equal([17, 18], cache.Select(p => p.Zoom));
        foreach (var (zoom, filas, aulas, validas) in cache)
        {
            Assert.True(validas);
            Assert.Equal(piezas.Count(p => p.Zoom == zoom), filas);
            Assert.Equal(piezas.Where(p => p.Zoom == zoom && p.Parte == "pabellon").Sum(p => p.Huellas), aulas);
        }
    }

    [Theory]
    [InlineData("edificio", false)]
    [InlineData("edificio", true)]
    [InlineData("casa", false)]
    [InlineData("casa", true)]
    public async Task Rf_Map_07_DetalleMedioEnSatelitalDesdeZ16(string categoria, bool cacheado)
    {
        var (http, dueno) = await Con(Rol.Ciudadano);
        using var cliente = http;
        var (id, _) = await PredioActivo(dueno);
        var torre = categoria == "edificio";
        var lado = cacheado ? 80 : 24;
        // Nivel 01 cambia la clave: el dígito verificador se recalcula (#335). Si no, el predio queda con una clave
        // inválida y la búsqueda del personal falla con 422 en la siguiente corrida sobre la misma base.
        var actual = await Uno<string>("SELECT clave_catastral FROM cartografia.predio WHERE predio_id = @id", new { id });
        var digito = ClaveCatastral.Componer(new PartesClave(
            actual[..2], actual[2..5], actual[5..9], actual[9..11], actual[11..14], actual[14..17], "01", actual[19..21])).Valor[21..];
        await Escenario.Sql(
            """
            WITH centro AS (
                SELECT ST_Transform(ST_SetSRID(ST_MakePoint(331150, 2001150), 32615), 3857) AS p,
                       ST_TileEnvelope(0, 0, 0) AS mundo
            ), tesela AS (
                SELECT ST_TileEnvelope(16,
                    floor((ST_X(p) - ST_XMin(mundo)) * 65536 / (ST_XMax(mundo) - ST_XMin(mundo)))::int,
                    floor((ST_YMax(mundo) - ST_Y(p)) * 65536 / (ST_YMax(mundo) - ST_YMin(mundo)))::int) AS geom
                  FROM centro
            )
            UPDATE cartografia.predio
               SET geom = ST_Multi(ST_Transform(ST_Expand(ST_Transform(ST_Centroid(t.geom), 32615), @lado / 2.0), 4326)),
                   superficie_m2 = 300, uso = 'habitacional', tipo_registro = 'privado', estado_fisico = 'construido',
                   -- #743: con torre solo ~1 de cada 48 uuid sirve; con 256 candidatos a veces no quedaba ninguno (NULL).
                   -- Con 4096, quedarse sin candidato es imposible en la práctica; ×10000 evita choques entre predios.
                   tramo_frente_id = NULL, nivel = '01', digito_verificador = @digito, uuid_publico = (
                       SELECT d.u FROM generate_series(1, 4096) i
                        CROSS JOIN LATERAL (SELECT ('01932457-7900-7000-8000-' || lpad((@id * 10000 + i)::text, 12, '0'))::uuid AS u) d
                        CROSS JOIN LATERAL (SELECT abs(hashtext(d.u::text)::bigint) AS n) h
                        WHERE (h.n % 12 = 0) = @torre AND (h.n / 10000) % 4 = 0
                        ORDER BY d.u LIMIT 1)
              FROM tesela t WHERE predio_id = @id
            """, new { id, lado, torre, digito });
        await CapturarConstrucciones(id);

        Assert.Equal(cacheado, await Uno<bool>(
            "SELECT EXISTS (SELECT 1 FROM cartografia.pieza_3d WHERE predio_id = @id AND nivel = 'medio' AND material = 'vidrio')",
            new { id }));
        var ruta = await TeselaDe(id, 16);
        var satelital = await Get(cliente, ruta + "?fondo=satelital");
        Assert.Equal(HttpStatusCode.OK, satelital.Estado);
        var partes = Encoding.ASCII.GetString(satelital.Cuerpo);
        Assert.Contains("partes", partes, StringComparison.Ordinal);
        Assert.DoesNotContain("cuerpos", partes, StringComparison.Ordinal);
        Assert.Contains("vidrio", partes, StringComparison.Ordinal);
        Assert.Contains("pretil", partes, StringComparison.Ordinal);
        if (torre)
        {
            Assert.Contains("torre", partes, StringComparison.Ordinal);
            // Lo precalculado va completo en todo zoom; lo armado en vivo, en nivel medio.
            Assert.Equal(cacheado, partes.Contains("maquinas", StringComparison.Ordinal));
        }
        else
        {
            Assert.Contains("ventana", partes, StringComparison.Ordinal);
            Assert.Contains("puerta", partes, StringComparison.Ordinal);
            Assert.Contains("tinaco", partes, StringComparison.Ordinal);
            Assert.Equal(cacheado, partes.Contains("barda", StringComparison.Ordinal));
        }

        var plano = await Get(cliente, ruta + "?fondo=plano");
        Assert.Equal(HttpStatusCode.OK, plano.Estado);
        var cuerpos = Encoding.ASCII.GetString(plano.Cuerpo);
        Assert.Contains("cuerpos", cuerpos, StringComparison.Ordinal);
        Assert.DoesNotContain("partes", cuerpos, StringComparison.Ordinal);
        Assert.DoesNotContain("vidrio", cuerpos, StringComparison.Ordinal);
        Assert.DoesNotContain("tinaco", cuerpos, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rf_Map_07_CacheParcialSeActualizaAlCambiarTrazoOSuperficie()
    {
        var (referencia, _) = await PredioActivo(null);
        var id = await Uno<long>(
            """
            INSERT INTO cartografia.predio (tipo_predio, superficie_m2, estado_fisico, geom, nivel)
            SELECT 'urbano', 64, 'construido', geom, '01' FROM cartografia.predio WHERE predio_id = @referencia
            RETURNING predio_id
            """, new { referencia });
        await CapturarConstrucciones(id);
        await using var c = new NpgsqlConnection(UrlDueno);
        async Task<(bool Medio, bool Alto, double X, double Altura)> Leer() =>
            await c.QuerySingleAsync<(bool, bool, double, double)>(
                """
                SELECT bool_or(nivel = 'medio' AND parte <> 'plano'), bool_or(nivel = 'alto'),
                       max(ST_XMin(geom)) FILTER (WHERE parte = 'plano'), max(alto) FILTER (WHERE parte = 'plano')
                  FROM cartografia.pieza_3d WHERE predio_id = @id
                """, new { id });

        Task<long> Piezas() => c.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM cartografia.pieza_3d WHERE predio_id = @id", new { id });

        Assert.Equal(0L, await Piezas());
        await c.ExecuteAsync("UPDATE cartografia.predio SET superficie_m2 = 5000 WHERE predio_id = @id", new { id });
        Assert.Equal(0L, await Piezas());
        await c.ExecuteAsync("UPDATE cartografia.predio SET superficie_m2 = 5001 WHERE predio_id = @id", new { id });
        var inicial = await Leer();
        Assert.True(inicial.Medio && inicial.Alto);
        await c.ExecuteAsync(
            """
            UPDATE cartografia.predio
               SET geom = ST_Multi(ST_Transform(ST_Translate(ST_Transform(geom, 32615), 1, 0), 4326))
             WHERE predio_id = @id
            """, new { id });
        var movida = await Leer();
        Assert.True(movida.Medio && movida.Alto);
        Assert.InRange(movida.X - inicial.X, 0.9, 1.2);
        Assert.Equal(inicial.Altura, movida.Altura);
        Assert.Equal(1L, await Uno<long>(
            "SELECT count(*) FROM cartografia.pieza_3d WHERE predio_id = @id AND parte = 'plano'", new { id }));

        // La superficie registrada cambia la categoría a escuela aunque el trazo siga igual.
        await c.ExecuteAsync("UPDATE cartografia.predio SET superficie_m2 = 60000 WHERE predio_id = @id", new { id });
        var escuela = await Leer();
        Assert.True(escuela.Medio && escuela.Alto);
        Assert.Equal(14.0, escuela.Altura);

        // Una escuela pequeña entra por su categoría y sale al volver a ser un lote común.
        await c.ExecuteAsync(
            "UPDATE cartografia.predio SET superficie_m2 = 2500, tipo_registro = 'institucion' WHERE predio_id = @id",
            new { id });
        Assert.True((await Leer()).Alto);
        await c.ExecuteAsync(
            "UPDATE cartografia.predio SET superficie_m2 = 64, tipo_registro = 'privado' WHERE predio_id = @id",
            new { id });
        Assert.Equal(0L, await Piezas());
    }

    /// <summary>RF-MAP-03: la tesela del ciudadano no trae predios ajenos; la del personal sí.</summary>
    [Fact]
    public async Task Rf_Map_03_TeselaFiltradaPorRolConCache()
    {
        var (sa, usuario) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var a = await Escenario.PersonaDe(usuario);
        var (sb, b) = await Con(Rol.Ciudadano);
        var (sv, _) = await Con(Rol.Gestor);
        var (ia, pa) = await PredioActivo(a);
        var (ib, pb) = await PredioActivo(b);
        // El mínimo geométrico es de 400 m² en z13 y 175 en z14. El segundo
        // lote entra desde z14 con sus 180 m² geométricos, aunque se cachee por su área registrada.
        // La pareja se corre según el id (#335): en una posición fija chocaba (traslape) con la de una corrida anterior.
        // Debajo de la cuadrícula del Escenario (y < 2 000 000), dentro del municipio de prueba.
        var dx = ia % 20 * 50;
        var dy = ia / 20 % 18 * 50;
        await Escenario.Sql(
            """
            UPDATE cartografia.predio
               SET geom = ST_Multi(ST_Transform(ST_MakeEnvelope(329100 + @dx, 1999100 + @dy, 329120 + @dx, 1999124 + @dy, 32615), 4326)),
                   superficie_m2 = 25000, estado_fisico = 'construido'
             WHERE predio_id = @ia;
            UPDATE cartografia.predio
               SET geom = ST_Multi(ST_Transform(ST_MakeEnvelope(329131 + @dx, 1999100 + @dy, 329143 + @dx, 1999115 + @dy, 32615), 4326)),
                   superficie_m2 = 25000, uso = 'comercial', estado_fisico = 'construido'
             WHERE predio_id = @ib;
            """, new { ia, ib, dx, dy });
        await CapturarConstrucciones(ia, ib);
        var ctx = new Contexto(new Actor(usuario, a, Rol.Ciudadano), Guid.CreateVersion7());
        await using (var tx = await api.Pg.Iniciar(ctx))
        {
            const string Consulta = """
                SELECT DISTINCT predio_id
                  FROM cartografia.leer_piezas_3d(ST_TileEnvelope(0, 0, 0), @ids)
                 WHERE nivel = 'alto'
                """;
            var visibles = await tx.Conexion.QueryAsync<long>(tx.Cmd(Consulta, new { ids = new[] { ia, ib } }));
            Assert.Equal([ia], visibles);
            Assert.Empty(await tx.Conexion.QueryAsync<long>(tx.Cmd(Consulta, new { ids = new[] { ib } })));
            Assert.Equal([ia], await tx.Conexion.QueryAsync<long>(tx.Cmd(
                "SELECT DISTINCT predio_id FROM cartografia.v_piezas_visibles_3d WHERE predio_id IN (@ia, @ib)",
                new { ia, ib })));
            var error = await Assert.ThrowsAsync<PostgresException>(() =>
                tx.Conexion.ExecuteScalarAsync<long>(tx.Cmd("SELECT count(*) FROM cartografia.pieza_3d")));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }
        Assert.True(await Uno<bool>(
            "SELECT EXISTS (SELECT 1 FROM cartografia.pieza_3d WHERE predio_id = @ib AND nivel = 'alto')", new { ib }));
        // El comercio individual vuelve a calcularse en la tesela al salir de la caché.
        await Escenario.Sql("UPDATE cartografia.predio SET superficie_m2 = 600 WHERE predio_id = @ib", new { ib });
        var (ruta, rutaB) = (await TeselaDe(ia, 17), await TeselaDe(ib, 17));

        var ta = await Get(sa, ruta);
        Assert.Equal(HttpStatusCode.OK, ta.Estado);
        Assert.Equal("application/vnd.mapbox-vector-tile", ta.Tipo);
        Assert.Equal("private, max-age=60", ta.Cabeceras.NonValidated["Cache-Control"].ToString());
        Assert.Contains("Cookie", ta.Cabeceras.Vary);
        Assert.True(Contiene(ta.Cuerpo, pa));
        Assert.Contains("cubierta", Encoding.ASCII.GetString(ta.Cuerpo), StringComparison.Ordinal);
        var satelital16 = Encoding.ASCII.GetString((await Get(sa, await TeselaDe(ia, 16))).Cuerpo);
        Assert.Contains("partes", satelital16, StringComparison.Ordinal);
        Assert.Contains("cuerpo", satelital16, StringComparison.Ordinal);
        Assert.Contains("cubierta", satelital16, StringComparison.Ordinal);
        Assert.DoesNotContain("partes", Encoding.ASCII.GetString((await Get(sa, await TeselaDe(ia, 15))).Cuerpo), StringComparison.Ordinal);
        foreach (var (sesion, ajeno, tesela) in new[] { (sa, pb, rutaB), (sb, pa, ruta) })
        {
            Assert.False(Contiene((await Get(sesion, tesela)).Cuerpo, ajeno), "un ciudadano no recibe predios ajenos en la tesela");
        }
        var tb = (await Get(sb, rutaB)).Cuerpo;
        Assert.True(Contiene(tb, pb));
        Assert.Contains("cubierta", Encoding.ASCII.GetString(tb), StringComparison.Ordinal);
        Assert.True(Contiene((await Get(sv, ruta)).Cuerpo, pa) && Contiene((await Get(sv, rutaB)).Cuerpo, pb), "ventanilla ve todo");

        var etag = ta.Cabeceras.ETag!.ToString();
        var otraVez = await Get(sa, ruta, etag);
        Assert.Equal(HttpStatusCode.NotModified, otraVez.Estado);
        Assert.Empty(otraVez.Cuerpo);
        Assert.Equal(HttpStatusCode.OK, (await Get(sa, ruta, "\"otro\"")).Estado);

        var lejos = await Get(sv, await TeselaDe(ia, 12));
        Assert.Equal(HttpStatusCode.OK, lejos.Estado);
        Assert.Empty(lejos.Cuerpo);
        var (sc, _) = await Con(Rol.Ciudadano);
        foreach (var z in new[] { 13, 14, 15 })
        {
            var rutaLejana = await TeselaDe(ia, z) + "?fondo=satelital";
            var teselaLejana = await Get(sa, rutaLejana);
            Assert.Equal(HttpStatusCode.OK, teselaLejana.Estado);
            var capas = Encoding.ASCII.GetString(teselaLejana.Cuerpo);
            // Satelital de lejos usa las mismas piezas que de cerca; Plano sigue con cuerpos.
            Assert.Contains("partes", capas, StringComparison.Ordinal);
            Assert.DoesNotContain("cuerpos", capas, StringComparison.Ordinal);
            Assert.True(Contiene(teselaLejana.Cuerpo, pa));
            Assert.False(Contiene(teselaLejana.Cuerpo, pb));
            Assert.Equal(z == 15, capas.Contains("predios", StringComparison.Ordinal));
            Assert.Empty((await Get(sc, rutaLejana)).Cuerpo);
            var plano = await Get(sa, await TeselaDe(ia, z) + "?fondo=plano");
            var capasPlano = Encoding.ASCII.GetString(plano.Cuerpo);
            Assert.Contains("cuerpos", capasPlano, StringComparison.Ordinal);
            Assert.DoesNotContain("partes", capasPlano, StringComparison.Ordinal);
            Assert.True(Contiene(plano.Cuerpo, pa));
            Assert.False(Contiene(plano.Cuerpo, pb));
        }
        Assert.Empty((await Get(sb, await TeselaDe(ib, 13))).Cuerpo);
        Assert.True(Contiene((await Get(sb, await TeselaDe(ib, 14))).Cuerpo, pb));
        var mala = await Get(sv, "/api/v1/tiles/predios/2/9/0.mvt");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mala.Estado);
        Assert.True(mala.Json.GetProperty("campos").TryGetProperty("x", out _));
        Assert.True((await Get(sv, "/api/v1/tiles/predios/23/0/0")).Json.GetProperty("campos").TryGetProperty("z", out _));
        Assert.True((await Get(sv, "/api/v1/tiles/predios/300/0/0")).Json.GetProperty("campos").TryGetProperty("z", out _));
        Assert.True((await Get(sv, "/api/v1/tiles/predios/15/0/abc.mvt")).Json.GetProperty("campos").TryGetProperty("y", out _));
        using var anonimo = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get(anonimo, ruta)).Estado);
    }

    /// <summary>
    /// #260, ERS §10.2: Gestor y Director comparten la tesela guardada en la API; un cambio de la cartografía sube
    /// la versión del mapa (<c>cartografia.cambio_mapa</c>) y la siguiente tesela ya sale con el cambio.
    /// </summary>
    [Fact]
    public async Task Rf_Map_03_CacheDeTeselasDelPersonal()
    {
        var (_, usuario) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (id, uuid) = await PredioActivo(await Escenario.PersonaDe(usuario));
        // Lejos de la cuadrícula donde las demás pruebas (en paralelo) crean sus predios: nadie más cambia esta tesela.
        // La posición sale del id (#335): una posición fija chocaba (traslape) con la de una corrida anterior en la misma base.
        await Escenario.Sql(
            """
            UPDATE cartografia.predio
               SET geom = ST_Multi(ST_Transform(ST_MakeEnvelope(
                   332500 + (@id % 100) * 12, 2002500 + ((@id / 100) % 100) * 12,
                   332508 + (@id % 100) * 12, 2002508 + ((@id / 100) % 100) * 12, 32615), 4326))
             WHERE predio_id = @id
            """, new { id });
        var (ajeno, _) = await Con(Rol.Ciudadano);
        var (ges, _) = await Con(Rol.Gestor);
        var (dir, _) = await Con(Rol.Director);
        var ruta = await TeselaDe(id, 17) + "?fondo=plano";

        // La tesela se guarda con la versión del mapa del momento; si otra prueba en paralelo la cambia a la mitad,
        // Gestor y Director reciben teselas de versiones distintas. Se repite hasta tener una versión estable (#335).
        string etag;
        long version;
        for (var intento = 1; ; intento++)
        {
            version = await Uno<long>("SELECT count(*) FROM cartografia.cambio_mapa");
            var primera = await Get(ges, ruta);
            Assert.Equal(HttpStatusCode.OK, primera.Estado);
            Assert.True(Contiene(primera.Cuerpo, uuid));
            etag = primera.Cabeceras.ETag!.ToString();
            var deDirector = (await Get(dir, ruta)).Cabeceras.ETag!.ToString();
            var otraVez = (await Get(ges, ruta, etag)).Estado;
            if (await Uno<long>("SELECT count(*) FROM cartografia.cambio_mapa") == version)
            {
                Assert.Equal(etag, deDirector);
                Assert.Equal(HttpStatusCode.NotModified, otraVez);
                break;
            }
            Assert.True(intento < 10, "la versión del mapa no dejó de cambiar");
        }
        // Con la tesela del personal ya guardada, el ciudadano sin ese predio sigue recibiendo la suya.
        Assert.False(Contiene((await Get(ajeno, ruta)).Cuerpo, uuid));

        // Un cambio sin triggers (tampoco recalcula piezas 3D) no sube la versión: el personal sigue recibiendo la tesela
        // guardada (acierto real). Otras pruebas en paralelo pueden cambiar la cartografía; entonces no se exige.
        // Se compara con la versión con la que se guardó la tesela, no con la de este momento (#335).
        await Escenario.Sql(
            """
            BEGIN;
            ALTER TABLE cartografia.predio DISABLE TRIGGER USER;
            UPDATE cartografia.predio SET uso = 'industrial' WHERE predio_id = @id;
            ALTER TABLE cartografia.predio ENABLE TRIGGER USER;
            COMMIT;
            """, new { id });
        var guardada = (await Get(ges, ruta)).Cabeceras.ETag!.ToString();
        if (await Uno<long>("SELECT count(*) FROM cartografia.cambio_mapa") == version)
        {
            Assert.Equal(etag, guardada);
        }

        var antes = await Uno<long>("SELECT count(*) FROM cartografia.cambio_mapa");
        await Escenario.Sql("UPDATE cartografia.predio SET uso = 'comercial' WHERE predio_id = @id", new { id });
        Assert.True(await Uno<long>("SELECT count(*) FROM cartografia.cambio_mapa") > antes);

        var despues = await Get(ges, ruta, etag);
        Assert.Equal(HttpStatusCode.OK, despues.Estado);
        Assert.NotEqual(etag, despues.Cabeceras.ETag!.ToString());
        Assert.Contains("comercial", Encoding.ASCII.GetString(despues.Cuerpo), StringComparison.Ordinal);
    }

    /// <summary>RF-MAP-04: búsqueda del personal paginada, por texto y con filtros.</summary>
    [Fact]
    public async Task Rf_Map_04_BusquedaPaginadaDelPersonal()
    {
        // Tres predios propios en una colonia nueva, sobre una calle con valor de suelo vigente.
        var marca = Guid.CreateVersion7().ToString("N")[^10..];
        var coloniaNombre = $"Colonia Pública {marca}";
        // #572: un cuadro de 10 m lejos de la ciudad. Al activar un predio se le pone la colonia que cubre su trazo; con 5 km
        // en el centro, las altas de otras pruebas en paralelo caían aquí y la búsqueda por nombre daba 4 en vez de 3.
        // Los predios de esta prueba reciben la colonia a mano. La calle va en el mismo cuadro: en el centro, los predios
        // que otras pruebas activan cerca la tomaban como frente y la búsqueda por calle daba 4.
        var colonia = await Uno<long>(
            """
            INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
            VALUES (@nombre, 'Colonia', '96400', ST_Multi(ST_Transform(ST_MakeEnvelope(300000, 1950000, 300010, 1950010, 32615), 4326)))
            RETURNING colonia_id
            """,
            new { nombre = coloniaNombre });
        var tramo = await Uno<long>(
            """
            WITH ca AS (INSERT INTO cartografia.calle (codigo_calle, tipo_vialidad, nombre) VALUES (@codigo, 'Calle', @calle) RETURNING calle_id),
                 t AS (INSERT INTO cartografia.tramo_calle (calle_id, colonia_id, geom)
                       SELECT calle_id, @colonia, ST_Transform(ST_SetSRID(ST_MakeLine(ST_MakePoint(300000, 1950005), ST_MakePoint(300010, 1950005)), 32615), 4326) FROM ca
                       RETURNING tramo_id),
                 v AS (INSERT INTO cartografia.valor_suelo (tramo_id, valor_m2, vigencia, autorizado)
                       SELECT tramo_id, 1850.00, daterange(catalogo.hoy() - 1, NULL), true FROM t)
            SELECT tramo_id FROM t
            """,
            new { codigo = $"PRE-{marca}", calle = $"Calle {marca}", colonia });
        var claves = new List<string>();
        var clasificaciones = new (string Zona, string Uso, string Registro)[]
        {
            ("urbana", "comercial", "privado"),
            ("rural", "habitacional", "privado"),
            ("rural", "comercial", "ejido"),
        };
        foreach (var (zona, uso, registro) in clasificaciones)
        {
            var (_, persona) = await Con(Rol.Ciudadano);
            var (id, _) = await PredioActivo(persona);
            await Escenario.Sql(
                """
                UPDATE cartografia.predio
                   SET colonia_id = @colonia, tramo_frente_id = @tramo, tipo_zona = @zona::catalogo.tipo_zona,
                       uso = @uso::catalogo.uso_predio, tipo_registro = @registro::catalogo.tipo_registro
                 WHERE predio_id = @id
                """,
                new { colonia, tramo, id, zona, uso, registro });
            claves.Add(await Uno<string>("SELECT clave_catastral::text FROM cartografia.predio WHERE predio_id = @id", new { id }));
        }
        var (sv, _) = await Con(Rol.Gestor);
        var rutaColonia = $"/api/v1/predios?colonia={colonia}";

        // Paginación: dos páginas distintas y un total que las abarca.
        var p1 = await Get(sv, $"{rutaColonia}&pagina=1&por_pagina=1");
        var p2 = await Get(sv, $"{rutaColonia}&pagina=2&por_pagina=1");
        Assert.Equal(HttpStatusCode.OK, p2.Estado);
        Assert.Equal(1, p2.Json.GetProperty("elementos").GetArrayLength());
        Assert.Equal(3, p2.Json.GetProperty("total").GetInt64());
        Assert.NotEqual(p1.Json.GetProperty("elementos")[0].GetProperty("uuid").GetGuid(), p2.Json.GetProperty("elementos")[0].GetProperty("uuid").GetGuid());

        // Por clave completa: exactamente uno; por prefijo (sin los últimos dígitos): al menos ese.
        var porClave = await Get(sv, $"/api/v1/predios?q={claves[0]}");
        Assert.Equal(1, porClave.Json.GetProperty("total").GetInt64());
        Assert.Equal(claves[0], porClave.Json.GetProperty("elementos")[0].GetProperty("clave").GetString());
        // #717: con espacios (como la muestra la ficha) o con guiones, también.
        var c0 = claves[0];
        foreach (var escrita in new[] { $"{c0[..2]} {c0[2..5]} {c0[5..9]} {c0[9..]}", $"{c0[..2]}-{c0[2..5]}-{c0[5..]}" })
        {
            var separada = await Get(sv, $"/api/v1/predios?q={Uri.EscapeDataString(escrita)}");
            Assert.Equal(1, separada.Json.GetProperty("total").GetInt64());
            Assert.Equal(c0, separada.Json.GetProperty("elementos")[0].GetProperty("clave").GetString());
        }
        // #717: «calle + número» encuentra el predio con ese número en esa calle.
        await Escenario.Sql("UPDATE cartografia.predio SET numero_postal = '114' WHERE clave_catastral = @clave", new { clave = claves[1] });
        var calleNumero = await Get(sv, $"/api/v1/predios?q={Uri.EscapeDataString($"calle {marca} 114")}");
        Assert.Equal(claves[1], Assert.Single(calleNumero.Json.GetProperty("elementos").EnumerateArray()).GetProperty("clave").GetString());
        var prefijo = await Get(sv, $"{rutaColonia}&q={claves[0][..14]}");
        Assert.Contains(prefijo.Json.GetProperty("elementos").EnumerateArray(), e => e.GetProperty("clave").GetString() == claves[0]);
        Assert.All(prefijo.Json.GetProperty("elementos").EnumerateArray(), e => Assert.StartsWith(claves[0][..14], e.GetProperty("clave").GetString(), StringComparison.Ordinal));

        // Colonias (público) y filtro por colonia: exactamente los tres.
        using var anonimo = api.CreateClient();
        var colonias = await Get(anonimo, "/api/v1/colonias");
        Assert.Equal(HttpStatusCode.OK, colonias.Estado);
        Assert.Equal("public, max-age=3600", colonias.Cabeceras.NonValidated["Cache-Control"].ToString());
        var mia = colonias.Json.EnumerateArray().Single(c => c.GetProperty("id").GetInt64() == colonia);
        Assert.Equal((coloniaNombre, "96400", 4), (mia.GetProperty("nombre").GetString(), mia.GetProperty("codigo_postal").GetString(), mia.GetProperty("bbox").GetArrayLength()));
        var porColonia = await Get(sv, rutaColonia);
        Assert.Equal(3, porColonia.Json.GetProperty("total").GetInt64());
        foreach (var (filtros, clave) in new[]
        {
            ("zona=urbana", claves[0]),
            ("uso=habitacional", claves[1]),
            ("tipo_registro=ejido", claves[2]),
            ($"q=calle%20{marca}&zona=rural&uso=comercial&tipo_registro=ejido", claves[2]),
        })
        {
            var filtrado = await Get(sv, $"{rutaColonia}&{filtros}");
            Assert.Equal(HttpStatusCode.OK, filtrado.Estado);
            Assert.Equal(1, filtrado.Json.GetProperty("total").GetInt64());
            var elemento = Assert.Single(filtrado.Json.GetProperty("elementos").EnumerateArray());
            Assert.Equal(clave, elemento.GetProperty("clave").GetString());
        }
        var sinCoincidencias = await Get(sv, $"{rutaColonia}&zona=urbana&uso=habitacional");
        Assert.Equal(HttpStatusCode.OK, sinCoincidencias.Estado);
        Assert.Equal(0, sinCoincidencias.Json.GetProperty("total").GetInt64());

        foreach (var campo in new[] { "zona", "uso", "tipo_registro" })
        {
            var desconocido = await Get(sv, $"{rutaColonia}&{campo}=desconocido");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, desconocido.Estado);
            Assert.Equal("application/problem+json", desconocido.Tipo);
            Assert.True(desconocido.Json.GetProperty("campos").TryGetProperty(campo, out _));
        }
        var porNombre = await Get(sv, $"/api/v1/predios?q={Uri.EscapeDataString(coloniaNombre)}");
        Assert.Equal(3, porNombre.Json.GetProperty("total").GetInt64());
        var porCalle = await Get(sv, $"/api/v1/predios?q=calle%20{marca}");
        Assert.Equal(3, porCalle.Json.GetProperty("total").GetInt64()); // ILIKE: sin importar mayúsculas
        // #651: sin importar acentos, ni en lo que se escribe ni en lo guardado.
        Assert.Equal(3, (await Get(sv, $"/api/v1/predios?q=colonia%20publica%20{marca}")).Json.GetProperty("total").GetInt64());
        Assert.Equal(3, (await Get(sv, $"/api/v1/predios?q={Uri.EscapeDataString($"cólónia públicá {marca}")}")).Json.GetProperty("total").GetInt64());
        var nulo = await Get(sv, "/api/v1/predios?q=a%00b");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, nulo.Estado);
        Assert.True(nulo.Json.GetProperty("campos").TryGetProperty("q", out _));
        // `%` y `_` del usuario se buscan literales.
        Assert.Equal(0, (await Get(sv, $"/api/v1/predios?q=%25{marca}%25%25")).Json.GetProperty("total").GetInt64());

        var uuid = porClave.Json.GetProperty("elementos")[0].GetProperty("uuid").GetGuid();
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
        // #873: el error va en el campo que falló.
        foreach (var (consulta, campo) in new[] { ("pagina=x", "pagina"), ("pagina=-5", "pagina"), ("pagina=999999999999", "pagina"), ("por_pagina=-1", "por_pagina"), ("colonia=abc", "colonia") })
        {
            var mal = await Get(sv, $"/api/v1/predios?{consulta}");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, mal.Estado);
            Assert.True(mal.Json.GetProperty("campos").TryGetProperty(campo, out _), $"{consulta}: {mal.Json}");
        }
        var (adm, _) = await Con(Rol.Administrador);
        Assert.Equal(HttpStatusCode.OK, (await Get(adm, "/api/v1/predios")).Estado); // ADR-0011 (MIG-19): el Administrador ve, como el Director
    }

    /// <summary>
    /// #688 (RF-VIN-01): «Mis predios» busca por llave primaria los candidatos de <c>mis_predios_ids()</c>. Deben ser
    /// los mismos que deja ver RLS: si una política nueva no se agrega a la función, un predio desaparecería de la lista.
    /// </summary>
    [Fact]
    public async Task Rf_Vin_01_MisPrediosSonLosQueDejaVerRls()
    {
        var (vinculado, instrumento) = (await PredioActivo(null), await PredioActivo(null));
        foreach (var rol in new[] { Rol.Ciudadano, Rol.Moral })
        {
            var (http, usuario) = await Escenario.ClienteCon(api, rol);
            var persona = await Escenario.PersonaDe(usuario);
            var (_, dueno) = await Con(Rol.Ciudadano);
            var (idPropio, _) = await PredioActivo(persona);
            var (idSeguido, _) = await PredioActivo(dueno);
            var (idBorrador, _) = await Escenario.Predio(null);
            await Escenario.Sql(
                """
                INSERT INTO padron.predio_vinculado (persona_id, predio_id, propietario_id, medio) VALUES (@p, @vinculado, @dueno, 'curp');
                UPDATE cartografia.predio SET estado = 'en_tramite', solicitado_por = @u WHERE predio_id = @idBorrador;
                WITH n AS (INSERT INTO padron.notaria (numero, entidad, titular_id) VALUES (@numero, 'Pruebas', @p) RETURNING notaria_id),
                     u AS (UPDATE seguridad.usuario SET notaria_id = (SELECT notaria_id FROM n) WHERE usuario_id = @u),
                     i AS (INSERT INTO padron.instrumento_publico (notaria_id, numero, fecha) SELECT notaria_id, '1', catalogo.hoy() FROM n RETURNING instrumento_id)
                INSERT INTO padron.instrumento_predio (instrumento_id, predio_id) SELECT instrumento_id, @instrumento FROM i;
                INSERT INTO padron.seguimiento (usuario_id, clave, predio_id, motivo, estado, decidido_por, decidido_en)
                SELECT @u, 'CLAVE-688', @idSeguido, 'Prueba', 'aceptado', usuario_id, now() FROM seguridad.usuario WHERE persona_id = @dueno;
                """,
                new { p = persona.Valor, u = usuario.Valor, dueno = dueno.Valor, vinculado = vinculado.Id, instrumento = instrumento.Id, idBorrador, idSeguido, numero = (int)(idPropio + 50_000) });

            await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL")!));
            await c.OpenAsync();
            await using var tx = await c.BeginTransactionAsync();
            await c.ExecuteAsync(
                "SELECT set_config('app.usuario_id', @u, true), set_config('app.rol', @rol, true)",
                new { u = usuario.Valor.ToString(System.Globalization.CultureInfo.InvariantCulture), rol = EnumBd.Texto(rol) }, tx);
            var visibles = (await c.QueryAsync<Guid>("SELECT uuid_publico FROM cartografia.predio", transaction: tx)).Order().ToList();
            Assert.Equal(rol == Rol.Ciudadano ? 3 : 5, visibles.Count);

            var mios = await Get(http, "/api/v1/predios/mios");
            Assert.Equal(visibles, mios.Json.EnumerateArray().Select(p => p.GetProperty("uuid").GetGuid()).Order());

            // Con los recorridos completos penalizados, el plan solo los usa si no hay índice que sirva.
            await c.ExecuteAsync("SET LOCAL enable_seqscan = off", transaction: tx);
            var plan = string.Join('\n', await c.QueryAsync<string>(
                "EXPLAIN SELECT * FROM cartografia.v_mis_predios m WHERE m.predio_id = ANY (ARRAY(SELECT cartografia.mis_predios_ids()))", transaction: tx));
            Assert.DoesNotContain("Seq Scan on predio p", plan, StringComparison.Ordinal);
        }
    }

    /// <summary>#813: la base también decide quién ve y quién cambia a los dueños de un predio.</summary>
    [Fact]
    public async Task Rls_DuenosDePredios()
    {
        var (_, ciudadano) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (_, moral) = await Escenario.ClienteCon(api, Rol.Moral);
        var (_, otro) = await Con(Rol.Ciudadano);
        var (yo, empresa) = (await Escenario.PersonaDe(ciudadano), await Escenario.PersonaDe(moral));
        var (propio, _) = await PredioActivo(yo);
        var (vinculado, _) = await PredioActivo(otro);
        var (ajeno, _) = await PredioActivo(otro);
        await Escenario.Sql(
            "INSERT INTO padron.predio_vinculado (persona_id, predio_id, propietario_id, medio) SELECT x, @vinculado, @otro, 'curp' FROM unnest(@quienes) x",
            new { vinculado, otro = otro.Valor, quienes = new[] { yo.Valor, empresa.Valor } });
        var todos = new[] { propio, vinculado, ajeno };

        async Task<T> Como<T>(string rol, long? usuario, bool sistema, Func<NpgsqlConnection, NpgsqlTransaction, Task<T>> que)
        {
            await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL")!));
            await c.OpenAsync();
            await using var tx = await c.BeginTransactionAsync();
            await c.ExecuteAsync(
                "SELECT set_config('app.usuario_id', @u, true), set_config('app.rol', @rol, true), set_config('app.sistema', @s, true)",
                new { u = usuario?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "", rol, s = sistema ? "si" : "" }, tx);
            return await que(c, tx);
        }

        Task<List<long>> Ve(string rol, long? usuario = null, bool sistema = false) => Como(rol, usuario, sistema, async (c, tx) =>
            (await c.QueryAsync<long>("SELECT predio_id FROM padron.propietario_predio WHERE predio_id = ANY (@todos) ORDER BY 1", new { todos }, tx)).ToList());

        Assert.Equal([propio, vinculado], await Ve("CIU", ciudadano.Valor));
        Assert.Equal([vinculado], await Ve("MOR", moral.Valor));
        foreach (var personal in new[] { "GES", "DIR", "ADM" })
        {
            Assert.Equal(todos, await Ve(personal));
        }
        Assert.Equal(todos, await Ve("", sistema: true)); // el worker
        Assert.Empty(await Ve("")); // sin sesión
        Assert.Empty(await Ve("CIU", sistema: true)); // un rol sin usuario no se cuela con app.sistema

        // Escribir: solo el Director; nadie borra.
        const string alta = "INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje) VALUES (@yo, @ajeno, 'propietario', 100)";
        const string cambio = "UPDATE padron.propietario_predio SET porcentaje = 50 WHERE predio_id = @propio";
        var args = new { yo = yo.Valor, ajeno, propio };
        foreach (var (rol, usuario) in new (string, long?)[] { ("CIU", ciudadano.Valor), ("MOR", moral.Valor), ("GES", null), ("ADM", null), ("", null) })
        {
            var e = await Assert.ThrowsAsync<PostgresException>(() => Como(rol, usuario, false, (c, tx) => c.ExecuteAsync(alta, args, tx)));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, e.SqlState);
            Assert.Equal(0, await Como(rol, usuario, false, (c, tx) => c.ExecuteAsync(cambio, args, tx)));
        }
        Assert.Equal(0, await Como("", null, true, (c, tx) => c.ExecuteAsync(cambio, args, tx))); // ni el worker
        Assert.Equal(1, await Como("DIR", null, false, (c, tx) => c.ExecuteAsync(cambio, args, tx)));
        Assert.Equal(1, await Como("DIR", null, false, (c, tx) => c.ExecuteAsync(
            "INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje, vigencia) VALUES (@yo, @ajeno, 'propietario', 100, '[2000-01-01,2000-02-01)')", args, tx)));
        await Assert.ThrowsAsync<PostgresException>(() => Como("DIR", null, false, (c, tx) => c.ExecuteAsync("DELETE FROM padron.propietario_predio WHERE predio_id = @propio", args, tx)));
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
                       SELECT notaria_id, '1', catalogo.hoy() FROM n RETURNING instrumento_id)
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

    /// <summary>
    /// EVE-8 (RF-VIN-05) y RF-CTA-16: la cuenta que declaró la CURP de alguien del padrón y aún no valida su identidad
    /// no recibe sugerencias ni ve predios (403); primero valida su identidad. Validada, sus predios aparecen solos y ya
    /// no hay nada que sugerir. El personal no vincula predios.
    /// </summary>
    [Fact]
    public async Task Eve_8_SugerenciasPorCurpYRfc()
    {
        const string Ruta = "/api/v1/predios/vincular/sugerencias";
        var (curp, _, uuid) = await PredioVinculable();
        var dueno = await Uno<long>("SELECT persona_id FROM padron.persona WHERE curp = @curp", new { curp });
        var (sc, cuenta) = await Con(Rol.Ciudadano);
        await Escenario.Sql(
            """
            UPDATE padron.persona SET provisional = true, curp = NULL, rfc = NULL, curp_declarada = @curp WHERE persona_id = @p;
            UPDATE seguridad.usuario SET identidad_probada = false WHERE persona_id = @p;
            """,
            new { p = cuenta.Valor, curp });

        var r = await Get(sc, Ruta);
        Assert.Equal(HttpStatusCode.Forbidden, r.Estado);
        Assert.Contains("valida tu identidad", r.Json.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(sc, "/api/v1/predios/mios")).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(sc, $"/api/v1/predios/{uuid}")).Estado);

        // Un Gestor valida sus documentos: la cuenta se une a su persona del padrón y ve su predio sin vincularlo.
        await Escenario.Sql(
            "UPDATE seguridad.usuario SET persona_id = @dueno, identidad_probada = true WHERE persona_id = @p",
            new { dueno, p = cuenta.Valor });
        r = await Get(sc, Ruta);
        Assert.Equal(HttpStatusCode.OK, r.Estado);
        Assert.Empty(r.Json.GetProperty("predios").EnumerateArray());
        Assert.Contains((await Get(sc, "/api/v1/predios/mios")).Json.EnumerateArray(), p => p.GetProperty("uuid").GetGuid() == uuid);

        var (ges, _) = await Con(Rol.Gestor);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(ges, Ruta)).Estado);
    }

    /// <summary>
    /// EVE-8, parte 2 (RF-VIN-05, G10): un predio que coincide con el nombre de la cuenta pero no con su CURP no se
    /// vincula solo: queda una solicitud que decide el Gestor. Hasta entonces la cuenta no ve el predio.
    /// </summary>
    [Fact]
    public async Task Eve_8_CoincidenciaPorNombreLaDecideUnGestor()
    {
        const string Ruta = "/api/v1/predios/vinculaciones";
        var (curp, folio, uuid) = await PredioVinculable();
        // Cuenta con el mismo nombre que el dueño del padrón y otra CURP (o un homónimo).
        async Task<(HttpClient Http, PersonaId Persona)> Cuenta(bool mismoNombre)
        {
            var (http, persona) = await Con(Rol.Ciudadano);
            await Escenario.Sql(
                """
                UPDATE padron.persona c SET provisional = true, curp = NULL, curp_declarada = @otra,
                       nombres = CASE WHEN @mismo THEN lower(d.nombres) ELSE 'Otro' END,
                       apellido_paterno = d.apellido_paterno, apellido_materno = d.apellido_materno
                  FROM padron.persona d WHERE d.curp = @curp AND c.persona_id = @p;
                """,
                new { p = persona.Valor, curp, otra = Escenario.CurpUnica().Valor, mismo = mismoNombre });
            return (http, persona);
        }
        var (sc, cuenta) = await Cuenta(true);
        var (homonimo, _) = await Cuenta(true);
        var (otroNombre, _) = await Cuenta(false);
        var (ges, _) = await Con(Rol.Gestor);

        // RF-CTA-16: sin validar su identidad, la cuenta no pide vincular.
        var (sinValidar, sinValidarId) = await Cuenta(true);
        await Escenario.Sql("UPDATE seguridad.usuario SET identidad_probada = false WHERE persona_id = @p", new { p = sinValidarId.Valor });
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(sinValidar, Ruta, new { folio_recibo = folio })).Estado);

        // Folio que no es de un predio a su nombre: 422 y cuenta como intento fallido.
        var mal = await Post(sc, Ruta, new { folio_recibo = "TES-1999-0000000" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mal.Estado);
        Assert.Equal(JsonValueKind.String, mal.Json.GetProperty("campos").GetProperty("folio_recibo").ValueKind);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(otroNombre, Ruta, new { folio_recibo = folio })).Estado);

        // Con su nombre: solicitud pendiente, con datos mínimos para el ciudadano. El predio sigue sin verse.
        var r = await Post(sc, Ruta, new { folio_recibo = $" {folio.ToLowerInvariant()} " });
        Assert.Equal(HttpStatusCode.Created, r.Estado);
        var id = r.Json.GetProperty("id").GetInt64();
        Assert.Equal("pendiente", r.Json.GetProperty("estado").GetString());
        foreach (var campo in new[] { "predio", "clave", "cuenta_nombre", "cuenta_curp", "cuenta_correo", "dueno_nombre", "dueno_curp" })
        {
            Assert.Equal(JsonValueKind.Null, r.Json.GetProperty(campo).ValueKind);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await Get(sc, $"/api/v1/predios/{uuid}")).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(sc, Ruta, new { folio_recibo = folio })).Estado);
        Assert.Equal(id, Assert.Single((await Get(sc, Ruta)).Json.EnumerateArray()).GetProperty("id").GetInt64());
        Assert.Empty((await Get(otroNombre, Ruta)).Json.EnumerateArray());
        var rechazable = (await Post(homonimo, Ruta, new { folio_recibo = folio })).Json.GetProperty("id").GetInt64();

        // El Gestor ve a las dos personas completas.
        var lista = await Get(ges, $"{Ruta}?estado=pendiente");
        Assert.Equal(HttpStatusCode.OK, lista.Estado);
        var vista = lista.Json.EnumerateArray().Single(e => e.GetProperty("id").GetInt64() == id);
        Assert.Equal(curp, vista.GetProperty("dueno_curp").GetString());
        Assert.Equal(uuid, vista.GetProperty("predio").GetGuid());
        Assert.NotEqual(JsonValueKind.Null, vista.GetProperty("cuenta_correo").ValueKind);

        // Solo el Gestor decide; rechazar pide motivo.
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(sc, $"{Ruta}/{id}/decision", new { decision = "aprueba" })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(ges, $"{Ruta}/{rechazable}/decision", new { decision = "rechaza" })).Estado);
        var rechazo = await Post(ges, $"{Ruta}/{rechazable}/decision", new { decision = "rechaza", motivo = "La INE no corresponde al dueño" });
        Assert.Equal(("rechazada", "La INE no corresponde al dueño"), (rechazo.Json.GetProperty("estado").GetString(), rechazo.Json.GetProperty("motivo").GetString()));
        Assert.Equal("La INE no corresponde al dueño", Assert.Single((await Get(homonimo, Ruta)).Json.EnumerateArray()).GetProperty("motivo").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await Get(homonimo, $"/api/v1/predios/{uuid}")).Estado);

        // Al aprobar se vincula (medio «gestor») y ya se ve; no se decide dos veces.
        var ok = await Post(ges, $"{Ruta}/{id}/decision", new { decision = "aprueba" });
        Assert.Equal(HttpStatusCode.OK, ok.Estado);
        Assert.Equal("aprobada", ok.Json.GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Get(sc, $"/api/v1/predios/{uuid}")).Estado);
        Assert.Equal("gestor", await Uno<string>(
            "SELECT medio FROM padron.predio_vinculado v JOIN cartografia.predio p USING (predio_id) WHERE v.persona_id = @c AND p.uuid_publico = @uuid",
            new { c = cuenta.Valor, uuid }));
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ges, $"{Ruta}/{id}/decision", new { decision = "aprueba" })).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(ges, $"{Ruta}/999999999/decision", new { decision = "aprueba" })).Estado);
        Assert.Equal(1L, await Uno<long>(
            "SELECT count(*) FROM auditoria.bitacora WHERE entidad = 'padron.solicitud_vinculacion' AND entidad_id = @id::text AND accion = 'UPDATE'", new { id }));
    }

    /// <summary>RF-VIN-01/02: vincular exige CURP/RFC del propietario + folio; repetir no duplica. RF-CTA-16: solo con la identidad validada.</summary>
    [Fact]
    public async Task Rf_Vin_02_VincularConCurpYFolio()
    {
        var (curp, folio, uuid) = await PredioVinculable();
        var dueno = await Uno<long>("SELECT persona_id FROM padron.persona WHERE curp = @curp", new { curp });
        var (sc, yo) = await Con(Rol.Ciudadano);
        // RF-CTA-16: la cuenta que declaró esa CURP y aún no valida su identidad no vincula, ni con el folio correcto.
        await Escenario.Sql("UPDATE seguridad.usuario SET identidad_probada = false WHERE persona_id = @yo", new { yo = yo.Valor });
        await Escenario.Sql(
            """
            UPDATE padron.persona SET provisional = true, curp = NULL, curp_declarada = @curp, nombres = 'Dueña', apellido_paterno = 'Vinculable', apellido_materno = NULL
             WHERE persona_id = @yo
            """,
            new { curp, yo = yo.Valor });
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(sc, "/api/v1/predios/vincular", new { curp, folio_recibo = folio })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(sc, "/api/v1/predios/mios")).Estado);
        Assert.Equal(0L, await Uno<long>("SELECT count(*) FROM padron.predio_vinculado WHERE persona_id = @yo", new { yo = yo.Valor }));
        // Un Gestor valida sus documentos: la cuenta se une a su persona del padrón (RF-CTA-13).
        await Escenario.Sql(
            "UPDATE seguridad.usuario SET persona_id = @dueno, identidad_probada = true WHERE persona_id = @yo",
            new { dueno, yo = yo.Valor });

        var mal = await Post(sc, "/api/v1/predios/vincular", new { curp, folio_recibo = "TES-1999-0000000" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mal.Estado);
        Assert.Equal(JsonValueKind.String, mal.Json.GetProperty("campos").GetProperty("folio_recibo").ValueKind);
        // El folio de un recibo anterior tampoco: solo el del último.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(sc, "/api/v1/predios/vincular", new { curp, folio_recibo = folio.Replace("2026", "2025", StringComparison.Ordinal) })).Estado);

        var cuerpo = new { curp, folio_recibo = $"  {folio.ToLowerInvariant()} " }; // #641: en minúsculas también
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

    /// <summary>
    /// #638 (RF-VIN-01): la persona moral, con la CURP de otra persona, no ve nada hasta que el dueño acepta, y él puede
    /// retirarlo. Al ciudadano eso ya no le aplica (#959).
    /// </summary>
    [Fact]
    public async Task Rf_Vin_01_ConDatosAjenosElDuenoDebeAceptar()
    {
        const string Ruta = "/api/v1/predios/vincular";
        var (curp, folio, uuid) = await PredioVinculable();
        var persona = await Uno<long>("SELECT persona_id FROM padron.persona WHERE curp = @curp", new { curp });
        var (dueno, cuentaDueno) = await Con(Rol.Ciudadano);
        await Escenario.Sql("UPDATE seguridad.usuario SET persona_id = @persona WHERE persona_id = @p", new { persona, p = cuentaDueno.Valor });
        var (otro, _) = await Con(Rol.Moral);
        var cuerpo = new { curp, folio_recibo = folio };

        // Pedirlo dos veces manda un solo aviso, y no se muestra nada.
        Assert.Equal(HttpStatusCode.Accepted, (await Post(otro, Ruta, cuerpo)).Estado);
        Assert.Equal(HttpStatusCode.Accepted, (await Post(otro, Ruta, cuerpo)).Estado);
        Assert.Equal(1L, await Uno<long>(
            "SELECT count(*) FROM auditoria.cola_trabajo q JOIN seguridad.usuario u ON u.correo::text = q.payload->>'para' WHERE u.persona_id = @persona AND q.payload->>'asunto' = 'Piden permiso para ver tu predio'",
            new { persona }));
        Assert.Equal(HttpStatusCode.NotFound, (await Get(otro, $"/api/v1/predios/{uuid}")).Estado);
        Assert.Equal(0, (await Get(otro, "/api/v1/predios/mios")).Json.GetArrayLength());

        async Task Decide(string decision)
        {
            var s = Assert.Single((await Get(dueno, "/api/v1/predios/mios/seguimientos")).Json.EnumerateArray());
            var r = await Post(dueno, $"/api/v1/seguimientos/{s.GetProperty("id").GetInt64()}/decision", new { decision });
            Assert.True((int)r.Estado is 200 or 204, r.Estado.ToString());
        }

        await Decide("acepta");
        Assert.Equal(HttpStatusCode.OK, (await Get(otro, $"/api/v1/predios/{uuid}")).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Post(otro, Ruta, cuerpo)).Estado); // ya lo ve: no se pide otra vez
        await Decide("retira");
        Assert.Equal(HttpStatusCode.NotFound, (await Get(otro, $"/api/v1/predios/{uuid}")).Estado);

        // Quien ya fue rechazado no puede insistir enseguida.
        Assert.Equal(HttpStatusCode.Accepted, (await Post(otro, Ruta, cuerpo)).Estado);
        await Decide("rechaza");
        Assert.Equal(HttpStatusCode.Conflict, (await Post(otro, Ruta, cuerpo)).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(otro, $"/api/v1/predios/{uuid}")).Estado);
    }

    /// <summary>
    /// #959: un ciudadano no ve predios de otras personas. Con la CURP y el folio correctos de otro dueño recibe lo mismo
    /// que con un folio falso (sin revelar que el predio existe), cuenta como intento fallido y al dueño no le llega
    /// nada. La base tampoco deja que una cuenta ciudadana pida ese permiso.
    /// </summary>
    [Fact]
    public async Task Eve_959_ElCiudadanoNoVinculaPrediosDeOtraPersona()
    {
        var (curp, folio, uuid) = await PredioVinculable();
        var persona = await Uno<long>("SELECT persona_id FROM padron.persona WHERE curp = @curp", new { curp });
        var (_, cuentaDueno) = await Con(Rol.Ciudadano);
        await Escenario.Sql("UPDATE seguridad.usuario SET persona_id = @persona WHERE persona_id = @p", new { persona, p = cuentaDueno.Valor });
        var (otro, yo) = await Con(Rol.Ciudadano);

        var ajeno = await Post(otro, "/api/v1/predios/vincular", new { curp, folio_recibo = folio });
        var falso = await Post(otro, "/api/v1/predios/vincular", new { curp, folio_recibo = "TES-1999-0000000" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, ajeno.Estado);
        Assert.Equal(
            falso.Json.GetProperty("campos").GetProperty("folio_recibo").GetString(),
            ajeno.Json.GetProperty("campos").GetProperty("folio_recibo").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await Get(otro, $"/api/v1/predios/{uuid}")).Estado);
        Assert.Equal(0, (await Get(otro, "/api/v1/predios/mios")).Json.GetArrayLength());
        var usuario = await Uno<long>("SELECT usuario_id FROM seguridad.usuario WHERE persona_id = @yo", new { yo = yo.Valor });
        Assert.Equal(0L, await Uno<long>("SELECT count(*) FROM padron.seguimiento WHERE usuario_id = @usuario", new { usuario }));
        Assert.Equal(2L, await Uno<long>(
            "SELECT count(*) FROM seguridad.intento_vinculacion WHERE usuario_id = @usuario AND NOT exito", new { usuario }));

        // Aunque el servidor lo dejara pasar, la base rechaza el permiso pedido por una cuenta ciudadana.
        var error = await Assert.ThrowsAsync<PostgresException>(() => Escenario.Sql(
            """
            INSERT INTO padron.seguimiento (usuario_id, clave, predio_id, motivo, propietario_id, medio)
            SELECT @usuario, p.clave_catastral::text, p.predio_id, 'prueba', @persona, 'curp' FROM cartografia.predio p WHERE p.uuid_publico = @uuid
            """,
            new { usuario, persona, uuid }));
        Assert.Contains("solo vincula predios a su nombre", error.MessageText, StringComparison.Ordinal);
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

    /// <summary>EVE-11 (RF-MOV-06): el Gestor propone cambiar la clasificación de un predio y solo el Director la autoriza.</summary>
    [Fact]
    public async Task Eve_11_CambioDeClasificacion()
    {
        var (id, uuid) = await PredioActivo(null);
        var (ges, _) = await Con(Rol.Gestor);
        var (dir, _) = await Con(Rol.Director);
        var (ciu, _) = await Con(Rol.Ciudadano);
        var ruta = $"/api/v1/predios/{uuid}/clasificacion";
        Task<string> Registro() => Escenario.Escalar<string>("SELECT tipo_registro::text FROM cartografia.predio WHERE predio_id = @id", new { id });
        static object Decision(string decision, string? motivo = null) => new { decision, motivo };

        // Solo el Gestor propone; la clasificación debe cambiar y ser válida.
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ciu, ruta, new { tipo_registro = "institucion", motivo = "Es una escuela" })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(dir, ruta, new { tipo_registro = "institucion", motivo = "Es una escuela" })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(ges, ruta, new { tipo_registro = "privado", motivo = "Sigue igual" })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(ges, ruta, new { tipo_registro = "parque", motivo = "Es un parque" })).Estado);
        var r = await Post(ges, ruta, new { tipo_registro = "institucion", motivo = "Es la primaria federal de la colonia" });
        Assert.True(r.Estado == HttpStatusCode.Created, r.Json.ToString());
        var propuesta = r.Json.GetProperty("id").GetInt64();
        Assert.Equal(("privado", "institucion", "por_autorizar", true),
            (r.Json.GetProperty("anterior").GetString(), r.Json.GetProperty("nueva").GetString(), r.Json.GetProperty("estado").GetString(), r.Json.GetProperty("mia").GetBoolean()));
        Assert.Equal("privado", await Registro()); // no cambia hasta que el Director decide
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ges, ruta, new { tipo_registro = "ejido", motivo = "Mejor ejido" })).Estado); // una pendiente por predio

        // La lista la ven Gestor y Director; el ciudadano no.
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(ciu, "/api/v1/predios/clasificaciones")).Estado);
        var l = await Get(dir, "/api/v1/predios/clasificaciones?estado=por_autorizar");
        Assert.Contains(l.Json.EnumerateArray(), x => x.GetProperty("id").GetInt64() == propuesta && !x.GetProperty("mia").GetBoolean());

        // Solo el Director decide; rechazar pide motivo; aprobar cambia el predio y queda en la bitácora.
        var decidir = $"/api/v1/predios/clasificaciones/{propuesta}/decision";
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ges, decidir, Decision("aprueba"))).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(dir, decidir, Decision("rechaza"))).Estado);
        r = await Post(dir, decidir, Decision("aprueba"));
        Assert.True(r.Estado == HttpStatusCode.OK, r.Json.ToString());
        Assert.Equal("aprobada", r.Json.GetProperty("estado").GetString());
        Assert.Equal("institucion", await Registro());
        Assert.True(await Escenario.Escalar<bool>("SELECT exento FROM cartografia.predio WHERE predio_id = @id", new { id }));
        Assert.True(await Escenario.Escalar<long>(
            "SELECT count(*) FROM auditoria.bitacora WHERE entidad = 'cartografia.predio' AND entidad_id = @id::text AND valor_nuevo ->> 'tipo_registro' = 'institucion'",
            new { id }) >= 1);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(dir, decidir, Decision("aprueba"))).Estado); // ya se decidió
        Assert.Equal(HttpStatusCode.NotFound, (await Post(dir, "/api/v1/predios/clasificaciones/999999999/decision", Decision("aprueba"))).Estado);

        // Rechazada: el predio se queda como estaba.
        r = await Post(ges, ruta, new { tipo_registro = "privado", motivo = "La escuela se mudó y el terreno se vendió" });
        var otra = r.Json.GetProperty("id").GetInt64();
        r = await Post(dir, $"/api/v1/predios/clasificaciones/{otra}/decision", Decision("rechaza", "Falta la escritura de la venta"));
        Assert.True(r.Estado == HttpStatusCode.OK, r.Json.ToString());
        Assert.Equal(("rechazada", "Falta la escritura de la venta"), (r.Json.GetProperty("estado").GetString(), r.Json.GetProperty("motivo_decision").GetString()));
        Assert.Equal("institucion", await Registro());
    }

    /// <summary>EVE-10 (RF-VIN-02): con 20 intentos fallidos al mismo tiempo solo cuentan 5; los demás reciben 429.</summary>
    [Fact]
    public async Task Eve_10_IntentosSimultaneosNoPasanDelMaximo()
    {
        var (sc, persona) = await Con(Rol.Ciudadano);
        var (curp, _, _) = await PredioVinculable();
        var respuestas = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ =>
            Post(sc, "/api/v1/predios/vincular", new { curp, folio_recibo = "TES-0000-0000001" })));
        Assert.Equal(5, respuestas.Count(r => r.Estado == HttpStatusCode.UnprocessableEntity));
        Assert.Equal(15, respuestas.Count(r => r.Estado == HttpStatusCode.TooManyRequests));
        Assert.Equal(5, await Escenario.Escalar<long>(
            """
            SELECT count(*) FROM seguridad.intento_vinculacion i JOIN seguridad.usuario u USING (usuario_id)
             WHERE u.persona_id = @persona AND NOT i.exito
            """, new { persona = persona.Valor }));
    }

    /// <summary>
    /// Autorización por rol en cada ruta, con los permisos de la BD: ver propios (CIU, MOR), instrumento (MOR),
    /// todos (GES, DIR y, solo para ver, ADM: ADR-0011, MIG-19). La ficha de un predio ajeno es 404 para CIU y MOR.
    /// </summary>
    [Theory]
    [InlineData(Rol.Ciudadano, 200, 403, 404, 422, 200)]
    [InlineData(Rol.Moral, 200, 403, 404, 422, 200)]
    [InlineData(Rol.Gestor, 403, 200, 200, 403, 200)]
    [InlineData(Rol.Director, 403, 200, 200, 403, 200)]
    [InlineData(Rol.Administrador, 403, 200, 200, 403, 200)]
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
