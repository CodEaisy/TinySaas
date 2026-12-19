using CodEaisy.TinySaas.Interfaces;
using CodEaisy.TinySaas.Middlewares;
using Microsoft.AspNetCore.Builder;

namespace CodEaisy.TinySaas.Extensions;

/// <summary>Multitenancy pipeline extensions.</summary>
public static class ApplicationBuilderExtensions
{
    /// <summary>Resolve the current tenant for downstream middleware and services.</summary>
    public static IApplicationBuilder UseMultitenancy<TTenant>(this IApplicationBuilder app)
        where TTenant : class, ITenant
    {
        return app.UseMiddleware<TenantResolutionMiddleware<TTenant>>();
    }
}
