using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using IPTVISION.Models;
using IPTVISION.Services;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

internal sealed partial class BrowseView
{
    /// <summary>La pagina aperta: scorre tutta insieme, col fondo dorato in cima.</summary>
    private sealed class Page : Grid
    {
        public readonly SmoothScroll Scroll = new();
        public readonly BlockPanel Blocks = new();
        public required string Key { get; init; }

        public Page(BrowseView v, bool glow)
        {
            var g = new Grid();
            if (glow)
                g.Children.Add(new Border
                {
                    Height = 900, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
                    Background = Nx.Radial(new Point(v.W / 2, -.14 * v.H), 1.2 * v.W, .7 * v.H + 80, ("#B06B521B", 0), ("#B06B521B", .19), ("#733A2C0F", .6), ("#003A2C0F", 1)),
                });
            Blocks.Margin = new Thickness(0, v.Head, 0, 60);
            g.Children.Add(Blocks);
            Scroll.Content = g;
            Children.Add(Scroll);
        }
    }

    private static readonly Dictionary<string, double> Scrolls = [];
    private Section? _scrollsOf;
    private string? _lastKey;
    private static readonly Random Dice = new();
    /// <summary>Il titolo grande di ogni pagina: scelto una volta, cambia alla prossima apertura dell'app.</summary>
    private static readonly Dictionary<Section, string> HeroPick = [];
    private Page? _page;
    private FrameworkElement? _fixed;

    private void Refresh()
    {
        if (ActualWidth < 100 || !Vm.IsLoggedIn) return;
        var s = Vm.Section;
        var fixedPage = s switch { Section.Settings => SettingsPage, Section.Downloads => DownloadsPage, _ => null };
        if (fixedPage != null)
        {
            if (_fixed == fixedPage && _pages.Children.Contains(fixedPage)) return;
            ClosePreview();
            _pages.Children.Clear();
            _page = null;
            _fixed = fixedPage;
            _scrollsOf = s;
            Scrolls.Clear();
            fixedPage.Margin = new Thickness(0, Head, 0, 0);
            // Appena usciti dalla modalità TV le impostazioni possono essere ancora là.
            (fixedPage.Parent as Panel)?.Children.Remove(fixedPage);
            _pages.Children.Add(fixedPage);
            Nx.FadeIn(fixedPage);
            Solid(false);
            return;
        }
        _fixed = null;
        var shelf = s == Section.Jellyfin ? Vm.JellyfinShelf : null;
        var open = s is Section.Movies or Section.Series or Section.Live && Vm.IsCategoryOpen || shelf != null || Vm.SagaOpen != null;
        var key = s + (s == Section.Categories ? "/" + Vm.CategoryKind : "") + (open ? "/" + (Vm.SagaOpen ?? shelf?.Id ?? Vm.SelectedCategory!.Id) : "");
        if (s != _scrollsOf) (_seenText, _seenSeries) = ("", null);
        var (blocks, start) = s switch
        {
            _ when Vm.SagaOpen is { } saga => (SagaPage(saga), -1),
            Section.Live => open ? ChannelGrid() : (LiveHome(), -1),
            Section.Movies or Section.Series => (open ? TitleGrid() : TitlesPage(s), -1),
            Section.Categories => (CategoriesPage(), -1),
            Section.New => (NewPage(), -1),
            Section.Jellyfin => (shelf != null ? JellyfinGrid(shelf) : JellyfinPage(), -1),
            Section.Seen => (SeenPage(), -1),
            Section.MyList => (MyListPage(), -1),
            Section.Search => (SearchPage(), -1),
            _ => (TitlesPage(s), -1),
        };
        // Due pezzi uguali (la stessa categoria due volte nella lista) avrebbero la stessa chiave.
        blocks = blocks.Select((b, i) => b with { Key = b.Key + "#" + (b.Key.StartsWith('!') ? "" : i) }).ToList();
        if (_page?.Key == key)
        {
            _page.Blocks.Set(blocks, W);
            _page.Blocks.Look(_page.Scroll.VerticalOffset - Head, H);
            return;
        }
        // Una pagina nuova parte dall'alto; il punto si ritrova solo tornando da una categoria.
        if (s != _scrollsOf && !Vm.IsFromCategories) Scrolls.Clear();
        else if (open && key != _lastKey && _lastKey?.StartsWith(key + "/", StringComparison.Ordinal) != true) Scrolls.Remove(key);
        (_scrollsOf, _lastKey) = (s, key);
        ClosePreview();
        var page = new Page(this, !open && s is not (Section.Categories or Section.New or Section.Seen or Section.MyList or Section.Search)) { Key = key };
        _page = page;
        _pages.Children.Clear();
        _pages.Children.Add(page);
        page.Blocks.Set(blocks, W);
        Solid(false);
        page.Scroll.ScrollChanged += (_, e) =>
        {
            if (_page != page || e.OriginalSource != page.Scroll) return;
            page.Blocks.Look(e.VerticalOffset - Head, H);
            Scrolls[key] = e.VerticalOffset;
            Solid(e.VerticalOffset > 0);
            if (e.VerticalChange != 0) HidePreview();
        };
        var y = Scrolls.TryGetValue(key, out var saved) ? saved : start > 0 ? page.Blocks.TopOf(start) - 120 : 0;
        page.Blocks.Look(y - Head, H);
        page.Scroll.ScrollToVerticalOffset(y);
        Nx.FadeIn(page);
    }

    private void Solid(bool on)
    {
        if (_solid == on) return;
        _solid = on;
        Nx.Anim(_headSolid, OpacityProperty, null, on ? 1 : 0, .4);
    }

    // ---------- Pezzi comuni ----------

    private static string Sig(IEnumerable<Title> l) => string.Join(',', l.Select(t => t.Key + (t.Card != null ? "+" : "") + (int)(t.Progress * 100)));

    private Block RowOf(string id, string title, IReadOnlyList<Title> titles, Func<Title, CardBase> card, Action? all = null, Action? edit = null) =>
        new($"{id}|{title}|{Sig(titles)}", RowView.HeightFor(Math.Round(CardW * .5625)), () => new RowView(this, Vm.Section + ":" + id, title, titles.Select(card).ToList(), all, edit));

    private Block TopRow(string id, string title, IReadOnlyList<Title> titles) =>
        new($"{id}|{title}|{Sig(titles)}", RowView.HeightFor(Math.Round(CardW * 5 / 7)), () => new RowView(this, Vm.Section + ":" + id, title, titles.Take(10).Select((t, i) => (CardBase)new RankCard(this, t, i + 1, CardW)).ToList()));

    private Block Skeleton(int n) => new("!skel" + n, RowView.HeightFor(Math.Round(CardW * .5625)), () =>
    {
        var c = new Canvas();
        for (var i = 0; i < N; i++)
        {
            var b = new Border { Width = CardW, Height = Math.Round(CardW * .5625), CornerRadius = new CornerRadius(12), Background = Nx.SurfacePressed, Opacity = .55 };
            Canvas.SetLeft(b, Pad + i * (CardW + 8));
            Canvas.SetTop(b, 32 + RowView.HeaderHeight + 4);
            var a = new System.Windows.Media.Animation.DoubleAnimation(.55, 1, TimeSpan.FromSeconds(.9)) { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(i * .2) };
            b.BeginAnimation(OpacityProperty, a);
            c.Children.Add(b);
        }
        return c;
    });

