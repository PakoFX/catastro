using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Trabajos;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;

namespace Catastro.Api.Dominio.Tramites;

/// <summary>Lo que se registra al emitir (documento firmado + su tabla de detalle).</summary>
public sealed record NuevaEmision(
    TramiteId TramiteId,
    PredioId PredioId,
    TipoTramite Tipo,
    Guid Uuid,
    string Folio,
    string Clave,
    DateTimeOffset EmitidoEn,
    DateOnly VigenteHasta,
    string PdfLlave,
    byte[] PdfSha256,
    CargaFirmada Carga,
    byte[] Firma,
    short LlaveId,
    UsuarioId FirmadoPor,
    Valuacion? Valuacion,
    JsonNode Datos);

/// <summary>
/// Worker: genera, firma, sube y registra la cédula o la constancia del trámite (RF-TRA-05..09, RF-43, RF-44).
/// Portado de dominio/tramites/emision.rs. Idempotente por trámite: si ya hay documento, lo devuelve.
/// </summary>
public sealed partial class EmisorDocumentos(PgSistema pg, Llavero llavero, IArchivos archivos, Typst typst, Configuracion config, ILogger<EmisorDocumentos> log)
{
    /// <summary>Coatzacoalcos: UTC−6 fijo (sin horario de verano desde 2022).</summary>
    public static readonly TimeSpan HoraLocal = TimeSpan.FromHours(-6);

    private static readonly string[] Meses =
        ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    public async Task<DocumentoTramite> Emitir(TramiteId tramite, CancellationToken ct = default)
    {
        var ctx = Contexto.Sistema();
        DatosEmision datos;
        string folio;
        (short Id, UsuarioId Titular) llave;
        LlaveLocal firmador;
        await using (var tx = await pg.Iniciar(ctx, ct))
        {
            if (await tx.DocumentoDelTramite(tramite, ct) is { } ya)
            {
                return ya;
            }
            datos = await tx.DatosEmision(tramite, ct) ?? throw new NoEncontrado("trámite con predio");
            if (datos.AutorizadoPor is { } director)
            {
                // #235: la llave de quien autorizó, con la misma regla que usó la API al dejarlo firmar. Si el servidor
                // no la tiene, el trabajo falla y se reintenta: termina en cuanto la llave esté en la carpeta de llaves.
                var deDirector = await llavero.De(tx, director, ct)
                    ?? throw new ErrorInfra($"quien autorizó {datos.TramiteFolio} no tiene una llave vigente en el servidor");
                llave = (deDirector.Id, director);
                firmador = deDirector.Firmador;
            }
            else if (datos.Tipo == TipoTramite.NoAdeudo)
            {
                // #1068: la constancia pagada sin adeudo sale sola, con la llave del sistema, como el recibo.
                firmador = llavero.Principal ?? throw new ErrorInfra("el servidor no tiene la llave de firma del sistema");
                llave = await tx.LlaveVigente(firmador.Kid, ct)
                    ?? throw new ErrorInfra($"la llave {firmador.Kid} no está vigente en seguridad.llave_firma");
            }
            else
            {
                throw new ErrorInfra($"{datos.TramiteFolio} no tiene quien lo autorizó");
            }
            folio = await tx.ReservarFolio(datos.Tipo, ct);
            await tx.Confirmar(ct);
        }
        var dias = datos.Tipo.VigenciaDias() ?? throw new ErrorInfra("ese trámite no emite documento");
        var emitidoEn = DateTimeOffset.UtcNow;
        var vigenteHasta = DateOnly.FromDateTime(emitidoEn.ToOffset(HoraLocal).DateTime).AddDays(dias);
        var uuid = Guid.CreateVersion7();
        var url = $"{config.UrlPublica.TrimEnd('/')}/v/{uuid}";
        var clave = datos.Clave ?? throw new ErrorInfra("el predio no tiene clave catastral");
        var impreso = Formato(datos, clave, folio, emitidoEn, vigenteHasta, url, firmador.Kid);
        if (datos.AutorizadoPor is null)
        {
            // #1068: la constancia que salió sola dice que la firmó el sistema, no el Director.
            impreso["firmado_por"] = "el sistema de Catastro Municipal";
        }
        var (bytes, carpeta) = datos.Tipo == TipoTramite.NoAdeudo
            ? (await typst.NoAdeudo(impreso, ct), "constancias")
            : (await typst.Cedula(impreso, ct), "cedulas");
        var sha = SHA256.HashData(bytes);
        var carga = new CargaFirmada(uuid, datos.Tipo.Texto(), folio, clave, Convert.ToHexStringLower(sha), vigenteHasta, firmador.Kid);
        var firma = await firmador.Firmar(carga.Canonica(), ct);
        var pdfLlave = $"emitidos/{carpeta}/{uuid}.pdf";
        await archivos.Guardar(pdfLlave, "application/pdf", bytes, ct);

        var nueva = new NuevaEmision(
            tramite, datos.PredioId, datos.Tipo, uuid, folio, clave, emitidoEn, vigenteHasta, pdfLlave, sha, carga, firma,
            llave.Id, llave.Titular,
            datos.Tipo == TipoTramite.NoAdeudo ? null : datos.Valuar(emitidoEn.ToOffset(HoraLocal).Year),
            datos.Tipo == TipoTramite.NoAdeudo ? impreso["periodos"]!.DeepClone() : impreso);
        await using var tx2 = await pg.Iniciar(ctx, ct);
        if (!await tx2.GuardarEmision(nueva, ct))
        {
            // Otra corrida ganó: el PDF subido queda huérfano (igual que en Rust).
            return await tx2.DocumentoDelTramite(tramite, ct) ?? throw new NoEncontrado("documento emitido");
        }
        // #770: el aviso sale hasta que el documento existe, en la misma transacción que lo registra.
        await tx2.Encolar(new AvisarTramite(tramite, EstadoTramite.Emitido), null, ct);
        await tx2.Confirmar(ct);
        Emitido(log, folio, tramite.Valor);
        return new DocumentoTramite(folio, uuid, pdfLlave, vigenteHasta, "vigente");
    }

