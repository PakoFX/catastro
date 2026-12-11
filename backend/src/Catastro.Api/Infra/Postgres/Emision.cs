using Catastro.Api.Dominio.Tramites;
using Catastro.Core;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary><c>IRepoEmision</c> sobre la transacción (portado de infra/postgres/emision.rs): datos y documento de un trámite.</summary>
public sealed partial class PgTx : IRepoEmision
{
    private sealed record FilaDocumentoTramite(string Folio, Guid UuidPublico, string PdfStorageKey, DateOnly? VigenteHasta, string Estado);

    public async Task<DocumentoTramite?> DocumentoDelTramite(TramiteId tramite, CancellationToken ct = default)
    {
        var d = await Conexion.QuerySingleOrDefaultAsync<FilaDocumentoTramite>(Cmd(
            """
            SELECT folio, uuid_publico, pdf_storage_key, vigente_hasta, tramites.estado_efectivo(d) AS estado
              FROM tramites.documento_emitido d
             WHERE tramite_id = @id AND tipo IN ('cedula', 'no_adeudo')
            """,
            new { id = tramite.Valor },
            ct));
        return d is null ? null : new DocumentoTramite(d.Folio, d.UuidPublico, d.PdfStorageKey, d.VigenteHasta, d.Estado);
    }

    private sealed record FilaEmision(
        string Folio,
        string Tipo,
        long? AutorizadoPor,
        long PredioId,
        string? Clave,
        string Nombres,
        string? ApellidoPaterno,
        string? ApellidoMaterno,
        string? Curp,
        string? CalleFrente,
        string? NumeroPostal,
        string? Colonia,
        string? CodigoPostal,
        string TipoPredio,
        string Uso,
        string? TipoSuelo,
        string TipoRegistro,
        decimal SuperficieM2,
        decimal? ValorSueloM2,
        bool ValorAutorizado,
        string? Recibo);

    private sealed record FilaConstruccion(string Tipologia, string EstadoConservacion, string TerminacionObra, short AnioConstruccion, decimal AreaM2, decimal? ValorM2);

    private sealed record FilaEjercicio(short Ejercicio, string Bimestres, decimal Importe, decimal Pagado, decimal Saldo);

