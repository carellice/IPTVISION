using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using IPTVISION.Models;
using IPTVISION.Services;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

/// <summary>Una riga: titoli o canali, e in fondo "Vedi tutto". I contenuti si leggono solo quando si arriva lì.</summary>
internal sealed class Shelf(string id, string title, Func<IReadOnlyList<object>> load, Action? all = null)
{
    private IReadOnlyList<object>? _items;
    public string Id { get; } = id;
    public string Title { get; } = title;
    public Action? All { get; } = all;
    public IReadOnlyList<object> Items => _items ??= All == null ? load() : [.. load(), SeeAll.One];
}

/// <summary>
/// Home, Serie, Film, Canali, Jellyfin e Il mio D Vision: righe a passo fisso. ▲▼ spostano la pagina, ◀▶ la riga, il riquadro resta fermo.
/// La prima posizione è del titolo grande (non in Il mio D Vision).
/// </summary>
internal sealed class TvShelves : TvPage
{
    /// <summary>Il titolo grande di ogni pagina: scelto una volta, cambia alla prossima apertura dell'app.</summary>
    private static readonly Dictionary<Section, string> Picks = [];

    private readonly Section _s;
    private readonly string _key;
    private readonly int _first;
    private readonly Border _glow = new() { IsHitTestVisible = false };
    private readonly Dictionary<int, FrameworkElement> _rows = [];
    private readonly Spring _pos;
    private object? _hero;
    private List<Shelf> _shelves = [];
    private HashSet<string> _fresh = [];
    private List<string> _rank = [];
    private bool _info;
    /// <summary>"Cerca tra i visti", sopra la prima riga.</summary>
    private Choice? _find;
    private bool _finding;

    public TvShelves(TvView v, Section s) : base(v)
    {
        (_s, _key, _first) = (s, s.ToString(), s is Section.MyList or Section.Seen ? 0 : 1);
        _pos = new Spring(0, Place);
        Refresh();
    }

    // ---------- Contenuti ----------

    public override void Refresh()
    {
        string? empty = null;
        var loading = false;
        switch (_s)
        {
            case Section.Live: Live(ref loading, ref empty); break;
            case Section.Seen: Past(ref loading, ref empty); break;
            case Section.MyList: Mine(ref loading, ref empty); break;
            case Section.Jellyfin: Library(ref loading, ref empty); break;
            default: Titles(ref loading, ref empty); break;
        }
        Children.Clear();
        _rows.Clear();
        if (_first > 0)
        {
            (_glow.Width, _glow.Height, _glow.Background) = (Tv.W, Tv.H, Nx.Linear(180, Tv.W, Tv.H, ("#6F5518", 0), ("#3A2F14", .5), ("#0B0A08", 1)));
            Children.Add(_glow);
        }
        if (loading) for (var i = 0; i < 6; i++) Children.Add(new Border { Width = Tv.Poster, Height = 90, CornerRadius = new CornerRadius(5), Background = Nx.Surface }.At(Tv.Edge + i * (Tv.Poster + Tv.Gap), 488));
        if (empty != null)
        {
            var t = Tv.T(empty, 16, color: Nx.Text2, lines: 3, width: 520);
            t.TextAlignment = TextAlignment.Center;
            Children.Add(t.At((Tv.W - 520) / 2, Tv.H / 2 - 20));
        }
        _find = null;
        if (_s == Section.Seen && _shelves.Count > 0)
        {
            _find = Choice.Pill("Cerca tra i visti", "search", 27, 12).Tap(V.SearchSeen);
            _find.HorizontalAlignment = HorizontalAlignment.Right;
            var top = new Grid { Width = 300, Children = { _find } }.At(Tv.W - Tv.Edge - 300, 57);
            SetZIndex(top, 1);
            Children.Add(top);
        }
        else _finding = false;
        _pos.Go(Row, jump: true);
        Sync();
    }

    private void Titles(ref bool loading, ref string? empty)
    {
        bool? series = _s switch { Section.Series => true, Section.Movies => false, _ => null };
        bool Pass(Title t) => series == null || t.IsSeries == series;
        (_hero, _shelves) = (null, []);
        var ready = series switch { true => Vm.HasSeries, false => Vm.HasMovies, _ => Vm.HasMovies || Vm.HasSeries };
        if (!ready)
        {
            loading = series switch { true => Vm.SeriesLoading, false => Vm.MoviesLoading, _ => Vm.MoviesLoading || Vm.SeriesLoading };
            if (!loading) empty = series switch { true => "Nessuna serie su questo account.", false => "Nessun film su questo account.", _ => "Nessun film o serie su questo account: i canali sono in Canali." };
            return;
        }
        var charts = (Vm.Charts ?? []).Select(c => c with { Titles = c.Titles.Where(Pass).ToList() }).Where(c => c.Titles.Count >= (c.Top ? 5 : 4)).ToList();
        var cont = Vm.ContinueTitles().Where(Pass).ToList();
        var mine = Vm.MyListTitles().Where(Pass).ToList();
        var recent = series != true && Vm.HasMovies ? Vm.RecentMovies(40) : [];
        _fresh = recent.Where(MainViewModel.IsRecent).Select(t => t.Key).ToHashSet();
        _rank = charts.FirstOrDefault(c => c.Top)?.Titles.Take(10).Select(t => t.Key).ToList() ?? [];

        if (cont.Count > 0) _shelves.Add(new Shelf("cont", "Continua a guardare", () => cont));
        void Extra()
        {
            Sagas();
            if (mine.Count > 0) _shelves.Add(new Shelf("mine", "La mia lista", () => mine));
            if (recent.Count > 0) _shelves.Add(new Shelf("recent", "Aggiunti di recente", () => recent, () => V.OpenCategory(LibraryMode.Movies, CategoryItem.AllId)));
        }
        for (var i = 0; i < charts.Count; i++)
        {
            if (i == 2) Extra();
            var c = charts[i];
            _shelves.Add(new Shelf(c.Id, c.Top ? $"Top 10 {series switch { true => "delle serie TV ", false => "dei film ", _ => "" }}di oggi" : c.Name, () => c.Titles.Take(c.Top ? 10 : 40).ToList()));
        }
        if (charts.Count <= 2) Extra();
        // Una categoria di film, una di serie, e così via.
        var m = series == true ? [] : Vm.CategoriesOf(LibraryMode.Movies);
        var t = series == false ? [] : Vm.CategoriesOf(LibraryMode.Series);
        for (var i = 0; i < Math.Max(m.Count, t.Count); i++)
        {
            if (i < m.Count) Category(m[i], false);
            if (i < t.Count) Category(t[i], true);
        }
        void Category(Category c, bool tv) => _shelves.Add(new Shelf((tv ? "tv" : "movie") + c.Id, c.Name, () => Vm.TitlesOf(tv, c.Id).Take(24).ToList(), () => V.OpenCategory(tv ? LibraryMode.Series : LibraryMode.Movies, c.Id)));

        // Finché le classifiche non arrivano il titolo grande aspetta.
        if (Vm.Charts == null) { loading = true; return; }
        var pool = charts.Take(3).SelectMany(c => c.Titles.Take(12)).Where(x => x.Card is { Backdrop: not null, Overview.Length: > 0 }).ToList();
        if (pool.Count == 0) pool = (recent.Count > 0 ? recent : Vm.TitlesOf(true, null)).Take(12).ToList();
        if (pool.Count == 0) return;
        var pick = pool.FirstOrDefault(x => x.Key == Picks.GetValueOrDefault(_s)) ?? pool[Random.Shared.Next(pool.Count)];
        Picks[_s] = pick.Key;
        _hero = pick;
    }

    private void Sagas()
    {
        if (Vm.SagasOf(_s) is { Count: > 0 } l) _shelves.Add(new Shelf("sagas", "Collezioni", () => l.Take(40).ToList(), () => V.OpenSaga(Tmdb.Sagas)));
    }

