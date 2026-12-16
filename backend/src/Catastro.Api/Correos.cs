using System.Text;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;

namespace Catastro.Api;

/// <summary>
/// Plantilla institucional de los correos (identidad SND: guinda #9B2247, dorado #A57F2C). Tablas y
/// estilos en línea: es lo único que respetan Gmail, Outlook y Apple Mail. El logo va como imagen en
/// línea <c>cid:logo</c> (lo adjunta el adaptador de Resend). Nunca lleva CURP, RFC ni datos del predio.
/// Portado de crates/api/src/correos.rs: el HTML sale igual.
/// </summary>
public sealed record Plantilla(
    string Asunto,
    string Titulo,
    IReadOnlyList<string> Parrafos,
    (string Texto, string Url)? Boton,
    string Nota)
{
    public const string LogoCid = "logo";
    public const string Leyenda = "PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL";

    /// <summary>PNG del logo (recurso incrustado <c>Recursos/logo-correo.png</c>).</summary>
    public static byte[] LogoPng { get; } = LeerLogo();

    private static byte[] LeerLogo()
    {
        using var s = typeof(Plantilla).Assembly.GetManifestResourceStream("logo-correo.png")
            ?? throw new InvalidOperationException("falta el recurso logo-correo.png");
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    /// <summary>Escapa como la función <c>esc</c> de Rust (incluye la comilla simple como <c>&amp;#39;</c>).</summary>
    private static string Esc(string s) => s.Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal)
        .Replace("'", "&#39;", StringComparison.Ordinal);

    public EnviarCorreo Mensaje(Correo para) => new(para, Asunto, Html(), Texto());

    public string Html()
    {
        var parrafos = string.Concat(Parrafos.Select(p =>
            $"""<p style="margin:0 0 16px;font-size:16px;line-height:24px;color:#161a1d">{Esc(p)}</p>"""));
        var boton = "";
        if (Boton is var (texto, url))
        {
            var (t, u) = (Esc(texto), Esc(url));
            boton = $"""
                <table role="presentation" cellpadding="0" cellspacing="0" style="margin:8px 0 24px"><tr>
                <td style="background:#9B2247;border-radius:6px"><a href="{u}" style="display:inline-block;padding:14px 28px;font-family:Arial,Helvetica,sans-serif;font-size:16px;font-weight:bold;color:#ffffff;text-decoration:none">{t}</a></td>
                </tr></table>
                <p style="margin:0 0 16px;font-size:13px;line-height:20px;color:#545454">Si el botón no funciona, copia este enlace en tu navegador:<br><a href="{u}" style="color:#9B2247;word-break:break-all">{u}</a></p>
                """;
        }
        return $"""
            <!doctype html>
            <html lang="es"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta name="color-scheme" content="light"><title>{Esc(Asunto)}</title></head>
            <body style="margin:0;padding:0;background:#f6f2ea">
            <div style="display:none;max-height:0;overflow:hidden">{Esc(Parrafos.Count > 0 ? Parrafos[0] : "")}</div>
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#f6f2ea"><tr><td align="center" style="padding:24px 12px">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:600px;background:#ffffff;border-radius:8px;overflow:hidden;font-family:Arial,Helvetica,sans-serif">
            <tr><td style="background:#9B2247;border-bottom:4px solid #A57F2C;padding:20px 24px">
            <img src="cid:{LogoCid}" width="240" alt="H. Ayuntamiento de Coatzacoalcos" style="display:block;width:240px;max-width:100%;height:auto;border:0">
            </td></tr>
            <tr><td style="padding:32px 32px 8px">
            <p style="margin:0 0 4px;font-size:12px;letter-spacing:1px;text-transform:uppercase;color:#A57F2C;font-weight:bold">Catastro Municipal</p>
            <h1 style="margin:0 0 20px;font-family:Georgia,'Times New Roman',serif;font-size:24px;line-height:30px;color:#611232;font-weight:normal">{Esc(Titulo)}</h1>
            {parrafos}{boton}
            <p style="margin:0 0 24px;font-size:13px;line-height:20px;color:#545454">{Esc(Nota)}</p>
            </td></tr>
            <tr><td style="padding:16px 32px;background:#f3e4e9;font-size:12px;line-height:18px;color:#611232">
            H. Ayuntamiento de Coatzacoalcos · Dirección de Catastro<br>
            Este correo se envió automáticamente; no respondas a él.
            </td></tr>
            <tr><td style="padding:10px 32px;background:#611232;font-size:11px;letter-spacing:.5px;color:#ffffff;text-align:center;font-weight:bold">{Leyenda}</td></tr>
            </table>
            </td></tr></table>
            </body></html>
            """;
    }

    public string Texto()
    {
        var t = new StringBuilder($"{Titulo}\n\n");
        foreach (var p in Parrafos)
        {
            t.Append(p).Append("\n\n");
        }
        if (Boton is var (texto, url))
        {
            t.Append(texto).Append(": ").Append(url).Append("\n\n");
        }
        t.Append(Nota).Append("\n\n--\nH. Ayuntamiento de Coatzacoalcos · Dirección de Catastro\n").Append(Leyenda).Append('\n');
        return t.ToString();
    }
}

