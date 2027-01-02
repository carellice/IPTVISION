package com.carellice.iptvision.ui

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.wrapContentHeight
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.outlined.PlaylistAdd
import androidx.compose.material.icons.automirrored.outlined.PlaylistPlay
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.EventRepeat
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Replay
import androidx.compose.material.icons.outlined.CalendarMonth
import androidx.compose.material.icons.outlined.Info
import androidx.compose.material.icons.outlined.VideoLibrary
import androidx.compose.material3.Icon
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import coil.compose.AsyncImage
import com.carellice.iptvision.ALL_ID
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.Screen
import com.carellice.iptvision.data.Channel
import com.carellice.iptvision.data.Entry
import com.carellice.iptvision.data.Episode
import com.carellice.iptvision.data.Movie
import com.carellice.iptvision.data.Programme
import com.carellice.iptvision.data.Series
import com.carellice.iptvision.data.TextHelpers
import com.carellice.iptvision.data.Title
import com.carellice.iptvision.data.Tmdb

// Le schede sulla TV: colonna di comandi a sinistra, scena a destra; episodi, titoli simili e guida in una lista a destra.

/** Un comando della colonna a sinistra: apre una pagina ([page]) o fa qualcosa; [hold] con OK tenuto premuto. */
private class Act(val label: String, val icon: ImageVector?, val page: String? = null, val mark: Boolean? = null, val hold: (() -> Unit)? = null, val run: () -> Unit = {})

/** Una pagina con la lista a destra. [groups]: le voci a sinistra (stagioni), ognuna col suo elenco; [hold] con OK tenuto premuto. */
private class Side(val groups: List<Pair<String, String?>>, val start: Pair<Int, Int> = 0 to 0, val pitch: Dp = 142.dp, val empty: String, val hold: ((Any) -> Unit)? = null, val items: (Int) -> List<Any>, val open: (Any) -> Unit)

@Composable
internal fun TvCard(vm: AppViewModel, front: Front, s: Screen, active: Boolean) = when (s) {
    is Screen.MovieDetail -> TvMovie(vm, front, s.movie, active)
    is Screen.SeriesDetail -> TvSeries(vm, front, s.series, active)
    is Screen.ChannelDetail -> TvChannel(vm, front, s.channel, s.playlist, active)
    else -> {}
}

@Composable
private fun TvMovie(vm: AppViewModel, front: Front, m: Movie, active: Boolean) {
    @Suppress("UNUSED_VARIABLE") val pv = vm.positionsVersion
    val info = vm.vodInfo
    val tm = rememberTmdb(vm, Tmdb.Kind.Movie, m.name, m.year, vm.jellyfin?.cardOf(m.key))
    val at = vm.positions.resumeMs(m.key)
    val p = vm.positions.progress(m.key)
    val more = if (m.jellyfin != null) vm.jellyfin?.similarTo(m.key).orEmpty() else remember(vm.movies, m.key) { vm.moviesFor(m.categoryId ?: ALL_ID).filter { it.item.variantKey != m.variantKey }.take(45).map { it.title() } }
    TvPlate(
        vm, front, active, tm, m.name, m.poster,
        meta = listOf("Film", info?.year ?: m.year ?: tm?.year, info?.duration, m.rating.takeIf { it > 0 }?.let { "★ %.1f".format(it) }), tech = info?.tech?.resolution,
        head = null, plot = TextHelpers.fullPlot(info?.plot, tm?.overview), cast = info?.cast,
        progress = if (at > 0 && p > 0f) p to "Ancora " + minutesText(((at / p - at) / 60000).toInt()) else null,
        acts = listOfNotNull(
            Act(if (at > 0) "Riprendi" else "Riproduci", Icons.Default.PlayArrow) { vm.playMovie(m) },
            if (at > 0) Act("Riproduci dall'inizio", Icons.Default.Replay) { vm.playMovie(m, fromStart = true) } else null,
            Act("Trama completa e altre info", Icons.Outlined.Info, "info"),
            Act("Altri contenuti simili", Icons.Outlined.VideoLibrary, "more"),
            vm.inMyList(m).let { Act(if (it) "Rimuovi da La mia lista" else "Aggiungi a La mia lista", null, mark = it, hold = { vm.choosePlaylists(m) }.takeIf { m.jellyfin == null }) { vm.toggleMyList(m) } },
            stateAct(vm, AppViewModel.MarkPick(m)),
            if (at > 0) Act("Rimuovi da Continua a guardare", Icons.Default.Close) { vm.removeMovieFromContinue(Entry(m, vm.movies?.items?.filter { it.variantKey == m.variantKey } ?: listOf(m))) } else null,
        ),
        sides = mapOf("more" to similarSide(vm, more)),
        facts = listOf("Trama" to TextHelpers.fullPlot(info?.plot, tm?.overview), "Regia" to info?.director, "Cast" to info?.cast, "Generi" to info?.genre, "Categoria" to vm.categoryOf(m), "File" to info?.tech?.let { t -> (listOfNotNull(t.resolution) + t.details).joinToString("  ·  ") }),
    )
}

