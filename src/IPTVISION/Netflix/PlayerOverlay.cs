using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using IPTVISION.Models;
using IPTVISION.Services;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

/// <summary>
/// I comandi sopra il video, uguali a PWA/web/src/screens/Player.tsx: barra col tempo che manca, tutto su una riga sotto,
/// pannelli (episodi o canali, audio, velocità) sopra il loro pulsante, "Stai guardando" quando resta in pausa.
/// Vive nella finestra trasparente sopra il video, che non prende mai la tastiera: i tasti arrivano da MainWindow.
/// </summary>
internal sealed class PlayerOverlay : Grid
{
    private readonly MainViewModel _vm;
    private readonly Action _fullscreen, _back;
    private readonly DispatcherTimer _hide = new();
    private static readonly Brush Veil = Nx.B("#73000000");
    private readonly Grid _ui = new() { Background = Veil, Opacity = 0, IsHitTestVisible = false };
    private readonly Grid _bar = new();
    private readonly Grid _ctl = new() { Height = 52, Margin = new Thickness(0, 27, 0, 0) };
    private readonly Border _pop = new() { Background = Nx.Pop, CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 1, 93), Visibility = Visibility.Collapsed };
    private readonly Grid _idle = new() { Background = Nx.B("#A6000000"), Opacity = 0, IsHitTestVisible = false };
    private readonly Grid _flash = new() { IsHitTestVisible = false };
    private readonly Grid _info = new() { Background = Nx.B("#99000000"), Visibility = Visibility.Collapsed };
    private readonly StackPanel _next = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 28, 148) };
    private readonly Dictionary<string, Ctl> _popButtons = [];
    private Ctl? _play, _full, _sound;
    private string? _popId;
    private double _speed = 1;
    private bool _shown, _fullOn;

    public PlayerOverlay(MainViewModel vm, Action fullscreen, Action back)
    {
        (_vm, _fullscreen, _back) = (vm, fullscreen, back);
        TextElement.SetFontFamily(this, Nx.Inter);
        TextElement.SetForeground(this, Brushes.White);
        TextElement.SetFontSize(this, 16);

        var top = new Grid { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(30, 30, 30, 0) };
        var info = new Ctl("info_outline", 40, "Informazioni tecniche", ToggleInfo) { HorizontalAlignment = HorizontalAlignment.Right };
        top.Children.Add(new Ctl("arrow_back", 40, "Indietro (Esc)", () => _back()) { HorizontalAlignment = HorizontalAlignment.Left });
        top.Children.Add(info);
        var bottom = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(20, 0, 20, 30), Children = { _bar, _ctl } };
        _ui.Children.Add(top);
        _ui.Children.Add(bottom);
        _ui.Children.Add(_pop);
        Children.Add(_idle);
        Children.Add(_flash);
        Children.Add(_ui);
        Children.Add(_next);
        Children.Add(_info);
        // Un clic sui comandi non è un clic sul video.
        foreach (var e in new FrameworkElement[] { top, bottom, _pop }) { e.MouseLeftButtonDown += (_, a) => a.Handled = true; }
        _pop.MouseWheel += (_, a) => a.Handled = true;
        _info.MouseLeftButtonDown += (_, a) => { a.Handled = true; ToggleInfo(); };

        _hide.Tick += (_, _) => { if (_popId != null && _pop.IsMouseOver) Restart(); else Hide(); };
        SizeChanged += (_, _) => Rebuild();
        vm.MediaStarted += _ => { SetPop(null); Rebuild(); Show(); };
        vm.PropertyChanged += OnVm;
        // L'anteprima ha già lo sfondo scuro, e il velo le passerebbe sopra.
        vm.Player.ScrubChanged += () => (Preview.Visibility, _ui.Background) = _vm.Player.Previewing ? (Visibility.Visible, Brushes.Transparent) : (Visibility.Collapsed, Veil);
    }

    /// <summary>Il riquadro del punto che si sta scegliendo, sopra la barra: il video lo riempie da sotto.</summary>
    public Border Preview { get; } = new() { Width = 320, Height = 180, BorderBrush = Nx.Text, BorderThickness = new Thickness(2), Visibility = Visibility.Collapsed };

    private readonly DispatcherTimer _details = new() { Interval = TimeSpan.FromSeconds(1) };
    private double W => Math.Max(400, ActualWidth);
    private double H => Math.Max(300, ActualHeight);
    private bool Offer => _vm.NextEpisodeOffer != null;

    private void OnVm(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsPaused) or nameof(MainViewModel.IsPlaying) or nameof(MainViewModel.IsPlaybackBusy) or nameof(MainViewModel.IsIdle):
                _play?.Set(Running ? "pause" : "play_arrow", Running ? "Pausa (Spazio)" : "Riproduci (Spazio)");
                if (_vm.IsPlaying) ApplySpeed();
                Restart();
                Idle();
                break;
            case nameof(MainViewModel.PositionMs) or nameof(MainViewModel.DurationMs):
                _seek?.Update();
                break;
            case nameof(MainViewModel.CurrentNow) or nameof(MainViewModel.CurrentNext) or nameof(MainViewModel.CurrentProgress):
                if (!_vm.IsVod && IsVisible) Rebuild();
                break;
            case nameof(MainViewModel.NowPlayingTitle) or nameof(MainViewModel.NowPlayingSubtitle) or nameof(MainViewModel.HasNextEpisode):
                if (IsVisible) Rebuild();
                break;
            case nameof(MainViewModel.IsMuted) or nameof(MainViewModel.Volume):
                Sound();
                break;
            case nameof(MainViewModel.NextEpisodeOffer) or nameof(MainViewModel.ShowNextEpisodeButton):
                Next();
                Idle();
                break;
            case nameof(MainViewModel.PlaybackError):
                if (_vm.PlaybackError != null) Show();
                break;
        }
    }

    private bool Running => _vm.IsPlaying && !_vm.IsPaused || _vm.IsPlaybackBusy;

    // ---------- Comparsa ----------

    public bool HasPop => _popId != null || _info.Visibility == Visibility.Visible;

    public void ClosePop() { SetPop(null); _info.Visibility = Visibility.Collapsed; _details.Stop(); }

    public void Show()
    {
        Restart();
        if (_shown) return;
        _shown = _ui.IsHitTestVisible = true;
        Nx.Anim(_ui, OpacityProperty, null, 1, .25);
        if (Parent is FrameworkElement p) p.Cursor = null;
        Idle();
    }

    public void Hide()
    {
        _hide.Stop();
        if (!_shown || _seek?.Dragging == true || !(_vm.IsPlaying || _vm.IsPaused)) return;
        _shown = _ui.IsHitTestVisible = false;
        SetPop(null);
        Nx.Anim(_ui, OpacityProperty, null, 0, .25);
        if (Parent is FrameworkElement p) p.Cursor = Cursors.None;
        Idle();
    }

    public void Toggle() { if (_shown) Hide(); else Show(); }

    private void Restart()
    {
        _hide.Stop();
        if (!(_vm.IsPlaying || _vm.IsPaused)) return;
        _hide.Interval = TimeSpan.FromSeconds(_vm.IsPaused ? 6 : 3.5);
        _hide.Start();
    }

    public void SetFull(bool on)
    {
        _fullOn = on;
        _full?.Set(on ? "fullscreen_exit" : "fullscreen", on ? "Esci da schermo intero (F)" : "Schermo intero (F)");
    }

    /// <summary>Pausa o ripresa, col segno grande al centro.</summary>
    public void TogglePlay()
    {
        Blink(Running ? "pause" : "play_arrow");
        _vm.TogglePlayCommand.Execute(null);
        Show();
    }

    public void Skip(int seconds)
    {
        _vm.SeekBy(seconds * 1000);
        if (Math.Abs(seconds) == 10) Blink(seconds < 0 ? "replay_10" : "forward_10");
        Show();
    }

    private void Blink(string icon)
    {
        var b = new Border { Width = 100, Height = 100, CornerRadius = new CornerRadius(50), Background = Nx.B("#80000000"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = new LineGlyph(icon, 42) };
        _flash.Children.Clear();
        _flash.Children.Add(b);
        Nx.Anim(b, OpacityProperty, 1, 0, .65, done: () => _flash.Children.Remove(b));
    }

    /// <summary>In pausa coi comandi spariti: cosa si sta guardando.</summary>
    private void Idle()
    {
        var on = _vm.IsPaused && !_shown && _vm.IsVod && !Offer;
        if (on)
        {
            var name = Nx.Big(_vm.PlayingName ?? "", Math.Clamp(W * .045, 32, 70));
            name.Margin = new Thickness(0, 12, 0, 12);
            var c = Nx.Column(Nx.T("Stai guardando", 20, color: Nx.Text2), name);
            if (_vm.CurrentEpisode is { } e)
            {
                c.Children.Add(Nx.T($"{TextHelpers.SeasonName(e.Season)}: Ep. {e.Number} · {e.DisplayTitle}", 20));
                if (!string.IsNullOrWhiteSpace(e.Plot)) { var p = Nx.T(e.Plot, 18, line: 26, clamp: 4, margin: new Thickness(0, 8, 0, 0)); p.MaxWidth = 640; p.HorizontalAlignment = HorizontalAlignment.Left; c.Children.Add(p); }
            }
            c.VerticalAlignment = VerticalAlignment.Center;
            c.Margin = new Thickness(W * .08, 0, W * .08, 0);
            _idle.Children.Clear();
            _idle.Children.Add(c);
        }
        Nx.Anim(_idle, OpacityProperty, null, on ? 1 : 0, .4);
    }

    // ---------- Barra e pulsanti ----------

    private SeekBar? _seek;

    private void Rebuild()
    {
        if (ActualWidth < 50) return;
        // Mentre si trascina la barra o si sceglie da un pannello non si tocca nulla.
        if (_seek?.Dragging == true) return;
        var live = !_vm.IsVod;
        _bar.Children.Clear();
        _bar.Children.Add(live ? LiveBar() : _seek = new SeekBar(_vm, Show, Preview));
        if (live) _seek = null;

        _ctl.Children.Clear();
        _ctl.ColumnDefinitions.Clear();
        foreach (var x in new[] { 1, 1.1, 1 }) _ctl.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(x, GridUnitType.Star) });
        _popButtons.Clear();
        var gap = Math.Clamp(W * .0295, 10, 38);
        _play = new Ctl(Running ? "pause" : "play_arrow", 44, "Riproduci/pausa (Spazio)", TogglePlay);
        _sound = new Ctl("volume_up", 44, "Disattiva audio (M)", () => _vm.ToggleMuteCommand.Execute(null));
        Ctl[] first = live
            ? [new Ctl("keyboard_arrow_down", 44, "Canale precedente (↓)", () => _vm.PreviousChannelCommand.Execute(null)), new Ctl("keyboard_arrow_up", 44, "Canale successivo (↑)", () => _vm.NextChannelCommand.Execute(null))]
            : [new Ctl("replay_10", 44, "Indietro 10 secondi (←)", () => Skip(-10)), new Ctl("forward_10", 44, "Avanti 10 secondi (→)", () => Skip(10))];
        var left = Nx.Row(gap, [_play, .. first, Volume(_sound)]);
        _ctl.Children.Add(left);

        var what = Nx.T(null, 20, line: 24, margin: new Thickness(20, 5, 20, 0));
        what.TextAlignment = TextAlignment.Center;
        what.Inlines.Add(new Run((live ? _vm.CurrentChannel?.Name : _vm.PlayingName) ?? "") { FontWeight = FontWeights.Medium });
        if (live && _vm.CurrentNow is { } now) what.Inlines.Add(new Run("  " + now.Title));
        else if (_vm.CurrentEpisode is { } e) what.Inlines.Add(new Run($"  {e.Label}   {e.DisplayTitle}"));
        SetColumn(what, 1);
        _ctl.Children.Add(what);

        var right = new List<FrameworkElement>();
        if (live && _vm.CurrentChannel is { } ch)
        {
            Ctl star = null!;
            star = new Ctl(ch.IsFavorite ? "star" : "star_border", 44, "Preferito (P)", () => { _vm.ToggleFavoriteCommand.Execute(ch); star.Set(ch.IsFavorite ? "star" : "star_border", "Preferito (P)"); });
            right.Add(star);
        }
        if (_vm.PrecedingEpisode != null) right.Add(new Ctl("skip_previous", 44, "Episodio precedente (PagGiù)", () => _vm.PreviousEpisodeCommand.Execute(null)));
        if (_vm.FollowingEpisode != null) right.Add(PopButton("next", "skip_next", "Episodio successivo (PagSu)", () => { SetPop(null); _vm.NextEpisodeCommand.Execute(null); }));
        if (live) right.Add(PopButton("list", "list", "Canali (L)"));
        else if (_vm.CurrentEpisode != null) right.Add(PopButton("list", "video_library", "Episodi (L)"));
        right.Add(PopButton("audio", "subtitles", live ? "Qualità e audio" : "Audio e sottotitoli"));
        if (!live) right.Add(PopButton("speed", "speed", "Velocità"));
        right.Add(_full = new Ctl("fullscreen", 44, "Schermo intero (F)", _fullscreen));
        SetFull(_fullOn);
        var r = Nx.Row(gap, [.. right]);
        r.HorizontalAlignment = HorizontalAlignment.Right;
        SetColumn(r, 2);
        _ctl.Children.Add(r);
        // Sugli altri pulsanti il pannello aperto si chiude, come nella PWA.
        foreach (var b in left.Children.OfType<FrameworkElement>().Concat(right).Where(b => !_popButtons.ContainsValue((b as Ctl)!))) b.MouseEnter += (_, _) => SetPop(null);
        if (_popId is { } id && _popButtons.TryGetValue(id, out var on)) on.On = true;
        Sound();
    }

    private Ctl PopButton(string id, string icon, string title, Action? click = null)
    {
        var b = new Ctl(icon, 44, title, click ?? (() => SetPop(id))) { ToolTip = null };
        b.MouseEnter += (_, _) => SetPop(id);
        return _popButtons[id] = b;
    }

    /// <summary>← durante la diretta: l'elenco dei canali.</summary>
    public void OpenList() { Show(); SetPop("list"); }

    /// <summary>L: apre o chiude l'elenco dei canali o degli episodi.</summary>
    public void ToggleList() { Show(); SetPop(_popId == "list" ? null : "list"); }

    private void SetPop(string? id)
    {
        if (id == _popId || (id != null && !_popButtons.ContainsKey(id))) return;
        _popId = id;
        foreach (var (k, b) in _popButtons) b.On = k == id;
        // Il pannello copre la barra, che tiene il suo posto.
        _bar.Visibility = id != null ? Visibility.Hidden : Visibility.Visible;
        _pop.Visibility = id != null ? Visibility.Visible : Visibility.Collapsed;
        _pop.Child = id switch { "next" => NextPreview(), "list" => _vm.IsVod ? EpisodeList() : ChannelList(), "audio" => Tracks(), "speed" => Speeds(), _ => null };
        if (id != null) Nx.FadeIn(_pop, .2);
    }

    private Grid Volume(Ctl button)
    {
        const double h = 171;
        var fill = new Border { Background = Nx.Accent, VerticalAlignment = VerticalAlignment.Bottom, Width = 11 };
        var knob = new Ellipse { Width = 23, Height = 23, Fill = Nx.Accent, VerticalAlignment = VerticalAlignment.Bottom };
        var box = new Border { Width = 34, Height = h, CornerRadius = new CornerRadius(2), Background = Nx.Pop, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Top, Child = new Grid { Margin = new Thickness(0, 12, 0, 12), Children = { new Border { Width = 11, Background = Nx.B("#80786A") }, fill, knob } } };
        var area = new Border { Width = 44, Height = h + 11, Background = Brushes.Transparent, Child = box, Visibility = Visibility.Collapsed };
        var canvas = new Canvas { Width = 44, Height = 44, Children = { area } };
        Canvas.SetBottom(area, 44);
        void Update()
        {
            var v = _vm.IsMuted ? 0 : Math.Min(1, _vm.Volume / 100.0);
            fill.Height = v * (h - 24);
            knob.Margin = new Thickness(0, 0, 0, v * (h - 24 - 23));
        }
        void Set(MouseEventArgs e)
        {
            var v = 1 - (e.GetPosition(box).Y - 23.5) / (h - 47);
            _vm.Volume = (int)Math.Round(Math.Clamp(v, 0, 1) * 100);
            if (_vm.IsMuted && _vm.Volume > 0) _vm.IsMuted = false;
            Show();
        }
        box.MouseLeftButtonDown += (_, e) => { e.Handled = true; box.CaptureMouse(); Set(e); };
        box.MouseMove += (_, e) => { if (box.IsMouseCaptured) Set(e); };
        box.MouseLeftButtonUp += (_, _) => box.ReleaseMouseCapture();
        var g = new Grid { Width = 44, Height = 44, Background = Brushes.Transparent, Children = { canvas, button } };
        g.MouseEnter += (_, _) => { area.Visibility = Visibility.Visible; _bar.Visibility = Visibility.Hidden; };
        g.MouseLeave += (_, _) => { area.Visibility = Visibility.Collapsed; if (_popId == null) _bar.Visibility = Visibility.Visible; };
        _volume = Update;
        return g;
    }

    private Action? _volume;

    private void Sound()
    {
        _volume?.Invoke();
        var off = _vm.IsMuted || _vm.Volume == 0;
        _sound?.Set(off ? "volume_off" : "volume_up", off ? "Attiva audio (M)" : "Disattiva audio (M)");
    }

    private FrameworkElement LiveBar()
    {
        var (now, next) = (_vm.CurrentNow, _vm.CurrentNext);
        var times = new Grid { Height = 20 };
        if (now != null) times.Children.Add(Nx.T(now.TimeRange, 14, color: Nx.Soft));
        if (next != null) { var n = Nx.T($"Dopo: {next.TimeRange.Split(' ')[0]} {next.Title}", 14, color: Nx.Soft); n.HorizontalAlignment = HorizontalAlignment.Right; times.Children.Add(n); }
        var g = new Grid { Height = 28, Margin = new Thickness(0, 0, 8, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new ProgressLine(now != null ? _vm.CurrentProgress : 1, now != null));
        var dot = Nx.LiveDot("IN DIRETTA");
        dot.Margin = new Thickness(18, 0, 0, 0);
        dot.VerticalAlignment = VerticalAlignment.Center;
        SetColumn(dot, 1);
        g.Children.Add(dot);
        return Nx.Column(now != null || next != null ? times : null, g);
    }

    public double Speed { get => _speed; set { _speed = value; ApplySpeed(); } }

    private void ApplySpeed()
    {
        var want = _vm.IsVod ? (float)_speed : 1f;
        try { if (Math.Abs(_vm.Player.Player.Rate - want) > .01) _vm.Player.Player.SetRate(want); }
        catch (Exception ex) { Log.Write("Velocità non cambiata", ex); }
    }

    // ---------- Pannelli ----------

    private double Vw(double min, double vw, double max) => Math.Clamp(W * vw / 100, min, max);

    private Tap Option(string label, bool on, Action pick)
    {
        var (size, pad) = (Vw(15, 1.6, 24), Vw(36, 3.67, 56));
        var t = Nx.T(label, size, color: on ? Brushes.White : Nx.B("#B8B1A2"));
        t.VerticalAlignment = VerticalAlignment.Center;
        var g = new Grid { Children = { t } };
        t.Margin = new Thickness(pad, 0, pad, 0);
        if (on) g.Children.Add(new Glyph("check", 24) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(Vw(8, 1.2, 20), 0, 0, 0) });
        var b = new Tap(() => { pick(); SetPop(null); }, label) { Height = size * 1.2 + 2 * Vw(11, 1.33, 20), Hover = Nx.B("#14FFFAF0"), Child = g };
        b.MouseEnter += (_, _) => t.Foreground = Brushes.White;
        b.MouseLeave += (_, _) => { if (!on) t.Foreground = Nx.B("#B8B1A2"); };
        return b;
    }

    private StackPanel Col(string title, IEnumerable<Tap> options)
    {
        var (p, x) = (Vw(12, 1.33, 20), Vw(36, 3.67, 56));
        var c = Nx.Column(Nx.T(title, Vw(18, 2, 30), FontWeights.Medium, margin: new Thickness(x, p, x, p)));
        foreach (var o in options) c.Children.Add(o);
        c.MinWidth = Vw(170, 27, 420);
        return c;
    }

    private FrameworkElement Cols(params StackPanel?[] cols) => new SmoothScroll { MaxHeight = H * .75, Margin = new Thickness(8), Content = Nx.Row(0, cols) };

    private FrameworkElement Tracks()
    {
        var qualities = _vm.LiveQualities();
        var q = _vm.LiveQualityIndex();
        var p = _vm.Player;
        var audio = p.GetAudioTracks();
        var subs = p.GetSubtitleTracks();
        return Cols(
            qualities.Count > 0 ? Col("Qualità", qualities.Select(x => Option(x.Item2, x.Item1 == q, () => _vm.SetLiveQuality(x.Item1)))) : null,
            Col("Audio", audio.Count > 1 ? audio.Select(x => Option(x.Name, x.Id == p.CurrentAudioTrack, () => p.CurrentAudioTrack = x.Id)) : [Option("Originale", true, () => { })]),
            Col("Sottotitoli", subs.Where(x => x.Id >= 0).Select(x => Option(x.Name, x.Id == p.CurrentSubtitle, () => p.CurrentSubtitle = x.Id)).Prepend(Option("Disattivati", p.CurrentSubtitle < 0, () => p.CurrentSubtitle = -1))));
    }

    private FrameworkElement Speeds() => Cols(Col("Velocità di riproduzione", new[] { .5, .75, 1, 1.25, 1.5 }.Select(v =>
        Option(v == 1 ? "1x (normale)" : FormattableString.Invariant($"{v}x"), v == _speed, () => Speed = v))));

    private static TextBlock H3(string text) => Nx.T(text, 30, FontWeights.Medium, margin: new Thickness(20, 16, 20, 18));

    private Grid Listing(double width, FrameworkElement head, FrameworkElement rows)
    {
        var g = new Grid { Width = Math.Min(width, W - 2), Height = H * .75, ClipToBounds = true };
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition());
        SetRow(rows, 1);
        g.Children.Add(head);
        g.Children.Add(rows);
        return g;
    }

    private static Border Ring(FrameworkElement child, bool on, Thickness padding) => new() { BorderBrush = on ? Brushes.White : Brushes.Transparent, BorderThickness = new Thickness(3), Padding = padding, Child = child };

    private FrameworkElement ChannelList()
    {
        var list = _vm.Playlist is { } pl && pl.Contains(_vm.CurrentChannel) ? pl : _vm.ChannelsOf(null);
        const double row = 85;
        var panel = new BlockPanel();
        var scroll = new SmoothScroll { Content = panel };
        panel.Set(list.Select((c, i) => new Block(i + "|" + c.StreamId, row, () => Row(c))).ToList(), 760);
        scroll.ScrollChanged += (_, e) => panel.Look(e.VerticalOffset, e.ViewportHeight);
        var at = _vm.CurrentChannel is { } cur ? list.ToList().IndexOf(cur) : 0;
        var y = Math.Max(0, at * row - H * .75 / 2);
        panel.Look(y, H);
        scroll.Loaded += (_, _) => scroll.ScrollToVerticalOffset(y);
        return Listing(760, H3("Canali"), scroll);

        FrameworkElement Row(Channel c)
        {
            var on = c == _vm.CurrentChannel;
            var im = new Grid { Width = 108, Height = 61, Background = Nx.ChannelBg(108, 61), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left, Children = { ChannelCard.Logo(c, new Thickness(18, 8, 18, 8), 16) } };
            var now = Nx.T(null, 16, color: Nx.B("#B8B1A2"), line: 22);
            now.SetBinding(TextBlock.TextProperty, new Binding(nameof(Channel.NowTitle)) { Source = c, TargetNullValue = "In diretta" });
            var tx = Nx.Column(Nx.T((c.Num > 0 ? $"{c.Num}  " : "") + c.Name, 21, FontWeights.Medium, line: 25), now);
            tx.VerticalAlignment = VerticalAlignment.Center;
            tx.Margin = new Thickness(130, 0, c.NowTitle != null ? 154 : 0, 0);
            var g = new Grid { Children = { im, tx } };
            if (c.NowTitle != null) g.Children.Add(Bar(c.NowProgress));
            return new Tap(() => { SetPop(null); if (!on) _vm.PlayChannel(c, list); }, c.Name) { Normal = on ? Nx.B("#80000000") : Brushes.Transparent, Hover = on ? Nx.B("#80000000") : Nx.B("#40000000"), Child = Ring(g, on, new Thickness(27, 9, 27, 9)) };
        }
    }

    private static Grid Bar(double p) { var l = Nx.Line(p, 2); l.Width = 132; l.HorizontalAlignment = HorizontalAlignment.Right; l.VerticalAlignment = VerticalAlignment.Center; return l; }

    private void Scene(Action<string?> then)
    {
        _ = Load();
        async Task Load()
        {
            var card = _vm.PlayingTitle is { } t ? await TitleArt.CardOf(t) : null;
            then(Tmdb.Img(card?.Backdrop, "w500") ?? _vm.PlayingCover);
        }
    }

    /// <summary>L'episodio con figura e trama.</summary>
    private Grid Body(Episode e, FrameworkElement over, TextBlock plot)
    {
        var im = new Grid { Width = 250, Height = 140, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = Nx.Surface };
        if (!string.IsNullOrWhiteSpace(e.Image)) im.Children.Add(Nx.Pic(e.Image, 250));
        else Scene(url => im.Children.Insert(0, Nx.Pic(url, 250)));
        im.Children.Add(over);
        plot.Margin = new Thickness(280, 0, 0, 0);
        return new Grid { Children = { im, plot } };
    }

    private static LineGlyph BigPlay() => new("play_arrow", 64) { Opacity = .8 };

    private FrameworkElement EpisodeList()
    {
        var eps = _vm.PlayingEpisodes;
        if (_vm.CurrentEpisode is not { } cur) return new Border();
        var seasons = eps.Select(e => e.Season).Distinct().OrderBy(TextHelpers.SeasonOrder).ToList();
        var (season, open) = (cur.Season, cur.Id);
        var host = new Grid { ClipToBounds = true };
        var name = _vm.PlayingTitle?.Name ?? "";
        Episodes(0);
        return host;

        void Slide(Grid page, double from)
        {
            host.Children.Clear();
            host.Children.Add(page);
            if (from == 0) return;
            var x = new TranslateTransform();
            page.RenderTransform = x;
            Nx.Anim(x, TranslateTransform.XProperty, from * page.Width, 0, .25);
        }

        void Seasons()
        {
            var rows = new StackPanel();
            foreach (var n in seasons)
            {
                var g = new Grid { Children = { Nx.T(TextHelpers.SeasonName(n), 21, FontWeights.Medium, line: 25, margin: new Thickness(66, 30, 30, 30)) } };
                if (n == season) g.Children.Add(new Glyph("check", 24) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(26, 0, 0, 0) });
                rows.Children.Add(new Tap(() => { season = n; Episodes(1); }, TextHelpers.SeasonName(n)) { Hover = Nx.B("#40000000"), Child = g });
            }
            Slide(Listing(760, H3(name), new SmoothScroll { Content = rows }), -1);
        }

        void Episodes(double from)
        {
            FrameworkElement head = H3(name);
            if (seasons.Count > 1)
            {
                var t = Nx.T(TextHelpers.SeasonName(season), 30, FontWeights.Medium);
                head = new Tap(Seasons, "Tutte le stagioni") { Margin = new Thickness(20, 16, 20, 18), HorizontalAlignment = HorizontalAlignment.Left, Child = Nx.Row(16, new LineGlyph("arrow_back", 30), t) };
            }
            var rows = new StackPanel();
            var scroll = new SmoothScroll { Content = rows };
            Fill();
            Slide(Listing(760, head, scroll), from);
            scroll.Loaded += (_, _) =>
            {
                if (rows.Children.OfType<Tap>().FirstOrDefault(t => (string)t.Tag == open) is { } on)
                    scroll.ScrollToVerticalOffset(on.TranslatePoint(new Point(), rows).Y - scroll.ViewportHeight / 2 + on.ActualHeight / 2);
            };

            void Fill()
            {
                rows.Children.Clear();
                foreach (var e in eps.Where(e => e.Season == season))
                {
                    var on = e.Id == open;
                    var playing = e.Id == cur.Id;
                    var n = Nx.T(e.Number.ToString(), 21, FontWeights.Medium, margin: new Thickness(16, 0, 0, 0));
                    var hd = new Grid { Children = { n, Nx.T(e.DisplayTitle, 21, FontWeights.Medium, margin: new Thickness(66, 0, 150, 0)), Bar(_vm.ProgressOf(e.Key)) } };
                    var c = Nx.Column(hd);
                    if (on)
                    {
                        var text = Nx.T(string.IsNullOrWhiteSpace(e.Plot) ? e.DurationText : e.Plot, 21, line: 25, clamp: 0);
                        FrameworkElement over = playing ? new Border { Background = Nx.B("#99000000"), Child = new TextBlock { Text = "In riproduzione", FontSize = 21, FontWeight = FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } } : BigPlay();
                        var bd = Body(e, over, text);
                        bd.Margin = new Thickness(0, 17, 0, 0);
                        c.Children.Add(bd);
                    }
                    rows.Children.Add(new Tap(() =>
                    {
                        if (!on) { open = e.Id; Fill(); return; }
                        SetPop(null);
                        if (!playing) _vm.PlayEpisode(e);
                    }, $"{e.Label} {e.DisplayTitle}") { Tag = e.Id, Normal = on ? Nx.B("#80000000") : Brushes.Transparent, Hover = on ? Nx.B("#80000000") : Nx.B("#40000000"), Child = Ring(c, on, new Thickness(27)) });
                }
            }
        }
    }

    private FrameworkElement NextPreview()
    {
        if (_vm.FollowingEpisode is not { } e) return new Border();
        var text = Nx.T(null, 21, line: 25, clamp: 6);
        text.Inlines.Add(new Run($"{e.Number}   {e.DisplayTitle}") { FontWeight = FontWeights.Medium });
        text.Inlines.Add(new LineBreak());
        text.Inlines.Add(new Run(string.IsNullOrWhiteSpace(e.Plot) ? e.DurationText : e.Plot));
        var c = Nx.Column(H3("Prossimo episodio"), new Tap(() => { SetPop(null); _vm.NextEpisodeCommand.Execute(null); }, "Prossimo episodio") { Normal = Nx.B("#80000000"), Padding = new Thickness(30), Child = Body(e, BigPlay(), text) });
        c.Width = Math.Min(700, W - 2);
        return c;
    }

    // ---------- Fine episodio ----------

    /// <summary>Alla fine il pulsante si riempie e parte il successivo; ai titoli di coda c'è già, senza conto alla rovescia.</summary>
    private void Next()
    {
        _next.Children.Clear();
        if (!Offer && !_vm.ShowNextEpisodeButton) return;
        if (Offer) _next.Children.Add(Button("Torna alla serie", false, () => { _vm.CancelNextEpisodeCommand.Execute(null); _back(); }));
        _next.Children.Add(Button("Prossimo episodio", true, () => { if (Offer) _vm.PlayNextEpisodeNowCommand.Execute(null); else _vm.NextEpisodeCommand.Execute(null); }));
        Nx.FadeIn(_next, .3);

        Tap Button(string text, bool go, Action click)
        {
            var row = Nx.Row(8, go ? new Glyph("play_arrow", 24) : null, Nx.T(text, 18, FontWeights.Medium));
            foreach (FrameworkElement e in row.Children) e.VerticalAlignment = VerticalAlignment.Center;
            row.Margin = new Thickness(22, 0, 22, 0);
            var g = new Grid();
            if (go && Offer)
            {
                var fill = new Border { Background = Nx.Text, RenderTransform = new ScaleTransform(0, 1) };
                fill.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(10)));
                g.Children.Add(fill);
            }
            g.Children.Add(row);
            g.SizeChanged += (_, _) => g.Clip = Nx.Rounded(g.ActualWidth, g.ActualHeight, 4);
            var b = new Tap(click, text) { Height = 48, Margin = new Thickness(12, 0, 0, 0), CornerRadius = new CornerRadius(4), Normal = go ? Nx.Text2 : Nx.B("#B3807662"), Child = g };
            TextElement.SetForeground(b, go ? Brushes.Black : Brushes.White);
            return b;
        }
    }

    // ---------- Informazioni ----------

    /// <summary>I dati tecnici della riproduzione, per capire perché un film non parte.</summary>
    public void ToggleInfo()
    {
        if (_info.Visibility == Visibility.Visible) { ClosePop(); return; }
        Show();
        SetPop(null);
        var rows = new StackPanel();
        void Fill()
        {
            rows.Children.Clear();
            foreach (var (name, value) in _vm.Player.Details())
            {
                var v = Mono(value);
                v.Margin = new Thickness(130, 0, 0, 0);
                rows.Children.Add(new Grid { Margin = new Thickness(6, 0, 6, 6), Children = { Nx.T(name, 13, color: Nx.Text3), v } });
            }
            rows.Children.Add(Nx.T("Registro", 16, FontWeights.Bold, Nx.Text2, margin: new Thickness(6, 10, 6, 6)));
            var log = Mono(string.Join('\n', _vm.Player.History));
            log.Margin = new Thickness(6, 0, 6, 0);
            rows.Children.Add(log);
        }
        Fill();
        _details.Tick -= Tick;
        _details.Tick += Tick;
        _details.Start();

        var copyText = Nx.T("Copia", 16, FontWeights.SemiBold, Nx.Accent);
        var copy = new Tap(() =>
        {
            var text = string.Join('\n', _vm.Player.Details().Select(x => $"{x.Name}: {x.Value}").Concat(["", "Registro:"]).Concat(_vm.Player.History));
            try { Clipboard.SetText(text); copyText.Text = "Copiato"; }
            catch (Exception ex) { Log.Write("Appunti non disponibili", ex); }
        }, "Copia") { Padding = new Thickness(12, 8, 12, 8), CornerRadius = new CornerRadius(12), Hover = Nx.SurfaceHover, Child = copyText };
        var close = new Tap(ToggleInfo, "Chiudi") { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Hover = Nx.SurfaceHover, Child = new Glyph("close", 24, Nx.Text) { HorizontalAlignment = HorizontalAlignment.Center } };
        var right = Nx.Row(0, copy, close);
        right.HorizontalAlignment = HorizontalAlignment.Right;
        var title = Nx.T("Informazioni tecniche", 16, FontWeights.Bold, Nx.Text2, margin: new Thickness(6, 0, 0, 0));
        title.VerticalAlignment = VerticalAlignment.Center;
        var head = new Grid { Margin = new Thickness(0, 0, 0, 6), Children = { title, right } };
        DockPanel.SetDock(head, Dock.Top);
        var box = new Border { Width = Math.Min(640, W - 32), MaxHeight = H - 32, Background = Nx.Panel, CornerRadius = new CornerRadius(16), Padding = new Thickness(16), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = new DockPanel { Children = { head, new SmoothScroll { Content = rows } } } };
        box.MouseLeftButtonDown += (_, e) => e.Handled = true;
        _info.Children.Clear();
        _info.Children.Add(box);
        _info.Visibility = Visibility.Visible;
        Nx.FadeIn(_info, .2);
        _refresh = Fill;

        static TextBlock Mono(string text) => new() { Text = text, FontFamily = new FontFamily("Consolas"), FontSize = 12, Foreground = Nx.Text, TextWrapping = TextWrapping.Wrap };
    }

    private Action? _refresh;
    private void Tick(object? sender, EventArgs e) { if (IsVisible) _refresh?.Invoke(); else ClosePop(); }

    // ---------- Pezzi ----------

    /// <summary>Un comando: si ingrandisce sotto il puntatore.</summary>
    private sealed class Ctl : Border
    {
        private readonly ScaleTransform _s = new(1, 1);
        private readonly LineGlyph _g;
        private readonly Action _click;
        private bool _on;

        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new TapPeer(this, _click);

        public Ctl(string icon, double size, string title, Action click)
        {
            _click = click;
            Child = _g = new LineGlyph(icon, size);
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            VerticalAlignment = VerticalAlignment.Top;
            RenderTransform = _s;
            RenderTransformOrigin = new Point(.5, .5);
            ToolTip = title;
            System.Windows.Automation.AutomationProperties.SetName(this, title);
            MouseEnter += (_, _) => Scale();
            MouseLeave += (_, _) => Scale();
            MouseLeftButtonDown += (_, e) => { e.Handled = true; click(); };
        }

        public bool On { set { _on = value; Scale(); } }
        public void Set(string icon, string title) { _g.Icon = icon; if (ToolTip != null) ToolTip = title; }

        private void Scale()
        {
            var to = _on || IsMouseOver ? 1.3 : 1;
            Nx.Anim(_s, ScaleTransform.ScaleXProperty, null, to, .15);
            Nx.Anim(_s, ScaleTransform.ScaleYProperty, null, to, .15);
        }
    }

    /// <summary>La barra dell'avanzamento, con la palla in fondo alla parte piena.</summary>
    private class ProgressLine : Grid
    {
        private readonly ColumnDefinition _a = new(), _b = new();
        private readonly Ellipse _knob = new() { Width = 15, Height = 15, Fill = Nx.Accent, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, -7.5, 0) };
        protected readonly Grid Track = new() { Height = 4, Background = Nx.B("#80786A"), VerticalAlignment = VerticalAlignment.Center };

        public ProgressLine(double v, bool knob)
        {
            Height = 28;
            Background = Brushes.Transparent;
            Children.Add(Track);
            var g = new Grid();
            g.ColumnDefinitions.Add(_a);
            g.ColumnDefinitions.Add(_b);
            g.Children.Add(new Border { Background = Nx.Accent, VerticalAlignment = VerticalAlignment.Center });
            ((Border)g.Children[0]).SetBinding(HeightProperty, new Binding(nameof(ActualHeight)) { Source = Track });
            if (knob) g.Children.Add(_knob);
            Children.Add(g);
            Value(v);
        }

        protected void Value(double v)
        {
            v = double.IsFinite(v) ? Math.Clamp(v, 0, 1) : 0;
            _a.Width = new GridLength(v, GridUnitType.Star);
            _b.Width = new GridLength(1 - v, GridUnitType.Star);
        }
    }

    /// <summary>La barra per spostarsi nel film, col tempo sotto il puntatore e quello che manca in fondo.</summary>
    private sealed class SeekBar : Grid
    {
        private sealed class Line : ProgressLine { public Line() : base(0, true) { } public void Set(double v) => Value(v); public void Thick(bool on) => Nx.Anim(Track, HeightProperty, null, on ? 8 : 4, .2); }

        private readonly MainViewModel _vm;
        private readonly Line _line = new() { Cursor = Cursors.Hand };
        private readonly TextBlock _left = Nx.T("--:--", 16, line: 20, margin: new Thickness(18, 0, 0, 0));
        private readonly TextBlock _tipText = Nx.T(null, 16);
        private readonly Border _tip;
        private readonly Border _preview;
        private double _drag;
        public bool Dragging { get; private set; }

        public SeekBar(MainViewModel vm, Action any, Border preview)
        {
            (_vm, _preview) = (vm, preview);
            Margin = new Thickness(0, 0, 8, 0);
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _tip = new Border { Background = Nx.Pop, CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 4, 10, 4), Child = _tipText, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            Canvas.SetBottom(_tip, 30);
            Children.Add(_line);
            Canvas.SetBottom(_preview, 72);
            (_preview.Parent as Canvas)?.Children.Remove(_preview);
            Children.Add(new Canvas { Children = { _preview, _tip }, IsHitTestVisible = false });
            _left.VerticalAlignment = VerticalAlignment.Center;
            SetColumn(_left, 1);
            Children.Add(_left);
            _line.MouseEnter += (_, _) => _line.Thick(true);
            _line.MouseLeave += (_, _) => { _line.Thick(false); if (!Dragging) _tip.Visibility = Visibility.Collapsed; };
            _line.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                if (_vm.DurationMs <= 0) return;
                Dragging = _vm.IsSeeking = true;
                _line.CaptureMouse();
                Drag(At(e));
            };
            _line.MouseMove += (_, e) =>
            {
                var v = At(e);
                Tip(v);
                if (!Dragging) return;
                // Un clic va al punto e basta; trascinando se ne vede il fotogramma.
                if (v != _drag) _vm.Player.ScrubTo((long)(v * _vm.DurationMs));
                Drag(v);
                any();
            };
            _line.MouseLeftButtonUp += (_, _) => _line.ReleaseMouseCapture();
            // Anche se il trascinamento si interrompe da fuori, la barra non resta bloccata.
            _line.LostMouseCapture += (_, _) =>
            {
                if (!Dragging) return;
                Dragging = _vm.IsSeeking = false;
                var to = (long)(_drag * _vm.DurationMs);
                if (_vm.Player.Scrub == null) _vm.SeekTo(to); else { _vm.Player.EndScrub(true); _vm.PositionMs = to; }
                if (!_line.IsMouseOver) _tip.Visibility = Visibility.Collapsed;
            };
            Update();
        }

        private double At(MouseEventArgs e) => Math.Clamp(e.GetPosition(_line).X / Math.Max(1, _line.ActualWidth), 0, 1);
        private void Drag(double v) { _drag = v; Draw(v); }

        private void Tip(double v)
        {
            if (_vm.DurationMs <= 0) return;
            _tipText.Text = TextHelpers.FormatTime((long)(v * _vm.DurationMs));
            _tip.Visibility = Visibility.Visible;
            _tip.Measure(new Size(200, 60));
            // Mentre si trascina, il minutaggio sta sotto il fotogramma.
            var x = v * _line.ActualWidth;
            if (Dragging) x = Math.Clamp(x, _preview.Width / 2, Math.Max(_preview.Width / 2, _line.ActualWidth - _preview.Width / 2));
            Canvas.SetLeft(_preview, x - _preview.Width / 2);
            Canvas.SetLeft(_tip, x - _tip.DesiredSize.Width / 2);
        }

        public void Update() { if (!Dragging) Draw(_vm.DurationMs > 0 ? Math.Min(1, (double)_vm.PositionMs / _vm.DurationMs) : 0); }

        private void Draw(double v)
        {
            _line.Set(v);
            _left.Text = _vm.DurationMs > 0 ? TextHelpers.FormatTime((long)(_vm.DurationMs * (1 - v))) : "--:--";
        }
    }
}

