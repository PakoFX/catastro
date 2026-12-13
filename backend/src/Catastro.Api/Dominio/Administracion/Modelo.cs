using System.Globalization;
using System.Text.Json.Serialization;
using Catastro.Core;
using Catastro.Core.Administracion;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Mvc;

namespace Catastro.Api.Dominio.Administracion;

// DTOs de administración (portado de dominio/administracion/modelo.rs). Las listas responden { elementos, total };
// los filtros llegan por query string y se validan TODOS a la vez (422 con `campos`).

/// <summary>Junta los errores de varios campos en un solo 422 (como <c>Errores</c> de Rust).</summary>
internal sealed class Errores
{
    private readonly SortedDictionary<string, string> _campos = new(StringComparer.Ordinal);

    public T? Revisar<T>(Func<T> f) where T : struct
    {
        try
        {
            return f();
        }
        catch (Validacion v)
        {
            _campos[v.Campo] = v.Mensaje;
            return null;
        }
        catch (ErrorDominio e)
        {
            _campos["consulta"] = e.Message;
            return null;
        }
    }

    public T? RevisarRef<T>(Func<T> f) where T : class
    {
        try
        {
            return f();
        }
        catch (Validacion v)
        {
            _campos[v.Campo] = v.Mensaje;
            return null;
        }
        catch (ErrorDominio e)
        {
            _campos["consulta"] = e.Message;
            return null;
        }
    }

    public void Agregar(string campo, string mensaje) => _campos[campo] = mensaje;

    public void Terminar()
    {
        if (_campos.Count > 0)
        {
            throw new ValidacionCampos(_campos);
        }
    }
}

/// <summary>
/// Lectura de la query string con los tipos de Rust. Como el extractor <c>Consulta</c>, un valor que no es de su tipo
/// es 422 en <c>consulta</c> ANTES de revisar permisos (el extractor corre antes del handler).
/// </summary>
internal static class Query
{
    private static Validacion Mal(string campo) => new("consulta", $"{campo}: valor inválido");

    public static uint? U32(string? v, string campo) =>
        v is null ? null : uint.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : throw Mal(campo);

    public static long? I64(string? v, string campo) =>
        v is null ? null : long.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : throw Mal(campo);

    public static bool? Bool(string? v, string campo) => v switch
    {
        null => null,
        "true" => true,
        "false" => false,
        _ => throw Mal(campo),
    };

    public static DateOnly? Fecha(string? v, string campo) =>
        v is null ? null : DateOnly.TryParseExact(v, "yyyy-M-d", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) ? f : throw Mal(campo);

    public static string? NoVacio(string? v) => v?.Trim() is { Length: > 0 } t ? t : null;

    /// <summary><c>Paginacion::nueva</c> con u32 (los valores enormes se acotan a int: igual quedan fuera de rango).</summary>
    public static Paginacion Pagina(uint? pagina, uint? porPagina) =>
        Paginacion.Nueva(pagina is { } p ? (int)Math.Min(p, int.MaxValue) : null, porPagina is { } n ? (int)Math.Min(n, int.MaxValue) : null);

    public static void RangoFechas(Errores e, DateOnly? desde, DateOnly? hasta)
    {
        if (desde is { } d && hasta is { } h && d > h)
        {
            e.Agregar("hasta", "La fecha final es anterior a la inicial");
        }
    }

    /// <summary><c>opcional::&lt;T&gt;</c>: vacío = sin filtro; si no, el enum o un error en el campo.</summary>
    public static T? Enum<T>(Errores e, string campo, string? v) where T : struct, System.Enum
    {
        var t = NoVacio(v);
        if (t is null)
        {
            return null;
        }
        if (EnumBd.TryParse<T>(t, out var r))
        {
            return r;
        }
        e.Agregar(campo, $"valor desconocido de {typeof(T).Name}");
        return null;
    }
}

public sealed record ConsultaPagina(
    [property: FromQuery(Name = "pagina")] string? Pagina,
    [property: FromQuery(Name = "por_pagina")] string? PorPagina)
{
    internal (uint?, uint?) Leer() => (Query.U32(Pagina, "pagina"), Query.U32(PorPagina, "por_pagina"));

    internal static Paginacion Validar((uint? Pagina, uint? PorPagina) l)
    {
        var e = new Errores();
        var p = e.Revisar(() => Query.Pagina(l.Pagina, l.PorPagina));
        e.Terminar();
        return p!.Value;
    }
}

