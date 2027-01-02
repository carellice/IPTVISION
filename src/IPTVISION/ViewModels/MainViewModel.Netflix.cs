using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPTVISION.Models;
using IPTVISION.Services;

namespace IPTVISION.ViewModels;

public enum Section { Home, Series, Movies, Live, Categories, New, Jellyfin, Seen, MyList, Search, Settings, Downloads }

/// <summary>
/// Le pagine in stile Netflix (stesse della PWA): sezione aperta, righe di titoli, scheda sopra la pagina e
/// passaggio tra pagine e video. La vista è in Netflix/.
/// </summary>
public sealed partial class MainViewModel
{
    [ObservableProperty] private Section _section;
    /// <summary>Si sta guardando: il video copre le pagine.</summary>
    [ObservableProperty] private bool _isWatching;
    /// <summary>La scheda aperta sopra la pagina: film, serie o canale.</summary>
    [ObservableProperty] private object? _detail;
    /// <summary>I dettagli del film nella scheda, quando arrivano dal server.</summary>
    [ObservableProperty] private VodInfo? _detailInfo;

    private Section _backTo;
    /// <summary>Pagina "Categorie": cosa si sfoglia, film, serie o canali.</summary>
    public LibraryMode CategoryKind { get; set; } = LibraryMode.Movies;
    /// <summary>La categoria aperta viene dalla pagina "Categorie": Indietro torna lì.</summary>
    private bool _fromCategories;
    public bool IsFromCategories => _fromCategories;

    /// <summary>Catalogo, classifiche, posizioni o preferiti cambiati: la pagina aperta si rifà allo stesso punto.</summary>
    public event Action? BrowseChanged;

    private bool _notifying;
    /// <summary>Più cambiamenti di fila danno un solo avviso.</summary>
    private void NotifyBrowse()
    {
        if (_notifying) return;
        _notifying = true;
        App.Current.Dispatcher.BeginInvoke(() => { _notifying = false; BrowseChanged?.Invoke(); }, System.Windows.Threading.DispatcherPriority.Background);
    }

    public bool ShowBrowse => !ShowVideo && !ShowTvLayer;
    public bool IsSettingsOpen => Section == Section.Settings;
    public bool IsDownloadsOpen => Section == Section.Downloads;
    public bool IsSearchOpen => Section == Section.Search;

    partial void OnIsWatchingChanged(bool value) => NotifyLayers();

    private void NotifyLayers()
    {
        OnPropertyChanged(nameof(ShowTvLayer));
        OnPropertyChanged(nameof(ShowVideo));
        OnPropertyChanged(nameof(ShowBrowse));
        OnPropertyChanged(nameof(ShowServerDown));
        OnPropertyChanged(nameof(ShowVpnBlock));
    }

    partial void OnSectionChanged(Section oldValue, Section newValue)
    {
        if (oldValue is not (Section.Search or Section.Settings or Section.Downloads)) _backTo = oldValue;
        OnPropertyChanged(nameof(IsSettingsOpen));
        OnPropertyChanged(nameof(IsDownloadsOpen));
        OnPropertyChanged(nameof(IsSearchOpen));
        OnPropertyChanged(nameof(ShowServerDown));
        OnPropertyChanged(nameof(ShowVpnBlock));
        if (newValue == Section.Settings) RefreshSavedLists();
        if (newValue == Section.Downloads) OnPropertyChanged(nameof(DownloadsSummary));
    }

    /// <summary>Apre una sezione; quella già aperta esce dalla categoria aperta in essa.</summary>
    public void Go(Section s) => Go(s, false);

    /// <param name="back">Si torna in Categorie da una sua categoria: la pagina ritrova il punto.</param>
    private void Go(Section s, bool back)
    {
        CloseDetail();
        IsQuizOpen = false;
        _fromCategories = back;
        if (s == Section && s is Section.Movies or Section.Series or Section.Live) CloseCategory();
        if (s == Section && JellyfinShelf != null) OpenJellyfinShelf(null);
        if (SagaOpen != null) OpenSaga(null);
        LibraryMode? mode = s switch { Section.Live => LibraryMode.Live, Section.Movies => LibraryMode.Movies, Section.Series => LibraryMode.Series, _ => null };
        if (mode is { } m && Mode != m) Mode = m;
        Section = s;
        EnsureCatalog();
        if (s == Section.Jellyfin) { Jellyfin?.Refresh(); _ = FindJellyfinSagas(); }
        if (s != Section.Live) _ = RefreshContinueAsync();
    }

