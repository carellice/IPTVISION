namespace IPTVISION.ViewModels;

public sealed partial class MainViewModel
{
    /// <summary>Avvio completato: lista, server di casa e download partiti.</summary>
    private bool _started;

    /// <summary>All'avvio: lista, server di casa e download.</summary>
    public async Task StartupAsync()
    {
        _started = true;
        _ = StartServerAsync();
        DownloadService.Resume();
        await InitializeAsync();
    }
}
