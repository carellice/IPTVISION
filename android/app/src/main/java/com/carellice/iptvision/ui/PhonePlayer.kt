package com.carellice.iptvision.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.drag
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.outlined.VolumeUp
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.outlined.KeyboardArrowDown
import androidx.compose.material.icons.outlined.KeyboardArrowUp
import androidx.compose.material.icons.outlined.LightMode
import androidx.compose.material.icons.outlined.LiveTv
import androidx.compose.material.icons.outlined.LockOpen
import androidx.compose.material.icons.outlined.SkipNext
import androidx.compose.material.icons.outlined.SkipPrevious
import androidx.compose.material.icons.outlined.Speed
import androidx.compose.material.icons.outlined.Subtitles
import androidx.compose.material.icons.outlined.VideoLibrary
import androidx.compose.material3.Icon
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.scale
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.media3.common.C as MC
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.Playing
import com.carellice.iptvision.data.Episode
import com.carellice.iptvision.data.TextHelpers
import com.carellice.iptvision.player.PlaybackState
import com.carellice.iptvision.player.PlayerController
import com.carellice.iptvision.player.TrackOption

// Comandi del player sul telefono, disposti come quelli di Netflix; PlayerScreen decide quando mostrarli.

internal enum class PlayerPage { Speed, Episodes, Channels, Tracks }

/** Margine laterale: sul telefono lascia fuori la fotocamera, come fa Netflix. */
private val Side: Dp @Composable get() = if (wide) 32.dp else 62.dp

