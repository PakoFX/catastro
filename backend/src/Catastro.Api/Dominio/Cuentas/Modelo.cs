using System.Text.Json.Serialization;
using Catastro.Core;
using Catastro.Core.Cuentas;
using Catastro.Core.Valores;

namespace Catastro.Api.Dominio.Cuentas;

// DTOs de cuentas (portado de dominio/cuentas/modelo.rs). Lo que entra se convierte en value
// objects; si algo no es válido se responden TODOS los campos con error a la vez.

/// <summary>Registro de persona física (RF-CTA-01) o persona moral (RF-CTA-02).</summary>
[method: JsonConstructor]
public sealed record SolicitudRegistro(
    string? TipoPersona,
    string? RazonSocial,
    string? Nombre,
    string? PrimerApellido,
    string? SegundoApellido,
    string? Curp,
    string? Rfc,
    string Correo,
    string Celular,
    string Contrasena)
{
    public SolicitudRegistro(
        string nombre,
        string primerApellido,
        string? segundoApellido,
        string curp,
        string? rfc,
        string correo,
        string celular,
        string contrasena)
        : this(null, null, nombre, primerApellido, segundoApellido, curp, rfc, correo, celular, contrasena) { }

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

        var correo = Campo("correo", () => Core.Valores.Correo.Nuevo(Correo ?? ""));
        var celular = Campo("celular", () => Core.Valores.Celular.Nuevo(Celular ?? ""));
        var contrasena = Campo("contrasena", () => Core.Valores.Contrasena.Elegida(Contrasena ?? ""));

        // #623: sin caracteres ocultos y con un tope de largo.
        Campo("nombre", () => Core.Valores.Nombre.Limpio(Nombre, Core.Valores.Nombre.MaximoPersona));
        Campo("primer_apellido", () => Core.Valores.Nombre.Limpio(PrimerApellido, Core.Valores.Nombre.MaximoPersona));
        Campo("segundo_apellido", () => Core.Valores.Nombre.Limpio(SegundoApellido, Core.Valores.Nombre.MaximoPersona));

        var esMoral = string.Equals(TipoPersona?.Trim(), "moral", StringComparison.OrdinalIgnoreCase);

        if (esMoral)
        {
            var razon = (RazonSocial ?? "").Trim();
            Campo("razon_social", () => Core.Valores.Nombre.Limpio(razon, Core.Valores.Nombre.MaximoRazonSocial));
            if (razon.Length == 0)
            {
                errores["razon_social"] = "La razón social es obligatoria";
            }

            var rfc = string.IsNullOrWhiteSpace(Rfc)
                ? null
                : Campo("rfc", () =>
                {
                    var r = Core.Valores.Rfc.Nuevo(Rfc);
                    if (!r.EsPersonaMoral)
                    {
                        throw new ErrorValor("El RFC de persona moral debe tener 12 caracteres");
                    }
                    return r;
                });
            if (string.IsNullOrWhiteSpace(Rfc))
            {
                errores["rfc"] = "El RFC es obligatorio para persona moral";
            }

            var curp = Campo("curp", () => Core.Valores.Curp.Nueva(Curp ?? ""));
            var nombre = (Nombre ?? "").Trim();
            var primerApellido = (PrimerApellido ?? "").Trim();
            if (nombre.Length == 0)
            {
                errores["nombre"] = "El nombre del representante es obligatorio";
            }
            if (primerApellido.Length == 0)
            {
                errores["primer_apellido"] = "El primer apellido del representante es obligatorio";
            }

            if (errores.Count > 0)
            {
                throw new ValidacionCampos(errores);
            }

            var representante = NuevaPersonaFisica.Nueva(nombre, primerApellido, SegundoApellido, curp!, null);
            var moral = NuevaPersonaMoral.Nueva(razon, rfc!, representante);
            return new Registro(null, moral, correo!, celular!, contrasena!);
        }
        else
        {
            var curp = Campo("curp", () => Core.Valores.Curp.Nueva(Curp ?? ""));
            var rfc = string.IsNullOrWhiteSpace(Rfc) ? null : Campo("rfc", () => Core.Valores.Rfc.Nuevo(Rfc));
            var nombre = (Nombre ?? "").Trim();
            var primerApellido = (PrimerApellido ?? "").Trim();
            if (nombre.Length == 0)
            {
                errores["nombre"] = "El nombre es obligatorio";
            }
            if (primerApellido.Length == 0)
            {
                errores["primer_apellido"] = "El primer apellido es obligatorio";
            }

            if (errores.Count > 0)
            {
                throw new ValidacionCampos(errores);
            }

            var persona = NuevaPersonaFisica.Nueva(nombre, primerApellido, SegundoApellido, curp!, rfc);
            return new Registro(persona, null, correo!, celular!, contrasena!);
        }
    }
}

public sealed record Registro(
    NuevaPersonaFisica? PersonaFisica,
    NuevaPersonaMoral? PersonaMoral,
    Correo Correo,
    Celular Celular,
    Contrasena Contrasena)
{
    public Registro(NuevaPersonaFisica persona, Correo correo, Celular celular, Contrasena contrasena)
        : this(persona, null, correo, celular, contrasena) { }

    public bool EsPersonaMoral => PersonaMoral is not null;
    public NuevaPersonaFisica? Persona => PersonaFisica ?? PersonaMoral?.Representante;
}

/// <param name="CurpEnOtraCuenta">#606: otra cuenta declaró esa CURP sin probarla. No detiene el registro; la pantalla lo avisa.</param>
/// <param name="TokenIdentidad">#966: de un solo uso y por 60 minutos; con él se sube la INE en <c>POST /cuentas/registro/ine</c>.</param>
public sealed record CuentaCreada(string Estado, string Mensaje, bool CurpEnOtraCuenta, string TokenIdentidad);

