using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using IPTVISION.Models;
using IPTVISION.Services;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

/// <summary>
/// La scheda di un film, una serie o un canale: comandi a sinistra, scena a destra; episodi, titoli simili e guida
/// in una lista a destra.
/// </summary>
internal sealed class TvCard : TvPage
{
    /// <summary>Un comando della colonna: apre una pagina (Page) o fa qualcosa; Hold con OK tenuto premuto o col tasto Menu.</summary>
    private sealed record Act(string Label, string Icon, string? Page = null, Action? Run = null, Action? Hold = null);

    /// <summary>Una pagina con la lista a destra. Groups: le voci a sinistra (stagioni), ognuna col suo elenco; Hold come nei comandi.</summary>
    private sealed record Side(IReadOnlyList<(string Label, string? Sub)> Groups, Func<int, IReadOnlyList<object>> Items, Action<object> Open, string Empty, int Group = 0, int At = 0, double Pitch = 142, Action<object>? Hold = null);

    private readonly object _o;
    private readonly IReadOnlyList<Channel> _playlist;
    private readonly Grid _scene = new() { Width = 590, Height = 340 };
    private readonly Canvas _body = new();
    private readonly Spring _up;
    private readonly TranslateTransform _rise = new();
    private Tmdb.Card? _card;
    private Tmdb.Art? _art;
    private VodInfo? _vod;
    private bool _ready;

    private List<Act> _acts = [];
    private Dictionary<string, Side> _sides = [];
    private List<(string Label, string Text)> _facts = [];
    private readonly List<Choice> _lines = [];
    private string? _open;
    private int _at;

    // La pagina a destra.
    private int _group, _row;
    private bool _right;
    private TvColumn? _groups;
    private TvGrid? _list;
    private Canvas? _text;
    private TextBlock? _hint;
    private bool _read;

    public TvCard(TvView v, object o, IReadOnlyList<Channel>? playlist = null) : base(v)
    {
        (_o, _playlist) = (o, playlist ?? []);
        _up = new Spring(0, () => _rise.Y = -38 * _up!.At);
        Children.Add(_scene.At(Tv.W - 590, 0));
        Children.Add(_body);
        Build();
        Load();
    }

    private Title? T => _o is ArtworkItem i ? new Title(i) : null;
    private string Label => T?.Name ?? (Vm.GuideOf((Channel)_o).Now?.Title ?? ((Channel)_o).Name);

    private async void Load()
    {
        try
        {
            if (_o is Channel ch) { if (await Vm.EnsureGuideAsync(ch)) Build(); return; }
            _ = Info();
            _card = await TitleArt.CardOf(T!);
            Build();
            _art = await TitleArt.ArtOf(_card);
        }
        catch (Exception ex) { Log.Write("Scheda non completa", ex); }
        _ready = true;
        Build();

        async Task Info()
        {
            if (_o is Movie m) _vod = await Vm.MovieInfoAsync(m);
            else await Vm.SeriesInfoAsync((Series)_o);
            Build();
        }
    }

    public override void Refresh() => Build();

    // ---------- Contenuti ----------