    private Block Note(string text, Brush? color = null) => new("note|" + text, double.NaN, () => Nx.T(text, 14, color: color ?? Nx.Text2, clamp: 0, margin: new Thickness(Pad, 20, Pad, 0)));

    private Block Heading(string text, double margin = 32, Action? edit = null) => new("head|" + text, margin + RowView.HeaderHeight + 4, () =>
    {
        var h = RowView.Header(this, text, null, edit).Row;
        h.Margin = new Thickness(Pad, margin, Pad, 0);
        return h;
    });

    /// <summary>Righe di una griglia: quante colonne ci stanno, o quante ne servono.</summary>
    private IEnumerable<Block> Grid<T>(string id, IReadOnlyList<T> items, Func<T, string> key, Func<T, double, CardBase> card, int columns = 0)
    {
        var inner = W - 2 * Pad;
        if (columns == 0) columns = Math.Max(1, (int)((inner + 8) / 238));
        var w = Math.Floor((inner - (columns - 1) * 8) / columns);
        for (var i = 0; i < items.Count; i += columns)
        {
            var at = i;
            var part = Math.Min(columns, items.Count - at);
            yield return new Block($"{id}|{at}|{string.Join(',', Enumerable.Range(at, part).Select(n => key(items[n])))}", Math.Round(w * .5625) + 20, () =>
            {
                var row = new Canvas();
                for (var n = 0; n < part; n++)
                {
                    var c = card(items[at + n], w);
                    c.Load();
                    Canvas.SetLeft(c, Pad + n * (w + 8));
                    row.Children.Add(c);
                }
                return row;
            });
        }
    }

    private int GridColumns => W < 1100 ? 4 : 5;

    /// <summary>Titolo della pagina con a destra i suoi comandi.</summary>
    private Block TitleBar(string key, string title, FrameworkElement? menu, Action? back = null, params FrameworkElement[] right) => new("!title|" + key, 66, () =>
    {
        var name = Nx.T(title, 24, FontWeights.Medium, line: 31);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.MaxWidth = W * .45;
        var arrow = back == null ? null : new Tap(back, "Indietro") { Width = 48, Height = 48, CornerRadius = new CornerRadius(24), Hover = Nx.Glass, Child = new Glyph("arrow_back", 24) { HorizontalAlignment = HorizontalAlignment.Center }, VerticalAlignment = VerticalAlignment.Center };
        var g = new Grid { Margin = new Thickness(Pad, 0, Pad, 0), Children = { Nx.Row(16, arrow, name, menu) } };
        if (right.Length > 0) { var r = Nx.Row(8, right); r.HorizontalAlignment = HorizontalAlignment.Right; r.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(r); }
        return g;
    });

    private double DropHeight => Math.Min(612, H * .66);

    private DropMenu Genres(LibraryMode mode, string? current)
    {
        var all = mode switch { LibraryMode.Movies => "Tutti i film", LibraryMode.Series => "Tutte le serie", _ => "Tutti i canali" };
        var items = new List<(string, string, bool)>();
        if (mode == LibraryMode.Live) items.Add((CategoryItem.FavoritesId, "Preferiti", current == CategoryItem.FavoritesId));
        items.Add((CategoryItem.AllId, all, current == CategoryItem.AllId));
        items.AddRange(Ordered(Vm, mode).Select(c => (c.Id, c.Name, c.Id == current)));
        return new DropMenu(mode == LibraryMode.Live ? "Categorie" : "Generi", items, id => Vm.OpenCategoryPage(mode, id), maxHeight: DropHeight);
    }

    // ---------- Home, Serie, Film ----------

    private List<Block> TitlesPage(Section s)
    {
        bool? series = s switch { Section.Series => true, Section.Movies => false, _ => null };
        bool Pass(Title t) => series == null || t.IsSeries == series;
        var blocks = new List<Block>();
        if (series is { } k) blocks.Add(TitleBar($"{s}{Vm.CatalogVersion}", k ? "Serie TV" : "Film", Genres(k ? LibraryMode.Series : LibraryMode.Movies, null)));

        var ready = series switch { true => Vm.HasSeries, false => Vm.HasMovies, _ => Vm.HasMovies || Vm.HasSeries };
        var loading = series switch { true => Vm.SeriesLoading, false => Vm.MoviesLoading, _ => Vm.MoviesLoading || Vm.SeriesLoading };
        if (!ready)
        {
            if (loading) blocks.AddRange([EmptyHero(), Skeleton(0), Skeleton(1)]);
            else blocks.Add(Note(series switch { true => "Nessuna serie su questo account.", false => "Nessun film su questo account.", _ => "Nessun film o serie su questo account: i canali sono in Canali live." }));
            return blocks;
        }

        var pending = Vm.Charts == null;
        var charts = (Vm.Charts ?? []).Select(c => c with { Titles = c.Titles.Where(Pass).ToList() }).Where(c => c.Titles.Count >= (c.Top ? 5 : 4)).ToList();
        var cont = Vm.ContinueTitles().Where(Pass).ToList();
        var mine = Vm.MyListTitles().Where(Pass).ToList();
        var recent = series != true && Vm.HasMovies ? Vm.RecentMovies(40) : [];
        var fresh = recent.Where(MainViewModel.IsRecent).Select(t => t.Key).ToHashSet();
        var top = charts.FirstOrDefault(c => c.Top)?.Titles.Take(10).Select(t => t.Key).ToHashSet() ?? [];
        CardBase Card(Title t) => new TitleCard(this, t, CardW, badge: fresh.Contains(t.Key) ? "Aggiunto di recente" : null, top: top.Contains(t.Key));

        blocks.Add(pending ? EmptyHero() : Hero(s, charts, recent.Count > 0 ? recent : Vm.TitlesOf(true, null), fresh));
        if (Vm.ChartsError is { } err) blocks.Add(Note(err + " Controlla la chiave in Impostazioni.", Nx.Danger));
        if (cont.Count > 0) blocks.Add(RowOf("cont", "Continua a guardare", cont, t => new TitleCard(this, t, CardW, play: true, onRemove: () => AskRemove(t, false))));
        if (pending) blocks.AddRange([Skeleton(0), Skeleton(1)]);
        foreach (var c in charts.Take(2)) blocks.Add(ChartRow(c, series, Card));
        if (Vm.SagasOf(s) is { Count: > 0 } sagas) blocks.Add(SagaRow(sagas));
        if (mine.Count > 0) blocks.Add(RowOf("mine", "La mia lista", mine, t => new TitleCard(this, t, CardW, onRemove: () => AskRemove(t, true))));
        if (recent.Count > 0) blocks.Add(RowOf("recent", "Aggiunti di recente", recent, Card, () => Vm.OpenCategoryPage(LibraryMode.Movies, CategoryItem.AllId)));
        foreach (var c in charts.Skip(2)) blocks.Add(ChartRow(c, series, Card));

        // Home: una categoria di film, una di serie, e così via.
        var m = series == true ? [] : Vm.CategoriesOf(LibraryMode.Movies).Select(c => (c, false)).ToList();
        var t = series == false ? [] : Vm.CategoriesOf(LibraryMode.Series).Select(c => (c, true)).ToList();
        for (var i = 0; i < Math.Max(m.Count, t.Count); i++)
        {
            if (i < m.Count) blocks.Add(CategoryRow(m[i].c, false, Card));
            if (i < t.Count) blocks.Add(CategoryRow(t[i].c, true, Card));
        }
        return blocks;
    }

