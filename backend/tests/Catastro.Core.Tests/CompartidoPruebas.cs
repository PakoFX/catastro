using System.Text.Json;
using Catastro.Core.Cuentas;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;

namespace Catastro.Core.Tests;

// Portadas de crates/core/src/compartido.rs, más las garantías de compatibilidad con Rust.
public class CompartidoPruebas
{
    [Fact]
    public void PaginaAcotada()
    {
        var p = Pagina.Nueva(3, 500);
        Assert.Equal((100L, 200L), (p.Limite, p.Desplazamiento));
        p = Pagina.Nueva(0, null);
        Assert.Equal((20L, 0L), (p.Limite, p.Desplazamiento));
    }

    [Fact]
    public void PermisoIdaYVuelta()
    {
        var p = Permiso.Parse("predio:leer:propios");
        Assert.Equal("propios", p.Alcance);
        Assert.Equal("predio:leer:propios", p.ToString());
        Assert.Throws<ErrorValor>(() => Permiso.Parse("predio:leer"));
        Assert.Throws<ErrorValor>(() => Permiso.Parse("a:b:c:d"));
    }

    [Fact]
    public void RolesConLasClavesDeLaBd()
    {
        Assert.Equal(Rol.Director, EnumBd.Parse<Rol>("DIR"));
        Assert.Equal(8, EnumBd.Todos<Rol>().Count);
        Assert.True(Rol.Ventanilla.EsPersonal() && !Rol.Ciudadano.EsPersonal());
        Assert.Equal("CIU", Rol.Ciudadano.Clave());
    }

    [Fact]
    public void EnumSinEtiquetaUsaSnakeCase()
    {
        Assert.Equal("en_revision", EnumBd.Texto(EstadoTramite.EnRevision));
        Assert.Equal(EstadoTramite.PorPagar, EnumBd.Parse<EstadoTramite>("por_pagar"));
    }

    [Fact]
    public void ContextoExigeRol()
    {
        var ctx = new Contexto(new Actor(new UsuarioId(1), new PersonaId(1), Rol.Cajero), Guid.CreateVersion7());
        Assert.Equal(Rol.Cajero, ctx.ExigirRol(Rol.Cajero, Rol.Director).Rol);
        Assert.Throws<Prohibido>(() => ctx.ExigirRol(Rol.Director));
        Assert.Throws<Prohibido>(() => Contexto.Sistema().ExigirActor());
    }

    [Fact]
    public void SesionVigenteYElevada()
    {
        var ahora = new DateTimeOffset(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
        var s = new Sesion(Guid.CreateVersion7(), new UsuarioId(1), ahora.AddMinutes(-10), ahora.AddHours(8), ahora.AddMinutes(-5), false);
        Assert.True(s.Vigente(ahora) && s.Elevada(ahora) && s.ConSegundoFactor);
        Assert.False((s with { UltimoUso = ahora.AddMinutes(-31) }).Vigente(ahora), "inactividad");
        Assert.False((s with { Revocada = true }).Vigente(ahora));
        Assert.False((s with { MfaEn = ahora.AddMinutes(-40) }).Elevada(ahora));
    }

    [Fact]
    public void HoyEsUtcMenos6()
    {
        IReloj r = new RelojFijo(new DateTimeOffset(2026, 11, 23, 3, 0, 0, TimeSpan.Zero));
        Assert.Equal(new DateOnly(2026, 11, 22), r.Hoy());
    }

    private sealed class RelojFijo(DateTimeOffset ahora) : IReloj
    {
        public DateTimeOffset Ahora() => ahora;
    }
}

/// <summary>
/// La cola de trabajos la comparten el worker de Rust y el de C# durante la migración: el JSON del
/// payload debe ser idéntico al que produce serde (<c>#[serde(tag = "tipo", rename_all = "snake_case")]</c>).
/// </summary>
public class TrabajoJsonPruebas
{
    private static readonly JsonSerializerOptions Opciones = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
        AllowOutOfOrderMetadataProperties = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [Theory]
    [InlineData("""{"tipo":"consultar_cargo","openpay_id":"tr123"}""")]
    [InlineData("""{"tipo":"emitir_recibo","pago_id":7}""")]
    [InlineData("""{"tipo":"conciliar"}""")]
    [InlineData("""{"tipo":"avisar_tramite","tramite_id":3,"estado":"en_revision"}""")]
    [InlineData("""{"tipo":"avisar_recibo_cancelado","recibo_id":12}""")]
    [InlineData("""{"tipo":"enviar_correo","para":"ana@correo.mx","asunto":"Hola","html":"<p>x</p>","texto":"x"}""")]
    public void IdaYVueltaIgualQueSerde(string json)
    {
        var t = JsonSerializer.Deserialize<Trabajo>(json, Opciones)!;
        Assert.Equal(json, JsonSerializer.Serialize(t, Opciones));
    }

    [Fact]
    public void LeeElTipoAunqueJsonbLoMandeAlFinal()
    {
        // jsonb ordena las llaves por longitud: "tipo" puede no venir primero.
        var t = JsonSerializer.Deserialize<Trabajo>("""{"pago_id":7,"tipo":"emitir_recibo"}""", Opciones);
        Assert.Equal(new EmitirRecibo(new PagoId(7)), t);
    }
}

public class PaginacionPruebas
{
    [Fact]
    public void PaginacionValidaSinAcotar()
    {
        var p = Paginacion.Nueva(3, 50);
        Assert.Equal((50L, 100L), (p.Limite, p.Desplazamiento));
        Assert.Equal(20L, Paginacion.Nueva(null, null).Limite);
        Assert.Equal("pagina", Assert.Throws<Validacion>(() => Paginacion.Nueva(0, null)).Campo);
        Assert.Equal("por_pagina", Assert.Throws<Validacion>(() => Paginacion.Nueva(1, 101)).Campo);
        var m = new Pagina<int>([2, 3], 9).Mapear(x => x * 10);
        Assert.Equal([20, 30], m.Elementos);
        Assert.Equal(9L, m.Total);
    }
}
