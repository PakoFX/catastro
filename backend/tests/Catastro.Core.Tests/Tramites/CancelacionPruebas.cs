using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Tramites;

/// <summary>DIO-12: hasta cuándo cancela su trámite quien lo solicitó.</summary>
public sealed class CancelacionPruebas
{
    private static readonly DateTimeOffset Envio = new(2026, 12, 9, 18, 12, 0, TimeSpan.Zero);

    private static EventoHistorial E(EstadoTramite? de, EstadoTramite a, DateTimeOffset en) => new(de, a, null, en);

    // Se creó dos días antes: la hora cuenta desde el envío, no desde la creación.
    private static readonly EventoHistorial[] Enviado =
        [E(null, EstadoTramite.Recibido, Envio.AddDays(-2)), E(EstadoTramite.Recibido, EstadoTramite.EnRevision, Envio)];

    private static Cancelacion EnRevision(double minutos, bool tomado = false, bool conCobros = false, EventoHistorial[]? eventos = null) =>
        Cancelacion.Evaluar(EstadoTramite.EnRevision, eventos ?? Enviado, tomado, conCobros, Envio.AddMinutes(minutos));

    [Fact]
    public void Dio_12_EnRecibidoSiempreYSinHoraLimite() =>
        Assert.Equal(new Cancelacion(true), Cancelacion.Evaluar(EstadoTramite.Recibido, Enviado[..1], tomado: true, conCobros: false, Envio.AddDays(30)));

    [Fact]
    public void Dio_12_EnRevisionHastaUnaHoraDespuesDelEnvio()
    {
        Assert.Equal(new Cancelacion(true, Envio.AddHours(1)), EnRevision(10));
        Assert.True(EnRevision(60).Puede);
        var tarde = EnRevision(61);
        Assert.False(tarde.Puede);
        Assert.Null(tarde.Hasta);
        Assert.StartsWith("Pasó más de una hora", tarde.Motivo, StringComparison.Ordinal);
    }

    [Fact]
    public void Dio_12_TomadoConCobrosODeRegresoYaNo()
    {
        Assert.StartsWith("Ya lo está revisando un Gestor", EnRevision(10, tomado: true).Motivo, StringComparison.Ordinal);
        Assert.False(EnRevision(10, conCobros: true).Puede);
        EventoHistorial[] corregido =
        [
            .. Enviado,
            E(EstadoTramite.EnRevision, EstadoTramite.Observaciones, Envio.AddMinutes(5)),
            E(EstadoTramite.Observaciones, EstadoTramite.EnRevision, Envio.AddMinutes(8)),
        ];
        Assert.False(EnRevision(10, eventos: corregido).Puede);
    }

    /// <summary>#764: en los demás estados nunca; mientras el trámite sigue abierto, dice por qué y qué hacer.</summary>
    [Fact]
    public void Dio_12_EnLosDemasEstadosNuncaYDiceQueHacer()
    {
        foreach (var e in Enum.GetValues<EstadoTramite>().Except([EstadoTramite.Recibido, EstadoTramite.EnRevision]))
        {
            var c = Cancelacion.Evaluar(e, Enviado, false, false, Envio);
            Assert.False(c.Puede);
            Assert.Null(c.Hasta);
            Assert.True(e.EsFinal() == c.Motivo is null, $"{e}: {c.Motivo}");
        }
        Assert.Contains("ventanilla", Cancelacion.Evaluar(EstadoTramite.Observaciones, Enviado, false, false, Envio).Motivo, StringComparison.Ordinal);
        Assert.Contains("ventanilla", Cancelacion.Evaluar(EstadoTramite.PorPagar, Enviado, false, false, Envio).Motivo, StringComparison.Ordinal);
    }
}
