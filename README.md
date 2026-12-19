# TinySaas

[![Build](https://github.com/codeaisy/tinysaas/workflows/Build/badge.svg)](https://github.com/CodEaisy/TinySaas/actions?query=workflow%3ABuild)
[![Coverage](https://sonarcloud.io/api/project_badges/measure?project=CodEaisy_TinySaas&metric=coverage)](https://sonarcloud.io/dashboard?id=CodEaisy_TinySaas)
[![Nuget (with prereleases)](https://buildstats.info/nuget/codeaisy.tinysaas?includePreReleases=true)][nuget_link]

TinySaas is a C# library for building multitenant applications with ASP.NET Core on .NET 9, 10, and 11.

## Supported Use Cases

- [x] Shared services
- [x] Per-tenant services
- [x] Schema per-tenant (Data Isolation)
- [x] Database per-tenant (Data Isolation)
- [x] Shared database (Data Isolation)
- [x] Shared options
- [x] Per-tenant options
- [x] Shared Authentication and Authorization
- [x] Per-tenant Authentication and Authorization

## Quickstart

Reference `CodEaisy.TinySaas.AspNetCore` in an ASP.NET Core application. The following example uses the built-in .NET dependency injection container and selects a tenant with the `TinySaasTenantId` header.

```csharp
using CodEaisy.TinySaas;
using CodEaisy.TinySaas.Extensions;
using CodEaisy.TinySaas.Interfaces;
using CodEaisy.TinySaas.Resolvers;
using CodEaisy.TinySaas.Stores;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ConfigTenancyOptions<Tenant>>(options =>
{
    options.Tenants.Add(new Tenant { Identifier = "north", Enabled = true });
    options.Tenants.Add(new Tenant { Identifier = "south", Enabled = true });
});
builder.Services.AddMultitenancy<Tenant, ConfigTenantStore<Tenant>, HeaderResolutionStrategy>();

builder.Services.AddTenantScoped<TenantInfo>((_, tenant) =>
    new TenantInfo(tenant.Identifier, Guid.NewGuid()));

var app = builder.Build();
app.UseMultitenancy<Tenant>();
app.MapGet("/", (HttpContext context) =>
{
    if (context.GetCurrentTenant<Tenant>() is null)
        return Results.NotFound();

    return Results.Ok(context.RequestServices.GetRequiredService<TenantInfo>());
});
app.Run();

record TenantInfo(string Identifier, Guid InstanceId);

class Tenant : ITenant
{
    public string Identifier { get; set; } = "";
    public bool Enabled { get; set; }
}
```

Repeated requests with `TinySaasTenantId: north` return the same instance ID. Switch the header to `south` to see a different ID. A tenant identifier selects the tenant. Authenticate callers and verify their access before returning tenant data.

The [Web API sample](samples/WebApi) demonstrates configuration binding, middleware for missing tenants, options, and per-tenant authentication and authorization.

## Service lifetimes

Register services once in the application's `IServiceCollection`. TinySaas uses the built-in provider and leaves `HttpContext.RequestServices` in place. A scoped service resolved before `UseMultitenancy` has the same identity downstream.

| Registration | Lifetime |
| --- | --- |
| `AddSingleton<T>()` | One instance per application |
| `AddTenantScoped<T>()` | One instance per enabled tenant identifier, created on first use |
| `AddScoped<T>()` | One instance per DI scope, normally one per HTTP request |
| `AddTransient<T>()` | A new instance on each resolution |

To migrate from `ConfigureMultitenancy` or `IMultitenantStartup<T>`, move registrations into application startup. Use `AddTenantScoped` for former tenant singletons and a factory for values that depend on the resolved tenant. Keep regular scoped and transient registrations in the application collection. The service types are fixed at startup. The [Web API sample](samples/WebApi/Startup.cs) shows how to register tenant options and use a shared authentication scheme with tenant-specific credentials.

```csharp
services.AddTenantScoped<ITenantCatalog, TenantCatalog>();
services.AddTenantScoped<TenantSettings>((provider, tenant) =>
    new TenantSettings(tenant.Identifier, provider.GetRequiredService<IConfiguration>()));
```

Inject non-disposable tenant services directly into request handlers or scoped services. For services implementing `IDisposable` or `IAsyncDisposable`, inject `ITenantScoped<T>` and read `Value`. The wrapper keeps request disposal from closing an instance shared with other requests.

```csharp
services.AddTenantScoped<TenantConnectionPool>();

// In a request handler
public sealed class QueryHandler(ITenantScoped<TenantConnectionPool> pool)
{
    public Task RunAsync() => pool.Value.RunAsync();
}
```

Place `UseMultitenancy` before the first tenant service lookup. Handle missing or disabled tenants before resolving these services. Resolution requires an enabled tenant with a nonempty identifier and an active request scope.

The host owns one lazy DI scope per case-sensitive tenant identifier that uses tenant services. After the last DI scope using tenant services ends, the idle timer starts. A background sweep runs once per minute and disposes tenant services and cached tenant options after 30 idle minutes by default. Set `TINYSAAS_TENANT_IDLE_TIMEOUT_MINUTES` to a positive whole number (for example, `10`) before starting the application. Later requests recreate evicted services. Shutdown disposes the remaining scopes. Use stable identifiers from a trusted store. Tenant services must support concurrent requests. Their factories receive the tenant's long-lived scope, so keep request-specific dependencies in request handlers.

## Tenant options

Register tenant settings during startup and inject `IOptions<MailSettings>` into request services.

```csharp
services.ConfigureTenant<MailSettings>(tenant =>
    configuration.GetSection($"Tenants:{tenant.Identifier}:Mail"));
services.PostConfigureTenant<MailSettings>((_, settings) => settings.Host = settings.Host?.Trim());
services.ValidateTenant<MailSettings>((_, settings) => !string.IsNullOrEmpty(settings.Host),
    "A mail host is required.");
```

Use `ConfigureTenant<T>((tenant, settings) => ...)` for code-based configuration. Configure, post-configure and validation run in that order, with application defaults first in each phase. The first successful lookup caches the default options for that tenant until idle eviction or shutdown. This supports tenants discovered at runtime. Named options, snapshots and change monitors use the ordinary application options pipeline.

## Build and measure

Use the .NET 11 SDK to build all three targets. Install the ASP.NET Core 9, 10 and 11 runtimes to run the complete test suite.

```sh
dotnet build src -c Release
dotnet test tests/CodEaisy.TinySaas.Tests -c Release --no-build
dotnet run --project benchmarks/Benchmarks -c Release -f net10.0 -- --filter '*' --job short --inProcess --iterationCount 8
```

The BenchmarkDotNet suite measures warm HTTP requests through ASP.NET Core TestServer. It compares a plain MVC endpoint with TinySaas endpoints resolving an application singleton and a tenant singleton. It checks HTTP success and reports elapsed time and managed allocations. Change `-f` to `net9.0` or `net11.0` to measure those runtimes.

## Publishing

The release workflow uses NuGet Trusted Publishing with GitHub Actions OIDC. Configure a trusted publishing policy on nuget.org for repository owner `CodEaisy`, repository `TinySaas`, and workflow file `release.yml`. Add the NuGet profile name (not email address) as the GitHub Actions secret `NUGET_USER`. The workflow requests a short-lived publishing key immediately before pushing packages.

## Changelog

[Learn about the latest improvements][changelog].

## Credits

[Gunnar Peipman](https://gunnarpeipman.com/) and [Michael McKenna](https://michael-mckenna.com/) for their awesome works on Saas in ASP.NET Core.

## Want to help ?

Want to file a bug, contribute some code, or improve documentation? Excellent! Read up on our
guidelines for [contributing][contributing] and then check out one of our issues in the [hotlist: community-help](https://github.com/codeaisy/tinysaas/labels/hotlist%3A%20community-help).

[contributing]: https://github.com/codeaisy/tinysaas/blob/master/CONTRIBUTING.md
[changelog]: https://github.com/codeaisy/tinysaas/blob/master/CHANGELOG.md
[nuget_link]: https://www.nuget.org/packages/CodEaisy.TinySaas
