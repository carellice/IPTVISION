using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using Section = IPTVISION.ViewModels.Section;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using IPTVISION.Models;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

/// <summary>
/// La modalità TV quando non si guarda un video: barra in alto, menu del profilo, pagina aperta e schede sopra di essa.
/// Le pagine sono in TvPages.cs, le schede in TvCards.cs, il player in TvPlayer.cs, i profili in TvGate.cs.
/// </summary>
internal sealed class TvView : Grid
{
    /// <summary>Le voci della barra; Jellyfin solo se è collegato.</summary>
    private (Section S, string Name)[] _names = [];

    private readonly Grid _stage = new() { ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly Grid _base = new(), _host = new(), _cards = new();
    private readonly StackPanel _bar = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 0, 0) };
    private readonly Grid _me = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Tv.Edge, 14, 0, 0) };
    private readonly Border _menuBox = new() { Width = 214, Margin = new Thickness(4), Padding = new Thickness(4), CornerRadius = new CornerRadius(8), Background = Nx.B("#FA3E3828"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
    private readonly TextBlock _said = new() { Width = 1, Height = 1, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly DispatcherTimer _open = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly List<Choice> _tabs = [];
    private readonly List<TvPage> _stack = [];
    private readonly Action _exit, _close, _voice;
    private List<(Choice Row, string Name, Action Run)> _menu = [];
    private Section _sec = Section.Home;
    private (LibraryMode Mode, string Id)? _cat;
    private Services.Jellyfin.Shelf? _shelf;
    /// <summary>La collezione aperta, o l'elenco di tutte.</summary>
    private string? _saga;
    private TvPage? _page;
    private int? _nav;
    private int _menuAt = -1;

    public MainViewModel Vm { get; }
    /// <summary>Le impostazioni già pronte in XAML, le stesse della modalità normale.</summary>
    public required FrameworkElement SettingsPage { get; init; }
    /// <summary>Apre la scelta delle playlist per un titolo o un canale.</summary>
    public required Action<object> Playlists { get; init; }
    /// <summary>Chiede se togliere un titolo da "Continua a guardare".</summary>
    public required Action<Title> DropTitle { get; init; }
    /// <summary>"Segna come" per un film, una serie o un episodio.</summary>
    public required Action<ArtworkItem> Marks { get; init; }

    public TvView(MainViewModel vm, Action exit, Action close, Action voice)
    {
        (Vm, _exit, _close, _voice) = (vm, exit, close, voice);
        Background = Tv.Bg;
        Visibility = Visibility.Collapsed;
        FocusVisualStyle = null;
        TextElement.SetFontFamily(this, Nx.Inter);
        TextElement.SetForeground(this, Nx.Text);
        BuildTabs();
        var mark = Tv.Mark(28);
        (mark.HorizontalAlignment, mark.VerticalAlignment, mark.Margin) = (HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 9, 26, 0));
        foreach (var e in new UIElement[] { _host, _bar, _me.Tap(() => Menu(0)), mark, _menuBox }) _base.Children.Add(e);
        foreach (var e in new UIElement[] { _base, _cards, _said, Toast() }) _stage.Children.Add(e);
        Children.Add(_stage);

        _open.Tick += (_, _) => { _open.Stop(); if (_nav is { } n) Go(n); };
        SizeChanged += (_, _) => Fit();
        MouseWheel += (_, e) => Press(e.Delta > 0 ? Key.Up : Key.Down);
        MouseRightButtonUp += (_, _) => Press(Key.Escape);
        vm.BrowseChanged += Refresh;
        vm.EpgChanged += Refresh;
        vm.PropertyChanged += OnVm;
    }

    private void BuildTabs()
    {
        _names = [(Section.Search, "Cerca"), (Section.Home, "Home"), (Section.Series, "Serie"), (Section.Movies, "Film"), (Section.Live, "Canali"), (Section.Categories, "Categorie"),
            .. Vm.Jellyfin == null ? [] : new[] { (Section.Jellyfin, "Jellyfin") }, (Section.Seen, "Visti"), (Section.MyList, "Il mio D Vision")];
        _tabs.Clear();
        _bar.Children.Clear();
        foreach (var (s, name) in _names)
        {
            var i = _tabs.Count;
            var c = s == Section.Search ? new Choice(new Glyph("search", 17), 29, 14.5, pad: 6) : new Choice(Tv.T(name, 13, 600), 29, 14.5, pad: 15);
            c.Margin = new Thickness(i > 0 ? 3 : 0, 0, 0, 0);
            _tabs.Add(c.Tap(() => { Enter(i); }));
            _bar.Children.Add(c);
        }
    }

    private Border Toast()
    {
        var text = new TextBlock { FontSize = 13, FontWeight = FontWeights.Medium };
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(MainViewModel.Toast)) { Source = Vm });
        var b = new Border { Background = Nx.B("#F23E3828"), CornerRadius = new CornerRadius(20), Padding = new Thickness(16, 9, 16, 9), Margin = new Thickness(0, 0, 0, 26), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Child = text };
        b.SetBinding(VisibilityProperty, new Binding(nameof(MainViewModel.Toast)) { Source = Vm, Converter = (IValueConverter)Application.Current.FindResource("NullToVis") });
        return b;
    }

    private void OnVm(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsTvMode):
                if (Vm.IsTvMode) Show(Vm.Section is Section.New or Section.Downloads or Section.Settings ? Section.Home : Vm.Section, null);
                else Clear();
                break;
            case nameof(MainViewModel.Jellyfin):
                BuildTabs();
                // Collegato o tolto, qui o da un altro dispositivo, con la barra scelta: le voci si sono spostate.
                if (_nav != null) Nav(Here);
                else Sync();
                break;
            // Da Impostazioni si apre la sua pagina; tolto Jellyfin mentre è aperta, si torna alla Home.
            case nameof(MainViewModel.Section) when Vm.IsTvMode && (Vm.Section == Section.Jellyfin) != (_sec == Section.Jellyfin):
                Show(Vm.Section, null);
                break;
            case nameof(MainViewModel.ShowTvLayer):
                Visibility = Vm.ShowTvLayer ? Visibility.Visible : Visibility.Collapsed;
                if (Vm.ShowTvLayer) { Refresh(); Sync(); }
                break;
            case nameof(MainViewModel.CurrentProfileId) when Vm.IsTvMode:
                // Un altro profilo: si riparte dalla Home, senza i punti lasciati dal precedente.
                Tv.Row.Clear();
                Tv.Col.Clear();
                (_nav, _menuAt) = (null, -1);
                Show(Section.Home, null);
                break;
            case nameof(MainViewModel.Profiles):
                BuildMe();
                break;
        }
    }

    private void Fit()
    {
        if (ActualWidth < 100 || ActualHeight < 100) return;
        var old = (Tv.W, Tv.H, Tv.Scale);
        Tv.Fit(ActualWidth, ActualHeight);
        (_stage.Width, _stage.Height, _stage.LayoutTransform) = (Tv.W, Tv.H, new ScaleTransform(Tv.Scale, Tv.Scale));
        if (old != (Tv.W, Tv.H, Tv.Scale)) Refresh();
    }

    private void Refresh()
    {
        if (!Vm.ShowTvLayer) return;
        _page?.Refresh();
        if (_stack.Count > 0) _stack[^1].Refresh();
    }

    public void Say(string text) => Tv.Say(_said, text);

    // ---------- Pagine e schede ----------

    /// <summary>L'elenco unico dei canali è già tutta la pagina: non c'è dove tornare.</summary>
    private bool Locked => _sec == Section.Live && Vm.SingleChannelList && _cat is null or { Id: CategoryItem.AllId };

    private void Go(int i)
    {
        var s = _names[i].S;
        if (_sec == s && (_cat == null || Locked) && _shelf == null && _saga == null) return;
        Tv.Forget(s.ToString());
        Show(s, null);
    }

    private void Show(Section s, (LibraryMode, string)? cat, Services.Jellyfin.Shelf? shelf = null, string? saga = null)
    {
        while (_stack.Count > 0) Pop();
        (_sec, _shelf, _saga) = (s, shelf, saga);
        _cat = cat ?? (s == Section.Live && Vm.SingleChannelList ? (LibraryMode.Live, CategoryItem.AllId) : null);
        _page?.Activate(false);
        _host.Children.Clear();
        if (_cat is { } c) Vm.OpenCategoryPage(c.Mode, c.Id);
        else Vm.Go(s);
        if (s == Section.Jellyfin) Vm.OpenJellyfinShelf(shelf);
        if (saga != null) Vm.OpenSaga(saga);
        _page = saga != null ? new TvSagas(this, s, saga) : shelf != null ? new TvJellyfinGrid(this, shelf) : _cat is { } g ? new TvGridPage(this, g.Mode, g.Id) : s switch
        {
            Section.Search => new TvSearch(this, _voice),
            Section.Settings => new TvSettings(this),
            Section.Categories => new TvCategories(this),
            _ => new TvShelves(this, s),
        };
        _host.Children.Add(_page);
        Nx.FadeIn(_page, .28);
        BuildMe();
        Sync();
    }

    private void Clear()
    {
        while (_stack.Count > 0) Pop();
        _page?.Activate(false);
        if (IsAncestorOf(SettingsPage)) (SettingsPage.Parent as Panel)?.Children.Remove(SettingsPage);
        _host.Children.Clear();
        (_page, _nav, _menuAt) = (null, null, -1);
        if (Vm.SearchScope == SearchScope.Seen) Vm.SearchScope = SearchScope.All;
        _open.Stop();
    }

    /// <summary>La pagina "Categorie" già sui canali.</summary>
    public void OpenChannelCategories()
    {
        Vm.CategoryKind = LibraryMode.Live;
        Tv.Forget(Section.Categories.ToString());
        Show(Section.Categories, null);
    }
    public bool OnChannels => _sec == Section.Live;

    public void OpenCategory(LibraryMode mode, string id) => Show(_sec == Section.Search ? mode switch { LibraryMode.Live => Section.Live, LibraryMode.Series => Section.Series, _ => Section.Movies } : _sec, (mode, id));

    public void OpenShelf(Services.Jellyfin.Shelf shelf) => Show(Section.Jellyfin, null, shelf);

    public void OpenSaga(string id) => Show(_sec, null, null, id);

    public void Open(Title t) => Push(new TvCard(this, MainViewModel.Best(t.Item)));
    public void Open(Channel c, IReadOnlyList<Channel> playlist) => Push(new TvCard(this, c, playlist));

    /// <summary>"Cosa guardo?" e "Mi sento fortunato".</summary>
    public void Quiz(bool lucky)
    {
        while (_stack.Count > 0) Pop();
        (lucky ? Vm.OpenLuckyCommand : Vm.OpenQuizCommand).Execute(null);
        Push(new TvQuiz(this));
    }

    public void Push(TvPage card)
    {
        (_nav, _menuAt) = (null, -1);
        if (_stack.Count > 0) { _stack[^1].Activate(false); _stack[^1].Visibility = Visibility.Collapsed; }
        else Nx.Anim(_base, OpacityProperty, null, 0, .18, done: () => { if (_stack.Count > 0) _base.Visibility = Visibility.Collapsed; });
        _stack.Add(card);
        _cards.Children.Add(card);
        Nx.Anim(card, OpacityProperty, 0, 1, .3);
        Sync();
    }

    public void Pop()
    {
        var card = _stack[^1];
        card.Activate(false);
        _stack.RemoveAt(_stack.Count - 1);
        _cards.Children.Remove(card);
        if (card is TvQuiz) Vm.CloseQuizCommand.Execute(null);
        if (_stack.Count > 0) { _stack[^1].Visibility = Visibility.Visible; Nx.FadeIn(_stack[^1], .3); _stack[^1].Refresh(); }
        else { _base.Visibility = Visibility.Visible; Nx.Anim(_base, OpacityProperty, null, 1, .26); _page?.Refresh(); }
        Sync();
    }

    public TextBox? SearchBox => (_page as TvSearch)?.Box;

    /// <summary>Apre Cerca pronta a ricevere la dettatura.</summary>
    public void OpenSearch()
    {
        _nav = null;
        _menuAt = -1;
        if (_sec != Section.Search || _stack.Count > 0) Show(Section.Search, null);
        Sync();
    }

    /// <summary>"Cerca tra i visti": Cerca, già su quelli.</summary>
    public void SearchSeen()
    {
        Vm.SearchText = "";
        Show(Section.Search, null);
        Vm.SearchScope = SearchScope.Seen;
        _page!.Refresh();
    }

    // ---------- Barra e menu ----------

    private int Here => Math.Max(0, Array.FindIndex(_names, t => t.S == _sec) is var i && i < 0 ? _names.Length - 1 : i);

    private void Sync()
    {
        var menu = _menuAt >= 0;
        for (var i = 0; i < _tabs.Count; i++)
        {
            _tabs[i].Normal = i == Here && _nav != i && !menu ? Tv.Here : Brushes.Transparent;
            _tabs[i].Set(_nav == i);
        }
        _menuBox.Visibility = menu ? Visibility.Visible : Visibility.Collapsed;
        for (var i = 0; i < _menu.Count; i++) _menu[i].Row.Set(i == _menuAt);
        if (menu) Say(_menu[_menuAt].Name);
        else if (_nav is { } n) Say(_names[n].Name);
        _page?.Activate(_nav == null && !menu && _stack.Count == 0);
        if (_stack.Count > 0) _stack[^1].Activate(true);
    }

    private void Nav(int? i)
    {
        _nav = i;
        _menuAt = -1;
        // Fermandosi su una voce la pagina si apre da sola.
        _open.Stop();
        if (i != null) _open.Start();
        Sync();
    }

    private void Enter(int i) { _open.Stop(); Go(i); Nav(null); }

    private void BuildMe()
    {
        _me.Children.Clear();
        var me = Vm.Profiles.FirstOrDefault(p => p.Id == Vm.CurrentProfileId);
        _me.Children.Add(Nx.Row(4, BrowseView.Avatar(Vm, me, 25), new Glyph("arrow_drop_down", 18, Nx.Soft)));
    }

    private void Menu(int at)
    {
        _open.Stop();
        _nav = null;
        _menu = [];
        var me = Vm.Profiles.FirstOrDefault(p => p.Id == Vm.CurrentProfileId);
        if (me != null)
        {
            Add(me.Name, "Cambia profilo", BrowseView.Avatar(Vm, me, 25), () => Vm.ChangeProfileCommand.Execute(null));
            foreach (var p in Vm.Profiles.Where(p => p.Id != me.Id).Take(4))
                Add(p.Name, null, BrowseView.Avatar(Vm, p, 25), async () => { if (p.HasPin) await Vm.ChangeProfileCommand.ExecuteAsync(null); Vm.ChooseProfileCommand.Execute(p); });
        }
        if (me != null) Add("Cambia immagine", null, new Glyph("edit", 17), () => Vm.PickAvatarCommand.Execute(null));
        Add("Impostazioni", null, new Glyph("settings", 17), () => { if (_sec != Section.Settings) Show(Section.Settings, null); });
        Add("Aggiorna liste e guida", null, new Glyph("refresh", 17), () => { Vm.ShowToast("Aggiorno liste e guida…"); Vm.RefreshAll(); });
        Add("Esci dalla modalità TV", null, new Glyph("logout", 17), _exit);
        Add("Chiudi D Vision", null, new Glyph("close", 17), _close);
        var list = new StackPanel();
        foreach (var m in _menu) list.Children.Add(m.Row);
        _menuBox.Child = list;
        _menuAt = at < 0 ? _menu.Count + at : at;
        Sync();

        void Add(string name, string? sub, FrameworkElement icon, Action run)
        {
            icon.Margin = new Thickness(icon is Glyph ? 4 : 0, 0, 0, 0);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            var text = Nx.Column(Tv.T(name, 12, 600), sub == null ? null : Tv.T(sub, 10));
            (text.VerticalAlignment, text.Margin) = (VerticalAlignment.Center, new Thickness(38, 0, 0, 0));
            var row = new Choice(new Grid { Width = 182, Children = { icon, text } }, 37, 5, pad: 12, width: 206);
            _menu.Add((row.Tap(() => Run(run)), name, run));
        }
    }

    private void Run(Action a) { _menuAt = -1; Sync(); a(); }

    // ---------- Tasti ----------

    /// <summary>true = tasto usato. Chi scrive in una casella tiene lettere, spazio e cancella.</summary>
    public bool Press(Key k)
    {
        if (Keyboard.FocusedElement is TextBox or PasswordBox &&
            k is not (Key.Up or Key.Down or Key.Left or Key.Right or Key.Enter or Key.Escape or Key.BrowserBack or Key.Apps or Key.F14 or Key.F15 or Key.PageUp or Key.PageDown)) return false;
        switch (k)
        {
            case Key.Space: k = Key.Enter; break;
            case Key.Back or Key.BrowserBack: k = Key.Escape; break;
            // LB/RB del controller: la voce precedente o successiva della barra.
            case Key.F14 or Key.F15:
                if (_stack.Count == 0) Enter(Math.Clamp(Here + (k == Key.F15 ? 1 : -1), 0, _names.Length - 1));
                return true;
            case Key.PageUp or Key.PageDown:
                if (_nav == null && _menuAt < 0) for (var i = 0; i < 3; i++) if (!Top.Press(k == Key.PageUp ? Key.Up : Key.Down)) break;
                return true;
            case Key.Apps or Key.I:
                if (_nav == null && _menuAt < 0) Top.Hold();
                return true;
        }
        if (k is not (Key.Up or Key.Down or Key.Left or Key.Right or Key.Enter or Key.Escape)) return false;

        if (_menuAt >= 0)
        {
            switch (k)
            {
                case Key.Down: _menuAt = Math.Min(_menuAt + 1, _menu.Count - 1); Sync(); break;
                case Key.Up: _menuAt = Math.Max(_menuAt - 1, 0); Sync(); break;
                case Key.Right or Key.Escape: Nav(Here); break;
                case Key.Enter: Run(_menu[_menuAt].Run); break;
            }
            return true;
        }
        if (_nav is { } n)
        {
            switch (k)
            {
                case Key.Right: Nav(Math.Min(n + 1, _names.Length - 1)); break;
                case Key.Left: if (n == 0) Menu(0); else Nav(n - 1); break;
                case Key.Down or Key.Enter: Enter(n); break;
                // Dalla Home non si torna più indietro: il menu con le uscite.
                case Key.Escape: if (Here != 1 || _sec == Section.Settings) { Nav(1); Go(1); } else Menu(-2); break;
            }
            return true;
        }
        if (_page is TvSettings s && _stack.Count == 0)
        {
            if (k == Key.Enter) { s.Ok(); return true; }
            if (s.Press(k)) return true;
            if (k is not (Key.Up or Key.Escape)) return false;
            Nav(Here);
            return true;
        }
        if (k == Key.Enter) { Top.Ok(); return true; }
        if (Top.Press(k)) return true;
        if (_stack.Count > 0) { if (k == Key.Escape) Pop(); }
        else if (k == Key.Escape && _saga != null) Show(_sec, null, null, MainViewModel.SagaBefore(_saga));
        else if (k == Key.Escape && (_cat != null && !Locked || _shelf != null)) Show(_sec, null);
        else if (k is Key.Up or Key.Escape) Nav(Here);
        return true;
    }

    private TvPage Top => _stack.Count > 0 ? _stack[^1] : _page!;
}

