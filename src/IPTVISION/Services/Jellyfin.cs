using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IPTVISION.Models;
using IPTVISION.ViewModels;

namespace IPTVISION.Services;

// Il Jellyfin di chi usa il programma: i suoi film e le sue serie diventano titoli come gli altri, così locandine, schede e
// player sono quelli di sempre. Le chiavi iniziano con "j:" (gli episodi "e:j:"). D Vision è solo un client: posizioni,
// titoli visti e preferiti stanno in Jellyfin e qui ce n'è una copia in memoria. Come PWA/web/src/lib/jellyfin.ts.

public sealed class JellyfinException(string message) : Exception(message);

/// <param name="ProtectedToken">L'accesso, cifrato con DPAPI; null col server di casa, che lo tiene per sé e fa da tramite.</param>
/// <param name="Shared">Avuto dal telefono, che lo usa ancora: scollegandosi non si chiude.</param>
public sealed record JellyfinAccount(string Url, string UserId, string Username, string ServerName, string? ProtectedToken = null, bool Shared = false)
{
    [System.Text.Json.Serialization.JsonIgnore] public string Token => SettingsService.Unprotect(ProtectedToken) ?? "";

    /// <summary>Come lo mandano il server di casa e il telefono; null se non c'è.</summary>
    public static JellyfinAccount? From(JsonNode? n)
    {
        if (n is not JsonObject o || (string?)o["url"] is not { Length: > 0 } url || (string?)o["userId"] is not { Length: > 0 } user) return null;
        return new JellyfinAccount(url, user, (string?)o["username"] ?? "", (string?)o["serverName"] is { Length: > 0 } name ? name : "Jellyfin",
            (string?)o["token"] is { Length: > 0 } token ? SettingsService.Protect(token) : null, (bool?)o["shared"] == true);
    }
}

/// <summary>Accesso e richieste, uguali direttamente o attraverso il server di casa.</summary>
public static partial class JellyfinApi
{
    private const string Expired = "Accesso a Jellyfin scaduto: ricollegalo dalle impostazioni.";

    [GeneratedRegex(@"[?#].*$")] private static partial Regex AfterPath();
    [GeneratedRegex(@"/web(/.*)?$", RegexOptions.IgnoreCase)] private static partial Regex WebPage();
    [GeneratedRegex(@"^https?://", RegexOptions.IgnoreCase)] private static partial Regex Scheme();
    [GeneratedRegex(@":\d+$")] private static partial Regex Port();
    [GeneratedRegex(@"/System/Info/Public.*$", RegexOptions.IgnoreCase)] private static partial Regex InfoPath();

    /// <summary>Cosa può aver voluto dire chi scrive: "192.168.1.10", "casa.example.com/jellyfin", l'indirizzo della pagina web.</summary>
    public static List<string> Candidates(string input)
    {
        var text = WebPage().Replace(AfterPath().Replace(input.Trim(), ""), "").TrimEnd('/');
        if (text.Length == 0) return [];
        var scheme = Scheme().Match(text) is { Success: true } m ? m.Value.ToLowerInvariant() : null;
        var rest = text[(scheme?.Length ?? 0)..];
        var host = rest.Split('/')[0];
        var tail = rest[host.Length..];
        var port = Port().IsMatch(host);
        List<string> list = scheme != null ? port || scheme == "https://" ? [scheme + rest] : [scheme + rest, $"http://{host}:8096{tail}"]
            : port ? [$"http://{rest}", $"https://{rest}"]
            : [$"http://{host}:8096{tail}", $"https://{rest}", $"http://{rest}"];
        return list.Where(u => Uri.TryCreate(u, UriKind.Absolute, out _)).ToList();
    }

