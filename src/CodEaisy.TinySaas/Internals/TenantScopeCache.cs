using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CodEaisy.TinySaas.Internals;

internal sealed class TenantScopeCache : IAsyncDisposable, IDisposable
{
    internal sealed class Entry(AsyncServiceScope scope)
    {
        public AsyncServiceScope Scope { get; } = scope;
        public int Users;
        public long Released;
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly TimeProvider _clock;
    private readonly ILogger<TenantScopeCache> _logger;
    private readonly TimeSpan _timeout;
    private readonly PeriodicTimer _timer;
    private readonly Task _cleanup;
    private bool _disposed;
    internal IServiceProvider Root { get; }

    public TenantScopeCache(IServiceProvider root, TimeProvider clock, ILogger<TenantScopeCache> logger)
    {
        Root = root;
        _clock = clock;
        _logger = logger;
        const string variable = "TINYSAAS_TENANT_IDLE_TIMEOUT_MINUTES";
        var setting = Environment.GetEnvironmentVariable(variable);
        int minutes = 30;
        if (setting != null && (!int.TryParse(setting, NumberStyles.Integer, CultureInfo.InvariantCulture, out minutes) || minutes <= 0))
            throw new InvalidOperationException($"{variable} must be a positive whole number of minutes.");
        _timeout = TimeSpan.FromMinutes(minutes);
        _timer = new PeriodicTimer(TimeSpan.FromMinutes(1), clock);
        // The cleanup task must not retain the first request's ambient context.
        if (ExecutionContext.IsFlowSuppressed())
            _cleanup = SweepAsync();
        else
            using (ExecutionContext.SuppressFlow())
                _cleanup = SweepAsync();
    }

    internal Entry Acquire(string identifier)
    {
        lock (_entries)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_entries.TryGetValue(identifier, out var entry))
            {
                entry = new Entry(Root.CreateAsyncScope());
                entry.Scope.ServiceProvider.GetRequiredService<TenantScopeBinding>().Entry = entry;
                _entries.Add(identifier, entry);
            }
            entry.Users++;
            return entry;
        }
    }

    internal void Release(Entry entry)
    {
        lock (_entries)
        {
            if (--entry.Users == 0)
                entry.Released = _clock.GetTimestamp();
        }
    }

    private async Task SweepAsync()
    {
        while (await _timer.WaitForNextTickAsync().ConfigureAwait(false))
        {
            List<Entry> expired = null;
            lock (_entries)
            {
                var now = _clock.GetTimestamp();
                foreach (var (id, entry) in _entries)
                {
                    if (entry.Users != 0 || _clock.GetElapsedTime(entry.Released, now) < _timeout)
                        continue;
                    (expired ??= []).Add(entry);
                    _entries.Remove(id);
                }
            }
            if (expired != null)
                await DisposeEntriesAsync(expired).ConfigureAwait(false);
        }
    }

    private async Task DisposeEntriesAsync(IEnumerable<Entry> entries)
    {
        foreach (var entry in entries)
        {
            try { await entry.Scope.DisposeAsync().ConfigureAwait(false); }
            catch (Exception error) { _logger.LogError(error, "Failed to dispose a tenant scope."); }
        }
    }

    public async ValueTask DisposeAsync()
    {
        Entry[] remaining;
        lock (_entries)
        {
            if (_disposed) return;
            _disposed = true;
            remaining = _entries.Values.ToArray();
            _entries.Clear();
        }
        _timer.Dispose();
        await _cleanup.ConfigureAwait(false);
        await DisposeEntriesAsync(remaining).ConfigureAwait(false);
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
}