    private void Live(ref bool loading, ref string? empty)
    {
        (_hero, _shelves) = (Vm.TopChannel(), []);
        if (!Vm.HasChannels) { loading = Vm.IsRefreshing || Vm.IsBusy; if (!loading) empty = "Nessun canale su questo account."; return; }
        var favs = Vm.FavoriteChannels();
        if (favs.Count > 0) _shelves.Add(new Shelf("fav", "I tuoi canali preferiti", () => favs));
        var cats = Vm.CategoriesOf(LibraryMode.Live).ToLookup(c => c.Id.StartsWith(CategoryItem.PlaylistPrefix));
        foreach (var c in cats[true]) Category(c);
        _shelves.Add(new Shelf("all", "Tutti i canali", () => Vm.ChannelsOf(null).Take(40).ToList(), () => V.OpenCategory(LibraryMode.Live, CategoryItem.AllId)));
        foreach (var c in cats[false]) Category(c);
        void Category(Category c) => _shelves.Add(new Shelf(c.Id, c.Name, () => Vm.ChannelsOf(c.Id).Take(40).ToList(), () => V.OpenCategory(LibraryMode.Live, c.Id)));
    }

    private void Past(ref bool loading, ref string? empty)
    {
        _shelves = SeenTitles.Groups(Vm.SeenTitles()).Select(g => new Shelf(g.Name, g.Name, () => g.Titles)).ToList();
        if (_shelves.Count > 0) return;
        loading = !Vm.HasMovies && !Vm.HasSeries && (Vm.MoviesLoading || Vm.SeriesLoading);
        if (!loading) empty = "Qui restano i film e le serie che hai finito di guardare, mese per mese.";
    }

    private void Mine(ref bool loading, ref string? empty)
    {
        var (cont, rest, favs) = (Vm.ContinueTitles(), Vm.UnlistedTitles(), Vm.FavoriteChannels());
        _shelves = [];
        if (cont.Count > 0) _shelves.Add(new Shelf("cont", "Continua a guardare", () => cont));
        var divided = false;
        foreach (var (id, name) in Vm.Playlists)
        {
            if (Vm.PlaylistTitles(id) is { Count: > 0 } l) { _shelves.Add(new Shelf("pl" + id, name, () => l)); divided = true; }
            if (Vm.PlaylistChannels(id) is { Count: > 0 } ch) _shelves.Add(new Shelf(CategoryItem.PlaylistPrefix + id, name, () => ch));
        }
        // Chi sta in una playlist si vede solo lì: in fondo restano gli altri.
        if (rest.Count > 0) _shelves.Add(new Shelf("mine", divided ? "Altri titoli della mia lista" : "La mia lista", () => rest));
        if (favs.Count > 0) _shelves.Add(new Shelf("fav", "I tuoi canali preferiti", () => favs));
        if (_shelves.Count > 0) return;
        loading = !Vm.HasChannels && !Vm.HasMovies && !Vm.HasSeries && (Vm.IsRefreshing || Vm.MoviesLoading);
        if (!loading) empty = "Qui trovi i titoli che stai guardando, La mia lista e i canali preferiti.";
    }

    private void Library(ref bool loading, ref string? empty)
    {
        var at = Row;
        (_hero, _shelves) = (null, []);
        if (Vm.Jellyfin is not { } j) return;
        if (j.Shelves is not { } all)
        {
            loading = j.Error == null;
            if (!loading) empty = j.Error + " Premi OK per riprovare.";
            return;
        }
        if (j.Recent.Count == 0 && all.Count == 0) { empty = "Qui non c'è ancora nessun film e nessuna serie."; return; }
        _fresh = j.Recent.Where(MainViewModel.IsRecent).Select(t => t.Key).ToHashSet();
        if (j.Resume.Count > 0) _shelves.Add(new Shelf("cont", "Continua a guardare", () => j.Resume));
        if (j.Mine.Count > 0) _shelves.Add(new Shelf("mine", "La mia lista", () => j.Mine));
        if (j.Recent.Count > 0) _shelves.Add(new Shelf("recent", "Aggiunti di recente", () => j.Recent));
        Sagas();
        var rows = all.Where(s => !j.IsThin(s)).ToList();
        // Le prime si chiedono subito, le altre quando si è due righe sopra.
        foreach (var s in rows.Take(2)) _ = j.Row(s);
        for (var i = 0; i < rows.Count; i++)
        {
            var (s, next) = (rows[i], rows.Skip(i + 1).Take(2));
            _shelves.Add(new Shelf(s.Id, s.Title, () => { foreach (var n in next) _ = j.Row(n); return Arrived(j.Row(s)); }, () => V.OpenShelf(s)));
        }
        // La riga su cui si stava aveva troppo pochi titoli e non c'è più: si resta su quella che ne ha preso il posto.
        if (at >= _first && _shelves.Count > 0 && Row == 0) Tv.Row[_key] = _shelves[Math.Min(at - _first, _shelves.Count - 1)].Id;
        var pool = j.Recent.Where(x => x.Card is { Backdrop: not null, Overview.Length: > 0 }).Take(12).ToList();
        if (pool.Count == 0) pool = j.Recent.Take(12).ToList();
        if (pool.Count == 0) return;
        var pick = pool.FirstOrDefault(x => x.Key == Picks.GetValueOrDefault(_s)) ?? pool[Random.Shared.Next(pool.Count)];
        Picks[_s] = pick.Key;
        _hero = pick;
    }

    private readonly HashSet<Task> _waiting = [];

    /// <summary>I titoli di una riga di Jellyfin; se non sono ancora arrivati, la pagina si rifà quando ci sono.</summary>
    private IReadOnlyList<object> Arrived(Task<IReadOnlyList<Title>> row)
    {
        if (row.IsCompleted) return row.Result.Take(24).ToList();
        if (_waiting.Add(row)) _ = Wait();
        return [];
        async Task Wait() { await row; _waiting.Remove(row); if (Parent != null) Refresh(); }
    }

    private List<string> Tags(Title t)
    {
        var n = _rank.IndexOf(t.Key) + 1;
        var l = new List<string>();
        if (n > 0) l.Add($"Oggi al n° {n}" + _s switch { Section.Movies => " tra i film", Section.Series => " tra le serie", _ => "" });
        if (_fresh.Contains(t.Key)) l.Add("Aggiunto di recente");
        return l;
    }

    // ---------- Posizione ----------

    private int Row => Tv.Row.TryGetValue(_key, out var id) && _shelves.FindIndex(s => s.Id == id) is >= 0 and var i ? i + _first : 0;
    private int Last => _shelves.Count - 1 + _first;
    private Shelf? At(int row) => row >= _first && row <= Last ? _shelves[row - _first] : null;
    private int ColOf(Shelf s) => Math.Clamp(Tv.Col.GetValueOrDefault($"{_key}|{s.Id}"), 0, Math.Max(0, s.Items.Count - 1));

    private void Move(int row)
    {
        if (At(row) is { } s) Tv.Row[_key] = s.Id; else Tv.Row.Remove(_key);
        Sync();
    }

    protected override void Sync()
    {
        var row = Row;
        var from = Math.Max(0, Math.Min(row, (int)_pos.At) - 1);
        var to = Math.Min(Last, Math.Max(row, (int)Math.Ceiling(_pos.At)) + 1);
        foreach (var r in _rows.Keys.Where(r => r < from || r > to).ToList()) { Children.Remove(_rows[r]); _rows.Remove(r); }
        for (var r = from; r <= to; r++)
        {
            if (!_rows.TryGetValue(r, out var e))
            {
                var n = r;
                e = At(r) is { } s ? new ShelfRow(Vm, s, ColOf(s), Tags, i => Click(n, i)) : new TvHero(Vm, _hero, _hero is Title t ? Tags(t) : [], i => { _info = i; Move(0); Ok(); });
                e.RenderTransform = new TranslateTransform();
                _rows[r] = e;
                Children.Add(e);
            }
            if (e is ShelfRow sr) sr.Set(ColOf(At(r)!), r == row, r == row && Active && !_finding);
            else ((TvHero)e).Set(Active, _info);
        }
        _find?.Set(Active && _finding);
        _pos.Go(row);
        Place();
        if (Active) V.Say(_finding ? "Cerca tra i visti" : At(row) is { } on ? $"{on.Title}: {Tv.NameOf(on.Items.ElementAtOrDefault(ColOf(on)))}" : Tv.NameOf(_hero));
    }

