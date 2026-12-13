namespace Catastro.Core.Tramites;

// Documentos del expediente: máquina de estados (ERS §8.2) y reglas del archivo.
// Portado de crates/core/src/documentos.rs.

/// <summary><c>catalogo.estado_documento</c>.</summary>
public enum EstadoDocumento
{
    Pendiente,
    Validando,
    AprobadoAutomatico,
    EnRevisionManual,
    AprobadoManual,
    Rechazado,
    Vencido,
}

public abstract record EventoDocumento
{
    /// <summary>El worker toma el trabajo de validación.</summary>
    public sealed record TomarValidacion : EventoDocumento;

    public sealed record ProveedorCoincide : EventoDocumento;

    /// <summary>No coincide, no hay validador o el proveedor falló: nunca se rechaza por eso.</summary>
    public sealed record EnviarARevision : EventoDocumento;

    public sealed record AprobarManual : EventoDocumento;

    /// <summary>RF-MOV-10 (#692): el Director aprueba el documento de un bien exento al autorizar su trazo.</summary>
    public sealed record AprobarAlAutorizar : EventoDocumento;

    public sealed record Rechazar(string Motivo) : EventoDocumento;

    /// <summary>#859: el Gestor se equivocó al rechazar; el documento vuelve a revisión manual.</summary>
    public sealed record DeshacerRechazo : EventoDocumento;

    public sealed record Vencer : EventoDocumento;
}

/// <summary>Resultado de una transición: lo que el repo escribe.</summary>
public sealed record CambioDocumento(EstadoDocumento Estado, UsuarioId? RevisadoPor, string? MotivoRechazo);

public sealed record Documento(DocumentoId Id, TramiteId TramiteId, short TipoDocumentoId, EstadoDocumento Estado, DateOnly? FechaVigencia);

/// <param name="TramiteId">Trámite del expediente.</param>
/// <param name="Estado">Ya pasado por la validación del sistema (<see cref="Documentos.Aplicar"/>).</param>
/// <param name="Clave">Clave del tipo de documento.</param>
/// <param name="StorageKey">Llave del archivo en el almacenamiento.</param>
/// <param name="Sha256">Huella del archivo.</param>
/// <param name="Mime">Tipo real, leído del contenido.</param>
/// <param name="Bytes">Tamaño.</param>
public sealed record NuevoDocumento(TramiteId TramiteId, EstadoDocumento Estado, string Clave, string StorageKey, byte[] Sha256, string Mime, int Bytes);

/// <summary>Documento vigente de cada tipo (el último que se subió), como lo ve el expediente.</summary>
public sealed record DocumentoExpediente(
    DocumentoId Id,
    string Clave,
    EstadoDocumento Estado,
    string Mime,
    int Bytes,
    string? MotivoRechazo,
    DateTimeOffset SubidoEn,
    bool DeMiIdentidad = false,
    RechazoAnterior? Anterior = null,
    string? TomadoDe = null);

/// <summary>#858: el documento que este vino a corregir: el último rechazado del mismo requisito, con su motivo.</summary>
public sealed record RechazoAnterior(string? Motivo, DateTimeOffset SubidoEn);

/// <summary>Una aprobación o rechazo manual del expediente, para el historial de revisión.</summary>
public sealed record DocumentoRevision(
    DocumentoId Documento,
    string Clave,
    string Nombre,
    EstadoDocumento Resultado,
    string? Motivo,
    string Revisor,
    DateTimeOffset RevisadoEn,
    DateTimeOffset SubidoEn);

/// <summary>Cómo va el expediente (RF-DOC-01): decide qué se puede subir y cuándo avanza el trámite.</summary>
/// <param name="Faltan">Obligatorios sin documento entregado.</param>
/// <param name="PorRevisar">Documentos que esperan revisión.</param>
/// <param name="Rechazados">Claves rechazadas con su motivo.</param>
public sealed record Situacion(IReadOnlyList<string> Faltan, int PorRevisar, IReadOnlyList<(string Clave, string Motivo)> Rechazados)
{
    /// <summary>Todo lo obligatorio entregado y nada rechazado: listo para revisión.</summary>
    public bool Completo => Faltan.Count == 0 && Rechazados.Count == 0;

    /// <summary>Ventanilla ya revisó todo: <c>true</c> aprobado, <c>false</c> con observaciones, <c>null</c> falta revisar.</summary>
    public bool? Dictamen => PorRevisar == 0 ? Completo : null;

