using System.Text.RegularExpressions;

namespace TeleMonocle.Core;

/// <summary>
/// Display names for audio tracks. LibVLC 3 describes a stream as "Track N" when it has no title tag, adding
/// " - [Language]" when it knows the language, or as "Title - [Language]" when it has a title.
/// </summary>
public static partial class AudioTrackNames
{
    /// <summary>"Track 2", "Track 2 · Microphone" or "Track 2 · Commentary (English)".</summary>
    public static string Label(int index, string? description)
    {
        var label = $"Track {index + 1}";
        if (string.IsNullOrWhiteSpace(description)) return label;
        var match = Description().Match(description.Trim());
        var title = match.Groups["title"].Value.Trim();
        var language = match.Groups["language"].Value.Trim();
        // VLC's own "Track N" placeholder carries no information; our numbering replaces it.
        if (Placeholder().IsMatch(title)) title = "";
        if (title.Length > 0) label += " · " + title;
        if (language.Length > 0) label += $" ({language})";
        return label;
    }

    /// <summary>"Audio" before tracks are known, then "Track 1" or "Tracks 1 + 3".</summary>
    public static string Summary(AudioTrackMix? mix) => mix switch
    {
        null => "Audio",
        { IsMixed: false } => $"Track {mix.Primary + 1}",
        _ => "Tracks " + string.Join(" + ", mix.Tracks.Select(track => track + 1))
    };

    [GeneratedRegex(@"^(?<title>.*?)(?:\s*-\s*\[(?<language>[^\]]*)\])?$")]
    private static partial Regex Description();

    [GeneratedRegex(@"^Track\s+\d+$", RegexOptions.IgnoreCase)]
    private static partial Regex Placeholder();
}