    /// <summary>Il server a quell'indirizzo, con l'indirizzo che risponde davvero (dopo i rimandi), e il suo nome.</summary>
    private static async Task<(string Url, string Name)> FindAsync(string input)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        // Tutti insieme, e vince il primo della lista che risponde.
        var tries = Candidates(input).Select(async url =>
        {
            try
            {
                using var r = await XtreamClient.Http.GetAsync(url + "/System/Info/Public", cts.Token);
                using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(cts.Token));
                var o = doc.RootElement;
                return o.Str("ProductName") == "Jellyfin Server"
                    ? (Url: InfoPath().Replace(r.RequestMessage!.RequestUri!.ToString(), ""), Name: o.Str("ServerName") ?? "Jellyfin", Version: o.Str("Version") ?? "") : default;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException) { return default; }
        }).ToList();
        foreach (var t in tries)
        {
            var (url, name, version) = await t;
            if (url == null) continue;
            cts.Cancel();
            var n = version.Split('.').Select(x => int.TryParse(x, out var v) ? v : 0).Concat([0, 0]).ToList();
            if (n[0] < 10 || n[0] == 10 && n[1] < 9) throw new JellyfinException($"Aggiorna Jellyfin: serve la versione 10.9 o successiva, lì c'è la {version}.");
            return (url, name);
        }
        throw new JellyfinException("Jellyfin non trovato a questo indirizzo: controlla che sia acceso e che la porta sia giusta (di solito 8096).");
    }

    /// <summary>Entra con nome utente e password, che non si salva: resta solo l'accesso che dà Jellyfin.</summary>
    public static async Task<JellyfinAccount> LoginAsync(string address, string username, string password, string device)
    {
        var (url, name) = await FindAsync(address);
        JsonElement o;
        try { o = await CallAsync(HttpMethod.Post, url + "/Users/AuthenticateByName", device, "", new JsonObject { ["Username"] = username.Trim(), ["Pw"] = password }); }
        catch (JellyfinException ex) when (ex.Message == Expired) { throw new JellyfinException("Nome utente o password di Jellyfin sbagliati."); }
        if (!o.TryGetProperty("User", out var user) || user.Str("Id") is not { } id || o.Str("AccessToken") is not { } token) throw new JellyfinException("Jellyfin: risposta non valida.");
        return new JellyfinAccount(url, id, user.Str("Name") ?? username.Trim(), name, SettingsService.Protect(token));
    }

    /// <summary>Chiude l'accesso anche su Jellyfin; se è spento pazienza, resta tra i suoi dispositivi.</summary>
    public static async Task LogoutAsync(JellyfinAccount a, string device)
    {
        if (a.Shared || a.Token.Length == 0) return;
        try { await CallAsync(HttpMethod.Post, a.Url + "/Sessions/Logout", device, a.Token); } catch (JellyfinException) { }
    }

    /// <summary>Una richiesta; col server di casa <paramref name="token"/> è vuoto e gli errori li spiega lui.</summary>
    public static async Task<JsonElement> CallAsync(HttpMethod method, string url, string device, string token, JsonObject? body = null)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            using var req = new HttpRequestMessage(method, url);
            req.Headers.TryAddWithoutValidation("Authorization", $"MediaBrowser Client=\"D Vision\", Device=\"D Vision\", DeviceId=\"{device}\", Version=\"{UpdateService.CurrentVersion}\"" + (token.Length == 0 ? "" : $", Token=\"{token}\""));
            if (method == HttpMethod.Post) req.Content = new StringContent(body?.ToJsonString() ?? "", Encoding.UTF8, "application/json");
            using var r = await XtreamClient.Http.SendAsync(req, cts.Token);
            var text = await r.Content.ReadAsStringAsync(cts.Token);
            if (r.StatusCode == HttpStatusCode.Unauthorized) throw new JellyfinException(Expired);
            // Fuori dall'interfaccia: un elenco può essere lungo.
            JsonElement? o = null;
            try { o = text.Length == 0 ? default(JsonElement) : await Task.Run(() => { using var doc = JsonDocument.Parse(text); return doc.RootElement.Clone(); }); }
            catch (JsonException) when (!r.IsSuccessStatusCode) { }
            return r.IsSuccessStatusCode ? o!.Value : throw new JellyfinException(o?.Str("error") ?? $"Jellyfin: errore {(int)r.StatusCode}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.IO.IOException) { throw new JellyfinException("Jellyfin non raggiungibile: controlla che sia acceso."); }
        catch (JsonException) { throw new JellyfinException("Jellyfin: risposta non valida."); }
    }

    // ---------- Lettura delle risposte: quello che manca, o è null, vale come assente ----------

    internal static JsonElement? Obj(this JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v : null;
    internal static string? Str(this JsonElement o, string name) => o.Obj(name) is { ValueKind: JsonValueKind.String } v && v.GetString() is { Length: > 0 } s ? s : null;
    internal static double Num(this JsonElement o, string name, double missing = 0) => o.Obj(name) is { ValueKind: JsonValueKind.Number } v ? v.GetDouble() : missing;
    internal static int Int(this JsonElement o, string name, int missing = 0) => (int)o.Num(name, missing);
    internal static bool Yes(this JsonElement o, string name) => o.Obj(name) is { ValueKind: JsonValueKind.True };
    internal static IEnumerable<JsonElement> List(this JsonElement o, string name) => o.Obj(name) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : [];
}

/// <summary>
/// La libreria di un Jellyfin collegato; si usa dal thread della grafica. <paramref name="address"/>: il suo indirizzo, oppure
/// "/jellyfin/gettone" del server di casa. <paramref name="positions"/> è la parte di <see cref="PositionStore"/> che ricorda
/// i suoi titoli; <paramref name="changed"/> quando c'è qualcosa di nuovo da mostrare.
/// </summary>
public sealed class Jellyfin(JellyfinAccount account, string address, AppSettings settings, PositionStore positions, Action changed)
{
    /// <summary>Un titolo o un episodio di Jellyfin, dalla sua chiave.</summary>
    public static bool Is(string key) => key.StartsWith("j:", StringComparison.Ordinal) || key.StartsWith("e:j:", StringComparison.Ordinal);

