using CommunityToolkit.Mvvm.ComponentModel;
using TeleMonocle.Core;
using System.Collections.ObjectModel;

namespace TeleMonocle.Desktop;

public partial class MainViewModel : ObservableObject
{
    public const double MaximumVolume = PlayerPreferences.MaximumVolume;

    public ObservableCollection<MediaQueueEntry> Queue { get; } = [];
    [ObservableProperty] private string _musicTitle = "";
    [ObservableProperty] private string? _musicArtist;
    [ObservableProperty] private string? _musicAlbum;
    [ObservableProperty] private bool _hasFileSelection;
    [ObservableProperty] private bool _canGoToPreviousFile;
    [ObservableProperty] private bool _canGoToNextFile;
    [ObservableProperty] private string _fileSelectionPosition = "";
    [ObservableProperty] private string _fileName = "TeleMonocle";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _information = "Open a file to see its details.";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayLabel))]
    private bool _isPlaying;
    [ObservableProperty] private string _positionText = "00:00:00.0 / 00:00:00.0";
    [ObservableProperty] private string _trimNote = "Fast copy keeps original quality and tracks. With several audio tracks checked, their mix is added as the default track. Cuts may shift to nearby keyframes.";
    [ObservableProperty] private bool _cropEnabled;
    [ObservableProperty] private bool _isEmpty = true;
    [ObservableProperty] private bool _isImage;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingVideo))]
    private bool _isVideo;
    [ObservableProperty] private bool _isAudio;
    [ObservableProperty] private bool _isMedia;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _showInformation;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingVideo))]
    private bool _showTrimTools;
    [ObservableProperty] private bool _isExporting;
    [ObservableProperty] private double _exportProgress;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMuted), nameof(MuteLabel))]
    private double _volume = 75;
    private double _volumeBeforeMute = new PlayerPreferences().Volume;
    [ObservableProperty] private int _themeIndex;
    [ObservableProperty] private string _subtitleFont = "";
    [ObservableProperty] private int _subtitleSizeIndex;
    [ObservableProperty] private bool _boldSubtitles;
    [ObservableProperty] private bool _reuseVideoWindow;
    [ObservableProperty] private bool _checkForUpdatesOnStartup;
    [ObservableProperty] private bool _isRegisteredForOpenWith;
    public string PlayLabel => IsPlaying ? "Pause" : "Play";
    public bool IsMuted => Volume == 0;
    public string MuteLabel => IsMuted ? "Unmute" : "Mute";
    public bool IsEditingVideo => IsVideo && ShowTrimTools;
    public bool HasWindowsIntegration => OperatingSystem.IsWindows();

    internal void ToggleMute()
    {
        if (IsMuted)
        {
            Volume = _volumeBeforeMute;
            return;
        }
        _volumeBeforeMute = Volume;
        Volume = 0;
    }
}

public sealed class MediaQueueEntry(string path, MediaKind kind)
{
    public string Path { get; } = path;
    public MediaKind Kind { get; } = kind;
    public string Name => System.IO.Path.GetFileName(Path);
}
