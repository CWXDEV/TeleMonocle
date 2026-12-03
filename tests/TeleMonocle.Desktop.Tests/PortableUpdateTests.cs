using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using TeleMonocle.Desktop.Platforms;
using Xunit;

namespace TeleMonocle.Desktop.Tests;

public sealed class PortableUpdateTests : IDisposable
{
    private const string Asset = "TeleMonocle-win-x64-aot.zip";
    private readonly string _work = Directory.CreateTempSubdirectory("TeleMonocle-update-test-").FullName;

    [AvaloniaFact]
    public void SettingsUpdateControlsAreAvailableInTheWindowNameScope()
    {
        var window = new MainWindow();
        Assert.NotNull(window.FindControl<Button>("CheckUpdateButton"));
        Assert.NotNull(window.FindControl<Button>("InstallUpdateButton"));
    }

    [Fact]
    public async Task CheckSelectsNewestPublishedWindowsPackageWithVerifiedMetadata()
    {
        var digest = new string('a', 64);
        string Release(string tag, string asset = Asset, bool draft = false, string? url = null, string? hash = null) => $$"""
            {"tag_name":"{{tag}}","draft":{{(draft ? "true" : "false")}},"prerelease":true,"assets":[
              {"name":"{{asset}}","state":"uploaded","size":10,"digest":"sha256:{{hash ?? digest}}",
               "browser_download_url":"{{url ?? $"{GitHubUpdates.Repository}/releases/download/{tag}/{asset}"}}"}]}
            """;
        var releases = string.Join(',', new[]
        {
            Release("v0.4.0"), Release("v0.5.0"), Release("v0.2.0"), Release("v0.8.0", draft: true),
            Release("v0.8.1", asset: "TeleMonocle-linux-x64-aot.tar.gz"), Release("v0.8.2", url: "https://example.com/bad.zip"),
            Release("v0.8.3", hash: new string('z', 64))
        });
        using var json = new MemoryStream(Encoding.UTF8.GetBytes($"[{releases}]"));
        var found = await GitHubUpdates.ReadReleasesAsync(json, new Version(0, 3, 0), TestContext.Current.CancellationToken);
        Assert.NotNull(found);
        Assert.Equal(new Version(0, 5, 0), found.Version);
        Assert.Equal(Convert.FromHexString(digest), found.Hash);
        json.Position = 0;
        Assert.Null(await GitHubUpdates.ReadReleasesAsync(json, found.Version, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DownloadRequiresTheExpectedLengthAndSha256()
    {
        byte[] bytes = [1, 2, 3];
        var update = new ReleaseUpdate(new Version(0, 5, 0), new Uri(GitHubUpdates.Repository), bytes.Length, SHA256.HashData(bytes));
        using var correct = new MemoryStream(bytes);
        using var incorrect = new MemoryStream([1, 2, 4]);
        using var truncated = new MemoryStream([1, 2]);
        using var oversized = new MemoryStream([1, 2, 3, 4]);
        using var destination = new MemoryStream();
        var cancellation = TestContext.Current.CancellationToken;
        await GitHubUpdates.CopyVerifiedAsync(correct, destination, update, null, cancellation);
        Assert.Equal(bytes, destination.ToArray());
        foreach (var input in new[] { incorrect, truncated, oversized })
            await Assert.ThrowsAsync<InvalidDataException>(() => GitHubUpdates.CopyVerifiedAsync(input, Stream.Null, update, null, cancellation));
    }

    [Fact]
    public void InstallReplacesManagedFilesAndPreservesUserFiles()
    {
        var current = CreatePackage("current", "1.0.0", "obsolete.dll");
        var next = CreatePackage("next", "1.1.0", "dependency.dll");
        File.WriteAllText(Path.Combine(current, "tools", "notes.txt"), "my notes");
        PortablePackage.Apply(current, next, Path.Combine(_work, "backup"));
        Assert.Equal(new Version(1, 1, 0), PortablePackage.InstalledVersion(current));
        Assert.Equal("1.1.0", File.ReadAllText(Path.Combine(current, "TeleMonocle.exe")));
        Assert.Equal("1.1.0", File.ReadAllText(Path.Combine(current, "dependency.dll")));
        Assert.Equal("my notes", File.ReadAllText(Path.Combine(current, "tools", "notes.txt")));
        Assert.False(File.Exists(Path.Combine(current, "obsolete.dll")));
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("tools/ffmpeg.exe:alternate")]
    [InlineData("notes.txt")]
    public void InstallRejectsUnsafePathsAndUnmanagedCollisions(string file)
    {
        var current = CreatePackage("current", "1.0.0");
        var next = CreatePackage("next", "1.1.0", "notes.txt");
        File.WriteAllText(Path.Combine(current, "notes.txt"), "my notes");
        if (file != "notes.txt") File.AppendAllLines(Path.Combine(next, PortablePackage.Manifest), [file]);
        var error = Record.Exception(() => PortablePackage.Apply(current, next, Path.Combine(_work, "backup")));
        Assert.True(error is IOException or InvalidDataException);
        Assert.Equal("my notes", File.ReadAllText(Path.Combine(current, "notes.txt")));
        Assert.Equal(new Version(1, 0, 0), PortablePackage.InstalledVersion(current));
    }

    [Fact]
    public void LockedExecutableRollsBackPreviouslyReplacedFilesOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;
        var current = CreatePackage("current", "1.0.0", "obsolete.dll");
        var next = CreatePackage("next", "1.1.0", "dependency.dll");
        using var locked = File.OpenRead(Path.Combine(current, "TeleMonocle.exe"));
        Assert.ThrowsAny<IOException>(() => PortablePackage.Apply(current, next, Path.Combine(_work, "backup")));
        Assert.Equal(new Version(1, 0, 0), PortablePackage.InstalledVersion(current));
        Assert.Equal("1.0.0", File.ReadAllText(Path.Combine(current, "tools", "ffprobe.exe")));
        Assert.Equal("1.0.0", File.ReadAllText(Path.Combine(current, "obsolete.dll")));
        Assert.False(File.Exists(Path.Combine(current, "dependency.dll")));
    }

    private string CreatePackage(string name, string version, params string[] extra)
    {
        var root = Directory.CreateDirectory(Path.Combine(_work, name)).FullName;
        string[] files = ["TeleMonocle.exe", "libvlc/win-x64/libvlc.dll", "libvlc/win-x64/plugins/plugins.dat",
            "tools/ffmpeg.exe", "tools/ffprobe.exe", .. extra];
        foreach (var file in files)
        {
            var path = Path.Combine(root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, version);
        }
        File.WriteAllLines(Path.Combine(root, PortablePackage.Manifest), [version, .. files]);
        return root;
    }

    public void Dispose() => Directory.Delete(_work, recursive: true);
}