    private void Place()
    {
        _glow.Opacity = Math.Clamp(1 - _pos.At, 0, 1);
        foreach (var (r, e) in _rows)
        {
            var d = r - _pos.At;
            ((TranslateTransform)e.RenderTransform).Y = 52 + Tv.Pitch * d;
            // Quello che sale sotto la barra svanisce; la riga che spunta in basso è un poco più spenta.
            e.Opacity = d < 0 ? Math.Clamp(1 + d * 2.2, 0, 1) : 1 - .25 * Math.Min(1, d);
        }
    }

    private void Click(int row, int col)
    {
        var same = row == Row && col == ColOf(At(row)!);
        Tv.Col[$"{_key}|{At(row)!.Id}"] = col;
        _finding = false;
        Move(row);
        if (same) Ok();
    }

    public override bool Press(Key k)
    {
        var row = Row;
        if (_finding)
        {
            _finding = false;
            Sync();
            return k is not (Key.Up or Key.Escape);
        }
        switch (k)
        {
            case Key.Down: if (row < Last) Move(row + 1); return true;
            case Key.Up when row == 0: _finding = _find != null; Sync(); return _finding;
            case Key.Up: Move(row - 1); return true;
            case Key.Escape: if (row > 0) Move(0); return false;
            default:
                var d = k == Key.Right ? 1 : -1;
                if (At(row) is { } s) Tv.Col[$"{_key}|{s.Id}"] = Math.Clamp(ColOf(s) + d, 0, Math.Max(0, s.Items.Count - 1));
                else _info = d > 0;
                Sync();
                return true;
        }
    }

    public override void Ok()
    {
        if (_finding) { V.SearchSeen(); return; }
        if (At(Row) is not { } s)
        {
            if (_s == Section.Jellyfin && _hero == null) { Vm.Jellyfin?.Refresh(again: true); return; }
            if (_hero is Title h) { if (_info) V.Open(h); else Vm.PlayTitle(h); }
            else if (_hero is Channel hc) { var l = Vm.ChannelsOf(hc.CategoryId); if (_info) V.Open(hc, l); else Vm.PlayChannel(hc, l); }
            return;
        }
        switch (s.Items.ElementAtOrDefault(ColOf(s)))
        {
            case Title t: V.Open(t); break;
            case Channel c: Vm.PlayChannel(c, ListOf(s, c)); break;
            case Saga g: V.OpenSaga(g.Row.Id); break;
            case SeeAll: s.All!(); break;
        }
    }

    public override void Hold()
    {
        if (At(Row) is not { } s) return;
        if (s.Items.ElementAtOrDefault(ColOf(s)) is Channel c) V.Open(c, ListOf(s, c));
        else if (s.Items.ElementAtOrDefault(ColOf(s)) is Title t)
        {
            if (s.Id == "cont") V.DropTitle(t);
            else if (_s == Section.MyList) V.Playlists(t.Item);
        }
    }

    /// <summary>I canali tra cui passa ▲▼ nel player: tutta la categoria, non solo i 40 della riga.</summary>
    private IReadOnlyList<Channel> ListOf(Shelf s, Channel c) => s.Id switch { "fav" => Vm.FavoriteChannels(), "all" => Vm.ChannelsOf(null), _ => Vm.ChannelsOf(s.Id) };
}

/// <summary>Il titolo grande in cima alla pagina.</summary>
internal sealed class TvHero : Grid
{
    private readonly Border _line = new() { BorderBrush = Nx.B("#BFFFFAF0"), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(12), IsHitTestVisible = false };
    private readonly StackPanel _more = new();
    private Choice? _play, _info;
    private bool? _on;

    public TvHero(MainViewModel vm, object? o, List<string> tags, Action<bool> click)
    {
        var (w, h) = (Tv.W - 54, 405.0);
        (Width, Height, Clip, Background) = (w, h, Nx.Rounded(w, h, 12), Nx.B("#66000000"));
        Canvas.SetLeft(this, 27);
        Children.Add(_line);
        if (o == null) return;
        var (t, ch) = (o as Title, o as Channel);
        var now = ch == null ? null : vm.GuideOf(ch).Now;
        var logo = new Grid { Height = 104 };
        var meta = Tv.T(Tv.Meta(vm, o), 12, 600, top: 12);
        var plot = Tv.T(now?.Description, 14, 500, lines: 3, height: 1.36, top: 9);
        _play = Choice.Pill(ch != null ? "Guarda" : vm.StartedAt(t!) > 0 ? "Riprendi" : "Riproduci", "play_arrow").Tap(() => click(false));
        _info = Choice.Pill(ch != null ? "Guida TV" : "Altre info", null).Tap(() => click(true));
        var pills = Nx.Row(8, _play, _info);
        pills.Margin = new Thickness(0, 18, 0, 0);
        _more.Children.Add(plot);
        _more.Children.Add(pills);
        var text = Nx.Column(logo, meta, _more);
        (text.Width, text.HorizontalAlignment, text.VerticalAlignment, text.Margin) = (400, HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(20, 0, 0, 17));
        var art = new Grid();
        Children.Insert(0, art);
        Children.Insert(1, ch != null ? Tv.Shade(true, ("#14110B", .36), ("#0014110B", .62)) : Tv.Shade(true, ("#D9050505", 0), ("#00050505", .55)));
        Children.Insert(2, text);
        if (tags.Count > 0) { var g = Tv.Tags(tags); g.Margin = new Thickness(18); Children.Insert(3, g); }
        if (ch != null)
        {
            var pic = Tv.ChannelArt(ch, w - 330, h, 44);
            pic.HorizontalAlignment = HorizontalAlignment.Right;
            art.Children.Add(pic);
            logo.Children.Add(Tv.Logo(null, now?.Title ?? ch.Name, 400, 104, 36));
            _ = vm.EnsureGuideAsync(ch);
        }
        else Fill();
        plot.Visibility = plot.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        async void Fill()
        {
            try
            {
                var card = await TitleArt.CardOf(t!);
                art.Children.Add(Tv.Crop(Tmdb.Img(card?.Backdrop, "w1280") ?? t!.Poster ?? Tmdb.Img(card?.Poster), w, h));
                meta.Text = Tv.Meta(vm, o, card?.Genres.FirstOrDefault());
                plot.Text = card?.Overview ?? "";
                plot.Visibility = plot.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                logo.Children.Add(Tv.Logo(await TitleArt.ArtOf(card), card?.Title is { Length: > 0 } n ? n : t!.Name, 290, 104, 36));
            }
            catch (Exception ex) { Log.Write("Titolo grande non composto", ex); }
        }
    }

    /// <summary>Coi tasti sulla barra in alto la trama e i pulsanti si chiudono.</summary>
    public void Set(bool on, bool info)
    {
        _play?.Set(on && !info);
        _info?.Set(on && info);
        if (_on == on) return;
        var first = _on == null;
        _on = on;
        Nx.Anim(_line, OpacityProperty, null, on ? 1 : 0, first ? 0 : .2);
        Nx.Anim(_more, OpacityProperty, null, on ? 1 : 0, first ? 0 : on ? .3 : .12);
        Nx.Anim(_more, MaxHeightProperty, first ? null : on ? 0 : 140, on ? 140 : 0, first ? 0 : .26);
    }
}

/// <summary>Una riga: tutte le locandine uguali; in quella attiva la prima si apre in orizzontale.</summary>
internal sealed class ShelfRow : Canvas
{
    private sealed class Cell(FrameworkElement face) : Grid
    {
        public FrameworkElement Face { get; } = face;
        public FrameworkElement? Wide;
        public readonly RectangleGeometry Shape = new(new Rect(0, 0, Tv.Poster, Tv.CardH), 5, 5);
        public readonly TranslateTransform X = new();
    }

    private readonly MainViewModel _vm;
    private readonly Shelf _s;
    private readonly Func<Title, List<string>> _tags;
    private readonly Action<int> _click;
    private readonly Canvas _track = new();
    private readonly Dictionary<int, Cell> _cells = [];
    private readonly Spring _pos, _open;
    private readonly Border _frame = Tv.Frame(Tv.Wide, Tv.CardH);
    private readonly int _ahead = (int)Math.Ceiling(Tv.W / (Tv.Poster + Tv.Gap));
    private FrameworkElement? _about;
    private int _aboutOf = -1;
    private int _col;
    private bool _on;

