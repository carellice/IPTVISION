using System.Text.Json.Nodes;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPTVISION.Models;
using IPTVISION.Services;

namespace IPTVISION.ViewModels;

/// <summary>Un browser o un dispositivo collegato all'account del server di casa.</summary>
public sealed record ServerDevice(string Id, string Name, DateTimeOffset LastSeen, bool Current);

/// <summary>
/// Server di casa: IPTVISION su CasaOS fa da server Xtream. Le liste, la guida e i flussi passano da lì,
/// preferiti e posizioni sono quelli dell'account del server e restano uguali su ogni dispositivo.
/// </summary>
public sealed partial class MainViewModel
{
    private readonly List<JsonObject> _pendingOps = [];
    private DispatcherTimer? _serverTimer;

    /// <summary>La schermata di accesso mostra il modulo del server di casa invece di quello Xtream.</summary>
    [ObservableProperty] private bool _isServerLogin;
    [ObservableProperty] private string _serverAddress = "";
    [ObservableProperty] private string _serverUser = "";
    [ObservableProperty] private string _serverInvite = "";
    [ObservableProperty] private bool _serverRegister;
    [ObservableProperty] private bool _serverBusy;
    [ObservableProperty] private string? _serverError;
    /// <summary>Perché l'ultima sincronizzazione non è riuscita; null = tutto a posto.</summary>
    [ObservableProperty] private string? _serverStatus;

    public bool IsHomeServer => _settings.HomeServer != null;
    public string? HomeServerUrl => _settings.HomeServer;

    private void InitServer()
    {
        _positions.Changed += op => QueueServerOp(op);
        ServerAddress = _settings.HomeServer ?? "";
        // Le modifiche fatte qui partono, quelle degli altri dispositivi arrivano.
        _serverTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _serverTimer.Tick += (_, _) => { if (!_started) return; if (IsHomeServer) _ = FlushServerOpsAsync(); _ = SyncContinueAsync(); PullJellyfin(); };
        _serverTimer.Start();
    }

    /// <summary>All'apertura il server di casa non ha risposto: finché non torna si possono guardare solo i download.</summary>
    [ObservableProperty] private bool _serverDown;
    /// <summary>L'avviso copre tutto tranne la pagina dei download e il video che si sta guardando.</summary>
    public bool ShowServerDown => ServerDown && !VpnGate.Blocked && IsLoggedIn && !IsWatching && (IsTvMode || Section != Section.Downloads);
    public bool HasFinishedDownloads => DownloadService.Items.Any(i => i.IsDone);
    partial void OnServerDownChanged(bool value) => OnPropertyChanged(nameof(ShowServerDown));

    /// <summary>Server di casa all'avvio: si aspetta che risponda, poi profili e novità.</summary>
    private async Task StartServerAsync()
    {
        if (_settings.HomeServer is not { } url) return;
        _profilesPending = true;
        if (!await ServerApi.ReachableAsync(url))
        {
            ServerDown = true;
            do await Task.Delay(3000);
            // Un download in corso di visione non si interrompe con "Chi guarda?".
            while (_settings.HomeServer == url && (IsWatching || !await ServerApi.ReachableAsync(url)));
            ServerDown = false;
            if (_settings.HomeServer != url) { _profilesPending = false; return; }
            if (!HasMovies) _moviesTask = null;
            if (!HasSeries) _seriesTask = null;
            _ = InitializeAsync();
        }
        _ = LoadProfilesAsync(atStart: true);
        _ = PullServerAsync(force: true);
    }

    [RelayCommand]
    private void OpenOffline()
    {
        ExitTvMode();
        Go(Section.Downloads);
    }

    private void NotifyServer()
    {
        OnPropertyChanged(nameof(IsHomeServer));
        OnPropertyChanged(nameof(HomeServerUrl));
    }

    private void QueueServerOp(JsonObject op, bool now = false)
    {
        if (!IsHomeServer) return;
        _pendingOps.Add(op);
        if (now) _ = FlushServerOpsAsync();
    }

