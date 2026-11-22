using System.Diagnostics;

namespace TeleMonocle.Core;

public sealed class PlaybackClock
{
    private const int MaxLeadMilliseconds = 250;
    private long? _lastTick;
    private long _lastSample;
    private double _position;

    public long Update(long sampledMilliseconds, long timestamp, float rate)
    {
        // The decoder reports time in steps. Advance between samples and stop if the decoder stalls.
        if (rate <= 0 || sampledMilliseconds == 0 || _lastTick is not { } previousTick ||
            sampledMilliseconds < _lastSample - MaxLeadMilliseconds)
        {
            _position = sampledMilliseconds;
        }
        else
        {
            var elapsed = Stopwatch.GetElapsedTime(previousTick, timestamp).TotalMilliseconds;
            var limit = Math.Max(_position, sampledMilliseconds + MaxLeadMilliseconds * (double)rate);
            _position = Math.Clamp(_position + elapsed * rate, sampledMilliseconds, limit);
        }

        _lastTick = timestamp;
        _lastSample = sampledMilliseconds;
        return (long)_position;
    }

    public void Reset() => _lastTick = null;
}
