using System.Threading;
using GW2Citadel.Core;

namespace GW2Citadel.Map;

public readonly record struct RenderRequestKey(
    MumbleLocationKey LocationKey,
    int Zoom,
    double Width,
    double Height);

public sealed class RenderGenerationGate
{
    private readonly object _gate = new();
    private long _current;
    private long _active;
    private RenderRequestKey? _activeRequest;

    public long Begin()
    {
        lock (_gate)
        {
            _activeRequest = null;
            _active = ++_current;
            return _active;
        }
    }

    public bool TryBegin(RenderRequestKey request, out long generation)
    {
        lock (_gate)
        {
            if (_active != 0 && _activeRequest == request)
            {
                generation = _active;
                return false;
            }

            _activeRequest = request;
            generation = _active = ++_current;
            return true;
        }
    }

    public void Complete(long generation)
    {
        lock (_gate)
        {
            if (_active == generation)
            {
                _active = 0;
                _activeRequest = null;
            }
        }
    }

    public void Cancel()
    {
        lock (_gate)
        {
            _active = 0;
            _activeRequest = null;
            _current++;
        }
    }

    public bool IsCurrent(long generation)
    {
        lock (_gate)
        {
            return _active == generation;
        }
    }
}