    private async Task FlushServerOpsAsync()
    {
        if (_settings.HomeServer is not { } url || _pendingOps.Count == 0) return;
        var token = SettingsService.Unprotect(_settings.ProtectedPassword) ?? "";
        var ops = _pendingOps.ToList();
        _pendingOps.Clear();
        try
        {
            ApplyServerState(await ServerApi.OpsAsync(url, token, new JsonArray(ops.Select(o => (JsonNode)o.DeepClone()).ToArray())));
        }
        catch (ServerException ex)
        {
            // Server spento o fuori rete: le modifiche restano in coda e ripartono al prossimo giro.
            _pendingOps.InsertRange(0, ops);
            ServerStatus = ex.Message;
        }
    }

    /// <summary>Entrando in film e serie: col server di casa arrivano subito le posizioni degli altri dispositivi.</summary>
    private async Task RefreshContinueAsync()
    {
        if (_settings.HomeServer == null) return;
        await FlushServerOpsAsync();
        await PullServerAsync();
    }

    private async Task PullServerAsync(bool force = false)
    {
        if (_settings.HomeServer is not { } url) return;
        var token = SettingsService.Unprotect(_settings.ProtectedPassword) ?? "";
        try
        {
            if (await ServerApi.StateAsync(url, token, force || !_settings.HomePlaylists || !_settings.HomePlaylistAny ? null : _settings.HomeRevision) is { } state) ApplyServerState(state);
            ServerStatus = null;
            _ = CheckNewEpisodesAsync();
        }
        catch (ServerException ex)
        {
            ServerStatus = ex.Message;
        }
    }

    /// <summary>Preferiti e posizioni dell'account, cambiati magari da un altro dispositivo.</summary>
    private void ApplyServerState(JsonObject state)
    {
        if (_pendingOps.Count > 0) return; // prima partono le nostre
        _settings.HomeRevision = (int?)state["revision"] ?? -1;
        _settings.HomePlaylists = state["playlists"] != null;
        _settings.HomePlaylistAny = (bool?)state["playlistAny"] == true;
        // Nomi e immagini cambiati da un altro dispositivo.
        if (state["profiles"] != null) ShowProfiles(state);
        _settings.Favorites = (state["favorites"] as JsonArray)?.Select(n => (int?)n ?? 0).ToHashSet() ?? [];
        ScheduleSave();
        _positions.ReplaceWith(state);
        NotifyBrowse();
        foreach (var c in _all) c.IsFavorite = _settings.Favorites.Contains(c.StreamId);
        foreach (var m in _movies) m.Progress = _positions.GetProgress(m.Key);
        foreach (var s in _series) s.Progress = ToContinue(s) ? 0.5 : 0;
        // Preferiti e playlist di canali.
        if (Mode == LibraryMode.Live) { RebuildCategories(); ApplyFilter(); }
        else RefreshContinueCount();
        // Chiave TMDB dell'account: il server non l'ha mai avuta, allora diventa quella di questo PC.
        if (state["tmdbKey"] is JsonValue k && k.TryGetValue<string>(out var key))
        {
            if (key != (_settings.TmdbKey ?? "")) ApplyTmdbKey(key);
        }
        else if (HasOwnTmdb) QueueServerOp(new JsonObject { ["op"] = "tmdbKey", ["key"] = _settings.TmdbKey }, now: true);
        // "Nascondi XXX" è del profilo: senza QueueServerOp, che lo rimanderebbe indietro.
        if (state["hideAdult"] is JsonValue h && h.TryGetValue<bool>(out var hide) && hide != _settings.HideAdult)
        {
            _settings.HideAdult = hide;
            OnPropertyChanged(nameof(HideAdult));
            ReapplyHidden();
        }
        ApplyServerJellyfin(state);
    }

    /// <summary>
    /// Collega il server di casa: accede (o crea l'account), porta sul server l'account IPTV di questo PC se lì
    /// manca, unisce preferiti e posizioni di qui a quelli del server, poi usa il server come server Xtream.
    /// Se qualcosa va storto il programma resta com'era.
    /// </summary>
    public async Task ConnectServerAsync(string password)
    {
        var url = ServerApi.NormalizeUrl(ServerAddress);
        if (url.Length == 0 || string.IsNullOrWhiteSpace(ServerUser) || string.IsNullOrEmpty(password))
        {
            ServerError = "Inserisci indirizzo del server, nome utente e password.";
            return;
        }
        await ConnectAsync(url, () => ServerApi.LoginAsync(url, ServerUser.Trim(), password, ServerRegister, ServerInvite.Trim()));
    }