    public ShelfRow(MainViewModel vm, Shelf s, int col, Func<Title, List<string>> tags, Action<int> click)
    {
        (_vm, _s, _col, _tags, _click) = (vm, s, col, tags, click);
        (Width, Height) = (Tv.W, Tv.Pitch + 40);
        _pos = new Spring(col, Place);
        _open = new Spring(0, Place);
        Children.Add(Tv.T(s.Title, 16, 600).At(Tv.Edge + 1, 14));
        Children.Add(_track.At(0, 41));
        Children.Add(_frame.At(Tv.Edge, 41));
    }

    public void Set(int col, bool on, bool framed)
    {
        (_col, _on) = (col, on);
        var from = Math.Max(0, Math.Min(col, (int)_pos.At) - 2);
        var to = Math.Min(_s.Items.Count - 1, Math.Max(col, (int)Math.Ceiling(_pos.At)) + _ahead);
        foreach (var i in _cells.Keys.Where(i => i < from || i > to).ToList()) { _track.Children.Remove(_cells[i]); _cells.Remove(i); }
        for (var i = from; i <= to; i++)
        {
            if (!_cells.TryGetValue(i, out var c))
            {
                var n = i;
                var face = Tv.Face(_s.Items[i], Tv.Poster, Tv.CardH);
                face.HorizontalAlignment = HorizontalAlignment.Left;
                c = new Cell(face) { Width = Tv.Wide, Height = Tv.CardH, Children = { face } };
                (c.Clip, c.RenderTransform) = (c.Shape, c.X);
                _cells[i] = c.Tap(() => _click(n));
                _track.Children.Add(c);
            }
            if (on && Math.Abs(i - col) <= 1 && c.Wide == null && _s.Items[i] is not SeeAll) { c.Wide = Wide(_s.Items[i]); c.Wide.Opacity = 0; c.Children.Add(c.Wide); }
        }
        _pos.Go(col);
        _open.Go(on ? 1 : 0);
        Nx.Anim(_frame, OpacityProperty, null, framed ? 1 : 0, .16);
        var about = on ? col : -1;
        if (about != _aboutOf)
        {
            _aboutOf = about;
            if (_about != null) Children.Remove(_about);
            _about = on && _s.Items.Count > 0 ? About(_s.Items[col]) : null;
            if (_about != null) { Children.Add(_about.At(Tv.Edge + 1, 41 + Tv.CardH + 10)); Nx.FadeIn(_about, .26); }
        }
        Place();
    }

    private void Place()
    {
        var (p, open) = (_pos.At, _open.At);
        double Part(int i) => Math.Clamp(1 - Math.Abs(i - p), 0, 1) * open;
        const double extra = Tv.Wide - Tv.Poster;
        foreach (var (i, c) in _cells)
        {
            double before = 0;
            for (var k = Math.Max(0, (int)p - 1); k < i && k <= p + 2; k++) before += Part(k);
            c.X.X = Tv.Edge + (i - p) * (Tv.Poster + Tv.Gap) + extra * before;
            var w = Tv.Poster + extra * Part(i);
            if (Math.Abs(c.Shape.Rect.Width - w) > .1) { c.Shape.Rect = new Rect(0, 0, w, Tv.CardH); c.Face.Width = w; }
            if (c.Wide != null) c.Wide.Opacity = Math.Clamp(Part(i) * 1.6, 0, 1);
        }
    }

    private FrameworkElement Wide(object o)
    {
        if (o is Channel ch)
        {
            var g = Tv.ChannelArt(ch, Tv.Wide, Tv.CardH, 30);
            if (_vm.GuideOf(ch).Now is { } now) g.Children.Add(Nx.Line(now.ProgressAt(DateTimeOffset.Now)));
            else _ = _vm.EnsureGuideAsync(ch);
            return g;
        }
        if (o is Saga s)
        {
            var g = Tv.Crop(s.Backdrop("w780") ?? s.Poster, Tv.Wide, Tv.CardH);
            g.Children.Add(Tv.Shade(false, ("#00000000", .4), ("#CC000000", 1)));
            var name = Tv.T(s.Row.Title, 20, 900, lines: 2, height: 1.1, width: 240);
            (name.HorizontalAlignment, name.VerticalAlignment, name.Margin) = (HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(12));
            g.Children.Add(name);
            return g;
        }
        var t = (Title)o;
        var box = new Grid { Width = Tv.Wide, Height = Tv.CardH, Background = Nx.Surface };
        Fill();
        return box;

        async void Fill()
        {
            try
            {
                var card = await TitleArt.CardOf(t);
                box.Children.Add(Tv.Crop(Tmdb.Img(card?.Backdrop, "w780") ?? t.Poster ?? Tmdb.Img(card?.Poster), Tv.Wide, Tv.CardH));
                box.Children.Add(Tv.Shade(false, ("#00000000", .55), ("#99000000", 1)));
                var tags = Tv.Tags(_tags(t).Take(1));
                tags.Margin = new Thickness(9);
                box.Children.Add(tags);
                if (_vm.StartedAt(t) is > 0 and var p) box.Children.Add(Nx.Line(p));
                var art = await TitleArt.ArtOf(card);
                var logo = Tv.Logo(art, card?.Title is { Length: > 0 } n ? n : t.Name, 150, 56, 20);
                (logo.HorizontalAlignment, logo.Margin) = (HorizontalAlignment.Left, new Thickness(12, 0, 0, 12));
                if (art.Logo == null) logo.Width = 200;
                box.Children.Add(logo);
            }
            catch (Exception ex) { Log.Write("Riquadro non composto", ex); }
        }
    }

    /// <summary>Le righe sotto il riquadro aperto.</summary>
    private FrameworkElement? About(object o)
    {
        if (o is SeeAll) return null;
        var c = new StackPanel { Width = 510 };
        if (o is Channel ch)
        {
            var now = _vm.GuideOf(ch).Now;
            c.Children.Add(Tv.T(Tv.Meta(_vm, o), 12, 600));
            c.Children.Add(Tv.T(now?.Title ?? ch.Name, 14, 600, top: 4));
            if (!string.IsNullOrWhiteSpace(now?.Description)) c.Children.Add(Tv.T(now.Description, 14, 500, Tv.Plot, 2, 1.36, top: 4));
            return c;
        }
        if (o is Saga s)
        {
            c.Children.Add(Tv.T(Tv.Meta(_vm, o), 12, 600));
            if (s.Row.Overview.Length > 0) c.Children.Add(Tv.T(s.Row.Overview, 14, 500, Tv.Plot, 3, 1.36, top: 4));
            return c;
        }
        Fill((Title)o);
        return c;

        async void Fill(Title t)
        {
            try
            {
                var card = await TitleArt.CardOf(t);
                c.Children.Add(Tv.T(Tv.Meta(_vm, t, card?.Genres.FirstOrDefault()), 12, 600));
                var text = _s.Id == "cont" && t.Item is Movie m ? Tv.Left(_vm.ResumeMs(m.Key), _vm.ProgressOf(m.Key)) : card?.Overview ?? t.Plot;
                if (!string.IsNullOrWhiteSpace(text)) c.Children.Add(Tv.T(text, 14, 500, Tv.Plot, 3, 1.36, top: 4));
            }
            catch (Exception ex) { Log.Write("Testi non composti", ex); }
        }
    }
}

/// <summary>Una categoria intera: titolo, ordinamento e griglia.</summary>
internal sealed class TvGridPage : TvPage
{
    private readonly LibraryMode _mode;
    private readonly string _id, _key;
    private IReadOnlyList<object> _list = [];
    private TvGrid? _grid;
    private Choice? _sort, _cats;
    private bool _sorting, _onCats; // in alto: "Categorie" invece di "Ordine"

    public TvGridPage(TvView v, LibraryMode mode, string id) : base(v)
    {
        (_mode, _id, _key) = (mode, id, $"grid|{mode}|{id}");
        Refresh();
    }

    private bool Live => _mode == LibraryMode.Live;
    private int Cols => Live ? 4 : 6;
    private int At { get => Math.Clamp(Tv.Col.GetValueOrDefault(_key), 0, Math.Max(0, _list.Count - 1)); set => Tv.Col[_key] = value; }

