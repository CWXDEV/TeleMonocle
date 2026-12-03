using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Interactivity;
using TeleMonocle.Desktop.Platforms;

namespace TeleMonocle.Desktop;

public sealed partial class MainWindow
{
    private Version? _packageVersion;
    private ReleaseUpdate? _availableUpdate;
    private CancellationTokenSource? _updateCancellation;
    private Task _updateTask = Task.CompletedTask;

    private void InitializeUpdates()
    {
        if (Program.UpdateStatus.Length > 0) _viewModel.Status = Program.UpdateStatus;
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;
        try { _packageVersion = PortablePackage.InstalledVersion(AppContext.BaseDirectory); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { return; }
        if (_packageVersion is null || _packageVersion == new Version(0, 0, 0)) return;
        UpdateVersion.Text = $"Version {_packageVersion}";
        UpdatePanel.IsVisible = true;
    }

    private async void CheckUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (_closing || _updateCancellation is not null || _packageVersion is not { } version) return;
        _updateTask = CheckUpdateAsync(version);
        await _updateTask;
    }

    private async Task CheckUpdateAsync(Version version)
    {
        using var cancellation = new CancellationTokenSource();
        _updateCancellation = cancellation;
        CheckUpdateButton.IsEnabled = false;
        UpdateActions.IsVisible = false;
        UpdateMessage.Text = "Checking GitHub for updates…";
        try
        {
            _availableUpdate = await GitHubUpdates.CheckAsync(version, cancellation.Token);
            UpdateMessage.Text = _availableUpdate is { } update ? $"Version {update.Version} is available." : "You’re up to date.";
            UpdateActions.IsVisible = _availableUpdate is not null;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) when (IsUpdateError(error)) { UpdateMessage.Text = "Could not check for updates. " + error.Message; }
        finally
        {
            _updateCancellation = null;
            CheckUpdateButton.IsEnabled = true;
        }
    }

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