    /// <summary>Una riga della pagina: una libreria di Jellyfin o un genere.</summary>
    /// <param name="Ids">Una collezione di TMDB: i suoi titoli, separati da virgole.</param>
    public sealed record Shelf(string Id, string Title, bool Genre, string? Ids = null)
    {
        /// <summary>Un genere con tre titoli non merita una riga: resta in "Sfoglia".</summary>
        public int Least => Genre ? 4 : 1;
        internal string Filter => $"{(Ids != null ? $"ids={Ids}" : $"{(Genre ? "genreIds" : "parentId")}={Id}")}&recursive=true&includeItemTypes={Types}";
    }

    /// <summary>Tutti i titoli di una libreria o di un genere, che arrivano una pagina dopo l'altra.</summary>
    public sealed class Grid(string id, ListSort sort)
    {
        public string Id { get; } = id;
        public ListSort Sort { get; } = sort;
        public IReadOnlyList<Title> Titles { get; internal set; } = [];
        public bool Loading { get; internal set; } = true;
    }

    private const string Types = "Movie,Series,Video,MusicVideo";
    private const string Card = "fields=Overview,Genres,DateCreated,DateLastMediaAdded&enableImageTypes=Primary,Backdrop,Logo,Thumb&imageTypeLimit=1&enableTotalRecordCount=false";
    private const int PageSize = 200;

    public JellyfinAccount Account { get; } = account;
    public string Address { get; } = address;
    private readonly string _token = account.Token;

    // Quello che cambia guardando, su qualsiasi dispositivo: si richiede a ogni apertura della pagina.
    public IReadOnlyList<Title> Resume { get; private set; } = [];
    public IReadOnlyList<Title> Mine { get; private set; } = [];
    public IReadOnlyList<Title> Recent { get; private set; } = [];
    /// <summary>Librerie e generi; null finché Jellyfin non ha risposto.</summary>
    public IReadOnlyList<Shelf>? Shelves { get; private set; }
    /// <summary>La libreria o il genere aperto per intero.</summary>
    public Grid? Open { get; private set; }
    public string? Error { get; private set; }

    private Task<JsonElement> Call(HttpMethod method, string path, JsonObject? body = null) => JellyfinApi.CallAsync(method, Address + path, settings.JellyfinDevice, _token, body);

    private async Task<JsonElement> Get(string path, string query = "")
    {
        await _writes;
        return await Call(HttpMethod.Get, $"{path}?userId={Account.UserId}{(query.Length > 0 ? "&" : "")}{query}");
    }

    private Task _writes = Task.CompletedTask;

    /// <summary>
    /// Le modifiche partono una dopo l'altra, e chi legge le aspetta: un avanzamento arrivato dopo la fine lascerebbe il titolo
    /// in riproduzione su Jellyfin, e una lettura arrivata prima riporterebbe il punto vecchio.
    /// </summary>
    private void Write(Func<Task> work, Action<string>? failed = null)
    {
        _writes = Run(_writes);
        async Task Run(Task before)
        {
            await before;
            try { await work(); }
            catch (JellyfinException ex) { failed?.Invoke(ex.Message); }
        }
    }

    private async Task<List<T>> List<T>(string path, string query, Func<JsonElement, T> map) => (await Get(path, query)).List("Items").Select(map).ToList();

    // ---------- Dai titoli di Jellyfin a quelli del programma ----------

    /// <summary>Film e serie del programma hanno un numero: qui è negativo, e vale finché resta aperto.</summary>
    private readonly Dictionary<string, int> _numbers = [];
    private int NumberOf(string id) { if (!_numbers.TryGetValue(id, out var n)) _numbers[id] = n = -1 - _numbers.Count; return n; }

    private static readonly Dictionary<string, Tmdb.Card> Cards = [];
    /// <summary>La scheda di un titolo incontrato, con le immagini di Jellyfin al posto di quelle di TMDB.</summary>
    public static Tmdb.Card? CardOf(string key) => Cards.GetValueOrDefault(key);

    private readonly Dictionary<int, Series> _series = [];
    public Series? SeriesOf(int id) => _series.GetValueOrDefault(id);

    private static string Guid(string key) => key[(key.LastIndexOf(':') + 1)..];
    private string? Image(string id, string kind, string? tag) => tag == null ? null : $"{Address}/Items/{id}/Images/{kind}?tag={tag}&quality=90";
    private static long Ms(JsonElement o, string name) => (long)(o.Num(name) / 10_000);
    private static DateTimeOffset Date(string? s) => DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : DateTimeOffset.UnixEpoch;

    /// <summary>A che punto è, se è visto e se è tra i preferiti: com'è su Jellyfin.</summary>
    private void Remember(string key, JsonElement i)
    {
        if (i.Obj("UserData") is not { } u) return;
        var at = Ms(u, "PlaybackPositionTicks");
        // Visto e poi ricominciato: è a metà.
        positions.Remember(key, at, Ms(i, "RunTimeTicks"), Date(u.Str("LastPlayedDate")), u.Yes("Played") && at == 0, u.Yes("IsFavorite"));
    }

