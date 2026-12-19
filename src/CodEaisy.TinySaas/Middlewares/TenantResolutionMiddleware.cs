using System.Threading.Tasks;
using CodEaisy.TinySaas.Extensions;
using CodEaisy.TinySaas.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CodEaisy.TinySaas.Middlewares
{
    /// <summary>
    /// tenant resolution middleware
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public class TenantResolutionMiddleware<T> where T : ITenant
    {
        /// <summary>
        /// request delegate
        /// </summary>
        protected readonly RequestDelegate _next;

        /// <summary>
        /// logger
        /// </summary>
        protected readonly ILogger<TenantResolutionMiddleware<T>> _logger;

        /// <summary>
        /// ctor
        /// </summary>
        /// <param name="next"></param>
        /// <param name="logger"></param>
        public TenantResolutionMiddleware(
            RequestDelegate next,
            ILogger<TenantResolutionMiddleware<T>> logger)
        {
            Ensure.Argument.NotNull(next, nameof(next));
            Ensure.Argument.NotNull(logger, nameof(logger));

            _next = next;
            _logger = logger;
        }

        /// <summary>
        /// try to resolve tenant, add it to <see cref="HttpContext"/> when available
        /// </summary>
        /// <param name="context"></param>
        public virtual Task Invoke(HttpContext context)
        {
            Ensure.Argument.NotNull(context, nameof(context));

            if (context.Items.TryGetValue(MultitenancyConstants.TenantContextKey, out var current))
            {
                if (current is not T { Enabled: true })
                    context.Items.Remove(MultitenancyConstants.TenantContextKey);
                return _next(context);
            }

            var service = context.RequestServices.GetRequiredService<ITenantService<T>>();
            var pending = service.GetTenantAsync();
            if (!pending.IsCompletedSuccessfully)
                return AwaitResolution(context, pending);

            var tenant = pending.GetAwaiter().GetResult();
            return Continue(context, tenant);
        }

        private async Task AwaitResolution(HttpContext context, ValueTask<T> pending)
        {
            await Continue(context, await pending);
        }

        private Task Continue(HttpContext context, T tenant)
        {
            if (tenant is { Enabled: true })
            {
                context.SetCurrentTenant(tenant);
                _logger.LogDebug("Tenant resolved.");
            }
            else
            {
                _logger.LogDebug("Tenant not resolved.");
            }

            return _next(context);
        }
    }
}
