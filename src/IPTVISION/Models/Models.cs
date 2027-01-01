using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using IPTVISION.Services;

namespace IPTVISION.Models;

public enum LibraryMode { Live, Movies, Series }

public sealed record Category(string Id, string Name);

/// <summary>Dati grezzi di un canale, serializzati nella cache su disco.</summary>
public sealed class ChannelData
{
    public int StreamId { get; set; }
    public int Num { get; set; }
    public string Name { get; set; } = "";
    public string? Logo { get; set; }
    public string? CategoryId { get; set; }
    public string? EpgId { get; set; }
}

/// <summary>Dati grezzi di un film (get_vod_streams).</summary>
public sealed class VodData
{
    public int StreamId { get; set; }
    public string Name { get; set; } = "";
    public string? Poster { get; set; }
    public string? CategoryId { get; set; }
    public string? Extension { get; set; }
    public string? Year { get; set; }
    public double Rating { get; set; }
    public long Added { get; set; }
    /// <summary>L'id su Jellyfin, per i titoli che vengono da lì (<see cref="Services.Jellyfin"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? Jellyfin { get; init; }
}

/// <summary>Dati grezzi di una serie (get_series).</summary>
public sealed class SeriesData
{
    public int SeriesId { get; set; }
    public string Name { get; set; } = "";
    public string? Cover { get; set; }
    public string? CategoryId { get; set; }
    public string? Year { get; set; }
    public double Rating { get; set; }
    public string? Plot { get; set; }
    public string? Genre { get; set; }
    /// <summary>L'id su Jellyfin, per le serie che vengono da lì (<see cref="Services.Jellyfin"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? Jellyfin { get; init; }
}

public sealed record Programme(DateTimeOffset Start, DateTimeOffset Stop, string Title, string? Description)
{
    public string TimeRange => $"{Start.ToLocalTime():HH\\:mm} – {Stop.ToLocalTime():HH\\:mm}";

    public double ProgressAt(DateTimeOffset now)
    {
        var total = (Stop - Start).TotalSeconds;
        if (total <= 0) return 0;
        return Math.Clamp((now - Start).TotalSeconds / total, 0, 1);
    }
}

public sealed class AuthInfo
{
    public string? Status { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
    public int MaxConnections { get; init; }
    public IReadOnlyList<string> OutputFormats { get; init; } = [];
}

/// <summary>Dettagli di un film (get_vod_info), caricati quando parte la riproduzione.</summary>
public sealed class VodInfo
{
    public string? Plot { get; init; }
    public string? Genre { get; init; }
    public string? Year { get; init; }
    public string? Duration { get; init; }
    public string? Director { get; init; }
    public string? Cast { get; init; }
    public VodTech? Tech { get; init; }
}

/// <summary>Dati tecnici del file di un film (get_vod_info): servono a capire cosa cambia tra le versioni dello stesso titolo.</summary>
public sealed class VodTech
{
    public int Width { get; init; }
    public int Height { get; init; }
    public string? VideoCodec { get; init; }
    public string? AudioCodec { get; init; }
    public int AudioChannels { get; init; }
    public string? AudioLanguage { get; init; }
    public int BitrateKbps { get; init; }
    public string? Container { get; init; }

    public string? Resolution => Height >= 2000 || Width >= 3800 ? "4K"
        : Height >= 1400 || Width >= 2500 ? "1440p"
        : Height >= 1000 || Width >= 1900 ? "1080p"
        : Height >= 700 || Width >= 1260 ? "720p"
        : Height > 0 ? $"{Height}p" : null;

