using Catastro.Api.Auditoria;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace Catastro.Api.Tests;

/// <summary>
/// El registro de solicitudes no cuenta como 500 lo que el navegador canceló (mover el mapa, cambiar de página):
/// eso es 499, el código que ya da ASP.NET. Un error real sigue siendo 500.
/// </summary>
public class AuditoriaCancelacionPruebas
{
    [Fact]
    public async Task LoQueElNavegadorCancelaQuedaComo499()
    {
        Assert.Equal(499, await EstadoRegistrado(new OperationCanceledException(), clienteSeFue: true));
        Assert.Equal(499, await EstadoRegistrado(new IOException("conexión cerrada"), clienteSeFue: true));
    }

    [Fact]
    public async Task UnErrorRealSigueSiendo500()
    {
        Assert.Equal(500, await EstadoRegistrado(new InvalidOperationException("falla"), clienteSeFue: false));
        // Una cancelación interna, con el cliente todavía conectado, sí es falla nuestra.
        Assert.Equal(500, await EstadoRegistrado(new OperationCanceledException(), clienteSeFue: false));
        // Y un error que no es cancelación no se esconde aunque el cliente se haya ido.
        Assert.Equal(500, await EstadoRegistrado(new InvalidOperationException("falla"), clienteSeFue: true));
    }

    [Fact]
    public async Task ElTiempoAgotadoQuedaComo408YNoComoCancelacion()
    {
        Assert.Equal(408, await EstadoRegistrado(new OperationCanceledException(), clienteSeFue: true, tiempoAgotado: true));
        // ASP.NET no convierte en 408 una IOException: el cliente recibe 500.
        Assert.Equal(500, await EstadoRegistrado(new IOException("disco"), clienteSeFue: true, tiempoAgotado: true));
    }

    private static async Task<int> EstadoRegistrado(Exception error, bool clienteSeFue, bool tiempoAgotado = false)
    {
        var testigo = new Testigo();
        await using var servicios = new ServiceCollection().AddSingleton(new Auditor([testigo])).BuildServiceProvider();
        var app = new ApplicationBuilder(servicios);
        app.UsarAuditoria();
        app.Run(_ => throw error);

        var http = new DefaultHttpContext { RequestServices = servicios, RequestAborted = new CancellationToken(clienteSeFue) };
        http.SetEndpoint(new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse("/api/v1/prueba"), 0, null, "prueba"));
        if (tiempoAgotado)
        {
            http.Features.Set<IHttpRequestTimeoutFeature>(new TiempoAgotado());
        }
        await Assert.ThrowsAsync(error.GetType(), () => app.Build()(http));
        return Assert.Single(testigo.Eventos).Estado;
    }

    private sealed class Testigo : IObservador
    {
        public List<EventoSolicitud> Eventos { get; } = [];

        public void Notificar(EventoSolicitud evento) => Eventos.Add(evento);
    }

    private sealed class TiempoAgotado : IHttpRequestTimeoutFeature
    {
        public CancellationToken RequestTimeoutToken => new(true);

        public void DisableTimeout()
        {
        }
    }
}
