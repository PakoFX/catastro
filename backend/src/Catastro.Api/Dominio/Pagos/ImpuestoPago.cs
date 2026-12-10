using System.Text.Json.Nodes;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;

namespace Catastro.Api.Dominio.Pagos;

/// <summary>Una línea del desglose fiscal. Un importe nulo indica que el impuesto no aplica.</summary>
public sealed record ImpuestoPago(string Nombre, Dinero? Monto, string? Motivo)
{
    internal static IReadOnlyList<ImpuestoPago> DelTramite(TipoTramite tipo) =>
        [new("IVA", null, tipo == TipoTramite.Predial ? "impuesto predial" : "derecho municipal")];

    internal static JsonArray ParaPdf(TipoTramite tipo) =>
        new([.. DelTramite(tipo).Select(i => (JsonNode)new JsonObject
        {
            ["nombre"] = i.Nombre,
            ["monto"] = i.Monto?.ToString(),
            ["motivo"] = i.Motivo,
        })]);
}