    public override void Refresh()
    {
        // Il catalogo può arrivare dopo, o la categoria sparire e tornare con un aggiornamento.
        if (Vm.SelectedCategory?.Id != _id && Vm.Categories.Any(c => c.Id == _id)) Vm.OpenCategoryPage(_mode, _id);
        _list = Vm.Mode != _mode || Vm.SelectedCategory?.Id != _id ? [] : Live ? Vm.VisibleChannels : Vm.OpenCategoryTitles();
        var name = _id switch
        {
            CategoryItem.AllId => _mode switch { LibraryMode.Movies => "Tutti i film", LibraryMode.Series => "Tutte le serie", _ => "Tutti i canali" },
            _ => Vm.CategoriesOf(_mode).FirstOrDefault(c => c.Id == _id)?.Name ?? "",
        };
        Children.Clear();
        Children.Add(Tv.T(name, 18, 600).At(Tv.Edge + 1, 60));
        _sort = new Choice(Tv.T("Ordine: " + Vm.SelectedSort?.Label, 12, 600), 27, 13.5, Tv.Here).Tap(NextSort);
        // Dai canali si va alle loro categorie anche quando la lista è una sola.
        _cats = Live && V.OnChannels ? new Choice(Tv.T("Categorie", 12, 600), 27, 13.5, Tv.Here).Tap(V.OpenChannelCategories) : null;
        var top = Nx.Row(8, _cats, _sort);
        SetRight(top, Tv.Edge);
        SetTop(top, 58);
        Width = Tv.W;
        Children.Add(top);
        var w = (Tv.W - Tv.Edge * 2 - 5 * (Cols - 1)) / Cols;
        var (h, step) = Live ? (126.0, 176.0) : (200.0, 205.0);
        _grid = new TvGrid(_list, At, Cols, w, h, step, Cell, i => { var same = i == At; At = i; _sorting = false; Sync(); if (same) Ok(); }) { Width = Tv.W - Tv.Edge, Height = Tv.H - 88 };
        Children.Add(_grid.At(Tv.Edge, 88));
        if (_list.Count == 0) Children.Add(Tv.T(_mode switch { LibraryMode.Movies => Vm.MoviesLoading, LibraryMode.Series => Vm.SeriesLoading, _ => Vm.IsRefreshing } ? "Caricamento…" : "Nessun contenuto.", 15, color: Nx.Text2).At(Tv.Edge + 1, 104));
        Sync();

        FrameworkElement Cell(object o)
        {
            if (o is not Channel c) return new Border { Clip = Nx.Rounded(w, h, 5), Child = Tv.Face(o, w, h) };
            var art = Tv.ChannelArt(c, w, h, 18, 5);
            var now = Vm.GuideOf(c).Now;
            if (now != null) art.Children.Add(Nx.Line(now.ProgressAt(DateTimeOffset.Now), 3));
            return Nx.Column(art, Tv.T(now?.Title ?? c.Name, 13, 600, width: w, top: 6), Tv.T(string.Join("  ", new[] { c.Num > 0 ? c.Num.ToString() : null, now != null ? c.Name : "In diretta" }.OfType<string>()), 11, color: Nx.Text2, width: w));
        }
    }

    protected override void Sync()
    {
        _grid?.Set(At, Active && !_sorting);
        _sort?.Set(Active && _sorting && !_onCats);
        _cats?.Set(Active && _sorting && _onCats);
        if (Active) V.Say(_sorting && _onCats ? "Categorie" : _sorting ? "Ordine: " + Vm.SelectedSort?.Label : Tv.NameOf(_list.ElementAtOrDefault(At)));
    }

    public override bool Press(Key k)
    {
        if (_sorting)
        {
            if (k is Key.Left or Key.Right) { _onCats = k == Key.Left && _cats != null; Sync(); return true; }
            _sorting = false;
            Sync();
            return k == Key.Down;
        }
        if (k == Key.Escape) { Tv.Col.Remove(_key); return false; }
        if (Tv.Step(k, At, Cols, _list.Count) is { } n) At = n;
        else if (k == Key.Up) _sorting = true;
        Sync();
        return true;
    }

    private void NextSort()
    {
        var o = Vm.SortOptions;
        var i = o.ToList().IndexOf(Vm.SelectedSort!);
        Tv.Col.Remove(_key);
        Vm.SelectedSort = o[(i + 1) % o.Count];
        Refresh();
    }

    public override void Ok()
    {
        if (_sorting && _onCats) V.OpenChannelCategories();
        else if (_sorting) NextSort();
        else if (_list.ElementAtOrDefault(At) is Channel c) Vm.PlayChannel(c, Vm.VisibleChannels);
        else if (_list.ElementAtOrDefault(At) is Title t) V.Open(t);
    }

    public override void Hold() { if (!_sorting && _list.ElementAtOrDefault(At) is Channel c) V.Open(c, Vm.VisibleChannels); }
}

/// <summary>I titoli di una collezione, dal primo uscito, oppure tutte le collezioni dalla A alla Z.</summary>
internal sealed class TvSagas : TvPage
{
    private const int Cols = 6;
    private readonly Section _s;
    private readonly string _open, _key;
    private IReadOnlyList<object> _list = [];
    private TvGrid? _grid;

    public TvSagas(TvView v, Section s, string open) : base(v)
    {
        (_s, _open, _key) = (s, open, $"grid|{s}|{open}");
        Refresh();
    }

    private int At { get => Math.Clamp(Tv.Col.GetValueOrDefault(_key), 0, Math.Max(0, _list.Count - 1)); set => Tv.Col[_key] = value; }

    public override void Refresh()
    {
        (var title, _list, var loading) = Vm.SagaPage(_s, _open);
        Children.Clear();
        Children.Add(Tv.T(title, 18, 600).At(Tv.Edge + 1, 60));
        var w = (Tv.W - Tv.Edge * 2 - 5 * (Cols - 1)) / Cols;
        _grid = new TvGrid(_list, At, Cols, w, 200, 205, o => new Border { Clip = Nx.Rounded(w, 200, 5), Child = Tv.Face(o, w, 200) }, i => { var same = i == At; At = i; Sync(); if (same) Ok(); }) { Width = Tv.W - Tv.Edge, Height = Tv.H - 88 };
        Children.Add(_grid.At(Tv.Edge, 88));
        if (_list.Count == 0) Children.Add(Tv.T(loading ? "Caricamento…" : "Nessun contenuto.", 15, color: Nx.Text2).At(Tv.Edge + 1, 104));
        Sync();
    }

    protected override void Sync()
    {
        _grid?.Set(At, Active);
        if (Active) V.Say(Tv.NameOf(_list.ElementAtOrDefault(At)));
    }

    public override bool Press(Key k)
    {
        if (k == Key.Escape) { Tv.Col.Remove(_key); return false; }
        if (Tv.Step(k, At, Cols, _list.Count) is not { } n) return k != Key.Up;
        At = n;
        Sync();
        return true;
    }

    public override void Ok()
    {
        if (_list.ElementAtOrDefault(At) is Title t) V.Open(t);
        else if (_list.ElementAtOrDefault(At) is Saga s) V.OpenSaga($"{Tmdb.Sagas}/{s.Row.Id}");
    }
}

/// <summary>Una libreria o un genere di Jellyfin: titolo, ordinamento e griglia.</summary>
internal sealed class TvJellyfinGrid : TvPage
{
    private const int Cols = 6;
    private readonly Jellyfin.Shelf _shelf;
    private readonly string _key;
    private IReadOnlyList<Title> _list = [];
    private TvGrid? _grid;
    private Choice? _sort;
    private bool _sorting;

    public TvJellyfinGrid(TvView v, Jellyfin.Shelf shelf) : base(v)
    {
        (_shelf, _key) = (shelf, $"grid|{Section.Jellyfin}|{shelf.Id}");
        Refresh();
    }

    private int At { get => Math.Clamp(Tv.Col.GetValueOrDefault(_key), 0, Math.Max(0, _list.Count - 1)); set => Tv.Col[_key] = value; }

