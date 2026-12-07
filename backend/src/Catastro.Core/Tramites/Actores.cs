namespace Catastro.Core.Tramites;

// Quién hizo cada paso del trámite (tarea 6 de docs/pendientes.md, puntos 2 y 4 del profe).
// La base da el rol de cada actor y su nombre solo al personal (GES, DIR; migración 0051).
// Aquí se decide la etiqueta: el personal ve nombres; el ciudadano, el rol.

/// <summary>Quién movió un estado, tal como lo entrega la base.</summary>
/// <param name="Rol">Rol base de quien lo hizo; <c>null</c> si lo hizo el sistema.</param>
/// <param name="Nombre">Nombre de la persona; <c>null</c> si quien consulta no es del personal.</param>
/// <param name="EsSolicitante">Lo hizo quien pidió el trámite.</param>
public sealed record ActorEvento(Rol? Rol, string? Nombre, bool EsSolicitante);

public static class ReglasActores
{
    public const string Sistema = "Sistema";
    public const string Solicitante = "Solicitante";

    /// <summary>
    /// Lo que se muestra en «por …» de la línea del tiempo: el nombre si la base lo dio (personal); si no, el rol
    /// («Gestor de casos», «Director»), «Solicitante» o «Sistema». Nunca vacío.
    /// </summary>
    public static string Quien(ActorEvento? actor) => actor switch
    {
        { Nombre: { Length: > 0 } nombre } => nombre.Trim(),
        { EsSolicitante: true } => Solicitante,
        { Rol: { } rol } => rol.Nombre(),
        _ => Sistema,
    };
}