    public void AskRemove(Title t, bool mine) => _dialogs.Alert(mine ? "Rimuovere dalla mia lista?" : "Rimuovere da Continua a guardare?", t.Name, "Rimuovi", Nx.Danger,
        () => { if (mine) Vm.ToggleMyList(t.Item); else Vm.RemoveFromContinue(t.Item); });

    private Block ChartRow(Chart c, bool? series, Func<Title, CardBase> card) => c.Top
        ? TopRow(c.Id, $"Top 10 {series switch { true => "delle serie TV ", false => "dei film ", _ => "" }}di oggi", c.Titles.Take(10).ToList())
        : RowOf(c.Id, c.Name, c.Titles.Take(40).ToList(), card);

    private Block CategoryRow(Category c, bool series, Func<Title, CardBase> card)
    {
        var id = (series ? "tv" : "movie") + c.Id;
        // I titoli si leggono solo quando la riga sta per vedersi.
        return new Block($"{id}|{Vm.CatalogVersion}|{Vm.Charts?.Count}", RowView.HeightFor(Math.Round(CardW * .5625)), () =>
            new RowView(this, Vm.Section + ":" + id, c.Name, Vm.TitlesOf(series, c.Id).Take(36).Select(card).ToList(), () => Vm.OpenCategoryPage(series ? LibraryMode.Series : LibraryMode.Movies, c.Id)));
    }

    // ---------- Collezioni ----------

    private Block SagaRow(IReadOnlyList<Saga> sagas) => new("sagas|" + string.Join(',', sagas.Select(s => s.Row.Id + s.Count)), RowView.HeightFor(Math.Round(CardW * .5625)), () =>
        new RowView(this, Vm.Section + ":sagas", "Collezioni", sagas.Take(40).Select(s => (CardBase)new SagaCard(this, s, CardW, s.Row.Id)).ToList(), () => Vm.OpenSaga(Tmdb.Sagas)));

    /// <summary>I titoli di una collezione, dal primo uscito, oppure tutte le collezioni.</summary>
    private List<Block> SagaPage(string open)
    {
        var (title, list, loading) = Vm.SagaPage(Vm.Section, open);
        var blocks = new List<Block> { TitleBar($"{open}|{title}", title, null, () => Vm.OpenSaga(MainViewModel.SagaBefore(open))) };
        if (list.Count == 0) blocks.Add(loading ? Skeleton(0) : Note("Nessun contenuto."));
        blocks.AddRange(Grid("g", list, o => o is Title t ? t.Key + (int)(t.Progress * 100) : ((Saga)o).Row.Id, (o, w) => o is Title t ? new TitleCard(this, t, w) : new SagaCard(this, (Saga)o, w, $"{Tmdb.Sagas}/{((Saga)o).Row.Id}")));
        return blocks;
    }

    // ---------- Il titolo grande in cima ----------

    private double HeroH => Math.Round(Math.Max(420, Math.Min(.425 * W, .78 * H)));

    private Block EmptyHero() => new("!hero", HeroH + 8, () => new Border { Margin = new Thickness(Pad, 8, Pad, 0), CornerRadius = new CornerRadius(24), Background = Nx.Surface });

    private Block Hero(Section s, List<Chart> charts, IReadOnlyList<Title> spare, HashSet<string> fresh)
    {
        var pool = charts.Take(3).SelectMany(c => c.Titles.Take(12)).Where(t => t.Card is { Backdrop: not null, Overview.Length: > 0 }).ToList();
        if (pool.Count == 0) pool = spare.Take(12).ToList();
        if (pool.Count == 0) return EmptyHero();
        var t = pool.FirstOrDefault(x => x.Key == HeroPick.GetValueOrDefault(s)) ?? pool[Dice.Next(pool.Count)];
        HeroPick[s] = t.Key;
        var rank = (charts.FirstOrDefault(c => c.Top)?.Titles.ToList().FindIndex(x => x.Key == t.Key) ?? -1) + 1;
        return new Block($"!hero|{t.Key}|{rank}", HeroH + 8, () => HeroCard(t, rank, fresh.Contains(t.Key)));
    }

