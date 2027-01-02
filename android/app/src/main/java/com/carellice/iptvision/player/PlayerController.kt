package com.carellice.iptvision.player

import android.content.Context
import android.graphics.Bitmap
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.view.PixelCopy
import android.view.SurfaceView
import androidx.annotation.OptIn
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.MimeTypes
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.common.TrackSelectionOverride
import androidx.media3.common.Tracks
import androidx.media3.common.util.UnstableApi
import androidx.media3.datasource.DefaultDataSource
import androidx.media3.datasource.DefaultHttpDataSource
import androidx.media3.datasource.ResolvingDataSource
import androidx.media3.exoplayer.DefaultRenderersFactory
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.SeekParameters
import androidx.media3.exoplayer.source.DefaultMediaSourceFactory
import androidx.media3.extractor.DefaultExtractorsFactory
import androidx.media3.ui.PlayerView
import com.carellice.iptvision.data.Jellyfin
import com.carellice.iptvision.data.Log
import com.carellice.iptvision.data.VpnGate
import com.carellice.iptvision.data.XtreamClient

enum class PlaybackState { Idle, Connecting, Buffering, Playing, Paused, Reconnecting }

data class TrackOption(val group: Tracks.Group, val index: Int, val label: String, val selected: Boolean)

/**
 * ExoPlayer con riconnessione automatica.
 * Un watchdog controlla che il flusso avanzi davvero: se si blocca senza errori
 * (caso tipico delle IPTV) il canale viene riaperto, aspettando un po' di più a ogni tentativo.
 */
@OptIn(UnstableApi::class)
class PlayerController(context: Context) {
    private val main = Handler(Looper.getMainLooper())

    val player: ExoPlayer

    var state by mutableStateOf(PlaybackState.Idle); private set
    var attempt by mutableIntStateOf(0); private set
    var positionMs by mutableLongStateOf(0L); private set
    var durationMs by mutableLongStateOf(0L); private set
    var bufferedPercent by mutableFloatStateOf(0f); private set
    var videoSize by mutableStateOf(""); private set
    var tracksVersion by mutableIntStateOf(0); private set
    /** Velocità di film ed episodi; un canale riparte sempre a 1. */
    var speed by mutableFloatStateOf(1f); private set

    fun changeSpeed(value: Float) { speed = value; player.setPlaybackSpeed(value) }

    /** Un film o un episodio è arrivato alla fine. */
    var onEnded: (() -> Unit)? = null

    /** Un film o un episodio non si apre nonostante i tentativi. */
    var onFailed: (() -> Unit)? = null

    private var url: String? = null
    /** Il titolo di Jellyfin in riproduzione: ha le sue scelte di audio e sottotitoli, e una versione convertita di riserva. */
    private var source: Jellyfin.Source? = null
    /** L'indirizzo a cui quelle scelte sono già state applicate: dopo decide chi guarda. */
    private var preset: String? = null
    /** I sottotitoli erano spenti prima di un titolo di Jellyfin: tornano così. */
    private var textOff: Boolean? = null
    // Le qualità dello stesso canale in diretta: se il flusso si blocca si passa alla successiva.
    private var urls: List<String> = emptyList()
    private var urlIndex = 0
    var isLive = true; private set
    private var resumeMs = 0L
    private var lastPos = -1L
    private var lastProgressAt = 0L
    private var startedAt = 0L
    private var userPaused = false
    private var everPlayed = false
    private var lastFrames = -1
    private var lastFrameAt = 0L