    private Title ToTitle(JsonElement i)
    {
        var id = i.Str("Id") ?? "";
        var key = $"j:{id}";
        var tv = i.Str("Type") == "Series";
        var name = i.Str("Name") ?? "";
        var year = i.Int("ProductionYear") is > 0 and var y ? y.ToString() : null;
        var genres = i.List("Genres").Select(g => g.GetString()).OfType<string>().ToList();
        var tags = i.Obj("ImageTags") ?? default;
        var poster = Image(id, "Primary", tags.Str("Primary"));
        var card = Cards[key] = new Tmdb.Card(NumberOf(id), tv ? Tmdb.Kind.Tv : Tmdb.Kind.Movie, name, year, i.Str("Overview") ?? "", poster,
            Image(id, "Backdrop/0", i.List("BackdropImageTags").FirstOrDefault() is { ValueKind: JsonValueKind.String } b ? b.GetString() : null) ?? Image(id, "Thumb", tags.Str("Thumb")),
            i.Num("CommunityRating"), [], genres.Take(3).ToList()) { Art = new Tmdb.Art(null, Image(id, "Logo", tags.Str("Logo"))) };
        Remember(key, i);
        if (tv)
            return new Title(_series[card.Id] = new Series(new SeriesData
            {
                SeriesId = card.Id, Name = name, Cover = Tmdb.Img(poster, "w400"), Year = year, Rating = card.Vote, Plot = i.Str("Overview"),
                Genre = genres.Count > 0 ? string.Join(", ", genres) : null, Jellyfin = id,
            }), card);
        return new Title(new Movie(new VodData
        {
            StreamId = card.Id, Name = name, Poster = Tmdb.Img(poster, "w400"), Year = year, Rating = card.Vote,
            Added = Date(i.Str("DateCreated")).ToUnixTimeSeconds(), Jellyfin = id,
        }) { Progress = positions.GetProgress(key) }, card);
    }

    private Episode ToEpisode(JsonElement i, int seriesId)
    {
        var id = i.Str("Id") ?? "";
        Remember($"e:j:{id}", i);
        return new Episode
        {
            Id = $"j:{id}", SeriesId = seriesId, Season = i.Int("ParentIndexNumber", 1), Number = i.Int("IndexNumber"), Title = i.Str("Name") ?? "",
            DurationSecs = (int)(Ms(i, "RunTimeTicks") / 1000), Plot = i.Str("Overview"), Image = Tmdb.Img(Image(id, "Primary", i.Obj("ImageTags")?.Str("Primary")), "w400"),
            Added = Date(i.Str("DateCreated")).ToUnixTimeSeconds(),
        };
    }

    // ---------- La pagina ----------

    /// <summary>L'episodio per cui ogni serie sta in "Continua a guardare": quello iniziato, anche da un attimo, o il prossimo consigliato da Jellyfin.</summary>
    private readonly Dictionary<string, (string Id, bool Started)> _upNext = [];

    private const string Prefs = "/DisplayPreferences/dvision";
    /// <summary>I prossimi episodi tolti da "Continua a guardare" ("serie:episodio"): nelle preferenze dell'utente su Jellyfin, così valgono su ogni dispositivo.</summary>
    private static string[] Hidden(JsonElement o) => o.Obj("CustomPrefs")?.Str("hidden")?.Split(',') ?? [];

    /// <summary>Quelli che là non sono ancora arrivati, perché il server di casa è spento o non ancora aggiornato: intanto valgono su questo PC.</summary>
    private List<string> Waiting() => settings.JellyfinHidden.Where(h => h.StartsWith(Account.UserId + "/", StringComparison.Ordinal)).ToList();
    private static string Bare(string waiting) => waiting[(waiting.IndexOf('/') + 1)..];

    private async Task SendHidden()
    {
        var fresh = Waiting();
        if (fresh.Count == 0) return;
        var mine = $"{Prefs}?userId={Account.UserId}&client=dvision";
        var all = Hidden(await Call(HttpMethod.Get, mine)).Concat(fresh.Select(Bare)).Distinct().TakeLast(100);
        await Call(HttpMethod.Post, mine, new JsonObject { ["CustomPrefs"] = new JsonObject { ["hidden"] = string.Join(",", all) } });
        settings.JellyfinHidden.RemoveAll(fresh.Contains);
    }

    private async Task<string[]> Hidden()
    {
        var here = Waiting().Select(Bare).ToArray();
        // Un server di casa non ancora aggiornato non le fa passare: la pagina si vede lo stesso, e quando passano si mandano.
        try
        {
            var there = Hidden(await Get(Prefs, "client=dvision"));
            Write(SendHidden);
            return [.. there, .. here];
        }
        catch (JellyfinException) { return here; }
    }

