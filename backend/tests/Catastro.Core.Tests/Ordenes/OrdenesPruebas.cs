using Catastro.Core.Ordenes;
using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Ordenes;

// Portadas de crates/core/src/{ordenes,propiedad}.rs con los mismos casos.
public class OrdenesPruebas
{
    private static Actor A(long id, Rol rol) => new(new UsuarioId(id), new PersonaId(id), rol);

    private static OrdenTrabajo Ot(TipoTramite tipo = TipoTramite.Subdivision) => new()
    {
        Id = 1,
        TramiteId = new TramiteId(1),
        Tipo = tipo,
        Estado = EstadoOt.Abierta,
        AbiertaPor = new UsuarioId(10),
    };

    [Fact]
    public void Rf_Edi_CaminoFelizYRegreso()
    {
        var (edi, dir) = (A(20, Rol.Gestor), A(30, Rol.Director));
        var o = Ot();
        o.Aplicar(new EventoOt.Trazar(), edi, false);
        Assert.Equal((EstadoOt.EnTrazo, (UsuarioId?)new UsuarioId(20)), (o.Estado, o.EditorId));
        Assert.Throws<Conflicto>(() => o.Aplicar(new EventoOt.EnviarAAutorizacion(), edi, false)); // sin borrador
        o.Aplicar(new EventoOt.EnviarAAutorizacion(), edi, true);
        Assert.Throws<Validacion>(() => o.Aplicar(new EventoOt.Regresar(" "), dir, true));
        o.Aplicar(new EventoOt.Regresar("Cierra el polígono"), dir, true);
        Assert.Equal(EstadoOt.EnTrazo, o.Estado);
        o.Aplicar(new EventoOt.EnviarAAutorizacion(), edi, true);
        o.Aplicar(new EventoOt.Autorizar(), dir, true);
        Assert.Equal((EstadoOt.Cerrada, (UsuarioId?)new UsuarioId(30)), (o.Estado, o.AutorizadaPor));
    }

    [Fact]
    public void Rf_Edi_04_SeparacionDeFunciones()
    {
        var o = Ot();
        o.Aplicar(new EventoOt.Trazar(), A(20, Rol.Gestor), false);
        // Otro editor no toma una OT ajena; el Director no traza; el editor no autoriza.
        Assert.Throws<Prohibido>(() => o.Aplicar(new EventoOt.Trazar(), A(21, Rol.Gestor), false));
        Assert.ThrowsAny<ErrorDominio>(() => o.Aplicar(new EventoOt.Trazar(), A(30, Rol.Director), false));
        o.Aplicar(new EventoOt.EnviarAAutorizacion(), A(20, Rol.Gestor), true);
        Assert.ThrowsAny<ErrorDominio>(() => o.Aplicar(new EventoOt.Autorizar(), A(20, Rol.Gestor), true));
        // Un Director que trazó (mismo usuario) o abrió la OT no autoriza.
        Assert.Throws<SeparacionFunciones>(() => o.Aplicar(new EventoOt.Autorizar(), A(10, Rol.Director), true));
    }

    /// <summary>RF-ROL-02: todo lo autoriza DIR. Nadie autoriza lo que trazó o abrió.</summary>
    [Theory]
    [InlineData(TipoTramite.Alta)]
    [InlineData(TipoTramite.Fusion)]
    [InlineData(TipoTramite.Baja)]
    [InlineData(TipoTramite.CambioPropietario)]
    public void Rf_Rol_02_SoloElDirectorAutoriza(TipoTramite tipo)
    {
        const Rol si = Rol.Director, no = Rol.Administrador;
        var o = Ot(tipo);
        o.Aplicar(new EventoOt.Trazar(), A(20, Rol.Gestor), false);
        o.Aplicar(new EventoOt.EnviarAAutorizacion(), A(20, Rol.Gestor), true);
        Assert.Throws<Prohibido>(() => o.Aplicar(new EventoOt.Autorizar(), A(30, no), true));
        Assert.Throws<Prohibido>(() => o.Aplicar(new EventoOt.Regresar("x"), A(30, no), true));
        Assert.Throws<SeparacionFunciones>(() => o.Aplicar(new EventoOt.Autorizar(), A(20, si), true));
        Assert.Throws<SeparacionFunciones>(() => o.Aplicar(new EventoOt.Autorizar(), A(10, si), true));
        o.Aplicar(new EventoOt.Autorizar(), A(30, si), true);
        Assert.Equal(EstadoOt.Cerrada, o.Estado);
    }

    [Fact]
    public void Rf_Edi_03_ProblemaDelTrazo()
    {
        var v = new ValidacionTrazo(true, 1m, true, "001", null);
        Assert.True(v.EsValido);
        Assert.Null(v.Problema());
        v = v with { Traslape = "0104000010605800200007" };
        Assert.Equal("El trazo se encima con el predio 0104000010605800200007", v.Problema());
        v = v with { DentroMunicipio = false };
        Assert.Equal("El trazo queda fuera del límite municipal", v.Problema());
    }

