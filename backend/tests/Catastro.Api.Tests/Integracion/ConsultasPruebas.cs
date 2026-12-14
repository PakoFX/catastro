using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Core;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// #923 (RF-CAS-07, 0310): «Hablar con un Gestor». La consulta de un trámite la atiende su Gestor y se va con el caso;
/// sin Gestor en el caso, se reparte. #956: solo con el trámite en revisión, ya sin consultas generales. Por turnos, con tope, solo con la identidad probada, y cada quien ve solo lo suyo.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class ConsultasPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static Uri U(string r) => new(r, UriKind.Relative);

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Leer(HttpResponseMessage r)
    {
        var t = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, t.Length > 0 && t[0] is '{' or '[' ? JsonElement.Parse(t) : default);
    }

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Post(HttpClient h, string ruta, object? c = null) =>
        await Leer(await h.PostAsync(U(ruta), c is null ? null : JsonContent.Create(c)));

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Get(HttpClient h, string ruta) =>
        await Leer(await h.GetAsync(U(ruta)));

    private async Task<(HttpClient Http, UsuarioId Usuario)> Ciudadano(bool identidad = true)
    {
        var (h, u) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        await Escenario.Sql("UPDATE seguridad.usuario SET identidad_probada = @identidad WHERE usuario_id = @u", new { identidad, u = u.Valor });
        return (h, u);
    }

    /// <summary>Gestor activo (correo confirmado y ya entró alguna vez), para que reciba avisos y consultas.</summary>
    private async Task<(HttpClient Http, UsuarioId Usuario)> Gestor()
    {
        var (h, u) = await Escenario.ClienteCon(api, Rol.Gestor);
        await Escenario.Sql("UPDATE seguridad.usuario SET estado = 'verificada' WHERE usuario_id = @u", new { u = u.Valor });
        return (h, u);
    }

    private HttpClient ClienteDe(UsuarioId usuario, Rol rol)
    {
        var sesion = Escenario.Sesion(usuario, rol).GetAwaiter().GetResult();
        var http = api.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { HandleCookies = false });
        http.DefaultRequestHeaders.Add("Cookie", $"{Catastro.Api.Sesiones.Sesion.Cookie}={sesion}");
        return http;
    }

    private static async Task<string> Cedula(HttpClient ciudadano, UsuarioId dueno, UsuarioId gestor)
    {
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(dueno));
        var (e, t) = await Post(ciudadano, "/api/v1/tramites", new { tipo = "cedula", predio });
        Assert.Equal(HttpStatusCode.Created, e);
        var folio = t.GetProperty("folio").GetString()!;
        await Escenario.Sql(
            "UPDATE tramites.tramite SET estado = 'en_revision', asignado_a = @g, asignado_en = now() WHERE folio = @folio",
            new { folio, g = gestor.Valor });
        await PasoPorRevision(folio);
        return folio;
    }

    /// <summary>#975: el evento recibido → en_revision que deja la app al enviar el trámite.</summary>
    private static Task PasoPorRevision(string folio) =>
        Escenario.Sql(
            "INSERT INTO tramites.tramite_evento (tramite_id, de_estado, a_estado) SELECT tramite_id, 'recibido', 'en_revision' FROM tramites.tramite WHERE folio = @folio",
            new { folio });

    private static Task<int> Correos(string asunto) =>
        Escenario.Escalar<int>(
            "SELECT count(*)::int FROM auditoria.cola_trabajo WHERE tipo = 'enviar_correo' AND payload->>'asunto' = @asunto",
            new { asunto });

    [Fact]
    public async Task LaConsultaDeUnTramiteVaPorTurnosConSuGestorYSeCierra()
    {
        var (cCiu, ciu) = await Ciudadano();
        var (cGes, ges) = await Gestor();
        var (cOtroGes, _) = await Gestor();
        var (cOtroCiu, _) = await Ciudadano();
        var folio = await Cedula(cCiu, ciu, ges);

        // Sin texto no se abre; el personal no abre consultas; un trámite ajeno no existe para quien pregunta.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(cCiu, "/api/v1/consultas", new { folio, texto = " " })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cGes, "/api/v1/consultas", new { folio, texto = "Hola" })).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(cOtroCiu, "/api/v1/consultas", new { folio, texto = "¿Qué me falta?" })).Estado);

        var (e, c) = await Post(cCiu, "/api/v1/consultas", new { folio, texto = "  ¿Qué documento me falta?  " });
        Assert.True(e == HttpStatusCode.Created, c.ToString());
        var id = c.GetProperty("id").GetInt64();
        Assert.Equal(folio, c.GetProperty("folio").GetString());
        Assert.True(c.GetProperty("espera_gestor").GetBoolean());
        Assert.Equal(4, c.GetProperty("mensajes_restantes").GetInt32());
        var primero = c.GetProperty("mensajes")[0];
        Assert.Equal(("¿Qué documento me falta?", "Tú"), (primero.GetProperty("texto").GetString(), primero.GetProperty("autor").GetString()));
        Assert.Equal(JsonValueKind.Null, c.GetProperty("gestor").ValueKind); // el ciudadano no ve nombres del personal
        Assert.Equal(1, await Correos($"Consulta nueva · {folio}"));
        // Una sola abierta por trámite.
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cCiu, "/api/v1/consultas", new { folio, texto = "Otra duda" })).Estado);

        // RLS: el Gestor del caso la ve y le toca; otro Gestor y otro ciudadano no.
        var (_, lista) = await Get(cGes, "/api/v1/consultas?abiertas=true");
        var mia = lista.EnumerateArray().Single(x => x.GetProperty("id").GetInt64() == id);
        Assert.True(mia.GetProperty("mia").GetBoolean() && mia.GetProperty("espera_gestor").GetBoolean());
        Assert.Equal(0, mia.GetProperty("dias_sin_respuesta").GetInt32());
        Assert.False(string.IsNullOrEmpty(mia.GetProperty("solicitante").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await Get(cOtroGes, $"/api/v1/consultas/{id}")).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(cOtroCiu, $"/api/v1/consultas/{id}")).Estado);
        Assert.DoesNotContain((await Get(cOtroCiu, "/api/v1/consultas")).Cuerpo.EnumerateArray(), x => x.GetProperty("id").GetInt64() == id);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cOtroGes, $"/api/v1/consultas/{id}/mensajes", new { texto = "Yo te ayudo" })).Estado);

        // Por turnos: el ciudadano espera la respuesta; él no manda enlaces.
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cCiu, $"/api/v1/consultas/{id}/mensajes", new { texto = "¿Hola?" })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(cCiu, $"/api/v1/consultas/{id}/mensajes", new { texto = "Mira", enlace = "/ayuda" })).Estado);
        // El Gestor solo enlaza pantallas del portal.
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Post(cGes, $"/api/v1/consultas/{id}/mensajes", new { texto = "Entra aquí", enlace = "https://otro.example" })).Estado);
        var (er, r) = await Post(cGes, $"/api/v1/consultas/{id}/mensajes", new { texto = "Te falta la escritura.", enlace = "/mis-tramites/" + folio });
        Assert.True(er == HttpStatusCode.OK, r.ToString());
        Assert.False(r.GetProperty("espera_gestor").GetBoolean());
        Assert.Equal(1, await Correos($"Te respondió un Gestor · {folio} · Catastro de Coatzacoalcos"));
        var vista = (await Get(cCiu, $"/api/v1/consultas/{id}")).Cuerpo;
        var respuesta = vista.GetProperty("mensajes")[1];
        Assert.Equal(("Gestor del Catastro", "/mis-tramites/" + folio), (respuesta.GetProperty("autor").GetString(), respuesta.GetProperty("enlace").GetString()));

        // Tope: 5 mensajes del ciudadano por consulta.
        for (var i = 2; i <= 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await Post(cCiu, $"/api/v1/consultas/{id}/mensajes", new { texto = $"Pregunta {i}" })).Estado);
            Assert.Equal(HttpStatusCode.OK, (await Post(cGes, $"/api/v1/consultas/{id}/mensajes", new { texto = $"Respuesta {i}" })).Estado);
        }
        Assert.Equal(4, await Correos($"Mensaje nuevo en una consulta · {folio}"));
        var (et, pt) = await Post(cCiu, $"/api/v1/consultas/{id}/mensajes", new { texto = "Una más" });
        Assert.Equal(HttpStatusCode.Conflict, et);
        Assert.Contains("5 mensajes", pt.GetProperty("detail").GetString(), StringComparison.Ordinal);

        // Solo el Gestor que la atiende la cierra; cerrada, nadie escribe y se puede abrir otra.
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cCiu, $"/api/v1/consultas/{id}/cierre", new { nota = "Ya" })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cOtroGes, $"/api/v1/consultas/{id}/cierre", new { nota = "Ya" })).Estado);
        var (ec, cerrada) = await Post(cGes, $"/api/v1/consultas/{id}/cierre", new { nota = "Resuelta: sube la escritura." });
        Assert.True(ec == HttpStatusCode.OK, cerrada.ToString());
        Assert.Equal(("cerrada", "Resuelta: sube la escritura."), (cerrada.GetProperty("estado").GetString(), cerrada.GetProperty("nota_cierre").GetString()));
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cGes, $"/api/v1/consultas/{id}/mensajes", new { texto = "Algo más" })).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cGes, $"/api/v1/consultas/{id}/cierre", new { })).Estado);

        // La nueva consulta se va con el caso: si cambia de Gestor, la atiende el nuevo.
        var (en, nueva) = await Post(cCiu, "/api/v1/consultas", new { folio, texto = "Ya la subí, ¿está bien?" });
        Assert.Equal(HttpStatusCode.Created, en);
        var id2 = nueva.GetProperty("id").GetInt64();
        var (cGes2, ges2) = await Gestor();
        await Escenario.Sql("UPDATE tramites.tramite SET asignado_a = @g WHERE folio = @folio", new { folio, g = ges2.Valor });
        Assert.Equal(HttpStatusCode.NotFound, (await Get(cGes, $"/api/v1/consultas/{id2}")).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Post(cGes2, $"/api/v1/consultas/{id2}/mensajes", new { texto = "Sí, ya está." })).Estado);

        // Al terminar el trámite, la consulta se cierra sola.
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'cancelado' WHERE folio = @folio", new { folio });
        Assert.Equal("cerrada", (await Get(cCiu, $"/api/v1/consultas/{id2}")).Cuerpo.GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cCiu, "/api/v1/consultas", new { folio, texto = "¿Y ahora?" })).Estado);
    }

    [Fact]
    public async Task SoloConElTramiteEnRevisionSinGestorSeRepartePideIdentidadYElDirectorSoloLee()
    {
        var (sinIdentidad, _) = await Ciudadano(identidad: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(sinIdentidad, "/api/v1/consultas", new { texto = "¿Cómo pido una cédula?" })).Estado);

        await Gestor(); // al menos un Gestor disponible
        var (cCiu, uCiu) = await Ciudadano();
        // #956: ya no hay consultas generales, ni sobre un trámite que todavía no envía sus documentos.
        var (eGeneral, general) = await Post(cCiu, "/api/v1/consultas", new { texto = "¿Cómo pido una cédula?" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, eGeneral);
        Assert.True(general.GetProperty("campos").TryGetProperty("folio", out _), general.ToString());
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(uCiu));
        var (eT, t) = await Post(cCiu, "/api/v1/tramites", new { tipo = "cedula", predio });
        Assert.Equal(HttpStatusCode.Created, eT);
        var folio = t.GetProperty("folio").GetString()!;
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cCiu, "/api/v1/consultas", new { folio, texto = "¿Qué me falta?" })).Estado);

        // #975: un estado posterior sin haber pasado por revisión no basta, ni el pago del predial aunque haya pasado.
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'por_pagar' WHERE folio = @folio", new { folio });
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cCiu, "/api/v1/consultas", new { folio, texto = "¿Qué me falta?" })).Estado);
        await PasoPorRevision(folio);
        await Escenario.Sql("UPDATE tramites.tramite SET tipo = 'predial' WHERE folio = @folio", new { folio });
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cCiu, "/api/v1/consultas", new { folio, texto = "¿Qué me falta?" })).Estado);

        // En revisión y sin Gestor en el caso: se reparte.
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'en_revision', tipo = 'cedula' WHERE folio = @folio", new { folio });
        var (e, c) = await Post(cCiu, "/api/v1/consultas", new { folio, texto = "¿Qué me falta?" });
        Assert.True(e == HttpStatusCode.Created, c.ToString());
        var id = c.GetProperty("id").GetInt64();
        Assert.Equal(folio, c.GetProperty("folio").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cCiu, "/api/v1/consultas", new { folio, texto = "Otra duda" })).Estado);

        // Se repartió a un Gestor activo en el momento; ese Gestor la contesta.
        var asignado = await Escenario.Escalar<long?>("SELECT asignado_a FROM tramites.consulta WHERE consulta_id = @id", new { id });
        Assert.NotNull(asignado);
        Assert.Equal("GES", await Escenario.Escalar<string>(
            "SELECT r.base FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id) WHERE u.usuario_id = @asignado", new { asignado }));
        var cAsignado = ClienteDe(new UsuarioId(asignado.Value), Rol.Gestor);
        Assert.Equal(HttpStatusCode.OK, (await Post(cAsignado, $"/api/v1/consultas/{id}/mensajes", new { texto = "Entra a Trámites y elige Cédula.", enlace = "/tramites/cedula" })).Estado);

        // El Director la ve, pero no contesta ni la cierra.
        var (cDir, _) = await Escenario.ClienteCon(api, Rol.Director);
        Assert.Equal(HttpStatusCode.OK, (await Get(cDir, $"/api/v1/consultas/{id}")).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cDir, $"/api/v1/consultas/{id}/mensajes", new { texto = "Hola" })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(cDir, $"/api/v1/consultas/{id}/cierre", new { })).Estado);

        // Sin Gestor asignado (libre), el primer Gestor que contesta se queda con ella.
        await Escenario.Sql("UPDATE tramites.consulta SET asignado_a = NULL WHERE consulta_id = @id", new { id });
        Assert.Equal(HttpStatusCode.OK, (await Post(cCiu, $"/api/v1/consultas/{id}/mensajes", new { texto = "¿Y cuánto cuesta?" })).Estado);
        var (cTomador, tomador) = await Gestor();
        var libre = (await Get(cTomador, "/api/v1/consultas?abiertas=true")).Cuerpo.EnumerateArray().Single(x => x.GetProperty("id").GetInt64() == id);
        Assert.True(libre.GetProperty("mia").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await Post(cTomador, $"/api/v1/consultas/{id}/mensajes", new { texto = "Lo ves al pedirla." })).Estado);
        Assert.Equal(tomador.Valor, await Escenario.Escalar<long>("SELECT asignado_a FROM tramites.consulta WHERE consulta_id = @id", new { id }));
        Assert.Equal(HttpStatusCode.NotFound, (await Get(cAsignado, $"/api/v1/consultas/{id}")).Estado);
    }
}
