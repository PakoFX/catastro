namespace Catastro.Core;

/// <summary>
/// Errores del dominio (equivalen a <c>ErrorDominio</c> de Rust). La API los traduce a problem+json:
/// Validacion → 422, NoEncontrado → 404, NoAutenticado → 401, Prohibido/SeparacionFunciones → 403,
/// TransicionInvalida/Conflicto → 409, DemasiadosIntentos → 429, ErrorInfra → 500.
/// </summary>
public abstract class ErrorDominio : Exception
{
    protected ErrorDominio(string mensaje) : base(mensaje) { }

    protected ErrorDominio(string mensaje, Exception? interno) : base(mensaje, interno) { }
}

/// <summary>Un dato no pasa sus reglas; <see cref="Campo"/> es el campo del formulario que lo produjo.</summary>
public sealed class Validacion(string campo, string mensaje) : ErrorDominio($"{campo}: {mensaje}")
{
    public string Campo { get; } = campo;
    public string Mensaje { get; } = mensaje;

    /// <summary>Ata un error de value object al campo del formulario que lo produjo.</summary>
    public static Validacion En(string campo, Exception error) => new(campo, error?.Message ?? "");
}

public sealed class NoEncontrado(string que) : ErrorDominio($"no se encontró {que}");

public sealed class TransicionInvalida(string entidad, string estado, string evento)
    : ErrorDominio($"{entidad}: no se puede «{evento}» en estado «{estado}»");

/// <summary>Credenciales malas o sesión ausente: el mismo mensaje para no revelar cuál.</summary>
public sealed class NoAutenticado() : ErrorDominio("no autenticado");

public sealed class Prohibido(string motivo) : ErrorDominio(motivo)
{
    public string Motivo { get; } = motivo;
}

/// <summary>
/// RF-CTA-08: la operación es sensible y el segundo factor de la sesión tiene más de 30 minutos.
/// La web lo reconoce por su tipo y pide confirmar el código otra vez.
/// </summary>
public sealed class SegundoFactorVencido() : ErrorDominio("confirma otra vez tu segundo factor para esta operación");

/// <summary>
/// #913 (RF-CTA-13): el ciudadano o la persona moral todavía no confirma su identidad en «Mi identidad». Sin ella no
/// inicia trámites ni vincula predios. La web lo reconoce por su tipo y lleva a «Mi identidad».
/// </summary>
public sealed class IdentidadPendiente() : ErrorDominio("primero confirma tu identidad en «Mi identidad»");

/// <summary>ERS §4.2: quien captura no autoriza, el editor no autoriza sus trazos…</summary>
public sealed class SeparacionFunciones(string motivo) : ErrorDominio(motivo)
{
    public string Motivo { get; } = motivo;
}

public sealed class Conflicto(string motivo) : ErrorDominio(motivo)
{
    public string Motivo { get; } = motivo;
}

/// <summary>Límite de intentos (vinculación de predios): 429.</summary>
public sealed class DemasiadosIntentos(string motivo) : ErrorDominio(motivo)
{
    public string Motivo { get; } = motivo;
}

/// <summary>Falla técnica (BD caída, timeout del proveedor). El cliente ve un 500 genérico; el detalle va al registro.</summary>
public sealed class ErrorInfra(string mensaje, Exception? interno = null) : ErrorDominio(mensaje, interno);