    /// <summary>"HEVC", "Dolby Digital Plus 5.1 ENG", "18,5 Mbit/s", "MKV": ciò che non è già nella risoluzione.</summary>
    public IEnumerable<string> Details
    {
        get
        {
            if (VideoCodec != null) yield return VideoCodec.ToLowerInvariant() switch
            {
                "h264" or "avc" or "avc1" => "H.264",
                "hevc" or "h265" => "HEVC",
                "av1" => "AV1",
                "vp9" => "VP9",
                "mpeg2video" => "MPEG-2",
                "mpeg4" => "MPEG-4",
                var c => c.ToUpperInvariant(),
            };
            var audio = new List<string>();
            if (AudioCodec != null) audio.Add(AudioCodec.ToLowerInvariant() switch
            {
                "aac" => "AAC",
                "ac3" => "Dolby Digital",
                "eac3" => "Dolby Digital Plus",
                "truehd" => "Dolby TrueHD",
                "dts" => "DTS",
                "mp3" => "MP3",
                "opus" => "Opus",
                "flac" => "FLAC",
                var c => c.ToUpperInvariant(),
            });
            if (AudioChannels > 0) audio.Add(AudioChannels switch { 1 => "mono", 2 => "stereo", 6 => "5.1", 8 => "7.1", var n => $"{n} canali" });
            if (AudioLanguage != null && !AudioLanguage.Equals("und", StringComparison.OrdinalIgnoreCase)) audio.Add(AudioLanguage.ToUpperInvariant());
            if (audio.Count > 0) yield return string.Join(' ', audio);
            if (BitrateKbps > 0) yield return (BitrateKbps / 1000.0).ToString("0.0", CultureInfo.GetCultureInfo("it-IT")) + " Mbit/s";
            if (Container != null) yield return Container.ToUpperInvariant();
        }
    }

    public bool IsEmpty => Resolution == null && !Details.Any();

    private static readonly HashSet<string> ResolutionTags = ["4K", "UHD", "2160P", "FHD", "1080P", "HD", "720P", "SD", "480P"];

    /// <summary>Qualità di una versione: risoluzione del file, più le sigle del nome che non dicono la stessa cosa (HDR…).</summary>
    public static string? QualityLabel(string name, VodTech? tech)
    {
        var res = tech?.Resolution;
        var tags = (TextHelpers.QualityOf(name) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => res == null || !ResolutionTags.Contains(t));
        var all = (res != null ? new[] { res } : []).Concat(tags).Distinct().ToArray();
        return all.Length == 0 ? null : string.Join(' ', all);
    }
}

/// <summary>Dettagli di una serie con tutti gli episodi (get_series_info).</summary>
public sealed class SeriesInfo
{
    public string? Plot { get; init; }
    public string? Genre { get; init; }
    public string? Year { get; init; }
    public string? Cast { get; init; }
    public List<Episode> Episodes { get; init; } = [];
}

public sealed partial class CategoryItem : ObservableObject
{
    public const string AllId = "__all";
    public const string FavoritesId = "__fav";
    public const string ContinueId = "__continue";
    public const string MyListId = "__mylist";
    /// <summary>Una playlist di canali si sfoglia come una categoria: questo e il suo id.</summary>
    public const string PlaylistPrefix = "pl:";

    public CategoryItem(string id, string name) { Id = id; Name = name; }

    public string Id { get; }
    public string Name { get; }
    public bool IsFavorites => Id == FavoritesId;
    public bool IsContinue => Id == ContinueId;
    public bool IsMyList => Id == MyListId;

    [ObservableProperty] private int _count;

    public string Glyph => Id switch
    {
        FavoritesId => "",
        ContinueId => "",
        AllId => "",
        _ => "",
    };
}

public sealed partial class SeasonItem(int number, string name, int count) : ObservableObject
{
    public int Number { get; } = number;
    public string Name { get; } = name;
    public int Count { get; } = count;

