package com.carellice.iptvision.ui

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.PlaylistAdd
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.EventRepeat
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Replay
import androidx.compose.material.icons.outlined.FileDownload
import androidx.compose.material.icons.outlined.Folder
import androidx.compose.material3.Icon
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.unit.dp
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.filled.Close
import androidx.compose.ui.draw.blur
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.layout.onPlaced
import androidx.compose.ui.layout.positionInParent
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import coil.compose.AsyncImage
import com.carellice.iptvision.ALL_ID
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.data.Channel
import com.carellice.iptvision.data.Episode
import com.carellice.iptvision.data.Movie
import com.carellice.iptvision.data.Series
import com.carellice.iptvision.data.TextHelpers
import com.carellice.iptvision.data.Title
import com.carellice.iptvision.data.Tmdb

// Le schede di telefono e tablet: film, serie e canale, con la struttura di quelle di Netflix.

@Composable
private fun Frame(vm: AppViewModel, back: String?, scene: @Composable () -> Unit, content: LazyListScope.() -> Unit) {
    if (wide) {
        // Sul tablet: pannello al centro, dietro la scena sfocata; si chiude con la X o toccando fuori.
        Box(Modifier.fillMaxSize().tap(plain = true) { vm.back() }) {
            AsyncImage(back, null, Modifier.fillMaxSize().blur(60.dp), contentScale = ContentScale.Crop, alpha = 0.4f)
        }
        Box(Modifier.fillMaxSize().statusBarsPadding().padding(top = 18.dp), Alignment.TopCenter) {
            Box(Modifier.widthIn(max = 668.dp).fillMaxHeight().clip(RoundedCornerShape(topStart = 12.dp, topEnd = 12.dp)).background(Color(0xFF0C0A07)).pointerInput(Unit) {}) {
                LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(bottom = navSpace() - Nx.BarSpace + 24.dp)) {
                    item("scene") { scene() }
                    content()
                }
                Box(Modifier.align(Alignment.TopEnd).padding(8.dp).size(36.dp).clip(CircleShape).tap { vm.back() }.background(Color(0xB3242016)), Alignment.Center) { Icon(Icons.Default.Close, "Chiudi", tint = C.Text, modifier = Modifier.size(22.dp)) }
            }
        }
        return
    }
    Column(Modifier.fillMaxSize().statusBarsPadding()) {
        Box(Modifier.height(48.dp).padding(start = 4.dp), Alignment.Center) { NxIcon(Icons.AutoMirrored.Filled.ArrowBack, "Indietro", 24.dp) { vm.back() } }
        LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(bottom = navSpace())) {
            item("scene") { scene() }
            content()
        }
    }
}

@Composable
private fun Scene(tm: Tmdb.Card?, poster: String?, initials: String, onPlay: () -> Unit) {
    Box(Modifier.fillMaxWidth().aspectRatio(16f / 9f).tap(onClick = onPlay), Alignment.Center) {
        Artwork(Tmdb.img(tm?.backdrop, "w1280") ?: poster, initials, Modifier.fillMaxSize().rise(zoom = true), fontSize = 30)
        PlayRing(56.dp)
    }
}

/** I due pulsanti principali: uno sopra l'altro sul telefono, affiancati sul tablet. */
@Composable
private fun Duo(first: @Composable (Modifier) -> Unit, second: (@Composable (Modifier) -> Unit)?) {
    if (wide) Row(Modifier.padding(horizontal = 10.dp), Arrangement.spacedBy(12.dp)) { first(Modifier.weight(1f)); second?.invoke(Modifier.weight(1f)) }
    else Column(Modifier.padding(horizontal = 10.dp), Arrangement.spacedBy(8.dp)) { first(Modifier.fillMaxWidth()); second?.invoke(Modifier.fillMaxWidth()) }
}

