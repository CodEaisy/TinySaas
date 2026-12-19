using System;
using CodEaisy.TinySaas.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace CodEaisy.TinySaas.Internals;

// A request holds one lease until its DI scope is disposed. The tenant's own
// scope uses a borrowed reference so nested resolutions cannot pin it forever.
internal sealed class TenantScope : IDisposable
{
    private readonly TenantScopeCache _cache;
    private readonly TenantScopeCache.Entry _entry;

    private TenantScope(TenantScopeCache.Entry entry, TenantScopeCache cache = null)
    {
        _entry = entry;
        _cache = cache;
    }

    internal static TenantScope Create(IServiceProvider provider)
    {
        var cache = provider.GetRequiredService<TenantScopeCache>();
        if (ReferenceEquals(provider, cache.Root))
            throw new InvalidOperationException("Resolve tenant-scoped services from a request scope.");

        var binding = provider.GetRequiredService<TenantScopeBinding>();
        return binding.Entry != null
            ? new TenantScope(binding.Entry)
            : new TenantScope(cache.Acquire(CurrentTenant(provider).Identifier), cache);
    }

    public static ITenantScoped<TService> Resolve<TService>(IServiceProvider request, object registrationKey)
        where TService : class
    {
        var lease = request.GetRequiredService<TenantScope>();
        return lease._entry.Scope.ServiceProvider.GetRequiredKeyedService<TenantEntry<TService>>(registrationKey).Reference;
    }

    public static ITenant CurrentTenant(IServiceProvider services)
    {
        var tenant = services.GetRequiredService<ITenantAccessor>().GetTenant();
        if (tenant is not { Enabled: true } || string.IsNullOrEmpty(tenant.Identifier))
            throw new InvalidOperationException("Tenant-scoped services require an enabled tenant with an identifier.");
        return tenant;
    }

    public void Dispose()
    {
        _cache?.Release(_entry);
    }
}

internal sealed class TenantScopeBinding
{
    public TenantScopeCache.Entry Entry { get; set; }
}
