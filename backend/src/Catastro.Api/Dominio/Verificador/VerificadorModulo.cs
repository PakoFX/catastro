using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Catastro.Api.Infra;
using Catastro.Core;
using Catastro.Core.Tramites;
using Dapper;
using Microsoft.AspNetCore.Http.HttpResults;
using Npgsql;

namespace Catastro.Api.Dominio.Verificador;

/// <summary>
/// Verificador público del QR (RF-43, RF-45). Sin sesión y con el rol <c>catastro_publico</c>, que solo lee
/// <c>tramites.v_verificador_publico</c> e inserta en <c>auditoria.verificacion_qr</c>. La autenticidad se
/// prueba con la firma Ed25519 sobre la carga canónica, no con la BD. Portado de dominio/verificador.rs.
/// </summary>
public sealed class VerificadorModulo : IModulo
{
    /// <summary>Lo que se puede decir en público de un documento: nunca nombres ni montos.</summary>
    /// <param name="Resultado"><c>vigente</c>, <c>vencido</c>, <c>sustituido</c>, <c>cancelado</c> o <c>firma_invalida</c>.</param>
    /// <param name="Tipo"><c>cedula</c>, <c>no_adeudo</c>, <c>recibo_oficial</c>, <c>orden_pago</c> o <c>acuse</c>.</param>
    /// <param name="VigenteHasta"><c>null</c> = no vence (recibo, acuse).</param>
    public sealed record VerificacionDocumento(string Resultado, string Tipo, string Folio, string? Clave, DateTimeOffset EmitidoEn, DateOnly? VigenteHasta);

    /// <summary>Sal de la IP anonimizada: aleatoria por proceso; un reinicio la cambia (no se puede seguir a nadie entre días).</summary>
    private static readonly byte[] Sal = RandomNumberGenerator.GetBytes(32);

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGet("/verificar/{uuid:guid}", Verificar).WithTags("verificador").WithName("verificar")
            .WithSummary("Estado efectivo de un documento firmado por su UUID público (el del QR). Cada consulta queda registrada.")
            .ProducesProblem(404).ProducesProblem(429).RequireRateLimiting(LimitePorIp.Verificador);
    }

    private static byte[] IpAnonima(System.Net.IPAddress ip) =>
        SHA256.HashData([.. Sal, .. Encoding.UTF8.GetBytes(DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)), .. Encoding.UTF8.GetBytes(ip.ToString())]);

    private sealed record Fila(long Id, string Tipo, string Folio, string? Clave, string Estado, DateTime EmitidoEn, DateOnly? VigenteHasta, string Carga, byte[] Firma, byte[] ClavePublica);

    private static async Task<Ok<VerificacionDocumento>> Verificar(Guid uuid, [FromKeyedServices("publico")] NpgsqlDataSource publico, HttpContext http, CancellationToken ct)
    {
        await using var c = await publico.OpenConnectionAsync(ct);
        var f = await c.QuerySingleOrDefaultAsync<Fila>(new CommandDefinition(
            """
            SELECT documento_emitido_id AS id, tipo, folio, clave, estado, emitido_en, vigente_hasta,
                   carga_firmada::text AS carga, firma, clave_publica
              FROM tramites.v_verificador_publico WHERE uuid_publico = @uuid
            """,
            new { uuid },
            cancellationToken: ct));

        VerificacionDocumento? respuesta = null;
        if (f is not null)
        {
            bool autentica;
            try
            {
                var carga = CargaFirmada.DesdeJson(f.Carga);
                autentica = carga.Uuid == uuid && Ed25519.Verificar(f.ClavePublica, carga.Canonica(), f.Firma);
            }
            catch (Exception e) when (e is JsonException or FormatException)
            {
                autentica = false;
            }
            var resultado = (autentica, f.Estado) switch
            {
                (false, _) => "firma_invalida",
                (true, "vencido") => "vencido",
                (true, "sustituido") => "sustituido",
                (true, "cancelado") => "cancelado",
                _ => "vigente",
            };
            var clave = f.Tipo == "recibo_oficial" ? null : f.Clave;
            respuesta = new VerificacionDocumento(
                resultado, f.Tipo, f.Folio, clave, new DateTimeOffset(DateTime.SpecifyKind(f.EmitidoEn, DateTimeKind.Utc)), f.VigenteHasta);
        }
        await c.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO auditoria.verificacion_qr (documento_emitido_id, uuid_consultado, firma_valida, resultado, ip_hash)
            VALUES (@id, @uuid, @valida, @resultado, @ip)
            """,
            new
            {
                id = f?.Id,
                uuid,
                valida = respuesta is null ? (bool?)null : respuesta.Resultado != "firma_invalida",
                resultado = respuesta?.Resultado ?? "no_existe",
                ip = http.Connection.RemoteIpAddress is { } ip ? IpAnonima(ip) : null,
            },
            cancellationToken: ct));
        return respuesta is null ? throw new NoEncontrado("documento") : TypedResults.Ok(respuesta);
    }
}
