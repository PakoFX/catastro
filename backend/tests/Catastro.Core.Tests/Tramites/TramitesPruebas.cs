using Catastro.Core.Tramites;
using Catastro.Core.Valores;

namespace Catastro.Core.Tests.Tramites;

// Portadas de crates/core/src/{tramites,documentos,emision}.rs.
public class TramitesPruebas
{
    private static Actor A(long id, Rol rol) => new(new UsuarioId(id), new PersonaId(id), rol);

    private static Tramite T(EstadoTramite estado) => new()
    {
        Id = new TramiteId(1),
        Folio = "CAT-2026-000001",
        Tipo = TipoTramite.Cedula,
        Estado = estado,
        SolicitanteId = new UsuarioId(10),
        TitularId = new PersonaId(10),
        AtendidoPor = new UsuarioId(20),
        FechaLimite = new DateOnly(2026, 12, 1),
        Version = 1,
    };

    [Fact]
    public void CambioDeZonaSeAbreDeOficioYLoFirmaOtro()
    {
        var ven = A(30, Rol.Gestor);
        var t = T(EstadoTramite.Recibido);
        Assert.Throws<Conflicto>(() => t.Transicionar(EventoTramite.DeOficio, ven, null));
        t.Tipo = TipoTramite.CambioZona;
        t.SolicitanteId = new UsuarioId(30);
        Assert.Throws<Prohibido>(() => t.Transicionar(EventoTramite.DeOficio, A(40, Rol.Director), null));
        var c = t.Transicionar(EventoTramite.DeOficio, ven, null);
        Assert.Equal((EstadoTramite.PorAutorizar, (UsuarioId?)new UsuarioId(30)), (c.A, t.AtendidoPor));
        Assert.Equal(EstadoTramite.Emitido, t.Transicionar(EventoTramite.Firmar, A(40, Rol.Director), null).A);
    }

    [Fact]
    public void Rf_Mov_02_ElDirectorDeniegaConMotivo()
    {
        var dir = A(20, Rol.Director);
        var t = T(EstadoTramite.PorAutorizar);
        Assert.Throws<Validacion>(() => t.Transicionar(EventoTramite.Denegar, dir, null));
        Assert.Throws<Prohibido>(() => t.Transicionar(EventoTramite.Denegar, A(20, Rol.Gestor), "x"));
        Assert.Equal(EstadoTramite.Rechazado, t.Transicionar(EventoTramite.Denegar, dir, "Oposición fundada").A);
        Assert.Throws<TransicionInvalida>(() => MaquinaTramite.Aplicar(EstadoTramite.PorPagar, EventoTramite.Denegar));
        // RF-COB-01: los cobros se autorizan o rechazan con el trámite en revisión.
        Assert.Equal(EstadoTramite.Rechazado, MaquinaTramite.Aplicar(EstadoTramite.EnRevision, EventoTramite.Denegar));
        Assert.Equal(EstadoTramite.PorPagar, T(EstadoTramite.EnRevision).Transicionar(EventoTramite.AutorizarCobros, dir, null).A);
        Assert.Throws<Prohibido>(() => T(EstadoTramite.EnRevision).Transicionar(EventoTramite.AutorizarCobros, A(20, Rol.Gestor), null));
    }

    [Fact]
    public void SoloLasTransicionesDeLaErs()
    {
        EventoTramite[] eventos =
        [
            EventoTramite.EnviarARevision, EventoTramite.Observar, EventoTramite.Corregir, EventoTramite.AprobarExpediente,
            EventoTramite.AprobarExento, EventoTramite.ConfirmarPago, EventoTramite.ExpirarOrden, EventoTramite.PasarAAutorizacion,
            EventoTramite.Firmar, EventoTramite.Regresar, EventoTramite.Rechazar, EventoTramite.Cancelar, EventoTramite.VencerPlazo,
        ];
        static bool Valida(EstadoTramite e, EventoTramite v)
        {
            try
            {
                MaquinaTramite.Aplicar(e, v);
                return true;
            }
            catch (TransicionInvalida)
            {
                return false;
            }
        }
        var estados = Enum.GetValues<EstadoTramite>();
        // §8.1: 13 flechas con estos eventos, la cancelación en revisión (DIO-12), «pagado → observaciones»
        // del movimiento devuelto (RF-CAS-04, #236) y el rechazo del Gestor desde observaciones y por pagar (#764).
        Assert.Equal(17, estados.Sum(e => eventos.Count(v => Valida(e, v))));
        Assert.Equal(EstadoTramite.Rechazado, MaquinaTramite.Aplicar(EstadoTramite.Observaciones, EventoTramite.Rechazar));
        Assert.Equal(EstadoTramite.Rechazado, MaquinaTramite.Aplicar(EstadoTramite.PorPagar, EventoTramite.Rechazar));
        Assert.False(Valida(EstadoTramite.Pagado, EventoTramite.Rechazar)); // ya pagado lo decide el Director
        foreach (var e in estados.Where(e => e.EsFinal()))
        {
            Assert.All(eventos, v => Assert.False(Valida(e, v)));
        }
    }