/// <summary>#606: lo que la pantalla de registro avisa aunque la cuenta sí se cree.</summary>
/// <param name="TokenIdentidad">#966: para subir la INE enseguida, sin sesión.</param>
public sealed record ResultadoRegistro(bool CurpEnOtraCuenta, string TokenIdentidad);

/// <param name="Token">El que llegó en el enlace del correo.</param>
public sealed record SolicitudVerificacion(string Token);

public sealed record SolicitudCambioCorreo(string CorreoNuevo, string Contrasena)
{
    public Correo Validar()
    {
        try
        {
            return Correo.Nuevo(CorreoNuevo ?? "");
        }
        catch (ErrorValor e)
        {
            throw Validacion.En("correo_nuevo", e);
        }
    }
}

public sealed record SolicitudCambioCelular(string Celular)
{
    public Celular Validar()
    {
        if (Celular is not { Length: 10 } || !Celular.All(char.IsAsciiDigit))
        {
            throw new Validacion("celular", "Escribe los 10 dígitos del celular");
        }
        try
        {
            return Core.Valores.Celular.Nuevo(Celular);
        }
        catch (ErrorValor e)
        {
            throw Validacion.En("celular", e);
        }
    }
}

/// <summary>#772: qué pasó al pedir un código de recuperación.</summary>
/// <param name="Enviado"><c>false</c> si el último código salió hace menos de 60 s: no se mandó otro.</param>
/// <param name="EsperaSegundos">Cuánto falta para poder pedir otro código.</param>
public sealed record EnvioDeCodigo(bool Enviado, int EsperaSegundos);

/// <param name="YaVerificado">#681: el enlace ya se había usado y el correo ya estaba confirmado; no se cambió nada.</param>
public sealed record CorreoVerificado(bool YaVerificado);

/// <param name="Correo">Correo, CURP o RFC de la cuenta (RF-CTA-10).</param>
public sealed record SolicitudSesion(string Correo, string Contrasena);

/// <summary>#914: el motivo de la baja y la contraseña que confirma que quien la pide es el dueño de la cuenta.</summary>
/// <param name="Motivo">Por qué quiere dar de baja su cuenta (10 a 1000 caracteres).</param>
public sealed record SolicitudDeBaja(string? Motivo, string? Contrasena);

/// <summary>#914: la solicitud de baja de la cuenta de quien pregunta.</summary>
/// <param name="Estado">pendiente, aprobada o rechazada.</param>
/// <param name="MotivoDecision">Lo que respondió el Administrador, si ya la decidió.</param>
public sealed record SolicitudBajaDto(long Id, string Motivo, string Estado, DateTimeOffset PedidaEn, DateTimeOffset? DecididaEn, string? MotivoDecision)
{
    public static SolicitudBajaDto De(SolicitudBajaCuenta s) => new(s.Id, s.Motivo, s.Estado, s.PedidaEn, s.DecididaEn, s.MotivoDecision);
}

/// <param name="Solicitud">La última solicitud de baja de la cuenta, o <c>null</c> si nunca pidió una.</param>
public sealed record MiSolicitudBaja(SolicitudBajaDto? Solicitud);

/// <param name="Rol">Clave del rol base (<c>CIU</c>, <c>DIR</c>…).</param>
/// <param name="Elevada">Segundo factor reciente (acciones sensibles del ciudadano).</param>
/// <param name="SegundoFactor">TOTP confirmado en esta sesión; sin él el personal no puede operar.</param>
/// <param name="Permisos">Permisos del rol, <c>recurso:accion:alcance</c>.</param>
/// <param name="TieneLlaveFirma">#703: si el Director puede firmar con su llave; <c>null</c> en los demás roles.</param>
/// <param name="CodigosRecuperacion">RF-CTA-15 (#889): códigos de recuperación sin usar; <c>null</c> si no tiene app autenticadora.</param>
public sealed record SesionActual(string Rol, bool Elevada, bool SegundoFactor, IReadOnlyList<string> Permisos, string? Nombre, bool? TieneLlaveFirma, int? CodigosRecuperacion);

/// <param name="Correo">Correo, CURP o RFC de la cuenta (RF-CTA-10).</param>
public sealed record SolicitudRecuperacion(string Correo);

/// <param name="Token">El del enlace que llegó al correo.</param>
/// <param name="Motivo">Por qué quiere su cuenta de vuelta (10 a 1000 caracteres).</param>
public sealed record SolicitudReactivacionCuenta(string Token, string Motivo);

/// <param name="Codigo">Los 6 dígitos que llegaron al correo (RF-CTA-11).</param>
public sealed record SolicitudRestablecer(string Token, string Codigo, string Contrasena);

/// <param name="Secreto">Secreto en base32 (captura manual).</param>
/// <param name="Uri">URI <c>otpauth://</c> para mostrar como QR.</param>
/// <param name="QrPng">Codigo QR como PNG en base64.</param>
public sealed record NuevoTotp(string Secreto, string Uri, string QrPng);

public sealed record ConfirmarTotp(string Secreto, string Codigo);

public sealed record CodigoTotp(string Codigo);

/// <param name="Codigos">RF-CTA-15 (#889): diez códigos de recuperación de un solo uso. Solo se muestran esta vez.</param>
public sealed record CodigosRecuperacionNuevos(IReadOnlyList<string> Codigos);

public sealed record SolicitudReenvio(string Correo);
