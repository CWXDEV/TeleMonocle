namespace TeleMonocle.Core;

/// <summary>
/// The set of a file's audio tracks the user wants to hear together, by zero-based audio stream index.
/// At least one track always stays enabled; use mute for silence.
/// </summary>
public sealed class AudioTrackMix : IEquatable<AudioTrackMix>
{
    private readonly int[] _tracks;

    private AudioTrackMix(int[] tracks, int trackCount)
    {
        _tracks = tracks;
        TrackCount = trackCount;
    }

    public int TrackCount { get; }
    public IReadOnlyList<int> Tracks => _tracks;
    public bool IsMixed => _tracks.Length > 1;
    public int Primary => _tracks[0];

    public static AudioTrackMix Single(int track, int trackCount)
    {
        if (trackCount < 1) throw new ArgumentOutOfRangeException(nameof(trackCount));
        return new([Math.Clamp(track, 0, trackCount - 1)], trackCount);
    }

    public static AudioTrackMix Of(IEnumerable<int> tracks, int trackCount)
    {
        if (trackCount < 1) throw new ArgumentOutOfRangeException(nameof(trackCount));
        var valid = tracks.Where(track => track >= 0 && track < trackCount).Distinct().Order().ToArray();
        return new(valid.Length == 0 ? [0] : valid, trackCount);
    }

    public bool Contains(int track) => Array.IndexOf(_tracks, track) >= 0;

    /// <summary>Returns the mix with a track switched on or off. Switching off the only enabled track is ignored.</summary>
    public AudioTrackMix With(int track, bool enabled)
    {
        if (track < 0 || track >= TrackCount || Contains(track) == enabled) return this;
        if (!enabled && _tracks.Length == 1) return this;
        return Of(enabled ? _tracks.Append(track) : _tracks.Where(existing => existing != track), TrackCount);
    }

    public bool Equals(AudioTrackMix? other) =>
        other is not null && TrackCount == other.TrackCount && _tracks.AsSpan().SequenceEqual(other._tracks);

    public override bool Equals(object? obj) => Equals(obj as AudioTrackMix);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(TrackCount);
        foreach (var track in _tracks) hash.Add(track);
        return hash.ToHashCode();
    }

    public override string ToString() => $"[{string.Join(", ", _tracks)}] of {TrackCount}";
}
