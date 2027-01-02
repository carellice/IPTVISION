using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using IPTVISION.Models;
using IPTVISION.Services;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

/// <summary>
/// Tutto quello che si vede quando non si guarda un video: testata, pagine, anteprima sui riquadri e scheda sopra la pagina.
/// Le pagine sono in BrowseView.Pages.cs, la scheda in BrowseView.Detail.cs.
/// </summary>
internal sealed partial class BrowseView : Grid
{
    private static readonly (Section S, string Name)[] Tabs =
        [(Section.Home, "Home"), (Section.Series, "Serie"), (Section.Movies, "Film"), (Section.Live, "Canali live"), (Section.Categories, "Categorie"), (Section.New, "Nuovi e popolari"), (Section.Jellyfin, "Jellyfin"), (Section.Seen, "Visti"), (Section.MyList, "Il mio D Vision")];

    private readonly Grid _pages = new(), _modals = new();
    private readonly Canvas _pop = new();
    private readonly Border _headSolid = new() { Background = Brushes.Black, Opacity = 0 };
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _head = new() { VerticalAlignment = VerticalAlignment.Top };
    private readonly Grid _account = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
    private readonly DispatcherTimer _resize = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DialogLayer _dialogs;
    private bool _solid;

    public MainViewModel Vm { get; }
    /// <summary>Contenuti già pronti: impostazioni e download.</summary>
    public FrameworkElement? SettingsPage { get; init; }
    public FrameworkElement? DownloadsPage { get; init; }
    /// <summary>Menu col tasto destro sugli episodi.</summary>
    public Action<object, UIElement>? ItemMenu { get; init; }
    public Action? Voice { get; init; }

    public double W { get; private set; } = 1280;
    public double H { get; private set; } = 720;
    public double Pad => Math.Clamp(W * .0376, 24, 60);
    public int N => W < 1100 ? 4 : W < 1400 ? 5 : 6;
    public double Head => W < 1100 ? 68 : 80;
    public double CardW => Math.Floor((W - 2 * Pad - (N - 1) * RowView.Gap) / N);

    public BrowseView(MainViewModel vm, DialogLayer dialogs)
    {
        (Vm, _dialogs) = (vm, dialogs);
        Background = Nx.Bg;
        ClipToBounds = true;
        FocusVisualStyle = null;
        Children.Add(_pages);
        Children.Add(_head);
        Children.Add(_account);
        Children.Add(_pop);
        Children.Add(_modals);
        Children.Add(ToastPill());
        BuildHeader();

        vm.PropertyChanged += OnVm;
        vm.BrowseChanged += () =>
        {
            if (!IsVisible) return;
            Refresh();
            // I titoli simili di Jellyfin arrivano dopo la scheda.
            if (_detail != null && vm.Detail is ArtworkItem { OnJellyfin: true } i && vm.Similar(i).Count != _similar) ShowModal(false);
        };
        vm.EpgChanged += () => { if (IsVisible && vm.Section == Section.Live) Refresh(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) { BuildAccount(); Refresh(); } else ClosePreview(); };
        _resize.Tick += (_, _) => { _resize.Stop(); Resized(); };
        _hover.Tick += (_, _) =>
        {
            _hover.Stop();
            if (_hoverCard is { IsVisible: true, IsMouseOver: true } c && c.IsDescendantOf(this) && _hoverMake != null) ShowPreview(c, _hoverMake());
        };
        SizeChanged += (_, _) => { ClosePreview(); _resize.Stop(); if (_page == null) Resized(); else _resize.Start(); };
        PreviewMouseMove += (_, e) => { if (_popRect is { } r && !r.Contains(e.GetPosition(this))) HidePreview(); };
        PreviewMouseWheel += (_, e) =>
        {
            var over = _popRect != null;
            ClosePreview();
            // Sopra l'anteprima la rotellina fa scorrere la pagina che c'è sotto.
            if (over && _detail == null) { _page?.Scroll.Wheel(e.Delta); e.Handled = true; }
        };
    }

