using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CodEaisy.TinySaas.Extensions;
using CodEaisy.TinySaas.Interfaces;
using CodEaisy.TinySaas.Resolvers;
using CodEaisy.TinySaas.Samples.WebApi;
using CodEaisy.TinySaas.Stores;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace CodEaisy.TinySaas.Tests;

public class TenantPipelineTests
{
    private static readonly string[] ExpectedTenantRegistrations = ["app", "one", "two"];
    [Fact]
    public async Task ConcurrentRequestsResolveOnceAndShareOnlyTheTenantService()
    {
        var activations = 0;
        var resolver = new AsyncResolver();
        var tenants = new ConcurrentBag<TenantService>();
        var requests = new ConcurrentBag<RequestResource>();
        await using var root = Build(services =>
        {
            services.AddSingleton<ITenantService<SimpleTenant>>(resolver);
            services.AddTenantScoped((_, tenant) =>
            {
                Interlocked.Increment(ref activations);
                return new TenantService(tenant.Identifier);
            });
            services.AddScoped<RequestResource>();
        });

        var pipeline = Pipeline(root, context =>
        {
            var services = context.RequestServices;
            tenants.Add(services.GetRequiredService<TenantService>());
            var resource = services.GetRequiredService<RequestResource>();
            Assert.Same(resource, services.GetRequiredService<RequestResource>());
            requests.Add(resource);
            return Task.CompletedTask;
        });

        const int count = 64;
        await Task.WhenAll(Enumerable.Range(0, count).Select(_ => pipeline(new DefaultHttpContext())));

        Assert.Equal(count, resolver.Calls);
        Assert.Equal(1, activations);
        Assert.Equal(count, tenants.Count);
        Assert.All(tenants, tenant => Assert.Same(tenants.First(), tenant));
        Assert.Equal(count, requests.Distinct().Count());
        Assert.All(requests, resource => Assert.Equal(1, resource.Disposals));
    }

    [Fact]
    public async Task RequestScopeAndApplicationRegistrationsSurviveTenantResolution()
    {
        await using var root = Build(services =>
        {
            services.AddSingleton<UnusedService>();
            services.AddSingleton(typeof(Shared<>));
            services.AddKeyedSingleton<Shared<int>>("app");
            services.AddScoped<RequestResource>();
            services.AddTransient<Transient>();
            services.AddTenantScoped<ITenantServiceMarker, TenantImplementation>();
            services.AddScoped<Consumer>();
        });

        var pipeline = Pipeline(root, context =>
        {
            var provider = context.RequestServices;
            var consumer = provider.GetRequiredService<Consumer>();
            Assert.Same(context.Items["original"], provider);
            Assert.Same(context.Items["request"], consumer.Request);
            Assert.Same(root.GetRequiredService<Shared<int>>(), consumer.Tenant.Shared);
            Assert.Same(root.GetRequiredKeyedService<Shared<int>>("app"),
                provider.GetRequiredKeyedService<Shared<int>>("app"));
            Assert.NotSame(provider.GetRequiredService<Transient>(), provider.GetRequiredService<Transient>());
            return Task.CompletedTask;
        }, beforeResolution: context =>
        {
            context.Items["original"] = context.RequestServices;
            context.Items["request"] = context.RequestServices.GetRequiredService<RequestResource>();
        });

        await pipeline(Request("a"));
        await pipeline(Request("b"));
    }

