using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IPTVISION.Services;

/// <summary>
/// "Copia dal telefono", uguale a PhoneSetup.kt della TV: una pagina sulla rete di casa, con l'indirizzo in un codice QR.
/// Il telefono la apre, la pagina apre D Vision, che chiede conferma e manda qui la sua configurazione.
/// Resta aperta solo finché si vede il codice; il percorso a caso fa da password.
/// </summary>
public sealed class SetupReceiver : IDisposable
{
    private const int Max = 262_144;

    private readonly TcpListener _listener = new(IPAddress.Any, 0);
    private readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(9)).ToLowerInvariant();
    private readonly Action<JsonObject> _onSetup;

    /// <summary>Null senza una rete di casa.</summary>
    public string? Url { get; }

    /// <param name="onSetup">Chiamata da un altro thread.</param>
    public SetupReceiver(Action<JsonObject> onSetup)
    {
        _onSetup = onSetup;
        _listener.Start();
        if (LanAddress() is { } address) Url = $"http://{address}:{((IPEndPoint)_listener.LocalEndpoint).Port}/{_token}";
        _ = ListenAsync();
    }

    public void Dispose() => _listener.Stop();

    /// <summary>L'indirizzo sulla rete che ha un router: non quello di una VPN o di una macchina virtuale.</summary>
    private static string? LanAddress() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet)
        .Select(n => n.GetIPProperties())
        .Where(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
        .SelectMany(p => p.UnicastAddresses).Select(u => u.Address)
        .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)?.ToString();

    private async Task ListenAsync()
    {
        while (true)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false); }
            catch (Exception) { return; } // chiuso
            _ = Task.Run(async () =>
            {
                using (client)
                    try { await HandleAsync(client.GetStream()).WaitAsync(TimeSpan.FromSeconds(15)); }
                    catch (Exception) { /* il telefono se n'è andato o non ha finito di chiedere */ }
            });
        }
    }

    private async Task HandleAsync(NetworkStream stream)
    {
        // Le intestazioni sono corte: un byte alla volta va bene.
        var head = new StringBuilder();
        var one = new byte[1];
        while (head.Length < 4 || head.ToString(head.Length - 4, 4) != "\r\n\r\n")
        {
            if (head.Length > 16_384 || await stream.ReadAsync(one) == 0) return;
            head.Append((char)one[0]);
        }
        var lines = head.ToString().Split("\r\n");
        var request = lines[0].Split(' ');
        var length = lines.Where(l => l.StartsWith("content-length:", StringComparison.OrdinalIgnoreCase)).Select(l => int.TryParse(l[15..].Trim(), out var n) ? n : 0).FirstOrDefault();

        var (status, body) = ("200 OK", Page(Url ?? ""));
        if (request.ElementAtOrDefault(1) != "/" + _token) (status, body) = ("404 Not Found", "Non trovato");
        else if (request[0] == "POST")
        {
            (status, body) = ("400 Bad Request", "Configurazione non valida");
            if (length is > 0 and <= Max)
            {
                var bytes = new byte[length];
                await stream.ReadExactlyAsync(bytes);
                JsonObject? setup = null;
                try { setup = JsonNode.Parse(bytes) as JsonObject; } catch (JsonException) { /* non è nostra */ }
                if (setup != null) { _onSetup(setup); (status, body) = ("200 OK", "Inviato"); }
            }
        }
        var reply = Encoding.UTF8.GetBytes(body);
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {reply.Length}\r\nConnection: close\r\n\r\n"));
        await stream.WriteAsync(reply);
    }

    /// <summary>La stessa pagina di PhoneSetup.kt: il browser apre D Vision sul telefono o, se non c'è, la pagina per scaricarla.</summary>
    private static string Page(string url)
    {
        var link = $"intent://send?to={Uri.EscapeDataString(url)}#Intent;scheme=dvision;package=com.carellice.iptvision;"
            + $"S.browser_fallback_url={Uri.EscapeDataString("https://github.com/carellice/IPTVISION/releases/latest")};end";
        return $$"""
            <!doctype html><html lang="it"><head><meta name="viewport" content="width=device-width,initial-scale=1"><title>D Vision</title>
            <style>:root{color-scheme:dark}body{font:16px/24px Inter,system-ui,sans-serif;background:radial-gradient(90% 420px at 15% 0,#ffb80033,transparent) no-repeat #050505;color:#fffaf0;max-width:560px;min-height:100vh;box-sizing:border-box;margin:auto;padding:26px 20px}
            h1{font-size:30px;line-height:34px;margin:0}p{color:#b8aa8d}a{display:block;text-align:center;text-decoration:none;margin-top:24px;padding:16px 18px;border-radius:18px;background:linear-gradient(135deg,#ffd84d,#ffb800);color:#161006;font-weight:600}a:focus-visible{outline:2px solid #fffaf0;outline-offset:3px}</style>
            </head><body><h1>D Vision</h1><p>Il PC prende la configurazione di D Vision da questo telefono: server di casa o liste IPTV, e le opzioni dei canali.</p>
            <a href="{{link}}">Copia da questo telefono</a><p>Serve D Vision 1.66.0 o successiva, già configurata su questo telefono.</p></body></html>
            """;
    }
}
