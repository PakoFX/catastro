using Microsoft.Extensions.Logging;

namespace Catastro.Api.Tests;

/// <summary>Junta lo que se escribe en el log, de todas las categorías.</summary>
internal sealed class LogsDePrueba : ILoggerFactory, ILogger
{
    public List<(LogLevel Nivel, string Texto)> Lineas { get; } = [];

    public void SinSecretos(params string[] secretos)
    {
        foreach (var (_, texto) in Lineas)
        {
            foreach (var s in secretos)
            {
                Assert.DoesNotContain(s, texto, StringComparison.Ordinal);
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => this;

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Lineas.Add((logLevel, formatter(state, exception)));
}
