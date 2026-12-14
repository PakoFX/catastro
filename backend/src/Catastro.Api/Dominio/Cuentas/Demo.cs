using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Catastro.Core.Cuentas;
using Catastro.Core.Valores;
using Npgsql;

namespace Catastro.Api.Dominio.Cuentas;

/// <summary>
/// Usuarios de demostración, uno por rol, para entrar desde la web (<c>catastro-api demo</c>, solo con
/// <c>PERMITIR_DEMO=1</c>). Datos ficticios. Fuera de local la contraseña sale de <c>DEMO_CONTRASENA</c>:
/// la de este archivo es pública. Portado de crates/api/src/demo.rs (mismas CURP y correos: correrlo
/// después del de Rust no duplica nada).
/// </summary>
public static class Demo
{
    public const string ContrasenaPublica = "demo-catastro-2026";

    public static async Task Sembrar(NpgsqlDataSource fuente, TextWriter salida)
    {
        ArgumentNullException.ThrowIfNull(salida);
        var pg = new PgSistema(fuente); // #812: crear personas sin sesión es cosa del sistema
        var contrasena = Environment.GetEnvironmentVariable("DEMO_CONTRASENA") is { Length: > 0 } c ? c : ContrasenaPublica;
        var hash = await new Argon().Hashear(Contrasena.Nueva(contrasena));
        await salida.WriteLineAsync(contrasena == ContrasenaPublica
            ? $"Contraseña de todos: {ContrasenaPublica}  (el personal enrola su TOTP al entrar)"
            : "Contraseña de todos: la de DEMO_CONTRASENA  (el personal enrola su TOTP al entrar)");
        var porValidar = new List<UsuarioId>();
        foreach (var rol in Enum.GetValues<Rol>())
        {
            var correo = Correo.Nuevo($"{rol.Clave().ToLowerInvariant()}@demo.catastro.example");
            // XAX + letra por rol: CURP válida y fija, para que correr esto dos veces no duplique. B, C, D, F, G
            // y K fueron de NOT, VEN, EDI, CAJ, ANA y AUT: no se reutilizan.
            var letra = rol switch
            {
                Rol.Ciudadano => 'A',
                Rol.Director => 'E',
                Rol.Administrador => 'H',
                Rol.Moral => 'I',
                _ => 'J',
            };
            var curp = Curp.Completar($"XAX{letra}000101HVZXXX0");
            await using var tx = await pg.Iniciar(new Contexto(null, Guid.CreateVersion7()));
            if (await tx.ExisteCorreo(correo) || await tx.ExisteCurp(curp))
            {
                await salida.WriteLineAsync($"  {correo.Valor,-32} {rol.Clave(),-4} ya existía");
                continue;
            }
            var persona = NuevaPersonaFisica.Nueva("DEMO", rol.Clave(), null, curp, null);
            var id = await tx.CrearCuenta(new NuevaCuenta(persona, correo, Celular.Nuevo("2290000000"), hash, rol.Clave()));
            await tx.MarcarCorreoVerificado(id);
            await tx.Confirmar();
            if (rol is Rol.Ciudadano or Rol.Moral)
            {
                porValidar.Add(id);
            }
            await salida.WriteLineAsync($"  {correo.Valor,-32} {rol.Clave(),-4} creado");
        }
        await ValidarIdentidad(pg, porValidar);
        await SinIdentidad(pg, hash, salida);
    }

    /// <summary>#973: ciu@ y mor@ entran con su identidad validada por el Gestor de la demo, como cualquier cuenta.</summary>
    private static async Task ValidarIdentidad(PgSistema pg, List<UsuarioId> cuentas)
    {
        if (cuentas.Count == 0)
        {
            return;
        }
        Usuario? gestor;
        await using (var tx = await pg.Iniciar(new Contexto(null, Guid.CreateVersion7())))
        {
            gestor = await tx.UsuarioPorCorreo(Correo.Nuevo("ges@demo.catastro.example"));
        }
        if (gestor is null)
        {
            return;
        }
        await using var gtx = await pg.Iniciar(new Contexto(new Actor(gestor.Id, gestor.PersonaId, Rol.Gestor), Guid.CreateVersion7()));
        foreach (var id in cuentas)
        {
            await gtx.GuardarDecisionIdentidad(id, "validada", null, gestor.Id);
        }
        await gtx.Confirmar();
    }

    /// <summary>#973: una cuenta ciudadana que aún no entrega su INE, para probar que solo ve «Mi identidad».</summary>
    private static async Task SinIdentidad(PgSistema pg, string hash, TextWriter salida)
    {
        var correo = Correo.Nuevo("sinine@demo.catastro.example");
        await using var tx = await pg.Iniciar(new Contexto(null, Guid.CreateVersion7()));
        if (await tx.ExisteCorreo(correo))
        {
            await salida.WriteLineAsync($"  {correo.Valor,-32} CIU  ya existía (sin INE)");
            return;
        }
        // XAXL: letra que no usa ninguna otra cuenta de la demo.
        var persona = NuevaPersonaFisica.Nueva("DEMO", "SIN INE", null, Curp.Completar("XAXL000101HVZXXX0"), null);
        var id = await tx.CrearCuentaProvisional(new NuevaCuenta(persona, correo, Celular.Nuevo("2290000000"), hash, Rol.Ciudadano.Clave()));
        await tx.MarcarCorreoVerificado(id);
        await tx.Confirmar();
        await salida.WriteLineAsync($"  {correo.Valor,-32} CIU  creado (sin INE)");
    }
}
