using Catastro.Core.Valores;

namespace Catastro.Core.Tramites;

/// <summary>
/// Los dos números del reverso de la credencial con los que se pregunta su vigencia (RF-DOC-03).
/// Solo sirven para consultar: no se guardan ni van a un registro.
/// </summary>
public sealed class NumerosIne
{
    public string Cic { get; }
    public string Ciudadano { get; }

    private NumerosIne(string cic, string ciudadano) => (Cic, Ciudadano) = (cic, ciudadano);

    public static NumerosIne Nuevos(string? cic, string? ciudadano) =>
        new(NueveDigitos("cic", cic), NueveDigitos("identificador_ciudadano", ciudadano));

    private static string NueveDigitos(string campo, string? texto)
    {
        var t = (texto ?? "").Trim();
        return t.Length == 9 && t.All(char.IsAsciiDigit) ? t : throw new Validacion(campo, "Son 9 dígitos, sin espacios");
    }
}

/// <summary>La CURP y el nombre que el Gestor copia del frente de la credencial. Tampoco se guardan.</summary>
public sealed class FrenteIne
{
    private readonly Curp _curp;
    private readonly string _nombre;

    private FrenteIne(Curp curp, string nombre) => (_curp, _nombre) = (curp, nombre);

    public static FrenteIne Nuevo(string? curp, string? nombre)
    {
        if (CotejoTitular.Normalizar(nombre ?? "").Length == 0)
        {
            throw new Validacion("nombre", "Escribe el nombre como aparece en la credencial");
        }
        try
        {
            return new FrenteIne(Curp.Nueva(curp ?? ""), nombre!);
        }
        catch (ErrorValor e)
        {
            throw Validacion.En("curp", e);
        }
    }

    public CotejoIne Cotejar(PersonaCuenta persona)
    {
        ArgumentNullException.ThrowIfNull(persona);
        return new(_curp.Valor == persona.Curp, CotejoTitular.Coincide(_nombre, persona.Nombre));
    }
}

/// <summary>De quién debe ser la credencial: la persona de la cuenta que pidió el trámite, o el titular si la cuenta es de una empresa o notaría.</summary>
public sealed record PersonaCuenta(string? Curp, string Nombre);

/// <summary>Si la credencial es de la persona de la cuenta. Lo que no cuadra lo decide el Gestor.</summary>
public sealed record CotejoIne(bool Curp, bool Nombre);

/// <summary>Lo que responde el proveedor. Si no contesta es una excepción, nunca «no encontrada».</summary>
public enum ResultadoIne
{
    Vigente,
    NoVigente,
    NoEncontrada,
}

/// <summary>Vigencia de una credencial en la Lista Nominal, vía proveedor (ERS §9.1).</summary>
public interface IVerificadorIne
{
    /// <summary>Responde un doble: la pantalla y la base lo dicen.</summary>
    bool Simulado { get; }

    Task<ResultadoIne> Consultar(NumerosIne numeros, CancellationToken ct = default);
}

/// <summary>Una consulta hecha por un Gestor sobre la INE de un expediente.</summary>
public sealed record ConsultaIne(DocumentoId Documento, ResultadoIne Resultado, bool Simulada, CotejoIne Cotejo, string Consulto, DateTimeOffset ConsultadoEn);

/// <summary>Lo necesario para decidir si un documento se puede consultar.</summary>
public sealed record DocumentoPorConsultar(UsuarioId Solicitante, EstadoTramite Tramite, EstadoDocumento Documento, string? Validador, PersonaCuenta Persona);

public interface IRepoIne
{
    /// <summary><c>null</c> si el trámite o el documento no existen para quien pregunta (RLS).</summary>
    Task<DocumentoPorConsultar?> DocumentoPorConsultar(string folio, DocumentoId id, CancellationToken ct = default);

    Task<ConsultaIne> GuardarConsultaIne(DocumentoId id, UsuarioId gestor, ResultadoIne resultado, bool simulada, CotejoIne cotejo, CancellationToken ct = default);

    /// <summary>De la más nueva a la más vieja; <c>null</c> si el trámite no existe para quien pregunta.</summary>
    Task<IReadOnlyList<ConsultaIne>?> ConsultasIne(string folio, CancellationToken ct = default);
}
