using System.Text.Json;
using Catastro.Core.Cuentas;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;

namespace Catastro.Core.Administracion;

// Administración (RF-ADM-01/02): usuarios y roles, tarifas con vigencia, catálogos, bitácora y registro de
// solicitudes. Reglas puras y sus puertos. Portado de crates/core/src/administracion.rs.
// La paginación es la `Paginacion` de Compartido (misma regla y mismos mensajes que en Rust).

internal static class TextoAdm
{
    /// <summary><c>split_whitespace().join(" ")</c> de Rust.</summary>
    public static string Limpio(string? t) =>
        string.Join(' ', (t ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary><c>chars().count()</c> de Rust: valores Unicode, no unidades UTF-16.</summary>
    public static int Caracteres(string t) => t.EnumerateRunes().Count();
}

/// <summary>
/// Estado de la cuenta como lo ve el administrador. <c>bloqueado</c> incluye el bloqueo temporal por intentos
/// (RF-CTA-06) y el administrativo.
/// </summary>
public enum EstadoCuenta
{
    Activo,
    Bloqueado,
    SinVerificar,
    Baja,
}

/// <param name="Q">Busca en nombre y correo (sin distinguir mayúsculas).</param>
/// <param name="Rol">Clave del rol (de sistema o creado).</param>
public sealed record FiltroUsuarios(string? Q = null, string? Rol = null, EstadoCuenta? Estado = null);

/// <summary>Fila de la tabla de usuarios. Nunca trae hashes ni secretos.</summary>
/// <param name="Rol">Clave del rol: uno de los 8 de sistema o uno creado por el administrador.</param>
public sealed record UsuarioResumen(
    UsuarioId Id,
    string Nombre,
    string Correo,
    string Rol,
    string RolNombre,
    EstadoCuenta Estado,
    bool TieneTotp,
    bool TieneEfirma,
    DateTimeOffset? UltimoAcceso,
    DateTimeOffset CreadoEn);

public sealed record UsuarioDetalle(
    UsuarioResumen Resumen,
    bool CorreoVerificado,
    bool CelularVerificado,
    short IntentosFallidos,
    DateTimeOffset? BloqueadoHasta,
    long SesionesActivas,
    IReadOnlyList<string> Permisos,
    DateTimeOffset? EliminadaEn = null,
    string? Celular = null,
    DateTimeOffset? InvitacionVence = null);

/// <summary>MIG-5 (#237): nombre de una persona física, ya sin espacios sobrantes.</summary>
public sealed record NombreEditado(string Nombre, string PrimerApellido, string? SegundoApellido);

/// <summary>Lo que las reglas necesitan saber del usuario sobre el que se actúa.</summary>
/// <param name="Rol">Clave de su rol actual.</param>
/// <summary>#592: una persona pidió que se reactive su cuenta dada de baja; la decide el Administrador.</summary>
public sealed record SolicitudReactivacion(long Id, UsuarioId Usuario, string Nombre, string Correo, string Rol, string Motivo, DateTimeOffset PedidaEn);

/// <summary>#914: una persona pidió dar de baja su cuenta; la decide el Administrador.</summary>
public sealed record SolicitudBaja(long Id, UsuarioId Usuario, string Nombre, string Correo, string Rol, string Motivo, DateTimeOffset PedidaEn);

/// <summary>#598: un correo que el sistema le mandó a la cuenta. Solo el asunto: nunca el cuerpo, que lleva enlaces y códigos.</summary>
/// <param name="Estado">Estado del envío en la cola: pendiente, en_curso, terminado, fallido o descartado.</param>
public sealed record CorreoEnviado(long Id, string Asunto, DateTimeOffset EnviadoEn, string Estado, DateTimeOffset? TerminadoEn, string? Error);

/// <summary>#598: un enlace de un solo uso de la cuenta (verificación, recuperación o reactivación). Nunca el token.</summary>
public sealed record EnlaceCuenta(string Proposito, DateTimeOffset Expira, DateTimeOffset? UsadoEn);

/// <param name="Eliminada">#837: la eliminó su dueño; no se reactiva.</param>
public sealed record Objetivo(UsuarioId Id, string Rol, EstadoUsuario Estado, DateTimeOffset? BloqueadoHasta, bool TieneTotp, bool TieneEfirma, bool TieneNotaria, bool EsMoral = false, bool Eliminada = false);

/// <summary>Justificación de un bloqueo: queda en la bitácora.</summary>
public sealed record Motivo
{
    public string Texto { get; }

    private Motivo(string texto) => Texto = texto;

    public static Motivo Nuevo(string? texto)
    {
        var limpio = TextoAdm.Limpio(texto);
        return TextoAdm.Caracteres(limpio) switch
        {
            < 5 => throw new Validacion("motivo", "Describe el motivo (al menos 5 caracteres)"),
            > 500 => throw new Validacion("motivo", "El motivo admite hasta 500 caracteres"),
            _ => new Motivo(limpio),
        };
    }
}

public sealed record PermisoDescrito(string Permiso, string Descripcion);

/// <param name="Base">Rol de la ERS §4 del que parte: decide qué ve en la BD (RLS) y qué pasos del flujo da.</param>
public sealed record RolConPermisos(string Clave, Rol Base, string Nombre, string? Descripcion, IReadOnlyList<PermisoDescrito> Permisos, long Usuarios)
{
    /// <summary>Los 8 de la ERS: no se borran.</summary>
    public bool Sistema => Clave == Base.Clave();
}

/// <summary>Rol creado por el administrador (RF-ADM-01).</summary>
public sealed record NuevoRol
{
    public string Clave { get; }
    public Rol Base { get; }
    public string Nombre { get; }
    public string? Descripcion { get; }

    private NuevoRol(string clave, Rol @base, string nombre, string? descripcion) =>
        (Clave, Base, Nombre, Descripcion) = (clave, @base, nombre, descripcion);

    public static NuevoRol Nuevo(string clave, string @base, string nombre, string? descripcion)
    {
        ArgumentNullException.ThrowIfNull(clave);
        ArgumentNullException.ThrowIfNull(@base);
        clave = clave.Trim().ToUpperInvariant();
        if (clave.Length != 3 || !clave.All(char.IsAsciiLetterUpper))
        {
            throw new Validacion("clave", "La clave son 3 letras (p. ej. SUP)");
        }
        if (EnumBd.TryParse<Rol>(clave, out _))
        {
            throw new Validacion("clave", $"{clave} es un rol de sistema");
        }
        if (!EnumBd.TryParse<Rol>(@base.Trim(), out var b) || !b.EsPersonal())
        {
            throw new Validacion("base", "Elige un rol del personal como base");
        }
        var n = TextoAdm.Limpio(nombre);
        if (TextoAdm.Caracteres(n) is < 3 or > 60)
        {
            throw new Validacion("nombre", "El nombre lleva de 3 a 60 caracteres");
        }
        var d = descripcion is null ? null : TextoAdm.Limpio(descripcion) is { Length: > 0 } x ? x : null;
        if (d is not null && TextoAdm.Caracteres(d) > 200)
        {
            throw new Validacion("descripcion", "La descripción admite hasta 200 caracteres");
        }
        return new NuevoRol(clave, b, n, d);
    }
}

// ---------------------------------------------------------------------
// Bitácora y registro de solicitudes
// ---------------------------------------------------------------------

/// <param name="EntidadId">Historia de un registro concreto (con <see cref="Entidad"/>).</param>
/// <param name="Desde">Días legales (America/Mexico_City), ambos inclusivos.</param>
public sealed record FiltroBitacora(
    string? Entidad = null,
    string? EntidadId = null,
    string? Accion = null,
    UsuarioId? Usuario = null,
    DateOnly? Desde = null,
    DateOnly? Hasta = null);

/// <param name="Anterior"><c>null</c> = la columna vacía en la BD (no el JSON <c>null</c>).</param>
public sealed record EventoBitacora(
    long Id,
    DateTimeOffset Fecha,
    UsuarioId? UsuarioId,
    string? UsuarioCorreo,
    string Accion,
    string Entidad,
    string EntidadId,
    Guid? RequestId,
    JsonElement? Anterior,
    JsonElement? Nuevo);

/// <summary>Un campo que cambió, ya en texto y con los valores sensibles ocultos.</summary>
public sealed record Cambio(string Campo, string? Anterior, string? Nuevo);

/// <summary>Filtro de código HTTP: exacto (<c>404</c>) o por clase (<c>5xx</c>).</summary>
public readonly record struct RangoEstado(short Min, short Max)
{
    public static RangoEstado Parse(string texto)
    {
        ArgumentNullException.ThrowIfNull(texto);
        var s = texto.Trim().ToLowerInvariant();
        static Validacion Error() => new("estado_http", "Usa un código (404) o una clase (5xx)");
        if (s.EndsWith("xx", StringComparison.Ordinal))
        {
            return short.TryParse(s[..^2], System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var c)
                && c is >= 1 and <= 5
                ? new RangoEstado((short)(c * 100), (short)(c * 100 + 99))
                : throw Error();
        }
        return short.TryParse(s, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var n)
            && n is >= 100 and <= 599
            ? new RangoEstado(n, n)
            : throw Error();
    }
}

public sealed record FiltroSolicitudes(
    string? Metodo = null,
    RangoEstado? Estado = null,
    UsuarioId? Usuario = null,
    DateOnly? Desde = null,
    DateOnly? Hasta = null);

/// <summary>Un renglón del registro de solicitudes. Sin IP ni agente de usuario.</summary>
public sealed record Solicitud(
    Guid Id,
    Guid RequestId,
    string Metodo,
    string Ruta,
    short EstadoHttp,
    int DuracionMs,
    UsuarioId? UsuarioId,
    string? UsuarioCorreo,
    string? Rol,
    DateTimeOffset Fecha);

/// <summary>#768: filtros de los intentos de inicio de sesión. <paramref name="Ip"/> exacta.</summary>
public sealed record FiltroAccesos(
    UsuarioId? Usuario = null,
    System.Net.IPAddress? Ip = null,
    bool? Exito = null,
    DateOnly? Desde = null,
    DateOnly? Hasta = null);

/// <summary>#768: un intento de inicio de sesión. <paramref name="Motivo"/> es <c>null</c> si entró.</summary>
public sealed record IntentoAcceso(
    long Id,
    UsuarioId? UsuarioId,
    string? UsuarioCorreo,
    string? Ip,
    string? Agente,
    MotivoFalloAcceso? Motivo,
    DateTimeOffset Fecha)
{
    public bool Exito => Motivo is null;
}

/// <summary>#768: una cuenta o una IP con muchos fallos en poco tiempo. Solo una de las dos viene llena.</summary>
public sealed record AccesoSospechoso(
    UsuarioId? UsuarioId,
    string? UsuarioCorreo,
    string? Ip,
    long Fallos,
    DateTimeOffset Primero,
    DateTimeOffset Ultimo);

/// <summary>#768: cuándo una ráfaga de fallos se considera sospechosa.</summary>
public static class ReglasAccesos
{
    /// <summary>Fallos de una misma cuenta o IP en la ventana para marcarla.</summary>
    public const int FallosSospechosos = 10;

    /// <summary>Ventana en minutos.</summary>
    public const int MinutosVentana = 60;
}

/// <summary>Resultado de recalcular la cadena de hashes (RF-ADM-02).</summary>
/// <param name="Rotos">Filas cuyo hash no corresponde a su contenido o no apunta a la anterior.</param>
public sealed record VerificacionBitacora(long Total, long Rotos, long? PrimerRoto);

// ---------------------------------------------------------------------
// Tarifas y catálogos
// ---------------------------------------------------------------------

public enum UnidadCobro
{
    [Etiqueta("MXN")] Pesos,
    [Etiqueta("UMA")] Uma,
}

/// <summary>Una versión de tarifa. <see cref="Hasta"/> es exclusivo (como <c>daterange '[)'</c>); <c>null</c> = abierta.</summary>
public sealed record Tarifa(long Id, TipoTramite TipoTramite, string Concepto, Dinero Monto, UnidadCobro UnidadCobro, DateOnly Desde, DateOnly? Hasta)
{
    public bool Vigente(DateOnly hoy) => Desde <= hoy && (Hasta is not { } h || hoy < h);
}

public sealed record NuevaTarifa
{
    public TipoTramite TipoTramite { get; }
    public string Concepto { get; }
    public Dinero Monto { get; }
    public UnidadCobro UnidadCobro { get; }
    public DateOnly Desde { get; }

    private NuevaTarifa(TipoTramite tipo, string concepto, Dinero monto, UnidadCobro unidad, DateOnly desde) =>
        (TipoTramite, Concepto, Monto, UnidadCobro, Desde) = (tipo, concepto, monto, unidad, desde);

    public static NuevaTarifa Nueva(TipoTramite tipo, string concepto, Dinero monto, UnidadCobro unidad, DateOnly desde, DateOnly hoy)
    {
        // JES-4 (#244): el cobro en línea solo suma pesos y no hay un valor vigente de la UMA para convertir; una
        // tarifa en UMA dejaría su trámite sin forma de pagar.
        if (unidad != UnidadCobro.Pesos)
        {
            throw new Validacion("unidad_cobro", "Las tarifas se publican en pesos (MXN): el cobro en línea no convierte UMA");
        }
        var c = TextoAdm.Limpio(concepto);
        if (c.Length == 0 || TextoAdm.Caracteres(c) > 120)
        {
            throw new Validacion("concepto", "El concepto es obligatorio (hasta 120 caracteres)");
        }
        ValidarMonto(monto);
        // La historia no se reescribe: una tarifa nueva rige de hoy en adelante.
        ValidarInicio(desde, hoy);
        return new NuevaTarifa(tipo, c, monto, unidad, desde);
    }

    /// <summary>Hasta cuántos años adelante se programa un precio: más allá es un error de captura (9999-12-31).</summary>
    public const int AniosAdelante = 2;

    /// <summary>
    /// Un precio en $0 volvería gratis el trámite sin pasar por las exenciones; si el concepto ya no se cobra, se
    /// retira. #625: la columna es numeric(12,2); un monto mayor daba 500.
    /// </summary>
    public static void ValidarMonto(Dinero monto)
    {
        if (monto.ComoDecimal <= 0m)
        {
            throw new Validacion("monto", "El monto tiene que ser mayor que $0. Si el concepto ya no se cobra, retíralo");
        }
        if (monto.ComoDecimal > MontoMaximo)
        {
            throw new Validacion("monto", "El monto no puede pasar de $9,999,999,999.99");
        }
    }

    /// <summary>El primer día va de hoy a <see cref="AniosAdelante"/> años adelante.</summary>
    public static void ValidarInicio(DateOnly desde, DateOnly hoy)
    {
        if (desde < hoy)
        {
            throw new Validacion("vigente_desde", "La vigencia no puede empezar antes de hoy");
        }
        if (desde > hoy.AddYears(AniosAdelante))
        {
            throw new Validacion("vigente_desde", $"Solo se programan precios de los próximos {AniosAdelante} años");
        }
    }

    /// <summary>Lo más que cabe en <c>catalogo.tarifa.monto</c> (<c>numeric(12,2)</c>).</summary>
    public const decimal MontoMaximo = 9_999_999_999.99m;

    /// <summary>
    /// #625: el mismo concepto con otras mayúsculas es el mismo concepto: se publica con la forma que ya está registrada,
    /// para que sea una versión nueva y no un renglón más en el cobro.
    /// </summary>
    public NuevaTarifa ConConcepto(string registrado) => new(TipoTramite, registrado, Monto, UnidadCobro, Desde);

    /// <summary>
    /// RF-ADM-01: dadas las versiones que se traslapan con <c>[desde, ∞)</c>, decide cuál cerrar. Solo se acepta
    /// cerrar UNA versión que empezó antes; una versión que inicia el mismo día o después sería reescribir lo programado.
    /// </summary>
    public long? VersionACerrar(IReadOnlyList<Tarifa> traslapadas)
    {
        ArgumentNullException.ThrowIfNull(traslapadas);
        return traslapadas switch
        {
            [] => null,
            [var anterior] when anterior.Desde < Desde => anterior.Id,
            _ => throw new Conflicto("Ya hay una versión de esta tarifa que inicia en esa fecha o después"),
        };
    }
}

/// <summary>Catálogos que el administrador consulta (lista blanca: nada de nombres de tabla del cliente).</summary>
public enum Catalogo
{
    Tarifa,
    TipoDocumento,
    RequisitoTramite,
    TipologiaConstruccion,
    ValorConstruccion,
    Coeficiente,
    DiaInhabil,
    ProveedorServicio,
}

/// <summary>Contenido genérico de un catálogo para pintarlo como tabla.</summary>
public sealed record TablaCatalogo(IReadOnlyList<string> Columnas, IReadOnlyList<IReadOnlyList<string?>> Filas, long Total)
{
    /// <summary>Arma la tabla en el orden de las columnas; los valores sensibles se ocultan.</summary>
    public static TablaCatalogo DesdeObjetos(IReadOnlyList<string> columnas, IReadOnlyList<JsonElement> objetos, long total)
    {
        ArgumentNullException.ThrowIfNull(columnas);
        ArgumentNullException.ThrowIfNull(objetos);
        var filas = objetos.Select(o => (IReadOnlyList<string?>)[.. columnas.Select(c =>
        {
            var v = o.ValueKind == JsonValueKind.Object && o.TryGetProperty(c, out var x) ? JsonSerde.Texto(x) : null;
            return ReglasAdministracion.EsSensible(c) && v is not null ? ReglasAdministracion.Oculto : v;
        })]).ToList();
        return new TablaCatalogo(columnas, filas, total);
    }
}

// ---------------------------------------------------------------------
// Panel
// ---------------------------------------------------------------------

/// <param name="Rol">Clave del rol.</param>
public sealed record ConteoRolEstado(string Rol, EstadoCuenta Estado, long Total);

public sealed record ConteoDia(DateOnly Fecha, long Total);

public sealed record ResumenSolicitudes(long Total, long Errores5xx, int? P95Ms);

public sealed record ConteoEntidad(string Entidad, long Total);

// ---------------------------------------------------------------------
// Reglas
// ---------------------------------------------------------------------

public static class ReglasAdministracion
{
    /// <summary>Permisos con que el ADM sigue administrando: quitárselos dejaría el sistema sin dueño.</summary>
    public static readonly IReadOnlyList<string> PermisosAdmFijos = ["usuario:administrar:todos"];

    public const string Oculto = "[protegido]";

    /// <summary>
    /// Usuarios, roles, catálogos y trabajos solo los administra el ADM (ERS §14.1, #204): ninguna otra base
    /// recibe estos permisos, aunque las rutas también los revisen.
    /// </summary>
    private static readonly string[] SoloAdm = ["usuario:administrar:", "catalogo:administrar:", "trabajo:administrar:"];

    /// <summary>Permisos que una base nunca recibe (RF-ROL-02). Espejo de <c>seguridad.fn_permiso_prohibido</c>.</summary>
    private static string[] Prohibidos(Rol @base) => @base switch
    {
        // MIG-13 (#451, ADR-0011): el ADM ve trámites y reasigna casos; no los pide, firma, autoriza ni cobra.
        Rol.Administrador => ["tramite:solicitar:", "cedula:", "movimiento:", "controversia:", "pago:", "recibo:", "cobro:", "identidad:", "valor:"],
        Rol.Gestor => [.. SoloAdm, "pago:resolver:", "recibo:cancelar:", "cobro:autorizar:", "valor:autorizar:", "movimiento:autorizar:", "cedula:firmar:", "controversia:resolver:", "caso:reasignar:"],
        Rol.Director => [.. SoloAdm, "pago:proponer:", "recibo:pedir_cancelacion:", "cobro:proponer:", "valor:proponer:", "movimiento:abrir:", "predio:trazar:", "ot:abrir:", "cedula:editar:"],
        _ => SoloAdm,
    };

    /// <summary>
    /// #815: ¿la base nunca recibe este permiso? Además de <see cref="Prohibidos"/>, el personal no recibe los de una
    /// cuenta sobre lo suyo (<c>:propios</c>, <c>:instrumento</c>), y #863: el ciudadano y la persona moral solo reciben
    /// esos; ninguno del personal (<c>:todos</c>, <c>:a_nombre</c>, <c>:ot</c>, <c>:exento</c>, <c>:alta</c>).
    /// </summary>
    public static bool NoLoRecibe(Rol @base, string permiso)
    {
        ArgumentNullException.ThrowIfNull(permiso);
        var sobreLoSuyo = permiso.EndsWith(":propios", StringComparison.Ordinal) || permiso.EndsWith(":instrumento", StringComparison.Ordinal);
        return Prohibidos(@base).Any(r => permiso.StartsWith(r, StringComparison.Ordinal)) || @base.EsPersonal() == sobreLoSuyo;
    }

    /// <summary>#815: las bases que nunca reciben el permiso; la web no lo ofrece en sus roles.</summary>
    public static IReadOnlyList<Rol> BasesQueNoLoReciben(string permiso) => [.. Enum.GetValues<Rol>().Where(r => NoLoRecibe(r, permiso))];

    private static readonly string[] Sensibles = ["hash", "secret", "token", "totp", "contrasena", "password", "llave_privada"];

    private static void NoASiMismo(Actor actor, Objetivo objetivo, string que)
    {
        if (actor.UsuarioId == objetivo.Id)
        {
            throw new Conflicto($"No puedes {que} tu propia cuenta; pídelo a otro administrador");
        }
    }

    private static void NoDadoDeBaja(Objetivo objetivo)
    {
        if (objetivo.Estado == EstadoUsuario.Baja)
        {
            throw new Conflicto("La cuenta está dada de baja");
        }
    }

    /// <summary>RF-ADM-01: cambio de rol (<paramref name="clave"/>, que parte de <paramref name="base"/>). El rol MOR exige ser persona moral o tener notaría asignada.</summary>
    public static void ValidarCambioRol(Actor actor, Objetivo objetivo, string clave, Rol @base)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(objetivo);
        NoASiMismo(actor, objetivo, "cambiar el rol de");
        NoDadoDeBaja(objetivo);
        if (objetivo.Rol == clave)
        {
            throw new Conflicto($"La cuenta ya tiene el rol {clave}");
        }
        if (@base == Rol.Moral && !objetivo.TieneNotaria && !objetivo.EsMoral)
        {
            throw new Validacion("rol", "Para este rol la cuenta debe ser de persona moral o tener una notaría asignada");
        }
    }

    public static void ValidarBloqueo(Actor actor, Objetivo objetivo)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(objetivo);
        NoASiMismo(actor, objetivo, "bloquear");
        NoDadoDeBaja(objetivo);
        if (objetivo.Estado == EstadoUsuario.Bloqueada)
        {
            throw new Conflicto("La cuenta ya está bloqueada");
        }
    }

