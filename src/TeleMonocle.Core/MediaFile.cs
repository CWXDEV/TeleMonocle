namespace TeleMonocle.Core;

public enum MediaKind { Image, Video, Audio }

public static class MediaFile
{
    public static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".bmp", ".webp", ".gif"];
    public static readonly string[] VideoExtensions = [".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi"];
    public static readonly string[] AudioExtensions = [".mp3", ".flac", ".wav", ".aac", ".m4a", ".ogg", ".opus"];

    public static MediaKind? Classify(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (ImageExtensions.Contains(extension)) return MediaKind.Image;
        if (VideoExtensions.Contains(extension)) return MediaKind.Video;
        if (AudioExtensions.Contains(extension)) return MediaKind.Audio;
        return null;
    }
}