    /// <summary>Toglie una serie da "Continua a guardare": l'episodio a metà non è più iniziato, e non torna finché la serie non va avanti.</summary>
    public void DropSeries(string key)
    {
        if (!_upNext.TryGetValue(key, out var up)) return;
        var (ep, started) = up;
        Resume = Resume.Where(t => t.Key != key).ToList();
        settings.JellyfinHidden = [.. settings.JellyfinHidden.TakeLast(99), $"{Account.UserId}/{Guid(key)}:{ep}"];
        Write(SendHidden);
        if (started) positions.ForgetPosition($"e:j:{ep}"); else Refresh(again: true);
    }

    /// <summary>Film iniziati, episodi iniziati e i prossimi delle serie che si seguono, ogni serie una volta.</summary>
    private async Task<IReadOnlyList<Title>> LoadResume()
    {
        var started = List("/UserItems/Resume", $"{Card}&mediaTypes=Video&limit=40", i => i);
        // Come la pagina di Jellyfin: una serie lasciata da più di un anno non torna su.
        var next = List("/Shows/NextUp", $"limit=40&enableResumable=false&enableTotalRecordCount=false&nextUpDateCutoff={DateTime.UtcNow.AddYears(-1):yyyy-MM-ddTHH:mm:ssZ}", i => i);
        var gone = Hidden();
        await Task.WhenAll(started, next, gone);
        List<JsonElement> all = [.. started.Result, .. next.Result.Where(i => !gone.Result.Contains($"{i.Str("SeriesId")}:{i.Str("Id")}"))];
        var ids = all.Select(i => i.Str("SeriesId")).OfType<string>().Distinct().ToList();
        var series = ids.Count == 0 ? [] : (await List("/Items", $"{Card}&ids={string.Join(",", ids)}", ToTitle)).ToDictionary(t => Guid(t.Key));
        var list = new List<Title>();
        foreach (var i in all)
        {
            var t = i.Str("SeriesId") is { } s && series.TryGetValue(s, out var show) ? show : i.Str("Type") == "Episode" ? null : ToTitle(i);
            if (t == null || list.Any(x => x.Key == t.Key)) continue;
            if (t.Item is Series of)
            {
                _upNext[t.Key] = (i.Str("Id") ?? "", i.Obj("UserData")?.Num("PlaybackPositionTicks") > 0);
                positions.SetLastEpisode(of.SeriesId, ToEpisode(i, of.SeriesId).Id, Date(i.Obj("UserData")?.Str("LastPlayedDate")));
            }
            list.Add(t);
        }
        return list;
    }

    /// <summary>I film da quando sono arrivati, le serie dal loro ultimo episodio.</summary>
    private async Task<IReadOnlyList<Title>> LoadRecent()
    {
        Task<List<(Title Title, DateTimeOffset At)>> Of(string type, string by) => List("/Items", $"{Card}&recursive=true&includeItemTypes={type}&sortBy={by}&sortOrder=Descending&limit=30", i =>
            (ToTitle(i), new[] { Date(i.Str("DateCreated")), Date(i.Str("DateLastMediaAdded")) }.Max()));
        var both = await Task.WhenAll(Of("Movie", "DateCreated"), Of("Series", "DateLastContentAdded,DateCreated"));
        return both.SelectMany(x => x).OrderByDescending(x => x.At).Take(40).Select(x => x.Title).ToList();
    }

    private async Task<IReadOnlyList<Shelf>> LoadShelves()
    {
        var views = List("/UserViews", "", i => i);
        var genres = List("/Genres", "recursive=true&includeItemTypes=Movie,Series&sortBy=SortName&enableTotalRecordCount=false", i => new Shelf(i.Str("Id") ?? "", i.Str("Name") ?? "", true));
        await Task.WhenAll(views, genres);
        // Solo le librerie con dei video; senza tipo sono quelle miste.
        return [.. views.Result.Where(i => i.Str("CollectionType") is null or "mixed" or "movies" or "tvshows" or "homevideos" or "musicvideos").Select(i => new Shelf(i.Str("Id") ?? "", i.Str("Name") ?? "", false)), .. genres.Result];
    }

    private Task _loading = Task.CompletedTask;
    private DateTime _shelvesAt;
    private string _shown = "";

    /// <summary>
    /// Tutta la pagina tranne le righe lunghe, che arrivano quando ci si avvicina. <paramref name="again"/> se qualcosa è
    /// appena cambiato, <paramref name="all"/> per rileggere anche librerie, generi e righe; lo fa da sé ogni ora.
    /// </summary>
    public void Refresh(bool again = false, bool all = false)
    {
        if (!_loading.IsCompleted && !again) return;
        var old = all || DateTime.UtcNow - _shelvesAt > TimeSpan.FromHours(1);
        _loading = Run(_loading);
        async Task Run(Task before)
        {
            await before;
            try
            {
                var (resume, recent) = (LoadResume(), LoadRecent());
                var mine = List("/Items", $"{Card}&recursive=true&isFavorite=true&includeItemTypes={Types}&sortBy=SortName&limit=200", ToTitle);
                var shelves = !old && Shelves is { } s ? Task.FromResult(s) : LoadShelves();
                await Task.WhenAll(resume, recent, mine, shelves);
                (Resume, Recent, Mine, Error) = (resume.Result, recent.Result, mine.Result, null);
                if (!ReferenceEquals(Shelves, shelves.Result)) { Shelves = shelves.Result; _shelvesAt = DateTime.UtcNow; _rows.Clear(); Open = null; }
            }
            catch (JellyfinException ex) { Error = ex.Message; }
            // Si rilegge spesso: la pagina si rifà solo se c'è da mostrare qualcosa di diverso.
            var now = string.Join("|", Resume.Concat(Mine).Concat(Recent).Select(t => t.Key + positions.GetProgress(t.Item is Series x ? $"e:{positions.GetLastEpisode(x.SeriesId)?.EpisodeId}" : t.Key))) + Error + _shelvesAt.Ticks;
            if (now == _shown) return;
            _shown = now;
            changed();
        }
    }