@Composable
private fun Meta(year: String?, rating: Double, length: String?, name: String, tech: String? = null) {
    Row(Modifier.padding(start = 10.dp, end = 10.dp, top = 8.dp, bottom = 12.dp), Arrangement.spacedBy(9.dp), Alignment.CenterVertically) {
        year?.take(4)?.takeIf { it.isNotBlank() }?.let { NxText(it, 14, color = C.Text2) }
        if (rating > 0) Box(Modifier.clip(RoundedCornerShape(3.dp)).background(Nx.BarOn).padding(horizontal = 5.dp, vertical = 1.dp)) { NxText("★ %.1f".format(rating), 12, 500, C.Text) }
        length?.takeIf { it.isNotBlank() }?.let { NxText(it, 14, color = C.Text2) }
        val q = tech ?: Regex("\\b(4K|UHD|FHD|HD)\\b", RegexOption.IGNORE_CASE).find(name)?.value?.uppercase()
        if (q != null) Box(Modifier.border(1.dp, C.Text3, RoundedCornerShape(3.dp)).padding(horizontal = 4.dp)) { NxText(q, 10, 700, C.Text2) }
    }
}

@Composable
private fun Facts(vararg facts: Pair<String, String?>) = Column(Modifier.padding(start = 10.dp, end = 10.dp, top = 6.dp)) {
    facts.forEach { (k, v) -> if (!v.isNullOrBlank()) NxText("$k: $v", 12, color = C.Text2, lines = 2, modifier = Modifier.padding(top = 2.dp)) }
}

@Composable
private fun Action(icon: ImageVector, text: String, tint: Color = C.Text, onClick: () -> Unit) = Column(Modifier.width(96.dp).tap(onClick = onClick).padding(vertical = 12.dp), horizontalAlignment = Alignment.CenterHorizontally) {
    Icon(icon, null, tint = tint, modifier = Modifier.size(28.dp)); VSpace(5.dp); NxText(text, 11, color = C.Text2)
}

/** Visto, da vedere o da rivedere: mostra lo stato e lo fa scegliere. */
@Composable
private fun StateAction(vm: AppViewModel, t: AppViewModel.MarkPick) {
    val now = vm.markOf(t)
    val text = when (now) { AppViewModel.Mark.Seen -> "Visto"; AppViewModel.Mark.Again -> "Da rivedere"; else -> "Segna come" }
    Action(markIcon(now), text, if (now == AppViewModel.Mark.Seen || now == AppViewModel.Mark.Again) C.Accent else C.Text) { vm.markPick = t }
}