/// <param name="Q">Texto a buscar en nombre o correo.</param>
/// <param name="Rol">Clave del rol: CIU, MOR, GES, DIR, ADM o uno creado.</param>
/// <param name="Estado">activo | bloqueado | sin_verificar | baja</param>
public sealed record ConsultaUsuarios(
    [property: FromQuery(Name = "q")] string? Q,
    [property: FromQuery(Name = "rol")] string? Rol,
    [property: FromQuery(Name = "estado")] string? Estado,
    [property: FromQuery(Name = "pagina")] string? Pagina,
    [property: FromQuery(Name = "por_pagina")] string? PorPagina)
{
    internal (uint?, uint?) Leer() => (Query.U32(Pagina, "pagina"), Query.U32(PorPagina, "por_pagina"));

    internal (FiltroUsuarios, Paginacion) Validar((uint? Pagina, uint? PorPagina) l)
    {
        var e = new Errores();
        var rol = Query.NoVacio(Rol)?.ToUpperInvariant();
        if (rol is not null && (rol.Length != 3 || !rol.All(char.IsAsciiLetterUpper)))
        {
            e.Agregar("rol", "La clave del rol son 3 letras");
        }
        var estado = Query.Enum<EstadoCuenta>(e, "estado", Estado);
        var p = e.Revisar(() => Query.Pagina(l.Pagina, l.PorPagina));
        e.Terminar();
        return (new FiltroUsuarios(Query.NoVacio(Q), rol, estado), p!.Value);
    }
}

/// <param name="Entidad">Tabla afectada (<c>esquema.tabla</c>), de <c>GET /bitacora/entidades</c>.</param>
/// <param name="EntidadId">Id del registro afectado (para ver la historia de uno, junto con <c>entidad</c>).</param>
/// <param name="Accion">INSERT, UPDATE, DELETE o evento de dominio (BLOQUEAR, CAMBIAR_ROL…).</param>
/// <param name="Usuario">Id del usuario que hizo el cambio.</param>
/// <param name="Desde">Día inicial (inclusive, hora de Coatzacoalcos).</param>
/// <param name="Hasta">Día final (inclusive).</param>
public sealed record ConsultaBitacora(
    [property: FromQuery(Name = "entidad")] string? Entidad,
    [property: FromQuery(Name = "entidad_id")] string? EntidadId,
    [property: FromQuery(Name = "accion")] string? Accion,
    [property: FromQuery(Name = "usuario")] string? Usuario,
    [property: FromQuery(Name = "desde")] string? Desde,
    [property: FromQuery(Name = "hasta")] string? Hasta,
    [property: FromQuery(Name = "pagina")] string? Pagina,
    [property: FromQuery(Name = "por_pagina")] string? PorPagina)
{
    internal (long? Usuario, DateOnly? Desde, DateOnly? Hasta, uint? Pagina, uint? PorPagina) Leer() =>
        (Query.I64(Usuario, "usuario"), Query.Fecha(Desde, "desde"), Query.Fecha(Hasta, "hasta"),
            Query.U32(Pagina, "pagina"), Query.U32(PorPagina, "por_pagina"));

    internal (FiltroBitacora, Paginacion) Validar((long? Usuario, DateOnly? Desde, DateOnly? Hasta, uint? Pagina, uint? PorPagina) l)
    {
        var e = new Errores();
        Query.RangoFechas(e, l.Desde, l.Hasta);
        var p = e.Revisar(() => Query.Pagina(l.Pagina, l.PorPagina));
        e.Terminar();
        return (new FiltroBitacora(
            Query.NoVacio(Entidad), Query.NoVacio(EntidadId), Query.NoVacio(Accion)?.ToUpperInvariant(),
            l.Usuario is { } u ? new UsuarioId(u) : null, l.Desde, l.Hasta), p!.Value);
    }
}

/// <param name="Metodo">GET, POST, PUT, PATCH, DELETE.</param>
/// <param name="EstadoHttp">Código exacto (<c>404</c>) o clase (<c>5xx</c>).</param>
/// <param name="Usuario">Id del usuario que hizo la solicitud.</param>
public sealed record ConsultaSolicitudes(
    [property: FromQuery(Name = "metodo")] string? Metodo,
    [property: FromQuery(Name = "estado_http")] string? EstadoHttp,
    [property: FromQuery(Name = "usuario")] string? Usuario,
    [property: FromQuery(Name = "desde")] string? Desde,
    [property: FromQuery(Name = "hasta")] string? Hasta,
    [property: FromQuery(Name = "pagina")] string? Pagina,
    [property: FromQuery(Name = "por_pagina")] string? PorPagina)
{
    internal (long? Usuario, DateOnly? Desde, DateOnly? Hasta, uint? Pagina, uint? PorPagina) Leer() =>
        (Query.I64(Usuario, "usuario"), Query.Fecha(Desde, "desde"), Query.Fecha(Hasta, "hasta"),
            Query.U32(Pagina, "pagina"), Query.U32(PorPagina, "por_pagina"));

    internal (FiltroSolicitudes, Paginacion) Validar((long? Usuario, DateOnly? Desde, DateOnly? Hasta, uint? Pagina, uint? PorPagina) l)
    {
        var e = new Errores();
        var estado = Query.NoVacio(EstadoHttp) is { } s ? e.Revisar(() => RangoEstado.Parse(s)) : null;
        Query.RangoFechas(e, l.Desde, l.Hasta);
        var p = e.Revisar(() => Query.Pagina(l.Pagina, l.PorPagina));
        e.Terminar();
        return (new FiltroSolicitudes(Query.NoVacio(Metodo), estado, l.Usuario is { } u ? new UsuarioId(u) : null, l.Desde, l.Hasta), p!.Value);
    }
}