    private static string FechaLarga(DateTimeOffset f) => $"{f.Day} de {Meses[f.Month - 1]} de {f.Year}";

    private static string PrimeraMayuscula(string s)
    {
        s = s.Replace('_', ' ');
        return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    }

    private static string Pesos(decimal d) => Dinero.Redondear(Math.Max(d, 0m)).ToString();

    private static string OGuion(string? s) => string.IsNullOrWhiteSpace(s) ? "—" : s;

    private static string Dos(decimal d) => d.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>Lo que imprime el PDF (y se guarda como <c>datos_formato</c>), todo ya en texto.</summary>
    public static JsonObject Formato(DatosEmision d, string clave, string folio, DateTimeOffset emitido, DateOnly vigenteHasta, string url, string kid)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(clave);
        var local = emitido.ToOffset(HoraLocal);
        var calle = string.Join(' ', new[] { d.Calle, d.Numero }.Where(x => x is not null));
        var domicilio = string.Join(", ", new[]
        {
            calle.Length > 0 ? calle : null,
            d.Colonia is { } c ? $"Col. {c}" : null,
            d.CodigoPostal is { } cp ? $"C.P. {cp}" : null,
            "Coatzacoalcos, Ver.",
        }.Where(x => x is not null));
        var titular = string.Join(' ', new[] { d.Nombres, d.ApellidoPaterno, d.ApellidoMaterno }.Where(x => x is not null));
        var f = new JsonObject
        {
            ["folio"] = folio,
            ["ejercicio"] = local.ToString("yyyy", CultureInfo.InvariantCulture),
            ["fecha"] = local.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            ["vigente_hasta"] = vigenteHasta.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            ["lugar_fecha"] = $"Coatzacoalcos, Ver., {FechaLarga(local)}",
            ["clave"] = clave,
            ["tramite"] = d.TramiteFolio,
            ["titular"] = titular,
            ["curp"] = OGuion(d.Curp),
            ["domicilio"] = domicilio,
            ["superficie"] = $"{Dos(d.SuperficieM2)} m²",
            ["tipo_registro"] = PrimeraMayuscula(d.TipoRegistro),
            ["url_verificacion"] = url,
            ["kid"] = kid,
        };
        if (d.Tipo == TipoTramite.NoAdeudo)
        {
            f["recibo"] = OGuion(d.Recibo);
            f["hace_constar"] =
                "Que, de acuerdo con el padrón de contribuyentes del impuesto predial, el predio descrito no presenta "
                + $"adeudos del impuesto predial ni de derechos municipales al día {FechaLarga(local)}.";
            f["periodos"] = new JsonArray([.. d.Ejercicios.Select(e => (JsonNode)new JsonObject
            {
                ["ejercicio"] = e.Ejercicio.ToString(CultureInfo.InvariantCulture),
                ["bimestres"] = e.Bimestres,
                ["importe"] = Pesos(e.Importe),
                ["pagado"] = Pesos(e.Pagado),
                ["saldo"] = Pesos(e.Saldo),
            })]);
            return f;
        }
        var v = d.Valuar(local.Year);
        // Componentes de la clave (0001_schema: 2+3+4+2+3+3+2+2+1 = 22).
        (string Nombre, int Desde, int Largo)[] partes =
            [("Z.CAT", 0, 2), ("MPIO", 2, 3), ("LOC", 5, 4), ("REG", 9, 2), ("MANZ", 11, 3), ("LOTE", 14, 3), ("NIV", 17, 2), ("DEPTO", 19, 2), ("D.V.", 21, 1)];
        f["clave"] = new JsonArray([.. partes.Select(p => (JsonNode)new JsonArray(
            p.Nombre, clave.Length >= p.Desde + p.Largo ? clave.Substring(p.Desde, p.Largo) : ""))]);
        f["motivo"] = "Actualización de la información catastral, a instancia del propietario";
        f["apellido_paterno"] = OGuion(d.ApellidoPaterno).ToUpperInvariant();
        f["apellido_materno"] = OGuion(d.ApellidoMaterno).ToUpperInvariant();
        f["nombres"] = d.Nombres.ToUpperInvariant();
        f["destino"] = PrimeraMayuscula(d.Uso);
        f["calle"] = calle.Length == 0 ? "—" : calle;
        f["colonia"] = OGuion(d.Colonia);
        f["codigo_postal"] = OGuion(d.CodigoPostal);
        f["tipo_predio"] = PrimeraMayuscula(d.TipoPredio);
        f["tipo_suelo"] = d.TipoSuelo is { } ts ? PrimeraMayuscula(ts) : $"No aplica ({d.TipoPredio.Replace('_', ' ')})";
        f["tipo_avaluo"] = v.Provisional ? "Provisional" : "Catastral";
        f["coeficientes"] = d.Coeficientes.Count == 0
            ? "Sin méritos ni deméritos registrados"
            : string.Join(" · ", d.Coeficientes.Select(c => $"{EtiquetasCaptura.Causa(c.Causa)} {Dos(c.Factor)}"));
        f["construcciones"] = new JsonArray([.. d.Construcciones.Select(c => (JsonNode)new JsonObject
        {
            ["tipo"] = c.Tipologia,
            ["estado"] = EtiquetasCaptura.Conservacion(c.Estado),
            ["terminacion"] = EtiquetasCaptura.Terminacion(c.Terminacion),
            ["anio"] = c.Anio.ToString(CultureInfo.InvariantCulture),
            ["demerito"] = Dos(DemeritoConstruccion.Factor(c, local.Year)),
            ["area"] = $"{Dos(c.AreaM2)} m²",
        })]);
        f["valor_terreno"] = v.Terreno.ToString();
        f["valor_construcciones"] = v.Construcciones.ToString();
        f["valor_total"] = v.Total.ToString();
        f["fundamento"] =
            $"Ley de Catastro del Estado de Veracruz, Arts. 5 fracc. XXVII, 6 inciso q y 24. Valor determinado desde el {local.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}.";
        return f;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "documento emitido {Folio} (trámite {Tramite})")]
    private static partial void Emitido(ILogger log, string folio, long tramite);
}

