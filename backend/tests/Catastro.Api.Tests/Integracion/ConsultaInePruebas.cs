using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Api.Infra;
using Catastro.Core;

namespace Catastro.Api.Tests.Integracion;

/// <summary>DIO-8 (RF-DOC-03): el Gestor consulta la vigencia de la INE que revisa, con el simulador. Desde #986 solo la llevan los trámites creados antes.</summary>
[Trait("Category", "Integracion")]
public sealed class ConsultaInePruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Leer(HttpResponseMessage r)
    {
        var texto = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, texto.Length > 0 && texto[0] is '{' or '[' ? JsonElement.Parse(texto) : default);
    }

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Post(HttpClient http, string ruta, object? cuerpo = null) =>
        await Leer(await http.PostAsync(new Uri(ruta, UriKind.Relative), cuerpo is null ? null : JsonContent.Create(cuerpo)));

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Get(HttpClient http, string ruta) =>
        await Leer(await http.GetAsync(new Uri(ruta, UriKind.Relative)));

    private static readonly string OtraCurp = Escenario.CurpUnica().Valor;

    private static object Numeros(string cic, string? curp = null, string nombre = "INTEGRACION PRUEBA") =>
        new { cic, identificador_ciudadano = "000000001", curp = curp ?? OtraCurp, nombre };

    private static async Task<JsonElement> Subir(HttpClient http, string folio, string tipo)
    {
        using var form = new MultipartFormDataContent("XLIMITEX") { { new StringContent(tipo), "tipo" } };
        form.Add(new ByteArrayContent("%PDF-1.4\n% prueba\n"u8.ToArray()), "archivo", "doc.pdf");
        var (e, t) = await Leer(await http.PostAsync(new Uri($"/api/v1/tramites/{folio}/documentos", UriKind.Relative), form));
        Assert.Equal(HttpStatusCode.OK, e);
        return t;
    }

    private static long Id(JsonElement t, string clave) => t.GetProperty("requisitos").EnumerateArray()
        .First(r => r.GetProperty("clave").GetString() == clave).GetProperty("documento").GetProperty("id").GetInt64();

    private async Task<(HttpClient Ciudadano, string Folio, long Ine, long Escritura)> Expediente(bool enviar = true)
    {
        var (c, u) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(u));
        var folio = (await Post(c, "/api/v1/tramites", new { tipo = "cedula", predio })).Cuerpo.GetProperty("folio").GetString()!;
        await Escenario.ConIne(folio);
        await Subir(c, folio, "INE");
        var t = await Subir(c, folio, "ESCRITURA");
        if (enviar)
        {
            await Escenario.EnviarARevision(c, folio);
        }
        return (c, folio, Id(t, "INE"), Id(t, "ESCRITURA"));
    }

    [Fact]
    public async Task Dio_8_LaConsultaQuedaRegistradaSinDecidirPorElGestor()
    {
        var (ciu, folio, ine, _) = await Expediente();
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (dir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var (adm, _) = await Escenario.ClienteCon(api, Rol.Administrador);
        var ruta = $"/api/v1/tramites/{folio}/documentos/{ine}/consulta-ine";
        var historial = $"/api/v1/tramites/{folio}/documentos/consultas-ine";

        foreach (var (cic, resultado) in new[]
        {
            (VerificadorIneSimulado.CicNoVigente, "no_vigente"),
            (VerificadorIneSimulado.CicNoEncontrada, "no_encontrada"),
            (VerificadorIneSimulado.CicVigente, "vigente"),
        })
        {
            var (e, c) = await Post(ges, ruta, Numeros(cic));
            Assert.Equal((HttpStatusCode.OK, resultado, true, ine),
                (e, c.GetProperty("resultado").GetString(), c.GetProperty("simulada").GetBoolean(), c.GetProperty("documento_id").GetInt64()));
            Assert.NotEqual("", c.GetProperty("consulto").GetString());
        }

        // Ni vigente aprueba ni «no vigente» rechaza.
        var (_, t) = await Get(ges, $"/api/v1/tramites/{folio}");
        Assert.Equal("en_revision", t.GetProperty("estado").GetString());
        Assert.Equal("en_revision_manual", t.GetProperty("requisitos").EnumerateArray()
            .First(r => r.GetProperty("clave").GetString() == "INE").GetProperty("documento").GetProperty("estado").GetString());

        // El personal ve el historial, lo más nuevo primero; el solicitante no.
        var (eh, h) = await Get(dir, historial);
        Assert.Equal(HttpStatusCode.OK, eh);
        Assert.True(h.GetProperty("simulado").GetBoolean());
        Assert.Equal(["vigente", "no_encontrada", "no_vigente"],
            h.GetProperty("consultas").EnumerateArray().Select(x => x.GetProperty("resultado").GetString()!).ToArray());
        // DIO-16 (#538): el Administrador ve el mismo historial, solo para leer (ADR-0011).
        var (ea, ha) = await Get(adm, historial);
        Assert.Equal(HttpStatusCode.OK, ea);
        Assert.Equal(["vigente", "no_encontrada", "no_vigente"],
            ha.GetProperty("consultas").EnumerateArray().Select(x => x.GetProperty("resultado").GetString()!).ToArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(ciu, historial)).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(ges, "/api/v1/tramites/CAT-2026-999999/documentos/consultas-ine")).Estado);

        // Consultar es del Gestor.
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(dir, ruta, Numeros(VerificadorIneSimulado.CicVigente))).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(adm, ruta, Numeros(VerificadorIneSimulado.CicVigente))).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ciu, ruta, Numeros(VerificadorIneSimulado.CicVigente))).Estado);
    }

    [Fact]
    public async Task Dio_8_ComparaLaCurpYElNombreConLosDeLaCuentaSinGuardarlos()
    {
        var (_, folio, ine, _) = await Expediente();
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var ruta = $"/api/v1/tramites/{folio}/documentos/{ine}/consulta-ine";
        var curp = await Escenario.Escalar<string>(
            """
            SELECT p.curp::text FROM tramites.tramite t JOIN seguridad.usuario u ON u.usuario_id = t.solicitante_id
              JOIN padron.persona p ON p.persona_id = u.persona_id WHERE t.folio = @folio
            """,
            new { folio });

        async Task<(bool, bool)> Cotejo(string deCurp, string nombre)
        {
            var (e, c) = await Post(ges, ruta, Numeros(VerificadorIneSimulado.CicVigente, deCurp, nombre));
            Assert.Equal(HttpStatusCode.OK, e);
            return (c.GetProperty("coincide_curp").GetBoolean(), c.GetProperty("coincide_nombre").GetBoolean());
        }
        Assert.Equal((true, true), await Cotejo(curp!, "INTEGRACION PRUEBA"));
        Assert.Equal((false, true), await Cotejo(OtraCurp, "Prueba Integración"));
        Assert.Equal((true, false), await Cotejo(curp!, "Otra Persona"));

        var (mal, p) = await Post(ges, ruta, Numeros(VerificadorIneSimulado.CicVigente, "XAXB000101"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mal);
        Assert.True(p.GetProperty("campos").TryGetProperty("curp", out _));

        // De la credencial no queda nada escrito, ni en la consulta ni en la bitácora de la tabla.
        Assert.Equal(0, await Escenario.Escalar<long>(
            "SELECT count(*) FROM tramites.consulta_ine c WHERE documento_id = @ine AND to_jsonb(c)::text ~ @datos",
            new { ine, datos = $"{curp}|{OtraCurp}|{VerificadorIneSimulado.CicVigente}" }));
    }

    [Fact]
    public async Task Dio_8_SiNoContestaONoSonDePruebaNoGuardaNada()
    {
        var (_, folio, ine, _) = await Expediente();
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var ruta = $"/api/v1/tramites/{folio}/documentos/{ine}/consulta-ine";

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Post(ges, ruta, Numeros(VerificadorIneSimulado.CicSinRespuesta))).Estado);
        var (e, p) = await Post(ges, ruta, Numeros("123456789"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e);
        Assert.Equal("El simulador solo acepta CIC de prueba", p.GetProperty("campos").GetProperty("cic").GetString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(ges, ruta, Numeros("12"))).Estado);

        Assert.Equal(0, await Escenario.Escalar<long>("SELECT count(*) FROM tramites.consulta_ine WHERE documento_id = @ine", new { ine }));
    }

    [Fact]
    public async Task Dio_8_SoloLaIneQueEstaEnRevision()
    {
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var numeros = Numeros(VerificadorIneSimulado.CicVigente);

        var (_, folio, ine, escritura) = await Expediente();
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ges, $"/api/v1/tramites/{folio}/documentos/{escritura}/consulta-ine", numeros)).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Post(ges, $"/api/v1/tramites/{folio}/documentos/{ine}/revision", new { aprobar = true })).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ges, $"/api/v1/tramites/{folio}/documentos/{ine}/consulta-ine", numeros)).Estado);

        // Antes de enviarlo a revisión tampoco; y la INE de otro trámite no existe en este.
        var (_, sinEnviar, otra, _) = await Expediente(enviar: false);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ges, $"/api/v1/tramites/{sinEnviar}/documentos/{otra}/consulta-ine", numeros)).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(ges, $"/api/v1/tramites/{folio}/documentos/{otra}/consulta-ine", numeros)).Estado);
    }
}