    public async Task<DatosEmision?> DatosEmision(TramiteId tramite, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaEmision>(Cmd(
            """
            SELECT t.folio, t.tipo::text AS tipo, t.autorizado_por, p.predio_id, p.clave_catastral::text AS clave,
                   coalesce(pe.razon_social, pe.nombres) AS nombres, pe.apellido_paterno, pe.apellido_materno,
                   pe.curp::text AS curp, f.calle_frente, f.numero_postal, f.colonia, f.codigo_postal::text AS codigo_postal,
                   p.tipo_predio::text AS tipo_predio, p.uso::text AS uso, p.tipo_suelo::text AS tipo_suelo,
                   p.tipo_registro::text AS tipo_registro,
                   -- #430: manda el plano autorizado. Un departamento comparte el polígono del terreno: ahí, la escritura.
                   CASE WHEN p.nivel = '00' THEN coalesce(p.superficie_calc_m2, p.superficie_m2) ELSE p.superficie_m2 END AS superficie_m2,
                   f.valor_suelo_m2, f.valor_autorizado,
                   (SELECT r.folio FROM pagos.recibo_oficial r JOIN pagos.pago USING (pago_id)
                      JOIN pagos.orden_pago o USING (orden_pago_id)
                     WHERE o.tramite_id = t.tramite_id AND r.cancelado_en IS NULL
                     ORDER BY r.emitido_en DESC LIMIT 1) AS recibo
              FROM tramites.tramite t
              JOIN padron.persona pe ON pe.persona_id = t.titular_id
              JOIN LATERAL (SELECT predio_id FROM tramites.tramite_predio
                             WHERE tramite_id = t.tramite_id ORDER BY predio_id LIMIT 1) tp ON true
              JOIN cartografia.predio p ON p.predio_id = tp.predio_id
              -- LATERAL + LIMIT: la ficha se arma solo para este predio. Con un JOIN normal, RLS lleva al planificador a
              -- recorrer los 184 mil predios (más de 30 s: la firma del Director se cortaba con 408).
              JOIN LATERAL (SELECT v.calle_frente, v.numero_postal, v.colonia, v.codigo_postal, v.valor_suelo_m2, v.valor_autorizado
                              FROM cartografia.v_predio_ficha v WHERE v.predio_id = p.predio_id LIMIT 1) f ON true
             WHERE t.tramite_id = @id
            """,
            new { id = tramite.Valor },
            ct));
        if (f is null)
        {
            return null;
        }
        var coeficientes = (await Conexion.QueryAsync<(string, decimal)>(Cmd(
            """
            SELECT c.causa || ' ' || c.clave, c.factor
              FROM cartografia.predio_coeficiente pc JOIN catalogo.coeficiente c USING (coeficiente_id)
             WHERE pc.predio_id = @predio AND c.aplica_a = 'terreno' ORDER BY c.causa
            """,
            new { predio = f.PredioId },
            ct))).ToList();
        var construcciones = (await Conexion.QueryAsync<FilaConstruccion>(Cmd(
            """
            SELECT tc.descripcion || ' (' || tc.clave || ')' AS tipologia, c.estado_conservacion,
                   c.terminacion_obra, c.anio_construccion, c.area_m2, v.valor_m2
              FROM cartografia.construccion c
              JOIN catalogo.tipologia_construccion tc USING (tipologia_id)
              LEFT JOIN catalogo.valor_construccion v
                     ON v.tipologia_id = c.tipologia_id AND v.vigencia @> catalogo.hoy()
             WHERE c.predio_id = @predio AND c.vigente ORDER BY c.construccion_id
            """,
            new { predio = f.PredioId },
            ct)))
            .Select(c => new Construccion(c.Tipologia, c.EstadoConservacion, c.TerminacionObra, c.AnioConstruccion, c.AreaM2,
                c.ValorM2 is { } v ? Dinero.Nuevo(v) : null))
            .ToList();
        var ejercicios = (await Conexion.QueryAsync<FilaEjercicio>(Cmd(
            """
            SELECT ejercicio, min(periodo) || ' a ' || max(periodo) AS bimestres,
                   sum(importe_base + recargos - descuentos) AS importe, sum(pagado) AS pagado, sum(saldo) AS saldo
              FROM padron.historial_predial
             WHERE predio_id = @predio
               AND NOT padron.predial_prescrito(ejercicio, periodo)
             GROUP BY ejercicio ORDER BY ejercicio
            """,
            new { predio = f.PredioId },
            ct)))
            .Select(e => new EjercicioPredial(e.Ejercicio, e.Bimestres, e.Importe, e.Pagado, e.Saldo))
            .ToList();
        return new DatosEmision
        {
            TramiteId = tramite,
            TramiteFolio = f.Folio,
            Tipo = EnumBd.Parse<TipoTramite>(f.Tipo),
            AutorizadoPor = f.AutorizadoPor is { } a ? new UsuarioId(a) : null,
            PredioId = new PredioId(f.PredioId),
            Clave = f.Clave,
            Nombres = f.Nombres,
            ApellidoPaterno = f.ApellidoPaterno,
            ApellidoMaterno = f.ApellidoMaterno,
            Curp = f.Curp,
            Calle = f.CalleFrente,
            Numero = f.NumeroPostal,
            Colonia = f.Colonia,
            CodigoPostal = f.CodigoPostal,
            TipoPredio = f.TipoPredio,
            Uso = f.Uso,
            TipoSuelo = f.TipoSuelo,
            TipoRegistro = f.TipoRegistro,
            SuperficieM2 = f.SuperficieM2,
            ValorSueloM2 = f.ValorSueloM2 is { } vs ? Dinero.Nuevo(vs) : null,
            ValorAutorizado = f.ValorAutorizado,
            Coeficientes = coeficientes,
            Construcciones = construcciones,
            Ejercicios = ejercicios,
            Recibo = f.Recibo,
        };
    }

    private sealed record FilaKid(short LlaveId, string Kid);