@Composable
internal fun PhoneControls(vm: AppViewModel, p: Playing, page: PlayerPage?, open: (PlayerPage?) -> Unit, getLevel: (Boolean) -> Float, setLevel: (Boolean, Float) -> Unit, onAny: () -> Unit, onLock: () -> Unit) {
    val pc = vm.player
    val live = p as? Playing.Live
    val scrub = pc.scrub
    // Con l'anteprima del punto scelto lo sfondo è già scuro, e al centro c'è lei.
    Box(Modifier.fillMaxSize().background(if (pc.previewing) Color.Transparent else Color(0x8C000000))) {
        Row(Modifier.fillMaxWidth().padding(start = Side - 12.dp, end = Side - 12.dp, top = 6.dp), verticalAlignment = Alignment.CenterVertically) {
            NxIcon(Icons.AutoMirrored.Filled.ArrowBack, "Indietro") { vm.back() }
            HSpace(18.dp)
            Column(Modifier.weight(1f)) {
                @Suppress("UNUSED_VARIABLE") val tick = vm.epgVersion
                val (now, next) = live?.let { vm.epg.nowNext(it.channel) } ?: (null to null)
                NxText(when (p) {
                    is Playing.Live -> now?.title ?: p.channel.name
                    is Playing.Film -> TextHelpers.withoutQuality(p.movie.name)
                    is Playing.Ep -> "S${p.episode.season}:E${p.episode.number} \"${p.episode.displayTitle}\""
                }, 16, 600)
                if (live != null) NxText(listOfNotNull(listOfNotNull(live.channel.num.takeIf { it > 0 }, live.channel.name).joinToString(" "), next?.let { "Dopo, alle ${TextHelpers.clock(it.start)}: ${it.title}" }).joinToString("   •   "), 12, color = Nx.Soft)
            }
            if (pc.videoSize.isNotEmpty()) { Badge(pc.videoSize); HSpace(8.dp) }
            if (live != null) {
                val fav = live.channel.streamId in vm.favorites
                Box(Modifier.size(44.dp).tap(haptic = FirmHaptic) { onAny(); vm.toggleFavorite(live.channel) }.semantics { contentDescription = if (fav) "Togli dai preferiti" else "Aggiungi ai preferiti" }, Alignment.Center) { ListMark(fav, 26.dp) }
            }
            NxIcon(Icons.Outlined.LockOpen, "Blocca comandi", 24.dp, onClick = onLock)
        }

        if (scrub == null) LevelBar(Icons.Outlined.LightMode, "Luminosità", { getLevel(false) }, { setLevel(false, it) }, onAny, Modifier.align(Alignment.CenterStart).padding(start = Side + 14.dp))
        if (scrub == null && !vm.settings.playerGestures) LevelBar(Icons.AutoMirrored.Outlined.VolumeUp, "Volume", { getLevel(true) }, { setLevel(true, it) }, onAny, Modifier.align(Alignment.CenterEnd).padding(end = Side + 14.dp))

        val paused = pc.state == PlaybackState.Paused
        // Mentre carica, al centro c'è la rotella.
        val waiting = pc.state == PlaybackState.Connecting || pc.state == PlaybackState.Buffering || pc.state == PlaybackState.Reconnecting
        if (scrub == null) Row(Modifier.align(Alignment.Center).fillMaxWidth(0.52f), Arrangement.SpaceBetween, Alignment.CenterVertically) {
            if (live != null) Big(Icons.Outlined.KeyboardArrowDown, "Canale precedente", 48) { onAny(); vm.zap(-1) } else Skip(false) { onAny(); pc.seekBy(-10_000) }
            if (waiting) Box(Modifier.size(84.dp)) else Big(if (paused) Icons.Default.PlayArrow else Icons.Default.Pause, if (paused) "Riproduci" else "Pausa", 68) { onAny(); pc.togglePause() }
            if (live != null) Big(Icons.Outlined.KeyboardArrowUp, "Canale successivo", 48) { onAny(); vm.zap(+1) } else Skip(true) { onAny(); pc.seekBy(10_000) }
        }

        if (page == PlayerPage.Speed) SpeedLine(pc.speed) { onAny(); pc.changeSpeed(it) }
        else Column(Modifier.align(Alignment.BottomCenter).fillMaxWidth().padding(horizontal = Side).padding(bottom = 12.dp)) {
            if (live != null) {
                @Suppress("UNUSED_VARIABLE") val tick = vm.epgVersion
                val now = vm.epg.nowNext(live.channel).first
                Row(verticalAlignment = Alignment.CenterVertically) {
                    ProgressLine(now?.progressAt(System.currentTimeMillis() / 1000) ?: 1f, Modifier.weight(1f), height = 4.dp); HSpace(16.dp); LiveDot()
                }
                if (now != null) NxText(now.timeRange, 12, color = Nx.Soft, modifier = Modifier.padding(top = 6.dp))
            } else SeekBar(pc, onAny)
            Row(Modifier.fillMaxWidth().padding(top = 4.dp), Arrangement.SpaceEvenly) {
                if (live != null) Labeled(Icons.Outlined.LiveTv, "Canali") { open(PlayerPage.Channels) }
                // Con i due pulsanti degli episodi lo spazio è poco: della velocità resta il numero.
                else Labeled(Icons.Outlined.Speed, speedText(pc.speed).let { if (p is Playing.Ep) it else "Velocità ($it)" }, "Velocità") { onAny(); open(PlayerPage.Speed) }
                if (p is Playing.Ep && vm.previousEpisode() != null) Labeled(Icons.Outlined.SkipPrevious, "Prec. ep.", "Episodio precedente") { vm.playEpisodeOffset(-1) }
                if (p is Playing.Ep) Labeled(Icons.Outlined.VideoLibrary, "Episodi") { open(PlayerPage.Episodes) }
                Labeled(Icons.Outlined.Subtitles, if (vm.liveQualities().isEmpty()) "Audio e sottotitoli" else "Qualità, audio e sottotitoli") { open(PlayerPage.Tracks) }
                if (p is Playing.Ep && vm.nextEpisode() != null) Labeled(Icons.Outlined.SkipNext, "Pross. ep.", "Prossimo episodio") { vm.playEpisodeOffset(+1) }
            }
        }
    }
}

