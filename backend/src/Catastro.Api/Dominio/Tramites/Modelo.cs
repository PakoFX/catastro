using Catastro.Core;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Mvc;

namespace Catastro.Api.Dominio.Tramites;

// DTOs de trámites (portado de dominio/tramites/modelo.rs). El folio es el identificador público.

/// <param name="Tipo"><c>cedula</c> o <c>no_adeudo</c>.</param>
/// <param name="Predio">Predio sobre el que se pide.</param>
public sealed record SolicitudTramite(string Tipo, Guid Predio);

/// <param name="Asignado">Gestor que lleva el caso (solo para el personal; <c>null</c> si está libre).</param>
/// <param name="DiasHabiles">Días hábiles que faltan para la fecha límite: 0 si vence hoy, negativo si ya pasó; <c>null</c> si el trámite terminó.</param>
/// <param name="Devolucion">RF-CAS-04 (#236) y MIG-9 (#308): motivo de la última devolución del Director (cobros, trazo, cédula, constancia o movimiento) mientras el caso no vuelva a él; solo para el personal.</param>
/// <param name="Orden">MIG-11 (#310): la orden de trabajo más reciente del trámite; solo para el personal.</param>
/// <param name="Mio">MIG-11 (#310): el caso lo lleva quien consulta; <c>null</c> para quien no es del personal.</param>
/// <param name="DiasTranscurridos">#927: días hábiles desde que se solicitó; <c>null</c> si terminó.</param>
/// <param name="DocumentoEsperando">#927: días hábiles que lleva esperando revisión el documento más viejo; <c>null</c> si no hay o no es del personal.</param>
/// <param name="Prioridad">#927: <c>urgente</c>, <c>alta</c> o <c>normal</c>; solo para el personal y en casos abiertos.</param>
/// <param name="PredioSituacion">#1116: <c>desvinculado</c>, <c>baja</c> o <c>transferido</c> si quien lo pidió ya no ve el predio (la clave y la dirección son entonces las guardadas en el trámite); <c>null</c> si lo ve o no hay predio.</param>
public sealed record ResumenTramiteDto(
    string Folio,
    string Tipo,
    string Estado,
    DateTimeOffset FechaSolicitud,
    DateOnly FechaLimite,
    string Titular,
    Guid? PredioUuid,
    string? Clave,
    string? Direccion,
    string? Asignado,
    int? DiasHabiles,
    string? Devolucion,
    OrdenDelTramite? Orden,
    bool? Mio,
    int? Corregidos,
    int? DiasTranscurridos = null,
    int? DocumentoEsperando = null,
    string? Prioridad = null,
    string? PredioSituacion = null)
{
    public static ResumenTramiteDto De(ResumenTramite r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(r.Folio, r.Tipo.Texto(), r.Estado.Texto(), r.FechaSolicitud, r.FechaLimite, r.Titular, r.PredioUuid, r.Clave, r.Direccion, r.Asignado, r.DiasHabiles, r.Devolucion, r.Orden, r.Mio,
            r.Corregidos, r.DiasTranscurridos, r.DocumentoEsperando, r.Prioridad?.Texto(),
            r.PredioSituacion is { } ps ? EnumBd.Texto(ps) : null);
    }
}

/// <summary>#1140: en qué va el acuse de recibo del trámite.</summary>
/// <param name="Estado"><c>listo</c>, <c>preparando</c>, <c>fallido</c> (se puede reintentar) o <c>sin_acuse</c> (trámite anterior al acuse).</param>
public sealed record AcuseEstadoDto(string Estado);

/// <param name="Quien">Quién lo hizo: el nombre para el personal; para el ciudadano, el rol, «Solicitante» o «Sistema».</param>
public sealed record EventoTramiteDto(string? De, string A, string? Motivo, DateTimeOffset CreadoEn, string? Quien);

/// <param name="Anterior">#858: el documento rechazado que este vino a corregir, con su motivo; <c>null</c> si no corrige nada.</param>
/// <param name="TomadoDe">#918: folio del trámite anterior de donde se tomó el documento ya aprobado; <c>null</c> si se subió aquí.</param>
public sealed record DocumentoTramiteDto(long Id, string Estado, string Mime, int Bytes, string? MotivoRechazo, DateTimeOffset SubidoEn, bool DeMiIdentidad, RechazoAnterior? Anterior, string? TomadoDe);

/// <summary>Una revisión manual del expediente (RF-DOC-07).</summary>
/// <param name="Resultado"><c>aprobado_manual</c> o <c>rechazado</c>.</param>
/// <param name="Motivo">Motivo del rechazo; <c>null</c> en una aprobación.</param>
/// <param name="Revisor">Nombre del Gestor que revisó.</param>
public sealed record DocumentoRevisionDto(
    long DocumentoId,
    string Clave,
    string Nombre,
    string Resultado,
    string? Motivo,
    string Revisor,
    DateTimeOffset RevisadoEn,
    DateTimeOffset SubidoEn)
{
    public static DocumentoRevisionDto De(DocumentoRevision r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(r.Documento.Valor, r.Clave, r.Nombre, r.Resultado.Texto(), r.Motivo, r.Revisor, r.RevisadoEn, r.SubidoEn);
    }
}