    [ObservableProperty] private bool _isActive;
}

/// <summary>Intestazione di gruppo nei risultati di ricerca ("Canali", "Film", "Serie TV").</summary>
public sealed record SearchHeader(string Title, int Count);

/// <summary>Un risultato della ricerca unica: canale, film o serie.</summary>
/// <summary>Una categoria trovata dalla ricerca: aprendola si va alla sezione con quella categoria.</summary>
public sealed record CategoryHit(LibraryMode Mode, string Id, string Name, int Count);

public sealed partial class SearchHit(object item, string kind, string title, string? subtitle) : ObservableObject
{
    public object Item { get; } = item;
    public string Kind { get; } = kind;
    public string Title { get; } = title;
    public string? Subtitle { get; } = subtitle;
    public string Initials => TextHelpers.Initials(Title);
    public bool IsPoster => Item is ArtworkItem;
}

public static class TextHelpers
{
    /// <summary>La stagione 0 sono gli speciali, e stanno dopo tutte le altre.</summary>
    public static string SeasonName(int n) => n == 0 ? "Speciali" : $"Stagione {n}";
    public static int SeasonOrder(int n) => n == 0 ? int.MaxValue : n;

    /// <summary>Quanto prima della fine compare "Prossimo episodio": 3 minuti, meno negli episodi brevi (22 minuti: circa un minuto e mezzo).</summary>
    public static long CreditsMs(long durationMs) => Math.Min(180_000, durationMs * 7 / 100);

    /// <summary>Molti provider tagliano le trame ("…"): vince la prima intera, o la più lunga se sono tutte tagliate.</summary>
    public static string? FullPlot(params string?[] plots)
    {
        var all = plots.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
        return all.Find(p => !Regex.IsMatch(p, @"(…|\.{3})[\s""»”)\]]*$")) ?? all.MaxBy(p => p.Length);
    }

    public static string Normalize(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            else if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
        }
        return sb.ToString().Trim();
    }

    public static string Initials(string name)
    {
        var parts = name.Split([' ', '-', '_', '|', ':'], StringSplitOptions.RemoveEmptyEntries)
                        .Where(p => p.Any(char.IsLetterOrDigit)).ToArray();
        if (parts.Length == 0) return "TV";
        if (parts.Length == 1) return new string(parts[0].Where(char.IsLetterOrDigit).Take(2).ToArray()).ToUpperInvariant();
        return string.Concat(parts.Take(2).Select(p => char.ToUpperInvariant(p.First(char.IsLetterOrDigit))));
    }

