using System;
using System.IO;
using System.Threading;

namespace GW2Citadel.Updates;

/// <summary>
/// Keeps combat fail-closed until the current updater invocation publishes a
/// complete compatibility decision for an actually observed GW2 build.
/// </summary>
public sealed class StartupCompatibilityGate
{
    private readonly CompatibilityStore _store;
    private readonly object _gate = new();
    private CompatibilityDecision _current = CompatibilityDecision.ForUnknownBuild(0);
    private bool _acceptPublishedStore;
    private int _initialCheckStarted;

    public StartupCompatibilityGate(string statePath)
    {
        _store = new CompatibilityStore(statePath);
    }

    public CompatibilityDecision Current
    {
        get
        {
            lock (_gate)
            {
                if (!_acceptPublishedStore) return _current;
            }

            try
            {
                CompatibilityDecision decision = _store.Load()
                    ?? throw new InvalidDataException("The compatibility decision is missing.");
                ValidateObservedBuild(decision);
                lock (_gate)
                {
                    if (_acceptPublishedStore) _current = decision;
                    return _current;
                }
            }
            catch (Exception error) when (
                error is InvalidDataException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                return CompatibilityDecision.ForUnknownBuild(0);
            }
        }
    }

    internal void BeginCheck()
    {
        if (Interlocked.CompareExchange(ref _initialCheckStarted, 1, 0) == 0)
        {
            CompatibilityDecision pending = CompatibilityDecision.ForUnknownBuild(0);
            lock (_gate)
            {
                _current = pending;
                _acceptPublishedStore = false;
            }
        }
    }

    internal void PublishCompletedCheck()
    {
        CompatibilityDecision decision = _store.Load()
            ?? throw new InvalidDataException("The completed update check published no compatibility decision.");
        ValidateObservedBuild(decision);

        lock (_gate)
        {
            _current = decision;
            _acceptPublishedStore = true;
        }
    }

    internal void FailCheck()
    {
        CompatibilityDecision pending = CompatibilityDecision.ForUnknownBuild(0);
        lock (_gate)
        {
            _current = pending;
            _acceptPublishedStore = false;
        }
        _store.Save(pending);
    }

    private static void ValidateObservedBuild(CompatibilityDecision decision)
    {
        string observedBuild = decision.Gw2Build.ObservedVersion;
        if (string.IsNullOrWhiteSpace(observedBuild) ||
            observedBuild == "0" ||
            observedBuild.Equals("unknown", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The completed update check did not publish a currently observed GW2 build.");
        }
    }
}
