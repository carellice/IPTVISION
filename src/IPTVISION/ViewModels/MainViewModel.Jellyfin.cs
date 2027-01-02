using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPTVISION.Models;
using IPTVISION.Services;

namespace IPTVISION.ViewModels;

/// <summary>Il Jellyfin di chi usa il programma (<see cref="Services.Jellyfin"/>): collegarlo, la sua pagina, la ricerca e la riproduzione.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Il Jellyfin collegato, qui o sul server di casa: solo allora c'è la sua pagina.</summary>
    [ObservableProperty] private Jellyfin? _jellyfin;
    [ObservableProperty] private bool _isJellyfinBusy;
    [ObservableProperty] private string? _jellyfinError;

    /// <summary>Un server di casa di prima di Jellyfin: si aggiorna da solo di notte.</summary>
    private bool _jellyfinUnknown;
    /// <summary>Quello di questo PC è già stato proposto al server di casa.</summary>
    private bool _jellyfinOffered;

    private void InitJellyfin()
    {
        _positions.Jellyfin!.Changed += op => Jellyfin?.OnChange(op, ShowToast);
        ApplyJellyfin();
    }

    /// <summary>Collegato, cambiato o tolto, qui o da un altro dispositivo: la sua pagina compare e scompare.</summary>
    private void ApplyJellyfin()
    {
        var account = _settings.HomeServer != null ? _settings.HomeJellyfin : _settings.Jellyfin;
        var address = account == null ? null : _settings.HomeServer is { } home ? $"{home}/jellyfin/{Token}" : account.Url;
        if (account == Jellyfin?.Account && address == Jellyfin?.Address) return;
        Jellyfin?.Stopped();
        _positions.Jellyfin!.Clear();
        foreach (var id in _seriesInfo.Keys.Where(k => k < 0).ToList()) _seriesInfo.Remove(id);
        // La scheda aperta era dell'altro server.
        if (Detail is ArtworkItem { OnJellyfin: true }) CloseDetail();
        JellyfinShelf = null;
        (JellyfinHits, _jellyfinAsked) = ([], default);
        Jellyfin = account == null ? null : new Jellyfin(account, address!, _settings.JellyfinDevice, _positions.Jellyfin, NotifyBrowse);
        if (Section != Section.Jellyfin) return;
        if (Jellyfin == null) Go(Section.Home); else Jellyfin.Refresh();
    }

    /// <summary>Sulla pagina di Jellyfin: quello che intanto si è guardato sugli altri dispositivi.</summary>
    private void PullJellyfin()
    {
        if (Section == Section.Jellyfin && !IsWatching && !VpnGate.Blocked) Jellyfin?.Refresh();
    }

    /// <summary>Col server di casa Jellyfin è del profilo: lo ritrova su tutti i dispositivi collegati. Vero se è andata.</summary>
    public Task<bool> ConnectJellyfinAsync(string address, string user, string password) => JellyfinCall("Jellyfin collegato: ha una pagina tutta sua", async () =>
    {
        if (string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(user)) throw new JellyfinException("Inserisci indirizzo e nome utente di Jellyfin.");
        if (_settings.HomeServer is not { } home)
        {
            _settings.Jellyfin = await JellyfinApi.LoginAsync(address, user, password, _settings.JellyfinDevice);
            ApplyJellyfin();
            SettingsService.Save(_settings);
            return;
        }
        if (_jellyfinUnknown) throw new JellyfinException("Per Jellyfin serve la versione nuova del server di casa: si aggiorna da solo di notte.");
        ApplyServerJellyfin(await ServerApi.SetJellyfinAsync(home, Token, new JsonObject { ["url"] = address, ["username"] = user, ["password"] = password }));
    });

    public Task<bool> DisconnectJellyfinAsync() => JellyfinCall("Jellyfin scollegato", async () =>
    {
        if (_settings.HomeServer is { } home) { ApplyServerJellyfin(await ServerApi.RemoveJellyfinAsync(home, Token)); return; }
        if (_settings.Jellyfin is not { } account) return;
        _settings.Jellyfin = null;
        ApplyJellyfin();
        SettingsService.Save(_settings);
        await JellyfinApi.LogoutAsync(account, _settings.JellyfinDevice);
    });

    private async Task<bool> JellyfinCall(string done, Func<Task> work)
    {
        if (IsJellyfinBusy) return false;
        JellyfinError = null;
        IsJellyfinBusy = true;
        try
        {
            await work();
            ShowToast(done);
            return true;
        }
        catch (Exception ex) when (ex is JellyfinException or ServerException) { JellyfinError = ex.Message; return false; }
        finally { IsJellyfinBusy = false; }
    }

    /// <summary>"jellyfin" nello stato del server di casa: i suoi dati, null se nel profilo principale non si è mai collegato, false se non c'è.</summary>
    private async void ApplyServerJellyfin(JsonObject state)
    {
        _jellyfinUnknown = !state.ContainsKey("jellyfin");
        _settings.HomeJellyfin = JellyfinAccount.From(state["jellyfin"]);
        ScheduleSave();
        ApplyJellyfin();
        // Era collegato solo su questo PC: diventa del profilo principale.
        if (_jellyfinUnknown || state["jellyfin"] != null || _jellyfinOffered || _settings.Jellyfin is not { } mine || _settings.HomeServer is not { } home) return;
        _jellyfinOffered = true;
        try { ApplyServerJellyfin(await ServerApi.SetJellyfinAsync(home, Token, new JsonObject { ["url"] = mine.Url, ["token"] = mine.Token })); }
        catch (ServerException ex) { ShowToast($"Jellyfin non passato al server di casa. {ex.Message}"); }
    }

    // ---------- La pagina ----------

    /// <summary>La libreria o il genere aperto; null = la pagina con le righe.</summary>
    public Jellyfin.Shelf? JellyfinShelf { get; private set; }

    public void OpenJellyfinShelf(Jellyfin.Shelf? shelf)
    {
        JellyfinShelf = shelf;
        if (shelf != null) Jellyfin?.LoadGrid(shelf, JellyfinSort.Value, retry: true);
        CloseDetail();
        NotifyBrowse();
    }

    public IReadOnlyList<SortOption> JellyfinSorts => MovieSorts;
    public SortOption JellyfinSort
    {
        get => MovieSorts.FirstOrDefault(o => o.Value.ToString() == _settings.ListSort.GetValueOrDefault("Jellyfin")) ?? MovieSorts[0];
        set { _settings.ListSort["Jellyfin"] = value.Value.ToString(); ScheduleSave(); NotifyBrowse(); }
    }

    // ---------- Ricerca ----------

    /// <summary>Quello che ha Jellyfin, chiesto quando si smette di scrivere.</summary>
    public IReadOnlyList<Title> JellyfinHits { get; private set; } = [];
    private (string Text, SearchScope Scope) _jellyfinAsked;

    private async void SearchJellyfin()
    {
        var asked = (Text: (SearchText ?? "").Trim(), Scope: SearchScope);
        if (asked == _jellyfinAsked) return;
        _jellyfinAsked = asked;
        if (Jellyfin is not { } j || asked.Text.Length < 2 || asked.Scope is SearchScope.Channels or SearchScope.Seen) { JellyfinHits = []; return; }
        await Task.Delay(300);
        if (asked != _jellyfinAsked) return;
        _ = FindJellyfinSagas();
        var found = await j.Search(asked.Text, asked.Scope switch { SearchScope.Movies => "Movie", SearchScope.Series => "Series", _ => "Movie,Series" });
        if (asked != _jellyfinAsked) return;
        JellyfinHits = found;
        NotifyBrowse();
    }

    // ---------- Riproduzione ----------

    /// <summary>Un film o un episodio di Jellyfin: solo quel file, con l'audio e i sottotitoli preferiti lì.</summary>
    private async void PlayJellyfin(string key, long resume, Func<bool> still)
    {
        var run = ++_speedRun;
        Player.Stop();
        if (Jellyfin is not { } j) return;
        try
        {
            var source = await j.GetSource(key);
            if (run != _speedRun || !still()) return;
            j.Started(key, source.Session, resume);
            Player.Play(source.Url, live: false, startMs: resume, tracks: source);
        }
        catch (JellyfinException ex)
        {
            if (run != _speedRun || !still()) return;
            ShowToast(ex.Message);
            StopWatching();
        }
    }
}