    /// <summary>#986: solo la constancia avanza sin documentos que revisar, y lo hace el sistema.</summary>
    [Fact]
    public void LaConstanciaSinDocumentosAvanzaSola()
    {
        Assert.Equal(EstadoTramite.PorPagar, MaquinaTramite.Aplicar(EstadoTramite.EnRevision, EventoTramite.AprobarSinDocumentos));
        Assert.Equal(EstadoTramite.PorAutorizar, MaquinaTramite.Aplicar(EstadoTramite.EnRevision, EventoTramite.AprobarSinDocumentosExento));
        Assert.Throws<TransicionInvalida>(() => MaquinaTramite.Aplicar(EstadoTramite.Recibido, EventoTramite.AprobarSinDocumentos));
        Assert.Throws<Conflicto>(() => T(EstadoTramite.EnRevision).Transicionar(EventoTramite.AprobarSinDocumentos, null, null)); // cédula
        Assert.Throws<Prohibido>(() => T(EstadoTramite.EnRevision).Transicionar(EventoTramite.AprobarSinDocumentos, A(10, Rol.Ciudadano), null));
    }

    [Fact]
    public void CaminoFelizDeCedula()
    {
        var t = T(EstadoTramite.Recibido);
        t.Transicionar(EventoTramite.EnviarARevision, A(10, Rol.Ciudadano), null);
        t.Transicionar(EventoTramite.AprobarExpediente, A(20, Rol.Gestor), null);
        t.Transicionar(EventoTramite.ConfirmarPago, null, null);
        t.Transicionar(EventoTramite.PasarAAutorizacion, null, null);
        var c = t.Transicionar(EventoTramite.Firmar, A(30, Rol.Director), null);
        Assert.Equal((EstadoTramite.PorAutorizar, EstadoTramite.Emitido), (c.De, c.A));
        Assert.Equal(new UsuarioId(30), t.AutorizadoPor);
    }

    /// <summary>DIO-11: a revisión lo manda quien lo solicitó, y solo desde «recibido».</summary>
    [Fact]
    public void Dio_11_SoloElSolicitanteEnviaARevision()
    {
        var t = T(EstadoTramite.Recibido);
        Assert.Throws<Prohibido>(() => t.Transicionar(EventoTramite.EnviarARevision, null, null));
        Assert.Throws<Prohibido>(() => t.Transicionar(EventoTramite.EnviarARevision, A(11, Rol.Ciudadano), null));
        Assert.Throws<Prohibido>(() => t.Transicionar(EventoTramite.EnviarARevision, A(20, Rol.Gestor), null));
        var c = t.Transicionar(EventoTramite.EnviarARevision, A(10, Rol.Ciudadano), null);
        Assert.Equal((EstadoTramite.EnRevision, new UsuarioId(10)), (c.A, c.UsuarioId));
        Assert.Throws<TransicionInvalida>(() => t.Transicionar(EventoTramite.EnviarARevision, A(10, Rol.Ciudadano), null));
    }

    [Fact]
    public void QuienPuedeYSeparacionDeFunciones()
    {
        var t = T(EstadoTramite.PorAutorizar);
        Assert.Throws<Prohibido>(() => t.Transicionar(EventoTramite.Firmar, A(20, Rol.Gestor), null));
        Assert.Throws<SeparacionFunciones>(() => t.Transicionar(EventoTramite.Firmar, A(20, Rol.Director), null));
        Assert.Throws<Validacion>(() => t.Transicionar(EventoTramite.Regresar, A(30, Rol.Director), "  "));
        var r = T(EstadoTramite.Recibido);
        Assert.Throws<Prohibido>(() => r.Transicionar(EventoTramite.Cancelar, A(11, Rol.Ciudadano), null));
        r.Transicionar(EventoTramite.Cancelar, A(10, Rol.Ciudadano), null);
    }

