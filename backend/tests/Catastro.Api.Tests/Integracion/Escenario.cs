using System.Text.Json;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Valores;
using Dapper;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// Preparación de datos para las pruebas de integración, con el DUEÑO de las tablas (no pasa por RLS).
/// Sirve para probar cualquier módulo sin depender del login del módulo de cuentas:
/// <code>
/// var (http, usuario) = await Escenario.ClienteCon(api, Rol.Director);
/// var r = await http.GetAsync(new Uri("/api/v1/predios", UriKind.Relative));
/// </code>
/// </summary>
public static class Escenario
{
    private static string UrlDueno => Entorno.CadenaNpgsql(
        Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")
        ?? throw new InvalidOperationException("falta DATABASE_URL_MIGRACIONES (.env.test)"));

    /// <summary>Persona + usuario activo del rol dado. Correo y CURP únicos por llamada.</summary>
    public static async Task<UsuarioId> Usuario(Rol rol)
    {
        await using var c = new NpgsqlConnection(UrlDueno);
        await c.OpenAsync();
        var curp = CurpUnica();
        var persona = await c.ExecuteScalarAsync<long>(
            """
            INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, apellido_materno, curp, rfc)
            VALUES ('fisica', 'Prueba', 'Integración', NULL, @curp, NULL) RETURNING persona_id
            """,
            new { curp = curp.Valor });
        var id = await c.ExecuteScalarAsync<long>(
            """
            INSERT INTO seguridad.usuario (persona_id, rol_id, correo, celular, password_hash, correo_verificado_en)
            SELECT @persona, rol_id, @correo::citext, '+522291234567', 'x', now() FROM seguridad.rol WHERE clave = @rol
            RETURNING usuario_id
            """,
            new { persona, correo = $"prueba-{Guid.CreateVersion7():N}@correo.mx", rol = rol.Clave() });
        return new UsuarioId(id);
    }

    /// <summary>
    /// CURP válida (con su dígito verificador) y prácticamente única: letras y fecha aleatorias, como
    /// comun::curp_unica de Rust (~10¹³ combinaciones; la base de pruebas acumula miles de usuarios).
    /// </summary>
    public static Curp CurpUnica()
    {
        var r = Random.Shared;
        char L() => (char)('A' + r.Next(26));
        var fecha = $"{r.Next(100):00}{1 + r.Next(12):00}{1 + r.Next(28):00}";
        return Curp.Completar($"{L()}A{L()}{L()}{fecha}HVZ{L()}{L()}{L()}0");
    }

    /// <summary>
    /// RFC de persona moral (12 caracteres) único por llamada: 3 letras + 6 dígitos de fecha + 3 alfanuméricos.
    /// Usa el prefijo "ZZZ" (reservado a pruebas) para no colisionar con RFCs reales.
    /// </summary>
    /// <summary>#606: un celular que ninguna otra cuenta tiene (el registro rechaza los repetidos).</summary>
    public static string CelularUnico() => $"22{Random.Shared.Next(100_000_000):D8}";

    public static string RfcMoralUnico()
    {
        var r = Random.Shared;
        char L() => (char)('A' + r.Next(26));
        char N() => (char)('0' + r.Next(10));
        // 3 letras + 6 dígitos de fecha fija "010101" + 3 alfanuméricos
        var fecha = $"{r.Next(100):00}{1 + r.Next(12):00}{1 + r.Next(28):00}";
        return $"Z{L()}{L()}{fecha}{L()}{L()}{N()}";
    }

    /// <summary>
    /// Sesión vigente de 8 h. El personal la recibe con segundo factor confirmado (RF-CTA-08),
    /// así las pruebas de cada módulo no tienen que pasar por TOTP.
    /// </summary>
    public static async Task<Guid> Sesion(UsuarioId usuario, Rol rol)
    {
        await using var c = new NpgsqlConnection(UrlDueno);
        await c.OpenAsync();
        return await c.ExecuteScalarAsync<Guid>(
            """
            INSERT INTO seguridad.sesion (usuario_id, expira, mfa_en)
            VALUES (@u, now() + interval '8 hours', CASE WHEN @personal THEN now() END)
            RETURNING sesion_id
            """,
            new { u = usuario.Valor, personal = rol.EsPersonal() });
    }