/// <param name="Usuario">Id de la cuenta.</param>
/// <param name="Ip">IP exacta, IPv4 o IPv6.</param>
/// <param name="Exito"><c>true</c> = solo los que entraron; <c>false</c> = solo los fallidos.</param>
public sealed record ConsultaAccesos(
    [property: FromQuery(Name = "usuario")] string? Usuario,
    [property: FromQuery(Name = "ip")] string? Ip,
    [property: FromQuery(Name = "exito")] string? Exito,
    [property: FromQuery(Name = "desde")] string? Desde,
    [property: FromQuery(Name = "hasta")] string? Hasta,
    [property: FromQuery(Name = "pagina")] string? Pagina,
    [property: FromQuery(Name = "por_pagina")] string? PorPagina)
{
    internal (long? Usuario, bool? Exito, DateOnly? Desde, DateOnly? Hasta, uint? Pagina, uint? PorPagina) Leer() =>
        (Query.I64(Usuario, "usuario"), Query.Bool(Exito, "exito"), Query.Fecha(Desde, "desde"), Query.Fecha(Hasta, "hasta"),
            Query.U32(Pagina, "pagina"), Query.U32(PorPagina, "por_pagina"));

    internal (FiltroAccesos, Paginacion) Validar((long? Usuario, bool? Exito, DateOnly? Desde, DateOnly? Hasta, uint? Pagina, uint? PorPagina) l)
    {
        var e = new Errores();
        System.Net.IPAddress? ip = null;
        if (Query.NoVacio(Ip) is { } texto && !System.Net.IPAddress.TryParse(texto, out ip))
        {
            e.Agregar("ip", "No es una dirección IP válida");
        }
        Query.RangoFechas(e, l.Desde, l.Hasta);
        var p = e.Revisar(() => Query.Pagina(l.Pagina, l.PorPagina));
        e.Terminar();
        return (new FiltroAccesos(l.Usuario is { } u ? new UsuarioId(u) : null, ip, l.Exito, l.Desde, l.Hasta), p!.Value);
    }
}

/// <param name="TipoTramite">cedula, no_adeudo, alta…</param>
/// <param name="Vigentes"><c>true</c> = solo las vigentes hoy.</param>
/// <param name="Concepto">#860: solo las versiones de ese concepto (historial), sin distinguir mayúsculas.</param>
public sealed record ConsultaTarifas(
    [property: FromQuery(Name = "tipo_tramite")] string? TipoTramite,
    [property: FromQuery(Name = "vigentes")] string? Vigentes,
    [property: FromQuery(Name = "concepto")] string? Concepto,
    [property: FromQuery(Name = "pagina")] string? Pagina,
    [property: FromQuery(Name = "por_pagina")] string? PorPagina)
{
    internal (bool? Vigentes, uint? Pagina, uint? PorPagina) Leer() =>
        (Query.Bool(Vigentes, "vigentes"), Query.U32(Pagina, "pagina"), Query.U32(PorPagina, "por_pagina"));

    internal (TipoTramite?, bool, Paginacion) Validar((bool? Vigentes, uint? Pagina, uint? PorPagina) l)
    {
        var e = new Errores();
        var tipo = Query.Enum<TipoTramite>(e, "tipo_tramite", TipoTramite);
        var p = e.Revisar(() => Query.Pagina(l.Pagina, l.PorPagina));
        e.Terminar();
        return (tipo, l.Vigentes ?? false, p!.Value);
    }
}

// ---------------------------------------------------------------------
// Usuarios y roles
// ---------------------------------------------------------------------

public sealed record RolRef(string Clave, string Nombre);

/// <summary>Renglón de la tabla de usuarios. Sin contraseñas, secretos ni CURP.</summary>
/// <param name="Estado">activo | bloqueado | sin_verificar | baja</param>
/// <param name="UltimoAcceso">Último uso de alguna de sus sesiones.</param>
public sealed record UsuarioFila(long Id, string Nombre, string Correo, RolRef Rol, string Estado, bool TieneTotp, bool TieneEfirma, DateTimeOffset? UltimoAcceso, DateTimeOffset CreadoEn)
{
    public static UsuarioFila De(UsuarioResumen u)
    {
        return new(u.Id.Valor, u.Nombre, u.Correo, new RolRef(u.Rol, u.RolNombre), EnumBd.Texto(u.Estado), u.TieneTotp, u.TieneEfirma,
            u.UltimoAcceso, u.CreadoEn);
    }
}

