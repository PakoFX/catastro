using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Api.Dominio.Tramites;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Trabajos;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Valores;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// RF-CAS-05 y RF-CAS-06 (ADR-0010): el reparto de lo que nadie toma, la reasignación del Director y los casos
/// que vuelven al reparto cuando un Gestor deja de estar activo. El ADM nunca toca casos (BPMN M2).
/// </summary>
/// <remarks>
/// Corre sola (#522): el reparto mira a todos los Gestores activos de la base, y con otras clases en paralelo
/// un Gestor que otra prueba activa a media prueba se llevaba el caso que se esperaba para el de esta.
/// </remarks>
[Trait("Category", "Integracion")]
[Collection(RepartoSinParalelo.Nombre)]
public sealed class RepartoCasosPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static Uri U(string r) => new(r, UriKind.Relative);

    private static string Dueno => Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!);

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Leer(HttpResponseMessage r)
    {
        var t = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, t.Length > 0 && t[0] is '{' or '[' ? JsonElement.Parse(t) : default);
    }

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Post(HttpClient h, string ruta, object? c = null) =>
        await Leer(await h.PostAsync(U(ruta), c is null ? null : JsonContent.Create(c)));

    /// <summary>
    /// El personal nace «pendiente» y queda activo («verificada») al confirmar su correo. #624: para recibir casos,
    /// además, ya inició sesión alguna vez.
    /// </summary>
    private static Task Activos(params UsuarioId[] gestores) =>
        Escenario.Sql(
            """
            UPDATE seguridad.usuario SET estado = 'verificada' WHERE usuario_id = ANY(@ids);
            INSERT INTO seguridad.sesion (usuario_id, expira) SELECT unnest(@ids), now() + interval '1 hour';
            """,
            new { ids = gestores.Select(g => g.Valor).ToArray() });

    private static async Task<(string Folio, long Id)> Cedula(HttpClient ciudadano, UsuarioId dueno)
    {
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(dueno));
        var (e, t) = await Post(ciudadano, "/api/v1/tramites", new { tipo = "cedula", predio });
        Assert.Equal(HttpStatusCode.Created, e);
        var folio = t.GetProperty("folio").GetString()!;
        return (folio, await Escenario.Escalar<long>("SELECT tramite_id FROM tramites.tramite WHERE folio = @folio", new { folio }));
    }

    /// <summary>#1117: lo leído del ciudadano se guarda en la base con el estado en que lo leyó; se marca y desmarca.</summary>
    [Fact]
    public async Task Mig_1117_ElCiudadanoGuardaLoLeidoEnLaBaseYLoMarcaComoNoLeido()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cOtro, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (folio, id) = await Cedula(cCiu, ciu);
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'observaciones' WHERE tramite_id = @id", new { id });
        async Task<string?> EstadoLeido(HttpClient c)
        {
            var (e, leidos) = await Leer(await c.GetAsync(U("/api/v1/avisos/leidos")));
            Assert.Equal(HttpStatusCode.OK, e);
            return leidos.EnumerateArray().Where(l => l.GetProperty("folio").GetString() == folio).Select(l => l.GetProperty("estado").GetString()).SingleOrDefault();
        }

        Assert.Null(await EstadoLeido(cCiu));
        // Se guarda en qué estado lo leyó: si el trámite cambia de estado, el cliente lo vuelve a contar.
        Assert.Equal(HttpStatusCode.NoContent, (await cCiu.PostAsync(U($"/api/v1/tramites/{folio}/avisos/leido"), null)).StatusCode);
        Assert.Equal("observaciones", await EstadoLeido(cCiu));
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'por_pagar' WHERE tramite_id = @id", new { id });
        Assert.Equal("observaciones", await EstadoLeido(cCiu));

        Assert.Equal(HttpStatusCode.NoContent, (await cCiu.DeleteAsync(U($"/api/v1/tramites/{folio}/avisos/leido"))).StatusCode);
        Assert.Null(await EstadoLeido(cCiu));

        // «Marcar todas como leídas»: lo que no ve se ignora; vacío o más de 100 es 422.
        Assert.Equal(HttpStatusCode.NoContent, (await Post(cCiu, "/api/v1/avisos/leidos", new { folios = new[] { folio, "CAT-1999-000001" } })).Estado);
        Assert.Equal("por_pagar", await EstadoLeido(cCiu));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(cCiu, "/api/v1/avisos/leidos", new { folios = Array.Empty<string>() })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Post(cCiu, "/api/v1/avisos/leidos", new { folios = Enumerable.Range(1, 101).Select(i => $"CAT-2026-{i:000000}").ToArray() })).Estado);

        // Otro ciudadano no ve ese trámite: ni lo marca ni lo ve en sus leídos.
        Assert.Equal(HttpStatusCode.NotFound, (await cOtro.PostAsync(U($"/api/v1/tramites/{folio}/avisos/leido"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cOtro.DeleteAsync(U($"/api/v1/tramites/{folio}/avisos/leido"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(cOtro, "/api/v1/avisos/leidos", new { folios = new[] { folio } })).Estado);
        Assert.Null(await EstadoLeido(cOtro));
        Assert.Equal("por_pagar", await EstadoLeido(cCiu));
    }

    /// <summary>
    /// #1093: la campana del Gestor avisa de todo lo que pasa en sus casos (correcciones aunque no haya documento en
    /// revisión manual, pago, devolución del Director, decisión de sus cobros, oposiciones y el final, que llega leído), y
    /// la del Director, de los trámites que esperan su firma.
    /// </summary>
    [Fact]
    public async Task Mig_1093_LaCampanaAvisaDeTodoLoQuePasaEnLosCasos()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cGes, ges) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (cDir, dir) = await Escenario.ClienteCon(api, Rol.Director);
        var (folio, id) = await Cedula(cCiu, ciu);
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'en_revision', asignado_a = @ges, asignado_en = now() WHERE tramite_id = @id", new { ges = ges.Valor, id });
        async Task Paso(string de, string a, UsuarioId quien, string? motivo = null)
        {
            await Escenario.Sql("UPDATE tramites.tramite SET estado = @a::catalogo.estado_tramite WHERE tramite_id = @id", new { a, id });
            await Escenario.Sql(
                "INSERT INTO tramites.tramite_evento (tramite_id, de_estado, a_estado, usuario_id, motivo) VALUES (@id, @de::catalogo.estado_tramite, @a::catalogo.estado_tramite, @quien, @motivo)",
                new { id, de, a, quien = quien.Valor, motivo });
        }
        async Task<JsonElement?> Aviso(Func<JsonElement, bool> cual)
        {
            var (e, avisos) = await Leer(await cGes.GetAsync(U("/api/v1/casos/avisos")));
            Assert.Equal(HttpStatusCode.OK, e);
            return avisos.EnumerateArray().Where(a => a.GetProperty("folio").GetString() == folio && cual(a)).Cast<JsonElement?>().SingleOrDefault();
        }
        static string? Evento(JsonElement a) => a.TryGetProperty("evento", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        // Corrigió solo datos (sin documento en revisión manual) y reenvió: el Gestor se entera igual.
        await Paso("observaciones", "en_revision", ciu);
        Assert.NotNull(await Aviso(a => a.GetProperty("documentos_corregidos").GetBoolean()));

        // Se confirmó el pago.
        await Paso("por_pagar", "pagado", ciu);
        var pagado = Assert.NotNull(await Aviso(a => Evento(a) == "pagado"));
        Assert.False(pagado.GetProperty("leido").GetBoolean());

        // El Director lo devolvió, con su motivo y su nombre.
        await Paso("por_autorizar", "en_revision", dir, "Falta revisar la superficie");
        var devuelto = Assert.NotNull(await Aviso(a => Evento(a) == "devuelto"));
        Assert.Equal("Falta revisar la superficie", devuelto.GetProperty("motivo").GetString());
        Assert.False(string.IsNullOrEmpty(devuelto.GetProperty("por").GetString()));

        // El Director devolvió los cobros que propuso; la base guarda cuándo.
        var orden = await Escenario.Escalar<long>(
            """
            INSERT INTO pagos.orden_pago (tramite_id, order_id, monto, fecha_limite, estado, propuesta_por)
            VALUES (@id, @oid, 500, now() + interval '3 days', 'por_autorizar', @ges) RETURNING orden_pago_id
            """, new { id, oid = $"OP{Guid.CreateVersion7():N}", ges = ges.Valor });
        Assert.Null(await Aviso(a => Evento(a) is "cobros_devueltos" or "cobros_autorizados"));
        await Escenario.Sql("UPDATE pagos.orden_pago SET estado = 'cancelada', autorizada_por = @dir, observaciones = 'Son dos planos' WHERE orden_pago_id = @orden",
            new { dir = dir.Valor, orden });
        Assert.True(await Escenario.Escalar<bool>("SELECT decidida_en IS NOT NULL FROM pagos.orden_pago WHERE orden_pago_id = @orden", new { orden }));
        var cobros = Assert.NotNull(await Aviso(a => Evento(a) == "cobros_devueltos"));
        Assert.Equal("Son dos planos", cobros.GetProperty("motivo").GetString());

        // Alguien se opuso.
        await Escenario.Sql("INSERT INTO tramites.oposicion (tramite_id, plazo) VALUES (@id, current_date + 15)", new { id });
        await Escenario.Sql("INSERT INTO tramites.oposicion_presentada (tramite_id, persona_id, motivo) VALUES (@id, @p, 'Soy heredero')",
            new { id, p = (await Escenario.PersonaDe(ciu)).Valor });
        Assert.NotNull(await Aviso(a => Evento(a) == "oposicion"));

        // #1120: la lista va del más reciente al más viejo, leídos o no.
        var (_, todos) = await Leer(await cGes.GetAsync(U("/api/v1/casos/avisos")));
        var fechas = todos.EnumerateArray().Where(a => !a.GetProperty("urgente").GetBoolean()).Select(a => a.GetProperty("creado_en").GetDateTimeOffset()).ToList();
        Assert.True(fechas.Count >= 2);
        Assert.Equal(fechas.OrderByDescending(f => f), fechas);

        // Llega a la firma: el Director lo ve en su campana hasta que lo abre; el Gestor no ve esa lista.
        await Paso("en_revision", "por_autorizar", ges);
        JsonElement? PorFirmar(JsonElement l) => l.EnumerateArray().Where(c => c.GetProperty("folio").GetString() == folio).Cast<JsonElement?>().SingleOrDefault();
        var (ef, lista) = await Leer(await cDir.GetAsync(U("/api/v1/casos/por-autorizar")));
        Assert.Equal(HttpStatusCode.OK, ef);
        Assert.False(Assert.NotNull(PorFirmar(lista)).GetProperty("leido").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await cGes.GetAsync(U("/api/v1/casos/por-autorizar"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await cDir.PostAsync(U($"/api/v1/tramites/{folio}/avisos/leido"), null)).StatusCode);
        (_, lista) = await Leer(await cDir.GetAsync(U("/api/v1/casos/por-autorizar")));
        Assert.True(Assert.NotNull(PorFirmar(lista)).GetProperty("leido").GetBoolean());

        // Emitido: el aviso de salida llega ya leído y los cobros de un trámite terminado ya no se avisan.
        await Paso("por_autorizar", "emitido", dir);
        var emitido = Assert.NotNull(await Aviso(a => Evento(a) == "emitido"));
        Assert.True(emitido.GetProperty("leido").GetBoolean());
        Assert.Null(await Aviso(a => Evento(a) == "cobros_devueltos"));
        (_, lista) = await Leer(await cDir.GetAsync(U("/api/v1/casos/por-autorizar")));
        Assert.Null(PorFirmar(lista));
    }

    /// <summary>
    /// #764 (ERS §8.1): el solicitante ya no cancela en «observaciones» ni en «por pagar», y la pantalla le dice qué hacer;
    /// el Gestor que lleva el caso lo rechaza con motivo, y la orden de pago pendiente expira.
    /// </summary>
    [Fact]
    public async Task Rf_Cas_04_ElGestorRechazaDesdeObservacionesYPorPagar()
    {
        var (cGes, ges) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (obs, _) = await Cedula(cCiu, ciu);
        var (pp, idPp) = await Cedula(cCiu, ciu);
        var orden = $"CAT-764-{Guid.CreateVersion7():N}";
        await Escenario.Sql(
            """
            UPDATE tramites.tramite SET estado = 'observaciones', asignado_a = @g, asignado_en = now() WHERE folio = @obs;
            UPDATE tramites.tramite SET estado = 'por_pagar', asignado_a = @g, asignado_en = now() WHERE folio = @pp;
            INSERT INTO pagos.orden_pago (tramite_id, order_id, monto, fecha_limite, estado)
            VALUES (@idPp, @orden, 250.00, now() + interval '72 hours', 'pendiente');
            """,
            new { g = ges.Valor, obs, pp, idPp, orden });

        foreach (var folio in new[] { obs, pp })
        {
            var (_, t) = await Leer(await cCiu.GetAsync(U($"/api/v1/tramites/{folio}")));
            var cancelacion = t.GetProperty("cancelacion");
            Assert.False(cancelacion.GetProperty("puede").GetBoolean());
            Assert.Contains("ventanilla", cancelacion.GetProperty("motivo").GetString(), StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(cGes, $"/api/v1/tramites/{folio}/rechazar", new { motivo = " " })).Estado);
            Assert.Equal(HttpStatusCode.NoContent, (await Post(cGes, $"/api/v1/tramites/{folio}/rechazar", new { motivo = "El solicitante pidió otro trámite por error" })).Estado);
            Assert.Equal("rechazado", await Escenario.Escalar<string>("SELECT estado::text FROM tramites.tramite WHERE folio = @folio", new { folio }));
        }
        Assert.Equal("expirada", await Escenario.Escalar<string>("SELECT estado::text FROM pagos.orden_pago WHERE order_id = @orden", new { orden }));
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cGes, $"/api/v1/tramites/{pp}/rechazar", new { motivo = "Ya estaba rechazado, se intenta de nuevo" })).Estado);
    }

    /// <summary>
    /// RF-COB-01 (#705): `caso=cobros` trae todos los trámites con cobros por autorizar, no solo los recientes; el que ya
    /// tiene su orden autorizada (pendiente de pago) no sale.
    /// </summary>
    [Fact]
    public async Task Rf_Cob_01_LaBandejaFiltraTodosLosCobrosPorAutorizar()
    {
        var (cDir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var ges = await Escenario.Usuario(Rol.Gestor);
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var folios = new List<string>();
        for (var i = 0; i < 13; i++)
        {
            folios.Add((await Cedula(cCiu, ciu)).Folio);
        }
        await Escenario.Sql(
            """
            UPDATE tramites.tramite SET estado = 'en_revision', asignado_a = @g, asignado_en = now() WHERE folio = ANY(@folios);
            INSERT INTO pagos.orden_pago (tramite_id, order_id, monto, fecha_limite, estado, propuesta_por)
            SELECT tramite_id, 'CAT-705-' || folio || '-' || @sufijo, 250.00, now() + interval '72 hours',
                   CASE WHEN folio = @autorizado THEN 'pendiente' ELSE 'por_autorizar' END::catalogo.estado_orden_pago, @g
              FROM tramites.tramite WHERE folio = ANY(@folios);
            """,
            new { g = ges.Valor, folios = folios.ToArray(), autorizado = folios[^1], sufijo = Guid.CreateVersion7().ToString("N") });
        var curp = await Escenario.Escalar<string>(
            "SELECT p.curp FROM padron.persona p JOIN seguridad.usuario u USING (persona_id) WHERE u.usuario_id = @u", new { u = ciu.Valor });

        var (e, pagina) = await Leer(await cDir.GetAsync(U($"/api/v1/tramites?caso=cobros&persona={curp}&por_pagina=100")));
        Assert.Equal(HttpStatusCode.OK, e);
        Assert.Equal(12, pagina.GetProperty("total").GetInt64());
        var vistos = pagina.GetProperty("elementos").EnumerateArray().Select(t => t.GetProperty("folio").GetString()!).ToHashSet();
        Assert.Equal(folios.Take(12).ToHashSet(), vistos);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Leer(await cDir.GetAsync(U("/api/v1/tramites?caso=otros")))).Estado);
    }

    /// <summary>
    /// #917 (RF-CAS-05): el caso se reparte en cuanto llega (sin esperar un día hábil) al Gestor que menos casos ha
    /// recibido en el mes, no al que menos tiene abiertos; a quien lo soltó no se le regresa si hay otro.
    /// </summary>
    [Fact]
    public async Task ElRepartoEsInmediatoYParejoSinCastigarAlRapido()
    {
        var rapido = await Escenario.Usuario(Rol.Gestor);
        var lento = await Escenario.Usuario(Rol.Gestor);
        await Activos(rapido, lento);
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var nuevos = new List<long>();
        for (var i = 0; i < 4; i++)
        {
            nuevos.Add((await Cedula(cCiu, ciu)).Id);
        }
        var previos = new List<long>();
        for (var i = 0; i < 4; i++)
        {
            previos.Add((await Cedula(cCiu, ciu)).Id);
        }
        var soltado = (await Cedula(cCiu, ciu)).Id;

        // Todo en una transacción que se deshace: los demás Gestores de la base de pruebas quedan fuera.
        await using var c = new NpgsqlConnection(Dueno);
        await c.OpenAsync();
        await using var tx = await c.BeginTransactionAsync();
        await c.ExecuteAsync(
            """
            UPDATE seguridad.usuario u SET estado = 'baja' FROM seguridad.rol r
             WHERE r.rol_id = u.rol_id AND r.base = 'GES' AND u.estado = 'verificada' AND u.usuario_id NOT IN (@rapido, @lento);
            UPDATE auditoria.cola_trabajo SET terminado_en = now() WHERE tipo = 'repartir_casos' AND terminado_en IS NULL;
            -- Los demás casos libres de la base de pruebas no entran en este reparto.
            UPDATE tramites.tramite SET estado = 'emitido' WHERE asignado_a IS NULL AND estado IN ('en_revision', 'pagado');
            -- Este mes el rápido ya recibió 3 casos y los terminó (0 abiertos); el lento recibió 1 y lo sigue llevando.
            UPDATE tramites.tramite SET estado = 'emitido', asignado_a = @rapido WHERE tramite_id = ANY(@previos[1:3]);
            UPDATE tramites.tramite SET estado = 'en_revision', asignado_a = @lento WHERE tramite_id = @previos[4];
            INSERT INTO tramites.caso_movimiento (tramite_id, tipo, a, por, creado_en)
            SELECT t, 'tomar', CASE WHEN t = @previos[4] THEN @lento ELSE @rapido END, CASE WHEN t = @previos[4] THEN @lento ELSE @rapido END,
                   now() - interval '1 minute' FROM unnest(@previos) t;
            -- El lento soltó este caso: no se le regresa.
            INSERT INTO tramites.caso_movimiento (tramite_id, tipo, de, por, motivo) VALUES (@soltado, 'soltar', @lento, @lento, 'No me da tiempo');
            SELECT set_config('app.rol', '', true);
            """,
            new { rapido = rapido.Valor, lento = lento.Valor, previos = previos.ToArray(), soltado },
            tx);

        // Llegar a «en revisión» pide una corrida inmediata (una sola en espera).
        await c.ExecuteAsync("UPDATE tramites.tramite SET estado = 'en_revision' WHERE tramite_id = ANY(@ids)", new { ids = nuevos.Append(soltado).ToArray() }, tx);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>(
            "SELECT count(*)::int FROM auditoria.cola_trabajo WHERE tipo = 'repartir_casos' AND terminado_en IS NULL AND ejecutar_en <= now() + interval '1 minute'",
            transaction: tx));

        Assert.Equal(5, await c.ExecuteScalarAsync<int>("SELECT tramites.repartir_casos()", transaction: tx));
        var a = (await c.QueryAsync<(long Id, long? A)>(
            "SELECT tramite_id, asignado_a FROM tramites.tramite WHERE tramite_id = ANY(@ids)", new { ids = nuevos.Append(soltado).ToArray() }, tx))
            .ToDictionary(x => x.Id, x => x.A);
        // El lento lo soltó: va al rápido aunque le toque al lento por conteo.
        Assert.Equal(rapido.Valor, a[soltado]);
        // De los otros cuatro, el lento recibe 3: antes, el rápido (0 abiertos) se los llevaba por terminar pronto.
        var recibidos = await c.QueryAsync<(long G, int N)>(
            "SELECT g, tramites.casos_recibidos_mes(g) FROM unnest(@gs) g", new { gs = new[] { rapido.Valor, lento.Valor } }, tx);
        Assert.Equal(new[] { 5, 4 }, recibidos.OrderBy(x => x.G == rapido.Valor ? 0 : 1).Select(x => x.N));
        Assert.Equal(3, a.Count(x => x.Key != soltado && x.Value == lento.Valor));

        // Solo el sistema reparte.
        await c.ExecuteAsync("SELECT set_config('app.rol', 'GES', true)", transaction: tx);
        await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteScalarAsync<int>("SELECT tramites.repartir_casos()", transaction: tx));
        await tx.RollbackAsync();
    }

    /// <summary>#917: con casos sin Gestor se avisa al Director y al Administrador, y no otra vez en 24 h.</summary>
    [Fact]
    public async Task SinGestorDisponibleSeAvisaUnaVezAlDia()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (_, id) = await Cedula(cCiu, ciu);
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'en_revision', asignado_a = NULL WHERE tramite_id = @id", new { id });
        await Activos(await Escenario.Usuario(Rol.Director)); // a quién avisar, aunque la base esté recién creada
        var asunto = $"Prueba sin Gestores {Guid.CreateVersion7():N}";
        var sistema = new PgSistema(api.Fuente);
        await using (var tx = await sistema.Iniciar(Contexto.Sistema()))
        {
            var (libres, correos) = await tx.AvisoSinGestores(asunto);
            Assert.True(libres >= 1);
            Assert.NotEmpty(correos);
            await tx.Encolar(Correos.SinGestores(Correo.Desde(correos[0]), libres, "http://localhost/personal/bandeja") with { Asunto = asunto }, null);
            await tx.Confirmar();
        }
        await using (var tx = await sistema.Iniciar(Contexto.Sistema()))
        {
            Assert.Empty((await tx.AvisoSinGestores(asunto)).Correos);
        }
    }

    /// <summary>
    /// #926 (RF-CAS-01, RF-CAS-06): el Gestor pide soltar el caso y lo sigue llevando; el Director rechaza (sigue con él y
    /// se le avisa) o aprueba (pasa a otro Gestor elegido o al que elija el sistema). En ningún paso queda sin Gestor.
    /// </summary>
    [Fact]
    public async Task SoltarUnCasoLoApruebaElDirectorYNuncaQuedaLibre()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cGes, ges) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (cOtro, otro) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (cDir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var (cAdm, _) = await Escenario.ClienteCon(api, Rol.Administrador);
        await Activos(ges, otro);
        var (folio, id) = await Cedula(cCiu, ciu);
        await Escenario.Sql(
            "UPDATE tramites.tramite SET estado = 'en_revision', asignado_a = @g, asignado_en = now() WHERE tramite_id = @id",
            new { id, g = ges.Valor });
        string R(string s) => $"/api/v1/tramites/{folio}{s}";
        Task<long?> Lleva() => Escenario.Escalar<long?>("SELECT asignado_a FROM tramites.tramite WHERE tramite_id = @id", new { id });
        async Task<bool> Pendiente(HttpClient quien)
        {
            var (e, lista) = await Leer(await quien.GetAsync(U("/api/v1/casos/solicitudes-soltar")));
            Assert.Equal(HttpStatusCode.OK, e);
            return lista.EnumerateArray().Any(x => x.GetProperty("folio").GetString() == folio);
        }

        // Sin solicitud no hay nada que decidir; el Gestor no decide ni ve la lista.
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cDir, R("/caso/soltar/decision"), new { aprobar = true })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await cGes.GetAsync(U("/api/v1/casos/solicitudes-soltar"))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Post(cGes, R("/caso/soltar"), new { motivo = "Tengo demasiados casos" })).Estado);
        Assert.Equal(ges.Valor, await Lleva());
        Assert.True(await Pendiente(cDir));
        Assert.True(await Pendiente(cAdm));
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cGes, R("/caso/soltar/decision"), new { aprobar = true })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cOtro, R("/caso/soltar/decision"), new { aprobar = false, motivo = "No te lo doy" })).Estado);

        // Rechazar exige motivo; rechazada, sigue con él y le llega el aviso.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(cDir, R("/caso/soltar/decision"), new { aprobar = false })).Estado);
        var (er, rechazo) = await Post(cDir, R("/caso/soltar/decision"), new { aprobar = false, motivo = "Termina este, ya casi está" });
        Assert.True(er == HttpStatusCode.OK, rechazo.ToString());
        Assert.Equal(JsonValueKind.Null, rechazo.GetProperty("soltar_pedido").ValueKind);
        Assert.Equal(ges.Valor, await Lleva());
        Assert.False(await Pendiente(cDir));
        var (_, avisos) = await Leer(await cGes.GetAsync(U("/api/v1/casos/avisos")));
        var aviso = Assert.Single(avisos.EnumerateArray(), x => x.GetProperty("folio").GetString() == folio);
        Assert.True(aviso.GetProperty("soltar_rechazado").GetBoolean());
        Assert.Equal("Termina este, ya casi está", aviso.GetProperty("motivo").GetString());

        // Lo pide otra vez; el Director no se lo puede dar al mismo ni a quien pidió el trámite.
        Assert.Equal(HttpStatusCode.OK, (await Post(cGes, R("/caso/soltar"), new { motivo = "Me voy de vacaciones el lunes" })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(cDir, R("/caso/soltar/decision"), new { aprobar = true, gestor = ges.Valor })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(cDir, R("/caso/soltar/decision"), new { aprobar = true, gestor = ciu.Valor })).Estado);
        Assert.Equal(ges.Valor, await Lleva());

        // Aprobada sin elegir: el sistema se lo da a otro Gestor (nunca al que lo soltó) en ese momento.
        var (ea, aprobado) = await Post(cDir, R("/caso/soltar/decision"), new { aprobar = true });
        Assert.True(ea == HttpStatusCode.OK, aprobado.ToString());
        var nuevo = await Lleva();
        Assert.NotNull(nuevo);
        Assert.NotEqual(ges.Valor, nuevo);
        var ultimo = aprobado.GetProperty("movimientos").EnumerateArray().Last();
        Assert.Equal("reasignar", ultimo.GetProperty("tipo").GetString());
        Assert.Equal("Se aprobó soltar el caso: Me voy de vacaciones el lunes", ultimo.GetProperty("motivo").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cDir, R("/caso/soltar/decision"), new { aprobar = true })).Estado);
        Assert.Equal(0L, await Escenario.Escalar<long>(
            "SELECT count(*) FROM tramites.caso_movimiento WHERE tramite_id = @id AND tipo IN ('soltar', 'liberar')", new { id }));

        // Quien lo recibió lo pide y el Director elige a quién: vuelve con el primero.
        var cNuevo = nuevo == otro.Valor ? cOtro : null;
        if (cNuevo is not null)
        {
            Assert.Equal(HttpStatusCode.OK, (await Post(cNuevo, R("/caso/soltar"), new { motivo = "No conozco esa colonia" })).Estado);
            var (eg, elegido) = await Post(cDir, R("/caso/soltar/decision"), new { aprobar = true, gestor = ges.Valor, motivo = "Regresa con quien lo empezó" });
            Assert.True(eg == HttpStatusCode.OK, elegido.ToString());
            Assert.Equal(ges.Valor, await Lleva());
        }
    }

    /// <summary>
    /// #916 (RF-CAS-01): el Gestor se entera de un trámite nuevo sin abrir la bandeja: libre (24 h), cualquier Gestor
    /// lo ve; cuando el reparto se lo da, sale como nuevo solo a quien lo recibió.
    /// </summary>
    [Fact]
    public async Task ElGestorVeLosTramitesNuevosEnSusAvisos()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (folio, id) = await Cedula(cCiu, ciu);
        var (cGes, ges) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (cOtro, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        async Task<JsonElement?> Aviso(HttpClient quien)
        {
            var (e, avisos) = await Leer(await quien.GetAsync(U("/api/v1/casos/avisos")));
            Assert.Equal(HttpStatusCode.OK, e);
            return avisos.EnumerateArray().Where(x => x.GetProperty("folio").GetString() == folio).Cast<JsonElement?>().FirstOrDefault();
        }
        Assert.Null(await Aviso(cGes)); // recibido, todavía sin enviar

        await Escenario.Sql(
            """
            UPDATE tramites.tramite SET estado = 'en_revision', asignado_a = NULL WHERE tramite_id = @id;
            INSERT INTO tramites.tramite_evento (tramite_id, de_estado, a_estado, motivo) VALUES (@id, 'recibido', 'en_revision', 'Prueba #916');
            """,
            new { id });
        foreach (var quien in new[] { cGes, cOtro })
        {
            var libre = await Aviso(quien);
            Assert.NotNull(libre);
            Assert.True(libre.Value.GetProperty("nuevo").GetBoolean());
            Assert.False(libre.Value.GetProperty("recibido").GetBoolean());
            Assert.Equal(JsonValueKind.Null, libre.Value.GetProperty("lleva").ValueKind);
        }

        // El reparto se lo da a uno: para él es nuevo y suyo; para el otro desaparece.
        await Escenario.Sql(
            """
            UPDATE tramites.tramite SET asignado_a = @g, asignado_en = now() WHERE tramite_id = @id;
            INSERT INTO tramites.caso_movimiento (tramite_id, tipo, a, motivo) VALUES (@id, 'reparto', @g, 'Prueba #916');
            """,
            new { id, g = ges.Valor });
        var suyo = await Aviso(cGes);
        Assert.NotNull(suyo);
        Assert.True(suyo.Value.GetProperty("nuevo").GetBoolean() && suyo.Value.GetProperty("recibido").GetBoolean());
        Assert.Null(await Aviso(cOtro));
    }

    /// <summary>
    /// #629: un requisito nuevo no alcanza a los trámites que ya estaban, y un día inhábil nuevo recorre su fecha límite.
    /// Está aquí porque cambia catálogos que todos comparten y esta clase corre sola.
    /// </summary>
    [Fact]
    public async Task LosCambiosDeCatalogoNoAlteranLosTramitesEnCurso()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (viejo, id) = await Cedula(cCiu, ciu);
        const string Poner = """
            INSERT INTO catalogo.tipo_documento (clave, nombre, aplica_a) VALUES ('QA_629', 'Documento de prueba 629', 'ambas') ON CONFLICT DO NOTHING;
            INSERT INTO catalogo.requisito_tramite (tipo_tramite, tipo_documento_id) SELECT 'cedula', tipo_documento_id FROM catalogo.tipo_documento WHERE clave = 'QA_629';
            """;
        const string Quitar = "DELETE FROM catalogo.requisito_tramite WHERE tipo_documento_id = (SELECT tipo_documento_id FROM catalogo.tipo_documento WHERE clave = 'QA_629')";
        await Escenario.Sql(Poner);
        try
        {
            async Task<bool> Pide(string folio)
            {
                var (_, t) = await Leer(await cCiu.GetAsync(U($"/api/v1/tramites/{folio}")));
                return t.GetProperty("requisitos").EnumerateArray().Any(r => r.GetProperty("clave").GetString() == "QA_629");
            }
            Assert.False(await Pide(viejo));
            Assert.True(await Pide((await Cedula(cCiu, ciu)).Folio));
        }
        finally
        {
            await Escenario.Sql(Quitar);
        }

        // Todo el plazo en una transacción que se deshace: el calendario lo usan las demás pruebas.
        await using var c = new NpgsqlConnection(Dueno);
        await c.OpenAsync();
        await using var tx = await c.BeginTransactionAsync();
        const string Plazo = "SELECT fecha_limite::text || ' ' || tramites.dias_habiles_hasta(fecha_limite) FROM tramites.tramite WHERE tramite_id = @id";
        var antes = (await c.ExecuteScalarAsync<string>(Plazo, new { id }, tx))!.Split(' ');
        await c.ExecuteAsync("INSERT INTO catalogo.dia_inhabil (fecha, motivo) SELECT fecha_limite, 'Prueba' FROM tramites.tramite WHERE tramite_id = @id", new { id }, tx);
        var despues = (await c.ExecuteScalarAsync<string>(Plazo, new { id }, tx))!.Split(' ');
        Assert.True(string.CompareOrdinal(despues[0], antes[0]) > 0, $"{antes[0]} → {despues[0]}");
        Assert.Equal(antes[1], despues[1]); // los mismos días hábiles
    }

    private sealed class RepartoQueFalla : IManejadorTrabajo
    {
        public string Tipo => "repartir_casos";

        public Task Ejecutar(Trabajo trabajo, CancellationToken ct) => throw new InvalidOperationException("falla de prueba");
    }

    /// <summary>#630: si una corrida falla hasta agotar sus intentos, el worker agenda otra y el reparto sigue.</summary>
    [Fact]
    public async Task SiUnaCorridaFallaElRepartoSigue()
    {
        const string Vivas = "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'repartir_casos' AND terminado_en IS NULL AND intentos < max_intentos";
        await Escenario.Sql("""
            UPDATE auditoria.cola_trabajo SET terminado_en = now() WHERE tipo = 'repartir_casos' AND terminado_en IS NULL;
            INSERT INTO auditoria.cola_trabajo (tipo, payload, max_intentos) VALUES ('repartir_casos', '{"tipo": "repartir_casos"}', 1);
            """);
        var worker = new Worker(api.Fuente, [new RepartoQueFalla()], NullLogger<Worker>.Instance);
        Assert.True(await worker.UnaVez(CancellationToken.None));
        Assert.Equal(0L, await Escenario.Escalar<long>(Vivas)); // se agotó: antes, aquí se acababa el reparto
        await worker.AsegurarPeriodicos(CancellationToken.None);
        await worker.AsegurarPeriodicos(CancellationToken.None);
        Assert.Equal(1L, await Escenario.Escalar<long>(Vivas));
    }

    [Fact]
    public async Task ElDirectorReasignaConMotivoYNiElGestorNiElCiudadano()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cGes, ges) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (cDir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var otro = await Escenario.Usuario(Rol.Gestor);
        await Activos(ges, otro);
        var (folio, id) = await Cedula(cCiu, ciu);
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'en_revision', asignado_a = @ges, asignado_en = now() WHERE tramite_id = @id", new { ges = ges.Valor, id });

        var ruta = $"/api/v1/tramites/{folio}/caso/reasignar";
        var cuerpo = new { gestor = otro.Valor, motivo = "Se va de vacaciones" };
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cGes, ruta, cuerpo)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cCiu, ruta, cuerpo)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await cGes.GetAsync(U("/api/v1/casos/gestores"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(cDir, ruta, new { gestor = otro.Valor, motivo = "no" })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(cDir, ruta, new { gestor = ciu.Valor, motivo = "Es ciudadano" })).Estado);
        // MIG-8 (#307): ni al mismo Gestor ni con un motivo sin sentido; los dos son 422 con su campo.
        var (em, mismo) = await Post(cDir, ruta, new { gestor = ges.Valor, motivo = "Ya lo lleva el mismo Gestor" });
        Assert.True(em == HttpStatusCode.UnprocessableEntity && mismo.GetProperty("campos").TryGetProperty("gestor", out _), mismo.ToString());
        var (ea, sinSentido) = await Post(cDir, ruta, new { gestor = otro.Valor, motivo = "aafwqf" });
        Assert.True(ea == HttpStatusCode.UnprocessableEntity && sinSentido.GetProperty("campos").TryGetProperty("motivo", out _), sinSentido.ToString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(cDir, ruta, new { gestor = otro.Valor, motivo = "aafwqfaafwqf" })).Estado); // una sola palabra
        var (_, opciones) = await Leer(await cDir.GetAsync(U($"/api/v1/casos/gestores?folio={folio}")));
        Assert.DoesNotContain(opciones.EnumerateArray(), g => g.GetProperty("id").GetInt64() == ges.Valor); // ya lo lleva
        Assert.Contains(opciones.EnumerateArray(), g => g.GetProperty("id").GetInt64() == otro.Valor);

        var (e, caso) = await Post(cDir, ruta, cuerpo);
        Assert.Equal(HttpStatusCode.OK, e);
        Assert.Equal("Prueba Integración", caso.GetProperty("asignado").GetString());
        Assert.Equal(otro.Valor, await Escenario.Escalar<long>("SELECT asignado_a FROM tramites.tramite WHERE tramite_id = @id", new { id }));
        Assert.Equal("reasignar: Se va de vacaciones", await Escenario.Escalar<string>(
            "SELECT tipo || ': ' || motivo FROM tramites.caso_movimiento WHERE tramite_id = @id AND de = @ges AND a = @otro",
            new { id, ges = ges.Valor, otro = otro.Valor }));

        // #683: los dos Gestores se enteran, por correo y en su inicio.
        var movimiento = await Escenario.Escalar<long>("SELECT movimiento_id FROM tramites.caso_movimiento WHERE tramite_id = @id AND tipo = 'reasignar'", new { id });
        Assert.Equal(1L, await Escenario.Escalar<long>(
            "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'avisar_caso' AND (payload->>'movimiento_id')::bigint = @movimiento", new { movimiento }));
        await new ManejadorAvisarCaso(api.Services.GetRequiredService<PgSistema>(), api.Services.GetRequiredService<Configuracion>())
            .Ejecutar(new AvisarCaso(movimiento), CancellationToken.None);
        foreach (var (quien, asunto) in new[] { (otro, "Te asignaron un caso"), (ges, "Un caso pasó a otro Gestor") })
        {
            Assert.Equal($"{asunto} · {folio}", await Escenario.Escalar<string>(
                "SELECT q.payload->>'asunto' FROM auditoria.cola_trabajo q JOIN seguridad.usuario u ON u.correo::text = q.payload->>'para' WHERE u.usuario_id = @u AND q.tipo = 'enviar_correo'",
                new { u = quien.Valor }));
        }
        var (_, avisos) = await Leer(await cGes.GetAsync(U("/api/v1/casos/avisos")));
        // #916: también salen los trámites nuevos libres de la base de pruebas; aquí interesa el de este caso.
        var aviso = Assert.Single(avisos.EnumerateArray(), x => x.GetProperty("folio").GetString() == folio);
        Assert.Equal((folio, false, "Se va de vacaciones"), (aviso.GetProperty("folio").GetString(), aviso.GetProperty("recibido").GetBoolean(), aviso.GetProperty("motivo").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await cCiu.GetAsync(U("/api/v1/casos/avisos"))).StatusCode);

        // #1051: al abrir el trámite el aviso queda leído (deja de contar en la campana); solo para quien lo abrió.
        Assert.False(aviso.GetProperty("leido").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await cGes.PostAsync(U($"/api/v1/tramites/{folio}/avisos/leido"), null)).StatusCode);
        (_, avisos) = await Leer(await cGes.GetAsync(U("/api/v1/casos/avisos")));
        Assert.True(Assert.Single(avisos.EnumerateArray(), x => x.GetProperty("folio").GetString() == folio).GetProperty("leido").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await cGes.PostAsync(U("/api/v1/tramites/CAT-1999-000001/avisos/leido"), null)).StatusCode);
        // #1117: y se regresa a «no leído» para atenderlo después.
        Assert.Equal(HttpStatusCode.NoContent, (await cGes.DeleteAsync(U($"/api/v1/tramites/{folio}/avisos/leido"))).StatusCode);
        (_, avisos) = await Leer(await cGes.GetAsync(U("/api/v1/casos/avisos")));
        Assert.False(Assert.Single(avisos.EnumerateArray(), x => x.GetProperty("folio").GetString() == folio).GetProperty("leido").GetBoolean());

        var (eg, gestores) = await Leer(await cDir.GetAsync(U("/api/v1/casos/gestores")));
        Assert.Equal(HttpStatusCode.OK, eg);
        Assert.Contains(gestores.EnumerateArray(), g => g.GetProperty("id").GetInt64() == otro.Valor && g.GetProperty("abiertos").GetInt32() >= 1);
        Assert.DoesNotContain(gestores.EnumerateArray(), g => g.GetProperty("id").GetInt64() == ciu.Valor);
    }

    /// <summary>
    /// #624: los casos van solo a quien puede atenderlos. Un Gestor que nunca ha entrado (recién dado de alta, con su
    /// invitación pendiente) y uno con un rol de base GES sin <c>documento:revisar:todos</c> no salen en la lista, no se
    /// les puede reasignar (422) ni les llega nada del reparto.
    /// </summary>
    [Fact]
    public async Task SoloRecibeCasosQuienYaEntroYPuedeRevisar()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cDir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var nuevo = await Escenario.Usuario(Rol.Gestor);
        await Escenario.Sql("UPDATE seguridad.usuario SET estado = 'verificada' WHERE usuario_id = @id", new { id = nuevo.Valor });
        var clave = "Q" + string.Concat(Enumerable.Range(0, 2).Select(_ => (char)('A' + Random.Shared.Next(26)))); // ^[A-Z]{3}$
        var sinPermiso = await Escenario.Usuario(Rol.Gestor);
        await Escenario.Sql(
            """
            INSERT INTO seguridad.rol (clave, nombre, base) VALUES (@clave, 'Gestor sin revisar ' || @clave, 'GES') ON CONFLICT (clave) DO NOTHING;
            DELETE FROM seguridad.rol_permiso WHERE rol_id = (SELECT rol_id FROM seguridad.rol WHERE clave = @clave);
            INSERT INTO seguridad.rol_permiso (rol_id, permiso) SELECT rol_id, 'tramite:ver:todos' FROM seguridad.rol WHERE clave = @clave;
            UPDATE seguridad.usuario SET rol_id = (SELECT rol_id FROM seguridad.rol WHERE clave = @clave) WHERE usuario_id = @id;
            """,
            new { clave, id = sinPermiso.Valor });
        await Activos(sinPermiso);
        var (folio, id) = await Cedula(cCiu, ciu);
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'en_revision' WHERE tramite_id = @id", new { id });

        var (_, gestores) = await Leer(await cDir.GetAsync(U($"/api/v1/casos/gestores?folio={folio}")));
        Assert.DoesNotContain(gestores.EnumerateArray(), g => g.GetProperty("id").GetInt64() == nuevo.Valor);
        Assert.DoesNotContain(gestores.EnumerateArray(), g => g.GetProperty("id").GetInt64() == sinPermiso.Valor);
        var ruta = $"/api/v1/tramites/{folio}/caso/reasignar";
        foreach (var g in new[] { nuevo, sinPermiso })
        {
            var (e, p) = await Post(cDir, ruta, new { gestor = g.Valor, motivo = "Que lo revise alguien más" });
            Assert.True(e == HttpStatusCode.UnprocessableEntity && p.GetProperty("campos").TryGetProperty("gestor", out _), p.ToString());
        }

        // El reparto, solo entre estos dos: no le da el caso a ninguno.
        await using var c = new NpgsqlConnection(Dueno);
        await c.OpenAsync();
        await using var tx = await c.BeginTransactionAsync();
        await c.ExecuteAsync(
            """
            UPDATE seguridad.usuario u SET estado = 'baja' FROM seguridad.rol r
             WHERE r.rol_id = u.rol_id AND r.base = 'GES' AND u.estado = 'verificada' AND u.usuario_id NOT IN (@nuevo, @sinPermiso);
            UPDATE tramites.tramite_evento SET creado_en = now() - interval '8 days' WHERE tramite_id = @id;
            SELECT set_config('app.rol', '', true);
            """,
            new { nuevo = nuevo.Valor, sinPermiso = sinPermiso.Valor, id },
            tx);
        await c.ExecuteScalarAsync<int>("SELECT tramites.repartir_casos()", transaction: tx);
        Assert.Null(await c.ExecuteScalarAsync<long?>("SELECT asignado_a FROM tramites.tramite WHERE tramite_id = @id", new { id }, tx));
        await tx.RollbackAsync();
    }

    /// <summary>
    /// MIG-13/MIG-14 (#451, #452, ADR-0011): el Administrador ve la bandeja y los casos, asigna uno libre y lo reasigna,
    /// siempre con motivo; cada paso queda en el historial y en la bitácora. No firma ni autoriza.
    /// </summary>
    [Fact]
    public async Task ElAdministradorVeAsignaYReasignaConMotivoPeroNoFirmaNiAutoriza()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cAdm, adm) = await Escenario.ClienteCon(api, Rol.Administrador);
        var g1 = await Escenario.Usuario(Rol.Gestor);
        var g2 = await Escenario.Usuario(Rol.Gestor);
        await Activos(g1, g2);
        var (folio, id) = await Cedula(cCiu, ciu);
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'en_revision' WHERE tramite_id = @id", new { id });

        var (eb, bandeja) = await Leer(await cAdm.GetAsync(U("/api/v1/tramites?caso=libres&por_pagina=100")));
        Assert.Equal(HttpStatusCode.OK, eb);
        Assert.Contains(bandeja.GetProperty("elementos").EnumerateArray(), t => t.GetProperty("folio").GetString() == folio);
        Assert.Equal(HttpStatusCode.OK, (await cAdm.GetAsync(U($"/api/v1/tramites/{folio}/caso"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cAdm.GetAsync(U($"/api/v1/tramites/{folio}"))).StatusCode);
        var (eg, gestores) = await Leer(await cAdm.GetAsync(U($"/api/v1/casos/gestores?folio={folio}")));
        Assert.Equal(HttpStatusCode.OK, eg);
        Assert.Contains(gestores.EnumerateArray(), g => g.GetProperty("id").GetInt64() == g1.Valor);

        var ruta = $"/api/v1/tramites/{folio}/caso/reasignar";
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(cAdm, ruta, new { gestor = g1.Valor, motivo = "ya" })).Estado);
        var asignar = $"Nadie lo tomó en la mañana {Guid.CreateVersion7():N}";
        Assert.Equal(HttpStatusCode.OK, (await Post(cAdm, ruta, new { gestor = g1.Valor, motivo = asignar })).Estado);
        var reasignar = $"Gestor con menos carga hoy {Guid.CreateVersion7():N}";
        var (er, caso) = await Post(cAdm, ruta, new { gestor = g2.Valor, motivo = reasignar });
        Assert.Equal(HttpStatusCode.OK, er);
        Assert.Equal(g2.Valor, await Escenario.Escalar<long>("SELECT asignado_a FROM tramites.tramite WHERE tramite_id = @id", new { id }));
        Assert.Equal(
            $"reasignar|-|{g1.Valor}|{adm.Valor}|{asignar} reasignar|{g1.Valor}|{g2.Valor}|{adm.Valor}|{reasignar}",
            await Escenario.Escalar<string>(
                """
                SELECT string_agg(concat_ws('|', tipo, coalesce(de::text, '-'), a, por, motivo), ' ' ORDER BY movimiento_id)
                  FROM tramites.caso_movimiento WHERE tramite_id = @id AND tipo = 'reasignar'
                """,
                new { id }));
        // Quién, qué, cuándo y motivo, en la bitácora encadenada.
        Assert.Equal(2, await Escenario.Escalar<int>(
            """
            SELECT count(*)::int FROM auditoria.bitacora
             WHERE entidad = 'tramites.caso_movimiento' AND usuario_id = @adm AND fecha_hora IS NOT NULL
               AND valor_nuevo->>'motivo' IN (@asignar, @reasignar)
            """,
            new { adm = adm.Valor, asignar, reasignar }));

        // Sigue sin firmar, autorizar ni trabajar el caso.
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cAdm, $"/api/v1/tramites/{folio}/firmar", new { })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cAdm, "/api/v1/ordenes-trabajo/1/autorizar", new { })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cAdm, $"/api/v1/tramites/{folio}/caso/tomar")).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cAdm, $"/api/v1/tramites/{folio}/rechazar", new { motivo = "El Administrador no rechaza trámites" })).Estado);
        // MIG-17: ve lo mismo que el personal: quién lo lleva (en el caso y en la bandeja) y el historial.
        Assert.Equal(JsonValueKind.String, caso.GetProperty("asignado").ValueKind);
        var (_, visto) = await Leer(await cAdm.GetAsync(U($"/api/v1/tramites/{folio}/caso")));
        Assert.Contains(visto.GetProperty("movimientos").EnumerateArray(), m => m.GetProperty("motivo").GetString() == reasignar);
        var (_, abiertos) = await Leer(await cAdm.GetAsync(U($"/api/v1/tramites?gestor={g2.Valor}&por_pagina=100")));
        Assert.Contains(abiertos.GetProperty("elementos").EnumerateArray(),
            t => t.GetProperty("folio").GetString() == folio && t.GetProperty("asignado").ValueKind == JsonValueKind.String);
    }

    /// <summary>
    /// RF-CAS-01 y RF-CAS-06: dos Gestores, cada uno con su caso. Ninguno toma, trabaja, rechaza ni suelta el del otro;
    /// cuando el Administrador reasigna, el caso cambia de manos y el Gestor anterior ya no lo toca.
    /// </summary>
    [Fact]
    public async Task CadaGestorTieneSusCasosYNadieTocaLosDelOtro()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cAdm, _) = await Escenario.ClienteCon(api, Rol.Administrador);
        var (cG1, g1) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (cG2, g2) = await Escenario.ClienteCon(api, Rol.Gestor);
        await Activos(g1, g2);
        var (deG1, id1) = await Cedula(cCiu, ciu);
        var (deG2, id2) = await Cedula(cCiu, ciu);
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'en_revision' WHERE tramite_id = ANY(@ids)", new { ids = new[] { id1, id2 } });
        Assert.Equal(HttpStatusCode.OK, (await Post(cG1, $"/api/v1/tramites/{deG1}/caso/tomar")).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Post(cG2, $"/api/v1/tramites/{deG2}/caso/tomar")).Estado);
        var (_, propia) = await Leer(await cG1.GetAsync(U($"/api/v1/tramites/{deG1}/captura")));
        Assert.True(propia.GetProperty("editable").GetBoolean(), propia.ToString()); // quien lo lleva sí captura

        // Lo que el intruso intente sobre el caso ajeno: 409 y el caso sigue con su dueño.
        async Task NoLoToca(HttpClient intruso, string folio, long id, UsuarioId dueno)
        {
            var visita = Escenario.HoraHabil(3);
            foreach (var (ruta, cuerpo) in new (string, object?)[]
            {
                ("caso/tomar", null),
                ("documentos-solicitados", new { clave = "ESCRITURA", motivo = "Falta la escritura firmada" }),
                ("visitas", new { fecha = visita, nota = "Revisar linderos" }),
                ("rechazar", new { motivo = "No corresponde al predio" }),
            })
            {
                var (e, p) = await Post(intruso, $"/api/v1/tramites/{folio}/{ruta}", cuerpo);
                Assert.True(e == HttpStatusCode.Conflict, $"{ruta}: {e} {p}");
                Assert.Contains("Este caso ahora lo lleva", p.GetProperty("detail").GetString(), StringComparison.Ordinal);
            }
            var (es, ps) = await Post(intruso, $"/api/v1/tramites/{folio}/caso/soltar", new { motivo = "Me lo quiero quedar yo" });
            Assert.True(es == HttpStatusCode.Conflict, ps.ToString());
            // MIG-20 (#534): la captura del caso ajeno se ve, pero no se edita.
            var (ec, pc) = await Leer(await intruso.GetAsync(U($"/api/v1/tramites/{folio}/captura")));
            Assert.True(ec == HttpStatusCode.OK && !pc.GetProperty("editable").GetBoolean(), pc.ToString());
            var (eg, pg) = await Leer(await intruso.PutAsync(U($"/api/v1/tramites/{folio}/captura"), JsonContent.Create(new { uso = "habitacional", estado_fisico = "construido", coeficientes = Array.Empty<long>(), construcciones = Array.Empty<object>() })));
            Assert.True(eg == HttpStatusCode.Conflict, pg.ToString());
            Assert.Equal(dueno.Valor, await Escenario.Escalar<long>("SELECT asignado_a FROM tramites.tramite WHERE tramite_id = @id", new { id }));
            Assert.Equal("en_revision", await Escenario.Escalar<string>("SELECT estado::text FROM tramites.tramite WHERE tramite_id = @id", new { id }));
        }
        await NoLoToca(cG2, deG1, id1, g1);
        await NoLoToca(cG1, deG2, id2, g2);

        // La bandeja dice de quién es cada uno.
        var (_, bandeja) = await Leer(await cG1.GetAsync(U($"/api/v1/tramites?gestor={g1.Valor}&por_pagina=100")));
        var folios = bandeja.GetProperty("elementos").EnumerateArray().Select(t => t.GetProperty("folio").GetString()).ToList();
        Assert.Contains(deG1, folios);
        Assert.DoesNotContain(deG2, folios);

        // El Administrador le pasa a g2 el caso de g1: ahora g2 lo trabaja y g1 ya no lo toca.
        var (er, pr) = await Post(cAdm, $"/api/v1/tramites/{deG1}/caso/reasignar", new { gestor = g2.Valor, motivo = "g1 tiene demasiada carga" });
        Assert.True(er == HttpStatusCode.OK, pr.ToString());
        await NoLoToca(cG1, deG1, id1, g2);
        Assert.Equal(HttpStatusCode.OK, (await Post(cG2, $"/api/v1/tramites/{deG1}/caso/soltar", new { motivo = "Lo regreso al reparto" })).Estado);
        Assert.Equal(g2.Valor, await Escenario.Escalar<long>("SELECT asignado_a FROM tramites.tramite WHERE tramite_id = @id", new { id = id1 })); // #926
    }

    [Fact]
    public async Task SiElGestorDejaDeEstarActivoSusCasosVuelvenAlReparto()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var ges = await Escenario.Usuario(Rol.Gestor);
        await Activos(ges);
        var (_, abierto) = await Cedula(cCiu, ciu);
        var (_, cerrado) = await Cedula(cCiu, ciu);
        await Escenario.Sql(
            """
            UPDATE tramites.tramite SET estado = 'en_revision', asignado_a = @ges, asignado_en = now() WHERE tramite_id = @abierto;
            UPDATE tramites.tramite SET estado = 'emitido', asignado_a = @ges, asignado_en = now() WHERE tramite_id = @cerrado;
            """,
            new { ges = ges.Valor, abierto, cerrado });

        // Lo que hace el ADM al bloquearlo (RF-ADM-01): no toca trámites; el disparador suelta los casos.
        await Escenario.Sql("UPDATE seguridad.usuario SET estado = 'bloqueada' WHERE usuario_id = @ges", new { ges = ges.Valor });
        Assert.Null(await Escenario.Escalar<long?>("SELECT asignado_a FROM tramites.tramite WHERE tramite_id = @abierto", new { abierto }));
        Assert.Equal(ges.Valor, await Escenario.Escalar<long>("SELECT asignado_a FROM tramites.tramite WHERE tramite_id = @cerrado", new { cerrado }));
        Assert.Equal("liberar", await Escenario.Escalar<string>(
            "SELECT tipo FROM tramites.caso_movimiento WHERE tramite_id = @abierto AND de = @ges", new { abierto, ges = ges.Valor }));
    }
}

/// <summary>Colección que xUnit corre sin otras clases al mismo tiempo (#522).</summary>
[CollectionDefinition(Nombre, DisableParallelization = true)]
public sealed class RepartoSinParalelo
{
    public const string Nombre = "Reparto de casos, sin paralelo";
}
