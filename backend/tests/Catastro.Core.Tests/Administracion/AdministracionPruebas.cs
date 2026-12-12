using System.Globalization;
using System.Text.Json;
using Catastro.Core.Administracion;
using Catastro.Core.Cuentas;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;

namespace Catastro.Core.Tests.Administracion;

// Portadas de crates/core/src/administracion.rs.
public class AdministracionPruebas
{
    private static Actor A(long id) => new(new UsuarioId(id), new PersonaId(id), Rol.Administrador);

    private static Objetivo O(long id) => new(new UsuarioId(id), "GES", EstadoUsuario.Verificada, null, true, false, false);

    private static JsonElement J(string json) => JsonElement.Parse(json);

    [Fact]
    public void CambioDePermisosRespetaSeparacionDeFunciones()
    {
        string[] existentes = ["usuario:administrar:todos", "bitacora:leer:todos", "tramite:ver:todos", "cedula:firmar:todos"];
        string[] actuales = ["usuario:administrar:todos", "bitacora:leer:todos"];
        Assert.Throws<Validacion>(() => ReglasAdministracion.CambioPermisos(Rol.Administrador, true, ["usuario:administrar:todos", "cedula:firmar:todos"], actuales, existentes));
        Assert.Throws<Validacion>(() => ReglasAdministracion.CambioPermisos(Rol.Administrador, true, ["bitacora:leer:todos"], actuales, existentes));
        // Un rol creado con base ADM sí puede quedarse sin usuario:administrar.
        _ = ReglasAdministracion.CambioPermisos(Rol.Administrador, false, ["bitacora:leer:todos"], actuales, existentes);
        Assert.Throws<Validacion>(() => ReglasAdministracion.CambioPermisos(Rol.Gestor, false, ["no:existe:nada"], [], existentes));
        var (a, q) = ReglasAdministracion.CambioPermisos(Rol.Gestor, true, ["tramite:ver:todos", " tramite:ver:todos"], actuales, existentes);
        Assert.Equal(["tramite:ver:todos"], a);
        Assert.Equal(actuales, q);
    }

    /// <summary>RF-ROL-02: lo que cada base nunca recibe.</summary>
    [Theory]
    [InlineData(Rol.Gestor, "pago:resolver:todos")]
    [InlineData(Rol.Gestor, "recibo:cancelar:todos")]
    [InlineData(Rol.Gestor, "movimiento:autorizar:alta")]
    [InlineData(Rol.Gestor, "cedula:firmar:todos")]
    [InlineData(Rol.Gestor, "controversia:resolver:todos")]
    [InlineData(Rol.Administrador, "movimiento:autorizar:alta")]
    [InlineData(Rol.Administrador, "controversia:resolver:todos")]
    [InlineData(Rol.Administrador, "pago:conciliar:todos")]
    [InlineData(Rol.Administrador, "recibo:cancelar:todos")]
    [InlineData(Rol.Administrador, "cedula:firmar:todos")] // MIG-13 (#451): firmar y autorizar siguen siendo del Director
    [InlineData(Rol.Administrador, "valor:autorizar:todos")]
    [InlineData(Rol.Administrador, "tramite:solicitar:a_nombre")]
    [InlineData(Rol.Director, "predio:trazar:ot")]
    [InlineData(Rol.Director, "pago:proponer:todos")]
    [InlineData(Rol.Director, "cedula:editar:todos")]
    [InlineData(Rol.Director, "recibo:pedir_cancelacion:todos")]
    [InlineData(Rol.Gestor, "pago:pagar:propios")] // #815: lo de una cuenta sobre lo suyo no es del personal
    [InlineData(Rol.Director, "tramite:solicitar:instrumento")]
    [InlineData(Rol.Administrador, "predio:ver:propios")]
    [InlineData(Rol.Gestor, "usuario:administrar:todos")] // #204: administrar solo el ADM
    [InlineData(Rol.Gestor, "catalogo:administrar:todos")]
    [InlineData(Rol.Gestor, "trabajo:administrar:todos")]
    [InlineData(Rol.Director, "usuario:administrar:todos")]
    [InlineData(Rol.Director, "catalogo:administrar:todos")]
    [InlineData(Rol.Director, "trabajo:administrar:todos")]
    public void Rf_Rol_02_PermisosProhibidosPorBase(Rol @base, string permiso)
    {
        Assert.Throws<Validacion>(() => ReglasAdministracion.CambioPermisos(@base, false, [permiso], [], [permiso]));
    }

