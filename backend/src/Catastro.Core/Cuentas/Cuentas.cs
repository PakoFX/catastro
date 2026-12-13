using Catastro.Core.Valores;

namespace Catastro.Core.Cuentas;

// Cuentas y bloqueo por intentos (RF-CTA). Portado de crates/core/src/cuentas.rs.

/// <summary><c>seguridad.estado_usuario</c>.</summary>
public enum EstadoUsuario
{
    Pendiente,
    Verificada,
    Bloqueada,
    Baja,
}

/// <summary>#772: qué pasó al pedir un código de recuperación.</summary>
public enum ResultadoCodigo
{
    /// <summary>Se guardó el código; hay que mandarlo a <see cref="EnvioCodigo.Correo"/>.</summary>
    Enviado,

    /// <summary>El último código salió hace poco: hay que esperar <see cref="EnvioCodigo.EsperaSegundos"/>.</summary>
    Espera,

    /// <summary>El enlace ya gastó sus envíos de código.</summary>
    Agotado,

    /// <summary>El enlace no existe, venció, se usó, se anuló o gastó sus intentos.</summary>
    NoSirve,
}

/// <summary>#772: resultado de pedir un código.</summary>
public sealed record EnvioCodigo(ResultadoCodigo Resultado, Correo? Correo = null, int EsperaSegundos = 0);

/// <summary>#768: desde dónde llegó un inicio de sesión. El agente se recorta a 256 caracteres.</summary>
public sealed record OrigenAcceso(System.Net.IPAddress? Ip, string? Agente)
{
    public static readonly OrigenAcceso Desconocido = new(null, null);
}

/// <summary>#768: por qué falló un inicio de sesión (<c>seguridad.intento_acceso.motivo</c>).</summary>
public enum MotivoFalloAcceso
{
    /// <summary>La contraseña no coincide (o no tiene forma de contraseña).</summary>
    Contrasena,

    /// <summary>La cuenta estaba en su bloqueo temporal: la contraseña no se revisó.</summary>
    Bloqueada,

    /// <summary>El correo, CURP o RFC no tiene cuenta.</summary>
    Inexistente,

    /// <summary>La contraseña es correcta, pero la cuenta está pendiente, bloqueada por la administración o de baja.</summary>
    Inactiva,

    /// <summary>
    /// Contraseña o código del segundo factor equivocado que completó los fallos seguidos: con este intento la cuenta
    /// quedó en su bloqueo temporal (RF-CTA-06).
    /// </summary>
    SeBloqueo,
}

/// <summary>Lo que el login necesita del usuario. El hash solo viaja al puerto <c>IHashContrasenas</c>.</summary>
public sealed class Usuario
{
    public required UsuarioId Id { get; init; }
    public required PersonaId PersonaId { get; init; }
    public required Rol Rol { get; init; }
    public required Correo Correo { get; init; }
    public required string PasswordHash { get; init; }
    public required EstadoUsuario Estado { get; init; }
    public short IntentosFallidos { get; set; }
    public DateTimeOffset? BloqueadoHasta { get; set; }
    public required bool TieneTotp { get; init; }

    /// <summary>Se distingue el bloqueo para avisar cuándo reintentar.</summary>
    public void PuedeIntentar(DateTimeOffset ahora)
    {
        if (Estado == EstadoUsuario.Baja)
        {
            throw new Prohibido("cuenta dada de baja");
        }
        // RF-ADM-01: bloqueo del administrador, sin vencimiento.
        if (Estado == EstadoUsuario.Bloqueada)
        {
            throw new Prohibido("cuenta bloqueada por la administración");
        }
        if (BloqueadoHasta is { } h && h > ahora)
        {
            throw new Prohibido("cuenta bloqueada temporalmente");
        }
    }

    /// <summary>RF-CTA-06: bloqueo temporal por intentos (no el del administrador).</summary>
    public bool BloqueadoTemporalmente(DateTimeOffset ahora) => BloqueadoHasta is { } h && h > ahora;

    public void RegistrarExito()
    {
        IntentosFallidos = 0;
        BloqueadoHasta = null;
    }

    /// <summary>RF-CTA-08: TOTP obligatorio para el personal.</summary>
    public bool RequiereMfa => Rol.EsPersonal();
}

