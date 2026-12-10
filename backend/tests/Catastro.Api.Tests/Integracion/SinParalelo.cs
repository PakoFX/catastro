namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// Pruebas que leen un estado global de la base, como «todos los Gestores activos», y no aguantan que otra clase
/// lo cambie a la mitad. xUnit corre esta colección sola, después de las que van en paralelo (#522).
/// </summary>
[CollectionDefinition(Nombre, DisableParallelization = true)]
public sealed class SinParalelo
{
    public const string Nombre = "Sin paralelo";
}