    /// <summary>Frecce e Pag su/giù senza niente scelto: scorre la pagina, o la scheda aperta sopra.</summary>
    public bool ScrollKey(Key key)
    {
        var s = _detail?.Children.OfType<SmoothScroll>().FirstOrDefault() ?? _page?.Scroll ?? _fixed as SmoothScroll;
        if (s == null) return false;
        double? by = key switch { Key.Down => 120, Key.Up => -120, Key.PageDown or Key.Space => s.ViewportHeight * .85, Key.PageUp => -s.ViewportHeight * .85, Key.Home => -1e9, Key.End => 1e9, _ => null };
        if (by is not { } d) return false;
        ClosePreview();
        s.By(d);
        return true;
    }

    private void Resized()
    {
        if (ActualWidth < 100) return;
        (W, H) = (ActualWidth, ActualHeight);
        Nx.Dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        BuildHeader();
        BuildAccount();
        _page = null;
        Refresh();
        if (_detail != null) ShowModal(false);
    }

    private void OnVm(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.Section):
                Mark();
                if (IsVisible) Refresh();
                break;
            case nameof(MainViewModel.Profiles) or nameof(MainViewModel.CurrentProfileId) or nameof(MainViewModel.HasUpdate) or nameof(MainViewModel.HasActiveDownloads) or nameof(MainViewModel.IsHomeServer):
                BuildAccount();
                break;
            case nameof(MainViewModel.Jellyfin):
                BuildHeader();
                if (IsVisible) Refresh();
                break;
            case nameof(MainViewModel.Detail):
                if (Vm.Detail == null) CloseModal();
                else ShowModal(true);
                break;
            case nameof(MainViewModel.DetailInfo) or nameof(MainViewModel.IsSeriesLoading):
                if (_detail != null) ShowModal(false);
                break;
            case nameof(MainViewModel.IsSearchCatalogLoading):
                if (IsVisible && Vm.Section == Section.Search) Refresh();
                break;
        }
    }

    // ---------- Testata ----------

    private TextBox? _search;
    public TextBox? SearchBox => _search;

    private void BuildHeader()
    {
        _head.Height = Head;
        _head.Children.Clear();
        _head.Children.Add(new Border { Background = Nx.Linear(180, W, Head, ("#CC000000", 0), ("#00000000", 1)) });
        _head.Children.Add(_headSolid);
        var logo = new Tap(() => PickTab(Section.Home), "D Vision, home") { Child = Nx.Logo(), VerticalAlignment = VerticalAlignment.Center };
        var small = W < 1100;
        _tabs.Margin = new Thickness(small ? 14 : 24, 0, 0, 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Pad, 0, 0, 0), Children = { logo, Detach(_tabs) } };
        _head.Children.Add(row);
        // Con Jellyfin c'è una voce in più: si stringono finché ci stanno, senza finire sotto la lente e l'account.
        foreach (var (size, side, gap) in new[] { (16.0, 16.0, 6.0), (14, 11, 6), (13, 6, 2) }.Skip(small ? 1 : 0))
        {
            _tabs.Children.Clear();
            foreach (var (s, name) in Tabs.Where(t => t.S != Section.Jellyfin || Vm.Jellyfin != null))
                _tabs.Children.Add(new Tap(() => PickTab(s), name) { Tag = s, Child = Nx.T(name, size, line: 21), CornerRadius = new CornerRadius(21), Padding = new Thickness(side, size > 14 ? 10 : 8, side, size > 14 ? 10 : 8), Margin = new Thickness(0, 0, gap, 0) });
            row.InvalidateMeasure();
            row.Measure(new Size(double.PositiveInfinity, Head));
            if (row.DesiredSize.Width <= W - Pad - 68 - 22 - 26) break;
        }
        _head.Children.Add(_searchHost = SearchField());
        Mark();
    }

    private static UIElement Detach(FrameworkElement e) { (e.Parent as Panel)?.Children.Remove(e); return e; }

    private Border? _searchHost;

    /// <summary>La lente che si apre nel campo di ricerca.</summary>
    private Border SearchField()
    {
        var box = new TextBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Nx.Text, CaretBrush = Nx.Accent, FontSize = 16, FontFamily = Nx.Inter, VerticalContentAlignment = VerticalAlignment.Center,
            Template = PlainBox(), Margin = new Thickness(12, 0, 4, 0),
        };
        AutomationProperties.SetName(box, "Cerca titoli, canali e generi");
        box.SetBinding(TextBox.TextProperty, new Binding(nameof(MainViewModel.SearchText)) { Source = Vm, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, Delay = 180, Mode = BindingMode.TwoWay });
        _search = box;
        var hint = Nx.T("Titoli, canali, generi", 16, color: Nx.Text3, margin: new Thickness(14, 0, 0, 0));
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.IsHitTestVisible = false;
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        hint.Visibility = Vm.SearchText.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        var lens = new Tap(() => { if (Vm.IsSearchOpen) box.Focus(); else OpenSearch(); }, "Cerca") { Child = new Glyph("search", 24), Width = 24, ToolTip = "Cerca (Ctrl+F)" };
        var close = new Tap(() => { if (Vm.SearchText.Length > 0) { Vm.SearchText = ""; box.Focus(); } else Vm.GoBack(); }, "Chiudi la ricerca") { Child = new Glyph("close", 22), Width = 22 };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        SetColumn(box, 1); SetColumn(hint, 1); SetColumn(close, 2);
        g.Children.Add(lens); g.Children.Add(hint); g.Children.Add(box); g.Children.Add(close);
        return new Border
        {
            Height = 46, Width = 26, CornerRadius = new CornerRadius(23), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, Pad + 68 + 22, 0), Child = g, ClipToBounds = true,
        };
    }

    private static ControlTemplate PlainBox()
    {
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        host.SetValue(FocusableProperty, false);
        return new ControlTemplate(typeof(TextBox)) { VisualTree = host };
    }

    public void OpenSearch()
    {
        Vm.Go(Section.Search);
        _search!.Focus();
        Keyboard.Focus(_search);
        _search.SelectAll();
    }

    /// <summary>Scheda scelta e campo di ricerca aperto o chiuso.</summary>
    private void Mark()
    {
        foreach (Tap t in _tabs.Children)
        {
            var on = (Section)t.Tag == Vm.Section;
            var text = (TextBlock)t.Child;
            t.Normal = on ? Nx.Glass : Brushes.Transparent;
            text.FontWeight = on ? FontWeights.Medium : FontWeights.Normal;
            text.Foreground = on ? Nx.Text : Nx.Soft;
            t.MouseEnter -= Lit; t.MouseLeave -= Dim;
            if (!on) { t.MouseEnter += Lit; t.MouseLeave += Dim; }
        }
        if (_searchHost == null) return;
        var open = Vm.IsSearchOpen;
        Nx.Anim(_searchHost, WidthProperty, _searchHost.ActualWidth > 0 ? null : 26, open ? Math.Min(400, W * .34) : 26, .3);
        _searchHost.Padding = open ? new Thickness(12, 0, 12, 0) : default;
        _searchHost.BorderBrush = open ? Nx.Edge : null;
        _searchHost.Background = open ? Nx.B("#BF000000") : null;
        foreach (UIElement e in ((Grid)_searchHost.Child).Children) if (e is not Tap { Width: 24 }) e.IsEnabled = open;
        static void Lit(object s, MouseEventArgs e) => ((TextBlock)((Tap)s).Child).Foreground = Nx.Text;
        static void Dim(object s, MouseEventArgs e) => ((TextBlock)((Tap)s).Child).Foreground = Nx.Soft;
    }

    /// <summary>La sezione già aperta torna in cima, o esce dalla categoria.</summary>
    private void PickTab(Section s)
    {
        if (s == Vm.Section && Vm.SagaOpen == null && !(s == Section.Jellyfin ? Vm.JellyfinShelf != null : Vm.IsCategoryOpen)) { _page?.Scroll.To(0); return; }
        Vm.Go(s);
    }

    // ---------- Account ----------

    private static readonly string[][] AvatarColors = [["#FFD84D", "#FFB800"], ["#FF9B85", "#FF7A5C"], ["#FFFAF0", "#D8C9A4"], ["#B8AA8D", "#7E7461"], ["#FFB800", "#C97A1A"]];

    public static Border Avatar(MainViewModel vm, ServerProfile? p, double size)
    {
        var i = Math.Max(0, p == null ? 0 : vm.Profiles.ToList().FindIndex(x => x.Id == p.Id));
        var c = AvatarColors[i % AvatarColors.Length];
        var letter = Nx.T((p?.Name is { Length: > 0 } n ? n : vm.Settings.Username is { Length: > 0 } u ? u : "D")[..1].ToUpperInvariant(), size * .5, FontWeights.Black, Nx.OnAccent);
        letter.HorizontalAlignment = HorizontalAlignment.Center;
        letter.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size > 60 ? 12 : 4), Background = Nx.Linear(135, size, size, (c[0], 0), (c[1], 1)), Child = p?.Avatar == null ? letter : new Grid { Children = { letter, Face() } } };

        Border Face() => new() { Clip = Nx.Rounded(size, size, size > 60 ? 12 : 4), Child = Nx.Pic(vm.AvatarUrl(p!.Avatar!), size * (vm.IsTvMode ? Tv.Scale : 1)) };
    }

    private void BuildAccount()
    {
        _account.Children.Clear();
        _account.Margin = new Thickness(0, Head / 2 - 18, Pad - 8, 0);
        var arrow = new Glyph("arrow_drop_down", 20) { RenderTransformOrigin = new Point(.5, .5), RenderTransform = new RotateTransform() };
        var me = Vm.Profiles.FirstOrDefault(p => p.Id == Vm.CurrentProfileId);
        var face = new Grid { Children = { Avatar(Vm, me, 32) } };
        if (Vm.HasUpdate || Vm.HasActiveDownloads)
            face.Children.Add(new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = Nx.Live, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -3, -3, 0) });
        var drop = new Border { Width = 250, Background = Nx.SurfaceHover, CornerRadius = new CornerRadius(8), Padding = new Thickness(0, 6, 0, 6), Margin = new Thickness(0, 36, 0, 0), Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        var button = new Tap(() => Open(drop.Visibility != Visibility.Visible), "Account")
        {
            Height = 36, CornerRadius = new CornerRadius(6), Padding = new Thickness(2, 2, 8, 2), Hover = Nx.SurfaceHover, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = Nx.Row(6, face, arrow),
        };
        var list = new StackPanel();
        Tap Item(FrameworkElement icon, string text, Action run)
        {
            var t = Nx.T(text, 15, FontWeights.Medium);
            t.VerticalAlignment = VerticalAlignment.Center;
            return new Tap(() => { Open(false); run(); }, text) { Padding = new Thickness(16, 10, 16, 10), Hover = Nx.SurfacePressed, Child = Nx.Row(12, icon, t) };
        }
        foreach (var p in Vm.Profiles.Where(p => p.Id != Vm.CurrentProfileId))
            list.Children.Add(Item(Avatar(Vm, p, 32), p.Name, async () => { if (p.HasPin) await Vm.ChangeProfileCommand.ExecuteAsync(null); Vm.ChooseProfileCommand.Execute(p); }));
        if (me != null) list.Children.Add(Item(new Glyph("edit", 24, Nx.Soft), "Gestisci i profili", () => Vm.ManageProfilesCommand.Execute(null)));
        list.Children.Add(Item(new Glyph("download", 24, Vm.HasActiveDownloads ? Nx.Accent : Nx.Soft), "Download", () => Vm.Go(Section.Downloads)));
        list.Children.Add(Item(new Glyph("settings", 24, Vm.HasUpdate ? Nx.Accent : Nx.Soft), "Impostazioni", () => Vm.Go(Section.Settings)));
        list.Children.Add(new Border { Height = 1, Background = Nx.Stroke, Margin = new Thickness(0, 6, 0, 6) });
        list.Children.Add(Item(new Glyph("logout", 24, Nx.Soft), "Esci da D Vision", () => Vm.LogoutCommand.Execute(null)));
        drop.Child = list;
        // L'ombra sta su un riquadro a parte: su quello del testo lo renderebbe sfocato.
        var shade = new Border { Background = Nx.SurfaceHover, CornerRadius = new CornerRadius(8), Margin = drop.Margin, Width = 250, HorizontalAlignment = HorizontalAlignment.Right, Effect = Nx.Shadow(), IsHitTestVisible = false };
        shade.SetBinding(VisibilityProperty, new Binding(nameof(Visibility)) { Source = drop });
        shade.SetBinding(HeightProperty, new Binding(nameof(ActualHeight)) { Source = drop });
        shade.VerticalAlignment = VerticalAlignment.Top;
        _account.Children.Add(shade);
        _account.Children.Add(drop);
        _account.Children.Add(button);
        _account.MouseEnter -= OnEnter; _account.MouseLeave -= OnLeave;
        _account.MouseEnter += OnEnter; _account.MouseLeave += OnLeave;
        _openAccount = Open;

        void Open(bool on)
        {
            drop.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            ((RotateTransform)arrow.RenderTransform).Angle = on ? 180 : 0;
            if (on) { ClosePreview(); Nx.FadeIn(drop, .15); }
        }
    }

    private Action<bool>? _openAccount;
    private void OnEnter(object s, MouseEventArgs e) => _openAccount?.Invoke(true);
    private void OnLeave(object s, MouseEventArgs e) => _openAccount?.Invoke(false);

    private Border ToastPill()
    {
        var t = Nx.T(null, 14, FontWeights.Medium, Brushes.White);
        t.SetBinding(TextBlock.TextProperty, new Binding(nameof(MainViewModel.Toast)) { Source = Vm });
        var b = new Border { Background = Nx.B("#2B2D31"), CornerRadius = new CornerRadius(22), Padding = new Thickness(18, 10, 18, 10), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 24, 96), Child = t, IsHitTestVisible = false };
        b.SetBinding(VisibilityProperty, new Binding(nameof(MainViewModel.Toast)) { Source = Vm, Converter = new Converters.NullToVisibilityConverter() });
        return b;
    }

    // ---------- Riquadri ----------

    /// <summary>Clic, Invio, tasto destro e anteprima di un riquadro.</summary>
    public void Bind(CardBase card, string name, Action click, Func<Func<double, FrameworkElement>>? preview, Action? menu)
    {
        card.Click = click;
        card.Focusable = true;
        card.FocusVisualStyle = Tap.CardRing;
        AutomationProperties.SetName(card, name);
        card.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        card.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; click(); } };
        card.MouseRightButtonUp += (_, e) => { e.Handled = true; if (menu == null) return; ClosePreview(); menu(); };
        card.MouseEnter += (_, _) =>
        {
            _hover.Stop();
            if (preview == null) return;
            (_hoverCard, _hoverMake) = (card, preview);
            _hover.Start();
        };
        card.MouseLeave += (_, _) => { if (_hoverCard == card) _hover.Stop(); };
    }

    public void Open(object item, FrameworkElement? from = null)
    {
        _origin = from != null && from.IsDescendantOf(this) ? from.TransformToAncestor(this).TransformBounds(new Rect(0, 0, from.ActualWidth, from.ActualHeight)) : null;
        ClosePreview();
        Vm.ShowDetail(item);
    }

    public void Play(Title t) { ClosePreview(); Vm.PlayTitle(t); }
    public void Play(Channel ch, IReadOnlyList<Channel> playlist) { ClosePreview(); Vm.PlayChannel(ch, playlist); }

    // ---------- Anteprima: 420 ms fermi su un riquadro e cresce a una volta e mezza, sopra gli altri ----------

    private readonly DispatcherTimer _hover = new() { Interval = TimeSpan.FromMilliseconds(420) };
    private CardBase? _hoverCard;
    private Func<Func<double, FrameworkElement>>? _hoverMake;
    private Rect? _popRect;
    private Border? _popBox;

    private void ShowPreview(CardBase card, Func<double, FrameworkElement> make)
    {
        HidePreview();
        var r = card.TransformToAncestor(this).TransformBounds(new Rect(0, 0, card.ActualWidth, card.ActualHeight));
        var w = Math.Max(280, Math.Round(r.Width * 1.5));
        var h = Math.Round(w * .5625) + 150;
        var edge = Math.Min(Pad, r.Left > 0 ? r.Left : Pad);
        var left = Math.Min(Math.Max(r.Left + r.Width / 2 - w / 2, edge), W - w - edge);
        var top = Math.Min(Math.Max(r.Top + r.Height / 2 - h / 2, 8), H - h - 8);
        var scale = new ScaleTransform(.667, .667);
        var box = new Border
        {
            Width = w, Height = h, Background = Nx.Panel, CornerRadius = new CornerRadius(6), Child = make(w), RenderTransform = scale, RenderTransformOrigin = new Point(.5, .5),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = .75, Direction = 270, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance },
        };
        ((FrameworkElement)box.Child).Clip = Nx.Rounded(w, h, 6);
        Canvas.SetLeft(box, left);
        Canvas.SetTop(box, top);
        _pop.Children.Add(box);
        (_popBox, _popRect) = (box, new Rect(left, top, w, h));
        Nx.Anim(scale, ScaleTransform.ScaleXProperty, null, 1, .3, Nx.PopEase);
        Nx.Anim(scale, ScaleTransform.ScaleYProperty, null, 1, .3, Nx.PopEase);
        Nx.Anim(box, OpacityProperty, 0, 1, .05);
    }

    /// <summary>Toglie l'anteprima ma non ferma l'attesa del riquadro in cui il puntatore è appena entrato.</summary>
    private void HidePreview()
    {
        if (_popBox is not { } box) return;
        (_popBox, _popRect) = (null, null);
        box.IsHitTestVisible = false;
        var s = (ScaleTransform)box.RenderTransform;
        Nx.Anim(s, ScaleTransform.ScaleXProperty, null, .667, .16);
        Nx.Anim(s, ScaleTransform.ScaleYProperty, null, .667, .16);
        Nx.Anim(box, OpacityProperty, null, 0, .16, done: () => _pop.Children.Remove(box));
    }

    public void ClosePreview() { _hover.Stop(); HidePreview(); }

    /// <summary>+ e spunta: cambiano sul posto, senza aspettare la pagina.</summary>
    private static Tap Toggle(Func<bool> on, string add, string remove, Action toggle)
    {
        var now = on();
        var mark = new ListMark(now);
        Tap b = null!;
        b = Nx.Round("add", now ? remove : add, () =>
        {
            now = !now;
            mark.Set(now);
            b.ToolTip = now ? remove : add;
            // Salvare e rifare la pagina pesa: si aspetta che l'animazione sia finita.
            var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            wait.Tick += (_, _) => { wait.Stop(); toggle(); };
            wait.Start();
        });
        b.Child = mark;
        b.ToolTip = now ? remove : add;
        return b;
    }

    private Tap ListButton(ArtworkItem i)
    {
        // Un titolo di Jellyfin va tra i suoi preferiti, non nelle playlist.
        var more = i.OnJellyfin ? "" : " (tieni premuto per le playlist)";
        var b = Toggle(() => Vm.InMyList(i), "Aggiungi alla mia lista" + more, "Togli dalla mia lista" + more, () => Vm.ToggleMyList(i));
        if (!i.OnJellyfin) b.Hold = () => { ClosePreview(); PlaylistDialogs.Choose(Vm, _dialogs, i); };
        return b;
    }
    /// <summary>Visto, da vedere o da rivedere: mostra lo stato e lo fa scegliere.</summary>
    private Tap MarkButton(ArtworkItem i)
    {
        var now = Vm.MarkOf(i);
        var on = now is MainViewModel.Mark.Seen or MainViewModel.Mark.Again;
        var title = now == MainViewModel.Mark.Seen ? "Segnato come visto" : now == MainViewModel.Mark.Again ? "Segnato da rivedere" : "Segna come visto, da vedere o da rivedere";
        var b = Nx.Round(PlaylistDialogs.MarkIcon(now), title, () => PlaylistDialogs.ChooseMark(Vm, _dialogs, i));
        b.ToolTip = title;
        if (on) b.Child = new Glyph(PlaylistDialogs.MarkIcon(now), 22, Nx.Accent) { HorizontalAlignment = HorizontalAlignment.Center };
        return b;
    }
    private Tap PlaylistButton(Channel c) => Nx.Round("playlist_add", "Aggiungi a una playlist", () => { ClosePreview(); PlaylistDialogs.Choose(Vm, _dialogs, c); });
    private Tap FavButton(Channel c) => Toggle(() => c.IsFavorite, "Aggiungi ai preferiti", "Togli dai preferiti", () => Vm.ToggleFavoriteCommand.Execute(c));

    private static Grid Controls(params FrameworkElement?[] left)
    {
        var last = left[^1]!;
        var g = new Grid { Margin = new Thickness(0, 0, 0, 14), Children = { Nx.Row(8, left[..^1]), last } };
        last.HorizontalAlignment = HorizontalAlignment.Right;
        return g;
    }

    public Func<double, FrameworkElement> TitlePreview(Title t, Tmdb.Card? card, Action? onRemove) => w =>
    {
        var pic = new TitlePicture(t with { Card = card ?? t.Card }, w, 0);
        pic.Load();
        FrameworkElement box = null!;
        void Info() => Open(t.Item, box);
        pic.MouseLeftButtonUp += (_, _) => Info();
        var genres = card?.Genres is { Count: > 0 } g ? g : t.Item is Series s && s.Data.Genre is { } sg ? sg.Split(',', '/').Take(3).Select(x => x.Trim()).ToList() : (IReadOnlyList<string>)[];
        var p = t.Progress;
        var line = p is > 0 and < 1 ? Nx.Line(p) : null;
        if (line != null) line.Margin = new Thickness(0, 0, 0, 12);
        var meta = Nx.Meta(Nx.T(t.IsSeries ? "Serie" : "Film", line: 20), t.Rating > 0 ? Nx.Box("★ " + t.Rating.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)) : null,
            t.Year is { Length: >= 4 } y ? Nx.T(y[..4], line: 20) : null, t.Item.HasVariants ? Nx.Hd(t.Item.VariantsText) : null);
        meta.Margin = new Thickness(0, 0, 0, 10);
        var remove = onRemove == null ? null : Nx.Round("close", "Rimuovi dalla riga", () => { ClosePreview(); onRemove(); });
        return box = Nx.Column(pic, new Border
        {
            Padding = new Thickness(16),
            Child = Nx.Column(Controls(Nx.Round("play_arrow", "Riproduci", () => Play(t), true), ListButton(t.Item), remove, Nx.Round("keyboard_arrow_down", "Altre info", Info)), line, meta, genres.Count > 0 ? Nx.Dots(genres) : null),
        });
    };

    public Func<double, FrameworkElement> ChannelPreview(Channel ch, IReadOnlyList<Channel> playlist) => w =>
    {
        var pic = new ChannelCard(this, ch, w, playlist, still: true);
        pic.MouseLeftButtonUp += (_, _) => Play(ch, playlist);
        var text = new StackPanel();
        FrameworkElement box = null!;
        void Fill()
        {
            text.Children.Clear();
            var (now, next) = Vm.GuideOf(ch);
            var name = Nx.T(ch.Name, line: 20);
            name.MaxWidth = w - 180;
            var meta = Nx.Meta(name, now != null ? Nx.Box(now.TimeRange) : null);
            meta.Margin = new Thickness(0, 0, 0, 6);
            text.Children.Add(meta);
            if (now != null) text.Children.Add(Nx.T(now.Title, 16, FontWeights.SemiBold, line: 20, clamp: 2));
            else if (next != null) text.Children.Add(Nx.T("Dopo: " + next.Title, color: Nx.Text2));
        }
        Fill();
        _ = Guide();
        return box = Nx.Column(pic, new Border
        {
            Padding = new Thickness(16),
            Child = Nx.Column(Controls(Nx.Round("play_arrow", "Guarda", () => Play(ch, playlist), true), FavButton(ch), PlaylistButton(ch), Nx.Round("keyboard_arrow_down", "Guida del canale", () => OpenChannel(ch, playlist, box))), text),
        });

        async Task Guide() { if (await Vm.EnsureGuideAsync(ch)) Fill(); }
    };
}