    /// <summary>MIG-5 (#237): baja lógica. Nadie se da de baja a sí mismo y una baja no se repite.</summary>
    public static void ValidarBaja(Actor actor, Objetivo objetivo)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(objetivo);
        NoASiMismo(actor, objetivo, "dar de baja");
        NoDadoDeBaja(objetivo);
    }

    /// <summary>MIG-5 (#237): los datos de una cuenta dada de baja ya no cambian; el nombre de una persona moral es su razón social y aquí no se edita.</summary>
    public static void ValidarEdicion(Objetivo objetivo, bool cambiaNombre)
    {
        ArgumentNullException.ThrowIfNull(objetivo);
        NoDadoDeBaja(objetivo);
        if (cambiaNombre && objetivo.EsMoral)
        {
            throw new Conflicto("El nombre de una persona moral es su razón social; aquí solo se cambia el celular");
        }
    }

    /// <summary>#592: solo se reactiva una cuenta dada de baja.</summary>
    public static void ValidarReactivacion(Actor actor, Objetivo objetivo)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(objetivo);
        NoASiMismo(actor, objetivo, "reactivar");
        if (objetivo.Estado != EstadoUsuario.Baja)
        {
            throw new Conflicto("La cuenta no está dada de baja");
        }
        if (objetivo.Eliminada)
        {
            throw new Conflicto("Su dueño eliminó esta cuenta: no se reactiva. Si quiere volver, se registra otra vez");
        }
    }

    /// <summary>Quita el bloqueo administrativo y también el temporal por intentos.</summary>
    public static void ValidarDesbloqueo(Objetivo objetivo, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(objetivo);
        NoDadoDeBaja(objetivo);
        var temporal = objetivo.BloqueadoHasta is { } h && h > ahora;
        if (objetivo.Estado != EstadoUsuario.Bloqueada && !temporal)
        {
            throw new Conflicto("La cuenta no está bloqueada");
        }
    }

    /// <summary>#769: cerrar las sesiones de otra cuenta sin bloquearla. Las propias se cierran con «Cerrar sesión».</summary>
    public static void ValidarCierreSesiones(Actor actor, Objetivo objetivo)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(objetivo);
        NoASiMismo(actor, objetivo, "cerrar las sesiones de");
        NoDadoDeBaja(objetivo);
    }

    public static void ValidarReinicioTotp(Objetivo objetivo)
    {
        ArgumentNullException.ThrowIfNull(objetivo);
        if (!objetivo.TieneTotp)
        {
            throw new Conflicto("La cuenta no tiene segundo factor activo");
        }
    }

    /// <summary>#703: solo un Director firma documentos, y con una sola llave vigente.</summary>
    public static void ValidarLlaveFirma(Objetivo objetivo, bool esDirector, bool tieneLlave)
    {
        ArgumentNullException.ThrowIfNull(objetivo);
        NoDadoDeBaja(objetivo);
        if (!esDirector)
        {
            throw new Conflicto("Solo el Director firma documentos con llave");
        }
        if (tieneLlave)
        {
            throw new Conflicto("La cuenta ya tiene una llave de firma vigente");
        }
    }

    public static void ValidarReinicioEfirma(Objetivo objetivo)
    {
        ArgumentNullException.ThrowIfNull(objetivo);
        if (!objetivo.TieneEfirma)
        {
            throw new Conflicto("La cuenta no tiene e.firma registrada");
        }
    }

    /// <summary>Solo se borra un rol creado y sin cuentas.</summary>
    public static void ValidarBajaRol(RolConPermisos r)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (r.Sistema)
        {
            throw new Conflicto("Los roles de sistema no se borran");
        }
        if (r.Usuarios > 0)
        {
            throw new Conflicto($"{r.Usuarios} cuenta(s) tienen el rol {r.Clave}; cámbialas antes de borrarlo");
        }
    }

    /// <summary>
    /// Cambio de permisos de un rol (RF-ADM-01). Devuelve (agregar, quitar) contra <paramref name="actuales"/>.
    /// <paramref name="existentes"/> es el catálogo <c>seguridad.permiso</c>. Separación de funciones (§4.2): un rol
    /// con base ADM no recibe permisos de trámites, cédulas ni movimientos; el ADM de sistema tampoco pierde los suyos fijos.
    /// </summary>
    public static (IReadOnlyList<string> Agregar, IReadOnlyList<string> Quitar) CambioPermisos(
        Rol @base, bool sistema, IEnumerable<string> nuevos, IReadOnlyList<string> actuales, IReadOnlyList<string> existentes)
    {
        ArgumentNullException.ThrowIfNull(nuevos);
        ArgumentNullException.ThrowIfNull(actuales);
        ArgumentNullException.ThrowIfNull(existentes);
        // sort + dedup de Rust: orden por bytes.
        var lista = nuevos.Select(p => p.Trim()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (lista.FirstOrDefault(p => !existentes.Contains(p)) is { } noExiste)
        {
            throw new Validacion("permisos", $"No existe el permiso {noExiste}");
        }
        if (lista.FirstOrDefault(p => NoLoRecibe(@base, p)) is { } prohibido)
        {
            throw new Validacion("permisos", $"Separación de funciones: {@base.Nombre()} no recibe {prohibido}");
        }
        if (@base == Rol.Administrador)
        {
            if (PermisosAdmFijos.FirstOrDefault(p => sistema && !lista.Contains(p)) is { } fijo)
            {
                throw new Validacion("permisos", $"El administrador no puede perder {fijo}");
            }
        }
        return ([.. lista.Where(p => !actuales.Contains(p))], [.. actuales.Where(p => !lista.Contains(p))]);
    }

    /// <summary>Columnas cuyo valor nunca sale de la base: hashes, secretos, tokens.</summary>
    public static bool EsSensible(string campo)
    {
        ArgumentNullException.ThrowIfNull(campo);
        var c = campo.ToLowerInvariant();
        return Sensibles.Any(s => c.Contains(s, StringComparison.Ordinal));
    }

    /// <summary>
    /// RF-ADM-02: resumen legible de un renglón de la bitácora. En un UPDATE solo salen los campos que cambiaron; en
    /// INSERT/DELETE, todos. Lo sensible se reporta como cambiado pero con el valor oculto.
    /// </summary>
    public static IReadOnlyList<Cambio> ResumirCambios(JsonElement? anterior, JsonElement? nuevo)
    {
        static Dictionary<string, JsonElement> Objeto(JsonElement? v)
        {
            var d = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            if (v is { ValueKind: JsonValueKind.Object } o)
            {
                foreach (var p in o.EnumerateObject())
                {
                    d[p.Name] = p.Value;
                }
            }
            return d;
        }
        var (a, n) = (Objeto(anterior), Objeto(nuevo));
        var campos = a.Keys.Concat(n.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        var cambios = new List<Cambio>();
        foreach (var campo in campos)
        {
            JsonElement? va = a.TryGetValue(campo, out var x) ? x : null;
            JsonElement? vn = n.TryGetValue(campo, out var y) ? y : null;
            if (anterior is not null && nuevo is not null && JsonSerde.Iguales(va, vn))
            {
                continue;
            }
            string? Mostrar(JsonElement? v)
            {
                var t = v is { } e ? JsonSerde.Texto(e) : null;
                return EsSensible(campo) && t is not null ? Oculto : t;
            }
            cambios.Add(new Cambio(campo, Mostrar(va), Mostrar(vn)));
        }
        return cambios;
    }

    public static string Nombre(this Catalogo c) => c switch
    {
        Catalogo.Tarifa => "Tarifas",
        Catalogo.TipoDocumento => "Tipos de documento",
        Catalogo.RequisitoTramite => "Requisitos por trámite",
        Catalogo.TipologiaConstruccion => "Tipologías de construcción",
        Catalogo.ValorConstruccion => "Valores unitarios de construcción",
        Catalogo.Coeficiente => "Coeficientes de mérito y demérito",
        Catalogo.DiaInhabil => "Días inhábiles",
        _ => "Proveedores de servicios",
    };
}

// ---------------------------------------------------------------------
// Puertos
// ---------------------------------------------------------------------

public interface IRepoAdministracion
{
    Task<Pagina<UsuarioResumen>> ListarUsuariosAdmin(FiltroUsuarios filtro, Paginacion pag, CancellationToken ct = default);

    Task<UsuarioDetalle?> DetalleUsuarioAdmin(UsuarioId id, CancellationToken ct = default);

    /// <summary>Bloquea la fila (<c>FOR UPDATE</c>) para que dos administradores no choquen.</summary>
    Task<Objetivo?> ObjetivoAdmin(UsuarioId id, CancellationToken ct = default);

    /// <summary>
    /// #626: si la cuenta es el único Administrador activo. Toma un candado para que dos administradores que se quitan
    /// el rol (o se dan de baja o se bloquean) a la vez no se dejen el uno al otro sin nadie.
    /// </summary>
    Task<bool> EsUltimoAdministrador(UsuarioId id, CancellationToken ct = default);

    Task AsignarRolUsuario(UsuarioId id, string clave, CancellationToken ct = default);

    /// <summary><c>true</c> = bloqueo administrativo; <c>false</c> = vuelve a su estado previo y limpia intentos.</summary>
    Task FijarBloqueoUsuario(UsuarioId id, bool bloquear, CancellationToken ct = default);

    /// <summary>MIG-5 (#237): baja lógica; un disparador devuelve al reparto los casos de un Gestor (RF-CAS-06).</summary>
    Task DarDeBajaUsuario(UsuarioId id, CancellationToken ct = default);

    /// <summary>MIG-5 (#237): cambia el nombre (persona física) y el celular, que vuelve a quedar sin verificar.</summary>
    /// <remarks><c>false</c> si los datos ya eran esos.</remarks>
    Task<bool> EditarDatosUsuario(UsuarioId id, NombreEditado? nombre, string? celular, CancellationToken ct = default);

    /// <summary>#703: si su rol es Director o se creó a partir de él.</summary>
    Task<bool> EsDirector(UsuarioId id, CancellationToken ct = default);

    /// <summary>#703: registra la clave pública de su llave de firma, vigente 2 años.</summary>
    Task RegistrarLlaveFirma(UsuarioId titular, string kid, byte[] clavePublica, CancellationToken ct = default);

    Task QuitarTotpUsuario(UsuarioId id, CancellationToken ct = default);

    /// <summary>#592: la cuenta dada de baja vuelve a su estado (verificada, o pendiente si nunca confirmó su correo).</summary>
    /// <remarks><c>true</c> si vuelve bloqueada, como estaba antes de la baja (#631).</remarks>
    Task<bool> ReactivarUsuario(UsuarioId id, CancellationToken ct = default);

    /// <summary>#592: solicitudes de reactivación sin decidir, de la más antigua a la más nueva.</summary>
    Task<IReadOnlyList<SolicitudReactivacion>> ReactivacionesPendientes(CancellationToken ct = default);

    /// <summary>#914: solicitudes de baja sin decidir, de la más antigua a la más nueva.</summary>
    Task<IReadOnlyList<SolicitudBaja>> BajasPendientes(CancellationToken ct = default);

    /// <summary>#914: la solicitud de baja pendiente, bloqueada (<c>FOR UPDATE</c>) para que dos administradores no la decidan a la vez.</summary>
    Task<SolicitudBaja?> BajaPendiente(long id, CancellationToken ct = default);

    /// <summary>#914: cierra la solicitud de baja pendiente de la cuenta (si la hay) con la decisión de quien está en sesión.</summary>
    Task CerrarSolicitudBaja(UsuarioId usuario, bool aprobada, string motivo, CancellationToken ct = default);

    /// <summary>#598: los últimos correos que se le mandaron a la cuenta, del más nuevo al más viejo.</summary>
    Task<IReadOnlyList<CorreoEnviado>> CorreosDeUsuario(UsuarioId id, int limite, CancellationToken ct = default);

    /// <summary>#598: los últimos enlaces de un solo uso de la cuenta, del más nuevo al más viejo.</summary>
    Task<IReadOnlyList<EnlaceCuenta>> EnlacesDeUsuario(UsuarioId id, int limite, CancellationToken ct = default);

    /// <summary>#592: la solicitud pendiente, bloqueada (<c>FOR UPDATE</c>) para que dos administradores no la decidan a la vez.</summary>
    Task<SolicitudReactivacion?> ReactivacionPendiente(long id, CancellationToken ct = default);

    /// <summary>#592: cierra la solicitud pendiente de la cuenta (si la hay) con la decisión de quien está en sesión.</summary>
    Task CerrarReactivacion(UsuarioId usuario, bool aprobada, string motivo, CancellationToken ct = default);

    /// <summary>Correo de la cuenta, para avisarle.</summary>
    Task<string> CorreoDeUsuario(UsuarioId id, CancellationToken ct = default);

    Task QuitarEfirmaUsuario(UsuarioId id, CancellationToken ct = default);

    Task<IReadOnlyList<RolConPermisos>> RolesConPermisos(CancellationToken ct = default);

    /// <summary>Catálogo completo de permisos.</summary>
    Task<IReadOnlyList<PermisoDescrito>> PermisosExistentes(CancellationToken ct = default);

    Task CrearRolNuevo(NuevoRol r, CancellationToken ct = default);

    Task BorrarRolCreado(string clave, CancellationToken ct = default);

    Task FijarPermisosRol(string clave, IReadOnlyList<string> agregar, IReadOnlyList<string> quitar, CancellationToken ct = default);

    /// <summary>Evento de dominio en la bitácora (además del UPDATE que registra el trigger). <paramref name="detalle"/> es JSON.</summary>
    Task RegistrarEventoBitacora(string accion, string entidad, string entidadId, string detalle, CancellationToken ct = default);
}

public interface IRepoBitacora
{
    Task<Pagina<EventoBitacora>> ListarBitacora(FiltroBitacora filtro, Paginacion pag, CancellationToken ct = default);

    Task<IReadOnlyList<string>> EntidadesBitacora(CancellationToken ct = default);

    Task<VerificacionBitacora> VerificarBitacora(CancellationToken ct = default);

    Task<Pagina<Solicitud>> ListarSolicitudes(FiltroSolicitudes filtro, Paginacion pag, CancellationToken ct = default);

    /// <summary>#768: intentos de inicio de sesión, del más reciente al más antiguo.</summary>
    Task<Pagina<IntentoAcceso>> ListarAccesos(FiltroAccesos filtro, Paginacion pag, CancellationToken ct = default);

    /// <summary>#768: cuentas e IP con al menos <paramref name="minimo"/> fallos desde <paramref name="desde"/>, las de más fallos primero.</summary>
    Task<IReadOnlyList<AccesoSospechoso>> AccesosSospechosos(DateTimeOffset desde, int minimo, CancellationToken ct = default);
}

public interface IRepoTarifas
{
    /// <param name="concepto">#860: solo las versiones de ese concepto (sin distinguir mayúsculas).</param>
    Task<Pagina<Tarifa>> ListarTarifas(TipoTramite? tipo, DateOnly? vigentesEn, string? concepto, Paginacion pag, CancellationToken ct = default);

    /// <summary>#860: todas las versiones, para agruparlas por concepto (son decenas, no miles).</summary>
    Task<IReadOnlyList<Tarifa>> TodasLasTarifas(TipoTramite? tipo, CancellationToken ct = default);

    /// <summary>#860: la versión del mismo concepto que termina el día que empieza <paramref name="t"/>.</summary>
    Task<Tarifa?> TarifaAnterior(Tarifa t, CancellationToken ct = default);

    /// <summary>
    /// #860: corrige en su lugar una versión programada (monto y primer día) y mueve el fin de la anterior a ese día,
    /// en el orden que no traslapa.
    /// </summary>
    Task EditarTarifa(Tarifa t, Dinero monto, DateOnly desde, CancellationToken ct = default);

    Task<IReadOnlyList<Tarifa>> TarifasVigentes(DateOnly hoy, CancellationToken ct = default);

    /// <summary>Versiones del mismo concepto que se traslapan con <c>[desde, ∞)</c>, bloqueadas para que dos publicaciones simultáneas no choquen.</summary>
    Task<IReadOnlyList<Tarifa>> TarifasTraslapadas(TipoTramite tipo, string concepto, DateOnly desde, CancellationToken ct = default);

    Task CerrarTarifa(long id, DateOnly hasta, CancellationToken ct = default);

    Task<Tarifa> CrearTarifa(NuevaTarifa t, CancellationToken ct = default);

    /// <summary>#625: cómo está escrito ya ese concepto del tipo, sin distinguir mayúsculas; <c>null</c> si es nuevo.</summary>
    Task<string?> ConceptoRegistrado(TipoTramite tipo, string concepto, CancellationToken ct = default);

    /// <summary>La versión, bloqueada junto con las publicaciones de su concepto.</summary>
    Task<Tarifa?> TarifaParaCambiar(long id, CancellationToken ct = default);

    /// <summary>
    /// #625: borra una versión que todavía no entra en vigor y le devuelve su fin a la que la antecedía (la que se
    /// cerró al publicarla).
    /// </summary>
    Task CancelarTarifa(Tarifa t, CancellationToken ct = default);

    Task<IReadOnlyList<(Catalogo Catalogo, long Registros)>> CatalogosConConteo(CancellationToken ct = default);

    Task<TablaCatalogo> FilasCatalogo(Catalogo catalogo, Paginacion pag, CancellationToken ct = default);
}

public interface IRepoPanel
{
    Task<IReadOnlyList<ConteoRolEstado>> UsuariosPorRolEstado(CancellationToken ct = default);

    /// <summary>Serie diaria (con ceros) de los últimos <paramref name="dias"/> días legales, terminando hoy.</summary>
    Task<IReadOnlyList<ConteoDia>> AltasPorDia(int dias, CancellationToken ct = default);

    Task<ResumenSolicitudes> Solicitudes24h(CancellationToken ct = default);

    Task<IReadOnlyList<ConteoEntidad>> EventosPorEntidad(int dias, CancellationToken ct = default);
}
