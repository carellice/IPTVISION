using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

/// <summary>L'accesso, uguale a Login.tsx (account IPTV) e Gate.tsx (server di casa) della PWA; su Windows si passa dall'uno all'altro.</summary>
internal sealed class LoginView : Grid
{
    private readonly MainViewModel _vm;
    private readonly DialogLayer _dialogs;
    private readonly TextBlock _subtitle = Nx.T(null, 14, color: Nx.Text2, line: 20), _foot = Nx.T(null, 12, color: Nx.Text3, line: 16, clamp: 0);
    private readonly TextBlock _error = Nx.T(null, 14, color: Nx.Danger, line: 20, clamp: 0);
    private readonly StackPanel _saved = new(), _go = new(), _links = new();
    private readonly Field _alias = new("Nome della lista (facoltativo)", hint: "Per esempio: Casa, Sport…"), _server = new("Server o link M3U", hint: "http://server:porta oppure il link M3U"), _user = new("Nome utente"),
        _address = new("Indirizzo del server di casa", hint: "http://192.168.1.10:8765"), _homeUser = new("Nome utente"),
        _pass = new("Password", password: true), _repeat = new("Ripeti la password", password: true), _invite = new("Codice invito (se il server lo chiede)");
    private string? _mismatch;

    public LoginView(MainViewModel vm, DialogLayer dialogs)
    {
        (_vm, _dialogs) = (vm, dialogs);
        TextElement.SetFontFamily(this, Nx.Inter);
        TextElement.SetForeground(this, Nx.Text);
        SizeChanged += (_, _) => Background = GateView.Golden(ActualWidth, ActualHeight);
        var logo = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(12), Background = new ImageBrush(new BitmapImage(new Uri("pack://application:,,,/Assets/logo.png"))) };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        var head = Nx.Row(14, logo, Nx.Column(Nx.T("D Vision", 28, FontWeights.Bold, line: 36), _subtitle));
        head.Margin = new Thickness(0, 0, 0, 20);
        var form = Nx.Column(head, _saved);
        foreach (var f in new[] { _alias, _server, _address, _user, _homeUser, _pass, _repeat, _invite })
        {
            f.Margin = new Thickness(0, 14, 0, 0);
            f.Done = Go;
            form.Children.Add(f);
        }
        foreach (var e in new FrameworkElement[] { _error, _go, _links, _foot }) { e.Margin = new Thickness(0, 14, 0, 0); form.Children.Add(e); }
        Children.Add(new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
            Content = new Border { Width = 450, Margin = new Thickness(0, 40, 0, 40), Padding = new Thickness(48), CornerRadius = new CornerRadius(8), Background = Nx.B("#B3000000"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Child = form },
        });
        Pull();
        _alias.Changed = () => _vm.LoginAlias = _alias.Text;
        _server.Changed = () => _vm.LoginServer = _server.Text;
        _user.Changed = () => _vm.LoginUsername = _user.Text;
        _address.Changed = () => _vm.ServerAddress = _address.Text;
        _homeUser.Changed = () => _vm.ServerUser = _homeUser.Text;
        _invite.Changed = () => _vm.ServerInvite = _invite.Text;
        Build();
        vm.PropertyChanged += OnVm;
    }

    private void OnVm(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.LoginAlias) or nameof(MainViewModel.LoginServer) or nameof(MainViewModel.LoginUsername) or nameof(MainViewModel.ServerAddress) or nameof(MainViewModel.ServerUser) or nameof(MainViewModel.ServerInvite): Pull(); break;
            case nameof(MainViewModel.IsServerLogin) or nameof(MainViewModel.ServerRegister) or nameof(MainViewModel.IsHomeServer) or nameof(MainViewModel.HasSavedLists) or nameof(MainViewModel.IsAddingList)
                or nameof(MainViewModel.IsBusy) or nameof(MainViewModel.BusyText) or nameof(MainViewModel.ServerBusy) or nameof(MainViewModel.LoginError) or nameof(MainViewModel.ServerError): Build(); break;
        }
    }

    /// <summary>I valori del modello nei campi; Field ignora quelli uguali, quindi scrivere non rimbalza.</summary>
    private void Pull()
    {
        (_alias.Text, _server.Text, _user.Text) = (_vm.LoginAlias, _vm.LoginServer, _vm.LoginUsername);
        (_address.Text, _homeUser.Text, _invite.Text) = (_vm.ServerAddress, _vm.ServerUser, _vm.ServerInvite);
    }

    private void Build()
    {
        // Già collegati al server si può solo aggiungere un account IPTV.
        var home = _vm.IsServerLogin && !_vm.IsHomeServer;
        var register = home && _vm.ServerRegister;
        var busy = _vm.IsBusy || _vm.ServerBusy;
        static void On(UIElement e, bool on) => e.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

        _subtitle.Text = register ? "Crea il tuo account sul server di casa" : home ? "Accedi al server di casa" : "Accedi al tuo account Xtream Codes";
        foreach (var f in new[] { _alias, _server, _user }) On(f, !home);
        foreach (var f in new[] { _address, _homeUser }) On(f, home);
        foreach (var f in new[] { _repeat, _invite }) On(f, register);

        _saved.Children.Clear();
        if (!home && _vm.HasSavedLists && !_vm.IsAddingList)
        {
            _saved.Children.Add(Nx.T("Liste salvate", 14, color: Nx.Text2));
            foreach (var l in _vm.SavedLists) { var b = Nx.Action(l.Alias, "login", false, () => { if (!busy) _vm.UseListCommand.Execute(l); }); b.Margin = new Thickness(0, 14, 0, 0); _saved.Children.Add(b); }
            _saved.Children.Add(Nx.T("Oppure aggiungi una lista", 14, color: Nx.Text2, margin: new Thickness(0, 20, 0, 0)));
        }

        _error.Text = _mismatch ?? (home ? _vm.ServerError : _vm.LoginError) ?? "";
        On(_error, _error.Text.Length > 0);

        _go.Children.Clear();
        _links.Children.Clear();
        if (busy)
        {
            var wait = Nx.Row(14, new ContentControl { Style = (Style)Application.Current.FindResource("Spinner") }, Nx.T(register ? "Creo l’account…" : _vm.IsBusy && _vm.BusyText is { Length: > 0 } t ? t : "Accesso in corso…", 14, color: Nx.Text2));
            ((FrameworkElement)wait.Children[1]).VerticalAlignment = VerticalAlignment.Center;
            wait.HorizontalAlignment = HorizontalAlignment.Center;
            _go.Children.Add(wait);
        }
        else
        {
            _go.Children.Add(Nx.Action(register ? "Crea account" : "Accedi", "login", true, Go));
            if (_vm.IsAddingList) Link(Nx.Action("Annulla", "arrow_back", false, () => _vm.CancelAddListCommand.Execute(null)));
            if (home) Link(Nx.TextButton(register ? "Ho già un account" : "Non hai un account? Creane uno", Nx.Accent, () => { _mismatch = null; _vm.ServerError = null; _vm.ServerRegister = !_vm.ServerRegister; }));
            if (!_vm.IsAddingList) Link(Nx.Action("Copia dal telefono", "qr_code", false, () => SetupDialog.Show(_vm, _dialogs)));
            if (!_vm.IsHomeServer) Link(Nx.TextButton(home ? "Usa un account Xtream Codes" : "Usa il server di casa", Nx.Accent, () => { _mismatch = null; _vm.ToggleServerLoginCommand.Execute(null); Start(); }));
        }
        On(_links, _links.Children.Count > 0);
        _foot.Text = home
            ? "Ogni persona di casa ha il suo account: preferiti, Continua a guardare e account IPTV restano separati. D Vision è solo un lettore e non contiene canali."
            : "Se incolli il link M3U completo, nome utente e password si compilano da soli. D Vision è solo un lettore e non contiene canali.";

        void Link(Tap b) => _links.Children.Add(b);
    }

    private async void Go()
    {
        if (_vm.IsBusy || _vm.ServerBusy) return;
        var home = _vm.IsServerLogin && !_vm.IsHomeServer;
        _mismatch = home && _vm.ServerRegister && _pass.Text != _repeat.Text ? "Le due password non coincidono." : null;
        if (_mismatch != null) { Build(); return; }
        if (home) await _vm.ConnectServerAsync(_pass.Text);
        else await _vm.LoginAsync(_pass.Text);
        if (_vm.IsLoggedIn) _pass.Text = _repeat.Text = "";
    }

    /// <summary>Il fuoco sul primo campo da riempire.</summary>
    public void Start() => Dispatcher.BeginInvoke(() =>
    {
        Field[] fields = _vm.IsServerLogin && !_vm.IsHomeServer ? [_address, _homeUser, _pass] : [_server, _user, _pass];
        (fields.FirstOrDefault(f => f.Text.Length == 0) ?? _pass).Box.Focus();
    }, DispatcherPriority.Input);
}
