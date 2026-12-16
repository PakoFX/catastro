using System.Text.RegularExpressions;
using Catastro.Core.Estadisticas;
using Catastro.Core.Valores;

namespace Catastro.Core.Predios;

// Predios: estados (ERS §8.4), exentos (RF-PAG-08), vinculación (RF-VIN) y mapa (RF-MAP).
// Portado de crates/core/src/predios.rs.

/// <summary>Estado del predio (<c>catalogo.estado_predio</c>).</summary>
public enum EstadoPredio
{
    EnTramite,
    Activo,
    EnControversia,
    Baja,
}

public enum EventoPredio
{
    /// <summary>Director autoriza el alta y se asigna clave.</summary>
    Autorizar,

    /// <summary>Oposición a un cambio de propietario.</summary>
    Oponerse,
    Resolver,

    /// <summary>Fusión, subdivisión o baja sin adeudo.</summary>
    DarDeBaja,
}

/// <summary>Tipo de registro (<c>catalogo.tipo_registro</c>).</summary>
public enum TipoRegistro
{
    Privado,
    DominioPublicoMunicipal,
    Ejido,
    Institucion,
}

/// <summary>Vínculo con el predio (<c>catalogo.tipo_vinculo</c>).</summary>
public enum TipoVinculo
{
    Propietario,
    Copropietario,
    Poseedor,
}

/// <summary>Tipo de predio (<c>catalogo.tipo_predio</c>).</summary>
public enum TipoPredio
{
    Urbano,
    Suburbano,
    Rural,
}

/// <param name="Porcion">Porción en porcentaje (0–100).</param>
public sealed record Copropietario(PersonaId PersonaId, string Nombre, decimal Porcion);

/// <summary>Identificador del propietario para vincular: nunca solo el nombre (RF-VIN-01).</summary>
public abstract record IdPropietario
{
    public sealed record PorCurp(Curp Curp) : IdPropietario;

    public sealed record PorRfc(Rfc Rfc) : IdPropietario;
}

public static class ReglasPredio
{
    /// <summary>RF-VIN-02: tras 5 intentos fallidos en una hora se bloquea la vinculación (el folio es un secreto corto).</summary>
    public const long MaxIntentosVincular = 5;

    public const long VentanaVincularMin = 60;

    /// <summary>Máquina de estados del predio. Todo lo que no es oposición lo decide el Director (§14.1).</summary>
    public static EstadoPredio Aplicar(EstadoPredio estado, EventoPredio evento, Actor? actor)
    {
        if (evento != EventoPredio.Oponerse && actor?.Rol != Rol.Director)
        {
            throw new Prohibido("este movimiento del predio no te corresponde");
        }
        return (estado, evento) switch
        {
            (EstadoPredio.EnTramite, EventoPredio.Autorizar) => EstadoPredio.Activo,
            (EstadoPredio.Activo, EventoPredio.Oponerse) => EstadoPredio.EnControversia,
            (EstadoPredio.EnControversia, EventoPredio.Resolver) => EstadoPredio.Activo,
            (EstadoPredio.Activo, EventoPredio.DarDeBaja) => EstadoPredio.Baja,
            _ => throw new TransicionInvalida("predio", EnumBd.Texto(estado), evento switch
            {
                EventoPredio.Autorizar => "autorizar",
                EventoPredio.Oponerse => "oponerse",
                EventoPredio.Resolver => "resolver",
                _ => "dar de baja",
            }),
        };
    }

    /// <summary>Exentos no generan orden de pago: van directo a autorización (RF-PAG-08).</summary>
    public static bool EsExento(this TipoRegistro t) => t != TipoRegistro.Privado;

    /// <summary>RF-VIN-04: titular = mayor porción (empate: el primero) + «y copropietario(s)».</summary>
    public static string? TitularDe(IReadOnlyList<Copropietario> copropietarios)
    {
        ArgumentNullException.ThrowIfNull(copropietarios);
        if (copropietarios.Count == 0)
        {
            return null;
        }
        var titular = copropietarios[0];
        foreach (var c in copropietarios)
        {
            if (c.Porcion > titular.Porcion)
            {
                titular = c;
            }
        }
        return TitularCon(titular.Nombre, copropietarios.Count - 1);
    }

