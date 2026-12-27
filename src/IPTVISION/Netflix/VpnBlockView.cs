using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using IPTVISION.Services;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

/// <summary>
/// "VPN spenta", con "Solo con VPN" acceso: copre tutto tranne le impostazioni e non si chiude,
/// sparisce da solo quando D Net accende Surfshark o Proton VPN.
/// </summary>
internal sealed class VpnBlockView : Grid
{
    private readonly MainViewModel _vm;
    /// <summary>Con un account entrato o no il secondo pulsante cambia.</summary>
    private bool _loggedIn;

    public VpnBlockView(MainViewModel vm)
    {
        _vm = vm;
        Background = Nx.B("#E6000000");
        Visibility = Visibility.Collapsed;
        TextElement.SetFontFamily(this, Nx.Inter);
        TextElement.SetForeground(this, Nx.Text);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.ShowVpnBlock)) Sync(); };
        Sync(); // già bloccata all'avvio
    }

    private void Sync()
    {
        if (_vm.ShowVpnBlock == (Visibility == Visibility.Visible) && _loggedIn == _vm.IsLoggedIn) return;
        _loggedIn = _vm.IsLoggedIn;
        Children.Clear();
        Visibility = _vm.ShowVpnBlock ? Visibility.Visible : Visibility.Collapsed;
        if (!_vm.ShowVpnBlock) return;
        var body = Nx.Column(
            Nx.T("VPN spenta", 24, line: 32, clamp: 0),
            Nx.T("«Solo con VPN» è acceso: D Vision non si collega a niente finché in D Net non accendi Surfshark o Proton VPN.", 14, color: Nx.Text2, line: 20, clamp: 0, margin: new Thickness(0, 16, 0, 0)),
            Nx.T("Appena la VPN è accesa, questo avviso si chiude. Se adesso non la vuoi, spegni «Solo con VPN» nelle impostazioni.", 14, color: Nx.Text2, line: 20, clamp: 0, margin: new Thickness(0, 12, 0, 0)));
        // Dalla schermata di accesso le impostazioni non si raggiungono.
        var settings = _vm.IsLoggedIn ? Nx.Pill("Impostazioni", "settings", false, _vm.OpenVpnSettings, 40, 15) : Nx.Pill("Spegni «Solo con VPN»", "settings", false, () => _vm.VpnOnly = false, 40, 15);
        var open = VpnGate.CanOpenDNet ? Nx.Pill("Apri D Net", "lock", true, VpnGate.OpenDNet, 40, 15) : null;
        var row = Nx.Row(12, settings, open);
        (row.Margin, row.HorizontalAlignment) = (new Thickness(0, 24, 0, 0), HorizontalAlignment.Right);
        body.Children.Add(row);
        Children.Add(new Border { Width = 440, Padding = new Thickness(24), CornerRadius = new CornerRadius(12), Background = Nx.Panel, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Child = body });
        Nx.FadeIn(this, .15);
        Dispatcher.BeginInvoke(() => Keyboard.Focus(open ?? settings), DispatcherPriority.Input);
    }

    /// <summary>Tastiera, telecomando e controller: si passa da un pulsante all'altro, niente arriva alle pagine sotto. Alt+F4 resta di Windows.</summary>
    public bool Press(Key key, ModifierKeys mods)
    {
        if (mods.HasFlag(ModifierKeys.Alt)) return false;
        var focused = Keyboard.FocusedElement as Tap;
        if (key is Key.Enter or Key.Space) focused?.Click();
        else if (key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Tab)
            (focused ?? (UIElement)this).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        return true;
    }
}