    public static string FormatTime(long ms)
    {
        if (ms < 0) ms = 0;
        var t = TimeSpan.FromMilliseconds(ms);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    public static string JoinMeta(params string?[] parts) =>
        string.Join("  ·  ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    // Sigle di qualità, codifica e lingua che i pannelli aggiungono al titolo ("Film (2020) FHD", "Film 4K HDR").
    private static readonly HashSet<string> QualityTags = new(StringComparer.Ordinal)
    {
        "4k", "uhd", "2160p", "fhd", "1080p", "1080i", "hd", "720p", "sd", "576p", "480p",
        "hdr", "hdr10", "dv", "hevc", "h265", "x265", "h264", "x264", "10bit",
        "3d", "ita", "eng", "subita", "multisub", "bluray", "bdrip", "webdl", "webrip", "dvdrip",
    };

    private static readonly System.Text.RegularExpressions.Regex LangPrefix =
        new(@"^\s*[\[\(|]?\s*[A-Z]{2,3}\s*[\]\)|:\-]\s*", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Chiave per riconoscere lo stesso titolo pubblicato più volte: nome senza sigle di qualità,
    /// senza prefisso di lingua ("IT | ") e senza accenti o punteggiatura.
    /// </summary>
    public static string VariantKey(string name) => VariantKeys.GetOrAdd(name, BuildVariantKey);

    // Una volta sola per nome: con migliaia di titoli rifarla a ogni clic bloccava la finestra.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> VariantKeys = new();

    private static string BuildVariantKey(string name)
    {
        var words = Normalize(LangPrefix.Replace(name, "")).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !QualityTags.Contains(w)).ToArray();
        return words.Length == 0 ? Normalize(name) : string.Join(' ', words);
    }

    // Solo le sigle di qualità video: lingua e audio diversi restano canali separati.
    private static readonly HashSet<string> ChannelQualityTags = new(StringComparer.Ordinal)
    {
        "4k", "uhd", "2160p", "fhd", "full", "1080p", "1080i", "hd", "720p", "sd", "576p", "576i", "480p",
        "hdr", "hevc", "h265", "h264", "50fps", "60fps", "hq", "lq",
    };

    /// <summary>Chiave per riconoscere lo stesso canale in qualità diverse: nome normalizzato senza sigle di qualità.</summary>
    public static string ChannelKey(string name)
    {
        var n = Normalize(name);
        var words = n.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !ChannelQualityTags.Contains(w)).ToArray();
        return words.Length == 0 ? n : string.Join(' ', words);
    }

    /// <summary>Qualità dal nome, per provare prima la migliore: 4K 4, FHD 3, HD 2, senza sigla 1, SD 0.</summary>
    public static int QualityRank(string name)
    {
        var words = Normalize(name).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Has(params string[] tags) => words.Any(tags.Contains);
        return Has("4k", "uhd", "2160p") ? 4 : Has("fhd", "full", "1080p", "1080i") ? 3 : Has("hd", "720p") ? 2
            : Has("sd", "576p", "576i", "480p") ? 0 : 1;
    }

    /// <summary>Mb/s che serve a ogni qualità per non bloccarsi, per QualityRank: SD, senza sigla, HD, FHD, 4K.</summary>
    private static readonly int[] QualityMbps = [2, 4, 5, 9, 25];
    public static readonly string[] QualityLabels = ["SD", "qualità standard", "HD", "FHD", "4K"];

    /// <summary>La versione da cui partire con <paramref name="mbps"/> di velocità: la qualità migliore che regge, se no la più bassa.</summary>
    public static int PickBySpeed(IReadOnlyList<int> ranks, double mbps)
    {
        int pick = -1, low = 0;
        for (var i = 0; i < ranks.Count; i++)
        {
            if (QualityMbps[ranks[i]] <= mbps && (pick < 0 || ranks[i] > ranks[pick])) pick = i;
            if (ranks[i] < ranks[low]) low = i;
        }
        return pick >= 0 ? pick : low;
    }

    /// <summary>La versione nella qualità scelta: quella, se no la migliore tra le più basse, se no la più bassa.</summary>
    public static int PickByRank(IReadOnlyList<int> ranks, int rank) => PickBySpeed(ranks, QualityMbps[rank]);

    /// <summary>Le qualità tra cui scegliere nel player: indice in <paramref name="ranks"/> e nome, dalla migliore, una per qualità.</summary>
    public static IReadOnlyList<(int Index, string Label)> QualityChoices(IReadOnlyList<int> ranks) =>
        Enumerable.Range(0, ranks.Count).DistinctBy(i => ranks[i]).OrderByDescending(i => ranks[i])
            .Select(i => (i, char.ToUpperInvariant(QualityLabels[ranks[i]][0]) + QualityLabels[ranks[i]][1..])).ToList();

    /// <summary>"Rai 1 FHD" → "Rai 1": il nome da mostrare per un canale raggruppato.</summary>
    public static string WithoutQuality(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => { var n = Normalize(w); return n.Length == 0 || !ChannelQualityTags.Contains(n); });
        var s = string.Join(' ', words).Trim().TrimEnd('|', '-', ':', '(', '[', ' ');
        return s.Length == 0 ? name : s;
    }

    /// <summary>Le sigle di qualità presenti nel titolo, per distinguere le versioni ("4K HDR", "FHD").</summary>
    public static string? QualityOf(string name)
    {
        var tags = Normalize(name).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(QualityTags.Contains).Distinct().Select(t => t.ToUpperInvariant()).ToArray();
        return tags.Length == 0 ? null : string.Join(' ', tags);
    }
}