    [Fact]
    public async Task PresetTenantSkipsResolutionAndFailureDisposesRequestOnly()
    {
        var resolver = new AsyncResolver();
        await using var root = Build(services =>
        {
            services.AddSingleton<ITenantService<SimpleTenant>>(resolver);
            services.AddScoped<RequestResource>();
            services.AddTenantScoped<SharedResource>();
        });
        RequestResource request = null;
        SharedResource tenant = null;
        var pipeline = Pipeline(root, ctx =>
        {
            request = ctx.RequestServices.GetRequiredService<RequestResource>();
            tenant = ctx.RequestServices.GetRequiredService<ITenantScoped<SharedResource>>().Value;
            throw new InvalidOperationException("downstream");
        });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => pipeline(Request("a")));
        Assert.Equal("downstream", error.Message);
        Assert.Equal(0, resolver.Calls);
        Assert.Equal(1, request.Disposals);
        Assert.Equal(0, tenant.Disposals);
    }

    [Fact]
    public async Task HostOwnsSharedSingletonAndDisposesEachTenantExactlyOnce()
    {
        var root = Build(services =>
        {
            services.AddSingleton<SharedResource>();
            services.AddTenantScoped<RequestResource>();
        });
        var shared = root.GetRequiredService<SharedResource>();
        var resources = new ConcurrentBag<RequestResource>();
        var pipeline = Pipeline(root, ctx =>
        {
            Assert.Same(shared, ctx.RequestServices.GetRequiredService<SharedResource>());
            var resource = ctx.RequestServices.GetRequiredService<ITenantScoped<RequestResource>>().Value;
            resources.Add(resource);
            return Task.CompletedTask;
        });

        await using (root)
        {
            await pipeline(Request("a"));
            await pipeline(Request("A"));
            await pipeline(Request("a"));
            Assert.Equal(2, resources.Distinct().Count());
            Assert.All(resources, resource => Assert.Equal(0, resource.Disposals));
        }

        Assert.Equal(1, shared.Disposals);
        Assert.All(resources, resource => Assert.Equal(1, resource.Disposals));
    }

    [Fact]
    public async Task DisposableFactoryResultCannotBeCapturedByRequest()
    {
        var resource = new SharedResource();
        var root = Build(services => services.AddTenantScoped<object>(_ => resource));
        await using (root)
        {
            var pipeline = Pipeline(root, ctx =>
            {
                var error = Assert.Throws<InvalidOperationException>(() => ctx.RequestServices.GetRequiredService<object>());
                Assert.Contains("ITenantScoped", error.Message);
                Assert.Same(resource, ctx.RequestServices.GetRequiredService<ITenantScoped<object>>().Value);
                return Task.CompletedTask;
            });

            await pipeline(Request("a"));
            Assert.Equal(0, resource.Disposals);
        }
        Assert.Equal(1, resource.Disposals);
    }

    [Fact]
    public async Task FailedTenantFactoryIsRetried()
    {
        var calls = 0;
        await using var root = Build(services => services.AddTenantScoped((_, tenant) =>
        {
            if (++calls == 1)
                throw new InvalidOperationException("configuration");
            return new TenantService(tenant.Identifier);
        }));
        var pipeline = Pipeline(root, ctx =>
        {
            Assert.Equal("a", ctx.RequestServices.GetRequiredService<TenantService>().Identifier);
            return Task.CompletedTask;
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() => pipeline(Request("a")));
        await pipeline(Request("a"));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task MissingAndDisabledTenantsCannotActivateTenantServices()
    {
        await using var root = Build(services =>
        {
            services.AddSingleton<ITenantService<SimpleTenant>>(new AsyncResolver(false));
            services.AddTenantScoped<UnusedService>();
        });

        var pipeline = Pipeline(root, ctx =>
        {
            Assert.Null(ctx.GetCurrentTenant<SimpleTenant>());
            var error = Assert.Throws<InvalidOperationException>(() => ctx.RequestServices.GetRequiredService<UnusedService>());
            Assert.Contains("enabled tenant", error.Message);
            return Task.CompletedTask;
        });
        await pipeline(new DefaultHttpContext());
        await using var scope = root.CreateAsyncScope();
        Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<UnusedService>());
    }

    [Fact]
    public async Task EachTenantRegistrationKeepsItsPlaceInTheCollection()
    {
        await using var root = Build(services =>
        {
            services.AddSingleton(new TenantService("app"));
            services.AddKeyedSingleton("key", new TenantService("keyed"));
            services.AddTenantScoped(_ => new TenantService("one"));
            services.AddTenantScoped(_ => new TenantService("two"));
        });

        var pipeline = Pipeline(root, ctx =>
        {
            var services = ctx.RequestServices;
            var keyed = Assert.Single(services.GetKeyedServices<TenantService>(KeyedService.AnyKey));
            Assert.Equal("keyed", keyed.Identifier);
            var instances = services.GetServices<TenantService>().ToArray();
            Assert.Equal(ExpectedTenantRegistrations, instances.Select(service => service.Identifier));
            Assert.Same(services.GetRequiredService<TenantService>(), instances[2]);
            return Task.CompletedTask;
        });
        await pipeline(Request("a"));
    }

    [Fact]
    public async Task RootCannotCaptureTheFirstTenantWhenScopeValidationIsDisabled()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMultitenancy<SimpleTenant, ConfigTenantStore<SimpleTenant>, HeaderResolutionStrategy>();
        services.AddTenantScoped((_, tenant) => new TenantService(tenant.Identifier));
        await using var root = services.BuildServiceProvider();

        var pipeline = Pipeline(root, ctx =>
        {
            Assert.Throws<InvalidOperationException>(() => root.GetRequiredService<TenantService>());
            Assert.Equal(ctx.GetCurrentTenant<SimpleTenant>().Identifier,
                ctx.RequestServices.GetRequiredService<TenantService>().Identifier);
            return Task.CompletedTask;
        });
        await pipeline(Request("a"));
        await pipeline(Request("b"));
    }

    [Fact]
    public async Task TenantOptionsComposeAndValidateIndependently()
    {
        await using var root = Build(services =>
        {
            services.Configure<Settings>(options => options.Value = "app");
            services.PostConfigureTenant<Settings>((_, options) => options.Value += "!");
            services.ConfigureTenant<Settings>((tenant, options) => options.Value += tenant.Identifier);
            services.ConfigureTenant<Settings>((_, options) => options.Value += "2");
            services.ValidateTenant<Settings>((tenant, _) => tenant.Identifier != "invalid", "Invalid tenant");
        });

        var pipeline = Pipeline(root, ctx =>
        {
            var id = ctx.GetCurrentTenant<SimpleTenant>().Identifier;
            var options = ctx.RequestServices.GetRequiredService<IOptions<Settings>>();
            Assert.Equal("app" + id + "2!", options.Value.Value);
            return Task.CompletedTask;
        });
        await pipeline(Request("a"));
        await Assert.ThrowsAsync<OptionsValidationException>(() => pipeline(Request("invalid")));
        await pipeline(Request("b"));
        await pipeline(Request("a"));
    }

    [Fact]
    public async Task NamedOptionsAndSnapshotUseTheCurrentTenant()
    {
        await using var root = Build(services =>
        {
            services.ConfigureTenant<Settings>((tenant, options) => options.Value = tenant.Identifier);
            services.ConfigureTenant<Settings>("mail", (tenant, options) => options.Value = tenant.Identifier);
            services.PostConfigureTenant<Settings>("mail", (_, options) => options.Value += "-post");
            services.ValidateTenant<Settings>("mail", (_, options) => options.Value.EndsWith("-post"), "Invalid");
        });

        var pipeline = Pipeline(root, ctx =>
        {
            var tenant = ctx.GetCurrentTenant<SimpleTenant>().Identifier;
            var options = ctx.RequestServices.GetRequiredService<IOptions<Settings>>();
            var snapshot = ctx.RequestServices.GetRequiredService<IOptionsSnapshot<Settings>>();
            var monitor = ctx.RequestServices.GetRequiredService<IOptionsMonitor<Settings>>();
            Assert.Equal(tenant, options.Value.Value);
            Assert.Equal(tenant + "-post", snapshot.Get("mail").Value);
            Assert.Same(snapshot.Get("mail"), snapshot.Get("mail"));
            Assert.Equal(tenant + "-post", monitor.Get("mail").Value);
            return Task.CompletedTask;
        });

        await pipeline(Request("north"));
        await pipeline(Request("south"));
        await pipeline(Request("north"));
    }

    [Fact]
    public async Task TenantMonitorInvalidatesNamedValuesAndNotifiesSubscribers()
    {
        var revisions = new ConcurrentDictionary<string, int>();
        var sources = new ConcurrentDictionary<string, TestChangeTokenSource<Settings>>();
        await using var root = Build(services =>
        {
            services.AddTenantScoped<IOptionsChangeTokenSource<Settings>>((_, tenant) =>
                sources.GetOrAdd(tenant.Identifier, _ => new TestChangeTokenSource<Settings>("dynamic")));
            services.ConfigureTenant<Settings>("dynamic", (tenant, options) =>
                options.Value = tenant.Identifier + "-" + revisions.GetOrAdd(tenant.Identifier, 0));
        });

        var pipeline = Pipeline(root, ctx =>
        {
            var tenant = ctx.GetCurrentTenant<SimpleTenant>().Identifier;
            var monitor = ctx.RequestServices.GetRequiredService<IOptionsMonitor<Settings>>();
            var notifications = new ConcurrentQueue<string>();
            using var subscription = monitor.OnChange((value, name) => notifications.Enqueue(name + ":" + value.Value));
            Assert.Equal(tenant + "-0", monitor.Get("dynamic").Value);
            revisions[tenant] = 1;
            sources[tenant].Signal();
            Assert.Equal(tenant + "-1", monitor.Get("dynamic").Value);
            Assert.Contains("dynamic:" + tenant + "-1", notifications);
            return Task.CompletedTask;
        });

        await pipeline(Request("north"));
        await pipeline(Request("south"));
    }

    [Fact]
    public async Task IdleEvictionProtectsActiveRequestsAndRecreatesReleasedResources()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        await using var root = Build(services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.AddTenantScoped<RequestResource>();
            services.AddTenantScoped(provider => new ConsumerResource(
                provider.GetRequiredService<ITenantScoped<RequestResource>>().Value));
        });

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        RequestResource active = null;
        RequestResource idle = null;
        var held = Pipeline(root, async ctx =>
        {
            active = ctx.RequestServices.GetRequiredService<ConsumerResource>().Resource;
            entered.SetResult();
            await finish.Task;
        })(Request("active"));
        try
        {
            await entered.Task;
            var visit = Pipeline(root, ctx =>
            {
                idle = ctx.RequestServices.GetRequiredService<ConsumerResource>().Resource;
                return Task.CompletedTask;
            });
            await visit(Request("idle"));
            var first = idle;
            var minutes = int.Parse(Environment.GetEnvironmentVariable("TINYSAAS_TENANT_IDLE_TIMEOUT_MINUTES") ?? "30");
            clock.Advance(TimeSpan.FromMinutes(minutes - 1));
            await visit(Request("idle"));
            Assert.Same(first, idle);
            clock.Advance(TimeSpan.FromMinutes(minutes));
            await first.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(0, active.Disposals);
            await visit(Request("idle"));
            Assert.NotSame(first, idle);
            Assert.Equal(1, first.Disposals);
        }
        finally
        {
            finish.TrySetResult();
            await held;
        }
    }

    private sealed record ConsumerResource(RequestResource Resource);

    public sealed class Settings
    {
        public string Value { get; set; }
    }

    private sealed class TestChangeTokenSource<T>(string name) : IOptionsChangeTokenSource<T>
    {
        private CancellationTokenSource _token = new();
        public string Name => name;
        public IChangeToken GetChangeToken() => new CancellationChangeToken(_token.Token);
        public void Signal()
        {
            var previous = Interlocked.Exchange(ref _token, new CancellationTokenSource());
            previous.Cancel();
            previous.Dispose();
        }
    }

    private static ServiceProvider Build(Action<IServiceCollection> configure)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMultitenancy<SimpleTenant, ConfigTenantStore<SimpleTenant>, HeaderResolutionStrategy>();
        configure(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private static RequestDelegate Pipeline(IServiceProvider root, RequestDelegate endpoint,
        Action<HttpContext> beforeResolution = null)
    {
        var app = new ApplicationBuilder(root);
        app.UseMultitenancy<SimpleTenant>();
        app.Run(endpoint);
        var pipeline = app.Build();
        var accessor = root.GetRequiredService<IHttpContextAccessor>();
        return async context =>
        {
            await using var scope = root.CreateAsyncScope();
            context.RequestServices = scope.ServiceProvider;
            accessor.HttpContext = context;
            try
            {
                beforeResolution?.Invoke(context);
                await pipeline(context);
            }
            finally
            {
                accessor.HttpContext = null;
            }
        };
    }

    private static DefaultHttpContext Request(string id)
    {
        var context = new DefaultHttpContext();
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

    private sealed record TenantService(string Identifier);
    private sealed class Shared<T> { }
    private sealed class Transient { }
    private interface ITenantServiceMarker { Shared<int> Shared { get; } }
    private sealed record TenantImplementation(Shared<int> Shared) : ITenantServiceMarker;
    private sealed record Consumer(RequestResource Request, ITenantServiceMarker Tenant);

    private sealed class UnusedService
    {
        public UnusedService() => throw new InvalidOperationException("Unexpected eager activation.");
    }

    private sealed class RequestResource : IAsyncDisposable
    {
        public int Disposals;
        public TaskCompletionSource Disposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref Disposals);
            Disposed.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class SharedResource : IDisposable
    {
        public int Disposals;
        public void Dispose() => Interlocked.Increment(ref Disposals);
    }
}