    /// <summary>#815: qué bases no reciben un permiso.</summary>
    [Theory]
    [InlineData("pago:pagar:propios", new[] { Rol.Gestor, Rol.Director, Rol.Administrador })]
    [InlineData("valor:autorizar:todos", new[] { Rol.Gestor, Rol.Administrador })]
    [InlineData("valor:proponer:todos", new[] { Rol.Director, Rol.Administrador })]
    [InlineData("caso:reasignar:todos", new[] { Rol.Gestor })]
    [InlineData("predio:ver:todos", new Rol[0])]
    public void Rf_Rol_02_BasesQueNoLoReciben(string permiso, Rol[] bases) =>
        Assert.Equal(bases, ReglasAdministracion.BasesQueNoLoReciben(permiso));

    /// <summary>#204: un rol con base ADM sí recibe los permisos de administrar. MIG-13 (#451): también ve trámites y reasigna casos.</summary>
    [Theory]
    [InlineData("tramite:ver:todos")]
    [InlineData("caso:reasignar:todos")]
    [InlineData("usuario:administrar:todos")]
    [InlineData("catalogo:administrar:todos")]
    [InlineData("trabajo:administrar:todos")]
    public void Rf_Rol_02_AdministrarEsDelAdm(string permiso)
    {
        var (agregar, _) = ReglasAdministracion.CambioPermisos(Rol.Administrador, false, [permiso], [], [permiso]);
        Assert.Equal([permiso], agregar);
    }

    [Fact]
    public void PaginacionConLimites()
    {
        var p = Paginacion.Nueva(null, null);
        Assert.Equal((20L, 0L), (p.Limite, p.Desplazamiento));
        Assert.Equal(100, Paginacion.Nueva(3, 50).Desplazamiento);
        Assert.Throws<Validacion>(() => Paginacion.Nueva(0, null));
        Assert.Throws<Validacion>(() => Paginacion.Nueva(null, 101));
        Assert.Throws<Validacion>(() => Paginacion.Nueva(null, 0));
    }