/// <summary>I segni del player, a contorno; quelli che non ci sono vengono dalle icone piene.</summary>
internal sealed class LineGlyph : FrameworkElement
{
    private const string Speaker = "M1.2 8.4h4.5L11.2 3.6v16.8l-5.5-4.8H1.2z", Ten = "10";
    private static readonly Dictionary<string, (string Path, bool Fill, bool Ten)> Paths = new()
    {
        ["play_arrow"] = ("M5 3.6v16.8L20 12z", true, false),
        ["pause"] = ("M3.8 2.7h6.5v18.6H3.8zM13.7 2.7h6.5v18.6h-6.5z", true, false),
        ["replay_10"] = ("M3 7.2A10 10 0 1 0 8 2.9M2.6 1.4v5.8h5.8", false, true),
        ["forward_10"] = ("M21 7.2A10 10 0 1 1 16 2.9M21.4 1.4v5.8h-5.8", false, true),
        ["volume_up"] = (Speaker + "M14 8.8a4.6 4.6 0 0 1 0 6.4M17 6.2a8.4 8.4 0 0 1 0 11.6M20 3.6a12 12 0 0 1 0 16.8", false, false),
        ["volume_off"] = (Speaker + "M14.6 8.6l6.8 6.8M21.4 8.6l-6.8 6.8", false, false),
        ["skip_next"] = ("M2.8 3.8v16.4L16.6 12zM20.9 2.8v18.4", false, false),
        ["skip_previous"] = ("M21.2 3.8v16.4L7.4 12zM3.1 2.8v18.4", false, false),
        ["video_library"] = ("M1.2 12h14.6v8.6H1.2zM5 8.4V8h14.6v8.4h-.4M8.6 4.4V4h14.2v8.6h-.4", false, false),
        ["subtitles"] = ("M1.6 3.4h20.8v14.4h-4.2v3.6l-4.4-3.6H1.6zM5 8.6h6M13 8.6h6M5 12.6h3.4M10.4 12.6H19", false, false),
        ["speed"] = ("M5.2 20.4a10.6 10.6 0 1 1 13.6 0M12 13.6l4.8-4.8", false, false),
        ["fullscreen"] = ("M1.2 8.4V3.6h6M16.8 3.6h6v4.8M22.8 15.6v4.8h-6M7.2 20.4h-6v-4.8", false, false),
        ["fullscreen_exit"] = ("M7.2 3.6v4.8h-6M22.8 8.4h-6V3.6M16.8 20.4v-4.8h6M1.2 15.6h6v4.8", false, false),
        ["arrow_back"] = ("M21.4 12H3.4M10.6 4.4L3 12l7.6 7.6", false, false),
        ["info_outline"] = ("M2 12a10 10 0 1 0 20 0a10 10 0 1 0 -20 0M12 10.6v6.6M12 6.4v2.2", false, false),
        ["keyboard_arrow_up"] = ("M3.6 16.4L12 8l8.4 8.4", false, false),
        ["keyboard_arrow_down"] = ("M3.6 7.6L12 16l8.4-8.4", false, false),
        ["list"] = ("M1.6 5h20.8M1.6 12h20.8M1.6 19h20.8", false, false),
    };
    private static readonly Dictionary<string, Geometry> Cache = [];
    private string _icon;

    public LineGlyph(string icon, double size)
    {
        _icon = icon;
        Width = Height = size;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
    }

    public string Icon { set { if (_icon == value) return; _icon = value; InvalidateVisual(); } }

    protected override void OnRender(DrawingContext dc)
    {
        var (path, fill, ten) = Paths.TryGetValue(_icon, out var p) ? p : (Icons.Paths[_icon], true, false);
        if (!Cache.TryGetValue(_icon, out var g)) { g = Geometry.Parse(path); g.Freeze(); Cache[_icon] = g; }
        var ink = TextElement.GetForeground(this);
        dc.PushTransform(new ScaleTransform(Width / 24, Height / 24));
        dc.DrawGeometry(fill ? ink : null, fill ? null : new Pen(ink, 2.1), g);
        if (ten)
        {
            var t = new FormattedText(Ten, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Nx.Inter, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), 9, ink, 1);
            dc.DrawText(t, new Point(12 - t.Width / 2, 15.4 - t.Baseline));
        }
        dc.Pop();
    }
}
