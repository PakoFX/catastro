using Catastro.Core.Cuentas;
using Catastro.Core.Valores;

namespace Catastro.Core.Tests.Cuentas;

// Portadas de crates/core/src/cuentas.rs.
public class CuentasPruebas
{
    private static Usuario NuevoUsuario() => new()
    {
        Id = new UsuarioId(1),
        PersonaId = new PersonaId(1),
        Rol = Rol.Ciudadano,
        Correo = Correo.Nuevo("a@b.mx"),
        PasswordHash = "",
        Estado = EstadoUsuario.Verificada,
        TieneTotp = false,
    };

    // El conteo de fallos vive en la base (un UPDATE atómico); lo prueban las de integración.
    [Fact]
    public void BloqueoTemporalVenceSolo()
    {
        var ahora = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var u = NuevoUsuario();
        Assert.False(u.BloqueadoTemporalmente(ahora));
        u.PuedeIntentar(ahora);
        u.BloqueadoHasta = ahora.AddMinutes(ReglasCuentas.MinutosBloqueo);
        Assert.True(u.BloqueadoTemporalmente(ahora));
        Assert.Throws<Prohibido>(() => u.PuedeIntentar(ahora));
        Assert.False(u.BloqueadoTemporalmente(ahora.AddMinutes(16)));
        u.PuedeIntentar(ahora.AddMinutes(16));
    }

    [Fact]
    public void BajaYBloqueoAdministrativo()
    {
        var ahora = DateTimeOffset.UtcNow;
        Assert.Throws<Prohibido>(() => new Usuario
        {
            Id = new UsuarioId(1),
            PersonaId = new PersonaId(1),
            Rol = Rol.Director,
            Correo = Correo.Nuevo("a@b.mx"),
            PasswordHash = "",
            Estado = EstadoUsuario.Bloqueada,
            TieneTotp = false,
        }.PuedeIntentar(ahora));
        Assert.True(new Usuario
        {
            Id = new UsuarioId(1),
            PersonaId = new PersonaId(1),
            Rol = Rol.Director,
            Correo = Correo.Nuevo("a@b.mx"),
            PasswordHash = "",
            Estado = EstadoUsuario.Verificada,
            TieneTotp = false,
        }.RequiereMfa);
    }

    [Fact]
    public void PersonaFisicaCoherente()
    {
        var curp = Curp.Nueva("LOOA531113HTCPBN07");
        var p = NuevaPersonaFisica.Nueva(" andrés  manuel ", "lópez", "", curp, null);
        Assert.Equal("ANDRÉS MANUEL", p.Nombre);
        Assert.Null(p.SegundoApellido);
        Assert.Equal(new DateOnly(1953, 11, 13), p.FechaNacimiento);
        Assert.Equal("rfc", Assert.Throws<Validacion>(
            () => NuevaPersonaFisica.Nueva("A", "B", null, curp, Rfc.Nuevo("GODE561231GR8"))).Campo);
        NuevaPersonaFisica.Nueva("A", "B", null, curp, Rfc.Nuevo("LOOA531113AB1"));
        Assert.Equal("nombre", Assert.Throws<Validacion>(() => NuevaPersonaFisica.Nueva("  ", "B", null, curp, null)).Campo);
    }

    [Fact]
    public void SesionPorInactividad()
    {
        var t0 = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var s = new Sesion(Guid.Empty, new UsuarioId(1), t0, t0.AddHours(12), null, false);
        Assert.True(s.Vigente(t0.AddMinutes(29)));
        Assert.False(s.Vigente(t0.AddMinutes(31)));
        Assert.False(s.Elevada(t0));
    }

    [Fact]
    public void PropositosConLasEtiquetasDeLaBd()
    {
        Assert.Equal("cambiar_correo", PropositoToken.CambiarCorreo.Texto());
        Assert.Equal(TimeSpan.FromHours(24), PropositoToken.CambiarCorreo.Vigencia());
        Assert.Equal("verificar_correo", PropositoToken.VerificarCorreo.Texto());
        Assert.Equal("recuperar_password", PropositoToken.RecuperarPassword.Texto());
        Assert.Equal(TimeSpan.FromMinutes(30), PropositoToken.RecuperarPassword.Vigencia());
    }
}