/// <param name="BloqueadoHasta">Fin del bloqueo temporal por intentos, si lo hay.</param>
/// <param name="SesionesActivas">Sesiones vigentes (no revocadas, no expiradas, con uso en los últimos 30 min).</param>
/// <param name="Permisos">Permisos de su rol.</param>
/// <param name="TieneLlaveFirma">#703: si el Director puede firmar con su llave; <c>null</c> en los demás roles.</param>
/// <param name="EliminadaEn">#837: cuándo la eliminó su dueño; <c>null</c> si no. Una cuenta eliminada no se reactiva.</param>
/// <param name="Celular">#869: a 10 dígitos con lada (+52…).</param>
/// <param name="InvitacionVence">
/// #869: personal invitado que todavía no elige su contraseña: cuándo vence su enlace (en el pasado, ya venció).
/// <c>null</c> si ya entró o no tiene invitación.
/// </param>
public sealed record UsuarioDetalleDto(
    UsuarioFila Usuario,
    bool CorreoVerificado,
    bool CelularVerificado,
    short IntentosFallidos,
    DateTimeOffset? BloqueadoHasta,
    long SesionesActivas,
    IReadOnlyList<string> Permisos,
    bool? TieneLlaveFirma,
    DateTimeOffset? EliminadaEn,
    string? Celular,
    DateTimeOffset? InvitacionVence)
{
    public static UsuarioDetalleDto De(UsuarioDetalle d, bool? tieneLlaveFirma)
    {
        ArgumentNullException.ThrowIfNull(d);
        return new(UsuarioFila.De(d.Resumen), d.CorreoVerificado, d.CelularVerificado, d.IntentosFallidos, d.BloqueadoHasta, d.SesionesActivas, d.Permisos, tieneLlaveFirma, d.EliminadaEn,
            d.Celular, d.InvitacionVence);
    }
}

/// <summary>Alta de una cuenta del personal (RF-ADM-01). Sin contraseña: le llega un enlace para elegirla.</summary>
/// <param name="Rol">Clave de un rol del personal: GES, DIR, ADM o uno creado sobre ellos.</param>
public sealed record AltaPersonal(string Nombre, string PrimerApellido, string? SegundoApellido, string Curp, string? Rfc, string Correo, string Celular, string Rol);

public sealed record PersonalCreado(long Id);

/// <summary>MIG-5 (#237): lo que se omite no cambia. El nombre va completo (nombre y primer apellido); el celular, a 10 dígitos.</summary>
public sealed partial record EdicionUsuario(string? Nombre, string? PrimerApellido, string? SegundoApellido, string? Celular)
{
    // #632: letras con espacios, punto, guion y apóstrofo.
    [System.Text.RegularExpressions.GeneratedRegex(@"^\p{L}[\p{L}\p{M} .'’\-]*$")]
    private static partial System.Text.RegularExpressions.Regex DeNombre();

    /// <summary>Mayúsculas y sin espacios de más, como en el alta.</summary>
    private static string Limpio(string? s) =>
        string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    public (NombreEditado? Nombre, string? Celular) Validar()
    {
        var errores = new SortedDictionary<string, string>(StringComparer.Ordinal);
        NombreEditado? nombre = null;
        if (Nombre is not null || PrimerApellido is not null || SegundoApellido is not null)
        {
            var n = Limpio(Nombre);
            var p = Limpio(PrimerApellido);
            var m = Limpio(SegundoApellido);
            if (n.Length is 0 or > 100)
            {
                errores["nombre"] = "Escribe el nombre (hasta 100 caracteres)";
            }
            if (p.Length is 0 or > 100)
            {
                errores["primer_apellido"] = "Escribe el primer apellido (hasta 100 caracteres)";
            }
            if (m.Length > 100)
            {
                errores["segundo_apellido"] = "El segundo apellido tiene hasta 100 caracteres";
            }
            foreach (var (campo, valor) in new[] { ("nombre", n), ("primer_apellido", p), ("segundo_apellido", m) })
            {
                if (valor.Length > 0 && !DeNombre().IsMatch(valor))
                {
                    errores.TryAdd(campo, "Usa solo letras, espacios, punto, guion y apóstrofo");
                }
            }
            nombre = new NombreEditado(n, p, m.Length == 0 ? null : m);
        }
        string? celular = null;
        if (Celular is not null)
        {
            try
            {
                celular = Core.Valores.Celular.Nuevo(Celular).Valor;
            }
            catch (ErrorValor ex)
            {
                errores["celular"] = ex.Message;
            }
        }
        if (errores.Count == 0 && nombre is null && celular is null)
        {
            errores["cuerpo"] = "Indica el nombre o el celular";
        }
        return errores.Count > 0 ? throw new ValidacionCampos(errores) : (nombre, celular);
    }
}

/// <param name="Rol">Clave del rol nuevo.</param>
public sealed record CambioRol(string Rol);

/// <param name="Motivo">Justificación (5 a 500 caracteres); queda en la bitácora.</param>
public sealed record SolicitudBloqueo(string Motivo);

/// <summary>#592: una persona pidió que se reactive su cuenta dada de baja.</summary>
/// <param name="Usuario">Cuenta dada de baja.</param>
/// <param name="Rol">Clave del rol que tenía.</param>
/// <param name="Motivo">Por qué la quiere de vuelta, con sus palabras.</param>
public sealed record SolicitudReactivacionFila(long Id, long Usuario, string Nombre, string Correo, string Rol, string Motivo, DateTimeOffset PedidaEn)
{
    public static SolicitudReactivacionFila De(SolicitudReactivacion s) =>
        new(s.Id, s.Usuario.Valor, s.Nombre, s.Correo, s.Rol, s.Motivo, s.PedidaEn);
}

