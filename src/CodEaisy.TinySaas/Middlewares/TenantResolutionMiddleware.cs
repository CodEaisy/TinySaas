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
            Ensure.Argument.NotNullArgument(next, nameof(next));
            Ensure.Argument.NotNullArgument(logger, nameof(logger));

            _next = next;
            _logger = logger;
        }

        /// <summary>
        /// try to resolve tenant, add it to <see cref="HttpContext"/> when available
        /// </summary>
        /// <param name="context"></param>
        public virtual async Task Invoke(HttpContext context)
        {
            Ensure.Argument.NotNullArgument(context, nameof(context));

            if (context.Items.TryGetValue(MultitenancyConstants.TenantContextKey, out var current))
            {
                if (current is not T { Enabled: true })
                    context.Items.Remove(MultitenancyConstants.TenantContextKey);
                await _next(context);
                return;
            }

            var service = context.RequestServices.GetRequiredService<ITenantService<T>>();
            var tenant = await service.GetTenantAsync();
            await Continue(context, tenant);
        }

        private async Task Continue(HttpContext context, T tenant)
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

            await _next(context);
        }
    }
}
