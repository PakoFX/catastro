using System.Security.Cryptography;
using Catastro.Api.Infra;
using Catastro.Core;
using Catastro.Core.Cuentas;
using Catastro.Core.Puertos;
using Catastro.Core.Valores;

namespace Catastro.Api.Dominio.Cuentas;

/// <summary>Puertos que usan los casos de uso de cuentas.</summary>
public sealed record PuertosCuentas(IHashContrasenas Hash, IAleatorio Azar, IReloj Reloj, string UrlPublica);

/// <summary>Casos de uso de cuentas (portado de dominio/cuentas/servicio.rs). Genéricos sobre la transacción.</summary>
public static class ServicioCuentas
{
    /// <summary>Duración máxima de una sesión; la inactividad la corta antes (30 min).</summary>
    public const int HorasSesion = 12;

    /// <summary>RF-CTA-01/02/03/04: cuenta pendiente + token de verificación + correo en la cola.</summary>
    public static async Task Registrar<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Contexto ctx, Registro r, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(r);
        // Argon2 antes de abrir la transacción: no se retiene una conexión mientras se hashea.
        var hash = await p.Hash.Hashear(r.Contrasena);

        await using var tx = await almacen.Iniciar(ctx, ct);
        // Responde lo mismo haya o no cuenta: quien ya la tiene se entera por su correo.
        string?[] claves = r.EsPersonaMoral
            ? [r.PersonaMoral!.Rfc.Valor]
            : [r.PersonaFisica!.Curp.Valor, r.PersonaFisica.Rfc?.Valor];
        var dueno = await tx.ExisteCorreo(r.Correo, ct) ? r.Correo : null;
        foreach (var k in claves.OfType<string>())
        {
            dueno ??= await tx.CorreoDeCuenta(k, ct);
        }
        if (dueno is { } ya)
        {
            await tx.Encolar(Correos.YaTienesCuenta(ya, $"{p.UrlPublica}/recuperar"), null, ct);
            await tx.Confirmar(ct);
            return;
        }
        var cuenta = new NuevaCuenta(r.PersonaFisica, r.PersonaMoral, r.Correo, r.Celular, hash, (r.EsPersonaMoral ? Rol.Moral : Rol.Ciudadano).Clave());
        UsuarioId id;
        if (await tx.PersonaSinCuenta(claves[0]!, ct) is { } padron)
        {
            // RF-CTA-13: ya está en el padrón. La cuenta nace sobre esa persona, sin cambiarle datos ni ver sus predios.
            var declarado = r.EsPersonaMoral
                ? r.PersonaMoral!.RazonSocial
                : string.Join(' ', new[] { r.PersonaFisica!.Nombre, r.PersonaFisica.PrimerApellido, r.PersonaFisica.SegundoApellido }.OfType<string>());
            if (!padron.SeLlama(declarado))
            {
                await tx.Encolar(Correos.DatosNoCoinciden(r.Correo), null, ct);
                await tx.Confirmar(ct);
                return;
            }
            id = await tx.CrearCuentaDePadron(padron.Id, cuenta, ct);
        }
        else
        {
            id = await tx.CrearCuenta(cuenta, ct);
        }
        var token = p.Azar.Token();
        var proposito = PropositoToken.VerificarCorreo;
        await tx.CrearToken(id, proposito, Hash.Sha256(token), p.Reloj.Ahora() + proposito.Vigencia(), ct);
        await tx.Encolar(Correos.Verificacion(r.Correo, $"{p.UrlPublica}/verificar-correo?token={token}"), null, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>
    /// RF-ADM-01: el administrador da de alta una cuenta del personal. Sin contraseña utilizable:
    /// llega un enlace de 72 h para elegirla (mismo flujo que restablecer). Lo llama el módulo de administración.
    /// </summary>
    public static async Task<UsuarioId> AltaPersonal<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Contexto ctx, Registro r, string claveRol, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(r);
        // r.Contrasena es aleatoria y nadie la conoce: la cuenta no entra hasta usar el enlace.
        var hash = await p.Hash.Hashear(r.Contrasena);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var rol = await tx.RolPorClave((claveRol ?? "").Trim(), ct) ?? throw new Validacion("rol", "Rol desconocido");
        if (!rol.Base.EsPersonal())
        {
            throw new Validacion("rol", "Solo se dan de alta cuentas del personal");
        }
        if (await tx.ExisteCurp(r.Persona!.Curp, ct))
        {
            throw new Conflicto("Ya existe una cuenta con esta CURP");
        }
        if (await tx.ExisteCorreo(r.Correo, ct))
        {
            throw new Conflicto("Ya existe una cuenta con este correo");
        }
        var id = await tx.CrearCuenta(new NuevaCuenta(r.Persona!, r.Correo, r.Celular, hash, rol.Clave), ct);
        // El correo se prueba al usar el enlace, que solo llega ahí.
        await tx.MarcarCorreoVerificado(id, ct);
        var token = p.Azar.Token();
        await tx.CrearToken(id, PropositoToken.RecuperarPassword, Hash.Sha256(token), p.Reloj.Ahora().AddHours(72), ct);
        await tx.Encolar(Correos.Invitacion(r.Correo, rol.Nombre, $"{p.UrlPublica}/restablecer?token={token}"), null, ct);
        await tx.Confirmar(ct);
        return id;
    }