    /// <summary>RF-ADM-01: nadie se cambia el rol ni se bloquea a sí mismo.</summary>
    [Fact]
    public void Rf_Adm_01_NoASiMismo()
    {
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarCambioRol(A(1), O(1), "DIR", Rol.Director));
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarBloqueo(A(1), O(1)));
        ReglasAdministracion.ValidarCambioRol(A(1), O(2), "DIR", Rol.Director);
        ReglasAdministracion.ValidarBloqueo(A(1), O(2));
    }

    [Fact]
    public void Rf_Adm_01_RolesCreados()
    {
        var r = NuevoRol.Nuevo(" sup ", "GES", "  Supervisor   de ventanilla ", "");
        Assert.Equal(("SUP", Rol.Gestor, "Supervisor de ventanilla", (string?)null), (r.Clave, r.Base, r.Nombre, r.Descripcion));
        foreach (var (clave, @base) in new[] { ("GES", "GES"), ("S1P", "GES"), ("SUPE", "GES"), ("SUP", "CIU"), ("SUP", "XYZ") })
        {
            Assert.Throws<Validacion>(() => NuevoRol.Nuevo(clave, @base, "Supervisor", null));
        }
        var rol = new RolConPermisos("SUP", Rol.Gestor, "Supervisor", null, [], 0);
        ReglasAdministracion.ValidarBajaRol(rol);
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarBajaRol(rol with { Usuarios = 2 })); // con cuentas
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarBajaRol(rol with { Clave = "GES" })); // de sistema
    }

    [Fact]
    public void RolIgualONotariaSinNotaria()
    {
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarCambioRol(A(1), O(2), "GES", Rol.Gestor));
        var e = Assert.Throws<Validacion>(() => ReglasAdministracion.ValidarCambioRol(A(1), O(2), "MOR", Rol.Moral));
        Assert.Equal("rol", e.Campo);
        ReglasAdministracion.ValidarCambioRol(A(1), O(2) with { EsMoral = true }, "MOR", Rol.Moral);
        ReglasAdministracion.ValidarCambioRol(A(1), O(2) with { TieneNotaria = true }, "MOR", Rol.Moral);
    }

    /// <summary>MIG-5 (#237): nadie se da de baja a sí mismo, una baja no se repite ni se deshace con un desbloqueo, y el nombre de una moral no se edita.</summary>
    [Fact]
    public void BajaYEdicion()
    {
        var ahora = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarBaja(A(1), O(1)));
        ReglasAdministracion.ValidarBaja(A(1), O(2));
        var baja = O(2) with { Estado = EstadoUsuario.Baja, BloqueadoHasta = ahora.AddMinutes(5) };
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarBaja(A(1), baja));
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarDesbloqueo(baja, ahora));
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarEdicion(baja, false));
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarEdicion(O(2) with { EsMoral = true }, true));
        ReglasAdministracion.ValidarEdicion(O(2) with { EsMoral = true }, false);
        ReglasAdministracion.ValidarEdicion(O(2), true);
    }

    /// <summary>#592: solo se reactiva una cuenta dada de baja, y nunca la propia; el motivo de la persona tiene un mínimo.</summary>
    [Fact]
    public void Reactivacion()
    {
        var baja = O(2) with { Estado = EstadoUsuario.Baja };
        ReglasAdministracion.ValidarReactivacion(A(1), baja);
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarReactivacion(A(2), baja));
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarReactivacion(A(1), O(2)));
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarReactivacion(A(1), O(2) with { Estado = EstadoUsuario.Bloqueada }));
        // #837: la que eliminó su dueño no vuelve; si quiere, se registra otra vez.
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarReactivacion(A(1), baja with { Eliminada = true }));

        Assert.Equal("Me dieron de baja por error", ReglasReactivacion.Motivo("  Me dieron   de baja\tpor error "));
        Assert.Equal("motivo", Assert.Throws<Validacion>(() => ReglasReactivacion.Motivo("porfa")).Campo);
        Assert.Throws<Validacion>(() => ReglasReactivacion.Motivo(null));
        Assert.Throws<Validacion>(() => ReglasReactivacion.Motivo(new string('a', ReglasReactivacion.MotivoMaximo + 1)));
        Assert.Equal(TimeSpan.FromHours(24), PropositoToken.ReactivarCuenta.Vigencia());
        Assert.Equal("reactivar_cuenta", PropositoToken.ReactivarCuenta.Texto());
    }

    [Fact]
    public void DesbloqueoYTotp()
    {
        var ahora = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var o = O(2);
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarDesbloqueo(o, ahora));
        ReglasAdministracion.ValidarDesbloqueo(o with { BloqueadoHasta = ahora.AddMinutes(5) }, ahora); // quita el bloqueo temporal
        o = o with { Estado = EstadoUsuario.Bloqueada };
        ReglasAdministracion.ValidarDesbloqueo(o, ahora);
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarBloqueo(A(1), o)); // ya bloqueada
        ReglasAdministracion.ValidarReinicioTotp(o);
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarReinicioTotp(o with { TieneTotp = false }));
    }

    /// <summary>#869: la invitación solo se reenvía a personal activo que todavía no elige su contraseña.</summary>
    [Fact]
    public void ReenvioDeInvitacion()
    {
        var o = new Objetivo(new UsuarioId(7), "GES", EstadoUsuario.Verificada, null, false, false, false);
        var inv = new DatosInvitacion("a@b.mx", "Gestor", EsPersonal: true, YaEligioContrasena: false);
        ReglasAdministracion.ValidarReenvioInvitacion(o, inv);
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarReenvioInvitacion(o, inv with { YaEligioContrasena = true }));
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarReenvioInvitacion(o, inv with { EsPersonal = false }));
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarReenvioInvitacion(o with { Estado = EstadoUsuario.Baja }, inv));
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarReenvioInvitacion(o with { Eliminada = true }, inv));
        Assert.Throws<Conflicto>(() => ReglasAdministracion.ValidarReenvioInvitacion(o with { Estado = EstadoUsuario.Bloqueada }, inv));
    }

    [Fact]
    public void MotivoRecortado()
    {
        Assert.Equal("abuso de cuenta", Motivo.Nuevo("  abuso   de  cuenta ").Texto);
        Assert.Throws<Validacion>(() => Motivo.Nuevo(" no "));
        Assert.Throws<Validacion>(() => Motivo.Nuevo(new string('x', 501)));
    }

    /// <summary>RF-ADM-02: la bitácora nunca muestra hashes ni secretos.</summary>
    [Fact]
    public void Rf_Adm_02_CambiosSinSecretos()
    {
        var antes = J("""{"usuario_id": 7, "estado": "verificada", "password_hash": "$argon2id$v=19$x", "totp_secreto_cifrado": "\\xdeadbeef", "intentos_fallidos": 0}""");
        var despues = J("""{"usuario_id": 7, "estado": "bloqueada", "password_hash": "$argon2id$v=19$y", "totp_secreto_cifrado": null, "intentos_fallidos": 0}""");
        var cambios = ReglasAdministracion.ResumirCambios(antes, despues);
        Assert.Equal(["estado", "password_hash", "totp_secreto_cifrado"], cambios.Select(c => c.Campo));
        var texto = string.Join("|", cambios.Select(c => $"{c.Campo}:{c.Anterior}:{c.Nuevo}"));
        Assert.DoesNotContain("argon2", texto, StringComparison.Ordinal);
        Assert.DoesNotContain("deadbeef", texto, StringComparison.Ordinal);
        Assert.Equal(ReglasAdministracion.Oculto, cambios[2].Anterior);
        Assert.Null(cambios[2].Nuevo);
        Assert.Equal("bloqueada", cambios[0].Nuevo);
    }

    [Fact]
    public void InsertListaTodosLosCampos()
    {
        var cambios = ReglasAdministracion.ResumirCambios(null, J("""{"monto": 969.98, "concepto": "Cédula"}"""));
        Assert.Equal(2, cambios.Count);
        Assert.Equal("969.98", cambios[1].Nuevo);
    }

    [Fact]
    public void RangoDeEstadoHttp()
    {
        Assert.Equal(new RangoEstado(500, 599), RangoEstado.Parse("5xx"));
        Assert.Equal(new RangoEstado(404, 404), RangoEstado.Parse("404"));
        Assert.Throws<Validacion>(() => RangoEstado.Parse("9xx"));
        Assert.Throws<Validacion>(() => RangoEstado.Parse("abc"));
    }

    private static DateOnly D(string s) => DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static Tarifa T(long id, string desde, string? hasta) =>
        new(id, TipoTramite.Cedula, "Cédula catastral", Dinero.Parse("969.98"), UnidadCobro.Pesos, D(desde), hasta is null ? null : D(hasta));

    /// <summary>RF-ADM-01: una tarifa nueva cierra la anterior; nunca la reescribe.</summary>
    [Fact]
    public void Rf_Adm_01_VersionDeTarifa()
    {
        var hoy = D("2026-11-13");
        NuevaTarifa Nueva(string desde) => NuevaTarifa.Nueva(TipoTramite.Cedula, " Cédula  catastral ", Dinero.Parse("1000.00"), UnidadCobro.Pesos, D(desde), hoy);
        Assert.Throws<Validacion>(() => Nueva("2026-11-12")); // no retroactiva
        var n = Nueva("2026-11-13");
        Assert.Equal("Cédula catastral", n.Concepto);
        Assert.Null(n.VersionACerrar([]));
        Assert.Equal(1, n.VersionACerrar([T(1, "2026-01-01", null)]));
        Assert.Throws<Conflicto>(() => n.VersionACerrar([T(1, "2026-11-13", null)]));
        Assert.Throws<Conflicto>(() => n.VersionACerrar([T(1, "2026-01-01", "2026-12-01"), T(2, "2026-12-01", null)]));
        var t = T(1, "2026-01-01", "2026-11-13");
        Assert.True(t.Vigente(D("2026-11-12")) && !t.Vigente(hoy));
    }

    /// <summary>JES-4 (#244): una tarifa en UMA no se publica, porque el cobro en línea no la podría sumar.</summary>
    [Fact]
    public void Jes_4_TarifaEnUmaNoSePublica()
    {
        var hoy = D("2026-12-10");
        var e = Assert.Throws<Validacion>(() => NuevaTarifa.Nueva(TipoTramite.Cedula, "Cédula catastral", Dinero.Parse("10.00"), UnidadCobro.Uma, hoy, hoy));
        Assert.Equal("unidad_cobro", e.Campo);
        Assert.Equal(UnidadCobro.Pesos, NuevaTarifa.Nueva(TipoTramite.Cedula, "Cédula catastral", Dinero.Parse("10.00"), UnidadCobro.Pesos, hoy, hoy).UnidadCobro);
    }

    [Fact]
    public void CatalogoEnOrdenYSinSecretos()
    {
        var t = TablaCatalogo.DesdeObjetos(["clave", "nombre", "token_api"], [J("""{"nombre": "INE", "clave": "INE", "token_api": "s3cr3t"}""")], 1);
        Assert.Equal<IEnumerable<string?>>(["INE", "INE", ReglasAdministracion.Oculto], t.Filas[0]);
    }

    // ---- Propias de C#: el texto de los valores debe salir como serde_json::Value::to_string ----

    [Theory]
    [InlineData("969.98", "969.98")]
    [InlineData("100.00", "100.0")]
    [InlineData("0", "0")]
    [InlineData("-7", "-7")]
    [InlineData("1e3", "1000.0")]
    [InlineData("0.001", "0.001")]
    // Verificados con serde_json real (Rust 1.x): la científica empieza en 1e-6 y en 1e16, con signo.
    [InlineData("0.00001", "0.00001")]
    [InlineData("0.000001", "1e-6")]
    [InlineData("1e15", "1000000000000000.0")]
    [InlineData("123456789012345680.0", "1.2345678901234568e+17")]
    [InlineData("1.5e300", "1.5e+300")]
    [InlineData("12345678901234567890", "12345678901234567890")]
    [InlineData("1e16", "1e+16")]
    [InlineData("1234567890123456.0", "1234567890123456.0")]
    public void NumerosComoSerde(string crudo, string esperado) => Assert.Equal(esperado, JsonSerde.Numero(crudo));

    [Fact]
    public void ObjetosCompactosConLlavesOrdenadas()
    {
        Assert.Equal("""{"a":[1,2.5,true,null],"b":"Cédula \"x\"\n"}""", JsonSerde.Compacto(J("""{ "b": "Cédula \"x\"\n", "a": [1, 2.50, true, null] }""")));
        Assert.Equal("hola", JsonSerde.Texto(J("\"hola\"")));
        Assert.Null(JsonSerde.Texto(J("null")));
        // Un entero y un flotante con el mismo valor son distintos en serde.
        Assert.False(JsonSerde.Iguales(J("1"), J("1.0")));
        Assert.True(JsonSerde.Iguales(J("""{"a":1,"b":2}"""), J("""{"b":2,"a":1}""")));
    }
}
