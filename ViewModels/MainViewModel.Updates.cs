using System;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlowDesk.Services;

namespace FlowDesk.ViewModels;

public sealed partial class MainViewModel
{
    private const string CheckLabel = "Check for updates";
    private const string WaitText = "Downloaded. Install it when your session is over.";

    private readonly Updater _updater = new();
    private bool _downloaded;

    [ObservableProperty] private bool _updateChecks;
    [ObservableProperty] private string _updateText = "";
    [ObservableProperty] private string _updateButton = CheckLabel;
    [ObservableProperty] private bool _isUpdateBusy;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(OfferUpdate))] private bool _hasUpdate;

    public string VersionText => $"FlowDesk {_updater.Version}";
    /// <summary>Show the update on the main screen, but never in the middle of a session.</summary>
    public bool OfferUpdate => HasUpdate && IsReady;

    partial void OnIsReadyChanged(bool value)
    {
        OnPropertyChanged(nameof(OfferUpdate));
        if (_downloaded) UpdateText = value ? "Downloaded and ready to install." : WaitText;
    }

    /// <summary>The quiet check when the app opens. It only speaks up when there is something new.</summary>
    public async Task CheckQuietlyAsync()
    {
        if (!UpdateChecks || !_updater.CanUpdate) return;
        try
        {
            if (await _updater.CheckAsync()) ShowFound();
        }
        catch (Exception)
        {
            // Offline, most likely. The button in Settings reports problems; this doesn't.
        }
    }

    [RelayCommand]
    private async Task Update()
    {
        if (IsUpdateBusy) return;
        if (!_updater.CanUpdate)
        {
            UpdateText = "This copy wasn't installed with the installer, so it can't update itself.";
            return;
        }

        IsUpdateBusy = true;
        try
        {
            if (HasUpdate) await InstallAsync();
            else await CheckAsync();
        }
        finally
        {
            IsUpdateBusy = false;
        }
    }

    private async Task CheckAsync()
    {
        UpdateText = "Checking";
        try
        {
            if (await _updater.CheckAsync()) ShowFound();
            else UpdateText = "You have the latest version.";
        }
        catch (Exception)
        {
            UpdateText = "Couldn't reach GitHub. Check your connection, then try again.";
        }
    }

    private async Task InstallAsync()
    {
        if (!_downloaded)
        {
            UpdateText = "Downloading";
            try
            {
                await _updater.DownloadAsync(percent => Dispatcher.UIThread.Post(() =>
                {
                    if (!_downloaded) UpdateText = $"Downloading, {percent}%";
                }));
                _downloaded = true;
            }
            catch (Exception)
            {
                UpdateText = "The download didn't finish. Try again.";
                return;
            }
        }

        UpdateButton = $"Restart to install {_updater.NewVersion}";
        if (!Ready)
        {
            UpdateText = WaitText;
            return;
        }

        UpdateText = "Installing";
        try
        {
            _updater.InstallAndRestart();
        }
        catch (Exception)
        {
            UpdateText = "The update didn't install. Close FlowDesk, open it again and retry.";
        }
    }

    private void ShowFound()
    {
        HasUpdate = true;
        UpdateText = $"Version {_updater.NewVersion} is available.";
        UpdateButton = $"Update to {_updater.NewVersion}";
    }
}
