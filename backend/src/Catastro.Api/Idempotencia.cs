using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Dapper;

namespace Catastro.Api;

/// <summary>
/// <c>Idempotency-Key</c> (ERS §11.2): obligatorio en lo que cobra o emite. Portado de idempotencia.rs.
///
/// La primera solicitud con una clave reserva la fila (<c>seguridad.idempotencia</c>) en su propia
/// transacción, corre el handler y guarda la respuesta. Un reintento con la misma clave y el mismo
/// cuerpo recibe esa respuesta sin volver a ejecutar nada; con otro cuerpo, 422; mientras la primera
/// sigue en curso, 409. Si la primera falla se borra la reserva para poder reintentar.
/// </summary>
public sealed record ClaveIdempotencia(string Valor)
{
    public const string Encabezado = "Idempotency-Key";

    /// <summary>8 a 128 de <c>[A-Za-z0-9_-]</c> (un UUID sirve).</summary>
    public static bool Valida(string c) =>
        c.Length is >= 8 and <= 128 && c.All(x => char.IsAsciiLetterOrDigit(x) || x is '-' or '_');

    public static ValueTask<ClaveIdempotencia?> BindAsync(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var c = http.Request.Headers[Encabezado].ToString();
        return Valida(c)
            ? ValueTask.FromResult<ClaveIdempotencia?>(new ClaveIdempotencia(c))
            : throw new Validacion(Encabezado, "Falta el encabezado Idempotency-Key (8 a 128 letras, dígitos, - o _)");
    }
}

public static class Idempotencia
{
    /// <summary>SHA-256 de <c>alcance ‖ 0x00 ‖ JSON del cuerpo</c>, en hexadecimal.</summary>
    internal static string Huella(string alcance, object cuerpo)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(cuerpo, cuerpo.GetType(), Json.Opciones);
        byte[] datos = [.. Encoding.UTF8.GetBytes(alcance), 0, .. json];
        return Convert.ToHexStringLower(SHA256.HashData(datos));
    }

    private sealed record Previa(string Huella, short? Codigo, string? Respuesta);

    /// <summary>
    /// Corre <paramref name="f"/> una sola vez por (usuario, clave). <paramref name="alcance"/> identifica la operación
    /// (método + ruta con sus parámetros) para que la clave no se reuse en otra.
    /// </summary>
    public static async Task<IResult> UnaVez<T>(
        Pg pg,
        Contexto ctx,
        ClaveIdempotencia clave,
        string alcance,
        object cuerpo,
        Func<Task<(int Codigo, T Cuerpo)>> f,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pg);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(clave);
        ArgumentNullException.ThrowIfNull(f);
        var usuario = ctx.ExigirActor().UsuarioId.Valor;
        var huella = Huella(alcance, cuerpo);

        await using (var tx = await pg.Iniciar(ctx, ct))
        {
            var reservada = await tx.Conexion.ExecuteScalarAsync<bool?>(tx.Cmd(
                """
                INSERT INTO seguridad.idempotencia (usuario_id, clave, huella) VALUES (@usuario, @clave, @huella)
                ON CONFLICT DO NOTHING RETURNING true
                """,
                new { usuario, clave = clave.Valor, huella },
                ct)) is true;
            if (!reservada)
            {
                var previa = await tx.Conexion.QuerySingleAsync<Previa>(tx.Cmd(
                    "SELECT huella, codigo, respuesta::text AS respuesta FROM seguridad.idempotencia WHERE usuario_id = @usuario AND clave = @clave",
                    new { usuario, clave = clave.Valor },
                    ct));
                await tx.Confirmar(ct);
                if (previa.Huella != huella)
                {
                    throw new Validacion(ClaveIdempotencia.Encabezado, "Esa clave ya se usó con otra solicitud");
                }
                return previa is { Codigo: { } c, Respuesta: { } r }
                    ? Results.Text(r, "application/json", Encoding.UTF8, c)
                    : throw new Conflicto("Esa solicitud sigue en proceso; espera un momento");
            }
            await tx.Confirmar(ct);
        }

        (int Codigo, T Cuerpo) resultado;
        try
        {
            resultado = await f();
        }
        catch
        {
            await using var tx = await pg.Iniciar(ctx, CancellationToken.None);
            await tx.Conexion.ExecuteAsync(tx.Cmd(
                "DELETE FROM seguridad.idempotencia WHERE usuario_id = @usuario AND clave = @clave",
                new { usuario, clave = clave.Valor }, CancellationToken.None));
            await tx.Confirmar(CancellationToken.None);
            throw;
        }

        var respuesta = JsonSerializer.Serialize(resultado.Cuerpo, Json.Opciones);
        await using (var tx = await pg.Iniciar(ctx, CancellationToken.None))
        {
            await tx.Conexion.ExecuteAsync(tx.Cmd(
                "UPDATE seguridad.idempotencia SET codigo = @codigo, respuesta = @respuesta::jsonb WHERE usuario_id = @usuario AND clave = @clave",
                new { usuario, clave = clave.Valor, codigo = (short)resultado.Codigo, respuesta }, CancellationToken.None));
            await tx.Confirmar(CancellationToken.None);
        }
        return Results.Json(resultado.Cuerpo, Json.Opciones, statusCode: resultado.Codigo);
    }
}