    /// <summary>Le collezioni di TMDB con più di un titolo qui: Jellyfin di ogni titolo conosce il codice TMDB.</summary>
    public IReadOnlyList<Saga> Sagas { get; private set; } = [];
    private DateTime _sagasAt;

    public async Task FindSagas(IReadOnlyList<Tmdb.Row> rows)
    {
        // Come librerie e generi, si ricontrolla ogni ora.
        if (rows.Count == 0 || DateTime.UtcNow - _sagasAt < TimeSpan.FromHours(1)) return;
        _sagasAt = DateTime.UtcNow;
        try
        {
            var all = await List("/Items", "recursive=true&includeItemTypes=Movie,Series&fields=ProviderIds&enableImages=false&enableUserData=false&enableTotalRecordCount=false",
                i => (Code: (i.Str("Type") == "Series" ? Tmdb.Kind.Tv : Tmdb.Kind.Movie, i.Obj("ProviderIds")?.Str("Tmdb")), Id: i.Str("Id")));
            var own = all.DistinctBy(x => x.Code).ToDictionary(x => x.Code, x => x.Id);
            Sagas = rows.Select(r => (Row: r, Ids: r.Items.Select(c => own.GetValueOrDefault((c.Kind, c.Id.ToString()))).OfType<string>().ToList())).Where(x => x.Ids.Count > 1)
                .Select(x => new Saga(x.Row, x.Ids.Count, [], new Shelf(x.Row.Id, x.Row.Title, false, string.Join(",", x.Ids)))).ToList();
            changed();
        }
        catch (JellyfinException) { _sagasAt = default; }
    }

    private readonly Dictionary<string, Task<IReadOnlyList<Title>>> _rows = [];

    /// <summary>I titoli di una riga: alcuni a caso, diversi a ogni apertura del programma.</summary>
    public Task<IReadOnlyList<Title>> Row(Shelf s)
    {
        return _rows.TryGetValue(s.Id, out var row) ? row : _rows[s.Id] = Load();
        async Task<IReadOnlyList<Title>> Load()
        {
            try { return await List("/Items", $"{Card}&{s.Filter}&sortBy=Random&limit=36", ToTitle); }
            catch (JellyfinException) { return []; }
        }
    }

    /// <summary>La riga è già arrivata, e ha troppo pochi titoli per stare nella pagina.</summary>
    public bool IsThin(Shelf s) => _rows.TryGetValue(s.Id, out var row) && row.IsCompletedSuccessfully && row.Result.Count < s.Least;

    /// <summary>
    /// Tutti i titoli di una libreria o di un genere, una pagina dopo l'altra: i primi si vedono subito. Se sono già quelli non fa
    /// nulla; <paramref name="retry"/> per riprovare quando l'ultima volta non è arrivato niente.
    /// </summary>
    public async void LoadGrid(Shelf s, ListSort sort, bool retry = false)
    {
        if (Open is { } o && o.Id == s.Id && o.Sort == sort && (!retry || o.Loading || o.Titles.Count > 0)) return;
        var g = Open = new Grid(s.Id, sort);
        var (by, order) = s.Ids != null ? ("PremiereDate,SortName", "Ascending") : sort switch
        {
            ListSort.Recent => ("DateCreated,SortName", "Descending"),
            ListSort.NameDesc => ("SortName", "Descending"),
            ListSort.Year => ("ProductionYear,SortName", "Descending"),
            ListSort.Rating => ("CommunityRating,SortName", "Descending"),
            _ => ("SortName", "Ascending"),
        };
        try
        {
            while (true)
            {
                var page = await List("/Items", $"{Card}&{s.Filter}&sortBy={by}&sortOrder={order}&startIndex={g.Titles.Count}&limit={PageSize}", ToTitle);
                if (Open != g) return;
                g.Titles = [.. g.Titles, .. page];
                g.Loading = page.Count == PageSize;
                changed();
                if (!g.Loading) return;
            }
        }
        catch (JellyfinException ex)
        {
            if (Open != g) return;
            Error = ex.Message;
            g.Loading = false;
            changed();
        }
    }

