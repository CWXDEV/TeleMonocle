using System.Text.Json;
using System.Text.Json.Serialization;

namespace TeleMonocle.Core;

public enum ThemePreference { Dark, Light, System }
public enum SubtitleSize { Default, Small, Large, ExtraLarge }

public sealed record PlayerPreferences(int Volume = 75, ThemePreference Theme = ThemePreference.Dark)
{
    public const int MaximumVolume = 200;

    public string SubtitleFont { get; init; } = "";
    public SubtitleSize SubtitleSize { get; init; }
    public bool BoldSubtitles { get; init; }
    public bool ReuseVideoWindow { get; init; }
    public bool CheckForUpdatesOnStartup { get; init; }

    public PlayerPreferences Normalize() => this with
    {
        Volume = Math.Clamp(Volume, 0, MaximumVolume),
        Theme = Enum.IsDefined(Theme) ? Theme : ThemePreference.Dark,
        SubtitleFont = SubtitleFont?.Trim() ?? "",
        SubtitleSize = Enum.IsDefined(SubtitleSize) ? SubtitleSize : default
    };
}

public sealed class PlayerPreferencesStore(string path)
{
    private readonly JsonSettingsFile<PlayerPreferences> _file = new(path, SettingsJsonContext.Default.PlayerPreferences);

    public PlayerPreferences Load() => (_file.Load() ?? new PlayerPreferences()).Normalize();

    public bool Update(int? volume = null, ThemePreference? theme = null,
        string? subtitleFont = null, SubtitleSize? subtitleSize = null, bool? boldSubtitles = null,
        bool? reuseVideoWindow = null, bool? checkForUpdatesOnStartup = null)
    {
        if (volume is < 0 or > PlayerPreferences.MaximumVolume || (theme.HasValue && !Enum.IsDefined(theme.Value)) ||
            (subtitleSize.HasValue && !Enum.IsDefined(subtitleSize.Value))) return false;
        if (volume is null && theme is null && subtitleFont is null && subtitleSize is null &&
            boldSubtitles is null && reuseVideoWindow is null && checkForUpdatesOnStartup is null) return true;
        // Read/merge/write under a short file lock so independent instances keep each other's edits.
        return _file.Update(saved =>
        {
            var current = (saved ?? new PlayerPreferences()).Normalize();
            return current with
            {
                Volume = volume ?? current.Volume,
                Theme = theme ?? current.Theme,
                SubtitleFont = subtitleFont?.Trim() ?? current.SubtitleFont,
                SubtitleSize = subtitleSize ?? current.SubtitleSize,
                BoldSubtitles = boldSubtitles ?? current.BoldSubtitles,
                ReuseVideoWindow = reuseVideoWindow ?? current.ReuseVideoWindow,
                CheckForUpdatesOnStartup = checkForUpdatesOnStartup ?? current.CheckForUpdatesOnStartup
            };
        });
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(WindowPlacement))]
[JsonSerializable(typeof(PlayerPreferences))]
internal partial class SettingsJsonContext : JsonSerializerContext;