    /// <summary>RF-VIN-04 cuando solo se conoce cuántos copropietarios más hay (<c>v_predio_ficha</c>).</summary>
    public static string TitularCon(string nombre, long otros) => otros switch
    {
        <= 0 => nombre,
        1 => $"{nombre} y copropietario",
        _ => $"{nombre} y copropietarios",
    };

    public static void PuedeIntentarVincular(long fallidosEnVentana)
    {
        if (fallidosEnVentana >= MaxIntentosVincular)
        {
            throw new DemasiadosIntentos("Demasiados intentos de vinculación; espera una hora e inténtalo de nuevo");
        }
    }
}

/// <summary>Predio que coincide con propietario + folio (aún invisible para quien vincula).</summary>
/// <param name="Medio"><c>curp</c> o <c>rfc</c>: con qué dato se probó.</param>
public sealed record Candidato(PredioId PredioId, PersonaId PropietarioId, string Medio);

/// <summary>RF-VIN-05: predio que se sugiere por la CURP o el RFC de la cuenta. Datos mínimos, sin acceso.</summary>
/// <param name="TerminaEn">Últimos 4 dígitos de la clave catastral (<c>null</c> si aún no tiene).</param>
public sealed record PredioSugerido(string? Colonia, string TipoPredio, string? TerminaEn);

/// <summary>Fila de «mis predios» (<c>cartografia.v_mis_predios</c>).</summary>
/// <param name="Propio">Quien consulta es dueño vigente; si no, lo ve por seguimiento, instrumento o vínculo (EVE-1).</param>
/// <param name="MovimientoFolio">Folio del alta, fusión, subdivisión, baja o cambio de propietario en curso que pidió quien consulta (#641, #1072).</param>
/// <param name="MovimientoTipo">Tipo de ese movimiento. Sin folio, es un cambio de propietario que pidió otra persona (#1135).</param>
/// <param name="Impedimento">Por qué no se inicia ningún trámite del predio (#1135): ver <see cref="ImpedimentosPredio"/>.</param>
public sealed record PredioMio(
    Guid Uuid,
    ClaveCatastral? Clave,
    string? Colonia,
    string? CalleFrente,
    string? NumeroPostal,
    decimal? SuperficieM2,
    EstadoPredio Estado,
    bool AlCorriente,
    string? CedulaFolio,
    DateOnly? CedulaVence,
    bool Propio,
    string? MovimientoFolio,
    string? MovimientoTipo,
    string? Impedimento);

/// <summary>#1135: un predio que aún no está a nombre de nadie no admite trámites. Aquí se dice por qué y qué hacer.</summary>
public static class ImpedimentosPredio
{
    /// <summary>Su alta no se ha autorizado.</summary>
    public const string Alta = "alta";

    /// <summary>Ya está en el padrón, pero sin dueño vigente.</summary>
    public const string SinDueno = "sin_dueno";

    public static string Motivo(string impedimento) => impedimento switch
    {
        Alta => "Este predio aún no está a tu nombre: podrás hacer trámites cuando se autorice su alta",
        SinDueno => "Este predio no tiene dueño en el padrón: acude a Catastro para regularizarlo y poder hacer trámites",
        _ => throw new ArgumentOutOfRangeException(nameof(impedimento), impedimento, "Impedimento desconocido"),
    };
}

/// <summary>Tesela vectorial y la versión del mapa con la que se armó (llave de la caché de teselas).</summary>
public sealed record TeselaMvt(long Version, byte[] Mvt);