    init {
        val http = DefaultHttpDataSource.Factory()
            .setUserAgent(XtreamClient.USER_AGENT)
            .setAllowCrossProtocolRedirects(true)
            .setConnectTimeoutMs(10_000)
            .setReadTimeoutMs(15_000)
        // Impostazioni standard dell'estrattore TS: con FLAG_DETECT_ACCESS_UNITS e FLAG_ALLOW_NON_IDR_KEYFRAMES
        // i fotogrammi H.264 venivano spezzati male, il decoder smetteva di accettarli e l'immagine si fermava
        // (prima a scatti) mentre l'audio continuava.
        val extractors = DefaultExtractorsFactory()
        val renderers = DefaultRenderersFactory(context)
            .setExtensionRendererMode(DefaultRenderersFactory.EXTENSION_RENDERER_MODE_PREFER)
            .setEnableDecoderFallback(true)
        player = ExoPlayer.Builder(context, renderers)
            // DefaultDataSource: http per i flussi, file:// per film ed episodi scaricati.
            // ResolvingDataSource: "Solo con VPN" si controlla a ogni apertura e riconnessione del flusso.
            .setMediaSourceFactory(DefaultMediaSourceFactory(DefaultDataSource.Factory(context, ResolvingDataSource.Factory(http) { VpnGate.check(); it }), extractors))
            .setAudioAttributes(AudioAttributes.Builder().setUsage(C.USAGE_MEDIA).setContentType(C.AUDIO_CONTENT_TYPE_MOVIE).build(), true)
            .setHandleAudioBecomingNoisy(true)
            .build()

        player.addListener(object : Player.Listener {
            override fun onPlaybackStateChanged(s: Int) {
                Log.i("Player: stato $s, live=$isLive, tentativo $attempt")
                when (s) {
                    Player.STATE_ENDED -> {
                        if (url == null || scrub != null) return
                        // Un canale in diretta che "finisce" è un flusso caduto: si riapre.
                        if (isLive) scheduleRetry("flusso terminato") else { state = PlaybackState.Idle; onEnded?.invoke() }
                    }
                    Player.STATE_BUFFERING -> if (state != PlaybackState.Reconnecting && scrub == null) state = if (everPlayed) PlaybackState.Buffering else PlaybackState.Connecting
                    // Un salto che cade sul fotogramma già mostrato non ne avvisa: si capisce da qui che è arrivato.
                    Player.STATE_READY -> { updatePlayState(); scrubShown() }
                    else -> {}
                }
            }

            override fun onIsPlayingChanged(isPlaying: Boolean) = updatePlayState()

            override fun onPlayerError(error: PlaybackException) {
                Log.w("Errore di riproduzione: ${error.errorCodeName}", error)
                if (error.errorCode == PlaybackException.ERROR_CODE_BEHIND_LIVE_WINDOW) {
                    player.seekToDefaultPosition(); player.prepare(); return
                }
                // Rete caduta: la versione convertita non aiuta, si riprova con la stessa.
                val network = error.errorCode == PlaybackException.ERROR_CODE_IO_NETWORK_CONNECTION_FAILED || error.errorCode == PlaybackException.ERROR_CODE_IO_NETWORK_CONNECTION_TIMEOUT
                scheduleRetry("errore di riproduzione", switch = source == null || !network)
            }

            override fun onRenderedFirstFrame() = scrubShown()

            override fun onTracksChanged(tracks: Tracks) { tracksVersion++; applySource(tracks) }

            override fun onVideoSizeChanged(v: androidx.media3.common.VideoSize) {
                videoSize = if (v.height > 0) "${v.height}p" else ""
            }
        })
    }

    private fun updatePlayState() {
        if (url == null) return
        if (player.isPlaying) {
            everPlayed = true
            state = PlaybackState.Playing
            lastProgressAt = now()
        } else if (player.playbackState == Player.STATE_READY && !player.playWhenReady) {
            state = PlaybackState.Paused
        }
    }

    val isActive get() = url != null

    /** L'indirizzo che sta suonando adesso (dopo un cambio automatico di qualità può non essere il primo). */
    val currentUrl get() = url

    /** Un titolo di Jellyfin: il file com'è e, se il dispositivo non lo sa leggere, convertito da Jellyfin. */
    fun play(s: Jellyfin.Source, resumeMs: Long) {
        val off = player.trackSelectionParameters.disabledTrackTypes.contains(C.TRACK_TYPE_TEXT)
        play(s.url, live = false, resumeMs = resumeMs, alternates = listOfNotNull(s.converted), source = s)
        if (textOff == null) textOff = off
    }

    /** Si sta guardando la versione convertita da Jellyfin. */
    val converted get() = url != null && url == source?.converted

