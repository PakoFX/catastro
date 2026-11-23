using System.Security.Cryptography;
using System.Text;
using Catastro.Api.Infra;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Recibos;
using Catastro.Core.Tramites;

namespace Catastro.Api.Dominio.Recibos;

/// <summary>Lo que ve la pantalla de recibos de un predio.</summary>
public sealed record VistaRecibos(IReadOnlyList<Contrato> Contratos, IReadOnlyList<Recibo> Ultimos, IReadOnlyList<Recibo> Historial, long Total);

/// <summary>Recibo que llega de la pantalla: datos, archivo opcional y quién lo trae.</summary>
public sealed record Subida(ContratoId Contrato, DatosRecibo Datos, byte[]? Archivo, OrigenRecibo Origen);

/// <summary>Resultado de cargar un archivo de convenio.</summary>
public sealed record CargaConvenio(long Lote, int Aceptados, IReadOnlyList<Rechazo> Rechazos);

/// <summary>
/// Casos de uso de recibos por vivienda (RF-40..42; portado de dominio/recibos/servicio.rs). Lo externo (R2)
/// nunca con la transacción abierta: se valida, se sube el archivo y se registra en otra.
/// </summary>
public static class ServicioRecibos
{
    private static async Task<PredioId> Predio<TTx>(TTx tx, Guid uuid, CancellationToken ct) where TTx : IRepoRecibosServicio =>
        await tx.PredioDeRecibos(uuid, ct) ?? throw new NoEncontrado("predio");