    /// <summary>Nombre de cada clave, para que el motivo se lea; sin él se usa la clave.</summary>
    public IReadOnlyDictionary<string, string> Nombres { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// El motivo de «con observaciones»: lo rechazado con su motivo y lo obligatorio que falta (#675). Sin lo que falta,
    /// un expediente revisado sin rechazos pero incompleto (el Administrador agregó un requisito, la carta poder se
    /// volvió obligatoria) daba un motivo vacío y el trámite no podía pasar.
    /// </summary>
    public string Observaciones => string.Join('\n',
        Rechazados.Select(r => $"{Nombre(r.Clave)}: {r.Motivo}")
            // Lo rechazado también cuenta como faltante: ya va arriba con su motivo.
            .Concat(Faltan.Except(Rechazados.Select(r => r.Clave)).Select(c => $"{Nombre(c)}: falta entregarlo")));

    private string Nombre(string clave) => Nombres.GetValueOrDefault(clave, clave);
}

public static class Documentos
{
    public static readonly IReadOnlyList<string> MimesPermitidos = ["application/pdf", "image/jpeg", "image/png"];
    public const int BytesMaximo = 15 * 1024 * 1024;

    public static bool Aprobado(this EstadoDocumento e) => e is EstadoDocumento.AprobadoAutomatico or EstadoDocumento.AprobadoManual;

    /// <summary>Cuenta como entregado: no hay que volver a subirlo.</summary>
    public static bool Entregado(this EstadoDocumento e) => e is not (EstadoDocumento.Rechazado or EstadoDocumento.Vencido);

    public static string Texto(this EstadoDocumento e) => EnumBd.Texto(e);

    /// <summary><c>actor = null</c> es el worker. Aprobar/rechazar a mano solo el gestor (RF-DOC-05).</summary>
    /// <summary>#876: lo mismo que pide la web al rechazar un documento.</summary>
    public const int MotivoRechazoMinimo = 5;

    public static CambioDocumento Aplicar(EstadoDocumento estado, EventoDocumento evento, Actor? actor)
    {
        ArgumentNullException.ThrowIfNull(evento);
        var manual = evento is EventoDocumento.AprobarManual or EventoDocumento.Rechazar or EventoDocumento.AprobarAlAutorizar
            or EventoDocumento.DeshacerRechazo;
        var permitido = (manual, actor) switch
        {
            (false, null) => true,
            (true, { Rol: var rol }) => rol == (evento is EventoDocumento.AprobarAlAutorizar ? Rol.Director : Rol.Gestor),
            _ => false,
        };
        if (!permitido)
        {
            throw new Prohibido("este evento no corresponde a quien lo intenta");
        }
        EstadoDocumento a;
        switch (estado, evento)
        {
            case (EstadoDocumento.Pendiente, EventoDocumento.TomarValidacion):
                a = EstadoDocumento.Validando;
                break;
            case (EstadoDocumento.Validando, EventoDocumento.ProveedorCoincide):
                a = EstadoDocumento.AprobadoAutomatico;
                break;
            case (EstadoDocumento.Validando, EventoDocumento.EnviarARevision):
                a = EstadoDocumento.EnRevisionManual;
                break;
            case (EstadoDocumento.EnRevisionManual, EventoDocumento.AprobarManual or EventoDocumento.AprobarAlAutorizar):
                a = EstadoDocumento.AprobadoManual;
                break;
            // #766: lo aprobado también se rechaza con su motivo, si el Gestor se equivocó (el servicio exige el trámite en revisión).
            case (EstadoDocumento.EnRevisionManual or EstadoDocumento.AprobadoAutomatico or EstadoDocumento.AprobadoManual, EventoDocumento.Rechazar r):
                var motivo = (r.Motivo ?? "").Trim();
                // #876: el ciudadano lo lee y se copia a la línea de tiempo; mismo tope que los demás motivos del caso.
                var largo = motivo.EnumerateRunes().Count();
                return largo switch
                {
                    0 => throw new Validacion("motivo", "El motivo de rechazo es obligatorio"),
                    < MotivoRechazoMinimo => throw new Validacion("motivo", $"Escribe al menos {MotivoRechazoMinimo} caracteres"),
                    > MotivoCaso.Maximo => throw new Validacion("motivo", $"Máximo {MotivoCaso.Maximo} caracteres"),
                    _ => new CambioDocumento(EstadoDocumento.Rechazado, actor?.UsuarioId, motivo),
                };
            // #859: el servicio exige el trámite en revisión y que no haya otro archivo para ese requisito.
            case (EstadoDocumento.Rechazado, EventoDocumento.DeshacerRechazo):
                a = EstadoDocumento.EnRevisionManual;
                break;
            case (EstadoDocumento.AprobadoAutomatico or EstadoDocumento.AprobadoManual, EventoDocumento.Vencer):
                a = EstadoDocumento.Vencido;
                break;
            default:
                throw new TransicionInvalida("documento", estado.Texto(), evento switch
                {
                    EventoDocumento.TomarValidacion => "tomar validación",
                    EventoDocumento.ProveedorCoincide => "proveedor coincide",
                    EventoDocumento.EnviarARevision => "enviar a revisión",
                    EventoDocumento.AprobarManual or EventoDocumento.AprobarAlAutorizar => "aprobar",
                    EventoDocumento.Rechazar => "rechazar",
                    EventoDocumento.DeshacerRechazo => "deshacer el rechazo",
                    _ => "vencer",
                });
        }
        return new CambioDocumento(a, actor?.UsuarioId, null);
    }