/// <summary>#598: lo que se le mandó a una cuenta por correo y sus enlaces de un solo uso.</summary>
public sealed record CorreosCuenta(IReadOnlyList<CorreoCuentaFila> Correos, IReadOnlyList<EnlaceCuentaFila> Enlaces);

/// <param name="Asunto">Asunto del correo; el cuerpo no se muestra porque lleva enlaces y códigos.</param>
/// <param name="Tipo">verificacion, intento_registro (alguien quiso registrarse con su correo), acceso, reactivacion, invitacion o tramite.</param>
/// <param name="Estado">Envío en la cola: pendiente, en_curso, terminado, fallido o descartado.</param>
public sealed record CorreoCuentaFila(long Id, string Asunto, string Tipo, DateTimeOffset EnviadoEn, string Estado, DateTimeOffset? TerminadoEn, string? Error)
{
    public static CorreoCuentaFila De(CorreoEnviado c) =>
        new(c.Id, c.Asunto, Correos.Tipo(c.Asunto), c.EnviadoEn, c.Estado, c.TerminadoEn, c.Error);
}

/// <param name="Proposito">verificar_correo, recuperar_password o reactivar_cuenta.</param>
/// <param name="Estado">usado, vencido o vigente.</param>
public sealed record EnlaceCuentaFila(string Proposito, DateTimeOffset Expira, DateTimeOffset? UsadoEn, string Estado)
{
    public static EnlaceCuentaFila De(EnlaceCuenta e) =>
        new(e.Proposito, e.Expira, e.UsadoEn, e.UsadoEn is not null ? "usado" : e.Expira <= DateTimeOffset.UtcNow ? "vencido" : "vigente");
}

/// <summary>#914: una persona pidió dar de baja su cuenta.</summary>
/// <param name="Usuario">Cuenta que quiere darse de baja.</param>
/// <param name="Rol">Clave de su rol.</param>
/// <param name="Motivo">Por qué la quiere dar de baja, con sus palabras.</param>
public sealed record SolicitudBajaFila(long Id, long Usuario, string Nombre, string Correo, string Rol, string Motivo, DateTimeOffset PedidaEn)
{
    public static SolicitudBajaFila De(SolicitudBaja s) =>
        new(s.Id, s.Usuario.Valor, s.Nombre, s.Correo, s.Rol, s.Motivo, s.PedidaEn);
}

/// <param name="Aprobar"><c>true</c> da de baja la cuenta; <c>false</c> rechaza la solicitud.</param>
/// <param name="Motivo">Justificación (5 a 500 caracteres); le llega a la persona y queda en la bitácora.</param>
public sealed record DecisionBaja(bool Aprobar, string Motivo);

/// <param name="Aprobar"><c>true</c> reactiva la cuenta; <c>false</c> rechaza la solicitud.</param>
/// <param name="Motivo">Justificación (5 a 500 caracteres); le llega a la persona y queda en la bitácora.</param>
public sealed record DecisionReactivacion(bool Aprobar, string Motivo);

/// <param name="NoLoReciben">#815: bases que nunca reciben este permiso (separación de funciones).</param>
public sealed record PermisoDescritoDto(string Permiso, string Descripcion, IReadOnlyList<string> NoLoReciben)
{
    public static PermisoDescritoDto De(PermisoDescrito p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new(p.Permiso, p.Descripcion, [.. ReglasAdministracion.BasesQueNoLoReciben(p.Permiso).Select(r => r.Clave())]);
    }
}

/// <param name="Base">Rol de sistema del que parte: decide qué ve en la base y qué pasos del flujo da.</param>
/// <param name="Sistema">Uno de los 8 de la ERS: no se borra.</param>
/// <param name="Usuarios">Cuántas cuentas tienen este rol.</param>
public sealed record RolDetalle(string Clave, string Base, bool Sistema, string Nombre, string? Descripcion, long Usuarios, IReadOnlyList<PermisoDescritoDto> Permisos)
{
    public static RolDetalle De(RolConPermisos r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(r.Clave, r.Base.Clave(), r.Sistema, r.Nombre, r.Descripcion, r.Usuarios, [.. r.Permisos.Select(PermisoDescritoDto.De)]);
    }
}

// ---------------------------------------------------------------------
// Bitácora y solicitudes
// ---------------------------------------------------------------------

/// <param name="Correo"><c>null</c> si la cuenta ya no existe.</param>
public sealed record UsuarioRef(long Id, string? Correo)
{
    public static UsuarioRef? De(UsuarioId? id, string? correo) => id is { } i ? new UsuarioRef(i.Valor, correo) : null;
}

/// <summary>Un campo cambiado. Hashes, secretos y tokens salen como <c>[protegido]</c>.</summary>
public sealed record CambioCampo(string Campo, string? Anterior, string? Nuevo);

