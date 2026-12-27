using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPTVISION.Models;
using IPTVISION.Services;

namespace IPTVISION.ViewModels;

/// <summary>Una lista salvata come la mostrano Impostazioni e schermata di accesso.</summary>
public sealed record SavedListItem(SavedList List, string Alias, string Detail, bool IsActive, int ServerIndex = -1);

/// <summary>
/// Più account Xtream salvati, ognuno col suo nome: si passa dall'uno all'altro senza riscrivere la password.
/// Col server di casa le liste sono quelle del server, uguali su ogni dispositivo.
/// </summary>
public sealed partial class MainViewModel
{
    [ObservableProperty] private string _loginAlias = "";

    public ObservableCollection<SavedListItem> SavedLists { get; } = [];

    public bool HasSavedLists => SavedLists.Count > 0;

    private void RefreshSavedLists()
    {
        if (IsHomeServer) { _ = LoadServerListsAsync(); return; }
        // Account salvati prima delle liste: quello in uso diventa la prima lista.
        if (_settings.Lists.Count == 0 && _settings.HasAccount && !IsHomeServer)
        {
            _settings.Lists.Add(new SavedList
            {
                Alias = _settings.Username!, Server = _settings.Server!, Username = _settings.Username!,
                ProtectedPassword = _settings.ProtectedPassword,
            });
            ScheduleSave();
        }
        SavedLists.Clear();
        foreach (var l in _settings.Lists)
        {
            var active = IsLoggedIn && !IsHomeServer && l.Is(_settings.Server, _settings.Username);
            SavedLists.Add(new SavedListItem(l, l.Alias, $"{l.Username} · {l.Server} · {ExpiryText(l.ExpiresAt)}", active));
        }
        OnPropertyChanged(nameof(HasSavedLists));
    }

    private static string ExpiryText(DateTimeOffset? e) => e is { } d ? $"scade il {LongDate(d)}" : "nessuna scadenza";

