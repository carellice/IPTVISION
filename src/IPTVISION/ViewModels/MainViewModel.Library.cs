using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPTVISION.Models;
using IPTVISION.Services;

namespace IPTVISION.ViewModels;

/// <summary>Film e serie TV (on demand): catalogo, dettaglio serie, riproduzione con ripresa.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Film e serie salvati da più di così si riscaricano, in sottofondo, quando si entra nel programma.</summary>
    private static readonly TimeSpan LibraryMaxAge = TimeSpan.FromHours(1);
    private DateTimeOffset _moviesAt, _seriesAt;

    private readonly PositionStore _positions = PositionStore.Load();
    private readonly Dictionary<int, SeriesInfo> _seriesInfo = [];
    private DispatcherTimer _positionTimer = null!;
    private DispatcherTimer _nextTimer = null!;
    private int _positionTicks;

    private List<Movie> _movies = [];
    private List<Series> _series = [];
    private List<Category> _vodCats = [];
    private List<Category> _seriesCats = [];
    private (List<Category> Cats, List<VodData> Items)? _rawMovies;
    private (List<Category> Cats, List<SeriesData> Items)? _rawSeries;
    private Task? _moviesTask;
    private Task? _seriesTask;
    private Series? _playingSeries;
    private CancellationTokenSource? _seriesCts;

    // ---------- Stato ----------

    [ObservableProperty] private IReadOnlyList<Movie> _visibleMovies = [];
    [ObservableProperty] private IReadOnlyList<Series> _visibleSeries = [];
    [ObservableProperty] private bool _isLibraryLoading;

    [ObservableProperty] private Series? _openSeries;
    [ObservableProperty] private string? _openSeriesPlot;
    [ObservableProperty] private string? _openSeriesMeta;
    [ObservableProperty] private IReadOnlyList<SeasonItem> _seasons = [];
    [ObservableProperty] private SeasonItem? _selectedSeason;
    [ObservableProperty] private IReadOnlyList<Episode> _visibleEpisodes = [];
    [ObservableProperty] private bool _isSeriesLoading;
    [ObservableProperty] private string? _seriesError;

    [ObservableProperty] private Movie? _currentMovie;
    [ObservableProperty] private Episode? _currentEpisode;
    [ObservableProperty] private bool _isVod;
    [ObservableProperty] private ArtworkItem? _nowPlayingArtwork;
    [ObservableProperty] private string? _nowPlayingMeta;
    [ObservableProperty] private string? _nowPlayingPlot;

    [ObservableProperty] private long _positionMs;
    [ObservableProperty] private long _durationMs;
    [ObservableProperty] private string _positionText = "0:00";
    [ObservableProperty] private string _durationText = "0:00";
    [ObservableProperty] private bool _hasPreviousEpisode;
    [ObservableProperty] private bool _hasNextEpisode;
    /// <summary>A che ora finisce film o episodio, guardandolo fino in fondo da adesso.</summary>
    [ObservableProperty] private string? _endsAtText;
    /// <summary>Nell'ultimo minuto di un episodio, come su Netflix, il pulsante per passare al successivo.</summary>
    [ObservableProperty] private bool _showNextEpisodeButton;

    [ObservableProperty] private Episode? _nextEpisodeOffer;
    [ObservableProperty] private int _nextEpisodeCountdown;

    private void InitLibrary()
    {
        _positionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _positionTimer.Tick += (_, _) => TrackPosition();
        _positionTimer.Start();

        _nextTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _nextTimer.Tick += (_, _) =>
        {
            if (NextEpisodeOffer == null) { _nextTimer.Stop(); return; }
            if (--NextEpisodeCountdown <= 0) PlayNextEpisodeNow();
        };
    }

    private void ResetLibrary()
    {
        _movies = [];
        _rawMovies = null;
        _rawSeries = null;
        _series = [];
        _vodCats = [];
        _seriesCats = [];
        _moviesTask = _seriesTask = null;
        _seriesInfo.Clear();
        VisibleMovies = [];
        VisibleSeries = [];
        OpenSeries = null;
    }

    partial void OnNextEpisodeOfferChanged(Episode? value) => ShowIdlePlaceholder = IsIdle && value == null;

    partial void OnVisibleMoviesChanged(IReadOnlyList<Movie> value) => NotifyCounts();
    partial void OnVisibleSeriesChanged(IReadOnlyList<Series> value) => NotifyCounts();

    // ---------- Caricamento catalogo ----------

    private Task EnsureMoviesAsync() => _moviesTask ??= LoadMoviesAsync(force: false);
    private Task EnsureSeriesAsync() => _seriesTask ??= LoadSeriesAsync(force: false);

    private Task ReloadMoviesAsync() => _moviesTask = LoadMoviesAsync(force: true);
    private Task ReloadSeriesAsync() => _seriesTask = LoadSeriesAsync(force: true);

    /// <summary>Tornando sul programma: le liste con più di un'ora si aggiornano dietro a quelle a schermo.</summary>
    public void RefreshOldLibrary()
    {
        if (!_started || VpnGate.Blocked) return;
        if (HasMovies && _moviesTask is { IsCompleted: true } && DateTimeOffset.Now - _moviesAt > LibraryMaxAge) _moviesTask = LoadMoviesAsync(force: false);
        if (HasSeries && _seriesTask is { IsCompleted: true } && DateTimeOffset.Now - _seriesAt > LibraryMaxAge) _seriesTask = LoadSeriesAsync(force: false);
    }

    private async Task LoadMoviesAsync(bool force)
    {
        if (_client == null) return;
        var client = _client;
        IsRefreshing = true;
        IsLibraryLoading = _movies.Count == 0;
        try
        {
            var cache = await Task.Run(() => CacheService.LoadLibrary<VodData>("vod", client.Account.Key));
            if (cache != null && _movies.Count == 0) { PopulateMovies(cache.Categories, cache.Items); _moviesAt = cache.SavedAt; CatalogChanged(); }
            if (cache != null && !force && DateTimeOffset.Now - cache.SavedAt < LibraryMaxAge) return;
            IsLibraryLoading = _movies.Count == 0;
    
            var cats = await client.GetVodCategoriesAsync(CancellationToken.None);
            // Fuori dall'interfaccia: leggere migliaia di titoli la fermerebbe un attimo.
            var items = await Task.Run(() => client.GetVodStreamsAsync(CancellationToken.None, FreshList));
            if (client != _client) return;
            _moviesAt = DateTimeOffset.Now;
            _ = Task.Run(() => CacheService.SaveLibrary("vod", client.Account.Key, new LibraryCache<VodData> { SavedAt = DateTimeOffset.Now, Categories = cats, Items = items }));
            var oldIds = _rawMovies?.Items.Select(m => m.StreamId).ToHashSet() ?? [];
            var ids = items.Select(i => i.StreamId).ToHashSet();
            // In sottofondo, senza titoli nuovi o tolti la pagina resta com'è.
            if (!force && ids.SetEquals(oldIds)) return;
            var news = oldIds.Count == 0 ? 0 : ids.Count(id => !oldIds.Contains(id));
            PopulateMovies(cats, items);
            CatalogChanged();
            // Le novità le annuncia solo "Aggiorna".
            if (!force) return;
            if (news > 0) ShowToast(news == 1 ? "1 film nuovo" : $"{news} film nuovi");
            else ShowToast("Film aggiornati: nessun titolo nuovo");
        }
        catch (XtreamException ex)
        {
            if (_movies.Count == 0) ShowToast(ex.Message);
            else if (force) ShowToast("Server non raggiungibile: uso l'elenco film salvato");
            if (_movies.Count == 0) _moviesTask = null; // riprova alla prossima apertura
        }
        finally
        {
            IsLibraryLoading = false;
            IsRefreshing = false;
            }
    }

    /// <summary>Col server di casa, con una lista già a schermo, si può aspettare che scarichi quella nuova.</summary>
    private string? FreshList => IsHomeServer ? "fresh=1" : null;

    private async Task LoadSeriesAsync(bool force)
    {
        if (_client == null) return;
        var client = _client;
        IsRefreshing = true;
        IsLibraryLoading = _series.Count == 0;
        try
        {
            var cache = await Task.Run(() => CacheService.LoadLibrary<SeriesData>("series", client.Account.Key));
            if (cache != null && _series.Count == 0) { PopulateSeries(cache.Categories, cache.Items); _seriesAt = cache.SavedAt; CatalogChanged(); }
            if (cache != null && !force && DateTimeOffset.Now - cache.SavedAt < LibraryMaxAge) return;
    
            var cats = await client.GetSeriesCategoriesAsync(CancellationToken.None);
            var items = await Task.Run(() => client.GetSeriesAsync(CancellationToken.None, FreshList));
            if (client != _client) return;
            _seriesAt = DateTimeOffset.Now;
            _ = Task.Run(() => CacheService.SaveLibrary("series", client.Account.Key, new LibraryCache<SeriesData> { SavedAt = DateTimeOffset.Now, Categories = cats, Items = items }));
            if (force) _seriesInfo.Clear();
            var oldIds = _rawSeries?.Items.Select(s => s.SeriesId).ToHashSet() ?? [];
            var ids = items.Select(i => i.SeriesId).ToHashSet();
            if (!force && ids.SetEquals(oldIds)) return;
            var news = oldIds.Count == 0 ? 0 : ids.Count(id => !oldIds.Contains(id));
            PopulateSeries(cats, items);
            CatalogChanged();
            if (!force) return;
            if (news > 0) ShowToast(news == 1 ? "1 serie nuova" : $"{news} serie nuove");
            else ShowToast("Serie aggiornate: nessun titolo nuovo");
        }
        catch (XtreamException ex)
        {
            if (_series.Count == 0) ShowToast(ex.Message);
            else if (force) ShowToast("Server non raggiungibile: uso l'elenco serie salvato");
            if (_series.Count == 0) _seriesTask = null;
        }
        finally
        {
            IsLibraryLoading = false;
            IsRefreshing = false;
            _ = SyncContinueAsync();
        }
    }

    private void PopulateMovies(List<Category> cats, List<VodData> items)
    {
        var playingId = CurrentMovie?.StreamId;
        _rawMovies = (cats, items);
        (cats, items) = WithoutHidden(cats, items, i => i.CategoryId);
        _vodCats = cats;
        _movies = items.GroupBy(i => i.StreamId).Select(g => g.First()).Select(d =>
        {
            var m = new Movie(d);
            m.Progress = _positions.GetProgress(m.Key);
            return m;
        }).ToList();
        if (playingId is int id && _movies.FirstOrDefault(m => m.StreamId == id) is { } cur)
        {
            cur.IsPlaying = true;
            CurrentMovie = cur;
        }
        if (Mode == LibraryMode.Movies) { RebuildCategories(); ApplyFilter(); }
    }

    private void PopulateSeries(List<Category> cats, List<SeriesData> items)
    {
        var playingId = _playingSeries?.SeriesId;
        _rawSeries = (cats, items);
        (cats, items) = WithoutHidden(cats, items, i => i.CategoryId);
        _seriesCats = cats;
        _series = items.GroupBy(i => i.SeriesId).Select(g => g.First()).Select(d =>
        {
            var s = new Series(d);
            s.Progress = ToContinue(s) ? 0.5 : 0;
            return s;
        }).ToList();
        if (playingId is int id && _series.FirstOrDefault(s => s.SeriesId == id) is { } cur)
        {
            cur.IsPlaying = true;
            _playingSeries = cur;
        }
        if (Mode == LibraryMode.Series) { RebuildCategories(); ApplyFilter(); }
    }

    private void RefreshContinueCount()
    {
        var c = Categories.FirstOrDefault(x => x.IsContinue);
        var n = Mode switch
        {
            LibraryMode.Movies => _movies.Count(m => m.HasProgress),
            LibraryMode.Series => _series.Count(s => s.HasProgress),
            _ => 0,
        };
        if (c != null) c.Count = n;
        else if (n > 0 && Mode != LibraryMode.Live) RebuildCategories();
    }

    /// <summary>Toglie un film o una serie da "Continua a guardare" (tutte le versioni dello stesso titolo).</summary>
    public void RemoveFromContinue(ArtworkItem item)
    {
        var all = item.Variants.Count > 1 ? item.Variants : [item];
        foreach (var v in all)
        {
            switch (v)
            {
                // Su Jellyfin la serie non è più a metà quando non lo è il suo episodio.
                case Series { OnJellyfin: true } s:
                    if (_positions.GetLastEpisode(s.SeriesId) is { } last) _positions.ForgetPosition($"e:{last.EpisodeId}");
                    s.Progress = 0;
                    break;
                case Movie m:
                    _positions.ForgetPosition(m.Key);
                    if (m.Progress < 1) m.Progress = 0;
                    break;
                case Series s:
                    _positions.ForgetSeries(s.SeriesId);
                    s.Progress = 0;
                    break;
            }
        }
        if (item.Progress < 1) item.Progress = 0;
        _positions.Save(force: true);
        RefreshContinueCount();
        if (SelectedCategory?.IsContinue == true)
        {
            ApplyFilter();
            if (Categories.FirstOrDefault(c => c.IsContinue) is { Count: 0 }) RebuildCategories();
        }
        NotifyBrowse();
        ShowToast($"{item.ItemName} tolto da Continua a guardare");
    }

    // ---------- Continua a guardare: le serie ----------

    /// <summary>La serie ha un episodio da vedere; finito l'ultimo uscito, aspetta il prossimo fuori da "Continua a guardare".</summary>
    private bool ToContinue(Series s) => s.OnJellyfin
        // Un episodio ancora da iniziare è lì perché lo consiglia Jellyfin, e non si può togliere.
        ? _positions.GetLastEpisode(s.SeriesId) is { } ep && _positions.GetResumeMs($"e:{ep.EpisodeId}") > 0
        : _positions.GetLastEpisode(s.SeriesId) is { } last && !_positions.IsWatched($"e:{last.EpisodeId}");

    /// <summary>"Continua a guardare" segue la serie in riproduzione: l'episodio in corso o, quando è finito, il successivo.</summary>
    private void FollowSeries(bool over)
    {
        if (CurrentEpisode is not { } ep) return;
        // Tra i soli episodi scaricati il successivo può mancare: lo trova CheckNewEpisodesAsync.
        var next = over && _seriesInfo.ContainsKey(ep.SeriesId) ? EpisodeOffset(ep, +1) : null;
        var id = (next ?? ep).Id;
        if (_positions.GetLastEpisode(ep.SeriesId)?.EpisodeId != id)
        {
            // Si sta riguardando la serie: anche il successivo torna da vedere.
            if (next != null && _positions.IsWatched(next.Key))
            {
                _positions.Restart(next.Key, next.DurationSecs * 1000L);
                next.Progress = 0;
                next.IsWatched = false;
            }
            _positions.SetLastEpisode(ep.SeriesId, id);
        }
        if (_playingSeries is { } s) s.Progress = ToContinue(s) ? 0.5 : 0;
    }

    /// <summary>Quando cercare di nuovo l'episodio dopo questo (per id): tra un'ora, o tra 5 minuti se il provider non ha risposto.</summary>
    private readonly Dictionary<string, DateTimeOffset> _nextCheck = [];
    private bool _checkingEpisodes;

    /// <summary>Le posizioni degli altri dispositivi, col server di casa, e poi gli episodi nuovi.</summary>
    private Task SyncContinueAsync() => IsHomeServer ? PullServerAsync() : CheckNewEpisodesAsync();

    /// <summary>Le serie in attesa tornano in "Continua a guardare" quando esce l'episodio successivo.</summary>
    private async Task CheckNewEpisodesAsync()
    {
        if (_checkingEpisodes || _client is not { } client || VpnGate.Blocked) return;
        _checkingEpisodes = true;
        try
        {
            // Di un titolo in più versioni conta quella guardata per ultima.
            var waiting = _series.Select(s => (Series: s, At: _positions.GetLastEpisode(s.SeriesId)?.UpdatedAt)).Where(x => x.At != null)
                .OrderByDescending(x => x.At).DistinctBy(x => TextHelpers.VariantKey(x.Series.Name)).Select(x => x.Series).Where(s => !ToContinue(s)).ToList();
            var back = false;
            foreach (var s in waiting)
            {
                // La serie aperta o in riproduzione tiene il suo elenco di episodi: si guarda dopo.
                if (_positions.GetLastEpisode(s.SeriesId) is not { } last || _nextCheck.GetValueOrDefault(last.EpisodeId) > DateTimeOffset.Now
                    || CurrentEpisode?.SeriesId == s.SeriesId || OpenSeries?.SeriesId == s.SeriesId) continue;
                SeriesInfo? info = null;
                try { info = await client.GetSeriesInfoAsync(s.SeriesId, CancellationToken.None); }
                catch (Exception ex) { Log.Write($"Episodi nuovi della serie {s.SeriesId} non disponibili", ex); }
                if (client != _client) return;
                _nextCheck[last.EpisodeId] = DateTimeOffset.Now + (info != null ? TimeSpan.FromHours(1) : TimeSpan.FromMinutes(5));
                var next = info?.Episodes.SkipWhile(e => e.Id != last.EpisodeId).Skip(1).FirstOrDefault(e => !_positions.IsWatched(e.Key));
                // Nel frattempo la serie può essere andata avanti, qui o su un altro dispositivo.
                if (next == null || _positions.GetLastEpisode(s.SeriesId)?.EpisodeId != last.EpisodeId || ToContinue(s)) continue;
                var added = DateTimeOffset.FromUnixTimeSeconds(Math.Clamp(next.Added, 0, DateTimeOffset.Now.ToUnixTimeSeconds()));
                var at = added > last.UpdatedAt ? added : last.UpdatedAt;
                _positions.SetLastEpisode(s.SeriesId, next.Id, at);
                if (OpenSeries?.SeriesId != s.SeriesId && CurrentEpisode?.SeriesId != s.SeriesId) _seriesInfo.Remove(s.SeriesId);
                s.Progress = 0.5;
                back = true;
            }
            if (!back) return;
            _positions.Save(force: true);
            if (Mode == LibraryMode.Series) RefreshContinueCount();
            NotifyBrowse();
        }
        finally { _checkingEpisodes = false; }
    }

    // ---------- La mia lista ----------

    /// <summary>Le chiavi di tutte le versioni dello stesso titolo: in lista ne basta una. Un titolo di Jellyfin è solo se stesso.</summary>
    private List<string> MyListKeys(ArtworkItem item)
    {
        if (item.OnJellyfin) return [OwnKey(item)!];
        var name = TextHelpers.VariantKey(item.ItemName);
        IEnumerable<string> keys = item switch
        {
            Movie m => _movies.Where(x => TextHelpers.VariantKey(x.Name) == name).Select(x => x.Key).Append(m.Key),
            Series s => _series.Where(x => TextHelpers.VariantKey(x.Name) == name).Select(x => x.Key).Append(s.Key),
            _ => [],
        };
        return keys.Distinct().ToList();
    }

    private static string? OwnKey(object item) => item switch { Movie m => m.Key, Series s => s.Key, Channel c => ChannelKeys(c).First(), _ => null };

    public bool InMyList(ArtworkItem item) => MyListKeys(item).Any(_positions.InMyList);

    /// <summary>Aggiunge il film o la serie alla "Mia lista", o lo toglie (tutte le versioni).</summary>
    public void ToggleMyList(ArtworkItem item)
    {
        if (OwnKey(item) is not { } own) return;
        var on = !InMyList(item);
        if (on) _positions.SetMyList(own, true);
        else foreach (var k in MyListKeys(item)) _positions.SetMyList(k, false);
        _positions.Save(force: true);
        AfterMyListChanged();
        NotifyBrowse();
        if (OpenSeries != null) OnPropertyChanged(nameof(OpenSeriesInMyList));
        ShowToast(on ? $"{item.ItemName} aggiunto alla mia lista" : $"{item.ItemName} tolto dalla mia lista");
    }

    // ---------- Playlist: fatte dall'utente, a parte dalla "Mia lista" ----------

    /// <summary>Un canale si riconosce da una qualsiasi delle sue qualità.</summary>
    private static IEnumerable<string> ChannelKeys(Channel c) => c.Alternates.Prepend(c.StreamId).Select(id => PositionStore.ChannelPrefix + id);

    private List<string> PlaylistKeys(object item) => item is Channel c ? ChannelKeys(c).ToList() : MyListKeys((ArtworkItem)item);

    /// <summary>Si possono fare playlist? Un server di casa di prima non le conserverebbe: in quel caso lo dice.</summary>
    /// <param name="any">Con dentro anche canali o episodi, non solo film e serie.</param>
    public bool CanUsePlaylists(bool any = false)
    {
        if (_settings.HomeServer == null || (any ? _settings.HomePlaylistAny : _settings.HomePlaylists)) return true;
        ShowToast("Per le playlist serve la versione nuova del server di casa: si aggiorna da solo di notte.");
        _ = PullServerAsync();
        return false;
    }

    /// <summary>Id e nome delle playlist, nell'ordine in cui sono state fatte.</summary>
    public IReadOnlyList<(string Id, string Name)> Playlists => _positions.Playlists.Select(p => (p.Key, p.Value.Name)).ToList();

    /// <summary>Le playlist da proporre: per un canale quelle di canali, per un titolo le altre, quelle vuote per tutti e due.</summary>
    public IReadOnlyList<(string Id, string Name)> PlaylistsFor(object item) => _positions.Playlists
        .Where(p => p.Value.Items.Count == 0 ? item is not Channel || p.Key != PositionStore.AgainId : p.Value.Items.Keys.Any(k => k.StartsWith(PositionStore.ChannelPrefix) == item is Channel)).Select(p => (p.Key, p.Value.Name)).ToList();

    public bool InPlaylist(string id, object item) => _positions.GetPlaylist(id) is { } p && PlaylistKeys(item).Any(p.Items.ContainsKey);

    /// <summary>Mette il titolo o il canale nella playlist, o lo toglie (tutte le versioni).</summary>
    public void TogglePlaylist(string id, object item)
    {
        if (OwnKey(item) is not { } own) return;
        if (InPlaylist(id, item)) foreach (var k in PlaylistKeys(item)) _positions.SetPlaylistItem(id, k, false);
        else _positions.SetPlaylistItem(id, own, true);
        AfterPlaylistChanged();
    }

    private string? PlaylistNamed(string name) => Playlists.FirstOrDefault(p => p.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)).Id;

    /// <summary>Crea la playlist con dentro il titolo o il canale; se ce n'è già una con quel nome, va lì.</summary>
    public void AddToPlaylist(string rawName, object item)
    {
        var name = rawName.Trim();
        if (name.Length == 0) { ShowToast("Scrivi un nome"); return; }
        if (OwnKey(item) is not { } own) return;
        var id = PlaylistNamed(name);
        if (id == null) _positions.SetPlaylist(id = "p" + Guid.NewGuid().ToString("N")[..16], name);
        _positions.SetPlaylistItem(id, own, true);
        AfterPlaylistChanged();
    }

    /// <summary>Falso, e lo dice, se il nome manca o è già di un'altra.</summary>
    public bool RenamePlaylist(string id, string rawName)
    {
        var name = rawName.Trim();
        var taken = PlaylistNamed(name) is { } other && other != id;
        if (name.Length == 0 || taken) { ShowToast(taken ? "Hai già una playlist con questo nome" : "Scrivi un nome"); return false; }
        _positions.SetPlaylist(id, name);
        AfterPlaylistChanged();
        return true;
    }

    public void DeletePlaylist(string id) { _positions.DeletePlaylist(id); AfterPlaylistChanged(); }

    private void AfterPlaylistChanged()
    {
        _positions.Save(force: true);
        // Le playlist di canali sono anche loro categorie.
        if (Mode == LibraryMode.Live) { RebuildCategories(); ApplyFilter(); }
        NotifyBrowse();
    }

    // ---------- Segnati a mano: visto, da vedere, da rivedere ----------

    public enum Mark { None, Seen, ToSee, Again }

    private static bool IsOnJellyfin(ArtworkItem item) => item is Episode e ? Services.Jellyfin.Is(e.Key) : item.OnJellyfin;

    /// <summary>La serie di un episodio, o la serie stessa.</summary>
    private Series? SeriesOf(ArtworkItem item) => item is not Episode e ? item as Series
        : Services.Jellyfin.Is(e.Key) ? Jellyfin?.SeriesOf(e.SeriesId)
        : OpenSeries?.SeriesId == e.SeriesId ? OpenSeries : _series.FirstOrDefault(s => s.SeriesId == e.SeriesId);

    /// <summary>Le sue chiavi in "Da rivedere": un film o una serie in tutte le versioni.</summary>
    private List<string> AgainKeys(ArtworkItem item) => item is Episode e ? [e.Key] : MyListKeys(item);
    private List<Episode> EpisodesOf(ArtworkItem item) => item switch { Episode e => [e], Series s => InfoOf(s)?.Episodes ?? [], _ => [] };
    private bool InListOf(ArtworkItem item) => (SeriesOf(item) ?? item) is var i and not Episode && InMyList(i);

    private bool IsSeen(ArtworkItem item)
    {
        if (item is Movie) return MyListKeys(item).Any(_positions.IsWatched);
        var all = EpisodesOf(item);
        var regular = item is Episode ? all : all.Where(e => e.Season != 0).ToList();
        return all.Count > 0 && (regular.Count > 0 ? regular : all).All(e => _positions.IsWatched(e.Key));
    }

    public bool IsAgain(string key) => _positions.GetPlaylist(PositionStore.AgainId)?.Items.ContainsKey(key) == true;

    /// <param name="item">Un film, una serie o un episodio: questo è da vedere quando la sua serie è nella "Mia lista".</param>
    public Mark MarkOf(ArtworkItem item)
    {
        if (AgainKeys(item).Any(IsAgain)) return Mark.Again;
        var seen = IsSeen(item);
        // Un preferito di Jellyfin lo resta anche dopo averlo visto.
        if (seen && (item is Episode || IsOnJellyfin(item))) return Mark.Seen;
        return InListOf(item) ? Mark.ToSee : seen ? Mark.Seen : Mark.None;
    }

    private void SetAgain(ArtworkItem item, bool on)
    {
        if (!on) { foreach (var k in AgainKeys(item)) _positions.SetPlaylistItem(PositionStore.AgainId, k, false); return; }
        if (_positions.GetPlaylist(PositionStore.AgainId) == null) _positions.SetPlaylist(PositionStore.AgainId, "Da rivedere");
        _positions.SetPlaylistItem(PositionStore.AgainId, item is Episode e ? e.Key : OwnKey(item)!, true);
    }

    private void SetSeen(ArtworkItem item, bool on)
    {
        if (item is Series all) _positions.SetWatched(all.Key, EpisodesOf(all).Select(e => e.Key).ToList(), on);
        else foreach (var k in item is Episode e ? [e.Key] : MyListKeys(item)) if (!on) _positions.Unwatch(k); else if (!_positions.IsWatched(k)) _positions.MarkWatched(k);
        if (item is Movie) foreach (var v in item.Variants.Append(item)) v.Progress = on ? 1 : 0;
        foreach (var x in EpisodesOf(item)) (x.IsWatched, x.Progress) = (on, on ? 1 : 0);
        if (SeriesOf(item) is not { } s) return;
        // "Continua a guardare" va dietro: all'episodio successivo, fuori se non ce ne sono, e torna quando ne esce uno.
        var eps = InfoOf(s)?.Episodes ?? [];
        var last = _positions.GetLastEpisode(s.SeriesId);
        if (item is Series)
        {
            if (on) { if ((eps.FindLast(x => x.Season != 0) ?? eps.LastOrDefault()) is { } end) _positions.SetLastEpisode(s.SeriesId, end.Id); }
            else if (last != null) _positions.ForgetSeries(s.SeriesId);
        }
        else if (on && last?.EpisodeId == ((Episode)item).Id && eps.SkipWhile(x => x.Id != last.EpisodeId).Skip(1).FirstOrDefault(x => !_positions.IsWatched(x.Key)) is { } next)
            _positions.SetLastEpisode(s.SeriesId, next.Id, last.UpdatedAt);
        s.Progress = ToContinue(s) ? 0.5 : 0;
    }

    /// <summary>Segna il titolo o l'episodio, o toglie il segno se ce l'ha già. Un titolo iniziato e messo "Da vedere" tiene il punto.</summary>
    public void ToggleMark(ArtworkItem item, Mark to)
    {
        var was = MarkOf(item);
        var on = was != to;
        if (to == Mark.Seen && item is Series && EpisodesOf(item).Count == 0) { ShowToast(IsSeriesLoading ? "Carico gli episodi: riprova tra un attimo." : "Episodi non disponibili."); return; }
        if (to == Mark.Again && on && !CanUsePlaylists(any: true)) return;
        if (was == Mark.Again || to == Mark.Again) SetAgain(item, on && to == Mark.Again);
        if (to == Mark.Seen) SetSeen(item, on);
        else if (to == Mark.ToSee && on && (item is Episode || IsSeen(item))) SetSeen(item, false);
        // Finito o da rivedere esce dalla "Mia lista"; la serie di un episodio e un preferito di Jellyfin ci restano.
        var listed = InListOf(item);
        var stay = to == Mark.ToSee ? on : listed && (!on || item is Episode || IsOnJellyfin(item));
        if (stay != listed && (SeriesOf(item) ?? item) is var title and not Episode)
        {
            if (stay) _positions.SetMyList(OwnKey(title)!, true);
            else foreach (var k in MyListKeys(title)) _positions.SetMyList(k, false);
        }
        if (IsOnJellyfin(item)) Jellyfin?.Refresh(again: true);
        AfterMyListChanged();
        RefreshContinueCount();
        if (OpenSeries != null) OnPropertyChanged(nameof(OpenSeriesInMyList));
        AfterPlaylistChanged();
        // La scheda aperta si rifà: pulsante, episodi e da dove riprendere.
        if (Detail != null) OnPropertyChanged(nameof(DetailInfo));
    }

    /// <summary>La serie aperta nel dettaglio è nella "Mia lista".</summary>
    public bool OpenSeriesInMyList => OpenSeries != null && InMyList(OpenSeries);

    [RelayCommand]
    private void ToggleOpenSeriesMyList()
    {
        if (OpenSeries != null) ToggleMyList(OpenSeries);
    }

    private void AfterMyListChanged()
    {
        if (Mode == LibraryMode.Live) return;
        var keep = SelectedCategory?.Id;
        RebuildCategories();
        if (keep != null && SelectedCategory?.Id != keep && Categories.FirstOrDefault(c => c.Id == keep) is { } again) SelectedCategory = again;
        ApplyFilter();
    }

    /// <summary>Finito un film, o l'ultimo episodio di una serie, il titolo esce dalla "Mia lista" e da "Da rivedere".</summary>
    private void LeaveMyListIfFinished()
    {
        // Un preferito di Jellyfin lo resta.
        if (CurrentVodKey is not { } current || Services.Jellyfin.Is(current)) return;
        List<string> keys = [];
        if (CurrentMovie is { } m) keys = MyListKeys(m);
        else if (CurrentEpisode is { } ep && _seriesInfo.TryGetValue(ep.SeriesId, out var info)
                 && info.Episodes.MaxBy(e => (e.Season, e.Number))?.Id == ep.Id
                 && _series.FirstOrDefault(s => s.SeriesId == ep.SeriesId) is { } series)
            keys = MyListKeys(series);
        var changed = keys.Count(_positions.InMyList);
        foreach (var k in keys) _positions.SetMyList(k, false);
        foreach (var k in keys.Append(current)) _positions.SetPlaylistItem(PositionStore.AgainId, k, false);
        if (changed > 0) AfterMyListChanged();
    }

    // ---------- Dettaglio serie ----------

    [RelayCommand]
    public async Task OpenSeriesDetail(Series? s)
    {
        if (s == null || _client == null) return;
        _seriesCts?.Cancel();
        var cts = _seriesCts = new CancellationTokenSource();

        OpenSeries = s;
        OnPropertyChanged(nameof(OpenSeriesInMyList));
        OpenSeriesPlot = s.Data.Plot;
        OpenSeriesMeta = s.Meta;
        Seasons = [];
        VisibleEpisodes = [];
        SeriesError = null;
        // Le altre versioni della serie si leggono adesso, così l'episodio parte subito senza aspettarle.
        if (!s.OnJellyfin) foreach (var o in _series.Where(x => x != s && !_versionInfo.ContainsKey(x.SeriesId) && TextHelpers.VariantKey(x.Name) == TextHelpers.VariantKey(s.Name)).ToList())
            _ = PrefetchVersionAsync(o.SeriesId);

        var info = await GetSeriesInfoAsync(s, cts.Token);
        if (cts.IsCancellationRequested || OpenSeries != s) return;
        if (info == null) return;

        OpenSeriesPlot = info.Plot ?? s.Data.Plot;
        OpenSeriesMeta = TextHelpers.JoinMeta(info.Year ?? s.Data.Year, info.Genre ?? s.Data.Genre,
            info.Episodes.Count == 1 ? "1 episodio" : $"{info.Episodes.Count} episodi");
        Seasons = info.Episodes.GroupBy(e => e.Season).OrderBy(g => TextHelpers.SeasonOrder(g.Key))
            .Select(g => new SeasonItem(g.Key, TextHelpers.SeasonName(g.Key), g.Count())).ToList();
        if (info.Episodes.Count == 0) SeriesError = "Nessun episodio disponibile per questa serie.";

        // Si riapre sulla stagione dell'ultimo episodio visto.
        var lastId = _positions.GetLastEpisode(s.SeriesId)?.EpisodeId;
        var last = info.Episodes.FirstOrDefault(e => e.Id == lastId);
        SelectedSeason = Seasons.FirstOrDefault(x => x.Number == last?.Season) ?? Seasons.FirstOrDefault();
    }

    private async Task PrefetchVersionAsync(int seriesId)
    {
        try { if (_client is { } c) _versionInfo[seriesId] = await c.GetSeriesInfoAsync(seriesId, CancellationToken.None); }
        catch (Exception ex) { Log.Write($"Versione {seriesId} della serie non disponibile", ex); }
    }

    private async Task<SeriesInfo?> GetSeriesInfoAsync(Series s, CancellationToken ct)
    {
        // Da Jellyfin si rilegge ogni volta: con gli episodi arriva a che punto si è, anche sugli altri dispositivi.
        if (_seriesInfo.TryGetValue(s.SeriesId, out var cached) && !s.OnJellyfin) return cached;
        if (_client == null || s.OnJellyfin && Jellyfin == null) return null;
        IsSeriesLoading = true;
        try
        {
            var info = s.OnJellyfin ? await Jellyfin!.SeriesInfo(s) : await _client.GetSeriesInfoAsync(s.SeriesId, ct);
            foreach (var e in info.Episodes)
            {
                e.Progress = _positions.GetProgress(e.Key);
                e.IsWatched = _positions.IsWatched(e.Key);
                e.IsPlaying = CurrentEpisode?.Id == e.Id;
                if (e.IsPlaying) CurrentEpisode = e;
            }
            _seriesInfo[s.SeriesId] = info;
            return info;
        }
        catch (Exception ex) when (ex is XtreamException or JellyfinException)
        {
            SeriesError = ex.Message;
            return cached;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            IsSeriesLoading = false;
        }
    }

    partial void OnSelectedSeasonChanged(SeasonItem? value)
    {
        if (OpenSeries == null || value == null || !_seriesInfo.TryGetValue(OpenSeries.SeriesId, out var info))
        {
            VisibleEpisodes = [];
            return;
        }
        VisibleEpisodes = info.Episodes.Where(e => e.Season == value.Number).ToList();
    }

    [RelayCommand]
    private void CloseSeries()
    {
        OpenSeries = null;
    }

    /// <summary>La serie aperta viene dai consigli di "Cosa guardo?": chiudendola il dialogo riappare com'era.</summary>
    private bool _quizReturn;

    // ---------- Riproduzione on demand ----------

    [RelayCommand]
    public void PlayMovie(Movie? m) => PlayMovie(m, ask: true);

    /// <param name="ask">Chiede la qualità, se va chiesta.</param>
    /// <param name="before">Da fare solo se parte davvero: la scelta della qualità si può annullare.</param>
    private void PlayMovie(Movie? m, bool ask, Action? before = null)
    {
        // Scaricato: si guarda dal file, anche senza connessione.
        var url = m == null ? null : m.OnJellyfin ? "" : DownloadService.LocalFile(m.Key) ?? _client?.GetMovieUrl(m.StreamId, m.Extension);
        if (m == null || url == null) return;
        if (m == CurrentMovie && Player.IsActive)
        {
            MediaStarted?.Invoke(m);
            return;
        }
        // Le altre versioni dello stesso film: la posizione è la più avanti tra tutte.
        var local = DownloadService.LocalFile(m.Key) != null;
        var key = TextHelpers.VariantKey(m.Name);
        var versions = local || _client == null || m.OnJellyfin ? [m] : _movies.Where(v => v == m || TextHelpers.VariantKey(v.Name) == key).ToList();
        if (ask && AskQuality(TextHelpers.WithoutQuality(m.Name), versions.Select(v => TextHelpers.QualityRank(v.Name)).ToList(), () => PlayMovie(m, false, before))) return;
        before?.Invoke();
        EnterVod();
        CurrentMovie = m;
        m.IsPlaying = true;

        var resume = versions.Max(v => _positions.GetResumeMs(v.Key));
        if (m.OnJellyfin) PlayJellyfin(m.Key, resume, () => CurrentMovie == m);
        else PlayVersions(() => Task.FromResult(versions.Select(v => (v == m ? url : _client!.GetMovieUrl(v.StreamId, v.Extension), TextHelpers.QualityRank(v.Name))).ToList()),
            resume, () => CurrentMovie?.StreamId == m.StreamId);

        NowPlayingTitle = m.Name;
        NowPlayingSubtitle = null;
        NowPlayingMeta = m.Meta;
        NowPlayingPlot = null;
        NowPlayingArtwork = m;
        HasPreviousEpisode = HasNextEpisode = false;
        AfterVodStart(resume);
        MediaStarted?.Invoke(m);
        _ = LoadMovieInfoAsync(m);
    }

    private async Task LoadMovieInfoAsync(Movie m)
    {
        var info = await MovieInfoAsync(m);
        if (info == null || CurrentMovie != m) return;
        NowPlayingMeta = TextHelpers.JoinMeta(info.Year ?? m.Data.Year, info.Genre, info.Duration,
            m.Data.Rating > 0 ? $"★ {m.Data.Rating.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}" : null);
        NowPlayingPlot = info.Plot;
    }

    [RelayCommand]
    public void PlayEpisode(Episode? ep) => PlayEpisode(ep, ask: true);

    /// <inheritdoc cref="PlayMovie(Movie?, bool, Action?)"/>
    private async void PlayEpisode(Episode? ep, bool ask, Action? before = null)
    {
        var jellyfin = ep != null && Services.Jellyfin.Is(ep.Key);
        var url = ep == null ? null : jellyfin ? "" : DownloadService.LocalFile(ep.Key) ?? _client?.GetEpisodeUrl(ep.Id, ep.Extension);
        if (ep == null || url == null) return;
        if (ep == CurrentEpisode && Player.IsActive)
        {
            MediaStarted?.Invoke(ep);
            return;
        }
        var series = jellyfin ? Jellyfin?.SeriesOf(ep.SeriesId) : _series.FirstOrDefault(s => s.SeriesId == ep.SeriesId) ?? (OpenSeries?.SeriesId == ep.SeriesId ? OpenSeries : null);
        if (ask && !_settings.LiveSpeedTest && !jellyfin)
        {
            var at = (Detail, IsWatching);
            var ranks = (await EpisodeVersionsAsync(ep, url, series)).Select(v => v.Rank).ToList();
            // Intanto si è andati altrove.
            if (at != (Detail, IsWatching) || AskQuality($"{TextHelpers.WithoutQuality(series?.Name ?? "")} · {ep.Label}", ranks, () => PlayEpisode(ep, false, before))) return;
        }
        before?.Invoke();

        EnterVod();
        CurrentEpisode = ep;
        ep.IsPlaying = true;
        _playingSeries = series;
        if (series != null)
        {
            series.IsPlaying = true;
            series.Progress = 0.5;
        }

        var resume = _positions.GetResumeMs(ep.Key);
        if (jellyfin) PlayJellyfin(ep.Key, resume, () => CurrentEpisode == ep);
        else PlayVersions(() => EpisodeVersionsAsync(ep, url, series), resume, () => CurrentEpisode == ep);
        _positions.SetLastEpisode(ep.SeriesId, ep.Id);
        _positions.Save();

        var info = _seriesInfo.GetValueOrDefault(ep.SeriesId);
        NowPlayingTitle = series?.Name ?? DownloadedSeriesName(ep.SeriesId) ?? "Serie TV";
        NowPlayingSubtitle = string.IsNullOrWhiteSpace(ep.Title) ? ep.Label : $"{ep.Label} · {ep.Title}";
        NowPlayingMeta = TextHelpers.JoinMeta(info?.Year ?? series?.Data.Year, info?.Genre ?? series?.Data.Genre, ep.DurationText);
        NowPlayingPlot = ep.Plot ?? info?.Plot ?? series?.Data.Plot;
        NowPlayingArtwork = (ArtworkItem?)series ?? ep;
        HasPreviousEpisode = EpisodeOffset(ep, -1) != null;
        HasNextEpisode = EpisodeOffset(ep, +1) != null;
        // Il dettaglio aperto segue l'episodio anche quando si passa alla stagione successiva.
        if (OpenSeries?.SeriesId == ep.SeriesId && SelectedSeason?.Number != ep.Season)
            SelectedSeason = Seasons.FirstOrDefault(x => x.Number == ep.Season) ?? SelectedSeason;
        AfterVodStart(resume);
        MediaStarted?.Invoke(ep);
        if (Mode == LibraryMode.Series) RefreshContinueCount();
    }

    /// <summary>Lo stesso episodio (stagione e numero) in ogni versione della serie, prima questa; le altre se si trovano in fretta.</summary>
    private async Task<List<(string Url, int Rank)>> EpisodeVersionsAsync(Episode ep, string url, Series? series)
    {
        var others = series == null || _client == null || DownloadService.LocalFile(ep.Key) != null ? []
            : _series.Where(s => s != series && TextHelpers.VariantKey(s.Name) == TextHelpers.VariantKey(series.Name)).ToList();
        var more = await Task.WhenAll(others.Select(async o =>
        {
            var info = _versionInfo.GetValueOrDefault(o.SeriesId);
            if (info == null)
            {
                using var cts = new CancellationTokenSource(1500);
                try { _versionInfo[o.SeriesId] = info = await _client!.GetSeriesInfoAsync(o.SeriesId, cts.Token); }
                catch (Exception ex) { Log.Write($"Versione {o.SeriesId} della serie non disponibile", ex); }
            }
            var same = info?.Episodes.FirstOrDefault(e => e.Season == ep.Season && e.Number == ep.Number);
            return same == null ? ((string, int)?)null : (_client!.GetEpisodeUrl(same.Id, same.Extension), TextHelpers.QualityRank(o.Name));
        }));
        return [(url, TextHelpers.QualityRank(series?.Name ?? "")), .. more.OfType<(string, int)>()];
    }

    /// <summary>Info delle altre versioni di una serie, per trovarci lo stesso episodio.</summary>
    private readonly Dictionary<int, SeriesInfo> _versionInfo = [];

    /// <summary>
    /// Film o episodio in più versioni (FHD, 4K…): parte dalla qualità che la connessione regge o da quella scelta,
    /// altrimenti dalla migliore; le altre restano di riserva e il player ci passa da solo se il flusso si blocca.
    /// </summary>
    private async void PlayVersions(Func<Task<List<(string Url, int Rank)>>> versions, long resume, Func<bool> still)
    {
        var run = ++_speedRun;
        // Durante l'attesa non suona il contenuto di prima (la sua posizione finirebbe su questo).
        Player.Stop();
        var list = (await versions()).OrderByDescending(v => v.Rank).ToList();
        if (run != _speedRun || !still()) return;
        if (await FirstVersionAsync(list.Select(v => v.Rank).ToList(), () => run == _speedRun && still()) is not { } i) return;
        Player.Play(list[i].Url, live: false, startMs: resume, alternates: list.Where((_, j) => j != i).Select(v => v.Url).ToList());
    }

    private void EnterVod()
    {
        LeaveVod();
        if (CurrentChannel != null) CurrentChannel.IsPlaying = false;
        IsVod = true;
        PositionMs = DurationMs = 0;
        PositionText = DurationText = "0:00";
        _positionTicks = 0;
    }

    private void AfterVodStart(long resumeMs)
    {
        UpdatePlayGlyph();
        if (resumeMs > 0) ShowToast($"Riprendo da {TextHelpers.FormatTime(resumeMs)} · Home per ricominciare");
    }

    /// <summary>Salva la posizione ed esce dalla modalità film/episodio (passando alla TV o a un altro contenuto).</summary>
    private void LeaveVod()
    {
        if (!IsVod) return;
        SaveCurrentPosition();
        Jellyfin?.Stopped();
        _positions.Save(force: true);
        CancelNextEpisode();
        if (CurrentMovie != null) CurrentMovie.IsPlaying = false;
        if (CurrentEpisode != null) CurrentEpisode.IsPlaying = false;
        if (_playingSeries != null) _playingSeries.IsPlaying = false;
        CurrentMovie = null;
        CurrentEpisode = null;
        _playingSeries = null;
        NowPlayingArtwork = null;
        NowPlayingMeta = NowPlayingPlot = null;
        IsVod = false;
    }

    private string? CurrentVodKey => CurrentMovie?.Key ?? CurrentEpisode?.Key;

    private void SaveCurrentPosition()
    {
        if (!IsVod || CurrentVodKey is not { } key) return;
        var pos = Player.IsActive ? Player.Time : PositionMs;
        var len = Player.IsActive ? Player.Length : DurationMs;
        if (pos <= 0 || len <= 0) return;
        var over = _positions.Update(key, pos, len);
        if (Services.Jellyfin.Is(key)) Jellyfin?.Progressed(key, pos, len, Player.State == PlaybackState.Paused);
        if (over) LeaveMyListIfFinished();
        FollowSeries(over);
        var progress = _positions.GetProgress(key);
        if (CurrentMovie != null) CurrentMovie.Progress = progress;
        if (CurrentEpisode != null)
        {
            CurrentEpisode.Progress = progress;
            CurrentEpisode.IsWatched = _positions.IsWatched(key);
        }
    }

    private void TrackPosition()
    {
        if (!IsVod || !Player.IsActive) return;
        if (Player.State is not (PlaybackState.Playing or PlaybackState.Paused or PlaybackState.Buffering)) return;
        var len = Player.Length;
        var pos = Player.Time;
        if (len > 0 && len != DurationMs)
        {
            DurationMs = len;
            DurationText = TextHelpers.FormatTime(len);
        }
        if (!IsSeeking && pos > 0)
        {
            PositionMs = pos;
            PositionText = TextHelpers.FormatTime(pos);
        }
        var left = len - pos;
        EndsAtText = len > 0 && pos > 0 ? $"Finisce alle {DateTime.Now.AddMilliseconds(Math.Max(0, left)):HH:mm}" : null;
        ShowNextEpisodeButton = CurrentEpisode != null && HasNextEpisode && NextEpisodeOffer == null && len > 0 && pos > 0 && left <= TextHelpers.CreditsMs(len);
        if (++_positionTicks % 20 == 0) // ogni 10 s
        {
            var hadProgress = CurrentMovie?.HasProgress ?? true;
            SaveCurrentPosition();
            _positions.Save();
            if (CurrentMovie != null && hadProgress != CurrentMovie.HasProgress && Mode == LibraryMode.Movies) RefreshContinueCount();
        }
    }

    /// <summary>La vista lo imposta mentre si trascina la barra di avanzamento.</summary>
    public bool IsSeeking { get; set; }

    public void PreviewSeek(long ms) => PositionText = TextHelpers.FormatTime(ms);

    public void SeekTo(long ms)
    {
        if (!IsVod) return;
        Player.Seek(ms);
        PositionMs = ms;
        PositionText = TextHelpers.FormatTime(ms);
    }

    public void SeekBy(long deltaMs)
    {
        if (!IsVod || !Player.IsActive) return;
        var target = Math.Max(0, Player.Time + deltaMs);
        SeekTo(target);
    }

    [RelayCommand]
    private void SkipBack() => SeekBy(-10_000);

    [RelayCommand]
    private void SkipForward() => SeekBy(10_000);

    /// <summary>Ferma il film o l'episodio: la posizione resta salvata per riprendere da lì.</summary>
    [RelayCommand]
    private void StopVod()
    {
        if (!IsVod) return;
        var mode = Mode;
        LeaveVod();
        Player.Stop();
        NowPlayingTitle = NowPlayingSubtitle = null;
        if (mode != LibraryMode.Live) RefreshContinueCount();
        ShowToast("Riproduzione interrotta");
        IsWatching = false;
        NotifyBrowse();
    }

    [RelayCommand]
    private void Restart()
    {
        if (IsVod && Player.IsActive) SeekTo(0);
    }

    private void ReplayCurrentVod()
    {
        var movie = CurrentMovie;
        var ep = CurrentEpisode;
        if (movie != null) { CurrentMovie = null; PlayMovie(movie, ask: false); }
        else if (ep != null) { CurrentEpisode = null; PlayEpisode(ep, ask: false); }
    }

    // ---------- Episodi successivi ----------

    private Episode? EpisodeOffset(Episode ep, int offset)
    {
        // Senza i dati della serie (per esempio offline) valgono gli episodi scaricati.
        var list = _seriesInfo.TryGetValue(ep.SeriesId, out var info) ? info.Episodes : DownloadedEpisodes(ep.SeriesId);
        var i = list.IndexOf(ep);
        if (i < 0) i = list.FindIndex(e => e.Id == ep.Id);
        var j = i + offset;
        // Finita la serie non partono gli speciali.
        return i >= 0 && j >= 0 && j < list.Count && !(offset > 0 && list[j].Season == 0 && ep.Season != 0) ? list[j] : null;
    }

    [RelayCommand]
    private void NextEpisode()
    {
        if (CurrentEpisode is not { } ep || EpisodeOffset(ep, +1) is not { } next) return;
        var finished = ShowNextEpisodeButton;
        PlayEpisode(next, ask: false);
        // Chi salta i titoli di coda ha visto l'episodio; dopo PlayEpisode, che ne salva la posizione.
        if (!finished || CurrentEpisode != next) return;
        _positions.MarkWatched(ep.Key);
        SetAgain(ep, false);
        ep.Progress = 1;
        ep.IsWatched = true;
    }

    [RelayCommand]
    private void PreviousEpisode()
    {
        if (CurrentEpisode is { } ep && EpisodeOffset(ep, -1) is { } prev) PlayEpisode(prev, ask: false);
    }

    private void OnPlayerEnded()
    {
        if (!IsVod || CurrentVodKey is not { } key) return;
        _positions.MarkWatched(key);
        LeaveMyListIfFinished();
        FollowSeries(over: true);
        _positions.Save(force: true);
        if (CurrentMovie != null)
        {
            CurrentMovie.Progress = 1;
            ShowToast("Film terminato");
            if (Mode == LibraryMode.Movies) RefreshContinueCount();
            StopWatching();
        }
        if (CurrentEpisode is { } ep)
        {
            ep.Progress = 1;
            ep.IsWatched = true;
            if (EpisodeOffset(ep, +1) is { } next)
            {
                NextEpisodeOffer = next;
                NextEpisodeCountdown = 10;
                _nextTimer.Start();
            }
            else
            {
                ShowToast("Hai finito la serie");
                StopWatching();
            }
        }
        UpdatePlayGlyph();
    }

    [RelayCommand]
    private void PlayNextEpisodeNow()
    {
        var next = NextEpisodeOffer;
        CancelNextEpisode();
        if (next != null) PlayEpisode(next, ask: false);
    }

    [RelayCommand]
    private void CancelNextEpisode()
    {
        _nextTimer.Stop();
        NextEpisodeOffer = null;
    }
}
