using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using IPTVISION.Services;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

/// <summary>"Scegli un profilo" in modalità TV: colonna a sinistra, quello scelto è grande col nome accanto; a destra la scena di un titolo.</summary>
internal sealed class TvGate : Grid
{
    private sealed record Tile(Grid Row, Border Box, Border Frame, StackPanel Text, Choice Pencil);

    private readonly MainViewModel _vm;
    private readonly Grid _stage = new() { ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly Grid _scene = new(), _pinBox = new();
    private readonly Canvas _list = new();
    private readonly TextBlock _said = new() { Width = 1, Height = 1, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly DispatcherTimer _turn = new() { Interval = TimeSpan.FromSeconds(9) };
    private readonly List<Tile> _tiles = [];
    private readonly Spring _pos;
    private int _at, _cap, _n;
    private string _pin = "";
    private bool _open, _pencil;

    public TvGate(MainViewModel vm)
    {
        _vm = vm;
        _pos = new Spring(0, Place);
        Background = Brushes.Black;
        Visibility = Visibility.Collapsed;
        TextElement.SetFontFamily(this, Nx.Inter);
        TextElement.SetForeground(this, Nx.Text);
        var name = Nx.Row(9, Tv.Mark(28), Choice.Centered(Tv.T("D Vision", 20, 800)));
        var top = new Canvas { Children = { name.At(82, 22), Tv.T("Scegli un profilo", 12, 500, Nx.Soft).At(87, 62) } };
        foreach (var e in new UIElement[] { _scene, _list, top, _pinBox, _said }) _stage.Children.Add(e);
        Children.Add(_stage);
        SizeChanged += (_, _) => Fit();
        _turn.Tick += (_, _) => { _n++; Scene(); };
        vm.PropertyChanged += OnVm;
        vm.BrowseChanged += () => { if (_open && _scene.Tag == null) Scene(); };
    }

    private void OnVm(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsProfilePickerOpen) or nameof(MainViewModel.IsTvMode): Toggle(); break;
            case nameof(MainViewModel.Profiles): if (_open) Build(); break;
            case nameof(MainViewModel.LockedProfile): if (_open) { (_pin, _cap) = ("", 0); Sync(); } break;
            case nameof(MainViewModel.ProfileError) or nameof(MainViewModel.ProfileBusy): if (_open) Sync(); break;
        }
    }

    private void Toggle()
    {
        var on = _vm.IsTvMode && _vm.IsProfilePickerOpen;
        if (on == _open) return;
        _open = on;
        if (!on)
        {
            _turn.Stop();
            Nx.Anim(this, OpacityProperty, null, 0, _vm.IsTvMode ? .45 : 0, done: () => { if (!_open) Visibility = Visibility.Collapsed; });
            return;
        }
        BeginAnimation(OpacityProperty, null);
        Visibility = Visibility.Visible;
        _n = Random.Shared.Next(10);
        _pencil = false;
        _at = Math.Max(0, _vm.Profiles.ToList().FindIndex(p => p.Id == _vm.CurrentProfileId));
        _pos.Go(_at, jump: true);
        Build();
        _turn.Start();
        Scene();
    }

    private void Fit()
    {
        if (ActualWidth < 100) return;
        Tv.Fit(ActualWidth, ActualHeight);
        (_stage.Width, _stage.Height, _stage.LayoutTransform) = (Tv.W, Tv.H, new ScaleTransform(Tv.Scale, Tv.Scale));
        if (_open) { Build(); Scene(); }
    }

    // ---------- Colonna ----------

    private void Build()
    {
        _list.Children.Clear();
        _tiles.Clear();
        for (var i = 0; i < _vm.Profiles.Count; i++)
        {
            var (n, p) = (i, _vm.Profiles[i]);
            var frame = new Border { BorderBrush = Nx.Text, BorderThickness = new Thickness(2.5), CornerRadius = new CornerRadius(8) };
            var box = new Border { Width = 98, Height = 98, RenderTransformOrigin = new Point(.5, .5), RenderTransform = new ScaleTransform(), Child = new Grid { Children = { BrowseView.Avatar(_vm, p, 98), frame } } };
            var text = Nx.Column(Nx.Row(8, Tv.T(p.Name, 20, 700), p.HasPin ? new Glyph("lock", 15, Nx.Soft) : null), Tv.T(null, 13, color: Nx.Danger, lines: 2, width: 320));
            (text.VerticalAlignment, text.Margin) = (VerticalAlignment.Center, new Thickness(115, 0, 0, 0));
            var row = new Grid { Height = 98, Children = { new Grid { Width = 98, HorizontalAlignment = HorizontalAlignment.Left, Children = { box } }, text } };
            var pencil = new Choice(new Glyph("edit", 16), 28, 14, pad: 6).Tap(() => { (_at, _pencil) = (n, true); Press(Key.Enter); });
            (pencil.VerticalAlignment, pencil.Margin) = (VerticalAlignment.Center, new Thickness(-42, 0, 0, 0));
            row.Children.Add(pencil);
            _tiles.Add(new Tile(row.Tap(() => { var same = _at == n; (_at, _pencil) = (n, false); Sync(); if (same) Press(Key.Enter); }), box, frame, text, pencil));
            _list.Children.Add(row.At(87, 0));
        }
        _at = Math.Clamp(_at, 0, Math.Max(0, _tiles.Count - 1));
        Sync();
    }

