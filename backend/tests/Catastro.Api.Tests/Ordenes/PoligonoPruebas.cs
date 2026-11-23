using Catastro.Api.Dominio.Ordenes;
using Catastro.Core;

namespace Catastro.Api.Tests.Ordenes;

// Portadas de crates/api/src/dominio/ordenes/servicio.rs (#[cfg(test)]).
public class PoligonoPruebas
{
    [Fact]
    public void Rf_Edi_02_PoligonoCierraElAnillo()
    {
        var g = ServicioOrdenes.Poligono([[-94.45, 18.14], [-94.44, 18.14], [-94.44, 18.15]]);
        Assert.Equal("""{"coordinates":[[[-94.45,18.14],[-94.44,18.14],[-94.44,18.15],[-94.45,18.14]]],"type":"Polygon"}""", g);
        Assert.Throws<Validacion>(() => ServicioOrdenes.Poligono([[-94.45, 18.14], [-94.44, 18.14]]));
        Assert.Throws<Validacion>(() => ServicioOrdenes.Poligono([[-94.45, 18.14], [-94.44, 98.0], [-94.44, 18.15]]));
        Assert.Throws<Validacion>(() => ServicioOrdenes.Poligono([[double.NaN, 18.14], [-94.44, 18.14], [-94.44, 18.15]]));
    }
}
