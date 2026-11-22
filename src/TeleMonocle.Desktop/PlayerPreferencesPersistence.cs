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
    private readonly PlayerPreferences _initial;

    private PlayerPreferencesPersistence(Window window, MainViewModel model, PlayerPreferencesStore store)
    {
        _window = window;
        _model = model;
        _store = store;
        _initial = store.Load();
        model.Volume = _initial.Volume;
        model.ThemeIndex = (int)_initial.Theme;
        ApplyTheme();
        model.PropertyChanged += Changed;
        window.Closed += Closed;
    }

    public static void Attach(Window window, MainViewModel model, PlayerPreferencesStore store) => _ = new PlayerPreferencesPersistence(window, model, store);

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ThemeIndex)) ApplyTheme();
    }

    private void ApplyTheme() => _window.RequestedThemeVariant = (ThemePreference)_model.ThemeIndex switch
    {
        ThemePreference.Light => ThemeVariant.Light,
        ThemePreference.System => ThemeVariant.Default,
        _ => ThemeVariant.Dark
    };

    private void Closed(object? sender, EventArgs e)
    {
        var current = new PlayerPreferences((int)Math.Round(_model.Volume), (ThemePreference)_model.ThemeIndex).Normalize();
        _store.Update(current.Volume != _initial.Volume ? current.Volume : null,
            current.Theme != _initial.Theme ? current.Theme : null);
        _model.PropertyChanged -= Changed;
        _window.Closed -= Closed;
    }
}
