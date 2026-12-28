using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPTVISION.Services;

namespace IPTVISION.ViewModels;

/// <summary>Un profilo dell'account del server di casa: preferiti, Continua a guardare, La mia lista e "Nascondi XXX" suoi.</summary>
public sealed record ServerProfile(int Id, string Name, bool HasPin, int PinLength = 0, string? Avatar = null)
{
    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
}

/// <summary>Un'immagine del profilo ("gruppo/personaggio") e le immagini di un film, una serie o un franchise.</summary>
public sealed record Avatar(string Id, string Name);
public sealed record AvatarGroup(string Name, IReadOnlyList<Avatar> Avatars);

/// <summary>
/// Profili del server di casa. Con più profili, all'apertura compare "Chi guarda?"; quelli col PIN lo chiedono
/// con il campo già pronto per scrivere. Dalle impostazioni si cambia profilo.
/// </summary>
public sealed partial class MainViewModel
{
    [ObservableProperty] private IReadOnlyList<ServerProfile> _profiles = [];
    [ObservableProperty] private int _currentProfileId;
    [ObservableProperty] private bool _isProfilePickerOpen;
    /// <summary>Il profilo scelto che chiede il PIN; null mentre si sceglie.</summary>
    [ObservableProperty] private ServerProfile? _lockedProfile;
    [ObservableProperty] private string? _profileError;
    [ObservableProperty] private bool _profileBusy;

    /// <summary>All'apertura, finché non si sa se ci sono più profili: niente ripresa automatica del canale.</summary>
    private bool _profilesPending;
    private bool _pickerAtStart;

    /// <summary>La scelta del profilo è aperta per modificarli: toccandone uno si entra e si apre la sua scheda.</summary>
    public bool ManagingProfiles { get; set; }
    /// <summary>Scelta aperta all'avvio: non c'è niente a cui tornare con "Annulla".</summary>
    public bool PickerAtStart => _pickerAtStart;

    public bool HasProfiles => Profiles.Count > 1;
    public string CurrentProfileName => Profiles.FirstOrDefault(p => p.Id == CurrentProfileId)?.Name ?? "";
    public bool IsPinStep => LockedProfile != null;

    partial void OnProfilesChanged(IReadOnlyList<ServerProfile> value) { OnPropertyChanged(nameof(HasProfiles)); OnPropertyChanged(nameof(CurrentProfileName)); }
    partial void OnCurrentProfileIdChanged(int value) => OnPropertyChanged(nameof(CurrentProfileName));
    partial void OnIsProfilePickerOpenChanged(bool value) => NotifyLayers();
    partial void OnLockedProfileChanged(ServerProfile? value) => OnPropertyChanged(nameof(IsPinStep));

    private void ShowProfiles(JsonObject o)
    {
        // Uguali a prima: niente da ridisegnare.
        var list = (o["profiles"] as JsonArray)?.OfType<JsonObject>()
            .Select(p => new ServerProfile((int?)p["id"] ?? 0, (string?)p["name"] ?? "", (bool?)p["hasPin"] ?? false, (int?)p["pinLength"] ?? 0, (string?)p["avatar"])).ToList() ?? [];
        if (!list.SequenceEqual(Profiles)) Profiles = list;
        if (o["current"] != null) CurrentProfileId = (int?)o["current"] ?? 0;
    }

    private async Task LoadProfilesAsync(bool atStart)
    {
        if (_settings.HomeServer is not { } url) return;
        try
        {
            ShowProfiles(await ServerApi.ProfilesAsync(url, Token));
            if (atStart && HasProfiles) { ManagingProfiles = false; _pickerAtStart = true; OpenPicker(); }
        }
        catch (ServerException)
        {
            // Server più vecchio o non raggiungibile: si resta sul profilo di sempre.
        }
        finally
        {
            if (atStart)
            {
                _profilesPending = false;
                if (!IsProfilePickerOpen) AutoPlay();
            }
        }
    }

    // ---------- Immagine del profilo ----------

    /// <summary>Il profilo di cui si sta scegliendo l'immagine; null = scelta chiusa.</summary>
    [ObservableProperty] private ServerProfile? _avatarProfile;
    [ObservableProperty] private IReadOnlyList<AvatarGroup>? _avatars;

    public string AvatarUrl(string id) => $"{_settings.HomeServer}/avatars/{id}.jpg";