/// <summary>Los correos del sistema. Un correo nuevo = una función aquí que arma la plantilla.</summary>
public static class Correos
{
    private const string AsuntoVerificacion = "Verifica tu correo · Catastro de Coatzacoalcos";
    private const string AsuntoCambioCorreo = "Confirma tu correo nuevo · Catastro de Coatzacoalcos";
    private const string AsuntoCorreoCambiado = "Tu correo cambió · Catastro de Coatzacoalcos";
    private const string AsuntoBienvenida = "Bienvenido al Catastro de Coatzacoalcos";
    private const string AsuntoYaTienesCuenta = "Ya tienes una cuenta · Catastro de Coatzacoalcos";
    private const string AsuntoIntentoConTuCurp = "Intentaron registrarse con tu CURP · Catastro de Coatzacoalcos";
    private const string AsuntoRecuperacion = "Restablece tu contraseña · Catastro de Coatzacoalcos";
    private const string AsuntoCodigo = "Tu código de verificación · Catastro de Coatzacoalcos";
    private const string AsuntoCuentaBloqueada = "Bloqueamos tu cuenta por 15 minutos · Catastro de Coatzacoalcos";
    private const string AsuntoEnlaceReactivacion = "Tu cuenta está dada de baja · Catastro de Coatzacoalcos";
    private const string AsuntoReactivacionEnRevision = "Recibimos tu solicitud · Catastro de Coatzacoalcos";
    private const string AsuntoReactivada = "Tu cuenta está activa otra vez · Catastro de Coatzacoalcos";
    private const string AsuntoReactivacionRechazada = "Sobre tu solicitud · Catastro de Coatzacoalcos";
    private const string AsuntoInvitacion = "Tu cuenta del Catastro de Coatzacoalcos";
    private const string AsuntoCodigoRecuperacion = "Entraste con un código de recuperación · Catastro de Coatzacoalcos";
    private const string AsuntoBajaSolicitada = "Recibimos tu solicitud de baja · Catastro de Coatzacoalcos";
    private const string AsuntoBajaAceptada = "Dimos de baja tu cuenta · Catastro de Coatzacoalcos";
    private const string AsuntoBajaRechazada = "Sobre tu solicitud de baja · Catastro de Coatzacoalcos";

    /// <summary>
    /// #598: de qué se trata un correo de la cuenta, por su asunto, para que el Administrador vea de un vistazo los de
    /// verificación, los intentos de registro con su correo, los de acceso y los de reactivación. Los demás son de trámites.
    /// </summary>
    public static string Tipo(string asunto) => asunto switch
    {
        AsuntoVerificacion or AsuntoBienvenida or AsuntoCambioCorreo or AsuntoCorreoCambiado => "verificacion",
        AsuntoYaTienesCuenta or AsuntoIntentoConTuCurp => "intento_registro",
        AsuntoRecuperacion or AsuntoCodigo or AsuntoCuentaBloqueada or AsuntoCodigoRecuperacion or AsuntoBajaSolicitada or AsuntoBajaAceptada or AsuntoBajaRechazada => "acceso",
        AsuntoEnlaceReactivacion or AsuntoReactivacionEnRevision or AsuntoReactivada or AsuntoReactivacionRechazada => "reactivacion",
        AsuntoInvitacion => "invitacion",
        _ => "tramite",
    };

    public static EnviarCorreo CambioCorreo(Correo para, string enlace) => new Plantilla(
        AsuntoCambioCorreo,
        "Confirma tu correo nuevo",
        ["Para usar este correo en tu cuenta del Catastro Municipal, abre el enlace. Al confirmar, se cerrarán todas tus sesiones."],
        ("Confirmar mi correo nuevo", enlace),
        "El enlace vence en 24 horas y sirve una sola vez. Si no pediste el cambio, ignora este correo.").Mensaje(para);

    public static EnviarCorreo AvisoCambioCorreo(Correo anterior, Correo nuevo) => new Plantilla(
        AsuntoCorreoCambiado,
        "Tu correo cambió",
        [$"El correo de tu cuenta se cambió a {nuevo.Enmascarado()}."],
        null,
        "Si no fuiste tú, acude a ventanilla.").Mensaje(anterior);

    public static EnviarCorreo CorreoCambiado(Correo para, string enlace) => new Plantilla(
        AsuntoCorreoCambiado,
        "Tu correo cambió",
        ["Ya puedes iniciar sesión con este correo y tu contraseña. Aquí recibirás tus avisos."],
        ("Iniciar sesión", enlace),
        "Si no fuiste tú, acude a ventanilla.").Mensaje(para);

    /// <summary>RF-CTA-04: enlace de verificación (24 h).</summary>
    public static EnviarCorreo Verificacion(Correo para, string enlace) => new Plantilla(
        AsuntoVerificacion,
        "Confirma tu correo",
        ["Recibimos tu registro en el Catastro Municipal de Coatzacoalcos.", "Para activar tu cuenta confirma que este correo es tuyo:"],
        ("Verificar mi correo", enlace),
        "El enlace vence en 24 horas y sirve una sola vez. Si no creaste esta cuenta, ignora este correo.").Mensaje(para);

