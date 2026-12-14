using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Dapper;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// #973 (RF-CTA-13, RF-CTA-16): la migración que regresa a «sin enviar» las cuentas que se dieron por probadas sin que un
/// Gestor revisara su INE. Corre su SQL otra vez en una transacción que se deshace al final. Va en la colección sin
/// paralelo: el UPDATE toca a todas las cuentas ciudadanas de la base de pruebas.
/// </summary>
[Trait("Category", "Integracion")]
[Collection(RepartoSinParalelo.Nombre)]
public sealed class IdentidadCuentasViejasPruebas
{
    private const string Migracion = "202612141941_cuentas_sin_ine_entregan_identidad.sql";

    [Fact]
    public async Task Rf_Cta_16_LaCuentaProbadaSinIneVuelveASinEnviarYLaValidadaPorElGestorNoCambia()
    {
        // Antes de #913, vincular con el folio del recibo ponía identidad_probada = true sin INE.
        var conFolio = await Escenario.Usuario(Rol.Ciudadano);
        var moral = await Escenario.Usuario(Rol.Moral);
        var validada = await Escenario.Usuario(Rol.Ciudadano);
        var enRevision = await Escenario.Usuario(Rol.Ciudadano);
        var gestor = await Escenario.Usuario(Rol.Gestor);
        await Escenario.Sql(
            """
            INSERT INTO seguridad.validacion_identidad (usuario_id, estado, revisada_por, revisada_en) VALUES (@validada, 'validada', @gestor, now());
            INSERT INTO seguridad.validacion_identidad (usuario_id, estado) VALUES (@enRevision, 'por_revisar');
            """,
            new { validada = validada.Valor, enRevision = enRevision.Valor, gestor = gestor.Valor });

        var sql = await File.ReadAllTextAsync(Path.Combine(Migrador.Carpeta(), Migracion));
        await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(
            Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES") ?? throw new InvalidOperationException("falta DATABASE_URL_MIGRACIONES")));
        await c.OpenAsync();
        await using var tx = await c.BeginTransactionAsync();
        await c.ExecuteAsync(sql, transaction: tx);

        async Task<bool> Probada(UsuarioId u) => await c.ExecuteScalarAsync<bool>(
            "SELECT identidad_probada FROM seguridad.usuario WHERE usuario_id = @u", new { u = u.Valor }, tx);
        Assert.False(await Probada(conFolio));
        Assert.False(await Probada(moral));
        Assert.True(await Probada(validada));
        // Ya la había enviado: queda en revisión, no en «sin enviar».
        Assert.False(await Probada(enRevision));
        Assert.Equal("por_revisar", await c.ExecuteScalarAsync<string>(
            "SELECT estado FROM seguridad.validacion_identidad WHERE usuario_id = @u", new { u = enRevision.Valor }, tx));
        // El personal no cambia.
        Assert.True(await Probada(gestor));
        await tx.RollbackAsync();
    }
}