/** Le pagine nere sopra il video. */
@Composable
internal fun PhonePlayerPage(vm: AppViewModel, p: Playing, page: PlayerPage, close: () -> Unit) {
    when (page) {
        PlayerPage.Episodes -> if (p is Playing.Ep) EpisodesPage(vm, p, close)
        PlayerPage.Channels -> if (p is Playing.Live) ChannelsPage(vm, p, close)
        PlayerPage.Tracks -> TracksPage(vm, close)
        PlayerPage.Speed -> {}
    }
}

private fun speedText(s: Float) = (if (s % 1f == 0f) "${s.toInt()}" else "$s".replace('.', ',')) + "x"

@Composable
private fun Big(icon: ImageVector, desc: String, size: Int, onClick: () -> Unit) = Box(Modifier.size(84.dp).tap(onClick = onClick), Alignment.Center) { Icon(icon, desc, tint = C.Text, modifier = Modifier.size(size.dp)) }

/** Dieci secondi avanti o indietro: cerchio sottile aperto in alto, con la freccia. */
@Composable
private fun Skip(forward: Boolean, onClick: () -> Unit) = Box(Modifier.size(84.dp).tap(onClick = onClick).semantics { contentDescription = if (forward) "Avanti 10 s" else "Indietro 10 s" }, Alignment.Center) {
    Canvas(Modifier.size(36.dp).scale(if (forward) 1f else -1f, 1f)) {
        val w = 2.2.dp.toPx()
        val a = Size(size.width - w, size.height - w)
        drawArc(C.Text, -10f, 290f, false, Offset(w / 2, w / 2), a, style = Stroke(w, cap = StrokeCap.Round))
        val x = size.width * 0.9f; val y = size.height * 0.25f; val l = 7.dp.toPx()
        drawLine(C.Text, Offset(size.width * 0.67f, size.height * 0.06f), Offset(x, y), w, StrokeCap.Round)
        drawLine(C.Text, Offset(x, y), Offset(x, y - l), w, StrokeCap.Round)
        drawLine(C.Text, Offset(x, y), Offset(x - l, y), w, StrokeCap.Round)
    }
    NxText("10", 13, 700)
}

@Composable
private fun Labeled(icon: ImageVector, text: String, desc: String? = null, onClick: () -> Unit) = Row(Modifier.height(48.dp).tap(onClick = onClick).padding(horizontal = 8.dp), verticalAlignment = Alignment.CenterVertically) {
    Icon(icon, desc, tint = C.Text, modifier = Modifier.size(22.dp)); HSpace(8.dp); NxText(text, 14, 600)
}

/** Colonnina verticale di luminosità o volume, sempre a portata di pollice. */
@Composable
private fun LevelBar(icon: ImageVector, desc: String, get: () -> Float, set: (Float) -> Unit, onAny: () -> Unit, modifier: Modifier) {
    var v by remember { mutableFloatStateOf(get()) }
    val change by rememberUpdatedState { y: Float, h: Int -> v = (1f - y / h).coerceIn(0f, 1f); set(v); onAny() }
    Column(modifier, horizontalAlignment = Alignment.CenterHorizontally) {
        Icon(icon, desc, tint = C.Text, modifier = Modifier.size(22.dp))
        VSpace(6.dp)
        Canvas(Modifier.width(40.dp).height(118.dp).pointerInput(Unit) {
            awaitEachGesture {
                val d = awaitFirstDown(); d.consume(); change(d.position.y, size.height)
                drag(d.id) { it.consume(); change(it.position.y, size.height) }
            }
        }) {
            val w = 7.dp.toPx(); val x = (size.width - w) / 2; val r = CornerRadius(w / 2)
            drawRoundRect(Color(0x66FFFAF0), Offset(x, 0f), Size(w, size.height), r)
            drawRoundRect(C.Text, Offset(x, size.height * (1 - v)), Size(w, size.height * v), r)
        }
    }
}