    /// <summary>Reglas del archivo (mismas que los CHECK de <c>tramites.documento</c>).</summary>
    public static void ValidarArchivo(string mime, long bytes)
    {
        // #636: uno vacío no es «de otro formato»: está vacío.
        if (bytes == 0)
        {
            throw new Validacion("archivo", "El archivo está vacío; elige otro");
        }
        if (!MimesPermitidos.Contains(mime))
        {
            throw new Validacion("archivo", "Solo se aceptan PDF, JPG o PNG");
        }
        if (bytes > BytesMaximo)
        {
            throw new Validacion("archivo", "El archivo debe pesar hasta 15 MB");
        }
    }

    /// <summary>Tipo real por los primeros bytes: el nombre y el content-type del navegador no se creen.</summary>
    public static string TipoArchivo(ReadOnlySpan<byte> datos)
    {
        var mime = datos.StartsWith("%PDF-"u8) ? "application/pdf"
            : datos.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
            // Bytes directos: en un literal u8, el escape del byte 0x89 es el carácter U+0089, que en UTF-8 son dos bytes (C2 89) (#532).
            : datos.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? "image/png"
            : "application/octet-stream";
        ValidarArchivo(mime, datos.Length);
        return mime;
    }

    public static string Extension(string mime) => mime switch
    {
        "application/pdf" => "pdf",
        "image/jpeg" => "jpg",
        _ => "png",
    };

    /// <summary>
    /// Solo cuentan los documentos que el trámite pide hoy: si un requisito se quita del catálogo (RF-DOC-04,
    /// o el Administrador en Catálogos), su archivo viejo en revisión o rechazado ya no detiene el trámite,
    /// porque nadie lo vería para revisarlo ni se podría volver a subir.
    /// </summary>
    public static Situacion Situacion(IReadOnlyList<Requisito> requisitos, IReadOnlyList<DocumentoExpediente> vigentes)
    {
        ArgumentNullException.ThrowIfNull(requisitos);
        ArgumentNullException.ThrowIfNull(vigentes);
        var pedidos = vigentes.Where(d => requisitos.Any(r => r.Clave == d.Clave)).ToList();
        DocumentoExpediente? De(string clave) => pedidos.FirstOrDefault(d => d.Clave == clave);
        return new Situacion(
            [.. requisitos.Where(r => r.Obligatorio && !(De(r.Clave) is { } d && d.Estado.Entregado())).Select(r => r.Clave)],
            pedidos.Count(d => d.Estado is EstadoDocumento.Pendiente or EstadoDocumento.Validando or EstadoDocumento.EnRevisionManual),
            [.. pedidos.Where(d => d.Estado == EstadoDocumento.Rechazado).Select(d => (d.Clave, d.MotivoRechazo ?? ""))])
        {
            Nombres = requisitos.GroupBy(r => r.Clave).ToDictionary(g => g.Key, g => g.First().Nombre),
        };
    }

