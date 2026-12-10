namespace Catastro.Core.Tramites;

// DIO-5 (RF-DOC-02, RF-TRA-04, ERS §8): vencimiento de los adjuntos con vigencia y del plazo para corregir
// observaciones. Lo ejecutan los trabajos vencer_documento y vencer_observaciones.

public static class PlazosExpediente
{
    /// <summary>Días hábiles que tiene el solicitante para corregir las observaciones.</summary>
    public const int PlazoObservaciones = 15;

    /// <summary>#490 (RF-MOV-08): días hábiles para pagar la diferencia de un alta. Si no, vence sin devolución.</summary>
    public const int PlazoDiferencia = 15;

    /// <summary>Hora legal de Coatzacoalcos (UTC−6 fijo desde 2022), como <c>IReloj.Hoy</c>.</summary>
    public static readonly TimeSpan HoraLocal = TimeSpan.FromHours(-6);

    /// <summary>
    /// Medianoche de ese día en Coatzacoalcos, expresada en UTC: cuándo se programa una revisión. En UTC porque Npgsql
    /// solo escribe <c>timestamptz</c> con desfase cero.
    /// </summary>
    public static DateTimeOffset InicioDelDia(DateOnly dia) => new DateTimeOffset(dia.ToDateTime(TimeOnly.MinValue), HoraLocal).ToUniversalTime();

    public static DateOnly DiaLocal(DateTimeOffset instante) => DateOnly.FromDateTime(instante.ToOffset(HoraLocal).DateTime);

    /// <summary>La vigencia es el último día válido: vence a partir del día siguiente.</summary>
    public static bool Vencio(DateOnly ultimoDia, DateOnly hoy) => hoy > ultimoDia;

    /// <summary>
    /// Solo mientras se arma o revisa el expediente cuenta la vigencia de un adjunto: después ya se dictaminó con él.
    /// </summary>
    public static bool RevisaVigencias(EstadoTramite e) =>
        e is EstadoTramite.Recibido or EstadoTramite.EnRevision or EstadoTramite.Observaciones;
}

/// <summary>Un documento con lo que hace falta para decidir si venció.</summary>
/// <param name="Folio">Folio de su trámite.</param>
/// <param name="Nombre">Nombre del tipo de documento, para el motivo.</param>
public sealed record DocumentoParaVencer(Documento Documento, string Folio, string Nombre);
