using System.Globalization;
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
    private const string Reportes = "/api/v1/estadisticas";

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
            // Como en #572: un cuadro de 10 m lejos de la ciudad. Con 5 km junto al centro, los predios que otras pruebas
            // activan en paralelo caían aquí y la colonia urbana contaba 4 en vez de 3 (falla intermitente).
            const string colonia = """
                INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
                VALUES (@nombre, 'Colonia', '96400', ST_Multi(ST_Transform(ST_MakeEnvelope(301000, 1951000, 301010, 1951010, 32615), 4326)))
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
                SELECT @tramoU, s, true, catalogo.hoy() FROM unnest(enum_range(NULL::catalogo.servicio)) s
                UNION ALL
                SELECT @tramoS, s, s = 'agua_potable', catalogo.hoy() FROM unnest(enum_range(NULL::catalogo.servicio)) s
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

    /// <summary>Solo DIR tiene <c>estadistica:ver:todos</c>: los demás roles reciben 403 en las tres rutas.</summary>
    [Theory]
    [InlineData(Rol.Director, HttpStatusCode.OK)]
    [InlineData(Rol.Ciudadano, HttpStatusCode.Forbidden)]
    [InlineData(Rol.Moral, HttpStatusCode.Forbidden)]
    [InlineData(Rol.Gestor, HttpStatusCode.Forbidden)]
    [InlineData(Rol.Administrador, HttpStatusCode.Forbidden)]
    public async Task Rf_Est_01_SoloDirVeEstadisticas(Rol rol, HttpStatusCode esperado)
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

    [Theory]
    [InlineData("adeudo")]
    [InlineData("contribuyentes-predial")]
    [InlineData("recaudacion")]
    [InlineData("tramites")]
    public async Task Rf_Est_04_05_06_DirVeReporteCsvYPdfYCiuRecibe403(string reporte)
    {
        var (dir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var (ciu, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var ruta = $"{Reportes}/{reporte}";
        Assert.Equal(HttpStatusCode.OK, (await dir.GetAsync(U(ruta))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ciu.GetAsync(U(ruta))).StatusCode);
        using var csv = await dir.GetAsync(U($"{ruta}/csv"));
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
        var texto = System.Text.Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync());
        Assert.StartsWith("\uFEFF", texto, StringComparison.Ordinal);
        Assert.Contains(reporte == "adeudo" ? "\r\n,Total," : "\r\nTotal,", texto, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await ciu.GetAsync(U($"{ruta}/csv"))).StatusCode);
        using var pdf = await dir.GetAsync(U($"{ruta}/pdf"));
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(await pdf.Content.ReadAsByteArrayAsync()), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await ciu.GetAsync(U($"{ruta}/pdf"))).StatusCode);
    }

    [Fact]
    public async Task Rf_Est_04_AdeudoPorColoniaExcluyePrescritoYRespetaFiltros()
    {
        var nombre = $"Adeudo {Guid.CreateVersion7():N}";
        // Lejos de la ciudad, como en Preparar: si no, los predios que activan otras pruebas caían aquí.
        var idColonia = await Escenario.Escalar<long>(
            """
            INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
            VALUES (@nombre, 'Colonia', '96400', ST_Multi(ST_Transform(ST_MakeEnvelope(301100, 1951100, 301110, 1951110, 32615), 4326)))
            RETURNING colonia_id
            """, new { nombre });
        var (predio, _) = await Escenario.Predio(null);
        var (alCorriente, _) = await Escenario.Predio(null);
        // Uno en trámite en la misma colonia: no es predio activo y el adeudo no lo cuenta (como «Predios activos»).
        var (enTramite, _) = await Escenario.Predio(null);
        await Escenario.AsignarClave(predio);
        await Escenario.AsignarClave(alCorriente);
        await Escenario.Sql(
            "UPDATE cartografia.predio SET colonia_id = @idColonia, tipo_zona = 'urbana', uso = 'habitacional' WHERE predio_id = @enTramite",
            new { idColonia, enTramite });
        await Escenario.Sql(
            """
            UPDATE cartografia.predio SET colonia_id = @idColonia, tipo_zona = 'urbana', uso = 'habitacional'
             WHERE predio_id IN (@predio, @alCorriente);
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado)
            VALUES (@predio, extract(year FROM now() AT TIME ZONE 'America/Mexico_City')::smallint, 1, 150.55, 20.30),
                   (@predio, 1999, 1, 900, 0), (@alCorriente, 1999, 1, 800, 0);
            SELECT auditoria.refrescar_vistas('predial');
            """, new { idColonia, predio, alCorriente });
        var montoSql = await Escenario.Escalar<decimal>(
            "SELECT sum(greatest(saldo_predial, 0)) FROM cartografia.v_predio_ficha WHERE predio_id IN (@predio, @alCorriente)",
            new { predio, alCorriente });

        var (dir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var (estado, cuerpo) = await Get(dir, $"{Reportes}/adeudo?zona=urbana&uso=habitacional");
        Assert.Equal(HttpStatusCode.OK, estado);
        var colonia = Colonia(cuerpo, nombre)!.Value;
        Assert.Equal(idColonia, colonia.GetProperty("colonia_id").GetInt64());
        Assert.Equal(1L, colonia.GetProperty("predios_con_adeudo").GetInt64());
        Assert.Equal(2L, colonia.GetProperty("predios_totales").GetInt64());
        Assert.Equal(130.25m, montoSql);
        Assert.Equal(montoSql, Monto(colonia, "monto_adeudado"));
        var colonias = cuerpo.GetProperty("colonias").EnumerateArray().ToArray();
        Assert.Equal(colonias.Sum(c => Monto(c, "monto_adeudado")), Monto(cuerpo, "monto_adeudado"));
        Assert.Equal(colonias.Sum(c => c.GetProperty("predios_totales").GetInt64()), cuerpo.GetProperty("predios_totales").GetInt64());
        Assert.Equal(colonias.Sum(c => c.GetProperty("predios_con_adeudo").GetInt64()), cuerpo.GetProperty("predios_con_adeudo").GetInt64());

        var (_, rural) = await Get(dir, $"{Reportes}/adeudo?zona=rural");
        Assert.Null(Colonia(rural, nombre));
        var (_, comercial) = await Get(dir, $"{Reportes}/adeudo?uso=comercial");
        Assert.Null(Colonia(comercial, nombre));
        var (invalido, _) = await Get(dir, $"{Reportes}/adeudo?uso=hotel");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalido);
    }

    [Fact]
    public async Task Rf_Est_04_ContribuyentesPredialAgrupaPorAntiguedadYRespetaPrescripcion()
    {
        var marca = Guid.CreateVersion7().ToString("N")[..8];
        var hoy = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6)).DateTime);
        var bimestreActual = hoy.Year * 6 + (hoy.Month - 1) / 2;
        static (short Ejercicio, short Periodo) BimestreDe(int indice) => ((short)(indice / 6), (short)(indice % 6 + 1));

        async Task<(long PredioId, string Nombre)> CrearContribuyente(string sufijo, params (int Atraso, decimal Saldo)[] adeudos)
        {
            var nombre = $"Contrib {marca} {sufijo}";
            var persona = await Escenario.Escalar<long>(
                """
                INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, curp)
                VALUES ('fisica', @nombre, 'Prueba', @curp) RETURNING persona_id
                """, new { nombre, curp = Escenario.CurpUnica().Valor });
            var (predio, _) = await Escenario.Predio(new PersonaId(persona));
            await Escenario.AsignarClave(predio);
            foreach (var (atraso, saldo) in adeudos)
            {
                var (ej, per) = BimestreDe(bimestreActual - atraso);
                await Escenario.Sql(
                    """
                    INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado)
                    VALUES (@predio, @ej, @per, @saldo, 0)
                    """, new { predio, ej, per, saldo });
            }
            return (predio, $"{nombre} Prueba");
        }

        var (_, alCorriente) = await CrearContribuyente("A", (35, 900m)); // prescrito: cuenta como al corriente
        var (_, vencido) = await CrearContribuyente("B", (2, 120m));       // antiguedad 3 (< 6): vencidos
        var (_, unAnio) = await CrearContribuyente("C", (6, 250m));        // antiguedad 7 (6..11): un_anio
        var (_, dosAnios) = await CrearContribuyente("D", (14, 400m));     // antiguedad 15 (12..29): dos_anios
        var (_, cincoAnios) = await CrearContribuyente("E", (29, 750m));   // antiguedad 30 (tope): cinco_anios

        var (dir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var (estado, cuerpo) = await Get(dir, $"{Reportes}/contribuyentes-predial?por_pagina=100");
        Assert.Equal(HttpStatusCode.OK, estado);
        var grupos = cuerpo.GetProperty("grupos").EnumerateArray().Select(g => g.GetProperty("grupo").GetString()!).ToArray();
        Assert.Equal(["al_corriente", "vencidos", "un_anio", "dos_anios", "cinco_anios"], grupos);

        foreach (var (clave, esperadoNombre) in new[]
                 {
                     ("al_corriente", alCorriente),
                     ("vencidos", vencido),
                     ("un_anio", unAnio),
                     ("dos_anios", dosAnios),
                     ("cinco_anios", cincoAnios),
                 })
        {
            var (st, filtrado) = await Get(dir, $"{Reportes}/contribuyentes-predial?grupo={clave}&por_pagina=100");
            Assert.Equal(HttpStatusCode.OK, st);
            Assert.Equal(clave, filtrado.GetProperty("grupo").GetString());
            Assert.Contains(filtrado.GetProperty("elementos").EnumerateArray(),
                e => e.GetProperty("nombre").GetString() == esperadoNombre && e.GetProperty("grupo").GetString() == clave);
        }

        using var csv = await dir.GetAsync(U($"{Reportes}/contribuyentes-predial/csv?grupo=un_anio"));
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        var textoCsv = System.Text.Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync());
        Assert.Contains(unAnio, textoCsv, StringComparison.Ordinal);
        Assert.DoesNotContain(vencido, textoCsv, StringComparison.Ordinal);

        var (invalido, _) = await Get(dir, $"{Reportes}/contribuyentes-predial?grupo=diez_anios");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalido);
    }

    [Fact]
    public async Task Rf_Est_05_RecaudacionSumaSoloConfirmadosEnElMesLocal()
    {
        var (dir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var solicitante = await Escenario.Usuario(Rol.Ciudadano);
        var persona = await Escenario.PersonaDe(solicitante);
        var marca = Guid.CreateVersion7().ToString("N");
        // Los demás casos de pagos usan fechas recientes. Enero de 2000 permite probar el corte local sin carreras.
        await Escenario.Sql(
            """
            WITH t AS (
                INSERT INTO tramites.tramite (tipo, solicitante_id, titular_id, fecha_limite)
                VALUES ('cedula', @solicitante, @persona, catalogo.hoy() + 15) RETURNING tramite_id
            ), o AS (
                INSERT INTO pagos.orden_pago (tramite_id, order_id, monto, fecha_limite, estado)
                SELECT tramite_id, @marca, 30.30, now(), 'pagada' FROM t RETURNING orden_pago_id
            )
            INSERT INTO pagos.pago (orden_pago_id, openpay_id, metodo, estado, monto, completado_en)
            SELECT o.orden_pago_id, @marca || v.sufijo, v.metodo::catalogo.metodo_pago, v.estado::catalogo.estado_pago,
                   v.monto, v.confirmado::timestamptz
              FROM o CROSS JOIN (VALUES
                ('a', 'card', 'completed', 10.10, '2000-01-01 06:00:00+00'),
                ('b', 'bank_account', 'completed', 20.20, '2000-02-01 05:59:59+00'),
                ('c', 'store', 'completed', 99.00, '2000-01-01 05:59:59+00'),
                ('d', 'store', 'completed', 88.00, '2000-02-01 06:00:00+00'),
                ('e', 'store', 'refunded', 77.00, '2000-01-15 06:00:00+00'),
                ('f', 'store', 'charge_pending', 66.00, NULL)
              ) v(sufijo, metodo, estado, monto, confirmado)
            """, new { solicitante = solicitante.Valor, persona = persona.Valor, marca });
        var (estado, cuerpo) = await Get(dir, $"{Reportes}/recaudacion?desde=2000-01&hasta=2000-01");
        Assert.Equal(HttpStatusCode.OK, estado);
        var mes = Assert.Single(cuerpo.GetProperty("meses").EnumerateArray());
        Assert.Equal("2000-01", mes.GetProperty("mes").GetString());
        var metodos = mes.GetProperty("metodos").EnumerateArray().ToArray();
        Assert.Equal(new[] { "bank_account", "card" }, metodos.Select(m => m.GetProperty("metodo").GetString()));
        var sumaSql = await Escenario.Escalar<decimal>(
            """
            SELECT sum(monto) FROM pagos.pago WHERE estado = 'completed'
             AND completado_en >= '2000-01-01 06:00:00+00' AND completado_en < '2000-02-01 06:00:00+00'
            """);
        Assert.Equal(sumaSql, Monto(cuerpo, "monto_total"));
        Assert.Equal(sumaSql, Monto(mes, "monto"));
        Assert.Equal(sumaSql, metodos.Sum(m => Monto(m, "monto")));
        Assert.Equal(metodos.Sum(m => m.GetProperty("pagos").GetInt64()), cuerpo.GetProperty("total_pagos").GetInt64());

        // El CSV dice el método como lo lee una persona, igual que el PDF.
        var csv = await dir.GetStringAsync(U($"{Reportes}/recaudacion/csv?desde=2000-01&hasta=2000-01"));
        Assert.Contains("2000-01,Transferencia SPEI,", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("bank_account", csv, StringComparison.Ordinal);

        var (invalido, error) = await Get(dir, $"{Reportes}/recaudacion?desde=2000-13");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalido);
        Assert.True(error.GetProperty("campos").TryGetProperty("desde", out _));
    }

    [Fact]
    public async Task Rf_Est_06_TramitesCuentaTodosYCalculaDiasSoloParaTerminados()
    {
        var (dir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var solicitante = await Escenario.Usuario(Rol.Ciudadano);
        var persona = await Escenario.PersonaDe(solicitante);
        // Ventana histórica que no se cruza con los flujos normales de las otras clases.
        await Escenario.Sql(
            """
            WITH t AS (
                INSERT INTO tramites.tramite (tipo, estado, solicitante_id, titular_id, fecha_solicitud, fecha_limite)
                SELECT v.tipo::catalogo.tipo_tramite, v.estado::catalogo.estado_tramite, @solicitante, @persona,
                       v.solicitud::timestamptz, date '2000-03-15'
                  FROM (VALUES ('cedula', 'emitido', '2000-03-01 06:00:00+00'),
                               ('cedula', 'rechazado', '2000-03-01 06:00:00+00'),
                               ('no_adeudo', 'cancelado', '2000-03-01 06:00:00+00'),
                               ('cedula', 'en_revision', '2000-03-01 06:00:00+00'),
                               ('cedula', 'recibido', '2000-03-01 05:59:59+00')) v(tipo, estado, solicitud)
                RETURNING tramite_id, estado, fecha_solicitud
            )
            INSERT INTO tramites.tramite_evento (tramite_id, de_estado, a_estado, creado_en)
            SELECT tramite_id, 'en_revision', estado, fecha_solicitud + (CASE estado
                WHEN 'emitido' THEN interval '1 day' WHEN 'rechazado' THEN interval '2 days' ELSE interval '6 days' END)
              FROM t WHERE estado IN ('emitido', 'rechazado', 'cancelado')
            """, new { solicitante = solicitante.Valor, persona = persona.Valor });
        var (estado, cuerpo) = await Get(dir, $"{Reportes}/tramites?desde=2000-03-01&hasta=2000-03-01");
        Assert.Equal(HttpStatusCode.OK, estado);
        var totalSql = await Escenario.Escalar<long>(
            """
            SELECT count(*) FROM tramites.tramite
             WHERE fecha_solicitud >= '2000-03-01 06:00:00+00' AND fecha_solicitud < '2000-03-02 06:00:00+00'
            """);
        var desglose = cuerpo.GetProperty("desglose").EnumerateArray().ToArray();
        Assert.Equal(totalSql, cuerpo.GetProperty("total_tramites").GetInt64());
        Assert.Equal(totalSql, desglose.Sum(f => f.GetProperty("tramites").GetInt64()));
        var abiertos = Assert.Single(desglose, f => f.GetProperty("estado").GetString() == "en_revision");
        Assert.Equal("cedula", abiertos.GetProperty("tipo").GetString());
        // #653: el cancelado (6 días) no cuenta para los tiempos de atención; solo el emitido (1) y el rechazado (2).
        var cancelados = Assert.Single(desglose, f => f.GetProperty("estado").GetString() == "cancelado").GetProperty("tramites").GetInt64();
        Assert.Equal(totalSql - abiertos.GetProperty("tramites").GetInt64() - cancelados, cuerpo.GetProperty("terminados_con_tiempo").GetInt64());
        Assert.Equal(1.5m, cuerpo.GetProperty("mediana_dias").GetDecimal());
        Assert.Equal(1.5m, cuerpo.GetProperty("promedio_dias").GetDecimal());

        var (invalido, error) = await Get(dir, $"{Reportes}/tramites?desde=2000-03-02&hasta=2000-03-01");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalido);
        Assert.True(error.GetProperty("campos").TryGetProperty("hasta", out _));
    }

    private static decimal Monto(JsonElement objeto, string propiedad) =>
        decimal.Parse(objeto.GetProperty(propiedad).GetString()!, CultureInfo.InvariantCulture);
}