    private static ValidacionTrazo Lote(long area) => new(true, area, true, "001", null);

    [Fact]
    public void Rf_Mov_04_LaSubdivisionCuadraConLaMadre()
    {
        var sub = TipoTramite.Subdivision;
        var v = ReglasOrdenes.Evaluar(sub, [Lote(100), Lote(100)], false, true, 200m);
        Assert.True(v.EsValida, v.Problema);
        Assert.True(v.Cuadra);
        v = ReglasOrdenes.Evaluar(sub, [Lote(100), Lote(90)], false, true, 200m);
        Assert.StartsWith("La suma de los lotes (190 m²)", v.Problema, StringComparison.Ordinal);
        // #1067: con el hueco medido en PostGIS, se dice cuánto falta cubrir de la madre; dentro de la tolerancia, pasa.
        v = ReglasOrdenes.Evaluar(sub, [Lote(100), Lote(90)], false, true, 200m, huecoM2: 10m);
        Assert.Equal("Los lotes dejan sin cubrir 10 m² del predio madre", v.Problema);
        Assert.True(ReglasOrdenes.Evaluar(sub, [Lote(100), Lote(100)], false, true, 200m, huecoM2: 0.5m).EsValida);
        v = ReglasOrdenes.Evaluar(sub, [Lote(200)], false, true, 200m);
        Assert.Equal("La subdivisión necesita al menos dos lotes", v.Problema);
        v = ReglasOrdenes.Evaluar(sub, [Lote(100), Lote(100)], true, true, 200m);
        Assert.Equal("Los lotes se enciman entre sí", v.Problema);
        var fuera = Lote(100) with { Manzana = null };
        v = ReglasOrdenes.Evaluar(sub, [Lote(100), fuera], false, false, 200m);
        Assert.Equal("Lote 2: El trazo no cae dentro de una manzana", v.Problema);
    }

    [Fact]
    public void Rf_Mov_03_AltaYFusionSonUnPoligono()
    {
        foreach (var tipo in new[] { TipoTramite.Alta, TipoTramite.Fusion })
        {
            var v = ReglasOrdenes.Evaluar(tipo, [Lote(150)], false, null, 200m);
            Assert.True(v.EsValida && v.Cuadra is null, "la diferencia con la escritura solo se informa");
            v = ReglasOrdenes.Evaluar(tipo, [Lote(100), Lote(100)], false, null, 200m);
            Assert.Equal("Traza un solo polígono", v.Problema);
            Assert.Equal("Traza el predio", ReglasOrdenes.Evaluar(tipo, [], false, null, 0m).Problema);
        }
    }

    private static OposicionPresentada Presentada(long id = 1) => new(id, "ANA", "No vendí", DateTimeOffset.UnixEpoch);

    private static Oposicion Oposicion(bool vencido, params OposicionPresentada[] presentadas) => new(new DateOnly(2026, 11, 20), vencido, 0, presentadas);

    /// <summary>#639: resolver una oposición no corta el plazo de los demás, y hacen falta todas a favor del comprador.</summary>
    [Fact]
    public void Rf_Mov_02_AutorizarEsperaElPlazoYLaControversia()
    {
        var e = Assert.Throws<Conflicto>(Oposicion(false).PermiteAutorizar);
        Assert.Contains("20/11/2026", e.Message, StringComparison.Ordinal);
        Oposicion(true).PermiteAutorizar();
        Assert.Throws<Conflicto>(Oposicion(true, Presentada()).PermiteAutorizar); // oposición sin resolver

        var comprador = Presentada().Resolver(AFavor.Comprador, "Escritura válida");
        e = Assert.Throws<Conflicto>(Oposicion(false, comprador).PermiteAutorizar); // el plazo sigue corriendo
        Assert.Contains("20/11/2026", e.Message, StringComparison.Ordinal);
        Oposicion(true, comprador).PermiteAutorizar();
        Assert.Throws<Conflicto>(Oposicion(true, comprador, Presentada(2)).PermiteAutorizar); // falta la otra
        Assert.Throws<Conflicto>(Oposicion(true, comprador, Presentada(2).Resolver(AFavor.Propietario, "Firma falsa")).PermiteAutorizar);
    }

    [Fact]
    public void Rf_Mov_02_SoloSeResuelveUnaOposicionPresentada()
    {
        Assert.Throws<Conflicto>(() => Oposicion(true).PorResolver(null));
        var o = Presentada();
        Assert.Throws<Validacion>(() => o.Resolver(AFavor.Comprador, "  ")); // sin motivo
        var resuelta = o.Resolver(AFavor.Comprador, "ok");
        Assert.Throws<Conflicto>(() => resuelta.Resolver(AFavor.Propietario, "otra vez"));

        Assert.Equal(1, Oposicion(false, o).PorResolver(null).Id);
        var dos = Oposicion(false, o, Presentada(2));
        Assert.Throws<Conflicto>(() => dos.PorResolver(null)); // hay que decir cuál
        Assert.Equal(2, dos.PorResolver(2).Id);
        Assert.Throws<Conflicto>(() => dos.PorResolver(99));
        Assert.Throws<Conflicto>(() => Oposicion(false, resuelta).PorResolver(1));
    }