    /// <summary>RF-CTA-04: el enlace del correo activa la cuenta. Un solo uso, 24 h.</summary>
    public static async Task VerificarCorreo<TTx>(IAlmacen<TTx> almacen, IReloj reloj, Contexto ctx, string token, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(reloj);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var id = await tx.ConsumirToken(PropositoToken.VerificarCorreo, Hash.Sha256((token ?? "").Trim()), reloj.Ahora(), ct)
            ?? throw new Validacion("token", "El enlace no es válido o ya venció");
        await tx.MarcarCorreoVerificado(id, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>Espera entre dos enlaces de verificación de la misma cuenta.</summary>
    public const int MinutosEntreEnlaces = 2;

    /// <summary>RF-CTA-04: otro enlace si la cuenta sigue pendiente. No dice si la cuenta existe.</summary>
    public static async Task ReenviarVerificacion<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Contexto ctx, Correo correo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var proposito = PropositoToken.VerificarCorreo;
        if (await tx.UsuarioPorCorreo(correo, ct) is not { Estado: EstadoUsuario.Pendiente } u
            || await tx.TokenReciente(u.Id, proposito, p.Reloj.Ahora().AddMinutes(-MinutosEntreEnlaces), ct))
        {
            return;
        }
        var token = p.Azar.Token();
        await tx.CrearToken(u.Id, proposito, Hash.Sha256(token), p.Reloj.Ahora() + proposito.Vigencia(), ct);
        await tx.Encolar(Correos.Verificacion(u.Correo, $"{p.UrlPublica}/verificar-correo?token={token}"), null, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>Login (RF-CTA-03/06). Mismo error para "no existe" y "contraseña mala".</summary>
    public static async Task<Guid> IniciarSesion<TTx>(IAlmacen<TTx> almacen, IHashContrasenas hash, IReloj reloj, Contexto ctx, IdentificadorAcceso quien, Contrasena contrasena, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IRepoSesiones
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(hash);
        ArgumentNullException.ThrowIfNull(reloj);
        var ahora = reloj.Ahora();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var usuario = await tx.UsuarioPorIdentificador(quien, ct);
        if (usuario is null)
        {
            // Gasta lo mismo que un intento real para no revelar qué cuentas existen.
            await hash.Hashear(contrasena);
            throw new NoAutenticado();
        }
        usuario.PuedeIntentar(ahora);
        if (!await hash.Verificar(contrasena, usuario.PasswordHash))
        {
            usuario.RegistrarFallo(ahora);
            await tx.GuardarAcceso(usuario, ct);
            await tx.Confirmar(ct); // el fallo cuenta aunque se responda error
            throw new NoAutenticado();
        }
        if (usuario.Estado == EstadoUsuario.Pendiente)
        {
            throw new Prohibido("verifica tu correo antes de iniciar sesión");
        }
        usuario.RegistrarExito();
        await tx.GuardarAcceso(usuario, ct);
        var sesion = await tx.CrearSesion(usuario.Id, ahora.AddHours(HorasSesion), ct);
        await tx.Confirmar(ct);
        return sesion;
    }

    public static async Task CerrarSesion<TTx>(IAlmacen<TTx> almacen, Contexto ctx, Guid sesion, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoSesiones
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        await tx.RevocarSesion(sesion, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>
    /// RF-CTA-07: si el correo existe, manda un enlace de 30 min. La respuesta es la misma exista o no,
    /// para no revelar qué correos tienen cuenta.
    /// </summary>
    public static async Task SolicitarRecuperacion<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Contexto ctx, IdentificadorAcceso quien, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var usuario = await tx.UsuarioPorIdentificador(quien, ct);
        if (usuario is null)
        {
            return;
        }
        var token = p.Azar.Token();
        var proposito = PropositoToken.RecuperarPassword;
        await tx.CrearToken(usuario.Id, proposito, Hash.Sha256(token), p.Reloj.Ahora() + proposito.Vigencia(), ct);
        await tx.Encolar(Correos.Recuperacion(usuario.Correo, $"{p.UrlPublica}/restablecer?token={token}"), null, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>RF-CTA-11: manda al correo de la cuenta el código que pide el enlace. No dice si el enlace sirve.</summary>
    public static async Task EnviarCodigo<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Contexto ctx, string token, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        token = (token ?? "").Trim();
        var codigo = p.Azar.Codigo6();
        await using var tx = await almacen.Iniciar(ctx, ct);
        if (await tx.FijarCodigo(Hash.Sha256(token), HashCodigo(token, codigo), p.Reloj.Ahora(), ct) is { } correo)
        {
            await tx.Encolar(Correos.Codigo(correo, codigo), null, ct);
            await tx.Confirmar(ct);
        }
    }

    /// <summary>El código solo vale con su token: sin él, 6 dígitos no dicen nada.</summary>
    private static byte[] HashCodigo(string token, string codigo) => Hash.Sha256($"{token}:{codigo}");

    /// <summary>Cambia la contraseña con el token y su código, desbloquea y revoca todas las sesiones.</summary>
    public static async Task Restablecer<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Contexto ctx, string token, string codigo, Contrasena contrasena, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IRepoSesiones
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        var hash = await p.Hash.Hashear(contrasena);
        await using var tx = await almacen.Iniciar(ctx, ct);
        token = (token ?? "").Trim();
        var uso = await tx.ConsumirTokenConCodigo(Hash.Sha256(token), HashCodigo(token, (codigo ?? "").Trim()), p.Reloj.Ahora(), ct);
        if (uso is UsoCodigo.CodigoMalo)
        {
            await tx.Confirmar(ct); // el intento cuenta aunque se responda error
            throw new Validacion("codigo", "El código no es correcto");
        }
        var id = uso is UsoCodigo.Correcto c ? c.Usuario : throw new Validacion("token", "El enlace no es válido o ya venció; pide uno nuevo");
        await tx.CambiarPassword(id, hash, ct);
        await tx.RevocarSesionesDeUsuario(id, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>RF-CTA-08 paso 1: secreto nuevo para el QR. No se guarda hasta confirmarlo.</summary>
    public static async Task<(string Secreto, string Uri)> IniciarTotp<TTx>(IAlmacen<TTx> almacen, Contexto ctx, UsuarioId usuarioId, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var u = await tx.UsuarioPorId(usuarioId, ct) ?? throw new NoEncontrado("usuario");
        if (u.TieneTotp)
        {
            throw new Conflicto("Ya tienes un segundo factor activo");
        }
        return Totp.NuevoSecreto(u.Correo.Valor);
    }

    /// <summary>RF-CTA-08 paso 2: el primer código válido guarda el secreto (cifrado) y eleva la sesión.</summary>
    public static async Task ConfirmarTotp<TTx>(IAlmacen<TTx> almacen, Totp totp, IReloj reloj, Contexto ctx, Guid sesionId, string secreto, string codigo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IRepoSesiones
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(totp);
        ArgumentNullException.ThrowIfNull(reloj);
        ArgumentNullException.ThrowIfNull(ctx);
        var usuarioId = ctx.ExigirActor().UsuarioId;
        await using var tx = await almacen.Iniciar(ctx, ct);
        var u = await tx.UsuarioPorId(usuarioId, ct) ?? throw new NoEncontrado("usuario");
        if (u.TieneTotp)
        {
            throw new Conflicto("Ya tienes un segundo factor activo");
        }
        bool valido;
        try
        {
            valido = Totp.Verificar(secreto ?? "", (codigo ?? "").Trim(), reloj.Ahora().ToUnixTimeSeconds());
        }
        catch (FormatException e)
        {
            throw Validacion.En("secreto", e);
        }
        if (!valido)
        {
            throw new Validacion("codigo", "El código no es correcto");
        }
        await tx.GuardarTotp(usuarioId, totp.Cifrar(secreto!), ct);
        await tx.ElevarSesion(sesionId, reloj.Ahora(), ct);
        await tx.Confirmar(ct);
    }

    /// <summary>
    /// Código de la app autenticadora: eleva la sesión. Los fallos cuentan para el bloqueo de 5.
    /// No impide reusar el mismo código dentro de su ventana de 30 s (igual que en Rust).
    /// </summary>
    public static async Task VerificarSegundoFactor<TTx>(IAlmacen<TTx> almacen, Totp totp, IReloj reloj, Contexto ctx, Guid sesionId, string codigo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IRepoSesiones
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(totp);
        ArgumentNullException.ThrowIfNull(reloj);
        ArgumentNullException.ThrowIfNull(ctx);
        var usuarioId = ctx.ExigirActor().UsuarioId;
        var ahora = reloj.Ahora();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var u = await tx.UsuarioPorId(usuarioId, ct) ?? throw new NoEncontrado("usuario");
        u.PuedeIntentar(ahora);
        var cifrado = await tx.TotpDe(usuarioId, ct) ?? throw new Conflicto("Primero activa tu segundo factor");
        string secreto;
        try
        {
            secreto = totp.Descifrar(cifrado);
        }
        catch (CryptographicException e)
        {
            throw new ErrorInfra("no se pudo descifrar el secreto TOTP", e);
        }
        if (!Totp.Verificar(secreto, (codigo ?? "").Trim(), ahora.ToUnixTimeSeconds()))
        {
            u.RegistrarFallo(ahora);
            await tx.GuardarAcceso(u, ct);
            await tx.Confirmar(ct);
            throw new Validacion("codigo", "El código no es correcto");
        }
        u.RegistrarExito();
        await tx.GuardarAcceso(u, ct);
        await tx.ElevarSesion(sesionId, ahora, ct);
        await tx.Confirmar(ct);
    }
}
