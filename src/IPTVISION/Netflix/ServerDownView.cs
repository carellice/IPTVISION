using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

/// <summary>
/// "Server non raggiungibile": copre tutto e non si chiude, sparisce da solo quando il server di casa risponde.
/// Nel frattempo si possono guardare solo i titoli scaricati.
/// </summary>
internal sealed class ServerDownView : Grid
{
    private readonly MainViewModel _vm;
    private Tap? _go;

    public ServerDownView(MainViewModel vm)
    {
        _vm = vm;
        Background = Nx.B("#99000000");
        Visibility = Visibility.Collapsed;
        TextElement.SetFontFamily(this, Nx.Inter);
        TextElement.SetForeground(this, Nx.Text);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.ShowServerDown)) Sync(); };
    }

    private void Sync()
    {
        if (_vm.ShowServerDown == (Visibility == Visibility.Visible)) return;
        Children.Clear();
        _go = null;
        Visibility = _vm.ShowServerDown ? Visibility.Visible : Visibility.Collapsed;
        if (!_vm.ShowServerDown) return;
        var offline = _vm.HasFinishedDownloads;
        var body = Nx.Column(
            Nx.T("Server non raggiungibile", 24, line: 32, clamp: 0),
            Nx.T($"D Vision non riesce a collegarsi al server di casa ({_vm.HomeServerUrl}). Controlla che sia acceso e che questo PC sia nella stessa rete o su Tailscale.", 14, color: Nx.Text2, line: 20, clamp: 0, margin: new Thickness(0, 16, 0, 0)),
            Nx.T("Riprovo da solo ogni pochi secondi: appena il server risponde, questo avviso si chiude." + (offline ? " Intanto puoi guardare i titoli scaricati." : ""), 14, color: Nx.Text2, line: 20, clamp: 0, margin: new Thickness(0, 12, 0, 0)));
        if (offline)
        {
            _go = Nx.Pill("Vai ai download", "download", true, () => _vm.OpenOfflineCommand.Execute(null), 40, 15);
            _go.Margin = new Thickness(0, 24, 0, 0);
            _go.HorizontalAlignment = HorizontalAlignment.Right;
            body.Children.Add(_go);
        }
        Children.Add(new Border { Width = 400, Padding = new Thickness(24), CornerRadius = new CornerRadius(12), Background = Nx.Panel, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Child = body });
        Nx.FadeIn(this, .15);
        if (_go != null) Dispatcher.BeginInvoke(() => Keyboard.Focus(_go), DispatcherPriority.Input);
    }

    /// <summary>Tastiera, telecomando e controller: solo OK, niente arriva alle pagine sotto. Alt+F4 resta di Windows.</summary>
    public bool Press(Key key, ModifierKeys mods)
    {
        if (mods.HasFlag(ModifierKeys.Alt)) return false;
        if (key is Key.Enter or Key.Space) _go?.Click();
        return true;
    }
}
