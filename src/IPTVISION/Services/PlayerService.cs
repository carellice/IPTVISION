using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using ImageSource = System.Windows.Media.ImageSource;

namespace IPTVISION.Services;

public enum PlaybackState { Idle, Connecting, Buffering, Playing, Paused, Reconnecting }

/// <summary>
/// Motore di riproduzione (libVLC) con riconnessione automatica.
/// Un watchdog controlla che il tempo del flusso avanzi davvero: se il flusso
/// si blocca senza errori (caso tipico delle IPTV) il canale viene riaperto.
/// </summary>
public sealed class PlayerService : IDisposable
{
    private static readonly TimeSpan StallWhilePlaying = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan StallWhileOpening = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan VodStallWhilePlaying = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan VodStallWhileOpening = TimeSpan.FromSeconds(35);

    private readonly Dispatcher _ui;
    private readonly DispatcherTimer _watchdog;
    private readonly DispatcherTimer _retryTimer;
    private readonly SemaphoreSlim _vlcGate = new(1, 1);

    private string? _url;
    // Le qualità dello stesso canale in diretta: se il flusso si blocca si passa alla successiva.
    private IReadOnlyList<string> _urls = [];
    private int _urlIndex;
    private bool _live = true;
    private long _resumeMs;
    private volatile int _generation;
    private long _lastTime = -1;
    private DateTime _lastProgressUtc;
    private DateTime _startedUtc;
    /// <summary>Le tracce scelte da Jellyfin per il file da aprire; null per tutto il resto, dove sceglie libVLC.</summary>
    private Jellyfin.Source? _tracks;
    private bool _tracksSet;
    private int _volume = 80;
    private bool _muted;

    public PlayerService(AppSettings settings)
    {
        _ui = Dispatcher.CurrentDispatcher;
        Core.Initialize();

        var args = new List<string> { "--no-osd", "--no-video-title-show", "--no-snapshot-preview" };
        if (NeedsPluginCache()) args.Add("--reset-plugins-cache");
        if (settings.Deinterlace)
        {
            // Il digitale terrestre è quasi tutto interlacciato (576i/1080i): "auto" deinterlaccia solo quando serve.
            args.Add("--deinterlace=-1");
            args.Add("--deinterlace-mode=yadif");
        }
        LibVLC = new LibVLC(args.ToArray());

        Player = new MediaPlayer(LibVLC)
        {
            EnableHardwareDecoding = settings.HardwareDecoding,
            EnableKeyInput = false,
            EnableMouseInput = false,
        };
        NetworkCachingMs = settings.NetworkCachingMs;

        Player.Playing += (_, _) => Post(OnPlaying);
        Player.Buffering += (_, e) => { var c = e.Cache; Post(() => OnBuffering(c)); };
        Player.EncounteredError += (_, _) => Post(() => OnFailure("errore di riproduzione"));
        Player.EndReached += (_, _) => Post(OnEndReached);
        Player.Paused += (_, _) => Post(() => { if (_url != null) SetState(PlaybackState.Paused); });
        Player.ESAdded += (_, _) => Post(() => { SetTracks(); TracksChanged?.Invoke(); });

        _watchdog = new DispatcherTimer(DispatcherPriority.Background, _ui) { Interval = TimeSpan.FromSeconds(1) };
        _watchdog.Tick += (_, _) => Watchdog();
        _watchdog.Start();

        _retryTimer = new DispatcherTimer(DispatcherPriority.Normal, _ui);
        _retryTimer.Tick += (_, _) =>
        {
            _retryTimer.Stop();
            if (_url != null) Start();
        };
    }

