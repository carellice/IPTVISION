package com.carellice.iptvision.ui

import android.view.KeyEvent
import androidx.annotation.OptIn
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.focusable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.requiredWidth
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Replay
import androidx.compose.material.icons.filled.SkipNext
import androidx.compose.material.icons.filled.SkipPrevious
import androidx.compose.material.icons.filled.Star
import androidx.compose.material.icons.filled.StarBorder
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.nativeKeyCode
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.media3.common.C as MC
import androidx.media3.common.util.UnstableApi
import androidx.media3.ui.AspectRatioFrameLayout
import androidx.media3.ui.PlayerView
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.Playing
import com.carellice.iptvision.data.Channel
import com.carellice.iptvision.data.TextHelpers
import com.carellice.iptvision.player.PlaybackState
import kotlinx.coroutines.delay

// Il player sulla TV, come Netflix: in alto Indietro e Ricomincia, in basso il tasto tondo con la linea e sotto le
// pastiglie di audio e sottotitoli; ◀▶ scorrono il tempo e OK conferma. In diretta ▲▼ cambiano canale, ◀ apre l'elenco.

private class Btn(val label: String, val icon: ImageVector?, val on: Boolean = false, val run: () -> Unit)

/** Una voce dei pannelli; [run] null = titolo di un gruppo. */
private class Opt(val label: String, val sub: String? = null, val on: Boolean = false, val channel: Channel? = null, val run: (() -> Unit)?)

