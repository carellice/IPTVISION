using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using IPTVISION.Models;

namespace IPTVISION.Services;

/// <summary>
/// Ricorda dove si è arrivati in film ed episodi, quali sono stati visti
/// l'ultimo episodio aperto di ogni serie, la "Mia lista" e le playlist. Chiavi: "m:{id}" film, "e:{id}" episodi, "s:{id}" serie, "c:{id}" canali (solo nelle playlist).
/// I titoli di Jellyfin (<see cref="Jellyfin.Is"/>, serie con numero negativo) stanno in un archivio a parte e solo in memoria:
/// il loro posto è su Jellyfin, e qui non si salvano né vanno al server di casa.
/// </summary>
public sealed class PositionStore
{
    private const int MaxEntries = 600;
    public const string ChannelPrefix = "c:";
    /// <summary>"Da rivedere": film, serie ed episodi segnati a mano. Lo stesso id in ogni app, anche se le si cambia nome.</summary>
    public const string AgainId = "p-rivedere";
    private static readonly TimeSpan SaveEvery = TimeSpan.FromSeconds(15);

    public sealed record Entry(long PositionMs, long DurationMs, DateTimeOffset UpdatedAt);
    public sealed record LastEpisodeEntry(string EpisodeId, DateTimeOffset UpdatedAt);

    /// <summary>Una playlist fatta dall'utente. CreatedAt è l'ordine in cui si mostrano; Items è come la "Mia lista".</summary>
    public sealed record Playlist(string Name, DateTimeOffset CreatedAt, Dictionary<string, DateTimeOffset> Items);

    private sealed class FileModel
    {
        public Dictionary<string, Entry> Positions { get; set; } = [];
        public HashSet<string> Watched { get; set; } = [];
        /// <summary>Quando si è visto un film: per le serie c'è LastEpisode. Chi era già visto prima di questo non ce l'ha.</summary>
        public Dictionary<string, DateTimeOffset> WatchedAt { get; set; } = [];
        public Dictionary<int, LastEpisodeEntry> LastEpisode { get; set; } = [];
        /// <summary>La "Mia lista": film ("m:") e serie ("s:") con il momento in cui sono stati aggiunti.</summary>
        public Dictionary<string, DateTimeOffset> MyList { get; set; } = [];
        public Dictionary<string, Playlist> Playlists { get; set; } = [];
    }

    /// <summary>Ogni modifica, nel formato delle operazioni del server di casa (POST /api/ops).</summary>
    public event Action<JsonObject>? Changed;

    /// <summary>Null per <see cref="Jellyfin"/>, che non si salva.</summary>
    private readonly string? _file;
    /// <summary>I titoli di Jellyfin.</summary>
    public PositionStore? Jellyfin { get; }
    private FileModel _data;
    private bool _dirty;
    private DateTime _lastSave = DateTime.MinValue;

    private PositionStore(string? file, FileModel data)
    {
        _file = file;
        _data = data;
        if (file != null) Jellyfin = new PositionStore(null, new FileModel());
    }

    private PositionStore? Other(string key) => Services.Jellyfin.Is(key) ? Jellyfin : null;
    private PositionStore? Other(int seriesId) => seriesId < 0 ? Jellyfin : null;

    /// <summary>Solo per <see cref="Jellyfin"/>: a che punto è un titolo là.</summary>
    public void Remember(string key, long positionMs, long durationMs, DateTimeOffset at, bool seen, bool favorite)
    {
        if (positionMs > 0) _data.Positions[key] = new Entry(positionMs, durationMs, at); else _data.Positions.Remove(key);
        if (seen) _data.Watched.Add(key); else _data.Watched.Remove(key);
        if (favorite) _data.MyList[key] = at; else _data.MyList.Remove(key);
    }

    /// <summary>Solo per <see cref="Jellyfin"/>: un altro server, o nessuno.</summary>
    public void Clear() => _data = new FileModel();

    public static PositionStore Load()
    {
        var file = Path.Combine(AppPaths.Roaming, "positions.json");
        try
        {
            if (File.Exists(file))
                return new PositionStore(file, JsonSerializer.Deserialize<FileModel>(File.ReadAllText(file)) ?? new FileModel());
        }
        catch (Exception ex)
        {
            Log.Write("Posizioni di ripresa illeggibili", ex);
        }
        return new PositionStore(file, new FileModel());
    }