    /// <summary>RF-ROL-02: el alta la resuelve el Director, que debe ser otra persona.</summary>
    [Fact]
    public void Rf_Rol_02_ElAltaLaResuelveElDirector()
    {
        var t = T(EstadoTramite.PorAutorizar);
        t.Tipo = TipoTramite.Alta;
        Assert.Throws<Prohibido>(() => t.Transicionar(EventoTramite.Firmar, A(30, Rol.Administrador), null));
        Assert.Throws<SeparacionFunciones>(() => t.Transicionar(EventoTramite.Firmar, A(20, Rol.Director), null));
        Assert.Equal(EstadoTramite.Emitido, t.Transicionar(EventoTramite.Firmar, A(30, Rol.Director), null).A);
    }

    [Fact]
    public void QuinceDiasHabiles()
    {
        // Lunes 2 de noviembre de 2026; inhábil el lunes 16 (Revolución).
        var lunes = new DateOnly(2026, 11, 2);
        Assert.Equal(new DateOnly(2026, 11, 23), DiasHabiles.Sumar(lunes, 15, new HashSet<DateOnly>()));
        Assert.Equal(new DateOnly(2026, 11, 24), DiasHabiles.Sumar(lunes, 15, new HashSet<DateOnly> { new(2026, 11, 16) }));
        // Desde viernes, 1 día hábil = lunes.
        Assert.Equal(new DateOnly(2026, 11, 9), DiasHabiles.Sumar(new DateOnly(2026, 11, 6), 1, new HashSet<DateOnly>()));
    }

    /// <summary>Calendario de prueba: los días dados son inhábiles; registra cada consulta.</summary>
    private sealed class Calendario(IEnumerable<DateOnly> inhabiles)
    {
        private readonly HashSet<DateOnly> _inhabiles = [.. inhabiles];

        public IEnumerable<DateOnly> Inhabiles => _inhabiles;

        public List<(DateOnly Desde, DateOnly Hasta)> Consultas { get; } = [];

        public Task<IReadOnlySet<DateOnly>> Entre(DateOnly desde, DateOnly hasta, CancellationToken ct)
        {
            Consultas.Add((desde, hasta));
            return Task.FromResult<IReadOnlySet<DateOnly>>(_inhabiles.Where(d => d >= desde && d <= hasta).ToHashSet());
        }
    }

    private static IEnumerable<DateOnly> Rango(DateOnly desde, DateOnly hasta)
    {
        for (var d = desde; d <= hasta; d = d.AddDays(1))
        {
            yield return d;
        }
    }

    [Fact]
    public async Task Dio_7_PeriodoVacacionalLargoCaeEnElDiaHabilCorrecto()
    {
        // Pide el 1 de diciembre de 2026; el ayuntamiento cierra del 14 de diciembre al 29 de enero.
        // Hábiles: 2, 3, 4, 7, 8, 9, 10, 11 de diciembre (8) y desde el lunes 1 de febrero (el 1 de febrero es
        // inhábil por la Constitución): 2, 3, 4, 5, 8, 9, 10 de febrero → el 15.º hábil es el 10 de febrero.
        var desde = new DateOnly(2026, 12, 1);
        var cal = new Calendario([.. Rango(new DateOnly(2026, 12, 14), new DateOnly(2027, 1, 29)), new DateOnly(2027, 2, 1)]);
        var limite = await DiasHabiles.SumarPorTramos(desde, DiasHabiles.PlazoTramite, cal.Entre);
        Assert.Equal(new DateOnly(2027, 2, 10), limite);
        // Con una sola ventana de 45 días (hasta el 15 de enero), lo que seguía cerrado después contaba como hábil y
        // el plazo vencía el 26 de enero, con la oficina cerrada: el error de DIO-7.
        var ventanaVieja = await new Calendario(cal.Inhabiles).Entre(desde, desde.AddDays(45), default);
        Assert.Equal(new DateOnly(2027, 1, 26), DiasHabiles.Sumar(desde, DiasHabiles.PlazoTramite, ventanaVieja));
        // Pidió más de un tramo, sin huecos entre ellos.
        Assert.True(cal.Consultas.Count >= 2);
        Assert.All(cal.Consultas.Zip(cal.Consultas.Skip(1)), p => Assert.Equal(p.First.Hasta.AddDays(1), p.Second.Desde));
    }