    /** Appena si conoscono le tracce: audio e sottotitoli scelti in Jellyfin, e la versione convertita se il video non si legge. */
    private fun applySource(tracks: Tracks) {
        val s = source ?: return
        val u = url ?: return
        if (tracks.isEmpty || preset == u) return
        preset = u
        // ExoPlayer non lo considera un errore: farebbe sentire il solo audio.
        if (!converted && s.converted != null && tracks.containsType(C.TRACK_TYPE_VIDEO) && !tracks.isTypeSupported(C.TRACK_TYPE_VIDEO)) {
            main.post { if (url == u) scheduleRetry("video non leggibile da questo dispositivo") }
            return
        }
        fun all(type: Int) = tracks.groups.filter { it.type == type }.flatMap { g -> (0 until g.length).map { g to it } }
        // I sottotitoli aggiunti hanno il loro numero per nome; quelli nel file si contano, come le tracce audio.
        val text = all(C.TRACK_TYPE_TEXT).let { l -> l.firstOrNull { (g, i) -> g.getTrackFormat(i).id?.endsWith(":${sideId(s.subtitle)}") == true } ?: if (converted) null else l.getOrNull(s.text) }
        player.trackSelectionParameters = player.trackSelectionParameters.buildUpon().apply {
            if (!converted) all(C.TRACK_TYPE_AUDIO).getOrNull(s.audio)?.let { (g, i) -> if (g.isTrackSupported(i)) setOverrideForType(TrackSelectionOverride(g.mediaTrackGroup, i)) }
            setTrackTypeDisabled(C.TRACK_TYPE_TEXT, text == null)
            text?.let { (g, i) -> setOverrideForType(TrackSelectionOverride(g.mediaTrackGroup, i)) }
        }.build()
    }

    private fun sideId(index: Int) = "jellyfin$index"

    fun play(url: String, live: Boolean, resumeMs: Long = 0, alternates: List<String> = emptyList(), source: Jellyfin.Source? = null) {
        main.removeCallbacks(retry)
        clearScrub()
        noPreview = false
        this.source = source
        preset = null
        if (source == null) textOff?.let { off ->
            player.trackSelectionParameters = player.trackSelectionParameters.buildUpon().setTrackTypeDisabled(C.TRACK_TYPE_TEXT, off).build()
            textOff = null
        }
        this.url = url
        urls = listOf(url) + alternates
        urlIndex = 0
        this.isLive = live
        if (live) changeSpeed(1f)
        this.resumeMs = resumeMs
        attempt = 0
        everPlayed = false
        userPaused = false
        positionMs = resumeMs
        durationMs = 0
        start()
    }

    private fun start() {
        val u = url ?: return
        val item = MediaItem.Builder().setUri(u).apply {
            if (u.substringBefore('?').endsWith(".m3u8", true)) setMimeType(MimeTypes.APPLICATION_M3U8)
            // Convertito da Jellyfin il video perde i sottotitoli che ha dentro: arrivano tutti a parte.
            source?.let { s ->
                setSubtitleConfigurations(s.subtitles.filter { it.external || u == s.converted }.map {
                    MediaItem.SubtitleConfiguration.Builder(Uri.parse(it.url)).setMimeType(MimeTypes.TEXT_VTT).setLanguage(it.language).setLabel(it.label).setId(sideId(it.index)).build()
                })
            }
        }.build()
        state = if (attempt > 0) PlaybackState.Reconnecting else PlaybackState.Connecting
        lastPos = -1
        startedAt = now()
        lastProgressAt = startedAt
        lastFrames = -1
        lastFrameAt = startedAt
        player.setMediaItem(item, if (isLive) C.TIME_UNSET else resumeMs)
        player.prepare()
        player.playWhenReady = !userPaused
    }

    private val retry = Runnable { if (url != null) start() }

    private fun scheduleRetry(reason: String, switch: Boolean = true) {
        if (url == null) return
        main.removeCallbacks(retry)
        // Un'anteprima non arriva: si torna al solo minutaggio, e si riapre da dove si era.
        if (scrub != null) noPreview = true
        if (!isLive) {
            val p = currentPosition()
            if (p > 0) resumeMs = p
            if (attempt >= 6) { stop(); onFailed?.invoke(); return }
        }
        attempt++
        state = PlaybackState.Reconnecting
        // Canale in più qualità: si riapre subito con la qualità successiva; dopo un giro completo si aspetta come sempre.
        val next = switch && urls.size > 1
        if (next) {
            urlIndex = (urlIndex + 1) % urls.size
            url = urls[urlIndex]
            Log.w("Passo alla qualità ${urlIndex + 1} di ${urls.size}")
        }
        val delay = if (next && attempt < urls.size) 300L else minOf(15_000L, 1000L shl minOf(attempt - 1, 4))
        Log.w("Riconnessione ($reason), tentativo $attempt tra ${delay}ms")
        player.stop()
        main.postDelayed(retry, delay)
    }

