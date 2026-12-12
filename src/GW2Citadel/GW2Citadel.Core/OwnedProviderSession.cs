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
    private readonly TimeSpan _compatibilityPollInterval;
    private readonly bool _ownsClient;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _lifecycleLock = new();
    private Task? _worker;
    private int _disposed;

    public OwnedProviderSession(Func<CompatibilityDecision> compatibilityDecision)
        : this(
            new CitadelCombatClient(),
            new OwnedStatisticsProvider(),
            TimeSpan.FromSeconds(1),
            compatibilityDecision,
            ownsClient: true)
    {
    }

    public OwnedProviderSession(
        CitadelCombatClient client,
        OwnedStatisticsProvider statistics,
        TimeSpan retryDelay,
        Func<CompatibilityDecision> compatibilityDecision,
        bool ownsClient = true,
        TimeSpan? compatibilityPollInterval = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(statistics);
        ArgumentNullException.ThrowIfNull(compatibilityDecision);
        if (retryDelay <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(retryDelay));
        if (compatibilityPollInterval is { } pollInterval && pollInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(compatibilityPollInterval));

        _client = client;
        _statistics = statistics;
        _retryDelay = retryDelay;
        _compatibilityDecision = compatibilityDecision;
        _compatibilityPollInterval = compatibilityPollInterval ?? TimeSpan.FromMilliseconds(250);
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
            bool canRun = CanRunCombat();
            if (!canRun)
            {
                _statistics.SetStatus(OwnedProviderStatus.CompatibilityPending);
            }
            _worker ??= RunAsync(_lifetime.Token);
            return canRun;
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
                await Task.Delay(_compatibilityPollInterval, token).ConfigureAwait(false);
                continue;
            }
            (CombatConnectResult result, bool compatibilityRevoked) =
                await ConnectWhileCompatibleAsync(token).ConfigureAwait(false);
            if (compatibilityRevoked)
            {
                _statistics.SetStatus(OwnedProviderStatus.CompatibilityPending);
                continue;
            }
            if (result.Status == CombatConnectionStatus.Cancelled) break;
            _statistics.SetStatus(StatusFor(result.Status));
            await Task.Delay(_retryDelay, token).ConfigureAwait(false);
        }
    }

    private async Task<(CombatConnectResult Result, bool CompatibilityRevoked)> ConnectWhileCompatibleAsync(
        CancellationToken token)
    {
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task<CombatConnectResult> connect = _client.ConnectOnceAsync(connection.Token);
        while (!connect.IsCompleted)
        {
            Task poll = Task.Delay(_compatibilityPollInterval, token);
            if (await Task.WhenAny(connect, poll).ConfigureAwait(false) == connect)
                break;
            await poll.ConfigureAwait(false);
            if (!CanRunCombat())
            {
                connection.Cancel();
                return (await connect.ConfigureAwait(false), CompatibilityRevoked: true);
            }
        }
        return (await connect.ConfigureAwait(false), CompatibilityRevoked: false);
    }

    private bool CanRunCombat()
    {
        try { return _compatibilityDecision().CanRunCombat; }
        catch { return false; }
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
