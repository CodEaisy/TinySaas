using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using CodEaisy.TinySaas;
using CodEaisy.TinySaas.Extensions;
using CodEaisy.TinySaas.MissingTenants;
using CodEaisy.TinySaas.Resolvers;
using CodEaisy.TinySaas.Stores;
using TinySaasWebApi.Services;

namespace TinySaasWebApi
{
    public class Startup
    {
        private const string _tenancyConfig = "TenancyConfig";

        // This method gets called by the runtime. Use this method to add services to the container.
        public static void ConfigureServices(IServiceCollection services)
        {
            // required to use ConfigTenancyStore
            services.AddOptions<ConfigTenancyOptions<SimpleTenant>>()
                .BindConfiguration(_tenancyConfig);

            // add multitenancy support,
            // added Tenant Model, Tenant Store provider, and resolution strategy
            services.AddMultitenancy<SimpleTenant, ConfigTenantStore<SimpleTenant>, QueryResolutionStrategy>();

            // add global singleton service
            services.AddSingleton<AppSingleton>();
            services.AddTenantScoped<TenantSingleton>();

            services.AddControllers();
        }

        // This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
        public static void Configure(IApplicationBuilder app)
        {
            // Resolve the tenant before any middleware that needs tenant services.
            app.UseMultitenancy<SimpleTenant>()
                .UseMissingTenantHandler<RedirectMissingTenantHandler, RedirectMissingTenantOptions>(options => options.RedirectUrl = "https://github.com/mimam419");
            app.UseRouting();
            app.UseEndpoints(endpoints =>
            {
                endpoints.MapControllers();
            });
        }
    }
}