    private val watchdog = object : Runnable {
        override fun run() {
            main.postDelayed(this, 1000)
            if (url == null) return
            val pos = player.currentPosition
            if (!isLive) {
                positionMs = currentPosition()
                durationMs = player.duration.takeIf { it != C.TIME_UNSET && it > 0 } ?: 0
            }
            bufferedPercent = player.bufferedPercentage / 100f
            if (state == PlaybackState.Reconnecting && !player.isPlaying) return
            if (userPaused || (player.playbackState == Player.STATE_READY && !player.playWhenReady)) {
                lastProgressAt = now(); return
            }
            // Un flusso TS che smette di arrivare può restare "in riproduzione" con l'orologio che avanza
            // oltre i dati ricevuti: conta come avanzamento solo ciò che sta dentro il buffer.
            val starved = isLive && pos > player.bufferedPosition + 3000
            if (player.isPlaying && pos != lastPos && !starved) {
                lastPos = pos
                lastProgressAt = now()
                if (videoFrozen()) { scheduleRetry("video fermo, audio regolare"); return }
                // Dopo un minuto di visione regolare i tentativi ripartono da capo.
                if (attempt > 0 && now() - startedAt > 60_000) attempt = 0
                return
            }
            val limit = when {
                isLive && everPlayed -> 12_000L
                isLive -> 25_000L
                everPlayed -> 20_000L
                else -> 35_000L
            }
            if (now() - lastProgressAt > limit) scheduleRetry("flusso bloccato", switch = source == null)
        }
    }

    /**
     * Il tempo di riproduzione segue l'audio: se il video si blocca (per esempio dopo un salto
     * nei tempi del flusso TS, quando l'emittente riavvia la codifica) i fotogrammi arrivano "in ritardo"
     * e vengono scartati, l'immagine resta ferma e l'audio continua. Qui si contano i fotogrammi
     * davvero mostrati: se per 4 secondi non ne arriva nessuno mentre l'audio va avanti, si riapre il flusso.
     */
    private fun videoFrozen(): Boolean {
        if (player.videoFormat == null) return false // canale solo audio
        val counters = player.videoDecoderCounters ?: return false
        counters.ensureUpdated()
        val frames = counters.renderedOutputBufferCount
        val t = now()
        // Un decoder nuovo riparte da zero: conta come avanzamento.
        if (frames != lastFrames) {
            lastFrames = frames
            lastFrameAt = t
            return false
        }
        return everPlayed && t - startedAt > 8_000 && t - lastFrameAt > 4_000
    }

    init {
        main.post(watchdog)
    }

    // ---------- Il punto scelto scorrendo ----------
    // L'anteprima è il player stesso, in pausa e in piccolo: un secondo flusso non si può aprire, molti account
    // IPTV ne permettono uno solo, e sulle TV spesso il decoder è uno.

    /** Dove si vuole andare, mentre lo si sceglie. */
    var scrub by mutableStateOf<Long?>(null); private set
    /** Il video sta facendo da anteprima di [scrub]. */
    var previewing by mutableStateOf(false); private set
    /** Il fotogramma da cui si è partiti, da lasciare sullo sfondo. */
    var still by mutableStateOf<Bitmap?>(null); private set
    /** La vista che mostra il video. */
    var view: PlayerView? = null
    private var from = 0L
    private var wasPlaying = false
    private var asked = -1L
    private var waiting = false
    private var noPreview = false
    private val arrived: Runnable = Runnable { waiting = false; showScrub() }
    private fun scrubShown() { if (waiting) { main.removeCallbacks(arrived); arrived.run() } }

    fun scrubTo(ms: Long) {
        if (isLive || url == null) return
        val first = scrub == null
        if (first) { from = player.currentPosition; wasPlaying = player.playWhenReady }
        scrub = ms
        if (!first) { showScrub(); return }
        userPaused = true
        player.playWhenReady = false
        val s = view?.videoSurfaceView as? SurfaceView
        val b = if (s != null && s.width > 1 && s.height > 1 && s.holder.surface.isValid) Bitmap.createBitmap(s.width / 2, s.height / 2, Bitmap.Config.ARGB_8888) else null
        val start = { image: Bitmap? -> if (scrub != null && !previewing) { still = image; previewing = true; showScrub() } }
        try { if (b == null) start(null) else PixelCopy.request(s!!, b, { r -> start(b.takeIf { r == PixelCopy.SUCCESS }) }, main) } catch (_: IllegalArgumentException) { start(null) }
    }

