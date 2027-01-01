using CommunityToolkit.Mvvm.ComponentModel;

namespace IPTVISION.ViewModels;

/// <summary>Modalità TV: a schermo intero, guidata da frecce, OK e Indietro. La vista è in Netflix/Tv*.cs.</summary>
public sealed partial class MainViewModel
{
    [ObservableProperty] private bool _isTvMode;

    public bool ShowTvLayer => IsTvMode && !IsWatching;
    // La scelta del profilo e quella della qualità stanno sopra: il video è una finestra nativa e le coprirebbe.
    public bool ShowVideo => IsWatching && !IsProfilePickerOpen && QualityAsk == null;

    public bool StartInTvMode
    {
        get => _settings.StartInTvMode;
        set
        {
            _settings.StartInTvMode = value;
            OnPropertyChanged();
            ScheduleSave();
        }
    }

    partial void OnIsTvModeChanged(bool value) => NotifyLayers();

    public void EnterTvMode()
    {
        if (!IsLoggedIn) return;
        CloseDetail();
        IsQuizOpen = false;
        IsTvMode = true;
    }

    public void ExitTvMode() => IsTvMode = false;
}