    [Fact]
    public async Task Dio_7_SinVacacionesDaLoMismoQueAntes()
    {
        var lunes = new DateOnly(2026, 11, 2);
        var cal = new Calendario([new DateOnly(2026, 11, 16)]);
        Assert.Equal(new DateOnly(2026, 11, 24), await DiasHabiles.SumarPorTramos(lunes, 15, cal.Entre));
        Assert.Single(cal.Consultas);
    }

    [Fact]
    public async Task Dio_7_UnCalendarioSinDiasHabilesNoSeCuelga()
    {
        var desde = new DateOnly(2026, 1, 1);
        var cal = new Calendario(Rango(desde, desde.AddDays(DiasHabiles.MaximoNaturales + 10)));
        await Assert.ThrowsAsync<Conflicto>(() => DiasHabiles.SumarPorTramos(desde, 1, cal.Entre));
    }
}

public class DocumentosPruebas
{
    private static readonly Actor Ven = new(new UsuarioId(2), new PersonaId(2), Rol.Gestor);

    [Fact]
    public void FallaDelProveedorVaARevisionYRechazoExigeMotivo()
    {
        Assert.Equal(EstadoDocumento.EnRevisionManual,
            Documentos.Aplicar(EstadoDocumento.Validando, new EventoDocumento.EnviarARevision(), null).Estado);
        Assert.Throws<Validacion>(() => Documentos.Aplicar(EstadoDocumento.EnRevisionManual, new EventoDocumento.Rechazar(" "), Ven));
        // #876: entre 5 y 2000 caracteres.
        Assert.Throws<Validacion>(() => Documentos.Aplicar(EstadoDocumento.EnRevisionManual, new EventoDocumento.Rechazar("mal"), Ven));
        Assert.Throws<Validacion>(() => Documentos.Aplicar(EstadoDocumento.EnRevisionManual, new EventoDocumento.Rechazar(new string('a', 2001)), Ven));
        Assert.Equal(EstadoDocumento.Rechazado, Documentos.Aplicar(EstadoDocumento.EnRevisionManual, new EventoDocumento.Rechazar(new string('a', 2000)), Ven).Estado);
        var c = Documentos.Aplicar(EstadoDocumento.EnRevisionManual, new EventoDocumento.Rechazar("ilegible"), Ven);
        Assert.Equal((EstadoDocumento.Rechazado, (UsuarioId?)new UsuarioId(2)), (c.Estado, c.RevisadoPor));
        // El worker no aprueba a mano; ventanilla no toma la validación.
        Assert.Throws<Prohibido>(() => Documentos.Aplicar(EstadoDocumento.EnRevisionManual, new EventoDocumento.AprobarManual(), null));
        Assert.Throws<Prohibido>(() => Documentos.Aplicar(EstadoDocumento.Pendiente, new EventoDocumento.TomarValidacion(), Ven));
        Assert.Throws<TransicionInvalida>(() => Documentos.Aplicar(EstadoDocumento.Rechazado, new EventoDocumento.Vencer(), null));
    }

    /// <summary>#859: solo el Gestor deshace un rechazo, y solo de un documento rechazado.</summary>
    [Fact]
    public void ElRechazoSeDeshaceARevisionManual()
    {
        var c = Documentos.Aplicar(EstadoDocumento.Rechazado, new EventoDocumento.DeshacerRechazo(), Ven);
        Assert.Equal((EstadoDocumento.EnRevisionManual, (UsuarioId?)new UsuarioId(2), (string?)null), (c.Estado, c.RevisadoPor, c.MotivoRechazo));
        Assert.Throws<Prohibido>(() => Documentos.Aplicar(EstadoDocumento.Rechazado, new EventoDocumento.DeshacerRechazo(), null));
        Assert.Throws<TransicionInvalida>(() => Documentos.Aplicar(EstadoDocumento.AprobadoManual, new EventoDocumento.DeshacerRechazo(), Ven));
    }