    /// <summary>
    /// Senza plugins.dat libVLC carica tutti i ~320 plugin a ogni avvio (secondi persi).
    /// Al primo avvio lo generiamo, se la cartella è scrivibile; dopo l'avvio è immediato.
    /// </summary>
    private static bool NeedsPluginCache()
    {
        try
        {
            var dir = System.IO.Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64", "plugins");
            if (!System.IO.Directory.Exists(dir) || System.IO.File.Exists(System.IO.Path.Combine(dir, "plugins.dat"))) return false;
            var probe = System.IO.Path.Combine(dir, ".write-test");
            System.IO.File.WriteAllText(probe, "");
            System.IO.File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public LibVLC LibVLC { get; }
    public MediaPlayer Player { get; }
    public PlaybackState State { get; private set; } = PlaybackState.Idle;
    public float BufferPercent { get; private set; }
    public int Attempt { get; private set; }
    public int NetworkCachingMs { get; set; }
    public bool IsActive => _url != null;

    /// <summary>L'indirizzo che sta suonando adesso (dopo un cambio automatico di qualità può non essere il primo).</summary>
    public string? CurrentUrl => _url;
    public bool IsLive => _live;

    /// <summary>Posizione corrente in ms (film/episodi); mentre si sceglie un altro punto resta quella da cui si è partiti.</summary>
    public long Time { get { if (Scrub != null) return _from; try { return Math.Max(0, Player.Time); } catch { return 0; } } }

    /// <summary>Durata in ms, 0 se sconosciuta.</summary>
    public long Length { get { try { return Math.Max(0, Player.Length); } catch { return 0; } } }

    /// <summary>Un film o un episodio è arrivato alla fine (thread UI).</summary>
    public event Action? Ended;

    /// <summary>Un film o un episodio non si apre nonostante i tentativi (thread UI).</summary>
    public event Action? Failed;

    /// <summary>Sempre sul thread UI.</summary>
    public event Action? StateChanged;
    public event Action? TracksChanged;

    public int Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 125);
            try { Player.Volume = _volume; } catch { }
        }
    }

    public bool Muted
    {
        get => _muted;
        set
        {
            _muted = value;
            try { Player.Mute = value; } catch { }
        }
    }

    /// <summary>live=false per film/episodi: la fine del file non è un errore e si può riprendere da startMs.</summary>
    public void Play(string url, bool live = true, long startMs = 0, IReadOnlyList<string>? alternates = null, Jellyfin.Source? tracks = null)
    {
        _url = url;
        _urls = [url, .. alternates ?? []];
        _tracks = tracks;
        _urlIndex = 0;
        _live = live;
        _resumeMs = live ? 0 : Math.Max(0, startMs);
        Attempt = 0;
        _retryTimer.Stop();
        _noPreview = false;
        ClearScrub();
        Start();
    }

    public void Stop()
    {
        ClearScrub();
        _url = null;
        _generation++;
        _retryTimer.Stop();
        SetState(PlaybackState.Idle);
        _ = RunVlc(() => Player.Stop());
    }

    /// <summary>Riapre il canale corrente da zero (tasto "Ricarica").</summary>
    public void Reload()
    {
        if (_url == null) return;
        if (!_live && _lastTime > 0) _resumeMs = _lastTime;
        Attempt = 0;
        _retryTimer.Stop();
        Start();
    }

    public void TogglePause()
    {
        if (_url == null) return;
        if (Scrub != null) { EndScrub(true, play: true); return; }
        var pause = State != PlaybackState.Paused;
        // La diretta messa in pausa riparte da adesso, come in TV.
        if (_live && !pause) { Reload(); return; }
        _ = RunVlc(() => Player.SetPause(pause));
    }

    public void Seek(long ms)
    {
        if (_live || _url == null) return;
        var len = Length;
        if (len > 0) ms = Math.Min(ms, len - 3000);
        ms = Math.Max(0, ms);
        _lastProgressUtc = DateTime.UtcNow;
        // Se il flusso si sta riaprendo, o cade subito, riparte da qui.
        _resumeMs = _lastTime = ms;
        _ = RunVlc(() => Player.Time = ms);
    }

    // ---------- Il punto scelto scorrendo ----------
    // L'anteprima è il video stesso, in pausa e in piccolo: un secondo flusso non si può aprire, molti account IPTV ne permettono uno solo.

    private long _from;
    private long _asked;
    private bool _wasPlaying, _noPreview, _showing;

    /// <summary>Dove si vuole andare, mentre lo si sceglie.</summary>
    public long? Scrub { get; private set; }
    /// <summary>Il video sta facendo da anteprima di <see cref="Scrub"/>.</summary>
    public bool Previewing { get; private set; }
    /// <summary>Il fotogramma da cui si è partiti, da lasciare sullo sfondo.</summary>
    public ImageSource? Still { get; private set; }
    /// <summary>Sempre sul thread UI.</summary>
    public event Action? ScrubChanged;

    public async void ScrubTo(long ms)
    {
        if (_live || _url == null) return;
        var first = Scrub == null;
        if (first) (_from, _wasPlaying, _asked) = (Time, State != PlaybackState.Paused, -1);
        Scrub = ms;
        ScrubChanged?.Invoke();
        if (first && !_noPreview)
        {
            ImageSource? still = null;
            await RunVlc(() => { Player.SetPause(true); still = Snapshot(); });
            if (Scrub == null || _noPreview) return;
            (Still, Previewing) = (still, true);
            ScrubChanged?.Invoke();
        }
        if (_showing) return;
        _showing = true;
        while (Previewing && Scrub is { } to && to != _asked)
        {
            _asked = to;
            await RunVlc(() => { if (Previewing) Player.Time = Math.Max(0, Math.Min(to, Player.Length - 3000)); });
            // shortcut: libVLC non dice quando il fotogramma è arrivato, quindi un salto ogni 300 ms; se il server è lento si vede solo l'ultimo.
            await Task.Delay(300);
        }
        _showing = false;
    }

    /// <summary>Si va al punto scelto, o si torna dov'era; <paramref name="play"/> null = come prima.</summary>
    public void EndScrub(bool go, bool? play = null)
    {
        if (Scrub is not { } to) return;
        ClearScrub();
        Seek(go ? to : _from);
        var pause = !(play ?? _wasPlaying);
        _ = RunVlc(() => Player.SetPause(pause));
    }

    private void ClearScrub()
    {
        if (Scrub == null) return;
        (Scrub, Previewing, Still) = (null, false, null);
        ScrubChanged?.Invoke();
    }

    private ImageSource? Snapshot()
    {
        var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"dvision-{Environment.ProcessId}.png");
        try
        {
            if (!Player.TakeSnapshot(0, file, 960, 0)) return null;
            var image = new BitmapImage();
            image.BeginInit();
            (image.CacheOption, image.CreateOptions, image.UriSource) = (BitmapCacheOption.OnLoad, BitmapCreateOptions.IgnoreImageCache, new Uri(file));
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) { Log.Write("Fotogramma di sfondo non letto", ex); return null; }
        finally { try { System.IO.File.Delete(file); } catch (System.IO.IOException) { } }
    }

    private void Start()
    {
        var gen = ++_generation;
        var url = _url!;
        var caching = NetworkCachingMs;
        var tracks = _tracks;
        _tracksSet = false;
        _lastTime = -1;
        _lastProgressUtc = _startedUtc = DateTime.UtcNow;
        BufferPercent = 0;
        SetState(Attempt == 0 ? PlaybackState.Connecting : PlaybackState.Reconnecting);

        var options = new List<string> { $":network-caching={caching}" };
        // Con "Solo con VPN" libVLC non si ricollega da sé: ogni connessione deve ripassare da qui.
        if (!VpnGate.Enabled) options.Add(":http-reconnect");
        else if (!new Uri(url).IsFile && !VpnGate.Open()) return; // VpnGate ferma il lettore
        if (!_live && _resumeMs > 0)
            options.Add(":start-time=" + (_resumeMs / 1000.0).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        if (tracks is { Audio: >= 0 }) options.Add($":audio-track={tracks.Audio}");

        _ = RunVlc(() =>
        {
            if (gen != _generation) return; // l'utente ha già cambiato canale
            using var media = new Media(LibVLC, new Uri(url), options.ToArray());
            foreach (var s in tracks?.Outside ?? []) media.AddSlave(MediaSlaveType.Subtitle, 4, s.Url);
            Player.Play(media);
        });
    }

    /// <summary>
    /// Le chiamate a libVLC che possono bloccare (Play/Stop) girano fuori dal thread UI,
    /// una alla volta: lo zapping veloce non congela mai l'interfaccia.
    /// </summary>
    private Task RunVlc(Action action) => Task.Run(async () =>
    {
        await _vlcGate.WaitAsync();
        try { action(); }
        catch (Exception ex) { Log.Write("Comando libVLC fallito", ex); }
        finally { _vlcGate.Release(); }
    });

    // Gli eventi libVLC arrivano su un thread interno: mai richiamare libVLC da lì.
    private void Post(Action a)
    {
        var gen = _generation;
        _ui.BeginInvoke(() =>
        {
            if (gen == _generation) a();
        });
    }

    private void OnPlaying()
    {
        if (_url == null) return;
        Volume = _volume;
        Muted = _muted;
        if (State != PlaybackState.Playing) SetState(PlaybackState.Playing);
        SetTracks();
    }

    /// <summary>I sottotitoli scelti da Jellyfin, o nessuno: una volta sola, appena la traccia c'è, poi decide chi guarda.</summary>
    private void SetTracks()
    {
        if (_tracks is not { } t || _tracksSet || State is PlaybackState.Connecting or PlaybackState.Reconnecting) return;
        var subs = GetSubtitleTracks();
        // Quelli in un file a parte libVLC li mette in fondo.
        var i = t.OutsideText >= 0 ? subs.Count - t.Outside.Count + t.OutsideText : t.Text;
        if (i >= subs.Count) return;
        _tracksSet = true;
        CurrentSubtitle = i < 0 ? -1 : subs[i].Id;
    }

    private void OnBuffering(float cache)
    {
        if (_url == null) return;
        BufferPercent = cache;
        if (cache < 100f)
        {
            if (State == PlaybackState.Playing) SetState(PlaybackState.Buffering);
            else StateChanged?.Invoke();
        }
        else if (State == PlaybackState.Buffering)
        {
            SetState(PlaybackState.Playing);
        }
    }

    private void OnEndReached()
    {
        if (_url == null) return;
        if (!_live)
        {
            var len = Length;
            // Fine vera del file: niente riconnessione. Se invece la connessione è caduta a metà, si riprende da lì.
            if (len > 0 && _lastTime > 0 && len - _lastTime < 30_000)
            {
                _url = null;
                _generation++;
                _retryTimer.Stop();
                SetState(PlaybackState.Idle);
                Ended?.Invoke();
                return;
            }
        }
        OnFailure("flusso interrotto");
    }

    private void OnFailure(string reason)
    {
        if (_url == null || _retryTimer.IsEnabled) return;
        Log.Write($"Riproduzione: {reason}, riconnessione");
        Note(reason);
        ScheduleRetry();
    }

    private readonly Queue<string> _history = new();

    /// <summary>Gli ultimi eventi della riproduzione, per il pannello "Informazioni tecniche".</summary>
    public IEnumerable<string> History => _history;

    private void Note(string text)
    {
        _history.Enqueue($"{DateTime.Now:HH:mm:ss} {text}");
        while (_history.Count > 40) _history.Dequeue();
    }

    private void ScheduleRetry()
    {
        Attempt++;
        // Un'anteprima non arriva: si torna al solo minutaggio.
        if (Scrub != null) { (_noPreview, Previewing, Still) = (true, false, null); ScrubChanged?.Invoke(); }
        if (!_live && Attempt > 6)
        {
            // Un file on demand che non si apre dopo ~30 s non si sistemerà da solo: meglio dirlo.
            _url = null;
            _generation++;
            SetState(PlaybackState.Idle);
            Failed?.Invoke();
            _ = RunVlc(() => Player.Stop());
            return;
        }
        if (!_live && _lastTime > 0) _resumeMs = Math.Max(0, _lastTime - 3000);
        var delayMs = Attempt == 1 ? 400 : Math.Min(1000 * (1 << Math.Min(Attempt - 2, 4)), 8000);
        // Canale in più qualità: si riapre subito con la qualità successiva; dopo un giro completo si aspetta come sempre.
        if (_urls.Count > 1)
        {
            _urlIndex = (_urlIndex + 1) % _urls.Count;
            _url = _urls[_urlIndex];
            Log.Write($"Passo alla qualità {_urlIndex + 1} di {_urls.Count}");
            if (Attempt < _urls.Count) delayMs = 300;
        }
        _generation++; // ignora gli eventi residui del tentativo fallito
        SetState(PlaybackState.Reconnecting);
        _retryTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
        _retryTimer.Start();
    }

    private void Watchdog()
    {
        if (_url == null || _retryTimer.IsEnabled) return;

        var now = DateTime.UtcNow;
        if (State == PlaybackState.Paused)
        {
            _lastProgressUtc = now;
            return;
        }

        long t;
        try { t = Player.Time; }
        catch { return; }

        if (t > 0 && t != _lastTime)
        {
            _lastTime = t;
            _lastProgressUtc = now;
            if (State is PlaybackState.Connecting or PlaybackState.Reconnecting) SetState(PlaybackState.Playing);
            if (Attempt > 0 && now - _startedUtc > TimeSpan.FromSeconds(10)) Attempt = 0;
            return;
        }

        var limit = _live
            ? (State == PlaybackState.Playing ? StallWhilePlaying : StallWhileOpening)
            : (State == PlaybackState.Playing ? VodStallWhilePlaying : VodStallWhileOpening);
        if (now - _lastProgressUtc > limit)
        {
            Log.Write($"Watchdog: flusso fermo da {(now - _lastProgressUtc).TotalSeconds:0}s, riapro il canale");
            Note($"flusso fermo da {(now - _lastProgressUtc).TotalSeconds:0} s");
            ScheduleRetry();
        }
    }

    private void SetState(PlaybackState s)
    {
        if (s != State) Note(s.ToString());
        State = s;
        StateChanged?.Invoke();
        PowerManagement.KeepAwake(s is not (PlaybackState.Idle or PlaybackState.Paused));
    }

    /// <summary>I dati tecnici della riproduzione, nello stesso ordine della versione nel browser.</summary>
    public IReadOnlyList<(string Name, string Value)> Details()
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var rows = new List<(string, string)> { ("Stato", $"{State} · tentativo {Attempt}") };
        if (Uri.TryCreate(_url, UriKind.Absolute, out var u))
        {
            // Nell'indirizzo ci sono utente e password dell'account: si mostrano solo server e nome del file.
            rows.Add(("Modalità", u.IsFile ? "file scaricato" : u.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase) ? "HLS dal provider" : "diretto (file originale)"));
            rows.Add(("Sorgente", $"{(_live ? "canale" : "film o episodio")} · {(u.IsFile ? "" : u.Authority + "/…/")}{System.IO.Path.GetFileName(u.AbsolutePath)}"));
        }
        try
        {
            using var media = Player.Media;
            foreach (var t in media?.Tracks ?? [])
            {
                var codec = new string([(char)(t.Codec & 255), (char)(t.Codec >> 8 & 255), (char)(t.Codec >> 16 & 255), (char)(t.Codec >> 24 & 255)]).Trim('\0', ' ');
                if (t.TrackType == TrackType.Video) rows.Add(("Video", $"{codec} {t.Data.Video.Width}×{t.Data.Video.Height}"));
                else if (t.TrackType == TrackType.Audio) rows.Add(("Audio", $"{codec} {t.Data.Audio.Channels} canali · {t.Data.Audio.Rate} Hz{(t.Language is { Length: > 0 } l ? " · " + l : "")}"));
            }
            rows.Add(("Tempo", string.Create(c, $"{Time / 1000.0:0.0} s{(Length > 0 ? $" · durata {Length / 1000.0:0.0} s" : "")}")));
            rows.Add(("Buffer", $"{NetworkCachingMs} ms"));
            if (media?.Statistics is { } s) rows.Add(("Fotogrammi", $"{s.DisplayedPictures} totali · {s.LostPictures} persi"));
        }
        catch (Exception ex) { Log.Write("Dati tecnici non letti", ex); }
        return rows;
    }

    /// <summary>Come nella PWA: "titolo · lingua" in italiano, o il numero della traccia se il file non dice niente.</summary>
    private List<(int Id, string Name)> Named(LibVLCSharp.Shared.Structures.TrackDescription[] tracks, string fallback)
    {
        using var media = Player.Media;
        var info = media?.Tracks ?? [];
        return tracks.Where(t => t.Id >= 0).Select((t, i) =>
        {
            var m = info.FirstOrDefault(x => x.Id == t.Id);
            var name = string.Join(" · ", new[] { m.Description, Language(m.Language) }.Where(x => !string.IsNullOrWhiteSpace(x)));
            return (t.Id, name.Length > 0 ? name : $"{fallback} {i + 1}");
        }).ToList();
    }

    private static string? Language(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code == "und") return null;
        // I file usano anche le sigle bibliografiche, che .NET non conosce.
        code = code.ToLowerInvariant() switch { "ger" => "de", "fre" => "fr", "dut" => "nl", "gre" => "el", "chi" => "zh", "rum" => "ro", "cze" => "cs", "alb" => "sq", var x => x };
        try
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(code, predefinedOnly: true);
            var name = culture.DisplayName;
            return char.ToUpper(name[0]) + name[1..];
        }
        catch (System.Globalization.CultureNotFoundException) { return code; }
    }

    public IReadOnlyList<(int Id, string Name)> GetAudioTracks()
    {
        try
        {
            return Named(Player.AudioTrackDescription, "Traccia");
        }
        catch { return []; }
    }

    public int CurrentAudioTrack
    {
        get { try { return Player.AudioTrack; } catch { return -1; } }
        set { try { Player.SetAudioTrack(value); } catch { } }
    }

    public IReadOnlyList<(int Id, string Name)> GetSubtitleTracks()
    {
        try
        {
            var list = Named(Player.SpuDescription, "Sottotitoli");
            // Di quelli in un file a parte il nome lo sa solo Jellyfin.
            var outside = _tracks?.Outside ?? [];
            for (var i = 0; i < outside.Count && outside.Count <= list.Count; i++) list[^(outside.Count - i)] = (list[^(outside.Count - i)].Id, outside[i].Name);
            return list;
        }
        catch { return []; }
    }

    /// <summary>-1 = disattivati.</summary>
    public int CurrentSubtitle
    {
        get { try { return Player.Spu; } catch { return -1; } }
        set { try { Player.SetSpu(value); } catch { } }
    }

    /// <summary>null = automatico, altrimenti "16:9", "4:3"…</summary>
    public void Dispose()
    {
        _watchdog.Stop();
        _retryTimer.Stop();
        _url = null;
        PowerManagement.KeepAwake(false);
        // Stop può bloccare: in un thread a parte, con un limite di tempo per non bloccare la chiusura.
        Task.Run(() =>
        {
            try
            {
                Player.Stop();
                Player.Dispose();
                LibVLC.Dispose();
            }
            catch { }
        }).Wait(TimeSpan.FromSeconds(2));
    }
}

/// <summary>Evita che schermo e PC vadano in sospensione mentre si guarda un canale.</summary>
internal static class PowerManagement
{
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;
    private const uint EsDisplayRequired = 0x00000002;

    private static bool _active;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);

    public static void KeepAwake(bool on)
    {
        if (on == _active) return;
        _active = on;
        SetThreadExecutionState(on ? EsContinuous | EsSystemRequired | EsDisplayRequired : EsContinuous);
    }
}
