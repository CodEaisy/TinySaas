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
        => services.ConfigureTenant<T>(Options.DefaultName, configure);

    /// <summary>Apply a configuration action to named options for each tenant.</summary>
    public static IServiceCollection ConfigureTenant<T>(this IServiceCollection services, string name, Action<ITenant, T> configure)
        where T : class, new()
    {
        ArgumentNullException.ThrowIfNull(configure);
        ArgumentNullException.ThrowIfNull(name);
        Register<T>(services);
        return services.AddSingleton(new ConfigureStep<T>(name, configure));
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
        => services.PostConfigureTenant<T>(Options.DefaultName, configure);

    /// <summary>Apply a post-configuration action to named options for each tenant.</summary>
    public static IServiceCollection PostConfigureTenant<T>(this IServiceCollection services, string name, Action<ITenant, T> configure)
        where T : class, new()
    {
        ArgumentNullException.ThrowIfNull(configure);
        ArgumentNullException.ThrowIfNull(name);
        Register<T>(services);
        return services.AddSingleton(new PostConfigureStep<T>(name, configure));
    }

    /// <summary>Validate tenant options on first use.</summary>
    public static IServiceCollection ValidateTenant<T>(this IServiceCollection services, Func<ITenant, T, bool> validate,
        string failureMessage) where T : class, new()
        => services.ValidateTenant(Options.DefaultName, validate, failureMessage);

    /// <summary>Validate named tenant options when they are created.</summary>
    public static IServiceCollection ValidateTenant<T>(this IServiceCollection services, string name,
        Func<ITenant, T, bool> validate, string failureMessage) where T : class, new()
    {
        ArgumentNullException.ThrowIfNull(validate);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentException.ThrowIfNullOrEmpty(failureMessage);
        Register<T>(services);
        return services.AddSingleton(new ValidationStep<T>(name, validate, failureMessage));
    }

    private static void Register<T>(IServiceCollection services) where T : class, new()
    {
        if (services.Any(d => d.ServiceType == typeof(Registration<T>)))
            return;
        services.AddSingleton(new Registration<T>());
        services.AddOptions();
        services.AddTenantScoped<IOptionsFactory<T>>((provider, tenant) =>
        {
            var configurations = provider.GetServices<IConfigureOptions<T>>().Concat(
                provider.GetServices<ConfigureStep<T>>().Select(step =>
                new ConfigureNamedOptions<T>(step.Name, value => step.Apply(tenant, value))));
            var postConfigurations = provider.GetServices<IPostConfigureOptions<T>>().Concat(
                provider.GetServices<PostConfigureStep<T>>().Select(step =>
                new PostConfigureOptions<T>(step.Name, value => step.Apply(tenant, value))));
            var validators = provider.GetServices<IValidateOptions<T>>().Concat(
                provider.GetServices<ValidationStep<T>>().Select(step =>
                new ValidateOptions<T>(step.Name, value => step.Validate(tenant, value), step.Message)));
            var factory = new OptionsFactory<T>(configurations, postConfigurations, validators);
            return factory;
        });
        services.AddTenantScoped<TenantOptionsMonitorOwner<T>>((provider, _) =>
            new TenantOptionsMonitorOwner<T>(new OptionsMonitor<T>(
                provider.GetRequiredService<IOptionsFactory<T>>(),
                provider.GetServices<IOptionsChangeTokenSource<T>>(), new OptionsCache<T>())));
        services.AddTenantScoped<IOptionsMonitor<T>>((provider, _) =>
            new TenantOptionsMonitorProxy<T>(provider.GetRequiredService<ITenantScoped<TenantOptionsMonitorOwner<T>>>().Value.Monitor));
        services.AddTenantScoped<IOptions<T>>((provider, _) =>
            new OptionsWrapper<T>(provider.GetRequiredService<IOptionsFactory<T>>().Create(Options.DefaultName)));
        services.AddScoped<IOptionsSnapshot<T>>(request =>
            new TenantOptionsSnapshot<T>(request));
    }

    private sealed class Registration<T> { }
    private sealed record ConfigureStep<T>(string Name, Action<ITenant, T> Apply);
    private sealed record PostConfigureStep<T>(string Name, Action<ITenant, T> Apply);
    private sealed record ValidationStep<T>(string Name, Func<ITenant, T, bool> Validate, string Message);
}

internal sealed class TenantOptionsMonitorOwner<T>(IOptionsMonitor<T> monitor) : IDisposable
{
    public IOptionsMonitor<T> Monitor { get; } = monitor;
    public void Dispose()
    {
        if (Monitor is IDisposable disposable)
            disposable.Dispose();
    }
}

internal sealed class TenantOptionsMonitorProxy<T>(IOptionsMonitor<T> monitor) : IOptionsMonitor<T>
{
    public T CurrentValue => monitor.CurrentValue;
    public T Get(string name) => monitor.Get(name);
    public IDisposable OnChange(Action<T, string> listener) => monitor.OnChange(listener);
}

internal sealed class TenantOptionsSnapshot<T>(IServiceProvider request) : IOptionsSnapshot<T> where T : class
{
    private readonly System.Collections.Generic.Dictionary<string, T> _cache = new(StringComparer.Ordinal);
    public T Value => Get(Options.DefaultName);
    public T Get(string name)
    {
        name ??= Options.DefaultName;
        if (!_cache.TryGetValue(name, out var value))
        {
            var factory = request.GetRequiredService<CodEaisy.TinySaas.Interfaces.ITenantScoped<IOptionsFactory<T>>>().Value;
            value = factory.Create(name);
            _cache.Add(name, value);
        }
        return value;
    }
}
