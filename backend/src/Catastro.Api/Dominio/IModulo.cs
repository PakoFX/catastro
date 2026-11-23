namespace Catastro.Api.Dominio;

/// <summary>
/// Un módulo de dominio (rebanada vertical, uno por grupo de RF de la ERS). Program los descubre solos:
/// agregar un módulo = crear su carpeta con una clase que implemente esta interfaz, sin tocar Program.
/// Así dos personas pueden trabajar en módulos distintos sin conflictos.
///
/// Estructura de cada módulo (equivale a crates/api/src/dominio/&lt;modulo&gt;):
/// <code>
/// Dominio/Predios/
///   PrediosModulo.cs   IModulo: registra servicios y mapea rutas (el "mod.rs")
///   Rutas.cs           handlers: extraen, llaman al servicio, responden. Sin SQL
///   Servicio.cs        reglas del caso de uso; abre y confirma la transacción
///   Modelo.cs          DTOs de entrada y salida
/// Infra/Postgres/Predios.cs   partial class PgTx : IRepoPredios  (ÚNICO lugar con SQL del módulo)
/// </code>
/// </summary>
public interface IModulo
{
    /// <summary>Servicios propios del módulo (manejadores de trabajos, clientes externos…).</summary>
    static virtual void Registrar(IServiceCollection servicios) { }

    /// <summary>Rutas del módulo bajo <c>/api/v1</c>, con su tag de OpenAPI.</summary>
    static abstract void Mapear(RouteGroupBuilder api);
}