/// <summary>Le impostazioni della modalità normale: qui il telecomando muove il focus di WPF.</summary>
internal sealed class TvSettings : TvPage
{
    private readonly FrameworkElement _page;

    public TvSettings(TvView v) : base(v)
    {
        _page = v.SettingsPage;
        (_page.Parent as Panel)?.Children.Remove(_page);
        _page.Margin = new Thickness();
        // Il bordo di WPF è nero tratteggiato: sul fondo scuro non si vede.
        _page.PreviewGotKeyboardFocus += (_, e) => { if (e.NewFocus is FrameworkElement f) f.FocusVisualStyle = Tap.CardRing; };
        var box = new Grid { Width = 700, Height = Tv.H - 50, Children = { _page } };
        KeyboardNavigation.SetDirectionalNavigation(box, KeyboardNavigationMode.Contained);
        KeyboardNavigation.SetTabNavigation(box, KeyboardNavigationMode.Contained);
        Children.Add(box.At((Tv.W - 700) / 2, 50));
    }

    protected override void Sync()
    {
        if (Active) Dispatcher.BeginInvoke(() => { if (Active && !_page.IsKeyboardFocusWithin) _page.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); }, DispatcherPriority.Input);
        else if (_page.IsKeyboardFocusWithin) Keyboard.Focus(Window.GetWindow(this));
    }

    public override bool Press(Key k)
    {
        if (k == Key.Escape || Keyboard.FocusedElement is not UIElement f) return false;
        if (f is TextBox or PasswordBox && k is Key.Left or Key.Right) return false;
        Reach(_page);
        return f.MoveFocus(new TraversalRequest(k switch { Key.Up => FocusNavigationDirection.Previous, Key.Down => FocusNavigationDirection.Next, Key.Left => FocusNavigationDirection.Left, _ => FocusNavigationDirection.Right }));
    }

    /// <summary>Interruttori, scelte e pulsanti col mouse non prendono il focus: qui sì. Fuori le parti interne dei controlli.</summary>
    private static void Reach(DependencyObject o)
    {
        if (o is System.Windows.Controls.Primitives.ButtonBase { TemplatedParent: null or ContentPresenter } b) b.Focusable = true;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) Reach(VisualTreeHelper.GetChild(o, i));
    }

    /// <summary>OK preme quello che ha il focus: interruttori e scelte da soli rispondono solo allo Spazio.</summary>
    public override void Ok()
    {
        if (Keyboard.FocusedElement is not UIElement f || System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(f) is not { } p) return;
        if (p.GetPattern(System.Windows.Automation.Peers.PatternInterface.Toggle) is System.Windows.Automation.Provider.IToggleProvider t) t.Toggle();
        else if (p.GetPattern(System.Windows.Automation.Peers.PatternInterface.SelectionItem) is System.Windows.Automation.Provider.ISelectionItemProvider s) s.Select();
        else if (p.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke) is System.Windows.Automation.Provider.IInvokeProvider i) i.Invoke();
    }
}
