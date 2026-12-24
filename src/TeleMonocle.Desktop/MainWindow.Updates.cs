using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using TeleMonocle.Desktop.Platforms;

namespace TeleMonocle.Desktop;

public sealed partial class MainWindow
{
    private Version? _packageVersion;
    private ReleaseUpdate? _availableUpdate;
    private CancellationTokenSource? _updateCancellation;
    private Task _updateTask = Task.CompletedTask;
    private bool _offerUpdateInBanner;

    private void InitializeUpdates()
    {
        if (Program.UpdateStatus.Length > 0) _viewModel.Status = Program.UpdateStatus;
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;
        Version? version;
        try { version = PortablePackage.InstalledVersion(AppContext.BaseDirectory); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { return; }
        if (version is null || version == new Version(0, 0, 0)) return;
        ConfigureUpdateControls(version, _viewModel.CheckForUpdatesOnStartup, GitHubUpdates.CheckAsync);
    }

    internal void ConfigureUpdateControls(Version version, bool checkOnStartup, Func<Version, CancellationToken, Task<ReleaseUpdate?>> check)
    {
        _packageVersion = version;
        UpdateVersion.Text = $"Version {version}";
        UpdatePanel.IsVisible = true;
        if (checkOnStartup) Opened += CheckAfterOpening;

        void CheckAfterOpening(object? sender, EventArgs e)
        {
            Opened -= CheckAfterOpening;
            Dispatcher.UIThread.Post(() => _ = StartUpdateCheck(check, onStartup: true), DispatcherPriority.Background);
        }
    }

    private async void CheckUpdateClick(object? sender, RoutedEventArgs e) => await StartUpdateCheck(GitHubUpdates.CheckAsync);

    private Task StartUpdateCheck(Func<Version, CancellationToken, Task<ReleaseUpdate?>> check, bool onStartup = false)
    {
        if (_closing || _updateCancellation is not null || _packageVersion is not { } version) return Task.CompletedTask;
        _updateTask = CheckUpdateAsync(version, check, onStartup);
        return _updateTask;
    }

    private async Task CheckUpdateAsync(Version version, Func<Version, CancellationToken, Task<ReleaseUpdate?>> check, bool onStartup)
    {
        using var cancellation = new CancellationTokenSource();
        _updateCancellation = cancellation;
        CheckUpdateButton.IsEnabled = false;
        BannerUpdateButton.IsEnabled = PostponeUpdateButton.IsEnabled = false;
        UpdateActions.IsVisible = false;
        UpdateMessage.Text = "Checking GitHub for updates…";
        try
        {
            var update = await check(version, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            _availableUpdate = update;
            UpdateMessage.Text = update is null ? "You’re up to date." : $"Version {update.Version} is available.";
            var settingsLabel = update is null ? "Settings" : $"Settings · Version {update.Version} available";
            SettingsButton.Classes.Set("selected", update is not null);
            ToolTip.SetTip(SettingsButton, settingsLabel);
            AutomationProperties.SetName(SettingsButton, settingsLabel);
            if (onStartup) _offerUpdateInBanner = true;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) when (IsUpdateError(error)) { UpdateMessage.Text = "Could not check for updates. " + error.Message; }
        finally
        {
            _updateCancellation = null;
            CheckUpdateButton.IsEnabled = true;
            BannerUpdateButton.IsEnabled = PostponeUpdateButton.IsEnabled = true;
            UpdateActions.IsVisible = _availableUpdate is not null;
            RefreshUpdateBanner();
        }
    }

    // Postponing lasts until the next startup check. Settings still offers the update in the meantime.
    private void PostponeUpdateClick(object? sender, RoutedEventArgs e)
    {
        _offerUpdateInBanner = false;
        RefreshUpdateBanner();
    }

    // Full screen is reserved for media, so the banner waits until the window leaves it.
    private void RefreshUpdateBanner() =>
        UpdateBanner.IsVisible = _offerUpdateInBanner && _availableUpdate is not null && !_titleBarInPopup;

    private async void InstallUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (_closing || _updateCancellation is not null || _availableUpdate is not { } update) return;
        if (_viewModel.IsBusy || _viewModel.IsExporting)
        {
            UpdateMessage.Text = "Wait for the current operation to finish before updating.";
            return;
        }
        _updateTask = InstallUpdateAsync(update);
        await _updateTask;
    }

    private async Task InstallUpdateAsync(ReleaseUpdate update)
    {
        using var cancellation = new CancellationTokenSource();
        _updateCancellation = cancellation;
        CheckUpdateButton.IsEnabled = InstallUpdateButton.IsEnabled = false;
        BannerUpdateButton.IsEnabled = PostponeUpdateButton.IsEnabled = false;
        string? work = null;
        try
        {
            UpdateMessage.Text = "Downloading update…";
            work = PortableUpdater.CreateWork(AppContext.BaseDirectory);
            await PortableUpdater.PrepareAsync(work, update, new Progress<int>(percent =>
            {
                if (ReferenceEquals(_updateCancellation, cancellation))
                    UpdateMessage.Text = percent < 100 ? $"Downloading update… {percent}%" : "Verifying and unpacking update…";
            }), cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (_viewModel.IsBusy || _viewModel.IsExporting)
                throw new InvalidOperationException("Wait for the current operation to finish before updating.");
            if (!_preferences.Save()) throw new IOException("Could not save settings before restarting.");
            PortableUpdater.Start(work, Program.LowMemory);
            work = null;
            Close();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) when (IsUpdateError(error)) { UpdateMessage.Text = "Could not install the update. " + error.Message; }
        finally
        {
            if (work is not null) await Task.Run(() => PortableUpdater.RemoveWork(work));
            _updateCancellation = null;
            CheckUpdateButton.IsEnabled = InstallUpdateButton.IsEnabled = true;
            BannerUpdateButton.IsEnabled = PostponeUpdateButton.IsEnabled = true;
        }
    }

    private void OpenUpdateReleaseClick(object? sender, RoutedEventArgs e)
    {
        if (_availableUpdate is not { } update) return;
        try { using var browser = Process.Start(new ProcessStartInfo(update.Page.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception error) when (IsUpdateError(error)) { UpdateMessage.Text = "Could not open release notes. " + error.Message; }
    }

    private static bool IsUpdateError(Exception error) => error is IOException or UnauthorizedAccessException or InvalidDataException or
        HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or System.Xml.XmlException or
        InvalidOperationException or Win32Exception;
}
