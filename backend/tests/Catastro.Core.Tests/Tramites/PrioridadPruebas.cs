using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Tramites;

/// <summary>#927: la prioridad de un caso sube con el tiempo, en días hábiles.</summary>
public class PrioridadPruebas
{
    [Theory]
    [InlineData(-2, 17, null, PrioridadCaso.Urgente)] // vencido
    [InlineData(0, 15, null, PrioridadCaso.Urgente)] // vence hoy
    [InlineData(3, 12, null, PrioridadCaso.Urgente)] // 3 días: urgente
    [InlineData(4, 11, null, PrioridadCaso.Alta)] // ya usó más de la mitad
    [InlineData(7, 8, null, PrioridadCaso.Alta)] // 8 de 15
    [InlineData(8, 7, null, PrioridadCaso.Normal)] // 7 de 15: todavía no
    [InlineData(15, 0, null, PrioridadCaso.Normal)] // recién llegado
    [InlineData(14, 1, 1, PrioridadCaso.Normal)] // documento de ayer
    [InlineData(14, 1, 2, PrioridadCaso.Alta)] // documento que espera 2 días hábiles
    [InlineData(2, 13, 5, PrioridadCaso.Urgente)] // urgente gana a alta
    public void ConPlazoLegal(int restantes, int transcurridos, int? documento, PrioridadCaso esperada)
    {
        Assert.Equal(esperada, Prioridades.De(TipoTramite.Cedula, restantes, transcurridos, documento));
        Assert.Equal(esperada, Prioridades.De(TipoTramite.NoAdeudo, restantes, transcurridos, documento));
    }

    [Theory]
    [InlineData(-5, 20, null, PrioridadCaso.Alta)] // sin plazo legal nunca es urgente
    [InlineData(2, 9, null, PrioridadCaso.Normal)] // 9 días hábiles
    [InlineData(2, 10, null, PrioridadCaso.Alta)] // 10 días hábiles
    [InlineData(14, 1, 3, PrioridadCaso.Alta)] // documento esperando
    public void SinPlazoLegal(int restantes, int transcurridos, int? documento, PrioridadCaso esperada)
    {
        foreach (var tipo in new[] { TipoTramite.Alta, TipoTramite.Fusion, TipoTramite.Subdivision, TipoTramite.Baja, TipoTramite.CambioPropietario })
        {
            Assert.Equal(esperada, Prioridades.De(tipo, restantes, transcurridos, documento));
        }
    }

    [Fact]
    public void ElTextoEsElDelContrato()
    {
        Assert.Equal(["normal", "alta", "urgente"], Enum.GetValues<PrioridadCaso>().Select(p => p.Texto()).ToArray());
    }
}
