using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace GW2Citadel.Updates;

public sealed class StudioUpdateService : IDisposable
{
    public static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(10);
    private readonly object _lifetime = new();
    private readonly SemaphoreSlim _operation = new(1);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Version _installed;
    private readonly Func<CancellationToken, Task<StudioRelease?>> _latest;
    private readonly Func<StudioRelease, CancellationToken, Task<string>> _stage;
    private readonly IDisposable? _client;
    private Task _check = Task.CompletedTask;
    private Timer? _timer;
    private bool _disposed;
    private volatile StudioRelease? _ready;
    private volatile string _status = "Waiting to check for GW2Citadel updates.";

    public event Action? Changed;
    public string Status => _status;
    public string? ReadyVersion => _ready?.Version.ToString();

    public StudioUpdateService()
    {
        _installed = Version.Parse(typeof(StudioUpdateService).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);
        var client = new StudioReleaseClient();
        var stager = new StudioUpdateStage(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GW2Citadel", "AppUpdates"));
        _client = client;
        _latest = client.GetLatestAsync;
        _stage = (release, token) => stager.StageAsync(release,
            (zip, ct) => client.DownloadAsync(release, zip, ct), token);
    }

    internal StudioUpdateService(Version installed, Func<CancellationToken, Task<StudioRelease?>> latest,
        Func<StudioRelease, CancellationToken, Task<string>> stage)
    {
        _installed = installed;
        _latest = latest;
        _stage = stage;
    }

    public void Start()
    {
        lock (_lifetime)
        {
            if (_disposed || _timer != null) return;
            _timer = new Timer(state => { _ = CheckNowAsync(); }, null, TimeSpan.Zero, CheckInterval);
        }
    }

    public Task CheckNowAsync()
    {
        lock (_lifetime)
        {
            if (_disposed) return Task.CompletedTask;
            if (_check.IsCompleted) _check = Task.Run(CheckAsync);
            return _check;
        }
    }

    private async Task CheckAsync()
    {
        var token = _shutdown.Token;
        try
        {
            await _operation.WaitAsync(token).ConfigureAwait(false);
            try
            {
                SetStatus("Checking for GW2Citadel updates…");
                StudioRelease? release = await _latest(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (release == null || release.Version <= _installed)
                {
                    _ready = null;
                    SetStatus(release == null ? "No GW2Citadel release is available." : $"GW2Citadel {_installed} is up to date.");
                    return;
                }

                if (release != _ready)
                {
                    _ready = null;
                    SetStatus($"Downloading GW2Citadel {release.Version}…");
                    await _stage(release, token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    _ready = release;
                }
                SetStatus($"GW2Citadel {release.Version} is ready. Restart the app to update.");
            }
            finally { _operation.Release(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { SetStatus($"Update check failed. {error.Message}"); }
    }

    public async Task<string?> PrepareRestartAsync()
    {
        var token = _shutdown.Token;
        try
        {
            await _operation.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var release = _ready;
                if (release == null) return null;
                SetStatus($"Verifying GW2Citadel {release.Version} before restart…");
                try
                {
                    string executable = await _stage(release, token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    SetStatus($"GW2Citadel {release.Version} is ready to open.");
                    return executable;
                }
                catch (Exception error) when (!token.IsCancellationRequested)
                {
                    _ready = null;
                    SetStatus($"Could not verify the update. {error.Message}");
                    return null;
                }
            }
            finally { _operation.Release(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
    }

    private void SetStatus(string status)
    {
        if (_shutdown.IsCancellationRequested) return;
        _status = status;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        lock (_lifetime)
        {
            if (_disposed) return;
            _disposed = true;
            _timer?.Dispose();
        }
        _shutdown.Cancel();
        _client?.Dispose();
    }
}