    private void Build()
    {
        _scene.Children.Clear();
        _scene.Children.Add(_o is Channel c ? Tv.ChannelArt(c, 590, 340, 44) : Tv.Crop(Tmdb.Img(_card?.Backdrop, "w1280") ?? T!.Poster ?? Tmdb.Img(_card?.Poster), 590, 340));
        _scene.Children.Add(Tv.Shade(true, ("#FF0B0A08", 0), ("#000B0A08", .45)));
        _scene.Children.Add(Tv.Shade(false, ("#000B0A08", .45), ("#FF0B0A08", 1)));
        _body.Children.Clear();
        _lines.Clear();
        (_groups, _list, _text) = (null, null, null);
        switch (_o) { case Movie m: Film(m); break; case Series s: Serie(s); break; default: Live((Channel)_o); break; }
        Sync();
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
    private static List<(string, string)> Facts(params (string Label, string? Text)[] f) => f.Where(x => Blank(x.Text) != null).Select(x => (x.Label, x.Text!)).ToList();
    private Side Similar(ArtworkItem i) { var l = Vm.Similar(i); return new Side([("Altri contenuti simili", $"{l.Count} titoli")], _ => l, o => V.Open((Title)o), "Nessun titolo simile nella lista."); }
    private Act MyList(ArtworkItem i) => new(Vm.InMyList(i) ? "Rimuovi da La mia lista" : "Aggiungi a La mia lista", Vm.InMyList(i) ? "check" : "add", Run: () => Vm.ToggleMyList(i), Hold: i.OnJellyfin ? null : () => V.Playlists(i));

    private Act State(ArtworkItem i)
    {
        var now = Vm.MarkOf(i);
        return new(now switch { MainViewModel.Mark.Seen => "Segnato come visto", MainViewModel.Mark.Again => "Segnato da rivedere", _ => "Segna come…" }, PlaylistDialogs.MarkIcon(now), Run: () => V.Marks(i));
    }

    private void Film(Movie m)
    {
        var (at, p) = (Vm.ResumeMs(m.Key), Vm.ProgressOf(m.Key));
        _acts = [new(at > 0 ? "Riprendi" : "Riproduci", "play_arrow", Run: () => Vm.PlayMovie(m))];
        if (at > 0) _acts.Add(new("Riproduci dall'inizio", "replay", Run: () => Vm.PlayFromStart(m)));
        _acts.Add(new("Trama completa e altre info", "info", "info"));
        _acts.Add(new("Altri contenuti simili", "video_library", "more"));
        _acts.Add(MyList(m));
        _acts.Add(State(m));
        if (Vm.InContinue(m)) _acts.Add(new("Rimuovi da Continua a guardare", "close", Run: () => Vm.RemoveFromContinue(m)));
        _sides = new() { ["more"] = Similar(m) };
        var plot = TextHelpers.FullPlot(_vod?.Plot, _card?.Overview);
        var tech = _vod?.Tech;
        _facts = Facts(("Trama", plot), ("Regia", _vod?.Director), ("Cast", _vod?.Cast), ("Generi", _vod?.Genre ?? (_card == null ? null : string.Join(", ", _card.Genres))), ("Categoria", Vm.CategoryText(m)),
            ("File", tech == null ? null : string.Join("  ·  ", new[] { tech.Resolution }.OfType<string>().Concat(tech.Details))));
        Page(Tv.Dots("Film", _vod?.Year ?? m.Data.Year ?? _card?.Year, _vod?.Duration, Tv.Stars(m.Data.Rating)), tech?.Resolution, null, plot, _vod?.Cast, Tv.Left(at, p) is { } left ? (p, left) : null);
    }

    private void Serie(Series s)
    {
        var info = Vm.InfoOf(s);
        var eps = info?.Episodes ?? [];
        var seasons = eps.GroupBy(e => e.Season).OrderBy(g => TextHelpers.SeasonOrder(g.Key)).Select(g => (g.Key, Eps: g.ToList())).ToList();
        var next = Vm.ResumeEpisode(s);
        var (at, p) = next == null ? (0, 0) : (Vm.ResumeMs(next.Key), Vm.ProgressOf(next.Key));
        _acts = [next != null
            ? new(at > 0 ? "Riprendi" : $"Riproduci {TextHelpers.SeasonName(next.Season)}: Ep. {next.Number}", "play_arrow", Run: () => Vm.PlayEpisode(next))
            : new(Vm.IsSeriesLoading ? "Carico gli episodi…" : "Episodi non disponibili", "play_arrow")];
        if (at > 0) _acts.Add(new("Riproduci dall'inizio", "replay", Run: () => Vm.PlayFromStart(next!)));
        if (eps.Count > 0) _acts.Add(new("Episodi e altro", "playlist_play", "eps"));
        _acts.Add(new("Trama completa e altre info", "info", "info"));
        _acts.Add(new("Altri contenuti simili", "video_library", "more"));
        _acts.Add(MyList(s));
        _acts.Add(State(s));
        if (Vm.InContinue(s)) _acts.Add(new("Rimuovi da Continua a guardare", "close", Run: () => Vm.RemoveFromContinue(s)));
        var group = Math.Max(0, seasons.FindIndex(x => x.Key == next?.Season));
        _sides = new()
        {
            ["eps"] = new Side(seasons.Select(x => (TextHelpers.SeasonName(x.Key), (string?)$"{x.Eps.Count} episodi")).ToList(), i => i < seasons.Count ? seasons[i].Eps : [], e => Vm.PlayEpisode((Episode)e), "Nessun episodio.",
                group, seasons.Count == 0 ? 0 : Math.Max(0, seasons[group].Eps.FindIndex(e => e.Id == next?.Id)), Hold: e => V.Marks((Episode)e)),
            ["more"] = Similar(s),
        };
        var plot = TextHelpers.FullPlot(info?.Plot, s.Data.Plot, _card?.Overview);
        _facts = Facts(("Trama", plot), ("Cast", info?.Cast), ("Generi", info?.Genre ?? s.Data.Genre), ("Categoria", Vm.CategoryText(s)));
        var count = seasons.Count(x => x.Key != 0) is > 1 and var n ? $"{n} stagioni" : eps.Count > 0 ? $"{eps.Count} episodi" : null;
        Page(Tv.Dots("Serie", info?.Year ?? s.Data.Year ?? _card?.Year, count, Tv.Stars(s.Data.Rating)), null,
            next != null && (at > 0 || next != eps[0]) ? $"S{next.Season}: E{next.Number} \"{next.DisplayTitle}\"" : null, (at > 0 ? Blank(next?.Plot) : null) ?? plot, info?.Cast, Tv.Left(at, p) is { } left ? (p, left) : null);
    }

    private void Live(Channel ch)
    {
        var now = Vm.GuideOf(ch).Now;
        var guide = Vm.GuideList(ch, 40);
        var more = Vm.ChannelsOf(ch.CategoryId).Where(c => c.StreamId != ch.StreamId).Take(45).ToList();
        _acts =
        [
            new("Guarda in diretta", "play_arrow", Run: () => Vm.PlayChannel(ch, _playlist)),
            new("Guida TV", "calendar", "guide"),
            new("Altri canali", "video_library", "more"),
            new(ch.IsFavorite ? "Rimuovi dai preferiti" : "Aggiungi ai preferiti", ch.IsFavorite ? "check" : "add", Run: () => { Vm.ToggleFavoriteCommand.Execute(ch); Build(); }),
            new("Aggiungi a una playlist", "playlist_add", Run: () => V.Playlists(ch)),
        ];
        _sides = new()
        {
            ["guide"] = new Side([("Guida TV", null)], _ => guide, p => { if (Equals(p, now)) Vm.PlayChannel(ch, _playlist); }, "La guida di questo canale non è disponibile.", Pitch: 98),
            ["more"] = new Side([("Altri canali", $"{more.Count}")], _ => more, c => Vm.PlayChannel((Channel)c, more), "Nessun altro canale."),
        };
        Page(Tv.Dots("In diretta", ch.Num > 0 ? $"{ch.Num}" : null, ch.Name, now?.TimeRange), null, null, now?.Description, null, now == null ? null : (now.ProgressAt(DateTimeOffset.Now), $"Finisce alle {now.Stop.ToLocalTime():HH:mm}"));
    }

    // ---------- Pagine ----------

    private void Page(string meta, string? tech, string? head, string? plot, string? cast, (double P, string Text)? progress)
    {
        Nx.Anim(_scene, OpacityProperty, null, _open == null ? 1 : .16, .28);
        _at = Math.Clamp(_at, 0, _acts.Count - 1);
        var small = _open != null;
        var logo = new Grid { Height = small ? 46 : 66 };
        if (_ready || _o is Channel) logo.Children.Add(Tv.Logo(_art, Label, small ? 200 : 340, small ? 46 : 66, small ? 18 : 27));
        if (small)
        {
            var left = Nx.Column(logo, _open == "info" ? null : Tv.T(meta, 12, 600, top: 8));
            left.Width = 330;
            _body.Children.Add(left.At(22, 30));
            if (_open == "info") InfoPage(); else SidePage(_sides[_open!]);
            return;
        }
        var box = tech == null ? null : new Border { BorderBrush = Nx.Soft, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Padding = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, Child = Tv.T(tech, 9, 700, Nx.Soft) };
        var about = Nx.Row(9, Tv.T(meta, 13, 600), box);
        about.Margin = new Thickness(0, 14, 0, 0);
        var c = Nx.Column(logo, about);
        (c.Width, c.RenderTransform) = (420, _rise);
        if (head != null) c.Children.Add(Tv.T(head, 14, 700, top: 12));
        if (Blank(plot) != null) c.Children.Add(Tv.T(plot, 14, 500, lines: 3, height: 1.36, top: head != null ? 4 : 12));
        if (Blank(cast) != null) c.Children.Add(Tv.T("Cast: " + cast, 12, color: Nx.Soft, top: 9));
        if (progress is { } pr)
        {
            var text = Tv.T(pr.Text, 12, 600, Nx.Soft);
            text.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(text, Dock.Right);
            var line = Nx.Line(pr.P);
            line.VerticalAlignment = VerticalAlignment.Center;
            c.Children.Add(new DockPanel { Width = 372, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 0), Children = { text, line } });
        }
        for (var i = 0; i < _acts.Count; i++)
        {
            var n = i;
            var l = Choice.Line(_acts[i].Label, _acts[i].Hold == null ? null : "tieni premuto: playlist", _acts[i].Icon, 372).Tap(() => { _at = n; Sync(); Ok(); });
            l.Margin = new Thickness(0, i == 0 ? 18 : 3, 0, 0);
            _lines.Add(l);
            c.Children.Add(l);
        }
        _body.Children.Add(c.At(22, 30));
    }