@OptIn(UnstableApi::class)
@Composable
fun TvPlayer(vm: AppViewModel) {
    val p = vm.playing ?: return
    val pc = vm.player
    val ch = (p as? Playing.Live)?.channel
    val ep = p as? Playing.Ep
    val view = LocalView.current
    val focus = remember { FocusRequester() }
    DisposableEffect(Unit) { view.keepScreenOn = true; onDispose { view.keepScreenOn = false } }
    LaunchedEffect(Unit) { runCatching { focus.requestFocus() } }

    var shown by remember { mutableStateOf(true) }      // qualcosa sopra il video
    var bar by remember { mutableStateOf(false) }        // comandi col fuoco; altrimenti solo le informazioni
    var row by remember { mutableIntStateOf(1) }         // 0 in alto, 1 play, 2 pastiglie
    var col by remember { mutableIntStateOf(0) }
    var scrub by remember { mutableStateOf<Long?>(null) }
    var pokes by remember { mutableIntStateOf(0) }
    var panel by remember { mutableStateOf<String?>(null) }
    var pick by remember { mutableIntStateOf(0) }
    var digits by remember { mutableStateOf("") }
    var stop by remember { mutableIntStateOf(0) }        // scelta sul conto alla rovescia
    var lastSeek by remember { mutableLongStateOf(0L) }
    var streak by remember { mutableIntStateOf(0) }

    fun info() { shown = true; pokes++ }
    fun open(name: String, at: Int) { panel = name; pick = at }
    fun shut() { shown = false; bar = false; scrub = null }

    val item = when (p) { is Playing.Live -> "c${p.channel.streamId}"; is Playing.Film -> p.movie.key; is Playing.Ep -> p.episode.key }
    LaunchedEffect(item) { info(); stop = 0 }
    LaunchedEffect(pc.state) { if (pc.state == PlaybackState.Reconnecting) info() }
    LaunchedEffect(shown, bar, pokes, pc.state, panel, scrub) {
        if (shown && panel == null && scrub == null && pc.state == PlaybackState.Playing) { delay(if (bar) 6000 else 4000); shut() }
    }
    LaunchedEffect(digits) { if (digits.isNotEmpty()) { delay(1500); digits.toIntOrNull()?.let { vm.playChannelNumber(it) }; digits = "" } }

    @Suppress("UNUSED_VARIABLE") val tv = pc.tracksVersion
    val audio = remember(pc.tracksVersion, item) { pc.tracks(MC.TRACK_TYPE_AUDIO) }
    val text = remember(pc.tracksVersion, item) { pc.tracks(MC.TRACK_TYPE_TEXT) }
    val sub = text.firstOrNull { it.selected }
    val top = listOfNotNull(
        Btn("Indietro", Icons.AutoMirrored.Filled.ArrowBack) { vm.back() },
        if (ch == null) Btn("Ricomincia", Icons.Default.Replay) { pc.seekTo(0); info() } else null,
        ch?.let { c -> (c.streamId in vm.favorites).let { f -> Btn(if (f) "Rimuovi dai preferiti" else "Aggiungi ai preferiti", if (f) Icons.Default.Star else Icons.Default.StarBorder) { vm.toggleFavorite(c) } } },
    )
    val pills = listOfNotNull(
        if (ch != null) Btn("Canali", null) { open("channels", p.playlist.indexOfFirst { it.streamId == ch.streamId }.coerceAtLeast(0)) } else null,
        if (ep != null) Btn("Episodi", null) { open("episodes", ep.episodes.indexOfFirst { it.id == ep.episode.id }.coerceAtLeast(0)) } else null,
        if (vm.previousEpisode() != null) Btn("Precedente", Icons.Default.SkipPrevious) { vm.playEpisodeOffset(-1) } else null,
        if (vm.nextEpisode() != null) Btn("Prossimo", Icons.Default.SkipNext) { vm.playEpisodeOffset(+1) } else null,
        if (vm.liveQualities().isNotEmpty()) Btn("Qualità", null) { open("quality", 0) } else null,
    ) + (if (audio.size in 2..(if (ep != null) 2 else 3)) audio.map { t -> Btn(t.label, null, t.selected) { pc.selectTrack(t) } } else emptyList()) + listOfNotNull(
        Btn(if (sub == null) "Audio e sottotitoli" else "Sottotitoli: ${sub.label}", null) { open("tracks", 1) },
        if (ch == null) Btn("Velocità ${speedText(pc.speed)}", null) { open("speed", speeds.indexOf(pc.speed).coerceAtLeast(0)) } else null,
    )
    val opts: List<Opt> = when (panel) {
        "channels" -> (p as? Playing.Live)?.playlist.orEmpty().map { c -> Opt((if (c.num > 0) "${c.num}  " else "") + c.name, vm.epg.nowNext(c).first?.title, c.streamId == ch?.streamId, c) { vm.playChannel(c, (p as Playing.Live).playlist) } }
        "episodes" -> ep?.episodes.orEmpty().map { e -> Opt("S${e.season}: E${e.number}  ${e.displayTitle}", e.durationText.ifEmpty { null }, e.id == ep?.episode?.id) { vm.playEpisode(ep!!.series, e, ep.episodes) } }
        "quality" -> vm.liveQualityIndex().let { now -> vm.liveQualities().map { (i, l) -> Opt(l, null, i == now) { vm.setLiveQuality(i) } } }
        "tracks" -> listOf(Opt("Audio", run = null)) + audio.map { t -> Opt(t.label, null, t.selected) { pc.selectTrack(t) } }.ifEmpty { listOf(Opt("Una sola traccia", null, true) {}) } +
            Opt("Sottotitoli", run = null) + Opt("Disattivati", null, sub == null) { pc.disableSubtitles() } + text.map { t -> Opt(t.label, null, t.selected) { pc.selectTrack(t) } }
        "speed" -> speeds.map { s -> Opt(speedText(s), if (s == 1f) "Normale" else null, s == pc.speed) { pc.changeSpeed(s) } }
        else -> emptyList()
    }

    val count = vm.nextEpisodeCountdown
    val soon = count == null && vm.nextEpisodeSoon

    /** Tenendo premuto, il salto cresce: 10 s, 30 s, 1 minuto. */
    fun seek(d: Int) {
        if (pc.durationMs <= 0) return
        val t = System.currentTimeMillis()
        streak = if (t - lastSeek < 300) streak + 1 else 0
        lastSeek = t
        val step = when { streak < 6 -> 10_000L; streak < 18 -> 30_000L; else -> 60_000L }
        scrub = ((scrub ?: pc.positionMs) + d * step).coerceIn(0, (pc.durationMs - 1000).coerceAtLeast(0))
        info()
    }

    val pad = Pad(
        key = { k ->
            val code = k.nativeKeyCode
            pokes++
            when {
                count != null -> when (k) { Key.DirectionLeft -> stop = 0; Key.DirectionRight -> stop = 1; Key.Back -> { vm.cancelCountdown(); vm.back() }; else -> {} }
                panel != null -> when (k) {
                    Key.DirectionDown -> pick = (pick + 1..opts.lastIndex).firstOrNull { opts[it].run != null } ?: pick
                    Key.DirectionUp -> pick = (pick - 1 downTo 0).firstOrNull { opts[it].run != null } ?: pick
                    Key.Back, Key.DirectionRight -> panel = null
                    else -> {}
                }
                k == Key.Back -> if (scrub != null) scrub = null else if (bar) shut() else vm.back()
                code == KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE || code == KeyEvent.KEYCODE_MEDIA_PLAY || code == KeyEvent.KEYCODE_MEDIA_PAUSE || k == Key.Spacebar -> { pc.togglePause(); info() }
                code == KeyEvent.KEYCODE_MEDIA_FAST_FORWARD -> { pc.seekBy(30_000); info() }
                code == KeyEvent.KEYCODE_MEDIA_REWIND -> { pc.seekBy(-30_000); info() }
                code == KeyEvent.KEYCODE_CHANNEL_UP || code == KeyEvent.KEYCODE_PAGE_UP || code == KeyEvent.KEYCODE_MEDIA_NEXT -> if (ch != null) vm.zap(+1) else vm.playEpisodeOffset(+1)
                code == KeyEvent.KEYCODE_CHANNEL_DOWN || code == KeyEvent.KEYCODE_PAGE_DOWN || code == KeyEvent.KEYCODE_MEDIA_PREVIOUS -> if (ch != null) vm.zap(-1) else vm.playEpisodeOffset(-1)
                code == KeyEvent.KEYCODE_INFO || code == KeyEvent.KEYCODE_GUIDE -> if (shown) shut() else info()
                ch != null && (code in KeyEvent.KEYCODE_0..KeyEvent.KEYCODE_9 || code in KeyEvent.KEYCODE_NUMPAD_0..KeyEvent.KEYCODE_NUMPAD_9) ->
                    if (digits.length < 5) digits += code - if (code >= KeyEvent.KEYCODE_NUMPAD_0) KeyEvent.KEYCODE_NUMPAD_0 else KeyEvent.KEYCODE_0
                !bar && ch != null -> when (k) {
                    Key.DirectionUp -> vm.zap(+1)
                    Key.DirectionDown -> vm.zap(-1)
                    Key.DirectionLeft -> open("channels", (p as Playing.Live).playlist.indexOfFirst { it.streamId == ch.streamId }.coerceAtLeast(0))
                    Key.DirectionRight -> info()
                    else -> {}
                }
                scrub != null || (!bar || row == 1) && ch == null && (k == Key.DirectionLeft || k == Key.DirectionRight) -> when (k) { Key.DirectionLeft -> seek(-1); Key.DirectionRight -> seek(+1); else -> {} }
                !bar -> if (k == Key.DirectionUp || k == Key.DirectionDown) { shown = true; bar = true; row = 1; col = 0 }
                k == Key.DirectionUp -> if (row > 0) { row--; col = 0 }
                k == Key.DirectionDown -> if (row < 2) { row++; col = 0 }
                k == Key.DirectionLeft -> if (row == 1) vm.zap(-1) else col = (col - 1).coerceAtLeast(0)
                k == Key.DirectionRight -> if (row == 1) vm.zap(+1) else col = (col + 1).coerceAtMost((if (row == 0) top else pills).lastIndex)
            }
            true
        },
        ok = {
            pokes++
            when {
                count != null -> if (stop == 0) vm.playEpisodeOffset(+1) else { vm.cancelCountdown(); vm.back() }
                panel != null -> { opts.getOrNull(pick)?.run?.invoke(); if (panel != "tracks") { panel = null; if (!bar) info() } }
                scrub != null -> { pc.seekTo(scrub!!); scrub = null; if (pc.state == PlaybackState.Paused) pc.togglePause() }
                soon && !bar -> vm.playEpisodeOffset(+1)
                !bar -> { shown = true; bar = true; row = 1; col = 0 }
                row == 1 -> pc.togglePause()
                else -> (if (row == 0) top else pills).getOrNull(col)?.run?.invoke()
            }
        },
        // Menu, o OK tenuto premuto: il canale va nei preferiti.
        hold = if (ch != null && panel == null) ({ vm.toggleFavorite(ch); vm.notice = if (ch.streamId in vm.favorites) "Aggiunto ai preferiti" else "Rimosso dai preferiti"; info() }) else null,
    )

    Box(Modifier.fillMaxSize().background(Color.Black).remote { pad }.focusRequester(focus).focusable()) {
        AndroidView(
            factory = { ctx ->
                PlayerView(ctx).apply {
                    useController = false
                    resizeMode = AspectRatioFrameLayout.RESIZE_MODE_FIT
                    setShutterBackgroundColor(android.graphics.Color.BLACK)
                    setKeepContentOnPlayerReset(true)
                    isFocusable = false
                    player = pc.player
                }
            },
            onRelease = { it.player = null },
            modifier = Modifier.fillMaxSize(),
        )
        AnimatedVisibility(shown, enter = fadeIn(tween(200)), exit = fadeOut(tween(250))) {
            Box(Modifier.fillMaxSize()) {
                Box(Modifier.fillMaxWidth().height(150.dp).background(Brush.verticalGradient(listOf(Color(0xB3000000), Color.Transparent))))
                Box(Modifier.align(Alignment.BottomCenter).fillMaxWidth().height(290.dp).background(Brush.verticalGradient(listOf(Color.Transparent, Color(0xE6000000)))))
                TopRow(top, if (bar && row == 0 && scrub == null) col else -1, bar && scrub == null)
                Names(vm, p)
                Timeline(vm, p, bar && row == 1, scrub)
                if (scrub == null) Pills(pills, if (bar && row == 2) col else -1, bar)
            }
        }
        if (pc.state == PlaybackState.Connecting || pc.state == PlaybackState.Buffering || pc.state == PlaybackState.Reconnecting) Column(Modifier.align(Alignment.Center), horizontalAlignment = Alignment.CenterHorizontally) {
            CircularProgressIndicator(Modifier.size(52.dp), color = C.Accent, strokeWidth = 5.dp)
            if (pc.state == PlaybackState.Reconnecting) NxText("Riconnessione… tentativo ${pc.attempt}", 14, modifier = Modifier.padding(top = 14.dp))
        }
        if (digits.isNotEmpty()) NxText(digits, 46, 800, modifier = Modifier.align(Alignment.TopEnd).padding(top = 70.dp, end = 48.dp))
        if (count != null) Box(Modifier.align(Alignment.BottomCenter).fillMaxWidth().height(290.dp).background(Brush.verticalGradient(listOf(Color.Transparent, Color(0xE6000000)))))
        if (count != null) vm.nextEpisode()?.let { n ->
            Column(Modifier.align(Alignment.BottomEnd).padding(40.dp), horizontalAlignment = Alignment.End) {
                NxText("Il prossimo episodio inizia tra $count s", 13, 600, Nx.Soft)
                NxText("S${n.season}: E${n.number}  ${n.displayTitle}", 18, 700, modifier = Modifier.padding(top = 4.dp, bottom = 14.dp))
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) { TvPill("Prossimo episodio", Icons.Default.PlayArrow, stop == 0); TvPill("Annulla", null, stop == 1) }
            }
        }
        if (soon && !bar && panel == null) Box(Modifier.align(Alignment.BottomEnd).padding(end = 40.dp, bottom = if (shown) 130.dp else 40.dp)) { TvPill("Prossimo episodio", Icons.Default.PlayArrow, true) }
        AnimatedVisibility(panel != null, enter = slideInHorizontally(tween(260)) { -it } + fadeIn(), exit = slideOutHorizontally(tween(220)) { -it } + fadeOut()) {
            var last by remember { mutableStateOf(opts) }
            if (panel != null) last = opts
            Panel(panelTitle(panel), last, pick)
        }
    }
}