    /// <summary>Indietro dalla ricerca, dalle impostazioni e dai download: la sezione di prima.</summary>
    public void GoBack() => Go(_backTo);

    [RelayCommand] private void ToggleSettings() { if (IsSettingsOpen) GoBack(); else Go(Section.Settings); }
    [RelayCommand] private void ToggleDownloads() { if (IsDownloadsOpen) GoBack(); else Go(Section.Downloads); }

    /// <summary>Film, serie e classifiche: partono alla prima pagina che li mostra.</summary>
    private void EnsureCatalog()
    {
        if (_client == null) return;
        _ = EnsureMoviesAsync();
        _ = EnsureSeriesAsync();
        if (Charts == null && _tmdbRows == null) _ = LoadChartsAsync();
    }

    public bool HasMovies => _movies.Count > 0;
    public bool HasSeries => _series.Count > 0;
    public bool HasChannels => _all.Count > 0;
    public bool MoviesLoading => _moviesTask is not { IsCompleted: true };
    public bool SeriesLoading => _seriesTask is not { IsCompleted: true };

    // ---------- Titoli delle righe ----------

    private readonly Dictionary<string, IReadOnlyList<Title>> _titlesOf = [];

    /// <summary>Cambia a ogni catalogo nuovo: le righe già pronte si riusano finché resta uguale.</summary>
    public int CatalogVersion { get; private set; }

    private void CatalogChanged()
    {
        CatalogVersion++;
        _titlesOf.Clear();
        NotifyBrowse();
        _ = LoadChartsAsync();
    }

    private Title TitleOf(ArtworkItem i) { var t = new Title(i); return _known.TryGetValue(t.Key, out var c) ? t with { Card = c } : t; }

    public IReadOnlyList<Title> Titles(IEnumerable<ArtworkItem> items) => items.Select(TitleOf).ToList();

    /// <summary>I titoli di una categoria nell'ordine del provider, ogni titolo una volta sola.</summary>
    public IReadOnlyList<Title> TitlesOf(bool series, string? category)
    {
        var key = (series ? "s" : "m") + category;
        if (!_titlesOf.TryGetValue(key, out var list))
        {
            var all = category is null or CategoryItem.AllId;
            list = _titlesOf[key] = series
                ? GroupVariants(_series.Where(s => all || s.CategoryId == category)).Select(s => new Title(s)).ToList()
                : GroupVariants(_movies.Where(m => all || m.CategoryId == category)).Select(m => new Title(m)).ToList();
        }
        return list.Select(t => TitleOf(t.Item)).ToList();
    }

    public IReadOnlyList<Title> RecentMovies(int n) =>
        GroupVariants(_movies.OrderByDescending(m => m.Data.Added).Take(n * 3)).Take(n).Select(m => TitleOf(m)).ToList();

    public static bool IsRecent(Title t) => t.Item is Movie m && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - m.Data.Added < 14 * 86400;

    /// <summary>Continua a guardare: dal più recente, film e serie insieme.</summary>
    public IReadOnlyList<Title> ContinueTitles() =>
        _movies.Where(m => _positions.GetResumeMs(m.Key) > 0).Select(m => (Item: (ArtworkItem)m, U: _positions.GetUpdatedAt(m.Key)))
            .Concat(_series.Select(s => (Item: (ArtworkItem)s, U: _positions.GetLastEpisode(s.SeriesId)?.UpdatedAt)).Where(x => x.U != null))
            .OrderByDescending(x => x.U)
            .DistinctBy(x => TextHelpers.VariantKey(x.Item.ItemName) + (x.Item is Series ? "|s" : "|m"))
            .Where(x => x.Item is not Series s || ToContinue(s))
            .Select(x => TitleOf(x.Item)).ToList();

    /// <summary>"Visti": i film visti e le serie finite, in una qualsiasi versione. Quelli di Jellyfin stanno nella sua pagina.</summary>
    public IReadOnlyList<Seen> SeenTitles() =>
        _movies.Where(m => _positions.IsWatched(m.Key)).GroupBy(m => TextHelpers.VariantKey(m.Name)).Select(g => new Seen(TitleOf(g.First()), g.Max(m => _positions.GetWatchedAt(m.Key))))
            // Di una serie decide la versione guardata per ultima.
            .Concat(_series.Select(s => (Item: s, U: _positions.GetLastEpisode(s.SeriesId)?.UpdatedAt)).Where(x => x.U != null)
                .OrderByDescending(x => x.U).DistinctBy(x => TextHelpers.VariantKey(x.Item.Name)).Where(x => !ToContinue(x.Item)).Select(x => new Seen(TitleOf(x.Item), x.U)))
            .ToList();