@Composable
private fun TvSeries(vm: AppViewModel, front: Front, s: Series, active: Boolean) {
    @Suppress("UNUSED_VARIABLE") val pv = vm.positionsVersion
    val info = vm.seriesInfo
    val tm = rememberTmdb(vm, Tmdb.Kind.Tv, s.name, s.year, vm.jellyfin?.cardOf(s.key))
    val eps = info?.episodes ?: emptyList()
    val seasons = remember(eps) { eps.groupBy { it.season }.toList().sortedBy { TextHelpers.seasonOrder(it.first) } }
    val next = remember(eps, vm.positionsVersion) { vm.resumeEpisode(eps, s.seriesId) }
    val at = next?.let { vm.positions.resumeMs(it.key) } ?: 0L
    val p = next?.let { vm.positions.progress(it.key) } ?: 0f
    val more = if (s.jellyfin != null) vm.jellyfin?.similarTo(s.key).orEmpty() else remember(vm.series, s.key) { vm.seriesFor(s.categoryId ?: ALL_ID).filter { it.item.variantKey != s.variantKey }.take(45).map { it.title() } }
    val count = if (seasons.count { it.first != 0 } > 1) "${seasons.count { it.first != 0 }} stagioni" else if (eps.isNotEmpty()) "${eps.size} episodi" else null
    TvPlate(
        vm, front, active, tm, s.name, s.cover,
        meta = listOf("Serie", info?.year ?: s.year ?: tm?.year, count, s.rating.takeIf { it > 0 }?.let { "★ %.1f".format(it) }), tech = null,
        head = next?.takeIf { at > 0 || it !== eps.first() }?.let { "S${it.season}: E${it.number} \"${it.displayTitle}\"" },
        plot = next?.takeIf { at > 0 }?.plot?.ifBlank { null } ?: TextHelpers.fullPlot(info?.plot, s.plot, tm?.overview), cast = info?.cast,
        progress = if (at > 0 && p > 0f) p to "Ancora " + minutesText(((at / p - at) / 60000).toInt()) else null,
        acts = listOfNotNull(
            if (next != null) Act(if (at > 0) "Riprendi" else "Riproduci ${TextHelpers.seasonName(next.season)}: Ep. ${next.number}", Icons.Default.PlayArrow) { vm.playEpisode(s, next, eps) }
            else Act(if (vm.seriesInfoLoading) "Carico gli episodi…" else "Episodi non disponibili", Icons.Default.PlayArrow),
            if (at > 0) Act("Riproduci dall'inizio", Icons.Default.Replay) { vm.playEpisode(s, next!!, eps, fromStart = true) } else null,
            if (eps.isNotEmpty()) Act("Episodi e altro", Icons.AutoMirrored.Outlined.PlaylistPlay, "eps") else null,
            Act("Trama completa e altre info", Icons.Outlined.Info, "info"),
            Act("Altri contenuti simili", Icons.Outlined.VideoLibrary, "more"),
            vm.inMyList(s).let { Act(if (it) "Rimuovi da La mia lista" else "Aggiungi a La mia lista", null, mark = it, hold = { vm.choosePlaylists(s) }.takeIf { s.jellyfin == null }) { vm.toggleMyList(s) } },
            stateAct(vm, AppViewModel.MarkPick(s)),
            if (vm.toContinue(s)) Act("Rimuovi da Continua a guardare", Icons.Default.Close) { vm.removeSeriesFromContinue(Entry(s, vm.series?.items?.filter { it.variantKey == s.variantKey } ?: listOf(s))) } else null,
        ),
        sides = mapOf(
            "eps" to Side(seasons.map { (n, l) -> TextHelpers.seasonName(n) to "${l.size} episodi" },
                seasons.indexOfFirst { it.first == next?.season }.coerceAtLeast(0).let { i -> i to (seasons.getOrNull(i)?.second?.indexOfFirst { it.id == next?.id } ?: 0).coerceAtLeast(0) },
                empty = "Nessun episodio.", hold = { vm.markPick = AppViewModel.MarkPick(s, it as Episode) }, items = { seasons.getOrNull(it)?.second.orEmpty() }) { vm.playEpisode(s, it as Episode, eps) },
            "more" to similarSide(vm, more),
        ),
        facts = listOf("Trama" to TextHelpers.fullPlot(info?.plot, s.plot, tm?.overview), "Cast" to info?.cast, "Generi" to (info?.genre ?: s.genre), "Categoria" to vm.categoryOf(s)),
    )
}

