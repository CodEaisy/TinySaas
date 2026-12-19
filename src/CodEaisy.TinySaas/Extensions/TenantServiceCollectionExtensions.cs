using System;
using CodEaisy.TinySaas.Interfaces;
using CodEaisy.TinySaas.Internals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CodEaisy.TinySaas;

/// <summary>Registers services that live for the lifetime of a tenant.</summary>
public static class TenantServiceCollectionExtensions
{
    /// <summary>Register one instance per tenant. Inject ITenantScoped&lt;TService&gt; for disposable services.</summary>
    public static IServiceCollection AddTenantScoped<TService>(this IServiceCollection services)
        where TService : class
        => services.AddTenantScoped<TService, TService>();

    /// <summary>Register an implementation shared across requests for each tenant.</summary>
    public static IServiceCollection AddTenantScoped<TService, TImplementation>(this IServiceCollection services)
        where TService : class
        where TImplementation : class, TService
        => services.AddTenantScoped<TService>(provider => ActivatorUtilities.CreateInstance<TImplementation>(provider));

    /// <summary>Use the tenant's service scope to create one instance per tenant.</summary>
    public static IServiceCollection AddTenantScoped<TService>(this IServiceCollection services,
        Func<IServiceProvider, TService> factory) where TService : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        var key = new object();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<TenantScopeCache>();
        services.TryAddScoped<TenantScopeBinding>();
        services.TryAddScoped<TenantScope>(TenantScope.Create);
        services.AddKeyedScoped<TenantEntry<TService>>(key, (provider, _) => new TenantEntry<TService>(factory(provider)));
        services.AddScoped<ITenantScoped<TService>>(request => TenantScope.Resolve<TService>(request, key));

        return services.AddScoped<TService>(request =>
        {
            var service = TenantScope.Resolve<TService>(request, key).Value;
            // DI would otherwise track the same disposable in every request scope.
            if (service is IDisposable or IAsyncDisposable)
                throw new InvalidOperationException(
                    $"Inject ITenantScoped<{typeof(TService).Name}> to access a disposable tenant service.");

            return service;
        });
    }

    /// <summary>Use the current tenant and its service scope to create one instance per tenant.</summary>
    public static IServiceCollection AddTenantScoped<TService>(this IServiceCollection services,
        Func<IServiceProvider, ITenant, TService> factory) where TService : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        return services.AddTenantScoped(provider => factory(provider, TenantScope.CurrentTenant(provider)));
    }
}