    /// <param name="done">Prima che liste e guida ripartano dal server.</param>
    private async Task ConnectAsync(string url, Func<Task<ServerLogin>> access, Action? done = null)
    {
        ServerBusy = true;
        ServerError = null;
        string? token = null;
        try
        {
            var login = await access();
            token = login.Token;
            var ownPassword = IsHomeServer ? null : (_settings.HasAccount ? SettingsService.Unprotect(_settings.ProtectedPassword) : null);
            if (!login.HasXtream)
            {
                if (ownPassword == null)
                    throw new ServerException("Questo account non ha ancora un account IPTV: aggiungilo da D Vision nel browser, poi riprova.");
                await ServerApi.SendXtreamAsync(url, token, new XtreamAccount(_settings.Server!, _settings.Username!, ownPassword));
            }
            var mine = _positions.ToServerJson();
            mine["favorites"] = new JsonArray(_settings.Favorites.Select(f => (JsonNode)f).ToArray());
            // Le liste salvate su questo PC si aggiungono a quelle del server.
            if (!IsHomeServer)
                mine["lists"] = new JsonArray(_settings.Lists.Select(l => (JsonNode)new JsonObject
                {
                    ["alias"] = l.Alias, ["server"] = l.Server, ["username"] = l.Username,
                    ["password"] = SettingsService.Unprotect(l.ProtectedPassword) ?? "", ["expiresAt"] = l.ExpiresAt?.ToUnixTimeSeconds(),
                }).ToArray());
            // Già collegati a un server: preferiti e posizioni di qui sono di quell'account, non vanno in un altro.
            var state = IsHomeServer ? await ServerApi.StateAsync(url, token, null) ?? [] : await ServerApi.ImportNativeAsync(url, token, mine);

            if (_settings.HomeServer is { } old) await ServerApi.LogoutAsync(old, SettingsService.Unprotect(_settings.ProtectedPassword) ?? "");
            else
            {
                _settings.OwnServer = _settings.Server;
                _settings.OwnUsername = _settings.Username;
                _settings.OwnProtectedPassword = _settings.ProtectedPassword;
            }
            ResetSession();
            _pendingOps.Clear();
            _settings.Server = url;
            _settings.Username = login.Username;
            _settings.ProtectedPassword = SettingsService.Protect(login.Token);
            _settings.HomeServer = url;
            _jellyfinOffered = false;
            ApplyServerState(state);
            SettingsService.Save(_settings);
            NotifyServer();
            IsServerLogin = false;
            ServerStatus = null;
            done?.Invoke();
            _ = LoadProfilesAsync(atStart: true);
            await InitializeAsync();
        }
        catch (Exception ex) when (ex is ServerException or XtreamException)
        {
            if (token != null && SettingsService.Unprotect(_settings.ProtectedPassword) != token) await ServerApi.LogoutAsync(url, token);
            ServerError = ex.Message;
        }
        finally
        {
            ServerBusy = false;
        }
    }

    /// <summary>
    /// "Copia dal telefono": la configurazione arrivata a <see cref="SetupReceiver"/> prende il posto di quella di qui
    /// (il formato è in PhoneSetup.kt). Se non funziona resta tutto com'era; <paramref name="done"/> appena è a posto.
    /// </summary>
    public async Task ReceiveSetupAsync(JsonObject setup, Action done)
    {
        if (ServerBusy) return;
        if (setup["home"] is JsonObject home)
        {
            var url = (string?)home["url"] ?? "";
            await ConnectAsync(url, () => ServerApi.PairAsync(url, (string?)home["token"] ?? ""), () => { ApplySetupOptions(setup); done(); });
            if (ServerError is { } error) throw new ServerException(error);
            return;
        }
        var lists = (setup["lists"] as JsonArray)?.OfType<JsonObject>()
            .Select(l => (Active: (bool?)l["active"] == true, Password: (string?)l["password"] ?? "", List: new SavedList
            {
                Alias = (string?)l["alias"] ?? "", Server = (string?)l["server"] ?? "", Username = (string?)l["username"] ?? "",
                ExpiresAt = (long?)l["expiresAt"] is { } sec ? DateTimeOffset.FromUnixTimeSeconds(sec) : null,
            })).Where(l => l.List.Server.Length > 0 && l.List.Username.Length > 0).ToList() ?? [];
        if (lists.Count == 0) throw new ServerException("Il telefono non ha mandato nessuna lista.");
        var use = lists.FirstOrDefault(l => l.Active, lists[0]);
        ServerBusy = true;
        try
        {
            await new XtreamClient(new XtreamAccount(use.List.Server, use.List.Username, use.Password)).AuthenticateAsync(CancellationToken.None);
        }
        catch (XtreamException ex) { throw new ServerException(ex.Message); }
        finally { ServerBusy = false; }
        if (IsHomeServer) Logout();
        IsServerLogin = false;
        foreach (var (_, password, l) in lists)
        {
            l.ProtectedPassword = SettingsService.Protect(password);
            if (l.Alias.Length == 0) l.Alias = l.Username;
            _settings.Lists.RemoveAll(x => x.Is(l.Server, l.Username));
            _settings.Lists.Add(l);
        }
        if ((string?)setup["tmdbKey"] is { Length: > 0 } key) ApplyTmdbKey(key);
        if (JellyfinAccount.From(setup["jellyfin"]) is { } jellyfin) { _settings.Jellyfin = jellyfin; ApplyJellyfin(); }
        ApplySetupOptions(setup);
        done();
        await UseList(new SavedListItem(use.List, use.List.Alias, "", false));
    }

