using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using CodEaisy.TinySaas.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace CodEaisy.TinySaas.Internals;

internal sealed class TenantServiceProviders<T> : IDisposable, IAsyncDisposable where T : ITenant
{
    private readonly ConcurrentDictionary<string, Lazy<ServiceProvider>> _providers = new(StringComparer.Ordinal);
    private readonly Action<T, IServiceCollection> _configure;
    private readonly Lazy<ServiceDescriptor[]> _applicationServices;

    public TenantServiceProviders(IServiceProvider root, IServiceCollection services, Action<T, IServiceCollection> configure)
    {
        _configure = configure;
        _applicationServices = new(() => ApplicationServices.Snapshot(root, services));
    }

    public ServiceProvider GetProvider(T tenant)
    {
        var identifier = tenant.Identifier;
        var entry = _providers.GetOrAdd(identifier, static (_, state) =>
            new Lazy<ServiceProvider>(() => state.Cache.BuildProvider(state.Tenant)), (Cache: this, Tenant: tenant));

        try
        {
            return entry.Value;
        }
        catch
        {
            // A failed initialization may be retried. Never remove another request's replacement.
            _providers.TryRemove(new KeyValuePair<string, Lazy<ServiceProvider>>(identifier, entry));
            throw;
        }
    }

    private ServiceProvider BuildProvider(T tenant)
    {
        var local = new ServiceCollection();
        _configure(tenant, local);
        if (local.Count == 0)
            return null;

        IServiceCollection services = new ServiceCollection();
        foreach (var descriptor in _applicationServices.Value)
            services.Add(descriptor);
        foreach (var descriptor in local)
            services.Add(descriptor);

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public void Dispose()
    {
        foreach (var provider in _providers.Values)
            if (provider.IsValueCreated && provider.Value != null)
                provider.Value.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var provider in _providers.Values)
            if (provider.IsValueCreated && provider.Value != null)
                await provider.Value.DisposeAsync().ConfigureAwait(false);
    }
}
