using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Valores;
using Dapper;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// Preparación de datos para las pruebas de integración, con el DUEÑO de las tablas (no pasa por RLS).
/// Sirve para probar cualquier módulo sin depender del login del módulo de cuentas:
/// <code>
/// var (http, usuario) = await Escenario.ClienteCon(api, Rol.Director);
/// var r = await http.GetAsync(new Uri("/api/v1/predios", UriKind.Relative));
/// </code>
/// </summary>
public static class Escenario
{
    private static string UrlDueno => Entorno.CadenaNpgsql(
        Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")
        ?? throw new InvalidOperationException("falta DATABASE_URL_MIGRACIONES (.env.test)"));

    /// <summary>Persona + usuario activo del rol dado. Correo y CURP únicos por llamada.</summary>
    public static async Task<UsuarioId> Usuario(Rol rol)
    {
        await using var c = new NpgsqlConnection(UrlDueno);
        await c.OpenAsync();
        var curp = CurpUnica();
        var persona = await c.ExecuteScalarAsync<long>(
            """
            INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, apellido_materno, curp, rfc)
            VALUES ('fisica', 'Prueba', 'Integración', NULL, @curp, NULL) RETURNING persona_id
            """,
            new { curp = curp.Valor });
        var id = await c.ExecuteScalarAsync<long>(
            """
            INSERT INTO seguridad.usuario (persona_id, rol_id, correo, celular, password_hash, correo_verificado_en)
            SELECT @persona, rol_id, @correo::citext, '+522291234567', 'x', now() FROM seguridad.rol WHERE clave = @rol
            RETURNING usuario_id
            """,
            new { persona, correo = $"prueba-{Guid.CreateVersion7():N}@correo.mx", rol = rol.Clave() });
        return new UsuarioId(id);
    }

    /// <summary>CURP válida (con su dígito verificador) y casi seguro no usada: 20³ × 26 combinaciones.</summary>
    public static Curp CurpUnica()
    {
        const string letras = "BCDFGHJKLMNPQRSTVWXZ";
        var r = Random.Shared;
        return Curp.Completar(
            "XEXX010101HVZ" + new string([.. Enumerable.Range(0, 3).Select(_ => letras[r.Next(letras.Length)])])
            + (char)('A' + r.Next(26)));
    }

    /// <summary>
    /// Sesión vigente de 8 h. El personal la recibe con segundo factor confirmado (RF-CTA-08),
    /// así las pruebas de cada módulo no tienen que pasar por TOTP.
    /// </summary>
    public static async Task<Guid> Sesion(UsuarioId usuario, Rol rol)
    {
        await using var c = new NpgsqlConnection(UrlDueno);
        await c.OpenAsync();
        return await c.ExecuteScalarAsync<Guid>(
            """
            INSERT INTO seguridad.sesion (usuario_id, expira, mfa_en)
            VALUES (@u, now() + interval '8 hours', CASE WHEN @personal THEN now() END)
            RETURNING sesion_id
            """,
            new { u = usuario.Valor, personal = rol.EsPersonal() });
    }

    /// <summary>Cliente HTTP con la cookie de sesión de un usuario nuevo del rol dado.</summary>
    public static async Task<(HttpClient Http, UsuarioId Usuario)> ClienteCon(ApiDePrueba api, Rol rol)
    {
        ArgumentNullException.ThrowIfNull(api);
        var usuario = await Usuario(rol);
        var sesion = await Sesion(usuario, rol);
        var http = api.CreateClient();
        http.DefaultRequestHeaders.Add("Cookie", $"{Catastro.Api.Sesiones.Sesion.Cookie}={sesion}");
        return (http, usuario);
    }
}