    /// <summary>#766: lo aprobado por error se rechaza con su motivo; aprobarlo otra vez no.</summary>
    [Theory]
    [InlineData(EstadoDocumento.AprobadoManual)]
    [InlineData(EstadoDocumento.AprobadoAutomatico)]
    public void LoAprobadoSeRechazaConMotivo(EstadoDocumento aprobado)
    {
        Assert.Throws<Validacion>(() => Documentos.Aplicar(aprobado, new EventoDocumento.Rechazar(""), Ven));
        var c = Documentos.Aplicar(aprobado, new EventoDocumento.Rechazar("No era el documento"), Ven);
        Assert.Equal((EstadoDocumento.Rechazado, "No era el documento"), (c.Estado, c.MotivoRechazo));
        Assert.Throws<TransicionInvalida>(() => Documentos.Aplicar(aprobado, new EventoDocumento.AprobarManual(), Ven));
        Assert.Throws<Prohibido>(() => Documentos.Aplicar(aprobado, new EventoDocumento.Rechazar("No era"), null));
    }

    /// <summary>#766: solo el Gestor retira la petición y solo desde observaciones regresa a revisión.</summary>
    [Fact]
    public void RetirarLaPeticionRegresaARevision()
    {
        Assert.Equal(EstadoTramite.EnRevision, MaquinaTramite.Aplicar(EstadoTramite.Observaciones, EventoTramite.RetirarPeticion));
        Assert.Throws<TransicionInvalida>(() => MaquinaTramite.Aplicar(EstadoTramite.PorPagar, EventoTramite.RetirarPeticion));
        Assert.Equal(new Quien.DelRol(Rol.Gestor), EventoTramite.RetirarPeticion.Quien(TipoTramite.Cedula));
    }

    [Fact]
    public void ArchivoPorContenido()
    {
        Assert.Throws<Validacion>(() => Documentos.ValidarArchivo("image/gif", 1024));
        Assert.Throws<Validacion>(() => Documentos.ValidarArchivo("image/png", Documentos.BytesMaximo + 1));
        Assert.Equal("application/pdf", Documentos.TipoArchivo("%PDF-1.7 ..."u8));
        Assert.Equal("image/jpeg", Documentos.TipoArchivo([0xFF, 0xD8, 0xFF, 0xE0]));
        // #532: la firma real de un PNG (89 50 4E 47 0D 0A 1A 0A).
        Assert.Equal("image/png", Documentos.TipoArchivo([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00]));
        Assert.Throws<Validacion>(() => Documentos.TipoArchivo("MZ\x90\x00 ejecutable"u8));
        Assert.Throws<Validacion>(() => Documentos.TipoArchivo([]));
    }

    [Fact]
    public void ExpedienteDePuntaAPunta()
    {
        static Requisito Req(string clave, bool obligatorio) => new(clave, clave, obligatorio, null);
        static DocumentoExpediente Doc(string clave, EstadoDocumento estado) =>
            new(new DocumentoId(1), clave, estado, "application/pdf", 10, estado == EstadoDocumento.Rechazado ? "Ilegible" : null, DateTimeOffset.MinValue);
        Requisito[] r = [Req("INE", true), Req("PREDIAL", true), Req("CARTA_PODER", false)];

        var s = Documentos.Situacion(r, [Doc("INE", EstadoDocumento.EnRevisionManual)]);
        Assert.Equal(["PREDIAL"], s.Faltan);
        Assert.False(s.Completo);
        Assert.Throws<Validacion>(() => Documentos.PuedeSubir(r, [], "ACTA", false));
        Assert.Throws<Conflicto>(() => Documentos.PuedeSubir(r, [Doc("INE", EstadoDocumento.EnRevisionManual)], "INE", false));

        s = Documentos.Situacion(r, [Doc("INE", EstadoDocumento.EnRevisionManual), Doc("PREDIAL", EstadoDocumento.EnRevisionManual)]);
        Assert.True(s.Completo);
        Assert.Null(s.Dictamen);

        s = Documentos.Situacion(r, [Doc("INE", EstadoDocumento.AprobadoManual), Doc("PREDIAL", EstadoDocumento.Rechazado)]);
        Assert.False(s.Dictamen);
        Assert.Equal("PREDIAL: Ilegible", s.Observaciones);
        Assert.Null(Documentos.PuedeSubir(r, [Doc("PREDIAL", EstadoDocumento.Rechazado)], "PREDIAL", false));

        s = Documentos.Situacion(r, [Doc("INE", EstadoDocumento.AprobadoManual), Doc("PREDIAL", EstadoDocumento.AprobadoManual)]);
        Assert.True(s.Dictamen);
    }