    /// <summary>
    /// Predio urbano de 64 m² sin geometría (la ficha y RLS no la necesitan). Con <paramref name="duenoDe"/>,
    /// esa persona queda como propietaria al 100 %. Regresa (predio_id, uuid público).
    /// </summary>
    public static async Task<(long Id, Guid Uuid)> Predio(PersonaId? duenoDe)
    {
        await using var c = new NpgsqlConnection(UrlDueno);
        await c.OpenAsync();
        var (id, uuid) = await c.QuerySingleAsync<(long, Guid)>(
            "INSERT INTO cartografia.predio (tipo_predio, superficie_m2) VALUES ('urbano', 64) RETURNING predio_id, uuid_publico");
        if (duenoDe is { } persona)
        {
            await c.ExecuteAsync(
                """
                INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje)
                VALUES (@persona, @id, 'propietario', 100)
                """,
                new { persona = persona.Valor, id });
        }
        return (id, uuid);
    }

    /// <summary>
    /// Le da al predio una clave única y válida (localidad 0099, fuera de las que genera datagen) y lo activa
    /// (como comun::asignar_clave de Rust).
    /// </summary>
    public static Task AsignarClave(long predioId, string nivel = "00")
    {
        var manzana = (predioId / 1000 % 1000).ToString("000", System.Globalization.CultureInfo.InvariantCulture);
        var lote = (predioId % 1000).ToString("000", System.Globalization.CultureInfo.InvariantCulture);
        var clave = ClaveCatastral.Componer(new PartesClave("01", "040", "0099", "99", manzana, lote, nivel, "00"));
        return Sql(
            """
            -- Sin datagen no hay municipio y un trigger exige el predio dentro del límite: se crea uno que cubre
            -- la franja de prueba (solo si falta). ON CONFLICT y no NOT EXISTS: las clases corren en paralelo.
            INSERT INTO cartografia.municipio (municipio_id, nombre, geom)
            SELECT '040', 'Coatzacoalcos (pruebas)',
                   ST_Multi(ST_Transform(ST_MakeEnvelope(329000, 1999000, 334000, 2004000, 32615), 4326))
             ON CONFLICT (municipio_id) DO NOTHING;

            UPDATE cartografia.predio
               SET zona = '01', localidad = '0099', region = '99', manzana = @manzana, lote = @lote, nivel = @nivel,
                   digito_verificador = right(@clave, 1), estado = 'activo',
                   -- Activo exige geometría: 8×8 m en UTM 15N por Coatzacoalcos; la posición sale del id
                   -- (nunca se traslapan entre sí).
                   geom = coalesce(geom, ST_Multi(ST_Transform(ST_MakeEnvelope(
                       330000 + (@predioId % 200) * 10, 2000000 + ((@predioId / 200) % 200) * 10,
                       330008 + (@predioId % 200) * 10, 2000008 + ((@predioId / 200) % 200) * 10, 32615), 4326)))
             WHERE predio_id = @predioId
            """,
            new { predioId, manzana, lote, nivel, clave = clave.Valor });
    }

