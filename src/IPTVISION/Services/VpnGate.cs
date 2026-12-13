using System.Net.Http;

namespace IPTVISION.Services;

/// <summary>
/// "Solo con la VPN" senza VPN: le richieste che <see cref="Allow"/> non accetta (tutto tranne le verifiche
/// della VPN) falliscono prima di uscire dal PC. Niente lista, guida, server di casa né download.
/// </summary>
public static class VpnGate
{
    public static volatile Func<Uri, bool>? Allow;

    public sealed class Handler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Allow is { } allow && request.RequestUri is { } uri && !allow(uri)
                ? Task.FromException<HttpResponseMessage>(new HttpRequestException("VPN non attiva"))
                : base.SendAsync(request, cancellationToken);
    }
}
