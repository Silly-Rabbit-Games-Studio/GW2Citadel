using GW2Citadel.Core;

namespace GW2Citadel.MarkerMirror;

public sealed class MarkerPresentationGate
{
    private readonly object _gate = new();
    private long _generation;
    private MumbleLocationKey _location;

    public long Begin(MumbleLocationKey location)
    {
        lock (_gate)
        {
            _location = location;
            return ++_generation;
        }
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _location = default;
            ++_generation;
        }
    }

    public bool IsCurrent(long generation, MumbleLocationKey activeLocation)
    {
        lock (_gate)
        {
            return _generation == generation && _location == activeLocation;
        }
    }
}