    public override void Refresh()
    {
        if (Vm.Jellyfin is not { } j) return;
        j.LoadGrid(_shelf, Vm.JellyfinSort.Value);
        _list = j.Open!.Titles;
        Children.Clear();
        Children.Add(Tv.T(_shelf.Title, 18, 600).At(Tv.Edge + 1, 60));
        _sort = new Choice(Tv.T("Ordine: " + Vm.JellyfinSort.Label, 12, 600), 27, 13.5, Tv.Here).Tap(NextSort);
        SetRight(_sort, Tv.Edge);
        SetTop(_sort, 58);
        Width = Tv.W;
        Children.Add(_sort);
        var w = (Tv.W - Tv.Edge * 2 - 5 * (Cols - 1)) / Cols;
        _grid = new TvGrid(_list, At, Cols, w, 200, 205, o => new Border { Clip = Nx.Rounded(w, 200, 5), Child = Tv.Face(o, w, 200) }, i => { var same = i == At; At = i; _sorting = false; Sync(); if (same) Ok(); }) { Width = Tv.W - Tv.Edge, Height = Tv.H - 88 };
        Children.Add(_grid.At(Tv.Edge, 88));
        if (_list.Count == 0) Children.Add(Tv.T(j.Open.Loading ? "Caricamento…" : j.Error ?? "Nessun contenuto.", 15, color: Nx.Text2).At(Tv.Edge + 1, 104));
        Sync();
    }

    protected override void Sync()
    {
        _grid?.Set(At, Active && !_sorting);
        _sort?.Set(Active && _sorting);
        if (Active) V.Say(_sorting ? "Ordine: " + Vm.JellyfinSort.Label : Tv.NameOf(_list.ElementAtOrDefault(At)));
    }

    public override bool Press(Key k)
    {
        if (_sorting)
        {
            if (k is Key.Left or Key.Right) return true;
            _sorting = false;
            Sync();
            return k == Key.Down;
        }
        if (k == Key.Escape) { Tv.Col.Remove(_key); return false; }
        if (Tv.Step(k, At, Cols, _list.Count) is { } n) At = n;
        else if (k == Key.Up) _sorting = true;
        Sync();
        return true;
    }

    private void NextSort()
    {
        var o = Vm.JellyfinSorts;
        Tv.Col.Remove(_key);
        Vm.JellyfinSort = o[(o.ToList().IndexOf(Vm.JellyfinSort) + 1) % o.Count];
        Refresh();
    }

    public override void Ok()
    {
        if (_sorting) NextSort();
        else if (_list.ElementAtOrDefault(At) is { } t) V.Open(t);
    }
}

/// <summary>Categorie: in alto film, serie o canali, sotto le loro categorie.</summary>
internal sealed class TvCategories : TvPage
{
    private const int Cols = 4;
    private readonly List<Choice> _kinds = [];
    private List<Category> _tiles = [];
    private TvGrid? _grid;
    private bool _choosing;

    public TvCategories(TvView v) : base(v)
    {
        // Tornando da una categoria si riparte dal suo riquadro.
        _choosing = !Tv.Col.ContainsKey(Page);
        Refresh();
    }

    private string Page => $"{Section.Categories}|{Vm.CategoryKind}";
    private int At { get => Math.Clamp(Tv.Col.GetValueOrDefault(Page), 0, Math.Max(0, _tiles.Count - 1)); set => Tv.Col[Page] = value; }
    private int Kind => Array.FindIndex(BrowseView.Kinds, k => k.Mode == Vm.CategoryKind);

    public override void Refresh()
    {
        Children.Clear();
        _kinds.Clear();
        var row = Nx.Row(8, BrowseView.Kinds.Select((k, i) =>
        {
            var c = new Choice(Tv.T(k.Name, 13, 600), 29, 14.5, i == Kind ? Tv.Here : null, 16).Tap(() => Pick(i));
            _kinds.Add(c);
            return (UIElement)c;
        }).ToArray());
        Children.Add(row.At(Tv.Edge, 58));
        var (ready, loading) = BrowseView.CatalogState(Vm);
        _tiles = ready ? BrowseView.CategoryTiles(Vm, Vm.CategoryKind) : [];
        if (!ready) { _choosing = true; Children.Add(Tv.T(loading ? "Caricamento categorie…" : "Nessun contenuto.", 15, color: Nx.Text2).At(Tv.Edge + 1, 108)); }
        var w = (Tv.W - Tv.Edge * 2 - 5 * (Cols - 1)) / Cols;
        _grid = new TvGrid(_tiles, At, Cols, w, 76, 81, o => BrowseView.TileBox(((Category)o).Name, w, 76, 15, 5), i => { At = i; _choosing = false; Ok(); }) { Width = Tv.W - Tv.Edge, Height = Tv.H - 94 };
        Children.Add(_grid.At(Tv.Edge, 94));
        Sync();
    }

    private void Pick(int i)
    {
        _choosing = true;
        Vm.CategoryKind = BrowseView.Kinds[Math.Clamp(i, 0, BrowseView.Kinds.Length - 1)].Mode;
        Refresh();
    }

    protected override void Sync()
    {
        for (var i = 0; i < _kinds.Count; i++) _kinds[i].Set(Active && _choosing && i == Kind);
        _grid?.Set(At, Active && !_choosing);
        if (Active) V.Say(_choosing ? BrowseView.Kinds[Kind].Name : _tiles.ElementAtOrDefault(At)?.Name ?? "");
    }

    public override bool Press(Key k)
    {
        if (_choosing)
        {
            if (k is Key.Left or Key.Right) { Pick(Kind + (k == Key.Right ? 1 : -1)); return true; }
            if (k != Key.Down) return false;
            _choosing = _tiles.Count == 0;
        }
        else if (k == Key.Escape || k == Key.Up && At < Cols) _choosing = true;
        else if (Tv.Step(k, At, Cols, _tiles.Count) is { } n) At = n;
        Sync();
        return true;
    }

    public override void Ok()
    {
        if (_choosing) { _choosing = _tiles.Count == 0; Sync(); }
        else if (_tiles.ElementAtOrDefault(At) is { } c) { At = At; V.OpenCategory(Vm.CategoryKind, c.Id); }
    }
}

/// <summary>Cerca: tastiera a sinistra coi suggerimenti sotto, risultati a destra. Va bene anche la tastiera vera e la voce.</summary>
internal sealed class TvSearch : TvPage
{
    private const string Keys = "abcdefghijklmnopqrstuvwxyz1234567890";

    private readonly Action _voice;
    /// <summary>Riceve le lettere della tastiera vera e la dettatura di Windows; non si vede.</summary>
    private readonly TextBox _box = new() { Width = 200, Height = 26, Opacity = 0, IsHitTestVisible = false };
    public TextBox Box => _box;
    private readonly DispatcherTimer _wait = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly Border[][] _keys;
    private readonly Canvas _side = new(), _right = new();
    private IReadOnlyList<object> _list = [];
    private List<(string Name, Action Run)> _tips = [];
    private TvColumn? _tipList;
    private TvGrid? _grid;
    private int _zone, _kr = 1, _kc, _tip; // zona 0: tasti (riga 0: spazio, cancella, voce), 1: suggerimenti, 2: risultati, 3: cosa cercare
    private static readonly (SearchScope Scope, string Name)[] Scopes = [(SearchScope.All, "Tutto"), (SearchScope.Channels, "Canali"), (SearchScope.Movies, "Film"), (SearchScope.Series, "Serie"), (SearchScope.Seen, "Visti")];
    private readonly List<Choice> _scopes = [];
    private int _sc;

    public TvSearch(TvView v, Action voice) : base(v)
    {
        _voice = voice;
        // Tornando da una collezione si è ancora sui risultati di prima.
        if (Tv.Col.Remove(Results)) _zone = 2; else Vm.SearchScope = SearchScope.All;
        System.Windows.Automation.AutomationProperties.SetName(_box, "Testo da cercare");
        _box.Text = Vm.SearchText;
        _box.CaretIndex = _box.Text.Length;
        Children.Add(_box.At(286, 58));
        _keys = new Border[7][];
        for (var r = 0; r < 7; r++)
        {
            var n = r == 0 ? 3 : 6;
            var w = (216 - 2.5 * (n - 1)) / n;
            _keys[r] = new Border[n];
            for (var c = 0; c < n; c++)
            {
                var (y, x) = (r, c);
                FrameworkElement face = r == 0 ? new Glyph(new[] { "space_bar", "backspace", "mic" }[c], 18) : Tv.T(Keys[(r - 1) * 6 + c].ToString(), 16, 500);
                _keys[r][c] = Cap(face, w, 32).Tap(() => { (_zone, _kr, _kc) = (0, y, x); Sync(); Ok(); });
                Children.Add(_keys[r][c].At(Tv.Edge - 1 + c * (w + 2.5), 58 + r * 34.5));
            }
        }
        Children.Add(_side.At(Tv.Edge - 1, 308));
        Children.Add(_right);
        _wait.Tick += (_, _) => { _wait.Stop(); if (_box.Text == Vm.SearchText) Refresh(); else Vm.SearchText = _box.Text; };
        _box.TextChanged += (_, _) => { _wait.Stop(); _wait.Start(); Head(); };
        Refresh();
    }