    /// <summary>
    /// BPMN G7: el Gestor guarda la captura de la cédula con lo que el predio ya tiene (destino, suelo, méritos y
    /// construcciones vigentes), así que firmarla no cambia el predio.
    /// </summary>
    public static Task Capturar(string folio, UsuarioId gestor) => Sql(
        """
        INSERT INTO tramites.captura_cedula (tramite_id, datos, capturada_por)
        SELECT t.tramite_id,
               jsonb_build_object(
                   'uso', p.uso, 'estado_fisico', p.estado_fisico, 'tipo_suelo', p.tipo_suelo,
                   'coeficientes', coalesce((SELECT jsonb_agg(pc.coeficiente_id) FROM cartografia.predio_coeficiente pc
                                               JOIN catalogo.coeficiente k USING (coeficiente_id)
                                              WHERE pc.predio_id = p.predio_id AND k.aplica_a = 'terreno'), '[]'),
                   'construcciones', coalesce((SELECT jsonb_agg(jsonb_build_object(
                                                   'id', c.construccion_id, 'tipologia_id', c.tipologia_id, 'estado', c.estado_conservacion,
                                                   'terminacion', c.terminacion_obra, 'anio', c.anio_construccion, 'area_m2', c.area_m2,
                                                   'niveles', c.niveles))
                                                 FROM cartografia.construccion c WHERE c.predio_id = p.predio_id AND c.vigente), '[]')),
               @gestor
          FROM tramites.tramite t JOIN tramites.tramite_predio tp USING (tramite_id) JOIN cartografia.predio p USING (predio_id)
         WHERE t.folio = @folio
         LIMIT 1
        """,
        new { folio, gestor = gestor.Valor });

    /// <summary>Persona del usuario (para hacerlo dueño de un predio).</summary>
    public static async Task<PersonaId> PersonaDe(UsuarioId usuario)
    {
        await using var c = new NpgsqlConnection(UrlDueno);
        return new PersonaId(await c.ExecuteScalarAsync<long>(
            "SELECT persona_id FROM seguridad.usuario WHERE usuario_id = @u", new { u = usuario.Valor }));
    }

    /// <summary>SQL de preparación con el dueño de las tablas (no pasa por RLS).</summary>
    public static async Task Sql(string sql, object? args = null)
    {
        await using var c = new NpgsqlConnection(UrlDueno);
        await c.ExecuteAsync(sql, args);
    }

    /// <summary>Un valor leído con el dueño de las tablas (no pasa por RLS).</summary>
    public static async Task<T> Escalar<T>(string sql, object? args = null)
    {
        await using var c = new NpgsqlConnection(UrlDueno);
        return (await c.ExecuteScalarAsync<T>(sql, args))!;
    }

    /// <summary>
    /// #235: llave de firma nueva y vigente a nombre del usuario, con su privada en la carpeta de llaves de la API
    /// de prueba (así puede firmar y el worker emitir con ella). Devuelve la llave para verificar firmas.
    /// </summary>
    public static async Task<Catastro.Api.Infra.LlaveLocal> LlaveDe(UsuarioId usuario)
    {
        var correo = await Escalar<string>("SELECT correo::text FROM seguridad.usuario WHERE usuario_id = @u", new { u = usuario.Valor });
        var kid = $"prueba-{Guid.CreateVersion7():N}";
        var ruta = Catastro.Api.Infra.Llavero.Ruta(ApiDePrueba.CarpetaLlaves, kid);
        await Catastro.Api.Infra.LlaveLocal.Registrar(UrlDueno, ruta, kid, correo, TextWriter.Null);
        return Catastro.Api.Infra.LlaveLocal.DesdeArchivo(ruta, kid);
    }

    /// <summary>Agrega un requisito opcional solo a ese trámite (#989: la cédula de una persona física no trae ninguno).</summary>
    public static Task AgregarOpcional(string folio, string clave) => Sql(
        """
        INSERT INTO tramites.requisito_del_tramite (tramite_id, tipo_documento_id, obligatorio)
        SELECT t.tramite_id, d.tipo_documento_id, false FROM tramites.tramite t, catalogo.tipo_documento d
         WHERE t.folio = @folio AND d.clave = @clave
        """,
        new { folio, clave });

