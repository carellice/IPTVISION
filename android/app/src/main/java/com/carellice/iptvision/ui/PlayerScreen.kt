package com.carellice.iptvision.ui

import android.app.Activity
import android.content.pm.ActivityInfo
import android.media.AudioManager
import android.view.WindowManager
import android.view.KeyEvent as AKey
import androidx.activity.compose.BackHandler
import androidx.annotation.OptIn
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.focusable
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.gestures.detectVerticalDragGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.VolumeUp
import androidx.compose.material.icons.filled.BrightnessMedium
import androidx.compose.material.icons.filled.FastForward
import androidx.compose.material.icons.filled.FastRewind
import androidx.compose.material.icons.filled.LockOpen
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.SkipNext
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.nativeKeyCode
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onKeyEvent
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.type
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.media3.common.util.UnstableApi
import androidx.media3.ui.AspectRatioFrameLayout
import androidx.media3.ui.PlayerView
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.Playing
import com.carellice.iptvision.player.PlaybackState
import com.carellice.iptvision.player.PlayerController
import kotlinx.coroutines.delay
import kotlin.math.abs
import kotlin.math.roundToInt

private enum class Overlay { None, Info, Controls }

/** Il video. Mentre si sceglie un punto ne mostra il fotogramma, in piccolo dove dice [small]; dietro resta quello da cui si è partiti. */
@OptIn(UnstableApi::class)
@Composable
internal fun VideoPicture(pc: PlayerController, small: Modifier) {
    val preview = pc.previewing
    if (preview) pc.still?.let { Image(it.asImageBitmap(), null, Modifier.fillMaxSize().drawWithContent { drawContent(); drawRect(Color(0x99000000)) }, contentScale = ContentScale.Fit) }
    AndroidView(
        factory = { ctx ->
            PlayerView(ctx).apply {
                useController = false
                resizeMode = AspectRatioFrameLayout.RESIZE_MODE_FIT
                setShutterBackgroundColor(android.graphics.Color.BLACK)
                setKeepContentOnPlayerReset(true)
                isFocusable = false
                player = pc.player
                pc.view = this
            }
        },
        onRelease = { it.player = null; if (pc.view === it) pc.view = null },
        modifier = if (preview) small.border(2.dp, C.Text) else Modifier.fillMaxSize(),
    )
}