    private static string LongDate(DateTimeOffset d) => d.ToLocalTime().ToString("d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("it-IT"));

    /// <summary>L'account IPTV in uso come lo mostrano le impostazioni: col server di casa è quello della lista attiva.</summary>
    public (string Server, string Username, string Expiry) ActiveAccount
    {
        get
        {
            var l = SavedLists.FirstOrDefault(x => x.IsActive)?.List;
            return (l?.Server ?? _settings.Server ?? "", l?.Username ?? _settings.Username ?? "", l?.ExpiresAt is { } e ? LongDate(e) : "Nessuna");
        }
    }

    private async Task LoadServerListsAsync()
    {
        if (_settings.HomeServer is not { } url) return;
        JsonArray lists;
        try { lists = await ServerApi.ListsAsync(url, SettingsService.Unprotect(_settings.ProtectedPassword) ?? ""); }
        catch (ServerException ex) { ServerStatus = ex.Message; return; }
        SavedLists.Clear();
        foreach (var n in lists.OfType<JsonObject>())
        {
            var l = new SavedList
            {
                Alias = (string?)n["alias"] ?? "", Server = (string?)n["server"] ?? "", Username = (string?)n["username"] ?? "",
                ExpiresAt = (long?)n["expiresAt"] is { } sec ? DateTimeOffset.FromUnixTimeSeconds(sec) : null,
            };
            SavedLists.Add(new SavedListItem(l, l.Alias, $"{l.Username} · {l.Server} · {ExpiryText(l.ExpiresAt)}", IsLoggedIn && (bool?)n["active"] == true, (int?)n["index"] ?? -1));
        }
        OnPropertyChanged(nameof(HasSavedLists));
    }

    /// <summary>Col server di casa: liste e guida ripartono da zero, il gettone del server resta.</summary>
    private async Task ReloadFromServerAsync(JsonObject? state)
    {
        var token = _settings.ProtectedPassword;
        ResetSession();
        _settings.ProtectedPassword = token;
        SettingsService.Save(_settings);
        CacheService.Clear();
        if (state != null) ApplyServerState(state);
        await InitializeAsync();
    }

    partial void OnIsLoggedInChanged(bool value) { if (value) _beforeAdd = null; RefreshSavedLists(); OnPropertyChanged(nameof(IsAddingList)); OnPropertyChanged(nameof(ShowServerDown)); OnPropertyChanged(nameof(ShowVpnBlock)); }

    /// <summary>Dopo un accesso riuscito: aggiunge la lista o aggiorna quella con stesso server e utente.</summary>
    private void SaveList(string server, string user, string protectedPassword, AuthInfo auth)
    {
        var l = _settings.Lists.FirstOrDefault(x => x.Is(server, user));
        if (l == null) _settings.Lists.Add(l = new SavedList { Server = server, Username = user });
        if (!string.IsNullOrWhiteSpace(LoginAlias) || l.Alias.Length == 0) l.Alias = string.IsNullOrWhiteSpace(LoginAlias) ? user : LoginAlias.Trim();
        l.ProtectedPassword = protectedPassword;
        l.ExpiresAt = auth.ExpiresAt;
        LoginAlias = "";
        SettingsService.Save(_settings);
        RefreshSavedLists();
    }

    /// <summary>La scadenza letta a ogni aggiornamento finisce anche nella lista in uso.</summary>
    private void UpdateListExpiry(AuthInfo auth)
    {
        if (IsHomeServer || _settings.Lists.FirstOrDefault(x => x.Is(_settings.Server, _settings.Username)) is not { } l) return;
        if (l.ExpiresAt == auth.ExpiresAt) return;
        l.ExpiresAt = auth.ExpiresAt;
        ScheduleSave();
        RefreshSavedLists();
    }

    [RelayCommand]
    private async Task UseList(SavedListItem item)
    {
        if (item.IsActive) return;
        if (_settings.HomeServer is { } url)
        {
            try { await ReloadFromServerAsync(await ServerApi.UseListAsync(url, SettingsService.Unprotect(_settings.ProtectedPassword) ?? "", item.ServerIndex)); }
            catch (ServerException ex) { ShowToast(ex.Message); }
            return;
        }
        if (IsLoggedIn) ResetSession();
        _settings.Server = item.List.Server;
        _settings.Username = item.List.Username;
        _settings.ProtectedPassword = item.List.ProtectedPassword;
        SettingsService.Save(_settings);
        LoginError = null;
        await InitializeAsync();
    }

    [RelayCommand]
    private async Task RemoveList(SavedListItem item)
    {
        if (_settings.HomeServer is { } url)
        {
            try { await ServerApi.RemoveListAsync(url, Token, item.ServerIndex); }
            catch (ServerException ex) { ShowToast(ex.Message); return; }
            if (item.IsActive) await LogoutXtream();
            RefreshSavedLists();
            return;
        }
        _settings.Lists.Remove(item.List);
        SettingsService.Save(_settings);
        if (item.IsActive) ResetSession();
        RefreshSavedLists();
    }

    /// <summary>Torna alla schermata di accesso per una lista nuova; le liste salvate restano lì da scegliere.</summary>
    [RelayCommand]
    private void AddList()
    {
        _beforeAdd = SavedLists.FirstOrDefault(x => x.IsActive);
        ShowLogin();
        OnPropertyChanged(nameof(IsAddingList));
    }

    private SavedListItem? _beforeAdd;

    /// <summary>Si sta aggiungendo una lista: con "Annulla" si torna a quella di prima.</summary>
    public bool IsAddingList => _beforeAdd != null && !IsLoggedIn;

    [RelayCommand]
    private Task CancelAddList() => _beforeAdd is { } l ? UseList(l with { IsActive = false }) : Task.CompletedTask;

    /// <summary>Esce dall'account IPTV: col server di casa vale per tutti i dispositivi collegati, che restano collegati.</summary>
    [RelayCommand]
    private async Task LogoutXtream()
    {
        if (_settings.HomeServer is not { } url) { Logout(); return; }
        try { await ServerApi.LogoutXtreamAsync(url, Token); }
        catch (ServerException ex) { ShowToast(ex.Message); return; }
        ShowLogin();
    }

    private void ShowLogin()
    {
        IsServerLogin = false;
        var token = _settings.ProtectedPassword;
        ResetSession();
        if (IsHomeServer) { _settings.ProtectedPassword = token; SettingsService.Save(_settings); }
        LoginServer = LoginUsername = LoginAlias = "";
        LoginError = null;
    }
}
