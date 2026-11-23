using Catastro.Core;
using Catastro.Core.Cuentas;
using Catastro.Core.Valores;

namespace Catastro.Api.Dominio.Cuentas;

// DTOs de cuentas (portado de dominio/cuentas/modelo.rs). Lo que entra se convierte en value
// objects; si algo no es válido se responden TODOS los campos con error a la vez.

/// <summary>Registro de persona física (RF-CTA-01).</summary>
public sealed record SolicitudRegistro(
    string Nombre,
    string PrimerApellido,
    string? SegundoApellido,
    string Curp,
    string? Rfc,
    string Correo,
    string Celular,
    string Contrasena)
{
    public Registro Validar()
    {
        var errores = new SortedDictionary<string, string>(StringComparer.Ordinal);
        T? Campo<T>(string nombre, Func<T> f) where T : class
        {
            try
            {
                return f();
            }
            catch (ErrorValor e)
            {
                errores[nombre] = e.Message;
                return null;
            }
        }
        var curp = Campo("curp", () => Core.Valores.Curp.Nueva(Curp));
        var rfc = string.IsNullOrWhiteSpace(Rfc) ? null : Campo("rfc", () => Core.Valores.Rfc.Nuevo(Rfc));
        var correo = Campo("correo", () => Core.Valores.Correo.Nuevo(Correo));
        var celular = Campo("celular", () => Core.Valores.Celular.Nuevo(Celular));
        var contrasena = Campo("contrasena", () => Core.Valores.Contrasena.Nueva(Contrasena));
        if (errores.Count > 0)
        {
            throw new ValidacionCampos(errores);
        }
        var persona = NuevaPersonaFisica.Nueva(Nombre, PrimerApellido, SegundoApellido, curp!, rfc);
        return new Registro(persona, correo!, celular!, contrasena!);
    }
}

public sealed record Registro(NuevaPersonaFisica Persona, Correo Correo, Celular Celular, Contrasena Contrasena);

public sealed record CuentaCreada(string Estado, string Mensaje);

/// <param name="Token">El que llegó en el enlace del correo.</param>
public sealed record SolicitudVerificacion(string Token);

public sealed record SolicitudSesion(string Correo, string Contrasena);

/// <param name="Rol">Clave del rol base (<c>CIU</c>, <c>DIR</c>…).</param>
/// <param name="Elevada">Segundo factor reciente (acciones sensibles del ciudadano).</param>
/// <param name="SegundoFactor">TOTP confirmado en esta sesión; sin él el personal no puede operar.</param>
/// <param name="Permisos">Permisos del rol, <c>recurso:accion:alcance</c>.</param>
public sealed record SesionActual(string Rol, bool Elevada, bool SegundoFactor, IReadOnlyList<string> Permisos);

public sealed record SolicitudRecuperacion(string Correo);

public sealed record SolicitudRestablecer(string Token, string Contrasena);

/// <param name="Secreto">Secreto en base32 (captura manual).</param>
/// <param name="Uri">URI <c>otpauth://</c> para mostrar como QR.</param>
public sealed record NuevoTotp(string Secreto, string Uri);

public sealed record ConfirmarTotp(string Secreto, string Codigo);

public sealed record CodigoTotp(string Codigo);
