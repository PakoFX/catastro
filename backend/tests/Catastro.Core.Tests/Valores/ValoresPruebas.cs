using System.Text.Json;
using Catastro.Core.Valores;

namespace Catastro.Core.Tests.Valores;

// Portadas 1 a 1 de crates/core/src/valores/*.rs: mismos casos, mismos resultados.
public class DineroPruebas
{
    private static Dinero D(string s) => Dinero.Parse(s);

    [Fact]
    public void ImporteConLetra()
    {
        static string L(long c) => Dinero.DesdeCentavos(c).ConLetra();
        Assert.Equal("NOVECIENTOS SESENTA Y NUEVE PESOS 98/100 M.N.", L(96998));
        Assert.Equal("UN PESO 00/100 M.N.", L(100));
        Assert.Equal("CERO PESOS 05/100 M.N.", L(5));
        Assert.Equal("CIEN PESOS 00/100 M.N.", L(10000));
        Assert.Equal("CIENTO UN PESOS 00/100 M.N.", L(10100));
        Assert.Equal("DOS MIL CIEN PESOS 00/100 M.N.", L(210_000));
        Assert.Equal("MIL QUINIENTOS TREINTA Y CUATRO PESOS 50/100 M.N.", L(153_450));
        Assert.Equal("VEINTIÚN MIL PESOS 00/100 M.N.", L(2_100_000));
        Assert.Equal("UN MILLÓN DE PESOS 00/100 M.N.", L(100_000_000));
        Assert.Equal(
            "DOS MILLONES TRESCIENTOS CUARENTA Y CINCO MIL SEISCIENTOS SETENTA Y OCHO PESOS 90/100 M.N.",
            L(234_567_890));
    }

    [Fact]
    public void RechazaNegativosYFraccionesDeCentavo()
    {
        Assert.Equal(MotivoDinero.Negativo, Assert.Throws<ErrorDinero>(() => Dinero.Nuevo(-0.01m)).Motivo);
        Assert.Equal(MotivoDinero.FraccionDeCentavo, Assert.Throws<ErrorDinero>(() => Dinero.Nuevo(1.005m)).Motivo);
        Dinero.Nuevo(969.98m);
        Dinero.Nuevo(10.500m); // ceros a la derecha no son fracción de centavo
    }

    [Fact]
    public void SumaExactaDondeDoubleFalla()
    {
        Assert.NotEqual(0.3, 0.1 + 0.2);
        Assert.Equal(D("0.30"), Dinero.Sumar([D("0.10"), D("0.20")]));
    }

    [Fact]
    public void MultiplicarRedondeaMedioHaciaArriba()
    {
        // 125.50 m² × $33.33/m² = 4182.915 -> 4182.92
        Assert.Equal(D("4182.92"), D("33.33").Multiplicar(125.50m));
    }

    [Fact]
    public void CentavosIdaYVuelta()
    {
        var d = D("969.98");
        Assert.Equal(96_998, d.Centavos);
        Assert.Equal(d, Dinero.DesdeCentavos(96_998));
    }

    [Fact]
    public void FormatoEsMx()
    {
        Assert.Equal("$969.98", D("969.98").ToString());
        Assert.Equal("$1,234,567.50", D("1234567.5").ToString());
        Assert.Equal("$0.00", Dinero.Cero.ToString());
    }

    [Fact]
    public void JsonComoTextoYValidaAlDeserializar()
    {
        Assert.Equal("\"200.00\"", JsonSerializer.Serialize(D("200.00")));
        Assert.Equal("\"0.00\"", JsonSerializer.Serialize(Dinero.Nuevo(0m)));
        Assert.Equal("\"7.00\"", JsonSerializer.Serialize(D("7")));
        Assert.ThrowsAny<ErrorValor>(() => JsonSerializer.Deserialize<Dinero>("\"-5\""));
        Assert.ThrowsAny<ErrorValor>(() => JsonSerializer.Deserialize<Dinero>("\"1.001\""));
    }
}

public class CurpPruebas
{
    // CURP públicas de expresidentes: su dígito verificador es real.
    [Fact]
    public void AceptaCurpsReales()
    {
        foreach (var c in new[] { "LOOA531113HTCPBN07", "PXNE660720HMCXTN06", "cahf620818hmnlnl09" })
        {
            Curp.Nueva(c);
        }
        var curp = Curp.Nueva("LOOA531113HTCPBN07");
        Assert.Equal(new DateOnly(1953, 11, 13), curp.FechaNacimiento);
        Assert.Equal(Sexo.Hombre, curp.Sexo);
    }

    [Theory]
    [InlineData("LOOA531113HTCPBN08")] // dígito verificador
    [InlineData("LOOA531131HTCPBN07")] // fecha inexistente
    [InlineData("LOOA531113HZZPBN07")] // entidad inexistente
    [InlineData("LOOA531113")] // longitud
    public void RechazaLoQueNoEsCurp(string c) => Assert.Throws<ErrorValor>(() => Curp.Nueva(c));

    [Fact]
    public void CompletarCalculaElDigito()
    {
        Assert.Equal("LOOA531113HTCPBN07", Curp.Completar("looa531113htcpbn0").Valor);
        Assert.Throws<ErrorValor>(() => Curp.Completar("LOOA531113HTCPBN"));
    }
}