    /// <summary>#635: antes de enviar el expediente, lo que espera en «pendiente» se reemplaza o se quita; después, no.</summary>
    [Fact]
    public void Doc_635_AntesDelEnvioSeReemplazaOSeQuita()
    {
        static DocumentoExpediente Doc(EstadoDocumento estado) => new(new DocumentoId(7), "INE", estado, "image/jpeg", 10, null, DateTimeOffset.MinValue);
        Requisito[] r = [new("INE", "INE", true, null)];

        Assert.Equal(new DocumentoId(7), Documentos.PuedeSubir(r, [Doc(EstadoDocumento.Pendiente)], "INE", antesDelEnvio: true)?.Id);
        Documentos.PuedeQuitar(Doc(EstadoDocumento.Pendiente), antesDelEnvio: true);

        // Ya enviado (o de oficio): lo que está en revisión no se toca.
        Assert.Throws<Conflicto>(() => Documentos.PuedeSubir(r, [Doc(EstadoDocumento.Pendiente)], "INE", antesDelEnvio: false));
        Assert.Throws<Conflicto>(() => Documentos.PuedeSubir(r, [Doc(EstadoDocumento.EnRevisionManual)], "INE", antesDelEnvio: true));
        Assert.Throws<Conflicto>(() => Documentos.PuedeQuitar(Doc(EstadoDocumento.Pendiente), antesDelEnvio: false));
        Assert.Throws<Conflicto>(() => Documentos.PuedeQuitar(Doc(EstadoDocumento.Rechazado), antesDelEnvio: true));
        Assert.Throws<NoEncontrado>(() => Documentos.PuedeQuitar(null, antesDelEnvio: true));

        // Al enviar entra a revisión manual.
        Assert.Equal(EstadoDocumento.EnRevisionManual, Documentos.AlEnviar(EstadoDocumento.Pendiente).Estado);
    }

    /// <summary>
    /// #675: revisado todo sin rechazos pero con un obligatorio sin entregar (se agregó después del envío): el trámite
    /// pasa a observaciones con un motivo que dice qué falta, con el nombre del documento.
    /// </summary>
    [Fact]
    public void Doc_675_LoQueFaltaVaEnElMotivo()
    {
        static DocumentoExpediente Doc(string clave, EstadoDocumento estado, string? motivo = null) =>
            new(new DocumentoId(1), clave, estado, "application/pdf", 10, motivo, DateTimeOffset.MinValue);
        Requisito[] r = [new("INE", "Identificación oficial (INE)", true, null), new("CARTA_PODER", "Carta poder", true, null), new("ESCRITURA", "Escritura", true, null)];

        var s = Documentos.Situacion(r, [Doc("INE", EstadoDocumento.AprobadoManual), Doc("ESCRITURA", EstadoDocumento.AprobadoManual)]);
        Assert.False(s.Dictamen);
        Assert.Equal("Carta poder: falta entregarlo", s.Observaciones);

        s = Documentos.Situacion(r, [Doc("INE", EstadoDocumento.Rechazado, "Ilegible"), Doc("ESCRITURA", EstadoDocumento.AprobadoManual)]);
        Assert.Equal("Identificación oficial (INE): Ilegible\nCarta poder: falta entregarlo", s.Observaciones);
    }

    /// <summary>RF-DOC-04: un documento que el trámite ya no pide (se quitó del catálogo) no lo detiene.</summary>
    [Fact]
    public void Rf_Doc_04_DocumentoQueYaNoSePideNoDetieneElTramite()
    {
        static DocumentoExpediente Doc(string clave, EstadoDocumento estado) =>
            new(new DocumentoId(1), clave, estado, "application/pdf", 10, estado == EstadoDocumento.Rechazado ? "Ilegible" : null, DateTimeOffset.MinValue);
        Requisito[] r = [new("INE", "INE", true, null), new("ESCRITURA", "ESCRITURA", true, null)];

        // El recibo predial subido antes de la 0059, rechazado o aún en revisión, ya no cuenta.
        var s = Documentos.Situacion(r,
            [Doc("INE", EstadoDocumento.AprobadoManual), Doc("ESCRITURA", EstadoDocumento.AprobadoManual), Doc("PREDIAL", EstadoDocumento.Rechazado)]);
        Assert.Empty(s.Rechazados);
        Assert.True(s.Dictamen);

        s = Documentos.Situacion(r,
            [Doc("INE", EstadoDocumento.AprobadoManual), Doc("ESCRITURA", EstadoDocumento.AprobadoManual), Doc("PREDIAL", EstadoDocumento.EnRevisionManual)]);
        Assert.Equal(0, s.PorRevisar);
        Assert.True(s.Dictamen);

        // Y ya no se puede subir.
        Assert.Throws<Validacion>(() => Documentos.PuedeSubir(r, [], "PREDIAL", false));
    }
}