    /// <summary>
    /// RF-CTA-04: bienvenida al verificar el correo, una sola vez. Dice qué ya puede hacer y que, para ver sus predios,
    /// falta probar quién es (RF-CTA-13). La persona moral no tramita hasta que un Gestor la valide.
    /// </summary>
    public static EnviarCorreo Bienvenida(Correo para, bool moral, string enlace) => moral
        ? new Plantilla(
            AsuntoBienvenida,
            "Tu cuenta está activa",
            [
                "Ya confirmaste tu correo y la cuenta de tu empresa está activa en el Catastro Municipal de Coatzacoalcos.",
                "Antes de pedir trámites o ver los predios de la empresa, un Gestor del Catastro tiene que validar su identidad. Sube el acta constitutiva, el poder del representante, su identificación oficial y la constancia del RFC; te avisaremos por correo en cuanto los revisemos.",
            ],
            ("Validar la identidad de mi empresa", enlace),
            "Si no creaste esta cuenta, ignora este correo.").Mensaje(para)
        : new Plantilla(
            AsuntoBienvenida,
            "Tu cuenta está activa",
            [
                "Ya confirmaste tu correo y tu cuenta está activa en el Catastro Municipal de Coatzacoalcos.",
                "Desde hoy puedes pedir trámites en línea, como el alta de un predio o una constancia, pagarlos y seguir su avance desde tu cuenta.",
                "Para ver los predios que ya están a tu nombre, falta ligar tu CURP con tus datos del padrón: hazlo con el folio de un recibo de predial tuyo, o sube tu identificación para que un Gestor la revise.",
            ],
            ("Ligar mis predios", enlace),
            "Si no creaste esta cuenta, ignora este correo.").Mensaje(para);

    /// <summary>RF-CTA-13: alguien intentó registrarse con los datos de una cuenta que ya existe.</summary>
    public static EnviarCorreo YaTienesCuenta(Correo para, string enlace) => new Plantilla(
        AsuntoYaTienesCuenta,
        "Ya tienes una cuenta",
        ["Alguien intentó crear una cuenta con tus datos, pero ya tienes una en el Catastro Municipal.", "Si fuiste tú, inicia sesión con tu correo o elige una contraseña nueva:"],
        ("Recuperar mi contraseña", enlace),
        "Si no fuiste tú, ignora este correo: tu cuenta no cambió.").Mensaje(para);

    /// <summary>#606: alguien intentó crear otra cuenta con la CURP de esta persona. No dice quién ni con qué correo.</summary>
    public static EnviarCorreo IntentoConTuCurp(Correo para, string enlace) => new Plantilla(
        AsuntoIntentoConTuCurp,
        "Intentaron crear otra cuenta con tu CURP",
        ["Alguien intentó crear una cuenta nueva en el Catastro Municipal con tu CURP, pero tú ya tienes una con este correo.", "Si fuiste tú, inicia sesión con tu correo o tu CURP, o elige una contraseña nueva:"],
        ("Recuperar mi contraseña", enlace),
        "Si no fuiste tú, tu cuenta no cambió y no se creó otra. Si crees que alguien usa tus datos, acude a las oficinas del Catastro Municipal.").Mensaje(para);

    /// <summary>RF-TRA-12: código para aceptar la constancia. El código no va en el asunto.</summary>
    public static EnviarCorreo Aceptacion(Correo para, string folio, string codigo) => new Plantilla(
        $"Acepta tu solicitud · {folio}", "Acepta tu solicitud",
        [$"Escribe este código en tu trámite {folio} para aceptar la solicitud de la constancia:", codigo],
        null, "Vence en 30 minutos. Si no pediste la constancia, ignora este correo.").Mensaje(para);

    /// <summary>#683: al Gestor, cuando le asignan o le quitan un caso. El motivo se lee dentro del sistema.</summary>
    public static EnviarCorreo CasoMovido(Correo para, string folio, bool recibe, string enlace) => new Plantilla(
        $"{(recibe ? "Te asignaron un caso" : "Un caso pasó a otro Gestor")} · {folio}", recibe ? "Te asignaron un caso" : "Un caso pasó a otro Gestor",
        [recibe ? $"Ahora llevas el trámite {folio}." : $"Ya no llevas el trámite {folio}: lo tiene otro Gestor.",
         "El motivo está en el historial del caso."],
        ("Ver el caso", enlace), "Recibes este aviso porque atiendes trámites en el Catastro Municipal de Coatzacoalcos.").Mensaje(para);

    /// <summary>#917: asunto del aviso de casos sin Gestor; con él se cuida que salga una vez al día.</summary>
    public const string AsuntoSinGestores = "Hay trámites sin Gestor · Catastro de Coatzacoalcos";