public sealed partial class Channel : ObservableObject
{
    private ImageSource? _logo;
    private bool _logoRequested;

    /// <param name="name">Nome da mostrare, se diverso da quello del provider (canale raggruppato).</param>
    /// <param name="alternates">Le altre qualità dello stesso canale: si provano se il flusso si blocca.</param>
    public Channel(ChannelData data, string? name = null, IReadOnlyList<ChannelData>? alternates = null)
    {
        Data = data;
        Name = name ?? data.Name;
        Categories = new[] { data }.Concat(alternates ?? []).Select(d => d.CategoryId).ToHashSet();
        Alternates = alternates?.Select(a => a.StreamId).ToArray() ?? [];
        Ranks = new[] { data }.Concat(alternates ?? []).Select(d => TextHelpers.QualityRank(d.Name)).ToArray();
        EpgId = data.EpgId ?? alternates?.Select(a => a.EpgId).FirstOrDefault(e => e != null);
        SearchKey = TextHelpers.Normalize(Name);
        Initials = TextHelpers.Initials(Name);
    }

    public ChannelData Data { get; }
    public int StreamId => Data.StreamId;
    public int Num => Data.Num;
    public string Name { get; }
    public IReadOnlyList<int> Alternates { get; }
    /// <summary>QualityRank di ogni versione: prima questa, poi gli <see cref="Alternates"/>.</summary>
    public IReadOnlyList<int> Ranks { get; }
    public string? CategoryId => Data.CategoryId;
    /// <summary>Le categorie di tutte le sue versioni: nell'elenco unico possono essere più di una.</summary>
    public IReadOnlySet<string?> Categories { get; }
    public string? EpgId { get; }
    public string SearchKey { get; }
    public string Initials { get; }

    [ObservableProperty] private bool _isFavorite;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private bool _isGridSelected;
    [ObservableProperty] private string? _nowTitle;
    [ObservableProperty] private double _nowProgress;

    /// <summary>Il logo si scarica solo quando la riga diventa visibile (virtualizzazione).</summary>
    public ImageSource? Logo
    {
        get
        {
            if (!_logoRequested)
            {
                _logoRequested = true;
                LogoService.Instance.Request(Data.Logo, img => Logo = img);
            }
            return _logo;
        }
        set
        {
            if (SetProperty(ref _logo, value)) OnPropertyChanged(nameof(HasLogo));
        }
    }

    public bool HasLogo => _logo != null;

    public static string Normalize(string s) => TextHelpers.Normalize(s);
}

/// <summary>Elemento con locandina caricata in modo pigro (film, serie, episodi).</summary>
public abstract partial class ArtworkItem : ObservableObject
{
    private ImageSource? _art;
    private long _artRequestedAt = -1;

    protected abstract string? ArtUrl { get; }

    public ImageSource? Art
    {
        get
        {
            // senza locandina si riprova dopo 30 secondi, quando la tessera torna visibile (rete lenta o host saltato)
            if (_art == null && (_artRequestedAt < 0 || Environment.TickCount64 - _artRequestedAt > 30_000))
            {
                _artRequestedAt = Environment.TickCount64;
                LogoService.Instance.Request(ArtUrl, img => Art = img);
            }
            return _art;
        }
        set
        {
            if (SetProperty(ref _art, value)) OnPropertyChanged(nameof(HasArt));
        }
    }

    public bool HasArt => _art != null;

    /// <summary>0..1: quanto è stato visto. 1 = finito.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgress))]
    private double _progress;

    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private bool _isGridSelected;

    public bool HasProgress => Progress > 0 && Progress < 1;

    public abstract string ItemName { get; }
    /// <summary>Viene da Jellyfin, non dalla lista IPTV.</summary>
    public virtual bool OnJellyfin => false;

