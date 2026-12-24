using System.Net;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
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
        Assert.NotNull(window.FindControl<CheckBox>("CheckForUpdatesOnStartupBox"));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpeningTheWindowChecksForUpdatesOnlyWhenEnabled(bool enabled)
    {
        var window = new MainWindow();
        var calls = 0;
        var version = new Version(0, 2, 4);
        var update = new ReleaseUpdate(new Version(0, 2, 5), new Uri(GitHubUpdates.Repository), 10, new byte[32]);
        window.ConfigureUpdateControls(version, enabled, (installed, _) =>
        {
            Assert.True(window.IsVisible);
            Assert.Equal(version, installed);
            calls++;
            return Task.FromResult<ReleaseUpdate?>(update);
        });
        try
        {
            Assert.Equal(0, calls);
            window.Show();
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.Equal(enabled ? 1 : 0, calls);
            Assert.Equal(enabled, window.FindControl<Button>("SettingsButton")!.Classes.Contains("selected"));
            var model = Assert.IsType<MainViewModel>(window.DataContext);
            Assert.Equal("", model.Status);
            Assert.Equal(enabled, window.FindControl<Border>("UpdateBanner")!.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task StartupBannerOffersTheUpdateUntilPostponed()
    {
        var window = await OpenWithUpdate();
        try
        {
            var banner = window.FindControl<Border>("UpdateBanner")!;
            var update = window.FindControl<Button>("BannerUpdateButton")!;
            var postpone = window.FindControl<Button>("PostponeUpdateButton")!;
            var message = window.FindControl<TextBlock>("UpdateBannerMessage")!;
            var model = Assert.IsType<MainViewModel>(window.DataContext);
            Assert.True(banner.IsVisible);
            Assert.Equal("Version 0.2.5 is available.", message.Text);
            Assert.Equal("Update and restart app", update.Content);
            Assert.Equal("Postpone update", postpone.Content);
            Assert.True(update.IsEffectivelyEnabled);

            // The update button reaches the installer, which refuses to start during an export.
            model.IsExporting = true;
            update.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("Wait for the current operation to finish before updating.", message.Text);
            model.IsExporting = false;

            window.WindowState = WindowState.FullScreen;
            Dispatcher.UIThread.RunJobs();
            Assert.False(banner.IsVisible);
            window.WindowState = WindowState.Normal;
            Dispatcher.UIThread.RunJobs();
            Assert.True(banner.IsVisible);

            postpone.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(banner.IsVisible);
            window.WindowState = WindowState.FullScreen;
            Dispatcher.UIThread.RunJobs();
            window.WindowState = WindowState.Normal;
            Dispatcher.UIThread.RunJobs();
            Assert.False(banner.IsVisible);
            Assert.True(window.FindControl<Grid>("UpdateActions")!.IsVisible);
        }
        finally { window.Close(); }

        var reopened = await OpenWithUpdate();
        try { Assert.True(reopened.FindControl<Border>("UpdateBanner")!.IsVisible); }
        finally { reopened.Close(); }
    }

    private static async Task<MainWindow> OpenWithUpdate()
    {
        var window = new MainWindow();
        var update = new ReleaseUpdate(new Version(0, 2, 5), new Uri(GitHubUpdates.Repository), 10, new byte[32]);
        window.ConfigureUpdateControls(new Version(0, 2, 4), true, (_, _) => Task.FromResult<ReleaseUpdate?>(update));
        window.Show();
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        return window;
    }

    [Fact]
    public async Task CheckSelectsNewestPublishedWindowsPackageWithVerifiedMetadata()
    {
        var digest = new string('a', 64);
        var requests = new List<string>();
        using var client = new HttpClient(new ReleaseHandler(url =>
        {
            requests.Add(url);
            return url switch
            {
                GitHubUpdates.Repository + "/releases.atom" => Feed("v0.4.0", "v0.5.0", "v0.2.0", "v0.8.0", "v0.9.0-beta", "v00.9.0"),
                GitHubUpdates.Repository + "/releases/download/v0.8.0/" + Asset + ".update.json" => new(HttpStatusCode.NotFound),
                GitHubUpdates.Repository + "/releases/download/v0.5.0/" + Asset + ".update.json" => new(HttpStatusCode.OK)
                {
                    Content = new StringContent($$"""{"sha256":"{{digest}}","size":10}""")
                },
                _ => throw new InvalidOperationException($"Unexpected request: {url}")
            };
        }));
        var found = await GitHubUpdates.CheckAsync(client, new Version(0, 3, 0), TestContext.Current.CancellationToken);
        Assert.NotNull(found);
        Assert.Equal(new Version(0, 5, 0), found.Version);
        Assert.Equal($"{GitHubUpdates.Repository}/releases/download/v0.5.0/{Asset}", found.Download.AbsoluteUri);
        Assert.Equal(10, found.Size);
        Assert.Equal(Convert.FromHexString(digest), found.Hash);
        Assert.Equal(3, requests.Count);

        requests.Clear();
        Assert.Null(await GitHubUpdates.CheckAsync(client, new Version(0, 8, 0), TestContext.Current.CancellationToken));
        Assert.Single(requests);
    }

    [Theory]
    [InlineData(0, 'a')]
    [InlineData(536870913, 'a')]
    [InlineData(10, 'z')]
    public async Task CheckRejectsInvalidUpdateMetadata(long size, char digestCharacter)
    {
        var digest = new string(digestCharacter, 64);
        using var client = new HttpClient(new ReleaseHandler(url => url.EndsWith(".atom", StringComparison.Ordinal) ? Feed("v0.5.0") : new(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""{"size":{{size}},"sha256":"{{digest}}"}""")
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() => GitHubUpdates.CheckAsync(client, new Version(0, 3, 0), TestContext.Current.CancellationToken));
    }

    private static HttpResponseMessage Feed(params string[] tags)
    {
        var entries = string.Concat(tags.Select(tag => $"""<entry><link rel="alternate" href="{GitHubUpdates.Repository}/releases/tag/{tag}"/></entry>"""));
        return new(HttpStatusCode.OK)
        {
            Content = new StringContent($"""
                <feed xmlns="http://www.w3.org/2005/Atom">
                  {entries}
                  <entry><link rel="alternate" href="https://example.com/releases/tag/v9.0.0"/></entry>
                </feed>
                """, Encoding.UTF8, "application/atom+xml")
        };
    }

    private sealed class ReleaseHandler(Func<string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request.RequestUri!.AbsoluteUri));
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