    /// <summary>Da dove riprendere (0 = dall'inizio). Non riprende i primi 30 s né gli ultimi 90 s.</summary>
    public long GetResumeMs(string key) => Other(key) is { } o ? o.GetResumeMs(key) :
        _data.Positions.TryGetValue(key, out var e) && e.PositionMs > 30_000 && (e.DurationMs <= 0 || e.DurationMs - e.PositionMs > 90_000)
            ? e.PositionMs
            : 0;

    public double GetProgress(string key)
    {
        if (Other(key) is { } o) return o.GetProgress(key);
        if (_data.Watched.Contains(key)) return 1;
        return _data.Positions.TryGetValue(key, out var e) && e.DurationMs > 0 ? Math.Clamp((double)e.PositionMs / e.DurationMs, 0, 0.99) : 0;
    }

    public bool IsWatched(string key) => Other(key)?.IsWatched(key) ?? _data.Watched.Contains(key);

    /// <summary>Quando si è visto il film (null se non si sa).</summary>
    public DateTimeOffset? GetWatchedAt(string key) => _data.Watched.Contains(key) && _data.WatchedAt.TryGetValue(key, out var at) ? at : null;

    public DateTimeOffset? GetUpdatedAt(string key) => Other(key) is { } o ? o.GetUpdatedAt(key) : _data.Positions.TryGetValue(key, out var e) ? e.UpdatedAt : null;

    /// <summary>Aggiorna la posizione. Restituisce true se il contenuto risulta finito: dai titoli di coda in poi.</summary>
    public bool Update(string key, long positionMs, long durationMs)
    {
        if (Other(key) is { } o) return o.Update(key, positionMs, durationMs);
        if (durationMs <= 0 || positionMs <= 0) return false;
        if (positionMs >= durationMs * 0.95 || durationMs - positionMs < Math.Max(90_000, TextHelpers.CreditsMs(durationMs)))
        {
            MarkWatched(key);
            return true;
        }
        if (positionMs < 30_000) return false;
        _data.Positions[key] = new Entry(positionMs, durationMs, DateTimeOffset.Now);
        _data.Watched.Remove(key);
        _dirty = true;
        Changed?.Invoke(new JsonObject { ["op"] = "position", ["key"] = key, ["p"] = positionMs, ["d"] = durationMs });
        return false;
    }

    public void MarkWatched(string key)
    {
        if (Other(key) is { } o) { o.MarkWatched(key); return; }
        _data.Positions.Remove(key);
        // Jellyfin segna una visione ogni volta che glielo si dice: una basta.
        if (_data.Watched.Add(key)) { _dirty = true; if (key.StartsWith("m:")) _data.WatchedAt[key] = DateTimeOffset.Now; } else if (_file == null) return;
        Changed?.Invoke(new JsonObject { ["op"] = "watched", ["key"] = key });
    }

    /// <summary>Non più visto, e da capo. Al server di casa vanno due operazioni che conoscono anche quelli di prima.</summary>
    public void Unwatch(string key)
    {
        if (Other(key) is { } o) { o.Unwatch(key); return; }
        if (!(_data.Watched.Remove(key) | _data.Positions.Remove(key))) return;
        _dirty = true;
        Changed?.Invoke(new JsonObject { ["op"] = "position", ["key"] = key, ["p"] = 0, ["d"] = 0 });
        Changed?.Invoke(new JsonObject { ["op"] = "forgetPosition", ["key"] = key });
    }

    /// <summary>Tutti gli episodi di una serie, visti o da vedere: a Jellyfin basta dirlo della serie.</summary>
    public void SetWatched(string series, IReadOnlyList<string> keys, bool on)
    {
        if (Other(series) is { } o) { o.SetWatched(series, keys, on); return; }
        if (_file != null)
        {
            foreach (var k in keys) if (!on) Unwatch(k); else if (!IsWatched(k)) MarkWatched(k);
            return;
        }
        foreach (var k in keys)
        {
            _data.Positions.Remove(k);
            if (on) _data.Watched.Add(k); else _data.Watched.Remove(k);
        }
        Changed?.Invoke(new JsonObject { ["op"] = on ? "watched" : "forgetPosition", ["key"] = series });
    }

