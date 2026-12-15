using Catastro.Api.Dominio.Tramites;
using Catastro.Core;
using Catastro.Core.Tramites;

namespace Catastro.Api.Tests.Tramites;

/// <summary>#677 (RF-TRA-03): el acuse dice el trámite con su nombre, también en el alta y los movimientos.</summary>
public class AcuseFormatoPruebas
{
    [Theory]
    [InlineData(TipoTramite.Cedula, "Cédula catastral")]
    [InlineData(TipoTramite.NoAdeudo, "Constancia de no adeudo")]
    [InlineData(TipoTramite.Alta, "Alta de predio")]
    [InlineData(TipoTramite.CambioPropietario, "Cambio de propietario")]
    [InlineData(TipoTramite.Fusion, "Fusión de predios")]
    [InlineData(TipoTramite.Subdivision, "Subdivisión de predio")]
    [InlineData(TipoTramite.Baja, "Baja de predio")]
    public void Rf_Tra_03_ElAcuseDiceElNombreDelTramite(TipoTramite tipo, string nombre)
    {
        var datos = new DatosAcuse(
            new TramiteId(1), "CAT-2026-000001", tipo, new DateTimeOffset(2026, 12, 11, 18, 0, 0, TimeSpan.Zero), new DateOnly(2027, 1, 15),
            null, null, null, null, "DEMO CIU", "DEMO CIU", null);
        var formato = EmisorAcuses.Formato(datos,
            [new("plano", "Plano", true, null), new("croquis", "Croquis", false, null)],
            "ACU-CAT-2026-000001", "https://ejemplo/verificar", "kid",
            [new(new DocumentoId(1), "croquis", EstadoDocumento.Pendiente, "application/pdf", 200, null, DateTimeOffset.UnixEpoch)]);
        Assert.Equal("Sin anexar", formato["requisitos"]![0]!["estado"]!.GetValue<string>());
        Assert.Equal("Anexado, sin enviar", formato["requisitos"]![1]!["estado"]!.GetValue<string>());
        Assert.Equal(nombre, formato["tipo"]!.GetValue<string>());
        Assert.Equal("Sin clave asignada", formato["clave"]!.GetValue<string>()); // el alta todavía no tiene clave
    }
}
