using Catastro.Api.Infra;

namespace Catastro.Api.Tests;

/// <summary>
/// #699: <c>dotnet run --project</c> arranca en la carpeta del proyecto; la ruta relativa de la llave del <c>.env</c>
/// (<c>./secrets/firma_dev.key</c>) se busca también desde la raíz del repo.
/// </summary>
public sealed class RutaLlavePruebas : IDisposable
{
    private const string Relativa = "./secrets/firma_dev.key";
    private readonly string _raiz = Directory.CreateTempSubdirectory("repo-").FullName;
    private readonly string _proyecto;

    public RutaLlavePruebas()
    {
        Directory.CreateDirectory(Path.Combine(_raiz, "db", "migrations"));
        _proyecto = Directory.CreateDirectory(Path.Combine(_raiz, "backend", "src", "Catastro.Api")).FullName;
    }

    public void Dispose() => Directory.Delete(_raiz, recursive: true);

    private static void Crear(string ruta)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        File.WriteAllText(ruta, "x");
    }

    [Fact]
    public void DesdeElProyectoEncuentraLaLlaveDeLaRaizDelRepo()
    {
        var enRaiz = Path.Combine(_raiz, "secrets", "firma_dev.key");
        Crear(enRaiz);
        Assert.Equal(enRaiz, LlaveLocal.Resolver(Relativa, _proyecto));
    }

    [Fact]
    public void SiExisteDesdeElDirectorioDeTrabajoSeQuedaAhi()
    {
        // Quien ya corrió `make llave` la tiene en la carpeta del proyecto: sigue firmando con esa.
        Crear(Path.Combine(_proyecto, "secrets", "firma_dev.key"));
        Crear(Path.Combine(_raiz, "secrets", "firma_dev.key"));
        Assert.Equal(Relativa, LlaveLocal.Resolver(Relativa, _proyecto));
    }

    [Fact]
    public void SinLlaveApuntaALaRaizParaCrearlaAhi() =>
        Assert.Equal(Path.Combine(_raiz, "secrets", "firma_dev.key"), LlaveLocal.Resolver(Relativa, _proyecto));

    [Fact]
    public void LaRutaAbsolutaNoCambia() =>
        Assert.Equal("/run/secrets/catastro/firma.key", LlaveLocal.Resolver("/run/secrets/catastro/firma.key", _proyecto));

    [Fact]
    public void FueraDeUnRepoSeQuedaComoViene()
    {
        var suelta = Directory.CreateTempSubdirectory("sin-repo-").FullName;
        try
        {
            Assert.Equal(Relativa, LlaveLocal.Resolver(Relativa, suelta));
        }
        finally
        {
            Directory.Delete(suelta);
        }
    }
}