    /// <summary>Un episodio già visto torna da vedere, dall'inizio.</summary>
    public void Restart(string key, long durationMs)
    {
        if (Other(key) is { } o) { o.Restart(key, durationMs); return; }
        _data.Positions[key] = new Entry(0, durationMs, DateTimeOffset.Now);
        _data.Watched.Remove(key);
        _dirty = true;
        Changed?.Invoke(new JsonObject { ["op"] = "position", ["key"] = key, ["p"] = 0, ["d"] = durationMs });
    }

    /// <param name="at">Solo se l'episodio non si apre adesso: la serie torna al momento in cui è uscito.</param>
    public void SetLastEpisode(int seriesId, string episodeId, DateTimeOffset? at = null)
    {
        if (Other(seriesId) is { } o) { o.SetLastEpisode(seriesId, episodeId, at); return; }
        _data.LastEpisode[seriesId] = new LastEpisodeEntry(episodeId, at ?? DateTimeOffset.Now);
        _dirty = true;
        var op = new JsonObject { ["op"] = "lastEpisode", ["seriesId"] = seriesId, ["id"] = episodeId };
        if (at is { } u) op["u"] = u.ToUnixTimeMilliseconds();
        Changed?.Invoke(op);
    }

    public LastEpisodeEntry? GetLastEpisode(int seriesId) => Other(seriesId) is { } o ? o.GetLastEpisode(seriesId) : _data.LastEpisode.GetValueOrDefault(seriesId);

    /// <summary>Toglie un film da "Continua a guardare": dimentica il punto raggiunto.</summary>
    public void ForgetPosition(string key)
    {
        if (Other(key) is { } o) { o.ForgetPosition(key); return; }
        _dirty |= _data.Positions.Remove(key);
        Changed?.Invoke(new JsonObject { ["op"] = "forgetPosition", ["key"] = key });
    }

    /// <summary>Toglie una serie da "Continua a guardare". Gli episodi restano segnati come visti.</summary>
    public void ForgetSeries(int seriesId)
    {
        if (Other(seriesId) is { } o) { o.ForgetSeries(seriesId); return; }
        _dirty |= _data.LastEpisode.Remove(seriesId);
        Changed?.Invoke(new JsonObject { ["op"] = "forgetSeries", ["seriesId"] = seriesId });
    }

    public bool InMyList(string key) => Other(key)?.InMyList(key) ?? _data.MyList.ContainsKey(key);

    /// <summary>Quando il titolo è entrato nella "Mia lista" (null se non c'è).</summary>
    public DateTimeOffset? MyListAddedAt(string key) => _data.MyList.TryGetValue(key, out var u) ? u : null;

    public void SetMyList(string key, bool on)
    {
        if (Other(key) is { } o) { o.SetMyList(key, on); return; }
        var changed = on ? _data.MyList.TryAdd(key, DateTimeOffset.Now) : _data.MyList.Remove(key);
        if (!changed) return;
        _dirty = true;
        Changed?.Invoke(new JsonObject { ["op"] = "myList", ["key"] = key, ["on"] = on });
    }

    /// <summary>Le playlist col loro id, nell'ordine in cui sono state fatte.</summary>
    public IEnumerable<KeyValuePair<string, Playlist>> Playlists => _data.Playlists.OrderBy(p => p.Value.CreatedAt);

    public Playlist? GetPlaylist(string id) => _data.Playlists.GetValueOrDefault(id);

    /// <summary>Crea la playlist, o le cambia nome.</summary>
    public void SetPlaylist(string id, string name)
    {
        _data.Playlists[id] = GetPlaylist(id) is { } p ? p with { Name = name } : new Playlist(name, DateTimeOffset.Now, []);
        _dirty = true;
        Changed?.Invoke(new JsonObject { ["op"] = "playlist", ["id"] = id, ["name"] = name });
    }

    public void DeletePlaylist(string id)
    {
        if (!_data.Playlists.Remove(id)) return;
        _dirty = true;
        Changed?.Invoke(new JsonObject { ["op"] = "playlistDelete", ["id"] = id });
    }

    public void SetPlaylistItem(string id, string key, bool on)
    {
        if (GetPlaylist(id) is not { } p || !(on ? p.Items.TryAdd(key, DateTimeOffset.Now) : p.Items.Remove(key))) return;
        _dirty = true;
        Changed?.Invoke(new JsonObject { ["op"] = "playlistItem", ["id"] = id, ["key"] = key, ["on"] = on });
    }