    public IReadOnlyList<Title> MyListTitles() =>
        _movies.Cast<ArtworkItem>().Concat(_series).Where(i => _positions.InMyList(OwnKey(i)!))
            .OrderByDescending(i => _positions.MyListAddedAt(OwnKey(i)!)).Select(TitleOf).ToList();

    /// <summary>I titoli di una playlist, dall'ultimo aggiunto: una volta sola anche se ci sono più versioni.</summary>
    public IReadOnlyList<Title> PlaylistTitles(string id) => _positions.GetPlaylist(id)?.Items is not { Count: > 0 } items ? [] :
        GroupVariants(_movies.Where(m => items.ContainsKey(m.Key))).Cast<ArtworkItem>().Concat(GroupVariants(_series.Where(s => items.ContainsKey(s.Key))))
            .OrderByDescending(i => items[OwnKey(i)!]).Select(TitleOf).ToList();

    /// <summary>I titoli della "Mia lista" che non stanno in nessuna playlist, qualunque versione ci sia finita.</summary>
    public IReadOnlyList<Title> UnlistedTitles()
    {
        static (bool, string) Key(Title t) => (t.IsSeries, TextHelpers.VariantKey(t.Name));
        var taken = Playlists.SelectMany(p => PlaylistTitles(p.Id)).Select(Key).ToHashSet();
        return MyListTitles().Where(t => !taken.Contains(Key(t))).ToList();
    }

    /// <summary>I canali di una playlist, nell'ordine in cui sono stati aggiunti.</summary>
    public IReadOnlyList<Channel> PlaylistChannels(string id) => _positions.GetPlaylist(id)?.Items is not { Count: > 0 } items ? [] :
        _all.Select(c => (Channel: c, At: ChannelKeys(c).Where(items.ContainsKey).Select(k => (DateTimeOffset?)items[k]).Min())).Where(x => x.At != null).OrderBy(x => x.At).Select(x => x.Channel).ToList();

    /// <summary>Le playlist con almeno un canale, come categorie dei canali.</summary>
    private IEnumerable<Category> ChannelPlaylists() => Playlists.Where(p => PlaylistChannels(p.Id).Count > 0).Select(p => new Category(CategoryItem.PlaylistPrefix + p.Id, p.Name));

    /// <summary>Le categorie con almeno un titolo o canale; per i canali prima le playlist.</summary>
    public IReadOnlyList<Category> CategoriesOf(LibraryMode mode)
    {
        var (cats, ids) = mode switch
        {
            LibraryMode.Movies => (_vodCats, _movies.Select(m => m.CategoryId)),
            LibraryMode.Series => (_seriesCats, _series.Select(s => s.CategoryId)),
            _ => (_liveCats, _all.SelectMany(c => c.Categories)),
        };
        var used = ids.ToHashSet();
        var own = cats.Where(c => used.Contains(c.Id));
        return (mode == LibraryMode.Live ? ChannelPlaylists().Concat(own) : own).ToList();
    }

    /// <summary>La categoria aperta come titoli, con l'ordinamento scelto.</summary>
    public IReadOnlyList<Title> OpenCategoryTitles() =>
        (Mode == LibraryMode.Series ? VisibleSeries.Cast<ArtworkItem>() : VisibleMovies).Select(TitleOf).ToList();

    public void OpenCategoryPage(LibraryMode mode, string id)
    {
        var to = mode switch { LibraryMode.Movies => Section.Movies, LibraryMode.Series => Section.Series, _ => Section.Live };
        // Da una categoria all'altra col menu si resta "dentro" Categorie.
        _fromCategories = Section == Section.Categories || _fromCategories && Section == to;
        _modeCategory[mode] = id;
        if (Mode != mode) Mode = mode;
        else SelectedCategory = Categories.FirstOrDefault(c => c.Id == id);
        SagaOpen = null;
        CloseDetail();
        Section = to;
    }

    // ---------- Canali ----------

    public IReadOnlyList<Channel> FavoriteChannels() => _all.Where(c => c.IsFavorite).ToList();
    public IReadOnlyList<Channel> ChannelsOf(string? category) => category is null or CategoryItem.AllId ? _all
        : category.StartsWith(CategoryItem.PlaylistPrefix) ? PlaylistChannels(category[CategoryItem.PlaylistPrefix.Length..]) : _all.Where(c => c.Categories.Contains(category)).ToList();
    public bool IsLast(Channel c) => _settings.LastStreamId == c.StreamId;