@Composable
private fun TvChannel(vm: AppViewModel, front: Front, ch: Channel, playlist: List<Channel>, active: Boolean) {
    LaunchedEffect(ch) { vm.ensureShortEpg(ch) }
    @Suppress("UNUSED_VARIABLE") val tick = vm.epgVersion
    val now = vm.epg.nowNext(ch).first
    val guide = remember(ch, vm.epgVersion) { vm.epg.upcoming(ch, 40) }
    val more = remember(vm.live, ch) { vm.channelsFor(ch.categoryId ?: ALL_ID).filter { it.streamId != ch.streamId }.take(45) }
    val fav = ch.streamId in vm.favorites
    TvPlate(
        vm, front, active, null, now?.title ?: ch.name, null, channel = ch,
        meta = listOf("In diretta", ch.num.takeIf { it > 0 }?.toString(), ch.name, now?.timeRange), tech = null, head = null, plot = now?.description, cast = null,
        progress = now?.let { it.progressAt(System.currentTimeMillis() / 1000) to "Finisce alle ${TextHelpers.clock(it.stop)}" },
        acts = listOf(
            Act("Guarda in diretta", Icons.Default.PlayArrow) { vm.playChannel(ch, playlist) },
            Act("Guida TV", Icons.Outlined.CalendarMonth, "guide"),
            Act("Altri canali", Icons.Outlined.VideoLibrary, "more"),
            Act(if (fav) "Rimuovi dai preferiti" else "Aggiungi ai preferiti", null, mark = fav) { vm.toggleFavorite(ch) },
            Act("Aggiungi a una playlist", Icons.AutoMirrored.Outlined.PlaylistAdd) { vm.choosePlaylists(ch) },
        ),
        sides = mapOf(
            "guide" to Side(listOf("Guida TV" to null), pitch = 98.dp, empty = "La guida di questo canale non è disponibile.", items = { guide }) { if (it == now) vm.playChannel(ch, playlist) },
            "more" to Side(listOf("Altri canali" to "${more.size}"), empty = "Nessun altro canale.", items = { more }) { vm.playChannel(it as Channel, more) },
        ),
        facts = emptyList(),
    )
}

/** Visto, da vedere o da rivedere: dice lo stato e lo fa scegliere. */
private fun stateAct(vm: AppViewModel, t: AppViewModel.MarkPick) = vm.markOf(t).let { now ->
    Act(when (now) { AppViewModel.Mark.Seen -> "Segnato come visto"; AppViewModel.Mark.Again -> "Segnato da rivedere"; else -> "Segna come…" }, markIcon(now)) { vm.markPick = t }
}

private fun similarSide(vm: AppViewModel, l: List<Title>) = Side(listOf("Altri contenuti simili" to "${l.size} titoli"), empty = "Nessun titolo simile nella lista.", items = { l }) { vm.openTitle(it as Title) }

