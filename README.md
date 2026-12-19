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

builder.Host.ConfigureMultitenancy<Tenant>((tenant, services) =>
{
    services.AddSingleton(new TenantInfo(tenant.Identifier, Guid.NewGuid()));
});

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

## Migrating tenant registration

The second parameter of `IMultitenantStartup<T>.ConfigureServices` and the `ConfigureMultitenancy<T>` callback is now `IServiceCollection`. Register services directly using `AddSingleton`, `AddScoped`, or `AddTransient`. Remove the previous container packages, intermediate collection and `Populate` call. The startup class overload remains available as `ConfigureMultitenancy<MultitenantStartup, Tenant>()`.

- Use `AddMultitenancy` and `UseMultitenancy` alone if you only need tenant resolution. Missing and disabled tenants continue through the application pipeline without tenant services. Add a missing-tenant handler before endpoints that require a tenant.
- Each enabled tenant with local registrations gets one provider on first use. Identifiers are case-sensitive. Providers stay cached until host shutdown, so use stable identifiers from a trusted store. Tenant configuration runs once per identifier and may run concurrently for different tenants.
- Closed application singletons are shared. Some registrations, including factories, disposable services and multiple implementations, can be resolved when the first tenant provider is created. The application owns their disposal. Open generic registrations (including options caches) and wildcard keyed registrations are instantiated per provider.
- Tenant registrations follow application registrations. A single lookup returns the last registration. Scoped services resolved downstream of `UseMultitenancy` live in the tenant request scope, which is disposed when downstream middleware returns. Put multitenancy before middleware that needs tenant-specific services.

## Build and measure

Use the .NET 11 SDK to build all three targets. Install the ASP.NET Core 9, 10 and 11 runtimes to run the complete test suite.

```sh
dotnet build src -c Release
dotnet test tests/CodEaisy.TinySaas.Tests -c Release --no-build
dotnet run --project benchmarks/Benchmarks -c Release -f net10.0 -- --filter '*' --job short --inProcess --iterationCount 8
```

The BenchmarkDotNet suite measures warm HTTP requests through ASP.NET Core TestServer. It compares a plain MVC endpoint with TinySaas endpoints resolving an application singleton and a tenant singleton. It checks HTTP success and reports elapsed time and managed allocations. Change `-f` to `net9.0` or `net11.0` to measure those runtimes.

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
