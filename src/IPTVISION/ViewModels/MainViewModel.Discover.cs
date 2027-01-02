using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPTVISION.Models;
using IPTVISION.Services;

namespace IPTVISION.ViewModels;

/// <summary>Un titolo del catalogo nelle pagine, con la sua scheda TMDB se già nota.</summary>
public sealed record Title(ArtworkItem Item, Tmdb.Card? Card = null)
{
    public bool IsSeries => Item is Series;
    public string Key => Item is Movie m ? m.Key : ((Series)Item).Key;
    public string Name => Item.ItemName;
    public string? Year => Item is Movie m ? m.Data.Year : ((Series)Item).Data.Year;
    public double Rating => Item is Movie m ? m.Data.Rating : ((Series)Item).Data.Rating;
    public string? Poster => Blank(Item is Movie m ? m.Data.Poster : ((Series)Item).Data.Cover);
    public string? Plot => Item is Series s ? Blank(s.Data.Plot) : null;
    public Tmdb.Kind Kind => IsSeries ? Tmdb.Kind.Tv : Tmdb.Kind.Movie;
    /// <summary>I film mostrano quanto manca, le serie no (il loro avanzamento è dell'episodio).</summary>
    public double Progress => Item is Movie ? Item.Progress : 0;

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}

/// <summary>Una classifica di TMDB coi soli titoli presenti nel catalogo.</summary>
public sealed record Chart(string Id, string Name, bool Top, IReadOnlyList<Title> Titles);

/// <summary>Una collezione di TMDB coi soli titoli che ci sono, dal primo uscito; quelli di Jellyfin si chiedono aprendola (<paramref name="Shelf"/>).</summary>
public sealed record Saga(Tmdb.Row Row, int Count, IReadOnlyList<Title> Titles, Jellyfin.Shelf? Shelf = null)
{
    /// <summary>Cosa aprire dalla ricerca, dove ci sono insieme quelle della lista e quelle di Jellyfin.</summary>
    public string Open => (Shelf != null ? Tmdb.SagaJellyfin : "") + Row.Id;
    public string Size => $"{Count} titoli" + (Shelf != null ? " su Jellyfin" : "");
    public string? Poster => Tmdb.Img(Row.Poster ?? Row.Items.Select(c => c.Poster).FirstOrDefault(p => p != null));
    public string? Backdrop(string size) => Tmdb.Img(Row.Backdrop ?? Row.Items.Select(c => c.Backdrop).FirstOrDefault(p => p != null), size);
}

/// <summary>TMDB: la chiave, e le classifiche trasformate in titoli del catalogo.</summary>
public sealed partial class MainViewModel
{
    /// <summary>La chiave TMDB in uso (per le copertine che chiedono la propria scheda).</summary>
    internal static string? TmdbKeyNow { get; private set; }