    private Grid HeroFrame(out Grid art, out StackPanel text)
    {
        var (w, h) = (W - 2 * Pad, HeroH);
        art = new Grid { ClipToBounds = true };
        text = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(40) };
        return new Grid
        {
            Width = w, Height = h, Margin = new Thickness(0, 8, 0, 0), Background = Nx.Surface, Clip = Nx.Rounded(w, h, 24),
            Children =
            {
                art,
                new Border { Background = Nx.Linear(77, w, h, ("#B8000000", 0), ("#00000000", .62)) },
                new Border { Background = Nx.Linear(0, w, h, ("#73000000", 0), ("#00000000", .4)) },
                text,
                new Border { BorderBrush = Nx.B("#0AFFFAF0"), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(24), IsHitTestVisible = false },
            },
        };
    }

    private double HeroTitle => Math.Clamp(.042 * W, 32, 68);
    private double HeroText => Math.Clamp(.0125 * W, 16, 20);

    private TextBlock HeroPlot(string text) { var p = Nx.T(text, HeroText, line: HeroText * 1.4, clamp: 3, margin: new Thickness(0, 12, 0, 0)); p.MaxWidth = 580; p.HorizontalAlignment = HorizontalAlignment.Left; return p; }

    private Grid Actions(StackPanel buttons, params (string? Strong, string Text)?[] calls)
    {
        var g = new Grid { Margin = new Thickness(0, 32, 0, 0), Children = { buttons } };
        if (W < 1100) return g;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        foreach (var c in calls.Where(c => c != null).Select(c => c!.Value))
        {
            var text = Nx.T(c.Text, 13, FontWeights.Medium, line: 20);
            text.MaxWidth = 260;
            row.Children.Add(new Border { Background = Nx.B("#80000000"), CornerRadius = new CornerRadius(8), Padding = new Thickness(8), Margin = new Thickness(8, 0, 0, 0), Child = Nx.Row(6, c.Strong == null ? null : Nx.T(c.Strong, 13, FontWeights.Bold, Nx.Accent, 20), text) });
        }
        g.Children.Add(row);
        return g;
    }

    private FrameworkElement HeroCard(Title t, int rank, bool fresh)
    {
        var frame = HeroFrame(out var art, out var text);
        text.Children.Add(Actions(Nx.Row(12, Nx.Pill("Riproduci", "play_arrow", true, () => Play(t)), Nx.Pill("Altre info", null, false, () => Open(t.Item))),
            fresh ? (null, "Aggiunto di recente") : null, rank is > 0 and <= 10 ? ("TOP 10", $"Al n° {rank} di oggi") : null));
        _ = Fill();
        return frame;

        async Task Fill()
        {
            var card = await TitleArt.CardOf(t);
            var images = await TitleArt.ArtOf(card);
            var scene = Tmdb.Img(card?.Backdrop, "w1280");
            var pic = Nx.Pic(scene ?? t.Poster ?? Tmdb.Img(card?.Poster), W - 2 * Pad, then: _ => { });
            var zoom = new ScaleTransform(1, 1);
            pic.RenderTransform = zoom;
            pic.RenderTransformOrigin = new Point(.5, .3);
            pic.VerticalAlignment = VerticalAlignment.Top;
            // object-position 50% 22%: della scena, più alta del riquadro, si vede la parte alta.
            pic.Margin = new Thickness(0, -.22 * Math.Max(0, (W - 2 * Pad) * .5625 - HeroH), 0, 0);
            Nx.Anim(zoom, ScaleTransform.ScaleXProperty, 1.15, 1, .6);
            Nx.Anim(zoom, ScaleTransform.ScaleYProperty, 1.15, 1, .6);
            art.Children.Add(pic);

            var title = Nx.Big(card?.Title is { Length: > 0 } s ? s : t.Name, HeroTitle);
            title.MaxWidth = (W - 2 * Pad - 80) * .62;
            var year = card?.Year ?? t.Year;
            var dots = Nx.Dots([t.IsSeries ? "Serie" : "Film", card?.Genres?.FirstOrDefault(), year is { Length: >= 4 } ? year[..4] : null, t.Rating > 0 ? "★ " + t.Rating.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : null], FontWeights.Medium);
            dots.Margin = new Thickness(0, 20, 0, 0);
            var plot = card?.Overview is { Length: > 0 } o ? o : t.Plot;
            var i = 0;
            text.Children.Insert(i++, Mark(images.Logo, title, Math.Min(483, (W - 2 * Pad) * .46), HeroH * .34));
            text.Children.Insert(i++, dots);
            if (plot != null) text.Children.Insert(i, HeroPlot(plot));
        }
    }

    /// <summary>Il logo del titolo; il nome scritto se non c'è o non arriva.</summary>
    private static FrameworkElement Mark(string? logo, TextBlock title, double maxW, double maxH)
    {
        if (logo == null) return title;
        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        var pic = Nx.Pic(Tmdb.Img(logo, "w500"), 500, Stretch.Uniform, failed: () => { g.Children.Clear(); g.Children.Add(title); });
        RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.HighQuality);
        (pic.MaxWidth, pic.MaxHeight) = (maxW, maxH);
        g.Children.Add(pic);
        return g;
    }

    // ---------- Una categoria di film o serie ----------

    private List<Block> TitleGrid()
    {
        var mode = Vm.Mode;
        var cat = Vm.SelectedCategory!;
        var list = Vm.OpenCategoryTitles();
        var all = mode == LibraryMode.Movies ? "Tutti i film" : "Tutte le serie";
        var blocks = new List<Block> { TitleBar($"{cat.Id}|{Vm.SelectedSort?.Value}|{Vm.CatalogVersion}", cat.Id == CategoryItem.AllId ? all : cat.Name, Genres(mode, cat.Id), () => Vm.CloseCategoryCommand.Execute(null), SortButton(Vm.SortOptions, Vm.SelectedSort, o => Vm.SelectedSort = o)) };
        if (list.Count == 0) blocks.Add(Vm.IsLibraryLoading ? Skeleton(0) : Note("Nessun contenuto."));
        blocks.AddRange(Grid("g", list, t => t.Key, (t, w) => new TitleCard(this, t, w)));
        return blocks;
    }

    private static Tap SortButton(IReadOnlyList<SortOption> options, SortOption? now, Action<SortOption> pick)
    {
        var row = Nx.Row(8, new Glyph("sort", 18, Nx.Text2), Nx.T(now?.Label, 13));
        foreach (FrameworkElement e in row.Children) e.VerticalAlignment = VerticalAlignment.Center;
        Tap b = null!;
        b = new Tap(() =>
        {
            var menu = new ContextMenu { PlacementTarget = b, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var o in options)
            {
                var mi = new MenuItem { Header = o.Label, IsChecked = o == now };
                mi.Click += (_, _) => pick(o);
                menu.Items.Add(mi);
            }
            menu.IsOpen = true;
        }, "Ordina") { Height = 38, Padding = new Thickness(12, 0, 12, 0), CornerRadius = new CornerRadius(10), Normal = Nx.Surface, Hover = Nx.SurfacePressed, Child = row };
        return b;
    }

    // ---------- Nuovi e popolari, Il mio D Vision ----------

    private List<Block> NewPage()
    {
        if (!Vm.HasMovies && !Vm.HasSeries) return Vm.MoviesLoading || Vm.SeriesLoading ? [Skeleton(0), Skeleton(1), Skeleton(2)] : [Note("Nessun film o serie su questo account.")];
        var blocks = new List<Block>();
        var recent = Vm.RecentMovies(60);
        if (recent.Count > 0) blocks.Add(RowOf("recent", "Aggiunti di recente", recent, t => new TitleCard(this, t, CardW, badge: "Aggiunto di recente")));
        if (Vm.Charts == null) { blocks.AddRange([Skeleton(0), Skeleton(1)]); return blocks; }
        foreach (var series in new[] { true, false })
        {
            string[] ids = ["top", "trend", series ? "popt" : "popm"];
            var top = Vm.Charts.Where(c => ids.Contains(c.Id)).SelectMany(c => c.Titles).Where(t => t.IsSeries == series).DistinctBy(t => t.Key).Take(10).ToList();
            if (top.Count >= 5) blocks.Add(TopRow("top" + series, series ? "Top 10 delle serie TV di oggi" : "Top 10 dei film di oggi", top));
        }
        foreach (var c in Vm.Charts.Where(c => c.Id is "trend" or "popm" or "popt" or "best" && c.Titles.Count > 3))
            blocks.Add(RowOf(c.Id, c.Name, c.Titles.Take(40).ToList(), t => new TitleCard(this, t, CardW)));
        return blocks;
    }

    private Block Nothing(string icon, string text) => new("nothing|" + icon, 180, () =>
    {
        var t = Nx.T(text, 16, color: Nx.Soft, margin: new Thickness(0, 16, 0, 0));
        t.HorizontalAlignment = HorizontalAlignment.Center;
        var c = Nx.Column(new Glyph(icon, 52, Nx.Accent), t);
        c.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Margin = new Thickness(Pad, 0, Pad, 0), CornerRadius = new CornerRadius(12), Background = Nx.Surface, Child = c };
    });

    private List<Block> MyListPage()
    {
        if (!Vm.HasMovies && !Vm.HasSeries && (Vm.MoviesLoading || Vm.SeriesLoading)) return [Skeleton(0), Skeleton(1)];
        var (cont, rest, lists) = (Vm.ContinueTitles(), Vm.UnlistedTitles(), Vm.Playlists);
        var blocks = new List<Block>();
        if (cont.Count > 0) blocks.Add(RowOf("cont", "Continua a guardare", cont, t => new TitleCard(this, t, CardW, play: true, onRemove: () => AskRemove(t, false))));
        else blocks.AddRange([Heading("Continua a guardare"), Nothing("history", "Riprendi da dove hai lasciato.")]);
        // Con le playlist "La mia lista" è il titolo sopra di loro, e in fondo restano i titoli che non stanno in nessuna.
        if (lists.Count > 0) blocks.Add(new Block("group|La mia lista", 84, () => Nx.T("La mia lista", 32, FontWeights.Bold, line: 40, margin: new Thickness(Pad, 44, Pad, 0))));
        foreach (var (id, name) in lists)
        {
            void Edit() => PlaylistDialogs.Edit(Vm, _dialogs, id);
            var titles = Vm.PlaylistTitles(id);
            var channels = Vm.PlaylistChannels(id);
            if (titles.Count > 0) blocks.Add(RowOf("pl" + id, name, titles, t => new TitleCard(this, t, CardW, onRemove: () => _dialogs.Alert($"Rimuovere da {name}?", t.Name, "Rimuovi", Nx.Danger, () => Vm.TogglePlaylist(id, t.Item))), edit: Edit));
            if (channels.Count > 0) blocks.Add(ChannelRowOf(CategoryItem.PlaylistPrefix + id, name, channels, Edit));
            // "Da rivedere" coi soli episodi, che si vedono nella loro serie, non ha niente da mostrare.
            if (titles.Count + channels.Count == 0 && id != PositionStore.AgainId) blocks.AddRange([Heading(name, edit: Edit), Note("Ancora vuota: tieni premuto + su un film o una serie, o usa il pulsante playlist di un canale.")]);
        }
        if (rest.Count > 0 || lists.Count == 0) blocks.Add(Heading(lists.Count > 0 ? "Altri titoli" : "La mia lista"));
        if (rest.Count > 0) blocks.AddRange(Grid("mine", rest, t => t.Key + (int)(t.Progress * 100), (t, w) => new TitleCard(this, t, w, onRemove: () => AskRemove(t, true)), GridColumns));
        else if (lists.Count == 0) blocks.Add(Nothing("add", "Aggiungi film e serie con + dalla loro scheda. Tieni premuto + per dividerli in playlist."));
        return blocks;
    }

    // ---------- Visti ----------

    private string _seenText = "";
    private bool? _seenSeries;

    private static string Count(int n) => n == 1 ? "1 titolo" : $"{n} titoli";

    /// <summary>Film e serie visti fino in fondo, mese per mese; la casella in alto trova un titolo a ogni lettera.</summary>
    private List<Block> SeenPage()
    {
        if (!Vm.HasMovies && !Vm.HasSeries && (Vm.MoviesLoading || Vm.SeriesLoading)) return [Skeleton(0), Skeleton(1)];
        var all = Vm.SeenTitles();
        if (all.Count == 0) return [Heading("Visti"), Nothing("check", "Qui restano i film e le serie che hai finito di guardare, mese per mese.")];
        var blocks = new List<Block>
        {
            // La chiave non cambia mentre si scrive: la casella resta la stessa e tiene il cursore.
            TitleBar("seen" + all.Count, "Visti", SeenBox($"Cerca tra {Count(all.Count)}")),
            new("!seenkind|" + _seenSeries, 46, () =>
            {
                var p = Nx.Row(0, new[] { ((bool?)null, "Tutti"), (false, "Film"), (true, "Serie") }.Select(k => (UIElement)Nx.Chip(k.Item2, null, _seenSeries == k.Item1, () => { _seenSeries = k.Item1; Refresh(); })).ToArray());
                p.Margin = new Thickness(Pad, 4, Pad, 0);
                return p;
            }),
        };
        var groups = SeenTitles.Groups(all.Matching(_seenText).Where(s => _seenSeries == null || s.Title.IsSeries == _seenSeries));
        foreach (var (name, titles) in groups)
        {
            blocks.Add(Heading($"{name}  ·  {Count(titles.Count)}", 20));
            blocks.AddRange(Grid("seen", titles, t => t.Key, (t, w) => new TitleCard(this, t, w), GridColumns));
        }
        if (groups.Count == 0) blocks.Add(Note(!string.IsNullOrWhiteSpace(_seenText) ? $"Tra i titoli visti non c'è \"{_seenText.Trim()}\"." : _seenSeries == true ? "Nessuna serie finita." : "Nessun film visto."));
        return blocks;
    }

    private Border SeenBox(string hint)
    {
        var box = new TextBox
        {
            Text = _seenText, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Nx.Text, CaretBrush = Nx.Accent, FontSize = 16, FontFamily = Nx.Inter, VerticalContentAlignment = VerticalAlignment.Center,
            Template = PlainBox(), Margin = new Thickness(12, 0, 4, 0),
        };
        System.Windows.Automation.AutomationProperties.SetName(box, "Cerca tra i titoli visti");
        var empty = Nx.T(hint, 16, color: Nx.Text3, margin: new Thickness(14, 0, 0, 0));
        (empty.VerticalAlignment, empty.IsHitTestVisible) = (VerticalAlignment.Center, false);
        var clear = new Tap(() => { box.Clear(); box.Focus(); }, "Cancella") { Child = new Glyph("close", 22), Width = 22 };
        void Show() => (empty.Visibility, clear.Visibility) = box.Text.Length == 0 ? (Visibility.Visible, Visibility.Hidden) : (Visibility.Hidden, Visibility.Visible);
        Show();
        box.TextChanged += (_, _) => { _seenText = box.Text; Show(); Refresh(); };
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && box.Text.Length > 0) { box.Clear(); e.Handled = true; } };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        SetColumn(empty, 1); SetColumn(box, 1); SetColumn(clear, 2);
        foreach (var e in new UIElement[] { new Glyph("search", 24), empty, box, clear }) g.Children.Add(e);
        return new Border { Width = Math.Min(420, W * .4), Height = 46, CornerRadius = new CornerRadius(23), BorderThickness = new Thickness(1), BorderBrush = Nx.Edge, Background = Nx.B("#BF000000"), Padding = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Child = g };
    }

    // ---------- Jellyfin: come la Home, coi titoli del server di chi guarda ----------

    private DropMenu JellyfinShelves(IReadOnlyList<Jellyfin.Shelf> all, string? current) =>
        new("Sfoglia", all.Select(x => (x.Id, x.Title, x.Id == current)).ToList(), id => Vm.OpenJellyfinShelf(all.First(x => x.Id == id)), maxHeight: DropHeight);

    private List<Block> JellyfinPage()
    {
        if (Vm.Jellyfin is not { } j) return [];
        var shelves = j.Shelves;
        // Cambia quando librerie e generi vengono riletti: anche le righe sono nuove.
        var version = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(shelves);
        var blocks = new List<Block> { TitleBar($"jf{version}", "Jellyfin", shelves is { Count: > 0 } ? JellyfinShelves(shelves, null) : null) };
        if (shelves == null)
        {
            if (j.Error == null) blocks.AddRange([EmptyHero(), Skeleton(0), Skeleton(1)]);
            else blocks.AddRange([Note(j.Error, Nx.Danger), new Block("retry", 72, () =>
            {
                var b = Nx.Action("Riprova", "refresh", false, () => { j.Refresh(again: true); Refresh(); });
                (b.HorizontalAlignment, b.VerticalAlignment, b.Margin) = (HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Pad, 20, 0, 0));
                return b;
            })]);
            return blocks;
        }
        if (j.Recent.Count == 0 && shelves.Count == 0) { blocks.Add(Note("Qui non c'è ancora nessun film e nessuna serie.")); return blocks; }
        var fresh = j.Recent.Where(MainViewModel.IsRecent).Select(t => t.Key).ToHashSet();
        var best = j.Recent.Where(t => t.Card is { Backdrop: not null, Overview.Length: > 0 }).ToList();
        blocks.Add(Hero(Section.Jellyfin, [], best.Count > 0 ? best : j.Recent, fresh));
        if (j.Error is { } err) blocks.Add(Note(err, Nx.Danger));
        if (j.Resume.Count > 0) blocks.Add(RowOf("cont", "Continua a guardare", j.Resume, t => new TitleCard(this, t, CardW, play: true, onRemove: () => AskRemove(t, false))));
        if (j.Mine.Count > 0) blocks.Add(RowOf("mine", "La mia lista", j.Mine, t => new TitleCard(this, t, CardW, onRemove: () => AskRemove(t, true))));
        if (j.Recent.Count > 0) blocks.Add(RowOf("recent", "Aggiunti di recente", j.Recent, t => new TitleCard(this, t, CardW, badge: fresh.Contains(t.Key) ? "Aggiunto di recente" : null)));
        if (j.Sagas.Count > 0) blocks.Add(SagaRow(j.Sagas));
        blocks.AddRange(shelves.Where(x => !j.IsThin(x)).Select(x => new Block($"{x.Id}|{version}", RowView.HeightFor(Math.Round(CardW * .5625)), () => JellyfinRow(j, x))));
        return blocks;
    }

    /// <summary>Una libreria o un genere: i titoli si chiedono solo quando la riga sta per vedersi.</summary>
    private FrameworkElement JellyfinRow(Jellyfin j, Jellyfin.Shelf shelf)
    {
        var row = j.Row(shelf);
        if (row.IsCompleted) return Ready();
        var host = new Grid { Children = { Skeleton(0).Build() } };
        _ = Wait();
        return host;

        FrameworkElement Ready() => row.Result.Count == 0 ? new Border()
            : new RowView(this, $"{Section.Jellyfin}:{shelf.Id}", shelf.Title, row.Result.Select(t => (CardBase)new TitleCard(this, t, CardW)).ToList(), () => Vm.OpenJellyfinShelf(shelf));
        async Task Wait()
        {
            await row;
            if (j.IsThin(shelf)) { if (IsVisible && Vm.Section == Section.Jellyfin) Refresh(); return; }
            host.Children.Clear();
            host.Children.Add(Ready());
        }
    }

    private List<Block> JellyfinGrid(Jellyfin.Shelf shelf)
    {
        if (Vm.Jellyfin is not { } j) return [];
        var sort = Vm.JellyfinSort;
        j.LoadGrid(shelf, sort.Value);
        var list = j.Open!.Titles;
        var blocks = new List<Block> { TitleBar($"jf|{shelf.Id}|{sort.Value}", shelf.Title, JellyfinShelves(j.Shelves ?? [], shelf.Id), () => Vm.OpenJellyfinShelf(null), SortButton(Vm.JellyfinSorts, sort, o => Vm.JellyfinSort = o)) };
        if (list.Count == 0) blocks.Add(j.Open.Loading ? Skeleton(0) : Note(j.Error ?? "Nessun contenuto."));
        blocks.AddRange(Grid("g", list, t => t.Key + (int)(t.Progress * 100), (t, w) => new TitleCard(this, t, w)));
        return blocks;
    }

    // ---------- Canali live ----------

    private IReadOnlyList<Channel>? _playlist;

    /// <summary>La scheda del canale; da lì si guarda dentro l'elenco da cui si è partiti.</summary>
    public void OpenChannel(Channel ch, IReadOnlyList<Channel> playlist, FrameworkElement? from = null) { _playlist = playlist; Open(ch, from); }

    private Tap RefreshButton() { var b = Nx.Round("refresh", "Aggiorna la playlist", () => Vm.RefreshCommand.Execute(null)); b.ToolTip = "Aggiorna la playlist (Ctrl+R)"; return b; }

    /// <summary>Una playlist di canali: la riga si rifà quando cambiano i canali che contiene.</summary>
    private Block ChannelRowOf(string id, string title, IReadOnlyList<Channel> list, Action? edit = null) => new($"{id}|{title}|{string.Join(',', list.Select(c => c.StreamId))}|{Vm.TopChannel()?.StreamId}", RowView.HeightFor(Math.Round(CardW * .5625)), () =>
        new RowView(this, Vm.Section + ":" + id, title, list.Take(40).Select(c => (CardBase)new ChannelCard(this, c, CardW, list)).ToList(), () => Vm.OpenCategoryPage(LibraryMode.Live, id), edit));

    private List<Block> LiveHome()
    {
        if (!Vm.HasChannels) return Vm.IsBusy || Vm.IsRefreshing ? [TitleBar("live0", "Canali live", null), Skeleton(0), Skeleton(1), Skeleton(2)] : [TitleBar("live0", "Canali live", null), Note("Questo account non ha canali in diretta.")];
        var favs = Vm.FavoriteChannels();
        var ver = Vm.ChannelsOf(null).Count;
        var blocks = new List<Block> { TitleBar($"live{ver}", "Canali live", Genres(LibraryMode.Live, null), null, RefreshButton()) };
        if (Vm.TopChannel() is { } top)
        {
            var (now, next) = Vm.GuideOf(top);
            blocks.Add(new Block($"!live|{top.StreamId}|{now?.Start}|{next?.Start}", HeroH + 8, () => LiveHero(top, now, next, top.IsFavorite && !Vm.IsLast(top) ? favs : Vm.ChannelsOf(top.CategoryId))));
        }
        Block Line(string id, string title, string category, string key, Func<IReadOnlyList<Channel>> list) => new($"{id}|{key}|{Vm.TopChannel()?.StreamId}", RowView.HeightFor(Math.Round(CardW * .5625)), () =>
        {
            var l = list();
            return new RowView(this, "Live:" + id, title, l.Take(40).Select(c => (CardBase)new ChannelCard(this, c, CardW, l)).ToList(), () => Vm.OpenCategoryPage(LibraryMode.Live, category));
        });
        if (favs.Count > 0) blocks.Add(Line("fav", "I tuoi canali preferiti", CategoryItem.FavoritesId, string.Join(',', favs.Select(f => f.StreamId)), () => favs));
        foreach (var c in Vm.CategoriesOf(LibraryMode.Live))
            blocks.Add(c.Id.StartsWith(CategoryItem.PlaylistPrefix) ? ChannelRowOf(c.Id, c.Name, Vm.ChannelsOf(c.Id), () => PlaylistDialogs.Edit(Vm, _dialogs, c.Id[CategoryItem.PlaylistPrefix.Length..])) : Line(c.Id, c.Name, c.Id, ver.ToString(), () => Vm.ChannelsOf(c.Id)));
        return blocks;
    }

    private FrameworkElement LiveHero(Channel ch, Programme? now, Programme? next, IReadOnlyList<Channel> playlist)
    {
        var frame = HeroFrame(out var art, out var text);
        var (w, h) = (W - 2 * Pad, HeroH);
        art.Background = Nx.Radial(new Point(w * .78, h * .3), w * .9, h * 1.3, ("#5A481D", 0), ("#16120A", .72));
        var logo = Nx.Pic(ch.Data.Logo, 420, Stretch.Uniform);
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        art.Children.Add(new Grid { Width = w * .34, Height = h * .56, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, h * .16, w * .09, 0), Children = { logo } });
        var title = Nx.Big(now?.Title ?? ch.Name, HeroTitle);
        title.MaxWidth = (w - 80) * .62;
        text.Children.Add(title);
        var live = Nx.LiveDot("In diretta", 16);
        var dots = Nx.Dots([ch.Name, now?.TimeRange], FontWeights.Medium);
        var line = Nx.Row(0, live, Nx.T("  •  ", color: Nx.Edge, line: 21), dots);
        line.Margin = new Thickness(0, 20, 0, 0);
        text.Children.Add(line);
        if (!string.IsNullOrWhiteSpace(now?.Description)) text.Children.Add(HeroPlot(now.Description));
        if (now != null) { var p = Nx.Line(now.ProgressAt(DateTimeOffset.Now)); p.Width = 580; p.HorizontalAlignment = HorizontalAlignment.Left; p.Margin = new Thickness(0, 20, 0, 0); text.Children.Add(p); }
        text.Children.Add(Actions(Nx.Row(12, Nx.Pill("Guarda", "play_arrow", true, () => Play(ch, playlist)), Nx.Pill("Altre info", null, false, () => OpenChannel(ch, playlist))),
            Vm.IsLast(ch) ? (null, "L'ultimo che hai visto") : null, next != null ? (null, "Dopo: " + next.Title) : null));
        _ = Guide();
        return frame;

        async Task Guide() { if (await Vm.EnsureGuideAsync(ch) && now == null) Refresh(); }
    }

    private (List<Block>, int) ChannelGrid()
    {
        var cat = Vm.SelectedCategory!;
        var list = Vm.VisibleChannels;
        Tap View(bool grid) => new(() => { if (Vm.IsGridView != grid) Vm.IsGridView = grid; Refresh(); }, grid ? "Griglia" : "Elenco")
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(10), Normal = Vm.IsGridView == grid ? Nx.B("#24FFD84D") : Nx.Surface, Hover = Nx.SurfacePressed,
            Child = new Glyph(grid ? "grid_view" : "view_list", 20, Vm.IsGridView == grid ? Nx.Accent : Nx.Text2) { HorizontalAlignment = HorizontalAlignment.Center },
        };
        var single = Vm.IsSingleChannelList && !Vm.IsFromCategories;
        var name = single ? "Canali live" : cat.Id switch { CategoryItem.AllId => "Tutti i canali", CategoryItem.FavoritesId => "Preferiti", _ => cat.Name };
        var blocks = new List<Block>
        {
            TitleBar($"{cat.Id}|{Vm.SelectedSort?.Value}|{Vm.IsGridView}|{single}", name, Genres(LibraryMode.Live, cat.Id), single ? null : () => Vm.CloseCategoryCommand.Execute(null), RefreshButton(), SortButton(Vm.SortOptions, Vm.SelectedSort, o => Vm.SelectedSort = o), View(false), View(true)),
        };
        if (list.Count == 0) blocks.Add(Note(cat.IsFavorites ? "Nessun preferito. Aggiungi un canale con + dalla sua anteprima o dalla sua scheda." : "Nessun canale."));
        var at = -1;
        var last = list.ToList().FindIndex(Vm.IsLast);
        if (Vm.IsGridView)
        {
            var columns = Math.Max(1, (int)((W - 2 * Pad + 8) / 238));
            if (last >= 0) at = 1 + last / columns;
            blocks.AddRange(Grid("c", list, c => c.StreamId + (Vm.IsLast(c) ? "*" : ""), (c, w) => new ChannelCard(this, c, w, list)));
        }
        else
        {
            if (last >= 0) at = 1 + last;
            blocks.AddRange(list.Select(c => new Block($"r{c.StreamId}{Vm.IsLast(c)}", 79, () => ChannelRow(c, list))));
        }
        return (blocks, at);
    }

    private FrameworkElement ChannelRow(Channel ch, IReadOnlyList<Channel> playlist)
    {
        var box = new Grid { Width = 72, Height = 48, Background = Nx.Surface, Clip = Nx.Rounded(72, 48, 8), Children = { ChannelCard.Logo(ch, new Thickness(6), 15) } };
        var name = Nx.Row(8, ch.Num > 0 ? Nx.T(ch.Num.ToString(), 13, color: Nx.Text3) : null, Nx.T(ch.Name, 15, FontWeights.SemiBold, Vm.IsLast(ch) ? Nx.Accent : Nx.Text));
        foreach (FrameworkElement e in name.Children) e.VerticalAlignment = VerticalAlignment.Center;
        var now = Nx.T(null, 13, color: Nx.Text2, margin: new Thickness(0, 3, 0, 0));
        now.SetBinding(TextBlock.TextProperty, new Binding(nameof(Channel.NowTitle)) { Source = ch });
        var star = new Glyph("star_border", 22, Nx.Text3) { HorizontalAlignment = HorizontalAlignment.Center };
        void Star() { star.Icon = ch.IsFavorite ? "star" : "star_border"; star.Color = ch.IsFavorite ? Nx.Accent : Nx.Text3; }
        Star();
        var fav = new Tap(() => { Vm.ToggleFavoriteCommand.Execute(ch); Star(); }, "Preferito") { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Hover = Nx.Glass, HorizontalAlignment = HorizontalAlignment.Right, Child = star };
        var text = Nx.Column(name, now, ch.NowTitle != null ? new Grid { Width = 420, Height = 3, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 5, 0, 0), Children = { Nx.Line(ch.NowProgress, 3) } } : null);
        var lists = new Tap(() => PlaylistDialogs.Choose(Vm, _dialogs, ch), "Aggiungi a una playlist") { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Hover = Nx.Glass, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 44, 0), ToolTip = "Aggiungi a una playlist", Child = new Glyph("playlist_add", 22, Nx.Text3) { HorizontalAlignment = HorizontalAlignment.Center } };
        text.Margin = new Thickness(84, 0, 96, 0);
        text.VerticalAlignment = VerticalAlignment.Center;
        box.HorizontalAlignment = HorizontalAlignment.Left;
        var row = new Tap(() => Play(ch, playlist), ch.Name) { Height = 75, Margin = new Thickness(Pad, 0, Pad, 4), Padding = new Thickness(10), CornerRadius = new CornerRadius(10), Hover = Nx.SurfaceHover, VerticalAlignment = VerticalAlignment.Top, Child = new Grid { Children = { box, text, fav, lists } } };
        row.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            _dialogs.Alert(ch.Name, Vm.CategoryText(ch), ch.IsFavorite ? "Togli dai preferiti" : "Aggiungi ai preferiti", Nx.Accent, () => { Vm.ToggleFavoriteCommand.Execute(ch); Star(); }, "Chiudi");
        };
        return row;
    }

    // ---------- Categorie ----------

    public static readonly (LibraryMode Mode, string Name)[] Kinds = [(LibraryMode.Movies, "Film"), (LibraryMode.Series, "Serie"), (LibraryMode.Live, "Canali")];

    /// <summary>Le voci della pagina "Categorie": tutto, i preferiti e le playlist per i canali, poi le categorie della lista.</summary>
    public static List<Category> CategoryTiles(MainViewModel vm, LibraryMode mode)
    {
        var l = new List<Category> { new(CategoryItem.AllId, mode switch { LibraryMode.Movies => "Tutti i film", LibraryMode.Series => "Tutte le serie", _ => "Tutti i canali" }) };
        if (mode == LibraryMode.Live) l.Insert(0, new Category(CategoryItem.FavoritesId, "Preferiti"));
        l.AddRange(Ordered(vm, mode));
        return l;
    }

    /// <summary>Film e serie in ordine alfabetico; i canali restano nell'ordine della lista.</summary>
    private static IEnumerable<Category> Ordered(MainViewModel vm, LibraryMode mode) =>
        mode == LibraryMode.Live ? vm.CategoriesOf(mode) : vm.CategoriesOf(mode).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase);

    /// <summary>Il catalogo scelto nella pagina "Categorie" è pronto, si sta scaricando, o non c'è.</summary>
    public static (bool Ready, bool Loading) CatalogState(MainViewModel vm) => vm.CategoryKind switch
    {
        LibraryMode.Movies => (vm.HasMovies, vm.MoviesLoading),
        LibraryMode.Series => (vm.HasSeries, vm.SeriesLoading),
        _ => (vm.HasChannels, vm.IsBusy || vm.IsRefreshing),
    };

    public static Border TileBox(string name, double w, double h, double size, double radius)
    {
        var t = Nx.T(name, size, FontWeights.SemiBold, line: size * 1.3, clamp: 2, margin: new Thickness(14, 0, 14, 0));
        t.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Width = w, Height = h, CornerRadius = new CornerRadius(radius), BorderBrush = Nx.B("#26FFFAF0"), BorderThickness = new Thickness(1), Background = Nx.Linear(135, w, h, ("#3A3220", 0), ("#14110B", 1)), Child = t };
    }

    private List<Block> CategoriesPage()
    {
        var kind = Vm.CategoryKind;
        var chips = Nx.Row(0, Kinds.Select(k => (UIElement)Nx.Chip(k.Name, null, k.Mode == kind, () => { Vm.CategoryKind = k.Mode; Refresh(); })).ToArray());
        chips.Margin = new Thickness(0, 8, 0, 0);
        var blocks = new List<Block> { TitleBar("cats" + kind, "Categorie", chips) };
        var (ready, loading) = CatalogState(Vm);
        if (!ready) { blocks.Add(Note(loading ? "Caricamento categorie…" : "Nessun contenuto su questo account.")); return blocks; }
        var tiles = CategoryTiles(Vm, kind);
        var inner = W - 2 * Pad;
        var columns = Math.Max(1, (int)((inner + 8) / 238));
        var w = Math.Floor((inner - (columns - 1) * 8) / columns);
        foreach (var part in tiles.Chunk(columns))
            blocks.Add(new Block("tiles|" + string.Join(',', part.Select(c => c.Id + c.Name)), 92, () =>
            {
                var row = new Canvas();
                for (var n = 0; n < part.Length; n++)
                {
                    var c = part[n];
                    var tap = new Tap(() => Vm.OpenCategoryPage(kind, c.Id), c.Name) { Width = w, Height = 84, CornerRadius = new CornerRadius(12), Child = TileBox(c.Name, w, 84, 16, 12) };
                    Canvas.SetLeft(tap, Pad + n * (w + 8));
                    row.Children.Add(tap);
                }
                return row;
            }));
        return blocks;
    }

    // ---------- Ricerca ----------

    /// <summary>Film e serie in una griglia sola, uno per uno.</summary>
    private static List<Title> Mix(IReadOnlyList<Title> a, IReadOnlyList<Title> b)
    {
        var l = new List<Title>();
        for (var i = 0; i < Math.Max(a.Count, b.Count); i++) { if (i < a.Count) l.Add(a[i]); if (i < b.Count) l.Add(b[i]); }
        return l;
    }

    private List<Block> SearchPage()
    {
        var blocks = new List<Block>
        {
            new("!chips|" + Vm.SearchScope, double.NaN, () =>
            {
                var p = new WrapPanel { Margin = new Thickness(Pad, 12, Pad, 0) };
                foreach (var (s, name) in new[] { (SearchScope.All, "Tutto"), (SearchScope.Channels, "Canali"), (SearchScope.Movies, "Film"), (SearchScope.Series, "Serie TV") })
                    p.Children.Add(Nx.Chip(name, null, Vm.SearchScope == s, () => { Vm.SearchScope = s; Refresh(); }));
                p.Children.Add(Nx.Chip("Cosa guardo?", "lightbulb", false, () => Vm.OpenQuizCommand.Execute(null)));
                p.Children.Add(Nx.Chip("Mi sento fortunato", "casino", false, () => Vm.OpenLuckyCommand.Execute(null)));
                p.Children.Add(Nx.Chip("Voce", "mic", false, () => Voice?.Invoke()));
                return p;
            }),
        };
        var hits = Vm.SearchHits;
        var cats = hits.Select(h => h.Item).OfType<CategoryHit>().Take(12).ToList();
        if (cats.Count > 0)
            blocks.Add(new Block("cats|" + string.Join(',', cats.Select(c => c.Mode + c.Id)), double.NaN, () =>
            {
                var p = new WrapPanel { Margin = new Thickness(Pad, 8, Pad, 0) };
                var label = Nx.T("Altri titoli da scoprire:", color: Nx.Text3, margin: new Thickness(0, 0, 8, 8));
                label.VerticalAlignment = VerticalAlignment.Center;
                p.Children.Add(label);
                foreach (var c in cats)
                    p.Children.Add(new Tap(() => Vm.OpenCategoryPage(c.Mode, c.Id), c.Name) { Padding = new Thickness(12, 6, 12, 6), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 8, 8), Normal = Nx.SurfaceHover, Hover = Nx.SurfacePressed, Child = Nx.T(c.Name, color: Nx.Soft) });
                return p;
            }));
        if (Vm.IsSearchCatalogLoading) blocks.Add(Note("Carico anche film e serie…", Nx.Text3));
        var channels = hits.Select(h => h.Item).OfType<Channel>().ToList();
        var titles = Mix(Vm.Titles(hits.Select(h => h.Item).OfType<Movie>()), Vm.Titles(hits.Select(h => h.Item).OfType<Series>()));
        var sagas = Vm.IsSearchActive ? Vm.FoundSagas() : [];
        if (sagas.Count > 0) { blocks.Add(Heading("Collezioni", 24)); blocks.AddRange(Grid("s", sagas, s => s.Open + s.Count, (s, w) => new SagaCard(this, s, w, s.Open, found: true), GridColumns)); }
        if (channels.Count > 0) { blocks.Add(Heading("Canali", 24)); blocks.AddRange(Grid("c", channels, c => c.StreamId.ToString(), (c, w) => new ChannelCard(this, c, w, channels), GridColumns)); }
        // Prima dei titoli della lista, che possono essere centinaia: sono i film di casa.
        var own = Vm.IsSearchActive ? Vm.JellyfinHits : [];
        if (own.Count > 0) { blocks.Add(Heading("Su Jellyfin", 24)); blocks.AddRange(Grid("j", own, t => t.Key, (t, w) => new TitleCard(this, t, w), GridColumns)); }
        if (titles.Count > 0)
        {
            if (sagas.Count + channels.Count + own.Count > 0) blocks.Add(Heading("Film e serie", 24)); else blocks.Add(new Block("gap", 24, () => new Border()));
            blocks.AddRange(Grid("t", titles, t => t.Key, (t, w) => new TitleCard(this, t, w), GridColumns));
        }
        if (!Vm.IsSearchActive)
        {
            var ideas = Mix(Vm.TitlesOf(false, null).Take(15).ToList(), Vm.TitlesOf(true, null).Take(15).ToList());
            if (ideas.Count > 0) { blocks.Add(Heading("Film e serie consigliati", 24)); blocks.AddRange(Grid("i", ideas, t => t.Key, (t, w) => new TitleCard(this, t, w), GridColumns)); }
        }
        else if (hits.Count + own.Count + sagas.Count == 0 && !Vm.IsSearchCatalogLoading) blocks.Add(Note($"La ricerca di \"{Vm.SearchText}\" non ha prodotto risultati."));
        return blocks;
    }
}
