using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.IO;
using System.Text.RegularExpressions;
using IPTVISION.Models;

namespace IPTVISION.Services;

/// <summary>
/// TMDB (themoviedb.org): copertine, tendenze e generi per la schermata "Film e serie".
/// Il catalogo resta quello del provider: TMDB sceglie e veste solo i titoli che ci sono.
/// Stessa logica di PWA/web/src/lib/tmdb.ts.
/// </summary>
public static partial class Tmdb
{
    public enum Kind { Movie, Tv }

    public sealed record Card(int Id, Kind Kind, string Title, string? Year, string Overview, string? Poster, string? Backdrop, double Vote, IReadOnlyList<string> Keys, IReadOnlyList<string> Genres)
    {
        /// <summary>Già qui per i titoli di Jellyfin, che hanno le loro immagini: a TMDB non si chiede niente.</summary>
        [System.Text.Json.Serialization.JsonIgnore] public Art? Art { get; init; }
    }

    /// <summary>Le immagini con e senza titolo: la scena col titolo, il logo.</summary>
    public sealed record Art(string? Card, string? Logo);

    /// <summary>Una classifica, oppure una collezione, che ha anche una sua locandina, una scena e una trama.</summary>
    public sealed record Row(string Id, string Title, IReadOnlyList<Card> Items, bool Top, string? Poster = null, string? Backdrop = null, string Overview = "");

    private const string Saga = "saga:";
    /// <summary>L'elenco di tutte le collezioni; una aperta da lì è "sagas/" e il suo codice, e Indietro torna all'elenco.</summary>
    public const string Sagas = "sagas";
    /// <summary>Davanti al codice di una collezione aperta dalla ricerca coi titoli di Jellyfin.</summary>
    public const string SagaJellyfin = Saga + "jellyfin/";

    public sealed class TmdbException(string message) : Exception(message);

    // shortcut: risposte tenute solo in memoria (a ogni avvio ~60 richieste), usare un file se TMDB inizia a limitare.
    private static readonly ConcurrentDictionary<string, Task<JsonElement>> Cache = new();
    // Al massimo 6 richieste insieme: la schermata ne chiede ~60 e TMDB risponde 429 alle raffiche.
    private static readonly SemaphoreSlim Gate = new(6);

    public static void ClearCache() => Cache.Clear();

    private static Task<JsonElement> Get(string key, string path, IDictionary<string, object>? args = null)
    {
        // I token v4 sono JWT ("eyJ..."), le chiavi v3 sono 32 caratteri esadecimali.
        var bearer = key.StartsWith("eyJ", StringComparison.Ordinal);
        var q = new List<string> { "language=it-IT" };
        if (args != null) q.AddRange(args.Select(a => $"{a.Key}={Uri.EscapeDataString(Convert.ToString(a.Value, System.Globalization.CultureInfo.InvariantCulture)!)}"));
        if (!bearer) q.Add("api_key=" + Uri.EscapeDataString(key));
        var url = $"https://api.themoviedb.org/3/{path}?{string.Join("&", q)}";
        var task = Cache.GetOrAdd(url, u => Fetch(u, bearer ? key : null));
        // Un errore non resta in memoria: la prossima volta si riprova.
        _ = task.ContinueWith(t => Cache.TryRemove(new KeyValuePair<string, Task<JsonElement>>(url, task)), TaskContinuationOptions.NotOnRanToCompletion);
        return task;
    }