/// <summary>RF-CTA-10: con qué se identifica quien entra o recupera su contraseña: correo, CURP o RFC.</summary>
public sealed record IdentificadorAcceso(Correo? Correo, Curp? Curp, Rfc? Rfc)
{
    /// <summary>Lanza <see cref="ErrorValor"/> si no tiene forma de ninguno de los tres.</summary>
    public static IdentificadorAcceso Nuevo(string texto)
    {
        var t = (texto ?? "").Trim();
        if (t.Contains('@', StringComparison.Ordinal))
        {
            return new(Correo.Nuevo(t), null, null);
        }
        return t.Length == 18 ? new(null, Curp.Nueva(t), null) : new(null, null, Rfc.Nuevo(t));
    }
}

/// <summary>Qué pasó al usar un enlace de recuperación con su código (RF-CTA-11).</summary>
public abstract record UsoCodigo
{
    public sealed record Correcto(UsuarioId Usuario) : UsoCodigo;

    public sealed record CodigoMalo : UsoCodigo;

    /// <summary>El enlace no existe, venció, ya se usó o agotó sus intentos.</summary>
    public sealed record EnlaceInvalido : UsoCodigo;
}

/// <summary>Registro de persona física (RF-CTA-01). Los value objects ya vienen validados.</summary>
public sealed record NuevaPersonaFisica
{
    public required string Nombre { get; init; }
    public required string PrimerApellido { get; init; }
    public string? SegundoApellido { get; init; }
    public required Curp Curp { get; init; }
    public Rfc? Rfc { get; init; }
    public required DateOnly FechaNacimiento { get; init; }
    public required Sexo Sexo { get; init; }

    /// <summary>Nombre obligatorio y el RFC (si viene) coherente con la CURP (mismas 10 primeras).</summary>
    public static NuevaPersonaFisica Nueva(string nombre, string primerApellido, string? segundoApellido, Curp curp, Rfc? rfc)
    {
        ArgumentNullException.ThrowIfNull(curp);
        static string Limpio(string campo, string? s)
        {
            try
            {
                return Valores.Nombre.Limpio(s, Valores.Nombre.MaximoPersona);
            }
            catch (ErrorValor e)
            {
                throw Validacion.En(campo, e);
            }
        }
        var (n, p) = (Limpio("nombre", nombre), Limpio("primer_apellido", primerApellido));
        if (n.Length == 0)
        {
            throw new Validacion("nombre", "El nombre es obligatorio");
        }
        if (p.Length == 0)
        {
            throw new Validacion("primer_apellido", "El primer apellido es obligatorio");
        }
        if (rfc is not null && (rfc.EsPersonaMoral || rfc.Valor[..10] != curp.Valor[..10]))
        {
            throw new Validacion("rfc", "El RFC no corresponde a la CURP");
        }
        var s = Limpio("segundo_apellido", segundoApellido);
        return new NuevaPersonaFisica
        {
            Nombre = n,
            PrimerApellido = p,
            SegundoApellido = s.Length > 0 ? s : null,
            Curp = curp,
            Rfc = rfc,
            FechaNacimiento = curp.FechaNacimiento,
            Sexo = curp.Sexo,
        };
    }
}

/// <summary>Registro de persona moral (RF-CTA-02). Razón social, RFC de 12 y representante legal.</summary>
public sealed record NuevaPersonaMoral
{
    public required string RazonSocial { get; init; }
    public required Rfc Rfc { get; init; }
    public required NuevaPersonaFisica Representante { get; init; }

    public static NuevaPersonaMoral Nueva(string razonSocial, Rfc rfc, NuevaPersonaFisica representante)
    {
        ArgumentNullException.ThrowIfNull(rfc);
        ArgumentNullException.ThrowIfNull(representante);
        string r;
        try
        {
            r = Nombre.Limpio(razonSocial, Nombre.MaximoRazonSocial);
        }
        catch (ErrorValor e)
        {
            throw Validacion.En("razon_social", e);
        }
        if (r.Length == 0)
        {
            throw new Validacion("razon_social", "La razón social es obligatoria");
        }
        if (!rfc.EsPersonaMoral)
        {
            throw new Validacion("rfc", "El RFC de persona moral debe tener 12 caracteres");
        }
        return new NuevaPersonaMoral
        {
            RazonSocial = r,
            Rfc = rfc,
            Representante = representante,
        };
    }
}

