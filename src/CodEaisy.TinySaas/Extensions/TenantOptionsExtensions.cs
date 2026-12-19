using System;
using System.Linq;
using CodEaisy.TinySaas.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CodEaisy.TinySaas;

/// <summary>Configures the default IOptions value for each resolved tenant.</summary>
public static class TenantOptionsExtensions
{
    /// <summary>Apply a configuration action once when a tenant's options are created.</summary>
    public static IServiceCollection ConfigureTenant<T>(this IServiceCollection services, Action<ITenant, T> configure)
        where T : class, new()
    {
        ArgumentNullException.ThrowIfNull(configure);
        Register<T>(services);
        return services.AddSingleton(new ConfigureStep<T>(configure));
    }

    /// <summary>Bind a configuration section selected for the resolved tenant.</summary>
    public static IServiceCollection ConfigureTenant<T>(this IServiceCollection services, Func<ITenant, IConfiguration> section)
        where T : class, new()
    {
        ArgumentNullException.ThrowIfNull(section);
        return services.ConfigureTenant<T>((tenant, value) => section(tenant).Bind(value));
    }

    /// <summary>Run after all configure actions for the tenant.</summary>
    public static IServiceCollection PostConfigureTenant<T>(this IServiceCollection services, Action<ITenant, T> configure)
        where T : class, new()
    {
        ArgumentNullException.ThrowIfNull(configure);
        Register<T>(services);
        return services.AddSingleton(new PostConfigureStep<T>(configure));
    }

    /// <summary>Validate tenant options on first use.</summary>
    public static IServiceCollection ValidateTenant<T>(this IServiceCollection services, Func<ITenant, T, bool> validate,
        string failureMessage) where T : class, new()
    {
        ArgumentNullException.ThrowIfNull(validate);
        ArgumentException.ThrowIfNullOrEmpty(failureMessage);
        Register<T>(services);
        return services.AddSingleton(new ValidationStep<T>(validate, failureMessage));
    }

    private static void Register<T>(IServiceCollection services) where T : class, new()
    {
        if (services.Any(d => d.ServiceType == typeof(Registration<T>)))
            return;
        services.AddSingleton(new Registration<T>());
        services.AddOptions();
        services.AddTenantScoped<IOptions<T>>((provider, tenant) =>
        {
            var configurations = provider.GetServices<IConfigureOptions<T>>().Concat(
                provider.GetServices<ConfigureStep<T>>().Select(step =>
                    new ConfigureOptions<T>(value => step.Apply(tenant, value))));
            var postConfigurations = provider.GetServices<IPostConfigureOptions<T>>().Concat(
                provider.GetServices<PostConfigureStep<T>>().Select(step =>
                    new PostConfigureOptions<T>(Options.DefaultName, value => step.Apply(tenant, value))));
            var validators = provider.GetServices<IValidateOptions<T>>().Concat(
                provider.GetServices<ValidationStep<T>>().Select(step =>
                    new ValidateOptions<T>(Options.DefaultName, value => step.Validate(tenant, value), step.Message)));
            var factory = new OptionsFactory<T>(configurations, postConfigurations, validators);
            return Options.Create(factory.Create(Options.DefaultName));
        });
    }

    private sealed class Registration<T> { }
    private sealed record ConfigureStep<T>(Action<ITenant, T> Apply);
    private sealed record PostConfigureStep<T>(Action<ITenant, T> Apply);
    private sealed record ValidationStep<T>(Func<ITenant, T, bool> Validate, string Message);
}
