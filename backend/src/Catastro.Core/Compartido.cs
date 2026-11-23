using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Catastro.Core.Valores;

namespace Catastro.Core;

// ---------------------------------------------------------------------
// Identificadores internos (PK bigint). Un tipo por entidad para no pasar
// un PredioId donde va un TramiteId. En JSON viajan como número.
// ---------------------------------------------------------------------

public interface IIdentificador<TSelf> where TSelf : IIdentificador<TSelf>
{
    static abstract TSelf Crear(long valor);

    long Valor { get; }
}

public sealed class ConvertidorId<T> : JsonConverter<T> where T : IIdentificador<T>
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        T.Crear(reader.GetInt64());

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Valor);
}

[JsonConverter(typeof(ConvertidorId<UsuarioId>))]
public readonly record struct UsuarioId(long Valor) : IIdentificador<UsuarioId>
{
    public static UsuarioId Crear(long valor) => new(valor);

    public override string ToString() => Valor.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

[JsonConverter(typeof(ConvertidorId<PersonaId>))]
public readonly record struct PersonaId(long Valor) : IIdentificador<PersonaId>
{
    public static PersonaId Crear(long valor) => new(valor);
}

[JsonConverter(typeof(ConvertidorId<PredioId>))]
public readonly record struct PredioId(long Valor) : IIdentificador<PredioId>
{
    public static PredioId Crear(long valor) => new(valor);
}

[JsonConverter(typeof(ConvertidorId<TramiteId>))]
public readonly record struct TramiteId(long Valor) : IIdentificador<TramiteId>
{
    public static TramiteId Crear(long valor) => new(valor);
}

[JsonConverter(typeof(ConvertidorId<DocumentoId>))]
public readonly record struct DocumentoId(long Valor) : IIdentificador<DocumentoId>
{
    public static DocumentoId Crear(long valor) => new(valor);
}

[JsonConverter(typeof(ConvertidorId<OrdenPagoId>))]
public readonly record struct OrdenPagoId(long Valor) : IIdentificador<OrdenPagoId>
{
    public static OrdenPagoId Crear(long valor) => new(valor);
}

[JsonConverter(typeof(ConvertidorId<PagoId>))]
public readonly record struct PagoId(long Valor) : IIdentificador<PagoId>
{
    public static PagoId Crear(long valor) => new(valor);
}

[JsonConverter(typeof(ConvertidorId<NotariaId>))]
public readonly record struct NotariaId(long Valor) : IIdentificador<NotariaId>
{
    public static NotariaId Crear(long valor) => new(valor);
}

[JsonConverter(typeof(ConvertidorId<TrabajoId>))]
public readonly record struct TrabajoId(long Valor) : IIdentificador<TrabajoId>
{
    public static TrabajoId Crear(long valor) => new(valor);
}

[JsonConverter(typeof(ConvertidorId<WebhookId>))]
public readonly record struct WebhookId(long Valor) : IIdentificador<WebhookId>
{
    public static WebhookId Crear(long valor) => new(valor);
}

// ---------------------------------------------------------------------
// Enums espejo de un ENUM de PostgreSQL: [Etiqueta("...")] en cada miembro.
// El adaptador de BD convierte con EnumBd y nada más (equivale a enum_bd! de Rust).
// ---------------------------------------------------------------------

/// <summary>Etiqueta exacta del valor en la BD (<c>seguridad.rol.clave</c>, enums de PostgreSQL…).</summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class EtiquetaAttribute(string texto) : Attribute
{
    public string Texto { get; } = texto;
}

public static class EnumBd
{
    private static class Cache<T> where T : struct, Enum
    {
        public static readonly Dictionary<T, string> ATexto = Enum.GetValues<T>().ToDictionary(
            v => v,
            v => typeof(T).GetField(v.ToString())!.GetCustomAttribute<EtiquetaAttribute>()?.Texto
                ?? JsonNamingPolicy.SnakeCaseLower.ConvertName(v.ToString()));

        public static readonly Dictionary<string, T> DeTexto = ATexto.ToDictionary(p => p.Value, p => p.Key);
    }

    public static IReadOnlyCollection<T> Todos<T>() where T : struct, Enum => Cache<T>.ATexto.Keys;

    /// <summary>Etiqueta de la BD: <c>[Etiqueta]</c> si la tiene; si no, el nombre en snake_case.</summary>
    public static string Texto<T>(T valor) where T : struct, Enum => Cache<T>.ATexto[valor];

    public static T Parse<T>(string texto) where T : struct, Enum =>
        Cache<T>.DeTexto.TryGetValue(texto, out var v) ? v : throw new ErrorValor($"valor desconocido de {typeof(T).Name}");

    public static bool TryParse<T>(string texto, out T valor) where T : struct, Enum =>
        Cache<T>.DeTexto.TryGetValue(texto, out valor);
}

/// <summary>Los 8 roles de la ERS §4 (<c>seguridad.rol.clave</c>).</summary>
public enum Rol
{
    [Etiqueta("CIU")] Ciudadano,
    [Etiqueta("NOT")] Notaria,
    [Etiqueta("VEN")] Ventanilla,
    [Etiqueta("EDI")] Editor,
    [Etiqueta("DIR")] Director,
    [Etiqueta("CAJ")] Cajero,
    [Etiqueta("ANA")] Analista,
    [Etiqueta("ADM")] Administrador,
}

public static class RolExtensiones
{
    /// <summary>Personal del Ayuntamiento: TOTP obligatorio (RF-CTA-08).</summary>
    public static bool EsPersonal(this Rol rol) => rol is not (Rol.Ciudadano or Rol.Notaria);

    public static string Clave(this Rol rol) => EnumBd.Texto(rol);

    /// <summary>Nombre para personas (correos, pantallas).</summary>
    public static string Nombre(this Rol rol) => rol switch
    {
        Rol.Ciudadano => "Ciudadano",
        Rol.Notaria => "Notaría",
        Rol.Ventanilla => "Ventanilla",
        Rol.Editor => "Editor cartográfico",
        Rol.Director => "Director",
        Rol.Cajero => "Caja",
        Rol.Analista => "Analista",
        _ => "Administrador",
    };
}

/// <summary>Permiso <c>recurso:accion:alcance</c> (ERS §4.3), p. ej. <c>predio:leer:propios</c>.</summary>
public sealed record Permiso(string Recurso, string Accion, string Alcance)
{
    public static Permiso Parse(string texto)
    {
        ArgumentNullException.ThrowIfNull(texto);
        var p = texto.Split(':');
        return p.Length == 3 && p.All(x => x.Length > 0)
            ? new Permiso(p[0], p[1], p[2])
            : throw new ErrorValor("el permiso debe tener la forma recurso:accion:alcance");
    }

    public override string ToString() => $"{Recurso}:{Accion}:{Alcance}";
}

/// <summary>Quién actúa. Lo arma la sesión; el dominio nunca lo deduce.</summary>
public sealed record Actor(UsuarioId UsuarioId, PersonaId PersonaId, Rol Rol);

/// <summary>Contexto de un trámite: viaja a la transacción (<c>set_config</c> de RLS y bitácora).</summary>
/// <param name="Actor"><c>null</c> = el sistema (worker, webhook) o una petición anónima.</param>
/// <param name="RequestId">Identificador de la solicitud (UUID v7); une bitácora y registro.</param>
public sealed record Contexto(Actor? Actor, Guid RequestId)
{
    /// <summary>Contexto del sistema (worker): sin usuario; la bitácora lo registra con usuario NULL.</summary>
    public static Contexto Sistema() => new(null, Guid.CreateVersion7());

    public Actor ExigirActor() => Actor ?? throw new Prohibido("se requiere sesión");

    /// <summary>Exige uno de los roles dados.</summary>
    public Actor ExigirRol(params Rol[] roles)
    {
        var actor = ExigirActor();
        return roles.Contains(actor.Rol) ? actor : throw new Prohibido("rol no autorizado");
    }
}

/// <summary>Página de un listado (1-based). Se acota al construir: nadie pide 10,000 renglones.</summary>
public readonly record struct Pagina
{
    public const int Maximo = 100;

    private readonly int _pagina;
    private readonly int _porPagina;

    private Pagina(int pagina, int porPagina) => (_pagina, _porPagina) = (pagina, porPagina);

    public static Pagina Nueva(int? pagina, int? porPagina) =>
        new(Math.Max(pagina ?? 1, 1), Math.Clamp(porPagina ?? 20, 1, Maximo));

    public long Limite => _porPagina;

    public long Desplazamiento => (long)(_pagina - 1) * _porPagina;
}

/// <summary>
/// Paginación que pide el cliente (página 1-based; <c>por_pagina</c> entre 1 y 100, 20 si no viene).
/// A diferencia de <see cref="Pagina"/>, NO acota en silencio: un valor fuera de rango es 422 con su campo.
/// La usan los listados de trámites y de administración (crates/core/src/administracion.rs).
/// </summary>
public readonly record struct Paginacion
{
    public const int PorPagina = 20;
    public const int PorPaginaMax = 100;

    public int Numero { get; }
    public int Tamano { get; }

    private Paginacion(int numero, int tamano) => (Numero, Tamano) = (numero, tamano);

    public static Paginacion Defecto { get; } = new(1, PorPagina);

    public static Paginacion Nueva(int? pagina, int? porPagina)
    {
        var (p, n) = (pagina ?? 1, porPagina ?? PorPagina);
        if (p < 1)
        {
            throw new Validacion("pagina", "La página empieza en 1");
        }
        return n is < 1 or > PorPaginaMax
            ? throw new Validacion("por_pagina", "Entre 1 y 100 elementos por página")
            : new Paginacion(p, n);
    }

    public long Limite => Tamano;

    public long Desplazamiento => (long)(Numero - 1) * Tamano;
}

/// <summary>Una página de resultados y el total que cumple el filtro. En JSON: <c>{ "elementos": [...], "total": n }</c>.</summary>
public sealed record Pagina<T>(IReadOnlyList<T> Elementos, long Total)
{
    public Pagina<TU> Mapear<TU>(Func<T, TU> f) => new([.. Elementos.Select(f)], Total);
}
