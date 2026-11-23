using System.Globalization;
using Catastro.Core.Recibos;

namespace Catastro.Core.Tests.Recibos;

// Portadas de crates/core/src/recibos.rs.
public class RecibosPruebas
{
    private const string Encabezado =
        "cuenta,periodo_inicio,periodo_fin,fecha_emision,fecha_limite,consumo,importe,estado,pagado_en";

    private static DateOnly D(string s) => DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Fact]
    public void Rf_42_LeeElConvenioYRechazaPorFila()
    {
        var csv = $"﻿{Encabezado}\n"
            + "451200987731,2026-09-15,2026-11-15,2026-11-16,2026-11-30,412,689.50,pendiente,\n"
            + "\n"
            + "451200987731,2026-07-15,2026-09-15,2026-09-16,2026-09-30,,842.00,pagado,2026-09-20\n"
            + "451200987731,2026-07-15,2026-07-01,2026-09-16,2026-09-30,1,1.00,pendiente,\n"
            + "451200987731,2026-07-15,2026-09-15,2026-09-16,2026-09-30,1,1.00,pagado,\n"
            + "451200987731,x,2026-09-15\n";
        var (filas, rechazos) = ReglasRecibos.LeerConvenio(csv);
        Assert.Equal(2, filas.Count);
        Assert.Equal(2, filas[0].Linea);
        Assert.Equal("689.50", filas[0].Datos.Importe.ComoDecimal.ToString(CultureInfo.InvariantCulture));
        Assert.Equal(D("2026-11-16"), filas[0].Datos.PeriodoFin);
        Assert.Null(filas[1].Datos.Consumo);
        Assert.Equal(D("2026-09-20"), filas[1].Datos.PagadoEn);
        Assert.Equal([5, 6, 7], rechazos.Select(r => r.Linea));
        Assert.Contains("periodo_fin", rechazos[0].Motivo, StringComparison.Ordinal);
        Assert.Contains("pagado_en", rechazos[1].Motivo, StringComparison.Ordinal);
        Assert.Contains("9 columnas", rechazos[2].Motivo, StringComparison.Ordinal);
    }

    [Fact]
    public void Rf_42_EncabezadoDistintoRechazaElArchivo()
    {
        Assert.Throws<Validacion>(() => ReglasRecibos.LeerConvenio("cuenta,importe\n1,2"));
        Assert.Throws<Validacion>(() => ReglasRecibos.LeerConvenio(""));
    }

    [Fact]
    public void Rf_40_PendienteVencidoSeMuestraVencido()
    {
        var hoy = D("2026-11-13");
        Assert.Equal(EstadoRecibo.Vencido, EstadoRecibo.Pendiente.Efectivo(D("2026-11-12"), hoy));
        Assert.Equal(EstadoRecibo.Pendiente, EstadoRecibo.Pendiente.Efectivo(hoy, hoy));
        Assert.Equal(EstadoRecibo.Pagado, EstadoRecibo.Pagado.Efectivo(D("2026-01-01"), hoy));
    }
}
