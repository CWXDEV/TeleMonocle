namespace TeleMonocle.Core;

public sealed class WindowPlacementStore(string path)
{
    private readonly JsonSettingsFile<WindowPlacement> _file = new(path, SettingsJsonContext.Default.WindowPlacement);

    public WindowPlacement? Load()
    {
        var placement = _file.Load();
        return placement is not null && placement.IsValid() ? placement : null;
    }

    public bool Save(WindowPlacement placement) => placement.IsValid() && _file.Save(placement);
}