    private void Place()
    {
        // Tutti in colonna; quello scelto occupa più posto e gli altri si scostano attorno. Se sono tanti scorre.
        var shift = Math.Max(0, _pos.At - 3) * 80;
        for (var i = 0; i < _tiles.Count; i++)
        {
            var near = Math.Clamp(1 - Math.Abs(i - _pos.At), 0, 1);
            var size = 65 + 33 * near;
            var y = 92 + i * 80 + (i > _pos.At ? Math.Min(1, i - _pos.At) * 33 : 0) - shift;
            Canvas.SetTop(_tiles[i].Row, y - (98 - size) / 2);
            var s = (ScaleTransform)_tiles[i].Box.RenderTransform;
            s.ScaleX = s.ScaleY = size / 98;
        }
    }

    private void Sync()
    {
        var locked = _vm.LockedProfile;
        _list.Opacity = locked != null ? .25 : 1;
        for (var i = 0; i < _tiles.Count; i++)
        {
            var on = i == _at;
            _tiles[i].Frame.Opacity = _tiles[i].Text.Opacity = on ? 1 : 0;
            _tiles[i].Frame.BorderThickness = new Thickness(_pencil ? 1 : 2.5);
            _tiles[i].Pencil.Visibility = on ? Visibility.Visible : Visibility.Hidden;
            _tiles[i].Pencil.Set(on && _pencil);
            _tiles[i].Box.Opacity = on && _vm.ProfileBusy ? .5 : 1;
            ((TextBlock)_tiles[i].Text.Children[1]).Text = on && locked == null ? _vm.ProfileError ?? "" : "";
        }
        _pos.Go(_at);
        Place();
        Pin(locked);
        if (locked == null && _at < _vm.Profiles.Count) Tv.Say(_said, _vm.Profiles[_at].Name + (_pencil ? ", cambia immagine" : ""));
    }

    // ---------- PIN ----------

    private static int Length(ServerProfile p) => p.PinLength > 0 ? p.PinLength : 4;

