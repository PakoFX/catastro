using System.Security.Cryptography;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Http.HttpResults;
using PropositoToken = Catastro.Core.Cuentas.PropositoToken;

namespace Catastro.Api.Dominio.Cuentas;

/// <param name="Clave"><c>INE</c>, <c>ACTA_CONSTITUTIVA</c>, <c>PODER</c> o <c>CONSTANCIA_RFC</c>.</param>
public sealed record DocumentoIdentidad(string Clave, string Nombre, DateTimeOffset? SubidoEn);

/// <param name="Estado"><c>sin_enviar</c>, <c>por_revisar</c>, <c>observada</c>, <c>validada</c> o <c>rechazada</c>.</param>
public sealed record MiIdentidad(bool Probada, string TipoPersona, string Estado, string? Motivo, IReadOnlyList<DocumentoIdentidad> Documentos, DatosCuenta Datos);

/// <summary>#919: los datos de la cuenta que se muestran en «Mi identidad».</summary>
/// <param name="Nombre">Nombre de la persona o razón social de la persona moral.</param>
/// <param name="Curp">La de la persona o, en la persona moral, la del representante; la declarada si aún no se prueba.</param>
/// <param name="Rfc">El RFC; la persona física puede no tenerlo.</param>
/// <param name="Representante">Solo en la persona moral: nombre del representante legal.</param>
public sealed record DatosCuenta(
    string Nombre,
    string? Curp,
    string? Rfc,
    string? Representante,
    string Correo,
    bool CorreoVerificado,
    string? CorreoPendiente,
    string Celular,
    bool CelularVerificado);

/// <param name="Decidio">#721: nombre del Gestor de la última decisión (validar, pedir corrección o rechazar); <c>null</c> si nadie ha decidido.</param>
/// <param name="DecididaEn">Cuándo decidió.</param>
public sealed record IdentidadResumen(
    long UsuarioId,
    string TipoPersona,
    string Nombre,
    string? Identificador,
    string Correo,
    string Estado,
    DateTimeOffset? EnviadaEn,
    string? Decidio,
    DateTimeOffset? DecididaEn);

/// <param name="Representante">Quien representa a la persona moral.</param>
/// <param name="EnPadron">Nombre de la persona del padrón con esa CURP o RFC; <c>null</c> si no está.</param>
/// <param name="Revision">Qué versión se está viendo: cambia con cada documento, envío y decisión; va en la decisión.</param>
/// <param name="CuentaPrevia">Esa persona ya tiene una cuenta: esta no se puede validar.</param>
/// <param name="Renapo">
/// RF-CTA-05: qué dijo RENAPO de la CURP (la de la persona o la del representante): <c>coincide</c>,
/// <c>nombre_distinto</c>, <c>no_encontrada</c>, <c>dada_de_baja</c> o <c>sin_respuesta</c>; <c>null</c> si aún no se consulta.
/// Con <c>no_encontrada</c> o <c>dada_de_baja</c> no se puede validar.
/// </param>
public sealed record IdentidadDetalle(
    IdentidadResumen Resumen,
    string? Representante,
    string? EnPadron,
    string? Renapo,
    bool CuentaPrevia,
    string? Motivo,
    long Revision,
    IReadOnlyList<DocumentoIdentidad> Documentos);

/// <param name="Decision"><c>valida</c>, <c>observa</c> o <c>rechaza</c>.</param>
/// <param name="Motivo">Obligatorio al observar o rechazar, y al validar sin documentos (qué se revisó en persona).</param>
/// <param name="Revision">La que se vio; si los documentos cambiaron, se rechaza con 409.</param>
public sealed record DecisionIdentidad(string Decision, string? Motivo, long Revision);

/// <summary>RF-CTA-13, RF-MOR-01/02: documentos de identidad de la cuenta y su validación por un Gestor.</summary>
public sealed class IdentidadModulo : IModulo
{
    private const string Validar = "identidad:validar:todos";

