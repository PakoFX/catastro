namespace Catastro.Core.Cuentas;

// La parte de cuentas que necesita la base (el extractor de sesión). El resto del módulo
// (registro, login, TOTP, recuperación) se porta con el módulo de cuentas.

public static class ReglasCuentas
{
    public const short MaxIntentos = 5;
    public const int MinutosBloqueo = 15;
    public const int MinutosInactividad = 30;
    public const int HorasVerificarCorreo = 24;
    public const int MinutosRecuperar = 30;

    /// <summary>#966: tiempo para subir la INE con el token que devuelve el registro.</summary>
    public const int MinutosSubirIdentidad = 60;

    /// <summary>RF-CTA-07: un enlace de recuperación por cuenta en este lapso; las demás solicitudes no mandan nada.</summary>
    public const int SegundosEntreRecuperaciones = 60;
    public const int MaxEnviosCodigo = 3;

    /// <summary>#772: espera entre dos envíos de código con el mismo enlace; un doble clic ya no gasta los envíos.</summary>
    public const int SegundosEntreCodigos = 60;

    /// <summary>#767: un aviso por cuenta en este lapso cuando alguien se registra con su correo o su CURP.</summary>
    public const int MinutosEntreAvisosRegistro = 15;
    public const int MaxIntentosCodigo = 5;
}

public sealed record Sesion(
    Guid Id,
    UsuarioId UsuarioId,
    DateTimeOffset UltimoUso,
    DateTimeOffset Expira,
    DateTimeOffset? MfaEn,
    bool Revocada)
{
    private static readonly TimeSpan Inactividad = TimeSpan.FromMinutes(ReglasCuentas.MinutosInactividad);

    public bool Vigente(DateTimeOffset ahora) => !Revocada && ahora < Expira && ahora - UltimoUso < Inactividad;

    /// <summary>El personal no hace nada sin segundo factor en esta sesión (RF-CTA-08).</summary>
    public bool ConSegundoFactor => MfaEn is not null;

    /// <summary>Acción sensible del ciudadano: segundo factor en los últimos 30 minutos.</summary>
    public bool Elevada(DateTimeOffset ahora) => MfaEn is { } m && ahora - m < Inactividad;
}

public interface IRepoSesiones
{
    /// <summary>Crea la sesión; <paramref name="origen"/> guarda la IP y el navegador (#768).</summary>
    Task<Guid> CrearSesion(UsuarioId usuarioId, DateTimeOffset expira, OrigenAcceso? origen = null, CancellationToken ct = default);

    Task<(Sesion Sesion, Actor Actor)?> BuscarSesion(Guid id, CancellationToken ct = default);

    Task TocarSesion(Guid id, DateTimeOffset ahora, CancellationToken ct = default);

    Task ElevarSesion(Guid id, DateTimeOffset ahora, CancellationToken ct = default);

    Task RevocarSesion(Guid id, CancellationToken ct = default);

    /// <summary>Tras cambiar la contraseña: ninguna sesión vieja sigue viva.</summary>
    Task RevocarSesionesDeUsuario(UsuarioId usuarioId, CancellationToken ct = default);

    /// <summary>Permisos del rol de la cuenta (su clave real, no la base).</summary>
    Task<IReadOnlyList<Permiso>> Permisos(UsuarioId usuarioId, CancellationToken ct = default);
}
