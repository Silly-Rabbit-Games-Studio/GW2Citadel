using System;
using System.Threading;
using System.Threading.Tasks;
using GW2Citadel.Statistics;
using GW2Citadel.Updates;

namespace GW2Citadel.Core;

/// <summary>
/// Runs the owned combat transport and routes its normalized events into one statistics provider.
/// </summary>
public sealed class OwnedProviderSession : IAsyncDisposable
{
    private readonly CitadelCombatClient _client;
    private readonly OwnedStatisticsProvider _statistics;
    private readonly TimeSpan _retryDelay;
    private readonly Func<CompatibilityDecision> _compatibilityDecision;
    private readonly bool _ownsClient;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _lifecycleLock = new();
    private Task? _worker;
    private int _disposed;

    public OwnedProviderSession()
        : this(
            new CitadelCombatClient(),
            new OwnedStatisticsProvider(),
            TimeSpan.FromSeconds(1),
            DefaultCompatibilitySource(),
            ownsClient: true)
    {
    }

    public OwnedProviderSession(
        CitadelCombatClient client,
        OwnedStatisticsProvider statistics,
        TimeSpan retryDelay,
        Func<CompatibilityDecision> compatibilityDecision,
        bool ownsClient = true)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(statistics);
        ArgumentNullException.ThrowIfNull(compatibilityDecision);
        if (retryDelay <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(retryDelay));

        _client = client;
        _statistics = statistics;
        _retryDelay = retryDelay;
        _compatibilityDecision = compatibilityDecision;
        _ownsClient = ownsClient;
        _client.EventReceived += OnEventReceived;
        _client.ConnectionChanged += OnConnectionChanged;
    }

    public OwnedStatisticsProvider Statistics => _statistics;

    public bool TryStart()
    {
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            if (!CanRunCombat())
            {
                _statistics.SetStatus(OwnedProviderStatus.CompatibilityPending);
                return false;
            }
            _worker ??= RunAsync(_lifetime.Token);
            return true;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task? worker;
        lock (_lifecycleLock)
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _lifetime.Cancel();
            worker = _worker;
        }
        if (_ownsClient)
            await _client.DisposeAsync().ConfigureAwait(false);
        if (worker is not null)
        {
            try { await worker.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        _client.EventReceived -= OnEventReceived;
        _client.ConnectionChanged -= OnConnectionChanged;
        _lifetime.Dispose();
    }

    public static string StatusTextFor(CombatConnectionStatus status) =>
        OwnedStatisticsProvider.StatusTextFor(StatusFor(status));

    private async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            if (!CanRunCombat())
            {
                _statistics.SetStatus(OwnedProviderStatus.CompatibilityPending);
                break;
            }
            CombatConnectResult result = await _client.ConnectOnceAsync(token).ConfigureAwait(false);
            if (result.Status == CombatConnectionStatus.Cancelled) break;
            _statistics.SetStatus(StatusFor(result.Status));
            await Task.Delay(_retryDelay, token).ConfigureAwait(false);
        }
    }

    private bool CanRunCombat()
    {
        try { return _compatibilityDecision().CanRunCombat; }
        catch { return false; }
    }

    private static Func<CompatibilityDecision> DefaultCompatibilitySource()
    {
        CompatibilityStore store = CompatibilityStore.CreateDefault();
        return () => store.LoadOrPending(0);
    }

    private void OnEventReceived(NormalizedCombatEvent record) => _statistics.Apply(record);

    private void OnConnectionChanged(bool connected, string _)
    {
        if (connected) _statistics.SetStatus(OwnedProviderStatus.Connected);
    }

    private static OwnedProviderStatus StatusFor(CombatConnectionStatus status) => status switch
    {
        CombatConnectionStatus.Connected => OwnedProviderStatus.Connected,
        CombatConnectionStatus.Missing => OwnedProviderStatus.WaitingForExtension,
        CombatConnectionStatus.ProtocolMismatch => OwnedProviderStatus.ProtocolMismatch,
        CombatConnectionStatus.Rejected => OwnedProviderStatus.CompatibilityPending,
        CombatConnectionStatus.Disconnected => OwnedProviderStatus.WaitingForExtension,
        CombatConnectionStatus.NormalClose => OwnedProviderStatus.WaitingForExtension,
        CombatConnectionStatus.Cancelled => OwnedProviderStatus.WaitingForExtension,
        _ => OwnedProviderStatus.CompatibilityPending
    };
}