    private void Pin(ServerProfile? p)
    {
        _pinBox.Children.Clear();
        if (p == null) return;
        var boxes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 20, 0, 20) };
        for (var i = 0; i < Length(p); i++)
        {
            var here = i == _pin.Length;
            var dot = Tv.T(i < _pin.Length ? "•" : "", 26, 700);
            (dot.HorizontalAlignment, dot.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
            boxes.Children.Add(new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(4), BorderBrush = here ? Nx.Text : Nx.Text3, BorderThickness = new Thickness(here ? 2 : 1), Margin = new Thickness(i > 0 ? 10 : 0, 0, 0, 0), Child = dot });
        }
        var keys = new StackPanel { Orientation = Orientation.Horizontal };
        for (var i = 0; i < 11; i++)
        {
            var n = i;
            var cap = TvSearch.Cap(i == 10 ? new Glyph("backspace", 17) : Tv.T($"{(i + 1) % 10}", 16, 500), 36, 32).Tap(() => { _cap = n; Press(Key.Enter); });
            cap.Margin = new Thickness(i > 0 ? 3 : 0, 0, 0, 0);
            TvSearch.Light(cap, i == _cap);
            keys.Children.Add(cap);
        }
        var error = Tv.T(_vm.ProfileError, 13, color: Nx.Danger, top: 10);
        error.Height = 20;
        var c = Nx.Column(BrowseView.Avatar(_vm, p, 64), Tv.T("Inserisci il PIN per accedere a questo profilo", 17, 600, top: 16), boxes, keys, error);
        foreach (FrameworkElement e in c.Children) e.HorizontalAlignment = HorizontalAlignment.Center;
        _pinBox.Children.Add(new Border { Background = Nx.Pop, CornerRadius = new CornerRadius(12), Padding = new Thickness(34, 34, 34, 24), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = _vm.ProfileBusy ? .7 : 1, Child = c });
        Tv.Say(_said, _vm.ProfileError ?? (_cap == 10 ? "Cancella" : $"{(_cap + 1) % 10}"));
    }

    private void Digit(int d)
    {
        var p = _vm.LockedProfile!;
        _pin += d;
        if (_pin.Length < Length(p)) return;
        var code = _pin;
        _pin = "";
        _ = _vm.SwitchProfileAsync(p, code);
    }

    // ---------- Tasti ----------

    public void Press(Key k)
    {
        if (_vm.ProfileBusy || !_open) return;
        if (k is Key.Back or Key.BrowserBack && _vm.LockedProfile != null && _pin.Length > 0) { _pin = _pin[..^1]; Sync(); return; }
        if (k is Key.Escape or Key.Back or Key.BrowserBack) { _vm.BackFromProfiles(); return; }
        if (_vm.LockedProfile != null)
        {
            if (k is >= Key.D0 and <= Key.D9) Digit(k - Key.D0);
            else if (k is >= Key.NumPad0 and <= Key.NumPad9) Digit(k - Key.NumPad0);
            else if (k is Key.Right or Key.Left) _cap = Math.Clamp(_cap + (k == Key.Right ? 1 : -1), 0, 10);
            else if (k is not (Key.Enter or Key.Space)) return;
            else if (_cap < 10) Digit((_cap + 1) % 10);
            else if (_pin.Length > 0) _pin = _pin[..^1];
            Sync();
            return;
        }
        switch (k)
        {
            case Key.Left or Key.Right: _pencil = k == Key.Left; Sync(); break;
            case Key.Enter or Key.Space when _pencil && _at < _vm.Profiles.Count: _vm.PickAvatarCommand.Execute(_vm.Profiles[_at]); break;
            case Key.Down or Key.Up:
                var to = Math.Clamp(_at + (k == Key.Down ? 1 : -1), 0, _tiles.Count - 1);
                if (to == _at) return;
                (_at, _pencil) = (to, false);
                Sync();
                _turn.Stop();
                _turn.Start();
                _n++;
                Scene();
                break;
            case Key.Enter or Key.Space when _at < _vm.Profiles.Count: _vm.ChooseProfileCommand.Execute(_vm.Profiles[_at]); break;
        }
    }

    // ---------- Scene ----------

    /// <summary>Le scene dei titoli del momento: cambiano da sole e a ogni profilo.</summary>
    private async void Scene()
    {
        try
        {
            var list = (_vm.Charts?.FirstOrDefault(c => c.Top)?.Titles ?? []).Take(10).Select((t, i) => (t.Card, Rank: i + 1)).Where(x => x.Card?.Backdrop != null).ToList();
            var g = new Grid();
            if (list.Count == 0)
            {
                var mark = Tv.Mark(110);
                (mark.HorizontalAlignment, mark.VerticalAlignment, mark.Margin, mark.Opacity) = (HorizontalAlignment.Right, VerticalAlignment.Center, new Thickness(0, 0, 210, 0), .5);
                g.Children.Add(mark);
                _scene.Tag = null;
            }
            else
            {
                var turn = _n;
                var (card, rank) = list[turn % list.Count];
                var art = await TitleArt.ArtOf(card);
                if (turn != _n || !_open) return;
                var pic = Tv.Crop(Tmdb.Img(card!.Backdrop, "w1280"), Tv.W * .88, Tv.H);
                pic.HorizontalAlignment = HorizontalAlignment.Right;
                g.Children.Add(pic);
                g.Children.Add(Tv.Shade(true, ("#FF000000", .12), ("#D9000000", .28), ("#00000000", .62)));
                g.Children.Add(Tv.Shade(false, ("#00000000", .6), ("#B3000000", 1)));
                var logo = Tv.Logo(art, card.Title, 220, 80, 24);
                logo.HorizontalAlignment = HorizontalAlignment.Right;
                var today = Tv.T($"Oggi al n° {rank}", 13, 600, top: 10);
                today.HorizontalAlignment = HorizontalAlignment.Right;
                var c = Nx.Column(logo, today);
                (c.HorizontalAlignment, c.VerticalAlignment, c.Margin) = (HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 40, 30));
                g.Children.Add(c);
                _scene.Tag = card;
            }
            _scene.Children.Add(g);
            Nx.Anim(g, OpacityProperty, 0, 1, .7, done: () => { while (_scene.Children.IndexOf(g) > 0) _scene.Children.RemoveAt(0); });
        }
        catch (Exception ex) { Log.Write("Scena dei profili non composta", ex); }
    }
}
