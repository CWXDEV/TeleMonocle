using System.Runtime.Versioning;
using TeleMonocle.Core;
using TeleMonocle.Desktop.Platforms;
using Microsoft.Win32;
using Xunit;

namespace TeleMonocle.Desktop.Tests;

[SupportedOSPlatform("windows")]
public sealed class WindowsFileAssociationsTests : IDisposable
{
    private readonly string _registryPath = @"Software\WindowsPhotoAlt\RegistrationTests\" + Guid.NewGuid().ToString("N");
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "TeleMonocle.RegistrationTests", Guid.NewGuid().ToString("N"));
    public static bool IsWindows => OperatingSystem.IsWindows();

    [Fact(Skip = "Windows registration requires Windows.", SkipUnless = nameof(IsWindows))]
    public void RegistrationGroupsImageVideoAndAudioSelections()
    {
        using var root = Registry.CurrentUser.CreateSubKey(_registryPath);
        var executable = CreateExecutable("TeleMonocle ü.exe");
        var registration = new WindowsFileAssociations(root);
        registration.Register(executable);
        Assert.True(registration.IsRegistered(executable));
        using var command = root.OpenSubKey(@"Software\Classes\WindowsPhotoAlt.MediaViewer.Video\shell\open\command");
        Assert.Equal($"\"{executable}\" \"%1\"", command?.GetValue(""));
        using var verb = root.OpenSubKey(@"Software\Classes\WindowsPhotoAlt.MediaViewer.Video\shell\open");
        Assert.Equal("Player", verb?.GetValue("MultiSelectModel"));
        var classId = Assert.IsType<string>(command?.GetValue("DelegateExecute"));
        Assert.True(Guid.TryParse(classId, out _));
        using var server = root.OpenSubKey($@"Software\Classes\CLSID\{classId}\LocalServer32");
        Assert.Equal($"\"{executable}\" --explorer-open", server?.GetValue(""));
        using var image = root.OpenSubKey(@"Software\Classes\WindowsPhotoAlt.MediaViewer.Image\shell\open\command");
        Assert.Equal(classId, image?.GetValue("DelegateExecute"));
        using var audio = root.OpenSubKey(@"Software\Classes\WindowsPhotoAlt.MediaViewer.Audio\shell\open");
        Assert.Equal("Player", audio?.GetValue("MultiSelectModel"));
        using var audioCommand = audio?.OpenSubKey("command");
        Assert.Equal(classId, audioCommand?.GetValue("DelegateExecute"));
        using var capabilities = root.OpenSubKey(WindowsFileAssociations.ApplicationKey + @"\Capabilities\FileAssociations");
        Assert.Equal(WindowsFileAssociations.ApplicationId + ".Audio", capabilities?.GetValue(".flac"));
        Assert.Equal(WindowsFileAssociations.ApplicationId + ".Audio", capabilities?.GetValue(".mp3"));
        Assert.Equal(MediaFile.ImageExtensions.Length + MediaFile.VideoExtensions.Length + MediaFile.AudioExtensions.Length, capabilities?.ValueCount);
        using var supported = root.OpenSubKey(@"Software\Classes\Applications\TeleMonocle ü.exe\SupportedTypes");
        Assert.Equal(capabilities?.ValueCount, supported?.ValueCount);
    }

    [Fact(Skip = "Windows registration requires Windows.", SkipUnless = nameof(IsWindows))]
    public void RegisterAndRemovePreserveDefaultsAndOtherApplications()
    {
        using var root = Registry.CurrentUser.CreateSubKey(_registryPath);
        using (var extension = root.CreateSubKey(@"Software\Classes\.mp4")) extension.SetValue("", "Other.Video");
        using (var choices = root.CreateSubKey(@"Software\Classes\.mp4\OpenWithProgids")) choices.SetValue("Other.Video", Array.Empty<byte>(), RegistryValueKind.None);
        using (var choice = root.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.mp4\UserChoice"))
        {
            choice.SetValue("ProgId", "Other.Video");
            choice.SetValue("Hash", "unchanged-test-sentinel");
        }
        var executable = CreateExecutable("TeleMonocle.exe");
        var registration = new WindowsFileAssociations(root);
        registration.Register(executable);
        registration.Register(executable);
        string? classId;
        using (var command = root.OpenSubKey(@"Software\Classes\WindowsPhotoAlt.MediaViewer.Video\shell\open\command"))
            classId = command?.GetValue("DelegateExecute") as string;
        Assert.True(registration.Unregister(executable));
        using var server = root.OpenSubKey($@"Software\Classes\CLSID\{classId}");
        Assert.Null(server);
        Assert.False(registration.IsRegistered(executable));
        Assert.False(registration.Unregister(executable));
        using var extensionAfter = root.OpenSubKey(@"Software\Classes\.mp4");
        Assert.Equal("Other.Video", extensionAfter?.GetValue(""));
        using var choicesAfter = root.OpenSubKey(@"Software\Classes\.mp4\OpenWithProgids");
        Assert.Contains("Other.Video", choicesAfter!.GetValueNames());
        Assert.DoesNotContain("WindowsPhotoAlt.MediaViewer.Video", choicesAfter.GetValueNames());
        using var choiceAfter = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.mp4\UserChoice");
        Assert.Equal("Other.Video", choiceAfter?.GetValue("ProgId"));
        Assert.Equal("unchanged-test-sentinel", choiceAfter?.GetValue("Hash"));
    }

    [Fact(Skip = "Windows registration requires Windows.", SkipUnless = nameof(IsWindows))]
    public void AnOlderBuildCannotRemoveTheNewerBuildsRegistration()
    {
        using var root = Registry.CurrentUser.CreateSubKey(_registryPath);
        var first = CreateExecutable("first.exe");
        var second = CreateExecutable("second.exe");
        var registration = new WindowsFileAssociations(root);
        registration.Register(first);
        string? oldClassId;
        using (var command = root.OpenSubKey(@"Software\Classes\WindowsPhotoAlt.MediaViewer.Video\shell\open\command"))
            oldClassId = command?.GetValue("DelegateExecute") as string;
        registration.Register(second);
        using (var command = root.OpenSubKey(@"Software\Classes\WindowsPhotoAlt.MediaViewer.Video\shell\open\command"))
            Assert.NotEqual(oldClassId, command?.GetValue("DelegateExecute"));
        using (var oldServer = root.OpenSubKey($@"Software\Classes\CLSID\{oldClassId}"))
            Assert.Null(oldServer);
        using (var previousApplication = root.OpenSubKey(@"Software\Classes\Applications\first.exe")) Assert.Null(previousApplication);
        Assert.False(registration.Unregister(first));
        Assert.True(registration.IsRegistered(second));
        Assert.True(registration.Unregister(second));
    }

    [Fact(Skip = "Windows registration requires Windows.", SkipUnless = nameof(IsWindows))]
    public void MissingExecutablesAreRejectedBeforeWritingRegistryValues()
    {
        using var root = Registry.CurrentUser.CreateSubKey(_registryPath);
        Assert.Throws<ArgumentException>(() => new WindowsFileAssociations(root).Register(Path.Combine(_directory, "missing.exe")));
        Assert.Equal(0, root.SubKeyCount);
    }

    private string CreateExecutable(string filename)
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, filename);
        File.WriteAllBytes(path, []);
        return path;
    }

    public void Dispose()
    {
        if (OperatingSystem.IsWindows()) Registry.CurrentUser.DeleteSubKeyTree(_registryPath, throwOnMissingSubKey: false);
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
