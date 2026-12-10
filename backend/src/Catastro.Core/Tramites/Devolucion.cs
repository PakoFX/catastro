namespace Catastro.Core.Tramites;

/// <summary>
/// RF-CAS-04 (#234): el Director regresa una constancia a observaciones diciendo qué documento debe corregir el
/// solicitante. Sin eso el trámite quedaba atrapado: todo el expediente aprobado, nada que volver a subir.
/// </summary>
public static class Devolucion
{
    /// <summary>
    /// El documento que se reabre: el vigente de ese requisito, y solo si ya está aprobado (uno rechazado o en
    /// revisión ya se puede corregir por su cuenta). Lanza <see cref="Validacion"/> sobre el campo <c>requisito</c>.
    /// </summary>
    public static DocumentoId DocumentoAReabrir(IReadOnlyList<Requisito> requisitos, IReadOnlyList<DocumentoExpediente> vigentes, string? clave)
    {
        ArgumentNullException.ThrowIfNull(requisitos);
        ArgumentNullException.ThrowIfNull(vigentes);
        var c = (clave ?? "").Trim().ToUpperInvariant();
        if (c.Length == 0)
        {
            throw new Validacion("requisito", "Elige qué documento debe corregir el solicitante");
        }
        if (!requisitos.Any(r => r.Clave == c))
        {
            throw new Validacion("requisito", "Este trámite no pide ese documento");
        }
        return vigentes.FirstOrDefault(d => d.Clave == c) is { } d && d.Estado.Aprobado()
            ? d.Id
            : throw new Validacion("requisito", "Solo se reabre un documento aprobado del expediente");
    }
}

public interface IRepoDevolucion
{
    /// <summary>
    /// Pasa a «rechazado», con el motivo del Director, el documento vigente y aprobado de un trámite «por autorizar»
    /// (0066). <c>false</c> si ya no se cumple alguna de esas condiciones.
    /// </summary>
    Task<bool> ReabrirDocumento(DocumentoId documento, string motivo, CancellationToken ct = default);

    /// <summary>
    /// MIG-9 (#308): deja en el historial del caso que el Director lo devolvió, con su motivo (0077). El caso se ve
    /// «devuelto» hasta que vuelve a esperar al Director.
    /// </summary>
    Task RegistrarDevolucion(string folio, string motivo, CancellationToken ct = default);
}
