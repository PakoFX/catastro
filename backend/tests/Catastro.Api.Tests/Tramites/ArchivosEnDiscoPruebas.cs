using Catastro.Api.Infra;

namespace Catastro.Api.Tests.Tramites;

/// <summary><c>ARCHIVOS=disco</c> (solo local): lo guardado se lee otra vez, aun con otra instancia (la API reiniciada).</summary>
public sealed class ArchivosEnDiscoPruebas : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"archivos-{Guid.CreateVersion7():N}");

    public void Dispose()
    {
        if (Directory.Exists(_carpeta))
        {
            Directory.Delete(_carpeta, recursive: true);
        }
    }

    [Fact]
    public async Task SobreviveAReiniciar()
    {
        await new ArchivosEnDisco(_carpeta).Guardar("tramites/CAT-2026-000001/cedula.pdf", "application/pdf", [1, 2, 3]);
        Assert.Equal([1, 2, 3], await new ArchivosEnDisco(_carpeta).Leer("tramites/CAT-2026-000001/cedula.pdf"));
    }

    [Fact]
    public async Task LoQueNoExisteDaFileNotFound() =>
        await Assert.ThrowsAsync<FileNotFoundException>(() => new ArchivosEnDisco(_carpeta).Leer("no/existe.pdf"));

    [Fact]
    public async Task NoSaleDeSuCarpeta() =>
        await Assert.ThrowsAsync<ArgumentException>(() => new ArchivosEnDisco(_carpeta).Guardar("../fuera.pdf", "application/pdf", [1]));
}
