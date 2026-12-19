using System;
using System.Security.Claims;
using CodEaisy.TinySaas.Authorization;
using CodEaisy.TinySaas.Extensions;
using CodEaisy.TinySaas.MissingTenants;
using CodEaisy.TinySaas.Resolvers;
using CodEaisy.TinySaas.Samples.WebApi.Authentication;
using CodEaisy.TinySaas.Samples.WebApi.Authorization;
using CodEaisy.TinySaas.Samples.WebApi.Options;
using CodEaisy.TinySaas.Samples.WebApi.Services;
using CodEaisy.TinySaas.Stores;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CodEaisy.TinySaas.Samples.WebApi
{
    public class Startup
    {
        private const string _tenancyConfig = "TenancyConfig";

        public Startup(IConfiguration configuration)
        {
            Configuration = configuration;
        }

        public IConfiguration Configuration { get; }

        // This method gets called by the runtime. Use this method to add services to the container.
        public void ConfigureServices(IServiceCollection services)
        {
            // required to use ConfigTenancyStore
            services
                .AddOptions<ConfigTenancyOptions<SimpleTenant>>()
                .Bind(Configuration.GetSection(_tenancyConfig));

            // add multitenancy support,
            // added Tenant Model, Tenant Store provider, and resolution strategy
            services
                .AddMultitenancy<
                    SimpleTenant,
                    ConfigTenantStore<SimpleTenant>,
                    QueryResolutionStrategy
                >()
                .AddPerTenantAuthorization();

            // add app level option
            services.AddOptions<AppOption>().Bind(Configuration.GetSection(AppOption.Key));

            // add global singleton service
            services.AddSingleton<AppSingleton>();
            services.AddTenantScoped<TenantSingleton>();
            services.AddScoped<AppScoped>();

            services.ConfigureTenant<TenantOption>((_, options) => options.Value = Guid.NewGuid());

            services.AddAuthentication(SimpleAuthenticationOptions.DefaultScheme).AddSimpleAuth();
            services
                .AddAuthorizationBuilder()
                .AddPolicy(Policies.SimpleAuth, policy => policy.RequireClaim(ClaimTypes.Actor));

            services.AddControllers();
        }

        // This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
        public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
        {
            if (env.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();
            }

            // Resolve the tenant before any middleware that needs tenant services.
            app.UseMultitenancy<SimpleTenant>()
                .UseMissingTenantHandler<
                    RedirectMissingTenantHandler,
                    RedirectMissingTenantOptions
                >(options => options.RedirectUrl = "https://github.com/codeprefect");

            app.UsePerTenantAuthentication();

            app.UseRouting();

            app.UsePerTenantAuthorization<SampleAuthorizationMiddleware>();

            app.UseEndpoints(endpoints =>
            {
                endpoints.MapControllers();
            });
        }
    }
}