    /// <summary>
    /// Lo stesso titolo pubblicato più volte (per esempio in FHD e in 4K): nelle liste compare
    /// un solo elemento e al clic si sceglie la versione. Contiene anche questo elemento.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVariants), nameof(VariantsText))]
    private IReadOnlyList<ArtworkItem> _variants = [];

    public bool HasVariants => Variants.Count > 1;
    public string VariantsText => $"{Variants.Count} versioni";

    private string? _qualityFromFile;

    /// <summary>Qualità mostrata nella scelta della versione: dal file se il server la dà, altrimenti dal titolo.</summary>
    public string? Quality => _qualityFromFile ?? TextHelpers.QualityOf(ItemName);

    /// <summary>Dati tecnici e categoria della versione, nella scelta della versione.</summary>
    [ObservableProperty] private string? _variantDetails;

    public void SetVariantInfo(string? quality, string? details)
    {
        _qualityFromFile = quality;
        OnPropertyChanged(nameof(Quality));
        VariantDetails = details;
    }
}

public sealed class Movie : ArtworkItem
{
    public Movie(VodData data)
    {
        Data = data;
        SearchKey = TextHelpers.Normalize(data.Name);
        Initials = TextHelpers.Initials(data.Name);
        Meta = TextHelpers.JoinMeta(data.Year, data.Rating > 0 ? $"★ {data.Rating.ToString("0.0", CultureInfo.InvariantCulture)}" : null);
    }

    public VodData Data { get; }
    public int StreamId => Data.StreamId;
    public string Name => Data.Name;
    public string? CategoryId => Data.CategoryId;
    public string Extension => string.IsNullOrWhiteSpace(Data.Extension) ? "mp4" : Data.Extension!;
    public string SearchKey { get; }
    public string Initials { get; }
    public string Meta { get; }
    public string Key => Data.Jellyfin is { } id ? $"j:{id}" : $"m:{StreamId}";
    public override string ItemName => Name;
    public override bool OnJellyfin => Data.Jellyfin != null;
    protected override string? ArtUrl => Data.Poster;
}

public sealed class Series : ArtworkItem
{
    public Series(SeriesData data)
    {
        Data = data;
        SearchKey = TextHelpers.Normalize(data.Name);
        Initials = TextHelpers.Initials(data.Name);
        Meta = TextHelpers.JoinMeta(data.Year, data.Genre, data.Rating > 0 ? $"★ {data.Rating.ToString("0.0", CultureInfo.InvariantCulture)}" : null);
    }

    public SeriesData Data { get; }
    public int SeriesId => Data.SeriesId;
    public string Name => Data.Name;
    public string? CategoryId => Data.CategoryId;
    public string SearchKey { get; }
    public string Initials { get; }
    public string Meta { get; }
    public string Key => Data.Jellyfin is { } id ? $"j:{id}" : $"s:{SeriesId}";
    public override string ItemName => Name;
    public override bool OnJellyfin => Data.Jellyfin != null;
    protected override string? ArtUrl => Data.Cover;
}

public sealed partial class Episode : ArtworkItem
{
    public required string Id { get; init; }
    public required int SeriesId { get; init; }
    public int Season { get; init; }
    public int Number { get; init; }
    public string Title { get; init; } = "";
    public string Extension { get; init; } = "mp4";
    public int DurationSecs { get; init; }
    public string? Plot { get; init; }
    public string? Image { get; init; }
    /// <summary>Quando il provider l'ha aggiunto, in secondi Unix (0 = non si sa).</summary>
    public long Added { get; init; }

    public string Key => $"e:{Id}";
    public override string ItemName => DisplayTitle;
    public string Label => $"S{Season} E{Number}";
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? $"Episodio {Number}" : Title;
    public string DurationText => DurationSecs > 0 ? $"{Math.Max(1, (int)Math.Round(DurationSecs / 60.0))} min" : "";

    [ObservableProperty] private bool _isWatched;

    protected override string? ArtUrl => Image;
}
