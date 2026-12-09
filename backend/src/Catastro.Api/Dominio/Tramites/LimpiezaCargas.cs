using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Trabajos;
using Catastro.Core;
using Catastro.Core.Puertos;

namespace Catastro.Api.Dominio.Tramites;

/// <summary>
/// Trabajo <c>limpiar_carga</c> (DIO-6): lo encola la subida de un documento antes de guardar el archivo. Si cuando
/// corre ningún documento del expediente apunta a ese archivo, la carga falló a la mitad y el archivo se borra.
/// </summary>
public sealed class ManejadorLimpiarCarga(PgSistema pg, IArchivos archivos) : IManejadorTrabajo
{
    public string Tipo => "limpiar_carga";

    public async Task Ejecutar(Trabajo trabajo, CancellationToken ct)
    {
        var llave = ((LimpiarCarga)trabajo).Llave;
        bool registrado;
        await using (var tx = await pg.Iniciar(Contexto.Sistema(), ct))
        {
            registrado = await tx.ArchivoRegistrado(llave, ct);
            await tx.Confirmar(ct);
        }
        if (!registrado)
        {
            await archivos.Borrar(llave, ct);
        }
    }
}
