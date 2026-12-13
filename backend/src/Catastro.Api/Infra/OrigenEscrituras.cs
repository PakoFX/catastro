using Catastro.Core;

namespace Catastro.Api.Infra;

/// <summary>
/// #872: defensa en profundidad contra CSRF. Una escritura (POST, PUT, PATCH o DELETE) que trae <c>Origin</c> solo pasa si
/// viene del mismo sitio (el <c>Host</c> de la petición), de la URL pública o de un origen de CORS permitido. Sin
/// <c>Origin</c> pasa: los navegadores lo mandan en toda escritura entre sitios, y quien no lo manda (curl, el webhook de
/// Openpay) no lleva la cookie de nadie. Hasta ahora solo protegía la cookie <c>SameSite=Strict</c>, y las subidas
/// multipart, que un formulario de otro sitio sí puede enviar, no tienen antiforgery.
/// </summary>
public static class OrigenEscrituras
{
    public const string Motivo = "La solicitud viene de otro sitio";

    private static readonly HashSet<string> Escrituras = new(StringComparer.OrdinalIgnoreCase) { "POST", "PUT", "PATCH", "DELETE" };

    /// <summary>Si una escritura con este <paramref name="origen"/> se acepta.</summary>
    public static bool Permitido(string metodo, string? origen, string host, IEnumerable<string> permitidos)
    {
        ArgumentNullException.ThrowIfNull(permitidos);
        if (!Escrituras.Contains(metodo) || string.IsNullOrEmpty(origen))
        {
            return true;
        }
        // «null» (iframe aislado, archivo local) o algo que no es una URL: no es el sitio.
        if (!Uri.TryCreate(origen, UriKind.Absolute, out var o) || o.Scheme is not ("http" or "https"))
        {
            return false;
        }
        return string.Equals(o.Authority, host, StringComparison.OrdinalIgnoreCase)
            || permitidos.Any(p => Uri.TryCreate(p, UriKind.Absolute, out var u)
                && string.Equals(u.GetLeftPart(UriPartial.Authority), o.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase));
    }

    public static IApplicationBuilder UsarOrigenEscrituras(this IApplicationBuilder app, Configuracion config)
    {
        ArgumentNullException.ThrowIfNull(config);
        string[] permitidos = [config.UrlPublica, .. config.OrigenesCors];
        return app.Use(async (http, siguiente) =>
        {
            var r = http.Request;
            if (!Permitido(r.Method, r.Headers.Origin.ToString(), r.Host.Value ?? "", permitidos))
            {
                await Problemas.Escribir(http, Problemas.De(new Prohibido(Motivo)));
                return;
            }
            await siguiente(http);
        });
    }
}
