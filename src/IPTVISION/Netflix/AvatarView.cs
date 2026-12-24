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

/// <summary>
/// "Scegli l'immagine del profilo": divise per film, serie o franchise, col nome del personaggio. La scelta vale su tutti i dispositivi.
/// Nella finestra è una pagina che scorre; in modalità TV le righe si muovono sotto un riquadro fermo.
/// </summary>
internal sealed class AvatarView : Grid
{
    private const double Side = 130, Step = 138, Pitch = 206;
    private sealed record TvLine(Canvas Row, List<(FrameworkElement El, TextBlock Name)> Faces, Spring X);

    private readonly MainViewModel _vm;
    private readonly List<TvLine> _lines = [];
    private readonly Spring _pos;
    private readonly Canvas _rows = new();
    private readonly TextBlock _said = new() { Width = 1, Height = 1, Opacity = 0 };
    private IReadOnlyList<AvatarGroup> _groups = [];
    private IInputElement? _back;
    private int _at;
    private int[] _cols = [];
    private bool _open;

    public AvatarView(MainViewModel vm)
    {
        _vm = vm;
        _pos = new Spring(0, Place);
        Background = Tv.Bg;
        Visibility = Visibility.Collapsed;
        TextElement.SetFontFamily(this, Nx.Inter);
        TextElement.SetForeground(this, Nx.Text);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);
        SizeChanged += (_, _) => { Background = _vm.IsTvMode ? Tv.Bg : GateView.Golden(ActualWidth, ActualHeight); if (_open && _vm.IsTvMode) Build(); };
        MouseWheel += (_, e) => { if (_vm.IsTvMode) Press(e.Delta > 0 ? Key.Up : Key.Down); };
        vm.PropertyChanged += OnVm;
    }

    private void OnVm(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.AvatarProfile):
                var on = _vm.AvatarProfile != null;
                if (on && !_open) _back = Keyboard.FocusedElement;
                _open = on;
                Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                Children.Clear();
                if (!on) { _lines.Clear(); if (_back != null) Dispatcher.BeginInvoke(() => Keyboard.Focus(_back), DispatcherPriority.Input); break; }
                _at = 0;
                _pos.Go(0, jump: true);
                _cols = [];
                Build();
                Nx.FadeIn(this, .25);
                break;
            case nameof(MainViewModel.Avatars) when _open: Build(); break;
        }
    }

    private void Build()
    {
        if (_vm.AvatarProfile is not { } p) return;
        Children.Clear();
        if (_vm.Avatars is not { } all)
        {
            var wait = Nx.T("Carico le immagini…", 16, color: Nx.Soft);
            (wait.HorizontalAlignment, wait.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
            Children.Add(wait);
            return;
        }
        if (_vm.IsTvMode) BuildTv(p, all);
        else BuildPage(p, all);
    }

    private static Grid Face(MainViewModel vm, ServerProfile p, Avatar a, double side, double px)
    {
        var g = new Grid { Width = side, Height = side };
        g.Children.Add(a.Id.Length == 0 ? BrowseView.Avatar(vm, p with { Avatar = null }, side) : new Border { Background = Nx.Surface, CornerRadius = new CornerRadius(8) });
        if (a.Id.Length > 0) g.Children.Add(new Border { Clip = Nx.Rounded(side, side, 8), Child = Nx.Pic(vm.AvatarUrl(a.Id), px) });
        if (a.Id == p.Avatar) g.Children.Add(new Border { BorderBrush = Nx.Accent, BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(8) });
        return g;
    }

    private void Choose(string id) => _ = _vm.SetAvatarAsync(id);

    // ---------- Finestra ----------

    private void BuildPage(ServerProfile p, IReadOnlyList<AvatarGroup> all)
    {
        // Sono centinaia di immagini: si costruiscono solo le righe vicine allo schermo.
        var blocks = new List<Block>();
        var page = new BlockPanel { Margin = new Thickness(0, 0, 0, 40) };
        if (p.Avatar != null)
        {
            var letter = GateView.Manage("Torna alla lettera", null, () => Choose(""));
            (letter.HorizontalAlignment, letter.Margin) = (HorizontalAlignment.Left, new Thickness(48, 4, 48, 0));
            blocks.Add(new Block("letter", 44, () => letter));
        }
        foreach (var g in all) blocks.Add(new Block(g.Name, 248, () => Line(g)));

        FrameworkElement Line(AvatarGroup g)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(48, 8, 34, 10) };
            foreach (var a in g.Avatars)
            {
                var name = Nx.T(a.Name, 13, color: null, line: 17, clamp: 2, margin: new Thickness(0, 8, 0, 0));
                (name.TextAlignment, name.Height) = (TextAlignment.Center, 35);
                var ring = new Border { BorderBrush = Nx.Text, BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(8), Visibility = Visibility.Hidden };
                var face = Face(_vm, p, a, 124, 124);
                if (a.Id != p.Avatar) face.Children.Add(ring);
                var t = new Tap(() => Choose(a.Id), a.Name) { Width = 124, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top, Child = Nx.Column(face, name) };
                TextElement.SetForeground(t, a.Id == p.Avatar ? Nx.Text : Nx.Soft);
                t.MouseEnter += (_, _) => { ring.Visibility = Visibility.Visible; TextElement.SetForeground(t, Nx.Text); };
                t.MouseLeave += (_, _) => { ring.Visibility = Visibility.Hidden; TextElement.SetForeground(t, a.Id == p.Avatar ? Nx.Text : Nx.Soft); };
                row.Children.Add(t);
            }
            var line = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = row };
            // Come nel browser: la rotella scorre la pagina, con Maiusc la riga.
            line.PreviewMouseWheel += (_, e) =>
            {
                e.Handled = true;
                if (Keyboard.Modifiers == ModifierKeys.Shift) line.ScrollToHorizontalOffset(line.HorizontalOffset - e.Delta);
                else ((SmoothScroll)Children[1]).Wheel(e.Delta);
            };
            return Nx.Column(Nx.T(g.Name, 20, FontWeights.SemiBold, margin: new Thickness(48, 26, 48, 4)), line);
        }
        var back = new Tap(_vm.CloseAvatars, "Indietro") { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Hover = Nx.B("#1AFFFAF0"), VerticalAlignment = VerticalAlignment.Center, Child = new Glyph("arrow_back", 30) };
        var head = new DockPanel { Margin = new Thickness(48, 14, 48, 14) };
        var me = BrowseView.Avatar(_vm, p, 56);
        DockPanel.SetDock(me, Dock.Right);
        head.Children.Add(me);
        head.Children.Add(back);
        var title = Nx.Column(Nx.T("Scegli l'immagine", 32, FontWeights.Bold, line: 38), Nx.T(p.Name, 16, color: Nx.Soft));
        (title.Margin, title.VerticalAlignment) = (new Thickness(16, 0, 16, 0), VerticalAlignment.Center);
        head.Children.Add(title);
        var scroll = new SmoothScroll { Content = page };
        page.Set(blocks, ActualWidth);
        page.Look(0, ActualHeight);
        scroll.ScrollChanged += (_, e) => { if (e.OriginalSource == scroll) page.Look(e.VerticalOffset, e.ViewportHeight); };
        SetRow(scroll, 1);
        RowDefinitions.Clear();
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        Children.Add(head);
        Children.Add(scroll);
        Dispatcher.BeginInvoke(() => Keyboard.Focus(back), DispatcherPriority.Input);
    }

    // ---------- TV ----------

    private void BuildTv(ServerProfile p, IReadOnlyList<AvatarGroup> all)
    {
        if (ActualWidth < 100) return;
        Tv.Fit(ActualWidth, ActualHeight);
        RowDefinitions.Clear();
        _groups = p.Avatar == null ? all : [new AvatarGroup("In uso", [new Avatar(p.Avatar, "Tieni questa"), new Avatar("", "Torna alla lettera")]), .. all];
        if (_cols.Length != _groups.Count) (_cols, _at) = (new int[_groups.Count], 0);
        _rows.Children.Clear();
        _lines.Clear();
        foreach (var g in _groups)
        {
            var row = new Canvas();
            row.Children.Add(Tv.T(g.Name, 16, 600).At(Tv.Edge + 1, 0));
            _lines.Add(new TvLine(row, [], new Spring(_cols[_lines.Count], Place)));
            _rows.Children.Add(row);
        }
        var frame = new Border { Width = Side + 6, Height = Side + 6, BorderBrush = Nx.Text, BorderThickness = new Thickness(2.5), CornerRadius = new CornerRadius(10), IsHitTestVisible = false }.At(Tv.Edge - 3, 111);
        var title = Nx.Column(Tv.T("Scegli l'immagine del profilo", 17, 700), Tv.T(p.Name, 12, color: Nx.Soft));
        title.VerticalAlignment = VerticalAlignment.Center;
        var head = new Grid { Width = Tv.W, Height = 76, Background = Tv.Bg, Children = { Nx.Row(12, BrowseView.Avatar(_vm, p, 38), title), Tv.Mark(28) } };
        ((FrameworkElement)head.Children[0]).Margin = new Thickness(Tv.Edge, 18, 0, 0);
        var mark = (FrameworkElement)head.Children[1];
        (mark.HorizontalAlignment, mark.Margin) = (HorizontalAlignment.Right, new Thickness(0, 9, 26, 0));
        (_rows.Parent as Panel)?.Children.Remove(_rows);
        (_said.Parent as Panel)?.Children.Remove(_said);
        Children.Add(new Canvas
        {
            Width = Tv.W, Height = Tv.H, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            LayoutTransform = new ScaleTransform(Tv.Scale, Tv.Scale), Children = { _rows, frame, head, _said },
        });
        Sync();
    }

    /// <summary>Prepara le righe vicine e si sposta dove serve.</summary>
    private void Sync()
    {
        var p = _vm.AvatarProfile!;
        for (var r = Math.Max(0, _at - 1); r <= Math.Min(_groups.Count - 1, _at + 3); r++)
        {
            var (line, n) = (_lines[r], r);
            for (var i = line.Faces.Count; i <= Math.Min(_groups[r].Avatars.Count - 1, _cols[r] + (int)(Tv.W / Step) + 2); i++)
            {
                var (a, k) = (_groups[r].Avatars[i], i);
                var name = Tv.T(a.Name, 12, 600, width: Side, top: 7);
                name.TextAlignment = TextAlignment.Center;
                var el = Nx.Column(Face(_vm, p, a, Side, Side * Tv.Scale), name).Tap(() => { (_at, _cols[n]) = (n, k); Press(Key.Enter); });
                line.Faces.Add((el, name));
                line.Row.Children.Add(el);
            }
            for (var i = 0; i < line.Faces.Count; i++) line.Faces[i].Name.Foreground = r == _at && i == _cols[r] ? Nx.Text : Nx.Soft;
            line.X.Go(_cols[r]);
        }
        _pos.Go(_at);
        Place();
        Tv.Say(_said, $"{_groups[_at].Name}: {_groups[_at].Avatars[_cols[_at]].Name}");
    }

    private void Place()
    {
        for (var r = 0; r < _lines.Count; r++)
        {
            var d = r - _pos.At;
            var line = _lines[r];
            line.Row.Visibility = d is > -1 and < 4 ? Visibility.Visible : Visibility.Collapsed;
            if (line.Row.Visibility != Visibility.Visible) continue;
            line.Row.Opacity = d < 0 ? Math.Max(0, 1 + d * 2.2) : 1 - .4 * Math.Min(d, 1);
            line.Row.At(0, 84 + Pitch * d);
            for (var i = 0; i < line.Faces.Count; i++) line.Faces[i].El.At(Tv.Edge + Step * (i - line.X.At), 30);
        }
    }

    public void Press(Key k)
    {
        if (k is Key.Escape or Key.Back or Key.BrowserBack) { _vm.CloseAvatars(); return; }
        if (_vm.ProfileBusy || _lines.Count == 0) return;
        switch (k)
        {
            case Key.Down: _at = Math.Min(_at + 1, _groups.Count - 1); break;
            case Key.Up: _at = Math.Max(_at - 1, 0); break;
            case Key.Right: _cols[_at] = Math.Min(_cols[_at] + 1, _groups[_at].Avatars.Count - 1); break;
            case Key.Left: _cols[_at] = Math.Max(_cols[_at] - 1, 0); break;
            case Key.Enter or Key.Space:
                var id = _groups[_at].Avatars[_cols[_at]].Id;
                if (id == _vm.AvatarProfile!.Avatar) _vm.CloseAvatars();
                else Choose(id);
                return;
            default: return;
        }
        Sync();
    }
}