private val speeds = listOf(0.5f, 0.75f, 1f, 1.25f, 1.5f, 2f)
private fun speedText(s: Float) = (if (s % 1f == 0f) "${s.toInt()}" else "$s".replace('.', ',')) + "x"
private fun panelTitle(p: String?) = when (p) { "channels" -> "Canali"; "episodes" -> "Episodi"; "quality" -> "Qualità"; "tracks" -> "Audio e sottotitoli"; "speed" -> "Velocità di riproduzione"; else -> "" }

/** Indietro, Ricomincia…: sotto quello scelto c'è scritto cosa fa. */
@Composable
private fun TopRow(l: List<Btn>, at: Int, visible: Boolean) {
    if (visible) Row(Modifier.offset(74.dp, 19.dp), Arrangement.spacedBy(26.dp)) {
        l.forEachIndexed { i, b ->
            Column(Modifier.width(34.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                val on = i == at
                Box(Modifier.size(34.dp).clip(CircleShape).background(if (on) C.Text else Color.Transparent), Alignment.Center) { Icon(b.icon!!, b.label, tint = if (on) Color.Black else C.Text, modifier = Modifier.size(22.dp)) }
                if (on) NxText(b.label, 11, 600, align = TextAlign.Center, modifier = Modifier.padding(top = 5.dp).requiredWidth(150.dp))
            }
        }
    }
}

@Composable
private fun BoxScope.Names(vm: AppViewModel, p: Playing) {
    Column(Modifier.align(Alignment.TopEnd).padding(top = 24.dp, end = 48.dp).width(430.dp), horizontalAlignment = Alignment.End) {
        val (a, b) = when (p) {
            is Playing.Film -> TextHelpers.withoutQuality(p.movie.name) to null
            is Playing.Ep -> TextHelpers.withoutQuality(p.series.name) to "S${p.episode.season}: E${p.episode.number}  ${p.episode.displayTitle}"
            is Playing.Live -> ((if (p.channel.num > 0) "${p.channel.num}  " else "") + p.channel.name) to vm.epg.nowNext(p.channel).second?.let { "Dopo, alle ${TextHelpers.clock(it.start)}: ${it.title}" }
        }
        NxText(a, 16, 700, align = TextAlign.End)
        if (b != null) NxText(b, 13, 500, Nx.Soft, align = TextAlign.End)
        if (vm.player.videoSize.isNotEmpty()) Box(Modifier.padding(top = 6.dp).border(1.dp, Nx.Soft, RoundedCornerShape(3.dp)).padding(horizontal = 4.dp)) { NxText(vm.player.videoSize, 9, 700, Nx.Soft) }
    }
}

@Composable
private fun Timeline(vm: AppViewModel, p: Playing, on: Boolean, scrub: Long?) {
    val pc = vm.player
    @Suppress("UNUSED_VARIABLE") val tick = vm.epgVersion
    val now = (p as? Playing.Live)?.let { vm.epg.nowNext(it.channel).first }
    if (now != null) NxText(now.title, 22, 800, modifier = Modifier.offset(74.dp, 372.dp).width(800.dp))
    if (p !is Playing.Live || now != null || on) {
        val at = scrub ?: pc.positionMs
        val part = if (p is Playing.Live) now?.progressAt(System.currentTimeMillis() / 1000) ?: 1f else if (pc.durationMs > 0) (at.toFloat() / pc.durationMs).coerceIn(0f, 1f) else 0f
        Row(Modifier.offset(74.dp, 416.dp).width(816.dp).height(50.dp), verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(50.dp).clip(CircleShape).background(if (on && scrub == null) C.Text else Color(0x4D6B6350)), Alignment.Center) {
                Icon(if (pc.state == PlaybackState.Paused) Icons.Default.PlayArrow else Icons.Default.Pause, if (pc.state == PlaybackState.Paused) "Riproduci" else "Pausa", tint = if (on && scrub == null) Color.Black else C.Text, modifier = Modifier.size(28.dp))
            }
            NxText(if (p is Playing.Live) now?.let { TextHelpers.clock(it.start) } ?: "In diretta" else TextHelpers.formatTime(at), 14, 600, align = TextAlign.Center, modifier = Modifier.width(80.dp))
            Box(Modifier.weight(1f).height(16.dp), Alignment.CenterStart) {
                Box(Modifier.fillMaxWidth().height(if (scrub != null) 5.dp else 3.dp).clip(CircleShape).background(Color(0x59FFFAF0)))
                Box(Modifier.fillMaxWidth(part).height(if (scrub != null) 5.dp else 3.dp).clip(CircleShape).background(C.Accent))
                if (scrub != null) Box(Modifier.fillMaxWidth(part), Alignment.CenterEnd) { Box(Modifier.size(15.dp).clip(CircleShape).background(C.Text)) }
            }
            NxText(if (p is Playing.Live) now?.let { TextHelpers.clock(it.stop) } ?: "" else if (pc.durationMs > 0) TextHelpers.formatTime(pc.durationMs - at) else "--:--", 14, 600, align = TextAlign.Center, modifier = Modifier.width(86.dp))
        }
        // Mentre si scorre: il punto scelto, in grande.
        if (scrub != null) Column(Modifier.offset(0.dp, 330.dp).fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally) {
            NxText(TextHelpers.formatTime(scrub), 40, 800)
            NxText("OK per riprendere da qui", 13, 500, Nx.Soft)
        }
    } else NxText("In diretta", 14, 700, modifier = Modifier.offset(74.dp, 430.dp))
}