    public static Border Cap(FrameworkElement face, double w, double h)
    {
        (face.HorizontalAlignment, face.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        return new Border { Width = w, Height = h, CornerRadius = new CornerRadius(3), Background = Tv.Key, Child = face };
    }

    public static void Light(Border cap, bool on)
    {
        cap.Background = on ? Tv.KeyOn : Tv.Key;
        cap.BorderBrush = Nx.Text;
        cap.BorderThickness = new Thickness(on ? 2 : 0);
    }

    private static readonly string Results = Section.Search + "|results";
    private string Asked => Vm.SearchText;
    private int At { get => Math.Clamp(Tv.Col.GetValueOrDefault(Memory), 0, Math.Max(0, _list.Count - 1)); set => Tv.Col[Memory] = value; }
    private string Memory => $"search|{Vm.SearchScope}|{Asked}";

    private TextBlock? _head;
    private void Head() { if (_head != null) _head.Text = _box.Text.Length > 0 ? _box.Text : Vm.SearchScope == SearchScope.Seen ? "I tuoi titoli visti" : "Ricerche suggerite"; }

    public override void Refresh()
    {
        var blank = string.IsNullOrWhiteSpace(Asked);
        var hits = blank ? [] : Vm.SearchHits;
        var channels = hits.Select(h => h.Item).OfType<Channel>().ToList();
        if (blank)
        {
            _list = Vm.SearchScope == SearchScope.Channels ? Vm.ChannelsOf(null).Take(40).ToList<object>()
                : (Vm.Charts ?? []).SelectMany(c => c.Titles).Concat(Vm.HasMovies ? Vm.RecentMovies(40) : []).DistinctBy(t => t.Key)
                    .Where(t => Vm.SearchScope == SearchScope.All || t.IsSeries == (Vm.SearchScope == SearchScope.Series)).Take(40).ToList();
            _tips = [("Cosa guardo?", () => V.Quiz(false)), ("Mi sento fortunato", () => V.Quiz(true)), ("Tutti i canali", () => V.OpenCategory(LibraryMode.Live, CategoryItem.AllId))];
            var (m, s) = (Vm.CategoriesOf(LibraryMode.Movies), Vm.CategoriesOf(LibraryMode.Series));
            for (var i = 0; i < Math.Max(m.Count, s.Count); i++)
            {
                if (i < m.Count) Tip(m[i], LibraryMode.Movies);
                if (i < s.Count) Tip(s[i], LibraryMode.Series);
            }
            void Tip(Category c, LibraryMode mode) => _tips.Add((c.Name, () => V.OpenCategory(mode, c.Id)));
        }
        else
        {
            // I titoli di Jellyfin in mezzo: quelli della lista possono essere centinaia.
            var own = Vm.JellyfinHits;
            var sagas = Vm.FoundSagas();
            _list = [.. sagas.Take(4), .. channels.Take(4), .. own.Take(4), .. Vm.Titles(hits.Select(h => h.Item).OfType<ArtworkItem>()), .. own.Skip(4), .. channels.Skip(4), .. sagas.Skip(4)];
            _tips = [.. hits.Select(h => h.Item).OfType<CategoryHit>().Select(c => (c.Name, (Action)(() => V.OpenCategory(c.Mode, c.Id)))),
                .. channels.Take(12).Select(c => (c.Name, (Action)(() => Write(c.Name))))];
        }
        if (Vm.SearchScope == SearchScope.Seen) _list = Vm.SeenTitles().Matching(Asked).OrderBy(s => s.Name, StringComparer.Ordinal).Select(s => s.Title).ToList();
        _tip = 0;
        if (_zone == 1 && _tips.Count == 0 || _zone == 2 && _list.Count == 0) _zone = 0;

        _side.Children.Clear();
        _tipList = new TvColumn(_tips.Count, 36, 3, 0, i => new Choice(Tv.T(_tips[i].Name, 14, 600), 34, 17, pad: 18, width: 216).Tap(() => { (_zone, _tip) = (1, i); Sync(); Ok(); })) { Width = 216, Height = Tv.H - 308 };
        _side.Children.Add(_tipList);
        _right.Children.Clear();
        _head = Tv.T(null, 18, 500, width: Tv.W - 630);
        Head();
        _right.Children.Add(_head.At(286, 58));
        _scopes.Clear();
        _scopes.AddRange(Scopes.Select((s, i) => Choice.Pill(s.Name, s.Scope == Vm.SearchScope ? "check" : null, 27, 12).Tap(() => { (_zone, _sc) = (3, i); Ok(); })));
        var scopes = Nx.Row(6, [.. _scopes]);
        scopes.HorizontalAlignment = HorizontalAlignment.Right;
        _right.Children.Add(new Grid { Width = 380, Children = { scopes } }.At(Tv.W - Tv.Edge - 380, 57));
        var cols = (int)((Tv.W - 286) / 158);
        _grid = new TvGrid(_list, At, cols, 153, 207, 212, Cell, i => { var same = _zone == 2 && i == At; _zone = 2; At = i; Sync(); if (same) Ok(); }) { Width = Tv.W - 286, Height = Tv.H - 88 };
        _cols = cols;
        _right.Children.Add(_grid.At(286, 88));
        var busy = Vm.IsSearchCatalogLoading || (blank && Vm.Charts == null && Vm.MoviesLoading);
        if (busy) _right.Children.Add(new ContentControl { Style = (Style)FindRes("Spinner") }.At(590, 270));
        else if (_list.Count == 0 && (!blank || Vm.SearchScope == SearchScope.Seen)) _right.Children.Add(Tv.T(blank ? "Nessun titolo." : $"Nessun risultato per \"{Asked}\".", 15, color: Nx.Text2).At(286, 100));
        Sync();
    }

    private static Border Cell(object o)
    {
        var face = (Grid)Tv.Face(o, 153, 207, named: true);
        if (o is Saga) SagaCard.Light(face, 5);
        if (o is Title { Item.OnJellyfin: true }) { var from = Tv.Tags(["Jellyfin"]); from.Margin = new Thickness(6); face.Children.Add(from); }
        return new Border { Clip = Nx.Rounded(153, 207, 5), Child = face };
    }

    private int _cols = 4;
    private static object FindRes(string key) => Application.Current.FindResource(key);

    private void Write(string text) { _box.Text = text; _box.CaretIndex = text.Length; }

    protected override void Sync()
    {
        for (var r = 0; r < _keys.Length; r++) for (var c = 0; c < _keys[r].Length; c++) Light(_keys[r][c], Active && _zone == 0 && r == _kr && c == _kc);
        _tipList?.Set(_tip, Active && _zone == 1);
        _grid?.Set(At, Active && _zone == 2);
        for (var i = 0; i < _scopes.Count; i++) _scopes[i].Set(Active && _zone == 3 && i == _sc);
        if (!Active)
        {
            if (_box.IsKeyboardFocused) Keyboard.Focus(Window.GetWindow(this));
            return;
        }
        if (!_box.IsKeyboardFocused) Dispatcher.BeginInvoke(() => { if (Active) Keyboard.Focus(_box); }, DispatcherPriority.Input);
        V.Say(_zone switch
        {
            0 => _kr == 0 ? new[] { "Spazio", "Cancella", "Ricerca vocale" }[_kc] : Keys[(_kr - 1) * 6 + _kc].ToString(),
            1 => _tips[_tip].Name,
            3 => Scopes[_sc].Name,
            _ => (_list.ElementAtOrDefault(At) is Saga ? "Collezione " : "") + Tv.NameOf(_list.ElementAtOrDefault(At)),
        });
    }

    public override bool Press(Key k)
    {
        var used = true;
        switch (_zone)
        {
            case 0:
                switch (k)
                {
                    case Key.Up: if (_kr == 0) return false; if (_kr == 1) _kc /= 2; _kr--; break;
                    case Key.Down: if (_kr == 6) { if (_tips.Count > 0) _zone = 1; } else { if (_kr == 0) _kc *= 2; _kr++; } break;
                    case Key.Left: if (_kc > 0) _kc--; break;
                    case Key.Right: if (_kc < _keys[_kr].Length - 1) _kc++; else _zone = _list.Count > 0 ? 2 : 3; break;
                    default: if (_box.Text.Length == 0) return false; Write(""); break;
                }
                break;
            case 1:
                switch (k)
                {
                    case Key.Up: if (_tip > 0) _tip--; else _zone = 0; break;
                    case Key.Down: if (_tip < _tips.Count - 1) _tip++; break;
                    case Key.Right: if (_list.Count > 0) _zone = 2; break;
                    case Key.Escape: _zone = 0; break;
                }
                break;
            case 3:
                switch (k)
                {
                    case Key.Left: if (_sc > 0) _sc--; else _zone = 0; break;
                    case Key.Right: if (_sc < Scopes.Length - 1) _sc++; break;
                    case Key.Down: if (_list.Count > 0) _zone = 2; break;
                    case Key.Escape: _zone = 0; break;
                    default: used = false; break;
                }
                break;
            default:
                if (k == Key.Escape) _zone = 0;
                else if (Tv.Step(k, At, _cols, _list.Count) is { } n) At = n;
                else if (k == Key.Left) _zone = 0;
                else if (k == Key.Up) (_zone, _sc) = (3, Array.FindIndex(Scopes, s => s.Scope == Vm.SearchScope));
                else used = false;
                break;
        }
        Sync();
        return used;
    }

    public override void Ok()
    {
        switch (_zone)
        {
            case 0 when _kr > 0: Write(_box.Text + Keys[(_kr - 1) * 6 + _kc]); break;
            case 0 when _kc == 0: if (_box.Text.Length > 0 && !_box.Text.EndsWith(' ')) Write(_box.Text + " "); break;
            case 0 when _kc == 1: if (_box.Text.Length > 0) Write(_box.Text[..^1]); break;
            case 0: _voice(); break;
            case 1: _tips[_tip].Run(); break;
            case 3: Vm.SearchScope = Scopes[_sc].Scope; Refresh(); break;
            default:
                if (_list.ElementAtOrDefault(At) is Title t) V.Open(t);
                else if (_list.ElementAtOrDefault(At) is Channel c) Vm.PlayChannel(c, _list.OfType<Channel>().ToList());
                else if (_list.ElementAtOrDefault(At) is Saga s) { Tv.Col[Results] = 1; V.OpenSaga(s.Open); }
                break;
        }
    }

    /// <summary>Menu: su cancella svuota la ricerca, su un canale apre la sua scheda.</summary>
    public override void Hold()
    {
        if (_zone == 0 && _kr == 0 && _kc == 1) Write("");
        else if (_zone == 2 && _list.ElementAtOrDefault(At) is Channel c) V.Open(c, _list.OfType<Channel>().ToList());
    }
}

/// <summary>"Cosa guardo?": le domande una alla volta, poi i consigli.</summary>
internal sealed class TvQuiz : TvPage
{
    private int _at;
    private TvColumn? _list;
    private TvGrid? _grid;
    private Choice? _more, _again;

