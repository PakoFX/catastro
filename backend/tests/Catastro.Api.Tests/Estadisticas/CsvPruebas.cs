using Catastro.Api.Dominio.Estadisticas;
using Catastro.Core.Estadisticas;

namespace Catastro.Api.Tests.Estadisticas;

// Portadas de crates/api/src/dominio/estadisticas/mod.rs (#[cfg(test)]).
public class CsvPruebas
{
    [Fact]
    public void Rf_Est_03_CsvEscapaYTraeLosNueve()
    {
        var r = ReporteServicios.Nuevo(
            [new CoberturaColonia(null, "Centro, \"Viejo\"", new Cobertura(2, [1, 2, 0, 0, 0, 0, 0, 0, 0]))],
            []);
        var lineas = ServicioEstadisticas.Csv(r).Split("\r\n");
        Assert.Equal(11, lineas[0].Split(',').Length);
        Assert.Equal("\"Centro, \"\"Viejo\"\"\",2,50.0,100.0,0.0,0.0,0.0,0.0,0.0,0.0,0.0", lineas[1]);
    }
}
