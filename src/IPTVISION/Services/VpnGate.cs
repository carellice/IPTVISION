using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;

namespace IPTVISION.Services;

/// <summary>
/// "Solo con VPN": D Vision usa la rete solo mentre D Net ha acceso il tunnel WireGuard per internet, Surfshark o Proton
/// (Tailscale da solo non conta). Ogni richiesta e ogni connessione nuova passano da qui; nel dubbio si resta bloccati.
/// </summary>
public static class VpnGate
{
    private static readonly string DNetFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vuppienne");

    /// <summary>D Net è su questo PC: ha già salvato qualcosa.</summary>
    public static bool Installed => Directory.Exists(DNetFolder);

    /// <summary>Il programma di D Net, che lo scrive a ogni avvio (dalla 0.19.0); null se non si sa dov'è.</summary>
    private static string? DNetPath
    {
        get
        {
            try { return File.ReadAllText(Path.Combine(DNetFolder, "app-path.txt")).Trim() is { Length: > 0 } p && File.Exists(p) ? p : null; }
            catch (IOException) { return null; }
        }
    }
    public static bool CanOpenDNet => DNetPath != null;

    public static void OpenDNet()
    {
        // D Net chiede i permessi di amministratore: chi li nega torna qui.
        try { if (DNetPath is { } p) Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception ex) { Log.Write("D Net non aperta", ex); }
    }

    public static bool Enabled { get; private set; }
    /// <summary>Adesso non si può usare la rete: "Solo con VPN" è acceso e la VPN no.</summary>
    public static bool Blocked { get; private set; }
    /// <summary>Sul thread dell'interfaccia, quando <see cref="Blocked"/> cambia.</summary>
    public static event Action? Changed;
    private static CancellationTokenSource _closing = new();
    /// <summary>Si annulla quando la VPN si spegne: ferma i download già partiti.</summary>
    public static CancellationToken Closing => _closing.Token;

    static VpnGate() => NetworkChange.NetworkAddressChanged += (_, _) => { if (Enabled) Application.Current?.Dispatcher.BeginInvoke(Refresh); };

    /// <summary>All'avvio e dalle impostazioni, sul thread dell'interfaccia.</summary>
    public static void Set(bool enabled)
    {
        Enabled = enabled;
        Refresh();
    }

    private static void Refresh()
    {
        var blocked = Enabled && !VpnOn();
        if (blocked == Blocked) return;
        Blocked = blocked;
        if (blocked) _closing.Cancel(); else _closing = new CancellationTokenSource();
        Changed?.Invoke();
    }

    /// <summary>WireGuard dà alla scheda di rete il nome del tunnel, e D Net li chiama così; spento il tunnel la scheda sparisce.</summary>
    private static bool VpnOn() => NetworkInterface.GetAllNetworkInterfaces()
        .Any(n => n.Name is "surfshark" or "proton" && n.OperationalStatus == OperationalStatus.Up);

    /// <summary>Prima di ogni connessione: si guarda la scheda di rete in quel momento, senza fidarsi dell'ultimo stato saputo.</summary>
    public static bool Open()
    {
        if (!Enabled || VpnOn()) return true;
        Application.Current?.Dispatcher.BeginInvoke(Refresh);
        return false;
    }

    /// <summary>Il gestore per gli HttpClient del programma, con il controllo davanti a ogni richiesta e a ogni connessione nuova.</summary>
    public static HttpMessageHandler Guard(SocketsHttpHandler handler)
    {
        handler.ConnectCallback = async (context, ct) =>
        {
            if (!Open()) throw Closed();
            // La VPN porta solo IPv4: con IPv6 si uscirebbe fuori dal tunnel.
            var socket = Enabled ? new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) : new Socket(SocketType.Stream, ProtocolType.Tcp);
            socket.NoDelay = true;
            try
            {
                await socket.ConnectAsync(context.DnsEndPoint, ct).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch { socket.Dispose(); throw; }
        };
        return new Gate(handler);
    }

    private static HttpRequestException Closed() => new("«Solo con VPN» è acceso e la VPN di D Net è spenta");

    private sealed class Gate(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Blocked ? Task.FromException<HttpResponseMessage>(Closed()) : base.SendAsync(request, ct);
    }
}