/** Barra del tempo: parte vista oro col pallino, a destra quanto manca. Trascinando si vede il punto d'arrivo. */
@Composable
private fun SeekBar(pc: PlayerController, onAny: () -> Unit) {
    val dur = pc.durationMs
    val drag = pc.scrub
    val to by rememberUpdatedState { f: Float -> if (dur > 0) pc.scrubTo((f.coerceIn(0f, 1f) * (dur - 1000)).toLong().coerceAtLeast(0)); onAny() }
    val at = if (dur > 0) ((drag ?: pc.positionMs).toFloat() / dur).coerceIn(0f, 1f) else 0f
    if (drag != null) NxText(TextHelpers.formatTime((at * dur).toLong()), 18, 700, align = TextAlign.Center, modifier = Modifier.fillMaxWidth())
    Row(verticalAlignment = Alignment.CenterVertically) {
        Canvas(Modifier.weight(1f).height(36.dp).pointerInput(Unit) {
            awaitEachGesture {
                val d = awaitFirstDown(); d.consume()
                to(d.position.x / size.width)
                drag(d.id) { it.consume(); to(it.position.x / size.width) }
                pc.endScrub(true)
            }
        }) {
            val h = 4.dp.toPx(); val y = (size.height - h) / 2; val r = CornerRadius(h / 2)
            drawRoundRect(Color(0x59FFFAF0), Offset(0f, y), Size(size.width, h), r)
            drawRoundRect(Color(0x59FFFAF0), Offset(0f, y), Size(size.width * pc.bufferedPercent.coerceIn(0f, 1f), h), r)
            drawRoundRect(C.Accent, Offset(0f, y), Size(size.width * at, h), r)
            drawCircle(C.Accent, (if (drag != null) 11.dp else 8.5.dp).toPx(), Offset(size.width * at, size.height / 2))
        }
        HSpace(16.dp)
        NxText(if (dur > 0) TextHelpers.formatTime(((1 - at) * dur).toLong()) else "--:--", 14, 600)
    }
}

private val speeds = listOf(0.5f, 0.75f, 1f, 1.25f, 1.5f)

@Composable
private fun BoxScope.SpeedLine(now: Float, onPick: (Float) -> Unit) {
    Row(Modifier.align(Alignment.BottomCenter).fillMaxWidth(0.72f).padding(bottom = 18.dp)) {
        speeds.forEachIndexed { i, s ->
            val on = s == now
            Column(Modifier.weight(1f).tap { onPick(s) }, horizontalAlignment = Alignment.CenterHorizontally) {
                Canvas(Modifier.fillMaxWidth().height(34.dp)) {
                    val y = size.height / 2
                    drawLine(C.Text2, Offset(if (i == 0) size.width / 2 else 0f, y), Offset(if (i == speeds.lastIndex) size.width / 2 else size.width, y), 2.dp.toPx())
                    drawCircle(if (on) C.Text else C.Text2, (if (on) 10.dp else 5.dp).toPx(), Offset(size.width / 2, y))
                }
                NxText(speedText(s), 14, if (on) 700 else 500, if (on) C.Text else C.Text2)
                NxText(if (s == 1f) "Normale" else "", 12, color = C.Text2)
            }
        }
    }
}

@Composable
private fun BlackPage(title: String, close: () -> Unit, content: @Composable () -> Unit) {
    Column(Modifier.fillMaxSize().background(Color.Black).pointerInput(Unit) { awaitEachGesture { awaitFirstDown(false).consume() } }.padding(top = 6.dp)) {
        Row(Modifier.fillMaxWidth().padding(start = Side - 12.dp, end = Side), Arrangement.SpaceBetween, Alignment.CenterVertically) { NxIcon(Icons.AutoMirrored.Filled.ArrowBack, "Indietro", onClick = close); NxText(title, 16, 700) }
        content()
    }
}

