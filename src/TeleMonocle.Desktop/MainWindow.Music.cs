using Avalonia.Threading;
using LibVLCSharp.Shared;
using TeleMonocle.Media;

namespace TeleMonocle.Desktop;

public sealed partial class MainWindow
{
    private void MusicMetadataChanged(NativePlayback session) => Dispatcher.UIThread.Post(() =>
    {
        if (_closing || !ReferenceEquals(session, _playback) || _path is not { } path) return;
        _viewModel.MusicTitle = ReadTag(MetadataType.Title) ?? Path.GetFileNameWithoutExtension(path);
        _viewModel.MusicArtist = ReadTag(MetadataType.Artist);
        _viewModel.MusicAlbum = ReadTag(MetadataType.Album);

        string? ReadTag(MetadataType type) => session.ReadMetadata(type)?.Trim() is { Length: > 0 } value
            ? value : null;
    });
}
