using System.Net.Http;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Benchmarks;

[MemoryDiagnoser]
public class RequestBenchmarks
{
    private const string TenantId = "e5353c3f-36bf-43ba-a3ca-6827fecfe558";
    private const string Query = "?TinySaasTenantId=" + TenantId;
    private IHost _defaultHost;
    private IHost _tenantHost;
    private HttpClient _defaultClient;
    private HttpClient _tenantClient;

    [GlobalSetup]
    public async Task Setup()
    {
        _defaultHost = await Start(DefaultWebApi.Program.CreateHostBuilder([]));
        _tenantHost = await Start(TinySaasWebApi.Program.CreateHostBuilder([]));
        _defaultClient = _defaultHost.GetTestClient();
        _tenantClient = _tenantHost.GetTestClient();
    }

    private static Task<IHost> Start(IHostBuilder builder) =>
        builder.ConfigureWebHost(web => web.UseTestServer()
            .UseSetting("TenancyConfig:Tenants:0:Identifier", TenantId)
            .UseSetting("TenancyConfig:Tenants:0:Enabled", "true")
            .ConfigureTestServices(services => services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)))
            .StartAsync();

    [Benchmark(Baseline = true)]
    public Task Default() => Get(_defaultClient, "/App" + Query);

    [Benchmark]
    public Task SharedSingleton() => Get(_tenantClient, "/App" + Query);

    [Benchmark]
    public Task TenantSingleton() => Get(_tenantClient, "/Tenant" + Query);

    private static async Task Get(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        response.EnsureSuccessStatusCode();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _defaultClient.Dispose();
        _tenantClient.Dispose();
        _defaultHost.Dispose();
        _tenantHost.Dispose();
    }
}
