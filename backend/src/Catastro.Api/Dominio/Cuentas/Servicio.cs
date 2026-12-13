using System.Globalization;
using System.Security.Cryptography;
using Catastro.Api.Infra;
using Catastro.Core;
using Catastro.Core.Administracion;
using Catastro.Core.Cuentas;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;

namespace Catastro.Api.Dominio.Cuentas;

/// <summary>Puertos que usan los casos de uso de cuentas.</summary>
public sealed record PuertosCuentas(IHashContrasenas Hash, IAleatorio Azar, IReloj Reloj, string UrlPublica);

/// <summary>Casos de uso de cuentas (portado de dominio/cuentas/servicio.rs). Genéricos sobre la transacción.</summary>
public static class ServicioCuentas
{
    /// <summary>Duración máxima de una sesión; la inactividad la corta antes (30 min).</summary>
    public const int HorasSesion = 12;

    /// <summary>
    /// RF-CTA-01/02/03/04: cuenta pendiente + token de verificación + correo en la cola.
    /// #606 (petición del profe): si el correo ya tiene cuenta, o la CURP ya la probó otra cuenta, no se crea otra: la
    /// pantalla lo dice en cada campo (422) y a la dueña le llega un aviso. Un celular o un RFC que ya están en otra cuenta
    /// también detienen el registro, sin correo. Una CURP solo declarada por otra cuenta no lo detiene (RF-CTA-13: nadie
    /// aparta una CURP ajena), pero se avisa en la respuesta y a esa cuenta. La CURP del representante de una persona
    /// moral no cuenta.
    /// </summary>
    public static async Task<ResultadoRegistro> Registrar<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Contexto ctx, Registro r, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(r);
        // Argon2 antes de abrir la transacción: no se retiene una conexión mientras se hashea.
        var hash = await p.Hash.Hashear(r.Contrasena);

        await using var tx = await almacen.Iniciar(ctx, ct);
        var campos = new SortedDictionary<string, string>(StringComparer.Ordinal);
        // #767: a cada cuenta le llega un aviso cada 15 minutos, por muchos registros que alguien intente con sus datos.
        async Task Avisar(Usuario u, Trabajo aviso)
        {
            var ahora = p.Reloj.Ahora();
            if (!await tx.ApartarAvisoRegistro(u.Id, ahora, ahora.AddMinutes(-ReglasCuentas.MinutosEntreAvisosRegistro), ct))
            {
                return;
            }
            // #592: si la cuenta está dada de baja, en vez de recuperar la contraseña se le ofrece pedir que la reactiven.
            if (u.Estado == EstadoUsuario.Baja)
            {
                await AvisarReactivacion(tx, p, u, ct);
            }
            else
            {
                await tx.Encolar(aviso, null, ct);
            }
        }
        var porCorreo = await tx.UsuarioPorCorreo(r.Correo, ct);
        if (porCorreo is not null)
        {
            campos["correo"] = "Este correo ya está registrado en otra cuenta. Si es tuyo, inicia sesión o recupera tu contraseña.";
            await Avisar(porCorreo, Correos.YaTienesCuenta(r.Correo, $"{p.UrlPublica}/recuperar"));
        }
        var curpRepetida = false;
        if (!r.EsPersonaMoral)
        {
            var probada = await tx.UsuarioConCurpProbada(r.Persona!.Curp, ct);
            var porCurp = probada ?? await tx.UsuarioConCurpDeclarada(r.Persona!.Curp, ct);
            if (probada is { Estado: EstadoUsuario.Baja })
            {
                // #619: la identidad es de una cuenta dada de baja. No se abre otra (los predios y trámites son de esa
                // persona): se le manda al correo de esa cuenta el enlace para pedir que la reactiven (#592).
                campos["curp"] = "Esta CURP es de una cuenta dada de baja. Enviamos al correo de esa cuenta un enlace para pedir que la reactiven.";
            }
            else if (probada is not null)
            {
                campos["curp"] = "Esta CURP ya está registrada en otra cuenta. Si es tuya, inicia sesión o recupera tu contraseña.";
            }
            curpRepetida = porCurp is not null;
            if (porCurp is not null && porCurp.Id != porCorreo?.Id)
            {
                await Avisar(porCurp, Correos.IntentoConTuCurp(porCurp.Correo, $"{p.UrlPublica}/recuperar"));
            }
        }
        if (await tx.ExisteCelular(r.Celular, ct))
        {
            campos["celular"] = "Este celular ya está registrado en otra cuenta. Escribe otro número.";
        }
        if ((r.PersonaMoral?.Rfc ?? r.PersonaFisica?.Rfc) is { } rfc && await tx.RfcEnOtraCuenta(rfc, ct))
        {
            campos["rfc"] = "Este RFC ya está registrado en otra cuenta. Revisa que esté bien escrito.";
        }
        if (campos.Count > 0)
        {
            // Los avisos a la dueña salen aunque el registro no proceda.
            await tx.Confirmar(ct);
            throw new ValidacionCampos(campos);
        }
        // RF-CTA-13: no se consulta el padrón, así el registro no dice si una CURP o un RFC están ahí ni aparta su cuenta.
        var id = await tx.CrearCuentaProvisional(
            new NuevaCuenta(r.PersonaFisica, r.PersonaMoral, r.Correo, r.Celular, hash, (r.EsPersonaMoral ? Rol.Moral : Rol.Ciudadano).Clave()), ct);
        var token = p.Azar.Token();
        var proposito = PropositoToken.VerificarCorreo;
        await tx.CrearToken(id, proposito, Hash.Sha256(token), p.Reloj.Ahora() + proposito.Vigencia(), ct);
        await tx.Encolar(Correos.Verificacion(r.Correo, $"{p.UrlPublica}/verificar-correo?token={token}"), null, ct);
        // RF-CTA-05: la CURP declarada (la de la persona o la del representante) se confirma con RENAPO desde la cola.
        await tx.Encolar(new ConsultarCurp(id.Valor), null, ct);
        await tx.Confirmar(ct);
        return new ResultadoRegistro(curpRepetida);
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