    /// <summary>RF-MOV-04 (EVE-2): el lote de la clave tiene 3 dígitos; 1000 ya no se recorta a «100».</summary>
    [Theory]
    [InlineData(1, 1, true, "001")]
    [InlineData(991, 9, true, "991")]
    [InlineData(991, 10, false, "991")]
    [InlineData(999, 1, true, "999")]
    [InlineData(1000, 1, false, "1000")]
    [InlineData(5, 0, false, "005")]
    public void Eve_2_LasClavesDeLaManzanaAlcanzan(int siguiente, int lotes, bool alcanzan, string lote)
    {
        var u = new UbicacionClave(1, "01", "001", "002", siguiente);
        Assert.Equal(alcanzan, u.Alcanzan(lotes));
        Assert.Equal(lote, u.Lote);
    }

    [Fact]
    public void Eve_2_ElMotivoDiceLaManzanaYElMaximo()
    {
        var u = new UbicacionClave(1, "01", "001", "002", 991);
        Assert.Equal("La manzana 002 ya no tiene claves de lote libres para 20 lotes nuevos: el siguiente sería el 991 y el máximo es el 999", u.SinClaves(20));
        Assert.Contains("1 predio nuevo", new UbicacionClave(1, "01", "001", "002", 1000).SinClaves(1), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, true, null, true)]
    [InlineData(false, true, null, false)]
    [InlineData(true, false, null, false)]
    [InlineData(true, true, "Predio existente", false)]
    public void Pak_19_ElSectorRuralNoRelajaLasDemasValidaciones(bool poligonoValido, bool dentro, string? traslape, bool valida)
    {
        var lote = new ValidacionTrazo(poligonoValido, 64m, dentro, null, traslape, "900");
        Assert.Equal(valida, lote.EsValido);
        Assert.Equal(valida, ReglasOrdenes.Evaluar(TipoTramite.Alta, [lote], false, null, 64m).EsValida);
    }

    /// <summary>RF-MOV-03 (EVE-3): el trazo de la fusión es la unión de los predios, con 0.5 % o 1 m² de tolerancia.</summary>
    [Theory]
    [InlineData(0, 0, null)]
    [InlineData(0.9, 0.9, null)]
    [InlineData(20, 0, "El trazo deja fuera 20 m² de los predios que se fusionan")]
    [InlineData(0, 10, "El trazo agrega 10 m² fuera de los predios que se fusionan")]
    public void Eve_3_LaFusionEsLaUnionDeLosPredios(double falta, double sobra, string? problema)
    {
        var lote = new ValidacionTrazo(true, 200m, true, "001", null);
        var v = ReglasOrdenes.Evaluar(TipoTramite.Fusion, [lote], false, null, 200m, new DiferenciaUnion((decimal)falta, (decimal)sobra));
        Assert.Equal(problema, v.Problema);
        // Sin diferencia (otro tipo de trámite), la regla no aplica.
        Assert.Null(ReglasOrdenes.Evaluar(TipoTramite.Alta, [lote], false, null, 200m, new DiferenciaUnion(50m, 50m)).Problema);
    }

    [Fact]
    public void Eve_3_LaToleranciaCreceConLaSuperficie()
    {
        Assert.Equal(1m, ReglasOrdenes.Tolerancia(100m));
        Assert.Equal(5m, ReglasOrdenes.Tolerancia(1000m));
    }

    /// <summary>RF-MOV-08 (EVE-4): sin visita, pendiente o improcedente se bloquea; procedente avanza.</summary>
    [Theory]
    [InlineData(EstadoVisita.SinVisita, "Falta la visita al predio")]
    [InlineData(EstadoVisita.Pendiente, "La visita al predio aún no tiene resultado")]
    [InlineData(EstadoVisita.Improcedente, "La visita al predio resultó improcedente")]
    [InlineData(EstadoVisita.Procedente, null)]
    public void Eve_4_ElPlanoDelAltaEsperaLaVisita(EstadoVisita visita, string? empieza)
    {
        var motivo = ReglasOrdenes.MotivoVisita(visita);
        // #1054: para trazar, la visita también tiene que haber procedido.
        Assert.Equal(visita != EstadoVisita.Procedente, ReglasOrdenes.MotivoParaTrazar(visita) is not null);
        if (empieza is null)
        {
            Assert.Null(motivo);
        }
        else
        {
            Assert.StartsWith(empieza, motivo, StringComparison.Ordinal);
        }
    }
}