public class ValuacionPruebas
{
    private static Construccion C(decimal area, long? valor) =>
        new("Habitacional media (HMB)", "B", "C", 2008, area, valor is { } v ? Dinero.DesdeCentavos(v * 100) : null);

    [Fact]
    public void Rf_Tra_06_EjemploDelPrototipo()
    {
        // DocCedula: 200 m² × $1,500 = $300,000; 75 m² × $1,500 = $112,500.
        var v = Valuar.Calcular(200m, Dinero.DesdeCentavos(150_000), true, [1.00m, 1.00m], [C(75m, 1_500)], 2008); // nueva y en buen estado: sin demérito
        Assert.Equal("$300,000.00", v.Terreno.ToString());
        Assert.Equal("$112,500.00", v.Construcciones.ToString());
        Assert.Equal("$412,500.00", v.Total.ToString());
        Assert.False(v.Provisional);
    }

    private static Construccion D(string estado, short anio) =>
        new("Habitacional media (HMB)", estado, "terminada", anio, 100m, Dinero.DesdeCentavos(1_000 * 100));

    [Fact]
    public void Rf_Tra_06_MismaAreaYTipologiaConDistintoDemeritoValenDistinto()
    {
        // 100 m² × $1,000; en 2026: nueva y buena = $100,000; de 2006 (20 años, 0.80) y regular (0.85) = $68,000.
        var nueva = Valuar.Calcular(0m, null, true, [], [D("bueno", 2026)], 2026).Construcciones;
        var vieja = Valuar.Calcular(0m, null, true, [], [D("regular", 2006)], 2026).Construcciones;
        Assert.Equal("$100,000.00", nueva.ToString());
        Assert.Equal("$68,000.00", vieja.ToString());
        Assert.NotEqual(nueva, vieja);
    }

    [Theory]
    [InlineData("bueno", 1.00)]
    [InlineData("regular", 0.85)]
    [InlineData("malo", 0.70)]
    [InlineData("otro", 1.00)]
    public void Rf_Tra_06_DemeritoPorConservacion(string estado, double factor) =>
        Assert.Equal((decimal)factor, DemeritoConstruccion.Conservacion(estado));

    [Theory]
    [InlineData(2026, 1.00)] // del año
    [InlineData(2016, 0.90)] // 10 años
    [InlineData(1986, 0.60)] // 40 años: el mínimo
    [InlineData(1900, 0.60)] // nunca baja del mínimo
    [InlineData(2030, 1.00)] // año futuro (error de captura): no suma
    public void Rf_Tra_06_DemeritoPorEdad(short anio, double factor) =>
        Assert.Equal((decimal)factor, DemeritoConstruccion.Edad(anio, 2026));

    [Fact]
    public void Rf_Tra_06_CoeficientesYRedondeo()
    {
        // 123.45 × 987.65 × 0.95 = 115,829.122875 → $115,829.12
        Assert.Equal("$115,829.12", Valuar.Calcular(123.45m, Dinero.Nuevo(987.65m), true, [0.95m], [], 2026).Terreno.ToString());
    }

    [Fact]
    public void Rf_Tra_06_SinValorAutorizadoEsProvisional()
    {
        var b = Dinero.DesdeCentavos(100_000);
        Assert.True(Valuar.Calcular(10m, b, false, [], [], 2026).Provisional);
        Assert.True(Valuar.Calcular(10m, null, true, [], [], 2026).Provisional);
        var v = Valuar.Calcular(10m, b, true, [], [C(5m, null)], 2026);
        Assert.True(v.Provisional);
        Assert.Equal(Dinero.Cero, v.Construcciones);
    }
}