@Composable
private fun Pills(l: List<Btn>, at: Int, visible: Boolean) {
    if (visible) Row(Modifier.offset(74.dp, 478.dp), Arrangement.spacedBy(8.dp)) {
        l.forEachIndexed { i, b ->
            val k by animateFloatAsState(if (i == at) 1f else 0f, tween(130), label = "opt")
            val ink = if (i == at) Color.Black else C.Text
            Row(
                Modifier.height(33.dp).clip(CircleShape).background(Color(0x806B6350)).background(C.Text.copy(alpha = k)).padding(horizontal = 14.dp)
                    .semantics { if (i == at) { contentDescription = b.label; liveRegion = LiveRegionMode.Polite } },
                verticalAlignment = Alignment.CenterVertically,
            ) { if (b.on) { Icon(Icons.Default.Check, "Scelto", tint = ink, modifier = Modifier.size(16.dp)); HSpace(6.dp) }; b.icon?.let { Icon(it, null, tint = ink, modifier = Modifier.size(18.dp)); HSpace(6.dp) }; NxText(b.label, 13, 600, ink) }
        }
    }
}

/** Canali, episodi, tracce: elenco a sinistra sopra il video. */
@Composable
private fun Panel(title: String, l: List<Opt>, at: Int) {
    Column(Modifier.fillMaxHeight().width(400.dp).background(Color(0xF20B0A08)).padding(start = 24.dp, end = 18.dp, top = 30.dp)) {
        NxText(title, 18, 700)
        VSpace(14.dp)
        val step = if (l.any { it.channel != null }) 52.dp else 41.dp
        val top by animateFloatAsState((at - 3).coerceAtLeast(0).toFloat(), Tv.move(), label = "panel")
        Box(Modifier.fillMaxSize().clipToBounds()) {
            for (i in (at - 9).coerceAtLeast(0)..(at + 13).coerceAtMost(l.lastIndex)) key(i) {
                val o = l[i]
                val on = i == at && o.run != null
                val ink = if (on) Color.Black else C.Text
                Row(
                    Modifier.offset { IntOffset(0, (step * (i - top)).roundToPx()) }.fillMaxWidth().height(step - 4.dp).clip(RoundedCornerShape(if (o.channel != null) 8.dp else 20.dp)).background(if (on) C.Text else Color.Transparent).padding(horizontal = 12.dp)
                        .semantics { if (on) { contentDescription = o.label; liveRegion = LiveRegionMode.Polite } },
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    if (o.run == null) { NxText(o.label, 13, 600, C.Text2); return@Row }
                    if (o.channel != null) { ChannelArt(o.channel, Modifier.size(60.dp, 36.dp).clip(RoundedCornerShape(4.dp)), 9); HSpace(12.dp) }
                    Column(Modifier.weight(1f)) { NxText(o.label, 14, 600, ink); o.sub?.let { NxText(it, 11, color = if (on) Color(0xFF4A4335) else C.Text2) } }
                    if (o.on) Icon(Icons.Default.Check, "Scelto", tint = if (on) Color.Black else C.Accent, modifier = Modifier.size(18.dp))
                }
            }
        }
    }
}