    /// <summary>Tutto il contenuto nel formato di positions.json delle app Android e TV (e del server di casa).</summary>
    public JsonObject ToServerJson()
    {
        var positions = new JsonObject();
        foreach (var (k, e) in _data.Positions)
            positions[k] = new JsonObject { ["p"] = e.PositionMs, ["d"] = e.DurationMs, ["u"] = e.UpdatedAt.ToUnixTimeMilliseconds() };
        var last = new JsonObject();
        foreach (var (k, e) in _data.LastEpisode)
            last[k.ToString()] = new JsonObject { ["id"] = e.EpisodeId, ["u"] = e.UpdatedAt.ToUnixTimeMilliseconds() };
        static JsonObject Times(IEnumerable<KeyValuePair<string, DateTimeOffset>> items) => new(items.Select(i => KeyValuePair.Create(i.Key, (JsonNode?)i.Value.ToUnixTimeMilliseconds())));
        return new JsonObject
        {
            ["positions"] = positions,
            ["watched"] = new JsonArray(_data.Watched.Select(w => (JsonNode)w).ToArray()),
            ["watchedAt"] = Times(_data.WatchedAt.Where(w => _data.Watched.Contains(w.Key))),
            ["lastEpisode"] = last,
            ["myList"] = Times(_data.MyList),
            ["playlists"] = new JsonObject(_data.Playlists.Select(p => KeyValuePair.Create(p.Key, (JsonNode?)new JsonObject { ["name"] = p.Value.Name, ["u"] = p.Value.CreatedAt.ToUnixTimeMilliseconds(), ["items"] = Times(p.Value.Items) }))),
        };
    }

    /// <summary>Sostituisce tutto con i dati del server di casa (stesso formato di <see cref="ToServerJson"/>).</summary>
    public void ReplaceWith(JsonObject o)
    {
        var data = new FileModel();
        if (o["positions"] is JsonObject ps)
            foreach (var (k, v) in ps)
                if (v is JsonObject e)
                    data.Positions[k] = new Entry((long?)e["p"] ?? 0, (long?)e["d"] ?? 0, DateTimeOffset.FromUnixTimeMilliseconds((long?)e["u"] ?? 0));
        if (o["watched"] is JsonArray w)
            foreach (var k in w) if ((string?)k is { } key) data.Watched.Add(key);
        if (o["lastEpisode"] is JsonObject le)
            foreach (var (k, v) in le)
                if (int.TryParse(k, out var id) && v is JsonObject e && (string?)e["id"] is { } ep)
                    data.LastEpisode[id] = new LastEpisodeEntry(ep, DateTimeOffset.FromUnixTimeMilliseconds((long?)e["u"] ?? 0));
        static Dictionary<string, DateTimeOffset> Times(JsonNode? n) => (n as JsonObject)?.ToDictionary(i => i.Key, i => DateTimeOffset.FromUnixTimeMilliseconds((long?)i.Value ?? 0)) ?? [];
        data.MyList = Times(o["myList"]);
        // Un server di casa di prima non le manda: restano le date che ci sono.
        data.WatchedAt = o["watchedAt"] is { } at ? Times(at) : _data.WatchedAt;
        // Un server di casa di prima delle playlist non le manda: restano quelle che ci sono.
        data.Playlists = (o["playlists"] as JsonObject)?.ToDictionary(p => p.Key, p => new Playlist((string?)p.Value!["name"] ?? "", DateTimeOffset.FromUnixTimeMilliseconds((long?)p.Value["u"] ?? 0), Times(p.Value["items"]))) ?? _data.Playlists;
        _data = data;
        _dirty = true;
        Save(force: true);
    }

    public void Save(bool force = false)
    {
        if (!_dirty || _file == null) return;
        if (!force && DateTime.UtcNow - _lastSave < SaveEvery) return;
        try
        {
            if (_data.Positions.Count > MaxEntries)
                foreach (var old in _data.Positions.OrderBy(p => p.Value.UpdatedAt).Take(_data.Positions.Count - MaxEntries).Select(p => p.Key).ToList())
                    _data.Positions.Remove(old);
            AppPaths.WriteAllTextAtomic(_file, JsonSerializer.Serialize(_data));
            _dirty = false;
            _lastSave = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            Log.Write("Salvataggio posizioni fallito", ex);
        }
    }
}