@Composable
private fun TvPlate(
    vm: AppViewModel, front: Front, active: Boolean, tm: Tmdb.Card?, name: String, poster: String?, channel: Channel? = null,
    meta: List<String?>, tech: String?, head: String?, plot: String?, cast: String?, progress: Pair<Float, String>?,
    acts: List<Act>, sides: Map<String, Side>, facts: List<Pair<String, String?>>,
) {
    val (art, ready) = rememberArt(vm, tm)
    var page by rememberSaveable { mutableStateOf<String?>(null) }
    var at by rememberSaveable { mutableIntStateOf(0) }
    val i = at.coerceIn(0, acts.lastIndex)
    Box(Modifier.fillMaxSize()) {
        // La scena in alto a destra, sfumata verso i testi.
        val dim by animateFloatAsState(if (page == null) 1f else 0.16f, tween(280), label = "scene")
        Box(Modifier.align(Alignment.TopEnd).width(590.dp).height(340.dp).graphicsLayer { alpha = dim }) {
            if (channel != null) ChannelArt(channel, Modifier.fillMaxSize(), 44)
            else AsyncImage(Tmdb.img(tm?.backdrop, "w1280") ?: poster, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop, alignment = Alignment.TopCenter)
            Box(Modifier.fillMaxSize().background(Brush.horizontalGradient(0f to Tv.Bg, 0.45f to Color.Transparent)))
            Box(Modifier.fillMaxSize().background(Brush.verticalGradient(0.45f to Color.Transparent, 1f to Tv.Bg)))
        }
        AnimatedContent(page, transitionSpec = { fadeIn(tween(240, 120)) togetherWith fadeOut(tween(120)) }, label = "page") { pg ->
            val on = active && pg == page
            val side = sides[pg]
            when {
                pg == "info" -> InfoPage(front, on, logo = { Logo(art, name, ready || tm == null, true) }, facts) { page = null }
                side != null -> SidePage(vm, front, on, side, tm, logo = { Logo(art, name, ready || tm == null, true); NxText(meta.filterNotNull().filter { it.isNotBlank() }.joinToString("  •  "), 12, 600, modifier = Modifier.padding(top = 8.dp)) }) { page = null }
                else -> {
                    SideEffect {
                        if (on) front.pad = Pad(
                            key = { k -> when (k) { Key.DirectionDown -> { at = (i + 1).coerceAtMost(acts.lastIndex); true }; Key.DirectionUp -> { at = (i - 1).coerceAtLeast(0); true }; else -> false } },
                            ok = { val a = acts[i]; if (a.page != null) page = a.page else a.run() },
                            hold = acts[i].hold,
                        )
                    }
                    // Con molti comandi la colonna sale: spariscono prima cast e trama.
                    val up by animateFloatAsState((i - 5).coerceAtLeast(0).toFloat(), Tv.move(), label = "up")
                    // Più alta dello schermo resta tale: senza, gli ultimi comandi si schiacciano nello spazio che avanza.
                    Column(Modifier.wrapContentHeight(Alignment.Top, unbounded = true).graphicsLayer { translationY = -up * 38.dp.toPx() }.padding(start = 22.dp, top = 30.dp).width(420.dp)) {
                        Logo(art, name, ready || tm == null, false)
                        Row(Modifier.padding(top = 14.dp), verticalAlignment = Alignment.CenterVertically) {
                            NxText(meta.filterNotNull().filter { it.isNotBlank() }.joinToString("  •  "), 13, 600)
                            if (tech != null) { HSpace(9.dp); Box(Modifier.border(1.dp, Nx.Soft, RoundedCornerShape(3.dp)).padding(horizontal = 4.dp)) { NxText(tech, 9, 700, Nx.Soft) } }
                        }
                        if (head != null) NxText(head, 14, 700, modifier = Modifier.padding(top = 12.dp))
                        plot?.ifBlank { null }?.let { NxText(it, 14, 500, lines = 3, modifier = Modifier.padding(top = if (head != null) 4.dp else 12.dp), lineHeight = 1.36f) }
                        cast?.ifBlank { null }?.let { NxText("Cast: $it", 12, color = Nx.Soft, modifier = Modifier.padding(top = 9.dp)) }
                        if (progress != null) Row(Modifier.padding(top = 14.dp).width(372.dp), verticalAlignment = Alignment.CenterVertically) { ProgressLine(progress.first, Modifier.weight(1f)); HSpace(12.dp); NxText(progress.second, 12, 600, Nx.Soft) }
                        VSpace(18.dp)
                        acts.forEachIndexed { n, a -> Line(a.label, "tieni premuto: playlist".takeIf { n == i && a.hold != null }, a.icon, n == i, 372.dp, mark = a.mark) }
                    }
                }
            }
        }
    }
}

