using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IPTVISION.Models;
using IPTVISION.Services;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

/// <summary>I dialoghi sopra la pagina, uguali a Dialog e AlertDialog di PWA/web/src/components/ui.tsx: uno alla volta, Esc o un clic fuori li chiude.</summary>
internal sealed class DialogLayer : Grid
{
    private Action? _closed;
    private IInputElement? _back;

    public DialogLayer()
    {
        Background = Nx.B("#99000000");
        Visibility = Visibility.Collapsed;
        TextElement.SetFontFamily(this, Nx.Inter);
        TextElement.SetForeground(this, Nx.Text);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);
        MouseLeftButtonDown += (_, e) => { e.Handled = true; Close(); };
    }

    public bool IsOpen => Visibility == Visibility.Visible;

    public void Show(FrameworkElement body, double width, double radius = 12, double padding = 24, FrameworkElement? focus = null, Action? closed = null)
    {
        if (IsOpen) Close();
        _back = Keyboard.FocusedElement;
        _closed = closed;
        var scale = new ScaleTransform();
        var card = new Border
        {
            MaxWidth = width, Margin = new Thickness(24), Padding = new Thickness(padding), CornerRadius = new CornerRadius(radius), Background = Nx.Panel, VerticalAlignment = VerticalAlignment.Center,
            Child = body, RenderTransform = scale, RenderTransformOrigin = new Point(.5, .5),
        };
        card.MouseLeftButtonDown += (_, e) => e.Handled = true;
        Children.Clear();
        Children.Add(card);
        Visibility = Visibility.Visible;
        Nx.FadeIn(this, .15);
        Nx.Anim(scale, ScaleTransform.ScaleXProperty, .9, 1, .15);
        // L'anello del focus si posa mentre la scheda cresce: alla fine va rimesso al suo posto.
        Nx.Anim(scale, ScaleTransform.ScaleYProperty, .9, 1, .15, done: () => AdornerLayer.GetAdornerLayer(card)?.Update());
        Dispatcher.BeginInvoke(() => { if (focus != null) focus.Focus(); else body.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); }, DispatcherPriority.Input);
    }

    public void Close()
    {
        if (!IsOpen) return;
        Visibility = Visibility.Collapsed;
        Children.Clear();
        var closed = _closed;
        _closed = null;
        closed?.Invoke();
        if (_back is UIElement { IsVisible: true } b) Dispatcher.BeginInvoke(() => { if (!IsOpen) Keyboard.Focus(b); }, DispatcherPriority.Input);
    }

    /// <summary>Titolo, testo e due pulsanti di solo testo a destra.</summary>
    public void Alert(string title, string? text, string confirm, Brush color, Action onConfirm, string dismiss = "Indietro")
    {
        var no = Nx.TextButton(dismiss, Nx.Text2, Close);
        var buttons = Nx.Row(8, no, Nx.TextButton(confirm, color, () => { Close(); onConfirm(); }));
        (buttons.HorizontalAlignment, buttons.Margin) = (HorizontalAlignment.Right, new Thickness(0, 24, 0, 0));
        Show(Nx.Column(Nx.T(title, 24, line: 32, clamp: 0), text == null ? null : Nx.T(text, 14, color: Nx.Text2, line: 20, clamp: 0, margin: new Thickness(0, 16, 0, 0)), buttons), 360, focus: no);
    }

    /// <summary>Titolo e campi uno sotto l'altro.</summary>
    public void Form(string title, double radius, Action? closed, FrameworkElement? focus, params FrameworkElement?[] items)
    {
        var body = Nx.Column(Nx.T(title, 20, FontWeights.Bold, line: 24));
        foreach (var i in items.OfType<FrameworkElement>())
        {
            i.Margin = new Thickness(i.Margin.Left, i.Margin.Top + 14, i.Margin.Right, i.Margin.Bottom);
            body.Children.Add(i);
        }
        Show(body, 420, radius, 20, focus, closed);
    }

    /// <summary>Tasti con un dialogo aperto: Esc chiude; in modalità TV le frecce e OK muovono e premono.</summary>
    public bool Press(Key key, bool tv)
    {
        if (key is Key.Escape or Key.BrowserBack) { Close(); return true; }
        if (!tv) return false;
        // Aperto all'avvio, prima che la finestra prendesse il focus per sé.
        if (!IsKeyboardFocusWithin) return MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        var f = Keyboard.FocusedElement as UIElement;
        switch (key)
        {
            case Key.Up or Key.Down:
                f?.MoveFocus(new TraversalRequest(key == Key.Up ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
                return true;
            case Key.Left or Key.Right when f is not (TextBox or PasswordBox):
                f?.MoveFocus(new TraversalRequest(key == Key.Left ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
                return true;
            case Key.Enter when f is Tap t:
                t.Click();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Esegue una richiesta al server: se non riesce il motivo compare nel dialogo, che resta aperto.</summary>
    public async void Try(TextBlock error, Func<Task> run)
    {
        if (!IsEnabled) return;
        var at = Keyboard.FocusedElement;
        IsEnabled = false;
        error.Visibility = Visibility.Collapsed;
        try { await run(); }
        catch (ServerException ex) { error.Text = ex.Message; error.Visibility = Visibility.Visible; }
        finally { IsEnabled = true; if (IsOpen) Keyboard.Focus(at); }
    }

    public static TextBlock Error() => new() { FontSize = 14, Foreground = Nx.Danger, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
}

/// <summary>Il campo di Material 3 della PWA: l'etichetta sta dentro e sale sul bordo quando si scrive.</summary>
internal sealed class Field : Grid
{
    private readonly TextBox? _text;
    private readonly PasswordBox? _pass;
    private readonly Border _edge = new() { Height = 56, CornerRadius = new CornerRadius(4), Background = Nx.Panel, BorderBrush = Nx.B("#57FFD84D"), BorderThickness = new Thickness(1) };
    private readonly Border _tag;
    private readonly TextBlock _label;
    private readonly TextBlock? _hint;
    private readonly TranslateTransform _up = new();
    private readonly ScaleTransform _small = new();
    private bool _floating;

    public Action? Done { get; set; }
    public Action? Changed { get; set; }

    /// <param name="digits">Più di zero: solo cifre, al massimo queste.</param>
    public Field(string label, bool password = false, string? hint = null, int digits = 0)
    {
        _label = Nx.T(label, 16, color: Nx.Text2, line: 24);
        _tag = new Border
        {
            Padding = new Thickness(4, 0, 4, 0), Margin = new Thickness(14, 16, 14, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Child = _label,
            RenderTransformOrigin = new Point(0, .5), RenderTransform = new TransformGroup { Children = { _small, _up } },
        };
        Control box;
        if (password) box = _pass = new PasswordBox { MaxLength = digits };
        else box = _text = new TextBox { MaxLength = digits };
        box.Template = Plain(box.GetType());
        (box.Background, box.BorderThickness, box.Foreground, box.FontSize, box.FontFamily) = (Brushes.Transparent, new Thickness(0), Nx.Text, 16, Nx.Inter);
        (box.Margin, box.Height, box.VerticalContentAlignment, box.FocusVisualStyle) = (new Thickness(14, 0, 14, 0), 56, VerticalAlignment.Center, null);
        if (_text != null) _text.CaretBrush = Nx.Accent; else _pass!.CaretBrush = Nx.Accent;
        AutomationProperties.SetName(box, label);
        Box = box;
        Children.Add(_edge);
        if (hint != null)
        {
            _hint = Nx.T(hint, 16, color: Nx.Text3, margin: new Thickness(18, 0, 14, 0));
            (_hint.VerticalAlignment, _hint.IsHitTestVisible, _hint.Visibility) = (VerticalAlignment.Center, false, Visibility.Collapsed);
            Children.Add(_hint);
        }
        Children.Add(box);
        Children.Add(_tag);
        void Edit()
        {
            // Incollando possono arrivare anche lettere.
            if (digits > 0 && !Text.All(char.IsAsciiDigit)) { Text = new string(Text.Where(char.IsAsciiDigit).ToArray()); return; }
            Look();
            Changed?.Invoke();
        }
        if (_text != null) _text.TextChanged += (_, _) => Edit(); else _pass!.PasswordChanged += (_, _) => Edit();
        box.IsKeyboardFocusedChanged += (_, _) => Look();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter && Done != null) { e.Handled = true; Done(); } };
        MouseLeftButtonDown += (_, _) => box.Focus();
        Focusable = false;
    }

    public Control Box { get; }

    public string Text
    {
        get => _text?.Text ?? _pass!.Password;
        set { if (Text == value) return; if (_text != null) _text.Text = value; else _pass!.Password = value; }
    }

    private void Look()
    {
        var focus = Box.IsKeyboardFocused;
        var up = focus || Text.Length > 0;
        _edge.BorderBrush = focus ? Nx.Accent : Nx.B("#57FFD84D");
        _edge.BorderThickness = new Thickness(focus ? 2 : 1);
        _label.Foreground = focus ? Nx.Accent : Nx.Text2;
        _tag.Background = up ? Nx.Panel : null;
        if (_hint != null) _hint.Visibility = focus && Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (up == _floating) return;
        _floating = up;
        Nx.Anim(_up, TranslateTransform.YProperty, null, up ? -26 : 0, .15);
        Nx.Anim(_small, ScaleTransform.ScaleXProperty, null, up ? .75 : 1, .15);
        Nx.Anim(_small, ScaleTransform.ScaleYProperty, null, up ? .75 : 1, .15);
    }

    private static ControlTemplate Plain(Type type)
    {
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        host.SetValue(FocusableProperty, false);
        return new ControlTemplate(type) { VisualTree = host };
    }
}

/// <summary>"Copia dal telefono": il codice da inquadrare, dall'accesso e dalle impostazioni.</summary>
internal static class SetupDialog
{
    public static void Show(MainViewModel vm, DialogLayer dialogs)
    {
        var (error, help) = (DialogLayer.Error(), Nx.T(null, 14, color: Nx.Text2, line: 20, clamp: 0));
        void Receive(System.Text.Json.Nodes.JsonObject setup) => dialogs.Try(error, async () =>
        {
            var text = help.Text;
            help.Text = "Copio la configurazione…";
            try { await vm.ReceiveSetupAsync(setup, () => { dialogs.Close(); vm.ShowToast("Configurazione copiata dal telefono"); }); }
            finally { help.Text = text; }
        });
        SetupReceiver receiver;
        try { receiver = new SetupReceiver(o => dialogs.Dispatcher.BeginInvoke(() => Receive(o))); }
        catch (System.Net.Sockets.SocketException ex) { Log.Write("Copia dal telefono non disponibile", ex); vm.ShowToast("Rete non disponibile"); return; }
        var close = Nx.Action("Annulla", "arrow_back", false, dialogs.Close);
        help.Text = receiver.Url == null ? "Collega il PC alla rete di casa e riprova."
            : "Inquadra il codice con la fotocamera del telefono o del tablet Android dove D Vision è già configurata, sulla stessa rete Wi-Fi, e tocca «Copia da questo telefono». Se Windows lo chiede, consenti a D Vision l'accesso alla rete.";
        dialogs.Form("Copia dal telefono", 18, receiver.Dispose, close, help, receiver.Url is { } url ? Code(url) : null, receiver.Url is { } text ? Address(text) : null, error, close);
    }

    private static TextBlock Address(string url)
    {
        var t = Nx.T(url, 12, color: Nx.Text3, line: 16, clamp: 0);
        t.TextAlignment = TextAlignment.Center;
        return t;
    }

    private static Border Code(string url)
    {
        using var data = QRCoder.QRCodeGenerator.GenerateQrCode(url, QRCoder.QRCodeGenerator.ECCLevel.M);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new System.IO.MemoryStream(new QRCoder.PngByteQRCode(data).GetGraphic(8, drawQuietZones: false));
        image.EndInit();
        var code = new Border { Width = 220, Height = 220, Padding = new Thickness(14), CornerRadius = new CornerRadius(12), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Child = new Image { Source = image } };
        AutomationProperties.SetName(code, "Codice QR da inquadrare");
        return code;
    }
}

/// <summary>Nuovo profilo, modifica di quello in uso ed eliminazione degli altri: li usano la scelta del profilo e le impostazioni.</summary>
internal static class ProfileDialogs
{
    public static void Edit(MainViewModel vm, DialogLayer dialogs, ServerProfile? p)
    {
        var name = new Field("Nome") { Text = p?.Name ?? "" };
        var pin = new Field(p?.HasPin == true ? "Nuovo PIN (vuoto: resta quello di prima)" : "PIN (facoltativo, 4 cifre)", password: true, digits: 4);
        var error = DialogLayer.Error();
        void Send(string? value) => dialogs.Try(error, async () => { await vm.SaveProfileAsync(p, name.Text, value); dialogs.Close(); });
        void Save() => Send(pin.Text.Length > 0 ? pin.Text : null);
        pin.Done = Save;
        // L'immagine si salva subito: qui sotto si vede quella nuova.
        var face = new Grid();
        void Face()
        {
            face.Children.Clear();
            if (p == null || vm.Profiles.FirstOrDefault(x => x.Id == p.Id) is not { } live) return;
            var pencil = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = Nx.Text, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -8, -8), Child = new Glyph("edit", 18, Nx.OnAccent) { HorizontalAlignment = HorizontalAlignment.Center } };
            face.Children.Add(new Tap(() => vm.PickAvatarCommand.Execute(live), "Cambia immagine") { HorizontalAlignment = HorizontalAlignment.Center, Child = new Grid { Children = { BrowseView.Avatar(vm, live, 96), pencil } } });
        }
        Face();
        void OnVm(object? s, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(MainViewModel.Profiles)) Face(); }
        vm.PropertyChanged += OnVm;
        dialogs.Form(p == null ? "Nuovo profilo" : "Modifica profilo", 12, () => vm.PropertyChanged -= OnVm, p == null ? name.Box : null, p == null ? null : face, name, pin, error,
            Nx.Action("Salva", null, true, Save), p?.HasPin == true ? Nx.TextButton("Togli il PIN", Nx.Danger, () => Send("")) : null);
    }

    public static void Remove(MainViewModel vm, DialogLayer dialogs, ServerProfile p)
    {
        if (!p.HasPin)
        {
            dialogs.Alert($"Eliminare il profilo \"{p.Name}\"?", "Vanno via anche i suoi preferiti, Continua a guardare e La mia lista.", "Elimina", Nx.Danger, async () =>
            {
                try { await vm.DeleteProfileAsync(p, ""); } catch (ServerException ex) { vm.ShowToast(ex.Message); }
            });
            return;
        }
        var len = p.PinLength > 0 ? p.PinLength : 4;
        var pin = new Field("PIN", password: true, digits: len);
        var error = DialogLayer.Error();
        void Send()
        {
            if (pin.Text.Length == 0) return;
            dialogs.Try(error, async () =>
            {
                var value = pin.Text;
                pin.Text = "";
                await vm.DeleteProfileAsync(p, value);
                dialogs.Close();
            });
        }
        // Come alla scelta del profilo: all'ultima cifra parte da solo.
        pin.Changed = () => { if (pin.Text.Length == len) Send(); };
        pin.Done = Send;
        dialogs.Form($"Elimina {p.Name}", 12, null, pin.Box, pin, error);
    }
}

/// <summary>Le playlist: in quali va un titolo (tenendo premuto il + di "La mia lista") o un canale, quella da rinominare o eliminare, "Segna come" e la qualità con cui partire.</summary>
internal static class PlaylistDialogs
{
    private const int MaxName = 40;

    /// <param name="item">Un film, una serie o un canale.</param>
    public static void Choose(MainViewModel vm, DialogLayer dialogs, object item)
    {
        var channel = item as Channel;
        if (item is ArtworkItem { OnJellyfin: true } || !vm.CanUsePlaylists(any: channel != null)) return;
        var list = new StackPanel();
        var name = new Field("Nuova playlist", hint: channel != null ? "Per esempio: Calcio, Notizie…" : "Per esempio: Marvel, Horror…");
        ((TextBox)name.Box).MaxLength = MaxName;
        void Fill()
        {
            list.Children.Clear();
            foreach (var (id, label) in vm.PlaylistsFor(item))
            {
                Glyph Mark() => vm.InPlaylist(id, item) ? new Glyph("check_circle", 22, Nx.Accent) : new Glyph("add", 22, Nx.Text2);
                var mark = new Border { Child = Mark(), Margin = new Thickness(0, 0, 12, 0) };
                var text = Nx.T(label, 15);
                text.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(mark, Dock.Left);
                var pick = new Tap(() => { vm.TogglePlaylist(id, item); mark.Child = Mark(); }, label) { Height = 46, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 0, 14, 0), Normal = Nx.Surface, Hover = Nx.SurfaceHover, Child = new DockPanel { Children = { mark, text } } };
                var edit = new Tap(() => Edit(vm, dialogs, id, () => Choose(vm, dialogs, item)), "Modifica playlist " + label) { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Margin = new Thickness(6, 0, 0, 0), Hover = Nx.Glass, ToolTip = "Modifica playlist", Child = new Glyph("edit", 20, Nx.Text2) { HorizontalAlignment = HorizontalAlignment.Center } };
                // Prima la riga, poi la matita: è anche l'ordine di Tab e del telecomando.
                Grid.SetColumn(edit, 1);
                list.Children.Add(new Grid { Margin = new Thickness(0, 0, 0, 6), ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } }, Children = { pick, edit } });
            }
        }
        void Make() { vm.AddToPlaylist(name.Text, item); name.Text = ""; Fill(); }
        Fill();
        name.Done = Make;
        dialogs.Form("Aggiungi a una playlist", 12, null, vm.PlaylistsFor(item).Count == 0 ? name.Box : null, Nx.T(channel?.Name ?? ((ArtworkItem)item).ItemName, 14, color: Nx.Text2, line: 20, clamp: 2),
            new ScrollViewer { MaxHeight = 280, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = list }, name, Nx.Action("Crea e aggiungi", "add", true, Make), Nx.TextButton("Fatto", Nx.Text2, dialogs.Close));
    }

    /// <summary>La qualità con cui far partire un canale, un film o un episodio: chiudendo senza scegliere non parte niente.</summary>
    public static void ChooseQuality(MainViewModel vm, DialogLayer dialogs, MainViewModel.QualityQuestion ask)
    {
        var list = new StackPanel();
        foreach (var (quality, label) in ask.Choices.Prepend((MainViewModel.AutoQuality, "Automatica")))
        {
            var lines = Nx.Column(Nx.T(label, 15, FontWeights.Medium), quality == MainViewModel.AutoQuality ? Nx.T("La sceglie dalla velocità della connessione", 12, color: Nx.Text2) : null);
            lines.VerticalAlignment = VerticalAlignment.Center;
            list.Children.Add(new Tap(() => { dialogs.Close(); vm.ChooseQuality(ask, quality); }, label) { MinHeight = 46, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(14, 6, 14, 6), Normal = Nx.Surface, Hover = Nx.SurfaceHover, Child = lines });
        }
        dialogs.Form("Scegli la qualità", 12, () => { if (ReferenceEquals(vm.QualityAsk, ask)) vm.QualityAsk = null; }, (FrameworkElement)list.Children[0], Nx.T(ask.Name, 14, color: Nx.Text2, line: 20, clamp: 2), list, Nx.TextButton("Annulla", Nx.Text2, dialogs.Close));
    }

    /// <summary>L'icona dello stato di un titolo; "Da vedere" si vede già dalla spunta di "La mia lista".</summary>
    public static string MarkIcon(MainViewModel.Mark m) => m switch { MainViewModel.Mark.Seen => "check_circle", MainViewModel.Mark.Again => "event_repeat", _ => "checklist" };

    /// <summary>Visto, da vedere o da rivedere.</summary>
    /// <param name="item">Un film, una serie o un episodio.</param>
    public static void ChooseMark(MainViewModel vm, DialogLayer dialogs, ArtworkItem item)
    {
        var ep = item as Episode;
        var jellyfin = ep != null ? Jellyfin.Is(ep.Key) : item.OnJellyfin;
        var list = new StackPanel();
        List<(MainViewModel.Mark Mark, string Icon, string Label, string About)> all =
        [
            (MainViewModel.Mark.Seen, "check_circle", "Visto", ep != null ? "Come se lo avessi guardato fino alla fine" : item is Movie ? "Esce da La mia lista e da Continua a guardare" : "Tutti gli episodi, fino all'ultimo uscito"),
            (MainViewModel.Mark.ToSee, "bookmark", "Da vedere", ep != null ? "Da capo, con la serie in La mia lista" : "Va in La mia lista"),
        ];
        // Jellyfin non ha "Da rivedere".
        if (!jellyfin) all.Add((MainViewModel.Mark.Again, "event_repeat", "Da rivedere", ep != null ? "Resta segnato nell'elenco degli episodi" : "Ha la sua riga in Il mio D Vision"));
        List<Action> draw = [];
        Tap? first = null;
        foreach (var (mark, icon, label, about) in all)
        {
            var pic = new Border { Margin = new Thickness(0, 0, 14, 0) };
            var text = Nx.T(label, 15, FontWeights.Medium);
            var lines = Nx.Column(text, Nx.T(about, 12, color: Nx.Text2));
            lines.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(pic, Dock.Left);
            var row = new Tap(() => { vm.ToggleMark(item, mark); draw.ForEach(d => d()); }, label) { MinHeight = 56, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(14, 6, 14, 6), Normal = Nx.Surface, Hover = Nx.SurfaceHover, Child = new DockPanel { Children = { pic, lines } } };
            draw.Add(() =>
            {
                var on = vm.MarkOf(item) == mark;
                pic.Child = new Glyph(icon, 24, on ? Nx.Accent : Nx.Text2);
                text.Foreground = on ? Nx.Accent : Nx.Text;
                System.Windows.Automation.AutomationProperties.SetItemStatus(row, on ? "Attivo" : "Non attivo");
            });
            first ??= row;
            list.Children.Add(row);
        }
        draw.ForEach(d => d());
        dialogs.Form("Segna come", 12, null, first, Nx.T(ep != null ? $"{ep.Label} · {ep.DisplayTitle}" : item.ItemName, 14, color: Nx.Text2, line: 20, clamp: 2), list,
            ep == null && !jellyfin ? Nx.Action("Scegli una playlist", "playlist_add", false, () => { dialogs.Close(); Choose(vm, dialogs, item); }) : null, Nx.TextButton("Fatto", Nx.Text2, dialogs.Close));
    }

    /// <param name="then">Dopo aver salvato o eliminato: si torna alla scelta da cui si era partiti.</param>
    public static void Edit(MainViewModel vm, DialogLayer dialogs, string id, Action? then = null)
    {
        if (vm.Playlists.FirstOrDefault(p => p.Id == id).Name is not { } old) return;
        var name = new Field("Nome") { Text = old };
        ((TextBox)name.Box).MaxLength = MaxName;
        void Save()
        {
            if (!vm.RenamePlaylist(id, name.Text)) return;
            dialogs.Close();
            then?.Invoke();
        }
        name.Done = Save;
        dialogs.Form("Modifica playlist", 12, null, name.Box, name, Nx.Action("Salva", null, true, Save),
            Nx.TextButton("Elimina playlist", Nx.Danger, () => dialogs.Alert($"Eliminare {old}?", "Canali, film e serie restano al loro posto: va via solo la playlist.", "Elimina", Nx.Danger, () => { vm.DeletePlaylist(id); then?.Invoke(); })));
    }
}