public class RfcPruebas
{
    [Fact]
    public void FisicaYMoral()
    {
        Assert.False(Rfc.Nuevo("GODE561231GR8").EsPersonaMoral);
        Assert.True(Rfc.Nuevo("ABC990101AB1").EsPersonaMoral);
        Rfc.Nuevo("ÑAB990101AB1"); // la Ñ es válida
    }

    [Theory]
    [InlineData("GODE561331GR8")] // mes 13
    [InlineData("GOD1561231GR8")]
    [InlineData("GODE56123")]
    public void RechazaFormatoYFecha(string r) => Assert.Throws<ErrorValor>(() => Rfc.Nuevo(r));
}

public class ClaveCatastralPruebas
{
    private static PartesClave Partes() => new("01", "040", "0001", "01", "001", "001", "00", "00");

    [Fact]
    public void ComponerYValidarIdaYVuelta()
    {
        var c = ClaveCatastral.Componer(Partes());
        Assert.Equal(22, c.Valor.Length);
        Assert.Equal(c, ClaveCatastral.Nueva(c.Valor));
    }

    [Fact]
    public void RechazaDigitoYFormato()
    {
        var c = ClaveCatastral.Componer(Partes());
        var mala = c.Valor[..21] + (c.Valor.EndsWith('9') ? '0' : '9');
        Assert.Throws<ErrorValor>(() => ClaveCatastral.Nueva(mala));
        Assert.Throws<ErrorValor>(() => ClaveCatastral.Nueva("123"));
        Assert.Throws<ErrorValor>(() => ClaveCatastral.Componer(Partes() with { Lote = "1" }));
    }
}

public class ContactoPruebas
{
    [Fact]
    public void Rf_Cta_17_CorreoEnmascaradoConservaInicialYDominio()
    {
        Assert.Equal("a***@correo.mx", Correo.Nuevo("Ana.Perez@Correo.MX").Enmascarado());
        Assert.Equal("ñ***@correo.mx", Correo.Nuevo("ñ@correo.mx").Enmascarado());
    }

    [Fact]
    public void CorreoNormaliza() =>
        Assert.Equal("ana.perez@correo.mx", Correo.Nuevo(" Ana.Perez@Correo.MX ").Valor);

    [Theory]
    [InlineData("ana")]
    [InlineData("ana@")]
    [InlineData("@correo.mx")]
    [InlineData("ana@correo")]
    [InlineData("ana@@correo.mx")]
    [InlineData("a na@correo.mx")]
    [InlineData("ana@correo..mx")]
    public void CorreoRechaza(string malo) => Assert.Throws<ErrorValor>(() => Correo.Nuevo(malo));

    [Theory]
    [InlineData("2291234567")]
    [InlineData("229 123 4567")]
    [InlineData("+52 229-123-4567")]
    [InlineData("522291234567")]
    public void CelularNormalizaAMas52(string bueno) => Assert.Equal("+522291234567", Celular.Nuevo(bueno).Valor);

    [Fact]
    public void CelularRechaza()
    {
        Assert.Throws<ErrorValor>(() => Celular.Nuevo("12345"));
        Assert.Throws<ErrorValor>(() => Celular.Nuevo("+1 229 123 4567"));
    }

    [Fact]
    public void ContrasenaLongitudYTextoOculto()
    {
        Assert.Throws<ErrorValor>(() => Contrasena.Nueva("corta"));
        var c = Contrasena.Nueva("ñandú-catastro-2026");
        Assert.Equal("Contrasena(***)", c.ToString());
        Assert.Equal("ñandú-catastro-2026", c.Exponer());
    }

    /// <summary>#623: al elegirla no puede ser un solo carácter; al entrar sí se acepta, por quien ya la tenga.</summary>
    [Theory]
    [InlineData("aaaaaaaaaaaa")]
    [InlineData("            ")]
    public void ContrasenaElegidaNoRepiteUnSoloCaracter(string texto)
    {
        Assert.Throws<ErrorValor>(() => Contrasena.Elegida(texto));
        Assert.Equal(texto, Contrasena.Nueva(texto).Exponer());
    }

    /// <summary>#623: nombres que no se pueden guardar.</summary>
    [Theory]
    [InlineData("\u200B")]
    [InlineData("\u3164")]
    [InlineData("ana\nluisa")]
    [InlineData("ana\u0007")]
    [InlineData("---")]
    public void NombreRechazaLoOculto(string texto) => Assert.Throws<ErrorValor>(() => Nombre.Limpio(texto, Nombre.MaximoPersona));

    [Fact]
    public void NombreSeLimpiaYTieneTope()
    {
        Assert.Equal("MARÍA DE LOS Á. O'BRIEN-PEÑA", Nombre.Limpio("  maría  de los á. o'brien-peña ", Nombre.MaximoPersona));
        Assert.Equal("", Nombre.Limpio(null, Nombre.MaximoPersona));
        Assert.Throws<ErrorValor>(() => Nombre.Limpio(new string('a', 101), Nombre.MaximoPersona));
        Assert.Throws<ErrorValor>(() => Celular.Nuevo("0000000000"));
    }

    [Fact]
    public void ValoresDesdeJsonValidan()
    {
        Assert.Equal("LOOA531113HTCPBN07", JsonSerializer.Deserialize<Curp>("\"looa531113htcpbn07\"")!.Valor);
        Assert.Throws<ErrorValor>(() => JsonSerializer.Deserialize<Curp>("\"LOOA531113HTCPBN08\""));
        Assert.Equal("\"ana@correo.mx\"", JsonSerializer.Serialize(Correo.Nuevo("Ana@Correo.mx")));
    }
}
