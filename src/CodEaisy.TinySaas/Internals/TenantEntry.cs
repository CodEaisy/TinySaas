using System;
using System.Threading.Tasks;
using CodEaisy.TinySaas.Interfaces;

namespace CodEaisy.TinySaas.Internals;

// Register a private type so GetKeyedServices<TService>(KeyedService.AnyKey)
// can only see the application's own keyed services.
internal sealed class TenantEntry<TService>(TService value) : IDisposable, IAsyncDisposable
    where TService : class
{
    // The request can hold this reference without taking ownership of the value.
    public ITenantScoped<TService> Reference { get; } = new TenantReference(value);

    public void Dispose()
    {
        if (Reference.Value is IDisposable disposable)
            disposable.Dispose();
        else if (Reference.Value is IAsyncDisposable)
            throw new InvalidOperationException($"Dispose the host asynchronously to release {typeof(TService).Name}.");
    }

    public ValueTask DisposeAsync()
    {
        if (Reference.Value is IAsyncDisposable disposable)
            return disposable.DisposeAsync();

        Dispose();
        return ValueTask.CompletedTask;
    }

    private sealed class TenantReference(TService service) : ITenantScoped<TService>
    {
        public TService Value { get; } = service;
    }
}