@Composable
private fun Logo(art: Tmdb.Art?, name: String, ready: Boolean, small: Boolean) = Box(Modifier.height(if (small) 46.dp else 66.dp).fillMaxWidth(), Alignment.BottomStart) {
    if (art?.logo != null) AsyncImage(Tmdb.img(art.logo, "w500"), name, Modifier.widthIn(max = if (small) 200.dp else 340.dp).fillMaxSize(), contentScale = ContentScale.Fit, alignment = Alignment.BottomStart)
    else if (ready) NxText(name, if (small) 18 else 27, 900, lines = 2, lineHeight = 1.1f)
}

/** Una voce della colonna: pastiglia chiara se scelta, grigia se si è a destra. */
@Composable
private fun Line(label: String, sub: String?, icon: ImageVector?, on: Boolean, w: Dp, faded: Boolean = false, mark: Boolean? = null) {
    val k by animateFloatAsState(if (on) 1f else 0f, tween(130), label = "line")
    val ink = if (on && !faded) Color.Black else C.Text
    Row(
        Modifier.padding(bottom = 3.dp).width(w).height(35.dp).clip(CircleShape).background((if (faded) Color(0x4DFFFAF0) else C.Text).copy(alpha = (if (faded) 0.3f else 1f) * k)).padding(horizontal = 14.dp)
            .semantics { if (on) { contentDescription = label; liveRegion = LiveRegionMode.Polite } },
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (mark != null) { ListMark(mark, 20.dp, ink); HSpace(12.dp) }
        if (icon != null) { Icon(icon, null, tint = ink, modifier = Modifier.size(20.dp)); HSpace(12.dp) }
        NxText(label, 14, 600, ink, modifier = Modifier.weight(1f))
        if (sub != null) NxText(sub, 12, color = ink)
    }
}

/** Voci a sinistra, elenco a destra: quello scelto sta sempre in alto. */
@Composable
private fun SidePage(vm: AppViewModel, front: Front, on: Boolean, side: Side, tm: Tmdb.Card?, logo: @Composable () -> Unit, close: () -> Unit) {
    var group by rememberSaveable { mutableIntStateOf(side.start.first) }
    var at by rememberSaveable { mutableIntStateOf(side.start.second) }
    var right by rememberSaveable { mutableStateOf(true) }
    val g = group.coerceIn(0, side.groups.lastIndex.coerceAtLeast(0))
    val items = side.items(g)
    val i = at.coerceIn(0, items.lastIndex.coerceAtLeast(0))
    val there = right && items.isNotEmpty()
    // ▶ su un episodio o un programma apre la sua trama intera al posto dell'elenco; ▲▼ passano alle altre.
    var reading by rememberSaveable { mutableStateOf(false) }
    val o = items.getOrNull(i)
    val text = (when (o) { is Episode -> o.plot; is Programme -> o.description; else -> null })?.ifBlank { null }.takeIf { there }
    val read = reading && text != null
    fun season(n: Int) { if (n in side.groups.indices && n != g) { group = n; at = 0 } }
    SideEffect {
        if (on) front.pad = Pad(
            key = { k ->
                when (k) {
                    Key.Back -> { if (read) reading = false else close(); true }
                    Key.DirectionLeft -> { if (read) reading = false else right = false; true }
                    Key.DirectionRight -> { reading = text != null; right = true; true }
                    Key.DirectionDown -> { if (there) at = (i + 1).coerceAtMost(items.lastIndex) else season(g + 1); true }
                    Key.DirectionUp -> { if (there) at = (i - 1).coerceAtLeast(0) else season(g - 1); true }
                    else -> false
                }
            },
            ok = { if (there) side.open(items[i]) else right = true },
            hold = side.hold?.takeIf { there }?.let { h -> { h(items[i]) } },
        )
    }
    Box(Modifier.fillMaxSize()) {
        Column(Modifier.padding(start = 22.dp, top = 30.dp).width(330.dp)) {
            logo()
            VSpace(24.dp)
            val top by animateFloatAsState((g - 6).coerceAtLeast(0).toFloat(), Tv.move(), label = "seasons")
            Box(Modifier.fillMaxSize().clipToBounds()) {
                Column(Modifier.offset { IntOffset(0, -(38.dp * top).roundToPx()) }) {
                    side.groups.forEachIndexed { n, (label, sub) -> if (n in g - 14..g + 14) Line(label, sub, null, n == g, 290.dp, faded = there) else VSpace(38.dp) }
                }
            }
        }
        NxText(side.groups.getOrNull(g)?.first ?: "", 16, 600, modifier = Modifier.offset(388.dp, 38.dp))
        val hint = listOfNotNull("Tieni premuto OK per segnare l'episodio".takeIf { side.hold != null && items.isNotEmpty() }, if (read) "◀ elenco" else "▶ trama completa".takeIf { text != null })
        if (hint.isNotEmpty()) Box(Modifier.offset(388.dp, 41.dp).width(530.dp), Alignment.CenterEnd) { NxText(hint.joinToString("  ·  "), 12, color = C.Text2) }
        if (items.isEmpty()) NxText(side.empty, 14, color = C.Text2, modifier = Modifier.offset(388.dp, 76.dp))
        else if (read) Column(Modifier.offset(388.dp, 76.dp).width(530.dp)) {
            NxText(if (o is Episode) "${o.number}. ${o.displayTitle}" else (o as Programme).title, 16, 700, lines = 2)
            Whole(text!!, Modifier.padding(top = 10.dp).semantics { liveRegion = LiveRegionMode.Polite })
        }
        else key(g) { SideList(items, i, there, side.pitch) { SideCell(vm, it, tm) } }
    }
}