    private void SidePage(Side s)
    {
        _group = Math.Clamp(_group, 0, Math.Max(0, s.Groups.Count - 1));
        _groups = new TvColumn(s.Groups.Count, 38, 6, _group, i => Choice.Line(s.Groups[i].Label, s.Groups[i].Sub, null, 290).Tap(() => { (_group, _row, _right) = (i, 0, true); Build(); })) { Width = 290, Height = Tv.H - 130 };
        _body.Children.Add(_groups.At(22, 122));
        if (s.Groups.Count > 0) _body.Children.Add(Tv.T(s.Groups[_group].Label, 16, 600).At(388, 38));
        var items = s.Items(_group);
        _row = Math.Clamp(_row, 0, Math.Max(0, items.Count - 1));
        if (items.Count == 0) { _body.Children.Add(Tv.T(s.Empty, 14, color: Nx.Text2).At(388, 76)); return; }
        _hint = Tv.T("", 12, color: Nx.Text2);
        (_hint.Width, _hint.TextAlignment) = (Tv.W - 430, TextAlignment.Right);
        _body.Children.Add(_hint.At(388, 41));
        if (Reading)
        {
            var about = Nx.Column(Tv.T(items[_row] is Episode e ? $"{e.Number}. {e.DisplayTitle}" : ((Programme)items[_row]).Title, 16, 700, lines: 2), Whole(Text!, 10));
            about.Width = Tv.W - 430;
            _body.Children.Add(about.At(388, 76));
            return;
        }
        var guide = items[0] is Programme;
        var width = Tv.W - 400;
        _list = new TvGrid(items, _row, 1, guide ? width : 231, guide ? s.Pitch - 8 : 130, s.Pitch, o => Cell(o, width), i => { var same = _right && i == _row; (_row, _right) = (i, true); Sync(); if (same) Ok(); }) { Width = width + 4, Height = Tv.H - 64 };
        _body.Children.Add(_list.At(guide ? 376 : 388, 64));
    }