    /// <summary>In cima ai canali: l'ultimo visto, poi un preferito, poi il primo con un programma in onda.</summary>
    public Channel? TopChannel() => (_settings.LastStreamId is int id ? _byId.GetValueOrDefault(id) : null)
        ?? _all.FirstOrDefault(c => c.IsFavorite) ?? _all.FirstOrDefault(c => c.NowTitle != null) ?? _all.FirstOrDefault();

    public (Programme? Now, Programme? Next) GuideOf(Channel c) => _epg.GetNowNext(c, DateTimeOffset.Now);
    public IReadOnlyList<Programme> GuideList(Channel c, int n = 12) => _epg.Upcoming(c, DateTimeOffset.Now).Take(n).ToList();

    /// <summary>La guida breve del canale, se quella completa non lo copre; true se è arrivato qualcosa.</summary>
    public async Task<bool> EnsureGuideAsync(Channel c)
    {
        if (_client == null || !await _epg.EnsureShortAsync(_client, c, CancellationToken.None)) return false;
        UpdateChannelEpg(c, DateTimeOffset.Now);
        return true;
    }

    /// <summary>I canali tra cui passa "canale successivo": la riga da cui si è partiti.</summary>
    public IReadOnlyList<Channel>? Playlist { get; private set; }

    public void PlayChannel(Channel ch, IReadOnlyList<Channel> playlist) => PlayChannel(ch, playlist, ask: true);

    // ---------- Scheda del titolo ----------

    public void ShowDetail(object item)
    {
        if (item is ArtworkItem { HasVariants: true } a) item = Best(a);
        DetailInfo = null;
        Detail = item;
        if (item is Series s) _ = OpenSeriesDetail(s);
        else OpenSeries = null;
        if (item is Movie m) _ = LoadDetailInfoAsync(m);
    }

    public static ArtworkItem Best(ArtworkItem i) => i.Variants.MaxBy(v => TextHelpers.QualityRank(v.ItemName)) ?? i;

    private async Task LoadDetailInfoAsync(Movie m)
    {
        var info = await MovieInfoAsync(m);
        if (Detail == m) DetailInfo = info;
    }

    public async Task<VodInfo?> MovieInfoAsync(Movie m)
    {
        if (_client == null || m.OnJellyfin && Jellyfin == null) return null;
        try { return m.OnJellyfin ? await Jellyfin!.MovieInfo(m) : await _client.GetVodInfoAsync(m.StreamId, CancellationToken.None); }
        catch (Exception ex) when (ex is XtreamException or JellyfinException) { Log.Write("Info film non disponibili", ex); return null; }
    }

    public Task SeriesInfoAsync(Series s) => GetSeriesInfoAsync(s, CancellationToken.None);

    public void CloseDetail()
    {
        if (Detail == null) return;
        var quiz = _quizReturn;
        Detail = null;
        OpenSeries = null;
        _quizReturn = false;
        if (quiz) IsQuizOpen = true;
    }

    public SeriesInfo? InfoOf(Series s) => _seriesInfo.GetValueOrDefault(s.SeriesId);

    /// <summary>
    /// L'episodio da cui riprendere: l'ultimo aperto se non finito, altrimenti il primo da vedere dopo, o il successivo.
    /// Se non se n'è aperto nessuno, il primo da vedere: qualcuno può essere segnato come visto a mano.
    /// </summary>
    public Episode? ResumeEpisode(Series s)
    {
        if (InfoOf(s)?.Episodes is not { Count: > 0 } eps) return null;
        var i = _positions.GetLastEpisode(s.SeriesId) is { } last ? eps.FindIndex(e => e.Id == last.EpisodeId) : -1;
        if (i >= 0 && !_positions.IsWatched(eps[i].Key)) return eps[i];
        // Finita la serie non partono gli speciali.
        var rest = eps.Skip(i + 1).Where(e => i < 0 || e.Season != 0 || eps[i].Season == 0).ToList();
        return rest.Find(e => !_positions.IsWatched(e.Key)) ?? rest.FirstOrDefault() ?? eps[i];
    }

    public long ResumeMs(string key) => _positions.GetResumeMs(key);
    public double ProgressOf(string key) => _positions.GetProgress(key);