    public static void Registrar(IServiceCollection servicios) => servicios.AddSingleton<ServicioIdentidad>();

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("").WithTags("cuentas");
        g.MapGet("/cuentas/identidad", Mia).WithName("mi_identidad")
            .WithSummary("Datos de la cuenta actual y, para ciudadanos y personas morales, estado y documentos de identidad.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapPost("/cuentas/identidad/documentos", Subir).WithName("subir_documento_identidad")
            .WithSummary("Sube un documento de identidad (multipart: tipo y archivo). Con todos, pasa a revisión.")
            .Accepts<IFormFile>("multipart/form-data").DisableAntiforgery()
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/cuentas/registro/ine", SubirEnRegistro).WithName("subir_ine_registro")
            .WithSummary("#966: la INE de la cuenta recién creada (multipart: token y archivo), sin sesión. El token lo devuelve el registro, sirve una vez y dura 60 minutos. PDF, JPG o PNG, como en «Mi identidad». La persona física pasa a revisión; la moral sigue con sus otros documentos en «Mi identidad».")
            .Accepts<IFormFile>("multipart/form-data").DisableAntiforgery()
            .Produces(204).ProducesProblem(409).ProducesProblem(422).ProducesProblem(429).RequireRateLimiting(LimitePorIp.Registro);
        g.MapGet("/identidades", Listar).WithName("identidades")
            .WithSummary("Cuentas por validar; `buscar` encuentra por correo, CURP o RFC exactos. #1089: `estado` (`por_revisar`, `observada`, `rechazada` o `todas`; por omisión `por_revisar`, y `todas` si hay `buscar`) y `tipo` (`fisica` o `moral`). Permiso `identidad:validar:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapGet("/identidades/{id:long}", Detalle).WithName("identidad")
            .WithSummary("Datos declarados, coincidencia en el padrón y documentos de una cuenta por validar.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapGet("/identidades/{id:long}/documentos/{clave}", Archivo).WithName("archivo_identidad")
            .WithSummary("El archivo de un documento de identidad.")
            .Produces(200, contentType: "application/octet-stream").ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapPost("/identidades/{id:long}/decision", Decidir).WithName("decidir_identidad")
            .WithSummary("El Gestor valida, observa o rechaza la identidad de una cuenta. #763: una rechazada se reabre (observa) o se valida en ventanilla, siempre con motivo; rechazarla otra vez es 409.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
    }

    private static Actor Solicitante(Sesion s) =>
        s.Actor.Rol.EsPersonal() ? throw new Prohibido("solo para ciudadanos y personas morales") : s.Actor;

    private static async Task<Ok<MiIdentidad>> Mia(Sesion s, ServicioIdentidad servicio, CancellationToken ct)
    {
        s.ExigirAccesoCuenta();
        return TypedResults.Ok(await servicio.Mia(s.Ctx, ct));
    }

    private static async Task<Ok<MiIdentidad>> Subir(Sesion s, ServicioIdentidad servicio, HttpRequest req, CancellationToken ct)
    {
        Solicitante(s);
        var (tipo, datos) = await Subida.Leer(req, ct);
        return TypedResults.Ok(await servicio.Subir(s.Ctx, tipo, datos, ct));
    }

    private static async Task<NoContent> SubirEnRegistro(Anonimo anonimo, ServicioIdentidad servicio, HttpRequest req, CancellationToken ct)
    {
        var form = await Subida.Formulario(req, ct);
        var token = form["token"].ToString();
        if (token.Length == 0)
        {
            throw new Validacion("token", "Falta el token del registro");
        }
        await servicio.SubirEnRegistro(anonimo.Ctx, token, await Subida.Archivo(form, ct), ct);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<IReadOnlyList<IdentidadResumen>>> Listar(string? buscar, string? estado, string? tipo, Sesion s, ServicioIdentidad servicio, CancellationToken ct)
    {
        s.Exigir(Validar);
        return TypedResults.Ok(await servicio.Listar(s.Ctx, buscar, estado, tipo, ct));
    }

    private static async Task<Ok<IdentidadDetalle>> Detalle(long id, Sesion s, ServicioIdentidad servicio, CancellationToken ct)
    {
        s.Exigir(Validar);
        return TypedResults.Ok(await servicio.Detalle(s.Ctx, id, ct));
    }

    private static async Task<IResult> Archivo(long id, string clave, Sesion s, ServicioIdentidad servicio, HttpResponse res, CancellationToken ct)
    {
        s.Exigir(Validar);
        var (datos, mime) = await servicio.Archivo(s.Ctx, id, clave, ct);
        res.Headers.ContentDisposition = "inline";
        res.Headers.CacheControl = "private, no-store";
        res.Headers.XContentTypeOptions = "nosniff";
        return Results.Bytes(datos, mime);
    }

    private static async Task<Ok<IdentidadDetalle>> Decidir(long id, DecisionIdentidad d, Sesion s, ServicioIdentidad servicio, CancellationToken ct)
    {
        s.Exigir(Validar);
        return TypedResults.Ok(await servicio.Decidir(s.Ctx, id, d.Decision ?? "", d.Motivo, d.Revision, ct));
    }
}

/// <summary>Lee un envío multipart con <c>tipo</c> y <c>archivo</c>. Lo usan «Mi identidad» y el expediente del trámite.</summary>
public static class Subida
{
    public static async Task<(string Tipo, byte[] Datos)> Leer(HttpRequest req, CancellationToken ct)
    {
        var form = await Formulario(req, ct);
        var tipo = form["tipo"].ToString();
        if (tipo.Length == 0)
        {
            throw new Validacion("tipo", "Elige el tipo de documento");
        }
        return (tipo, await Archivo(form, ct));
    }

    /// <summary>El campo <c>archivo</c> del envío.</summary>
    public static async Task<byte[]> Archivo(IFormCollection form, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(form);
        var archivo = form.Files.GetFile("archivo") ?? throw new Validacion("archivo", "Adjunta el archivo");
        using var m = new MemoryStream();
        await archivo.CopyToAsync(m, ct);
        return m.ToArray();
    }

    /// <summary>Lee el envío multipart completo.</summary>
    public static async Task<IFormCollection> Formulario(HttpRequest req, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(req);
        try
        {
            return await req.ReadFormAsync(ct);
        }
        // #636: un envío de más de 16 MB lo corta Kestrel (413): es un archivo grande, no un envío roto.
        catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            throw new Validacion("archivo", "El archivo debe pesar hasta 15 MB");
        }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException or IOException)
        {
            throw new Validacion("archivo", "No se pudo leer el envío");
        }
    }
}

public sealed class ServicioIdentidad(Pg pg, IArchivos archivos, Configuracion config, IReloj reloj)
{
    private static readonly Dictionary<string, string> Documentos = new()
    {
        ["INE"] = "Identificación oficial",
        ["ACTA_CONSTITUTIVA"] = "Acta constitutiva",
        ["PODER"] = "Poder del representante",
        ["CONSTANCIA_RFC"] = "Constancia de situación fiscal",
    };

    private static string[] Requeridos(string tipoPersona) =>
        tipoPersona == "moral" ? ["ACTA_CONSTITUTIVA", "PODER", "INE", "CONSTANCIA_RFC"] : ["INE"];

    private static IReadOnlyList<DocumentoIdentidad> Lista(string tipoPersona, IReadOnlyDictionary<string, DateTimeOffset> subidos) =>
        [.. Requeridos(tipoPersona).Select(c => new DocumentoIdentidad(c, Documentos[c], subidos.TryGetValue(c, out var f) ? f : null))];

    private static async Task<MiIdentidad> VistaMia(PgTx tx, UsuarioId u, bool personal, CancellationToken ct)
    {
        var f = await tx.Identidad(u, personal, ct) ?? throw new NoEncontrado("cuenta");
        var documentos = personal ? [] : Lista(f.TipoPersona, await tx.DocumentosIdentidad(u, ct));
        return new MiIdentidad(f.Probada, f.TipoPersona, f.Estado, f.Motivo, documentos, await tx.DatosCuenta(ct));
    }

    public async Task<MiIdentidad> Mia(Contexto ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        await using var tx = await pg.Iniciar(ctx, ct);
        var actor = ctx.ExigirActor();
        var v = await VistaMia(tx, actor.UsuarioId, actor.Rol.EsPersonal(), ct);
        await tx.Confirmar(ct);
        return v;
    }

    public async Task<MiIdentidad> Subir(Contexto ctx, string clave, byte[] datos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(datos);
        var u = ctx.ExigirActor().UsuarioId;
        clave = (clave ?? "").Trim().ToUpperInvariant();
        var mime = Core.Tramites.Documentos.TipoArchivo(datos);

        async Task<FilaIdentidad> Puede(PgTx tx)
        {
            var f = await tx.Identidad(u, ct) ?? throw new NoEncontrado("cuenta");
            if (f.Probada)
            {
                throw new Conflicto("Tu identidad ya está validada");
            }
            if (f.Estado == "rechazada")
            {
                throw new Conflicto("Tu solicitud fue rechazada; acude al Catastro");
            }
            // #1091: ya enviados, los documentos esperan al Gestor; se cambian solo si pide corrección.
            if (f.Estado == "por_revisar")
            {
                throw new Conflicto("Tus documentos ya están en revisión. Si el Gestor te pide corregir alguno, aquí podrás subirlo de nuevo");
            }
            return Requeridos(f.TipoPersona).Contains(clave) ? f : throw new Validacion("tipo", "Ese documento no se pide");
        }

        var llave = $"identidades/{u}/{Guid.CreateVersion7()}.{Core.Tramites.Documentos.Extension(mime)}";
        // Primero queda la intención: si la carga no termina (falla o se cae la API), el worker borra
        // el archivo que ninguna fila usa. Nada externo con la transacción abierta.
        await using (var tx = await pg.Iniciar(ctx, ct))
        {
            await Puede(tx);
            await tx.Encolar(new LimpiarArchivo(llave), reloj.Ahora().AddMinutes(MinutosParaLimpiar), ct);
            await tx.Confirmar(ct);
        }
        var confirmando = false;
        try
        {
            await archivos.Guardar(llave, mime, datos, ct);
            await using var tx2 = await pg.Iniciar(ctx, ct);
            var f = await Puede(tx2);
            // #679: el documento nuevo reemplaza al anterior; el archivo viejo se borra en cuanto confirme.
            foreach (var vieja in await tx2.QuitarDocumentoIdentidad(u, clave, ct))
            {
                await tx2.Encolar(new LimpiarArchivo(vieja), reloj.Ahora(), ct);
            }
            await tx2.GuardarDocumentoIdentidad(u, clave, llave, SHA256.HashData(datos), mime, datos.Length, ct);
            var subidos = await tx2.DocumentosIdentidad(u, ct);
            // Observada: basta con subir de nuevo lo corregido para volver a revisión; si un Gestor la está viendo, su
            // decisión recibe 409 (#678). En revisión ya no se sube nada (#1091).
            if (Requeridos(f.TipoPersona).All(subidos.ContainsKey))
            {
                await tx2.EnviarIdentidad(u, ct);
            }
            var v = await VistaMia(tx2, u, false, ct);
            confirmando = true;
            await tx2.Confirmar(ct);
            return v;
        }
        catch when (!confirmando)
        {
            // Falló antes de confirmar: la fila no existe y el archivo sobra. Si falla al confirmar no se
            // sabe si quedó la fila, así que decide el worker con lo que diga la base.
            await BorrarSinFallar(llave);
            throw;
        }
    }

    /// <summary>
    /// #966: la INE que se sube al registrarse, con el token que devolvió el registro y sin sesión. Acepta lo mismo que
    /// «Mi identidad»: un PDF o la foto con los dos lados. El token se gasta antes de guardar: si la carga falla, la
    /// persona la sube en «Mi identidad» al iniciar sesión (#958).
    /// </summary>
    public async Task SubirEnRegistro(Contexto anonimo, string token, byte[] datos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(anonimo);
        ArgumentNullException.ThrowIfNull(datos);
        // Un archivo que no sirve se rechaza antes de gastar el token.
        Core.Tramites.Documentos.TipoArchivo(datos);
        Actor actor;
        await using (var tx = await pg.Iniciar(anonimo, ct))
        {
            var u = await tx.ConsumirToken(PropositoToken.SubirIdentidad, Hash.Sha256((token ?? "").Trim()), reloj.Ahora(), ct) is { } id
                ? await tx.UsuarioPorId(id, ct)
                : null;
            if (u is null || u.Rol.EsPersonal())
            {
                throw new Validacion("token", "Ya no se puede subir la INE desde el registro; súbela en «Mi identidad» al iniciar sesión");
            }
            actor = new Actor(u.Id, u.PersonaId, u.Rol);
            await tx.Confirmar(ct);
        }
        await Subir(anonimo with { Actor = actor }, "INE", datos, ct);
    }

    /// <summary>Cuánto espera <c>limpiar_archivo</c>: más que cualquier carga, para no correr antes de que termine.</summary>
    private const int MinutosParaLimpiar = 15;

    private async Task BorrarSinFallar(string llave)
    {
        try
        {
            await archivos.Borrar(llave, CancellationToken.None);
        }
#pragma warning disable CA1031 // limpieza de mejor esfuerzo: el trabajo encolado lo reintenta
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    /// <summary>#1089: los estados que filtra la lista del Gestor; <c>todas</c> son las que aún no se validan.</summary>
    private static readonly string[] EstadosLista = ["por_revisar", "observada", "rechazada", "todas"];

    public async Task<IReadOnlyList<IdentidadResumen>> Listar(Contexto ctx, string? buscar, string? estado, string? tipo, CancellationToken ct)
    {
        var b = buscar?.Trim() is { Length: > 0 } t ? t : null;
        // Sin filtro, lo que espera revisión; al buscar una cuenta, en cualquier estado (para validar en ventanilla).
        var e = string.IsNullOrWhiteSpace(estado) ? (b is null ? "por_revisar" : "todas") : estado.Trim();
        if (!EstadosLista.Contains(e))
        {
            throw new Validacion("estado", "Elige por revisar, corrección pedida, rechazadas o todas");
        }
        var p = string.IsNullOrWhiteSpace(tipo) ? null : tipo.Trim();
        if (p is not (null or "fisica" or "moral"))
        {
            throw new Validacion("tipo", "Elige persona física o moral");
        }
        await using var tx = await pg.Iniciar(ctx, ct);
        var l = await tx.IdentidadesPorValidar(b, e, p, ct);
        await tx.Confirmar(ct);
        return l;
    }

    private static async Task<IdentidadDetalle> VistaDetalle(PgTx tx, UsuarioId u, CancellationToken ct)
    {
        var (f, r) = await tx.IdentidadDetalle(u, ct) ?? throw new NoEncontrado("cuenta por validar");
        return new IdentidadDetalle(r, f.Representante, f.EnPadron, f.Renapo, f.CuentaPrevia, f.Motivo, await tx.RevisionIdentidad(u, ct), Lista(r.TipoPersona, await tx.DocumentosIdentidad(u, ct)));
    }

    public async Task<IdentidadDetalle> Detalle(Contexto ctx, long id, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        var d = await VistaDetalle(tx, new UsuarioId(id), ct);
        await tx.Confirmar(ct);
        return d;
    }

    public async Task<(byte[] Datos, string Mime)> Archivo(Contexto ctx, long id, string clave, CancellationToken ct)
    {
        (string Llave, string Mime) a;
        await using (var tx = await pg.Iniciar(ctx, ct))
        {
            a = await tx.ArchivoIdentidad(new UsuarioId(id), clave, ct) ?? throw new NoEncontrado("documento");
            await tx.Confirmar(ct);
        }
        return (await archivos.Leer(a.Llave, ct), a.Mime);
    }

    public async Task<IdentidadDetalle> Decidir(Contexto ctx, long id, string decision, string? motivo, long revision, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        var estado = decision switch
        {
            "valida" => "validada",
            "observa" => "observada",
            "rechaza" => "rechazada",
            _ => throw new Validacion("decision", "Elige valida, observa o rechaza"),
        };
        var m = string.IsNullOrWhiteSpace(motivo) ? null : motivo.Trim();
        var u = new UsuarioId(id);
        await using var tx = await pg.Iniciar(ctx, ct);
        var f = await tx.Identidad(u, ct) ?? throw new NoEncontrado("cuenta por validar");
        if (f.Probada)
        {
            throw new Conflicto("La identidad de esta cuenta ya está validada");
        }
        // #763: un rechazo no es para siempre. El Gestor puede reabrirlo (pedir corrección para que la persona suba otra
        // vez sus documentos) o validarla en ventanilla; siempre con motivo, que queda en la bitácora.
        var reabre = f.Estado == "rechazada";
        if (reabre && estado == "rechazada")
        {
            throw new Conflicto("La solicitud ya fue rechazada");
        }
        // #678: la revisión también cambia con cada decisión; la fila de la cuenta ya está bloqueada (Identidad).
        if (await tx.RevisionIdentidad(u, ct) != revision)
        {
            throw new Conflicto(f.Estado == "observada"
                ? "Otro Gestor ya decidió sobre esta identidad; vuelve a revisarla"
                : "Los documentos cambiaron; vuelve a revisarlos");
        }
        // #1091: pedir corrección otra vez no tiene sentido hasta que la persona suba lo corregido.
        if (f.Estado == "observada" && estado == "observada")
        {
            throw new Conflicto("Ya pediste corrección; espera a que la persona suba sus documentos corregidos");
        }
        var completos = Requeridos(f.TipoPersona).All((await tx.DocumentosIdentidad(u, ct)).ContainsKey);
        if (estado == "validada" && f.TipoPersona == "moral" && !completos)
        {
            throw new Conflicto("Faltan documentos de la persona moral");
        }
        // Un ciudadano puede validarse en ventanilla sin subir nada; queda escrito qué se revisó.
        if ((estado != "validada" || !completos || reabre) && (m?.Length ?? 0) < 5)
        {
            throw new Validacion("motivo", reabre
                ? "Explica por qué se reabre una solicitud rechazada, en al menos 5 caracteres"
                : "Explica el motivo en al menos 5 caracteres");
        }
        if (estado == "validada" && await tx.ProbarIdentidad(u, ct) is { } no)
        {
            throw new Conflicto(no);
        }
        await tx.GuardarDecisionIdentidad(u, estado, m, actor.UsuarioId, ct);
        await tx.Encolar(Correos.Identidad(Correo.Nuevo(f.Correo), estado, m, $"{config.UrlPublica}/identidad"), null, ct);
        var d = await VistaDetalle(tx, u, ct);
        await tx.Confirmar(ct);
        return d;
    }
}
