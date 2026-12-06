using Catastro.Core;
using Catastro.Core.Predios;
using Catastro.Core.Tramites;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary>
/// <c>IRepoHistorialPredio</c> (RF-MOV-12): dueños y movimientos de un predio por <c>padron.duenos_predio</c> y
/// <c>padron.movimientos_predio</c> (0050). Son SECURITY DEFINER: se llaman solo con un predio que la sesión ya vio
/// por RLS (<see cref="PredioDeRecibos"/>).
/// </summary>
public sealed partial class PgTx : IRepoHistorialPredio
{
    private sealed class FilaDueno
    {
        public string? Nombres { get; init; }
        public string? ApellidoPaterno { get; init; }
        public string? ApellidoMaterno { get; init; }
        public string? RazonSocial { get; init; }
        public decimal Porcentaje { get; init; }
        public DateOnly Desde { get; init; }
        public DateOnly? Hasta { get; init; }
        public string? Folio { get; init; }
        public bool EsQuienConsulta { get; init; }
        public bool TramitePropio { get; init; }

        public DuenoHistorial Dominio() =>
            new(Nombres, ApellidoPaterno, ApellidoMaterno, RazonSocial, Porcentaje, Desde, Hasta, Folio, EsQuienConsulta, TramitePropio);
    }

    private sealed class FilaMovimiento
    {
        public string Tipo { get; init; } = "";
        public string Estado { get; init; } = "";
        public string Rol { get; init; } = "";
        public DateTimeOffset SolicitadoEn { get; init; }
        public DateTimeOffset? ResueltoEn { get; init; }
        public string Folio { get; init; } = "";
        public bool TramitePropio { get; init; }

        public MovimientoHistorial Dominio() =>
            new(EnumBd.Parse<TipoTramite>(Tipo), EnumBd.Parse<EstadoTramite>(Estado), Rol, SolicitadoEn, ResueltoEn, Folio, TramitePropio);
    }

    public async Task<IReadOnlyList<DuenoHistorial>> DuenosPredio(PredioId predio, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaDueno>(Cmd("SELECT * FROM padron.duenos_predio(@predio)", new { predio = predio.Valor }, ct)))
            .Select(f => f.Dominio())];

    public async Task<IReadOnlyList<MovimientoHistorial>> MovimientosPredio(PredioId predio, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaMovimiento>(Cmd("SELECT * FROM padron.movimientos_predio(@predio)", new { predio = predio.Valor }, ct)))
            .Select(f => f.Dominio())];
}