    /// <summary>A che punto è il titolo, da 0 a 1: per una serie, il suo ultimo episodio. 0 = non c'è nulla da riprendere.</summary>
    public double StartedAt(Title t)
    {
        var key = t.Item is Movie m ? m.Key : _positions.GetLastEpisode(((Series)t.Item).SeriesId) is { } e ? $"e:{e.EpisodeId}" : null;
        return key != null && ResumeMs(key) > 0 ? ProgressOf(key) : 0;
    }

    /// <summary>In "Continua a guardare", da dove si può togliere.</summary>
    public bool InContinue(ArtworkItem i) => i is Movie m ? ResumeMs(m.Key) > 0 : i.OnJellyfin ? Jellyfin?.Resume.Any(t => t.Key == ((Series)i).Key) == true : ToContinue((Series)i);

    /// <summary>"12:30 di 1:45:00", o null se il film non è iniziato.</summary>
    public string? LeftText(string key) =>
        _positions.GetResumeMs(key) is > 0 and var ms && _positions.GetProgress(key) is > 0 and var p
            ? $"{TextHelpers.FormatTime(ms)} di {TextHelpers.FormatTime((long)(ms / p))}" : null;

    public IReadOnlyList<Title> Similar(ArtworkItem item)
    {
        if (item.OnJellyfin) return Jellyfin?.SimilarTo(OwnKey(item)!) ?? [];
        var own = TextHelpers.VariantKey(item.ItemName);
        return TitlesOf(item is Series, item is Movie m ? m.CategoryId : ((Series)item).CategoryId)
            .Where(t => TextHelpers.VariantKey(t.Name) != own).Take(45).ToList();
    }

    // ---------- Riproduzione ----------

    /// <summary>Parte subito, da dove si era rimasti.</summary>
    public async void PlayTitle(Title t)
    {
        if (Best(t.Item) is Movie m) { PlayMovie(m); return; }
        var s = (Series)Best(t.Item);
        await GetSeriesInfoAsync(s, CancellationToken.None);
        if (ResumeEpisode(s) is { } ep) PlayEpisode(ep);
        else ShowToast("Nessun episodio.");
    }

    public void PlayFromStart(Movie m) => PlayMovie(m, ask: true, before: () =>
    {
        // Su Jellyfin il punto cambia guardando: toglierlo farebbe sparire il film da "Continua a guardare".
        if (m.OnJellyfin) { _positions.Restart(m.Key, 0); return; }
        // Tutte le versioni: si riprende dalla più avanti.
        var name = TextHelpers.VariantKey(m.Name);
        foreach (var v in _movies.Where(v => TextHelpers.VariantKey(v.Name) == name)) _positions.ForgetPosition(v.Key);
    });

    public void PlayFromStart(Episode e) => PlayEpisode(e, ask: true, before: () =>
    {
        if (Services.Jellyfin.Is(e.Key)) _positions.Restart(e.Key, 0); else _positions.ForgetPosition(e.Key);
    });

    /// <summary>Indietro dal video: si ferma tutto (la posizione resta salvata) e torna la pagina di prima.</summary>
    public void StopWatching()
    {
        LeaveVod();
        ++_speedRun;
        Player.Stop();
        PlaybackError = null;
        if (CurrentChannel != null) CurrentChannel.IsPlaying = false;
        NowPlayingTitle = NowPlayingSubtitle = null;
        IsWatching = false;
        NotifyBrowse();
    }

    /// <summary>Episodi della serie in riproduzione, per il pannello del player.</summary>
    public IReadOnlyList<Episode> PlayingEpisodes =>
        CurrentEpisode is { } e ? _seriesInfo.TryGetValue(e.SeriesId, out var i) ? i.Episodes : DownloadedEpisodes(e.SeriesId) : [];
    public Episode? FollowingEpisode => CurrentEpisode is { } e ? EpisodeOffset(e, +1) : null;
    public Episode? PrecedingEpisode => CurrentEpisode is { } e ? EpisodeOffset(e, -1) : null;
    public string? PlayingCover => _playingSeries?.Data.Cover;
    public Title? PlayingTitle => _playingSeries is { } s ? new Title(s) : CurrentMovie is { } m ? new Title(m) : null;
    /// <summary>Il nome nel player, senza sigla: la versione che suona può non essere quella della scheda.</summary>
    public string? PlayingName => (PlayingTitle?.Name ?? NowPlayingTitle) is { } n ? TextHelpers.WithoutQuality(n) : null;
}
