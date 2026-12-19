using CodEaisy.TinySaas.Interfaces;
using CodEaisy.TinySaas.Internals;
using CodEaisy.TinySaas.Middlewares;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace CodEaisy.TinySaas.Extensions;

/// <summary>Multitenancy pipeline extensions.</summary>
public static class ApplicationBuilderExtensions
{
    /// <summary>Resolve the tenant and apply any configured tenant services.</summary>
    public static IApplicationBuilder UseMultitenancy<TTenant>(this IApplicationBuilder app)
        where TTenant : class, ITenant
    {
        app.UseMiddleware<TenantResolutionMiddleware<TTenant>>();
        if (app.ApplicationServices.GetService<TenantServiceProviders<TTenant>>() != null)
            app.UseMiddleware<TenantScopeMiddleware<TTenant>>();
        return app;
    }
}