/// <summary>Trabajo <c>emitir_documento</c>: lo encola la firma del Director o, en la constancia sin adeudo, el pago (#1068).</summary>
public sealed class ManejadorEmitirDocumento(EmisorDocumentos emisor) : IManejadorTrabajo
{
    public string Tipo => "emitir_documento";

    public Task Ejecutar(Trabajo trabajo, CancellationToken ct) => emisor.Emitir(((EmitirDocumento)trabajo).TramiteId, ct);
}

/// <summary>
/// Trabajo <c>avisar_tramite</c>: correo al solicitante cuando su trámite cambia de estado. Solo folio y tipo;
/// el detalle se ve dentro del sistema. Sin correo verificado, o con la cuenta de baja o bloqueada (#770), no se manda nada.
/// </summary>
public sealed class ManejadorAvisarTramite(Npgsql.NpgsqlDataSource fuente, ICorreos correos, Configuracion config) : IManejadorTrabajo
{
    public string Tipo => "avisar_tramite";

    private sealed record Fila(string Folio, string Tipo, string Correo);

    public async Task Ejecutar(Trabajo trabajo, CancellationToken ct)
    {
        var a = (AvisarTramite)trabajo;
        await using var c = await fuente.OpenConnectionAsync(ct);
        var f = await Dapper.SqlMapper.QuerySingleOrDefaultAsync<Fila>(c, new Dapper.CommandDefinition(
            """
            SELECT t.folio, t.tipo::text AS tipo, u.correo::text AS correo
              FROM tramites.tramite t JOIN seguridad.usuario u ON u.usuario_id = t.solicitante_id
             WHERE t.tramite_id = @id AND u.correo_verificado_en IS NOT NULL AND u.estado NOT IN ('baja', 'bloqueada')
            """,
            new { id = a.TramiteId.Valor },
            cancellationToken: ct));
        if (f is null)
        {
            return;
        }
        var enlace = $"{config.UrlPublica}/mis-tramites/{f.Folio}";
        var tipo = EnumBd.Parse<TipoTramite>(f.Tipo);
        // #490: la orden por pagar de un alta ya pagada es la diferencia por superficie; se avisa distinto.
        var diferencia = a.Estado == EstadoTramite.PorPagar && tipo == TipoTramite.Alta
            && await Infra.Postgres.PgTx.DiferenciaDelAlta(c, null, a.TramiteId.Valor, ct) is not null;
        if (Correos.AvisoTramite(Correo.Nuevo(f.Correo), f.Folio, tipo, a.Estado, enlace, diferencia) is { } m)
        {
            await correos.Enviar(m, ct);
        }
    }
}
