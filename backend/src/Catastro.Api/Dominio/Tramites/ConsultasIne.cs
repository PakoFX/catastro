using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;

namespace Catastro.Api.Dominio.Tramites;

/// <summary>Lo que el Gestor toma de la credencial. Se usa para preguntar y comparar, y no se guarda.</summary>
/// <param name="Cic">Código de Identificación de Credencial, 9 dígitos.</param>
/// <param name="IdentificadorCiudadano">Identificador del ciudadano, 9 dígitos.</param>
/// <param name="Curp">CURP del frente.</param>
/// <param name="Nombre">Nombre completo del frente, en cualquier orden.</param>
public sealed record SolicitudConsultaIne(string Cic, string IdentificadorCiudadano, string Curp, string Nombre);

/// <summary>Lo que respondió el proveedor sobre una INE del expediente (RF-DOC-03). No aprueba ni rechaza.</summary>
/// <param name="Resultado"><c>vigente</c>, <c>no_vigente</c> o <c>no_encontrada</c>.</param>
/// <param name="Simulada">La respondió el simulador: no dice nada de una credencial real.</param>
/// <param name="CoincideCurp">La CURP de la credencial es la de la cuenta que pidió el trámite (o la del titular, si la cuenta es de una empresa).</param>
/// <param name="CoincideNombre">El nombre de la credencial es el de esa misma persona.</param>
/// <param name="Consulto">Nombre del Gestor que preguntó.</param>
public sealed record ConsultaIneDto(long DocumentoId, string Resultado, bool Simulada, bool CoincideCurp, bool CoincideNombre, string Consulto, DateTimeOffset ConsultadoEn)
{
    public static ConsultaIneDto De(ConsultaIne c)
    {
        ArgumentNullException.ThrowIfNull(c);
        return new(c.Documento.Valor, EnumBd.Texto(c.Resultado), c.Simulada, c.Cotejo.Curp, c.Cotejo.Nombre, c.Consulto, c.ConsultadoEn);
    }
}

/// <param name="Simulado">Hoy responde el simulador: la pantalla lo avisa antes de preguntar.</param>
/// <param name="Consultas">De la más nueva a la más vieja.</param>
public sealed record ConsultasIneDto(bool Simulado, IReadOnlyList<ConsultaIneDto> Consultas);

/// <summary>DIO-8 (RF-DOC-03): el Gestor pregunta la vigencia de la INE que revisa. La decisión sigue siendo suya.</summary>
public static class ServicioConsultasIne
{
    public static async Task<ConsultaIne> Consultar<TTx>(
        IAlmacen<TTx> almacen, IVerificadorIne verificador, Contexto ctx, string folio, DocumentoId documento, NumerosIne numeros, FrenteIne frente, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoIne
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(verificador);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(frente);
        var actor = ctx.ExigirActor();
        await using (var tx = await almacen.Iniciar(ctx, ct))
        {
            await Validar(tx, actor, folio, documento, ct);
            await tx.Confirmar(ct);
        }

        // El proveedor se llama sin transacción abierta.
        ResultadoIne resultado;
        try
        {
            resultado = await verificador.Consultar(numeros, ct);
        }
        catch (Exception e) when (e is TimeoutException or HttpRequestException)
        {
            throw new NoDisponible(e);
        }

        await using var tx2 = await almacen.Iniciar(ctx, ct);
        var persona = await Validar(tx2, actor, folio, documento, ct);
        var consulta = await tx2.GuardarConsultaIne(documento, actor.UsuarioId, resultado, verificador.Simulado, frente.Cotejar(persona), ct);
        await tx2.Confirmar(ct);
        return consulta;
    }

    public static async Task<IReadOnlyList<ConsultaIne>> Historial<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoIne
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var consultas = await tx.ConsultasIne(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return consultas;
    }

    private static async Task<PersonaCuenta> Validar(IRepoIne repo, Actor actor, string folio, DocumentoId documento, CancellationToken ct)
    {
        var d = await repo.DocumentoPorConsultar(folio, documento, ct) ?? throw new NoEncontrado("documento");
        if (d.Solicitante == actor.UsuarioId)
        {
            throw new SeparacionFunciones("nadie revisa su propio trámite");
        }
        if (d.Validador != "ine")
        {
            throw new Conflicto("Solo se consulta la identificación oficial (INE)");
        }
        if (d.Tramite != EstadoTramite.EnRevision || d.Documento != EstadoDocumento.EnRevisionManual)
        {
            throw new Conflicto("Esa identificación ya no está en revisión");
        }
        return d.Persona;
    }
}