    private void ApplySetupOptions(JsonObject setup)
    {
        if (setup["options"] is not JsonObject o) return;
        // Col server di casa "Nascondi XXX" è del profilo, arriva già da lì.
        if (!IsHomeServer) _settings.HideAdult = (bool?)o["hideAdult"] ?? _settings.HideAdult;
        _settings.GroupQualities = (bool?)o["groupQualities"] ?? _settings.GroupQualities;
        _settings.SingleChannelList = (bool?)o["singleChannelList"] ?? _settings.SingleChannelList;
        SettingsService.Save(_settings);
        foreach (var p in new[] { nameof(HideAdult), nameof(GroupQualities), nameof(SingleChannelList), nameof(IsSingleChannelList) }) OnPropertyChanged(p);
    }

    /// <summary>I browser e i dispositivi collegati all'account del server.</summary>
    [ObservableProperty] private IReadOnlyList<ServerDevice> _devices = [];

    public async Task LoadDevicesAsync()
    {
        if (_settings.HomeServer is not { } url) { Devices = []; return; }
        try { ShowDevices(await ServerApi.DevicesAsync(url, Token)); }
        catch (ServerException) { Devices = []; }
    }

    public async Task EndDeviceAsync(ServerDevice d)
    {
        if (_settings.HomeServer is not { } url) return;
        try { ShowDevices(await ServerApi.EndDeviceAsync(url, Token, d.Id)); }
        catch (ServerException ex) { ShowToast(ex.Message); }
    }

    private void ShowDevices(JsonArray a) => Devices = a.OfType<JsonObject>()
        .Select(d => new ServerDevice((string?)d["id"] ?? "", (string?)d["device"] ?? "", DateTimeOffset.FromUnixTimeMilliseconds((long?)d["lastSeen"] ?? 0), (bool?)d["current"] == true)).ToList();

    public async Task ChangePasswordAsync(string current, string password)
    {
        if (_settings.HomeServer is not { } url) return;
        await ServerApi.ChangePasswordAsync(url, Token, current, password);
        ShowToast("Password cambiata");
    }

    /// <summary>Elimina l'account del server e torna all'accesso.</summary>
    public async Task DeleteAccountAsync(string password)
    {
        if (_settings.HomeServer is not { } url) return;
        await ServerApi.DeleteAccountAsync(url, Token, password);
        Logout();
    }

    private void RestoreOwnAccount()
    {
        _settings.Server = _settings.OwnServer;
        _settings.Username = _settings.OwnUsername;
        _settings.OwnServer = _settings.OwnUsername = _settings.OwnProtectedPassword = null;
        _settings.HomeServer = null;
        _settings.HomeRevision = -1;
        _settings.HomePlaylists = _settings.HomePlaylistAny = false;
        _settings.HomeJellyfin = null;
        _settings.LastStreamId = null;
        LoginServer = _settings.Server ?? "";
        LoginUsername = _settings.Username ?? "";
        ApplyJellyfin();
        NotifyServer();
    }

    [RelayCommand]
    private void ToggleServerLogin()
    {
        IsServerLogin = !IsServerLogin;
        ServerError = null;
        LoginError = null;
    }
}