@Composable
fun PlayerScreen(vm: AppViewModel) {
    val p = vm.playing ?: return
    val pc = vm.player
    val live = p is Playing.Live
    val activity = LocalContext.current as Activity
    val view = LocalView.current

    // Telefono: orizzontale e a schermo intero finché si guarda.
    DisposableEffect(Unit) {
        val window = activity.window
        val ctl = WindowCompat.getInsetsController(window, view)
        ctl.systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        ctl.hide(WindowInsetsCompat.Type.systemBars())
        view.keepScreenOn = true
        val old = activity.requestedOrientation
        activity.requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
        onDispose {
            ctl.show(WindowInsetsCompat.Type.systemBars())
            view.keepScreenOn = false
            // La luminosità scelta col gesto vale solo nel player.
            window.attributes = window.attributes.apply { screenBrightness = WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE }
            activity.requestedOrientation = old
        }
    }

    var overlay by remember { mutableStateOf(Overlay.Info) }
    var interaction by remember { mutableIntStateOf(0) }
    var page by remember { mutableStateOf<PlayerPage?>(null) }
    var digits by remember { mutableStateOf("") }
    val rootFocus = remember { FocusRequester() }
    // Gesto stile VLC sul telefono: (true = volume / false = luminosità, livello 0..1).
    var gesture by remember { mutableStateOf<Pair<Boolean, Float>?>(null) }
    LaunchedEffect(gesture) { if (gesture != null) { delay(900); gesture = null } }
    // Telefono: comandi bloccati (tocchi, gesti e Indietro). Un tocco mostra per poco il lucchetto per sbloccare.
    var locked by remember { mutableStateOf(false) }
    var unlockShown by remember { mutableStateOf(false) }
    var lockTaps by remember { mutableIntStateOf(0) }
    LaunchedEffect(unlockShown, lockTaps) { if (unlockShown) { delay(3000); unlockShown = false } }

    fun show(o: Overlay) { overlay = o; interaction++ }

    // Le informazioni compaiono a ogni cambio di canale/episodio e spariscono da sole.
    val itemKey = when (p) { is Playing.Live -> "c${p.channel.streamId}"; is Playing.Film -> p.movie.key; is Playing.Ep -> p.episode.key }
    LaunchedEffect(itemKey) { if (overlay == Overlay.None) show(Overlay.Info) }
    LaunchedEffect(overlay, interaction, pc.state) {
        if (overlay != Overlay.None && pc.state == PlaybackState.Playing && page == null) {
            delay(if (overlay == Overlay.Info) 4000 else 6000)
            overlay = Overlay.None
        }
    }
    LaunchedEffect(Unit) { runCatching { rootFocus.requestFocus() } }
    LaunchedEffect(digits) {
        if (digits.isEmpty()) return@LaunchedEffect
        delay(1500)
        digits.toIntOrNull()?.let { vm.playChannelNumber(it) }
        digits = ""
    }
    LaunchedEffect(vm.player.state) { if (pc.state == PlaybackState.Reconnecting) show(Overlay.Info) }

    // Telefono, film ed episodi: doppio tocco a destra o a sinistra = 10 secondi avanti o indietro, e ogni
    // tocco in più ne aggiunge altri 10. Ai lati il tocco singolo aspetta il secondo; al centro è immediato.
    var tapSide by remember { mutableIntStateOf(0) } // lato dell'ultimo tocco (-1, +1), finché ne può seguire un altro
    var skipped by remember { mutableIntStateOf(0) } // secondi saltati finora, col segno
    var sideTaps by remember { mutableIntStateOf(0) }
    fun toggleControls() = show(if (overlay != Overlay.None) Overlay.None else Overlay.Controls)
    LaunchedEffect(sideTaps) {
        if (tapSide == 0) return@LaunchedEffect
        delay(if (skipped == 0) 300 else 700)
        if (tapSide != 0 && skipped == 0) toggleControls()
        tapSide = 0; skipped = 0
    }
    fun onTap(side: Int) {
        when {
            locked -> { unlockShown = true; lockTaps++ }
            page != null -> { page = null; interaction++ }
            side == 0 -> { tapSide = 0; skipped = 0; toggleControls() }
            else -> {
                if (side == tapSide) { pc.seekBy(side * 10_000L); skipped += side * 10; interaction++ } else skipped = 0
                tapSide = side; sideTaps++
            }
        }
    }

    fun onBack() {
        when {
            locked -> { unlockShown = true; lockTaps++ }
            page != null -> { page = null; interaction++ }
            overlay == Overlay.Controls -> overlay = Overlay.None
            else -> vm.back()
        }
    }
    BackHandler { onBack() }

    Box(
        Modifier.fillMaxSize().background(Color.Black)
            // Il tasto Indietro del telecomando si gestisce qui: altrimenti Compose lo userebbe
            // prima per togliere il focus dal pannello aperto, che resterebbe a schermo.
            .onPreviewKeyEvent { e ->
                if (e.key != Key.Back) return@onPreviewKeyEvent false
                if (e.type == KeyEventType.KeyUp) onBack()
                true
            }
            .focusRequester(rootFocus)
            .focusable()
            .onKeyEvent { e ->
                if (e.type != KeyEventType.KeyDown) return@onKeyEvent false
                val code = e.key.nativeKeyCode
                // Tastiera, telecomando o auricolari collegati al telefono.
                if (locked || page != null) return@onKeyEvent false
                when (code) {
                    AKey.KEYCODE_DPAD_UP, AKey.KEYCODE_CHANNEL_UP, AKey.KEYCODE_PAGE_UP, AKey.KEYCODE_MEDIA_NEXT ->
                        if (live) vm.zap(+1) else if (code == AKey.KEYCODE_DPAD_UP) { pc.seekBy(60_000); show(Overlay.Info) } else vm.playEpisodeOffset(+1)
                    AKey.KEYCODE_DPAD_DOWN, AKey.KEYCODE_CHANNEL_DOWN, AKey.KEYCODE_PAGE_DOWN, AKey.KEYCODE_MEDIA_PREVIOUS ->
                        if (live) vm.zap(-1) else if (code == AKey.KEYCODE_DPAD_DOWN) { pc.seekBy(-60_000); show(Overlay.Info) } else vm.playEpisodeOffset(-1)
                    AKey.KEYCODE_DPAD_LEFT -> if (live) show(Overlay.Info) else { pc.seekBy(-10_000); show(Overlay.Info) }
                    AKey.KEYCODE_DPAD_RIGHT -> if (live) show(Overlay.Info) else { pc.seekBy(10_000); show(Overlay.Info) }
                    AKey.KEYCODE_MEDIA_FAST_FORWARD -> { pc.seekBy(30_000); show(Overlay.Info) }
                    AKey.KEYCODE_MEDIA_REWIND -> { pc.seekBy(-30_000); show(Overlay.Info) }
                    AKey.KEYCODE_DPAD_CENTER, AKey.KEYCODE_ENTER, AKey.KEYCODE_NUMPAD_ENTER -> show(Overlay.Controls)
                    AKey.KEYCODE_MEDIA_PLAY_PAUSE, AKey.KEYCODE_SPACE, AKey.KEYCODE_MEDIA_PLAY, AKey.KEYCODE_MEDIA_PAUSE -> { pc.togglePause(); show(Overlay.Info) }
                    AKey.KEYCODE_INFO, AKey.KEYCODE_GUIDE, AKey.KEYCODE_I -> show(if (overlay == Overlay.None) Overlay.Info else Overlay.None)
                    AKey.KEYCODE_MENU -> if (live) { vm.toggleFavorite((p as Playing.Live).channel); show(Overlay.Info) } else show(Overlay.Controls)
                    in AKey.KEYCODE_0..AKey.KEYCODE_9, in AKey.KEYCODE_NUMPAD_0..AKey.KEYCODE_NUMPAD_9 -> {
                        if (!live) return@onKeyEvent false
                        val d = if (code >= AKey.KEYCODE_NUMPAD_0) code - AKey.KEYCODE_NUMPAD_0 else code - AKey.KEYCODE_0
                        if (digits.length < 5) digits += d
                    }
                    else -> return@onKeyEvent false
                }
                true
            }
            // Telefono: trascinando in verticale sulla metà destra cambia il volume, sulla sinistra la luminosità.
            .then(if (locked || !vm.settings.playerGestures) Modifier else Modifier.pointerInput(Unit) {
                var right = false
                var level = 0f
                detectVerticalDragGestures(
                    onDragStart = { o ->
                        right = o.x > size.width / 2
                        level = getLevel(activity, right)
                    },
                    onVerticalDrag = { change, dy ->
                        change.consume()
                        level = (level - dy / (size.height * 0.8f)).coerceIn(0f, 1f)
                        setLevel(activity, right, level)
                        gesture = right to level
                    },
                )
            })
            .semantics { onClick { onTap(0); true } }
            .pointerInput(live) {
                detectTapGestures { o -> onTap(if (live) 0 else if (o.x < size.width / 3) -1 else if (o.x > size.width * 2 / 3) 1 else 0) }
            },
    ) {
        VideoPicture(pc, Modifier.align(Alignment.BottomCenter).padding(bottom = 140.dp).size(224.dp, 126.dp))

        val waiting = @Composable { if (pc.state == PlaybackState.Connecting || pc.state == PlaybackState.Buffering || pc.state == PlaybackState.Reconnecting) {
            Column(Modifier.align(Alignment.Center), horizontalAlignment = Alignment.CenterHorizontally) {
                CircularProgressIndicator(Modifier.size(56.dp), color = C.Accent, strokeWidth = 5.dp)
                if (pc.state == PlaybackState.Reconnecting) {
                    VSpace(12.dp)
                    Text("Riconnessione… tentativo ${pc.attempt}", color = Color.White, modifier = Modifier.background(Color(0x99000000), RoundedCornerShape(8.dp)).padding(10.dp, 6.dp))
                }
            }
        } }
        gesture?.let { (vol, lvl) ->
            Row(
                Modifier.align(Alignment.Center).background(Color(0xAA000000), RoundedCornerShape(12.dp)).padding(18.dp, 10.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(if (vol) Icons.AutoMirrored.Filled.VolumeUp else Icons.Filled.BrightnessMedium, null, tint = Color.White, modifier = Modifier.size(28.dp))
                Text("  ${(lvl * 100).roundToInt()}%", color = Color.White, fontSize = 22.sp, fontWeight = FontWeight.Bold)
            }
        }

        if (skipped != 0) {
            Column(
                Modifier.align(if (skipped > 0) Alignment.CenterEnd else Alignment.CenterStart).safeDrawingPadding().padding(horizontal = 56.dp)
                    .background(Color(0xAA000000), RoundedCornerShape(12.dp)).padding(18.dp, 10.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
            ) {
                Icon(if (skipped > 0) Icons.Default.FastForward else Icons.Default.FastRewind, null, tint = Color.White, modifier = Modifier.size(32.dp))
                Text("${if (skipped > 0) "+" else "−"}${abs(skipped)} s", color = Color.White, fontSize = 18.sp, fontWeight = FontWeight.Bold)
            }
        }

        if (digits.isNotEmpty()) {
            Text(digits, color = Color.White, fontSize = 48.sp, fontWeight = FontWeight.Bold,
                modifier = Modifier.align(Alignment.TopEnd).safeDrawingPadding().padding(28.dp).background(Color(0xAA000000), RoundedCornerShape(12.dp)).padding(18.dp, 6.dp))
        }

        AnimatedVisibility(overlay != Overlay.None && !locked, enter = fadeIn(), exit = fadeOut(), modifier = Modifier.fillMaxSize()) {
            PhoneControls(vm, p, page, { page = it }, { getLevel(activity, it) }, { vol, v -> setLevel(activity, vol, v) }, { interaction++ },
                { locked = true; overlay = Overlay.None; unlockShown = true; lockTaps++ })
        }

        waiting() // sopra il velo dei comandi

        AnimatedVisibility(page != null && page != PlayerPage.Speed, enter = fadeIn(), exit = fadeOut()) {
            var last by remember { mutableStateOf(page) }
            if (page != null) last = page
            last?.let { PhonePlayerPage(vm, p, it) { page = null; interaction++ } }
        }

        if (!locked && page == null) {
            vm.nextEpisodeCountdown?.let { s -> NextEpisodeCard(vm, s, Modifier.align(Alignment.BottomEnd)) }
                ?: NextEpisodeButton(vm, raised = overlay != Overlay.None, Modifier.align(Alignment.BottomEnd))
        }

        AnimatedVisibility(locked && unlockShown, enter = fadeIn(), exit = fadeOut(), modifier = Modifier.align(Alignment.TopStart)) {
            Row(
                Modifier.safeDrawingPadding().padding(20.dp).clip(RoundedCornerShape(50)).background(Color(0xAA000000))
                    .clickable { locked = false; unlockShown = false; show(Overlay.Controls) }.padding(16.dp, 10.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(Icons.Default.LockOpen, null, tint = Color.White, modifier = Modifier.size(24.dp))
                Text("  Sblocca", color = Color.White, fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
            }
        }
    }
}

/**
 * Ai titoli di coda di un episodio, come su Netflix: in basso a destra il pulsante per passare
 * subito al successivo.
 */
@Composable
private fun NextEpisodeButton(vm: AppViewModel, raised: Boolean, modifier: Modifier) {
    if (!vm.nextEpisodeSoon) return
    ActionButton(
        "Prossimo episodio", Icons.Default.SkipNext, primary = true,
        modifier = modifier.safeDrawingPadding().padding(end = 28.dp, bottom = if (raised) 116.dp else 28.dp),
    ) { vm.playEpisodeOffset(+1) }
}

/** Volume (0..1) del dispositivo, oppure luminosità del player (quella di sistema se non è stata cambiata). */
private fun getLevel(activity: Activity, volume: Boolean): Float {
    if (!volume) return activity.window.attributes.screenBrightness.takeIf { it >= 0f } ?: 0.5f
    val audio = activity.getSystemService(AudioManager::class.java)
    return audio.getStreamVolume(AudioManager.STREAM_MUSIC).toFloat() / audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC)
}

private fun setLevel(activity: Activity, volume: Boolean, level: Float) {
    if (!volume) {
        activity.window.attributes = activity.window.attributes.apply { screenBrightness = level.coerceAtLeast(0.01f) }
        return
    }
    val audio = activity.getSystemService(AudioManager::class.java)
    audio.setStreamVolume(AudioManager.STREAM_MUSIC, (level * audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC)).roundToInt(), 0)
}

@Composable
private fun NextEpisodeCard(vm: AppViewModel, seconds: Int, modifier: Modifier) {
    val next = vm.nextEpisode() ?: return
    Column(modifier.safeDrawingPadding().padding(28.dp).width(360.dp).clip(skinCorners(16.dp)).background(Nx.Bar).padding(18.dp)) {
        Text("Prossimo episodio tra $seconds s", color = C.Text2, fontSize = 13.sp)
        Text("${next.label} · ${next.displayTitle}", color = Color.White, fontSize = 17.sp, fontWeight = FontWeight.SemiBold, maxLines = 2, overflow = TextOverflow.Ellipsis)
        VSpace(12.dp)
        Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            ActionButton("Riproduci ora", Icons.Default.PlayArrow, primary = true) { vm.playEpisodeOffset(+1) }
            ActionButton("Annulla", null) { vm.cancelCountdown(); vm.back() }
        }
    }
}
