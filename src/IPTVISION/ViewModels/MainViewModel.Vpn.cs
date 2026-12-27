using IPTVISION.Services;

namespace IPTVISION.ViewModels;

/// <summary>"Solo con VPN": senza la VPN di D Net il programma si ferma, resta solo la pagina delle impostazioni.</summary>
public sealed partial class MainViewModel
{
    public bool ShowVpnBlock => VpnGate.Blocked && !(IsLoggedIn && !IsTvMode && !IsWatching && Section == Section.Settings);

    public bool VpnOnly
    {
        get => _settings.VpnOnly;
        set
        {
            if (_settings.VpnOnly == value) return;
            _settings.VpnOnly = value;
            SettingsService.Save(_settings);
            VpnGate.Set(value);
            OnPropertyChanged();
        }
    }

    private void InitVpn()
    {
        VpnGate.Set(_settings.VpnOnly);
        VpnGate.Changed += OnVpnChanged;
    }

    /// <summary>La VPN si è spenta e si ferma tutto, o si è accesa e si riparte da soli.</summary>
    private void OnVpnChanged()
    {
        if (VpnGate.Blocked)
        {
            _refreshCts?.Cancel();
            StopWatching();
        }
        // Con il server di casa ancora da raggiungere riparte da sé (StartServerAsync).
        else if (_started && !ServerDown)
        {
            if (!HasMovies) _moviesTask = null;
            if (!HasSeries) _seriesTask = null;
            _ = InitializeAsync();
        }
        OnPropertyChanged(nameof(ShowVpnBlock));
        OnPropertyChanged(nameof(ShowServerDown));
    }

    public void OpenVpnSettings()
    {
        ExitTvMode();
        IsProfilePickerOpen = false;
        Go(Section.Settings);
    }
}