/// <summary>Ficha del panel lateral (<c>cartografia.v_predio_ficha</c>).</summary>
public sealed record FichaPredio
{
    public required Guid Uuid { get; init; }
    public required ClaveCatastral? Clave { get; init; }
    public required EstadoPredio Estado { get; init; }
    public required TipoPredio TipoPredio { get; init; }
    public required UsoPredio Uso { get; init; }
    public required TipoRegistro TipoRegistro { get; init; }
    public required decimal? SuperficieM2 { get; init; }
    public required decimal? SuperficieCalcM2 { get; init; }
    public required string? Zona { get; init; }
    public required string? Region { get; init; }
    /// <summary>Nombre de la región catastral (la AGEB de INEGI), si lo tiene.</summary>
    public string? NombreRegion { get; init; }
    public required string? Manzana { get; init; }
    public required string? Colonia { get; init; }
    public required string? CodigoPostal { get; init; }
    public required string? CalleFrente { get; init; }
    public required string? NumeroPostal { get; init; }
    public required Dinero? ValorSueloM2 { get; init; }
    public required bool ValorAutorizado { get; init; }
    /// <summary>Ya con «y copropietario(s)».</summary>
    public required string? Titular { get; init; }
    public required Dinero SaldoPredial { get; init; }
    public required bool AlCorriente { get; init; }
    /// <summary>Folio de la cédula catastral vigente, si la hay.</summary>
    public string? CedulaFolio { get; init; }
    public DateOnly? CedulaVence { get; init; }
}

/// <summary>Resultado de la búsqueda del personal (RF-MAP-04).</summary>
public sealed record PredioEncontrado(
    Guid Uuid,
    ClaveCatastral? Clave,
    string? Colonia,
    string? CalleFrente,
    string? NumeroPostal,
    UsoPredio Uso,
    EstadoPredio Estado,
    string? Titular);

/// <summary>Geometría en GeoJSON (WGS84) con su caja <c>[oeste, sur, este, norte]</c>.</summary>
public sealed record GeometriaPredio(Guid Uuid, ClaveCatastral? Clave, UsoPredio Uso, string GeoJson, IReadOnlyList<double> Bbox, Volumen3D Volumen);

/// <summary>Volumen ilustrativo para la vista 3D (RF-MAP-07, ADR-0009); lo calcula <c>cartografia.volumen_3d</c>. No es un dato catastral.</summary>
/// <param name="Categoria">baldio, casa, edificio, comercio, industria, publico u obra.</param>
/// <param name="Niveles">0 = plano (baldío).</param>
/// <param name="Variante">0 a 3: color o textura dentro de su categoría.</param>
public sealed record Volumen3D(string Categoria, short Niveles, short Variante);

public sealed record Colonia(long Id, string Nombre, string CodigoPostal, IReadOnlyList<double> Bbox);

/// <summary>Búsqueda del personal: <see cref="Texto"/> por clave (prefijo), titular, calle o colonia.</summary>
public sealed partial record FiltroPredios
{
    public const uint MaxPorPagina = 100;
    public const int MaxTexto = 100;

    public string? Texto { get; }
    public long? ColoniaId { get; }
    public uint Pagina { get; }
    public uint PorPagina { get; }
    public TipoZona? Zona { get; }
    public UsoPredio? Uso { get; }
    public TipoRegistro? TipoRegistro { get; }

    private FiltroPredios(string? texto, long? coloniaId, uint pagina, uint porPagina,
        TipoZona? zona, UsoPredio? uso, TipoRegistro? tipoRegistro) =>
        (Texto, ColoniaId, Pagina, PorPagina, Zona, Uso, TipoRegistro) = (texto, coloniaId, pagina, porPagina, zona, uso, tipoRegistro);

    public static FiltroPredios Nuevo(string? texto, long? coloniaId, uint pagina, uint porPagina,
        TipoZona? zona = null, UsoPredio? uso = null, TipoRegistro? tipoRegistro = null)
    {
        if (pagina == 0)
        {
            throw new Validacion("pagina", "La página empieza en 1");
        }
        if (porPagina is < 1 or > MaxPorPagina)
        {
            throw new Validacion("por_pagina", "Entre 1 y 100 resultados por página");
        }
        var t = texto?.Trim();
        if (t is { Length: > MaxTexto })
        {
            throw new Validacion("q", $"Escribe a lo más {MaxTexto} caracteres");
        }
        if (t is not null && t.Any(char.IsControl))
        {
            throw new Validacion("q", "La búsqueda tiene caracteres no válidos");
        }
        return new FiltroPredios(string.IsNullOrEmpty(t) ? null : t, coloniaId, pagina, porPagina, zona, uso, tipoRegistro);
    }