    public static async Task<VistaRecibos> Consultar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, Guid uuid, TipoServicio servicio, Pagina pagina, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoRecibosServicio
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var p = await Predio(tx, uuid, ct);
        var contratos = await tx.ContratosServicio(p, ct);
        var ultimos = await tx.UltimosRecibos(p, ct);
        var (historial, total) = await tx.RecibosServicio(p, servicio, pagina, ct);
        await tx.Confirmar(ct);
        return new VistaRecibos(contratos, ultimos, historial, total);
    }

    /// <summary>RF-41: liga un RPU de CFE o una cuenta de CMAS al predio.</summary>
    public static async Task<Contrato> Vincular<TTx>(IAlmacen<TTx> almacen, Contexto ctx, Guid uuid, string proveedor, string cuenta, string? titular, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoRecibosServicio
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(proveedor);
        ArgumentNullException.ThrowIfNull(cuenta);
        var usuario = ctx.ExigirActor().UsuarioId;
        // Como `split_whitespace().collect()`: fuera todo espacio en blanco.
        cuenta = string.Concat(cuenta.Where(c => !char.IsWhiteSpace(c)));
        titular = titular?.Trim() is { Length: > 0 } t ? t : null;
        await using var tx = await almacen.Iniciar(ctx, ct);
        var p = await Predio(tx, uuid, ct);
        var prov = await tx.ProveedorServicio(proveedor.Trim(), ct) ?? throw new Validacion("proveedor", "Elige CFE o CMAS");
        if (!await tx.CuentaServicioValida(prov.Id, cuenta, ct))
        {
            throw new Validacion("numero_cuenta", prov.Servicio == TipoServicio.Luz
                ? "El RPU de CFE son 12 dígitos"
                : "La cuenta de CMAS es como 00-118-4402");
        }
        if (await tx.ContratoPorCuenta(prov.Id, cuenta, ct) is { } existente)
        {
            throw new Conflicto(existente.Predio == p
                ? "Esa cuenta ya está vinculada a este predio"
                : "Esa cuenta ya está vinculada a otro predio");
        }
        // ponytail: dos vinculaciones simultáneas de la misma cuenta chocan con el EXCLUDE (500);
        // mapear 23P01 a 409 si llega a pasar.
        var id = await tx.VincularContrato(p, prov.Id, cuenta, titular, usuario, ct);
        await tx.Confirmar(ct);
        return new Contrato(id, prov.Servicio, prov.Clave, cuenta);
    }

    /// <summary>Lo que se revisa antes y después de subir el archivo: el contrato es del predio y el periodo está libre.</summary>
    private static async Task ValidarSubida<TTx>(TTx tx, Guid uuid, ContratoId contrato, DatosRecibo datos, CancellationToken ct)
        where TTx : IRepoRecibosServicio
    {
        var p = await Predio(tx, uuid, ct);
        if (!(await tx.ContratosServicio(p, ct)).Any(c => c.Id == contrato))
        {
            throw new Validacion("contrato", "Ese servicio no está vinculado a este predio");
        }
        if (await tx.PeriodoOcupado(contrato, datos.PeriodoInicio, datos.PeriodoFin, ct))
        {
            throw new Conflicto("Ya hay un recibo de ese servicio en ese periodo");
        }
    }

    /// <summary>RF-41/42: el ciudadano sube su recibo (con archivo) o ventanilla lo captura (archivo opcional).</summary>
    public static async Task<ReciboServicioId> Subir<TTx>(IAlmacen<TTx> almacen, IArchivos archivos, Contexto ctx, Guid uuid, Subida subida, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoRecibosServicio
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(archivos);
        ArgumentNullException.ThrowIfNull(subida);
        var (contrato, datos, archivo, origen) = subida;
        datos.Validar();
        if (origen == OrigenRecibo.CargaCiudadano && archivo is null)
        {
            throw new Validacion("archivo", "Adjunta el PDF o la foto del recibo");
        }
        var mime = archivo is null ? null : Documentos.TipoArchivo(archivo);

        await using (var tx = await almacen.Iniciar(ctx, ct))
        {
            await ValidarSubida(tx, uuid, contrato, datos, ct);
            await tx.Confirmar(ct);
        }

        (string Llave, byte[] Sha256)? guardado = null;
        if (archivo is not null && mime is not null)
        {
            var llave = $"recibos/{uuid}/{Guid.CreateVersion7()}.{Documentos.Extension(mime)}";
            await archivos.Guardar(llave, mime, archivo, ct);
            guardado = (llave, SHA256.HashData(archivo));
        }

        await using var tx2 = await almacen.Iniciar(ctx, ct);
        await ValidarSubida(tx2, uuid, contrato, datos, ct);
        var id = await tx2.RegistrarReciboServicio(new NuevoRecibo(contrato, datos, origen, null, guardado), ct);
        await tx2.Confirmar(ct);
        return id;
    }

    public static async Task<(byte[] Datos, string Mime)> Archivo<TTx>(IAlmacen<TTx> almacen, IArchivos archivos, Contexto ctx, Guid uuid, ReciboServicioId recibo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoRecibosServicio
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(archivos);
        string llave;
        await using (var tx = await almacen.Iniciar(ctx, ct))
        {
            var p = await Predio(tx, uuid, ct);
            llave = await tx.ArchivoRecibo(p, recibo, ct) ?? throw new NoEncontrado("archivo");
            await tx.Confirmar(ct);
        }
        var datos = await archivos.Leer(llave, ct);
        return (datos, Documentos.TipoArchivo(datos));
    }

    /// <summary>
    /// RF-42: ventanilla carga el archivo de convenio de CFE o CMAS. Todo en una transacción: el lote y sus recibos
    /// entran juntos; las filas malas quedan en el reporte.
    /// </summary>
    public static async Task<CargaConvenio> CargarConvenio<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string proveedor, byte[] archivo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoRecibosServicio
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(proveedor);
        ArgumentNullException.ThrowIfNull(archivo);
        var usuario = ctx.ExigirActor().UsuarioId;
        string texto;
        try
        {
            texto = new UTF8Encoding(false, true).GetString(archivo);
        }
        catch (DecoderFallbackException)
        {
            throw new Validacion("archivo", "El archivo debe estar en UTF-8");
        }
        var (filas, rechazosLectura) = ReglasRecibos.LeerConvenio(texto);
        if (filas.Count == 0 && rechazosLectura.Count == 0)
        {
            throw new Validacion("archivo", "El archivo no trae recibos");
        }
        var rechazos = rechazosLectura.ToList();
        var sha = SHA256.HashData(archivo);

        await using var tx = await almacen.Iniciar(ctx, ct);
        var prov = await tx.ProveedorServicio(proveedor.Trim(), ct) ?? throw new Validacion("proveedor", "Elige CFE o CMAS");
        if (await tx.LoteCargado(sha, ct))
        {
            throw new Conflicto("Ese archivo ya se cargó");
        }
        // Primero se decide qué entra (el lote guarda los totales y no se edita).
        var aceptados = new List<(ContratoId Contrato, DatosRecibo Datos)>();
        bool Traslapa(ContratoId c, DateOnly a, DateOnly b) =>
            aceptados.Any(x => x.Contrato == c && x.Datos.PeriodoInicio < b && a < x.Datos.PeriodoFin);
        foreach (var f in filas)
        {
            string? motivo;
            if (await tx.ContratoPorCuenta(prov.Id, f.Cuenta, ct) is not { } encontrado)
            {
                motivo = $"La cuenta {f.Cuenta} no está vinculada a ningún predio";
            }
            else if (Traslapa(encontrado.Contrato, f.Datos.PeriodoInicio, f.Datos.PeriodoFin))
            {
                motivo = "Periodo repetido dentro del archivo";
            }
            else if (await tx.PeriodoOcupado(encontrado.Contrato, f.Datos.PeriodoInicio, f.Datos.PeriodoFin, ct))
            {
                motivo = "Ya hay un recibo de esa cuenta en ese periodo";
            }
            else
            {
                aceptados.Add((encontrado.Contrato, f.Datos));
                motivo = null;
            }
            if (motivo is not null)
            {
                rechazos.Add(new Rechazo(f.Linea, motivo));
            }
        }
        rechazos = [.. rechazos.OrderBy(r => r.Linea)];
        var lote = await tx.CrearLote(prov.Id, sha, aceptados.Count + rechazos.Count, rechazos.Count, usuario, ct);
        foreach (var (contrato, datos) in aceptados)
        {
            await tx.RegistrarReciboServicio(new NuevoRecibo(contrato, datos, OrigenRecibo.ConvenioArchivo, lote, null), ct);
        }
        await tx.Confirmar(ct);
        return new CargaConvenio(lote.Valor, aceptados.Count, rechazos);
    }
}
