using System.Text.RegularExpressions;

namespace Catastro.Core.Tramites;

/// <summary>
/// #923 (RF-CAS-07): «Hablar con un Gestor». Pocos mensajes, por turnos, y una guía, no un trámite: por aquí no se
/// piden datos personales ni se resuelve nada. La base (0310) aplica las mismas reglas; aquí van los textos y los topes.
/// </summary>
public static partial class ReglasConsulta
{
    /// <summary>Cuántos mensajes manda el ciudadano en una consulta, contando el primero.</summary>
    public const int MensajesCiudadano = 5;

    /// <summary>Días hábiles en los que un Gestor contesta; pasado eso, la consulta sale en alerta en su bandeja.</summary>
    public const int DiasRespuesta = 2;

    public const int TextoMinimo = 2;
    public const int TextoMaximo = 1000;
    public const int NotaMaxima = 500;

    /// <summary>El mensaje sin espacios a los lados. Lanza <see cref="Validacion"/> sobre <c>texto</c>.</summary>
    public static string Texto(string? texto)
    {
        var t = (texto ?? "").Trim();
        var largo = t.EnumerateRunes().Count();
        if (largo < TextoMinimo)
        {
            throw new Validacion("texto", "Escribe tu mensaje");
        }
        return largo > TextoMaximo ? throw new Validacion("texto", $"Máximo {TextoMaximo} caracteres") : t;
    }

    /// <summary>La nota con la que el Gestor cierra la consulta; opcional (<c>null</c> si viene vacía).</summary>
    public static string? Nota(string? nota)
    {
        var n = (nota ?? "").Trim();
        if (n.Length == 0)
        {
            return null;
        }
        return n.EnumerateRunes().Count() > NotaMaxima ? throw new Validacion("nota", $"Máximo {NotaMaxima} caracteres") : n;
    }

    /// <summary>
    /// El enlace del Gestor a una pantalla del propio portal (p. ej. <c>/tramites/cedula</c>); opcional. Nunca a otro
    /// sitio, para que por aquí no se pueda mandar a nadie a una página falsa.
    /// </summary>
    public static string? Enlace(string? enlace)
    {
        var e = (enlace ?? "").Trim();
        if (e.Length == 0)
        {
            return null;
        }
        return e.Length <= 200 && RutaInterna().IsMatch(e) ? e : throw new Validacion("enlace", "Elige una pantalla del portal, por ejemplo /tramites/cedula");
    }

    // Tramos sin vacíos: «//otro» sería otro sitio para el navegador.
    [GeneratedRegex("^(/[A-Za-z0-9_-]+)+/?$")]
    private static partial Regex RutaInterna();
}
