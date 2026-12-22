using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

/// <summary>"Chi vuole guardare D Vision?" e il PIN con una casella per cifra.</summary>
internal sealed class GateView : Grid
{
    private readonly MainViewModel _vm;
    private readonly Grid _mid = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(.5, .5), RenderTransform = new ScaleTransform() };
    private PasswordBox? _pin;
    private TextBlock? _error;
    /// <summary>"Gestisci i profili": il clic cambia l'immagine invece di entrare.</summary>
    private bool _manage;

    public GateView(MainViewModel vm)
    {
        _vm = vm;
        Visibility = Visibility.Collapsed;
        TextElement.SetFontFamily(this, Nx.Inter);
        TextElement.SetForeground(this, Nx.Text);
        SizeChanged += (_, _) => Background = Golden(ActualWidth, ActualHeight);
        var logo = Nx.Logo();
        logo.HorizontalAlignment = HorizontalAlignment.Left;
        logo.VerticalAlignment = VerticalAlignment.Top;
        logo.Margin = new Thickness(48, 30, 0, 0);
        Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = _mid });
        Children.Add(logo);
        vm.PropertyChanged += OnVm;
    }

    /// <summary>Il fondo dorato dell'accesso e dei profili.</summary>
    public static Brush Golden(double w, double h)
    {
        var g = new DrawingGroup();
        g.Children.Add(new GeometryDrawing(Nx.Bg, null, new RectangleGeometry(new Rect(0, 0, w, h))));
        g.Children.Add(new GeometryDrawing(Nx.Radial(new Point(w / 2, -.54 * h), 2012, 2012, ("#CC6F5518", .19), ("#6638290C", .6), ("#0038290C", 1)), null, new RectangleGeometry(new Rect(0, 0, w, h))));
        var b = new DrawingBrush(g) { Viewbox = new Rect(0, 0, w, h), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
        b.Freeze();
        return b;
    }

    private void OnVm(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsProfilePickerOpen) or nameof(MainViewModel.IsTvMode):
                // In modalità TV c'è TvGate.
                Visibility = _vm.IsProfilePickerOpen && !_vm.IsTvMode ? Visibility.Visible : Visibility.Collapsed;
                _manage = false;
                Build();
                break;
            case nameof(MainViewModel.LockedProfile) or nameof(MainViewModel.Profiles):
                Build();
                break;
            case nameof(MainViewModel.ProfileError):
                if (_error == null) break;
                _error.Text = _vm.ProfileError ?? "";
                if (_vm.ProfileError != null && _pin != null) { _pin.Clear(); _pin.Focus(); }
                break;
        }
    }

    private void Build()
    {
        _mid.Children.Clear();
        (_pin, _error) = (null, null);
        if (!_vm.IsProfilePickerOpen || _vm.IsTvMode) return;
        _error = Nx.T(_vm.ProfileError, 14, color: Nx.Danger, clamp: 0);
        _error.MinHeight = 22;
        var c = _vm.LockedProfile is { } p ? Pin(p) : List();
        foreach (FrameworkElement e in c.Children) e.HorizontalAlignment = HorizontalAlignment.Center;
        _mid.Children.Add(c);
        var s = (ScaleTransform)_mid.RenderTransform;
        Nx.Anim(s, ScaleTransform.ScaleXProperty, .9, 1, .45);
        Nx.Anim(s, ScaleTransform.ScaleYProperty, .9, 1, .45);
        Nx.Anim(_mid, OpacityProperty, 0, 1, .45);
        // PIN: si scrive subito, senza cliccare.
        Dispatcher.BeginInvoke(() => { if (_pin != null) Keyboard.Focus(_pin); else c.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); }, DispatcherPriority.Input);
    }

    private StackPanel List()
    {
        var list = new WrapPanel { MaxWidth = 1000, Margin = new Thickness(0, 32, 0, 16) };
        foreach (var p in _vm.Profiles)
        {
            var name = Nx.Row(4, Nx.T(p.Name, 18, FontWeights.Medium, line: 22), p.HasPin ? new Glyph("lock_reset", 16) : null);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            name.Margin = new Thickness(0, 24, 0, 0);
            var face = new Grid { Children = { BrowseView.Avatar(_vm, p, 128) } };
            if (_manage) face.Children.Add(new Border { Background = Nx.B("#8C000000"), CornerRadius = new CornerRadius(12), Child = new Glyph("edit", 38) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            var b = new Tap(() => { if (!_vm.ProfileBusy) (_manage ? _vm.PickAvatarCommand : _vm.ChooseProfileCommand).Execute(p); }, _manage ? $"Cambia immagine di {p.Name}" : p.Name) { Width = 160, Padding = new Thickness(16), CornerRadius = new CornerRadius(16), Margin = new Thickness(4, 0, 4, 0), Hover = Nx.B("#1AFFFAF0"), Child = Nx.Column(face, name) };
            TextElement.SetForeground(b, Nx.Soft);
            b.MouseEnter += (_, _) => TextElement.SetForeground(b, Nx.Text);
            b.MouseLeave += (_, _) => TextElement.SetForeground(b, Nx.Soft);
            list.Children.Add(b);
        }
        var manage = Nx.Pill(_manage ? "Fine" : "Gestisci i profili", _manage ? null : "edit", false, () => { _manage = !_manage; Build(); }, 40, 16);
        return Nx.Column(Nx.T(_manage ? "Scegli il profilo a cui cambiare immagine" : "Chi vuole guardare D Vision?", 32, FontWeights.Bold, line: 38), list, _error, manage, _vm.CurrentProfileId != 0 ? Link("Annulla") : null);
    }

    private Tap Link(string text) => new(_vm.BackFromProfiles, text) { Padding = new Thickness(16, 10, 16, 10), CornerRadius = new CornerRadius(20), Hover = Nx.B("#1AFFFAF0"), Child = Nx.T(text, 14, FontWeights.SemiBold, Nx.Text2) };

    private StackPanel Pin(ServerProfile p)
    {
        var len = p.PinLength > 0 ? p.PinLength : 4;
        var pin = _pin = new PasswordBox { Opacity = 0, MaxLength = len, FontSize = 16 };
        System.Windows.Automation.AutomationProperties.SetName(pin, "PIN");
        var boxes = new StackPanel { Orientation = Orientation.Horizontal, IsHitTestVisible = false };
        for (var i = 0; i < len; i++)
        {
            var dot = Nx.T(null, 34, FontWeights.Bold);
            dot.HorizontalAlignment = HorizontalAlignment.Center;
            dot.VerticalAlignment = VerticalAlignment.Center;
            boxes.Children.Add(new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(4), Margin = new Thickness(7, 0, 7, 0), Child = dot, RenderTransformOrigin = new Point(.5, .5), RenderTransform = new ScaleTransform() });
        }
        void Mark()
        {
            for (var i = 0; i < len; i++)
            {
                var b = (Border)boxes.Children[i];
                var at = i == pin.Password.Length;
                b.BorderBrush = at ? Nx.Text : Nx.B("#B3FFFAF0");
                b.BorderThickness = new Thickness(at ? 2 : 1);
                var s = (ScaleTransform)b.RenderTransform;
                s.ScaleX = s.ScaleY = at ? 1.06 : 1;
                ((TextBlock)b.Child).Text = i < pin.Password.Length ? "•" : "";
            }
        }
        async void Send() { if (!_vm.ProfileBusy && pin.Password.Length > 0) await _vm.SwitchProfileAsync(p, pin.Password); }
        pin.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsAsciiDigit);
        // All'ultima cifra parte da solo; Invio per i PIN di cui il server non sa la lunghezza.
        pin.PasswordChanged += (_, _) => { Mark(); if (pin.Password.Length == len) Send(); };
        pin.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Send(); } };
        Mark();
        return Nx.Column(Nx.T("Il blocco profilo è attivo.", 16, color: Nx.Soft, margin: new Thickness(0, 0, 0, 16)), Nx.T($"Inserisci il PIN di {p.Name}.", 32, FontWeights.Bold, line: 38),
            new Grid { Margin = new Thickness(0, 42, 0, 26), Children = { boxes, pin } }, _error, Link("Indietro"));
    }
}
