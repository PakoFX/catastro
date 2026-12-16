using System.Globalization;
using System.Text.Json.Nodes;
using Catastro.Api.Dominio.Ordenes;
using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Catastro.Core.Ordenes;
using Catastro.Core.Puertos;

namespace Catastro.Api.Dominio.Catalogos;

public sealed record SolicitudManzana(
    long Objetivo, int Numero, double[][] Poligono, string Motivo,
    string? Region = null, string? TipoZona = null, string? NombreRegion = null);

/// <summary>RF-VAL-01: la orden de alta y Zonas y valores usan las mismas reglas de región y manzana.</summary>
public sealed class ServicioManzanas(Pg pg, IReloj reloj)
{
    public async Task<IReadOnlyList<RegionManzana>> Regiones(Contexto ctx, double lon, double lat, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        var regiones = await Regiones(tx, lon, lat, ct);
        await tx.Confirmar(ct);
        return regiones;
    }

    internal static Task<IReadOnlyList<RegionManzana>> Regiones(PgTx tx, double lon, double lat, CancellationToken ct)
    {
        if (!double.IsFinite(lon) || Math.Abs(lon) > 180)
        {
            throw new Validacion("lon", "Longitud fuera de rango");
        }
        if (!double.IsFinite(lat) || Math.Abs(lat) > 90)
        {
            throw new Validacion("lat", "Latitud fuera de rango");
        }
        return tx.RegionesParaManzana(lon, lat, ct);
    }

    public async Task<PropuestaValor> Proponer(Contexto ctx, SolicitudManzana solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(solicitud);
        var actor = ctx.ExigirRol(Rol.Gestor);
        await using var tx = await pg.Iniciar(ctx, ct);
        var id = await Proponer(tx, reloj, actor.UsuarioId, solicitud, ct);
        var propuesta = (await tx.PropuestasValor(null, id, ct)).Single();
        await tx.Confirmar(ct);
        return propuesta;
    }

    internal static async Task<long> Proponer(PgTx tx, IReloj reloj, UsuarioId usuario, SolicitudManzana solicitud, CancellationToken ct, long? ot = null, string? lote = null)
    {
        var motivo = ServicioValores.MotivoPropuesta(solicitud.Motivo);
        var poligono = ServicioOrdenes.Poligono(solicitud.Poligono ?? []);
        var (datos, descripcion) = await DatosRegion(tx, solicitud, poligono, ct);
        if (!await tx.ManzanaValidaEnMunicipio(poligono, lote, ct))
        {
            throw new Validacion("poligono", lote is null ? "La manzana sale del municipio" : "La manzana debe quedar dentro del municipio y cubrir el lote completo");
        }
        if (ot is not null)
        {
            datos["ot_id"] = ot.Value;
            descripcion += $" · orden {ot}";
        }
        var json = datos.ToJsonString();
        if (solicitud.Region == "nueva" && await tx.PropuestaIgualPendiente("manzana", json, ct))
        {
            throw new Conflicto("Ya hay una propuesta igual esperando al Director");
        }
        return await tx.CrearPropuestaValor("manzana", json, descripcion, motivo, reloj.Hoy(), usuario, ct);
    }

    private static async Task<(JsonObject Datos, string Descripcion)> DatosRegion(PgTx tx, SolicitudManzana solicitud, string poligono, CancellationToken ct)
    {
        var region = solicitud.Region ?? "existente";
        if (region is "existente" or "ampliar")
        {
            var nombre = await tx.NombreObjetivoValor("manzana", solicitud.Objetivo, ct) ?? throw new Validacion("objetivo", "Elige una región");
            return await DatosManzana(tx, solicitud.Objetivo, nombre, solicitud.Numero, poligono, region, ct);
        }
        if (region != "nueva")
        {
            throw new Validacion("region", "Elige existente, ampliar o nueva");
        }
        if (solicitud.TipoZona is not ("urbana" or "suburbana" or "rural"))
        {
            throw new Validacion("tipo_zona", "Elige urbana, suburbana o rural");
        }
        var nombreRegion = string.IsNullOrWhiteSpace(solicitud.NombreRegion) ? null : solicitud.NombreRegion.Trim();
        if (nombreRegion?.Length > 120)
        {
            throw new Validacion("nombre_region", "Escribe un nombre de hasta 120 caracteres");
        }
        if (await tx.MotivoNoRegion(null, poligono, ct) is { } motivo)
        {
            throw new Validacion("poligono", motivo);
        }
        var zona = await tx.ZonaDeRegion(solicitud.Objetivo, ct) ?? throw new Validacion("objetivo", "Elige una región");
        var datos = new JsonObject
        {
            ["numero"] = "001",
            ["geojson"] = poligono,
            ["region_nueva"] = new JsonObject { ["zona"] = zona, ["tipo_zona"] = solicitud.TipoZona, ["nombre"] = nombreRegion },
        };
        var descripcion = $"Manzana 001 en una región nueva de la zona {zona} ({solicitud.TipoZona})";
        return (datos, nombreRegion is null ? descripcion : $"{descripcion} «{nombreRegion}»");
    }

    internal static async Task<(JsonObject Datos, string Descripcion)> DatosManzana(PgTx tx, long region, string nombre, int? numero, string geojson, string? accionRegion, CancellationToken ct)
    {
        if (numero is not (>= 1 and <= 999))
        {
            throw new Validacion("numero", "Escribe un número de 1 a 999");
        }
        var codigo = numero.Value.ToString("000", CultureInfo.InvariantCulture);
        const string fuera = "La manzana sale de su región";
        var ampliar = accionRegion == "ampliar";
        if (ampliar && await tx.MotivoNoRegion(region, geojson, ct) is { } motivo)
        {
            throw new Validacion("poligono", motivo);
        }
        if (await tx.MotivoNoManzana(region, codigo, geojson, ct) is { } no && !(ampliar && no == fuera))
        {
            throw new Validacion("poligono", accionRegion == "existente" && no == fuera
                ? "La manzana sale de su región: elige «Ampliar la región» o «Región nueva»"
                : no);
        }
        if (await tx.NumeroManzanaPendiente(region, codigo, ct))
        {
            throw new Conflicto("Ya hay una propuesta pendiente con ese número de manzana en la región");
        }
        var datos = new JsonObject { ["region_id"] = region, ["numero"] = codigo, ["geojson"] = geojson };
        var descripcion = $"Manzana {codigo} en {nombre}";
        if (ampliar)
        {
            datos["ampliar"] = true;
            descripcion += " · amplía la región";
        }
        return (datos, descripcion);
    }
}
