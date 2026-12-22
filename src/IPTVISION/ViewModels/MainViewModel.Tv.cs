using CommunityToolkit.Mvvm.ComponentModel;

namespace IPTVISION.ViewModels;

/// <summary>Modalità TV: a schermo intero, guidata da frecce, OK e Indietro. La vista è in Netflix/Tv*.cs.</summary>
public sealed partial class MainViewModel
{
    [ObservableProperty] private bool _isTvMode;

    public bool ShowTvLayer => IsTvMode && !IsWatching;
    // La scelta del profilo sta sopra: il video è una finestra nativa e la coprirebbe.
    public bool ShowVideo => IsWatching && !IsProfilePickerOpen;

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
