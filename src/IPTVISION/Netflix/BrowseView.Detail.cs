using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using IPTVISION.Models;
using IPTVISION.Services;
using IPTVISION.ViewModels;
using Section = IPTVISION.ViewModels.Section;

namespace IPTVISION.Netflix;

internal sealed partial class BrowseView
{
    /// <summary>Dov'era il riquadro premuto: la scheda cresce da lì.</summary>
    private Rect? _origin;
    private Grid? _detail;
    private int _season;
    private object? _shown;
    private int _more = 9;
    /// <summary>Quanti titoli simili mostra la scheda aperta.</summary>
    private int _similar;

    private double ModalW => Math.Min(856, W - 48);
    private double Side => 48;

    /// <param name="opening">true = titolo nuovo, con l'animazione; false = stessi dati aggiornati, allo stesso punto.</param>
    private async void ShowModal(bool opening)
    {
        if (Vm.Detail is not { } item) return;
        if (!opening && item != _shown) return;
        var scrollTo = opening ? 0 : (_detail?.Children.OfType<SmoothScroll>().FirstOrDefault()?.VerticalOffset ?? 0);
        if (item != _shown) (_season, _more) = (-1, 9);
        _shown = item;
        Tmdb.Card? card = null;
        Tmdb.Art art = new(null, null);
        if (item is ArtworkItem a)
        {
            // Quasi sempre già in memoria: la scheda si apre completa.
            var t = Vm.Titles([a])[0];
            var both = Both();
            await Task.WhenAny(both, Task.Delay(350));
            if (both.IsCompletedSuccessfully) (card, art) = both.Result;
            else _ = both.ContinueWith(_ => { if (Vm.Detail == item) ShowModal(false); }, TaskScheduler.FromCurrentSynchronizationContext());
            if (Vm.Detail != item) return;
            async Task<(Tmdb.Card?, Tmdb.Art)> Both() { var c = await TitleArt.CardOf(t); return (c, await TitleArt.ArtOf(c)); }
        }

        ClosePreview();
        var box = new Border { Width = ModalW, Background = Nx.Panel, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 32, 0, 32), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        var content = new StackPanel();
        var close = new Tap(Vm.CloseDetail, "Chiudi")
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Normal = Nx.Panel, Hover = Nx.SurfacePressed, Child = new Glyph("close", 24) { HorizontalAlignment = HorizontalAlignment.Center },
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 16, 16, 0),
        };
        var inner = new Grid { Children = { content, close } };
        inner.SizeChanged += (_, _) => inner.Clip = Nx.Rounded(inner.ActualWidth, inner.ActualHeight, 6);
        box.Child = inner;
        box.MouseLeftButtonUp += (_, e) => e.Handled = true;
        switch (item)
        {
            case Movie m: MovieDetail(content, m, card, art); break;
            case Series s: SeriesDetail(content, s, card, art); break;
            case Channel c: ChannelDetail(content, c); break;
        }

        var scroll = new SmoothScroll { Content = new Grid { Background = Brushes.Transparent, Children = { box } } };
        var layer = new Grid { Background = Nx.B("#B3000000"), Children = { scroll } };
        layer.MouseLeftButtonUp += (_, _) => Vm.CloseDetail();
        KeyboardNavigation.SetTabNavigation(layer, KeyboardNavigationMode.Cycle);
        _modals.Children.Clear();
        _modals.Children.Add(layer);
        _detail = layer;
        if (scrollTo > 0) { layer.UpdateLayout(); scroll.ScrollToVerticalOffset(scrollTo); }
        if (!opening) return;

        var from = _origin;
        _origin = null;
        var g = new TransformGroup();
        var scale = new ScaleTransform();
        var move = new TranslateTransform();
        g.Children.Add(scale);
        g.Children.Add(move);
        box.RenderTransform = g;
        box.RenderTransformOrigin = new Point(.5, 0);
        var k = from is { } r ? r.Width / ModalW : .9;
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) Nx.Anim(scale, p, k, 1, .4, Nx.PageEase);
        if (from is { } o)
        {
            Nx.Anim(move, TranslateTransform.XProperty, o.Left + o.Width / 2 - W / 2, 0, .4, Nx.PageEase);
            Nx.Anim(move, TranslateTransform.YProperty, o.Top - 32, 0, .4, Nx.PageEase);
        }
        Nx.Anim(box, OpacityProperty, from != null ? .4 : 0, 1, .2);
        Nx.Anim(layer, OpacityProperty, .3, 1, .2);
        close.Focus();
    }

    private void CloseModal()
    {
        _shown = null;
        if (_detail is not { } layer) return;
        _detail = null;
        layer.IsHitTestVisible = false;
        Nx.Anim(layer, OpacityProperty, null, 0, .25, done: () => _modals.Children.Remove(layer));
    }

    // ---------- Film e serie ----------

    private static Tap Go(string text, Action click)
    {
        var b = new Tap(click, text)
        {
            Height = 40, CornerRadius = new CornerRadius(4), Padding = new Thickness(14, 0, 22, 0), Normal = Nx.Text, Hover = Nx.White2,
            Child = Nx.Row(10, new Glyph("play_arrow", 26), Nx.T(text, 16, FontWeights.Medium)),
        };
        ((FrameworkElement)((StackPanel)b.Child).Children[1]).VerticalAlignment = VerticalAlignment.Center;
        TextElement.SetForeground(b, Brushes.Black);
        return b;
    }

    /// <summary>La scena in cima, che sfuma nella scheda, con titolo e pulsanti sopra.</summary>
    private Grid Art(FrameworkElement[] picture, FrameworkElement? title, FrameworkElement? left, params FrameworkElement?[] acts)
    {
        var h = Math.Round(ModalW * .5625);
        var g = new Grid { Width = ModalW, Height = h, ClipToBounds = true, Background = Brushes.Black };
        foreach (var p in picture) g.Children.Add(p);
        g.Children.Add(new Border { Background = Nx.Linear(0, ModalW, h, ("#12100C", 0), ("#0012100C", .5)), IsHitTestVisible = false });
        var over = Nx.Column(title, left, Nx.Row(8, acts));
        over.VerticalAlignment = VerticalAlignment.Bottom;
        over.Margin = new Thickness(Side, 0, Side, 24);
        g.Children.Add(over);
        return g;
    }

    private void Frame(StackPanel to, ArtworkItem item, string? poster, Tmdb.Card? card, Tmdb.Art art, FrameworkElement? left, FrameworkElement?[] play, FrameworkElement meta, string? plot, (string, string?)[] facts)
    {
        var h = Math.Round(ModalW * .5625);
        var scene = Tmdb.Img(card?.Backdrop, "w1280");
        FrameworkElement[] pic = scene != null ? [Nx.Pic(scene, ModalW)] : [Nx.Blurred(poster), Nx.Pic(poster, h * .67, Stretch.Uniform)];
        var title = Nx.Big(card?.Title is { Length: > 0 } s ? s : item.ItemName, 44);
        title.MaxWidth = (ModalW - 2 * Side) * .8;
        var mark = Mark(art.Logo, title, (ModalW - 2 * Side) * .4, 150);
        mark.Margin = new Thickness(0, 0, 0, 24);
        to.Children.Add(Art(pic, mark, left, [.. play, ListButton(item), MarkButton(item), .. item.OnJellyfin ? [] : OfList(item)]));
        to.Children.Add(Info(meta, plot, facts));
    }

    /// <summary>Quello che si può fare solo coi titoli della lista IPTV: scaricarli e vedere la loro categoria.</summary>
    private Tap[] OfList(ArtworkItem item)
    {
        var folder = Nx.Round("folder", "Categoria", () => Vm.ShowToast(Vm.CategoryText(item)));
        folder.ToolTip = Vm.CategoryText(item);
        var key = item is Movie m ? m.Key : null;
        var saved = key != null && Vm.DownloadService.Get(key) != null;
        var download = Nx.Round(saved ? "check_circle" : "download", saved ? "Tra i download" : "Scarica", () => { if (saved) Vm.Go(Section.Downloads); else { Vm.Download(item); ShowModal(false); } });
        download.ToolTip = saved ? "Tra i download" : item is Series ? "Scarica tutti gli episodi" : "Scarica per guardare offline";
        return [download, folder];
    }

    private Grid Info(FrameworkElement meta, string? plot, (string, string?)[] facts, TextBlock? text = null)
    {
        var g = new Grid { Margin = new Thickness(Side, 12, Side, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        text ??= string.IsNullOrWhiteSpace(plot) ? null : Nx.T(plot, 16, line: 26, clamp: 0);
        if (text != null) text.Margin = new Thickness(0, 16, 0, 8);
        g.Children.Add(Nx.Column(meta, text));
        var side = new StackPanel();
        SetColumn(side, 2);
        foreach (var (k, v) in facts)
        {
            if (string.IsNullOrWhiteSpace(v)) continue;
            var t = Nx.T(null, 14, line: 20, clamp: 0, margin: new Thickness(0, 7, 0, 7));
            t.Inlines.Add(new Run(k + ": ") { Foreground = Nx.Text3 });
            t.Inlines.Add(new Run(v.Length > 160 ? v[..160] + "…" : v));
            side.Children.Add(t);
        }
        g.Children.Add(side);
        return g;
    }

    private static FrameworkElement LeftLine(double p, string text)
    {
        var line = new Grid { Width = 220, Height = 3, VerticalAlignment = VerticalAlignment.Center, Children = { Nx.Line(p, 3) } };
        var r = Nx.Row(12, line, Nx.T(text, 14, color: Nx.Soft));
        r.Margin = new Thickness(0, 0, 0, 14);
        return r;
    }

    private static TextBlock Head3(string text) => Nx.T(text, 24, FontWeights.Medium, line: 30);
    private static string? YearOf(string? y) => y is { Length: >= 4 } ? y[..4] : null;
    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
    private static Border? Star(double r) => r > 0 ? Nx.Box("★ " + r.ToString("0.0", CultureInfo.InvariantCulture)) : null;

    private void MovieDetail(StackPanel to, Movie m, Tmdb.Card? card, Tmdb.Art art)
    {
        var info = Vm.DetailInfo;
        var started = Vm.ResumeMs(m.Key) > 0;
        Frame(to, m, Blank(m.Data.Poster) ?? Tmdb.Img(card?.Poster, "w500"), card, art,
            started && Vm.LeftText(m.Key) is { } left ? LeftLine(Vm.ProgressOf(m.Key), left) : null,
            [Go(started ? "Riprendi" : "Riproduci", () => Vm.PlayMovie(m)), started ? Nx.Round("replay", "Dall'inizio", () => Vm.PlayFromStart(m)) : null],
            Nx.Meta(YearOf(Blank(info?.Year) ?? card?.Year ?? m.Data.Year) is { } y ? Nx.T(y, line: 20) : null, Blank(info?.Duration) is { } d ? Nx.T(d, line: 20) : null, Star(m.Data.Rating), m.Quality is { } q ? Nx.Hd(q) : null),
            Blank(info?.Plot) ?? card?.Overview,
            [("Cast", info?.Cast), ("Generi", Blank(info?.Genre) ?? (card != null ? string.Join(", ", card.Genres ?? []) : null)), ("Regia", info?.Director)]);
        Similar(to, m);
    }

    private void SeriesDetail(StackPanel to, Series s, Tmdb.Card? card, Tmdb.Art art)
    {
        var info = Vm.InfoOf(s);
        var eps = info?.Episodes ?? [];
        var seasons = eps.Select(e => e.Season).Distinct().OrderBy(TextHelpers.SeasonOrder).ToList();
        var regular = seasons.Count(n => n != 0);
        var next = Vm.ResumeEpisode(s);
        if (_season < 0 && seasons.Count > 0) _season = next?.Season ?? seasons[0];
        var started = next != null && Vm.ResumeMs(next.Key) > 0;
        Frame(to, s, Blank(s.Data.Cover) ?? Tmdb.Img(card?.Poster, "w500"), card, art,
            started ? LeftLine(Vm.ProgressOf(next!.Key), next.DisplayTitle) : null,
            [next == null ? null : Go($"{(started ? "Riprendi" : "Riproduci")} {next.Label}", () => Vm.PlayEpisode(next))],
            Nx.Meta(YearOf(Blank(info?.Year) ?? card?.Year ?? s.Data.Year) is { } y ? Nx.T(y, line: 20) : null,
                seasons.Count > 0 ? Nx.T(regular <= 1 ? $"{eps.Count} episodi" : $"{regular} stagioni", line: 20) : null, Star(s.Data.Rating), s.Quality is { } q ? Nx.Hd(q) : null),
            Blank(info?.Plot) ?? Blank(s.Data.Plot) ?? card?.Overview,
            [("Cast", info?.Cast), ("Generi", Blank(info?.Genre) ?? Blank(s.Data.Genre) ?? (card != null ? string.Join(", ", card.Genres ?? []) : null))]);

        var head = new Grid { Margin = new Thickness(Side, 40, Side, 16), Children = { Head3("Episodi") } };
        to.Children.Add(head);
        if (seasons.Count > 1)
        {
            var menu = new DropMenu(TextHelpers.SeasonName(_season), seasons.Select(n => (n.ToString(), TextHelpers.SeasonName(n), n == _season)).ToList(), n => { _season = int.Parse(n); ShowModal(false); }, season: true, maxHeight: DropHeight) { HorizontalAlignment = HorizontalAlignment.Right };
            head.Children.Add(menu);
        }
        if (eps.Count == 0)
        {
            var text = Nx.T(Vm.IsSeriesLoading ? "Carico gli episodi…" : Vm.SeriesError ?? "Nessun episodio.", color: Nx.Text2, clamp: 0, margin: new Thickness(Side, 0, Side, 16));
            to.Children.Add(text);
        }
        else to.Children.Add(Nx.T("Tasto destro su un episodio, o tienilo premuto, per segnarlo come visto, da vedere o da rivedere.", 13, color: Nx.Text3, clamp: 0, margin: new Thickness(Side, 0, Side, 12)));
        var scene = Tmdb.Img(card?.Backdrop, "w342") ?? s.Data.Cover;
        foreach (var e in eps.Where(e => e.Season == _season)) to.Children.Add(EpisodeRow(e, scene, e == next));
        Similar(to, s);
    }

    private static Grid Columns(params GridLength[] w)
    {
        var g = new Grid();
        foreach (var x in w) g.ColumnDefinitions.Add(new ColumnDefinition { Width = x });
        return g;
    }

    private Tap EpisodeRow(Episode ep, string? scene, bool current)
    {
        var g = Columns(new GridLength(51), new GridLength(131), new GridLength(1, GridUnitType.Star));
        var n = Nx.T(ep.Number.ToString(), 24, color: Nx.Plot);
        n.HorizontalAlignment = HorizontalAlignment.Center;
        n.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(n);
        var play = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(22), BorderBrush = Nx.Text, BorderThickness = new Thickness(1), Background = Nx.B("#801E1A12"), Child = new Glyph("play_arrow", 30) { HorizontalAlignment = HorizontalAlignment.Center }, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var thumb = new Grid { Width = 131, Height = 74, Background = Nx.Surface, Clip = Nx.Rounded(131, 74, 4), VerticalAlignment = VerticalAlignment.Center };
        thumb.Children.Add(Nx.Pic(Blank(ep.Image) ?? scene, 131, failed: () => { if (scene != null && Blank(ep.Image) != null) thumb.Children.Insert(0, Nx.Pic(scene, 131)); }));
        thumb.Children.Add(play);
        var p = Vm.ProgressOf(ep.Key);
        if (p is > 0 and < 1) thumb.Children.Add(Nx.Line(p));
        SetColumn(thumb, 1);
        g.Children.Add(thumb);
        var top = Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        var name = Nx.T(ep.DisplayTitle, 16, FontWeights.Medium);
        name.Margin = new Thickness(0, 0, 16, 0);
        top.Children.Add(name);
        var time = Nx.Row(6, Vm.IsAgain(ep.Key) ? new Glyph("event_repeat", 18, Nx.Accent) : p >= 1 ? new Glyph("check_circle", 18, Nx.Accent) : null, Nx.T(ep.DurationText.Replace(" ", "")));
        SetColumn(time, 1);
        top.Children.Add(time);
        var text = Nx.Column(top, Blank(ep.Plot) == null ? null : Nx.T(ep.Plot, 14, color: Nx.Plot, line: 20, clamp: 3, margin: new Thickness(0, 6, 0, 0)));
        text.Margin = new Thickness(16, 0, 0, 0);
        text.VerticalAlignment = VerticalAlignment.Center;
        SetColumn(text, 2);
        g.Children.Add(text);
        var row = new Tap(() => Vm.PlayEpisode(ep), $"{ep.Label} {ep.DisplayTitle}")
        {
            MinHeight = 130, Margin = new Thickness(Side, 0, Side, 0), Padding = new Thickness(16), CornerRadius = new CornerRadius(4), Normal = current ? Nx.SurfaceHover : Brushes.Transparent, Hover = Nx.SurfaceHover,
            BorderBrush = Nx.B("#29FFFAF0"), BorderThickness = new Thickness(0, 1, 0, 0), Child = g,
        };
        row.MouseEnter += (_, _) => Nx.Anim(play, OpacityProperty, null, 1, .2);
        row.MouseLeave += (_, _) => Nx.Anim(play, OpacityProperty, null, 0, .2);
        row.Hold = () => ItemMenu?.Invoke(ep, row);
        return row;
    }

    /// <summary>"Altri titoli simili": il resto della stessa categoria del provider.</summary>
    private void Similar(StackPanel to, ArtworkItem item)
    {
        var list = Vm.Similar(item);
        _similar = list.Count;
        if (list.Count == 0) { to.Children.Add(new Border { Height = 32 }); return; }
        var h = Head3("Altri titoli simili");
        h.Margin = new Thickness(Side, 48, Side, 20);
        to.Children.Add(h);
        var w = Math.Floor((ModalW - 2 * Side - 32) / 3);
        var grid = new WrapPanel { Margin = new Thickness(Side, 0, Side - 16, 0) };
        to.Children.Add(grid);
        var more = new Grid { Height = 60, Margin = new Thickness(Side, 0, Side, 32) };
        more.Children.Add(new Border { Height = 2, Background = Nx.B("#29FFFAF0"), VerticalAlignment = VerticalAlignment.Bottom });
        var b = Nx.Round("keyboard_arrow_down", "Mostra altri titoli", () => { _more += 9; Fill(); });
        b.Normal = Nx.SurfacePressed;
        b.HorizontalAlignment = HorizontalAlignment.Center;
        b.VerticalAlignment = VerticalAlignment.Bottom;
        b.Margin = new Thickness(0, 0, 0, -18);
        more.Children.Add(b);
        to.Children.Add(more);
        Fill();

        void Fill()
        {
            for (var i = grid.Children.Count; i < Math.Min(_more, list.Count); i++) grid.Children.Add(SimilarCard(list[i], w));
            more.Visibility = _more < list.Count ? Visibility.Visible : Visibility.Hidden;
        }
    }

    private Tap SimilarCard(Title t, double w)
    {
        var pic = new TitleCard(this, t, w, still: true);
        pic.Load();
        var meta = Nx.Meta(Star(t.Rating), YearOf(t.Year) is { } y ? Nx.T(y, line: 20) : null);
        meta.VerticalAlignment = VerticalAlignment.Center;
        var list = ListButton(t.Item);
        list.HorizontalAlignment = HorizontalAlignment.Right;
        var plot = Nx.T(t.Plot ?? t.Name, 14, color: Nx.Plot, line: 20, clamp: 6, margin: new Thickness(0, 14, 0, 0));
        if (t.Plot == null) _ = Overview();
        return new Tap(() => Open(t.Item), t.Name)
        {
            Width = w, Margin = new Thickness(0, 0, 16, 16), Normal = Nx.SurfaceHover, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Stretch, Clip = null,
            Child = Nx.Column(pic, new Border { Padding = new Thickness(16), Child = Nx.Column(new Grid { MinHeight = 38, Children = { meta, list } }, plot) }),
        };

        async Task Overview() { if ((await TitleArt.CardOf(t))?.Overview is { Length: > 0 } o) plot.Text = o; }
    }

    // ---------- Canale: cosa va in onda, e i prossimi programmi come episodi ----------

    private void ChannelDetail(StackPanel to, Channel ch)
    {
        var playlist = _playlist?.Contains(ch) == true ? _playlist : Vm.ChannelsOf(ch.CategoryId);
        void Play() => Vm.PlayChannel(ch, playlist);
        var h = Math.Round(ModalW * .5625);
        to.Children.Add(Art([new Border { Background = Nx.ChannelBg(ModalW, h) }, ChannelCard.Logo(ch, new Thickness(ModalW * .28, h * .14, ModalW * .28, h * .32), 72)], null, null, Go("Guarda", Play), FavButton(ch), PlaylistButton(ch)));
        var rest = new StackPanel();
        to.Children.Add(rest);
        Fill();
        _ = Load();

        async Task Load() { if (await Vm.EnsureGuideAsync(ch)) Fill(); }

        void Fill()
        {
            rest.Children.Clear();
            var guide = Vm.GuideList(ch);
            var time = DateTimeOffset.Now;
            var now = guide.Count > 0 && guide[0].Start <= time ? guide[0] : null;
            var text = Nx.T(null, 16, line: 26, clamp: 0);
            text.Inlines.Add(new Run(now?.Title ?? ch.Name) { FontWeight = FontWeights.Bold });
            if (Blank(now?.Description) != null) { text.Inlines.Add(new LineBreak()); text.Inlines.Add(new Run(now!.Description)); }
            rest.Children.Add(Info(Nx.Meta(Nx.LiveDot("In diretta"), now != null ? Nx.T(now.TimeRange, line: 20) : null, ch.Num > 0 ? Nx.Box(ch.Num.ToString()) : null), null,
                [("Canale", ch.Name), ("Categoria", Vm.CategoryText(ch).Replace("Categoria: ", ""))], text));
            var title = Head3("Guida TV");
            title.Margin = new Thickness(Side, 48, Side, 20);
            rest.Children.Add(title);
            if (guide.Count == 0) rest.Children.Add(Nx.T("Nessuna guida per questo canale.", color: Nx.Text2, margin: new Thickness(Side, 0, Side, 40)));
            foreach (var p in guide)
            {
                var on = p == now;
                var g = Columns(new GridLength(84), new GridLength(1, GridUnitType.Star), GridLength.Auto);
                var start = Nx.T(p.Start.ToLocalTime().ToString("HH:mm"), 18, color: Nx.Plot);
                start.VerticalAlignment = VerticalAlignment.Center;
                start.HorizontalAlignment = HorizontalAlignment.Center;
                g.Children.Add(start);
                FrameworkElement? bar = null;
                if (on) { bar = Nx.Line(p.ProgressAt(time)); bar.Margin = new Thickness(0, 10, 0, 0); }
                var tx = Nx.Column(Nx.T(p.Title, 16, FontWeights.Medium), Blank(p.Description) == null ? null : Nx.T(p.Description, 14, color: Nx.Plot, line: 20, clamp: 3, margin: new Thickness(0, 6, 0, 0)), bar);
                tx.VerticalAlignment = VerticalAlignment.Center;
                tx.Margin = new Thickness(16, 0, 0, 0);
                SetColumn(tx, 1);
                g.Children.Add(tx);
                var len = Nx.T(on ? "In onda" : $"{Math.Round((p.Stop - p.Start).TotalMinutes)} min", 16, FontWeights.Medium, on ? Nx.Accent : Nx.Text2, margin: new Thickness(16, 0, 0, 0));
                len.VerticalAlignment = VerticalAlignment.Center;
                SetColumn(len, 2);
                g.Children.Add(len);
                rest.Children.Add(new Tap(() => { if (on) Play(); }, p.Title)
                {
                    MinHeight = 96, Margin = new Thickness(Side, 0, Side, 0), Padding = new Thickness(16), CornerRadius = new CornerRadius(4), Normal = on ? Nx.SurfaceHover : Brushes.Transparent, Hover = Nx.SurfaceHover,
                    BorderBrush = Nx.B("#29FFFAF0"), BorderThickness = new Thickness(0, 1, 0, 0), Child = g, Cursor = on ? Cursors.Hand : Cursors.Arrow, Focusable = on,
                });
            }
            rest.Children.Add(new Border { Height = 32 });
        }
    }
}