    /// <summary>#917 (RF-CAS-05): hay casos que el reparto no pudo asignar porque no hay ningún Gestor disponible.</summary>
    public static EnviarCorreo SinGestores(Correo para, int casos, string enlace) => new Plantilla(
        AsuntoSinGestores, "Hay trámites sin Gestor",
        [casos == 1 ? "Un trámite espera revisión y no hay ningún Gestor disponible para recibirlo." : $"{casos} trámites esperan revisión y no hay ningún Gestor disponible para recibirlos.",
         "Revisa que haya Gestores activos que ya hayan entrado al sistema con su segundo factor. El reparto lo vuelve a intentar cada hora."],
        ("Ver la bandeja", enlace), "Recibes este aviso porque diriges o administras el Catastro Municipal de Coatzacoalcos.").Mensaje(para);

    /// <summary>#923 (RF-CAS-07): al Gestor, cuando le llega una consulta o un mensaje nuevo. El texto se lee dentro del sistema.</summary>
    public static EnviarCorreo ConsultaParaGestor(Correo para, bool nueva, string? folio, string enlace) => new Plantilla(
        $"{(nueva ? "Consulta nueva" : "Mensaje nuevo en una consulta")}{(folio is null ? "" : $" · {folio}")}", nueva ? "Tienes una consulta nueva" : "Te escribieron en una consulta",
        [folio is null ? "Un ciudadano tiene una duda general y te tocó atenderla." : $"El solicitante del trámite {folio} tiene una duda.",
         $"Contéstale lo antes posible: el plazo de respuesta es de {Core.Tramites.ReglasConsulta.DiasRespuesta} días hábiles."],
        ("Ver la consulta", enlace), "Recibes este aviso porque atiendes trámites en el Catastro Municipal de Coatzacoalcos.").Mensaje(para);

    /// <summary>#923 (RF-CAS-07): al ciudadano, cuando el Gestor le contesta. Sin el contenido: solo el enlace.</summary>
    public static EnviarCorreo ConsultaRespondida(Correo para, string? folio, string enlace) => new Plantilla(
        $"Te respondió un Gestor{(folio is null ? "" : $" · {folio}")} · Catastro de Coatzacoalcos", "Te respondió un Gestor",
        [folio is null ? "Un Gestor del Catastro contestó tu consulta." : $"Un Gestor del Catastro contestó tu consulta sobre el trámite {folio}.",
         "Entra al portal para leer su respuesta."],
        ("Ver la respuesta", enlace), "Recibes este aviso porque escribiste una consulta en el Catastro Municipal de Coatzacoalcos.").Mensaje(para);

    /// <summary>RF-CAS-03: fecha de la visita. El domicilio no viaja por correo.</summary>
    public static EnviarCorreo Visita(Correo para, string folio, string cuando, string enlace) => new Plantilla(
        $"Programamos una visita · {folio}", "Programamos una visita",
        [$"Visitaremos el predio de tu trámite {folio} el {cuando} (hora de Coatzacoalcos)."],
        ("Ver mi trámite", enlace), "Recibes este aviso porque iniciaste el trámite en el Catastro Municipal de Coatzacoalcos.").Mensaje(para);

    /// <summary>#628: la visita no procedió. Lo que se encontró se lee dentro del sistema.</summary>
    public static EnviarCorreo VisitaNoProcede(Correo para, string folio, string enlace) => new Plantilla(
        $"La visita no procedió · {folio}", "La visita no procedió",
        [$"En la visita del trámite {folio} el predio no coincidió con lo que se pidió.", "Entra a ver qué se encontró; te avisaremos si hace falta otra visita."],
        ("Ver mi trámite", enlace), "Recibes este aviso porque iniciaste el trámite en el Catastro Municipal de Coatzacoalcos.").Mensaje(para);

    /// <summary>
    /// #921 (RF-MOV-02): se autorizó el cambio de propietario de un predio que era tuyo. Mismos datos que el aviso
    /// de oposición: sin el nombre del comprador ni el folio, solo la clave y el enlace a Mis predios.
    /// </summary>
    public static EnviarCorreo CambioAutorizado(Correo para, string clave, string enlace) => new Plantilla(
        "Se autorizó el cambio de propietario de tu predio",
        "Se autorizó el cambio de propietario",
        [$"La Dirección de Catastro autorizó el cambio de propietario de tu predio {clave}, porque nadie se opuso en el plazo o la oposición se resolvió a favor de quien lo pidió.",
         "Si cediste solo una parte, conservas la tuya y la sigues viendo en Mis predios. Si no reconoces este cambio, acude a la Dirección de Catastro."],
        ("Ir a Mis predios", enlace),
        "Recibes este aviso porque tenías un predio a tu nombre en el Catastro Municipal de Coatzacoalcos.").Mensaje(para);

    /// <summary>
    /// RF-MOV-02 (EVE-12): pidieron un cambio de propietario sobre tu predio. Sin el nombre del
    /// comprador ni el folio: solo la clave, la fecha límite y el enlace a Mis predios.
    /// </summary>
    public static EnviarCorreo AvisoOposicion(Correo para, string clave, DateOnly plazo, string enlace)
    {
        var fecha = plazo.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        return new Plantilla(
            "Pidieron un cambio de propietario sobre tu predio",
            "Pidieron un cambio de propietario",
            [$"Alguien pidió poner a su nombre tu predio {clave}.",
             $"Si no lo vendiste, puedes oponerte desde Mis predios a más tardar el {fecha}."],
            ("Ir a Mis predios", enlace),
            "Recibes este aviso porque tienes un predio a tu nombre en el Catastro Municipal de Coatzacoalcos.").Mensaje(para);
    }

