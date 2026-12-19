using System;
using Microsoft.Extensions.DependencyInjection;
using CodEaisy.TinySaas.Internals;
using CodEaisy.TinySaas.Interfaces;
using Microsoft.Extensions.Hosting;

namespace CodEaisy.TinySaas.Extensions
{
    /// <summary>
    /// host builder extensions
    /// </summary>
    public static class HostBuilderExtensions
    {
        /// <summary>
        /// Configure services once per enabled tenant.
        /// </summary>
        /// <param name="hostBuilder"></param>
        /// <typeparam name="TMultitenantStartup"></typeparam>
        /// <typeparam name="TTenant"></typeparam>
        public static IHostBuilder ConfigureMultitenancy<TMultitenantStartup, TTenant>(this IHostBuilder hostBuilder)
            where TMultitenantStartup : class, IMultitenantStartup<TTenant>, new()
            where TTenant : ITenant
        {
            var multitenantStartup = new TMultitenantStartup();
            hostBuilder.ConfigureMultitenancy<TTenant>(multitenantStartup.ConfigureServices);
            return hostBuilder;
        }

        /// <summary>
        /// add multitenant services via an action
        /// </summary>
        /// <param name="hostBuilder"></param>
        /// <param name="tenantServicesConfiguration"></param>
        /// <typeparam name="TTenant"></typeparam>
        public static IHostBuilder ConfigureMultitenancy<TTenant>(this IHostBuilder hostBuilder,
            Action<TTenant, IServiceCollection> tenantServicesConfiguration)
            where TTenant : ITenant
        {
            ArgumentNullException.ThrowIfNull(tenantServicesConfiguration);
            return hostBuilder.ConfigureServices((_, services) =>
                services.AddSingleton(root =>
                    new TenantServiceProviders<TTenant>(root, services, tenantServicesConfiguration)));
        }
    }
}
