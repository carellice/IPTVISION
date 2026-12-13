using System.Net.NetworkInformation;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPTVISION.Services;

namespace IPTVISION.ViewModels;

/// <summary>
/// "Solo con la VPN": senza VPN il programma non usa la rete (lista, guida, server di casa, download)
/// e lascia aprire solo le Impostazioni. La VPN che conta è quella da cui escono i flussi: del server
/// di casa, o di questo PC con il flusso diretto o senza server.
/// </summary>
public sealed partial class MainViewModel
{
    [ObservableProperty] private bool _isVpnBlocked;
    [ObservableProperty] private bool _isVpnChecking;
    private bool _started;
    private DispatcherTimer? _vpnTimer;

    public bool ShowVpnBlock => IsVpnBlocked && !IsSettingsOpen;

    partial void OnIsVpnBlockedChanged(bool value) => OnPropertyChanged(nameof(ShowVpnBlock));

    public bool RequireVpn
    {
        get => _settings.RequireVpn;
        set
        {
            if (_settings.RequireVpn == value) return;
            _settings.RequireVpn = value;
            OnPropertyChanged();
            ScheduleSave();
            _ = CheckVpnAsync();
        }
    }

    /// <summary>All'avvio: con "Solo con la VPN" prima la verifica, poi lista, server e download.</summary>
    public async Task StartupAsync()
    {
        _vpnTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _vpnTimer.Tick += (_, _) => _ = CheckVpnAsync();
        _vpnTimer.Start();
        if (!_settings.RequireVpn) { await StartAsync(); return; }
        VpnGate.Allow = VpnCheckOnly;
        IsVpnBlocked = true;
        // Solo ciò che non usa la rete: così le Impostazioni si aprono anche senza VPN.
        LoginServer = _settings.Server ?? "";
        LoginUsername = _settings.Username ?? "";
        RefreshSavedLists();
        IsLoggedIn = _settings.HasAccount;
        await CheckVpnAsync();
    }

    private async Task StartAsync()
    {
        if (_started) return;
        _started = true;
        StartServer();
        DownloadService.Resume();
        await InitializeAsync();
    }

    private void StopAll()
    {
        _started = false;
        _refreshCts?.Cancel();
        LeaveVod();
        Player.Stop();
        if (CurrentChannel != null) CurrentChannel.IsPlaying = false;
        CurrentChannel = null;
        DownloadService.Suspend();
    }

    /// <summary>Con la VPN non attiva passano solo le verifiche: Surfshark, ipwho.is e la rete del server di casa.</summary>
    private bool VpnCheckOnly(Uri u) =>
        u.Host is "surfshark.com" or "ipwho.is" ||
        (_settings.HomeServer is { } h && Uri.TryCreate(h, UriKind.Absolute, out var home) &&
         home.Host == u.Host && home.Port == u.Port && u.AbsolutePath == "/api/network");

    [RelayCommand]
    public async Task CheckVpnAsync()
    {
        if (!_settings.RequireVpn)
        {
            VpnGate.Allow = null;
            IsVpnBlocked = false;
            await StartAsync();
            return;
        }
        if (IsVpnChecking) return;
        IsVpnChecking = true;
        bool? vpn = null;
        try
        {
            JsonObject? server = null;
            if (_settings.HomeServer is { } url)
            {
                try { server = await ServerApi.NetworkAsync(url, SettingsService.Unprotect(_settings.ProtectedPassword) ?? ""); }
                catch (Exception) { /* server non raggiungibile: conta questo PC */ }
            }
            var direct = server?["direct"] is JsonValue d && d.TryGetValue<bool>(out var dd) && dd;
            vpn = server != null && !direct
                ? (server["vpn"] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null)
                : (await ServerApi.OwnNetworkAsync()).Vpn;
        }
        catch (Exception ex) { Log.Write("Verifica della VPN non riuscita", ex); }
        IsVpnChecking = false;
        if (!_settings.RequireVpn) { await CheckVpnAsync(); return; }
        var blocked = !(vpn ?? DeviceVpn());
        IsVpnBlocked = blocked;
        if (blocked) { VpnGate.Allow = VpnCheckOnly; StopAll(); }
        else { VpnGate.Allow = null; await StartAsync(); }
    }

    /// <summary>Surfshark non sa dire se la VPN è sua: vale una VPN qualsiasi accesa su questo PC.</summary>
    private static bool DeviceVpn() => NetworkInterface.GetAllNetworkInterfaces().Any(n =>
        n.OperationalStatus == OperationalStatus.Up &&
        (n.NetworkInterfaceType is NetworkInterfaceType.Ppp or NetworkInterfaceType.Tunnel ||
         new[] { "VPN", "WireGuard", "Wintun", "TAP-", "OpenVPN" }.Any(k => n.Description.Contains(k, StringComparison.OrdinalIgnoreCase))));

    [RelayCommand]
    private void OpenSettingsFromVpn()
    {
        ExitTvMode();
        IsSettingsOpen = true;
    }
}