    /// <summary>#638: alguien con los datos del dueño quiere vincular su predio; nada se muestra hasta que acepte.</summary>
    public static EnviarCorreo PermisoDeVinculo(Correo para, string clave, string enlace) => new Plantilla(
        "Piden permiso para ver tu predio", "Piden permiso para ver tu predio",
        [$"Alguien que conoce tus datos y el folio de tu recibo pidió vincular tu predio {clave} a su cuenta.",
         "No verá nada hasta que lo aceptes desde Mis predios. Si no sabes quién es, recházalo."],
        ("Ir a Mis predios", enlace),
        "Recibes este aviso porque tienes un predio a tu nombre en el Catastro Municipal de Coatzacoalcos.").Mensaje(para);

    /// <summary>RF-MOV-09: la controversia sigue abierta.</summary>
    public static EnviarCorreo Controversia(Correo para, string folio, DateOnly? hasta, string enlace) => new Plantilla(
        $"Tu trámite está en controversia · {folio}", "Tu trámite está en controversia",
        [hasta is { } h
            ? $"Para resolver el trámite {folio} hacen falta pruebas. Entrégalas en el Catastro a más tardar el {h.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}."
            : $"El trámite {folio} queda en espera de lo que decida un juez."],
        ("Ver mi trámite", enlace), "Recibes este aviso porque iniciaste el trámite en el Catastro Municipal de Coatzacoalcos.").Mensaje(para);

    /// <summary>RF-MOR-01/02: el Gestor decidió sobre los documentos de identidad.</summary>
    public static EnviarCorreo Identidad(Correo para, string estado, string? motivo, string enlace)
    {
        var (titulo, texto) = estado switch
        {
            "validada" => ("Validamos tu identidad", "Ya puedes usar tu cuenta completa."),
            "observada" => ("Corrige tus documentos", $"Revisamos tus documentos y falta corregir algo: {motivo}"),
            _ => ("No pudimos validar tu identidad", $"Motivo: {motivo}"),
        };
        return new Plantilla($"{titulo} · Catastro de Coatzacoalcos", titulo, [texto], ("Ver mi cuenta", enlace),
            "Si no reconoces esta cuenta, ignora este correo.").Mensaje(para);
    }

    /// <summary>RF-CTA-07: enlace para restablecer la contraseña (30 min).</summary>
    public static EnviarCorreo Recuperacion(Correo para, string enlace) => new Plantilla(
        AsuntoRecuperacion,
        "Restablece tu contraseña",
        ["Alguien pidió restablecer la contraseña de tu cuenta del Catastro Municipal.", "Si fuiste tú, elige una contraseña nueva:"],
        ("Elegir contraseña nueva", enlace),
        "El enlace vence en 30 minutos y sirve una sola vez. Si no lo pediste, ignora este correo: tu contraseña no cambia.").Mensaje(para);

    /// <summary>
    /// #768: la cuenta se bloqueó por intentos fallidos. Solo lo recibe el dueño: el ingreso responde igual a todos y no
    /// dice cuánto falta (RF-CTA-10).
    /// </summary>
    /// <summary>#914: la solicitud de baja ya está con la administración; la cuenta sigue activa.</summary>
    public static EnviarCorreo BajaSolicitada(Correo para) => new Plantilla(
        AsuntoBajaSolicitada,
        "Tu solicitud de baja está en revisión",
        [
            "La administración del Catastro Municipal tiene tu solicitud para dar de baja tu cuenta.",
            "Mientras la revisa, tu cuenta sigue activa. Te avisaremos por correo en cuanto la decida.",
        ],
        null,
        "Si no la pediste tú, cambia tu contraseña y acude al Catastro con tu identificación oficial.").Mensaje(para);

    /// <summary>#914: el Administrador aceptó la baja o rechazó la solicitud, con su motivo.</summary>
    public static EnviarCorreo BajaDecidida(Correo para, bool aprobada, string motivo) => aprobada
        ? new Plantilla(
            AsuntoBajaAceptada,
            "Dimos de baja tu cuenta",
            [
                "La administración del Catastro Municipal aceptó tu solicitud: tu cuenta quedó dada de baja y se cerraron todas sus sesiones.",
                $"Motivo: {motivo}",
                "Tus predios, recibos y trámites terminados siguen en el padrón del municipio. Si cambias de opinión, en el inicio de sesión elige «Olvidé mi contraseña» con tu correo y te mandaremos el enlace para pedir que la reactiven.",
            ],
            null,
            "Si no fuiste tú, acude al Catastro con tu identificación oficial.").Mensaje(para)
        : new Plantilla(
            AsuntoBajaRechazada,
            "No dimos de baja tu cuenta",
            [
                "La administración del Catastro Municipal revisó tu solicitud y decidió no dar de baja tu cuenta, que sigue activa.",
                $"Motivo: {motivo}",
            ],
            null,
            "Si crees que es un error, acude a las oficinas del Catastro Municipal.").Mensaje(para);