    /** Un salto alla volta: il prossimo parte quando del precedente si è visto il fotogramma, così chi scorre veloce ne salta qualcuno. */
    private fun showScrub() {
        val to = scrub ?: return
        if (!previewing || waiting || noPreview || to == asked) return
        asked = to
        waiting = true
        // shortcut: si vede il fotogramma chiave più vicino, anche qualche secondo in là; se serve quello esatto si toglie, ma arriva più tardi.
        player.setSeekParameters(SeekParameters.CLOSEST_SYNC)
        player.seekTo(to)
        main.postDelayed(arrived, 3000)
    }

    /** Si va al punto scelto ([go]) o si torna dov'era. */
    fun endScrub(go: Boolean, play: Boolean = wasPlaying) {
        val to = if (go) scrub ?: return else if (scrub != null) from else return
        clearScrub()
        userPaused = !play
        seekTo(to)
        player.playWhenReady = play
    }

    private fun clearScrub() {
        main.removeCallbacks(arrived)
        scrub = null; previewing = false; still = null; waiting = false; asked = -1
        player.setSeekParameters(null)
    }

    fun togglePause() {
        if (url == null) return
        if (scrub != null) { endScrub(true, play = true); return }
        userPaused = player.playWhenReady
        player.playWhenReady = !userPaused
        if (userPaused) state = PlaybackState.Paused
    }

    fun seekBy(deltaMs: Long) {
        if (isLive || url == null) return
        val d = player.duration.takeIf { it != C.TIME_UNSET } ?: Long.MAX_VALUE
        scrub?.let { scrubTo((it + deltaMs).coerceIn(0, maxOf(0, d - 1000))); return }
        player.seekTo((player.currentPosition + deltaMs).coerceIn(0, maxOf(0, d - 1000)))
        positionMs = player.currentPosition
    }

    fun seekTo(ms: Long) {
        if (isLive || url == null) return
        player.seekTo(maxOf(0, ms))
        positionMs = ms
        // Se il flusso si sta riaprendo, riparte da qui.
        resumeMs = maxOf(0, ms)
    }

    fun stop() {
        main.removeCallbacks(retry)
        clearScrub()
        url = null
        changeSpeed(1f)
        player.stop()
        player.clearMediaItems()
        state = PlaybackState.Idle
        attempt = 0
    }

    fun currentPosition() = if (url == null) 0 else if (scrub != null) from else player.currentPosition
    fun currentDuration() = player.duration.takeIf { it != C.TIME_UNSET && it > 0 } ?: 0

    fun tracks(type: Int): List<TrackOption> {
        val out = ArrayList<TrackOption>()
        var n = 0
        for (g in player.currentTracks.groups) {
            if (g.type != type) continue
            for (i in 0 until g.length) {
                if (!g.isTrackSupported(i)) continue
                n++
                val f = g.getTrackFormat(i)
                val lang = f.language?.takeIf { it != "und" }?.let { java.util.Locale(it).displayLanguage.replaceFirstChar { c -> c.uppercase() } }
                val label = listOfNotNull(f.label, lang).distinct().joinToString(" · ").ifBlank { "Traccia $n" }
                out += TrackOption(g, i, label, g.isTrackSelected(i))
            }
        }
        return out
    }

    fun selectTrack(option: TrackOption) {
        player.trackSelectionParameters = player.trackSelectionParameters.buildUpon()
            .setTrackTypeDisabled(option.group.type, false)
            .setOverrideForType(TrackSelectionOverride(option.group.mediaTrackGroup, option.index))
            .build()
    }

    fun disableSubtitles() {
        player.trackSelectionParameters = player.trackSelectionParameters.buildUpon()
            .setTrackTypeDisabled(C.TRACK_TYPE_TEXT, true).build()
    }

    fun release() {
        main.removeCallbacksAndMessages(null)
        player.release()
    }

    private fun now() = System.currentTimeMillis()
}