/// <param name="PersonaFisica">Datos de la persona física (si es cuenta de persona física).</param>
/// <param name="PersonaMoral">Datos de la persona moral y su representante (si es cuenta de persona moral).</param>
/// <param name="Correo">Correo de la cuenta.</param>
/// <param name="Celular">Celular de la cuenta.</param>
/// <param name="PasswordHash">Hash Argon2id en formato PHC.</param>
/// <param name="Rol">Clave del rol (<c>seguridad.rol.clave</c>): de sistema o creado.</param>
public sealed record NuevaCuenta(
    NuevaPersonaFisica? PersonaFisica,
    NuevaPersonaMoral? PersonaMoral,
    Correo Correo,
    Celular Celular,
    string PasswordHash,
    string Rol)
{
    public NuevaCuenta(NuevaPersonaFisica persona, Correo correo, Celular celular, string passwordHash, string rol)
        : this(persona, null, correo, celular, passwordHash, rol) { }

    public bool EsPersonaMoral => PersonaMoral is not null;
    public NuevaPersonaFisica? Persona => PersonaFisica ?? PersonaMoral?.Representante;
}

public enum PropositoToken
{
    VerificarCorreo,
    RecuperarPassword,

    /// <summary>#592: enlace para pedir que se reactive una cuenta dada de baja.</summary>
    ReactivarCuenta,

    /// <summary>#966: la INE que se sube en el registro, justo después de crear la cuenta.</summary>
    SubirIdentidad,
}

public static class PropositoTokenExtensiones
{
    public static string Texto(this PropositoToken p) => EnumBd.Texto(p);

    public static TimeSpan Vigencia(this PropositoToken p) => p switch
    {
        PropositoToken.VerificarCorreo => TimeSpan.FromHours(ReglasCuentas.HorasVerificarCorreo),
        PropositoToken.ReactivarCuenta => TimeSpan.FromHours(ReglasReactivacion.HorasEnlace),
        PropositoToken.SubirIdentidad => TimeSpan.FromMinutes(ReglasCuentas.MinutosSubirIdentidad),
        _ => TimeSpan.FromMinutes(ReglasCuentas.MinutosRecuperar),
    };
}

/// <summary>#592: lo que pide la persona al solicitar que se reactive su cuenta dada de baja.</summary>
public static class ReglasReactivacion
{
    /// <summary>Vigencia del enlace que llega al correo.</summary>
    public const int HorasEnlace = 24;

    public const int MotivoMinimo = 10;

    public const int MotivoMaximo = 1000;

