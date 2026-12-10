using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Tramites;

/// <summary>RF-CAS-04 (#234): qué documento se reabre al regresar una constancia.</summary>
public class DevolucionPruebas
{
    private static readonly Requisito[] Requisitos =
    [
        new("INE", "Identificación oficial", true, null),
        new("ESCRITURA", "Escritura", true, null),
        new("CARTA_PODER", "Carta poder", false, null),
    ];

    private static DocumentoExpediente Doc(long id, string clave, EstadoDocumento estado) =>
        new(new DocumentoId(id), clave, estado, "application/pdf", 10, null, DateTimeOffset.UnixEpoch);

    private static readonly DocumentoExpediente[] Vigentes =
    [
        Doc(1, "INE", EstadoDocumento.AprobadoManual),
        Doc(2, "ESCRITURA", EstadoDocumento.AprobadoAutomatico),
    ];

    [Theory]
    [InlineData("INE", 1)]
    [InlineData(" escritura ", 2)]
    public void ReabreElDocumentoAprobadoDeEseRequisito(string clave, long id) =>
        Assert.Equal(new DocumentoId(id), Devolucion.DocumentoAReabrir(Requisitos, Vigentes, clave));

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("PREDIAL")] // el trámite no lo pide
    [InlineData("CARTA_PODER")] // lo pide, pero no hay documento que reabrir
    public void SinUnDocumentoAprobadoQueReabrirEsValidacion(string? clave)
    {
        var e = Assert.Throws<Validacion>(() => Devolucion.DocumentoAReabrir(Requisitos, Vigentes, clave));
        Assert.Equal("requisito", e.Campo);
    }

    [Fact]
    public void UnoRechazadoOEnRevisionNoSeReabre()
    {
        DocumentoExpediente[] vigentes = [Doc(1, "INE", EstadoDocumento.Rechazado), Doc(2, "ESCRITURA", EstadoDocumento.EnRevisionManual)];
        Assert.Throws<Validacion>(() => Devolucion.DocumentoAReabrir(Requisitos, vigentes, "INE"));
        Assert.Throws<Validacion>(() => Devolucion.DocumentoAReabrir(Requisitos, vigentes, "ESCRITURA"));
    }
}