    /// <summary>Si è a destra, sull'elenco o su una sua trama.</summary>
    private bool There => _right && _open != null && _sides.TryGetValue(_open, out var s) && s.Items(_group).Count > 0;
    /// <summary>▶ su un episodio o un programma apre la sua trama intera al posto dell'elenco; ▲▼ passano alle altre.</summary>
    private bool Reading => _read && Text != null;
    private string? Text => !There ? null : _sides[_open!].Items(_group).ElementAtOrDefault(_row) switch { Episode e => Blank(e.Plot), Programme p => Blank(p.Description), _ => null };

    // shortcut: oltre i duemila caratteri circa il testo si taglia, se capita serve farlo scorrere.
    private static TextBlock Whole(string text, double top = 0) => text.Length > 1100 ? Tv.T(text, 12, 500, lines: 24, height: 1.4, top: top) : Tv.T(text, 15, 500, lines: 18, height: 1.45, top: top);

    private void InfoPage()
    {
        _row = Math.Clamp(_row, 0, Math.Max(0, _facts.Count - 1));
        _groups = new TvColumn(_facts.Count, 38, 9, _row, i => Choice.Line(_facts[i].Label, null, null, 290).Tap(() => { _row = i; Sync(); })) { Width = 290, Height = Tv.H - 110 };
        _body.Children.Add(_groups.At(22, 100));
        _body.Children.Add(_text = new Canvas());
    }