    private static async Task<JsonElement> Fetch(string url, string? bearer, int tries = 3)
    {
        await Gate.WaitAsync();
        HttpResponseMessage r;
        string? body;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (bearer != null) req.Headers.Authorization = new("Bearer", bearer);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            try
            {
                r = await XtreamClient.Http.SendAsync(req, cts.Token);
                body = r.IsSuccessStatusCode ? await r.Content.ReadAsStringAsync(cts.Token) : null;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { throw new TmdbException("TMDB non raggiungibile."); }
        }
        finally { Gate.Release(); }

        // Troppe richieste insieme: si aspetta quanto dice TMDB (o un secondo) e si riprova.
        if (r.StatusCode == HttpStatusCode.TooManyRequests && tries > 0)
        {
            await Task.Delay(r.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1));
            return await Fetch(url, bearer, tries - 1);
        }
        if (r.StatusCode == HttpStatusCode.Unauthorized) throw new TmdbException("Chiave TMDB non valida.");
        if (body == null) throw new TmdbException($"TMDB: errore {(int)r.StatusCode}");
        try { using var doc = JsonDocument.Parse(body); return doc.RootElement.Clone(); }
        catch (JsonException) { throw new TmdbException("TMDB: risposta non valida"); }
    }

    /// <summary>Lancia l'eccezione col motivo se la chiave non funziona.</summary>
    public static Task Check(string key) => Get(key.Trim(), "configuration");

    /// <summary>Le immagini di Jellyfin hanno già il loro indirizzo: gli si dice solo quanto grandi.</summary>
    public static string? Img(string? path, string size = "w342") => path == null ? null : path.StartsWith("http", StringComparison.Ordinal) ? $"{path}&maxWidth={size[1..]}" : $"https://image.tmdb.org/t/p/{size}{path}";

    [GeneratedRegex(@"\b(19|20)\d\d\b")] private static partial Regex YearRx();
    [GeneratedRegex(@"\s+")] private static partial Regex SpacesRx();

    /// <summary>Lo stesso titolo, qualunque cosa abbia aggiunto il pannello: prefisso di lingua, sigle di qualità, anno.</summary>
    public static string MatchKey(string name) => SpacesRx().Replace(YearRx().Replace(TextHelpers.VariantKey(name), " "), " ").Trim();

    private static readonly Dictionary<int, string> GenreNames = new()
    {
        [28] = "Azione", [12] = "Avventura", [16] = "Animazione", [35] = "Commedia", [80] = "Crime", [99] = "Documentario", [18] = "Dramma",
        [10751] = "Famiglia", [14] = "Fantasy", [36] = "Storico", [27] = "Horror", [10402] = "Musica", [9648] = "Mistero", [10749] = "Romantico",
        [878] = "Fantascienza", [53] = "Thriller", [10752] = "Guerra", [37] = "Western", [10759] = "Azione", [10762] = "Bambini",
        [10764] = "Reality", [10765] = "Fantascienza", [10766] = "Soap", [10767] = "Talk show", [10768] = "Politico",
    };

    /// <summary>La scena col titolo scritto sopra e il logo, in italiano o in inglese.</summary>
    public static async Task<Art> Images(string key, Card c)
    {
        try
        {
            var r = await Get(key, $"{(c.Kind == Kind.Movie ? "movie" : "tv")}/{c.Id}/images", new Dictionary<string, object> { ["include_image_language"] = "it,en,null" });
            // WPF non legge gli SVG.
            string? Pick(string list) => !r.TryGetProperty(list, out var a) || a.ValueKind != JsonValueKind.Array ? null
                : new[] { "it", "en" }.Select(l => a.EnumerateArray().Where(x => Str(x, "iso_639_1") == l).Select(x => Str(x, "file_path"))
                    .FirstOrDefault(p => p.Length > 0 && !p.EndsWith(".svg", StringComparison.Ordinal))).FirstOrDefault(p => p != null);
            return new Art(Pick("backdrops"), Pick("logos"));
        }
        catch (Exception) { return new Art(null, null); }
    }

    private static string Str(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static Card? ToCard(JsonElement o, Kind? kind)
    {
        Kind k;
        if (kind is Kind given) k = given;
        else if (Str(o, "media_type") == "movie") k = Kind.Movie;
        else if (Str(o, "media_type") == "tv") k = Kind.Tv;
        else return null;
        if (!o.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number) return null;
        var title = Str(o, "title") is { Length: > 0 } t ? t : Str(o, "name");
        var original = Str(o, "original_title") is { Length: > 0 } ot ? ot : Str(o, "original_name");
        var date = Str(o, "release_date") is { Length: > 0 } d ? d : Str(o, "first_air_date");
        var vote = o.TryGetProperty("vote_average", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        return new Card(id.GetInt32(), k, title, date.Length >= 4 ? date[..4] : null, Str(o, "overview"),
            Str(o, "poster_path") is { Length: > 0 } p ? p : null, Str(o, "backdrop_path") is { Length: > 0 } b ? b : null, vote,
            new[] { MatchKey(title), MatchKey(original) }.Where(x => x.Length > 0).Distinct().ToList(),
            o.TryGetProperty("genre_ids", out var g) && g.ValueKind == JsonValueKind.Array
                ? g.EnumerateArray().Select(x => GenreNames.GetValueOrDefault(x.GetInt32())).OfType<string>().Take(3).ToList() : []);
    }

    private static List<Card> Cards(JsonElement page, Kind? kind) =>
        page.TryGetProperty("results", out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Select(o => ToCard(o, kind)).OfType<Card>().ToList()
            : [];

    // ---------- Le righe della schermata ----------

    private sealed record Source(Kind Kind, string Path, Dictionary<string, object> Args);

    private static IEnumerable<Source> Pages(Kind kind, string path, int n, Dictionary<string, object>? args = null) =>
        Enumerable.Range(1, n).Select(p => new Source(kind, path, new Dictionary<string, object>(args ?? []) { ["page"] = p }));

    private static IEnumerable<Source> Discover(Kind kind, int genre) => Pages(kind, kind == Kind.Movie ? "discover/movie" : "discover/tv", 2, new()
    {
        ["with_genres"] = genre, ["sort_by"] = "popularity.desc", ["vote_count.gte"] = kind == Kind.Movie ? 150 : 60,
    });

    /// <summary>Titolo, genere dei film, genere delle serie (TMDB ha due elenchi di generi diversi).</summary>
    private static readonly (string Title, int? Movie, int? Tv)[] Genres =
    [
        ("Azione e avventura", 28, 10759), ("Commedie", 35, 35), ("Fantascienza e fantasy", 878, 10765), ("Crime", 80, 80),
        ("Thriller e mistero", 53, 9648), ("Drammi", 18, 18), ("Animazione", 16, 16), ("Horror", 27, null),
        ("Romantici", 10749, null), ("Per tutta la famiglia", 10751, 10751), ("Documentari", 99, 99),
    ];

    private static readonly (string Id, string Title, bool Top, Source[] Sources)[] Defs =
    [
        ("top", "Top 10 di oggi", true, Pages(Kind.Movie, "trending/all/day", 3).ToArray()),
        ("trend", "Di tendenza questa settimana", false, Pages(Kind.Movie, "trending/all/week", 3).ToArray()),
        ("popm", "Film popolari", false, Pages(Kind.Movie, "movie/popular", 3).ToArray()),
        ("popt", "Serie TV popolari", false, Pages(Kind.Tv, "tv/popular", 3).ToArray()),
        ("best", "I più acclamati", false, Pages(Kind.Movie, "movie/top_rated", 3).Concat(Pages(Kind.Tv, "tv/top_rated", 3)).ToArray()),
        .. Genres.Select(g => ("g:" + g.Title, g.Title, false,
            (g.Movie is int m ? Discover(Kind.Movie, m) : []).Concat(g.Tv is int t ? Discover(Kind.Tv, t) : []).ToArray())),
    ];

    /// <summary>Film e serie affiancati: il primo dell'una, il primo dell'altra e così via.</summary>
    private static List<Card> Interleave(List<Card> a, List<Card> b)
    {
        var out_ = new List<Card>(a.Count + b.Count);
        for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            if (i < a.Count) out_.Add(a[i]);
            if (i < b.Count) out_.Add(b[i]);
        }
        return out_;
    }

    private sealed record SavedRows(string Day, int Key, List<Row> Rows);

    /// <summary>Le classifiche cambiano una volta al giorno: si scaricano alla prima apertura della giornata, poi si rileggono dal disco.</summary>
    public static Task<List<Row>> LoadRows(string key) => Saved("tmdb_rows2.json", key, DateTime.Now.ToString("yyyy-MM-dd"), async () =>
    {
        var rows = await DownloadRows(key);
        // Solo se TMDB ha risposto: righe vuote (rete assente) non devono restare per tutto il giorno.
        return (rows, rows.Any(r => r.Items.Count > 0));
    });

    /// <summary>Le collezioni cambiano di rado: una volta a settimana.</summary>
    public static Task<List<Row>> LoadSagas(string key) => Saved("tmdb_sagas.json", key, $"settimana {DateTimeOffset.UtcNow.ToUnixTimeSeconds() / (7 * 86400)}", () => DownloadSagas(key));

    /// <summary>Le righe salvate nel file, se sono di questo periodo; altrimenti si scaricano, e si salvano se ci sono tutte.</summary>
    private static async Task<List<Row>> Saved(string name, string key, string day, Func<Task<(List<Row> Rows, bool Whole)>> load)
    {
        var file = Path.Combine(AppPaths.Cache, name);
        var hash = key.Aggregate(7, (h, c) => unchecked(h * 31 + c));
        try
        {
            if (File.Exists(file) && JsonSerializer.Deserialize<SavedRows>(await File.ReadAllTextAsync(file)) is { } s && s.Day == day && s.Key == hash) return s.Rows;
        }
        catch (Exception ex) { Log.Write("Righe TMDB salvate illeggibili", ex); }
        var (rows, whole) = await load();
        if (whole)
            try { AppPaths.WriteAllTextAtomic(file, JsonSerializer.Serialize(new SavedRows(day, hash, rows))); }
            catch (Exception ex) { Log.Write("Righe TMDB non salvate", ex); }
        return rows;
    }

    private static async Task<List<Row>> DownloadRows(string key)
    {
        var rows = await Task.WhenAll(Defs.Select(async d =>
        {
            var answers = await Task.WhenAll(d.Sources.Select(async s =>
            {
                // trending/all mescola i due: il tipo arriva con ogni risultato.
                try { return Cards(await Get(key, s.Path, s.Args), s.Path.StartsWith("trending") ? null : s.Kind); }
                catch (Exception) { return []; }
            }));
            var items = d.Sources.Any(s => s.Path.StartsWith("trending"))
                ? answers.SelectMany(x => x).ToList()
                : Interleave(answers.Where((_, i) => d.Sources[i].Kind == Kind.Movie).SelectMany(x => x).ToList(),
                             answers.Where((_, i) => d.Sources[i].Kind == Kind.Tv).SelectMany(x => x).ToList());
            return new Row(d.Id, d.Title, items, d.Top);
        }));
        return rows.ToList();
    }

    // ---------- Collezioni: saghe, universi e studi ----------

    /// <summary>Quelle che per TMDB non sono una collezione, ma una parola chiave (con film e serie) o gli studi che le hanno fatte.</summary>
    private static readonly (string Name, string By, string Ids)[] Worlds =
    [
        ("Marvel Cinematic Universe", "with_keywords", "180547"), ("Universo DC", "with_keywords", "229266|312528"),
        ("Classici Disney", "with_companies", "3166|171656|6125"), ("Pixar", "with_companies", "3"), ("DreamWorks Animation", "with_companies", "521"),
    ];

    /// <summary>I film da cui si risale alle collezioni, che TMDB non elenca: i seguiti (parola chiave 9663) più votati e quelli del momento, e i film italiani.</summary>
    private static readonly Source[] Seeds =
    [
        .. Pages(Kind.Movie, "discover/movie", 25, new() { ["with_keywords"] = 9663, ["sort_by"] = "vote_count.desc" }),
        .. Pages(Kind.Movie, "discover/movie", 3, new() { ["with_keywords"] = 9663, ["sort_by"] = "popularity.desc", ["vote_count.gte"] = 50 }),
        .. Pages(Kind.Movie, "discover/movie", 20, new() { ["with_original_language"] = "it", ["sort_by"] = "vote_count.desc" }),
    ];

    [GeneratedRegex(@"\s*[-–:]?\s*\b(collezione|collection)$", RegexOptions.IgnoreCase)] private static partial Regex SagaRx();

    /// <summary>"Harry Potter - Collezione" si chiama Harry Potter.</summary>
    private static string SagaName(string name) => SagaRx().Replace(name, "") is { Length: > 0 } s ? s : name;

    [GeneratedRegex(@"\b(collezion[ei]|saga)( di)?\b")] private static partial Regex SagaWordRx();

    /// <summary>
    /// Le collezioni che rispondono alla ricerca, per nome o per iniziali ("mcu"). "Saga di Harry Potter" cerca Harry Potter, "collezioni" le dà tutte;
    /// se no al massimo 12: stanno prima dei film e delle serie.
    /// </summary>
    public static IReadOnlyList<T> SearchSagas<T>(IReadOnlyList<T> all, string q, Func<T, string> title)
    {
        var asked = TextHelpers.Normalize(q);
        if (asked.Length < 2) return [];
        var words = SagaWordRx().Replace(asked, " ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return all;
        return all.Where(s =>
        {
            var name = TextHelpers.Normalize(title(s));
            var key = name + " " + string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w[0]));
            return words.All(w => key.Contains(w, StringComparison.Ordinal));
        }).Take(12).ToList();
    }

    /// <summary>Dal primo uscito; quelli ancora senza data in fondo.</summary>
    private static List<Card> InOrder(IEnumerable<(JsonElement O, Kind Kind)> films) =>
        films.OrderBy(f => f.O.Str("release_date") ?? f.O.Str("first_air_date") ?? "x", StringComparer.Ordinal).Select(f => ToCard(f.O, f.Kind)).OfType<Card>().ToList();

    /// <summary>
    /// Le collezioni di TMDB, le più conosciute per prime, con tutti i loro titoli; falso se qualche risposta è mancata.
    /// shortcut: circa 800 richieste, una volta a settimana; una saga che non ha seguiti tra i più votati non c'è, aggiungere pagine a <see cref="Seeds"/> se ne mancano.
    /// </summary>
    private static async Task<(List<Row>, bool)> DownloadSagas(string key)
    {
        var whole = true;
        async Task<JsonElement?> Ask(string path, Dictionary<string, object>? args = null)
        {
            try { return await Get(key, path, args); }
            catch (Exception) { whole = false; return null; }
        }
        async Task<List<(JsonElement O, Kind Kind)>> All(IEnumerable<Source> sources) =>
            (await Task.WhenAll(sources.Select(async s => (await Ask(s.Path, s.Args))?.List("results").Select(o => (o, s.Kind)).ToList() ?? []))).SelectMany(x => x).ToList();

        var made = await Task.WhenAll(Worlds.Select(async w =>
        {
            var studio = w.By == "with_companies";
            var films = new Dictionary<string, object> { [w.By] = w.Ids, ["sort_by"] = "vote_count.desc", ["with_runtime.gte"] = 40 };
            if (studio) films["with_genres"] = 16;
            var series = studio ? [] : Pages(Kind.Tv, "discover/tv", 2, new() { [w.By] = w.Ids, ["sort_by"] = "vote_count.desc" });
            return new Row(Saga + w.Name, w.Name, InOrder((await All(Pages(Kind.Movie, "discover/movie", 4, films).Concat(series))).DistinctBy(f => (f.Kind, f.O.Int("id")))), false);
        }));
        var queue = new Queue<int>((await All(Seeds)).Select(f => f.O.Int("id")).Distinct());
        var (known, done, found) = (new HashSet<int>(), new HashSet<int>(), new List<Row>());
        // Quattro alla volta, così le locandine delle pagine non aspettano; i film delle collezioni già trovate non si chiedono.
        while (queue.Count > 0)
        {
            var some = new List<int>();
            while (some.Count < 4 && queue.TryDequeue(out var id)) if (!known.Contains(id)) some.Add(id);
            var films = await Task.WhenAll(some.Select(id => Ask($"movie/{id}")));
            var ids = films.Select(f => f?.Obj("belongs_to_collection")?.Int("id")).OfType<int>().Where(done.Add).ToList();
            foreach (var c in (await Task.WhenAll(ids.Select(id => Ask($"collection/{id}")))).OfType<JsonElement>())
            {
                var parts = c.List("parts").ToList();
                known.UnionWith(parts.Select(p => p.Int("id")));
                found.Add(new Row(Saga + c.Int("id"), SagaName(c.Str("name") ?? ""), InOrder(parts.Select(p => (p, Kind.Movie))), false, c.Str("poster_path"), c.Str("backdrop_path"), c.Str("overview") ?? ""));
            }
        }
        return (made.Concat(found).Where(r => r.Items.Count > 1).ToList(), whole);
    }

    /// <summary>La scheda TMDB di un titolo del catalogo (continua a guardare, la mia lista).</summary>
    public static async Task<Card?> Lookup(string key, Kind kind, string name, string? year)
    {
        var query = MatchKey(name);
        if (query.Length == 0 || key.Length == 0) return null;
        try
        {
            var list = Cards(await Get(key, kind == Kind.Movie ? "search/movie" : "search/tv", new Dictionary<string, object> { ["query"] = query }), kind)
                .Where(c => c.Keys.Contains(query)).ToList();
            return list.FirstOrDefault(c => year is { Length: >= 4 } && c.Year == year[..4]) ?? list.FirstOrDefault();
        }
        catch (Exception) { return null; }
    }

    /// <summary>I remake hanno lo stesso titolo: gli anni devono coincidere (±1) quando ci sono entrambi.</summary>
    public static bool YearsClose(string? a, string? b) =>
        !int.TryParse(a is { Length: >= 4 } ? a[..4] : a, out var x) || !int.TryParse(b, out var y) || Math.Abs(x - y) <= 1;
}
