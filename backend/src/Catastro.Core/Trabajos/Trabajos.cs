namespace Catastro.Core.Trabajos;

// Administración de la cola de trabajos (outbox auditoria.cola_trabajo). Portado de crates/core/src/trabajos.rs.
// El estado no es columna: lo deriva auditoria.v_trabajo (migración 0007). Un trabajo que agotó
// max_intentos queda «fallido» (dead letter) hasta que el administrador lo reintenta o lo descarta.

public enum EstadoTrabajo
{
    Pendiente,
    EnCurso,
    Fallido,
    Terminado,
    Descartado,
}

/// <summary>Acción manual del administrador sobre un trabajo.</summary>
public abstract record AccionTrabajo
{
    /// <summary>Vuelve a pendiente con intentos = 0; <c>ultimo_error</c> se conserva hasta el siguiente intento.</summary>
    public sealed record Reintentar : AccionTrabajo;

    /// <summary>Lo da por terminado sin ejecutarlo; queda quién y por qué.</summary>
    public sealed record Descartar(string Motivo) : AccionTrabajo;

    public string Nombre => this is Reintentar ? "reintentar" : "descartar";
}

public static class ReglasTrabajos
{
    /// <summary>
    /// Solo un trabajo fallido se toca a mano: uno pendiente o en curso es del worker, y uno terminado o
    /// descartado ya no tiene vuelta.
    /// </summary>
    public static void Validar(this EstadoTrabajo estado, AccionTrabajo accion)
    {
        ArgumentNullException.ThrowIfNull(accion);
        if (accion is AccionTrabajo.Descartar d && string.IsNullOrWhiteSpace(d.Motivo))
        {
            throw new Validacion("motivo", "Indica por qué se descarta el trabajo");
        }
        if (estado != EstadoTrabajo.Fallido)
        {
            throw new TransicionInvalida("trabajo", EnumBd.Texto(estado), accion.Nombre);
        }
    }
}

/// <summary>Lo que se muestra de un trabajo. Sin payload: trae correos y datos personales.</summary>
public sealed record ResumenTrabajo(
    TrabajoId Id,
    string Tipo,
    EstadoTrabajo Estado,
    short Intentos,
    short MaxIntentos,
    DateTimeOffset EjecutarEn,
    DateTimeOffset? TerminadoEn,
    string? UltimoError,
    DateTimeOffset? DescartadoEn,
    string? MotivoDescarte);

public sealed record FiltroTrabajos(EstadoTrabajo? Estado, string? Tipo);