    public static EnviarCorreo CuentaBloqueada(Correo para, DateTimeOffset hasta, string enlace) => new Plantilla(
        AsuntoCuentaBloqueada,
        "Bloqueamos tu cuenta por un momento",
        [
            "Hubo 5 intentos seguidos de iniciar sesión en tu cuenta del Catastro Municipal con una contraseña incorrecta.",
            "Por seguridad, la bloqueamos 15 minutos. Podrás volver a entrar a partir de las "
                + hasta.ToOffset(Dominio.Tramites.EmisorDocumentos.HoraLocal).ToString("HH:mm 'del' dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) + ".",
            "Si no fuiste tú, alguien está probando contraseñas: elige una nueva.",
        ],
        ("Elegir contraseña nueva", enlace),
        "Si fuiste tú y ya la recordaste, solo espera a que pase el bloqueo.").Mensaje(para);

    /// <summary>RF-CTA-15 (#889): se usó un código de recuperación del segundo factor; dice cuántos quedan.</summary>
    public static EnviarCorreo CodigoRecuperacionUsado(Correo para, int restantes, string enlace) => new Plantilla(
        AsuntoCodigoRecuperacion,
        "Entraste con un código de recuperación",
        [
            "Se inició sesión en tu cuenta del Catastro Municipal con uno de tus códigos de recuperación, en lugar del código de tu app autenticadora.",
            restantes switch
            {
                0 => "Ya no te quedan códigos sin usar: genera otros desde tu cuenta.",
                1 => "Te queda 1 código sin usar.",
                _ => $"Te quedan {restantes} códigos sin usar.",
            },
            "Si perdiste tu app autenticadora, vuelve a configurarla al entrar.",
        ],
        ("Entrar al Catastro", enlace),
        "Si no fuiste tú, cambia tu contraseña y avisa al Administrador.").Mensaje(para);

    /// <summary>#592: enlace para pedir que se reactive una cuenta dada de baja.</summary>
    public static EnviarCorreo EnlaceReactivacion(Correo para, string enlace) => new Plantilla(
        AsuntoEnlaceReactivacion,
        "Tu cuenta está dada de baja",
        [
            "Alguien intentó usar tu cuenta del Catastro Municipal, pero la administración la dio de baja.",
            "Si fuiste tú y la quieres de vuelta, cuéntanos por qué. La administración revisa tu solicitud y te avisa por correo:",
        ],
        ("Pedir que reactiven mi cuenta", enlace),
        "El enlace vence en 24 horas y sirve una sola vez. Si no fuiste tú, ignora este correo: tu cuenta no cambia.").Mensaje(para);

    /// <summary>#592: la solicitud de reactivación ya está con la administración.</summary>
    public static EnviarCorreo ReactivacionEnRevision(Correo para) => new Plantilla(
        AsuntoReactivacionEnRevision,
        "Tu solicitud está en revisión",
        [
            "La administración del Catastro Municipal tiene tu solicitud para reactivar tu cuenta.",
            "Te avisaremos por correo en cuanto la revise. Mientras tanto no necesitas hacer nada más.",
        ],
        null,
        "Si no la pediste, ignora este correo: tu cuenta no cambia.").Mensaje(para);

    /// <summary>#592: el Administrador reactivó la cuenta o rechazó la solicitud.</summary>
    public static EnviarCorreo ReactivacionDecidida(Correo para, bool aprobada, string motivo, string enlace, bool bloqueada = false) => aprobada
        ? new Plantilla(
            AsuntoReactivada,
            "Reactivamos tu cuenta",
            [
                bloqueada
                    ? "La administración del Catastro Municipal reactivó tu cuenta, pero sigue bloqueada como antes de la baja. Para poder entrar, acude al Catastro."
                    : "La administración del Catastro Municipal reactivó tu cuenta. Ya puedes iniciar sesión con tu correo y tu contraseña.",
                $"Motivo: {motivo}",
            ],
            ("Iniciar sesión", enlace),
            "Si no recuerdas tu contraseña, en la pantalla de inicio de sesión puedes elegir una nueva.").Mensaje(para)
        : new Plantilla(
            AsuntoReactivacionRechazada,
            "No reactivamos tu cuenta",
            [
                "La administración del Catastro Municipal revisó tu solicitud y decidió no reactivar tu cuenta.",
                $"Motivo: {motivo}",
            ],
            null,
            "Si crees que es un error, acude a las oficinas del Catastro Municipal.").Mensaje(para);

    /// <summary>RF-CTA-11: código que acompaña al enlace de recuperación. El código no va en el asunto.</summary>
    public static EnviarCorreo Codigo(Correo para, string codigo) => new Plantilla(
        AsuntoCodigo,
        "Tu código de verificación",
        ["Escribe este código en la página donde eliges tu contraseña:", codigo],
        null,
        "Sirve una sola vez y solo con el enlace que abriste. Nadie del Ayuntamiento te lo va a pedir.").Mensaje(para);

    /// <summary>Invitación a una cuenta del personal: elige su contraseña con el mismo flujo de restablecer.</summary>
    public static EnviarCorreo Invitacion(Correo para, string rol, string enlace) => new Plantilla(
        AsuntoInvitacion,
        "Activa tu cuenta",
        [$"La Dirección de Catastro te dio de alta en el sistema con el rol de {rol}.", "Elige tu contraseña para entrar. Después activarás el segundo factor (TOTP)."],
        ("Elegir contraseña", enlace),
        "El enlace vence en 72 horas y sirve una sola vez. Si vence, usa «¿Olvidaste tu contraseña?» en la página de ingreso.").Mensaje(para);

    private static string NombreTramite(TipoTramite t) => t switch
    {
        TipoTramite.Cedula => "cédula catastral",
        TipoTramite.NoAdeudo => "constancia de no adeudo",
        TipoTramite.Alta => "alta de predio",
        TipoTramite.CambioPropietario => "cambio de propietario",
        TipoTramite.Fusion => "fusión de predios",
        TipoTramite.Subdivision => "subdivisión de predio",
        TipoTramite.Baja => "baja de predio",
        TipoTramite.Predial => "pago de predial",
        _ => "cambio de zona",
    };

    /// <summary>
    /// Aviso al solicitante: su trámite cambió de estado. Solo folio y tipo; el detalle (motivos, montos, predio)
    /// se ve dentro del sistema. <c>null</c> si el estado no se avisa.
    /// </summary>
    /// <param name="diferencia">La orden por pagar es la diferencia de un alta que midió más (RF-MOV-08, #490). Sin cifras:
    /// las superficies se ven en la orden de pago, dentro del sistema.</param>
    public static EnviarCorreo? AvisoTramite(Correo para, string folio, TipoTramite tipo, EstadoTramite estado, string enlace, bool diferencia = false)
    {
        var documento = tipo is TipoTramite.Cedula or TipoTramite.NoAdeudo;
        (string Asunto, string Titulo, string Detalle)? t = estado switch
        {
            EstadoTramite.PorPagar when diferencia => ("Falta pagar una diferencia", "Falta pagar una diferencia",
                "Al medir tu terreno, Catastro encontró que es más grande de lo que dice tu escritura, así que se suma un cobro por la diferencia. "
                + "Entra para ver el detalle y pagarlo; cuando lo pagues, la Dirección de Catastro podrá autorizar tu alta. "
                + $"Tienes {PlazosExpediente.PlazoDiferencia} días hábiles para pagarlo; si no, tu trámite vence y lo que ya pagaste no se devuelve."),
            EstadoTramite.Recibido => ("Recibimos tu trámite", "Recibimos tu trámite",
                "Te avisaremos por este medio cada vez que cambie de estado."),
            EstadoTramite.Observaciones => ("Tu trámite tiene observaciones", "Tu trámite tiene observaciones",
                // #770: no siempre lo causa una revisión (un documento también vence solo), así que no se nombra a nadie.
                "Hay algo que corregir en tu solicitud, como un dato o un documento que falta o que venció. "
                + "Entra para ver qué es y corrígelo antes de que venza el plazo."),
            EstadoTramite.PorPagar => ("Tu orden de pago está lista", "Ya puedes pagar",
                // #770: según el trámite la autoriza Ventanilla o la Dirección (el alta); el correo habla del Catastro.
                "El Catastro Municipal ya revisó tu solicitud y generó tu orden de pago. Paga en línea con tarjeta, transferencia SPEI o en tienda."),
            // #770: lo encola el recibo oficial en cuanto existe; el predial lleva su propio texto (abajo, como emitido).
            EstadoTramite.Pagado => ("Recibimos tu pago", "Recibimos tu pago",
                "Ya puedes descargar tu recibo oficial. "
                + (documento ? "Te avisaremos por este medio cuando tu documento esté listo." : "Te avisaremos por este medio cuando tu trámite avance.")),
            EstadoTramite.Emitido when tipo == TipoTramite.Predial => ("Recibimos tu pago del predial", "Tu predial quedó pagado",
                "Ya puedes descargar tu recibo."),
            EstadoTramite.Emitido when documento => ("Tu documento está listo", "Tu documento está listo",
                "Tu trámite fue autorizado y firmado. Ya puedes descargar el documento."),
            EstadoTramite.Emitido => ("Tu trámite fue autorizado", "Tu trámite fue autorizado",
                "La Dirección de Catastro autorizó tu trámite y el padrón ya está actualizado."),
            EstadoTramite.Rechazado => ("Tu trámite fue rechazado", "Tu trámite fue rechazado",
                "Entra para ver el motivo. Si corresponde, puedes iniciar una solicitud nueva."),
            EstadoTramite.Vencido => ("Tu trámite venció", "Tu trámite venció",
                "El plazo terminó sin que el trámite se completara. Puedes iniciar uno nuevo cuando quieras."),
            EstadoTramite.Cancelado => ("Tu trámite fue cancelado", "Tu trámite fue cancelado", "Entra para ver el detalle."),
            _ => null,
        };
        return t is var (asunto, titulo, detalle)
            ? new Plantilla(
                $"{asunto} · {folio}",
                titulo,
                [$"Tu solicitud de {NombreTramite(tipo)} con folio {folio}:", detalle],
                ("Ver mi trámite", enlace),
                "Recibes este aviso porque iniciaste el trámite en el Catastro Municipal de Coatzacoalcos.").Mensaje(para)
            : null;
    }

    /// <summary>Avisa al solicitante que se registró la devolución de un cargo.</summary>
    public static EnviarCorreo DevolucionRealizada(Correo para, PagoId pago, string folio, Dinero monto, string enlace) => new Plantilla(
        $"Devolución hecha · {folio}",
        "Devolución hecha",
        [$"Se registró la devolución de ${monto} MXN para el trámite {folio}."],
        ("Ver mi trámite", enlace),
        "Recibes este aviso porque iniciaste el trámite en el Catastro Municipal de Coatzacoalcos.").Mensaje(para) with
    {
        ClaveEnvio = $"devolucion:{enlace}:{pago}"
    };

    /// <summary>Avisa que se canceló el recibo oficial. El motivo queda en el expediente.</summary>
    public static EnviarCorreo AvisoReciboCancelado(Correo para, string folioRecibo, string folioTramite, TipoTramite tipo, string enlace) => new Plantilla(
        $"Se canceló tu recibo oficial · {folioRecibo}",
        "Se canceló tu recibo oficial",
        [$"Se canceló el recibo oficial {folioRecibo} de tu solicitud de {NombreTramite(tipo)} con folio {folioTramite}.", "Entra al sistema para ver tu trámite."],
        ("Ver mi trámite", enlace),
        "Recibes este aviso porque iniciaste el trámite en el Catastro Municipal de Coatzacoalcos.").Mensaje(para);
}

/// <summary>Correo transaccional con Resend (ADR-0002). Nunca se registra el destinatario ni el cuerpo: solo el asunto.</summary>
public sealed partial class Resend(HttpClient http, string llave, string remitente, ILogger<Resend> log) : ICorreos
{
    public async Task Enviar(EnviarCorreo mensaje, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mensaje);
        using var req = new HttpRequestMessage(HttpMethod.Post, "emails")
        {
            Content = JsonContent.Create(new Dictionary<string, object>
            {
                ["from"] = remitente,
                ["to"] = new[] { mensaje.Para.Valor },
                ["subject"] = mensaje.Asunto,
                ["html"] = mensaje.Html,
                ["text"] = mensaje.Texto,
                // Logo como imagen en línea: la plantilla lo pide con `cid:logo`.
                ["attachments"] = new[]
                {
                    new Dictionary<string, string>
                    {
                        ["filename"] = "logo-coatzacoalcos.png",
                        ["content"] = Convert.ToBase64String(Plantilla.LogoPng),
                        ["content_id"] = Plantilla.LogoCid,
                        ["content_type"] = "image/png",
                    },
                },
            }),
        };
        req.Headers.Authorization = new("Bearer", llave);
        // Si Resend aceptó pero la respuesta se perdió, el worker reintenta: con la misma llave, Resend no lo manda dos veces.
        req.Headers.Add("Idempotency-Key", LlaveIdempotencia(mensaje));
        using var r = await http.SendAsync(req, ct);
        if (!r.IsSuccessStatusCode)
        {
            // Resend explica el rechazo en `message` (dominio sin verificar, llave restringida…).
            var detalle = "sin detalle";
            try
            {
                var cuerpo = await r.Content.ReadFromJsonAsync<Dictionary<string, object>>(ct);
                detalle = cuerpo?.GetValueOrDefault("message")?.ToString() ?? detalle;
            }
            catch (System.Text.Json.JsonException)
            {
            }
            throw new HttpRequestException($"resend rechazó el envío: {(int)r.StatusCode}: {detalle}", null, r.StatusCode);
        }
        Enviado(log, mensaje.Asunto);
    }

    /// <summary>Misma llave para el mismo correo (destinatario, asunto y cuerpo); Resend la recuerda 24 h.</summary>
    public static string LlaveIdempotencia(EnviarCorreo m)
    {
        ArgumentNullException.ThrowIfNull(m);
        var contenido = m.ClaveEnvio ?? string.Join('\0', m.Para.Valor, m.Asunto, m.Html, m.Texto);
        var bytes = System.Text.Encoding.UTF8.GetBytes(contenido);
        return "correo-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "correo enviado: «{Asunto}»")]
    private static partial void Enviado(ILogger log, string asunto);

    /// <summary>HttpClient de Resend: base <c>https://api.resend.com/</c> y 5 s de espera.</summary>
    public static HttpClient Cliente(string url = "https://api.resend.com/") =>
        new() { BaseAddress = new Uri(url), Timeout = TimeSpan.FromSeconds(5) };
}
