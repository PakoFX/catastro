using Catastro.Core;
using Catastro.Core.Catalogos;
using Catastro.Core.Tramites;
using Dapper;
using Requisito = Catastro.Core.Catalogos.Requisito;

namespace Catastro.Api.Infra.Postgres;

/// <summary><c>IRepoCatalogos</c>: escritura de días inhábiles, tipos de documento y requisitos (portado de infra/postgres/catalogos.rs).</summary>
public sealed partial class PgTx : IRepoCatalogos
{
    public async Task<bool> AgregarDiaInhabil(DiaInhabil d, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(d);
        return await Conexion.ExecuteAsync(Cmd(
            "INSERT INTO catalogo.dia_inhabil (fecha, motivo) VALUES (@fecha, @motivo) ON CONFLICT DO NOTHING",
            new { fecha = d.Fecha, motivo = d.Motivo },
            ct)) == 1;
    }

    public async Task<IReadOnlyList<DateOnly>> AgregarDiasInhabiles(IReadOnlyList<DiaInhabil> dias, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dias);
        return [.. await Conexion.QueryAsync<DateOnly>(Cmd(
            """
            INSERT INTO catalogo.dia_inhabil (fecha, motivo)
            SELECT fecha, motivo FROM unnest(@fechas::date[], @motivos::text[]) AS v(fecha, motivo)
            ON CONFLICT DO NOTHING
            RETURNING fecha
            """,
            new { fechas = dias.Select(d => d.Fecha).ToArray(), motivos = dias.Select(d => d.Motivo).ToArray() },
            ct))];
    }

    public async Task<bool> QuitarDiaInhabil(DateOnly fecha, CancellationToken ct = default) =>
        await Conexion.ExecuteAsync(Cmd("DELETE FROM catalogo.dia_inhabil WHERE fecha = @fecha", new { fecha }, ct)) == 1;

    public async Task<bool> NombreDeDocumentoUsado(TipoDocumento t, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(t);
        return await Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT EXISTS (SELECT 1 FROM catalogo.tipo_documento WHERE lower(nombre) = lower(@nombre) AND clave <> @clave)",
            new { nombre = t.Nombre, clave = t.Clave },
            ct));
    }

    private static object ArgsTipoDocumento(TipoDocumento t) => new
    {
        clave = t.Clave,
        nombre = t.Nombre,
        aplica = EnumBd.Texto(t.AplicaA),
        ambos = t.RequiereAmbosLados,
        validador = t.Validador is { } v ? EnumBd.Texto(v) : null,
        vigencia = t.VigenciaDias,
    };

    public async Task<bool> CrearTipoDocumento(TipoDocumento t, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(t);
        return await Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO catalogo.tipo_documento (clave, nombre, aplica_a, requiere_ambos_lados, validador, vigencia_dias)
            VALUES (@clave, @nombre, @aplica::text::catalogo.aplica_a, @ambos, @validador, @vigencia) ON CONFLICT (clave) DO NOTHING
            """,
            ArgsTipoDocumento(t),
            ct)) == 1;
    }

    public async Task<bool> EditarTipoDocumento(TipoDocumento t, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(t);
        return await Conexion.ExecuteAsync(Cmd(
            """
            UPDATE catalogo.tipo_documento
               SET nombre = @nombre, aplica_a = @aplica::text::catalogo.aplica_a, requiere_ambos_lados = @ambos,
                   validador = @validador, vigencia_dias = @vigencia
             WHERE clave = @clave
            """,
            ArgsTipoDocumento(t),
            ct)) == 1;
    }

    public async Task<bool> GuardarRequisitoTramite(Requisito r, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(r);
        return await Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO catalogo.requisito_tramite (tipo_tramite, tipo_documento_id, tipo_persona, obligatorio, condicion)
            SELECT @tipo::text::catalogo.tipo_tramite, tipo_documento_id, @persona::text::catalogo.tipo_persona, @obligatorio, @condicion
              FROM catalogo.tipo_documento WHERE clave = @documento AND NOT consulta_sistema
            ON CONFLICT (tipo_tramite, tipo_documento_id) DO UPDATE
               SET tipo_persona = EXCLUDED.tipo_persona, obligatorio = EXCLUDED.obligatorio, condicion = EXCLUDED.condicion
            """,
            new
            {
                tipo = EnumBd.Texto(r.TipoTramite),
                documento = r.Documento,
                persona = r.TipoPersona is { } p ? EnumBd.Texto(p) : null,
                obligatorio = r.Obligatorio,
                condicion = r.Condicion,
            },
            ct)) == 1;
    }

    public async Task<bool> QuitarRequisitoTramite(TipoTramite tipo, string documento, CancellationToken ct = default) =>
        await Conexion.ExecuteAsync(Cmd(
            """
            DELETE FROM catalogo.requisito_tramite
             WHERE tipo_tramite = @tipo::text::catalogo.tipo_tramite
               AND tipo_documento_id = (SELECT tipo_documento_id FROM catalogo.tipo_documento WHERE clave = @documento)
            """,
            new { tipo = EnumBd.Texto(tipo), documento },
            ct)) == 1;
}