    /// <summary>
    /// Se sube un tipo que el trámite pide y que no esté ya aprobado o en revisión. Antes de enviar el expediente
    /// (<paramref name="antesDelEnvio"/>), lo que espera en «pendiente» se puede reemplazar (#635): devuelve ese
    /// documento, que se quita al subir el nuevo; <c>null</c> si no hay nada que reemplazar.
    /// </summary>
    public static DocumentoExpediente? PuedeSubir(IReadOnlyList<Requisito> requisitos, IReadOnlyList<DocumentoExpediente> vigentes, string clave, bool antesDelEnvio)
    {
        ArgumentNullException.ThrowIfNull(requisitos);
        ArgumentNullException.ThrowIfNull(vigentes);
        if (!requisitos.Any(r => r.Clave == clave))
        {
            throw new Validacion("tipo", "Este trámite no pide ese documento");
        }
        var d = vigentes.FirstOrDefault(x => x.Clave == clave);
        if (d is not null && d.Estado.Aprobado())
        {
            throw new Conflicto("Ese documento ya fue aprobado");
        }
        if (antesDelEnvio && d is { Estado: EstadoDocumento.Pendiente })
        {
            return d;
        }
        if (d is not null && d.Estado.Entregado())
        {
            throw new Conflicto("Ese documento ya está en revisión");
        }
        return null;
    }

    /// <summary>
    /// #635: antes de enviar el expediente, el solicitante quita un documento que subió por error. Solo lo que
    /// espera en «pendiente»: lo que ya se revisa o se revisó se queda en el historial.
    /// </summary>
    public static void PuedeQuitar(DocumentoExpediente? documento, bool antesDelEnvio)
    {
        if (documento is null)
        {
            throw new NoEncontrado("documento");
        }
        if (!antesDelEnvio || documento.Estado != EstadoDocumento.Pendiente)
        {
            throw new Conflicto("Solo se quita un documento antes de enviar el expediente a revisión");
        }
    }

    /// <summary>Al enviar el expediente, lo que esperaba en «pendiente» pasa a revisión manual (sin validadores automáticos aún).</summary>
    public static CambioDocumento AlEnviar(EstadoDocumento estado) =>
        Aplicar(Aplicar(estado, new EventoDocumento.TomarValidacion(), null).Estado, new EventoDocumento.EnviarARevision(), null);
}

/// <summary>#636 (RF-DOC-01): un documento que pide el catálogo para un tipo de trámite, para las fichas públicas.</summary>
/// <param name="Para"><c>fisica</c>, <c>moral</c> o <c>null</c> si lo piden las dos.</param>
public sealed record RequisitoServicio(string Nombre, bool Obligatorio, string? Condicion, string? Para);

public interface IRepoDocumentos
{
    /// <summary>#636: lo que el catálogo pide hoy para ese tipo de trámite, sin lo que el sistema consulta solo.</summary>
    Task<IReadOnlyList<RequisitoServicio>> RequisitosServicio(TipoTramite tipo, CancellationToken ct = default);

    /// <summary>Requisitos (según tipo de persona del titular) y el documento vigente de cada tipo.</summary>
    Task<(IReadOnlyList<Requisito> Requisitos, IReadOnlyList<DocumentoExpediente> Vigentes)> Expediente(string folio, CancellationToken ct = default);

    Task<DocumentoId> RegistrarDocumento(NuevoDocumento nuevo, CancellationToken ct = default);

    /// <summary>#635: borra un documento en «pendiente» y devuelve la llave de su archivo; <c>null</c> si no se borró (RLS).</summary>
    Task<string?> QuitarDocumento(DocumentoId id, CancellationToken ct = default);

    /// <summary>Solo si es de ese trámite (bloquea la fila).</summary>
    Task<Documento?> DocumentoParaActualizar(TramiteId tramite, DocumentoId id, CancellationToken ct = default);

    Task GuardarEstadoDocumento(DocumentoId id, CambioDocumento cambio, CancellationToken ct = default);

    /// <summary>#859: el solicitante ya subió otro archivo para el mismo requisito después de este.</summary>
    Task<bool> HayDocumentoPosterior(TramiteId tramite, Documento documento, CancellationToken ct = default);

    /// <summary>DIO-5: el documento (bloqueado) con su trámite y su nombre; <c>null</c> si no existe.</summary>
    Task<DocumentoParaVencer?> DocumentoParaVencer(DocumentoId id, CancellationToken ct = default);

    /// <summary>RF-DOC-06: clave del documento y nombre del titular del trámite, si el documento es de ese trámite.</summary>
    Task<(string Clave, string Titular)?> DatosCotejo(TramiteId tramite, DocumentoId id, CancellationToken ct = default);

    /// <summary>Revisiones manuales del expediente; <c>null</c> si el trámite no existe o no se ve.</summary>
    Task<IReadOnlyList<DocumentoRevision>?> HistorialRevisiones(string folio, CancellationToken ct = default);

    /// <summary>Llave y tipo del archivo, si es de ese trámite.</summary>
    Task<(string Llave, string Mime)?> ArchivoDocumento(string folio, DocumentoId id, CancellationToken ct = default);
}
