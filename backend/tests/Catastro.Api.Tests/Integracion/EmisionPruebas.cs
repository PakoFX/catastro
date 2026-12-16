using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Api.Dominio.Pagos;
using Catastro.Api.Dominio.Tramites;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Tests.Pagos;
using Catastro.Core;
using Catastro.Core.Pagos;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// Portada de crates/api/tests/emision.rs (RF-TRA-05..09, RF-43, RF-44): el Director firma, el worker emite la
/// cédula o la constancia firmada con QR, el verificador la reconoce y la nueva sustituye a la vigente.
/// Genera PDF con Typst (Docker o TYPST_BIN).
/// </summary>
[Trait("Category", "Integracion")]
public sealed class EmisionPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static Uri U(string r) => new(r, UriKind.Relative);

    private static async Task<(HttpStatusCode, JsonElement)> Leer(HttpResponseMessage r)
    {
        var t = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, t.Length > 0 && t[0] == '{' ? JsonElement.Parse(t) : default);
    }

    private static async Task<(HttpStatusCode, JsonElement)> Post(HttpClient h, string ruta, object? c = null) =>
        await Leer(await h.PostAsync(U(ruta), c is null ? null : JsonContent.Create(c)));

    private static async Task<(HttpStatusCode, JsonElement)> Get(HttpClient h, string ruta) => await Leer(await h.GetAsync(U(ruta)));

    private static async Task<(string Folio, long Id)> PorAutorizar(HttpClient ciudadano, string tipo, Guid predio)
    {
        var (e, t) = await Post(ciudadano, "/api/v1/tramites", new { tipo, predio });
        Assert.Equal(HttpStatusCode.Created, e);
        var folio = t.GetProperty("folio").GetString()!;
        await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
        var id = await c.ExecuteScalarAsync<long>(
            "UPDATE tramites.tramite SET estado = 'por_autorizar' WHERE folio = @folio RETURNING tramite_id", new { folio });
        if (tipo == "cedula")
        {
            await Escenario.Capturar(folio, await Escenario.Usuario(Rol.Gestor)); // BPMN G7: sin captura no se firma
        }
        return (folio, id);
    }

    [Fact]
    public async Task Rf_Tra_05_CedulaYConstanciaFirmadasPorElDirector()
    {
        var dueno = Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!);
        // Director con llave registrada; otro Director sin llave.
        var (cDir, dir) = await Escenario.ClienteCon(api, Rol.Director);
        await using var conexion = new NpgsqlConnection(dueno);
        var firmador = await Escenario.LlaveDe(dir);
        var (cSinLlave, _) = await Escenario.ClienteCon(api, Rol.Director);

        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cb, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));

        var emisor = Emisor();

        // --- Cédula ---
        var (folio, tramite) = await PorAutorizar(ca, "cedula", predio);
        var firmar = $"/api/v1/tramites/{folio}/firmar";
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ca, firmar)).Item1);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cSinLlave, firmar)).Item1);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cDir, firmar)).Item1); // predio sin clave
        await Escenario.AsignarClave(predioId);
        var (e, d) = await Post(cDir, firmar);
        Assert.Equal((HttpStatusCode.OK, "emitido"), (e, d.GetProperty("estado").GetString()));
        Assert.True(await conexion.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM auditoria.cola_trabajo WHERE tipo = 'emitir_documento' AND (payload->>'tramite_id')::bigint = @tramite)",
            new { tramite }), "la emisión va al outbox en la misma transacción");
        // #770: «ya puedes descargar» sale hasta que el documento existe, una sola vez.
        const string avisosEmitido =
            "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'avisar_tramite' AND (payload->>'tramite_id')::bigint = @tramite AND lower(payload->>'estado') = 'emitido'";
        Assert.Equal(0, await conexion.ExecuteScalarAsync<long>(avisosEmitido, new { tramite }));

        var rutaDoc = $"/api/v1/tramites/{folio}/documento-emitido";
        Assert.Equal(HttpStatusCode.NotFound, (await Get(ca, rutaDoc)).Item1); // aún no lo emite el worker
        var cedula = await emisor.Emitir(new TramiteId(tramite));
        Assert.StartsWith("CED-", cedula.Folio, StringComparison.Ordinal);
        Assert.Equal(cedula, await emisor.Emitir(new TramiteId(tramite))); // idempotente
        Assert.Equal(1, await conexion.ExecuteScalarAsync<long>(avisosEmitido, new { tramite }));

        var (e2, doc) = await Get(ca, rutaDoc);
        Assert.Equal((HttpStatusCode.OK, "vigente"), (e2, doc.GetProperty("estado").GetString()));
        var (hoyMas90, tipoValor) = await conexion.QuerySingleAsync<(DateTime, string)>(
            "SELECT (now() AT TIME ZONE 'America/Mexico_City')::date + 90, tipo_valor FROM tramites.cedula_catastral WHERE tramite_id = @tramite",
            new { tramite });
        Assert.Equal(hoyMas90.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), doc.GetProperty("vigente_hasta").GetString()); // RF-TRA-08
        Assert.Equal("provisional", tipoValor); // sin valor de suelo autorizado
        Assert.Equal(HttpStatusCode.NotFound, (await Get(cb, rutaDoc)).Item1); // ajeno
        var pdf = await ca.GetAsync(U($"{rutaDoc}/pdf"));
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..5]), StringComparison.Ordinal);

        // DIO-14 (#466): el Administrador solo lee trámites y también ve el documento; una cuenta ajena, no.
        var (cAdm, _) = await Escenario.ClienteCon(api, Rol.Administrador);
        Assert.Equal(cedula.Folio, (await Get(cAdm, rutaDoc)).Item2.GetProperty("folio").GetString());
        Assert.Equal(HttpStatusCode.OK, (await cAdm.GetAsync(U($"{rutaDoc}/pdf"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.GetAsync(U($"{rutaDoc}/pdf"))).StatusCode);

        using var anonimo = api.CreateClient();
        var (_, v) = await Get(anonimo, $"/api/v1/verificar/{cedula.Uuid}");
        Assert.Equal(("vigente", "cedula"), (v.GetProperty("resultado").GetString(), v.GetProperty("tipo").GetString()));
        var claveFirmada = await conexion.ExecuteScalarAsync<string>(
            "SELECT carga_firmada ->> 'clave' FROM tramites.documento_emitido WHERE uuid_publico = @uuid", new { uuid = cedula.Uuid });
        Assert.False(string.IsNullOrWhiteSpace(claveFirmada));
        Assert.Equal(claveFirmada, v.GetProperty("clave").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await Get(anonimo, $"/api/v1/verificar/{Guid.CreateVersion7()}")).Item1);

        // RF-MAP-06: la ficha del predio trae su cédula vigente, también en el visor del personal.
        var (_, ficha) = await Get(cDir, $"/api/v1/predios/{predio}");
        Assert.Equal(cedula.Folio, ficha.GetProperty("cedula_folio").GetString());
        Assert.Equal(hoyMas90.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), ficha.GetProperty("cedula_vence").GetString());

        // --- Constancia: con adeudo no procede; al corriente sí ---
        var (folioNad, tramiteNad) = await PorAutorizar(ca, "no_adeudo", predio);
        await Escenario.Sql(
            "INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado) VALUES (@predioId, extract(year FROM now())::smallint, 1, 300, 0)",
            new { predioId });
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cDir, $"/api/v1/tramites/{folioNad}/firmar")).Item1);
        await Escenario.Sql("UPDATE padron.historial_predial SET pagado = 300, fecha_pago = catalogo.hoy() WHERE predio_id = @predioId", new { predioId });
        Assert.Equal(HttpStatusCode.OK, (await Post(cDir, $"/api/v1/tramites/{folioNad}/firmar")).Item1);
        var constancia = await emisor.Emitir(new TramiteId(tramiteNad));
        Assert.StartsWith("NAD-", constancia.Folio, StringComparison.Ordinal);
        var periodos = await conexion.ExecuteScalarAsync<string>(
            "SELECT periodos_verificados::text FROM tramites.constancia_no_adeudo WHERE tramite_id = @tramiteNad", new { tramiteNad });
        Assert.Equal("$0.00", JsonElement.Parse(periodos!)[0].GetProperty("saldo").GetString());

        // --- RF-44: otra cédula del mismo predio sustituye a la anterior ---
        var (_, tramite2) = await PorAutorizar(ca, "cedula", predio);
        await Escenario.Sql("UPDATE tramites.tramite SET autorizado_por = @dir, estado = 'emitido' WHERE tramite_id = @tramite2", new { dir = dir.Valor, tramite2 });
        await emisor.Emitir(new TramiteId(tramite2));
        Assert.Equal("sustituido", (await Get(anonimo, $"/api/v1/verificar/{cedula.Uuid}")).Item2.GetProperty("resultado").GetString());

        // La firma guardada la verifica cualquiera con la clave pública: carga canónica idéntica a la de Rust.
        var guardada = await conexion.ExecuteScalarAsync<string>(
            "SELECT carga_firmada::text FROM tramites.documento_emitido WHERE uuid_publico = @u", new { u = constancia.Uuid });
        var firma = await conexion.ExecuteScalarAsync<byte[]>(
            "SELECT firma FROM tramites.documento_emitido WHERE uuid_publico = @u", new { u = constancia.Uuid });
        Assert.True(Ed25519.Verificar(firmador.ClavePublica, Catastro.Core.Tramites.CargaFirmada.DesdeJson(guardada!).Canonica(), firma!));
    }

    /// <summary>
    /// #235 (RF-TRA-10): la API y el worker eligen la llave con la misma regla. Dos Directores con llave vigente
    /// firman y cada documento sale firmado con la llave de quien autorizó; quien no tiene su llave en el servidor
    /// no puede firmar, y una emisión que falló porque faltaba la llave termina bien al reintentarla.
    /// </summary>
    [Fact]
    public async Task Rf_Tra_10_CadaDirectorEmiteConSuLlaveYElReintentoTermina()
    {
        var (cDir1, dir1) = await Escenario.ClienteCon(api, Rol.Director);
        var (cDir2, dir2) = await Escenario.ClienteCon(api, Rol.Director);
        var llave1 = await Escenario.LlaveDe(dir1);
        var llave2 = await Escenario.LlaveDe(dir2);
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(predioId);
        var emisor = Emisor();

        // Los dos emiten, cada uno con su llave.
        foreach (var (cliente, director, llave) in new[] { (cDir1, dir1, llave1), (cDir2, dir2, llave2) })
        {
            var (folio, tramite) = await PorAutorizar(ca, "cedula", predio);
            Assert.Equal(HttpStatusCode.OK, (await Post(cliente, $"/api/v1/tramites/{folio}/firmar")).Item1);
            var doc = await emisor.Emitir(new TramiteId(tramite));
            await FirmadoCon(doc.Uuid, director, llave);
        }

        // La llave del tercer Director está registrada, pero su privada no está en el servidor: no firma.
        var (cDir3, dir3) = await Escenario.ClienteCon(api, Rol.Director);
        var llave3 = await Escenario.LlaveDe(dir3);
        var ruta3 = Llavero.Ruta(ApiDePrueba.CarpetaLlaves, llave3.Kid);
        var fuera = $"{ruta3}.fuera";
        File.Move(ruta3, fuera);
        var (folio3, tramite3) = await PorAutorizar(ca, "cedula", predio);
        var firmar3 = $"/api/v1/tramites/{folio3}/firmar";
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cDir3, firmar3)).Item1);
        Assert.Equal("por_autorizar", await Escenario.Escalar<string>(
            "SELECT estado::text FROM tramites.tramite WHERE tramite_id = @tramite3", new { tramite3 }));

        // Con su llave firma; si la llave falta cuando corre el worker, la emisión falla y el reintento termina.
        File.Move(fuera, ruta3);
        Assert.Equal(HttpStatusCode.OK, (await Post(cDir3, firmar3)).Item1);
        File.Move(ruta3, fuera);
        await Assert.ThrowsAsync<ErrorInfra>(() => emisor.Emitir(new TramiteId(tramite3)));
        File.Move(fuera, ruta3);
        var reintento = await emisor.Emitir(new TramiteId(tramite3));
        Assert.StartsWith("CED-", reintento.Folio, StringComparison.Ordinal);
        await FirmadoCon(reintento.Uuid, dir3, llave3);
    }

    /// <summary>#703 (RF-43): el Administrador le genera su llave a un Director nuevo, que entonces ya puede firmar.</summary>
    [Fact]
    public async Task Rf_43_ElAdministradorGeneraLaLlaveDelDirector()
    {
        var (adm, _) = await Escenario.ClienteCon(api, Rol.Administrador);
        var (cDir, dir) = await Escenario.ClienteCon(api, Rol.Director);
        var (ges, gestor) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(predioId);
        var (folio, tramite) = await PorAutorizar(ca, "cedula", predio);
        async Task<JsonElement> Llave(HttpClient h, string ruta) => (await Get(h, ruta)).Item2.GetProperty("tiene_llave_firma");
        var generar = $"/api/v1/usuarios/{dir.Valor}/llave-firma";

        Assert.Equal(JsonValueKind.False, (await Llave(cDir, "/api/v1/sesiones/actual")).ValueKind);
        Assert.Equal(JsonValueKind.False, (await Llave(adm, $"/api/v1/usuarios/{dir.Valor}")).ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cDir, $"/api/v1/tramites/{folio}/firmar")).Item1);

        // Solo el Administrador, y solo para un Director.
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cDir, generar)).Item1);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ges, generar)).Item1);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(adm, $"/api/v1/usuarios/{gestor.Valor}/llave-firma")).Item1);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(adm, "/api/v1/usuarios/999999999/llave-firma")).Item1);
        Assert.Equal(JsonValueKind.Null, (await Llave(ges, "/api/v1/sesiones/actual")).ValueKind);

        // Dos clics a la vez generan una sola llave.
        var clics = await Task.WhenAll(Post(adm, generar), Post(adm, generar));
        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], clics.Select(c => c.Item1).Order());
        Assert.Equal(1, await Escenario.Escalar<int>("SELECT count(*)::int FROM seguridad.llave_firma WHERE titular_id = @u", new { u = dir.Valor }));
        Assert.Equal(1, await Escenario.Escalar<int>("SELECT count(*)::int FROM auditoria.bitacora WHERE accion = 'GENERAR_LLAVE_FIRMA' AND entidad_id = @u", new { u = $"{dir.Valor}" }));
        Assert.Equal(JsonValueKind.True, (await Llave(cDir, "/api/v1/sesiones/actual")).ValueKind);
        Assert.Equal(JsonValueKind.True, (await Llave(adm, $"/api/v1/usuarios/{dir.Valor}")).ValueKind);

        Assert.Equal(HttpStatusCode.OK, (await Post(cDir, $"/api/v1/tramites/{folio}/firmar")).Item1);
        var doc = await Emisor().Emitir(new TramiteId(tramite));
        var kid = await Escenario.Escalar<string>("SELECT kid FROM seguridad.llave_firma WHERE titular_id = @u", new { u = dir.Valor });
        await FirmadoCon(doc.Uuid, dir, LlaveLocal.DesdeArchivo(Llavero.Ruta(ApiDePrueba.CarpetaLlaves, kid!), kid!));
    }

    /// <summary>#703: si el servidor no puede escribir en su carpeta de llaves, lo dice (409) y no deja nada a medias.</summary>
    [Fact]
    public async Task Rf_43_SinCarpetaDeLlavesNoSeGenera()
    {
        await Assert.ThrowsAsync<Conflicto>(() => new Llavero(null, null).Nueva());
        var archivo = Path.GetTempFileName(); // no es una carpeta: no se puede escribir dentro
        await Assert.ThrowsAsync<Conflicto>(() => new Llavero(null, archivo).Nueva());
        File.Delete(archivo);
    }

    /// <summary>
    /// #430 (RF-TRA-06): escritura de 123 m² y plano de 91 m². Valúa e imprime el plano; sin plano, o en un departamento
    /// (comparte el polígono del terreno), la escritura.
    /// </summary>
    [Theory]
    [InlineData("00", true, 91)]
    [InlineData("01", true, 123)]
    [InlineData("00", false, 123)]
    public async Task Rf_Tra_06_LaCedulaValuaConLaSuperficieDelPlano(string nivel, bool conPlano, int esperada)
    {
        var (cDir, dir) = await Escenario.ClienteCon(api, Rol.Director);
        await Escenario.LlaveDe(dir);
        var (cGes, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        // El nivel va en la clave: si se cambia aparte, el dígito verificador queda mal y la búsqueda del personal da 422 (#335).
        await Escenario.AsignarClave(predioId, nivel);
        // El polígono de prueba mide 8 × 8 m; las superficies se fijan aparte porque el trigger solo calcula al cambiar la geometría.
        await Escenario.Sql(
            """
            WITH co AS (INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
                        VALUES ('Avalúo ' || @predioId, 'Colonia', '96400', ST_Multi(ST_Transform(ST_MakeEnvelope(333000, 2003000, 333100, 2003100, 32615), 4326)))
                        RETURNING colonia_id),
                 ca AS (INSERT INTO cartografia.calle (codigo_calle, tipo_vialidad, nombre)
                        VALUES ('AVA-' || @predioId, 'Calle', 'Avalúo ' || @predioId) RETURNING calle_id),
                 t AS (INSERT INTO cartografia.tramo_calle (calle_id, colonia_id, geom)
                       SELECT calle_id, colonia_id, ST_Transform(ST_SetSRID(ST_MakeLine(ST_MakePoint(333000, 2003000), ST_MakePoint(333100, 2003000)), 32615), 4326) FROM ca, co
                       RETURNING tramo_id),
                 v AS (INSERT INTO cartografia.valor_suelo (tramo_id, valor_m2, vigencia, autorizado)
                       SELECT tramo_id, 1000, daterange('2020-01-01', NULL), true FROM t)
            UPDATE cartografia.predio SET tramo_frente_id = (SELECT tramo_id FROM t), superficie_m2 = 123,
                   superficie_calc_m2 = CASE WHEN @conPlano THEN 91 END
             WHERE predio_id = @predioId
            """,
            new { predioId, conPlano });

        var (folio, tramite) = await PorAutorizar(ca, "cedula", predio);
        // El Gestor ve el mismo avalúo en la captura que el que sale en la cédula.
        var (ec, captura) = await Get(cGes, $"/api/v1/tramites/{folio}/captura");
        Assert.Equal(HttpStatusCode.OK, ec);
        Assert.Equal($"{esperada}000.00", captura.GetProperty("avaluo").GetProperty("terreno").GetString());

        Assert.Equal(HttpStatusCode.OK, (await Post(cDir, $"/api/v1/tramites/{folio}/firmar")).Item1);
        await Emisor().Emitir(new TramiteId(tramite));
        // `datos_formato` es lo que imprime el PDF.
        Assert.Equal($"{esperada}.00 m² | {esperada}000.00", await Escenario.Escalar<string>(
            "SELECT (datos_formato->>'superficie') || ' | ' || valor_terreno FROM tramites.cedula_catastral WHERE tramite_id = @tramite",
            new { tramite }));
    }

    /// <summary>
    /// #1068: constancia con clave catastral, ya «por pagar» y con un cargo SPEI abierto; <paramref name="antesDeConfirmar"/>
    /// corre entre el cobro y la confirmación de Openpay. Devuelve el trámite ya conciliado.
    /// </summary>
    private async Task<(string Folio, long Id, long PredioId)> ConstanciaPagada(Func<long, Task>? antesDeConfirmar = null)
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        using var ciudadano = ca;
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(predioId);
        var (e, t) = await Post(ciudadano, "/api/v1/tramites", new { tipo = "no_adeudo", predio });
        Assert.Equal(HttpStatusCode.Created, e);
        var folio = t.GetProperty("folio").GetString()!;
        await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
        var id = await c.ExecuteScalarAsync<long>(
            "UPDATE tramites.tramite SET estado = 'por_pagar' WHERE folio = @folio RETURNING tramite_id", new { folio });
        using var pedir = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/tramites/{folio}/pagos"))
        {
            Content = JsonContent.Create(new { metodo = "bank_account" }),
        };
        pedir.Headers.Add("Idempotency-Key", Guid.CreateVersion7().ToString());
        var (ePago, spei) = await Leer(await ciudadano.SendAsync(pedir));
        Assert.True(ePago is HttpStatusCode.OK or HttpStatusCode.Created, $"pago: {ePago}");
        var openpay = spei.GetProperty("openpay_id").GetString()!;
        if (antesDeConfirmar is not null)
        {
            await antesDeConfirmar(predioId);
        }
        ((PasarelaFalsa)api.Services.GetRequiredService<IPasarelaPago>()).FijarEstado(openpay, EstadoCargo.Completed);
        await api.Services.GetRequiredService<ServicioPagos>().ConciliarCargo(Contexto.Sistema(), openpay, CancellationToken.None);
        return (folio, id, predioId);
    }

    [Fact]
    public async Task Issue_1068_LaConstanciaPagadaSinAdeudoSeEmiteSolaConLaLlaveDelSistema()
    {
        var (folio, tramite, _) = await ConstanciaPagada();
        await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
        var (estado, autorizo) = await c.QuerySingleAsync<(string, long?)>(
            "SELECT estado::text, autorizado_por FROM tramites.tramite WHERE tramite_id = @tramite", new { tramite });
        Assert.Equal(("emitido", (long?)null), (estado, autorizo)); // nadie la autoriza
        Assert.True(await c.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM auditoria.cola_trabajo WHERE tipo = 'emitir_documento' AND (payload->>'tramite_id')::bigint = @tramite)",
            new { tramite }), "la emisión va al outbox en la transacción del pago");
        // Los correos en orden: primero «Recibimos tu pago» (lo encola el recibo) y luego «Tu documento está listo».
        // La emisión va detrás del recibo en la cola y espera unos segundos.
        Assert.True(await c.ExecuteScalarAsync<bool>(
            """
            SELECT d.trabajo_id > r.trabajo_id AND d.ejecutar_en > r.ejecutar_en
              FROM auditoria.cola_trabajo d, auditoria.cola_trabajo r
             WHERE d.tipo = 'emitir_documento' AND (d.payload->>'tramite_id')::bigint = @tramite
               AND r.tipo = 'emitir_recibo' AND r.trabajo_id = (
                   SELECT max(trabajo_id) FROM auditoria.cola_trabajo WHERE tipo = 'emitir_recibo' AND trabajo_id < d.trabajo_id)
            """,
            new { tramite }), "la constancia se emite después del recibo");

        // La llave del sistema, como la del recibo: a nombre de un Director (FIRMA_TITULAR).
        var (_, dir) = await Escenario.ClienteCon(api, Rol.Director);
        var correo = await c.ExecuteScalarAsync<string>("SELECT correo::text FROM seguridad.usuario WHERE usuario_id = @u", new { u = dir.Valor });
        var kid = $"sistema-{Guid.CreateVersion7():N}";
        var ruta = Path.Combine(Path.GetTempPath(), $"{kid}.key");
        await LlaveLocal.Registrar(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!), ruta, kid, correo!, TextWriter.Null);
        var sistema = LlaveLocal.DesdeArchivo(ruta, kid);
        File.Delete(ruta);
        var emisor = new EmisorDocumentos(
            api.Services.GetRequiredService<PgSistema>(), new Llavero(sistema, null), api.Services.GetRequiredService<IArchivos>(),
            new Typst(NullLogger<Typst>.Instance), api.Services.GetRequiredService<Configuracion>(), NullLogger<EmisorDocumentos>.Instance);
        var constancia = await emisor.Emitir(new TramiteId(tramite));
        Assert.StartsWith("NAD-", constancia.Folio, StringComparison.Ordinal);
        await FirmadoCon(constancia.Uuid, dir, sistema);
        Assert.Equal(constancia, await emisor.Emitir(new TramiteId(tramite))); // idempotente
        Assert.Equal(HttpStatusCode.Conflict, (await Post((await Escenario.ClienteCon(api, Rol.Director)).Item1, $"/api/v1/tramites/{folio}/firmar")).Item1);
    }

    [Fact]
    public async Task Issue_1068_ConAdeudoAlConfirmarseElPagoLaConstanciaEsperaAlDirector()
    {
        // El adeudo aparece entre el cobro y la confirmación (una carga de Tesorería, por ejemplo).
        var (_, tramite, _) = await ConstanciaPagada(predioId => Escenario.Sql(
            "INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado) VALUES (@predioId, extract(year FROM now())::smallint, 1, 300, 0)",
            new { predioId }));
        await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
        Assert.Equal("por_autorizar", await c.ExecuteScalarAsync<string>(
            "SELECT estado::text FROM tramites.tramite WHERE tramite_id = @tramite", new { tramite }));
        Assert.False(await c.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM auditoria.cola_trabajo WHERE tipo = 'emitir_documento' AND (payload->>'tramite_id')::bigint = @tramite)",
            new { tramite }));
    }

    private EmisorDocumentos Emisor() => new(
        api.Services.GetRequiredService<PgSistema>(), api.Services.GetRequiredService<Llavero>(), api.Services.GetRequiredService<IArchivos>(),
        new Typst(NullLogger<Typst>.Instance), api.Services.GetRequiredService<Configuracion>(), NullLogger<EmisorDocumentos>.Instance);

    /// <summary>El documento lo firmó ese Director, con esa llave, y la firma se verifica con su clave pública.</summary>
    private static async Task FirmadoCon(Guid uuid, UsuarioId director, LlaveLocal llave)
    {
        await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
        var (kid, firmadoPor, carga, firma) = await c.QuerySingleAsync<(string, long, string, byte[])>(
            """
            SELECT l.kid, d.firmado_por, d.carga_firmada::text, d.firma
              FROM tramites.documento_emitido d JOIN seguridad.llave_firma l USING (llave_id)
             WHERE d.uuid_publico = @uuid
            """,
            new { uuid });
        Assert.Equal((llave.Kid, director.Valor), (kid, firmadoPor));
        var cargaFirmada = Catastro.Core.Tramites.CargaFirmada.DesdeJson(carga);
        Assert.Equal(llave.Kid, cargaFirmada.Kid);
        Assert.True(Ed25519.Verificar(llave.ClavePublica, cargaFirmada.Canonica(), firma));
    }
}