    public long Desplazamiento => (long)(Pagina - 1) * PorPagina;

    /// <summary>
    /// Lo que se compara con calles, colonias y titulares: sin «Col.», «Colonia» ni «Fracc.» al principio, porque así se
    /// escribe la colonia pero no así se guarda. Si no queda nada, el texto tal cual.
    /// </summary>
    public string? TextoBuscado =>
        Texto is { } t && Prefijo().Replace(t, "", 1).Trim() is { Length: > 0 } sin ? sin : Texto;

    [GeneratedRegex(@"^(?:col(?:onia)?\.?|fracc?(?:ionamiento)?\.?)\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Prefijo();

    [GeneratedRegex(@"\s*(?:,|#|\b(?:no|n[uú]m(?:ero)?)\.?)\s*(?=\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AntesDelNumero();

    /// <summary>
    /// #717: la clave a buscar como prefijo, sin separadores. La ficha la muestra con espacios
    /// (<c>01 040 0001 65 …</c>) y hay quien la escribe con guiones; solo vale si el texto no trae más que dígitos,
    /// espacios y guiones.
    /// </summary>
    public string? PrefijoClave =>
        Texto is { } t && t.Any(char.IsAsciiDigit) && t.All(c => char.IsAsciiDigit(c) || c is ' ' or '-')
            ? string.Concat(t.Where(char.IsAsciiDigit))
            : null;

    /// <summary>
    /// #717: «Magnolia 114» es la calle «Magnolia» con el número 114. Solo si el texto termina en un número (con letra
    /// opcional, como 114B) y antes trae alguna letra.
    /// </summary>
    public (string Calle, string Numero)? CalleYNumero
    {
        get
        {
            // «Hidalgo #152», «Hidalgo, 152» y «Hidalgo No. 152» son «Hidalgo 152».
            var t = Texto is null ? null : AntesDelNumero().Replace(Texto, " ").Trim();
            var i = t?.LastIndexOf(' ') ?? -1;
            if (t is null || i < 1)
            {
                return null;
            }
            var (calle, numero) = (t[..i].Trim(), t[(i + 1)..]);
            var digitos = numero.TakeWhile(char.IsAsciiDigit).Count();
            return digitos > 0 && numero.Length - digitos <= 1 && (digitos == numero.Length || char.IsLetter(numero[^1])) && calle.Any(char.IsLetter)
                ? (calle, numero)
                : null;
        }
    }
}

/// <summary>Tesela XYZ (Web Mercator). Los predios se dibujan desde z15 (ERS §10.1).</summary>
public readonly record struct Tesela
{
    public const byte ZoomMaximo = 22;

    public byte Z { get; }
    public uint X { get; }
    public uint Y { get; }

    private Tesela(byte z, uint x, uint y) => (Z, X, Y) = (z, x, y);

    public static Tesela Nueva(byte z, uint x, uint y)
    {
        if (z > ZoomMaximo)
        {
            throw new Validacion("z", "Zoom fuera de rango (0-22)");
        }
        var n = 1UL << z;
        return x >= n || y >= n ? throw new Validacion("x", "La tesela no existe en ese zoom") : new Tesela(z, x, y);
    }
}

/// <summary>
/// Puerto de predios y mapa. Las lecturas confían en RLS: quien no puede ver un predio recibe <c>null</c> o vacío,
/// nunca un error que revele que existe.
/// </summary>
public interface IRepoPredios
{
    /// <summary>RF-VIN-03: predios propios o vinculados de quien está en sesión.</summary>
    Task<IReadOnlyList<PredioMio>> MisPredios(CancellationToken ct = default);

    Task<PredioMio?> MiPredio(PredioId predioId, CancellationToken ct = default);

    Task<FichaPredio?> FichaPredio(Guid uuid, CancellationToken ct = default);

    Task<Pagina<PredioEncontrado>> BuscarPredios(FiltroPredios filtro, CancellationToken ct = default);

    /// <summary><c>null</c> = todos los visibles (ciudadano y notaría tienen pocos, ERS §10.1).</summary>
    Task<IReadOnlyList<GeometriaPredio>> GeometriasPredios(Guid? uuid, CancellationToken ct = default);

    /// <summary>MVT de <c>cartografia.mvt_predios</c> (RLS aplica dentro), con la versión del mapa leída en el mismo snapshot.</summary>
    Task<TeselaMvt> TeselaPredios(Tesela t, string? fondo, CancellationToken ct = default);

    /// <summary>Versión del mapa: transacciones confirmadas en <c>cartografia.cambio_mapa</c>; sube con cada cambio de lo que dibuja la tesela.</summary>
    Task<long> VersionMapa(CancellationToken ct = default);

    Task<IReadOnlyList<Colonia>> ColoniasMapa(CancellationToken ct = default);

    /// <summary>RF-VIN-05: la CURP o el RFC con que se sugieren y los predios a ese nombre que la cuenta aún no ve.</summary>
    Task<(string? Identificador, IReadOnlyList<PredioSugerido> Predios)> PrediosSugeridos(CancellationToken ct = default);

    /// <summary>RF-VIN-01/02: predio cuyo propietario tiene esa CURP/RFC y cuyo último recibo predial tiene ese folio.</summary>
    Task<Candidato?> PredioParaVincular(IdPropietario propietario, string folioRecibo, CancellationToken ct = default);

    /// <summary>Idempotente: vincular dos veces no duplica.</summary>
    Task VincularPredio(PersonaId personaId, Candidato c, CancellationToken ct = default);

    /// <summary>La cuenta es de esa persona del padrón, con su identidad probada.</summary>
    Task<bool> EsMiPersona(PersonaId persona, CancellationToken ct = default);

    /// <summary>
    /// #638: pide permiso al dueño para vincular su predio. Regresa los correos a los que hay que avisar (vacío si ya
    /// estaba pedido o ningún dueño tiene cuenta) o el motivo por el que no se puede.
    /// </summary>
    Task<(string? Motivo, IReadOnlyList<(Correo Correo, string Clave)> Avisos)> PedirVinculo(IdPropietario propietario, string folioRecibo, CancellationToken ct = default);

    /// <summary>RF-CTA-13: nombres declarado y del padrón si la cuenta, aún sin probar, declaró ser ese propietario.</summary>
    Task<(string Declarado, string Padron)?> DeclaroSer(UsuarioId usuario, PersonaId propietario, CancellationToken ct = default);

    Task<bool> IdentidadProbada(UsuarioId usuario, CancellationToken ct = default);

    /// <summary>Une la cuenta a su persona del padrón. Regresa el motivo si no se puede.</summary>
    Task<string?> ProbarIdentidad(UsuarioId usuario, CancellationToken ct = default);

    Task<long> IntentosFallidosVinculacion(UsuarioId usuarioId, DateTimeOffset desde, CancellationToken ct = default);

    Task RegistrarIntentoVinculacion(UsuarioId usuarioId, bool exito, CancellationToken ct = default);
}

/// <summary>
/// RF-CTA-16: primero se valida la identidad y después se tramita. Una cuenta ciudadana (CIU o MOR) sin validar
/// entra, ve su estado y sube documentos en «Mi identidad», pero no ve ni inicia predios, recibos ni trámites.
/// </summary>
public static class IdentidadPrimero
{
    public const string Motivo = "primero valida tu identidad en «Mi identidad»";

    public static async Task ExigirIdentidad(this IRepoPredios tx, Actor actor, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(actor);
        if (!actor.Rol.EsPersonal() && !await tx.IdentidadProbada(actor.UsuarioId, ct))
        {
            throw new Prohibido(Motivo);
        }
    }
}