    public async Task<IReadOnlyList<Title>> Search(string q, string types)
    {
        try { return await List("/Items", $"{Card}&recursive=true&searchTerm={Uri.EscapeDataString(q)}&includeItemTypes={types}&limit=40", ToTitle); }
        catch (JellyfinException) { return []; }
    }

    // ---------- Un titolo ----------

    private readonly Dictionary<string, IReadOnlyList<Title>> _similar = [];
    public IReadOnlyList<Title> SimilarTo(string key) => _similar.GetValueOrDefault(key) ?? [];

    private async void LoadSimilar(string key)
    {
        if (!_similar.TryAdd(key, [])) return;
        try
        {
            _similar[key] = await List($"/Items/{Guid(key)}/Similar", $"{Card}&limit=24", ToTitle);
            changed();
        }
        catch (JellyfinException) { _similar.Remove(key); }
    }

    private static string? People(JsonElement i, string type) => Join(i.List("People").Where(p => p.Str("Type") == type).Take(12).Select(p => p.Str("Name")));
    private static string? Genres(JsonElement i) => Join(i.List("Genres").Select(g => g.GetString()));
    private static string? Join(IEnumerable<string?> names) => string.Join(", ", names) is { Length: > 0 } s ? s : null;

    public async Task<VodInfo> MovieInfo(Movie m)
    {
        LoadSimilar(m.Key);
        var i = await Get($"/Items/{Guid(m.Key)}");
        ToTitle(i);
        var min = (int)Math.Round(Ms(i, "RunTimeTicks") / 60_000.0);
        var source = i.List("MediaSources").FirstOrDefault();
        var streams = source.List("MediaStreams").ToList();
        var audio = streams.Where(s => s.Str("Type") == "Audio").ToList();
        var voice = audio.FirstOrDefault(s => s.Int("Index") == source.Int("DefaultAudioStreamIndex", -1), audio.FirstOrDefault());
        var video = streams.FirstOrDefault(s => s.Str("Type") == "Video");
        return new VodInfo
        {
            Plot = i.Str("Overview"), Genre = Genres(i), Year = m.Data.Year, Duration = min <= 0 ? null : min >= 60 ? $"{min / 60} h {min % 60} min" : $"{min} min",
            Director = People(i, "Director"), Cast = People(i, "Actor"),
            Tech = video.ValueKind != JsonValueKind.Object ? null : new VodTech
            {
                Width = video.Int("Width"), Height = video.Int("Height"), VideoCodec = video.Str("Codec"), AudioCodec = voice.Str("Codec"), AudioChannels = voice.Int("Channels"),
                AudioLanguage = voice.Str("Language"), BitrateKbps = source.Int("Bitrate") / 1000, Container = source.Str("Container"),
            },
        };
    }

    public async Task<SeriesInfo> SeriesInfo(Series s)
    {
        LoadSimilar(s.Key);
        var details = Get($"/Items/{Guid(s.Key)}");
        var episodes = List($"/Shows/{Guid(s.Key)}/Episodes", "fields=Overview,DateCreated&enableImageTypes=Primary&imageTypeLimit=1", i => i);
        await Task.WhenAll(details, episodes);
        var i = details.Result;
        ToTitle(i);
        // Senza quelli che devono ancora uscire; gli speciali (stagione 0) dopo tutto il resto.
        var items = episodes.Result.Where(e => e.Str("LocationType") != "Virtual").ToList();
        // A che punto è la serie: l'ultimo episodio aperto, qui o su un altro dispositivo.
        var last = items.Where(e => e.Obj("UserData") is { } u && (u.Yes("Played") || u.Num("PlaybackPositionTicks") > 0))
            .Select(e => (Id: e.Str("Id"), At: Date(e.Obj("UserData")?.Str("LastPlayedDate")))).OrderBy(e => e.At).LastOrDefault();
        if (last.Id != null) positions.SetLastEpisode(s.SeriesId, $"j:{last.Id}", last.At);
        return new SeriesInfo
        {
            Plot = i.Str("Overview"), Genre = Genres(i), Year = s.Data.Year, Cast = People(i, "Actor"),
            Episodes = items.Select(e => ToEpisode(e, s.SeriesId)).OrderBy(e => TextHelpers.SeasonOrder(e.Season)).ThenBy(e => e.Number).ToList(),
        };
    }

    /// <summary>
    /// Un film o un episodio da riprodurre, il file com'è: libVLC legge tutto. Le tracce da cui partire le sceglie Jellyfin dalle
    /// preferenze dell'utente: <paramref name="Audio"/> e <paramref name="Text"/> contano quelle dentro il file (-1 = nessuna),
    /// <paramref name="OutsideText"/> quelle in <paramref name="Outside"/>, i sottotitoli in un file a parte.
    /// </summary>
    public sealed record Source(string Url, string? Session, int Audio, int Text, int OutsideText, IReadOnlyList<(string Name, string Url)> Outside);