    /// <summary>El motivo de la persona, sin espacios de más.</summary>
    public static string Motivo(string? texto)
    {
        var limpio = string.Join(' ', (texto ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return limpio.Length switch
        {
            < MotivoMinimo => throw new Validacion("motivo", $"Cuéntanos por qué quieres tu cuenta de vuelta (al menos {MotivoMinimo} caracteres)"),
            > MotivoMaximo => throw new Validacion("motivo", $"El motivo admite hasta {MotivoMaximo} caracteres"),
            _ => limpio,
        };
    }
}

/// <summary>#914 (RF-CTA-14): lo que pide la persona al solicitar la baja de su cuenta.</summary>
public static class ReglasSolicitudBaja
{
    public const int MotivoMinimo = 10;

    public const int MotivoMaximo = 1000;

    /// <summary>El motivo de la persona, sin espacios de más.</summary>
    public static string Motivo(string? texto)
    {
        var limpio = string.Join(' ', (texto ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return limpio.Length switch
        {
            < MotivoMinimo => throw new Validacion("motivo", $"Cuéntanos por qué quieres dar de baja tu cuenta (al menos {MotivoMinimo} caracteres)"),
            > MotivoMaximo => throw new Validacion("motivo", $"El motivo admite hasta {MotivoMaximo} caracteres"),
            _ => limpio,
        };
    }

    /// <summary>Lo que se le dice a quien pide la baja con trámites abiertos.</summary>
    public static string TramitesAbiertos(string folios) =>
        $"Tienes trámites abiertos ({folios}). Espera a que terminen o cancélalos antes de pedir la baja de tu cuenta.";
}

/// <summary>#914: la solicitud de baja de una cuenta, tal como la ve su dueño.</summary>
/// <param name="Estado">pendiente, aprobada o rechazada.</param>
/// <param name="MotivoDecision">Lo que dijo el Administrador al decidirla.</param>
public sealed record SolicitudBajaCuenta(long Id, string Motivo, string Estado, DateTimeOffset PedidaEn, DateTimeOffset? DecididaEn, string? MotivoDecision);

/// <summary>Un rol tal como lo necesita el alta de personal.</summary>
public sealed record RolCuenta(string Clave, string Nombre, Rol Base);

/// <summary>Compara nombres sin distinguir acentos, mayúsculas ni espacios de más.</summary>
public static class Nombres
{
    public static bool Coinciden(string a, string b) => Normal(a) == Normal(b);

    // InvariantGlobalization no descompone acentos: se quitan con una tabla.
    private const string Con = "ÁÀÄÂÃÉÈËÊÍÌÏÎÓÒÖÔÕÚÙÜÛÑÇ";
    private const string Sin = "AAAAAEEEEIIIIOOOOOUUUUNC";

    private static string Normal(string s) => string.Join(' ', new string([.. (s ?? "").ToUpperInvariant()
        .Select(c => Con.IndexOf(c, StringComparison.Ordinal) is >= 0 and var i ? Sin[i] : char.IsLetterOrDigit(c) ? c : ' ')])
        .Split(' ', StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>Cuenta de un ciudadano o persona moral que acaba de verificar su correo.</summary>
/// <param name="Correo">A donde va la bienvenida.</param>
/// <param name="Moral">Persona moral: no tramita hasta que un Gestor valide su identidad.</param>
public sealed record CuentaActivada(Correo Correo, bool Moral);

public interface IRepoCuentas
{
    Task<bool> ExisteCurp(Curp curp, CancellationToken ct = default);

    Task<bool> ExisteRfc(Rfc rfc, CancellationToken ct = default);

    /// <summary>
    /// RF-CTA-13: cuenta con persona provisional. La CURP o el RFC solo se declaran: nada del padrón cambia ni queda
    /// apartado, y se une a su persona al probar quién es.
    /// </summary>
    Task<UsuarioId> CrearCuentaProvisional(NuevaCuenta cuenta, CancellationToken ct = default);

    /// <summary>¿Se le mandó un enlace de ese tipo después de <paramref name="desde"/>?</summary>
    Task<bool> TokenReciente(UsuarioId usuario, PropositoToken proposito, DateTimeOffset desde, CancellationToken ct = default);

    Task<bool> ExisteCorreo(Correo correo, CancellationToken ct = default);

    /// <summary>Inserta persona + usuario en la misma transacción.</summary>
    Task<UsuarioId> CrearCuenta(NuevaCuenta cuenta, CancellationToken ct = default);

    Task<Usuario?> UsuarioPorCorreo(Correo correo, CancellationToken ct = default);

    /// <summary>#606: la cuenta de persona física que ya probó esa CURP (RF-CTA-13). Las de persona moral no cuentan.</summary>
    Task<Usuario?> UsuarioConCurpProbada(Curp curp, CancellationToken ct = default);

    /// <summary>#606: una cuenta de persona física que declaró esa CURP sin probarla todavía.</summary>
    Task<Usuario?> UsuarioConCurpDeclarada(Curp curp, CancellationToken ct = default);

    /// <summary>#606: si otra cuenta ya registró ese celular.</summary>
    Task<bool> ExisteCelular(Celular celular, CancellationToken ct = default);

    /// <summary>#606: si otra cuenta ya tiene ese RFC, probado o declarado (de la persona física o de la empresa).</summary>
    Task<bool> RfcEnOtraCuenta(Rfc rfc, CancellationToken ct = default);

    /// <summary>RF-CTA-10: por correo, o por la CURP o el RFC de la persona dueña de la cuenta.</summary>
    Task<Usuario?> UsuarioPorIdentificador(IdentificadorAcceso id, CancellationToken ct = default);

    /// <summary>
    /// RF-CTA-11: guarda el código de un enlace de recuperación vigente y dice a qué correo mandarlo. Si el enlace no
    /// sirve, ya gastó sus envíos o el último código salió hace menos de <see cref="ReglasCuentas.SegundosEntreCodigos"/>
    /// segundos (#772), no guarda nada y dice por qué.
    /// </summary>
    Task<EnvioCodigo> FijarCodigo(byte[] tokenHash, byte[] codigoHash, DateTimeOffset ahora, CancellationToken ct = default);

    /// <summary>
    /// #767: aparta el aviso de que alguien se registró con el correo o la CURP de esa cuenta. False si ya se mandó uno
    /// después de <paramref name="desde"/>. Atómico: de dos registros simultáneos, uno solo avisa.
    /// </summary>
    Task<bool> ApartarAvisoRegistro(UsuarioId id, DateTimeOffset ahora, DateTimeOffset desde, CancellationToken ct = default);

    /// <summary>RF-CTA-11: usa el enlace solo con el código correcto; si no, cuenta el intento.</summary>
    Task<UsoCodigo> ConsumirTokenConCodigo(byte[] tokenHash, byte[] codigoHash, DateTimeOffset ahora, CancellationToken ct = default);

    Task<Usuario?> UsuarioPorId(UsuarioId id, CancellationToken ct = default);

    /// <summary>
    /// #620: el usuario con su fila bloqueada hasta el fin de la transacción. Los inicios de sesión simultáneos de una
    /// cuenta se forman y cada uno ve los fallos y el bloqueo que dejó el anterior.
    /// </summary>
    Task<Usuario?> UsuarioParaAcceso(UsuarioId id, CancellationToken ct = default);

    /// <summary>Secreto TOTP ya cifrado por la aplicación; <paramref name="paso"/> es el del código que lo confirmó.</summary>
    Task GuardarTotp(UsuarioId id, byte[] cifrado, long paso, CancellationToken ct = default);

    /// <summary>
    /// Marca usado el paso TOTP si es posterior al último aceptado. False si ese código (o uno anterior)
    /// ya se usó. Atómico: de dos peticiones simultáneas con el mismo código, solo una gana.
    /// </summary>
    Task<bool> UsarPasoTotp(UsuarioId id, long paso, CancellationToken ct = default);

    Task<byte[]?> TotpDe(UsuarioId id, CancellationToken ct = default);

    /// <summary>RF-CTA-15 (#889): cambia los códigos de recuperación de la cuenta por estas huellas; los anteriores ya no sirven.</summary>
    Task GuardarCodigosRecuperacion(UsuarioId id, IReadOnlyList<byte[]> huellas, CancellationToken ct = default);

    /// <summary>
    /// RF-CTA-15: marca usado el código con esa huella si es de la cuenta y no se ha usado. Atómico: de dos peticiones
    /// simultáneas con el mismo código, solo una gana.
    /// </summary>
    Task<bool> UsarCodigoRecuperacion(UsuarioId id, byte[] huella, DateTimeOffset ahora, CancellationToken ct = default);

    /// <summary>RF-CTA-15: códigos sin usar; <c>null</c> si la cuenta no tiene app autenticadora.</summary>
    Task<int?> CodigosRecuperacionRestantes(UsuarioId id, CancellationToken ct = default);

    /// <summary>RF-CTA-15: quita la app autenticadora propia y sus códigos, para configurarla otra vez.</summary>
    Task QuitarTotp(UsuarioId id, CancellationToken ct = default);

    /// <summary>Persiste intentos y bloqueo tras un acceso correcto (los deja en cero).</summary>
    Task GuardarAcceso(Usuario usuario, CancellationToken ct = default);

    /// <summary>
    /// RF-CTA-06: suma un fallo en la base, en un solo UPDATE (dos intentos al mismo tiempo no se pisan).
    /// Al llegar a <see cref="ReglasCuentas.MaxIntentos"/> bloquea <see cref="ReglasCuentas.MinutosBloqueo"/> minutos y reinicia el contador.
    /// Devuelve hasta cuándo quedó bloqueada si este fallo la bloqueó; <c>null</c> si no.
    /// </summary>
    Task<DateTimeOffset?> RegistrarFalloAcceso(UsuarioId id, DateTimeOffset ahora, CancellationToken ct = default);

    /// <summary>#768: anota un intento de inicio de sesión. <paramref name="motivo"/> es <c>null</c> si entró.</summary>
    Task RegistrarIntentoAcceso(UsuarioId? id, OrigenAcceso origen, MotivoFalloAcceso? motivo, DateTimeOffset ahora, CancellationToken ct = default);

    /// <summary>Guarda SOLO el sha256 del token.</summary>
    Task CrearToken(UsuarioId usuarioId, PropositoToken proposito, byte[] tokenHash, DateTimeOffset expira, CancellationToken ct = default);

    /// <summary>
    /// Como <see cref="CrearToken"/>, pero solo si la cuenta no recibió uno del mismo propósito desde
    /// <paramref name="desde"/>. False si hay que esperar. Serializa por cuenta: de diez solicitudes
    /// simultáneas, solo una crea el token.
    /// </summary>
    Task<bool> CrearTokenSiYaEspero(UsuarioId usuarioId, PropositoToken proposito, byte[] tokenHash, DateTimeOffset expira, DateTimeOffset desde, CancellationToken ct = default);

    /// <summary>Marca usado y devuelve el dueño si existía, no estaba usado y no expiró.</summary>
    Task<UsuarioId?> ConsumirToken(PropositoToken proposito, byte[] tokenHash, DateTimeOffset ahora, CancellationToken ct = default);

    /// <summary>#681: ¿el token ya se usó y el correo de su cuenta está verificado? Solo lo sabe quien tiene el enlace.</summary>
    Task<bool> TokenUsadoConCorreoVerificado(PropositoToken proposito, byte[] tokenHash, CancellationToken ct = default);

    /// <summary>#914: deja la solicitud de baja de la cuenta si no tiene otra pendiente. <c>null</c> si ya había una.</summary>
    Task<SolicitudBajaCuenta?> PedirBaja(UsuarioId id, string motivo, CancellationToken ct = default);

    /// <summary>#914: la última solicitud de baja de la cuenta, decidida o no.</summary>
    Task<SolicitudBajaCuenta?> UltimaSolicitudBaja(UsuarioId id, CancellationToken ct = default);

    /// <summary>#914: los folios de los trámites abiertos de la cuenta, separados por coma, o <c>null</c> si no tiene.</summary>
    Task<string?> FoliosAbiertos(UsuarioId id, CancellationToken ct = default);

    /// <summary>#592: ¿la cuenta ya tiene una solicitud de reactivación sin decidir?</summary>
    Task<bool> TieneReactivacionPendiente(UsuarioId id, CancellationToken ct = default);

    /// <summary>
    /// #592: deja la solicitud de reactivación si la cuenta sigue dada de baja y no tiene otra pendiente.
    /// <c>false</c> si no se guardó.
    /// </summary>
    Task<bool> PedirReactivacion(UsuarioId id, string motivo, CancellationToken ct = default);

    /// <summary>
    /// Marca el correo como verificado. Devuelve la cuenta solo si con esto se activó (estaba pendiente) y es de un
    /// ciudadano o de una persona moral: a ellos les llega la bienvenida, una sola vez.
    /// </summary>
    Task<CuentaActivada?> MarcarCorreoVerificado(UsuarioId id, CancellationToken ct = default);

    Task CambiarPassword(UsuarioId id, string hash, CancellationToken ct = default);

    /// <summary>Rol por su clave (de sistema o creado), para el alta de personal.</summary>
    Task<RolCuenta?> RolPorClave(string clave, CancellationToken ct = default);

    /// <summary>RF-46: reto de un solo uso para probar posesion de e.firma.</summary>
    Task<Guid> CrearRetoEfirma(UsuarioId usuarioId, Guid sesionId, byte[] reto, DateTimeOffset expira, CancellationToken ct = default);
    Task<DatosRetoEfirma?> RetoEfirma(Guid retoId, CancellationToken ct = default);
    Task ConsumirRetoEfirma(Guid retoId, DateTimeOffset cuando, CancellationToken ct = default);
    Task<CertificadoEfirma?> CertificadoEfirma(UsuarioId usuarioId, CancellationToken ct = default);
    Task<bool> ExisteHuellaEfirmaDeOtroUsuario(byte[] huellaSha256, UsuarioId usuarioId, CancellationToken ct = default);
    Task<bool> GuardarCertificadoEfirma(UsuarioId usuarioId, CertificadoEfirma cert, CancellationToken ct = default);
    Task<string?> RfcDeUsuario(UsuarioId id, CancellationToken ct = default);
    Task<string?> NombreDeUsuario(UsuarioId id, CancellationToken ct = default);
}
