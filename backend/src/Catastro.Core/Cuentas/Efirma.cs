namespace Catastro.Core.Cuentas;

public static class ReglasEfirma
{
    public static readonly TimeSpan VigenciaReto = TimeSpan.FromMinutes(5);
}

public sealed record CertificadoEfirma(
    byte[] Der,
    byte[] HuellaSha256,
    string? NumeroSerie,
    string? Rfc,
    string? Curp,
    string? Sujeto,
    DateTimeOffset VigenteDesde,
    DateTimeOffset VigenteHasta);

public sealed record RetoEfirma(Guid RetoId, byte[] Reto, DateTimeOffset ExpiraEn);

public sealed record DatosRetoEfirma(
    Guid RetoId,
    UsuarioId UsuarioId,
    Guid SesionId,
    byte[] Reto,
    DateTimeOffset ExpiraEn,
    bool Consumido);