    /// <summary>Senza un profilo indicato, quello in uso. Gli altri col PIN si cambiano solo da dentro.</summary>
    [RelayCommand]
    private async Task PickAvatar(ServerProfile? p)
    {
        p ??= Profiles.FirstOrDefault(x => x.Id == CurrentProfileId);
        if (p == null || _settings.HomeServer is not { } url) return;
        if (p.HasPin && p.Id != CurrentProfileId) { ShowToast($"Per cambiare l'immagine di {p.Name} entra prima nel suo profilo."); return; }
        AvatarProfile = p;
        if (Avatars != null) return;
        try
        {
            Avatars = (await ServerApi.AvatarsAsync(url, Token)).OfType<JsonObject>().Select(g => new AvatarGroup((string?)g["name"] ?? "",
                (g["avatars"] as JsonArray)?.OfType<JsonObject>().Select(a => new Avatar((string?)a["id"] ?? "", (string?)a["name"] ?? "")).ToList() ?? [])).Where(g => g.Avatars.Count > 0).ToList();
        }
        catch (ServerException ex) { AvatarProfile = null; ShowToast(ex.Message); }
    }

    public void CloseAvatars() => AvatarProfile = null;

    public async Task SetAvatarAsync(string id)
    {
        if (ProfileBusy || AvatarProfile is not { } p || _settings.HomeServer is not { } url) return;
        ProfileBusy = true;
        try { ShowProfiles(await ServerApi.SetAvatarAsync(url, Token, p.Id, id)); AvatarProfile = null; }
        catch (ServerException ex) { ShowToast(ex.Message); }
        finally { ProfileBusy = false; }
    }

    /// <summary>Crea un profilo (<paramref name="p"/> null) o cambia nome e PIN di quello in uso. PIN null = resta com'è.</summary>
    public async Task SaveProfileAsync(ServerProfile? p, string name, string? pin)
    {
        if (_settings.HomeServer is not { } url) return;
        ShowProfiles(p == null ? await ServerApi.AddProfileAsync(url, Token, name, pin ?? "") : await ServerApi.EditProfileAsync(url, Token, p.Id, name, pin));
    }

    public async Task DeleteProfileAsync(ServerProfile p, string pin)
    {
        if (_settings.HomeServer is not { } url) return;
        ShowProfiles(await ServerApi.DeleteProfileAsync(url, Token, p.Id, pin));
        ShowToast($"Profilo {p.Name} eliminato");
    }

    private string Token => SettingsService.Unprotect(_settings.ProtectedPassword) ?? "";

    private void OpenPicker()
    {
        ProfileError = null;
        LockedProfile = null;
        IsProfilePickerOpen = true;
    }

    [RelayCommand]
    private Task ManageProfiles() => OpenProfilesAsync(manage: true);

    [RelayCommand]
    private Task ChangeProfile() => OpenProfilesAsync(manage: false);

    private async Task OpenProfilesAsync(bool manage)
    {
        ManagingProfiles = manage;
        _pickerAtStart = false;
        await LoadProfilesAsync(atStart: false);
        OpenPicker();
    }

    /// <summary>Tocca un profilo: col PIN si apre il campo, senza si entra subito.</summary>
    [RelayCommand]
    private async Task ChooseProfile(ServerProfile? p)
    {
        if (p == null || ProfileBusy) return;
        ProfileError = null;
        if (p.HasPin) LockedProfile = p;
        else await SwitchProfileAsync(p, "");
    }

    /// <summary>Esc: dal PIN si torna alla scelta; dalla scelta si chiude (all'apertura si resta sul profilo di prima).</summary>
    public void BackFromProfiles()
    {
        if (LockedProfile != null) { LockedProfile = null; ProfileError = null; return; }
        IsProfilePickerOpen = false;
        if (_pickerAtStart) { _pickerAtStart = false; AutoPlay(); }
    }

    /// <summary>Passa a un altro profilo: prima partono le modifiche fatte qui, poi arrivano preferiti e posizioni del nuovo.</summary>
    public async Task<bool> SwitchProfileAsync(ServerProfile p, string pin)
    {
        if (_settings.HomeServer is not { } url) return false;
        ProfileBusy = true;
        ProfileError = null;
        try
        {
            await FlushServerOpsAsync();
            var o = await ServerApi.UseProfileAsync(url, Token, p.Id, pin);
            if (p.Id != CurrentProfileId)
            {
                StopWatching();
                CurrentChannel = null;
                Go(Section.Home);
            }
            ShowProfiles(o);
            _pendingOps.Clear();
            _settings.HomeRevision = -1;
            if (o["state"] is JsonObject state) ApplyServerState(state);
            _ = CheckNewEpisodesAsync();
            LockedProfile = null;
            if (ManagingProfiles) return true;
            IsProfilePickerOpen = false;
            if (_pickerAtStart) { _pickerAtStart = false; AutoPlay(); }
            return true;
        }
        catch (ServerException ex)
        {
            ProfileError = ex.Message;
            return false;
        }
        finally
        {
            ProfileBusy = false;
        }
    }
}