/** + e spunta. Legge lo stato qui dentro ([on]): al tocco si ridisegna solo il segno, non la scheda. */
@Composable
private fun MarkAction(text: String, on: () -> Boolean, onLong: (() -> Unit)? = null, onClick: () -> Unit) {
    val now = on()
    Column(Modifier.width(96.dp).tap(onLong, FirmHaptic, onClick = onClick).semantics { stateDescription = if (now) "Aggiunto" else "Non aggiunto" }.padding(vertical = 12.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        ListMark(now, 28.dp); VSpace(5.dp); NxText(text, 11, color = C.Text2)
    }
}

/** Le schede sotto la trama: la barretta oro sta sopra quella aperta e ci scorre. */
@Composable
private fun Tabs(names: List<String>, at: Int, onPick: (Int) -> Unit) {
    val spots = remember { mutableStateMapOf<Int, Pair<Float, Float>>() } // inizio e larghezza di ogni scheda
    val pos by animateFloatAsState(at.toFloat(), tween(260, easing = Nx.Ease), label = "tab")
    Row(Modifier.fillMaxWidth().padding(top = 4.dp, bottom = 6.dp).drawBehind { drawRect(Nx.Line, size = Size(size.width, 1.dp.toPx())) }.padding(horizontal = 10.dp).drawBehind {
        val a = spots[pos.toInt()] ?: return@drawBehind
        val b = spots[pos.toInt() + 1] ?: a
        val k = pos - pos.toInt()
        drawRect(C.Accent, Offset(a.first + (b.first - a.first) * k, 0f), Size(a.second + (b.second - a.second) * k, 4.dp.toPx()))
    }, Arrangement.spacedBy(22.dp)) {
        names.forEachIndexed { i, n ->
            Box(Modifier.onPlaced { spots[i] = it.positionInParent().x to it.size.width.toFloat() }.tap { onPick(i) }.padding(vertical = 14.dp)) { NxText(n, 14, 700, if (i == at) C.Text else C.Text2) }
        }
    }
}

private fun LazyListScope.similar(vm: AppViewModel, l: List<Title>) {
    if (l.isEmpty()) item { NxText("Nessun titolo simile nella lista.", 14, color = C.Text2, modifier = Modifier.padding(12.dp)) }
    items(l.chunked(3), key = { "sim" + it.first().key }) { Box(Modifier.animateItem(placementSpec = null)) { PosterLine(vm, it, side = 10.dp) } }
}

@Composable
private fun Info(vararg rows: Pair<String, String?>) = Column(Modifier.padding(horizontal = 10.dp), Arrangement.spacedBy(12.dp)) {
    rows.forEach { (k, v) -> if (!v.isNullOrBlank()) Column { NxText(k, 14, 700); NxText(v, 14, color = C.Text2, lines = 20) } }
}

@Composable
internal fun PhoneMovie(vm: AppViewModel, m: Movie) {
    @Suppress("UNUSED_VARIABLE") val pv = vm.positionsVersion
    val resume = vm.positions.resumeMs(m.key)
    val info = vm.vodInfo
    val tm = rememberTmdb(vm, Tmdb.Kind.Movie, m.name, m.year, vm.jellyfin?.cardOf(m.key))
    val jellyfin = m.jellyfin != null
    var tab by rememberSaveable { mutableIntStateOf(0) }
    val more = if (jellyfin) vm.jellyfin?.similarTo(m.key).orEmpty() else remember(vm.movies, m.key) { vm.moviesFor(m.categoryId ?: ALL_ID).filter { it.item.variantKey != m.variantKey }.take(45).map { it.title() } }
    Frame(vm, Tmdb.img(tm?.backdrop, "w300") ?: m.poster, { Scene(tm, m.poster ?: Tmdb.img(tm?.poster, "w500"), m.initials) { vm.playMovie(m) } }) {
        item("head") {
            Column(Modifier.rise(90)) {
                NxText(m.name, 26, 700, lines = 3, modifier = Modifier.padding(start = 10.dp, end = 10.dp, top = 14.dp), lineHeight = 1.15f)
                Meta(info?.year ?: m.year ?: tm?.year, m.rating, info?.duration, m.name, info?.tech?.resolution)
                Duo({ NxButton(if (resume > 0) "Riprendi" else "Riproduci", Icons.Default.PlayArrow, true, it) { vm.playMovie(m) } }, if (jellyfin) null else ({ DownloadButton(vm, m.key, modifier = it.height(if (wide) 40.dp else 48.dp)) { vm.downloadMovie(m) } }))
                if (resume > 0) Left(vm.positions.progress(m.key), left(info?.duration, vm.positions.progress(m.key), resume))
                (info?.plot?.ifBlank { null } ?: tm?.overview?.ifBlank { null })?.let { NxText(it, 14, lines = 12, modifier = Modifier.padding(start = 10.dp, end = 10.dp, top = 14.dp), lineHeight = 1.4f) }
                Facts("Con" to info?.cast, "Regia di" to info?.director)
                Row {
                    MarkAction("La mia lista", { vm.inMyList(m) }, { vm.choosePlaylists(m) }) { vm.toggleMyList(m) }
                    StateAction(vm, AppViewModel.MarkPick(m))
                    if (resume > 0) Action(Icons.Default.Replay, "Dall'inizio") { vm.playMovie(m, fromStart = true) }
                    if (!jellyfin) Action(Icons.Outlined.Folder, "Categoria") { vm.notice = "Categoria: " + vm.categoryOf(m) }
                }
                Tabs(listOf("Altri contenuti simili", "Dettagli"), tab) { tab = it }
            }
        }
        if (tab == 0) similar(vm, more)
        else item { Info("Cast" to info?.cast, "Regia" to info?.director, "Generi" to info?.genre, "Categoria" to vm.categoryOf(m), "File" to info?.tech?.let { t -> (listOfNotNull(t.resolution) + t.details).joinToString("  ·  ") }) }
    }
}

@Composable
private fun Left(p: Float, text: String) = Row(Modifier.padding(start = 10.dp, end = 10.dp, top = 12.dp), verticalAlignment = Alignment.CenterVertically) {
    ProgressLine(p, Modifier.weight(1f)); HSpace(12.dp); NxText(text, 12, color = C.Text2)
}

/** Quanto manca, dalla posizione e dalla parte già vista. */
private fun left(duration: String?, p: Float, at: Long): String {
    if (p <= 0f) return duration.orEmpty()
    val min = ((at / p - at) / 60000).toInt().coerceAtLeast(1)
    return "Tempo rimanente: " + (if (min >= 60) "${min / 60} h ${min % 60} m" else "$min m")
}

private fun minutes(ep: Episode) = ep.durationText.replace(" min", "m")

@Composable
internal fun PhoneSeries(vm: AppViewModel, s: Series) {
    @Suppress("UNUSED_VARIABLE") val pv = vm.positionsVersion
    val info = vm.seriesInfo
    val tm = rememberTmdb(vm, Tmdb.Kind.Tv, s.name, s.year, vm.jellyfin?.cardOf(s.key))
    val jellyfin = s.jellyfin != null
    val episodes = info?.episodes ?: emptyList()
    val seasons = remember(episodes) { episodes.map { it.season }.distinct().sortedBy(TextHelpers::seasonOrder) }
    val next = remember(episodes, vm.positionsVersion) { vm.resumeEpisode(episodes, s.seriesId) }
    var season by rememberSaveable { mutableIntStateOf(-1) }
    var tab by rememberSaveable { mutableIntStateOf(0) }
    LaunchedEffect(next) { if (season < 0 && next != null) season = next.season }
    val shown = episodes.filter { it.season == season }
    val more = if (jellyfin) vm.jellyfin?.similarTo(s.key).orEmpty() else remember(vm.series, s.key) { vm.seriesFor(s.categoryId ?: ALL_ID).filter { it.item.variantKey != s.variantKey }.take(45).map { it.title() } }
    val play = { if (next != null) vm.playEpisode(s, next, episodes) }
    val resume = next?.let { vm.positions.resumeMs(it.key) } ?: 0L
    Frame(vm, Tmdb.img(tm?.backdrop, "w300") ?: s.cover, { Scene(tm, s.cover ?: Tmdb.img(tm?.poster, "w500"), s.initials) { play() } }) {
        item("head") {
            Column(Modifier.rise(90)) {
                NxText(s.name, 26, 700, lines = 3, modifier = Modifier.padding(start = 10.dp, end = 10.dp, top = 14.dp), lineHeight = 1.15f)
                Meta(info?.year ?: s.year ?: tm?.year, s.rating, if (seasons.count { it != 0 } > 1) "${seasons.count { it != 0 }} stagioni" else if (episodes.isNotEmpty()) "${episodes.size} episodi" else null, s.name)
                if (next != null) Duo({ NxButton(if (resume > 0) "Riprendi" else "Riproduci", Icons.Default.PlayArrow, true, it) { play() } }, if (jellyfin) null else ({
                    if (vm.downloads.get(next.key) == null) NxButton("Scarica S${next.season}:E${next.number}", Icons.Outlined.FileDownload, false, it, Nx.Bar) { vm.downloadEpisode(s, next) }
                    else DownloadButton(vm, next.key, modifier = it.height(if (wide) 40.dp else 48.dp)) { vm.downloadEpisode(s, next) }
                })) else if (vm.seriesInfoLoading) Box(Modifier.padding(horizontal = 10.dp).fillMaxWidth().height(48.dp).clip(RoundedCornerShape(4.dp)).shimmer())
                if (next != null) {
                    NxText("S${next.season}:E${next.number} \"${next.displayTitle}\"", 14, 600, modifier = Modifier.padding(start = 10.dp, end = 10.dp, top = 14.dp))
                    if (resume > 0) Left(vm.positions.progress(next.key), left(minutes(next), vm.positions.progress(next.key), resume))
                }
                (next?.plot?.ifBlank { null } ?: info?.plot?.ifBlank { null } ?: s.plot?.ifBlank { null } ?: tm?.overview?.ifBlank { null })?.let { NxText(it, 14, lines = 8, modifier = Modifier.padding(start = 10.dp, end = 10.dp, top = 10.dp), lineHeight = 1.4f) }
                Facts("Con" to info?.cast)
                Row {
                    MarkAction("La mia lista", { vm.inMyList(s) }, { vm.choosePlaylists(s) }) { vm.toggleMyList(s) }
                    StateAction(vm, AppViewModel.MarkPick(s))
                    val missing = if (jellyfin) emptyList() else shown.filter { vm.downloads.get(it.key) == null }
                    if (missing.isNotEmpty()) Action(Icons.Outlined.FileDownload, "Scarica stagione") { missing.forEach { vm.downloadEpisode(s, it) } }
                    // Per ultima: sui telefoni stretti si stringe lei, che ha il nome più corto.
                    if (!jellyfin) Action(Icons.Outlined.Folder, "Categoria") { vm.notice = "Categoria: " + vm.categoryOf(s) }
                }
                Tabs(listOf("Episodi", "Altri contenuti simili", "Dettagli"), tab) { tab = it }
            }
        }
        when (tab) {
            0 -> {
                item("season") {
                    Row(Modifier.padding(start = 10.dp, end = 10.dp, bottom = 12.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
                        if (seasons.size > 1) DropChip(TextHelpers.seasonName(season), seasons.map { "$it" to TextHelpers.seasonName(it) }) { season = it.toInt() }
                        else NxText(s.name, 16, 600, C.Text2, modifier = Modifier.weight(1f, fill = false))
                        if (episodes.isNotEmpty()) NxText("Tieni premuto un episodio per segnarlo", 12, color = C.Text3, lines = 2)
                    }
                }
                if (info == null || episodes.isEmpty()) item {
                    if (vm.seriesInfoLoading) Loading("Caricamento episodi…", Modifier.fillMaxWidth().padding(30.dp)) else NxText(if (info == null) "Episodi non disponibili." else "Nessun episodio.", 14, color = C.Text2, modifier = Modifier.padding(10.dp))
                }
                items(shown, key = { it.id }) { Box(Modifier.animateItem(placementSpec = null)) { EpisodeItem(vm, s, it, episodes, tm) } }
            }
            1 -> similar(vm, more)
            else -> item { Info("Trama" to (info?.plot ?: s.plot), "Cast" to info?.cast, "Generi" to (info?.genre ?: s.genre), "Categoria" to vm.categoryOf(s)) }
        }
    }
}

@Composable
private fun EpisodeItem(vm: AppViewModel, s: Series, ep: Episode, all: List<Episode>, tm: Tmdb.Card?) {
    val p = vm.positions.progress(ep.key)
    val again = vm.isAgain(ep.key)
    Column(Modifier.tap(onLong = { vm.markPick = AppViewModel.MarkPick(s, ep) }) { vm.playEpisode(s, ep, all) }.padding(start = 10.dp, end = 4.dp, bottom = 20.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.width(if (wide) 190.dp else 130.dp).clip(RoundedCornerShape(4.dp)), Alignment.Center) {
                Artwork(ep.image ?: Tmdb.img(tm?.backdrop, "w300") ?: s.cover, ep.label, Modifier.fillMaxWidth().aspectRatio(16f / 9f), fontSize = 14)
                PlayRing(34.dp)
                if (p > 0f && p < 1f) ProgressLine(p, Modifier.align(Alignment.BottomCenter).fillMaxWidth())
            }
            Column(Modifier.weight(1f).padding(horizontal = 12.dp)) {
                NxText("${ep.number}. ${ep.displayTitle}", 15, 600, lines = 2)
                Row(Modifier.padding(top = 2.dp), Arrangement.spacedBy(6.dp), Alignment.CenterVertically) {
                    NxText(minutes(ep), 12, color = C.Text2)
                    if (again) Icon(Icons.Default.EventRepeat, "Da rivedere", tint = C.Accent, modifier = Modifier.size(15.dp))
                    else if (p >= 1f) Icon(Icons.Default.CheckCircle, "Visto", tint = C.Accent, modifier = Modifier.size(15.dp))
                }
            }
            if (s.jellyfin == null) DownloadButton(vm, ep.key, compact = true) { vm.downloadEpisode(s, ep) }
        }
        ep.plot?.ifBlank { null }?.let { NxText(it, 13, color = C.Text2, lines = 4, modifier = Modifier.padding(top = 8.dp, end = 6.dp), lineHeight = 1.4f) }
    }
}

/** La scheda di un canale: cosa c'è in onda e la guida, elencata come gli episodi. */
@Composable
internal fun PhoneChannel(vm: AppViewModel, ch: Channel, playlist: List<Channel>) {
    LaunchedEffect(ch) { vm.ensureShortEpg(ch) }
    @Suppress("UNUSED_VARIABLE") val tick = vm.epgVersion
    val now = vm.epg.nowNext(ch).first
    val guide = remember(ch, vm.epgVersion) { vm.epg.upcoming(ch, 40) }
    var tab by rememberSaveable { mutableIntStateOf(0) }
    val more = remember(vm.live, ch) { vm.channelsFor(ch.categoryId ?: ALL_ID).filter { it.streamId != ch.streamId }.take(40) }
    val play = { vm.playChannel(ch, playlist) }
    Frame(vm, ch.logo, {
        Box(Modifier.fillMaxWidth().aspectRatio(16f / 9f).tap(onClick = play), Alignment.Center) { ChannelArt(ch, Modifier.fillMaxSize(), 30); Box(Modifier.align(Alignment.BottomEnd).padding(12.dp)) { PlayRing(44.dp) } }
    }) {
        item("head") {
            Column(Modifier.rise(90)) {
                NxText(now?.title ?: ch.name, 26, 700, lines = 3, modifier = Modifier.padding(start = 10.dp, end = 10.dp, top = 14.dp), lineHeight = 1.15f)
                Row(Modifier.padding(horizontal = 10.dp, vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
                    LiveDot(); NxText("   " + listOfNotNull(ch.name, now?.timeRange).joinToString("   "), 14, color = C.Text2)
                }
                NxButton("Guarda in diretta", Icons.Default.PlayArrow, true, Modifier.padding(horizontal = 10.dp).fillMaxWidth()) { play() }
                if (now != null) Left(now.progressAt(System.currentTimeMillis() / 1000), "Finisce alle ${TextHelpers.clock(now.stop)}")
                now?.description?.ifBlank { null }?.let { NxText(it, 14, lines = 8, modifier = Modifier.padding(start = 10.dp, end = 10.dp, top = 12.dp), lineHeight = 1.4f) }
                Row {
                    MarkAction("Preferiti", { ch.streamId in vm.favorites }) { vm.toggleFavorite(ch) }
                    Action(Icons.AutoMirrored.Filled.PlaylistAdd, "Playlist") { vm.choosePlaylists(ch) }
                }
                Tabs(listOf("Guida TV", "Altri canali"), tab) { tab = it }
            }
        }
        if (tab == 0) {
            if (guide.isEmpty()) item { NxText("La guida di questo canale non è disponibile.", 14, color = C.Text2, modifier = Modifier.padding(10.dp)) }
            items(guide, key = { it.start }) { g ->
                Row(Modifier.fillMaxWidth().padding(10.dp)) {
                    Column(Modifier.width(64.dp)) { NxText(TextHelpers.clock(g.start), 15, 600, if (g == now) C.Accent else C.Text); NxText("${(g.stop - g.start) / 60}m", 12, color = C.Text2) }
                    Column(Modifier.weight(1f)) {
                        NxText(g.title, 15, 600, lines = 2)
                        g.description?.ifBlank { null }?.let { NxText(it, 13, color = C.Text2, lines = 3, modifier = Modifier.padding(top = 3.dp), lineHeight = 1.4f) }
                    }
                }
            }
        } else items(more.chunked(2), key = { it.first().streamId }) { l ->
            Row(Modifier.padding(horizontal = 10.dp, vertical = 7.dp), Arrangement.spacedBy(8.dp)) {
                l.forEach { ChannelCard(vm, it, more, Modifier.weight(1f)) }
                if (l.size == 1) Box(Modifier.weight(1f))
            }
        }
    }
}
