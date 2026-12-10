using Catastro.Core;
using Catastro.Core.Tramites;

namespace Catastro.Api.Infra;

/// <summary>
/// Doble de la Lista Nominal (DIO-8). Todavía no hay proveedor elegido ni llave, así que es el único que se usa.
/// Solo conoce cuatro CIC inventados: con cualquier otro no contesta, para que nadie tome su respuesta por real
/// ni lo use con la credencial de una persona.
/// </summary>
public sealed class VerificadorIneSimulado : IVerificadorIne
{
    public const string CicVigente = "900000001";
    public const string CicNoVigente = "900000002";
    public const string CicNoEncontrada = "900000003";
    public const string CicSinRespuesta = "900000004";

    public bool Simulado => true;

    public Task<ResultadoIne> Consultar(NumerosIne numeros, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(numeros);
        return numeros.Cic switch
        {
            CicVigente => Task.FromResult(ResultadoIne.Vigente),
            CicNoVigente => Task.FromResult(ResultadoIne.NoVigente),
            CicNoEncontrada => Task.FromResult(ResultadoIne.NoEncontrada),
            CicSinRespuesta => throw new TimeoutException("el simulador hace como que el proveedor no contesta"),
            _ => throw new Validacion("cic", "El simulador solo acepta CIC de prueba"),
        };
    }
}
