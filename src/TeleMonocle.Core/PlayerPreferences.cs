using System.Text.Json;
using System.Text.Json.Serialization;

namespace TeleMonocle.Core;

public enum ThemePreference { Dark, Light, System }

public sealed record PlayerPreferences(int Volume = 75, ThemePreference Theme = ThemePreference.Dark)
{
    public PlayerPreferences Normalize() => this with
    {
        Volume = Math.Clamp(Volume, 0, 100),
        Theme = Enum.IsDefined(Theme) ? Theme : ThemePreference.Dark
    };
}

public sealed class PlayerPreferencesStore(string path)
{
    private readonly JsonSettingsFile<PlayerPreferences> _file = new(path, SettingsJsonContext.Default.PlayerPreferences);

    public PlayerPreferences Load() => (_file.Load() ?? new PlayerPreferences()).Normalize();

    public bool Update(int? volume = null, ThemePreference? theme = null)
    {
        if (volume is < 0 or > 100 || (theme.HasValue && !Enum.IsDefined(theme.Value))) return false;
        if (volume is null && theme is null) return true;
        // Read/merge/write under a short file lock so independent instances keep each other's edits.
        return _file.Update(saved =>
        {
            var current = (saved ?? new PlayerPreferences()).Normalize();
            return current with { Volume = volume ?? current.Volume, Theme = theme ?? current.Theme };
        });
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(WindowPlacement))]
[JsonSerializable(typeof(PlayerPreferences))]
internal partial class SettingsJsonContext : JsonSerializerContext;