/// <param name="Documento">El último que se subió de este tipo; <c>null</c> si falta.</param>
public sealed record RequisitoTramite(string Clave, string Nombre, bool Obligatorio, string? Condicion, DocumentoTramiteDto? Documento);

/// <summary>DIO-12: si el solicitante puede cancelar su trámite.</summary>
/// <param name="Puede">Se puede cancelar ahora.</param>
/// <param name="Hasta">Hora límite, solo en «en revisión»; <c>null</c> si no la hay o ya no se puede.</param>
/// <param name="Motivo">Por qué ya no se puede en «en revisión».</param>
public sealed record CancelacionTramite(bool Puede, DateTimeOffset? Hasta, string? Motivo);

/// <summary>Detalle con historial y requisitos (en Rust: el resumen aplanado con <c>serde(flatten)</c>).</summary>
/// <param name="Gestor">Nombre del Gestor del caso; <c>null</c> para quien no es del personal.</param>
/// <param name="Director">Nombre del Director que firmó; <c>null</c> para quien no es del personal.</param>
/// <param name="Cancelacion">Si se puede cancelar; <c>null</c> para quien no lo solicitó.</param>
/// <param name="Predial"><c>al_corriente</c>, <c>con_adeudo</c> o <c>exento</c>; <c>null</c> si no aplica o no se puede ver el predio.</param>
/// <param name="Alta">#774: en un alta, lo que declaró el solicitante; <c>null</c> en los demás trámites o si no se ve el predio.</param>
/// <param name="PredioSituacion">#1116: <c>desvinculado</c>, <c>baja</c> o <c>transferido</c> si quien lo pidió ya no ve el predio (la clave y la dirección son entonces las guardadas en el trámite); <c>null</c> si lo ve o no hay predio.</param>
public sealed record DetalleTramiteDto(
    string Folio,
    string Tipo,
    string Estado,
    DateTimeOffset FechaSolicitud,
    DateOnly FechaLimite,
    string Titular,
    Guid? PredioUuid,
    string? Clave,
    string? Direccion,
    string? Observaciones,
    IReadOnlyList<EventoTramiteDto> Eventos,
    IReadOnlyList<RequisitoTramite> Requisitos,
    string? Gestor,
    string? Director,
    string? Asignado,
    int? DiasHabiles,
    CancelacionTramite? Cancelacion,
    string? Predial,
    string? Devolucion,
    OrdenDelTramite? Orden,
    bool? Mio,
    bool SinCuenta,
    AltaDeclarada? Alta = null,
    int? Corregidos = null,
    int? DiasTranscurridos = null,
    int? DocumentoEsperando = null,
    string? Prioridad = null,
    bool DeOficio = false,
    string? PredioSituacion = null)
{
    public static DetalleTramiteDto De(DetalleTramite d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var r = d.Resumen;
        return new(
            r.Folio, r.Tipo.Texto(), r.Estado.Texto(), r.FechaSolicitud, r.FechaLimite, r.Titular, r.PredioUuid, r.Clave, r.Direccion,
            d.Observaciones,
            [.. d.Eventos.Select(e => new EventoTramiteDto(e.De?.Texto(), e.A.Texto(), e.Motivo, e.CreadoEn, e.Actor is null ? null : ReglasActores.Quien(e.Actor)))],
            [.. d.Requisitos.Select(q => new RequisitoTramite(q.Clave, q.Nombre, q.Obligatorio, q.Condicion,
                d.Documentos.FirstOrDefault(x => x.Clave == q.Clave) is { } x
                    ? new DocumentoTramiteDto(x.Id.Valor, x.Estado.Texto(), x.Mime, x.Bytes, x.MotivoRechazo, x.SubidoEn, x.DeMiIdentidad, x.Anterior, x.TomadoDe)
                    : null))],
            d.Gestor,
            d.Director,
            r.Asignado,
            r.DiasHabiles,
            d.Cancelacion is { } c ? new CancelacionTramite(c.Puede, c.Hasta, c.Motivo) : null,
            d.Predial is { } p ? EnumBd.Texto(p) : null,
            r.Devolucion,
            r.Orden,
            r.Mio,
            d.SinCuenta,
            d.Alta,
            r.Corregidos,
            r.DiasTranscurridos,
            r.DocumentoEsperando,
            r.Prioridad?.Texto(),
            d.DeOficio,
            r.PredioSituacion is { } ps ? EnumBd.Texto(ps) : null);
    }
}