/// <param name="Usuario">Quién hizo el cambio; <c>null</c> = el sistema.</param>
/// <param name="RequestId">Une el cambio con su solicitud en <c>GET /solicitudes</c>.</param>
public sealed record EventoBitacoraDto(long Id, DateTimeOffset Fecha, UsuarioRef? Usuario, string Accion, string Entidad, string EntidadId, Guid? RequestId, IReadOnlyList<CambioCampo> Cambios)
{
    public static EventoBitacoraDto De(EventoBitacora b)
    {
        ArgumentNullException.ThrowIfNull(b);
        return new(b.Id, b.Fecha, UsuarioRef.De(b.UsuarioId, b.UsuarioCorreo), b.Accion, b.Entidad, b.EntidadId, b.RequestId,
            [.. ReglasAdministracion.ResumirCambios(b.Anterior, b.Nuevo).Select(c => new CambioCampo(c.Campo, c.Anterior, c.Nuevo))]);
    }
}

/// <summary>Renglón del registro de solicitudes HTTP: sin cuerpo, query string, IP ni agente.</summary>
/// <param name="Ruta">Patrón de la ruta, no la URL real.</param>
public sealed record SolicitudHttp(Guid Id, Guid RequestId, string Metodo, string Ruta, short EstadoHttp, int DuracionMs, UsuarioRef? Usuario, string? Rol, DateTimeOffset Fecha)
{
    public static SolicitudHttp De(Solicitud s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new(s.Id, s.RequestId, s.Metodo, s.Ruta, s.EstadoHttp, s.DuracionMs, UsuarioRef.De(s.UsuarioId, s.UsuarioCorreo), s.Rol, s.Fecha);
    }
}

/// <summary>#768: un intento de inicio de sesión.</summary>
/// <param name="Usuario">La cuenta que se intentó; <c>null</c> si el correo, CURP o RFC no tiene cuenta.</param>
/// <param name="Agente">Navegador (User-Agent), hasta 256 caracteres.</param>
/// <param name="Motivo">Por qué falló; <c>null</c> si entró. <c>contrasena</c>: incorrecta; <c>bloqueada</c>: la cuenta estaba en su bloqueo temporal y no se revisó; <c>inexistente</c>: no hay cuenta con ese dato; <c>inactiva</c>: la contraseña es correcta, pero la cuenta está pendiente, bloqueada o de baja.</param>
public sealed record IntentoAccesoDto(long Id, DateTimeOffset Fecha, UsuarioRef? Usuario, string? Ip, string? Agente, bool Exito, string? Motivo)
{
    public static IntentoAccesoDto De(IntentoAcceso i)
    {
        ArgumentNullException.ThrowIfNull(i);
        return new(i.Id, i.Fecha, UsuarioRef.De(i.UsuarioId, i.UsuarioCorreo), i.Ip, i.Agente, i.Exito, i.Motivo is { } m ? EnumBd.Texto(m) : null);
    }
}

/// <summary>#768: una cuenta o una IP con muchos intentos fallidos en la última hora. Viene <c>usuario</c> o <c>ip</c>, no los dos.</summary>
public sealed record AccesoSospechosoDto(UsuarioRef? Usuario, string? Ip, long Fallos, DateTimeOffset Primero, DateTimeOffset Ultimo)
{
    public static AccesoSospechosoDto De(AccesoSospechoso a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return new(UsuarioRef.De(a.UsuarioId, a.UsuarioCorreo), a.Ip, a.Fallos, a.Primero, a.Ultimo);
    }
}

// ---------------------------------------------------------------------
// Tarifas y catálogos
// ---------------------------------------------------------------------

/// <param name="Monto">Importe exacto como texto decimal (nunca flotante).</param>
/// <param name="UnidadCobro">MXN | UMA</param>
/// <param name="VigenciaDesde">Primer día de vigencia.</param>
/// <param name="VigenciaHasta">Último día de vigencia (inclusive); <c>null</c> = sin fin.</param>
/// <param name="Vigente">Rige hoy (hora de Coatzacoalcos).</param>
public sealed record TarifaFila(long Id, string TipoTramite, string Concepto, Dinero Monto, string UnidadCobro, DateOnly VigenciaDesde, DateOnly? VigenciaHasta, bool Vigente)
{
    public static TarifaFila De(Tarifa t, DateOnly hoy)
    {
        ArgumentNullException.ThrowIfNull(t);
        return new(t.Id, EnumBd.Texto(t.TipoTramite), t.Concepto, t.Monto, EnumBd.Texto(t.UnidadCobro), t.Desde, t.Hasta?.AddDays(-1), t.Vigente(hoy));
    }
}

/// <summary>Tarifa vigente para la página pública.</summary>
public sealed record TarifaVigente(string TipoTramite, string Concepto, Dinero Monto, string UnidadCobro, DateOnly VigenciaDesde)
{
    public static TarifaVigente De(Tarifa t)
    {
        ArgumentNullException.ThrowIfNull(t);
        return new(EnumBd.Texto(t.TipoTramite), t.Concepto, t.Monto, EnumBd.Texto(t.UnidadCobro), t.Desde);
    }
}