    /// <summary>
    /// #869 (RF-ADM-01): el administrador reenvía la invitación de alguien del personal que todavía no elige su contraseña.
    /// El enlace anterior queda anulado y el nuevo vale 72 h. Queda en la bitácora.
    /// </summary>
    public static async Task ReenviarInvitacion<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Contexto ctx, UsuarioId id, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IRepoAdministracion, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var d = await tx.DetalleUsuarioAdmin(id, ct) ?? throw new NoEncontrado("usuario");
        if (d.InvitacionVence is null)
        {
            throw new Conflicto("Esta cuenta no tiene una invitación pendiente: ya eligió su contraseña o no fue invitada");
        }
        var token = p.Azar.Token();
        var vence = p.Reloj.Ahora().AddHours(72);
        await tx.CrearToken(id, PropositoToken.RecuperarPassword, Hash.Sha256(token), vence, ct);
        await tx.Encolar(Correos.Invitacion(Correo.Nuevo(d.Resumen.Correo), d.Resumen.RolNombre, $"{p.UrlPublica}/restablecer?token={token}"), null, ct);
        await tx.RegistrarEventoBitacora("REENVIAR_INVITACION", "seguridad.usuario", id.Valor.ToString(System.Globalization.CultureInfo.InvariantCulture),
            System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string> { ["vence"] = vence.ToString("O", System.Globalization.CultureInfo.InvariantCulture) }), ct);
        await tx.Confirmar(ct);
    }

    /// <summary>
    /// RF-CTA-04: el enlace del correo activa la cuenta. Un solo uso, 24 h. La primera vez llega la bienvenida.
    /// #681: el mismo enlace, ya usado y con el correo confirmado, responde <c>true</c> (ya estaba verificado) sin
    /// cambiar nada; un token que no existe o venció sin usarse sigue siendo error.
    /// </summary>
    public static async Task<bool> VerificarCorreo<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Contexto ctx, string token, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var hash = Hash.Sha256((token ?? "").Trim());
        if (await tx.ConsumirToken(PropositoToken.VerificarCorreo, hash, p.Reloj.Ahora(), ct) is not { } id)
        {
            if (!await tx.TokenUsadoConCorreoVerificado(PropositoToken.VerificarCorreo, hash, ct))
            {
                throw new Validacion("token", "El enlace no es válido o ya venció");
            }
            await tx.Confirmar(ct);
            return true;
        }
        if (await tx.MarcarCorreoVerificado(id, ct) is { } activada)
        {
            await tx.Encolar(Correos.Bienvenida(activada.Correo, activada.Moral, $"{p.UrlPublica}/identidad"), null, ct);
        }
        await tx.Confirmar(ct);
        return false;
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

    /// <summary>Se hashea en lugar de una contraseña que no se puede verificar, para gastar lo mismo que un intento real.</summary>
    private static readonly Contrasena Relleno = Contrasena.Nueva("relleno-para-igualar-tiempos");

    /// <summary>
    /// Login (RF-CTA-03/06/10). Con datos incorrectos responde lo mismo exista o no la cuenta, y esté o no bloqueada.
    /// <paramref name="quien"/> es <c>null</c> si no tiene forma de correo, CURP o RFC, y <paramref name="contrasena"/>,
    /// si no tiene forma de contraseña: los dos cuentan como un fallo más. #768: cada intento queda en
    /// <c>seguridad.intento_acceso</c> con su IP, y el dueño recibe un correo cuando su cuenta se bloquea.
    /// </summary>
    public static async Task<Guid> IniciarSesion<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Contexto ctx, IdentificadorAcceso? quien, Contrasena? contrasena, OrigenAcceso origen, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IRepoSesiones, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(origen);
        var ahora = p.Reloj.Ahora();
        Usuario? usuario = null;
        if (quien is not null)
        {
            await using var lectura = await almacen.Iniciar(ctx, ct);
            usuario = await lectura.UsuarioPorIdentificador(quien, ct);
        }
        // #779: Argon2 corre sin transacción abierta. Antes se calculaba con la fila de la cuenta bloqueada y una ráfaga
        // contra una sola cuenta se quedaba con todas las conexiones de la API.
        var evaluado = usuario?.PasswordHash;
        var correcta = false;
        if (usuario is null || contrasena is null || usuario.BloqueadoTemporalmente(ahora))
        {
            await p.Hash.Hashear(contrasena ?? Relleno);
        }
        else
        {
            correcta = await p.Hash.Verificar(contrasena, usuario.PasswordHash);
        }

        await using var tx = await almacen.Iniciar(ctx, ct);
        if (usuario is not null)
        {
            // #620: se vuelve a leer con la fila bloqueada y lo que cuenta es este estado: si otro intento de la ráfaga ya
            // bloqueó la cuenta, este no entra ni suma, aunque su contraseña sea la buena.
            usuario = await tx.UsuarioParaAcceso(usuario.Id, ct);
        }
        if (usuario is null || contrasena is null || usuario.BloqueadoTemporalmente(ahora))
        {
            var motivo = usuario is null ? MotivoFalloAcceso.Inexistente
                : usuario.BloqueadoTemporalmente(ahora) ? MotivoFalloAcceso.Bloqueada
                : MotivoFalloAcceso.Contrasena;
            await Fallo(tx, p, usuario, motivo, origen, ahora, ct);
            throw new NoAutenticado();
        }
        // Si la contraseña se cambió mientras se revisaba, la que se comparó ya no vale.
        if (!correcta || usuario.PasswordHash != evaluado)
        {
            await Fallo(tx, p, usuario, MotivoFalloAcceso.Contrasena, origen, ahora, ct); // el fallo cuenta aunque se responda error
            throw new NoAutenticado();
        }
        // Baja o bloqueo del administrador: solo se dice a quien ya probó la contraseña.
        try
        {
            usuario.PuedeIntentar(ahora);
            if (usuario.Estado == EstadoUsuario.Pendiente)
            {
                throw new Prohibido("verifica tu correo antes de iniciar sesión");
            }
        }
        catch (Prohibido)
        {
            await Fallo(tx, p, usuario, MotivoFalloAcceso.Inactiva, origen, ahora, ct);
            throw;
        }
        usuario.RegistrarExito();
        await tx.GuardarAcceso(usuario, ct);
        await tx.RegistrarIntentoAcceso(usuario.Id, origen, null, ahora, ct);
        var sesion = await tx.CrearSesion(usuario.Id, ahora.AddHours(HorasSesion), origen, ct);
        await tx.Confirmar(ct);
        return sesion;
    }

    /// <summary>
    /// Anota el intento fallido y lo confirma. Solo una contraseña incorrecta suma al contador (RF-CTA-06); si con ella
    /// la cuenta se bloquea, el intento queda como «se bloqueó» para el Administrador y se le avisa al dueño por correo
    /// con la hora en que podrá volver a entrar (#768).
    /// </summary>
    private static async Task Fallo<TTx>(TTx tx, PuertosCuentas p, Usuario? usuario, MotivoFalloAcceso motivo, OrigenAcceso origen, DateTimeOffset ahora, CancellationToken ct)
        where TTx : ITransaccion, IRepoCuentas, IColaTrabajo
    {
        if (usuario is not null && motivo == MotivoFalloAcceso.Contrasena
            && await tx.RegistrarFalloAcceso(usuario.Id, ahora, ct) is { } hasta)
        {
            motivo = MotivoFalloAcceso.SeBloqueo;
            if (usuario.Estado is EstadoUsuario.Verificada or EstadoUsuario.Pendiente)
            {
                await tx.Encolar(Correos.CuentaBloqueada(usuario.Correo, hasta, $"{p.UrlPublica}/recuperar"), null, ct);
            }
        }
        await tx.RegistrarIntentoAcceso(usuario?.Id, origen, motivo, ahora, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>
    /// Un código del segundo factor (TOTP o e.firma) equivocado suma al mismo contador que la contraseña (RF-CTA-06).
    /// Solo el que bloquea la cuenta queda entre los intentos de acceso, como «se bloqueó», con la IP y el navegador.
    /// </summary>
    private static async Task FalloSegundoFactor<TTx>(TTx tx, Usuario u, OrigenAcceso origen, DateTimeOffset ahora, CancellationToken ct)
        where TTx : ITransaccion, IRepoCuentas
    {
        if (await tx.RegistrarFalloAcceso(u.Id, ahora, ct) is not null)
        {
            await tx.RegistrarIntentoAcceso(u.Id, origen, MotivoFalloAcceso.SeBloqueo, ahora, ct);
        }
    }

    /// <summary>
    /// #837: el ciudadano o la persona moral elimina su cuenta con su contraseña. Una contraseña incorrecta cuenta como un
    /// intento fallido (RF-CTA-06). La base revisa que no tenga trámites abiertos, suelta el correo y la identidad y deja
    /// la cuenta de baja sin reactivación; aquí se cierran sus sesiones, queda en la bitácora y le llega un correo.
    /// </summary>
    /// <param name="elevada">La sesión confirmó su segundo factor hace poco; se exige si la cuenta tiene TOTP.</param>
    public static async Task EliminarCuenta<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Contexto ctx, Contrasena? contrasena, bool elevada, OrigenAcceso origen, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IRepoSesiones, IColaTrabajo, IRepoAdministracion
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        if (actor.Rol.EsPersonal())
        {
            throw new Prohibido("las cuentas del personal las da de baja el Administrador");
        }
        Usuario usuario;
        await using (var lectura = await almacen.Iniciar(ctx, ct))
        {
            usuario = await lectura.UsuarioPorId(actor.UsuarioId, ct) ?? throw new NoAutenticado();
        }
        if (usuario.TieneTotp && !elevada)
        {
            throw new SegundoFactorVencido();
        }
        // #779: Argon2 sin transacción abierta.
        var correcta = contrasena is not null && await p.Hash.Verificar(contrasena, usuario.PasswordHash);
        await using var tx = await almacen.Iniciar(ctx, ct);
        if (!correcta)
        {
            await Fallo(tx, p, usuario, MotivoFalloAcceso.Contrasena, origen, p.Reloj.Ahora(), ct);
            throw new Validacion("contrasena", "La contraseña no es correcta");
        }
        if (await tx.EliminarCuenta(usuario.Id, ct) is { } porQue)
        {
            throw new Conflicto(porQue);
        }
        await tx.RevocarSesionesDeUsuario(usuario.Id, ct);
        await tx.RegistrarEventoBitacora("ELIMINAR_CUENTA", "seguridad.usuario", usuario.Id.Valor.ToString(CultureInfo.InvariantCulture), "{}", ct);
        await tx.Encolar(Correos.CuentaEliminada(usuario.Correo, $"{p.UrlPublica}/registro"), null, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>
    /// #914 (RF-CTA-14): el ciudadano o la persona moral pide dar de baja su cuenta, con un motivo y su contraseña. La
    /// cuenta SIGUE ACTIVA hasta que el Administrador la atiende. Una contraseña incorrecta cuenta como un intento
    /// fallido (RF-CTA-06). No se pide con trámites abiertos ni teniendo otra solicitud pendiente.
    /// </summary>
    /// <param name="elevada">La sesión confirmó su segundo factor hace poco; se exige si la cuenta tiene TOTP.</param>
    public static async Task<SolicitudBajaCuenta> SolicitarBaja<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Contexto ctx, string? motivo, Contrasena? contrasena, bool elevada, OrigenAcceso origen, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IRepoSesiones, IColaTrabajo, IRepoAdministracion
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        if (actor.Rol.EsPersonal())
        {
            throw new Prohibido("las cuentas del personal las da de baja el Administrador");
        }
        var texto = ReglasSolicitudBaja.Motivo(motivo);
        Usuario usuario;
        await using (var lectura = await almacen.Iniciar(ctx, ct))
        {
            usuario = await lectura.UsuarioPorId(actor.UsuarioId, ct) ?? throw new NoAutenticado();
        }
        if (usuario.TieneTotp && !elevada)
        {
            throw new SegundoFactorVencido();
        }
        // #779: Argon2 sin transacción abierta.
        var correcta = contrasena is not null && await p.Hash.Verificar(contrasena, usuario.PasswordHash);
        await using var tx = await almacen.Iniciar(ctx, ct);
        if (!correcta)
        {
            await Fallo(tx, p, usuario, MotivoFalloAcceso.Contrasena, origen, p.Reloj.Ahora(), ct);
            throw new Validacion("contrasena", "La contraseña no es correcta");
        }
        if (usuario.Estado == EstadoUsuario.Baja)
        {
            throw new Conflicto("La cuenta ya está dada de baja");
        }
        if ((await tx.UltimaSolicitudBaja(usuario.Id, ct))?.Estado == "pendiente")
        {
            throw new Conflicto("Ya tienes una solicitud de baja en revisión; te avisaremos por correo");
        }
        if (await tx.FoliosAbiertos(usuario.Id, ct) is { } folios)
        {
            throw new Conflicto(ReglasSolicitudBaja.TramitesAbiertos(folios));
        }
        var solicitud = await tx.PedirBaja(usuario.Id, texto, ct)
            ?? throw new Conflicto("Ya tienes una solicitud de baja en revisión; te avisaremos por correo");
        await tx.RegistrarEventoBitacora("SOLICITAR_BAJA", "seguridad.usuario", usuario.Id.Valor.ToString(CultureInfo.InvariantCulture),
            System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string> { ["motivo"] = texto, ["solicitud"] = solicitud.Id.ToString(CultureInfo.InvariantCulture) }), ct);
        await tx.Encolar(Correos.BajaSolicitada(usuario.Correo), null, ct);
        await tx.Confirmar(ct);
        return solicitud;
    }

    /// <summary>#914: la última solicitud de baja de quien pregunta, o <c>null</c> si nunca pidió una.</summary>
    public static async Task<SolicitudBajaCuenta?> MiSolicitudBaja<TTx>(IAlmacen<TTx> almacen, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await almacen.Iniciar(ctx, ct);
        return await tx.UltimaSolicitudBaja(actor.UsuarioId, ct);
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
    /// para no revelar qué correos tienen cuenta. Un enlace por cuenta por minuto: las solicitudes
    /// seguidas responden igual pero no crean otro enlace ni mandan otro correo.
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
        // #680: con la cuenta dada de baja, cambiar la contraseña no sirve: le llega el enlace para pedir que la reactiven.
        if (usuario.Estado == EstadoUsuario.Baja)
        {
            await AvisarReactivacion(tx, p, usuario, ct);
            await tx.Confirmar(ct);
            return;
        }
        var token = p.Azar.Token();
        var proposito = PropositoToken.RecuperarPassword;
        var ahora = p.Reloj.Ahora();
        if (!await tx.CrearTokenSiYaEspero(usuario.Id, proposito, Hash.Sha256(token), ahora + proposito.Vigencia(),
                ahora.AddSeconds(-ReglasCuentas.SegundosEntreRecuperaciones), ct))
        {
            return;
        }
        await tx.Encolar(Correos.Recuperacion(usuario.Correo, $"{p.UrlPublica}/restablecer?token={token}"), null, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>
    /// #592: manda a una cuenta dada de baja el enlace para pedir que la reactiven (o, si ya lo pidió, que sigue en
    /// revisión). No dice si la cuenta existe ni si está dada de baja: el aviso solo llega a su correo.
    /// </summary>
    public static async Task PedirEnlaceReactivacion<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Contexto ctx, IdentificadorAcceso quien, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        await using var tx = await almacen.Iniciar(ctx, ct);
        if (await tx.UsuarioPorIdentificador(quien, ct) is not { Estado: EstadoUsuario.Baja } usuario)
        {
            return;
        }
        await AvisarReactivacion(tx, p, usuario, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>Un enlace por minuto como máximo, igual que la recuperación: el enlace o el aviso de que ya está en revisión.</summary>
    private static async Task AvisarReactivacion<TTx>(TTx tx, PuertosCuentas p, Usuario usuario, CancellationToken ct)
        where TTx : IRepoCuentas, IColaTrabajo
    {
        var token = p.Azar.Token();
        var proposito = PropositoToken.ReactivarCuenta;
        var ahora = p.Reloj.Ahora();
        if (!await tx.CrearTokenSiYaEspero(usuario.Id, proposito, Hash.Sha256(token), ahora + proposito.Vigencia(),
                ahora.AddSeconds(-ReglasCuentas.SegundosEntreRecuperaciones), ct))
        {
            return;
        }
        await tx.Encolar(await tx.TieneReactivacionPendiente(usuario.Id, ct)
            ? Correos.ReactivacionEnRevision(usuario.Correo)
            : Correos.EnlaceReactivacion(usuario.Correo, $"{p.UrlPublica}/reactivar-cuenta?token={token}"), null, ct);
    }

    /// <summary>#592: con el enlace de su correo, la persona deja su solicitud con el motivo; la decide el Administrador.</summary>
    public static async Task PedirReactivacion<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Contexto ctx, string token, string? motivo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        // Antes de gastar el enlace: un motivo corto no lo invalida.
        var texto = ReglasReactivacion.Motivo(motivo);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var id = await tx.ConsumirToken(PropositoToken.ReactivarCuenta, Hash.Sha256((token ?? "").Trim()), p.Reloj.Ahora(), ct)
            ?? throw new Validacion("token", "El enlace no es válido o ya venció");
        var usuario = await tx.UsuarioPorId(id, ct) ?? throw new Validacion("token", "El enlace no es válido o ya venció");
        if (usuario.Estado != EstadoUsuario.Baja)
        {
            throw new Conflicto("Tu cuenta ya está activa: inicia sesión");
        }
        if (await tx.TieneReactivacionPendiente(id, ct) || !await tx.PedirReactivacion(id, texto, ct))
        {
            throw new Conflicto("Ya tienes una solicitud en revisión; te avisaremos por correo");
        }
        await tx.Encolar(Correos.ReactivacionEnRevision(usuario.Correo), null, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>RF-CTA-11: manda al correo de la cuenta el código que pide el enlace. No dice si el enlace sirve.</summary>
    /// <summary>
    /// RF-CTA-11: manda el código del enlace. #772: entre envíos se esperan <see cref="ReglasCuentas.SegundosEntreCodigos"/>
    /// segundos y la respuesta dice la verdad: cuánto falta, si ya se gastaron los envíos o si el enlace ya no sirve. Solo
    /// quien tiene el enlace (un secreto de 256 bits) lo puede preguntar, así que no revela nada de la cuenta.
    /// Devuelve los segundos que hay que esperar para pedir otro y si esta vez sí se mandó.
    /// </summary>
    public static async Task<(bool Enviado, int EsperaSegundos)> EnviarCodigo<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Contexto ctx, string token, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        token = (token ?? "").Trim();
        var codigo = p.Azar.Codigo6();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var r = await tx.FijarCodigo(Hash.Sha256(token), HashCodigo(token, codigo), p.Reloj.Ahora(), ct);
        switch (r.Resultado)
        {
            case ResultadoCodigo.NoSirve:
                throw new Validacion("token", "El enlace ya no sirve: venció, se usó o pediste otro más nuevo. Pide uno nuevo.");
            case ResultadoCodigo.Agotado:
                throw new Conflicto($"Ya se mandaron los {ReglasCuentas.MaxEnviosCodigo} códigos de este enlace. Pide un enlace nuevo.");
            case ResultadoCodigo.Espera:
                return (false, r.EsperaSegundos);
            default:
                await tx.Encolar(Correos.Codigo(r.Correo!, codigo), null, ct);
                await tx.Confirmar(ct);
                return (true, r.EsperaSegundos);
        }
    }

    /// <summary>El código solo vale con su token: sin él, 6 dígitos no dicen nada.</summary>
    private static byte[] HashCodigo(string token, string codigo) => Hash.Sha256($"{token}:{codigo}");

    /// <summary>Cambia la contraseña con el token y su código, desbloquea y revoca todas las sesiones.</summary>
    public static async Task Restablecer<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Contexto ctx, string token, string codigo, Contrasena contrasena, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IRepoSesiones, IColaTrabajo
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
        // #622: el enlace y el código solo llegan a su correo, así que también lo confirman.
        if (await tx.MarcarCorreoVerificado(id, ct) is { } activada)
        {
            await tx.Encolar(Correos.Bienvenida(activada.Correo, activada.Moral, $"{p.UrlPublica}/identidad"), null, ct);
        }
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

    /// <summary>
    /// RF-CTA-08 paso 2: el primer código válido guarda el secreto (cifrado) y eleva la sesión. Los fallos
    /// cuentan para el bloqueo de 5, igual que en el ingreso, y el código usado ya no vale para verificar.
    /// RF-CTA-15 (#889): en la misma transacción nacen los códigos de recuperación; se devuelven esta única vez.
    /// </summary>
    public static async Task<IReadOnlyList<string>> ConfirmarTotp<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Totp totp, Contexto ctx, Guid sesionId, string secreto, string codigo, OrigenAcceso origen, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IRepoSesiones
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(totp);
        ArgumentNullException.ThrowIfNull(ctx);
        var usuarioId = ctx.ExigirActor().UsuarioId;
        var ahora = p.Reloj.Ahora();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var u = await tx.UsuarioPorId(usuarioId, ct) ?? throw new NoEncontrado("usuario");
        if (u.TieneTotp)
        {
            throw new Conflicto("Ya tienes un segundo factor activo");
        }
        u.PuedeIntentar(ahora);
        long? paso;
        try
        {
            paso = Totp.Paso(secreto ?? "", (codigo ?? "").Trim(), ahora.ToUnixTimeSeconds());
        }
        catch (FormatException e)
        {
            throw Validacion.En("secreto", e);
        }
        if (paso is null)
        {
            await FalloSegundoFactor(tx, u, origen, ahora, ct);
            await tx.Confirmar(ct); // el intento cuenta aunque se responda error
            throw new Validacion("codigo", "El código no es correcto");
        }
        await tx.GuardarTotp(usuarioId, totp.Cifrar(secreto!), paso.Value, ct);
        var codigos = await NuevosCodigos(tx, p, totp, usuarioId, ct);
        u.RegistrarExito();
        await tx.GuardarAcceso(u, ct);
        await tx.ElevarSesion(sesionId, ahora, ct);
        await tx.Confirmar(ct);
        return codigos;
    }

    /// <summary>RF-CTA-15: códigos nuevos; en la base quedan solo sus huellas y los anteriores dejan de servir.</summary>
    private static async Task<IReadOnlyList<string>> NuevosCodigos<TTx>(TTx tx, PuertosCuentas p, Totp totp, UsuarioId usuarioId, CancellationToken ct)
        where TTx : IRepoCuentas
    {
        var codigos = CodigosRecuperacion.Generar(p.Azar);
        await tx.GuardarCodigosRecuperacion(usuarioId, [.. codigos.Select(c => totp.HuellaCodigo(CodigosRecuperacion.Normalizar(c)!))], ct);
        return codigos;
    }

    /// <summary>
    /// RF-CTA-15 (#889): diez códigos nuevos; los anteriores, usados o no, dejan de servir. Pide un segundo factor
    /// reciente (la ruta lo revisa) y una app autenticadora activa.
    /// </summary>
    public static async Task<IReadOnlyList<string>> RegenerarCodigos<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Totp totp, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(totp);
        ArgumentNullException.ThrowIfNull(ctx);
        var usuarioId = ctx.ExigirActor().UsuarioId;
        await using var tx = await almacen.Iniciar(ctx, ct);
        var u = await tx.UsuarioPorId(usuarioId, ct) ?? throw new NoEncontrado("usuario");
        if (!u.TieneTotp)
        {
            throw new Conflicto("Primero activa tu app autenticadora");
        }
        var codigos = await NuevosCodigos(tx, p, totp, usuarioId, ct);
        await tx.Confirmar(ct);
        return codigos;
    }

    /// <summary>
    /// RF-CTA-15 (#889): quien entró con un código de recuperación (o cambió de celular) quita su app autenticadora y
    /// sus códigos para configurarla otra vez. Pide un segundo factor reciente (la ruta lo revisa); la sesión sigue.
    /// </summary>
    public static async Task QuitarMiTotp<TTx>(IAlmacen<TTx> almacen, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        var usuarioId = ctx.ExigirActor().UsuarioId;
        await using var tx = await almacen.Iniciar(ctx, ct);
        var u = await tx.UsuarioPorId(usuarioId, ct) ?? throw new NoEncontrado("usuario");
        if (!u.TieneTotp)
        {
            throw new Conflicto("No tienes una app autenticadora activa");
        }
        await tx.QuitarTotp(usuarioId, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>Datos de la cuenta autenticada para la bienvenida, el menú y los permisos.</summary>
    public static async Task<(IReadOnlyList<Permiso> Permisos, bool TieneEfirma, string? Nombre, bool? TieneLlaveFirma, int? CodigosRecuperacion)> SesionActual<TTx>(
        IAlmacen<TTx> almacen, Llavero llavero, Contexto ctx, UsuarioId usuarioId, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IRepoSesiones, IRepoEmision
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(llavero);
        ArgumentNullException.ThrowIfNull(ctx);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var permisos = await tx.Permisos(usuarioId, ct);
        var cert = await tx.CertificadoEfirma(usuarioId, ct);
        var nombre = await tx.NombreDeUsuario(usuarioId, ct);
        // #703: solo el Director firma documentos; a los demás no se les dice nada.
        bool? llave = ctx.ExigirActor().Rol == Rol.Director ? await llavero.De((global::Catastro.Core.Tramites.IRepoEmision)tx, usuarioId, ct) is not null : null;
        var codigos = await tx.CodigosRecuperacionRestantes(usuarioId, ct);
        await tx.Confirmar(ct);
        return (permisos, cert is not null, nombre, llave, codigos);
    }

    /// <summary>
    /// Código de la app autenticadora: eleva la sesión. Los fallos cuentan para el bloqueo de 5.
    /// Cada código vale una sola vez (RF-CTA-08): uno ya usado, o de un paso anterior, cuenta como fallo.
    /// RF-CTA-15 (#889): también vale un código de recuperación sin usar; queda en la bitácora y al dueño le llega un correo.
    /// </summary>
    public static async Task VerificarSegundoFactor<TTx>(IAlmacen<TTx> almacen, PuertosCuentas p, Totp totp, Contexto ctx, Guid sesionId, string codigo, OrigenAcceso origen, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IRepoSesiones, IColaTrabajo, IRepoAdministracion
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(totp);
        ArgumentNullException.ThrowIfNull(ctx);
        var usuarioId = ctx.ExigirActor().UsuarioId;
        var ahora = p.Reloj.Ahora();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var u = await tx.UsuarioPorId(usuarioId, ct) ?? throw new NoEncontrado("usuario");
        u.PuedeIntentar(ahora);
        var cifrado = await tx.TotpDe(usuarioId, ct) ?? throw new Conflicto("Primero activa tu segundo factor");
        if (CodigosRecuperacion.Normalizar(codigo) is { } recuperacion)
        {
            if (!await tx.UsarCodigoRecuperacion(u.Id, totp.HuellaCodigo(recuperacion), ahora, ct))
            {
                await FalloSegundoFactor(tx, u, origen, ahora, ct);
                await tx.Confirmar(ct);
                throw new Validacion("codigo", "El código no es correcto");
            }
            var restantes = await tx.CodigosRecuperacionRestantes(u.Id, ct) ?? 0;
            u.RegistrarExito();
            await tx.GuardarAcceso(u, ct);
            await tx.ElevarSesion(sesionId, ahora, ct);
            await tx.RegistrarEventoBitacora(
                "USAR_CODIGO_RECUPERACION", "seguridad.usuario", u.Id.Valor.ToString(CultureInfo.InvariantCulture), $$"""{"restantes":{{restantes}}}""", ct);
            await tx.Encolar(Correos.CodigoRecuperacionUsado(u.Correo, restantes, $"{p.UrlPublica}/ingreso"), null, ct);
            await tx.Confirmar(ct);
            return;
        }
        string secreto;
        try
        {
            secreto = totp.Descifrar(cifrado);
        }
        catch (CryptographicException e)
        {
            throw new ErrorInfra("no se pudo descifrar el secreto TOTP", e);
        }
        if (Totp.Paso(secreto, (codigo ?? "").Trim(), ahora.ToUnixTimeSeconds()) is not { } paso
            || !await tx.UsarPasoTotp(u.Id, paso, ct))
        {
            await FalloSegundoFactor(tx, u, origen, ahora, ct);
            await tx.Confirmar(ct);
            throw new Validacion("codigo", "El código no es correcto");
        }
        u.RegistrarExito();
        await tx.GuardarAcceso(u, ct);
        await tx.ElevarSesion(sesionId, ahora, ct);
        await tx.Confirmar(ct);
    }

    /// <summary>RF-46: reto de un solo uso para probar posesion de la e.firma (sin subir la llave privada).</summary>
    public static async Task<RetoEfirma> CrearRetoEfirma<TTx>(IAlmacen<TTx> almacen, IAleatorio azar, IReloj reloj, Contexto ctx, Guid sesionId, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(azar);
        ArgumentNullException.ThrowIfNull(reloj);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        var ahora = reloj.Ahora();
        var reto = azar.Bytes(32);
        var expira = ahora + ReglasEfirma.VigenciaReto;
        await using var tx = await almacen.Iniciar(ctx, ct);
        var id = await tx.CrearRetoEfirma(actor.UsuarioId, sesionId, reto, expira, ct);
        await tx.Confirmar(ct);
        return new RetoEfirma(id, reto, expira);
    }

    /// <summary>RF-46: verifica la firma del reto con el certificado y eleva la sesion (medio de autenticacion del personal).</summary>
    public static async Task ConfirmarEfirma<TTx>(IAlmacen<TTx> almacen, IReloj reloj, Contexto ctx, Guid sesionId, Guid retoId, byte[] certificadoDer, byte[] firma, bool segundoFactor, OrigenAcceso origen, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoCuentas, IRepoSesiones
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(reloj);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        var usuarioId = actor.UsuarioId;
        var ahora = reloj.Ahora();

        await using var tx = await almacen.Iniciar(ctx, ct);
        var u = await tx.UsuarioPorId(usuarioId, ct) ?? throw new NoEncontrado("usuario");
        u.PuedeIntentar(ahora);
        var actual = await tx.CertificadoEfirma(usuarioId, ct);
        if (actual is null && !segundoFactor)
        {
            throw new Prohibido("Primero activa tu app autenticadora (TOTP) para registrar tu e.firma.");
        }

        var reto = await tx.RetoEfirma(retoId, ct) ?? throw new Validacion("reto_id", "El reto no es valido o ya vencio.");
        if (reto.Consumido || reto.ExpiraEn <= ahora || reto.UsuarioId != usuarioId || reto.SesionId != sesionId)
        {
            throw new Validacion("reto_id", "El reto no es valido o ya vencio.");
        }

        CertificadoEfirma cert;
        try
        {
            if (certificadoDer is null || certificadoDer.Length == 0)
            {
                throw new Validacion("certificado_der", "El certificado (.cer) es obligatorio.");
            }
            cert = Efirma.LeerCertificado(certificadoDer);
            if (cert.VigenteHasta <= ahora || cert.VigenteDesde > ahora)
            {
                throw new Validacion("certificado_der", "El certificado no esta vigente.");
            }
            if (firma is null || firma.Length == 0)
            {
                throw new Validacion("firma", "La firma del reto es obligatoria.");
            }
        }
        catch (Validacion)
        {
            await FalloEfirma(tx, u, retoId, origen, ahora, ct);
            throw;
        }

        if (!Efirma.VerificarFirma(cert.Der, reto.Reto, firma))
        {
            await FalloEfirma(tx, u, retoId, origen, ahora, ct);
            throw new Validacion("firma", "La firma no corresponde al certificado o al reto.");
        }

        if (actual is not null && !actual.HuellaSha256.AsSpan().SequenceEqual(cert.HuellaSha256))
        {
            throw new Conflicto("Ya hay una e.firma registrada; pide al administrador que la reinicie para cambiarla.");
        }
        if (actual is null && await tx.ExisteHuellaEfirmaDeOtroUsuario(cert.HuellaSha256, usuarioId, ct))
        {
            throw new Conflicto("Esta e.firma ya está vinculada a otra cuenta.");
        }

        var rfcCuenta = await tx.RfcDeUsuario(usuarioId, ct);
        if (!string.IsNullOrWhiteSpace(rfcCuenta)
            && (string.IsNullOrWhiteSpace(cert.Rfc)
                || !string.Equals(rfcCuenta.Trim(), cert.Rfc, StringComparison.OrdinalIgnoreCase)))
        {
            await FalloEfirma(tx, u, retoId, origen, ahora, ct);
            throw new Validacion("certificado_der", "El certificado no corresponde al RFC de la cuenta.");
        }

        u.RegistrarExito();
        await tx.GuardarAcceso(u, ct);
        if (actual is null && !await tx.GuardarCertificadoEfirma(usuarioId, cert, ct))
        {
            throw new Conflicto("Ya hay una e.firma registrada; pide al administrador que la reinicie para cambiarla.");
        }
        await tx.ConsumirRetoEfirma(retoId, ahora, ct);
        await tx.ElevarSesion(sesionId, ahora, ct);
        await tx.Confirmar(ct);
    }

    private static async Task FalloEfirma<TTx>(TTx tx, Usuario u, Guid retoId, OrigenAcceso origen, DateTimeOffset ahora, CancellationToken ct)
        where TTx : ITransaccion, IRepoCuentas, IRepoSesiones
    {
        await FalloSegundoFactor(tx, u, origen, ahora, ct);
        await tx.ConsumirRetoEfirma(retoId, ahora, ct);
        await tx.Confirmar(ct);
    }
}