@Composable
private fun BoxScope.SideList(items: List<Any>, i: Int, on: Boolean, pitch: Dp, cell: @Composable (Any) -> Unit) {
    val pos = remember { Animatable(i.toFloat()) }
    LaunchedEffect(i) { pos.animateTo(i.toFloat(), Tv.move()) }
    val frame by animateFloatAsState(if (on) 1f else 0f, tween(140), label = "frame")
    Box(Modifier.padding(top = 66.dp).fillMaxSize().clipToBounds()) {
        for (n in (i - 2).coerceAtLeast(0)..(i + 6).coerceAtMost(items.lastIndex)) key(n) {
            Box(Modifier.offset { IntOffset(388.dp.roundToPx(), (4.dp + pitch * (n - pos.value)).roundToPx()) }.width(548.dp).height(pitch).graphicsLayer { if (n < pos.value) alpha = (1f - (pos.value - n) * 1.6f).coerceAtLeast(0f) }) { cell(items[n]) }
        }
        val first = items[i]
        if (first is Programme) Box(Modifier.offset(376.dp, 0.dp).size(560.dp, pitch - 8.dp).graphicsLayer { alpha = frame }.border(2.dp, C.Text, RoundedCornerShape(6.dp)))
        else Box(Modifier.offset(388.dp, 4.dp).size(231.dp, 130.dp).graphicsLayer { alpha = frame }.border(2.dp, C.Text, RoundedCornerShape(6.dp)))
    }
}