public sealed record PaginaTramites(IReadOnlyList<ResumenTramiteDto> Elementos, long Total);

/// <summary>Filtros de los listados (query string).</summary>
public sealed record ConsultaTramites(
    [property: FromQuery(Name = "estado")] string? Estado,
    [property: FromQuery(Name = "tipo")] string? Tipo,
    [property: FromQuery(Name = "abiertos")] bool? Abiertos,
    [property: FromQuery(Name = "pagina")] int? Pagina,
    [property: FromQuery(Name = "por_pagina")] int? PorPagina,
    [property: FromQuery(Name = "caso")] string? Caso,
    [property: FromQuery(Name = "gestor")] long? Gestor = null,
    [property: FromQuery(Name = "persona")] string? Persona = null,
    [property: FromQuery(Name = "orden")] string? Orden = null)
{
    /// <param name="bandeja">#927: la bandeja del personal ordena por prioridad, salvo que pida <c>orden=recientes</c>.</param>
    public FiltroTramites Filtro(bool bandeja) => new(
        Estado is null ? null : ModeloTramites.Estado(Estado),
        Tipo is null ? null : ModeloTramites.Tipo(Tipo),
        // DIO (#607): con filtro de estado se incluyen los cerrados (cancelado, emitido…), como dice la bandeja.
        Abiertos ?? (bandeja && Estado is null),
        Paginacion.Nueva(Pagina, PorPagina),
        // RF-COB-01 (#705): «cobros», los que esperan que el Director autorice sus cobros.
        Caso is null or "libres" or "mios" or "devueltos" or "cobros" ? Caso : throw new Validacion("caso", "Elige libres, mios, devueltos o cobros"),
        Gestor is null or > 0 ? Gestor : throw new Validacion("gestor", "Elige un Gestor"),
        PersonaValida(Persona),
        bandeja && (Orden ?? "prioridad") switch
        {
            "prioridad" => true,
            "recientes" => false,
            _ => throw new Validacion("orden", "Elige prioridad o recientes"),
        });

    /// <summary>MIG-4 (#239): una CURP (18) o un RFC (12 o 13) válidos, en mayúsculas.</summary>
    private static string? PersonaValida(string? texto)
    {
        var t = (texto ?? "").Trim().ToUpperInvariant();
        if (t.Length == 0)
        {
            return null;
        }
        try
        {
            return t.Length == 18 ? Curp.Nueva(t).Valor : Rfc.Nuevo(t).Valor;
        }
        catch (ErrorValor)
        {
            throw new Validacion("persona", "Escribe una CURP de 18 caracteres o un RFC de 12 o 13 válidos");
        }
    }
}

/// <param name="Aprobar">Dictamen de ventanilla.</param>
/// <param name="Motivo">Obligatorio al rechazar; lo ve el solicitante.</param>
/// <param name="TitularDocumento">RF-DOC-06: al aprobar la escritura de una cédula o constancia, el titular tal como aparece en ella.</param>
public sealed record RevisionDocumento(bool Aprobar, string? Motivo, string? TitularDocumento = null);

/// <param name="Motivo">Lo que debe corregir el solicitante; obligatorio.</param>
public sealed record Regreso(string Motivo);

/// <param name="Motivo">Lo que debe corregir: el Gestor en la cédula, el solicitante en la constancia; obligatorio.</param>
/// <param name="Requisito">RF-CAS-04: en la constancia, clave del documento aprobado que el solicitante debe volver a subir; obligatorio ahí.</param>
public sealed record RegresoDirector(string Motivo, string? Requisito = null);

/// <summary>Cédula o constancia ya emitida y firmada.</summary>
/// <param name="Folio">CED-AAAA-nnnnnn o NAD-AAAA-nnnnnn.</param>
/// <param name="Uuid">UUID público del QR (<c>/v/{uuid}</c>).</param>
/// <param name="VigenteHasta">Fecha de vencimiento.</param>
/// <param name="Estado">Estado efectivo: vigente, vencido, sustituido o cancelado.</param>
public sealed record DocumentoEmitido(string Folio, Guid Uuid, DateOnly? VigenteHasta, string Estado)
{
    public static DocumentoEmitido De(DocumentoTramite d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return new(d.Folio, d.Uuid, d.VigenteHasta, d.Estado);
    }
}

public static class ModeloTramites
{
    public static TipoTramite Tipo(string s) =>
        EnumBd.TryParse<TipoTramite>(s, out var t) ? t : throw new Validacion("tipo", "Tipo de trámite desconocido");

    public static EstadoTramite Estado(string s) =>
        EnumBd.TryParse<EstadoTramite>(s, out var e) ? e : throw new Validacion("estado", "Estado de trámite desconocido");
}