/// <summary>#625: el último día que se cobra (inclusivo, como <c>vigencia_hasta</c> en la lista).</summary>
/// <param name="Retirar">#860: confirma que el concepto se retira y se queda sin precio después de <c>ultimo_dia</c>.</param>
public sealed record SolicitudFinTarifa(DateOnly UltimoDia, bool? Retirar);

/// <summary>#860: tipo de trámite de la lista por concepto.</summary>
public sealed record ConsultaConceptosTarifa([property: FromQuery(Name = "tipo_tramite")] string? TipoTramite)
{
    internal TipoTramite? Validar()
    {
        var e = new Errores();
        var tipo = Query.Enum<TipoTramite>(e, "tipo_tramite", TipoTramite);
        e.Terminar();
        return tipo;
    }
}

/// <summary>#860: un concepto de tarifa por renglón.</summary>
/// <param name="Vigente">La versión que rige hoy; <c>null</c> si hoy no tiene precio.</param>
/// <param name="Programada">La siguiente versión que todavía no empieza.</param>
/// <param name="UltimoDia">Si la última versión tiene fin: el último día que se cobra. Después, el concepto no tiene precio.</param>
/// <param name="Versiones">Cuántas versiones tiene, contando la vigente y la programada.</param>
public sealed record ConceptoTarifaFila(string TipoTramite, string Concepto, TarifaFila? Vigente, TarifaFila? Programada, DateOnly? UltimoDia, int Versiones)
{
    public static ConceptoTarifaFila De(ConceptoTarifa c, DateOnly hoy)
    {
        ArgumentNullException.ThrowIfNull(c);
        return new(
            EnumBd.Texto(c.TipoTramite), c.Concepto, c.Vigente is { } v ? TarifaFila.De(v, hoy) : null, c.Programada is { } p ? TarifaFila.De(p, hoy) : null,
            c.Ultima.Hasta?.AddDays(-1), c.Versiones);
    }
}

/// <summary>#860: corrige una versión que todavía no entra en vigor, sin publicar otra.</summary>
/// <param name="Monto">Importe exacto como texto decimal (nunca flotante).</param>
/// <param name="VigenteDesde">Desde hoy en adelante, entre el inicio de la versión anterior y el de la siguiente.</param>
public sealed record SolicitudEdicionTarifa(string Monto, DateOnly VigenteDesde)
{
    internal Dinero Validar()
    {
        try
        {
            return Dinero.Parse(Monto ?? "");
        }
        catch (ErrorValor v)
        {
            throw Validacion.En("monto", v);
        }
    }
}

/// <summary>
/// Versión nueva de una tarifa. Si ya hay una vigente del mismo concepto, se cierra el día anterior a
/// <c>vigente_desde</c>; nunca se edita su monto.
/// </summary>
/// <param name="VigenteDesde">Desde hoy en adelante.</param>
public sealed record SolicitudTarifa(string TipoTramite, string Concepto, string Monto, string? UnidadCobro, DateOnly VigenteDesde)
{
    public NuevaTarifa Validar(DateOnly hoy)
    {
        var e = new Errores();
        TipoTramite? tipo = EnumBd.TryParse<TipoTramite>((TipoTramite ?? "").Trim(), out var t) ? t : null;
        if (tipo is null)
        {
            e.Agregar("tipo_tramite", "valor desconocido de TipoTramite");
        }
        Dinero? monto = null;
        try
        {
            monto = Dinero.Parse(Monto ?? "");
        }
        catch (ErrorValor v)
        {
            e.Agregar("monto", v.Message);
        }
        var unidadOk = true;
        var unidad = Core.Administracion.UnidadCobro.Pesos;
        if (Query.NoVacio(UnidadCobro) is { } u)
        {
            unidadOk = EnumBd.TryParse(u, out unidad);
            if (!unidadOk)
            {
                e.Agregar("unidad_cobro", "valor desconocido de UnidadCobro");
            }
        }
        NuevaTarifa? nueva = null;
        if (tipo is { } tt && monto is { } m && unidadOk)
        {
            nueva = e.RevisarRef(() => NuevaTarifa.Nueva(tt, Concepto ?? "", m, unidad, VigenteDesde, hoy));
        }
        e.Terminar();
        return nueva!;
    }
}

public sealed record CatalogoResumen(string Clave, string Nombre, long Registros);

/// <summary>Contenido de un catálogo como tabla genérica (celdas en texto, <c>null</c> = vacío).</summary>
public sealed record TablaCatalogoDto(string Clave, string Nombre, IReadOnlyList<string> Columnas, IReadOnlyList<IReadOnlyList<string?>> Elementos, long Total)
{
    public static TablaCatalogoDto De(Catalogo c, TablaCatalogo t)
    {
        ArgumentNullException.ThrowIfNull(t);
        return new(EnumBd.Texto(c), c.Nombre(), t.Columnas, t.Filas, t.Total);
    }
}

// ---------------------------------------------------------------------
// Panel
// ---------------------------------------------------------------------

