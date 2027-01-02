using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using IPTVISION.Models;
using IPTVISION.Services;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

/// <summary>
/// Il player della modalità TV, come Netflix: in alto Indietro e Ricomincia, in basso il tasto tondo con la linea e sotto le
/// pastiglie, dal nome fisso perché ci stiano sempre tutte: le lingue si scelgono nel pannello. ◀▶ scorrono il tempo e OK
/// conferma. In diretta ▲▼ cambiano canale, ◀ apre l'elenco.
/// Sta nella finestra trasparente sopra il video: attesa, notifiche e numero digitato sono quelli di MainWindow.xaml.
/// </summary>
internal sealed class TvPlayer : Grid
{
    private sealed record Btn(string Label, string? Icon, Action Run);
    /// <summary>Una voce dei pannelli; Run null = titolo di un gruppo.</summary>
    private sealed record Opt(string Label, string? Sub = null, bool On = false, Action? Run = null, Channel? Channel = null);

    private static readonly double[] Speeds = [.5, .75, 1, 1.25, 1.5, 2];
    private static readonly System.Globalization.CultureInfo It = System.Globalization.CultureInfo.GetCultureInfo("it-IT");

    private readonly MainViewModel _vm;
    private readonly PlayerOverlay _normal;
    private readonly Action _back;
    private readonly Grid _stage = new() { ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly Grid _ui = new() { Opacity = 0 };
    private readonly Canvas _comandi = new(), _line = new();
    private readonly Grid _names = new(), _end = new(), _side = new() { Width = 400, HorizontalAlignment = HorizontalAlignment.Left, Background = Nx.B("#F20B0A08"), Visibility = Visibility.Collapsed, RenderTransform = new TranslateTransform() };
    private readonly TextBlock _said = new() { Width = 1, Height = 1, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly DispatcherTimer _hide = new();
    private readonly Border _dark = Dark();
    /// <summary>Il riquadro del punto che si sta scegliendo, sopra la linea: il video lo riempie da sotto.</summary>
    public Border Preview { get; } = new() { Width = 288, Height = 162, BorderBrush = Nx.Text, BorderThickness = new Thickness(2) };

    private bool _shown, _bar;      // qualcosa sopra il video; comandi col fuoco
    private int _row = 1, _col;     // 0 in alto, 1 play, 2 pastiglie
    private long? _scrub => _vm.Player.Scrub;
    private string? _panel;
    private int _pick, _stop;       // scelta nel pannello e sul conto alla rovescia
    private long _lastSeek;
    private int _streak;
    private List<Btn> _top = [], _pills = [];
    private List<Opt> _opts = [];
    private TvColumn? _list;

    public TvPlayer(MainViewModel vm, PlayerOverlay normal, Action back)
    {
        (_vm, _normal, _back) = (vm, normal, back);
        Visibility = Visibility.Collapsed;
        TextElement.SetFontFamily(this, Nx.Inter);
        TextElement.SetForeground(this, Nx.Text);
        _ui.Children.Add(new Border { Height = 150, VerticalAlignment = VerticalAlignment.Top, Background = Nx.Linear(180, 1, 150, ("#B3000000", 0), ("#00000000", 1)) });
        _ui.Children.Add(_dark);
        foreach (var e in new UIElement[] { _names, _line, _comandi }) _ui.Children.Add(e);
        foreach (var e in new UIElement[] { _ui, _end, _side, _said }) _stage.Children.Add(e);
        Children.Add(_stage);
        _hide.Tick += (_, _) => { _hide.Stop(); if (_panel == null && _scrub == null && _vm.IsPlaying) Shut(); };
        SizeChanged += (_, _) => Fit();
        vm.MediaStarted += _ => { if (!_vm.IsTvMode) return; _stop = 0; Close(); Info(); };
        vm.PropertyChanged += OnVm;
        vm.Player.ScrubChanged += () => { if (_vm.IsTvMode && _vm.IsWatching) Info(); };
    }

    private static Border Dark() => new() { Height = 290, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Background = Nx.Linear(180, 1, 290, ("#00000000", 0), ("#E6000000", 1)) };

    private void Fit()
    {
        if (ActualWidth < 100) return;
        var s = Math.Min(ActualWidth / 960, ActualHeight / 540);
        (_stage.Width, _stage.Height, _stage.LayoutTransform) = (ActualWidth / s, ActualHeight / s, new ScaleTransform(s, s));
        Draw();
    }

    private double H => _stage.Height is > 0 and var h ? h : 540;
    private Channel? Ch => _vm.IsVod ? null : _vm.CurrentChannel;
    private Episode? Ep => _vm.CurrentEpisode;
    private IReadOnlyList<Channel> Playlist => _vm.Playlist is { } p && p.Contains(_vm.CurrentChannel) ? p : _vm.ChannelsOf(null);

    private void OnVm(object? sender, PropertyChangedEventArgs e)
    {
        if (!_vm.IsTvMode || !_vm.IsWatching) return;
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.PositionMs) or nameof(MainViewModel.DurationMs):
                if (_shown) Line();
                break;
            case nameof(MainViewModel.IsPlaying) or nameof(MainViewModel.IsPaused) or nameof(MainViewModel.IsPlaybackBusy):
                if (_vm.IsPlaybackBusy || _vm.IsPaused) Info(); else { Restart(); Draw(); }
                break;
            case nameof(MainViewModel.CurrentNow) or nameof(MainViewModel.CurrentNext) or nameof(MainViewModel.CurrentProgress) or nameof(MainViewModel.NowPlayingTitle) or nameof(MainViewModel.NowPlayingSubtitle):
                if (_shown) Draw();
                break;
            case nameof(MainViewModel.NextEpisodeOffer) or nameof(MainViewModel.NextEpisodeCountdown) or nameof(MainViewModel.ShowNextEpisodeButton):
                End();
                break;
        }
    }

