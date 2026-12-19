using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CodEaisy.TinySaas.Extensions;
using CodEaisy.TinySaas.Interfaces;
using CodEaisy.TinySaas.Samples.WebApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace CodEaisy.TinySaas.Tests;

public class TenantPipelineTests
{
    [Fact]
    public async Task ConcurrentRequestsResolveOnceAndShareOnlyTheTenantSingleton()
    {
        var configurations = 0;
        var resolver = new AsyncResolver();
        var singletons = new ConcurrentBag<TenantSingleton>();
        var scopes = new ConcurrentBag<RequestResource>();
        using var host = new HostBuilder()
            .ConfigureServices(services => services.AddSingleton<ITenantService<SimpleTenant>>(resolver))
            .ConfigureMultitenancy<SimpleTenant>((tenant, services) =>
            {
                Interlocked.Increment(ref configurations);
                services.AddSingleton<TenantSingleton>();
                services.AddScoped<RequestResource>();
            })
            .Build();

        var pipeline = Pipeline(host, context =>
        {
            var services = context.RequestServices;
            singletons.Add(services.GetRequiredService<TenantSingleton>());
            var resource = services.GetRequiredService<RequestResource>();
            Assert.Same(resource, services.GetRequiredService<RequestResource>());
            scopes.Add(resource);
            return Task.CompletedTask;
        });

        const int requests = 64;
        await Task.WhenAll(Enumerable.Range(0, requests).Select(_ =>
            pipeline(new DefaultHttpContext { RequestServices = host.Services })));

        Assert.Equal(requests, resolver.Calls);
        Assert.Equal(1, configurations);
        Assert.Single(singletons.Distinct());
        Assert.Equal(requests, scopes.Distinct().Count());
        Assert.All(scopes, resource => Assert.Equal(1, resource.Disposals));
    }