    /// <summary>La chiave integrata nella build (da tmdb.key), usata quando non se ne mette una a mano.</summary>
    private static readonly string BuiltinTmdb = System.Reflection.Assembly.GetExecutingAssembly()
        .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false).OfType<System.Reflection.AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "TmdbKey")?.Value ?? "";

    /// <summary>La chiave messa a mano, altrimenti quella integrata.</summary>
    private string? TmdbKey => _settings.TmdbKey ?? (BuiltinTmdb.Length > 0 ? BuiltinTmdb : null);
    public bool HasTmdb => !string.IsNullOrEmpty(TmdbKey);
    public bool HasOwnTmdb => !string.IsNullOrEmpty(_settings.TmdbKey);

    public string TmdbKeyInput { get; set; } = "";
    [ObservableProperty] private string? _tmdbKeyError;
    [ObservableProperty] private bool _isTmdbChecking;

    [RelayCommand]
    private async Task SaveTmdbKey(string? key)
    {
        key = (key ?? TmdbKeyInput).Trim();
        if (key.Length == 0 || IsTmdbChecking) return;
        IsTmdbChecking = true;
        TmdbKeyError = null;
        try
        {
            await Tmdb.Check(key);
            SetTmdbKey(key);
            ShowToast("Chiave TMDB salvata: trovi tutto nella Home");
        }
        catch (Exception ex) { TmdbKeyError = ex.Message; }
        finally { IsTmdbChecking = false; }
    }

    [RelayCommand]
    private void RemoveTmdbKey() => SetTmdbKey("");

    /// <summary>Con il server di casa la chiave è dell'account: la ricevono tutti i dispositivi collegati.</summary>
    private void SetTmdbKey(string key)
    {
        // Al server va solo la chiave messa a mano: quella integrata resta nell'app.
        ApplyTmdbKey(key);
        QueueServerOp(new System.Text.Json.Nodes.JsonObject { ["op"] = "tmdbKey", ["key"] = _settings.TmdbKey ?? "" }, now: true);
    }

    private void ApplyTmdbKey(string key)
    {
        _settings.TmdbKey = key.Length == 0 ? null : key;
        TmdbKeyNow = TmdbKey;
        ScheduleSave();
        Tmdb.ClearCache();
        _tmdbRows = null;
        _rowsTask = _sagasTask = null;
        OnPropertyChanged(nameof(HasTmdb));
        OnPropertyChanged(nameof(HasOwnTmdb));
        _ = LoadChartsAsync();
    }

    private void InitDiscover() => TmdbKeyNow = TmdbKey;

    // ---------- Classifiche ----------

    private List<Tmdb.Row>? _tmdbRows;
    private Task<List<Tmdb.Row>>? _rowsTask, _sagasTask;
    private int _chartsRun;

    /// <summary>null finché TMDB non ha risposto (o il catalogo non è stato confrontato): la pagina mostra i segnaposto.</summary>
    public IReadOnlyList<Chart>? Charts { get; private set; }
    public string? ChartsError { get; private set; }
    /// <summary>Le schede TMDB dei titoli in classifica: non serve cercarle per nome.</summary>
    private Dictionary<string, Tmdb.Card> _known = [];

    /// <summary>Le liste di TMDB diventano titoli del catalogo: una volta sola per tutte le pagine, fuori dal thread della grafica.</summary>
    private async Task LoadChartsAsync()
    {
        var run = ++_chartsRun;
        ChartsError = null;
        if (TmdbKey is not { } key) { Charts = []; _known = []; _sagas = []; NotifyBrowse(); return; }
        if (_tmdbRows == null)
        {
            _ = CheckKey(key);
            _tmdbRows = await (_rowsTask ??= Task.Run(() => Tmdb.LoadRows(key)));
        }
        if (run != _chartsRun) return;
        var (movies, series, rows) = (_movies, _series, _tmdbRows);
        if (movies.Count == 0 && series.Count == 0) return;
        var (charts, known) = await Task.Run(() => MatchRows(movies, series, rows));
        if (run != _chartsRun) return;
        (Charts, _known) = (charts, known);
        NotifyBrowse();
        // Le collezioni arrivano dopo, a pagina già pronta.
        var all = await SagaRows(key);
        var (sagas, more) = await Task.Run(() => MatchRows(movies, series, all));
        if (run != _chartsRun) return;
        _sagas = all.Zip(sagas, (r, c) => new Saga(r, c.Titles.Count, c.Titles)).Where(s => s.Count > 1).ToList();
        foreach (var (k, c) in more) _known.TryAdd(k, c);
        NotifyBrowse();
    }

    // ---------- Collezioni ----------

    private IReadOnlyList<Saga> _sagas = [];

    private Task<List<Tmdb.Row>> SagaRows(string key) => _sagasTask ??= Task.Run(() => Tmdb.LoadSagas(key));

    private async Task FindJellyfinSagas()
    {
        if (TmdbKey is { } key && Jellyfin is { } j) await j.FindSagas(await SagaRows(key));
    }

    /// <summary>Le collezioni con più di un titolo in questa sezione: tra le serie ne restano poche, quasi tutte sono di film.</summary>
    public IReadOnlyList<Saga> SagasOf(Section s) => s switch
    {
        Section.Jellyfin => Jellyfin?.Sagas ?? [],
        Section.Movies or Section.Series => _sagas.Where(x => x.Titles.Count(t => t.IsSeries == (s == Section.Series)) > 1).ToList(),
        _ => _sagas,
    };

    /// <summary>Le collezioni che rispondono alla ricerca: quelle della lista, poi quelle di Jellyfin.</summary>
    public IReadOnlyList<Saga> FoundSagas()
    {
        if (SearchScope is SearchScope.Channels or SearchScope.Seen) return [];
        var (s, kind) = SearchScope switch { SearchScope.Movies => (Section.Movies, Tmdb.Kind.Movie), SearchScope.Series => (Section.Series, Tmdb.Kind.Tv), _ => (Section.Search, (Tmdb.Kind?)null) };
        return Tmdb.SearchSagas([.. SagasOf(s), .. SagasOf(Section.Jellyfin).Where(x => kind == null || x.Row.Items.Count(c => c.Kind == kind) > 1)], SearchText ?? "", x => x.Row.Title);
    }

    /// <summary>La collezione aperta nella sezione (o <see cref="Tmdb.Sagas"/>); null = la pagina con le righe.</summary>
    public string? SagaOpen { get; private set; }

    public void OpenSaga(string? id) { SagaOpen = id; CloseDetail(); NotifyBrowse(); }

    /// <summary>Indietro: da una collezione aperta dall'elenco si torna all'elenco.</summary>
    public static string? SagaBefore(string? open) => open?.StartsWith(Tmdb.Sagas + "/", StringComparison.Ordinal) == true ? Tmdb.Sagas : null;

    /// <summary>Cosa mostra la pagina di una collezione: i suoi titoli, oppure tutte le collezioni dalla A alla Z.</summary>
    public (string Title, IReadOnlyList<object> Items, bool Loading) SagaPage(Section s, string open)
    {
        var all = SagasOf(open.StartsWith(Tmdb.SagaJellyfin, StringComparison.Ordinal) ? Section.Jellyfin : s);
        if (all.FirstOrDefault(x => x.Row.Id == open.Split('/')[^1]) is not { } one) return ("Collezioni", all.OrderBy(x => x.Row.Title).ToList(), false);
        if (one.Shelf is not { } shelf || Jellyfin is not { } j) return (one.Row.Title, one.Titles, false);
        j.LoadGrid(shelf, ListSort.Default);
        return (one.Row.Title, j.Open!.Titles, j.Open.Loading);
    }

    private async Task CheckKey(string key)
    {
        try { await Tmdb.Check(key); }
        catch (Exception ex) { ChartsError = ex.Message; NotifyBrowse(); }
    }

    private static (List<Chart>, Dictionary<string, Tmdb.Card>) MatchRows(List<Movie> movies, List<Series> series, List<Tmdb.Row> rows)
    {
        static Dictionary<string, ArtworkItem> ByKey(IEnumerable<ArtworkItem> items)
        {
            var d = new Dictionary<string, ArtworkItem>();
            foreach (var i in items) if (Tmdb.MatchKey(i.ItemName) is { Length: > 0 } k) d.TryAdd(k, i);
            return d;
        }
        var (m, s) = (ByKey(movies), ByKey(series));
        var known = new Dictionary<string, Tmdb.Card>();
        var charts = rows.Select(r =>
        {
            var seen = new HashSet<string>();
            var titles = new List<Title>();
            foreach (var c in r.Items)
            {
                var map = c.Kind == Tmdb.Kind.Movie ? m : s;
                var hit = c.Keys.Select(k => map.GetValueOrDefault(k)).OfType<ArtworkItem>().Select(i => new Title(i, c)).FirstOrDefault(t => Tmdb.YearsClose(t.Year, c.Year));
                if (hit == null || !seen.Add(hit.Key)) continue;
                known[hit.Key] = c;
                titles.Add(hit);
            }
            return new Chart(r.Id, r.Title, r.Top, titles);
        }).ToList();
        return (charts, known);
    }
}