public sealed record ConteoRolEstadoDto(string Rol, string Estado, long Total);

public sealed record ConteoDiaDto(DateOnly Fecha, long Total);

/// <param name="Altas30Dias">Una entrada por día (con ceros), del más antiguo a hoy.</param>
public sealed record PanelUsuarios(
    IReadOnlyList<ConteoRolEstadoDto> PorRolEstado,
    [property: JsonPropertyName("altas_30_dias")] IReadOnlyList<ConteoDiaDto> Altas30Dias);

/// <param name="P95Ms">Percentil 95 de la duración; <c>null</c> si no hubo solicitudes.</param>
public sealed record PanelSolicitudes(
    long Total,
    [property: JsonPropertyName("errores_5xx")] long Errores5xx,
    [property: JsonPropertyName("p95_ms")] int? P95Ms);

public sealed record ConteoEntidadDto(string Entidad, long Total);

/// <summary>Bloques del panel; cada uno es <c>null</c> si el rol no tiene el permiso que lo muestra.</summary>
/// <param name="Usuarios">Con <c>usuario:administrar:todos</c>.</param>
/// <param name="Solicitudes24h">Últimas 24 h. Con <c>bitacora:leer:todos</c>.</param>
/// <param name="Bitacora7Dias">Eventos de los últimos 7 días por entidad. Con <c>bitacora:leer:todos</c>.</param>
public sealed record ResumenPanel(
    PanelUsuarios? Usuarios,
    [property: JsonPropertyName("solicitudes_24h")] PanelSolicitudes? Solicitudes24h,
    [property: JsonPropertyName("bitacora_7_dias")] IReadOnlyList<ConteoEntidadDto>? Bitacora7Dias);

// ---------------------------------------------------------------------
// Listas y cuerpos
// ---------------------------------------------------------------------

/// <summary>Una lista <c>{ elementos, total }</c>.</summary>
/// <param name="Total">Total que cumple el filtro (no solo esta página).</param>
public sealed record Lista<T>(IReadOnlyList<T> Elementos, long Total);

public static class Listas
{
    /// <summary>Lista completa: el total es su largo.</summary>
    public static Lista<T> Todos<T>(IReadOnlyList<T> v)
    {
        ArgumentNullException.ThrowIfNull(v);
        return new(v, v.Count);
    }
}

/// <summary>Resultado de verificar la cadena de hashes de la bitácora.</summary>
/// <param name="Integra"><c>true</c> si todas las filas cuadran.</param>
/// <param name="PrimerRoto">Id de la primera fila alterada.</param>
public sealed record Verificacion(bool Integra, long Total, long Rotos, long? PrimerRoto);

/// <summary>Rol nuevo (RF-ADM-01). Parte de un rol del personal y lleva sus propios permisos.</summary>
/// <param name="Clave">Tres letras que no sean de un rol de sistema.</param>
/// <param name="Base">GES, DIR o ADM.</param>
public sealed record CuerpoNuevoRol(string Clave, string Base, string Nombre, string? Descripcion, IReadOnlyList<string> Permisos);

/// <summary>Permisos completos del rol: lo que no venga se quita.</summary>
public sealed record CuerpoPermisosRol(IReadOnlyList<string> Permisos);

/// <summary>Día inhábil nuevo (solo a partir de mañana).</summary>
public sealed record CuerpoDiaInhabil(DateOnly Fecha, string Motivo);

/// <summary>Periodo inhábil (vacaciones del personal, Semana Santa): cada día de lunes a viernes del rango que aún no sea inhábil. Hasta 31 días, a partir de mañana (#929).</summary>
public sealed record CuerpoPeriodoInhabil(DateOnly Desde, DateOnly Hasta, string Motivo);

/// <summary>Los días que quedaron como inhábiles al registrar un periodo (los que ya lo eran no aparecen).</summary>
public sealed record PeriodoInhabilRegistrado(DateOnly Desde, DateOnly Hasta, string Motivo, IReadOnlyList<DateOnly> Dias);

/// <summary>Tipo de documento. La clave (<c>INE</c>, <c>ESCRITURA</c>…) va en la ruta al editar y no cambia.</summary>
/// <param name="Clave">Solo al crear.</param>
/// <param name="AplicaA"><c>ambas</c>, <c>fisica</c> o <c>moral</c>.</param>
/// <param name="Validador"><c>ine</c>, <c>predial</c> o nada (revisión manual).</param>
/// <param name="VigenciaDias">Antigüedad máxima aceptada, en días.</param>
public sealed record CuerpoTipoDocumento(string? Clave, string Nombre, string AplicaA, bool RequiereAmbosLados, string? Validador, int? VigenciaDias);

/// <summary>Requisito de un trámite: alta o cambio.</summary>
/// <param name="Documento">Clave del tipo de documento.</param>
/// <param name="TipoPersona"><c>fisica</c>, <c>moral</c> o nada (ambas).</param>
public sealed record CuerpoRequisito(string TipoTramite, string Documento, string? TipoPersona, bool Obligatorio, string? Condicion);