    public TvQuiz(TvView v) : base(v)
    {
        // Ascolto debole: chiusa la pagina non resta agganciata.
        PropertyChangedEventManager.AddHandler(Vm, OnVm, "");
        Refresh();
    }

    private void OnVm(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.QuizQuestion) or nameof(MainViewModel.QuizResults) or nameof(MainViewModel.IsQuizLoading)) { _at = 0; Build(); }
    }

    private void Build()
    {
        Children.Clear();
        (_list, _grid, _more, _again) = (null, null, null, null);
        Children.Add(Tv.T(Vm.QuizTitle, 12, 600, Nx.Accent).At(Tv.Edge + 1, 40));
        if (Vm.QuizQuestion is { } q)
        {
            Children.Add(Tv.T(q.Text, 27, 800).At(Tv.Edge + 1, 60));
            Children.Add(Tv.T(Vm.QuizStep, 13, 500, Nx.Text2).At(Tv.Edge + 1, 100));
            _list = new TvColumn(q.Options.Count, 38, 9, 0, i => Choice.Line(q.Options[i].Label, null, null, 372).Tap(() => { _at = i; Sync(); Ok(); })) { Width = 372, Height = Tv.H - 140 };
            Children.Add(_list.At(Tv.Edge - 1, 134));
            Sync();
            return;
        }
        Children.Add(Tv.T(Vm.QuizStep, 27, 800).At(Tv.Edge + 1, 60));
        if (Vm.IsQuizLoading) { Children.Add(new ContentControl { Style = (Style)Application.Current.FindResource("Spinner") }.At(Tv.W / 2 - 22, 240)); return; }
        if (Vm.QuizNote != null) Children.Add(Tv.T(Vm.QuizNote, 13, 500, Nx.Text2).At(Tv.Edge + 1, 100));
        var w = (Tv.W - Tv.Edge * 2 - 25) / 6;
        _grid = new TvGrid(Results, 0, 6, w, 220, 225, o => Nx.Column(new Border { Clip = Nx.Rounded(w, 220, 5), Child = Tv.Face(o, w, 220) }, Tv.T(Tv.NameOf(o), 13, 600, width: w, top: 7)), i => { var same = i == _at; _at = i; Sync(); if (same) Ok(); }) { Width = Tv.W - Tv.Edge, Height = 260 };
        Children.Add(_grid.At(Tv.Edge, 128));
        _more = Choice.Pill(Vm.QuizMoreLabel, "refresh").Tap(() => { _at = Results.Count; Sync(); Ok(); });
        _again = Choice.Pill("Ricomincia", null).Tap(() => { _at = Results.Count + 1; Sync(); Ok(); });
        Children.Add(Nx.Row(8, _more, _again).At(Tv.Edge, 420));
        Sync();
    }

    public override void Refresh() { if (Children.Count == 0) Build(); }

    private IReadOnlyList<object> Results => Vm.Titles(Vm.QuizResults.Select(h => h.Item).OfType<ArtworkItem>());

    // Coi consigli a video: prima i titoli, poi i due pulsanti.
    protected override void Sync()
    {
        if (Vm.QuizQuestion is { } q)
        {
            _list?.Set(_at, Active);
            if (Active && _list != null) V.Say($"{q.Text} {q.Options[_at].Label}");
            return;
        }
        if (_grid == null) return;
        var n = Vm.QuizResults.Count;
        _grid.Set(Math.Min(_at, Math.Max(0, n - 1)), Active && _at < n);
        _more!.Set(Active && _at == n);
        _again!.Set(Active && _at == n + 1);
        if (Active) V.Say(_at < n ? Vm.QuizResults[_at].Title : _at == n ? Vm.QuizMoreLabel : "Ricomincia");
    }

    public override bool Press(Key k)
    {
        if (k == Key.Escape) return false;
        if (Vm.QuizQuestion is { } q) _at = Math.Clamp(_at + (k switch { Key.Down => 1, Key.Up => -1, _ => 0 }), 0, q.Options.Count - 1);
        else if (_grid != null)
        {
            var n = Vm.QuizResults.Count;
            _at = k switch
            {
                Key.Down => Math.Max(_at, n),
                Key.Up => _at >= n && n > 0 ? 0 : _at,
                Key.Right => _at == n - 1 ? _at : Math.Min(_at + 1, n + 1),
                _ => _at == n ? _at : Math.Max(_at - 1, 0),
            };
        }
        Sync();
        return true;
    }

    public override void Ok()
    {
        if (Vm.QuizQuestion is { } q) { Vm.AnswerQuizCommand.Execute(q.Options[_at]); return; }
        if (_grid == null) return;
        var n = Vm.QuizResults.Count;
        if (_at < n) V.Open((Title)Results[_at]);
        else (_at == n ? Vm.QuizMoreCommand : (System.Windows.Input.ICommand)Vm.QuizRestartCommand).Execute(null);
    }
}