@Composable
private fun EpisodesPage(vm: AppViewModel, p: Playing.Ep, close: () -> Unit) {
    val seasons = remember(p.episodes) { p.episodes.map { it.season }.distinct().sortedBy(TextHelpers::seasonOrder) }
    var season by remember { mutableIntStateOf(p.episode.season) }
    val list = p.episodes.filter { it.season == season }
    val state = rememberLazyListState(list.indexOfFirst { it.id == p.episode.id }.coerceAtLeast(0))
    val tm = rememberTmdb(vm, com.carellice.iptvision.data.Tmdb.Kind.Tv, p.series.name, p.series.year, vm.jellyfin?.cardOf(p.series.key))
    BlackPage(p.series.name, close) {
        if (seasons.size > 1) LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp), contentPadding = PaddingValues(horizontal = Side)) {
            itemsIndexed(seasons) { _, n -> Pill(TextHelpers.seasonName(n), n == season) { season = n } }
        }
        LazyRow(Modifier.padding(top = 12.dp), state, PaddingValues(horizontal = Side), horizontalArrangement = Arrangement.spacedBy(20.dp)) {
            itemsIndexed(list, key = { _, e -> e.id }) { _, ep -> EpisodeCard(vm, p, ep, com.carellice.iptvision.data.Tmdb.img(tm?.backdrop, "w300"), close) }
        }
    }
}

@Composable
private fun EpisodeCard(vm: AppViewModel, p: Playing.Ep, ep: Episode, scene: String?, close: () -> Unit) {
    val on = ep.id == p.episode.id
    val seen = vm.positions.progress(ep.key)
    Column(Modifier.width(if (wide) 300.dp else 228.dp).tap { close(); if (!on) vm.playEpisode(p.series, ep, p.episodes) }) {
        Box(Modifier.fillMaxWidth().aspectRatio(16f / 9f).clip(RoundedCornerShape(4.dp)), Alignment.Center) {
            Artwork(ep.image ?: scene ?: p.series.cover, ep.label, Modifier.fillMaxSize())
            if (!on) PlayRing(34.dp)
            if (seen > 0f && seen < 1f) ProgressLine(seen, Modifier.align(Alignment.BottomCenter).fillMaxWidth())
        }
        Row(Modifier.height(48.dp), verticalAlignment = Alignment.CenterVertically) {
            NxText("${ep.number}. ${ep.displayTitle}", 14, 600, lines = 2, modifier = Modifier.weight(1f))
            if (p.series.jellyfin == null) DownloadButton(vm, ep.key, compact = true) { vm.downloadEpisode(p.series, ep) }
        }
        Box(Modifier.fillMaxWidth().height(1.dp).background(Nx.Line))
        NxText(ep.durationText.replace(" min", "m"), 11, color = C.Text2, modifier = Modifier.padding(top = 6.dp))
        ep.plot?.ifBlank { null }?.let { LongText(it, 12, lines = 5, modifier = Modifier.padding(top = 4.dp)) }
    }
}

@Composable
private fun ChannelsPage(vm: AppViewModel, p: Playing.Live, close: () -> Unit) {
    val at = p.playlist.indexOfFirst { it.streamId == p.channel.streamId }.coerceAtLeast(0)
    val state = rememberLazyListState(at)
    BlackPage("Canali", close) {
        LazyRow(Modifier.padding(top = 24.dp), state, PaddingValues(horizontal = Side), horizontalArrangement = Arrangement.spacedBy(20.dp)) {
            itemsIndexed(p.playlist, key = { _, c -> c.streamId }) { i, ch ->
                @Suppress("UNUSED_VARIABLE") val tick = vm.epgVersion
                val now = vm.epg.nowNext(ch).first
                Column(Modifier.width(if (wide) 300.dp else 228.dp).tap { close(); if (i != at) vm.playChannel(ch, p.playlist) }) {
                    ChannelArt(ch, Modifier.fillMaxWidth().aspectRatio(16f / 9f).clip(RoundedCornerShape(4.dp))) { if (i == at) Box(Modifier.align(Alignment.TopStart).padding(8.dp)) { LiveDot() } }
                    NxText((if (ch.num > 0) "${ch.num}. " else "") + ch.name, 14, 600, modifier = Modifier.padding(vertical = 12.dp))
                    Box(Modifier.fillMaxWidth().height(1.dp).background(Nx.Line))
                    if (now != null) { NxText(now.timeRange, 11, color = C.Text2, modifier = Modifier.padding(top = 6.dp)); NxText(now.title, 12, color = C.Text2, lines = 3, modifier = Modifier.padding(top = 4.dp)) }
                }
            }
        }
    }
}