    private FrameworkElement Cell(object o, double w)
    {
        if (o is Programme p)
        {
            var on = p.Start <= DateTimeOffset.Now && DateTimeOffset.Now < p.Stop;
            var time = Nx.Column(Tv.T($"{p.Start.ToLocalTime():HH:mm}", 15, 700, on ? Nx.Accent : null), Tv.T($"{(int)(p.Stop - p.Start).TotalMinutes}m", 12, color: Nx.Text2));
            time.Width = 76;
            var text = Nx.Column(Tv.T(p.Title, 15, 700), Blank(p.Description) == null ? null : Tv.T(p.Description, 12, color: Nx.Soft, lines: 3, height: 1.35, top: 3));
            text.Width = w - 100;
            var row = Nx.Row(0, time, text);
            row.Margin = new Thickness(12, 6, 0, 0);
            return row;
        }
        var pic = new Grid { Width = 231, Height = 130, Clip = Nx.Rounded(231, 130, 5) };
        var about = new StackPanel { Width = w - 231 - 34, VerticalAlignment = VerticalAlignment.Center };
        switch (o)
        {
            case Episode e:
                pic.Children.Add(Tv.Crop(e.Image ?? Tmdb.Img(_card?.Backdrop, "w300"), 231, 130));
                pic.Children.Add(Tv.Shade(false, ("#00000000", .6), ("#B3000000", 1)));
                var label = Tv.T($"S{e.Season}: E{e.Number}", 13, 700);
                (label.VerticalAlignment, label.Margin) = (VerticalAlignment.Bottom, new Thickness(8));
                pic.Children.Add(label);
                if (Vm.IsAgain(e.Key)) pic.Children.Add(new Glyph("event_repeat", 17, Nx.Accent) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(7) });
                else if (Vm.ProgressOf(e.Key) is >= 1) pic.Children.Add(new Glyph("check", 17, Nx.Accent) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(7) });
                else if (Vm.ProgressOf(e.Key) is > 0 and var seen) pic.Children.Add(Nx.Line(seen));
                Text(e.DisplayTitle, null, e.Plot, e.DurationSecs > 0 ? $"({Tv.Minutes(e.DurationSecs / 60.0)})" : null);
                break;
            case Channel c:
                pic.Children.Add(Tv.ChannelArt(c, 231, 130, 20));
                var now = Vm.GuideOf(c).Now;
                Text(now?.Title ?? c.Name, Tv.Meta(Vm, c), now?.Description, null);
                break;
            case Title t:
                Fill(t);
                break;
        }
        return Nx.Row(18, pic, about);

        void Text(string title, string? meta, string? plot, string? last)
        {
            about.Children.Add(Tv.T(title, 15, 700, lines: 2));
            if (Blank(meta) != null) about.Children.Add(Tv.T(meta, 12, color: Nx.Text2, top: 4));
            if (Blank(plot) != null) about.Children.Add(Tv.T(plot, 12, color: Nx.Soft, lines: 4, height: 1.35, top: 4));
            if (last != null) about.Children.Add(Tv.T(last, 12, color: Nx.Text2, top: 4));
        }

        async void Fill(Title t)
        {
            try
            {
                var card = await TitleArt.CardOf(t);
                pic.Children.Add(Tv.Crop(Tmdb.Img(card?.Backdrop, "w300") ?? t.Poster, 231, 130));
                Text(t.Name, Tv.Meta(Vm, t), card?.Overview ?? t.Plot, null);
            }
            catch (Exception ex) { Log.Write("Riga non composta", ex); }
        }
    }

    // ---------- Tasti ----------

    private void Go(string? page)
    {
        _open = page;
        _read = false;
        (_group, _row, _right) = page != null && _sides.TryGetValue(page, out var s) ? (s.Group, s.At, true) : (0, 0, false);
        Build();
        Nx.FadeIn(_body, .24);
    }

    protected override void Sync()
    {
        if (_open == null)
        {
            for (var i = 0; i < _lines.Count; i++) _lines[i].Set(Active && i == _at);
            // Con molti comandi la colonna sale: spariscono prima cast e trama.
            _up.Go(Math.Max(0, _at - 5));
            if (Active) V.Say(_acts[_at].Label);
            return;
        }
        if (_open == "info")
        {
            _groups?.Set(_row, true);
            _text?.Children.Clear();
            if (_row >= _facts.Count) return;
            var (label, text) = _facts[_row];
            _text!.Children.Add(Tv.T(label, 16, 600).At(388, 38));
            // Cast e generi uno sotto l'altro, su due colonne.
            var names = label is "Cast" or "Generi" or "Regia" ? text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(28).ToList() : [];
            if (names.Count > 1) for (var i = 0; i < names.Count; i++) { var half = (names.Count + 1) / 2; _text.Children.Add(Tv.T(names[i], 14, 500, width: 255).At(388 + i / half * 265, 72 + i % half * 27)); }
            else { var whole = Whole(text); whole.Width = Tv.W - 430; _text.Children.Add(whole.At(388, 72)); }
            if (Active) V.Say($"{label}: {text}");
            return;
        }
        var there = There;
        if (_hint != null) _hint.Text = string.Join("  ·  ", new[] { _sides[_open].Hold == null ? null : "Tieni premuto OK per segnare l'episodio", Reading ? "◀ elenco" : Text != null ? "▶ trama completa" : null }.OfType<string>());
        _groups?.Set(_group, true, there ? .16 : 1, !there);
        _list?.Set(_row, Active && there);
        if (Active) V.Say(there ? Tv.NameOf(_sides[_open].Items(_group)[_row]) + (Reading ? ": " + Text : "") : _sides[_open].Groups.ElementAtOrDefault(_group).Label ?? "");
    }

    public override bool Press(Key k)
    {
        if (_open == null)
        {
            if (k == Key.Escape) return false;
            _at = Math.Clamp(_at + (k switch { Key.Down => 1, Key.Up => -1, _ => 0 }), 0, _acts.Count - 1);
            Sync();
            return true;
        }
        if (Reading ? k is Key.Escape or Key.Left : k == Key.Right && Text != null) { _read = !Reading; Build(); return true; }
        if (k == Key.Escape) { Go(null); return true; }
        var d = k switch { Key.Down => 1, Key.Up => -1, _ => 0 };
        if (_open == "info") _row = Math.Clamp(_row + d, 0, Math.Max(0, _facts.Count - 1));
        else if (d == 0) _right = k == Key.Right;
        else if (There) { _row = Math.Clamp(_row + d, 0, _sides[_open].Items(_group).Count - 1); if (_read) { Build(); return true; } }
        else if (_group + d >= 0 && _group + d < _sides[_open].Groups.Count) { (_group, _row) = (_group + d, 0); Build(); return true; }
        Sync();
        return true;
    }

    public override void Ok()
    {
        if (_open == "info") return;
        if (_open == null)
        {
            var a = _acts[_at];
            if (a.Page is { } p) Go(p);
            else RunOrHold(a.Run, a.Hold);
            return;
        }
        if (There)
        {
            var (s, o) = (_sides[_open], _sides[_open].Items(_group)[_row]);
            RunOrHold(() => s.Open(o), s.Hold == null ? null : () => s.Hold(o));
        }
        else { _right = true; Sync(); }
    }

    public override void Hold()
    {
        if (_open == null) _acts[_at].Hold?.Invoke();
        else if (_open != "info" && There) _sides[_open].Hold?.Invoke(_sides[_open].Items(_group)[_row]);
    }

    /// <summary>I tasti agiscono quando si premono: qui si aspetta di sapere se OK viene lasciato o tenuto giù.</summary>
    private static async void RunOrHold(Action? run, Action? hold)
    {
        if (hold == null || !(Keyboard.IsKeyDown(Key.Enter) || Keyboard.IsKeyDown(Key.Space))) { run?.Invoke(); return; }
        for (var ms = 0; ms < 500; ms += 25)
        {
            await Task.Delay(25);
            if (Keyboard.IsKeyDown(Key.Enter) || Keyboard.IsKeyDown(Key.Space)) continue;
            run?.Invoke();
            return;
        }
        hold();
    }
}
