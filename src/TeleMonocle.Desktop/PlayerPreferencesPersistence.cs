using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Styling;
using TeleMonocle.Core;

namespace TeleMonocle.Desktop;

public sealed class PlayerPreferencesPersistence
{
    private readonly Window _window;
    private readonly MainViewModel _model;
    private readonly PlayerPreferencesStore _store;
    private PlayerPreferences _saved;

    private PlayerPreferencesPersistence(Window window, MainViewModel model, PlayerPreferencesStore store)
    {
        _window = window;
        _model = model;
        _store = store;
        _saved = store.Load();
        model.Volume = _saved.Volume;
        model.ThemeIndex = (int)_saved.Theme;
        model.SubtitleFont = _saved.SubtitleFont;
        model.SubtitleSizeIndex = (int)_saved.SubtitleSize;
        model.BoldSubtitles = _saved.BoldSubtitles;
        model.ReuseVideoWindow = _saved.ReuseVideoWindow;
        model.CheckForUpdatesOnStartup = _saved.CheckForUpdatesOnStartup;
        ApplyTheme();
        model.PropertyChanged += Changed;
        window.Closed += Closed;
    }

    public static PlayerPreferencesPersistence Attach(Window window, MainViewModel model, PlayerPreferencesStore store) => new(window, model, store);

    internal static PlayerPreferencesStore CurrentUserStore() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MediaViewer", "preferences.json"));

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ThemeIndex)) ApplyTheme();
        if (e.PropertyName is not (nameof(MainViewModel.ReuseVideoWindow) or nameof(MainViewModel.CheckForUpdatesOnStartup))) return;
        var reuse = _model.ReuseVideoWindow;
        var check = _model.CheckForUpdatesOnStartup;
        if (_store.Update(reuseVideoWindow: reuse == _saved.ReuseVideoWindow ? null : reuse,
            checkForUpdatesOnStartup: check == _saved.CheckForUpdatesOnStartup ? null : check))
            _saved = _saved with { ReuseVideoWindow = reuse, CheckForUpdatesOnStartup = check };
        else
        {
            _model.ReuseVideoWindow = _saved.ReuseVideoWindow;
            _model.CheckForUpdatesOnStartup = _saved.CheckForUpdatesOnStartup;
            _model.Status = e.PropertyName == nameof(MainViewModel.ReuseVideoWindow)
                ? "Could not save the video window setting." : "Could not save the startup update setting.";
        }
    }

    private void ApplyTheme() => _window.RequestedThemeVariant = (ThemePreference)_model.ThemeIndex switch
    {
        ThemePreference.Light => ThemeVariant.Light,
        ThemePreference.System => ThemeVariant.Default,
        _ => ThemeVariant.Dark
    };

    internal bool Save()
    {
        var current = new PlayerPreferences((int)Math.Round(_model.Volume), (ThemePreference)_model.ThemeIndex)
        {
            SubtitleFont = _model.SubtitleFont,
            SubtitleSize = (SubtitleSize)_model.SubtitleSizeIndex,
            BoldSubtitles = _model.BoldSubtitles,
            ReuseVideoWindow = _model.ReuseVideoWindow,
            CheckForUpdatesOnStartup = _model.CheckForUpdatesOnStartup
        }.Normalize();
        if (!_store.Update(current.Volume != _saved.Volume ? current.Volume : null,
            current.Theme != _saved.Theme ? current.Theme : null,
            current.SubtitleFont != _saved.SubtitleFont ? current.SubtitleFont : null,
            current.SubtitleSize != _saved.SubtitleSize ? current.SubtitleSize : null,
            current.BoldSubtitles != _saved.BoldSubtitles ? current.BoldSubtitles : null)) return false;
        _saved = current;
        return true;
    }

    private void Closed(object? sender, EventArgs e)
    {
        Save();
        _model.PropertyChanged -= Changed;
        _window.Closed -= Closed;
    }
}