@Composable
private fun SideCell(vm: AppViewModel, o: Any, tm: Tmdb.Card?) {
    if (o is Programme) {
        val live = System.currentTimeMillis() / 1000 in o.start until o.stop
        Row(Modifier.padding(top = 6.dp)) {
            Column(Modifier.width(76.dp)) { NxText(TextHelpers.clock(o.start), 15, 700, if (live) C.Accent else C.Text); NxText("${(o.stop - o.start) / 60}m", 12, color = C.Text2) }
            Column(Modifier.weight(1f)) { NxText(o.title, 15, 700); o.description?.ifBlank { null }?.let { NxText(it, 12, color = Nx.Soft, lines = 3, modifier = Modifier.padding(top = 3.dp), lineHeight = 1.35f) } }
        }
        return
    }
    val t = o as? Title
    val card = t?.let { rememberTmdb(vm, it.kind, it.name, it.year, it.tmdb) }
    @Suppress("UNUSED_VARIABLE") val tick = vm.epgVersion
    val now = (o as? Channel)?.let { vm.epg.nowNext(it).first }
    Row(verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(231.dp, 130.dp).clip(RoundedCornerShape(5.dp))) {
            when (o) {
                is Channel -> ChannelArt(o, Modifier.fillMaxSize(), 20)
                is Episode -> {
                    Artwork(o.image ?: Tmdb.img(tm?.backdrop, "w300"), "", Modifier.fillMaxSize())
                    Box(Modifier.fillMaxSize().background(Brush.verticalGradient(0.6f to Color.Transparent, 1f to Color(0xB3000000))))
                    NxText("S${o.season}: E${o.number}", 13, 700, modifier = Modifier.align(Alignment.BottomStart).padding(8.dp))
                    val p = vm.positions.progress(o.key)
                    if (vm.isAgain(o.key)) Icon(Icons.Default.EventRepeat, "Da rivedere", tint = C.Accent, modifier = Modifier.align(Alignment.TopEnd).padding(7.dp).size(17.dp))
                    else if (p >= 1f) Icon(Icons.Default.CheckCircle, "Visto", tint = C.Accent, modifier = Modifier.align(Alignment.TopEnd).padding(7.dp).size(17.dp))
                    else if (p > 0f) ProgressLine(p, Modifier.align(Alignment.BottomCenter).fillMaxWidth())
                }
                else -> Artwork(Tmdb.img(card?.backdrop, "w300") ?: t?.poster, t?.name ?: "", Modifier.fillMaxSize(), fontSize = 14)
            }
        }
        Column(Modifier.padding(start = 18.dp).weight(1f), Arrangement.spacedBy(4.dp)) {
            NxText(when (o) { is Episode -> o.displayTitle; is Channel -> now?.title ?: o.name; else -> t!!.name }, 15, 700, lines = 2)
            if (o !is Episode) NxText(metaOf(vm, o, null), 12, color = C.Text2)
            (when (o) { is Episode -> o.plot; is Channel -> now?.description; else -> card?.overview })?.ifBlank { null }?.let { NxText(it, 12, color = Nx.Soft, lines = 4, lineHeight = 1.35f) }
            if (o is Episode && o.durationSecs > 0) NxText("(${minutesText(o.durationSecs / 60)})", 12, color = C.Text2)
        }
    }
}

// shortcut: oltre i duemila caratteri circa il testo si taglia, se capita serve farlo scorrere.
@Composable
private fun Whole(text: String, modifier: Modifier = Modifier) = if (text.length > 1100) NxText(text, 12, 500, lines = 24, modifier = modifier, lineHeight = 1.4f) else NxText(text, 15, 500, lines = 18, modifier = modifier, lineHeight = 1.45f)

/** Crediti e dettagli: a sinistra le voci, a destra il testo intero. */
@Composable
private fun InfoPage(front: Front, on: Boolean, logo: @Composable () -> Unit, facts: List<Pair<String, String?>>, close: () -> Unit) {
    val list = facts.filter { !it.second.isNullOrBlank() }
    var at by remember { mutableIntStateOf(0) }
    val i = at.coerceIn(0, list.lastIndex.coerceAtLeast(0))
    SideEffect {
        if (on) front.pad = Pad(
            key = { k -> when (k) { Key.Back -> { close(); true }; Key.DirectionDown -> { at = (i + 1).coerceAtMost(list.lastIndex.coerceAtLeast(0)); true }; Key.DirectionUp -> { at = (i - 1).coerceAtLeast(0); true }; else -> true } },
            ok = {},
        )
    }
    Box(Modifier.fillMaxSize()) {
        Column(Modifier.padding(start = 22.dp, top = 30.dp).width(330.dp)) { logo(); VSpace(24.dp); list.forEachIndexed { n, f -> Line(f.first, null, null, n == i, 290.dp) } }
        list.getOrNull(i)?.let { (k, v) ->
            Column(Modifier.offset(388.dp, 38.dp).width(530.dp)) {
                NxText(k, 16, 600)
                VSpace(14.dp)
                // Cast e generi uno sotto l'altro, su due colonne.
                val names = if (k == "Cast" || k == "Generi" || k == "Regia") v!!.split(',').map { it.trim() }.filter { it.isNotEmpty() } else emptyList()
                if (names.size > 1) Row { names.take(28).let { l -> l.chunked((l.size + 1) / 2) }.forEach { c -> Column(Modifier.weight(1f), Arrangement.spacedBy(9.dp)) { c.forEach { NxText(it, 14, 500) } } } }
                else Whole(v!!)
            }
        }
    }
}
