using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using IPTVISION.Models;
using IPTVISION.Netflix;
using IPTVISION.Services;
using IPTVISION.ViewModels;

namespace IPTVISION;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly BrowseView _browse;
    private readonly PlayerOverlay _player;
    private readonly TvView _tv;
    private readonly TvPlayer _tvPlayer;
    private readonly TvGate _tvGate;
    private readonly AvatarView _avatars;
    private readonly ServerDownView _serverDown;
    private readonly VpnBlockView _vpnBlock;
    private readonly DialogLayer _dialogs = new();
    private readonly QuizView _quiz;
    private readonly LoginView _login;
    private readonly SettingsView _settings;

    private bool _fullscreen;
    private WindowState _stateBeforeFullscreen;
    private Point _lastMouse;

    public MainWindow(MainViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();

        RestorePlacement();

        PageHolder.Children.Clear();
        LoginPage.Children.Add(_login = new LoginView(vm, _dialogs));
        _settings = new SettingsView(vm, _dialogs, Shortcuts);
        _browse = new BrowseView(vm, _dialogs) { SettingsPage = _settings, DownloadsPage = DownloadsPage, ItemMenu = ShowItemMenu, Voice = StartVoiceSearch };
        BrowseHost.Children.Add(_browse);
        _player = new PlayerOverlay(vm, ToggleFullscreen, LeavePlayer);
        PlayerHost.Children.Add(_player);
        _tvPlayer = new TvPlayer(vm, _player, LeavePlayer);
        PlayerHost.Children.Add(_tvPlayer);
        _tv = new TvView(vm, vm.ExitTvMode, Close, StartVoiceSearch) { SettingsPage = _settings, Playlists = i => PlaylistDialogs.Choose(vm, _dialogs, i), Marks = i => PlaylistDialogs.ChooseMark(vm, _dialogs, i), DropTitle = t => _browse.AskRemove(t, false) };
        _tvGate = new TvGate(vm);
        _avatars = new AvatarView(vm);
        foreach (var (view, z) in new (UIElement, int)[] { (_tv, 50), (_tvGate, 61) })
        {
            Grid.SetRowSpan(view, 2);
            Panel.SetZIndex(view, z);
            Root.Children.Add(view);
        }
        Grid.SetRow(_avatars, 1);
        Panel.SetZIndex(_avatars, 63);
        Root.Children.Add(_avatars);
        MainArea.Children.Add(_quiz = new QuizView(vm));
        // Sopra pagine e scelta del profilo, sotto la scelta dell'immagine che si apre da un dialogo.
        Grid.SetRow(_dialogs, 1);
        Panel.SetZIndex(_dialogs, 62);
        Root.Children.Add(_dialogs);
        var gate = new GateView(vm, _dialogs);
        Grid.SetRow(gate, 1);
        Panel.SetZIndex(gate, 60);
        Root.Children.Add(gate);
        // Sotto la barra del titolo: la finestra si può sempre chiudere.
        _serverDown = new ServerDownView(vm);
        Grid.SetRow(_serverDown, 1);
        Panel.SetZIndex(_serverDown, 70);
        Root.Children.Add(_serverDown);
        _vpnBlock = new VpnBlockView(vm);
        Grid.SetRow(_vpnBlock, 1);
        Panel.SetZIndex(_vpnBlock, 71);
        Root.Children.Add(_vpnBlock);

        // libVLC disegna direttamente nella finestra nativa: nessuna copia dei fotogrammi.
        Video.HandleReady += hwnd => _vm.Player.Player.Hwnd = hwnd;
        // Dopo che i comandi si sono disposti: il video va sotto il loro riquadro.
        _vm.Player.ScrubChanged += () => Dispatcher.BeginInvoke(PlaceVideo, DispatcherPriority.Loaded);

        vm.PropertyChanged += OnViewModelChanged;

        SourceInitialized += (_, _) => NativeMethods.ApplyWindowStyle(new WindowInteropHelper(this).Handle);
        Loaded += OnLoaded;
        Activated += (_, _) => _vm.RefreshOldLibrary();
        StateChanged += (_, _) => UpdateWindowStateVisuals();
        SizeChanged += (_, _) => { if (_vm.IsTvMode) FitTv(); };
        PreviewKeyDown += (_, e) => { if (HandleKey(e)) e.Handled = true; };
        Closing += OnClosing;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        CreateOverlay();
        if (_vm.Settings.WinMaximized) WindowState = WindowState.Maximized;
        UpdateWindowStateVisuals();

        // Controller: stessi comandi della tastiera, solo quando IPTVISION è in primo piano.
        _gamepad = new GamepadService(k => HandleKeyCore(k, ModifierKeys.None), () => IsActive);
        _gamepad.Start();

        await _vm.StartupAsync();
        if (!_vm.IsLoggedIn) _login.Start();
        else if (_vm.StartInTvMode) _vm.EnterTvMode();
    }

    // ======================= ViewModel → vista =======================

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsLoggedIn):
                if (_vm.IsLoggedIn) Focus();
                else
                {
                    if (_fullscreen) ToggleFullscreen();
                    _login.Start();
                }
                break;
            case nameof(MainViewModel.QualityAsk):
                if (_vm.QualityAsk is { } ask) PlaylistDialogs.ChooseQuality(_vm, _dialogs, ask);
                break;
            case nameof(MainViewModel.IsTvMode):
                SyncTvWindow();
                break;
            case nameof(MainViewModel.ShowTvLayer):
                if (!_vm.ShowTvLayer && _vm.IsTvMode) Focus();
                break;
            case nameof(MainViewModel.IsWatching):
                // I tasti vanno al lettore, non al riquadro da cui è partito.
                if (_vm.IsWatching) Keyboard.Focus(this);
                else if (_fullscreen && !_vm.IsTvMode) ToggleFullscreen();
                break;
            case nameof(MainViewModel.IsQuizOpen):
                if (!_vm.IsTvMode && !_vm.IsQuizOpen) Focus();
                break;
            case nameof(MainViewModel.IsProfilePickerOpen):
                if (!_vm.IsProfilePickerOpen || _vm.IsTvMode) Focus();
                break;
        }
    }

    // ======================= Overlay video =======================

    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WmMouseActivate = 0x21, MaNoActivate = 3;
    private const int WsExNoActivate = 0x08000000;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private Window? _overlay;
    private IntPtr _overlayHwnd;
    private Int32Rect _overlayBounds;

    /// <summary>
    /// Il video è una finestra nativa: WPF non può disegnarci sopra ("airspace").
    /// Banner, comandi e notifiche vivono quindi in una finestra trasparente di proprietà
    /// di quella principale, allineata al pixel sopra l'area video e mai attivabile
    /// (la tastiera resta sempre alla finestra principale).
    /// </summary>
    private void CreateOverlay()
    {
        OverlayHolder.Child = null;
        _overlay = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ShowActivated = false,
            ResizeMode = ResizeMode.NoResize,
            Focusable = false,
            Owner = this,
            DataContext = _vm,
            Content = OverlayRoot,
            FontFamily = FontFamily,
            Foreground = Foreground,
            Title = "",
        };
        NameScope.SetNameScope(_overlay, NameScope.GetNameScope(this));
        _overlayHwnd = new WindowInteropHelper(_overlay).EnsureHandle();
        SetWindowLong(_overlayHwnd, GwlExStyle, GetWindowLong(_overlayHwnd, GwlExStyle) | WsExNoActivate | WsExToolWindow);

        // Un clic sui comandi la attiverebbe, e i tasti (frecce, Spazio...) non arriverebbero più a nessuno.
        HwndSource.FromHwnd(_overlayHwnd).AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
        {
            if (msg != WmMouseActivate) return IntPtr.Zero;
            if (!IsActive) Dispatcher.BeginInvoke(Activate);
            handled = true;
            return MaNoActivate;
        });

        LocationChanged += (_, _) => UpdateOverlayBounds();
        SizeChanged += (_, _) => UpdateOverlayBounds();
        VideoHost.SizeChanged += (_, _) => UpdateOverlayBounds();
        VideoHost.IsVisibleChanged += (_, _) => UpdateOverlayBounds();
        LayoutUpdated += (_, _) => UpdateOverlayBounds();
        UpdateOverlayBounds();
    }

    /// <summary>Il video a tutto schermo, o dentro il riquadro dell'anteprima.</summary>
    private void PlaceVideo()
    {
        var box = _vm.IsTvMode ? _tvPlayer.Preview : _player.Preview;
        Still.Source = _vm.Player.Still;
        if (!_vm.Player.Previewing || _overlay == null || !box.IsDescendantOf(_overlay))
        {
            (Video.Width, Video.Height, Video.Margin) = (double.NaN, double.NaN, default);
            (Video.HorizontalAlignment, Video.VerticalAlignment) = (HorizontalAlignment.Stretch, VerticalAlignment.Stretch);
            return;
        }
        var r = box.TransformToAncestor(_overlay).TransformBounds(new Rect(box.RenderSize));
        (Video.Width, Video.Height, Video.Margin) = (r.Width, r.Height, new Thickness(r.X, r.Y, 0, 0));
        (Video.HorizontalAlignment, Video.VerticalAlignment) = (HorizontalAlignment.Left, VerticalAlignment.Top);
    }

    private void UpdateOverlayBounds()
    {
        if (_overlay == null) return;
        if (WindowState == WindowState.Minimized || !VideoHost.IsVisible || VideoHost.ActualWidth < 1)
        {
            if (_overlay.IsVisible) _overlay.Hide();
            return;
        }

        var tl = VideoHost.PointToScreen(new Point(0, 0));
        var br = VideoHost.PointToScreen(new Point(VideoHost.ActualWidth, VideoHost.ActualHeight));
        var r = new Int32Rect((int)Math.Round(tl.X), (int)Math.Round(tl.Y),
                              (int)Math.Round(br.X - tl.X), (int)Math.Round(br.Y - tl.Y));

        if (!_overlay.IsVisible)
        {
            _overlay.Show();
            _overlayBounds = Int32Rect.Empty;
        }
        if (r == _overlayBounds) return;
        _overlayBounds = r;
        // In pixel fisici: corretto con qualsiasi scala DPI e su più monitor.
        SetWindowPos(_overlayHwnd, IntPtr.Zero, r.X, r.Y, r.Width, r.Height, SwpNoZOrder | SwpNoActivate);
    }

    private void Overlay_MouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(OverlayRoot);
        if (Math.Abs(p.X - _lastMouse.X) < 2 && Math.Abs(p.Y - _lastMouse.Y) < 2) return;
        _lastMouse = p;
        if (_vm.IsTvMode) { OverlayRoot.Cursor = null; _tvPlayer.Point(); }
        else _player.Show();
    }

    private void Overlay_MouseLeave(object sender, MouseEventArgs e) => _player.Hide();

    /// <summary>I comandi gestiscono i propri clic: qui arrivano solo quelli sul video.</summary>
    private void Overlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_vm.IsTvMode) { _tvPlayer.Click(); return; }
        Keyboard.Focus(this);
        if (_player.HasPop) { _player.ClosePop(); return; }
        // Come su YouTube: il primo clic ha già messo in pausa, il secondo riprende e va a schermo intero.
        if (_vm.Player.IsActive) _player.TogglePlay();
        if (e.ClickCount == 2) ToggleFullscreen();
        _player.Show();
    }

    private void Overlay_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        _vm.ChangeVolume(e.Delta > 0 ? 5 : -5);
        if (!_vm.IsTvMode) _player.Show();
        _vm.ShowToast(_vm.IsMuted ? "Muto" : $"Volume {_vm.Volume}");
    }

    private void Overlay_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (HandleKey(e)) e.Handled = true;
    }

    /// <summary>La freccia indietro del player.</summary>
    private void LeavePlayer() => _vm.StopWatching();

    // ======================= Tastiera =======================

    private bool HandleKey(KeyEventArgs e) => HandleKeyCore(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers, e.IsRepeat);

    /// <summary>Tastiera, telecomando per PC e controller passano tutti da qui.</summary>
    private bool HandleKeyCore(Key key, ModifierKeys mods, bool repeat = false)
    {
        if (_vm.ShowVpnBlock) return _vpnBlock.Press(key, mods);
        if (!_vm.IsLoggedIn) return _dialogs.IsOpen && _dialogs.Press(key, false);
        var ctrl = mods.HasFlag(ModifierKeys.Control);

        if (_vm.ShowServerDown) return _serverDown.Press(key, mods);
        if (_vm.AvatarProfile != null)
        {
            if (_vm.IsTvMode) { if (!TooSoon(key, repeat)) _avatars.Press(key); return true; }
            if (key != Key.Escape) return false;
            _vm.CloseAvatars();
            return true;
        }

        if (_dialogs.IsOpen) return (!_vm.IsTvMode || !TooSoon(key, repeat)) && _dialogs.Press(key, _vm.IsTvMode);

        // "Chi guarda?": solo Esc; il resto va ai profili e al campo del PIN.
        if (_vm.IsProfilePickerOpen)
        {
            if (_vm.IsTvMode) { if (!TooSoon(key, repeat)) _tvGate.Press(key); return true; }
            if (key != Key.Escape) return false;
            _vm.BackFromProfiles();
            return true;
        }
        if (_vm.IsQuizOpen && !_vm.IsTvMode) return HandleQuizKey(key);

        if (ctrl && key == Key.T) { ToggleTvMode(); return true; }
        if (ctrl && key == Key.M) { StartVoiceSearch(); return true; }
        if (ctrl && key == Key.G && !_vm.ServerDown) { if (_vm.IsTvMode) { LeaveVideo(); _tv.Quiz(false); return true; } LeaveVideo(); _vm.OpenQuizCommand.Execute(null); return true; }
        if (_vm.IsTvMode) return !ctrl && HandleTvKey(key, repeat);

        // LB/RB del controller e tasti multimediali del telecomando.
        key = key switch
        {
            Key.F14 or Key.MediaPreviousTrack => Key.PageDown,
            Key.F15 or Key.MediaNextTrack => Key.PageUp,
            Key.BrowserBack => Key.Escape,
            Key.MediaPlayPause => Key.Space,
            _ => key,
        };

        if (ctrl)
        {
            Section? section = key switch
            {
                Key.D1 or Key.NumPad1 => Section.Live,
                Key.D2 or Key.NumPad2 => Section.Movies,
                Key.D3 or Key.NumPad3 => Section.Series,
                _ => null,
            };
            if (section is { } s) { LeaveVideo(); _vm.Go(s); return true; }
            if (key == Key.F) { LeaveVideo(); _browse.OpenSearch(); return true; }
            if (key == Key.R) { _vm.RefreshCommand.Execute(null); return true; }
        }
        return _vm.ShowBrowse ? HandleBrowseKey(key, mods) : HandlePlayerKey(key, mods);
    }

    /// <summary>Le sezioni si aprono anche mentre si guarda: prima si chiude il video.</summary>
    private void LeaveVideo()
    {
        if (_vm.IsWatching) _vm.StopWatching();
    }

    /// <summary>Pagine: frecce, Tab e Invio sono di WPF; qui solo Indietro e lo schermo intero.</summary>
    private bool HandleBrowseKey(Key key, ModifierKeys mods)
    {
        var typing = Keyboard.FocusedElement is TextBox or System.Windows.Controls.PasswordBox;
        switch (key)
        {
            case Key.Escape:
                if (_vm.Detail != null) _vm.CloseDetail();
                else if (_vm.SagaOpen != null) _vm.OpenSaga(MainViewModel.SagaBefore(_vm.SagaOpen));
                else if (_vm.IsSearchOpen && _vm.SearchText.Length > 0) _vm.SearchText = "";
                else if (_vm.IsSearchOpen || _vm.IsSettingsOpen || _vm.IsDownloadsOpen) _vm.GoBack();
                else if (_vm.IsCategoryOpen && (!_vm.IsSingleChannelList || _vm.IsFromCategories) && _vm.Section is Section.Live or Section.Movies or Section.Series) _vm.CloseCategoryCommand.Execute(null);
                else if (_vm.Section == Section.Jellyfin && _vm.JellyfinShelf != null) _vm.OpenJellyfinShelf(null);
                else if (_fullscreen) ToggleFullscreen();
                else return false;
                return true;
            // Il binding della ricerca ha un piccolo ritardo: applica subito il testo digitato.
            case Key.Enter when _browse.SearchBox?.IsKeyboardFocusWithin == true:
                _browse.SearchBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                return true;
            case Key.F or Key.F11 when !typing && mods == ModifierKeys.None:
                ToggleFullscreen();
                return true;
            default:
                return !typing && (Keyboard.FocusedElement == null || Keyboard.FocusedElement == this) && _browse.ScrollKey(key);
        }
    }

    private bool HandlePlayerKey(Key key, ModifierKeys mods)
    {
        if (mods != ModifierKeys.None && mods != ModifierKeys.Shift) return false;
        var vod = _vm.IsVod;
        if (!vod)
        {
            if (key is >= Key.D0 and <= Key.D9 && mods == ModifierKeys.None) { _vm.AppendDigit(key - Key.D0); return true; }
            if (key is >= Key.NumPad0 and <= Key.NumPad9) { _vm.AppendDigit(key - Key.NumPad0); return true; }
        }

        switch (key)
        {
            case Key.Escape:
                if (_player.HasPop) _player.ClosePop();
                else if (_fullscreen) ToggleFullscreen();
                else LeavePlayer();
                return true;
            case Key.F:
            case Key.F11:
                ToggleFullscreen();
                return true;

            // Come nel browser. TV: su/giù cambiano canale, sinistra apre l'elenco. Film ed episodi: sinistra/destra 10 secondi, su/giù un minuto.
            case Key.Up or Key.PageUp when !vod:
                _vm.NextChannelCommand.Execute(null);
                return true;
            case Key.Down or Key.PageDown when !vod:
                _vm.PreviousChannelCommand.Execute(null);
                return true;
            case Key.PageUp or Key.N when vod:
                _vm.NextEpisodeCommand.Execute(null);
                return true;
            case Key.PageDown when vod:
                _vm.PreviousEpisodeCommand.Execute(null);
                return true;
            case Key.Right when vod:
                _player.Skip(10);
                return true;
            case Key.Left when vod:
                _player.Skip(-10);
                return true;
            case Key.Home when vod:
                _vm.RestartCommand.Execute(null);
                _vm.ShowToast("Dall'inizio");
                return true;
            case Key.Up or Key.Down when vod:
                _player.Skip(key == Key.Up ? 60 : -60);
                return true;
            case Key.Left:
                _player.OpenList();
                return true;
            case Key.Right:
                _player.Show();
                return true;
            case Key.OemPlus or Key.Add:
                _vm.ChangeVolume(5);
                _vm.ShowToast($"Volume {_vm.Volume}");
                return true;
            case Key.OemMinus or Key.Subtract:
                _vm.ChangeVolume(-5);
                _vm.ShowToast($"Volume {_vm.Volume}");
                return true;

            case Key.M:
                _vm.ToggleMuteCommand.Execute(null);
                _vm.ShowToast(_vm.IsMuted ? "Muto" : $"Volume {_vm.Volume}");
                return true;
            case Key.L:
                _player.ToggleList();
                return true;
            case Key.I:
                _player.Toggle();
                return true;
            case Key.P when !vod:
                _vm.ToggleFavoriteCommand.Execute(null);
                return true;
            case Key.Back:
                _vm.LastChannelCommand.Execute(null);
                return true;
            case Key.R:
            case Key.F5:
                _vm.ReloadCommand.Execute(null);
                return true;
            case Key.S:
                LeavePlayer();
                return true;
            case Key.Space:
                _player.TogglePlay();
                return true;
            case Key.Enter:
                if (_vm.NumberEntry != null) _vm.CommitNumber();
                else _player.Show();
                return true;
            default:
                return false;
        }
    }

    // ======================= Modalità TV =======================

    private GamepadService? _gamepad;

    private void ToggleTvMode()
    {
        if (_vm.IsTvMode) _vm.ExitTvMode();
        else _vm.EnterTvMode();
    }

    /// <summary>Entrando/uscendo dalla modalità TV la finestra passa a schermo intero e viceversa.</summary>
    private void SyncTvWindow()
    {
        if (_vm.IsTvMode && !_fullscreen) ToggleFullscreen();
        else if (!_vm.IsTvMode && _fullscreen) ToggleFullscreen();
        if (_vm.IsTvMode) Focus();
        FitTv();
        _player.Visibility = _vm.IsTvMode ? Visibility.Collapsed : Visibility.Visible;
        _tvPlayer.Reset(_vm.IsTvMode);
        // In basso in modalità TV c'è la linea del tempo.
        PlayerToast.VerticalAlignment = _vm.IsTvMode ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        PlayerToast.Margin = _vm.IsTvMode ? new Thickness(0, 34, 0, 0) : new Thickness(0, 0, 0, 140);
    }

    /// <summary>Da lontano servono testi più grandi: attesa, notifiche e numero digitato crescono con lo schermo.</summary>
    private void FitTv()
    {
        if (_vm.IsTvMode && ActualWidth > 100) Tv.Fit(ActualWidth, ActualHeight);
        _dialogs.LayoutTransform = OverlayRoot.LayoutTransform = _vm.IsTvMode ? new ScaleTransform(.7 * Tv.Scale, .7 * Tv.Scale) : Transform.Identity;
    }

    private long _tvKeyAt;

    /// <summary>Tenendo premuto un tasto: un passo ogni 150 ms in verticale, ogni 100 ms in orizzontale; OK e Indietro una volta sola.</summary>
    private bool TooSoon(Key key, bool repeat)
    {
        var now = Environment.TickCount64;
        if (repeat && (key is Key.Enter or Key.Escape or Key.Apps || now - _tvKeyAt < (key is Key.Up or Key.Down ? 150 : 100))) return true;
        _tvKeyAt = now;
        return false;
    }

    /// <summary>Tasti in modalità TV: frecce, OK, Indietro e Menu vanno alla pagina o al player; il resto è volume e simili.</summary>
    private bool HandleTvKey(Key key, bool repeat)
    {
        var typing = Keyboard.FocusedElement is TextBox or System.Windows.Controls.PasswordBox;
        if (!typing && key is Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract)
        {
            _vm.ChangeVolume(key is Key.OemPlus or Key.Add ? 5 : -5);
            _vm.ShowToast($"Volume {_vm.Volume}");
            return true;
        }
        var arrow = key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Enter or Key.Escape or Key.Apps;
        if (arrow && TooSoon(key, repeat)) return true;
        if (!_vm.IsWatching) return _tv.Press(key);
        if (_tvPlayer.Press(key)) return true;
        return key is Key.M or Key.R or Key.F5 or Key.Home && HandlePlayerKey(key, ModifierKeys.None);
    }

    private void StartVoiceSearch()
    {
        TextBox box;
        if (_vm.IsTvMode)
        {
            LeaveVideo();
            _tv.OpenSearch();
            box = _tv.SearchBox!;
        }
        else
        {
            _browse.OpenSearch();
            box = _browse.SearchBox!;
        }
        box.Focus();
        Keyboard.Focus(box);
        box.SelectAll();
        // La dettatura di Windows scrive nella casella che ha il focus: la avvia dopo che il focus è arrivato.
        Dispatcher.BeginInvoke(VoiceTyping.Start, DispatcherPriority.Input);
        _vm.ShowToast("Parla ora: dettatura vocale di Windows");
    }

    // ======================= Elenchi =======================

    private void Downloads_Click(object sender, MouseButtonEventArgs e)
    {
        var dep = e.OriginalSource as DependencyObject;
        while (dep != null && dep != sender)
        {
            if (dep is System.Windows.Controls.Primitives.ButtonBase) return; // il cestino gestisce il proprio clic
            if (dep is ListBoxItem { DataContext: DownloadItem d }) { _vm.PlayDownload(d); return; }
            dep = dep is Visual ? VisualTreeHelper.GetParent(dep) : LogicalTreeHelper.GetParent(dep);
        }
    }

    private void Downloads_KeyDown(object sender, KeyEventArgs e)
    {
        if (DownloadList.SelectedItem is not DownloadItem d || e.Key is not (Key.Enter or Key.Delete)) return;
        e.Handled = true;
        if (e.Key == Key.Enter) _vm.PlayDownload(d);
        else _vm.DeleteDownloadCommand.Execute(d);
    }

    /// <summary>Tasto destro su un episodio: lo scarica.</summary>
    private void ShowItemMenu(object item, UIElement target)
    {
        if (item is not Episode ep) return;
        var mark = new MenuItem { Header = "Segna come…" };
        mark.Click += (_, _) => PlaylistDialogs.ChooseMark(_vm, _dialogs, ep);
        var menu = new ContextMenu { PlacementTarget = target, Items = { mark } };
        if (!Jellyfin.Is(ep.Key))
        {
            var existing = _vm.DownloadService.Get(ep.Key);
            var mi = new MenuItem { Header = existing == null ? "Scarica per guardare offline" : existing.IsDone ? "Scaricato · mostra i download" : "Tra i download · mostra" };
            mi.Click += (_, _) => { if (existing == null) _vm.Download(ep); else _vm.Go(Section.Downloads); };
            menu.Items.Add(mi);
        }
        menu.IsOpen = true;
    }

    // ---------- Cosa guardo? ----------

    /// <summary>Con le domande aperte: frecce tra le risposte, Invio sceglie, Esc chiude.</summary>
    private bool HandleQuizKey(Key key)
    {
        switch (key)
        {
            case Key.Escape:
            case Key.BrowserBack:
                _vm.CloseQuizCommand.Execute(null);
                return true;
            case Key.Up:
                (Keyboard.FocusedElement as UIElement)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
                return true;
            case Key.Down:
                (Keyboard.FocusedElement as UIElement)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                return true;
            case Key.Enter:
            case Key.Space:
            case Key.Tab:
                return false; // al pulsante con il focus
            default:
                return true; // le domande restano in primo piano: gli altri tasti non agiscono sotto
        }
    }

    // ======================= Finestra =======================

    private void ToggleFullscreen()
    {
        if (!_fullscreen)
        {
            _fullscreen = true;
            _stateBeforeFullscreen = WindowState;
            TitleRow.Height = new GridLength(0);
            TitleBar.Visibility = Visibility.Collapsed;
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            _fullscreen = false;
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = _stateBeforeFullscreen;
            TitleRow.Height = new GridLength(32);
            TitleBar.Visibility = Visibility.Visible;
            OverlayRoot.Cursor = null;
        }
        _player.SetFull(_fullscreen);
        UpdateWindowStateVisuals();
        Activate();
    }

    private void UpdateWindowStateVisuals()
    {
        // Una finestra senza bordo massimizzata sborda oltre lo schermo dello spessore del bordo di ridimensionamento.
        Root.Margin = WindowState == WindowState.Maximized && !_fullscreen
            ? SystemParameters.WindowResizeBorderThickness
            : new Thickness(0);
        MaxButton.Content = WindowState == WindowState.Maximized ? "" : "";
        MaxButton.ToolTip = WindowState == WindowState.Maximized ? "Ripristina" : "Ingrandisci";
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void RestorePlacement()
    {
        var s = _vm.Settings;
        if (s.WinWidth is not double w || s.WinHeight is not double h || s.WinLeft is not double l || s.WinTop is not double t) return;
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                              SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        // Se il monitor salvato non c'è più, resta centrata.
        if (!screen.IntersectsWith(new Rect(l + 40, t + 10, Math.Max(1, w - 80), 30))) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = l;
        Top = t;
        Width = Math.Max(MinWidth, w);
        Height = Math.Max(MinHeight, h);
    }

    private void SavePlacement()
    {
        var s = _vm.Settings;
        var r = WindowState == WindowState.Normal && !_fullscreen ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (!r.IsEmpty && r.Width > 0)
        {
            s.WinLeft = r.Left;
            s.WinTop = r.Top;
            s.WinWidth = r.Width;
            s.WinHeight = r.Height;
        }
        s.WinMaximized = _fullscreen ? _stateBeforeFullscreen == WindowState.Maximized : WindowState == WindowState.Maximized;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        SavePlacement();
        _gamepad?.Stop();
        _overlay?.Close();
        _vm.Dispose();
        Video.Dispose();
    }

    private static readonly (string Key, string Text)[] Shortcuts =
        [
            ("Ctrl+1 / 2 / 3", "Canali live · Film · Serie"),
            ("Ctrl+F", "Cerca"),
            ("Ctrl+M", "Cerca con la voce"),
            ("Ctrl+G", "Cosa guardo? Consigli"),
            ("Ctrl+R", "Aggiorna liste"),
            ("Esc", "Indietro"),
            ("Spazio · clic sul video", "Pausa e ripresa"),
            ("← / →", "Film: −/+ 10 secondi · TV: elenco dei canali / comandi"),
            ("↑ / ↓", "TV: cambia canale · Film: +/− 1 minuto"),
            ("0 – 9", "Vai al canale per numero"),
            ("PagSu / PagGiù", "Episodio successivo / precedente"),
            ("Home", "Film: ricomincia dall'inizio"),
            ("S", "Ferma e torna alle pagine"),
            ("Backspace", "Canale precedente"),
            ("L", "Elenco dei canali o degli episodi"),
            ("I", "Mostra o nasconde i comandi"),
            ("+ / − · rotella", "Volume"),
            ("P", "Canale preferito"),
            ("M", "Muto"),
            ("F · doppio clic", "Schermo intero"),
            ("R", "Ricarica"),
        ];
}