    public async Task<Source> GetSource(string key)
    {
        var id = Guid(key);
        var o = await Call(HttpMethod.Post, $"/Items/{id}/PlaybackInfo?userId={Account.UserId}", new JsonObject { ["UserId"] = Account.UserId });
        var m = o.List("MediaSources").FirstOrDefault();
        if (m.ValueKind != JsonValueKind.Object) throw new JellyfinException("Jellyfin non trova il file di questo titolo.");
        var source = m.Str("Id") ?? id;
        var access = _token.Length == 0 ? "" : $"ApiKey={_token}";
        var streams = m.List("MediaStreams").ToList();
        List<JsonElement> inside(string type) => streams.Where(s => s.Str("Type") == type && !s.Yes("IsExternal")).ToList();
        var outside = streams.Where(s => s.Str("Type") == "Subtitle" && s.Yes("IsExternal") && s.Yes("IsTextSubtitleStream")).ToList();
        var (audio, text) = (m.Int("DefaultAudioStreamIndex", -1), m.Int("DefaultSubtitleStreamIndex", -1));
        return new Source($"{Address}/Videos/{id}/stream?static=true&mediaSourceId={source}&{access}", o.Str("PlaySessionId"),
            inside("Audio").FindIndex(s => s.Int("Index") == audio), inside("Subtitle").FindIndex(s => s.Int("Index") == text), outside.FindIndex(s => s.Int("Index") == text),
            outside.Select(s => (s.Str("DisplayTitle") ?? s.Str("Title") ?? s.Str("Language") ?? "Sottotitoli", $"{Address}/Videos/{id}/{source}/Subtitles/{s.Int("Index")}/0/Stream.srt?{access}")).ToList());
    }

    // ---------- Quello che fa chi guarda ----------

    /// <summary>Le modifiche ai titoli di Jellyfin, nel formato di <see cref="PositionStore.Changed"/>: qui partono verso Jellyfin.</summary>
    public void OnChange(JsonObject op, Action<string> failed)
    {
        var key = (string?)op["key"] ?? "";
        var user = $"{Guid(key)}?userId={Account.UserId}";
        switch ((string?)op["op"])
        {
            // Va bene anche se non arriva: lo dice pure la fine della riproduzione.
            case "watched":
                if (_now?.Key == key) _now.Over = true;
                Write(() => Call(HttpMethod.Post, $"/UserPlayedItems/{user}"));
                break;
            case "myList":
                Write(() => Call((bool?)op["on"] == true ? HttpMethod.Post : HttpMethod.Delete, $"/UserFavoriteItems/{user}"), failed);
                Refresh(again: true);
                break;
            // Fuori da "Continua a guardare": per Jellyfin non è più iniziato.
            case "forgetPosition":
                Resume = Resume.Where(t => t.Key != key && !(t.Item is Series s && $"e:{positions.GetLastEpisode(s.SeriesId)?.EpisodeId}" == key)).ToList();
                Write(() => Call(HttpMethod.Delete, $"/UserPlayedItems/{user}"), failed);
                Refresh(again: true);
                break;
        }
    }

    /// <summary>Quello che Jellyfin sa in riproduzione qui: lo mostra ai suoi utenti e ne tiene la posizione.</summary>
    private sealed class Now(string key, string? session, long ms)
    {
        public string Key { get; } = key;
        public string? Session { get; } = session;
        public long Ms { get; set; } = ms;
        public long Duration { get; set; }
        public bool Over { get; set; }
    }
    private Now? _now;

    private Task Report(string what, Now n, bool paused = false) => Call(HttpMethod.Post, $"/Sessions/Playing{what}", new JsonObject
    {
        ["ItemId"] = Guid(n.Key), ["PositionTicks"] = (what == "/Stopped" && n.Over && n.Duration > 0 ? n.Duration : n.Ms) * 10_000, ["CanSeek"] = true,
        ["IsPaused"] = paused, ["PlayMethod"] = "DirectPlay", ["PlaySessionId"] = n.Session,
    });

    public void Started(string key, string? session, long ms) { var n = _now = new Now(key, session, ms); Write(() => Report("", n)); }

    public void Progressed(string key, long ms, long duration, bool paused)
    {
        // Finché il video non è pronto la posizione è zero: cancellerebbe quella da cui si riprende.
        if (_now is not { } n || n.Key != key || duration <= 0) return;
        (n.Ms, n.Duration) = (ms, duration);
        Write(() => Report("/Progress", n, paused));
    }

    public void Stopped()
    {
        if (_now is not { } n) return;
        _now = null;
        Write(() => Report("/Stopped", n));
        Refresh(again: true);
    }

    /// <summary>Il programma si chiude: si aspetta un attimo che Jellyfin lo sappia, fuori dal thread della grafica che è fermo qui.</summary>
    public void StoppedNow()
    {
        if (_now is not { } n) return;
        _now = null;
        try { Task.Run(() => Report("/Stopped", n)).Wait(TimeSpan.FromSeconds(2)); }
        catch (AggregateException) { }
    }
}
