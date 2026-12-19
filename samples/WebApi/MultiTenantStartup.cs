using System;
using System.Security.Claims;
using CodEaisy.TinySaas.Interfaces;
using CodEaisy.TinySaas.Samples.WebApi.Authentication;
using CodEaisy.TinySaas.Samples.WebApi.Authorization;
using CodEaisy.TinySaas.Samples.WebApi.Options;
using CodEaisy.TinySaas.Samples.WebApi.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CodEaisy.TinySaas.Samples.WebApi
{
    public class MultitenantStartup : IMultitenantStartup<SimpleTenant>
    {
        public void ConfigureServices(SimpleTenant tenant, IServiceCollection services)
        {
            services.AddSingleton<TenantSingleton>();

            services.AddOptions<TenantOption>()
                .Configure(options => {
                    options.Value = Guid.NewGuid();
                });

            services.AddAuthentication(options => {
                options.DefaultAuthenticateScheme = SimpleAuthenticationOptions.DefaultScheme;
                options.DefaultChallengeScheme = SimpleAuthenticationOptions.DefaultScheme;
            }).AddSimpleAuth(options => options.AuthSecret = tenant.AuthSecret);

            services.AddAuthorizationCore(options => {
                options.AddPolicy(Policies.SimpleAuth, policy => {
                    policy.RequireClaim(ClaimTypes.Actor);
                });
            });
        }
    }
}