/** Colonne nere di scelte; valgono solo con Applica. */
@Composable
private fun TracksPage(vm: AppViewModel, close: () -> Unit) {
    val pc = vm.player
    @Suppress("UNUSED_VARIABLE") val v = pc.tracksVersion
    val audio = pc.tracks(MC.TRACK_TYPE_AUDIO)
    val text = pc.tracks(MC.TRACK_TYPE_TEXT)
    val qualities = vm.liveQualities()
    var a by remember { mutableIntStateOf(audio.indexOfFirst(TrackOption::selected)) }
    var t by remember { mutableIntStateOf(text.indexOfFirst(TrackOption::selected)) }
    val q0 = remember { vm.liveQualityIndex() }
    var q by remember { mutableIntStateOf(q0) }
    Box(Modifier.fillMaxSize().background(Color.Black).pointerInput(Unit) { awaitEachGesture { awaitFirstDown(false).consume() } }) {
        Row(Modifier.fillMaxSize().padding(start = 40.dp, end = 40.dp, top = 28.dp)) {
            if (qualities.isNotEmpty()) Choices("Qualità", qualities.map { it.second }, qualities.indexOfFirst { it.first == q }) { q = qualities[it].first }
            Choices("Audio", audio.map { it.label }.ifEmpty { listOf("Unica traccia") }, if (audio.isEmpty()) 0 else a) { if (audio.isNotEmpty()) a = it }
            Choices("Sottotitoli", listOf("Disattivati") + text.map { it.label }, t + 1) { t = it - 1 }
        }
        Box(Modifier.align(Alignment.BottomCenter).fillMaxWidth().height(76.dp).background(Brush.verticalGradient(listOf(Color.Transparent, Color.Black))))
        Row(Modifier.align(Alignment.BottomEnd).padding(end = 28.dp, bottom = 16.dp), Arrangement.spacedBy(8.dp)) {
            PagePill("Annulla", false, close)
            PagePill("Applica", true) {
                if (q != q0) vm.setLiveQuality(q)
                else {
                    audio.getOrNull(a)?.takeIf { !it.selected }?.let(pc::selectTrack)
                    if (t < 0) { if (text.any { it.selected }) pc.disableSubtitles() } else text.getOrNull(t)?.takeIf { !it.selected }?.let(pc::selectTrack)
                }
                close()
            }
        }
    }
}

@Composable
private fun RowScope.Choices(title: String, items: List<String>, at: Int, onPick: (Int) -> Unit) = Column(Modifier.weight(1f).fillMaxHeight()) {
    NxText(title, 18, 700)
    LazyColumn(contentPadding = PaddingValues(top = 10.dp, bottom = 80.dp)) {
        itemsIndexed(items) { i, s ->
            Row(Modifier.fillMaxWidth().height(48.dp).tap { onPick(i) }, verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.width(36.dp)) { if (i == at) Icon(Icons.Default.Check, "Scelto", tint = C.Text) }
                NxText(s, 15, 600, if (i == at) C.Text else Nx.Soft)
            }
        }
    }
}

@Composable
private fun PagePill(text: String, white: Boolean, onClick: () -> Unit) = Box(Modifier.height(40.dp).clip(CircleShape).tap(onClick = onClick).background(if (white) C.Text else Nx.BarOn).padding(horizontal = 18.dp), Alignment.Center) {
    NxText(text, 15, 700, if (white) Color.Black else C.Text)
}
