using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Core;
using Microsoft.Extensions.DependencyInjection;

namespace Catastro.Api.Tests.Integracion;

/// <summary>RF-40: recibos del predial. RF-RET-01: luz y agua se retiraron.</summary>
[Trait("Category", "Integracion")]
public sealed class RecibosPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static Uri U(string ruta) => new(ruta, UriKind.Relative);

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Get(HttpClient http, string ruta)
    {
        var r = await http.GetAsync(U(ruta));
        var texto = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, texto.Length > 0 && texto[0] is '{' or '[' ? JsonElement.Parse(texto) : default);
    }

    [Fact]
    public async Task Rf_40_HistorialDelPredial()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cb, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (id, uuid) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(id);
        var ruta = $"/api/v1/predios/{uuid}/recibos";

        var (e, vacio) = await Get(ca, ruta);
        Assert.Equal(HttpStatusCode.OK, e);
        Assert.Equal(0, vacio.GetProperty("total").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await Get(cb, ruta)).Estado);

        await Escenario.Sql(
            """
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado, fecha_pago)
            VALUES (@id, 2025, 5, 100, 100, '2025-09-20'), (@id, 2025, 6, 120.50, 0, NULL)
            """,
            new { id });
        var (_, h) = await Get(ca, $"{ruta}?por_pagina=1");
        Assert.Equal(2, h.GetProperty("total").GetInt64());
        var ultimo = Assert.Single(h.GetProperty("elementos").EnumerateArray());
        Assert.Equal("120.50", ultimo.GetProperty("importe").GetString());
        Assert.Equal("vencido", ultimo.GetProperty("estado").GetString());
        Assert.Equal("2025-12-31", ultimo.GetProperty("periodo_fin").GetString()); // el último día, no el exclusivo
        var (_, h2) = await Get(ca, $"{ruta}?pagina=2&por_pagina=1");
        Assert.Equal("pagado", h2.GetProperty("elementos")[0].GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Get(ca, $"{ruta}?pagina=x")).Estado);
    }

    /// <summary>RF-40: si el dueño llegó por un trámite, el historial empieza en el bimestre en que adquirió (como el adeudo).</summary>
    [Fact]
    public async Task Rf_40_HistorialDesdeLaAdquisicion()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (id, uuid) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(id);
        await Escenario.Sql(
            """
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado)
            SELECT @id, 2025, p, 100, 0 FROM generate_series(1, 6) p
            """,
            new { id });
        var ruta = $"/api/v1/predios/{uuid}/recibos?por_pagina=100";
        Assert.Equal(6, (await Get(ca, ruta)).Cuerpo.GetProperty("total").GetInt64()); // de la carga del padrón: todo

        var r = await ca.PostAsync(U("/api/v1/tramites"), JsonContent.Create(new { tipo = "cedula", predio = uuid }));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var folio = JsonElement.Parse(await r.Content.ReadAsStringAsync()).GetProperty("folio").GetString();
        await Escenario.Sql(
            """
            UPDATE padron.propietario_predio
               SET tramite_id = (SELECT tramite_id FROM tramites.tramite WHERE folio = @folio), vigencia = daterange('2025-07-15', NULL)
             WHERE predio_id = @id
            """,
            new { id, folio });
        var (_, h) = await Get(ca, ruta);
        Assert.Equal(3, h.GetProperty("total").GetInt64()); // jul-ago (adquirió a medio bimestre), sep-oct y nov-dic
        Assert.Equal(
            ["2025-11-01", "2025-09-01", "2025-07-01"],
            h.GetProperty("elementos").EnumerateArray().Select(e => e.GetProperty("periodo_inicio").GetString()));
    }

    /// <summary>La regla de la base da lo mismo que <c>ReglasRecibos.Prescrito</c>: los mismos casos que Catastro.Core.Tests.</summary>
    [Theory]
    [InlineData(2022, 1, "2026-12-06", false)]
    [InlineData(2021, 6, "2026-12-06", true)]
    [InlineData(2026, 6, "2026-12-06", false)]
    [InlineData(2021, 6, "2026-10-31", false)]
    [InlineData(2021, 1, "2026-01-01", true)]
    [InlineData(2021, 2, "2026-01-01", false)]
    public async Task Rf_Pag_09_PrescripcionIgualQueEnCore(int ejercicio, int periodo, string hoy, bool prescrito) =>
        Assert.Equal(prescrito, await Escenario.Escalar<bool>(
            "SELECT padron.predial_prescrito(@ejercicio, @periodo, @hoy::date)", new { ejercicio, periodo, hoy }));

    /// <summary>RF-PAG-09: el refresco del adeudo se agenda al empezar el siguiente bimestre, 00:05 en Coatzacoalcos.</summary>
    [Theory]
    [InlineData("2026-12-06 10:00-06", "2027-01-01 00:05-06")]
    [InlineData("2026-11-01 00:01-06", "2027-01-01 00:05-06")]
    [InlineData("2026-10-31 23:59-06", "2026-11-01 00:05-06")]
    [InlineData("2026-11-01 05:59+00", "2026-11-01 00:05-06")] // todavía es 31 de octubre en Coatzacoalcos
    [InlineData("2026-01-01 00:05-06", "2026-03-01 00:05-06")]
    public async Task Rf_Pag_09_SiguienteBimestre(string ahora, string siguiente) =>
        Assert.True(await Escenario.Escalar<bool>(
            "SELECT padron.siguiente_bimestre(@ahora::timestamptz) = @siguiente::timestamptz", new { ahora, siguiente }));

    /// <summary>
    /// RF-PAG-09: cada refresco del adeudo (después de un pago o al empezar el bimestre) deja agendado uno solo para el
    /// siguiente bimestre, así lo que prescribe sale de la ficha aunque nadie pague.
    /// </summary>
    [Fact]
    public async Task Rf_Pag_09_ElRefrescoDelAdeudoSeAgendaSolo()
    {
        const string Agendados = """
            SELECT count(*) FROM auditoria.cola_trabajo
             WHERE tipo = 'refrescar_adeudos' AND terminado_en IS NULL AND ejecutar_en > now()
            """;
        var manejador = new Dominio.Predios.ManejadorRefrescarAdeudos(api.Services.GetRequiredService<Infra.Postgres.PgSistema>());
        await manejador.Ejecutar(new Core.Puertos.RefrescarAdeudos(), CancellationToken.None);
        await manejador.Ejecutar(new Core.Puertos.RefrescarAdeudos(), CancellationToken.None);
        Assert.Equal(1L, await Escenario.Escalar<long>(Agendados));
        Assert.True(await Escenario.Escalar<bool>(
            "SELECT bool_and(ejecutar_en = padron.siguiente_bimestre()) FROM auditoria.cola_trabajo WHERE tipo = 'refrescar_adeudos' AND terminado_en IS NULL AND ejecutar_en > now()"));
    }

    /// <summary>
    /// RF-PAG-09 y RF-40: lo que no se pagó hace más de 30 bimestres prescribe. Se ve «prescrito» en el historial, no se
    /// cobra, no suma al saldo de la ficha y no detiene una baja.
    /// </summary>
    [Fact]
    public async Task Rf_Pag_09_ElPredialPrescribeALos30Bimestres()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (id, uuid) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(id);
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        var actual = (hoy.Year * 6) + ((hoy.Month - 1) / 2);
        (int Ejercicio, int Periodo) Atras(int n) => ((actual - n) / 6, ((actual - n) % 6) + 1);
        var (viejo, ultimo) = (Atras(30), Atras(29)); // el 31 contando el actual prescribe; el 30 todavía se cobra
        var args = new { id, ve = viejo.Ejercicio, vp = viejo.Periodo, ue = ultimo.Ejercicio, up = ultimo.Periodo };
        await Escenario.Sql(
            """
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado)
            VALUES (@id, @ve, @vp, 100, 0), (@id, @ue, @up, 80, 0)
            """,
            args);
        const string MotivoBaja = "SELECT cartografia.motivo_no_movimiento('baja', ARRAY[@id]::bigint[])";

        var (_, h) = await Get(ca, $"/api/v1/predios/{uuid}/recibos");
        Assert.Equal(["vencido", "prescrito"], h.GetProperty("elementos").EnumerateArray().Select(e => e.GetProperty("estado").GetString()));

        var (e, adeudo) = await Get(ca, $"/api/v1/predios/{uuid}/predial");
        Assert.True(e == HttpStatusCode.OK, adeudo.ToString());
        var b = Assert.Single(adeudo.GetProperty("bimestres").EnumerateArray());
        Assert.Equal((ultimo.Ejercicio, ultimo.Periodo), (b.GetProperty("ejercicio").GetInt32(), b.GetProperty("periodo").GetInt32()));
        Assert.Equal("80.00", adeudo.GetProperty("total").GetString());

        await Escenario.Sql("SELECT auditoria.refrescar_vistas('predial')");
        Assert.Equal("80.00", (await Get(ca, $"/api/v1/predios/{uuid}")).Cuerpo.GetProperty("saldo_predial").GetString());
        Assert.Equal("Hay predial pendiente; ponte al corriente antes del movimiento", await Escenario.Escalar<string?>(MotivoBaja, args));

        // Pagado lo que se cobra, lo prescrito ya no detiene nada y la ficha queda al corriente.
        await Escenario.Sql("UPDATE padron.historial_predial SET pagado = 80 WHERE predio_id = @id AND ejercicio = @ue AND periodo = @up", args);
        await Escenario.Sql("SELECT auditoria.refrescar_vistas('predial')");
        Assert.Null(await Escenario.Escalar<string?>(MotivoBaja, args));
        var ficha = (await Get(ca, $"/api/v1/predios/{uuid}")).Cuerpo;
        Assert.Equal("0.00", ficha.GetProperty("saldo_predial").GetString());
        Assert.True(ficha.GetProperty("al_corriente").GetBoolean());
        Assert.Empty((await Get(ca, $"/api/v1/predios/{uuid}/predial")).Cuerpo.GetProperty("bimestres").EnumerateArray());
    }

    [Fact]
    public async Task Rf_Ret_01_LuzYAguaRetirados()
    {
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (id, uuid) = await Escenario.Predio(null);
        await Escenario.AsignarClave(id);
        foreach (var ruta in new[] { $"/api/v1/predios/{uuid}/contratos", $"/api/v1/predios/{uuid}/recibos", "/api/v1/recibos/convenio" })
        {
            var r = await ges.PostAsync(U(ruta), null);
            Assert.True(r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed, $"{ruta}: {r.StatusCode}");
        }
        // Lo guardado se conserva, pero la app ya no escribe ahí.
        await Escenario.Sql(
            """
            DO $$ BEGIN
                ASSERT NOT EXISTS (SELECT 1 FROM seguridad.permiso WHERE permiso IN ('recibo:subir:propios', 'recibo:capturar:todos'));
                ASSERT NOT has_table_privilege('catastro_app', 'padron.contrato_servicio', 'INSERT');
                ASSERT NOT has_table_privilege('catastro_app', 'padron.recibo_servicio', 'INSERT');
            END $$
            """);
    }

    /// <summary>Quien tiene acceso a un predio puede leer sus recibos, incluido el ADM con el permiso de MIG-19.</summary>
    [Theory]
    [InlineData(Rol.Ciudadano, 404)]
    [InlineData(Rol.Moral, 404)]
    [InlineData(Rol.Gestor, 200)]
    [InlineData(Rol.Director, 200)]
    [InlineData(Rol.Administrador, 200)]
    public async Task Rf_40_PermisosPorRol(Rol rol, int ver)
    {
        var (id, uuid) = await Escenario.Predio(null);
        await Escenario.AsignarClave(id);
        var (cliente, usuario) = await Escenario.ClienteCon(api, rol);
        using var http = cliente;
        if (rol == Rol.Administrador)
        {
            // Antes de MIG-19, se concede el permiso a un rol de prueba vinculado solo a este usuario.
            // Con la migración aplicada se prueba el rol ADM de sistema sin cambios.
            await Escenario.Sql(
                """
                WITH rol_prueba AS (
                    INSERT INTO seguridad.rol (clave, base, nombre)
                    SELECT 'JRP', 'ADM', 'Administrador de prueba RF-40'
                    WHERE NOT EXISTS (
                        SELECT 1 FROM seguridad.rol r JOIN seguridad.rol_permiso p USING (rol_id)
                        WHERE r.clave = 'ADM' AND p.permiso = 'predio:ver:todos'
                    )
                    ON CONFLICT (clave) DO UPDATE SET nombre = EXCLUDED.nombre
                    RETURNING rol_id
                ), permiso_prueba AS (
                    INSERT INTO seguridad.rol_permiso (rol_id, permiso)
                    SELECT rol_id, 'predio:ver:todos' FROM rol_prueba ON CONFLICT DO NOTHING
                )
                UPDATE seguridad.usuario SET rol_id = rol_prueba.rol_id
                  FROM rol_prueba WHERE usuario_id = @usuarioId
                """, new { usuarioId = usuario.Valor });
        }
        Assert.Equal((HttpStatusCode)ver, (await Get(http, $"/api/v1/predios/{uuid}/recibos")).Estado);
    }
}
