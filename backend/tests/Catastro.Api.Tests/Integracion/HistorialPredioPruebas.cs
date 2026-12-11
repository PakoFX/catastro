using System.Net;
using System.Text.Json;
using Catastro.Core;

namespace Catastro.Api.Tests.Integracion;

/// <summary>RF-MOV-12: historial de cada predio, dueños anteriores y movimientos, según quién consulta.</summary>
[Trait("Category", "Integracion")]
public sealed class HistorialPredioPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Get(HttpClient http, string ruta)
    {
        var r = await http.GetAsync(new Uri(ruta, UriKind.Relative));
        var texto = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, texto.Length > 0 && texto[0] == '{' ? JsonElement.Parse(texto) : default);
    }

    private static string? Texto(JsonElement e, string campo) => e.GetProperty(campo).GetString();

    [Fact]
    public async Task Rf_Mov_12_HistorialDelPredioSegunQuienConsulta()
    {
        var (dueno, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (otro, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (gestor, g) = await Escenario.ClienteCon(api, Rol.Gestor);
        var persona = await Escenario.PersonaDe(a);
        var (id, uuid) = await Escenario.Predio(persona);
        await Escenario.AsignarClave(id);
        var marca = Guid.CreateVersion7().ToString("N")[..12];
        string F(int n) => $"PRB-{marca}-{n}";

        // Juan Carlos fue dueño de 2015 a 2024; el ciudadano lo compró (cambio de propietario que él pidió). El Gestor
        // cambió la zona (emitido) y tiene una subdivisión en revisión. La constancia no es un movimiento.
        await Escenario.Sql(
            """
            INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, apellido_materno, curp)
            VALUES ('fisica', 'Juan Carlos', 'Pérez', 'López', @curp);
            INSERT INTO tramites.tramite (folio, tipo, estado, solicitante_id, titular_id, fecha_limite, fecha_solicitud)
            VALUES (@f1, 'cambio_propietario', 'emitido', @a, @persona, catalogo.hoy(), '2024-04-01'),
                   (@f2, 'cambio_zona', 'emitido', @g, @persona, catalogo.hoy(), '2025-01-10'),
                   (@f3, 'subdivision', 'en_revision', @g, @persona, catalogo.hoy(), '2026-11-01'),
                   (@f4, 'no_adeudo', 'emitido', @a, @persona, catalogo.hoy(), '2026-11-02');
            INSERT INTO tramites.tramite_predio (tramite_id, predio_id)
            SELECT tramite_id, @id FROM tramites.tramite WHERE folio IN (@f1, @f2, @f3, @f4);
            INSERT INTO tramites.tramite_evento (tramite_id, de_estado, a_estado, creado_en)
            SELECT tramite_id, 'por_autorizar', 'emitido', '2024-05-01 12:00-06' FROM tramites.tramite WHERE folio = @f1;
            UPDATE padron.propietario_predio
               SET vigencia = daterange('2024-05-01', NULL), tramite_id = (SELECT tramite_id FROM tramites.tramite WHERE folio = @f1)
             WHERE predio_id = @id;
            INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje, vigencia)
            SELECT persona_id, @id, 'propietario', 100, daterange('2015-01-01', '2024-05-01') FROM padron.persona WHERE curp = @curp;
            """,
            new
            {
                id,
                persona = persona.Valor,
                a = a.Valor,
                g = g.Valor,
                curp = Escenario.CurpUnica().Valor,
                f1 = F(1),
                f2 = F(2),
                f3 = F(3),
                f4 = F(4),
            });
        var ruta = $"/api/v1/predios/{uuid}/historial";

        // El ciudadano: completo él, abreviado el anterior; de lo ajeno solo lo emitido y sin folio.
        var (e, h) = await Get(dueno, ruta);
        Assert.Equal(HttpStatusCode.OK, e);
        var duenos = h.GetProperty("duenos").EnumerateArray().ToArray();
        Assert.Equal(
            [("Prueba Integración", "2024-05-01", null, F(1)), ("Juan P. L.", "2015-01-01", "2024-05-01", null)],
            duenos.Select(d => (Texto(d, "nombre"), Texto(d, "desde"), Texto(d, "hasta"), Texto(d, "folio"))));
        Assert.Equal("100.00", Texto(duenos[0], "porcentaje"));
        var movimientos = h.GetProperty("movimientos").EnumerateArray().ToArray();
        Assert.Equal(
            [("cambio_zona", "emitido", null), ("cambio_propietario", "emitido", F(1))],
            movimientos.Select(m => (Texto(m, "tipo"), Texto(m, "estado"), Texto(m, "folio"))));
        Assert.NotEqual(JsonValueKind.Null, movimientos[1].GetProperty("resuelto_en").ValueKind);
        Assert.Equal("objeto", Texto(movimientos[1], "rol"));

        // Quien no ve el predio: 404, como la ficha.
        Assert.Equal(HttpStatusCode.NotFound, (await Get(otro, ruta)).Estado);

        // El Gestor: todo, con nombres completos y folios.
        var (eg, hg) = await Get(gestor, ruta);
        Assert.Equal(HttpStatusCode.OK, eg);
        Assert.Equal(
            ["Prueba Integración", "Juan Carlos Pérez López"],
            hg.GetProperty("duenos").EnumerateArray().Select(d => Texto(d, "nombre")));
        Assert.Equal(
            [("subdivision", F(3)), ("cambio_zona", F(2)), ("cambio_propietario", F(1))],
            hg.GetProperty("movimientos").EnumerateArray().Select(m => (Texto(m, "tipo"), Texto(m, "folio"))));
        Assert.Equal(JsonValueKind.Null, hg.GetProperty("movimientos")[0].GetProperty("resuelto_en").ValueKind);
    }
}
