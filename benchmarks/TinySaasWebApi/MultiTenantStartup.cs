using CodEaisy.TinySaas.Interfaces;
using TinySaasWebApi.Services;
using Microsoft.Extensions.DependencyInjection;

namespace TinySaasWebApi
{
    public class MultitenantStartup : IMultitenantStartup<SimpleTenant>
    {
        public void ConfigureServices(SimpleTenant tenant, IServiceCollection services)
        {
            services.AddSingleton<TenantSingleton>();
        }
    }
}