    // ---------- Comparsa ----------

    public void Info()
    {
        if (!_shown) { _shown = true; Nx.Anim(_ui, OpacityProperty, null, 1, .2); }
        Restart();
        Draw();
    }

    private void Shut()
    {
        _hide.Stop();
        _vm.Player.EndScrub(false);
        (_shown, _bar) = (false, false);
        Nx.Anim(_ui, OpacityProperty, null, 0, .25);
        Draw();
    }

    private void Restart()
    {
        _hide.Stop();
        _hide.Interval = TimeSpan.FromSeconds(_bar ? 6 : 4);
        _hide.Start();
    }

    private void Bar() { (_bar, _row, _col) = (true, 1, 0); Info(); }

    // ---------- Comandi ----------

    private void Draw()
    {
        if (!_vm.IsTvMode || !_vm.IsWatching) return;
        _top = [new("Indietro", "arrow_back", _back)];
        if (_vm.IsVod) _top.Add(new("Ricomincia", "replay", () => { _vm.SeekTo(0); Info(); }));
        if (Ch is { } ch) _top.Add(new(ch.IsFavorite ? "Rimuovi dai preferiti" : "Aggiungi ai preferiti", ch.IsFavorite ? "star" : "star_border", () => { _vm.ToggleFavoriteCommand.Execute(ch); Draw(); }));

        _pills = [];
        if (Ch != null) _pills.Add(new("Canali", null, () => Open("channels")));
        if (Ep != null) _pills.Add(new("Episodi", null, () => Open("episodes")));
        if (_vm.PrecedingEpisode != null) _pills.Add(new("Precedente", "skip_previous", () => _vm.PreviousEpisodeCommand.Execute(null)));
        if (_vm.FollowingEpisode != null) _pills.Add(new("Prossimo", "skip_next", () => _vm.NextEpisodeCommand.Execute(null)));
        if (_vm.LiveQualities().Count > 0) _pills.Add(new("Qualità", null, () => Open("quality")));
        _pills.Add(new("Audio e sottotitoli", null, () => Open("tracks")));
        if (_vm.IsVod) _pills.Add(new("Velocità " + SpeedText(_normal.Speed), null, () => Open("speed")));
        _col = Math.Clamp(_col, 0, Math.Max(0, (_row == 0 ? _top : _pills).Count - 1));

        _comandi.Children.Clear();
        if (_bar && _scrub == null)
        {
            for (var i = 0; i < _top.Count; i++)
            {
                var (n, on) = (i, _row == 0 && i == _col);
                var icon = new Glyph(_top[i].Icon!, 22, on ? Brushes.Black : Nx.Text) { HorizontalAlignment = HorizontalAlignment.Center };
                _comandi.Children.Add(new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = on ? Nx.Text : Brushes.Transparent, Child = icon }.Tap(() => { (_row, _col) = (0, n); _top[n].Run(); }).At(74 + i * 60, 19));
                if (!on) continue;
                var label = Tv.T(_top[i].Label, 11, 600, width: 150);
                label.TextAlignment = TextAlignment.Center;
                _comandi.Children.Add(label.At(74 + i * 60 + 17 - 75, 58));
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            for (var i = 0; i < _pills.Count; i++)
            {
                var n = i;
                var c = Choice.Pill(_pills[i].Label, _pills[i].Icon, 33, 13).Set(_row == 2 && i == _col).Tap(() => { (_row, _col) = (2, n); _pills[n].Run(); });
                c.Margin = new Thickness(i > 0 ? 8 : 0, 0, 0, 0);
                row.Children.Add(c);
            }
            _comandi.Children.Add(row.At(74, H - 62));
            Tv.Say(_said, _row == 1 ? _vm.IsPaused || _vm.IsIdle ? "Riproduci" : "Pausa" : (_row == 0 ? _top : _pills)[_col].Label);
        }

        // In alto a destra: cosa si guarda.
        var (a, b) = Ch is { } c1 ? ((c1.Num > 0 ? $"{c1.Num}  " : "") + c1.Name, _vm.CurrentNext is { } nx ? $"Dopo, alle {nx.Start.ToLocalTime():HH:mm}: {nx.Title}" : null)
            : Ep is { } ep ? (_vm.PlayingName, $"S{ep.Season}: E{ep.Number}  {ep.DisplayTitle}") : (_vm.PlayingName, null);
        var names = Nx.Column(Tv.T(a, 16, 700), b == null ? null : Tv.T(b, 13, 500, Nx.Soft), Size() is { } size
            ? new Border { BorderBrush = Nx.Soft, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Padding = new Thickness(4, 0, 4, 0), Margin = new Thickness(0, 6, 0, 0), Child = Tv.T(size, 9, 700, Nx.Soft) } : null);
        foreach (FrameworkElement e in names.Children) e.HorizontalAlignment = HorizontalAlignment.Right;
        (names.Width, names.HorizontalAlignment, names.VerticalAlignment, names.Margin) = (430, HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 24, 48, 0));
        _names.Children.Clear();
        _names.Children.Add(names);
        Line();
        End();
    }

    private string? Size()
    {
        uint w = 0, h = 0;
        try { if (!_vm.Player.Player.Size(0, ref w, ref h) || h == 0) return null; }
        catch (Exception ex) { Log.Write("Misura del video non letta", ex); return null; }
        return new VodTech { Width = (int)w, Height = (int)h }.Resolution;
    }

    private static string SpeedText(double s) => s.ToString("0.##", It) + "x";

    private void Line()
    {
        _line.Children.Clear();
        // L'anteprima ha già lo sfondo scuro, e questa velatura le passerebbe sopra.
        _dark.Visibility = _vm.Player.Previewing ? Visibility.Hidden : Visibility.Visible;
        var now = Ch == null ? null : _vm.CurrentNow;
        if (now != null) _line.Children.Add(Tv.T(now.Title, 22, 800, width: 800).At(74, H - 168));
        if (!_vm.IsVod && now == null && !(_bar && _row == 1)) { _line.Children.Add(Tv.T("In diretta", 14, 700).At(74, H - 110)); return; }

        var (at, len) = (_scrub ?? _vm.PositionMs, _vm.DurationMs);
        var part = Math.Clamp(!_vm.IsVod ? now?.ProgressAt(DateTimeOffset.Now) ?? 1 : len > 0 ? (double)at / len : 0, 0, 1);
        var on = _bar && _row == 1 && _scrub == null;
        var y = H - 124;
        var icon = new Glyph(_vm.IsPaused || _vm.IsIdle ? "play_arrow" : "pause", 28, on ? Brushes.Black : Nx.Text) { HorizontalAlignment = HorizontalAlignment.Center };
        _line.Children.Add(new Border { Width = 50, Height = 50, CornerRadius = new CornerRadius(25), Background = on ? Nx.Text : Nx.B("#4D6B6350"), Child = icon }.Tap(() => { _vm.TogglePlayCommand.Execute(null); Info(); }).At(74, y));
        Time(!_vm.IsVod ? now != null ? $"{now.Start.ToLocalTime():HH:mm}" : "In diretta" : TextHelpers.FormatTime(at), 124, 80);
        var w = Tv.W - 144 - 50 - 80 - 86;
        Time(!_vm.IsVod ? now != null ? $"{now.Stop.ToLocalTime():HH:mm}" : "" : len > 0 ? TextHelpers.FormatTime(len - at) : "--:--", 204 + w, 86);
        var h = _scrub != null ? 5.0 : 3;
        // Un clic sulla linea porta lì.
        var area = new Border { Width = w, Height = 24, Background = Brushes.Transparent };
        _line.Children.Add(new Border { Width = w, Height = h, CornerRadius = new CornerRadius(h / 2), Background = Nx.B("#59FFFAF0") }.At(204, y + 25 - h / 2));
        _line.Children.Add(new Border { Width = w * part, Height = h, CornerRadius = new CornerRadius(h / 2), Background = Nx.Accent }.At(204, y + 25 - h / 2));
        area.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (_vm.IsVod && len > 0) _vm.SeekTo((long)(e.GetPosition(area).X / w * len)); };
        _line.Children.Add(area.At(204, y + 13));
        if (_scrub is not { } s) return;
        // Mentre si scorre: il punto scelto, in grande, col suo fotogramma.
        _line.Children.Add(new Ellipse { Width = 15, Height = 15, Fill = Nx.Text }.At(204 + w * part - 15 * part, y + 17.5));
        var x0 = Math.Clamp(204 + w * part - Preview.Width / 2, 48, Tv.W - 48 - Preview.Width);
        if (_vm.Player.Previewing) _line.Children.Add(Preview.At(x0, H - 382));
        Middle(TextHelpers.FormatTime(s), 40, 800, null, H - 214);
        Middle("OK per riprendere da qui", 13, 500, Nx.Soft, H - 158);

        void Time(string text, double x, double width) { var t = Tv.T(text, 14, 600, width: width); t.TextAlignment = TextAlignment.Center; _line.Children.Add(t.At(x, y + 16)); }
        void Middle(string text, double size, int weight, Brush? color, double top) { var t = Tv.T(text, size, weight, color, width: Preview.Width); t.TextAlignment = TextAlignment.Center; _line.Children.Add(t.At(x0, top)); }
    }

    /// <summary>Fine episodio: il conto alla rovescia, o prima il pulsante per saltare i titoli di coda.</summary>
    private void End()
    {
        _end.Children.Clear();
        if (_vm.NextEpisodeOffer is { } n)
        {
            var pills = Nx.Row(8, Choice.Pill("Prossimo episodio", "play_arrow").Set(_stop == 0).Tap(() => { _stop = 0; Ok(); }), Choice.Pill("Annulla", null).Set(_stop == 1).Tap(() => { _stop = 1; Ok(); }));
            pills.Margin = new Thickness(0, 14, 0, 0);
            var c = Nx.Column(Tv.T($"Il prossimo episodio inizia tra {_vm.NextEpisodeCountdown} s", 13, 600, Nx.Soft), Tv.T($"S{n.Season}: E{n.Number}  {n.DisplayTitle}", 18, 700, top: 4), pills);
            foreach (FrameworkElement e in c.Children) e.HorizontalAlignment = HorizontalAlignment.Right;
            (c.HorizontalAlignment, c.VerticalAlignment, c.Margin) = (HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(40));
            _end.Children.Add(Dark());
            _end.Children.Add(c);
            Tv.Say(_said, _stop == 0 ? "Prossimo episodio" : "Annulla");
        }
        else if (_vm.ShowNextEpisodeButton && !_bar && _panel == null)
        {
            var p = Choice.Pill("Prossimo episodio", "play_arrow").Set(true).Tap(() => _vm.NextEpisodeCommand.Execute(null));
            (p.HorizontalAlignment, p.VerticalAlignment, p.Margin) = (HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 40, _shown ? 130 : 40));
            _end.Children.Add(p);
        }
    }

    // ---------- Pannelli ----------

    /// <summary>Canali, episodi, tracce: elenco a sinistra sopra il video.</summary>
    private void Open(string panel)
    {
        var fresh = _panel != panel;
        _panel = panel;
        _hide.Stop();
        var p = _vm.Player;
        var title = "";
        switch (panel)
        {
            case "channels":
                title = "Canali";
                var l = Playlist;
                _opts = l.Select(c => new Opt((c.Num > 0 ? $"{c.Num}  " : "") + c.Name, c.NowTitle, c == _vm.CurrentChannel, () => { if (c != _vm.CurrentChannel) _vm.PlayChannel(c, l); }, c)).ToList();
                break;
            case "episodes":
                title = "Episodi";
                _opts = _vm.PlayingEpisodes.Select(e => new Opt($"S{e.Season}: E{e.Number}  {e.DisplayTitle}", e.DurationText.Length > 0 ? e.DurationText : null, e.Id == Ep?.Id, () => { if (e.Id != Ep?.Id) _vm.PlayEpisode(e); })).ToList();
                break;
            case "quality":
                title = "Qualità";
                var q = _vm.LiveQualityIndex();
                _opts = _vm.LiveQualities().Select(x => new Opt(x.Label, null, x.Index == q, () => _vm.SetLiveQuality(x.Index))).ToList();
                break;
            case "tracks":
                title = "Audio e sottotitoli";
                var audio = p.GetAudioTracks().Select(t => new Opt(t.Name, null, t.Id == p.CurrentAudioTrack, () => p.CurrentAudioTrack = t.Id)).ToList();
                if (audio.Count == 0) audio.Add(new Opt("Una sola traccia", null, true, () => { }));
                _opts = [new Opt("Audio"), .. audio, new Opt("Sottotitoli"), new Opt("Disattivati", null, p.CurrentSubtitle < 0, () => p.CurrentSubtitle = -1),
                    .. p.GetSubtitleTracks().Where(t => t.Id >= 0).Select(t => new Opt(t.Name, null, t.Id == p.CurrentSubtitle, () => p.CurrentSubtitle = t.Id))];
                break;
            case "speed":
                title = "Velocità di riproduzione";
                _opts = Speeds.Select(s => new Opt(SpeedText(s), s == 1 ? "Normale" : null, s == _normal.Speed, () => _normal.Speed = s)).ToList();
                break;
        }
        if (fresh) _pick = Math.Max(panel == "tracks" ? 1 : 0, _opts.FindIndex(o => o.On));
        var step = panel == "channels" ? 52.0 : 41;
        _list = new TvColumn(_opts.Count, step, 3, _pick, i => Row(_opts[i], step).Tap(() => { if (_opts[i].Run == null) return; _pick = i; Ok(); })) { Width = 358, Height = H - 68, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(24, 68, 0, 0) };
        var head = Tv.T(title, 18, 700);
        (head.Margin, head.VerticalAlignment) = (new Thickness(24, 30, 0, 0), VerticalAlignment.Top);
        _side.Children.Clear();
        _side.Children.Add(head);
        _side.Children.Add(_list);
        _side.Visibility = Visibility.Visible;
        if (fresh) Nx.Anim(_side.RenderTransform, TranslateTransform.XProperty, -400, 0, .26);
        Pick();
        End();
    }

    private static Choice Row(Opt o, double step)
    {
        if (o.Run == null) return new Choice(Tv.T(o.Label, 13, 600, Nx.Text2), step - 4, 20, pad: 12, width: 358);
        var d = new DockPanel { Width = 334 };
        if (o.On) { var g = new Glyph("check", 18); DockPanel.SetDock(g, Dock.Right); d.Children.Add(g); }
        if (o.Channel != null) { var art = Tv.ChannelArt(o.Channel, 60, 36, 9, 4); art.Margin = new Thickness(0, 0, 12, 0); d.Children.Add(art); }
        var sub = o.Sub == null ? null : Tv.T(o.Sub, 11);
        if (sub != null) sub.Opacity = .72;
        var text = Nx.Column(Tv.T(o.Label, 14, 600), sub);
        text.VerticalAlignment = VerticalAlignment.Center;
        d.Children.Add(text);
        return new Choice(d, step - 4, o.Channel != null ? 8 : 18.5, pad: 12, width: 358);
    }

    private void Pick() { _list?.Set(_pick, true); if (_pick < _opts.Count) Tv.Say(_said, _opts[_pick].Label); }

    private void Close()
    {
        if (_panel == null) return;
        _panel = null;
        Nx.Anim(_side.RenderTransform, TranslateTransform.XProperty, null, -400, .22, done: () => { if (_panel == null) _side.Visibility = Visibility.Collapsed; });
        Restart();
    }

    // ---------- Tasti ----------

    /// <summary>Tenendo premuto, il salto cresce: 10 s, 30 s, 1 minuto.</summary>
    private void Seek(int d)
    {
        if (_vm.DurationMs <= 0) return;
        var t = Stopwatch.GetTimestamp();
        _streak = Stopwatch.GetElapsedTime(_lastSeek, t).TotalMilliseconds < 300 ? _streak + 1 : 0;
        _lastSeek = t;
        var to = Math.Clamp((_scrub ?? _vm.PositionMs) + d * (_streak < 6 ? 10_000L : _streak < 18 ? 30_000 : 60_000), 0, Math.Max(0, _vm.DurationMs - 1000));
        _vm.Player.ScrubTo(to);
        Tv.Say(_said, TextHelpers.FormatTime(to));
    }

    private void Zap(int d) => (_vm.IsVod ? d > 0 ? _vm.NextEpisodeCommand : _vm.PreviousEpisodeCommand : (ICommand)(d > 0 ? _vm.NextChannelCommand : _vm.PreviousChannelCommand)).Execute(null);

    public bool Press(Key k)
    {
        k = k switch { Key.Back or Key.BrowserBack => Key.Escape, Key.F15 or Key.MediaNextTrack => Key.PageUp, Key.F14 or Key.MediaPreviousTrack => Key.PageDown, Key.MediaPlayPause => Key.Space, _ => k };
        if (_vm.NextEpisodeOffer != null)
        {
            if (k is Key.Enter or Key.Space) { Ok(); return true; }
            if (k is Key.Left or Key.Right) { _stop = k == Key.Right ? 1 : 0; End(); }
            else if (k == Key.Escape) { _stop = 1; Ok(); }
            return true;
        }
        if (_panel != null)
        {
            switch (k)
            {
                case Key.Down or Key.Up:
                    var d = k == Key.Down ? 1 : -1;
                    for (var i = _pick + d; i >= 0 && i < _opts.Count; i += d) if (_opts[i].Run != null) { _pick = i; break; }
                    Pick();
                    break;
                case Key.PageDown or Key.PageUp when _panel != "tracks": _pick = Math.Clamp(_pick + (k == Key.PageDown ? 6 : -6), 0, _opts.Count - 1); Pick(); break;
                case Key.Escape or Key.Right: Close(); break;
                case Key.Enter or Key.Space: Ok(); break;
            }
            return true;
        }
        if (Ch != null && (k is >= Key.D0 and <= Key.D9 || k is >= Key.NumPad0 and <= Key.NumPad9)) { _vm.AppendDigit(k >= Key.NumPad0 ? k - Key.NumPad0 : k - Key.D0); return true; }
        switch (k)
        {
            case Key.Escape:
                if (_scrub != null) _vm.Player.EndScrub(false); else if (_bar) Shut(); else _back();
                return true;
            case Key.Space: _vm.TogglePlayCommand.Execute(null); Info(); return true;
            case Key.PageUp: Zap(1); return true;
            case Key.PageDown: Zap(-1); return true;
            case Key.I: if (_shown) Shut(); else Info(); return true;
            case Key.L when Ch != null || Ep != null: Open(Ch != null ? "channels" : "episodes"); return true;
            case Key.Enter: Ok(); return true;
            // Menu: il canale va nei preferiti.
            case Key.Apps:
                if (Ch is { } ch) { _vm.ToggleFavoriteCommand.Execute(ch); _vm.ShowToast(ch.IsFavorite ? "Aggiunto ai preferiti" : "Rimosso dai preferiti"); }
                Info();
                return true;
        }
        if (k is not (Key.Up or Key.Down or Key.Left or Key.Right)) return false;
        var x = k == Key.Right ? 1 : k == Key.Left ? -1 : 0;
        if (!_bar && Ch != null)
        {
            if (x == 0) Zap(k == Key.Up ? 1 : -1);
            else if (x < 0) Open("channels");
            else Info();
            return true;
        }
        if (_scrub != null || (_vm.IsVod && x != 0 && (!_bar || _row == 1))) { if (x != 0) Seek(x); return true; }
        if (!_bar) { Bar(); return true; }
        if (x == 0) (_row, _col) = (Math.Clamp(_row + (k == Key.Down ? 1 : -1), 0, 2), 0);
        else if (_row == 1) { Zap(x); return true; }
        else _col = Math.Clamp(_col + x, 0, (_row == 0 ? _top : _pills).Count - 1);
        Info();
        return true;
    }

    private void Ok()
    {
        if (_vm.NextEpisodeOffer != null)
        {
            if (_stop == 0) _vm.PlayNextEpisodeNowCommand.Execute(null);
            else { _vm.CancelNextEpisodeCommand.Execute(null); _back(); }
        }
        else if (_panel != null)
        {
            var panel = _panel;
            _opts.ElementAtOrDefault(_pick)?.Run?.Invoke();
            if (panel == "tracks") Open(panel);
            else { Close(); Info(); }
        }
        else if (_vm.NumberEntry != null) _vm.CommitNumber();
        else if (_scrub is { } s)
        {
            _vm.Player.EndScrub(true, play: true);
            _vm.PositionMs = s;
            Info();
        }
        else if (!_bar && _vm.ShowNextEpisodeButton) _vm.NextEpisodeCommand.Execute(null);
        else if (!_bar) Bar();
        else if (_row == 1) { _vm.TogglePlayCommand.Execute(null); Info(); }
        else (_row == 0 ? _top : _pills)[_col].Run();
    }

    /// <summary>Un clic sul video: i comandi, o la chiusura del pannello.</summary>
    public void Click() { if (_panel != null) Close(); else if (_bar) Shut(); else Bar(); }

    /// <summary>Il mouse si muove: compaiono i comandi.</summary>
    public void Point() { if (_panel != null) return; if (!_bar) Bar(); else Restart(); }

    /// <summary>Entrando in modalità TV, o uscendo.</summary>
    public void Reset(bool on)
    {
        Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _vm.Player.EndScrub(false);
        (_bar, _panel, _side.Visibility) = (false, null, Visibility.Collapsed);
        if (on) Info();
    }
}