    [Fact]
    public async Task PresetTenantSkipsResolutionAndFailureRestoresRequestServices()
    {
        using var host = new HostBuilder()
            .ConfigureMultitenancy<SimpleTenant>((_, services) => services.AddScoped<RequestResource>())
            .Build();
        var context = Request(host, "a");
        RequestResource resource = null;
        var pipeline = Pipeline(host, ctx =>
        {
            resource = ctx.RequestServices.GetRequiredService<RequestResource>();
            throw new InvalidOperationException("downstream");
        });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => pipeline(context));
        Assert.Equal("downstream", error.Message);
        Assert.Same(host.Services, context.RequestServices);
        Assert.Equal(1, resource.Disposals);
    }

    [Fact]
    public async Task HostOwnsSharedSingletonAndDisposesEachTenantExactlyOnce()
    {
        var host = new HostBuilder()
            .ConfigureServices(services => services.AddSingleton<SharedResource>())
            .ConfigureMultitenancy<SimpleTenant>((_, services) => services.AddSingleton<RequestResource>())
            .Build();

        var shared = host.Services.GetRequiredService<SharedResource>();
        var resources = new ConcurrentBag<RequestResource>();
        var pipeline = Pipeline(host, ctx =>
        {
            Assert.Same(shared, ctx.RequestServices.GetRequiredService<SharedResource>());
            resources.Add(ctx.RequestServices.GetRequiredService<RequestResource>());
            return Task.CompletedTask;
        });

        await using ((IAsyncDisposable)host)
        {
            await pipeline(Request(host, "a"));
            await pipeline(Request(host, "A"));
            Assert.Equal(2, resources.Distinct().Count());
            Assert.All(resources, resource => Assert.Equal(0, resource.Disposals));
        }

        Assert.Equal(1, shared.Disposals);
        Assert.All(resources, resource => Assert.Equal(1, resource.Disposals));
    }

    [Fact]
    public async Task FailedConfigurationIsRetried()
    {
        var calls = 0;
        using var host = new HostBuilder()
            .ConfigureMultitenancy<SimpleTenant>((_, services) =>
            {
                if (++calls == 1)
                    throw new InvalidOperationException("configuration");
                services.AddSingleton<TenantSingleton>();
            })
            .Build();
        var pipeline = Pipeline(host, ctx =>
        {
            ctx.RequestServices.GetRequiredService<TenantSingleton>();
            return Task.CompletedTask;
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() => pipeline(Request(host, "a")));
        await pipeline(Request(host, "a"));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task DisabledTenantNeverConfiguresServices()
    {
        using var host = new HostBuilder()
            .ConfigureServices(services => services.AddSingleton<ITenantService<SimpleTenant>>(new AsyncResolver(false)))
            .ConfigureMultitenancy<SimpleTenant>((_, _) => Assert.Fail("Unexpected tenant configuration"))
            .Build();

        var pipeline = Pipeline(host, ctx =>
        {
            Assert.Null(ctx.GetCurrentTenant<SimpleTenant>());
            Assert.Same(host.Services, ctx.RequestServices);
            return Task.CompletedTask;
        });
        await pipeline(new DefaultHttpContext { RequestServices = host.Services });
    }

    [Fact]
    public async Task EmptyTenantConfigurationReusesTheOriginalScope()
    {
        using var host = new HostBuilder().ConfigureMultitenancy<SimpleTenant>((_, _) => { }).Build();
        var pipeline = Pipeline(host, ctx =>
        {
            Assert.Same(host.Services, ctx.RequestServices);
            return Task.CompletedTask;
        });
        await pipeline(Request(host, "a"));
    }

    [Fact]
    public async Task TenantPreservesApplicationRegistrationOrderKeysAndLazyActivation()
    {
        using var host = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddSingleton<UnusedService>();
                services.AddSingleton<TenantSingleton>();
                services.AddSingleton<TenantSingleton>();
                services.AddKeyedSingleton<TenantSingleton>("key");
            })
            .ConfigureMultitenancy<SimpleTenant>((_, services) => services.AddSingleton<TenantSingleton>())
            .Build();

        var shared = host.Services.GetServices<TenantSingleton>().ToArray();
        var keyed = host.Services.GetRequiredKeyedService<TenantSingleton>("key");
        var pipeline = Pipeline(host, ctx =>
        {
            var services = ctx.RequestServices;
            var instances = services.GetServices<TenantSingleton>().ToArray();
            Assert.Equal(3, instances.Length);
            Assert.Same(shared[0], instances[0]);
            Assert.Same(shared[1], instances[1]);
            Assert.Same(services.GetRequiredService<TenantSingleton>(), instances[2]);
            Assert.NotSame(shared[1], instances[2]);
            Assert.Same(keyed, services.GetRequiredKeyedService<TenantSingleton>("key"));
            return Task.CompletedTask;
        });

        await pipeline(Request(host, "a"));
    }

    private sealed class UnusedService
    {
        public UnusedService() => throw new InvalidOperationException("Unexpected eager activation.");
    }

    private static RequestDelegate Pipeline(IHost host, RequestDelegate endpoint)
    {
        var app = new ApplicationBuilder(host.Services);
        app.UseMultitenancy<SimpleTenant>();
        app.Run(endpoint);
        return app.Build();
    }

    private static DefaultHttpContext Request(IHost host, string id)
    {
        var context = new DefaultHttpContext { RequestServices = host.Services };
        context.SetCurrentTenant(new SimpleTenant { Identifier = id, Enabled = true });
        return context;
    }

    private sealed class AsyncResolver(bool enabled = true) : ITenantService<SimpleTenant>
    {
        public int Calls;

        public async Task<SimpleTenant> GetTenant()
        {
            Interlocked.Increment(ref Calls);
            await Task.Yield();
            return new SimpleTenant { Identifier = "a", Enabled = enabled };
        }
    }

    private sealed class TenantSingleton { }

    private sealed class RequestResource : IAsyncDisposable
    {
        public int Disposals;
        public ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref Disposals);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class SharedResource : IDisposable
    {
        public int Disposals;
        public void Dispose() => Interlocked.Increment(ref Disposals);
    }
}
