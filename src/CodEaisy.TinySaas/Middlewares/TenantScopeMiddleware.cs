using System.Threading.Tasks;
using CodEaisy.TinySaas.Extensions;
using CodEaisy.TinySaas.Interfaces;
using CodEaisy.TinySaas.Internals;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace CodEaisy.TinySaas.Middlewares;

internal sealed class TenantScopeMiddleware<T>(RequestDelegate next, TenantServiceProviders<T> providers)
    where T : class, ITenant
{
    public Task Invoke(HttpContext context)
    {
        var tenant = context.GetCurrentTenant<T>();
        if (tenant == null || string.IsNullOrEmpty(tenant.Identifier))
            return next(context);

        var provider = providers.GetProvider(tenant);
        return provider == null ? next(context) : InvokeInScope(context, provider);
    }

    private async Task InvokeInScope(HttpContext context, ServiceProvider provider)
    {
        var original = context.RequestServices;
        await using var scope = provider.CreateAsyncScope();
        try
        {
            context.RequestServices = scope.ServiceProvider;
            await next(context);
        }
        finally
        {
            context.RequestServices = original;
        }
    }
}
