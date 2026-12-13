namespace Catastro.Core.Tramites;

/// <summary>#927: qué tan pronto hay que atender un caso abierto.</summary>
public enum PrioridadCaso
{
    Normal,
    Alta,
    Urgente,
}

/// <summary>
/// #927 (RF-CAS-01, RF-TRA-04): la prioridad de un caso abierto sube con el tiempo. Todo se cuenta en días hábiles (sin
/// sábados, domingos ni <c>catalogo.dia_inhabil</c>).
/// <list type="bullet">
/// <item>Urgente: un trámite con plazo legal (cédula y constancia, 15 días hábiles) vencido o con 3 días hábiles o menos.</item>
/// <item>Alta: con plazo legal, ya usó más de la mitad; sin plazo legal (movimientos), lleva 10 días hábiles o más; o tiene
/// un documento esperando revisión desde hace 2 días hábiles o más.</item>
/// <item>Normal: lo demás.</item>
/// </list>
/// La bandeja ordena con la misma regla en SQL, con estos umbrales como parámetros.
/// </summary>
public static class Prioridades
{
    /// <summary>Con plazo legal, urgente con estos días hábiles o menos (los mismos 3 del aviso en rojo).</summary>
    public const int UrgenteConDiasRestantes = 3;

    /// <summary>Un documento que espera revisión desde hace estos días hábiles sube el caso a alta.</summary>
    public const int DocumentoEsperandoAlta = 2;

    /// <summary>Sin plazo legal (alta, fusión, subdivisión, baja, cambio de propietario), alta desde estos días hábiles.</summary>
    public const int SinPlazoLegalAlta = 10;

    /// <summary>Los trámites con fecha legal de atención.</summary>
    public static IReadOnlyList<TipoTramite> ConPlazoLegal { get; } = [TipoTramite.Cedula, TipoTramite.NoAdeudo];

    public static bool TienePlazoLegal(TipoTramite tipo) => ConPlazoLegal.Contains(tipo);

    /// <param name="diasRestantes">Días hábiles a la fecha límite: 0 si vence hoy, negativo si ya pasó.</param>
    /// <param name="diasTranscurridos">Días hábiles desde que se solicitó.</param>
    /// <param name="documentoEsperando">Días hábiles que lleva esperando revisión el documento más viejo; <c>null</c> si no hay.</param>
    public static PrioridadCaso De(TipoTramite tipo, int diasRestantes, int diasTranscurridos, int? documentoEsperando)
    {
        if (TienePlazoLegal(tipo))
        {
            if (diasRestantes <= UrgenteConDiasRestantes)
            {
                return PrioridadCaso.Urgente;
            }
            if (diasTranscurridos * 2 > diasRestantes + diasTranscurridos)
            {
                return PrioridadCaso.Alta;
            }
        }
        else if (diasTranscurridos >= SinPlazoLegalAlta)
        {
            return PrioridadCaso.Alta;
        }
        return documentoEsperando >= DocumentoEsperandoAlta ? PrioridadCaso.Alta : PrioridadCaso.Normal;
    }

    public static string Texto(this PrioridadCaso p) => p switch
    {
        PrioridadCaso.Urgente => "urgente",
        PrioridadCaso.Alta => "alta",
        _ => "normal",
    };
}
