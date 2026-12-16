using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Catastro.Api.Dominio.Pagos;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Tests.Pagos;
using Catastro.Core;
using Catastro.Core.Pagos;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// Portadas de crates/api/tests/{pago_tramite,webhook,conciliacion,recibo}.rs (RF-PAG-01..07): cobro en sandbox
/// con la pasarela falsa, webhook con Basic Auth, conciliación que nunca retrocede, discrepancias y recibo firmado.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class PagosPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private PasarelaFalsa Falsa => (PasarelaFalsa)api.Services.GetRequiredService<IPasarelaPago>();

    private ServicioPagos Pagos => api.Services.GetRequiredService<ServicioPagos>();

    private static Uri U(string r) => new(r, UriKind.Relative);

    private static string Nueva() => Guid.CreateVersion7().ToString();

    private static NpgsqlConnection Dueno() => new(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));

    private static async Task<(HttpStatusCode, JsonElement)> Leer(HttpResponseMessage r)
    {
        var t = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, t.Length > 0 && t[0] is '{' or '[' ? JsonElement.Parse(t) : default);
    }

    private static async Task<(HttpStatusCode, JsonElement)> Get(HttpClient h, string ruta) => await Leer(await h.GetAsync(U(ruta)));

    private static async Task<(HttpStatusCode, JsonElement)> Post(HttpClient h, string ruta, object? c = null) =>
        await Leer(await h.PostAsync(U(ruta), c is null ? null : JsonContent.Create(c)));

    /// <summary>POST con <c>Idempotency-Key</c> (obligatorio en lo que cobra).</summary>
    private static async Task<(HttpStatusCode, JsonElement)> Pagar(HttpClient h, string ruta, string clave, object cuerpo)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, U(ruta)) { Content = JsonContent.Create(cuerpo) };
        req.Headers.Add("Idempotency-Key", clave);
        return await Leer(await h.SendAsync(req));
    }

    /// <summary>Ciudadano con un trámite de cédula ya «por pagar».</summary>
    private async Task<(HttpClient Http, string Folio, long PredioId)> TramitePorPagar()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        var (_, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
        var folio = t.GetProperty("folio").GetString()!;
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'por_pagar' WHERE folio = @folio", new { folio });
        return (ca, folio, predioId);
    }

    [Fact]
    public async Task Rf_Pag_01_SubdivisionMuestraElPrecioPorLoteDeLaTarifaDeLaOrden()
    {
        var (cliente, usuario) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        using var ca = cliente;
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(usuario));
        await Escenario.AsignarClave(predioId);
        var (estado, tramite) = await Post(ca, "/api/v1/tramites/movimiento", new { tipo = "subdivision", predios = new[] { predio } });
        Assert.Equal(HttpStatusCode.Created, estado);
        var folio = tramite.GetProperty("folio").GetString()!;
        var concepto = $"Subdivisión por lote {Nueva()}";
        await using var bd = Dueno();
        var historica = await bd.ExecuteScalarAsync<long>(
            """
            INSERT INTO catalogo.tarifa (tipo_tramite, concepto, monto, vigencia)
            VALUES ('subdivision', @concepto, 237.50, daterange(catalogo.hoy() - 1, catalogo.hoy()))
            RETURNING tarifa_id
            """, new { concepto });
        var sistema = api.Services.GetRequiredService<PgSistema>();
        await using (var tx = await sistema.Iniciar(Contexto.Sistema()))
        {
            var t = await tx.TramiteParaActualizar(folio) ?? throw new InvalidOperationException("Falta la subdivisión de prueba");
            var renglones = Cobro.Renglones([new Concepto(historica, concepto, Dinero.Nuevo(237.50m), "MXN")], [new(historica, 2)]);
            await tx.CrearOrden(t.Id, renglones, Cobro.MontoOrden(renglones), DateTimeOffset.UtcNow.AddHours(1));
            await tx.Confirmar();
        }
        var (estadoPago, pago) = await Get(ca, $"/api/v1/tramites/{folio}/pago");
        Assert.Equal(HttpStatusCode.OK, estadoPago);
        var renglon = Assert.Single(pago.GetProperty("conceptos").EnumerateArray());
        Assert.Equal($"{concepto} × 2", renglon.GetProperty("descripcion").GetString());
        Assert.Equal("237.50", renglon.GetProperty("precio_por_lote").GetString());
        Assert.Equal("475.00", renglon.GetProperty("monto").GetString());
        Assert.Equal("475.00", pago.GetProperty("monto").GetString());
    }

    [Theory]
    [InlineData(2, false)] // Bimestres 30 y actual, ambos cobrables.
    [InlineData(1, true)] // Bimestre 31, ya prescrito.
    [InlineData(2, true)] // Bimestre 31 junto con el actual: no se abona ninguno.
    public async Task Rf_Pag_09_Issue645_PrescripcionAlAbonar(int cuantos, bool cruzoBimestre)
    {
        var (ciudadano, usuario) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        using var ca = ciudadano;
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(usuario));
        await Escenario.AsignarClave(predioId);
        await using var bd = Dueno();
        var hoy = await bd.ExecuteScalarAsync<DateTime>("SELECT catalogo.hoy()::timestamp");
        var inicioBimestre = new DateTime(hoy.Year, hoy.Month - (hoy.Month - 1) % 2, 1);
        var bimestre30 = inicioBimestre.AddMonths(-58);
        var historial = await bd.ExecuteScalarAsync<long>(
            """
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base)
            VALUES (@predioId, @ejercicio, @periodo, 100) RETURNING historial_id
            """, new { predioId, ejercicio = bimestre30.Year, periodo = (bimestre30.Month + 1) / 2 });
        if (cuantos == 2)
        {
            await bd.ExecuteAsync(
                "INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base) VALUES (@predioId, @ejercicio, @periodo, 200)",
                new { predioId, ejercicio = hoy.Year, periodo = (hoy.Month + 1) / 2 });
        }

        var (abierto, tramite) = await Post(ca, $"/api/v1/predios/{predio}/predial/pago", new { cuantos });
        Assert.Equal(HttpStatusCode.OK, abierto);
        var folio = tramite.GetProperty("folio").GetString()!;
        // Se abre ya por pagar: un solo correo (la orden de pago), no también «Recibimos tu trámite».
        Assert.Equal("por_pagar", await bd.ExecuteScalarAsync<string>(
            """
            SELECT string_agg(lower(q.payload->>'estado'), ',' ORDER BY q.trabajo_id)
              FROM auditoria.cola_trabajo q JOIN tramites.tramite t ON t.tramite_id = (q.payload->>'tramite_id')::bigint
             WHERE q.tipo = 'avisar_tramite' AND t.folio = @folio
            """, new { folio }));
        var (creado, cargo) = await Pagar(ca, $"/api/v1/tramites/{folio}/pagos", Nueva(), new { metodo = "bank_account" });
        Assert.Equal(HttpStatusCode.Created, creado);
        var id = cargo.GetProperty("openpay_id").GetString()!;

        if (cruzoBimestre)
        {
            // Simula el cambio de bimestre sin mover el reloj del servidor. Se conserva el concepto, el saldo y el monto.
            var bimestre31 = bimestre30.AddMonths(-2);
            await bd.ExecuteAsync(
                """
                UPDATE padron.historial_predial SET ejercicio = @ejercicio, periodo = @periodo WHERE historial_id = @historial;
                UPDATE pagos.pago SET creado_en = (@inicioBimestre AT TIME ZONE 'America/Mexico_City') - interval '1 second'
                 WHERE openpay_id = @id;
                """, new { historial, ejercicio = bimestre31.Year, periodo = (bimestre31.Month + 1) / 2, inicioBimestre, id });
            Assert.True(await bd.ExecuteScalarAsync<bool>(
                """
                SELECT NOT padron.predial_prescrito(h.ejercicio, h.periodo, catalogo.hoy(p.creado_en))
                       AND padron.predial_prescrito(h.ejercicio, h.periodo, catalogo.hoy())
                  FROM padron.historial_predial h CROSS JOIN pagos.pago p
                 WHERE h.historial_id = @historial AND p.openpay_id = @id
                """, new { historial, id }));
        }

        Assert.True(Falsa.FijarEstado(id, EstadoCargo.Completed));
        using var webhook = Webhook(Buena());
        const string ruta = "/api/v1/openpay/webhook";
        var aviso = new { type = "charge.succeeded", transaction = new { id } };
        Assert.Equal(HttpStatusCode.OK, (await Post(webhook, ruta, aviso)).Item1);
        var ctx = Contexto.Sistema();
        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Completed), await Pagos.ConciliarCargo(ctx, id, CancellationToken.None));
        Assert.Equal(HttpStatusCode.OK, (await Post(webhook, ruta, aviso)).Item1);
        Assert.IsType<Conciliacion.SinCambio>(await Pagos.ConciliarCargo(ctx, id, CancellationToken.None));
        Assert.Equal((1L, 1L), (await Eventos(id), await Trabajos(id)));

        Assert.Equal(cruzoBimestre ? "por_pagar" : "emitido",
            (await Get(ca, $"/api/v1/tramites/{folio}")).Item2.GetProperty("estado").GetString());
        Assert.Equal(cruzoBimestre ? 0 : 300, await bd.ExecuteScalarAsync<decimal>(
            "SELECT sum(pagado) FROM padron.historial_predial WHERE predio_id = @predioId", new { predioId }));
        Assert.Equal(cruzoBimestre ? 0 : (long)cuantos, await bd.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM padron.historial_predial WHERE predio_id = @predioId AND saldo = 0 AND fecha_pago = @hoy::date",
            new { predioId, hoy }));
        Assert.Equal(cruzoBimestre ? 0L : 1L, await RecibosEncolados(folio));

        var discrepancias = await Discrepancias(folio);
        if (cruzoBimestre)
        {
            Assert.Equal(id, Assert.Single(discrepancias).Key);
            Assert.Equal("un bimestre de la orden ya prescribió; hay que devolver el pago", await bd.ExecuteScalarAsync<string>(
                "SELECT error FROM pagos.webhook_evento WHERE openpay_id = @id", new { id }));
            Assert.Empty((await Get(ca, $"/api/v1/tramites/{folio}/recibos")).Item2.EnumerateArray());
            Assert.Equal(EstadoCargo.Completed, (await Falsa.ConsultarCargo(id)).Estado);
            Assert.True(await bd.ExecuteScalarAsync<bool>(
                """
                SELECT p.estado = 'completed' AND p.resuelto_en IS NULL AND p.devolucion_pedida_en IS NULL
                       AND o.estado = 'pendiente'
                  FROM pagos.pago p JOIN pagos.orden_pago o USING (orden_pago_id) WHERE p.openpay_id = @id
                """, new { id }));
        }
        else
        {
            Assert.Empty(discrepancias);
        }
    }

    /// <summary>
    /// #643: un cargo del predial que Openpay devuelve (fuera del sistema) cancela su recibo en el verificador y el
    /// bimestre vuelve a deber al conciliarse.
    /// </summary>
    [Fact]
    public async Task Rf_Pag_07_DevolucionEnOpenpayCancelaElReciboYRegresaElAdeudo()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(predioId);
        var historial = await Escenario.Escalar<long>(
            """
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base)
            VALUES (@predioId, extract(year FROM current_date)::smallint, 1, 100) RETURNING historial_id
            """,
            new { predioId });
        var (_, tramite) = await Post(ca, $"/api/v1/predios/{predio}/predial/pago", new { cuantos = 1 });
        var folio = tramite.GetProperty("folio").GetString()!;
        var (_, spei) = await Pagar(ca, $"/api/v1/tramites/{folio}/pagos", Nueva(), new { metodo = "bank_account" });
        var id = spei.GetProperty("openpay_id").GetString()!;
        var ctx = Contexto.Sistema();
        Falsa.FijarEstado(id, EstadoCargo.Completed);
        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Completed), await Pagos.ConciliarCargo(ctx, id, CancellationToken.None));
        await using var bd = Dueno();
        const string saldo = "SELECT pagado = 0 AND fecha_pago IS NULL FROM padron.historial_predial WHERE historial_id = @historial";
        Assert.False(await bd.ExecuteScalarAsync<bool>(saldo, new { historial }));
        var pago = await bd.ExecuteScalarAsync<long>("SELECT pago_id FROM pagos.pago WHERE openpay_id = @id", new { id });
        var (emisor, _) = await EmisorDePrueba();
        var recibo = await emisor.Emitir(new PagoId(pago));
        // #645: el recibo del predial es de impuesto, no de derechos.
        var (_, recibos) = await Get(ca, $"/api/v1/tramites/{folio}/recibos");
        Assert.Equal("Impuesto predial", Assert.Single(recibos.EnumerateArray()).GetProperty("tipo_recibo").GetString());
        using var anonimo = api.CreateClient();
        var (estadoVigente, vigente) = await Get(anonimo, $"/api/v1/verificar/{recibo.Uuid}");
        Assert.Equal((HttpStatusCode.OK, "vigente"), (estadoVigente, vigente.GetProperty("resultado").GetString()));
        Assert.Equal(JsonValueKind.Null, vigente.GetProperty("clave").ValueKind);

        Falsa.FijarEstado(id, EstadoCargo.Refunded);
        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Refunded), await Pagos.ConciliarCargo(ctx, id, CancellationToken.None));
        var (estadoCancelado, cancelado) = await Get(anonimo, $"/api/v1/verificar/{recibo.Uuid}");
        Assert.Equal((HttpStatusCode.OK, "cancelado"), (estadoCancelado, cancelado.GetProperty("resultado").GetString()));
        Assert.Equal(JsonValueKind.Null, cancelado.GetProperty("clave").ValueKind);
        Assert.True(await bd.ExecuteScalarAsync<bool>(saldo, new { historial }));
        Assert.Null(await bd.ExecuteScalarAsync<string?>("SELECT folio_recibo FROM padron.historial_predial WHERE historial_id = @historial", new { historial }));
        Assert.Equal("Cargo devuelto en Openpay", await bd.ExecuteScalarAsync<string>("SELECT motivo_cancelacion FROM pagos.recibo_oficial WHERE pago_id = @pago", new { pago }));
    }

    private async Task<(HttpClient Ciudadano, string Folio, long Historial, string Openpay1, long Pago1, string Openpay2, long Pago2, ReciboEmitido Recibo1)> PredialConDobleCobro()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(predioId);
        var historial = await Escenario.Escalar<long>(
            """
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base)
            VALUES (@predioId, extract(year FROM current_date)::smallint, 1, 100) RETURNING historial_id
            """,
            new { predioId });
        var (_, tramite) = await Post(ca, $"/api/v1/predios/{predio}/predial/pago", new { cuantos = 1 });
        var folio = tramite.GetProperty("folio").GetString()!;
        var (_, spei) = await Pagar(ca, $"/api/v1/tramites/{folio}/pagos", Nueva(), new { metodo = "bank_account" });
        var id1 = spei.GetProperty("openpay_id").GetString()!;
        var id2 = await SembrarCargoHistorico(id1);
        var ctx = Contexto.Sistema();
        Falsa.FijarEstado(id1, EstadoCargo.Completed);
        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Completed), await Pagos.ConciliarCargo(ctx, id1, CancellationToken.None));
        Falsa.FijarEstado(id2, EstadoCargo.Completed);
        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Completed), await Pagos.ConciliarCargo(ctx, id2, CancellationToken.None));
        await using var bd = Dueno();
        var pago1 = await bd.ExecuteScalarAsync<long>("SELECT pago_id FROM pagos.pago WHERE openpay_id = @id", new { id = id1 });
        var pago2 = await bd.ExecuteScalarAsync<long>("SELECT pago_id FROM pagos.pago WHERE openpay_id = @id", new { id = id2 });
        var (emisor, _) = await EmisorDePrueba();
        var recibo1 = await emisor.Emitir(new PagoId(pago1));
        return (ca, folio, historial, id1, pago1, id2, pago2, recibo1);
    }

    /// <summary>
    /// #761: devolver el cobro duplicado (el segundo) deja el predial saldado y el recibo del primer pago vigente.
    /// </summary>
    [Fact]
    public async Task Rf_Pag_11_DevolverCobroDuplicadoNoRevierteElPredialNiCancelaElRecibo()
    {
        var (ca, _, historial, _, _, id2, pago2, recibo1) = await PredialConDobleCobro();
        using var _ = ca;
        using var anonimo = api.CreateClient();
        var ctx = Contexto.Sistema();

        Falsa.FijarEstado(id2, EstadoCargo.Refunded);
        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Refunded), await Pagos.ConciliarCargo(ctx, id2, CancellationToken.None));

        Assert.Equal("vigente", (await Get(anonimo, $"/api/v1/verificar/{recibo1.Uuid}")).Item2.GetProperty("resultado").GetString());
        await using var bd = Dueno();
        Assert.True(await bd.ExecuteScalarAsync<bool>(
            "SELECT pagado = 100 AND saldo = 0 AND fecha_pago IS NOT NULL AND folio_recibo = @folio FROM padron.historial_predial WHERE historial_id = @historial",
            new { historial, folio = recibo1.Folio }));
        Assert.Equal(0, await bd.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'emitir_recibo' AND (payload ->> 'pago_id')::bigint = @pago2",
            new { pago2 }));
    }

    /// <summary>
    /// #761: si se devuelve el primer cobro mientras el segundo sigue completado, se cancela el primer recibo, el
    /// predial sigue saldado y se encola recibo sustituto para el segundo; al devolver después el segundo, el predial
    /// se revierte una sola vez.
    /// </summary>
    [Fact]
    public async Task Rf_Pag_11_DevolverPrimerCobroEmiteReciboSustitutoYDevolverSegundoReviertePredial()
    {
        var (ca, folio, historial, id1, _, id2, pago2, recibo1) = await PredialConDobleCobro();
        using var _ = ca;
        using var anonimo = api.CreateClient();
        var ctx = Contexto.Sistema();
        await using var bd = Dueno();

        // 1) Se devuelve el primer pago: su recibo se cancela, el folio se limpia y el predial sigue cubierto por pago2.
        Falsa.FijarEstado(id1, EstadoCargo.Refunded);
        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Refunded), await Pagos.ConciliarCargo(ctx, id1, CancellationToken.None));
        Assert.Equal("cancelado", (await Get(anonimo, $"/api/v1/verificar/{recibo1.Uuid}")).Item2.GetProperty("resultado").GetString());
        Assert.True(await bd.ExecuteScalarAsync<bool>(
            "SELECT pagado = 100 AND saldo = 0 AND fecha_pago IS NOT NULL AND folio_recibo IS NULL FROM padron.historial_predial WHERE historial_id = @historial",
            new { historial }));
        Assert.Equal(1, await bd.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'emitir_recibo' AND (payload ->> 'pago_id')::bigint = @pago2",
            new { pago2 }));

        // 2) Se genera el recibo sustituto para pago2: vigente, con sus datos propios y folio actualizado en el historial.
        var (emisor, _) = await EmisorDePrueba();
        var recibo2 = await emisor.Emitir(new PagoId(pago2));
        Assert.NotEqual(recibo1.Folio, recibo2.Folio);
        Assert.NotEqual(recibo1.Uuid, recibo2.Uuid);
        Assert.Equal("vigente", (await Get(anonimo, $"/api/v1/verificar/{recibo2.Uuid}")).Item2.GetProperty("resultado").GetString());
        Assert.Equal(recibo2.Folio, await bd.ExecuteScalarAsync<string?>(
            "SELECT folio_recibo FROM padron.historial_predial WHERE historial_id = @historial",
            new { historial }));
        Assert.True(await bd.ExecuteScalarAsync<bool>(
            """
            SELECT r.pago_id = @pago2 AND r.cancelado_en IS NULL AND d.estado = 'vigente' AND d.folio = @folio2
                   AND r.documento_emitido_id <> (SELECT documento_emitido_id FROM pagos.recibo_oficial WHERE folio = @folio1)
              FROM pagos.recibo_oficial r
              JOIN tramites.documento_emitido d USING (documento_emitido_id)
             WHERE r.folio = @folio2
            """,
            new { pago2, folio1 = recibo1.Folio, folio2 = recibo2.Folio }));
        var (_, listaRecibos) = await Get(ca, $"/api/v1/tramites/{folio}/recibos");
        var vigentes = listaRecibos.EnumerateArray().Where(r => r.GetProperty("estado").GetString() == "vigente").ToList();
        Assert.Equal(recibo2.Folio, Assert.Single(vigentes).GetProperty("folio").GetString());

        // 3) Posteriormente también se devuelve el segundo pago: se cancela recibo2 y el predial se revierte una sola vez.
        var refrescosAntes = await bd.ExecuteScalarAsync<long>("SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'refrescar_adeudos'");
        Falsa.FijarEstado(id2, EstadoCargo.Refunded);
        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Refunded), await Pagos.ConciliarCargo(ctx, id2, CancellationToken.None));
        Assert.Equal("cancelado", (await Get(anonimo, $"/api/v1/verificar/{recibo2.Uuid}")).Item2.GetProperty("resultado").GetString());
        Assert.True(await bd.ExecuteScalarAsync<bool>(
            "SELECT pagado = 0 AND saldo = 100 AND fecha_pago IS NULL AND folio_recibo IS NULL FROM padron.historial_predial WHERE historial_id = @historial",
            new { historial }));
        Assert.Equal(refrescosAntes + 1, await bd.ExecuteScalarAsync<long>("SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'refrescar_adeudos'"));

        // Re-conciliar cualquiera de los dos pagos no duplica efectos ni vuelve negativo el abono.
        Assert.Equal(new Conciliacion.SinCambio(), await Pagos.ConciliarCargo(ctx, id1, CancellationToken.None));
        Assert.Equal(new Conciliacion.SinCambio(), await Pagos.ConciliarCargo(ctx, id2, CancellationToken.None));
        Assert.True(await bd.ExecuteScalarAsync<bool>(
            "SELECT pagado = 0 AND saldo = 100 AND fecha_pago IS NULL FROM padron.historial_predial WHERE historial_id = @historial",
            new { historial }));
    }

    /// <summary>
    /// #761: dos conciliaciones simultáneas de devolución sobre la misma orden se serializan en <c>orden_pago</c>
    /// para que el predial termine revertido exactamente una vez.
    /// </summary>
    [Fact]
    public async Task Rf_Pag_11_DevolucionesSimultaneasDeCobroDuplicadoReviertenElPredialUnaSolaVez()
    {
        var (ca, _, historial, id1, _, id2, _, recibo1) = await PredialConDobleCobro();
        using var _ = ca;
        using var anonimo = api.CreateClient();
        var ctx = Contexto.Sistema();

        Falsa.FijarEstado(id1, EstadoCargo.Refunded);
        Falsa.FijarEstado(id2, EstadoCargo.Refunded);
        var resultados = await Task.WhenAll(
            Pagos.ConciliarCargo(ctx, id1, CancellationToken.None),
            Pagos.ConciliarCargo(ctx, id2, CancellationToken.None));

        Assert.All(resultados, r => Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Refunded), r));
        Assert.Equal("cancelado", (await Get(anonimo, $"/api/v1/verificar/{recibo1.Uuid}")).Item2.GetProperty("resultado").GetString());
        await using var bd = Dueno();
        Assert.True(await bd.ExecuteScalarAsync<bool>(
            "SELECT pagado = 0 AND saldo = 100 AND fecha_pago IS NULL AND folio_recibo IS NULL FROM padron.historial_predial WHERE historial_id = @historial",
            new { historial }));
    }

    [Fact]
    public async Task Rf_Pag_01_OrdenConservaRenglonesYRenuevaConTarifaVigente()
    {
        var (ciudadano, folio, _) = await TramitePorPagar();
        using var http = ciudadano;
        var ruta = $"/api/v1/tramites/{folio}";
        var contexto = Contexto.Sistema();
        var sistema = api.Services.GetRequiredService<PgSistema>();
        var (estadoActual, cotizacionActual) = await Get(http, $"{ruta}/pago");
        Assert.Equal(HttpStatusCode.OK, estadoActual);
        var montoVigente = cotizacionActual.GetProperty("monto").GetString();
        const string descripcion = "Derechos de la orden anterior";
        var montoAnterior = montoVigente == "101.25" ? Dinero.Parse("105.75") : Dinero.Parse("101.25");

        // Se siembra una versión histórica para simular el cambio de tarifa sin mover el catálogo vigente
        // que consultan las demás pruebas. La orden usa el mismo método que guarda una orden real.
        await using var dueno = Dueno();
        var tarifaAnterior = await dueno.ExecuteScalarAsync<long>(
            """
            INSERT INTO catalogo.tarifa (tipo_tramite, concepto, monto, vigencia)
            VALUES ('cedula', @concepto, @monto, daterange(catalogo.hoy() - 2, catalogo.hoy() - 1))
            RETURNING tarifa_id
            """,
            new { concepto = $"{descripcion} {Nueva()}", monto = montoAnterior.ComoDecimal });
        OrdenPago anterior;
        await using (var tx = await sistema.Iniciar(contexto))
        {
            var tramite = await tx.TramiteParaActualizar(folio) ?? throw new InvalidOperationException("Falta el trámite de prueba");
            anterior = await tx.CrearOrden(tramite.Id, [new Concepto(tarifaAnterior, descripcion, montoAnterior, "MXN")],
                montoAnterior, DateTimeOffset.UtcNow.AddHours(1));
            await tx.Confirmar();
        }

        var (estadoResumen, resumen) = await Get(http, $"{ruta}/pago");
        Assert.Equal(HttpStatusCode.OK, estadoResumen);
        var renglon = Assert.Single(resumen.GetProperty("conceptos").EnumerateArray());
        Assert.Equal(descripcion, renglon.GetProperty("descripcion").GetString());
        Assert.Equal(montoAnterior.ComoTexto(), renglon.GetProperty("monto").GetString());
        Assert.Equal(montoAnterior.ComoTexto(), resumen.GetProperty("monto").GetString());
        Assert.Equal(montoAnterior.ComoTexto(), resumen.GetProperty("subtotal").GetString());
        var impuestos = resumen.GetProperty("impuestos");
        var iva = Assert.Single(impuestos.EnumerateArray());
        Assert.Equal("IVA", iva.GetProperty("nombre").GetString());
        Assert.Equal(JsonValueKind.Null, iva.GetProperty("monto").ValueKind);
        Assert.Equal("derecho municipal", iva.GetProperty("motivo").GetString());

        var quien = await Escenario.Usuario(Rol.Gestor); // #812: sin sesión no se ve el nombre del contribuyente
        var (_, datosPdf) = await Pagos.DatosOrdenPdf(new Contexto(new Actor(quien, await Escenario.PersonaDe(quien), Rol.Gestor), Guid.CreateVersion7()), folio, CancellationToken.None);
        Assert.Equal(Dinero.Parse(resumen.GetProperty("monto").GetString()!).ToString(), datosPdf["total"]!.GetValue<string>());
        Assert.Equal(montoAnterior.ToString(), datosPdf["subtotal"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(impuestos.GetRawText()), datosPdf["impuestos"]));
        var conceptoPdf = Assert.Single(datosPdf["conceptos"]!.AsArray())!;
        Assert.Equal(renglon.GetProperty("descripcion").GetString(), conceptoPdf["descripcion"]!.GetValue<string>());
        Assert.Equal(Dinero.Parse(renglon.GetProperty("monto").GetString()!).ToString(), conceptoPdf["importe"]!.GetValue<string>());

        var (estadoCargo, cargo) = await Pagar(http, $"{ruta}/pagos", Nueva(), new { metodo = "bank_account" });
        Assert.Equal(HttpStatusCode.Created, estadoCargo);
        Assert.Equal(montoAnterior.ComoTexto(), cargo.GetProperty("monto").GetString());

        await Escenario.Sql("UPDATE pagos.orden_pago SET fecha_limite = now() - interval '1 hour' WHERE orden_pago_id = @id",
            new { id = anterior.Id.Valor });
        Assert.Equal(HttpStatusCode.Conflict, (await Get(http, $"{ruta}/orden-pago")).Item1);
        var (estadoRenovado, cargoRenovado) = await Pagar(http, $"{ruta}/pagos", Nueva(), new { metodo = "bank_account" });
        Assert.Equal(HttpStatusCode.Created, estadoRenovado);
        Assert.Equal(montoVigente, cargoRenovado.GetProperty("monto").GetString());

        var (estadoNuevo, resumenNuevo) = await Get(http, $"{ruta}/pago");
        Assert.Equal(HttpStatusCode.OK, estadoNuevo);
        Assert.Equal(montoVigente, resumenNuevo.GetProperty("monto").GetString());
        Assert.Equal(cotizacionActual.GetProperty("conceptos").GetRawText(), resumenNuevo.GetProperty("conceptos").GetRawText());
        await using var lectura = await sistema.Iniciar(contexto);
        var ordenExpirada = await lectura.OrdenParaActualizar(anterior.Id);
        Assert.NotNull(ordenExpirada);
        Assert.Equal(EstadoOrdenPago.Expirada, ordenExpirada.Estado);
        Assert.Equal(montoAnterior, ordenExpirada.Monto);
        var guardado = Assert.Single(await lectura.ConceptosDeOrden(anterior.Id));
        Assert.Equal((descripcion, montoAnterior), (guardado.Descripcion, guardado.Monto));
        await lectura.Confirmar();
    }

    [Fact]
    public async Task Rf_Pag_02_PagarYConfirmar()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cb, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (ven, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        var (_, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
        var folio = t.GetProperty("folio").GetString()!;
        var pago = $"/api/v1/tramites/{folio}/pago";
        var pagos = $"/api/v1/tramites/{folio}/pagos";

        // Monto desde la tarifa vigente; antes de «por pagar» no se cobra.
        var (e, p) = await Get(ca, pago);
        Assert.Equal((HttpStatusCode.OK, "969.98"), (e, p.GetProperty("monto").GetString()));
        Assert.Equal(JsonValueKind.Null, p.GetProperty("orden").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await Pagar(ca, pagos, Nueva(), new { metodo = "bank_account" })).Item1);

        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'por_pagar' WHERE folio = @folio", new { folio });
        Assert.Equal(HttpStatusCode.NotFound, (await Pagar(cb, pagos, Nueva(), new { metodo = "bank_account" })).Item1); // ajeno
        Assert.Equal(HttpStatusCode.Forbidden, (await Pagar(ven, pagos, Nueva(), new { metodo = "bank_account" })).Item1); // ventanilla no paga
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pagar(ca, pagos, Nueva(), new { metodo = "card" })).Item1); // tarjeta sin token
        var (e2, tienda) = await Pagar(ca, pagos, Nueva(), new { metodo = "store" });
        Assert.Equal((HttpStatusCode.Created, "in_progress"), (e2, tienda.GetProperty("estado").GetString()));
        Assert.Equal(JsonValueKind.String, tienda.GetProperty("referencia").ValueKind);
        // Se puede cambiar de método; dos intentos con tarjeta a la vez, no.
        Assert.Equal(HttpStatusCode.Created, (await Pagar(ca, pagos, Nueva(), new { metodo = "bank_account" })).Item1);

        // ERS §11.2 Idempotency-Key: sin ella no se cobra; mismo cuerpo → misma respuesta; otro cuerpo → 422.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(ca, pagos, new { metodo = "store" })).Item1);
        var clave = Nueva();
        var r1 = await Pagar(ca, pagos, clave, new { metodo = "store" });
        var r2 = await Pagar(ca, pagos, clave, new { metodo = "store" });
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (r1.Item1, r2.Item1));
        Assert.Equal(tienda.GetProperty("openpay_id").GetString(), r1.Item2.GetProperty("openpay_id").GetString());
        Assert.Equal(tienda.GetProperty("referencia").GetString(), r1.Item2.GetProperty("referencia").GetString());
        // Misma respuesta (jsonb reordena las llaves al guardarla: se compara el contenido, como en Rust).
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(r1.Item2.GetRawText()), System.Text.Json.Nodes.JsonNode.Parse(r2.Item2.GetRawText())));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pagar(ca, pagos, clave, new { metodo = "bank_account" })).Item1);
        (_, p) = await Get(ca, pago);
        Assert.Equal(2, p.GetProperty("cargos").GetArrayLength()); // el reintento no cobró otra vez
        var tarjeta = new { metodo = "card", source_id = "token-prueba", device_session_id = "sesion-prueba" };
        Assert.Equal(HttpStatusCode.Created, (await Pagar(ca, pagos, Nueva(), tarjeta)).Item1);
        Assert.Equal(HttpStatusCode.Conflict, (await Pagar(ca, pagos, Nueva(), tarjeta)).Item1);
        Assert.Equal("pendiente", p.GetProperty("orden").GetProperty("estado").GetString());

        // RF-PAG-01: la orden pendiente se imprime; ajeno no la ve.
        var pdf = await ca.GetAsync(U($"/api/v1/tramites/{folio}/orden-pago"));
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..5]), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.GetAsync(U($"/api/v1/tramites/{folio}/orden-pago"))).StatusCode);

        // «Ya pagué» en tienda: en el sandbox nadie paga, así que el aviso del ciudadano basta (Openpay sigue abierto).
        var id = tienda.GetProperty("openpay_id").GetString()!;
        var verificar = $"{pagos}/{id}/verificar";
        Assert.Equal(HttpStatusCode.NotFound, (await Post(cb, verificar)).Item1); // pago ajeno
        var (e4, p2) = await Post(ca, verificar);
        Assert.Equal((HttpStatusCode.OK, "pagada"), (e4, p2.GetProperty("orden").GetProperty("estado").GetString()));
        Assert.Equal("pagado", (await Get(ca, $"/api/v1/tramites/{folio}")).Item2.GetProperty("estado").GetString()); // la cédula pagada sigue con el Gestor (G7)
        Assert.Equal(HttpStatusCode.Conflict, (await Pagar(ca, pagos, Nueva(), new { metodo = "store" })).Item1); // ya no hay nada por pagar
        Assert.Equal(HttpStatusCode.NotFound, (await ca.GetAsync(U($"/api/v1/tramites/{folio}/orden-pago"))).StatusCode); // pagada
        Assert.Equal(1, await RecibosEncolados(folio));
        Assert.Equal(HttpStatusCode.OK, (await Post(ca, verificar)).Item1); // repetirlo no cobra ni emite otro recibo
        Assert.Equal(1, await RecibosEncolados(folio));
    }

    [Fact]
    public async Task Rf_Pag_02_TarjetaCompletadaAlCrearAvanzaUnaVez()
    {
        var (ca, folio, _) = await TramitePorPagar();
        var pagos = $"/api/v1/tramites/{folio}/pagos";
        var tarjeta = new { metodo = "card", source_id = "token-prueba", device_session_id = "sesion-prueba" };
        Falsa.CompletarTarjetasAlCrear = true;
        try
        {
            var clave = Nueva();
            var (estado, cargo) = await Pagar(ca, pagos, clave, tarjeta);
            Assert.Equal((HttpStatusCode.Created, "completed"), (estado, cargo.GetProperty("estado").GetString()));
            Assert.Equal(JsonValueKind.Null, cargo.GetProperty("url_3ds").ValueKind);
            var id = cargo.GetProperty("openpay_id").GetString()!;
            Assert.Equal("pagada", (await Get(ca, $"/api/v1/tramites/{folio}/pago")).Item2.GetProperty("orden").GetProperty("estado").GetString());
            Assert.Equal("pagado", (await Get(ca, $"/api/v1/tramites/{folio}")).Item2.GetProperty("estado").GetString()); // la cédula pagada sigue con el Gestor (G7)
            Assert.Equal(1, await RecibosEncolados(folio));
            Assert.Equal(id, (await Pagar(ca, pagos, clave, tarjeta)).Item2.GetProperty("openpay_id").GetString());

            using var webhook = Webhook(Buena());
            Assert.Equal(HttpStatusCode.OK, (await Post(webhook, "/api/v1/openpay/webhook", new { type = "charge.succeeded", transaction = new { id } })).Item1);
            Assert.IsType<Conciliacion.SinCambio>(await Pagos.ConciliarCargo(Contexto.Sistema(), id, CancellationToken.None));
            Assert.Equal(1, await RecibosEncolados(folio));
        }
        finally
        {
            Falsa.CompletarTarjetasAlCrear = false;
        }
    }

    /// <summary>`make pagar FOLIO=…` (solo local): confirma el SPEI pedido por el camino normal, sin Openpay.</summary>
    [Fact]
    public async Task PagoSimulado_ConfirmaElSpeiPedido()
    {
        var (ca, folio, _) = await TramitePorPagar();
        var config = api.Services.GetRequiredService<Configuracion>();
        using var salida = new StringWriter();

        Assert.Null(await PagoSimulado.Confirmar(api.Fuente, config, folio, salida)); // el ciudadano aún no elige cómo pagar
        Assert.Equal(HttpStatusCode.Created, (await Pagar(ca, $"/api/v1/tramites/{folio}/pagos", Nueva(), new { metodo = "bank_account" })).Item1);

        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Completed), await PagoSimulado.Confirmar(api.Fuente, config, folio, salida));
        Assert.Equal("pagado", (await Get(ca, $"/api/v1/tramites/{folio}")).Item2.GetProperty("estado").GetString());
        Assert.Equal(1, await RecibosEncolados(folio));
        Assert.Null(await PagoSimulado.Confirmar(api.Fuente, config, folio, salida)); // ya no hay nada por pagar
    }

    [Theory]
    [InlineData("bank_account", "clabe")]
    [InlineData("store", "paynet")]
    public async Task Rf_Pag_10_GestorImprimeOrdenSinCuentaYElPagoEmiteUnRecibo(string metodo, string campoPdf)
    {
        var (cliente, gestor) = await Escenario.ClienteCon(api, Rol.Gestor);
        using var ges = cliente;
        var (otroCliente, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        using var otro = otroCliente;
        var (director, _) = await Escenario.ClienteCon(api, Rol.Director);
        using var dir = director;
        await using var bd = Dueno();
        var titular = await bd.ExecuteScalarAsync<long>(
            """
            INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, curp)
            VALUES ('fisica', 'Solicitante', 'Ficticio', @curp) RETURNING persona_id
            """, new { curp = Escenario.CurpUnica().Valor });
        var (predio, _) = await Escenario.Predio(new PersonaId(titular));
        await Escenario.AsignarClave(predio);
        var (tramite, folio) = await bd.QuerySingleAsync<(long, string)>(
            """
            INSERT INTO tramites.tramite (tipo, estado, titular_id, fecha_limite)
            VALUES ('cedula', 'por_pagar', @titular, catalogo.hoy() + 15)
            RETURNING tramite_id, folio
            """, new { titular });
        await bd.ExecuteAsync("INSERT INTO tramites.tramite_predio VALUES (@tramite, @predio)", new { tramite, predio });
        Assert.False(await bd.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM seguridad.usuario WHERE persona_id = @titular)", new { titular }));

        var ruta = $"/api/v1/tramites/{folio}";
        var detalle = await Get(ges, ruta);
        Assert.Equal(HttpStatusCode.OK, detalle.Item1);
        Assert.True(detalle.Item2.GetProperty("sin_cuenta").GetBoolean());
        var cuerpo = new { metodo, correo = "solicitante@example.com" };
        var referencias = $"{ruta}/referencias-pago";
        Assert.Equal(HttpStatusCode.Forbidden, (await Pagar(dir, referencias, Nueva(), cuerpo)).Item1);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pagar(ges, $"{ruta}/pagos", Nueva(), new { metodo })).Item1);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Pagar(ges, referencias, Nueva(), new { metodo = "card", cuerpo.correo })).Item1);

        var (clienteCiudadano, conCuenta, _) = await TramitePorPagar();
        using var ciudadano = clienteCiudadano;
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Pagar(ges, $"/api/v1/tramites/{conCuenta}/referencias-pago", Nueva(), cuerpo)).Item1);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Pagar(ciudadano, $"/api/v1/tramites/{conCuenta}/referencias-pago", Nueva(), cuerpo)).Item1);

        var (creado, cargo) = await Pagar(ges, referencias, Nueva(), cuerpo);
        Assert.Equal(HttpStatusCode.Created, creado);
        var referencia = cargo.GetProperty("referencia").GetString();
        Assert.False(string.IsNullOrWhiteSpace(referencia));
        var openpayId = cargo.GetProperty("openpay_id").GetString();
        Assert.Equal(HttpStatusCode.Conflict, (await Pagar(otro, referencias, Nueva(), cuerpo)).Item1);
        var (reusado, segundoCargo) = await Pagar(ges, referencias, Nueva(), cuerpo);
        Assert.Equal(HttpStatusCode.Created, reusado);
        Assert.Equal(openpayId, segundoCargo.GetProperty("openpay_id").GetString());

        var contexto = new Contexto(new Actor(gestor, await Escenario.PersonaDe(gestor), Rol.Gestor), Guid.CreateVersion7());
        var (_, datos) = await Pagos.DatosOrdenPdf(contexto, folio, CancellationToken.None);
        Assert.Equal(referencia, datos[campoPdf]?.GetValue<string>());
        var orden = (await Get(ges, $"{ruta}/pago")).Item2.GetProperty("orden");
        var limite = orden.GetProperty("fecha_limite").GetDateTimeOffset();
        Assert.Equal(limite.ToOffset(TimeSpan.FromHours(-6)).ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            datos["limite"]?.GetValue<string>());
        using var pdf = await ges.GetAsync(U($"{ruta}/orden-pago"));
        using var reimpresion = await ges.GetAsync(U($"{ruta}/orden-pago"));
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal(HttpStatusCode.OK, reimpresion.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.Equal(datos[campoPdf]?.GetValue<string>(),
            (await Pagos.DatosOrdenPdf(contexto, folio, CancellationToken.None)).Datos[campoPdf]?.GetValue<string>());

        var config = api.Services.GetRequiredService<Configuracion>();
        using var salida = new StringWriter();
        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Completed), await PagoSimulado.Confirmar(api.Fuente, config, folio, salida));
        Assert.Null(await PagoSimulado.Confirmar(api.Fuente, config, folio, salida));
        Assert.Equal("pagado", (await Get(ges, ruta)).Item2.GetProperty("estado").GetString());
        Assert.Equal(1, await RecibosEncolados(folio));
        var pagoId = Assert.Single(await bd.QueryAsync<long>(
            "SELECT pago_id FROM pagos.pago JOIN pagos.orden_pago USING (orden_pago_id) WHERE tramite_id = @tramite", new { tramite }));
        var (emisor, _) = await EmisorDePrueba();
        var recibo = await emisor.Emitir(new PagoId(pagoId));
        Assert.Equal(recibo, await emisor.Emitir(new PagoId(pagoId)));
        Assert.Equal(1, await bd.ExecuteScalarAsync<long>("SELECT count(*) FROM pagos.recibo_oficial WHERE pago_id = @pagoId", new { pagoId }));
        using var pdfRecibo = await ges.GetAsync(U($"{ruta}/recibo"));
        Assert.Equal(HttpStatusCode.OK, pdfRecibo.StatusCode);
    }

    private static async Task<long> RecibosEncolados(string folio)
    {
        await using var c = Dueno();
        return await c.ExecuteScalarAsync<long>(
            """
            SELECT count(*) FROM auditoria.cola_trabajo c
              JOIN pagos.pago p ON p.pago_id = (c.payload->>'pago_id')::bigint
              JOIN pagos.orden_pago o USING (orden_pago_id)
              JOIN tramites.tramite t USING (tramite_id)
             WHERE c.tipo = 'emitir_recibo' AND t.folio = @folio
            """, new { folio });
    }

    private HttpClient Webhook(string? autorizacion)
    {
        var h = api.CreateClient();
        if (autorizacion is not null)
        {
            h.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", autorizacion);
        }
        return h;
    }

    private static string Buena() => "Basic " + Convert.ToBase64String("openpay:secreto-de-prueba"u8.ToArray());

    private static async Task<long> Eventos(string openpayId) =>
        await Dueno().ExecuteScalarAsync<long>("SELECT count(*) FROM pagos.webhook_evento WHERE openpay_id = @openpayId", new { openpayId });

    private static async Task<long> Trabajos(string openpayId) =>
        await Dueno().ExecuteScalarAsync<long>("SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'consultar_cargo' AND payload->>'openpay_id' = @openpayId", new { openpayId });

    [Fact]
    public async Task Rf_Pag_05_WebhookExigeBasicAuthYEsIdempotente()
    {
        var id = $"tr{Guid.CreateVersion7():N}"[..20];
        var cuerpo = new { type = "charge.succeeded", transaction = new { id } };
        using var sin = Webhook(null);
        var r = await sin.PostAsJsonAsync(U("/api/v1/openpay/webhook"), cuerpo);
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Equal("Basic realm=\"openpay\"", r.Headers.WwwAuthenticate.ToString());
        using var mala = Webhook("Basic " + Convert.ToBase64String("openpay:otra"u8.ToArray()));
        Assert.Equal(HttpStatusCode.Unauthorized, (await mala.PostAsJsonAsync(U("/api/v1/openpay/webhook"), cuerpo)).StatusCode);
        Assert.Equal(0, await Eventos(id));

        using var buena = Webhook(Buena());
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await buena.PostAsJsonAsync(U("/api/v1/openpay/webhook"), cuerpo)).StatusCode);
        }
        Assert.Equal((1L, 1L), (await Eventos(id), await Trabajos(id))); // repetido no duplica
        Assert.Equal(HttpStatusCode.OK, (await buena.PostAsJsonAsync(U("/api/v1/openpay/webhook"), new { type = "charge.updated", transaction = new { id } })).StatusCode);
        Assert.Equal(2, await Eventos(id));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await buena.PostAsJsonAsync(U("/api/v1/openpay/webhook"), new { type = "charge.succeeded", transaction = new { id = "../x" } })).StatusCode);

        // Ping de verificación: queda procesado y no encola nada.
        var codigo = $"V{Guid.CreateVersion7():N}"[..10];
        Assert.Equal(HttpStatusCode.OK, (await buena.PostAsJsonAsync(U("/api/v1/openpay/webhook"),
            new { type = "verification", verification_code = codigo, extra = "ignorado" })).StatusCode);
        await using var dueno = Dueno();
        Assert.True(await dueno.ExecuteScalarAsync<bool>(
            "SELECT procesado_en IS NOT NULL AND cuerpo = '{}'::jsonb FROM pagos.webhook_evento WHERE openpay_id = @codigo", new { codigo }));
        Assert.Equal(0, await Trabajos(codigo));

        Assert.Equal(HttpStatusCode.OK, (await buena.PostAsJsonAsync(U("/api/v1/openpay/webhook"),
            new { type = "payout.succeeded", payout = new { id = codigo } })).StatusCode);
        Assert.Equal(1, await Eventos(codigo)); // el payout sin transaction no se registra ni toca el ping.

        // Un cargo que no es nuestro se cierra sin llamar a Openpay.
        Assert.IsType<Conciliacion.PagoDesconocido>(await Pagos.ConciliarCargo(Contexto.Sistema(), id, CancellationToken.None));
        Assert.Equal("pago desconocido", await Dueno().ExecuteScalarAsync<string>(
            "SELECT error FROM pagos.webhook_evento WHERE openpay_id = @id LIMIT 1", new { id }));
    }

    [Fact]
    public async Task Rf_Pag_05_WebhookSoloGuardaDatosDeAuditoriaDelCargo()
    {
        var cargo = JsonNode.Parse(OpenpayPruebas.Fixture("cargo_tarjeta_completado.json"))!.AsObject();
        var id = $"tr{Guid.CreateVersion7():N}"[..20];
        cargo["id"] = id;
        using var webhook = Webhook(Buena());
        var ruta = U("/api/v1/openpay/webhook");
        Assert.Equal(HttpStatusCode.OK, (await webhook.PostAsJsonAsync(ruta, new { type = "charge.succeeded", transaction = cargo })).StatusCode);

        await using var c = Dueno();
        const string consulta = "SELECT tipo, cuerpo::text FROM pagos.webhook_evento WHERE openpay_id = @id";
        var fila = await c.QuerySingleAsync<(string Tipo, string Cuerpo)>(consulta, new { id });
        Assert.Equal("charge.succeeded", fila.Tipo);
        var esperado = new JsonObject
        {
            ["status"] = cargo["status"]!.DeepClone(),
            ["amount"] = cargo["amount"]!.DeepClone(),
            ["order_id"] = cargo["order_id"]!.DeepClone(),
        };
        Assert.True(JsonNode.DeepEquals(esperado, JsonNode.Parse(fila.Cuerpo)));

        var otro = $"tr{Guid.CreateVersion7():N}"[..20];
        var inesperados = new { id = otro, status = "ana@example.com", amount = new { card = "prueba" }, order_id = "ana@example.com" };
        Assert.Equal(HttpStatusCode.OK, (await webhook.PostAsJsonAsync(ruta, new { type = "charge.succeeded", transaction = inesperados })).StatusCode);
        Assert.Equal("{}", (await c.QuerySingleAsync<(string Tipo, string Cuerpo)>(consulta, new { id = otro })).Cuerpo);
    }

    /// <summary>#642: cinco SPEI a la vez (cada uno con su Idempotency-Key) dejan una sola CLABE viva.</summary>
    [Fact]
    public async Task Rf_Pag_03_SpeiEnParaleloDejaUnaSolaReferencia()
    {
        var (ca, folio, _) = await TramitePorPagar();
        var respuestas = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            Pagar(ca, $"/api/v1/tramites/{folio}/pagos", Nueva(), new { metodo = "bank_account" })));
        Assert.All(respuestas, r => Assert.True(r.Item1 == HttpStatusCode.Created, r.Item2.ToString()));
        Assert.Single(respuestas.Select(r => r.Item2.GetProperty("openpay_id").GetString()).Distinct());
    }

    /// <summary>
    /// #642: al pagar con tarjeta se cancelan en local las referencias SPEI/tienda abiertas de la orden; si después
    /// Openpay confirma un pago tardío sobre una de ellas, pasa a <c>completed</c> como cobro duplicado sin volver a
    /// abonar el predial ni emitir un segundo recibo.
    /// </summary>
    [Fact]
    public async Task Rf_Pag_03_PagarConTarjetaCancelaReferenciasAbiertasYPagoTardioEsDiscrepancia()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        using var _ = ca;
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(predioId);
        var historial = await Escenario.Escalar<long>(
            """
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base)
            VALUES (@predioId, extract(year FROM current_date)::smallint, 1, 100) RETURNING historial_id
            """,
            new { predioId });
        var (_, tramite) = await Post(ca, $"/api/v1/predios/{predio}/predial/pago", new { cuantos = 1 });
        var folio = tramite.GetProperty("folio").GetString()!;
        var ruta = $"/api/v1/tramites/{folio}/pagos";

        var (stSpei, spei) = await Pagar(ca, ruta, Nueva(), new { metodo = "bank_account" });
        var (stTienda, tienda) = await Pagar(ca, ruta, Nueva(), new { metodo = "store" });
        var (stTarjeta, tarjeta) = await Pagar(ca, ruta, Nueva(), new { metodo = "card", source_id = "token-prueba", device_session_id = "sesion-prueba" });
        Assert.Equal(HttpStatusCode.Created, stSpei);
        Assert.Equal(HttpStatusCode.Created, stTienda);
        Assert.Equal(HttpStatusCode.Created, stTarjeta);
        var speiId = spei.GetProperty("openpay_id").GetString()!;
        var tiendaId = tienda.GetProperty("openpay_id").GetString()!;
        var tarjetaId = tarjeta.GetProperty("openpay_id").GetString()!;

        var ctx = Contexto.Sistema();
        Falsa.FijarEstado(tarjetaId, EstadoCargo.Completed);
        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Completed), await Pagos.ConciliarCargo(ctx, tarjetaId, CancellationToken.None));

        await using var bd = Dueno();
        Assert.Equal("cancelled", await bd.ExecuteScalarAsync<string>("SELECT estado::text FROM pagos.pago WHERE openpay_id = @id", new { id = speiId }));
        Assert.Equal("cancelled", await bd.ExecuteScalarAsync<string>("SELECT estado::text FROM pagos.pago WHERE openpay_id = @id", new { id = tiendaId }));
        Assert.Equal(0, await bd.ExecuteScalarAsync<int>(
            """
            SELECT count(*) FROM pagos.pago p
              JOIN pagos.orden_pago o USING (orden_pago_id)
              JOIN tramites.tramite t USING (tramite_id)
             WHERE t.folio = @folio AND p.estado IN ('in_progress', 'charge_pending')
            """,
            new { folio }));
        Assert.True(await bd.ExecuteScalarAsync<bool>(
            "SELECT pagado = 100 AND saldo = 0 AND fecha_pago IS NOT NULL FROM padron.historial_predial WHERE historial_id = @historial",
            new { historial }));
        Assert.Equal(1, await RecibosEncolados(folio));

        // Pago tardío en Openpay sobre la referencia SPEI que ya habíamos cerrado localmente.
        Falsa.FijarEstado(speiId, EstadoCargo.Completed);
        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Completed), await Pagos.ConciliarCargo(ctx, speiId, CancellationToken.None));

        Assert.Equal("completed", await bd.ExecuteScalarAsync<string>("SELECT estado::text FROM pagos.pago WHERE openpay_id = @id", new { id = speiId }));
        var discrepancias = await Discrepancias(folio);
        Assert.True(discrepancias.ContainsKey(speiId));
        Assert.StartsWith("Cobro duplicado", discrepancias[speiId], StringComparison.Ordinal);
        Assert.Equal("pagada", await bd.ExecuteScalarAsync<string>(
            "SELECT o.estado::text FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio",
            new { folio }));
        Assert.True(await bd.ExecuteScalarAsync<bool>(
            "SELECT pagado = 100 AND saldo = 0 FROM padron.historial_predial WHERE historial_id = @historial",
            new { historial }));
        Assert.Equal(1, await RecibosEncolados(folio));
    }

    /// <summary>
    /// #642: si la confirmación de tarjeta y la notificación SPEI llegan al mismo tiempo, ambas se serializan por
    /// trámite sin deadlock: el predial se abona una sola vez, se encola un solo recibo y el otro cargo sale duplicado.
    /// </summary>
    [Fact]
    public async Task Rf_Pag_05_ConcurrenciaEntreTarjetaYSpeiNoDuplicaAbonoNiRecibo()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        using var _ = ca;
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(predioId);
        var historial = await Escenario.Escalar<long>(
            """
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base)
            VALUES (@predioId, extract(year FROM current_date)::smallint, 1, 100) RETURNING historial_id
            """,
            new { predioId });
        var (_, tramite) = await Post(ca, $"/api/v1/predios/{predio}/predial/pago", new { cuantos = 1 });
        var folio = tramite.GetProperty("folio").GetString()!;
        var ruta = $"/api/v1/tramites/{folio}/pagos";

        var (_, spei) = await Pagar(ca, ruta, Nueva(), new { metodo = "bank_account" });
        var (_, tarjeta) = await Pagar(ca, ruta, Nueva(), new { metodo = "card", source_id = "token-prueba", device_session_id = "sesion-prueba" });
        var speiId = spei.GetProperty("openpay_id").GetString()!;
        var tarjetaId = tarjeta.GetProperty("openpay_id").GetString()!;

        var ctx = Contexto.Sistema();
        Falsa.FijarEstado(speiId, EstadoCargo.Completed);
        Falsa.FijarEstado(tarjetaId, EstadoCargo.Completed);
        var resultados = await Task.WhenAll(
            Pagos.ConciliarCargo(ctx, tarjetaId, CancellationToken.None),
            Pagos.ConciliarCargo(ctx, speiId, CancellationToken.None));

        Assert.All(resultados, r => Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Completed), r));
        await using var bd = Dueno();
        Assert.True(await bd.ExecuteScalarAsync<bool>(
            "SELECT pagado = 100 AND saldo = 0 FROM padron.historial_predial WHERE historial_id = @historial",
            new { historial }));
        Assert.Equal(1, await RecibosEncolados(folio));
        var discrepancias = await Discrepancias(folio);
        Assert.Single(discrepancias);
        Assert.StartsWith("Cobro duplicado", discrepancias.Values.Single(), StringComparison.Ordinal);
    }

    /// <summary>
    /// #642: en el retorno temprano de la diferencia del alta (<c>alta</c> en <c>por_autorizar</c>), pagar la orden
    /// también cancela en local las referencias SPEI y tienda que seguían abiertas.
    /// </summary>
    [Fact]
    public async Task Rf_Pag_03_DiferenciaDelAltaCancelaReferenciasAbiertasAlPagar()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        using var _ = ca;
        var persona = await Escenario.PersonaDe(a);
        await using var bd = Dueno();
        var (tramiteId, folio) = await bd.QuerySingleAsync<(long, string)>(
            """
            INSERT INTO tramites.tramite (tipo, estado, solicitante_id, titular_id, fecha_limite)
            VALUES ('alta', 'por_autorizar', @usuario, @persona, catalogo.hoy() + 15)
            RETURNING tramite_id, folio
            """,
            new { usuario = a.Valor, persona = persona.Valor });
        await bd.ExecuteAsync(
            """
            INSERT INTO pagos.orden_pago (tramite_id, order_id, monto, fecha_limite, estado)
            VALUES (@tramiteId, @orderId, 250.00, now() + interval '72 hours', 'pendiente')
            """,
            new { tramiteId, orderId = $"CAT-DIF-{Guid.CreateVersion7():N}" });

        var ruta = $"/api/v1/tramites/{folio}/pagos";
        var (stSpei, spei) = await Pagar(ca, ruta, Nueva(), new { metodo = "bank_account" });
        var (stTienda, tienda) = await Pagar(ca, ruta, Nueva(), new { metodo = "store" });
        var (stTarjeta, tarjeta) = await Pagar(ca, ruta, Nueva(), new { metodo = "card", source_id = "token-prueba", device_session_id = "sesion-prueba" });
        Assert.Equal(HttpStatusCode.Created, stSpei);
        Assert.Equal(HttpStatusCode.Created, stTienda);
        Assert.Equal(HttpStatusCode.Created, stTarjeta);
        var speiId = spei.GetProperty("openpay_id").GetString()!;
        var tiendaId = tienda.GetProperty("openpay_id").GetString()!;
        var tarjetaId = tarjeta.GetProperty("openpay_id").GetString()!;

        var ctx = Contexto.Sistema();
        Falsa.FijarEstado(tarjetaId, EstadoCargo.Completed);
        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Completed), await Pagos.ConciliarCargo(ctx, tarjetaId, CancellationToken.None));

        Assert.Equal("por_autorizar", await bd.ExecuteScalarAsync<string>("SELECT estado::text FROM tramites.tramite WHERE tramite_id = @tramiteId", new { tramiteId }));
        Assert.Equal("pagada", await bd.ExecuteScalarAsync<string>("SELECT estado::text FROM pagos.orden_pago WHERE tramite_id = @tramiteId", new { tramiteId }));
        Assert.Equal("cancelled", await bd.ExecuteScalarAsync<string>("SELECT estado::text FROM pagos.pago WHERE openpay_id = @id", new { id = speiId }));
        Assert.Equal("cancelled", await bd.ExecuteScalarAsync<string>("SELECT estado::text FROM pagos.pago WHERE openpay_id = @id", new { id = tiendaId }));
        Assert.Equal(0, await bd.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM pagos.pago p JOIN pagos.orden_pago o USING (orden_pago_id) WHERE o.tramite_id = @tramiteId AND p.estado IN ('in_progress', 'charge_pending')",
            new { tramiteId }));
        Assert.Equal(1, await RecibosEncolados(folio));
    }

    [Fact]
    public async Task Rf_Pag_05_ConciliacionAvanzaYNuncaRetrocede()
    {
        var (ca, folio, _) = await TramitePorPagar();
        var (_, spei) = await Pagar(ca, $"/api/v1/tramites/{folio}/pagos", Nueva(), new { metodo = "bank_account" });
        var id = spei.GetProperty("openpay_id").GetString()!;
        using var webhook = Webhook(Buena());
        var ruta = U("/api/v1/openpay/webhook");
        var aviso = new { type = "charge.succeeded", transaction = new { id, status = "completed", amount = 1 } };
        Assert.Equal(HttpStatusCode.OK, (await webhook.PostAsJsonAsync(ruta, aviso)).StatusCode);
        var ctx = Contexto.Sistema();
        Assert.IsType<Conciliacion.SinCambio>(await Pagos.ConciliarCargo(ctx, id, CancellationToken.None));
        Assert.Equal(0, await RecibosEncolados(folio)); // el proveedor sigue reportando pendiente.
        Falsa.FijarEstado(id, EstadoCargo.Completed);
        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Completed), await Pagos.ConciliarCargo(ctx, id, CancellationToken.None));
        Assert.Equal(HttpStatusCode.OK, (await webhook.PostAsJsonAsync(ruta, aviso)).StatusCode);
        Assert.Equal((1L, 1L, 1L), (await Eventos(id), await Trabajos(id), await RecibosEncolados(folio)));
        Assert.Equal("pagada", await Dueno().ExecuteScalarAsync<string>(
            "SELECT o.estado::text FROM pagos.orden_pago o JOIN pagos.pago p USING (orden_pago_id) WHERE p.openpay_id = @id", new { id }));
        // Openpay "regresa" a in_progress (evento viejo): el pago no retrocede.
        Falsa.FijarEstado(id, EstadoCargo.InProgress);
        Assert.IsType<Conciliacion.Ignorado>(await Pagos.ConciliarCargo(ctx, id, CancellationToken.None));
        Assert.Equal("completed", await Dueno().ExecuteScalarAsync<string>("SELECT estado::text FROM pagos.pago WHERE openpay_id = @id", new { id }));
    }

    [Fact]
    public async Task Rf_Pag_07_ConciliacionYDiscrepancias()
    {
        var (ca, folio, _) = await TramitePorPagar();
        var pagos = $"/api/v1/tramites/{folio}/pagos";
        var (_, spei) = await Pagar(ca, pagos, Nueva(), new { metodo = "bank_account" });
        var id = spei.GetProperty("openpay_id").GetString()!;
        var duplicado = await SembrarCargoHistorico(id);
        var (caja, _) = await Escenario.ClienteCon(api, Rol.Director);
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (adm, _) = await Escenario.ClienteCon(api, Rol.Administrador);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(adm, "/api/v1/pagos/conciliacion")).Item1); // ADM no toca dinero
        var (e, r) = await Get(caja, "/api/v1/pagos/conciliacion");
        Assert.Equal(HttpStatusCode.OK, e);
        Assert.True(r.GetProperty("cargos_abiertos").GetInt64() >= 2);
        var (e2, corrida) = await Post(caja, "/api/v1/pagos/conciliacion");
        Assert.Equal(HttpStatusCode.OK, e2);
        Assert.True(corrida.GetProperty("cargos_por_consultar").GetInt32() >= 2);
        Assert.Equal(1L, await Trabajos(id));
        Assert.Equal(1L, await Trabajos(duplicado));

        // Los dos se pagan: el primero cubre la orden; el segundo es cobro duplicado.
        var consultar = new ManejadorConsultarCargo(Pagos);
        foreach (var cargo in new[] { id, duplicado })
        {
            Assert.True(Falsa.FijarEstado(cargo, EstadoCargo.Completed));
            await consultar.Ejecutar(new ConsultarCargo(cargo), CancellationToken.None);
        }
        Assert.Equal(1, await RecibosEncolados(folio));
        Assert.Equal("pagado", (await Get(ca, $"/api/v1/tramites/{folio}")).Item2.GetProperty("estado").GetString()); // la cédula pagada sigue con el Gestor (G7)
        (_, r) = await Get(caja, "/api/v1/pagos/conciliacion");
        var d = r.GetProperty("discrepancias").EnumerateArray().Single(x => x.GetProperty("openpay_id").GetString() == duplicado);
        Assert.StartsWith("Cobro duplicado", d.GetProperty("motivo").GetString(), StringComparison.Ordinal);
        Assert.Equal(folio, d.GetProperty("folio").GetString());
        Assert.DoesNotContain(r.GetProperty("discrepancias").EnumerateArray(), x => x.GetProperty("openpay_id").GetString() == spei.GetProperty("openpay_id").GetString());

        var resolucion = $"/api/v1/pagos/{d.GetProperty("pago_id").GetInt64()}/resolucion";
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(caja, resolucion, new { acepta = true, nota = "ok" })).Item1);
        // Sin propuesta no se decide; el Gestor propone y no decide; el Director puede devolverla.
        var propuesta = $"/api/v1/pagos/{d.GetProperty("pago_id").GetInt64()}/propuesta";
        Assert.Equal(HttpStatusCode.Conflict, (await Post(caja, resolucion, new { acepta = true, nota = "Va de una vez" })).Item1);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ges, resolucion, new { acepta = true, nota = "Yo lo resuelvo" })).Item1);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(caja, propuesta, new { nota = "Lo propongo yo" })).Item1); // solo GES propone
        Assert.Equal(HttpStatusCode.NoContent, (await Post(ges, propuesta, new { nota = "Devolver en el panel" })).Item1);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(caja, resolucion, new { acepta = false, nota = "Falta el comprobante" })).Item1);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(ges, propuesta, new { nota = "Devuelto en el panel de Openpay" })).Item1);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ges, resolucion, new { acepta = true, nota = "Devuelto en el panel" })).Item1);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(caja, resolucion, new { acepta = true, nota = "Devuelto en el panel de Openpay" })).Item1);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(caja, resolucion, new { acepta = true, nota = "Devuelto en el panel de Openpay" })).Item1); // ya no está abierta
    }

    [Theory]
    [InlineData("bank_account", false)]
    [InlineData("store", true)]
    public async Task Rf_Pag_07_CobroTardioQuedaComoDiscrepancia(string metodo, bool renovar)
    {
        var (ca, folio, _) = await TramitePorPagar();
        var pagos = $"/api/v1/tramites/{folio}/pagos";
        var (e, cargo) = await Pagar(ca, pagos, Nueva(), new { metodo });
        Assert.Equal(HttpStatusCode.Created, e);
        var id = cargo.GetProperty("openpay_id").GetString()!;
        var (reintento, mismaReferencia) = await Pagar(ca, pagos, Nueva(), new { metodo });
        Assert.Equal((HttpStatusCode.Created, id, cargo.GetProperty("referencia").GetString()),
            (reintento, mismaReferencia.GetProperty("openpay_id").GetString(), mismaReferencia.GetProperty("referencia").GetString()));
        await Escenario.Sql("""
            UPDATE pagos.orden_pago SET fecha_limite = now() - interval '1 hour', estado = 'expirada'
             WHERE orden_pago_id = (SELECT orden_pago_id FROM pagos.pago WHERE openpay_id = @id)
            """, new { id });
        if (renovar)
        {
            var (estado, nuevo) = await Pagar(ca, pagos, Nueva(), new { metodo });
            Assert.Equal(HttpStatusCode.Created, estado);
            Assert.NotEqual(id, nuevo.GetProperty("openpay_id").GetString());
        }

        Assert.True(Falsa.FijarEstado(id, EstadoCargo.Completed));
        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Completed), await Pagos.ConciliarCargo(Contexto.Sistema(), id, CancellationToken.None));
        Assert.IsType<Conciliacion.SinCambio>(await Pagos.ConciliarCargo(Contexto.Sistema(), id, CancellationToken.None));
        Assert.Equal("Cobro sobre una orden expirada", (await Discrepancias(folio))[id]);
        Assert.Equal("por_pagar", (await Get(ca, $"/api/v1/tramites/{folio}")).Item2.GetProperty("estado").GetString());
        Assert.Equal(0, await RecibosEncolados(folio));
    }

    [Fact]
    public async Task Rf_Pag_07_SoloCuentanMontosCorrectosSinResolverParaDetectarDuplicados()
    {
        var (ca, folio, _) = await TramitePorPagar();
        var pagos = $"/api/v1/tramites/{folio}/pagos";
        var (_, primero) = await Pagar(ca, pagos, Nueva(), new { metodo = "bank_account" });
        var incorrecto = primero.GetProperty("openpay_id").GetString()!;
        Falsa.Sembrar(Nueva(), new CargoPasarela(incorrecto, EstadoCargo.Completed, Dinero.Nuevo(1)));
        Assert.Equal(new Conciliacion.Avanzo(EstadoCargo.Completed), await Pagos.ConciliarCargo(Contexto.Sistema(), incorrecto, CancellationToken.None));

        var (e, segundo) = await Pagar(ca, pagos, Nueva(), new { metodo = "bank_account" });
        Assert.Equal(HttpStatusCode.Created, e);
        var correcto = segundo.GetProperty("openpay_id").GetString()!;
        Assert.True(Falsa.FijarEstado(correcto, EstadoCargo.Completed));
        await Pagos.ConciliarCargo(Contexto.Sistema(), correcto, CancellationToken.None);

        var duplicado = await SembrarCargoHistorico(correcto);
        Assert.True(Falsa.FijarEstado(duplicado, EstadoCargo.Completed));
        await Pagos.ConciliarCargo(Contexto.Sistema(), duplicado, CancellationToken.None);
        var discrepancias = await Discrepancias(folio);
        Assert.Equal("El monto cobrado no coincide con la orden", discrepancias[incorrecto]);
        Assert.StartsWith("Cobro duplicado", discrepancias[duplicado], StringComparison.Ordinal);
        Assert.False(discrepancias.ContainsKey(correcto));

        var (_, director) = await Escenario.ClienteCon(api, Rol.Director);
        await Escenario.Sql("""
            UPDATE pagos.pago SET resuelto_en = now(), resuelto_por = @por, nota_resolucion = 'Devuelto en Openpay',
                                  completado_en = now() - interval '1 day'
             WHERE openpay_id = @duplicado
            """, new { por = director.Valor, duplicado });
        Assert.Equal(incorrecto, Assert.Single(await Discrepancias(folio)).Key);
        Assert.Equal(1, await RecibosEncolados(folio));
    }

    private async Task<string> SembrarCargoHistorico(string cargoDeLaOrden)
    {
        var id = $"tr{Guid.CreateVersion7():N}";
        await using var c = Dueno();
        var monto = await c.ExecuteScalarAsync<decimal>(
            """
            INSERT INTO pagos.pago (orden_pago_id, openpay_id, metodo, monto)
            SELECT orden_pago_id, @id, 'store', monto
              FROM pagos.pago WHERE openpay_id = @cargoDeLaOrden
            RETURNING monto
            """, new { cargoDeLaOrden, id });
        Falsa.Sembrar(Nueva(), new CargoPasarela(id, EstadoCargo.InProgress, Dinero.Nuevo(monto)));
        return id;
    }

    private static async Task<Dictionary<string, string>> Discrepancias(string folio)
    {
        await using var c = Dueno();
        var filas = await c.QueryAsync<(string Id, string Motivo)>(
            "SELECT openpay_id, motivo FROM pagos.v_discrepancia WHERE folio = @folio", new { folio });
        return filas.ToDictionary(d => d.Id, d => d.Motivo, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Rf_Pag_07_RecuperaLaRespuestaPerdidaYDetectaLaDevolucionDeUnCargoAntiguo()
    {
        using var fixture = new RespuestaPerdidaOpenpay();
        var openpay = Openpay.Nuevo($"https://{Openpay.HostSandbox}", "comercioficticio", "llave-ficticia", NullLogger.Instance, fixture);
        using var app = api.WithWebHostBuilder(host => host.ConfigureServices(s => s.AddSingleton<IPasarelaPago>(openpay)));
        var (cliente, folio, predioId) = await TramitePorPagar();
        using var escenario = cliente;
        using var ciudadano = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        ciudadano.DefaultRequestHeaders.Add("Cookie", escenario.DefaultRequestHeaders.GetValues("Cookie"));
        await Escenario.AsignarClave(predioId);
        var ruta = $"/api/v1/tramites/{folio}";
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Pagar(ciudadano, $"{ruta}/pagos", Nueva(), new { metodo = "bank_account" })).Item1);
        Assert.NotNull(fixture.Cargo);
        Assert.Equal(HttpStatusCode.Conflict, (await Pagar(ciudadano, $"{ruta}/pagos", Nueva(), new { metodo = "store" })).Item1);
        Assert.Equal(1, fixture.Envios);
        var servicio = app.Services.GetRequiredService<ServicioPagos>();
        var ctx = Contexto.Sistema();
        var ct = CancellationToken.None;
        using var webhook = Webhook(Buena());
        Assert.Equal(HttpStatusCode.OK, (await Post(webhook, "/api/v1/openpay/webhook", new
        {
            type = "charge.succeeded",
            transaction = new { id = fixture.Id },
        })).Item1);
        Assert.IsType<Conciliacion.PagoDesconocido>(await servicio.ConciliarCargo(ctx, fixture.Id, ct));
        Assert.Empty((await Get(ciudadano, $"{ruta}/pago")).Item2.GetProperty("cargos").EnumerateArray());

        var corrida = new ManejadorConciliar(servicio);
        await corrida.Ejecutar(new Conciliar(), ct);
        await corrida.Ejecutar(new Conciliar(), ct);
        Assert.Equal("pagado", (await Get(ciudadano, ruta)).Item2.GetProperty("estado").GetString());
        var cargo = Assert.Single((await Get(ciudadano, $"{ruta}/pago")).Item2.GetProperty("cargos").EnumerateArray());
        Assert.Equal(fixture.Id, cargo.GetProperty("openpay_id").GetString());
        Assert.Equal(1, await RecibosEncolados(folio));
        await using var c = Dueno();
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT count(*) FROM pagos.pago WHERE openpay_id = 'trcomercioajeno'"));
        var pagoId = new PagoId(await c.ExecuteScalarAsync<long>("SELECT pago_id FROM pagos.pago WHERE openpay_id = @id", new { id = fixture.Id }));
        var (emisor, _) = await EmisorDePrueba(app.Services);
        var recibo = await emisor.Emitir(pagoId);
        Assert.Equal(recibo, await emisor.Emitir(pagoId));
        var (estado, recibos) = await Get(ciudadano, $"{ruta}/recibos");
        Assert.Equal(HttpStatusCode.OK, estado);
        Assert.Equal(recibo.Folio, Assert.Single(recibos.EnumerateArray()).GetProperty("folio").GetString());

        fixture.DevolverCargoAntiguo();
        await corrida.Ejecutar(new Conciliar(), ct);
        Assert.False(fixture.CargoEnElListado);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>(
            """
            SELECT count(*) FROM auditoria.cola_trabajo
             WHERE tipo = 'consultar_cargo' AND terminado_en IS NULL AND payload->>'openpay_id' = @id
            """, new { id = fixture.Id }));
        await new ManejadorConsultarCargo(servicio).Ejecutar(new ConsultarCargo(fixture.Id), ct);
        await corrida.Ejecutar(new Conciliar(), ct);
        Assert.Equal("refunded", (await Get(ciudadano, $"{ruta}/pago")).Item2.GetProperty("cargos")[0].GetProperty("estado").GetString());
        var (director, _) = await Escenario.ClienteCon(api, Rol.Director);
        using var personal = director;
        var (estadoReporte, reporte) = await Get(personal, "/api/v1/pagos/conciliacion");
        Assert.Equal(HttpStatusCode.OK, estadoReporte);
        var devolucion = Assert.Single(reporte.GetProperty("discrepancias").EnumerateArray(),
            d => d.GetProperty("openpay_id").GetString() == fixture.Id);
        Assert.Equal("Cargo devuelto en Openpay", devolucion.GetProperty("motivo").GetString());
        // #643: el recibo de un cargo devuelto ya no vale.
        var cancelado = Assert.Single((await Get(ciudadano, $"{ruta}/recibos")).Item2.EnumerateArray());
        Assert.Equal((recibo.Folio, "cancelado"), (cancelado.GetProperty("folio").GetString(), cancelado.GetProperty("estado").GetString()));
    }

    private sealed class RespuestaPerdidaOpenpay : HttpMessageHandler
    {
        public string Id { get; } = $"tr{Guid.CreateVersion7():N}";
        public JsonObject? Cargo { get; private set; }
        public bool CargoEnElListado { get; private set; }
        public int Envios { get; private set; }

        public void DevolverCargoAntiguo()
        {
            var ahora = DateTimeOffset.UtcNow;
            Cargo!["creation_date"] = JsonValue.Create(ahora.AddMonths(-3));
            Cargo["refund"] = new JsonObject
            {
                ["status"] = "completed",
                ["amount"] = Cargo["amount"]!.DeepClone(),
                ["creation_date"] = JsonValue.Create(ahora),
            };
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Post)
            {
                Envios++;
                var solicitud = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!;
                Cargo = JsonNode.Parse(OpenpayPruebas.Fixture("cargo_tarjeta_completado.json"))!.AsObject();
                Cargo["id"] = Id;
                Cargo["method"] = solicitud["method"]!.DeepClone();
                Cargo["order_id"] = solicitud["order_id"]!.DeepClone();
                Cargo["amount"] = solicitud["amount"]!.DeepClone();
                Cargo["creation_date"] = JsonValue.Create(DateTimeOffset.UtcNow);
                throw new HttpRequestException("Se perdió la respuesta después de aceptar el cargo");
            }
            if (request.RequestUri!.AbsolutePath.EndsWith("/charges", StringComparison.Ordinal))
            {
                var consulta = QueryHelpers.ParseQuery(request.RequestUri.Query);
                if (consulta.TryGetValue("order_id", out var orden))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(Cargo?["order_id"]?.ToString() == orden.ToString() ? new[] { Cargo } : []),
                    };
                }
                var desde = DateOnly.ParseExact(consulta["creation[gte]"].ToString(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                var fecha = Cargo!["creation_date"]!.GetValue<DateTimeOffset>().ToOffset(TimeSpan.FromHours(-6));
                CargoEnElListado = DateOnly.FromDateTime(fecha.DateTime) >= desde;
                var ajeno = Cargo.DeepClone();
                ajeno["id"] = "trcomercioajeno";
                ajeno["order_id"] = "orden-ajena";
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(CargoEnElListado ? new[] { ajeno, Cargo } : []),
                };
            }
            if (request.RequestUri.AbsolutePath.EndsWith($"/charges/{Id}", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Cargo) };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = JsonContent.Create(new { http_code = 404, error_code = 1005, category = "request" }),
            };
        }
    }

    [Theory]
    [InlineData("preparado", false)]
    [InlineData("enviado", true)]
    public async Task Issue1038_InterrupcionAntesDelEnvio(string estado, bool conservaBloqueo)
    {
        var (ca, folio, _) = await TramitePorPagar();
        using var ciudadano = ca;
        var (referencia, _) = await Pagar(ciudadano, $"/api/v1/tramites/{folio}/pagos", Nueva(), new { metodo = "bank_account" });
        Assert.Equal(HttpStatusCode.Created, referencia);
        var ordenPerdida = Nueva();
        await Escenario.Sql("""
            INSERT INTO pagos.intento_cargo (order_id, orden_pago_id, tramite_id, metodo, estado)
            SELECT @ordenPerdida, o.orden_pago_id, t.tramite_id, 'card', @estado
              FROM tramites.tramite t JOIN pagos.orden_pago o USING (tramite_id) WHERE t.folio = @folio
            """, new { folio, ordenPerdida, estado });

        var ruta = $"/api/v1/tramites/{folio}/pagos";
        var (consulta, detalle) = await Post(ciudadano, $"{ruta}/verificar-intento");
        Assert.Equal(HttpStatusCode.OK, consulta);
        var (cobro, _) = await Pagar(ciudadano, ruta, Nueva(), Tarjeta("nuevo"));
        Assert.Equal(conservaBloqueo ? HttpStatusCode.Conflict : HttpStatusCode.Created, cobro);
        if (conservaBloqueo)
        {
            Assert.True(detalle.GetProperty("verificacion_pendiente").GetBoolean());
            var (operador, _) = await Escenario.ClienteCon(api, Rol.Director);
            using var director = operador;
            var reporte = (await Get(director, "/api/v1/pagos/conciliacion")).Item2;
            Assert.Contains(reporte.GetProperty("intentos_en_revision").EnumerateArray(),
                intento => intento.GetProperty("order_id").GetString() == ordenPerdida);
        }
        await using var db = Dueno();
        Assert.Equal(conservaBloqueo ? "revision" : "no_enviado", await db.ExecuteScalarAsync<string>(
            "SELECT estado FROM pagos.intento_cargo WHERE order_id = @ordenPerdida", new { ordenPerdida }));
        Assert.Equal(0, await RecibosEncolados(folio));
    }

    [Fact]
    public async Task Issue1038_RechazoDefinitivoUsaNuevoIdentificadorYVerifica3ds()
    {
        var (ca, folio, _) = await TramitePorPagar();
        using var ciudadano = ca;
        var ruta = $"/api/v1/tramites/{folio}";
        var registro = new PasarelaRecuperacion { CodigoRechazo = 3003 };
        using var app = api.WithWebHostBuilder(host => host.ConfigureServices(s => s.AddSingleton<IPasarelaPago>(registro)));
        using var cliente = ClienteDe(app, ciudadano);
        var (rechazo, problema) = await Pagar(cliente, $"{ruta}/pagos", Nueva(), Tarjeta("uno"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rechazo);
        Assert.Equal("La tarjeta no tiene fondos suficientes.", problema.GetProperty("campos").GetProperty("tarjeta").GetString());
        Assert.DoesNotContain("fraud_rules", problema.GetRawText(), StringComparison.Ordinal);

        var ordenRechazada = registro.OrderId;
        registro.CodigoRechazo = null;
        registro.EstadoInicial = EstadoCargo.ChargePending;
        Assert.Equal(HttpStatusCode.Created, (await Pagar(cliente, $"{ruta}/pagos", Nueva(), Tarjeta("dos"))).Item1);
        Assert.NotEqual(ordenRechazada, registro.OrderId);
        Assert.Equal(HttpStatusCode.Conflict, (await Pagar(cliente, $"{ruta}/pagos", Nueva(), Tarjeta("tres"))).Item1);
        var verificar = $"{ruta}/pagos/{registro.Cargo!.OpenpayId}/verificar";
        var (_, pendiente) = await Post(cliente, verificar);
        Assert.Equal("charge_pending", pendiente.GetProperty("cargos")[0].GetProperty("estado").GetString());
        registro.Cargo = registro.Cargo with { Estado = EstadoCargo.Failed, ErrorCode = 2010 };
        var (_, fallido) = await Post(cliente, verificar);
        Assert.Equal("La autenticación 3D Secure no se completó.", fallido.GetProperty("cargos")[0].GetProperty("motivo_rechazo").GetString());
        Assert.Equal("pendiente", fallido.GetProperty("orden").GetProperty("estado").GetString());
        Assert.Equal(0, await RecibosEncolados(folio));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Issue1038_RecuperacionConcurrenteNoVuelveACobrar(bool ordenRepetida)
    {
        var (ca, folio, predio) = await TramitePorPagar();
        using var ciudadano = ca;
        await Escenario.AsignarClave(predio);
        var ruta = $"/api/v1/tramites/{folio}/pagos";
        var pasarela = new PasarelaRecuperacion { Interrumpir = true, OrdenRepetida = ordenRepetida, EsperarEnvio = true };
        using var primeraInstancia = api.WithWebHostBuilder(host => host.ConfigureServices(s => s.AddSingleton<IPasarelaPago>(pasarela)));
        using var segundaInstancia = api.WithWebHostBuilder(host => host.ConfigureServices(s => s.AddSingleton<IPasarelaPago>(pasarela)));
        using var primera = ClienteDe(primeraInstancia, ciudadano);
        using var segunda = ClienteDe(segundaInstancia, ciudadano);
        var inicial = Pagar(primera, ruta, Nueva(), Tarjeta("uno"));
        await pasarela.Enviado.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await using var db = Dueno();
        Assert.Equal("enviado", await db.ExecuteScalarAsync<string>(
            "SELECT estado FROM pagos.intento_cargo WHERE order_id = @orderId", new { orderId = pasarela.OrderId }));
        var otraTarjeta = Pagar(segunda, ruta, Nueva(), Tarjeta("dos"));
        var otraForma = Pagar(segunda, ruta, Nueva(), new { metodo = "store" });
        pasarela.ContinuarEnvio.SetResult();
        Assert.Equal(ordenRepetida ? HttpStatusCode.Conflict : HttpStatusCode.ServiceUnavailable, (await inicial).Item1);
        Assert.All(await Task.WhenAll(otraTarjeta, otraForma), r => Assert.Equal(HttpStatusCode.Conflict, r.Item1));
        Assert.Equal(1, pasarela.Envios);
        if (ordenRepetida)
        {
            Assert.Equal(pasarela.OrderId, Assert.Single(pasarela.Busquedas));
        }
        pasarela.NoDisponible = true;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Post(primera, $"{ruta}/verificar-intento")).Item1);
        pasarela.NoDisponible = false;
        var (_, vacio) = await Post(segunda, $"{ruta}/verificar-intento");
        Assert.True(vacio.GetProperty("verificacion_pendiente").GetBoolean());
        pasarela.Visible = true;
        var recuperados = await Task.WhenAll(Post(primera, $"{ruta}/verificar-intento"), Post(segunda, $"{ruta}/verificar-intento"));
        Assert.All(recuperados, r =>
        {
            Assert.Equal(HttpStatusCode.OK, r.Item1);
            Assert.Equal("pagada", r.Item2.GetProperty("orden").GetProperty("estado").GetString());
            Assert.Single(r.Item2.GetProperty("cargos").EnumerateArray());
        });
        Assert.All(pasarela.Busquedas, id => Assert.Equal(pasarela.OrderId, id));
        Assert.Equal(1, pasarela.Envios);
        Assert.Equal(1, await RecibosEncolados(folio));
        var (emisor, _) = await EmisorDePrueba(primeraInstancia.Services);
        var pagoId = new PagoId(await db.ExecuteScalarAsync<long>("SELECT pago_id FROM pagos.pago WHERE openpay_id = @id",
            new { id = pasarela.Cargo!.OpenpayId }));
        Assert.Equal(await emisor.Emitir(pagoId), await emisor.Emitir(pagoId));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT count(*) FROM pagos.recibo_oficial WHERE pago_id = @pagoId",
            new { pagoId = pagoId.Valor }));
    }

    [Fact]
    public async Task Issue1038_OrdenRepetidaRecuperaCriterioDeOpenpayYRespetaLaMismaClave()
    {
        var (ca, folio, predio) = await TramitePorPagar();
        using var ciudadano = ca;
        await Escenario.AsignarClave(predio);
        var ruta = $"/api/v1/tramites/{folio}/pagos";
        var pasarela = new PasarelaRecuperacion { OrdenRepetida = true, Visible = true };
        using var app = api.WithWebHostBuilder(host => host.ConfigureServices(s => s.AddSingleton<IPasarelaPago>(pasarela)));
        using var cliente = ClienteDe(app, ciudadano);
        var clave = Nueva();
        var solicitud = Tarjeta("token-efimero");
        var (estado, cargo) = await Pagar(cliente, ruta, clave, solicitud);
        Assert.Equal(HttpStatusCode.Created, estado);
        var (estadoReintento, cargoReintento) = await Pagar(cliente, ruta, clave, solicitud);
        Assert.Equal(HttpStatusCode.Created, estadoReintento);
        Assert.Equal(cargo.GetProperty("openpay_id").GetString(), cargoReintento.GetProperty("openpay_id").GetString());
        Assert.Equal(pasarela.OrderId, Assert.Single(pasarela.Busquedas));
        Assert.Equal(1, pasarela.Envios);
        Assert.Equal(1, await RecibosEncolados(folio));
    }

    [Fact]
    public async Task Issue1038_FalloLocalLiberaElIntentoYUnaRespuestaPerdidaConservaElBloqueo()
    {
        var (ca, folio, _) = await TramitePorPagar();
        using var ciudadano = ca;
        var ruta = $"/api/v1/tramites/{folio}/pagos";
        using var configuracionInvalida = api.WithWebHostBuilder(host => host.ConfigureServices(s =>
            s.AddSingleton<IPasarelaPago>(new PasarelaNoConfigurada("configuración local"))));
        using var clienteLocal = ClienteDe(configuracionInvalida, ciudadano);
        var (estadoLocal, errorLocal) = await Pagar(clienteLocal, ruta, Nueva(), Tarjeta("local"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, estadoLocal);
        Assert.Equal("cargo-no-enviado", errorLocal.GetProperty("type").GetString());

        var pasarela = new PasarelaRecuperacion { Interrumpir = true };
        using var otraInstancia = api.WithWebHostBuilder(host => host.ConfigureServices(s => s.AddSingleton<IPasarelaPago>(pasarela)));
        using var clienteRemoto = ClienteDe(otraInstancia, ciudadano);
        var (estadoRemoto, errorRemoto) = await Pagar(clienteRemoto, ruta, Nueva(), Tarjeta("remoto"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, estadoRemoto);
        Assert.Equal("resultado-pago-desconocido", errorRemoto.GetProperty("type").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Pagar(clienteLocal, ruta, Nueva(), new { metodo = "store" })).Item1);
        Assert.Equal(1, pasarela.Envios);
        await using var db = Dueno();
        Assert.Equal(new[] { "no_enviado", "revision" }, (await db.QueryAsync<string>(
            """
            SELECT i.estado FROM pagos.intento_cargo i JOIN tramites.tramite t USING (tramite_id)
             WHERE t.folio = @folio ORDER BY i.creado_en
            """, new { folio })).ToArray());
    }

    [Theory]
    [InlineData("card")]
    [InlineData("bank_account")]
    [InlineData("store")]
    public async Task Issue1038_RetornoAutomaticoSoloVerificaTarjetaYPermiteRetomar3ds(string metodo)
    {
        var (ca, folio, _) = await TramitePorPagar();
        using var ciudadano = ca;
        const string url = "https://sandbox-api.openpay.mx/v1/comercio/charges/trprueba/redirect";
        var esTarjeta = metodo == "card";
        var pasarela = new PasarelaRecuperacion { EstadoInicial = esTarjeta ? EstadoCargo.ChargePending : EstadoCargo.InProgress };
        using var app = api.WithWebHostBuilder(host => host.ConfigureServices(s => s.AddSingleton<IPasarelaPago>(pasarela)));
        using var cliente = ClienteDe(app, ciudadano);
        var ruta = $"/api/v1/tramites/{folio}";
        var (creado, cargo) = await Pagar(cliente, $"{ruta}/pagos", Nueva(), esTarjeta ? Tarjeta("prueba") : new { metodo });
        Assert.Equal(HttpStatusCode.Created, creado);
        pasarela.Cargo = pasarela.Cargo! with { Url3ds = url };
        var verificar = $"{ruta}/pagos/{cargo.GetProperty("openpay_id").GetString()}/verificar";
        var (estado, pago) = await Post(cliente, $"{verificar}?retorno_3ds=true");
        Assert.Equal(esTarjeta ? HttpStatusCode.OK : HttpStatusCode.NotFound, estado);
        Assert.Equal(0, await RecibosEncolados(folio));
        if (esTarjeta)
        {
            Assert.Equal("charge_pending", pago.GetProperty("cargos")[0].GetProperty("estado").GetString());
            Assert.Equal(url, pago.GetProperty("url_3ds").GetString());
            var (_, porFolio) = await Post(cliente, $"{ruta}/pagos/verificar-intento");
            Assert.Equal(url, porFolio.GetProperty("url_3ds").GetString());
            Assert.Equal(HttpStatusCode.Conflict, (await Pagar(cliente, $"{ruta}/pagos", Nueva(), Tarjeta("otro"))).Item1);
        }
        else
        {
            var (_, antes) = await Get(cliente, $"{ruta}/pago");
            Assert.Equal("pendiente", antes.GetProperty("orden").GetProperty("estado").GetString());
            var (explicitamente, confirmado) = await Post(cliente, verificar);
            Assert.Equal(HttpStatusCode.OK, explicitamente);
            Assert.Equal("pagada", confirmado.GetProperty("orden").GetProperty("estado").GetString());
        }
        Assert.Equal(1, pasarela.Envios);
    }

    [Fact]
    public async Task Issue1038_PredialConIntentoInciertoNoPuedeCambiarFolioAunqueVenzaLaOrden()
    {
        var (ca, actor) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        using var ciudadano = ca;
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(actor));
        var (otraCuenta, otroActor) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        using var otroSolicitante = otraCuenta;
        var otraPersona = await Escenario.PersonaDe(otroActor);
        await Escenario.AsignarClave(predioId);
        await Escenario.Sql("""
            UPDATE padron.propietario_predio SET porcentaje = 50, tipo_vinculo = 'copropietario' WHERE predio_id = @predioId;
            INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje)
              VALUES (@otraPersona, @predioId, 'copropietario', 50);
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base) VALUES
              (@predioId, extract(year FROM current_date)::smallint, 1, 100),
              (@predioId, extract(year FROM current_date)::smallint, 2, 100)
            """, new { predioId, otraPersona = otraPersona.Valor });
        var rutaPredial = $"/api/v1/predios/{predio}/predial";
        var (_, tramite) = await Post(ciudadano, $"{rutaPredial}/pago", new { cuantos = 1 });
        var folio = tramite.GetProperty("folio").GetString()!;
        var rutaPago = $"/api/v1/tramites/{folio}/pagos";
        var pasarela = new PasarelaRecuperacion { Interrumpir = true, EsperarEnvio = true };
        using var app = api.WithWebHostBuilder(host => host.ConfigureServices(s => s.AddSingleton<IPasarelaPago>(pasarela)));
        using var cliente = ClienteDe(app, ciudadano);
        var envio = Pagar(cliente, rutaPago, Nueva(), Tarjeta("uno"));
        await pasarela.Enviado.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            await Escenario.Sql("""
                UPDATE pagos.orden_pago o SET estado = 'expirada'
                  FROM tramites.tramite t WHERE t.tramite_id = o.tramite_id AND t.folio = @folio
                """, new { folio });
            var cruces = await Task.WhenAll(
                Post(otroSolicitante, $"{rutaPredial}/pago", new { cuantos = 1 }),
                Post(otroSolicitante, $"{rutaPredial}/pago", new { cuantos = 2 }));
            Assert.All(cruces, r =>
            {
                Assert.Equal(HttpStatusCode.Conflict, r.Item1);
                Assert.Equal(ServicioPagos.PredialPendiente, r.Item2.GetProperty("detail").GetString());
                Assert.DoesNotContain(folio, r.Item2.GetRawText(), StringComparison.Ordinal);
            });
        }
        finally
        {
            pasarela.ContinuarEnvio.SetResult();
        }
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await envio).Item1);
        var (_, adeudo) = await Get(cliente, rutaPredial);
        Assert.False(adeudo.GetProperty("puede_cambiar_bimestres").GetBoolean());
        Assert.False(adeudo.GetProperty("orden_vencida").GetBoolean());
        var (_, mismo) = await Post(cliente, $"{rutaPredial}/pago", new { cuantos = 2 });
        Assert.Equal(folio, mismo.GetProperty("folio").GetString());

        pasarela.Visible = true;
        var (_, recuperado) = await Post(cliente, $"{rutaPago}/verificar-intento");
        Assert.True(recuperado.GetProperty("verificacion_pendiente").GetBoolean());
        Assert.Equal("completed", recuperado.GetProperty("cargos")[0].GetProperty("estado").GetString());
        Assert.Equal("expirada", recuperado.GetProperty("orden").GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Pagar(cliente, rutaPago, Nueva(), Tarjeta("dos"))).Item1);
        Assert.Equal(1, pasarela.Envios);
        Assert.Equal(0, await RecibosEncolados(folio));
    }

    private static object Tarjeta(string token) => new { metodo = "card", source_id = token, device_session_id = "dispositivo-prueba" };

    private static HttpClient ClienteDe(WebApplicationFactory<Program> app, HttpClient original)
    {
        var cliente = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        cliente.DefaultRequestHeaders.Add("Cookie", original.DefaultRequestHeaders.GetValues("Cookie"));
        return cliente;
    }

    private sealed class PasarelaRecuperacion : IPasarelaPago
    {
        public bool Interrumpir { get; init; }
        public bool OrdenRepetida { get; init; }
        public bool EsperarEnvio { get; init; }
        public TaskCompletionSource Enviado { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ContinuarEnvio { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool NoDisponible { get; set; }
        public bool Visible { get; set; }
        public int? CodigoRechazo { get; set; }
        public EstadoCargo EstadoInicial { get; set; } = EstadoCargo.Completed;
        public CargoPasarela? Cargo { get; set; }
        public string? OrderId { get; private set; }
        public int Envios { get; private set; }
        public List<string> Busquedas { get; } = [];
        private MetodoPago _metodo;

        public async Task<CargoPasarela> CrearCargo(SolicitudCargo solicitud, CancellationToken ct = default)
        {
            Envios++;
            OrderId = solicitud.OrderId;
            _metodo = solicitud.Metodo.Metodo;
            if (CodigoRechazo is { } codigo)
            {
                throw new ErrorOpenpay(402, codigo, "gateway", "fraud_rules y otros detalles internos");
            }
            Cargo = new CargoPasarela($"tr{Guid.CreateVersion7():N}", EstadoInicial, solicitud.Monto);
            if (EsperarEnvio)
            {
                Enviado.TrySetResult();
                await ContinuarEnvio.Task.WaitAsync(ct);
            }
            if (OrdenRepetida)
            {
                throw new ErrorOpenpay(409, 1006, "request", "orden ya procesada");
            }
            if (Interrumpir)
            {
                throw new HttpRequestException("Se perdió la respuesta después del envío.");
            }
            return Cargo;
        }

        public Task<CargoListado?> BuscarCargoPorOrden(string orderId, CancellationToken ct = default)
        {
            Busquedas.Add(orderId);
            if (NoDisponible)
            {
                throw new HttpRequestException("Pasarela indisponible.");
            }
            return Task.FromResult(Visible && Cargo is { } cargo && orderId == OrderId
                ? new CargoListado(orderId, _metodo, DateTimeOffset.UtcNow, cargo)
                : null);
        }

        public Task<CargoPasarela> ConsultarCargo(string openpayId, CancellationToken ct = default) =>
            Task.FromResult(Cargo ?? throw new InvalidOperationException());
        public Task<IReadOnlyList<CargoListado>> ListarCargos(DateOnly desde, DateOnly hasta, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CargoListado>>([]);
        public Task<CargoPasarela> Devolver(string openpayId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData("bank_account")]
    [InlineData("store")]
    public async Task Rf_Pag_06_DemoCompletaElPagoYEmiteUnSoloRecibo(string metodo)
    {
        using var demo = api.WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Test");
            host.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?> { ["PASARELA_COMPLETAR"] = "1" }));
        });
        var (ca, folio, predioId) = await TramitePorPagar();
        using var escenario = ca;
        using var ciudadano = demo.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        ciudadano.DefaultRequestHeaders.Add("Cookie", escenario.DefaultRequestHeaders.GetValues("Cookie"));
        await Escenario.AsignarClave(predioId);
        var ruta = $"/api/v1/tramites/{folio}";
        Assert.Equal("por_pagar", (await Get(ciudadano, ruta)).Item2.GetProperty("estado").GetString());

        var clave = Nueva();
        var (estado, cargo) = await Pagar(ciudadano, $"{ruta}/pagos", clave, new { metodo });
        Assert.Equal((HttpStatusCode.Created, "completed"), (estado, cargo.GetProperty("estado").GetString()));
        var id = cargo.GetProperty("openpay_id").GetString();
        Assert.Equal("pagado", (await Get(ciudadano, ruta)).Item2.GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Post(ciudadano, $"{ruta}/pagos/{id}/verificar")).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Post(ciudadano, $"{ruta}/pagos/{id}/verificar")).Item1);
        var (repetido, mismoCargo) = await Pagar(ciudadano, $"{ruta}/pagos", clave, new { metodo });
        Assert.Equal((HttpStatusCode.Created, id), (repetido, mismoCargo.GetProperty("openpay_id").GetString()));
        var (_, pago) = await Get(ciudadano, $"{ruta}/pago");
        Assert.Equal("pagada", pago.GetProperty("orden").GetProperty("estado").GetString());
        Assert.Single(pago.GetProperty("cargos").EnumerateArray());

        await using var c = Dueno();
        var pagoId = new PagoId(await c.ExecuteScalarAsync<long>("SELECT pago_id FROM pagos.pago WHERE openpay_id = @id", new { id }));
        Assert.Equal(1, await c.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'emitir_recibo' AND (payload ->> 'pago_id')::bigint = @id",
            new { id = pagoId.Valor }));
        var (emisor, _) = await EmisorDePrueba(demo.Services);
        var recibo = await emisor.Emitir(pagoId);
        Assert.Equal(recibo, await emisor.Emitir(pagoId));
        var (estadoRecibos, recibos) = await Get(ciudadano, $"{ruta}/recibos");
        Assert.Equal(HttpStatusCode.OK, estadoRecibos);
        Assert.Equal(recibo.Folio, Assert.Single(recibos.EnumerateArray()).GetProperty("folio").GetString());
        using var pdf = await ciudadano.GetAsync(U($"{ruta}/recibo"));
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Rf_Pag_06_ReciboFirmadoAlPagar()
    {
        var (ca, folio, predioId) = await TramitePorPagar();
        await Escenario.AsignarClave(predioId);
        var (cb, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        Assert.Equal(HttpStatusCode.NotFound, (await ca.GetAsync(U($"/api/v1/tramites/{folio}/recibo"))).StatusCode); // sin pago no hay recibo
        var (_, spei) = await Pagar(ca, $"/api/v1/tramites/{folio}/pagos", Nueva(), new { metodo = "bank_account" });
        var id = spei.GetProperty("openpay_id").GetString()!;
        Falsa.FijarEstado(id, EstadoCargo.Completed);
        await Pagos.ConciliarCargo(Contexto.Sistema(), id, CancellationToken.None);
        var (_, p) = await Get(ca, $"/api/v1/tramites/{folio}/pago");
        Assert.Equal(JsonValueKind.Null, p.GetProperty("recibo").ValueKind); // el recibo lo emite el worker

        var (emisor, firmador) = await EmisorDePrueba();
        await using var c = Dueno();
        var pagoId = new PagoId(await c.ExecuteScalarAsync<long>("SELECT pago_id FROM pagos.pago WHERE openpay_id = @id", new { id }));
        var primero = await emisor.Emitir(pagoId);
        Assert.Equal(primero, await emisor.Emitir(pagoId)); // idempotente
        Assert.StartsWith("REC-", primero.Folio, StringComparison.Ordinal);

        (_, p) = await Get(ca, $"/api/v1/tramites/{folio}/pago");
        Assert.Equal(primero.Folio, p.GetProperty("recibo").GetProperty("folio").GetString());
        var pdf = await ca.GetAsync(U($"/api/v1/tramites/{folio}/recibo"));
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        var bytes = await pdf.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(bytes[..5]), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.GetAsync(U($"/api/v1/tramites/{folio}/recibo"))).StatusCode); // ajeno

        // La firma cubre el SHA-256 del PDF y el verificador lo reconoce.
        var (cargaJson, firma) = await c.QuerySingleAsync<(string, byte[])>(
            "SELECT carga_firmada::text, firma FROM tramites.documento_emitido WHERE uuid_publico = @u", new { u = primero.Uuid });
        var carga = CargaFirmada.DesdeJson(cargaJson);
        Assert.Equal(("recibo_oficial", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes))), (carga.Tipo, carga.Sha256));
        Assert.False(string.IsNullOrWhiteSpace(carga.Clave));
        Assert.True(Ed25519.Verificar(firmador.ClavePublica, carga.Canonica(), firma));
        using var anonimo = api.CreateClient();
        var (ev, v) = await Get(anonimo, $"/api/v1/verificar/{primero.Uuid}");
        Assert.Equal((HttpStatusCode.OK, "vigente", "recibo_oficial"), (ev, v.GetProperty("resultado").GetString(), v.GetProperty("tipo").GetString()));
        Assert.Equal(JsonValueKind.Null, v.GetProperty("clave").ValueKind);
    }

    /// <summary>Llave nueva del Director (titular) y un emisor de recibos como el del worker.</summary>
    private async Task<(EmisorRecibos Emisor, LlaveLocal Firmador)> EmisorDePrueba(IServiceProvider? servicios = null)
    {
        var (_, dir) = await Escenario.ClienteCon(api, Rol.Director);
        await using var c = Dueno();
        var correo = await c.ExecuteScalarAsync<string>("SELECT correo::text FROM seguridad.usuario WHERE usuario_id = @u", new { u = dir.Valor });
        var kid = $"prueba-{Guid.CreateVersion7():N}";
        var ruta = Path.Combine(Path.GetTempPath(), $"{kid}.key");
        await LlaveLocal.Registrar(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!), ruta, kid, correo!, TextWriter.Null);
        var firmador = LlaveLocal.DesdeArchivo(ruta, kid);
        File.Delete(ruta);
        servicios ??= api.Services;
        var emisor = new EmisorRecibos(servicios.GetRequiredService<PgSistema>(), firmador, servicios.GetRequiredService<IArchivos>(),
            new Typst(NullLogger<Typst>.Instance), servicios.GetRequiredService<Configuracion>(), NullLogger<EmisorRecibos>.Instance);
        return (emisor, firmador);
    }

    /// <summary>Cédula pagada por SPEI con su recibo oficial ya emitido por el sistema.</summary>
    private async Task<(HttpClient Ciudadano, string Folio, ReciboEmitido Recibo)> TramiteConRecibo()
    {
        var (ca, folio, predioId) = await TramitePorPagar();
        await Escenario.AsignarClave(predioId);
        var (_, spei) = await Pagar(ca, $"/api/v1/tramites/{folio}/pagos", Nueva(), new { metodo = "bank_account" });
        var id = spei.GetProperty("openpay_id").GetString()!;
        Falsa.FijarEstado(id, EstadoCargo.Completed);
        await Pagos.ConciliarCargo(Contexto.Sistema(), id, CancellationToken.None);
        var (emisor, _) = await EmisorDePrueba();
        await using var c = Dueno();
        var pagoId = new PagoId(await c.ExecuteScalarAsync<long>("SELECT pago_id FROM pagos.pago WHERE openpay_id = @id", new { id }));
        return (ca, folio, await emisor.Emitir(pagoId));
    }

    [Fact]
    public async Task Rf_Pag_06_ListaYDescargaCadaReciboDelTramite()
    {
        var (ciudadano, folio, primero) = await TramiteConRecibo();
        using var ca = ciudadano;
        var ruta = $"/api/v1/tramites/{folio}/recibos";
        var archivos = api.Services.GetRequiredService<IArchivos>();
        var original = await archivos.Leer(primero.PdfLlave);
        var (estado, lista) = await Get(ca, ruta);
        Assert.Equal(HttpStatusCode.OK, estado);
        var unico = Assert.Single(lista.EnumerateArray());
        Assert.Equal(primero.Folio, unico.GetProperty("folio").GetString());
        var (administrador, _) = await Escenario.ClienteCon(api, Rol.Administrador);
        using var adm = administrador;
        var (estadoAdm, recibosAdm) = await Get(adm, ruta);
        Assert.Equal(HttpStatusCode.OK, estadoAdm);
        Assert.Equal(primero.Folio, Assert.Single(recibosAdm.EnumerateArray()).GetProperty("folio").GetString());
        using var pdfAdm = await adm.GetAsync(U($"{ruta}/{primero.Folio}/pdf"));
        Assert.Equal(HttpStatusCode.OK, pdfAdm.StatusCode);
        Assert.Equal(original, await pdfAdm.Content.ReadAsByteArrayAsync());
        Assert.Equal("vigente", unico.GetProperty("estado").GetString());
        Assert.Equal("Derechos catastrales", unico.GetProperty("tipo_recibo").GetString());
        Assert.True(unico.GetProperty("pdf_disponible").GetBoolean());
        Assert.NotEqual(default, unico.GetProperty("emitido_en").GetDateTimeOffset());

        // El ajuste puede tener su propia orden y recibo. Se simula el historial ya emitido.
        var cargo = Nueva();
        var llave = $"pruebas/{cargo}.pdf";
        var segundoPdf = Encoding.ASCII.GetBytes("%PDF-1.7\n% segundo recibo de prueba\n");
        await archivos.Guardar(llave, "application/pdf", segundoPdf);
        await using var c = Dueno();
        var fechaPago = new DateTimeOffset(2026, 11, 16, 21, 39, 3, TimeSpan.Zero);
        var segundoPago = await c.QuerySingleAsync<long>(
            """
            WITH orden AS (
                INSERT INTO pagos.orden_pago (tramite_id, order_id, monto, fecha_limite, estado)
                SELECT tramite_id, @cargo, 25, now() + interval '1 day', 'pagada'
                  FROM tramites.tramite WHERE folio = @folio RETURNING orden_pago_id
            )
            INSERT INTO pagos.pago (orden_pago_id, openpay_id, metodo, estado, monto, completado_en)
            SELECT orden_pago_id, @cargo, 'store', 'completed', 25, @fechaPago FROM orden RETURNING pago_id
            """,
            new { folio, cargo, fechaPago });
        await c.ExecuteAsync(
            """
            INSERT INTO pagos.pago (orden_pago_id, openpay_id, metodo, estado, monto, completado_en)
            SELECT orden_pago_id, @duplicado, 'card', 'completed', monto, @fechaPago + interval '1 minute'
              FROM pagos.pago WHERE pago_id = @segundoPago
            """,
            new { segundoPago, fechaPago, duplicado = Nueva() });
        var rutaPago = $"/api/v1/tramites/{folio}/pago";
        var (estadoPago, pago) = await Get(ca, rutaPago);
        Assert.Equal(HttpStatusCode.OK, estadoPago);
        Assert.Equal(primero.Folio, pago.GetProperty("recibo").GetProperty("folio").GetString());
        var confirmacion = pago.GetProperty("confirmacion");
        Assert.Equal("store", confirmacion.GetProperty("metodo").GetString());
        Assert.Equal("25.00", confirmacion.GetProperty("monto").GetString());
        Assert.Equal(fechaPago, confirmacion.GetProperty("completado_en").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, confirmacion.GetProperty("recibo").ValueKind);

        var segundo = await c.QuerySingleAsync<string>(
            """
            INSERT INTO pagos.recibo_oficial (pago_id, tipo_recibo, firma_autoridad, pdf_storage_key,
                                             cancelado_en, cancelado_por, motivo_cancelacion)
            SELECT @segundoPago, 'Derechos catastrales', 'Prueba', @llave, now(), solicitante_id, 'Cancelación de prueba'
              FROM tramites.tramite WHERE folio = @folio RETURNING folio
            """,
            new { folio, segundoPago, llave });
        var reciboConfirmado = (await Get(ca, rutaPago)).Item2.GetProperty("confirmacion").GetProperty("recibo");
        Assert.Equal(segundo, reciboConfirmado.GetProperty("folio").GetString());
        Assert.True(reciboConfirmado.GetProperty("cancelado").GetBoolean());

        (estado, lista) = await Get(ca, ruta);
        Assert.Equal(HttpStatusCode.OK, estado);
        Assert.Equal(new[] { segundo, primero.Folio }, lista.EnumerateArray().Select(r => r.GetProperty("folio").GetString()));
        Assert.Equal(new[] { "cancelado", "vigente" }, lista.EnumerateArray().Select(r => r.GetProperty("estado").GetString()));
        using var anterior = await ca.GetAsync(U($"{ruta}/{primero.Folio}/pdf"));
        using var cancelado = await ca.GetAsync(U($"{ruta}/{segundo}/pdf"));
        using var ultimo = await ca.GetAsync(U($"/api/v1/tramites/{folio}/recibo"));
        Assert.Equal(HttpStatusCode.OK, anterior.StatusCode);
        Assert.Equal(HttpStatusCode.OK, cancelado.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ultimo.StatusCode);
        Assert.Equal(original, await anterior.Content.ReadAsByteArrayAsync());
        Assert.Equal(segundoPdf, await cancelado.Content.ReadAsByteArrayAsync());
        Assert.Equal(segundoPdf, await ultimo.Content.ReadAsByteArrayAsync());
        Assert.Equal($"{segundo}.pdf", cancelado.Content.Headers.ContentDisposition?.FileName);

        var (ajeno, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        using var otroCiudadano = ajeno;
        Assert.Equal(HttpStatusCode.NotFound, (await Get(otroCiudadano, ruta)).Item1);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(otroCiudadano, $"{ruta}/{segundo}/pdf")).Item1);
        var (personal, _) = await Escenario.ClienteCon(api, Rol.Director);
        using var director = personal;
        var (cuentaSinRecibo, otroFolio, _) = await TramitePorPagar();
        using var otroTitular = cuentaSinRecibo;
        var otraRuta = $"/api/v1/tramites/{otroFolio}/recibos";
        var (vacio, recibosVacios) = await Get(otroTitular, otraRuta);
        Assert.Equal(HttpStatusCode.OK, vacio);
        Assert.Empty(recibosVacios.EnumerateArray());
        Assert.Equal(HttpStatusCode.OK, (await Get(director, otraRuta)).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Get(director, ruta)).Item1);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(director, $"{otraRuta}/{segundo}/pdf")).Item1);

        using var anonimo = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get(anonimo, ruta)).Item1);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get(anonimo, $"{ruta}/{segundo}/pdf")).Item1);

        await c.ExecuteAsync("UPDATE pagos.recibo_oficial SET pdf_storage_key = @llave WHERE folio = @segundo",
            new { llave = $"{llave}.faltante", segundo });
        (_, lista) = await Get(ca, ruta);
        Assert.False(lista[0].GetProperty("pdf_disponible").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await Get(ca, $"{ruta}/{segundo}/pdf")).Item1);
    }

    [Fact]
    public async Task Rf_Pag_07_GestorPideYDirectorCancelaElRecibo()
    {
        var (ca, folio, recibo) = await TramiteConRecibo();
        var (caja, cajero) = await Escenario.ClienteCon(api, Rol.Director);
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var ruta = $"/api/v1/recibos-oficiales/{recibo.Folio}";
        var pedir = $"{ruta}/solicitud-cancelacion";
        var cancelar = $"{ruta}/cancelar";
        const string final = "Cobro duplicado; se devolvió en Openpay · Autorizado: Procede";
        const string motivo = "Cobro duplicado; se devolvió en Openpay";
        await using var c = Dueno();
        const string sqlTramite = "SELECT estado::text FROM tramites.tramite WHERE folio = @folio";
        var tramiteAntes = await c.ExecuteScalarAsync<string>(sqlTramite, new { folio });

        // GES pide y DIR decide (ERS §14.1); los demás ni consultan.
        foreach (var rol in new[] { Rol.Ciudadano, Rol.Moral, Rol.Administrador })
        {
            var (h, _) = await Escenario.ClienteCon(api, rol);
            Assert.Equal(HttpStatusCode.Forbidden, (await Get(h, ruta)).Item1);
            Assert.Equal(HttpStatusCode.Forbidden, (await Post(h, cancelar, new { autoriza = true, motivo })).Item1);
            Assert.Equal(HttpStatusCode.Forbidden, (await Post(h, pedir, new { motivo })).Item1);
        }
        using var anonimo = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get(anonimo, ruta)).Item1);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(anonimo, cancelar, new { autoriza = true, motivo })).Item1);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(caja, "/api/v1/recibos-oficiales/REC-1900-0000000")).Item1);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(caja, "/api/v1/recibos-oficiales/REC-1900-0000000/cancelar", new { autoriza = true, motivo })).Item1);

        var (e, r) = await Get(caja, ruta);
        Assert.Equal((HttpStatusCode.OK, "vigente", folio, "969.98"),
            (e, r.GetProperty("estado").GetString(), r.GetProperty("folio_tramite").GetString(), r.GetProperty("monto").GetString()));

        // Justificación obligatoria SIEMPRE (§4.2): sin ella no se cancela nada.
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ges, cancelar, new { autoriza = true, motivo })).Item1);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(caja, pedir, new { motivo })).Item1);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(caja, cancelar, new { autoriza = true, motivo })).Item1); // nadie lo ha pedido
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(ges, pedir, new { motivo = "no" })).Item1);
        // Rechazada, el recibo sigue vigente y se puede volver a pedir.
        Assert.Equal(HttpStatusCode.OK, (await Post(ges, pedir, new { motivo = "Me equivoqué de recibo" })).Item1);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ges, pedir, new { motivo })).Item1);
        var (_, rechazado) = await Post(caja, cancelar, new { autoriza = false, motivo = "No procede" });
        Assert.Equal(("vigente", JsonValueKind.Null), (rechazado.GetProperty("estado").GetString(), rechazado.GetProperty("cancelacion_pedida").ValueKind));
        Assert.Equal(HttpStatusCode.OK, (await Post(ges, pedir, new { motivo = $"  {motivo} " })).Item1);
        Assert.Contains(recibo.Folio, (await Get(caja, "/api/v1/pagos/conciliacion")).Item2.GetProperty("cancelaciones").EnumerateArray().Select(x => x.GetString()));
        var (e422, problema) = await Post(caja, cancelar, new { autoriza = true, motivo = "  no  " });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e422);
        Assert.True(problema.GetProperty("campos").TryGetProperty("motivo", out _));
        Assert.Equal("vigente", (await Get(caja, ruta)).Item2.GetProperty("estado").GetString());

        var (e200, cancelado) = await Post(caja, cancelar, new { autoriza = true, motivo = " Procede " });
        Assert.Equal((HttpStatusCode.OK, "cancelado", final),
            (e200, cancelado.GetProperty("estado").GetString(), cancelado.GetProperty("motivo_cancelacion").GetString()));
        Assert.Equal(JsonValueKind.String, cancelado.GetProperty("cancelado_en").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(caja, cancelar, new { autoriza = true, motivo = "Otra vez, por si acaso" })).Item1);

        // Quién y por qué quedan en el recibo, en su documento firmado y en la bitácora.
        var (reciboId, por, estadoDoc, motivoDoc) = await c.QuerySingleAsync<(long, long, string, string)>(
            """
            SELECT r.recibo_id, r.cancelado_por, d.estado::text, d.motivo_cancelacion
              FROM pagos.recibo_oficial r JOIN tramites.documento_emitido d ON d.documento_emitido_id = r.documento_emitido_id
             WHERE r.folio = @f
            """,
            new { f = recibo.Folio });
        Assert.Equal((cajero.Valor, "cancelado", final), (por, estadoDoc, motivoDoc));
        Assert.True(await c.ExecuteScalarAsync<bool>(
            """
            SELECT EXISTS (SELECT 1 FROM auditoria.bitacora
                            WHERE entidad = 'pagos.recibo_oficial' AND entidad_id = @id AND accion = 'UPDATE'
                              AND usuario_id = @u AND valor_nuevo ->> 'motivo_cancelacion' = @motivo)
            """,
            new { id = reciboId.ToString(System.Globalization.CultureInfo.InvariantCulture), u = cajero.Valor, motivo = final }));

        // El verificador público y el ciudadano lo ven cancelado.
        Assert.Equal("cancelado", (await Get(anonimo, $"/api/v1/verificar/{recibo.Uuid}")).Item2.GetProperty("resultado").GetString());
        var (_, pago) = await Get(ca, $"/api/v1/tramites/{folio}/pago");
        Assert.True(pago.GetProperty("recibo").GetProperty("cancelado").GetBoolean());

        // Se avisa al solicitante por la cola (outbox), una sola vez: ni el 422 ni el 409 encolaron otro aviso.
        Assert.Equal(1, await c.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'avisar_recibo_cancelado' AND (payload ->> 'recibo_id')::bigint = @id",
            new { id = reciboId }));
        var correos = new CorreosEnMemoria();
        var aviso = new ManejadorAvisarReciboCancelado(api.Services.GetRequiredService<PgSistema>(), correos, api.Services.GetRequiredService<Configuracion>());
        await aviso.Ejecutar(new AvisarReciboCancelado(reciboId), CancellationToken.None);
        var correoSolicitante = await c.ExecuteScalarAsync<string>(
            "SELECT u.correo::text FROM tramites.tramite t JOIN seguridad.usuario u ON u.usuario_id = t.solicitante_id WHERE t.folio = @folio", new { folio });
        var m = Assert.Single(correos.Enviados);
        Assert.Equal(correoSolicitante, m.Para.Valor);
        Assert.Equal($"Se canceló tu recibo oficial · {recibo.Folio}", m.Asunto);
        Assert.Contains(folio, m.Texto, StringComparison.Ordinal);
        Assert.Contains($"/mis-tramites/{folio}", m.Texto, StringComparison.Ordinal);
        Assert.DoesNotContain(motivo, m.Texto, StringComparison.Ordinal); // el motivo no viaja por correo

        // Solo cambia el recibo: el trámite, la orden y el pago siguen igual (pendiente de definir si debe afectar algo más).
        Assert.Equal(tramiteAntes, await c.ExecuteScalarAsync<string>(sqlTramite, new { folio }));
        Assert.Equal("pagada", pago.GetProperty("orden").GetProperty("estado").GetString());
        Assert.Equal("completed", await c.ExecuteScalarAsync<string>(
            "SELECT p.estado::text FROM pagos.pago p JOIN pagos.recibo_oficial r ON r.pago_id = p.pago_id WHERE r.folio = @f", new { f = recibo.Folio }));
    }

    /// <summary>
    /// RF-PAG-11 (#704): cancelar el recibo cancela el documento ligado. La cédula que se pagó con él deja de estar
    /// vigente y el verificador público la muestra «cancelado»; la de otro trámite no se toca.
    /// </summary>
    [Fact]
    public async Task Rf_Pag_11_CancelarElReciboCancelaLaCedulaQueSePagoConEl()
    {
        var (dir, director) = await Escenario.ClienteCon(api, Rol.Director);
        await Escenario.LlaveDe(director);
        var gestor = await Escenario.Usuario(Rol.Gestor);
        var emisor = new Catastro.Api.Dominio.Tramites.EmisorDocumentos(
            api.Services.GetRequiredService<PgSistema>(), api.Services.GetRequiredService<Llavero>(), api.Services.GetRequiredService<IArchivos>(),
            new Typst(NullLogger<Typst>.Instance), api.Services.GetRequiredService<Configuracion>(),
            NullLogger<Catastro.Api.Dominio.Tramites.EmisorDocumentos>.Instance);
        async Task<(string Folio, ReciboEmitido Recibo, Guid Cedula)> CedulaPagada()
        {
            var (_, folio, recibo) = await TramiteConRecibo();
            var id = await Escenario.Escalar<long>(
                "UPDATE tramites.tramite SET estado = 'por_autorizar' WHERE folio = @folio RETURNING tramite_id", new { folio });
            await Escenario.Capturar(folio, gestor);
            Assert.Equal(HttpStatusCode.OK, (await Post(dir, $"/api/v1/tramites/{folio}/firmar")).Item1);
            return (folio, recibo, (await emisor.Emitir(new TramiteId(id))).Uuid);
        }
        var (folio, recibo, cedula) = await CedulaPagada();
        var (_, _, otraCedula) = await CedulaPagada();
        using var anonimo = api.CreateClient();
        async Task<string?> Verificar(Guid uuid) => (await Get(anonimo, $"/api/v1/verificar/{uuid}")).Item2.GetProperty("resultado").GetString();
        Assert.Equal("vigente", await Verificar(cedula));

        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        Assert.Equal(HttpStatusCode.OK, (await Post(ges, $"/api/v1/recibos-oficiales/{recibo.Folio}/solicitud-cancelacion", new { motivo = "Cobro aplicado a otro predio" })).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Post(dir, $"/api/v1/recibos-oficiales/{recibo.Folio}/cancelar", new { autoriza = true, motivo = "Procede" })).Item1);

        Assert.Equal("cancelado", await Verificar(recibo.Uuid));
        Assert.Equal("cancelado", await Verificar(cedula));
        Assert.Equal("Cobro aplicado a otro predio · Autorizado: Procede", await Escenario.Escalar<string>(
            "SELECT motivo_cancelacion FROM tramites.documento_emitido WHERE uuid_publico = @cedula", new { cedula }));
        Assert.Equal("vigente", await Verificar(otraCedula));
        Assert.Equal(1, await Escenario.Escalar<int>(
            """
            SELECT count(*)::int FROM tramites.documento_emitido d JOIN tramites.tramite t USING (tramite_id)
             WHERE t.folio = @folio AND d.tipo = 'cedula' AND d.estado = 'cancelado'
            """, new { folio }));
    }

    [Fact]
    public async Task ElAvisoDeReciboCanceladoNoSeMandaSinCorreoVerificadoNiSiSigueVigente()
    {
        var (_, folio, recibo) = await TramiteConRecibo();
        await using var c = Dueno();
        var reciboId = await c.ExecuteScalarAsync<long>("SELECT recibo_id FROM pagos.recibo_oficial WHERE folio = @f", new { f = recibo.Folio });
        var correos = new CorreosEnMemoria();
        var aviso = new ManejadorAvisarReciboCancelado(api.Services.GetRequiredService<PgSistema>(), correos, api.Services.GetRequiredService<Configuracion>());

        await aviso.Ejecutar(new AvisarReciboCancelado(reciboId), CancellationToken.None); // sigue vigente
        Assert.Empty(correos.Enviados);

        var (caja, _) = await Escenario.ClienteCon(api, Rol.Director);
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        Assert.Equal(HttpStatusCode.OK, (await Post(ges, $"/api/v1/recibos-oficiales/{recibo.Folio}/solicitud-cancelacion", new { motivo = "Pago aplicado a otro trámite" })).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Post(caja, $"/api/v1/recibos-oficiales/{recibo.Folio}/cancelar", new { autoriza = true, motivo = "Procede" })).Item1);
        await c.ExecuteAsync(
            "UPDATE seguridad.usuario SET correo_verificado_en = NULL WHERE usuario_id = (SELECT solicitante_id FROM tramites.tramite WHERE folio = @folio)",
            new { folio });
        await aviso.Ejecutar(new AvisarReciboCancelado(reciboId), CancellationToken.None); // correo sin verificar
        Assert.Empty(correos.Enviados);
    }

    private static Task<long> AvisosEncolados(NpgsqlConnection c, string folio, string estado) => c.ExecuteScalarAsync<long>(
        """
        SELECT count(*) FROM auditoria.cola_trabajo q JOIN tramites.tramite t ON t.tramite_id = (q.payload->>'tramite_id')::bigint
         WHERE q.tipo = 'avisar_tramite' AND t.folio = @folio AND lower(q.payload->>'estado') = @estado
        """,
        new { folio, estado });

    /// <summary>
    /// #770: al pagar una cédula se avisa del pago, y hasta que su recibo existe (antes no salía ningún correo).
    /// Una cuenta dada de baja o bloqueada ya no recibe avisos.
    /// </summary>
    [Fact]
    public async Task Pak_770_ElPagoSeAvisaCuandoElReciboYaExiste()
    {
        var (ca, folio, predioId) = await TramitePorPagar();
        await Escenario.AsignarClave(predioId);
        var (_, spei) = await Pagar(ca, $"/api/v1/tramites/{folio}/pagos", Nueva(), new { metodo = "bank_account" });
        var id = spei.GetProperty("openpay_id").GetString()!;
        Falsa.FijarEstado(id, EstadoCargo.Completed);
        await Pagos.ConciliarCargo(Contexto.Sistema(), id, CancellationToken.None);
        await using var c = Dueno();
        Assert.Equal(0, await AvisosEncolados(c, folio, "pagado")); // sin recibo todavía no hay nada que descargar
        var (emisor, _) = await EmisorDePrueba();
        var pago = new PagoId(await c.ExecuteScalarAsync<long>("SELECT pago_id FROM pagos.pago WHERE openpay_id = @id", new { id }));
        await emisor.Emitir(pago);
        await emisor.Emitir(pago); // idempotente: no se avisa dos veces
        Assert.Equal(1, await AvisosEncolados(c, folio, "pagado"));

        var tramite = new TramiteId(await c.ExecuteScalarAsync<long>("SELECT tramite_id FROM tramites.tramite WHERE folio = @folio", new { folio }));
        await c.ExecuteAsync(
            "UPDATE seguridad.usuario SET correo_verificado_en = now() WHERE usuario_id = (SELECT solicitante_id FROM tramites.tramite WHERE folio = @folio)",
            new { folio });
        var correos = new CorreosEnMemoria();
        var aviso = new Dominio.Tramites.ManejadorAvisarTramite(api.Fuente, correos, api.Services.GetRequiredService<Configuracion>());
        await aviso.Ejecutar(new AvisarTramite(tramite, EstadoTramite.Pagado), CancellationToken.None);
        var m = Assert.Single(correos.Enviados);
        Assert.Equal($"Recibimos tu pago · {folio}", m.Asunto);
        Assert.Contains("recibo oficial", m.Texto, StringComparison.Ordinal);
        Assert.Contains("cuando tu documento esté listo", m.Texto, StringComparison.Ordinal);

        foreach (var estado in new[] { "baja", "bloqueada" })
        {
            await c.ExecuteAsync(
                "UPDATE seguridad.usuario SET estado = @estado::text::catalogo.estado_usuario WHERE usuario_id = (SELECT solicitante_id FROM tramites.tramite WHERE folio = @folio)",
                new { folio, estado });
            await aviso.Ejecutar(new AvisarTramite(tramite, EstadoTramite.Pagado), CancellationToken.None);
            Assert.Single(correos.Enviados);
        }
    }

    /// <summary>#770: el aviso del predial pagado dice «ya puedes descargar tu recibo»: sale con el recibo, no antes.</summary>
    [Fact]
    public async Task Pak_770_ElPredialPagadoSeAvisaConSuRecibo()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(predioId);
        await Escenario.Sql(
            "INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base) VALUES (@predioId, extract(year FROM current_date)::smallint, 1, 100)",
            new { predioId });
        var (_, tramite) = await Post(ca, $"/api/v1/predios/{predio}/predial/pago", new { cuantos = 1 });
        var folio = tramite.GetProperty("folio").GetString()!;
        var (_, spei) = await Pagar(ca, $"/api/v1/tramites/{folio}/pagos", Nueva(), new { metodo = "bank_account" });
        var id = spei.GetProperty("openpay_id").GetString()!;
        Falsa.FijarEstado(id, EstadoCargo.Completed);
        await Pagos.ConciliarCargo(Contexto.Sistema(), id, CancellationToken.None);
        await using var c = Dueno();
        Assert.Equal("emitido", await c.ExecuteScalarAsync<string>("SELECT estado::text FROM tramites.tramite WHERE folio = @folio", new { folio }));
        Assert.Equal(0, await AvisosEncolados(c, folio, "emitido"));
        var (emisor, _) = await EmisorDePrueba();
        await emisor.Emitir(new PagoId(await c.ExecuteScalarAsync<long>("SELECT pago_id FROM pagos.pago WHERE openpay_id = @id", new { id })));
        Assert.Equal(1, await AvisosEncolados(c, folio, "emitido"));
        Assert.Equal(0, await AvisosEncolados(c, folio, "pagado"));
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

    [Fact]
    public async Task BandejaDeWebhooksPorRol()
    {
        using var buena = Webhook(Buena());
        await buena.PostAsJsonAsync(U("/api/v1/openpay/webhook"), new { type = "charge.succeeded", transaction = new { id = $"tr{Guid.CreateVersion7():N}"[..20] } });
        foreach (var rol in new[] { Rol.Administrador })
        {
            var (h, _) = await Escenario.ClienteCon(api, rol);
            var (e, cuerpo) = await Get(h, "/api/v1/webhooks?por_pagina=5");
            Assert.Equal(HttpStatusCode.OK, e);
            Assert.True(cuerpo.GetProperty("total").GetInt64() >= 1);
            Assert.All(cuerpo.GetProperty("elementos").EnumerateArray(), x => Assert.False(x.TryGetProperty("cuerpo", out _)));
        }
        var (ciudadano, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(ciudadano, "/api/v1/webhooks")).Item1);
    }

    /// <summary>
    /// #811: <c>pagos.recibo_oficial</c> aplica RLS por rol y lista blanca de columnas modificables para GES y DIR
    /// usando la conexión real de la aplicación (<c>catastro_app</c>) con <c>set_config(..., true)</c> por transacción.
    /// </summary>
    [Fact]
    public async Task Rls_ReciboOficial()
    {
        async Task<(long Usuario, long PagoId, long ReciboId)> EmitirReciboDe(Rol rol)
        {
            var (http, usuario) = await Escenario.ClienteCon(api, rol);
            using var _ = http;
            var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(usuario));
            await Escenario.AsignarClave(predioId);
            var (_, t) = await Post(http, "/api/v1/tramites", new { tipo = "cedula", predio });
            var folio = t.GetProperty("folio").GetString()!;
            await Escenario.Sql("UPDATE tramites.tramite SET estado = 'por_pagar' WHERE folio = @folio", new { folio });
            var (_, spei) = await Pagar(http, $"/api/v1/tramites/{folio}/pagos", Nueva(), new { metodo = "bank_account" });
            var openpayId = spei.GetProperty("openpay_id").GetString()!;
            Falsa.FijarEstado(openpayId, EstadoCargo.Completed);
            await Pagos.ConciliarCargo(Contexto.Sistema(), openpayId, CancellationToken.None);
            await using var d = Dueno();
            var pagoId = await d.ExecuteScalarAsync<long>("SELECT pago_id FROM pagos.pago WHERE openpay_id = @openpayId", new { openpayId });
            var (emisor, _) = await EmisorDePrueba();
            var recibo = await emisor.Emitir(new PagoId(pagoId));
            var reciboId = await d.ExecuteScalarAsync<long>("SELECT recibo_id FROM pagos.recibo_oficial WHERE folio = @f", new { f = recibo.Folio });
            return (usuario.Valor, pagoId, reciboId);
        }

        var (ciuA, _, recA) = await EmitirReciboDe(Rol.Ciudadano);
        var (ciuB, _, recB) = await EmitirReciboDe(Rol.Ciudadano);
        var (mor, _, recMor) = await EmitirReciboDe(Rol.Moral);
        var (_, _, recCancelado) = await EmitirReciboDe(Rol.Ciudadano);
        var (_, gestor) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (_, director) = await Escenario.ClienteCon(api, Rol.Director);
        var todos = new[] { recA, recB, recMor }.OrderBy(x => x).ToArray();

        // Un pago completado sin recibo todavía (para probar INSERT) y un recibo ya cancelado (para probar USING de GES).
        var (httpExtra, usuExtra) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        using var _extra = httpExtra;
        var (predioExtra, claveExtra) = await Escenario.Predio(await Escenario.PersonaDe(usuExtra));
        await Escenario.AsignarClave(predioExtra);
        var (_, tExtra) = await Post(httpExtra, "/api/v1/tramites", new { tipo = "cedula", predio = claveExtra });
        var folioExtra = tExtra.GetProperty("folio").GetString()!;
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'por_pagar' WHERE folio = @folio", new { folio = folioExtra });
        var (_, speiExtra) = await Pagar(httpExtra, $"/api/v1/tramites/{folioExtra}/pagos", Nueva(), new { metodo = "bank_account" });
        var opExtra = speiExtra.GetProperty("openpay_id").GetString()!;
        Falsa.FijarEstado(opExtra, EstadoCargo.Completed);
        await Pagos.ConciliarCargo(Contexto.Sistema(), opExtra, CancellationToken.None);
        await using var dueno = Dueno();
        var pagoSinRecibo = await dueno.ExecuteScalarAsync<long>("SELECT pago_id FROM pagos.pago WHERE openpay_id = @opExtra", new { opExtra });
        await dueno.ExecuteAsync(
            "UPDATE pagos.recibo_oficial SET cancelado_en = now(), cancelado_por = @dir, motivo_cancelacion = 'Cancelado de prueba' WHERE recibo_id = @recCancelado",
            new { dir = director.Valor, recCancelado });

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
            (await c.QueryAsync<long>("SELECT recibo_id FROM pagos.recibo_oficial WHERE recibo_id = ANY (@todos) ORDER BY 1", new { todos }, tx)).ToList());

        // 1) SELECT: aislamiento estricto por rol y sin evasión con app.sistema = 'si'.
        Assert.Equal([recA], await Ve("CIU", ciuA));
        Assert.Equal([recB], await Ve("CIU", ciuB));
        Assert.Equal([recMor], await Ve("MOR", mor));
        foreach (var personal in new[] { "GES", "DIR", "ADM" })
        {
            Assert.Equal(todos, await Ve(personal));
        }
        Assert.Equal(todos, await Ve("", sistema: true));
        Assert.Empty(await Ve(""));
        Assert.Equal([recA], await Ve("CIU", ciuA, sistema: true));
        Assert.Empty(await Ve("CIU", null, sistema: true));

        // 2) INSERT: solo el sistema; ningún rol humano ni combinado con app.sistema = 'si'.
        const string alta =
            """
            INSERT INTO pagos.recibo_oficial (pago_id, tipo_recibo, firma_autoridad, pdf_storage_key)
            VALUES (@pagoSinRecibo, 'Derechos catastrales', 'Firma prueba', 'emitidos/recibos/prueba-rls.pdf')
            """;
        foreach (var (rol, usuario, sis) in new (string, long?, bool)[]
        {
            ("CIU", ciuA, false), ("MOR", mor, false), ("GES", gestor.Valor, false), ("DIR", director.Valor, false),
            ("ADM", null, false), ("", null, false), ("CIU", ciuA, true), ("GES", gestor.Valor, true), ("DIR", director.Valor, true),
        })
        {
            var e = await Assert.ThrowsAsync<PostgresException>(() => Como(rol, usuario, sis, (c, tx) => c.ExecuteAsync(alta, new { pagoSinRecibo }, tx)));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, e.SqlState);
        }
        Assert.Equal(1, await Como("", null, true, (c, tx) => c.ExecuteAsync(alta, new { pagoSinRecibo }, tx)));

        // 3) UPDATE: CIU, MOR, ADM y sin sesión no actualizan filas (ni con app.sistema = 'si').
        const string cambioMotivo = "UPDATE pagos.recibo_oficial SET observaciones = 'x' WHERE recibo_id = @recA";
        foreach (var (rol, usuario, sis) in new (string, long?, bool)[]
        {
            ("CIU", ciuA, false), ("MOR", mor, false), ("ADM", null, false), ("", null, false), ("CIU", ciuA, true), ("ADM", null, true),
        })
        {
            Assert.Equal(0, await Como(rol, usuario, sis, (c, tx) => c.ExecuteAsync(cambioMotivo, new { recA }, tx)));
        }

        // GES: solo puede solicitar cancelación sobre recibos vigentes; cualquier otra columna falla con P0020.
        Assert.Equal(1, await Como("GES", gestor.Valor, false, (c, tx) => c.ExecuteAsync(
            "UPDATE pagos.recibo_oficial SET cancelacion_motivo = 'Error de captura', cancelacion_pedida_por = @g, cancelacion_pedida_en = now() WHERE recibo_id = @recA",
            new { g = gestor.Valor, recA }, tx)));
        Assert.Equal(0, await Como("GES", gestor.Valor, false, (c, tx) => c.ExecuteAsync(
            "UPDATE pagos.recibo_oficial SET cancelacion_motivo = 'Intento en cancelado', cancelacion_pedida_por = @g, cancelacion_pedida_en = now() WHERE recibo_id = @recCancelado",
            new { g = gestor.Valor, recCancelado }, tx)));
        foreach (var sqlProhibidoGes in new[]
        {
            "UPDATE pagos.recibo_oficial SET folio = 'REC-FAKE-1' WHERE recibo_id = @recA",
            "UPDATE pagos.recibo_oficial SET pago_id = @pagoSinRecibo WHERE recibo_id = @recA",
            "UPDATE pagos.recibo_oficial SET tipo_recibo = 'Otro' WHERE recibo_id = @recA",
            "UPDATE pagos.recibo_oficial SET pdf_storage_key = 'otro.pdf' WHERE recibo_id = @recA",
            "UPDATE pagos.recibo_oficial SET observaciones = 'Nota' WHERE recibo_id = @recA",
            "UPDATE pagos.recibo_oficial SET cancelado_en = now(), motivo_cancelacion = 'Directo' WHERE recibo_id = @recA",
        })
        {
            var e = await Assert.ThrowsAsync<PostgresException>(() => Como("GES", gestor.Valor, false, (c, tx) => c.ExecuteAsync(sqlProhibidoGes, new { recA, pagoSinRecibo }, tx)));
            Assert.Equal("P0020", e.SqlState);
        }
        var eGesSis = await Assert.ThrowsAsync<PostgresException>(() => Como("GES", gestor.Valor, true, (c, tx) => c.ExecuteAsync(
            "UPDATE pagos.recibo_oficial SET folio = 'REC-FAKE-2' WHERE recibo_id = @recA", new { recA }, tx)));
        Assert.Equal("P0020", eGesSis.SqlState);

        // DIR: puede cancelar y anotar observaciones, pero no tocar campos inmutables del recibo (ni con app.sistema = 'si').
        Assert.Equal(1, await Como("DIR", director.Valor, false, (c, tx) => c.ExecuteAsync(
            "UPDATE pagos.recibo_oficial SET cancelado_en = now(), cancelado_por = @d, motivo_cancelacion = 'Autorizado', observaciones = 'Ok' WHERE recibo_id = @recA",
            new { d = director.Valor, recA }, tx)));
        foreach (var sqlProhibidoDir in new[]
        {
            "UPDATE pagos.recibo_oficial SET folio = 'REC-FAKE-3' WHERE recibo_id = @recA",
            "UPDATE pagos.recibo_oficial SET tipo_recibo = 'Otro' WHERE recibo_id = @recA",
            "UPDATE pagos.recibo_oficial SET pdf_storage_key = 'otro.pdf' WHERE recibo_id = @recA",
            "UPDATE pagos.recibo_oficial SET pago_id = @pagoSinRecibo WHERE recibo_id = @recA",
        })
        {
            var e = await Assert.ThrowsAsync<PostgresException>(() => Como("DIR", director.Valor, false, (c, tx) => c.ExecuteAsync(sqlProhibidoDir, new { recA, pagoSinRecibo }, tx)));
            Assert.Equal("P0020", e.SqlState);
        }
        var eDirSis = await Assert.ThrowsAsync<PostgresException>(() => Como("DIR", director.Valor, true, (c, tx) => c.ExecuteAsync(
            "UPDATE pagos.recibo_oficial SET folio = 'REC-FAKE-4' WHERE recibo_id = @recA", new { recA }, tx)));
        Assert.Equal("P0020", eDirSis.SqlState);

        // Sistema: puede actualizar por reembolso/devolución.
        Assert.Equal(1, await Como("", null, true, (c, tx) => c.ExecuteAsync(
            "UPDATE pagos.recibo_oficial SET cancelado_en = now(), motivo_cancelacion = 'Cargo devuelto en Openpay' WHERE recibo_id = @recA",
            new { recA }, tx)));

        // 4) DELETE: bloqueado para todos los roles, incluido DIR y sistema.
        foreach (var (rol, usuario, sis) in new (string, long?, bool)[]
        {
            ("CIU", ciuA, false), ("GES", gestor.Valor, false), ("DIR", director.Valor, false), ("ADM", null, false), ("", null, true), ("", null, false),
        })
        {
            var e = await Assert.ThrowsAsync<PostgresException>(() => Como(rol, usuario, sis, (c, tx) => c.ExecuteAsync(
                "DELETE FROM pagos.recibo_oficial WHERE recibo_id = @recA", new { recA }, tx)));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, e.SqlState);
        }
    }

    [Theory]
    [InlineData("openpay")]
    [InlineData("conexion")]
    [InlineData("timeout")]
    public async Task ConciliarAhora_CuandoOpenpayFalla_Responde503YDejaAgendadaLaSiguienteCorrida(string fallo)
    {
        Exception error = fallo switch
        {
            "openpay" => new ErrorOpenpay(401, 1002, "request", "Authentication failed: secret-key-expired"),
            "conexion" => new HttpRequestException("No se pudo conectar con sandbox-api.openpay.mx"),
            _ => new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 20 seconds elapsing."),
        };
        using var app = api.WithWebHostBuilder(host =>
            host.ConfigureServices(s => s.AddSingleton<IPasarelaPago>(new PasarelaConciliacionFallida(error))));
        var (directorApi, _) = await Escenario.ClienteCon(api, Rol.Director);
        using var sesionOriginal = directorApi;
        using var director = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        director.DefaultRequestHeaders.Add("Cookie", sesionOriginal.DefaultRequestHeaders.GetValues("Cookie"));

        await using var c = Dueno();
        await c.ExecuteAsync("DELETE FROM auditoria.cola_trabajo WHERE tipo = 'conciliar' AND terminado_en IS NULL");

        using var respuesta = await director.PostAsync("/api/v1/pagos/conciliacion", null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, respuesta.StatusCode);
        Assert.Equal("application/problem+json", respuesta.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal("no-disponible", root.GetProperty("type").GetString());
        Assert.Equal(503, root.GetProperty("status").GetInt32());
        var titulo = root.GetProperty("title").GetString() ?? "";
        Assert.Contains("03:00", titulo, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-key-expired", titulo, StringComparison.Ordinal);
        Assert.DoesNotContain("Authentication failed", titulo, StringComparison.Ordinal);

        // AgendarConciliacion se confirmó antes de consultar Openpay.
        var programadas = await c.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'conciliar' AND terminado_en IS NULL AND ejecutar_en > now()");
        Assert.True(programadas >= 1);
    }

    [Fact]
    public async Task ConciliacionDiaria_LimitaReconsultaDeCompletadosA90Dias()
    {
        var (cliente, folio, _) = await TramitePorPagar();
        using var escenario = cliente;
        var (estadoOrden, _) = await Pagar(escenario, $"/api/v1/tramites/{folio}/pagos", Nueva(), new { metodo = "store" });
        Assert.Equal(HttpStatusCode.Created, estadoOrden);

        await using var c = Dueno();
        var ordenId = await c.ExecuteScalarAsync<long>(
            """
            SELECT o.orden_pago_id
              FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id)
             WHERE t.folio = @folio ORDER BY o.orden_pago_id DESC LIMIT 1
            """, new { folio });

        var idAbiertoAntiguo = $"tr{Guid.CreateVersion7():N}";
        var idCompletadoReciente = $"tr{Guid.CreateVersion7():N}";
        var idCompletadoEnLimite = $"tr{Guid.CreateVersion7():N}";
        var idCompletadoFueraLimite = $"tr{Guid.CreateVersion7():N}";

        await c.ExecuteAsync(
            """
            INSERT INTO pagos.pago (orden_pago_id, openpay_id, metodo, estado, monto, creado_en, completado_en) VALUES
              (@ordenId, @idAbiertoAntiguo,        'store', 'in_progress', 100.00, now() - interval '120 days', NULL),
              (@ordenId, @idCompletadoReciente,    'store', 'completed',   100.00, now() - interval '10 days',  now() - interval '10 days'),
              (@ordenId, @idCompletadoEnLimite,    'store', 'completed',   100.00, now() - interval '90 days',  now() - interval '89 days 23 hours'),
              (@ordenId, @idCompletadoFueraLimite, 'store', 'completed',   100.00, now() - interval '91 days',  now() - interval '90 days 5 minutes')
            """,
            new { ordenId, idAbiertoAntiguo, idCompletadoReciente, idCompletadoEnLimite, idCompletadoFueraLimite });

        var (director, _) = await Escenario.ClienteCon(api, Rol.Director);
        using var personal = director;
        var (estado, _) = await Post(personal, "/api/v1/pagos/conciliacion", new { });
        Assert.Equal(HttpStatusCode.OK, estado);

        var ids = new[] { idAbiertoAntiguo, idCompletadoReciente, idCompletadoEnLimite, idCompletadoFueraLimite };
        var encolados = (await c.QueryAsync<string>(
            """
            SELECT payload->>'openpay_id'
              FROM auditoria.cola_trabajo
             WHERE tipo = 'consultar_cargo' AND terminado_en IS NULL
               AND payload->>'openpay_id' = ANY(@ids)
            """, new { ids })).ToHashSet(StringComparer.Ordinal);

        Assert.Contains(idAbiertoAntiguo, encolados);
        Assert.Contains(idCompletadoReciente, encolados);
        Assert.Contains(idCompletadoEnLimite, encolados);
        Assert.DoesNotContain(idCompletadoFueraLimite, encolados);
    }

    private sealed class PasarelaConciliacionFallida(Exception error) : IPasarelaPago
    {
        public Task<CargoPasarela> CrearCargo(SolicitudCargo solicitud, CancellationToken ct = default) => throw error;
        public Task<CargoPasarela> ConsultarCargo(string openpayId, CancellationToken ct = default) => throw error;
        public Task<CargoListado?> BuscarCargoPorOrden(string orderId, CancellationToken ct = default) => throw error;
        public Task<IReadOnlyList<CargoListado>> ListarCargos(DateOnly desde, DateOnly hasta, CancellationToken ct = default) => throw error;
        public Task<CargoPasarela> Devolver(string openpayId, CancellationToken ct = default) => throw error;
    }

    /// <summary>Con un solo bimestre pendiente el error no dice «Elige de 1 a 1 bimestres».</summary>
    [Fact]
    public async Task Predial_ConUnSoloBimestreElErrorSeEntiende()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        using var ciudadano = ca;
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(predioId);
        await using var c = Dueno();
        await c.ExecuteAsync(
            "INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base) VALUES (@predioId, extract(year FROM current_date)::smallint, 1, 100)",
            new { predioId });
        var (estado, problema) = await Post(ciudadano, $"/api/v1/predios/{predio}/predial/pago", new { cuantos = 2 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, estado);
        Assert.Equal("Solo debes 1 bimestre: paga ese", problema.GetProperty("campos").GetProperty("cuantos").GetString());
    }

    [Fact]
    public async Task Predial_CambiarBimestresConOrdenViva_ValidaCuantosYRespetaCargosAbiertos()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        using var ciudadano = ca;
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(predioId);
        await using var c = Dueno();
        await c.ExecuteAsync(
            """
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base) VALUES
              (@predioId, extract(year FROM current_date)::smallint, 1, 100),
              (@predioId, extract(year FROM current_date)::smallint, 2, 100),
              (@predioId, extract(year FROM current_date)::smallint, 3, 100)
            """,
            new { predioId });

        var ruta = $"/api/v1/predios/{predio}/predial";
        foreach (var cuantos in new[] { "\"1\"", "1.5", "null", "99999999999" })
        {
            using var cuerpo = new StringContent($$"""{"cuantos":{{cuantos}}}""", Encoding.UTF8, "application/json");
            using var respuesta = await ciudadano.PostAsync(U($"{ruta}/pago"), cuerpo);
            var (estado, problema) = await Leer(respuesta);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, estado);
            Assert.Equal("application/problem+json", respuesta.Content.Headers.ContentType?.MediaType);
            Assert.False(string.IsNullOrWhiteSpace(problema.GetProperty("campos").GetProperty("cuantos").GetString()));
        }
        var (estadoInicial, adeudoInicial) = await Get(ciudadano, ruta);
        Assert.Equal(HttpStatusCode.OK, estadoInicial);
        Assert.Equal(JsonValueKind.Null, adeudoInicial.GetProperty("folio_en_curso").ValueKind);

        var (st1, t1) = await Post(ciudadano, $"{ruta}/pago", new { cuantos = 1 });
        Assert.Equal(HttpStatusCode.OK, st1);
        var folio1 = t1.GetProperty("folio").GetString()!;

        // Orden viva sin cargos: no está vencida y sí permite cambiar bimestres.
        var (stCons1, cons1) = await Get(ciudadano, $"/api/v1/predios/{predio}/predial");
        Assert.Equal(HttpStatusCode.OK, stCons1);
        Assert.Equal(folio1, cons1.GetProperty("folio_en_curso").GetString());
        Assert.False(cons1.GetProperty("orden_vencida").GetBoolean());
        Assert.True(cons1.GetProperty("puede_cambiar_bimestres").GetBoolean());

        // Con orden viva se valida cuantos (0 o 99 → 422).
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(ciudadano, $"/api/v1/predios/{predio}/predial/pago", new { cuantos = 0 })).Item1);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(ciudadano, $"/api/v1/predios/{predio}/predial/pago", new { cuantos = 99 })).Item1);

        // Mismos conceptos → reutiliza el mismo folio.
        var (stIgual, tIgual) = await Post(ciudadano, $"/api/v1/predios/{predio}/predial/pago", new { cuantos = 1 });
        Assert.Equal(HttpStatusCode.OK, stIgual);
        Assert.Equal(folio1, tIgual.GetProperty("folio").GetString());

        // Distintos conceptos sin cargos abiertos → expira orden/trámite anterior y abre uno nuevo.
        var (st2, t2) = await Post(ciudadano, $"/api/v1/predios/{predio}/predial/pago", new { cuantos = 3 });
        Assert.Equal(HttpStatusCode.OK, st2);
        var folio2 = t2.GetProperty("folio").GetString()!;
        Assert.NotEqual(folio1, folio2);

        Assert.Equal("vencido", await c.ExecuteScalarAsync<string>("SELECT estado::text FROM tramites.tramite WHERE folio = @folio1", new { folio1 }));
        Assert.Equal("expirada", await c.ExecuteScalarAsync<string>(
            "SELECT o.estado::text FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio1", new { folio1 }));
        Assert.Equal(3, await c.ExecuteScalarAsync<int>(
            """
            SELECT count(*) FROM pagos.orden_pago_concepto oc
              JOIN pagos.orden_pago o USING (orden_pago_id)
              JOIN tramites.tramite t USING (tramite_id)
             WHERE t.folio = @folio2
            """, new { folio2 }));

        // Con un cargo abierto (SPEI) ya no se permite cambiar bimestres → 409 Conflicto.
        var (stCargo, _) = await Pagar(ciudadano, $"/api/v1/tramites/{folio2}/pagos", Nueva(), new { metodo = "bank_account" });
        Assert.Equal(HttpStatusCode.Created, stCargo);

        var (_, cons2) = await Get(ciudadano, $"/api/v1/predios/{predio}/predial");
        Assert.Equal(folio2, cons2.GetProperty("folio_en_curso").GetString());
        Assert.False(cons2.GetProperty("orden_vencida").GetBoolean());
        Assert.False(cons2.GetProperty("puede_cambiar_bimestres").GetBoolean());

        Assert.Equal(HttpStatusCode.Conflict, (await Post(ciudadano, $"/api/v1/predios/{predio}/predial/pago", new { cuantos = 1 })).Item1);
        // Mismos conceptos con cargo abierto sigue regresando el mismo folio.
        var (stMismoConCargo, tMismoConCargo) = await Post(ciudadano, $"/api/v1/predios/{predio}/predial/pago", new { cuantos = 3 });
        Assert.Equal(HttpStatusCode.OK, stMismoConCargo);
        Assert.Equal(folio2, tMismoConCargo.GetProperty("folio").GetString());
    }

    [Fact]
    public async Task Predial_OrdenVencida_ReportaBanderaYPermiteReabrir()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        using var ciudadano = ca;
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(predioId);
        await using var c = Dueno();
        await c.ExecuteAsync(
            """
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base) VALUES
              (@predioId, extract(year FROM current_date)::smallint, 1, 100),
              (@predioId, extract(year FROM current_date)::smallint, 2, 100)
            """,
            new { predioId });

        var (_, t1) = await Post(ciudadano, $"/api/v1/predios/{predio}/predial/pago", new { cuantos = 1 });
        var folio1 = t1.GetProperty("folio").GetString()!;

        await c.ExecuteAsync(
            """
            UPDATE pagos.orden_pago o SET fecha_limite = now() - interval '1 hour'
              FROM tramites.tramite t WHERE t.tramite_id = o.tramite_id AND t.folio = @folio1
            """, new { folio1 });

        var (_, cons) = await Get(ciudadano, $"/api/v1/predios/{predio}/predial");
        Assert.Equal(folio1, cons.GetProperty("folio_en_curso").GetString());
        Assert.True(cons.GetProperty("orden_vencida").GetBoolean());
        Assert.False(cons.GetProperty("puede_cambiar_bimestres").GetBoolean());

        var (st2, t2) = await Post(ciudadano, $"/api/v1/predios/{predio}/predial/pago", new { cuantos = 2 });
        Assert.Equal(HttpStatusCode.OK, st2);
        var folio2 = t2.GetProperty("folio").GetString()!;
        Assert.NotEqual(folio1, folio2);
        Assert.Equal("expirada", await c.ExecuteScalarAsync<string>(
            "SELECT o.estado::text FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio1", new { folio1 }));
    }
}