    public async Task<IReadOnlyList<(short Id, string Kid)>> LlavesVigentes(UsuarioId usuario, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaKid>(Cmd(
            """
            SELECT llave_id, kid FROM seguridad.llave_firma
             WHERE titular_id = @u AND vigencia @> now() AND (revocada_en IS NULL OR revocada_en > now())
             ORDER BY lower(vigencia) DESC, llave_id DESC
            """,
            new { u = usuario.Valor },
            ct))).Select(f => (f.LlaveId, f.Kid))];

    private sealed record FilaLlave(short LlaveId, long TitularId);

    /// <summary>Llave vigente por su kid: (llave_id, titular).</summary>
    public async Task<(short Id, UsuarioId Titular)?> LlaveVigente(string kid, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaLlave>(Cmd(
            """
            SELECT llave_id, titular_id FROM seguridad.llave_firma
             WHERE kid = @kid AND vigencia @> now() AND (revocada_en IS NULL OR revocada_en > now())
            """,
            new { kid },
            ct));
        return f is null ? null : (f.LlaveId, new UsuarioId(f.TitularId));
    }

    /// <summary><c>CED-AAAA-nnnnnn</c> o <c>NAD-AAAA-nnnnnn</c>; un reintento deja hueco.</summary>
    public async Task<string> ReservarFolio(TipoTramite tipo, CancellationToken ct = default)
    {
        var (prefijo, secuencia) = tipo == TipoTramite.NoAdeudo
            ? ("NAD", "tramites.folio_no_adeudo_seq")
            : ("CED", "tramites.folio_cedula_seq");
        return await Conexion.ExecuteScalarAsync<string>(Cmd(
            """
            SELECT @prefijo || '-' || to_char(now() AT TIME ZONE 'America/Mexico_City', 'YYYY') || '-'
                   || lpad(nextval(@secuencia::text::regclass)::text, 6, '0')
            """,
            new { prefijo, secuencia },
            ct)) ?? throw new ErrorInfra("no se pudo reservar el folio");
    }

    /// <summary><c>false</c> si el trámite ya tenía documento (otra corrida ganó): no inserta nada.</summary>
    public async Task<bool> GuardarEmision(NuevaEmision e, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        // El trámite bloqueado: dos corridas se forman y la segunda ve la primera.
        await Conexion.ExecuteAsync(Cmd(
            "SELECT tramite_id FROM tramites.tramite WHERE tramite_id = @id FOR UPDATE", new { id = e.TramiteId.Valor }, ct));
        if (await DocumentoDelTramite(e.TramiteId, ct) is not null)
        {
            return false;
        }
        var documento = await Conexion.ExecuteScalarAsync<long>(Cmd(
            """
            INSERT INTO tramites.documento_emitido
                (uuid_publico, tipo, folio, tramite_id, predio_id, pdf_storage_key, pdf_sha256, carga_firmada, firma,
                 llave_id, firmado_por, emitido_en, vigente_hasta)
            VALUES (@uuid, @tipo::text::catalogo.tipo_documento_emitido, @folio, @tramite, @predio, @llave, @sha,
                    @carga::jsonb, @firma, @llaveId, @firmadoPor, @emitido, @vigente)
            RETURNING documento_emitido_id
            """,
            new
            {
                uuid = e.Uuid,
                tipo = e.Tipo.Texto(),
                folio = e.Folio,
                tramite = e.TramiteId.Valor,
                predio = e.PredioId.Valor,
                llave = e.PdfLlave,
                sha = e.PdfSha256,
                carga = e.Carga.Json(),
                firma = e.Firma,
                llaveId = e.LlaveId,
                firmadoPor = e.FirmadoPor.Valor,
                emitido = e.EmitidoEn,
                vigente = e.VigenteHasta,
            },
            ct));
        var datos = e.Datos.ToJsonString();
        if (e.Valuacion is { } v)
        {
            await Conexion.ExecuteAsync(Cmd(
                """
                INSERT INTO tramites.cedula_catastral
                    (codigo_verificacion, folio, tramite_id, predio_id, clave_catastral, tipo_valor, valor_terreno,
                     valor_construcciones, datos_formato, pdf_storage_key, pdf_sha256, firmada_por, fecha_emision,
                     fecha_vencimiento, documento_emitido_id)
                VALUES (@uuid, @folio, @tramite, @predio, @clave, @tipoValor, @terreno, @construcciones, @datos::jsonb,
                        @llave, @sha, @firmadoPor, @emitido, @vigente, @documento)
                """,
                new
                {
                    uuid = e.Uuid,
                    folio = e.Folio,
                    tramite = e.TramiteId.Valor,
                    predio = e.PredioId.Valor,
                    clave = e.Clave,
                    tipoValor = v.Provisional ? "provisional" : "catastral",
                    terreno = v.Terreno.ComoDecimal,
                    construcciones = v.Construcciones.ComoDecimal,
                    datos,
                    llave = e.PdfLlave,
                    sha = e.PdfSha256,
                    firmadoPor = e.FirmadoPor.Valor,
                    emitido = e.EmitidoEn,
                    vigente = e.VigenteHasta,
                    documento,
                },
                ct));
        }
        else
        {
            await Conexion.ExecuteAsync(Cmd(
                """
                INSERT INTO tramites.constancia_no_adeudo
                    (codigo_verificacion, folio, tramite_id, predio_id, periodos_verificados, pdf_storage_key,
                     pdf_sha256, fecha_emision, fecha_vencimiento, documento_emitido_id)
                VALUES (@uuid, @folio, @tramite, @predio, @datos::jsonb, @llave, @sha, @emitido, @vigente, @documento)
                """,
                new
                {
                    uuid = e.Uuid,
                    folio = e.Folio,
                    tramite = e.TramiteId.Valor,
                    predio = e.PredioId.Valor,
                    datos,
                    llave = e.PdfLlave,
                    sha = e.PdfSha256,
                    emitido = e.EmitidoEn,
                    vigente = e.VigenteHasta,
                    documento,
                },
                ct));
        }
        return true;
    }
}