    /// <summary>
    /// #986: un trámite creado antes del cambio conserva la INE entre sus requisitos; los nuevos ya no la piden.
    /// </summary>
    public static Task ConIne(string folio) => Sql(
        """
        INSERT INTO tramites.requisito_del_tramite (tramite_id, tipo_documento_id, tipo_persona, obligatorio)
        SELECT t.tramite_id, d.tipo_documento_id, 'fisica', true FROM tramites.tramite t, catalogo.tipo_documento d
         WHERE t.folio = @folio AND d.clave = 'INE'
        """,
        new { folio });

    /// <summary>
    /// DIO-11: el solicitante manda su expediente a revisión; devuelve el trámite ya «en revisión», o en
    /// <paramref name="queda"/> si no hay documentos que revisar (#986).
    /// </summary>
    public static async Task<JsonElement> EnviarARevision(HttpClient solicitante, string folio, string queda = "en_revision")
    {
        ArgumentNullException.ThrowIfNull(solicitante);
        var r = await solicitante.PostAsync(new Uri($"/api/v1/tramites/{folio}/enviar-revision", UriKind.Relative), null);
        var texto = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, texto);
        var t = JsonElement.Parse(texto);
        Assert.Equal(queda, t.GetProperty("estado").GetString());
        return t;
    }

    /// <summary>#1049: el Gestor termina la revisión y manda las observaciones juntas; el trámite queda en observaciones.</summary>
    public static async Task<JsonElement> EnviarObservaciones(HttpClient gestor, string folio)
    {
        ArgumentNullException.ThrowIfNull(gestor);
        var r = await gestor.PostAsync(new Uri($"/api/v1/tramites/{folio}/enviar-observaciones", UriKind.Relative), null);
        var texto = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, texto);
        var t = JsonElement.Parse(texto);
        Assert.Equal("observaciones", t.GetProperty("estado").GetString());
        return t;
    }

    /// <summary>Los días de descanso obligatorio que carga <c>0010_tramites.sql</c> en <c>catalogo.dia_inhabil</c>.</summary>
    private static readonly HashSet<DateOnly> Inhabiles = [.. new[]
    {
        "2026-01-01", "2026-02-02", "2026-03-16", "2026-04-02", "2026-04-03", "2026-05-01", "2026-09-16", "2026-11-02", "2026-11-16", "2026-12-25",
        "2027-01-01", "2027-02-01", "2027-03-15", "2027-03-25", "2027-03-26", "2027-05-01", "2027-09-16", "2027-11-02", "2027-11-15", "2027-12-25",
    }.Select(d => DateOnly.Parse(d, System.Globalization.CultureInfo.InvariantCulture))];

    /// <summary>Las 10:00 (hora de Coatzacoalcos) del primer día hábil (sin fines de semana ni descansos obligatorios) a partir de hoy más <paramref name="dias"/>.</summary>
    public static DateTimeOffset HoraHabil(int dias)
    {
        var hoy = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6));
        var f = new DateTimeOffset(hoy.Year, hoy.Month, hoy.Day, 10, 0, 0, hoy.Offset).AddDays(dias);
        while (f.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || (f.Month, f.Day) is (12, 25) or (1, 1) || Inhabiles.Contains(DateOnly.FromDateTime(f.DateTime)))
        {
            f = f.AddDays(1);
        }
        return f;
    }

    /// <summary>Cliente HTTP con la cookie de sesión de un usuario nuevo del rol dado.</summary>
    public static async Task<(HttpClient Http, UsuarioId Usuario)> ClienteCon(ApiDePrueba api, Rol rol)
    {
        ArgumentNullException.ThrowIfNull(api);
        var usuario = await Usuario(rol);
        var sesion = await Sesion(usuario, rol);
        var http = api.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { HandleCookies = false });
        http.DefaultRequestHeaders.Add("Cookie", $"{Catastro.Api.Sesiones.Sesion.Cookie}={sesion}");
        return (http, usuario);
    }
}
