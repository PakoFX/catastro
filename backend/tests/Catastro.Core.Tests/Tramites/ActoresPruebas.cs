using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Tramites;

// Tarea 6 de docs/pendientes.md: quién hizo cada paso. El personal ve nombres; el ciudadano, el rol.
public class ActoresPruebas
{
    [Fact]
    public void ConNombreSeMuestraElNombre()
    {
        Assert.Equal("Ana Pérez", ReglasActores.Quien(new ActorEvento(Rol.Gestor, " Ana Pérez ", false)));
        Assert.Equal("Luis Gómez", ReglasActores.Quien(new ActorEvento(Rol.Ciudadano, "Luis Gómez", true)));
    }

    [Fact]
    public void SinNombreSeMuestraElRol()
    {
        Assert.Equal("Gestor de casos", ReglasActores.Quien(new ActorEvento(Rol.Gestor, null, false)));
        Assert.Equal("Director", ReglasActores.Quien(new ActorEvento(Rol.Director, null, false)));
        Assert.Equal("Gestor de casos", ReglasActores.Quien(new ActorEvento(Rol.Gestor, "", false)));
    }

    [Fact]
    public void ElSolicitanteSinNombreEsSolicitante()
    {
        Assert.Equal(ReglasActores.Solicitante, ReglasActores.Quien(new ActorEvento(Rol.Ciudadano, null, true)));
        // Un Gestor que tramita a nombre de alguien también es el solicitante de ese trámite.
        Assert.Equal(ReglasActores.Solicitante, ReglasActores.Quien(new ActorEvento(Rol.Gestor, null, true)));
    }

    [Fact]
    public void SinUsuarioLoHizoElSistema()
    {
        Assert.Equal(ReglasActores.Sistema, ReglasActores.Quien(new ActorEvento(null, null, false)));
        Assert.Equal(ReglasActores.Sistema, ReglasActores.Quien(null));
    }
}
