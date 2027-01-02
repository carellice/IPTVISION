using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using IPTVISION.Services;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

/// <summary>
/// Le impostazioni, uguali a PWA/web/src/screens/Settings.tsx, più quello che c'è solo su Windows (modalità TV, decodifica, buffer, aggiornamenti, scorciatoie).
/// La modalità TV mostra la stessa pagina.
/// </summary>
internal sealed class SettingsView : Grid
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private readonly MainViewModel _vm;
    private readonly DialogLayer _dialogs;
    private readonly StackPanel _account = new(), _lists = new(), _server = new(), _devices = new(), _profiles = new(), _access = new(), _tmdb = new(), _jellyfin = new(), _update = new(), _buffer = new();
    private readonly Dictionary<string, Action> _switches = [];

    public SettingsView(MainViewModel vm, DialogLayer dialogs, IEnumerable<(string Key, string Text)> shortcuts)
    {
        (_vm, _dialogs) = (vm, dialogs);
        TextElement.SetFontFamily(this, Nx.Inter);
        TextElement.SetForeground(this, Nx.Text);
        TextElement.SetFontSize(this, 16);
        var page = new StackPanel { MaxWidth = 760, Margin = new Thickness(24, 16, 24, 24) };
        page.Children.Add(Nx.T("Impostazioni", 24, FontWeights.Medium, line: 31));
        page.Children.Add(Group("Account e server", _account, _lists, _server, _devices, _profiles, _access, _tmdb, _jellyfin));
        page.Children.Add(Group("Opzioni", Options()));
        page.Children.Add(Group("App", App(shortcuts)));
        page.Children.Add(Nx.T("D Vision è solo un lettore e non contiene canali. Va usato con un servizio IPTV a cui si ha diritto di accedere.", 12, color: Nx.Text3, line: 24, clamp: 0, margin: new Thickness(0, 8, 0, 0)));
        Children.Add(new SmoothScroll { Content = page });

        Account(); Server(); Profiles(); Tmdb(); OwnJellyfin(); Update(); Buffer();
        vm.PropertyChanged += OnVm;
        // Aprendo la pagina: dispositivi e liste di adesso.
        IsVisibleChanged += (_, _) => { if (IsVisible) _ = vm.LoadDevicesAsync(); };
    }

    private void OnVm(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.HasSavedLists): Account(); break;
            case nameof(MainViewModel.IsHomeServer) or nameof(MainViewModel.ServerStatus): Server(); Profiles(); if (e.PropertyName == nameof(MainViewModel.IsHomeServer)) OwnJellyfin(); break;
            case nameof(MainViewModel.Devices): Devices(); break;
            case nameof(MainViewModel.Profiles) or nameof(MainViewModel.CurrentProfileId): Profiles(); break;
            case nameof(MainViewModel.HasOwnTmdb): Tmdb(); break;
            case nameof(MainViewModel.Jellyfin): OwnJellyfin(); break;
            case nameof(MainViewModel.UpdateStatus) or nameof(MainViewModel.UpdateNotes) or nameof(MainViewModel.HasUpdate) or nameof(MainViewModel.IsDownloadingUpdate): Update(); break;
            case nameof(MainViewModel.NetworkCachingMs): Buffer(); break;
            case { } name when _switches.TryGetValue(name, out var look): look(); break;
        }
    }

    // ---------- Pezzi ----------

    /// <summary>Una sezione a fisarmonica, chiusa all'inizio.</summary>
    private static StackPanel Group(string title, params UIElement[] items)
    {
        var body = Nx.Column(items);
        (body.Margin, body.Visibility) = (new Thickness(4, 4, 4, 8), Visibility.Collapsed);
        var arrow = new Glyph("keyboard_arrow_down", 24, Nx.Text2) { HorizontalAlignment = HorizontalAlignment.Right };
        Tap head = null!;
        head = new Tap(() =>
        {
            var open = body.Visibility != Visibility.Visible;
            body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            arrow.Icon = open ? "keyboard_arrow_up" : "keyboard_arrow_down";
            AutomationProperties.SetItemStatus(head, open ? "aperta" : "chiusa");
        }, title) { Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 10, 0, 0), CornerRadius = new CornerRadius(12), Normal = Nx.Surface, Hover = Nx.SurfaceHover, Child = new Grid { Children = { Nx.T(title, 19, FontWeights.SemiBold), arrow } } };
        return Nx.Column(head, body);
    }

    /// <summary>Riscrive un pezzo della pagina; se il fuoco era lì dentro ci resta (serve al telecomando).</summary>
    private static void Fill(StackPanel p, Action build)
    {
        var focus = p.IsKeyboardFocusWithin;
        p.Children.Clear();
        build();
        if (focus) p.Dispatcher.BeginInvoke(() => p.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)));
    }

    private static TextBlock Sub(string title) => Nx.T(title.ToUpper(It), 12, FontWeights.Bold, Nx.Text3, 24, margin: new Thickness(0, 12, 0, 6));

    private static TextBlock Text(string text) => Nx.T(text, 13, color: Nx.Text2, line: 20, clamp: 0, margin: new Thickness(0, 4, 0, 4));

    private static Grid Info(string label, string value)
    {
        var v = Nx.T(value, line: 24, margin: new Thickness(160, 0, 0, 0));
        v.ToolTip = value;
        return new Grid { Margin = new Thickness(0, 6, 0, 6), Children = { Nx.T(label, color: Nx.Text2, line: 24), v } };
    }

    private static WrapPanel Row(params Tap?[] items)
    {
        var p = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var i in items.OfType<Tap>()) { i.Margin = new Thickness(0, 0, 10, 10); p.Children.Add(i); }
        return p;
    }

    /// <summary>Una scheda di un elenco: titolo, riga sotto e pulsanti di testo a destra.</summary>
    private static Border Card(FrameworkElement? face, string title, string subtitle, params Tap?[] buttons)
    {
        var d = new DockPanel();
        foreach (var b in buttons.OfType<Tap>().Reverse()) { DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); }
        if (face != null) { face.Margin = new Thickness(0, 0, 12, 0); d.Children.Add(face); }
        var text = Nx.Column(Nx.T(title, 15, line: 24), Nx.T(subtitle, 12, color: Nx.Text3, line: 24));
        text.VerticalAlignment = VerticalAlignment.Center;
        d.Children.Add(text);
        return new Border { Background = Nx.Surface, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 3, 0, 3), Child = d };
    }

    private Tap Toggle(string property, string title, string? subtitle, Func<bool> get, Action<bool> set)
    {
        var knob = new Border { Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        var track = new Border { Width = 52, Height = 32, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(2), Child = knob };
        DockPanel.SetDock(track, Dock.Right);
        var text = Nx.Column(Nx.T(title, 15, line: 24), subtitle == null ? null : Nx.T(subtitle, 12, color: Nx.Text3, line: 24, clamp: 0));
        (text.VerticalAlignment, text.Margin) = (VerticalAlignment.Center, new Thickness(0, 0, 10, 0));
        var t = new Tap(() => set(!get()), title) { Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 3, 0, 3), CornerRadius = new CornerRadius(12), Normal = Nx.Surface, Hover = Nx.SurfaceHover, Child = new DockPanel { Children = { track, text } } };
        void Look()
        {
            var on = get();
            (track.Background, track.BorderBrush, knob.Background) = (on ? Nx.Accent : Nx.SurfaceHover, on ? Nx.Accent : Nx.B("#57FFD84D"), on ? Nx.OnAccent : Nx.Text2);
            (knob.Width, knob.Height, knob.CornerRadius) = (on ? 24 : 16, on ? 24 : 16, new CornerRadius(on ? 12 : 8));
            knob.Margin = new Thickness(on ? 22 : 6, 0, 0, 0);
            AutomationProperties.SetItemStatus(t, on ? "attivo" : "disattivo");
        }
        Look();
        _switches[property] = Look;
        return t;
    }

    // ---------- Account e server ----------

    private void Account()
    {
        Fill(_account, () =>
        {
            var (server, user, expiry) = _vm.ActiveAccount;
            foreach (var e in new UIElement[] { Sub("Account IPTV"), Info("Server", server), Info("Utente", user), Info("Scadenza", expiry) }) _account.Children.Add(e);
        });
        Fill(_lists, () =>
        {
            _lists.Children.Add(Sub("Liste IPTV"));
            foreach (var l in _vm.SavedLists)
                _lists.Children.Add(Card(null, l.Alias + (l.IsActive ? " · in uso" : ""), l.Detail,
                    l.IsActive ? null : Nx.TextButton("Usa", Nx.Accent, () => _vm.UseListCommand.Execute(l)),
                    Nx.TextButton("Rimuovi", Nx.Danger, () => _dialogs.Alert($"Rimuovere la lista \"{l.Alias}\"?", null, "Rimuovi", Nx.Danger, () => _vm.RemoveListCommand.Execute(l)))));
            _lists.Children.Add(Row(Nx.Action("Aggiungi lista", "list", false, () => _vm.AddListCommand.Execute(null))));
            _lists.Children.Add(Row(Nx.Action("Copia dal telefono", "qr_code", false, () => SetupDialog.Show(_vm, _dialogs))));
            _lists.Children.Add(Row(Nx.Action("Esci dall'account IPTV", "logout", false, () => _vm.LogoutXtreamCommand.Execute(null))));
        });
    }

    private void Server()
    {
        Fill(_server, () =>
        {
            _server.Children.Add(Sub("Server di casa"));
            if (!_vm.IsHomeServer)
            {
                _server.Children.Add(Text("Spento: il programma si collega direttamente al provider IPTV. Collegato a D Vision su CasaOS, liste, preferiti e Continua a guardare passano dal server di casa."));
                _server.Children.Add(Row(Nx.Action("Collega il server", "login", false, () => Connect(false))));
                return;
            }
            _server.Children.Add(Info("Accesso", _vm.Settings.Username ?? ""));
            if (_vm.ServerStatus is { } problem) _server.Children.Add(Nx.T(problem, 14, color: Nx.Danger, clamp: 0, margin: new Thickness(0, 4, 0, 4)));
            _server.Children.Add(Text($"Per guardare dalle app D Vision di Android o Windows passando da questo server, apri nelle loro impostazioni \"Server di casa\" e scrivi {_vm.HomeServerUrl} (oppure l'indirizzo IP del server con la porta), poi accedi con questo stesso account."));
        });
        Fill(_access, () =>
        {
            if (!_vm.IsHomeServer) return;
            _access.Children.Add(Sub("Il tuo accesso al server"));
            _access.Children.Add(Row(Nx.Action("Cambia password", "lock_reset", false, ChangePassword), Nx.Action("Esci dal server", "logout", false, () => _vm.LogoutCommand.Execute(null)), Nx.Action("Elimina account", "delete", false, DeleteAccount)));
        });
        Devices();
    }

    private void Devices() => Fill(_devices, () =>
    {
        if (!_vm.IsHomeServer) return;
        foreach (var d in _vm.Devices)
            _devices.Children.Add(Card(null, d.Name + (d.Current ? " · questo" : ""), "Ultimo uso " + d.LastSeen.ToLocalTime().ToString("d MMM, HH:mm", It), d.Current ? null : Nx.TextButton("Scollega", Nx.Danger, () => _ = _vm.EndDeviceAsync(d))));
    });

    private void Profiles() => Fill(_profiles, () =>
    {
        if (!_vm.IsHomeServer) return;
        _profiles.Children.Add(Sub("Profili"));
        _profiles.Children.Add(Text("Ogni profilo ha i suoi preferiti, Continua a guardare, La mia lista e \"Nascondi XXX\". Con più profili, all'apertura compare la scelta del profilo."));
        foreach (var p in _vm.Profiles)
        {
            var current = p.Id == _vm.CurrentProfileId;
            var face = new Tap(() => _vm.PickAvatarCommand.Execute(p), $"Cambia immagine di {p.Name}") { Child = BrowseView.Avatar(_vm, p, 44) };
            _profiles.Children.Add(Card(face, p.Name + (current ? " · in uso" : ""), (p.HasPin ? "Con PIN" : "Senza PIN") + (p.Id == 0 ? " · principale" : ""),
                current ? Nx.TextButton("Modifica", Nx.Accent, () => ProfileDialogs.Edit(_vm, _dialogs, p)) : p.Id != 0 ? Nx.TextButton("Elimina", Nx.Danger, () => ProfileDialogs.Remove(_vm, _dialogs, p)) : null));
        }
        _profiles.Children.Add(Row(_vm.HasProfiles ? Nx.Action("Cambia profilo", "person", false, () => _vm.ChangeProfileCommand.Execute(null)) : null, Nx.Action("Aggiungi profilo", "add", false, () => ProfileDialogs.Edit(_vm, _dialogs, null))));
    });

    /// <summary>Collega il server tenendo l'account IPTV di questo PC, che passa al server se lì non ce n'è uno.</summary>
    private void Connect(bool register)
    {
        var address = new Field("Indirizzo del server di casa", hint: "http://192.168.1.10:8765") { Text = _vm.ServerAddress };
        var user = new Field("Nome utente") { Text = _vm.ServerUser };
        var pass = new Field("Password", password: true);
        var (repeat, invite) = (new Field("Ripeti la password", password: true), new Field("Codice invito (se il server lo chiede)"));
        var error = DialogLayer.Error();
        void Keep() => (_vm.ServerAddress, _vm.ServerUser) = (address.Text, user.Text);
        void Go()
        {
            Keep();
            _dialogs.Try(error, async () =>
            {
                if (register && pass.Text != repeat.Text) throw new ServerException("Le due password non coincidono.");
                (_vm.ServerRegister, _vm.ServerInvite) = (register, invite.Text);
                await _vm.ConnectServerAsync(pass.Text);
                if (_vm.ServerError is { } e) throw new ServerException(e);
                _dialogs.Close();
            });
        }
        foreach (var f in new[] { pass, repeat, invite }) f.Done = Go;
        _dialogs.Form("Server di casa", 18, null, address.Box, address, user, pass, register ? repeat : null, register ? invite : null, error, Nx.Action(register ? "Crea account" : "Accedi", "login", true, Go),
            Nx.TextButton(register ? "Ho già un account" : "Non hai un account? Creane uno", Nx.Accent, () => { Keep(); Connect(!register); }));
    }

    private void ChangePassword()
    {
        var (current, password, repeat) = (new Field("Password attuale", password: true), new Field("Nuova password", password: true), new Field("Ripeti la nuova password", password: true));
        var error = DialogLayer.Error();
        void Save() => _dialogs.Try(error, async () =>
        {
            if (password.Text != repeat.Text) throw new ServerException("Le due password non coincidono.");
            await _vm.ChangePasswordAsync(current.Text, password.Text);
            _dialogs.Close();
        });
        repeat.Done = Save;
        _dialogs.Form("Cambia password", 18, null, current.Box, current, password, repeat, error, Nx.Action("Salva", null, true, Save));
    }

    private void DeleteAccount()
    {
        var pass = new Field("Password", password: true);
        var error = DialogLayer.Error();
        void Remove() => _dialogs.Try(error, async () => { await _vm.DeleteAccountAsync(pass.Text); _dialogs.Close(); });
        pass.Done = Remove;
        var label = Nx.T("Elimina per sempre", 15, FontWeights.SemiBold, Brushes.White);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        _dialogs.Form("Elimina account", 18, null, pass.Box, Nx.T("Vanno via account, preferiti, Continua a guardare e account IPTV salvato. Le app collegate a questo account si scollegano.", 14, color: Nx.Text2, line: 20, clamp: 0),
            pass, error, new Tap(Remove, "Elimina per sempre") { CornerRadius = new CornerRadius(10), Padding = new Thickness(18, 12, 18, 12), Normal = Nx.Danger, Hover = Nx.Live, Child = label });
    }

    private void Tmdb() => Fill(_tmdb, () =>
    {
        _tmdb.Children.Add(Sub("Copertine e tendenze (TMDB)"));
        _tmdb.Children.Add(Text("Con una chiave di themoviedb.org (\"Chiave API\" o \"Token di accesso in lettura\", nel tuo profilo TMDB alla voce API) film e serie hanno copertine, tendenze e generi. Vale per tutto l'account, anche per le app collegate al server di casa."));
        if (_vm.HasOwnTmdb)
        {
            _tmdb.Children.Add(Info("Chiave", "Inserita"));
            _tmdb.Children.Add(Row(Nx.Action("Rimuovi chiave", "delete", false, () => _vm.RemoveTmdbKeyCommand.Execute(null))));
            return;
        }
        var key = new Field("Chiave API o token TMDB", password: true) { MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 6, 0, 0) };
        var error = DialogLayer.Error();
        error.Margin = new Thickness(0, 6, 0, 0);
        async void Save()
        {
            await _vm.SaveTmdbKeyCommand.ExecuteAsync(key.Text);
            (error.Text, error.Visibility) = (_vm.TmdbKeyError ?? "", _vm.TmdbKeyError == null ? Visibility.Collapsed : Visibility.Visible);
        }
        key.Done = Save;
        var left = new Grid { Children = { key } };
        left.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 520 });
        foreach (var e in new UIElement[] { left, error, Row(Nx.Action("Salva chiave", "check", true, Save)) }) _tmdb.Children.Add(e);
    });

    /// <summary>Il Jellyfin di chi usa il programma: collegato, compare la sua pagina; col server di casa ogni profilo ha il suo.</summary>
    private void OwnJellyfin() => Fill(_jellyfin, () =>
    {
        _jellyfin.Children.Add(Sub("Jellyfin"));
        var error = DialogLayer.Error();
        error.Margin = new Thickness(0, 6, 0, 0);
        void Look() => (error.Text, error.Visibility) = (_vm.JellyfinError ?? "", _vm.JellyfinError == null ? Visibility.Collapsed : Visibility.Visible);
        if (_vm.Jellyfin?.Account is { } a)
        {
            foreach (var e in new UIElement[] { Info("Server", a.ServerName), Info("Indirizzo", a.Url), Info("Utente", a.Username), error }) _jellyfin.Children.Add(e);
            _jellyfin.Children.Add(Row(Nx.Action("Apri Jellyfin", "play_arrow", false, () => _vm.Go(ViewModels.Section.Jellyfin)), Nx.Action("Scollega", "logout", false, async () => { await _vm.DisconnectJellyfinAsync(); Look(); })));
            return;
        }
        _jellyfin.Children.Add(Text("Hai già un server Jellyfin? Collegalo e i suoi film e le sue serie avranno una pagina tutta loro" + (_vm.IsHomeServer ? ", su tutti i dispositivi dove usi questo profilo. Ogni profilo collega la sua utenza: gli altri non la vedono" : "") +
            ". La password serve solo per entrare e non viene salvata; quello che guardi e i preferiti restano in Jellyfin."));
        var (address, user, pass) = (new Field("Indirizzo", hint: "192.168.1.10:8096"), new Field("Nome utente di Jellyfin"), new Field("Password di Jellyfin", password: true));
        var wait = Text("Collego…");
        wait.Visibility = Visibility.Collapsed;
        async void Connect()
        {
            if (_vm.IsJellyfinBusy) return;
            (wait.Visibility, error.Visibility) = (Visibility.Visible, Visibility.Collapsed);
            // Riuscito, il pannello si rifà da solo coi dati del server.
            await _vm.ConnectJellyfinAsync(address.Text, user.Text, pass.Text);
            wait.Visibility = Visibility.Collapsed;
            Look();
        }
        pass.Done = Connect;
        var fields = new Grid();
        fields.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 520 });
        foreach (var f in new[] { address, user, pass }) f.Margin = new Thickness(0, 6, 0, 0);
        fields.Children.Add(Nx.Column(address, user, pass));
        foreach (var e in new UIElement[] { fields, error, wait, Row(Nx.Action("Collega", "login", true, Connect)) }) _jellyfin.Children.Add(e);
    });

    // ---------- Opzioni ----------

    private StackPanel Options() => Nx.Column(
        Toggle(nameof(_vm.StartInTvMode), "Avvia in modalità TV", "All'apertura parte l'interfaccia a schermo intero per il divano (Ctrl+T).", () => _vm.StartInTvMode, v => _vm.StartInTvMode = v),
        Toggle(nameof(_vm.AutoCheckUpdates), "Cerca aggiornamenti all'avvio", null, () => _vm.AutoCheckUpdates, v => _vm.AutoCheckUpdates = v),
        Toggle(nameof(_vm.HardwareDecoding), "Decodifica hardware", "Usa la scheda video: meno CPU, più fluido.", () => _vm.HardwareDecoding, v => _vm.HardwareDecoding = v),
        Toggle(nameof(_vm.Deinterlace), "Deinterlacciamento automatico", "Elimina le righe sui canali del digitale terrestre.", () => _vm.Deinterlace, v => _vm.Deinterlace = v),
        Toggle(nameof(_vm.SingleChannelList), "Elenco unico dei canali", "Come il digitale terrestre: niente categorie, ogni canale una volta sola.", () => _vm.SingleChannelList, v => _vm.SingleChannelList = v),
        Toggle(nameof(_vm.UseHls), "Formato HLS per la TV in diretta", "Prova a cambiarlo solo se un canale non parte: di solito MPEG-TS è più stabile.", () => _vm.UseHls, v => _vm.UseHls = v),
        Toggle(nameof(_vm.HideAdult), "Nascondi XXX", "Toglie canali, film e serie delle categorie con XXX nel nome, anche da Tutti e dalla ricerca.", () => _vm.HideAdult, v => _vm.HideAdult = v),
        Toggle(nameof(_vm.LiveSpeedTest), "Qualità automatica", "Misura la connessione e sceglie la qualità che regge: canali, film ed episodi. Spenta, la qualità si chiede prima di ogni riproduzione.", () => _vm.LiveSpeedTest, v => _vm.LiveSpeedTest = v),
        Toggle(nameof(_vm.AutoPlayLastChannel), "Riparti dall'ultimo canale", "All'apertura riprende il canale che stavi guardando.", () => _vm.AutoPlayLastChannel, v => _vm.AutoPlayLastChannel = v),
        VpnGate.Installed || _vm.VpnOnly ? Toggle(nameof(_vm.VpnOnly), "Solo con VPN", "D Vision si collega solo mentre D Net ha accesa Surfshark o Proton VPN. Se si spegne, si ferma tutto.", () => _vm.VpnOnly, v => _vm.VpnOnly = v) : null,
        Toggle(nameof(_vm.GroupQualities), "Un canale per tutte le qualità", "\"Rai 1 FHD\" e \"Rai 1 HD\" diventano \"Rai 1\"; la qualità si sceglie nel player da Audio e sottotitoli.", () => _vm.GroupQualities, v => _vm.GroupQualities = v),
        _buffer,
        Row(Nx.Action("Attiva modalità TV", null, false, _vm.EnterTvMode)));

    private void Buffer() => Fill(_buffer, () =>
    {
        _buffer.Children.Add(Sub("Buffer di rete"));
        _buffer.Children.Add(Row(new[] { ("Basso", 800), ("Normale", 1500), ("Alto", 3000), ("Massimo", 6000) }.Select(x => Nx.Chip(x.Item1, null, _vm.NetworkCachingMs == x.Item2, () => _vm.NetworkCachingMs = x.Item2)).ToArray()));
        _buffer.Children.Add(Text("Se l'immagine si blocca spesso, aumenta il buffer; se vuoi cambiare canale più in fretta, abbassalo."));
    });

    // ---------- App ----------

    private StackPanel App(IEnumerable<(string Key, string Text)> shortcuts)
    {
        var c = Nx.Column(Info("Versione", _vm.Version), _update, Sub("Scorciatoie da tastiera"));
        foreach (var (key, text) in shortcuts) c.Children.Add(Info(key, text));
        return c;
    }

    private void Update() => Fill(_update, () =>
    {
        _update.Children.Add(Text(_vm.UpdateStatus));
        if (_vm.UpdateNotes is { Length: > 0 } notes) _update.Children.Add(Nx.T(notes, 12, color: Nx.Text3, clamp: 8, margin: new Thickness(0, 4, 0, 4)));
        if (_vm.IsDownloadingUpdate)
        {
            var bar = new ProgressBar { Height = 4, Maximum = 1, Foreground = Nx.Accent, Background = Nx.Track, BorderThickness = new Thickness(0), Margin = new Thickness(0, 6, 0, 6) };
            bar.SetBinding(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new System.Windows.Data.Binding(nameof(MainViewModel.UpdateProgress)) { Source = _vm, Mode = System.Windows.Data.BindingMode.OneWay });
            _update.Children.Add(bar);
        }
        _update.Children.Add(Row(
            _vm.HasUpdate && !_vm.IsDownloadingUpdate ? Nx.Action(_vm.UpdateButtonText, "system_update", true, () => _vm.InstallUpdateCommand.Execute(null)) : null,
            _vm.IsDownloadingUpdate ? Nx.Action("Annulla", "close", false, () => _vm.CancelUpdateCommand.Execute(null)) : null,
            Nx.Action("Cerca aggiornamenti", "system_update", false, () => _vm.CheckForUpdatesCommand.Execute(null)),
            Nx.Action("Aggiorna liste e guida", "refresh", false, () => { _vm.RefreshAll(); _vm.ShowToast("Aggiorno liste e guida…"); }),
            Nx.Action("Svuota cache", "delete", false, () => _vm.ClearCacheCommand.Execute(null)),
            Nx.Action("GitHub", "info", false, OpenRepository)));
    });

    private void OpenRepository()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_vm.RepositoryUrl) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write("Apertura link non riuscita", ex); }
    }
}
