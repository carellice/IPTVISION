package com.carellice.iptvision.ui

import androidx.activity.ComponentActivity
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.focusGroup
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
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowForward
import androidx.compose.material.icons.automirrored.outlined.Backspace
import androidx.compose.material.icons.automirrored.outlined.Logout
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.outlined.Mic
import androidx.compose.material.icons.outlined.Person
import androidx.compose.material.icons.outlined.Search
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.outlined.SpaceBar
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.composed
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.focus.FocusDirection
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.layout.layout
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import coil.compose.AsyncImage
import com.carellice.iptvision.ALL_ID
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.FAVORITES_ID
import com.carellice.iptvision.Screen
import com.carellice.iptvision.SearchScope
import com.carellice.iptvision.Section
import com.carellice.iptvision.data.Channel
import com.carellice.iptvision.data.Title
import com.carellice.iptvision.data.Tmdb
import com.carellice.iptvision.data.isJellyfin
import com.carellice.iptvision.data.matching
import com.carellice.iptvision.data.seenGroups
import kotlinx.coroutines.delay
import kotlin.math.abs
import kotlin.math.roundToInt

// L'app sulla TV: pagine, misure e movimenti presi da Netflix per TV (13.2, dicembre 2026) ripreso su una Fire TV
// Stick, schermo di 960 x 540 dp, con i colori della palette Dueffe.
// Il telecomando non sposta il focus di Compose: ogni pagina sa a che punto è e muove il contenuto sotto un riquadro
// fermo, come fa Netflix. Solo Impostazioni e finestre usano il focus normale.

/** I tasti della pagina in primo piano. [key] restituisce false se la pagina non sa che farne (▲ in cima, Indietro). */
internal class Pad(val key: (Key) -> Boolean, val ok: () -> Unit, val hold: (() -> Unit)? = null, val native: Boolean = false)

internal class Front { var pad: Pad? = null }

private val oks = setOf(Key.DirectionCenter, Key.Enter, Key.NumPadEnter)

/** Traduce i tasti: OK al rilascio, OK tenuto premuto o Menu, frecce ripetute senza ingorghi. */
internal fun Modifier.remote(pad: () -> Pad?): Modifier = composed {
    // Il rilascio di un tasto premuto prima, in un'altra pagina, non conta.
    val held = remember { HashSet<Key>() }
    var last by remember { mutableStateOf(0L) }
    onKeyEvent { e ->
        val p = pad() ?: return@onKeyEvent false
        val press = e.type == KeyEventType.KeyDown
        val again = e.nativeKeyEvent.repeatCount > 0
        when {
            e.key == Key.Back -> { if (press) held += e.key else if (held.remove(e.key)) p.key(Key.Back); true }
            p.native -> press && p.key(e.key)
            e.key in oks -> {
                if (!press) { if (held.remove(Key.Enter)) p.ok() }
                else if (!again) held += Key.Enter
                else if (p.hold != null && held.remove(Key.Enter)) p.hold.invoke()
                true
            }
            e.key == Key.Menu && p.hold != null -> { if (!press) p.hold.invoke(); true }
            !press -> false
            again && e.nativeKeyEvent.eventTime - last < (if (e.key == Key.DirectionUp || e.key == Key.DirectionDown) 150 else 100) -> true
            else -> { last = e.nativeKeyEvent.eventTime; p.key(e.key) }
        }
    }
}

/** Le misure di Netflix per TV. */
internal object Tv {
    val Edge = 23.dp
    val Poster = 157.dp
    val Wide = 460.dp
    val CardH = 259.dp
    val Gap = 8.dp
    /** Da una riga alla successiva; il titolo grande occupa la prima. */
    val Pitch = 406.dp
    val Grey = Color(0xFF6B6350)
    val Bg = Color(0xFF0B0A08)
    fun <T> move() = spring<T>(dampingRatio = 1f, stiffness = 520f)
}

/** Dove si era in ogni pagina: tornando dalla scheda o dal player si riparte da lì. */
internal object TvMemory {
    val row = HashMap<String, String>()
    val col = HashMap<String, Int>()
    fun forget(page: String) { row.remove(page); col.keys.removeAll { it.startsWith("$page|") } }
}

private class Tab(val section: Section, val label: String)

/** Jellyfin c'è solo se è collegato. */
private fun tabsOf(vm: AppViewModel) = listOfNotNull(
    Tab(Section.Search, "Cerca"), Tab(Section.Discover, "Home"), Tab(Section.Series, "Serie"), Tab(Section.Movies, "Film"),
    Tab(Section.Live, "Canali"), Tab(Section.Categories, "Categorie"), if (vm.jellyfin != null) Tab(Section.Jellyfin, "Jellyfin") else null, Tab(Section.Seen, "Visti"), Tab(Section.MyList, "Il mio D Vision"),
)

@Composable
fun TvShell(vm: AppViewModel, onVoiceSearch: () -> Unit) {
    LaunchedEffect(vm.tmdbKey, vm.live == null) { vm.ensureTmdb() }
    val activity = LocalContext.current as ComponentActivity
    val focus = remember { FocusRequester() }
    val fm = LocalFocusManager.current
    val front = remember { Front() }
    var nav by remember { mutableStateOf<Int?>(null) }
    var menu by remember { mutableStateOf(false) }
    var menuAt by remember { mutableIntStateOf(0) }
    val tabs = tabsOf(vm)
    val here = tabs.indexOfFirst { it.section == vm.section }.let { if (it < 0) tabs.lastIndex else it }
    val card = vm.stack.size > 1

    fun go(i: Int) {
        val s = tabs.getOrNull(i)?.section ?: return
        if (vm.section == s && (vm.openCategory(s) == null || vm.categoryLocked(s))) return
        TvMemory.forget(s.name)
        if (!vm.categoryLocked(s)) vm.closeCategory(s)
        vm.section = s
    }
    // Fermandosi su una voce la pagina si apre da sola.
    LaunchedEffect(nav) { nav?.let { delay(450); go(it) } }

    val entries = remember(vm.profiles, vm.currentProfile, menu) { menuEntries(vm) { activity.finish() } }
    // Finestre e scelta del profilo si prendono il focus: quando si chiudono torna qui.
    LaunchedEffect(vm.profilePicker, vm.quizOpen, vm.serverDialog, vm.section, card) {
        if (vm.profilePicker == null && !(vm.section == Section.Settings && !card)) runCatching { focus.requestFocus() }
    }

    // Ogni scheda ritrova pagina e posizione finché resta aperta sotto un'altra.
    val cards = rememberSaveableStateHolder()
    LaunchedEffect(vm.stack.size) { for (n in vm.stack.size + 1..vm.stack.size + 4) cards.removeState(n) }

    val pad = Pad(
        key = { k ->
            val page = front.pad
            when {
                menu -> { when (k) {
                    Key.DirectionDown -> menuAt = (menuAt + 1).coerceAtMost(entries.lastIndex)
                    Key.DirectionUp -> menuAt = (menuAt - 1).coerceAtLeast(0)
                    Key.DirectionRight, Key.Back -> { menu = false; nav = here }
                }; true }
                nav != null && !card -> { when (k) {
                    Key.DirectionRight -> nav = (nav!! + 1).coerceAtMost(tabs.lastIndex)
                    Key.DirectionLeft -> if (nav == 0) { menu = true; menuAt = 0; nav = null } else nav = nav!! - 1
                    Key.DirectionDown -> { go(nav!!); nav = null }
                    Key.Back -> if (here != 1 || vm.section == Section.Settings) { nav = 1; go(1) } else activity.onBackPressedDispatcher.onBackPressed()
                }; true }
                page?.native == true && !card -> when (k) {
                    Key.DirectionUp -> { if (!fm.moveFocus(FocusDirection.Up)) { focus.requestFocus(); nav = here }; true }
                    Key.Back -> { focus.requestFocus(); nav = here; true }
                    else -> false
                }
                page?.key?.invoke(k) == true -> true
                card -> { if (k == Key.Back) vm.back(); true }
                k == Key.Back && vm.openCategory(vm.section) != null && !vm.categoryLocked(vm.section) -> { vm.leaveCategory(vm.section); true }
                else -> { if (k == Key.DirectionUp || k == Key.Back) nav = here; true }
            }
        },
        ok = {
            when {
                menu -> { menu = false; nav = null; entries[menuAt].run() }
                nav != null && !card -> { go(nav!!); nav = null }
                else -> front.pad?.ok?.invoke()
            }
        },
        native = !menu && nav == null && !card && vm.section == Section.Settings,
    )
    // [hold] va letto al momento del tasto: la pagina cambia senza che il guscio si ridisegni.
    val live = { Pad(pad.key, pad.ok, if (menu || nav != null) null else front.pad?.hold, pad.native) }

    Box(Modifier.fillMaxSize().background(Tv.Bg).remote(live).focusRequester(focus).focusable()) {
        val pageKey = vm.section to vm.openCategory(vm.section)
        val sunk by animateFloatAsState(if (card) 0f else 1f, tween(if (card) 180 else 260), label = "page")
        Box(Modifier.fillMaxSize().graphicsLayer { alpha = sunk }) {
            AnimatedContent(pageKey, transitionSpec = { fadeIn(tween(280, 140)) togetherWith fadeOut(tween(140)) }, label = "tv") { k ->
                val active = k == pageKey && !card
                TvPage(vm, front, k.first, k.second, active, nav != null || menu, onVoiceSearch)
            }
            NavBar(vm, nav, here, menu)
            if (menu) ProfileMenu(vm, entries, menuAt)
        }
        AnimatedContent(vm.stack.size to vm.screen, contentKey = { it.first }, transitionSpec = { fadeIn(tween(300, 160)) togetherWith fadeOut(tween(160)) }, label = "card") { (n, s) ->
            if (n > 1 && s != Screen.Player) cards.SaveableStateProvider(n) { Box(Modifier.fillMaxSize().background(Tv.Bg)) { TvCard(vm, front, s, n == vm.stack.size) } }
        }
    }
}

@Composable
private fun TvPage(vm: AppViewModel, front: Front, section: Section, open: String?, active: Boolean, away: Boolean, onVoiceSearch: () -> Unit) = if (section != Section.Jellyfin && Tmdb.isSaga(open) && !open!!.startsWith(Tmdb.SAGA_JELLYFIN)) TvSagaGrid(vm, front, section, open, active, away) else when (section) {
    Section.Search -> if (open == null) TvSearch(vm, front, active, away, onVoiceSearch) else TvJellyfin(vm, front, open, active, away)
    Section.Discover -> if (open == null) TitleShelves(vm, front, null, active, away) else TvTitleGrid(vm, front, open.startsWith("m:"), open.drop(2), active, away)
    Section.Movies -> if (open == null) TitleShelves(vm, front, Tmdb.Kind.Movie, active, away) else TvTitleGrid(vm, front, true, open, active, away)
    Section.Series -> if (open == null) TitleShelves(vm, front, Tmdb.Kind.Tv, active, away) else TvTitleGrid(vm, front, false, open, active, away)
    Section.Live -> if (open == null) LiveShelves(vm, front, active, away) else TvChannelGrid(vm, front, open, active, away)
    Section.Categories -> when {
        open == null -> TvCategories(vm, front, active, away)
        open.startsWith("l:") -> TvChannelGrid(vm, front, open.drop(2), active, away)
        else -> TvTitleGrid(vm, front, open.startsWith("m:"), open.drop(2), active, away)
    }
    Section.Seen -> SeenShelves(vm, front, active, away)
    Section.MyList, Section.Downloads -> MyShelves(vm, front, active, away)
    Section.Jellyfin -> TvJellyfin(vm, front, open, active, away)
    Section.Settings -> TvSettings(vm, front, active, away)
}

// ---------- Barra in alto, menu del profilo ----------

@Composable
private fun BoxScope.NavBar(vm: AppViewModel, nav: Int?, here: Int, menu: Boolean) {
    Row(Modifier.padding(start = Tv.Edge, top = 14.dp), verticalAlignment = Alignment.CenterVertically) {
        ProfileTile(vm, vm.currentProfile, 25.dp, 4.dp)
        Icon(Icons.Default.ArrowDropDown, null, tint = Nx.Soft, modifier = Modifier.padding(start = 4.dp).size(18.dp))
    }
    Row(Modifier.align(Alignment.TopCenter).padding(top = 12.dp), Arrangement.spacedBy(3.dp), Alignment.CenterVertically) {
        tabsOf(vm).forEachIndexed { i, t ->
            val on = nav == i
            val fill by animateFloatAsState(if (on) 1f else 0f, tween(140), label = "nav")
            val tint = if (on) Color.Black else C.Text
            Box(
                Modifier.height(29.dp).clip(CircleShape).drawBehind { if (i == here && !on && !menu) drawRect(Color(0x40FFFAF0)); drawRect(C.Text, alpha = fill) }
                    .padding(horizontal = if (i == 0) 6.dp else 15.dp).semantics { if (on) { contentDescription = t.label; liveRegion = LiveRegionMode.Polite } },
                Alignment.Center,
            ) { if (i == 0) Icon(Icons.Outlined.Search, null, tint = tint, modifier = Modifier.size(17.dp)) else NxText(t.label, 13, 600, tint) }
        }
    }
    Box(Modifier.align(Alignment.TopEnd).padding(end = 26.dp, top = 11.dp)) { Mark(28) }
}

private class MenuEntry(val title: String, val sub: String?, val profile: Int?, val icon: ImageVector?, val run: () -> Unit)

private fun menuEntries(vm: AppViewModel, leave: () -> Unit): List<MenuEntry> = buildList {
    val me = vm.profiles.firstOrNull { it.id == vm.currentProfile }
    if (me != null) {
        add(MenuEntry(me.name, "Cambia profilo", me.id, null) { vm.openProfilePicker(true) })
        vm.profiles.filter { it.id != me.id }.take(4).forEach { p -> add(MenuEntry(p.name, null, p.id, null) { if (p.hasPin) vm.openProfilePicker(true) else vm.switchProfile(p, "") }) }
    }
    add(MenuEntry("Impostazioni", null, null, Icons.Outlined.Settings) { vm.section = Section.Settings })
    add(MenuEntry("Aggiorna liste e guida", null, null, Icons.Default.Refresh) { vm.refreshAll(); vm.notice = "Aggiorno liste e guida…" })
    if (me == null) add(MenuEntry("Server di casa e profili", null, null, Icons.Outlined.Person) { vm.serverError = null; vm.serverDialog = true })
    add(MenuEntry("Esci da D Vision", null, null, Icons.AutoMirrored.Outlined.Logout) { leave() })
}

@Composable
private fun ProfileMenu(vm: AppViewModel, entries: List<MenuEntry>, at: Int) {
    Column(Modifier.padding(4.dp).width(214.dp).clip(RoundedCornerShape(8.dp)).background(Color(0xFA3E3828)).padding(4.dp)) {
        entries.forEachIndexed { i, e ->
            val on = i == at
            val tint = if (on) Color.Black else C.Text
            Row(
                Modifier.fillMaxWidth().height(37.dp).clip(RoundedCornerShape(5.dp)).background(if (on) C.Text else Color.Transparent).padding(horizontal = 12.dp)
                    .semantics { if (on) { contentDescription = e.title; liveRegion = LiveRegionMode.Polite } },
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Box(Modifier.width(38.dp)) { if (e.profile != null) ProfileTile(vm, e.profile, 25.dp, 4.dp) else Icon(e.icon!!, null, tint = tint, modifier = Modifier.padding(start = 4.dp).size(17.dp)) }
                Column { NxText(e.title, 12, 600, tint); e.sub?.let { NxText(it, 10, color = tint) } }
            }
        }
    }
}

// ---------- Pagine a righe ----------

/** Una riga: film, serie, canali e in fondo "Vedi tutto". I contenuti si preparano solo quando si arriva lì. */
internal class Shelf(val id: String, val title: String, val all: (() -> Unit)? = null, load: () -> List<Any>) {
    val items: List<Any> by lazy { load().let { if (all != null) it + SeeAll else it } }
}

internal object SeeAll

internal fun sagaShelf(vm: AppViewModel, sagas: List<Saga>) = Shelf("sagas", "Collezioni", { vm.openCategory(vm.section, Tmdb.SAGAS) }) { sagas.take(40) }.takeIf { sagas.isNotEmpty() }

private fun keyOf(o: Any): Any = when (o) { is Title -> o.key; is Channel -> o.streamId; is Saga -> o.open; is Pair<*, *> -> o.first!!; else -> "all" }

@Composable
private fun TitleShelves(vm: AppViewModel, front: Front, kind: Tmdb.Kind?, active: Boolean, away: Boolean) {
    val movies = vm.movies
    val series = vm.series
    val cat = rememberCatalog(vm, kind)
    val spare = cat.recent.ifEmpty { series?.let { vm.seriesFor(ALL_ID).take(12).map { e -> e.title() } }.orEmpty() }
    val hero = if (movies == null && series == null) null else rememberHero(kind, cat.charts, spare, cat.pending)
    val open = { c: Cat -> if (kind == null) vm.openCategory(Section.Discover, "${if (c.film) "m" else "s"}:${c.id}") else vm.openCategory(vm.section, c.id) }
    val shelves = remember(cat.charts, cat.cont, cat.mine, cat.recent, cat.cats, cat.sagas) {
        buildList {
            if (cat.cont.isNotEmpty()) add(Shelf("cont", "Continua a guardare") { cat.cont })
            val extra = listOfNotNull(
                sagaShelf(vm, cat.sagas),
                Shelf("mine", "La mia lista") { cat.mine }.takeIf { cat.mine.isNotEmpty() },
                Shelf("recent", "Aggiunti di recente", { open(Cat(true, ALL_ID, "")) }) { cat.recent }.takeIf { cat.recent.isNotEmpty() },
            )
            cat.charts.forEachIndexed { i, (r, l) -> add(Shelf(r.id, r.title) { l.take(if (r.top) 10 else 40) }); if (i == 1) addAll(extra) }
            if (cat.charts.size < 2) addAll(extra)
            cat.cats.forEach { c -> add(Shelf("c:${c.film}:${c.id}", c.name, { open(c) }) { if (c.film) vm.moviesFor(c.id).take(24).map { it.title() } else vm.seriesFor(c.id).take(24).map { it.title() } }) }
        }
    }
    val rank = remember(cat.charts) { cat.charts.firstOrNull { it.first.top }?.second?.take(10)?.map { it.key }.orEmpty() }
    TvShelves(vm, front, kind?.let { if (it == Tmdb.Kind.Movie) Section.Movies.name else Section.Series.name } ?: Section.Discover.name, true, hero, shelves, active, away, loading = hero == null) { t ->
        val n = rank.indexOf(t.key) + 1
        listOfNotNull(("Oggi al n° $n" + if (kind == null) "" else if (t.isMovie) " tra i film" else " tra le serie").takeIf { n > 0 }, "Aggiunto di recente".takeIf { t.key in cat.fresh })
    }
}

@Composable
private fun LiveShelves(vm: AppViewModel, front: Front, active: Boolean, away: Boolean) {
    val lib = vm.live
    val sort = vm.sortOf(Section.Live)
    val favs = remember(lib, vm.favorites, sort) { if (lib == null) emptyList() else vm.channelsFor(FAVORITES_ID) }
    val top = remember(lib, favs) { lib?.items?.firstOrNull { it.streamId == vm.settings.lastStreamId } ?: favs.firstOrNull() ?: lib?.items?.firstOrNull { vm.epg.nowNext(it).first != null } ?: lib?.items?.firstOrNull() }
    val lists = rememberChannelLists(vm)
    val shelves = remember(lib, favs, lists, sort) {
        buildList {
            if (lib == null) return@buildList
            if (favs.isNotEmpty()) add(Shelf("fav", "I tuoi canali preferiti") { favs })
            lists.forEach { (id, name, l) -> add(Shelf(id, name) { l }) }
            add(Shelf("all", "Tutti i canali", { vm.openCategory(Section.Live, ALL_ID) }) { vm.channelsFor(ALL_ID).take(40) })
            lib.categories.filter { !lib.byCategory[it.id].isNullOrEmpty() }.forEach { c -> add(Shelf(c.id, c.name, { vm.openCategory(Section.Live, c.id) }) { vm.channelsFor(c.id).take(40) }) }
        }
    }
    if (lib == null && vm.error != null) { Empty(vm.error!!); SideEffect { if (active) front.pad = Pad({ false }, { vm.refreshAll() }) }; return }
    TvShelves(vm, front, Section.Live.name, true, top, shelves, active, away, loading = lib == null)
}

@Composable
private fun MyShelves(vm: AppViewModel, front: Front, active: Boolean, away: Boolean) {
    val cont = remember(vm.movies, vm.series, vm.positionsVersion) { vm.continueTitles() }
    val mine = remember(vm.movies, vm.series, vm.positionsVersion) { vm.listTitles() }
    val playlists = remember(vm.movies, vm.series, vm.positionsVersion) { vm.playlists().map { it to vm.titlesIn(it) }.filter { it.second.isNotEmpty() } }
    val favs = remember(vm.live, vm.favorites) { if (vm.live == null) emptyList() else vm.channelsFor(FAVORITES_ID) }
    val channels = rememberChannelLists(vm)
    val shelves = remember(cont, mine, playlists, favs, channels) {
        // Chi sta in una playlist si vede solo lì: in fondo restano gli altri.
        val rest = mine.outside(playlists)
        listOfNotNull(Shelf("cont", "Continua a guardare") { cont }.takeIf { cont.isNotEmpty() }) +
            playlists.map { (p, l) -> Shelf("pl:" + p.id, p.name) { l } } +
            listOfNotNull(Shelf("mine", if (playlists.isEmpty()) "La mia lista" else "Altri titoli della mia lista") { rest }.takeIf { rest.isNotEmpty() }, Shelf("fav", "I tuoi canali preferiti") { favs }.takeIf { favs.isNotEmpty() }) +
            channels.map { (id, name, l) -> Shelf("ch$id", name) { l } }
    }
    val loading = vm.movies == null && vm.series == null && vm.live == null
    if (shelves.isEmpty() && !loading) {
        SideEffect { if (active) front.pad = Pad({ false }, {}) }
        Empty("Qui trovi i titoli che stai guardando, La mia lista e i canali preferiti.")
    } else TvShelves(vm, front, Section.MyList.name, false, null, shelves, active, away, loading)
}

/** Film e serie visti fino in fondo: una riga per mese. Dal pulsante in alto si cercano con la tastiera di "Cerca". */
@Composable
private fun SeenShelves(vm: AppViewModel, front: Front, active: Boolean, away: Boolean) {
    val shelves = remember(vm.movies, vm.series, vm.positionsVersion) { seenGroups(vm.seenTitles()).map { (name, l) -> Shelf(name, name) { l } } }
    val loading = vm.movies == null && vm.series == null
    if (shelves.isEmpty() && !loading) {
        SideEffect { if (active) front.pad = Pad({ false }, {}) }
        Empty("Qui restano i film e le serie che hai finito di guardare, mese per mese.")
    } else TvShelves(vm, front, Section.Seen.name, false, null, shelves, active, away, loading, onSearch = { vm.section = Section.Search; vm.setQuery(""); vm.changeScope(SearchScope.Seen) })
}

/**
 * Righe sovrapposte a passo fisso: ▲▼ spostano la pagina, ◀▶ la riga, il riquadro resta fermo.
 * Con [big] la prima posizione è del titolo grande; con [onSearch] sopra la prima riga c'è "Cerca tra i visti".
 */
@Composable
internal fun TvShelves(
    vm: AppViewModel, front: Front, page: String, big: Boolean, hero: Any?, shelves: List<Shelf>, active: Boolean, away: Boolean, loading: Boolean,
    onSearch: (() -> Unit)? = null, tags: (Title) -> List<String> = { emptyList() },
) {
    val first = if (big) 1 else 0
    var version by remember { mutableIntStateOf(0) } // TvMemory non è osservabile
    @Suppress("UNUSED_EXPRESSION") version
    val row = TvMemory.row[page]?.let { id -> shelves.indexOfFirst { it.id == id } }?.takeIf { it >= 0 }?.plus(first) ?: 0
    val shelf = shelves.getOrNull(row - first)
    var info by remember { mutableStateOf(false) } // pulsante del titolo grande
    var finding by remember { mutableStateOf(false) } // pulsante della ricerca
    var drop by remember { mutableStateOf<Title?>(null) }
    drop?.let { t ->
        FormDialog("Rimuovere da Continua a guardare?", { drop = null }) {
            Column(Modifier.ignoreStrayOk(), Arrangement.spacedBy(12.dp)) {
                NxText(t.name, 14, color = C.Text2, lines = 2)
                ActionButton("Rimuovi", null, primary = true, modifier = Modifier.fillMaxWidth().initialFocus(true, vm.isTv)) { drop = null; vm.removeFromContinue(t) }
                ActionButton("Annulla", null, modifier = Modifier.fillMaxWidth()) { drop = null }
            }
        }
    }
    fun colOf(s: Shelf) = (TvMemory.col["$page|${s.id}"] ?: 0).coerceIn(0, (s.items.size - 1).coerceAtLeast(0))
    val item = shelf?.items?.getOrNull(colOf(shelf))
    fun move(to: Int) { val s = shelves.getOrNull(to - first); if (s != null) TvMemory.row[page] = s.id else TvMemory.row.remove(page); version++ }
    fun open(o: Any?) = when (o) { is Title -> vm.openTitle(o); is Saga -> vm.openCategory(vm.section, o.row.id); is Channel -> vm.playChannel(o, shelf?.items?.filterIsInstance<Channel>() ?: vm.channelsFor(o.categoryId ?: ALL_ID)); is SeeAll -> shelf?.all?.invoke(); else -> {} }
    SideEffect {
        if (active) front.pad = Pad(
            key = { k ->
                if (finding) { finding = false; k != Key.DirectionUp && k != Key.Back }
                else when (k) {
                    Key.DirectionDown -> { if (row < shelves.lastIndex + first) move(row + 1); true }
                    Key.DirectionUp -> if (row > 0) { move(row - 1); true } else { finding = onSearch != null; finding }
                    Key.Back -> { if (row > 0) move(0); false }
                    Key.DirectionLeft, Key.DirectionRight -> {
                        val d = if (k == Key.DirectionRight) 1 else -1
                        if (shelf == null) info = d > 0
                        else { TvMemory.col["$page|${shelf.id}"] = (colOf(shelf) + d).coerceIn(0, (shelf.items.size - 1).coerceAtLeast(0)); version++ }
                        true
                    }
                    else -> false
                }
            },
            ok = {
                if (finding) onSearch?.invoke()
                else if (shelf != null) open(item)
                else if (hero is Title) { if (info) vm.openTitle(hero) else vm.playNow(hero) }
                else if (hero is Channel) { val l = vm.channelsFor(hero.categoryId ?: ALL_ID); if (info) vm.push(Screen.ChannelDetail(hero, l)) else vm.playChannel(hero, l) }
            },
            // OK tenuto premuto su un canale: la sua scheda; su un titolo iniziato: toglierlo; su uno del proprio D Vision: le sue playlist.
            hold = when (item) {
                is Channel -> ({ vm.push(Screen.ChannelDetail(item, shelf!!.items.filterIsInstance<Channel>())) })
                is Title -> if (shelf?.id == "cont") ({ drop = item }) else ({ vm.choosePlaylists(item) }).takeIf { page == Section.MyList.name }
                else -> null
            },
        )
    }

    val pos = remember { Animatable(row.toFloat()) }
    LaunchedEffect(row) { pos.animateTo(row.toFloat(), Tv.move()) }
    Box(Modifier.fillMaxSize().clipToBounds()) {
        if (big) Box(Modifier.fillMaxSize().graphicsLayer { alpha = (1f - pos.value).coerceIn(0f, 1f) }.background(Brush.verticalGradient(listOf(Nx.Glow, Color(0xFF3A2F14), Tv.Bg))))
        for (r in (row - 1).coerceAtLeast(0)..(row + 2).coerceAtMost(shelves.lastIndex + first)) {
            val s = shelves.getOrNull(r - first)
            key(s?.id ?: "hero") {
                Box(
                    Modifier.offset { IntOffset(0, (52.dp + Tv.Pitch * (r - pos.value)).roundToPx()) }.fillMaxWidth().height(Tv.Pitch + 40.dp)
                        // Quello che sale sotto la barra svanisce; la riga che spunta in basso è un poco più spenta.
                        .graphicsLayer { val d = r - pos.value; alpha = if (d < 0) (1f + d * 2.2f).coerceIn(0f, 1f) else 1f - 0.25f * d.coerceAtMost(1f) },
                ) {
                    if (s == null) TvHero(vm, hero, away, info, tags) else ShelfRow(vm, s, colOf(s), r == row, r == row && !away && !finding, tags)
                }
            }
        }
        if (onSearch != null) Box(Modifier.align(Alignment.TopEnd).padding(top = 57.dp, end = Tv.Edge)) { TopPill("Cerca tra i visti", finding && !away) }
        if (loading) Row(Modifier.offset(Tv.Edge, 488.dp), Arrangement.spacedBy(Tv.Gap)) { repeat(6) { Box(Modifier.width(Tv.Poster).height(90.dp).clip(RoundedCornerShape(5.dp)).shimmer()) } }
        LoadingBadge(vm, null)
        // Chi usa TalkBack sente dove si trova.
        val said = if (finding) "Cerca tra i visti" else when (item) { is Title -> item.name; is Channel -> item.name; is Saga -> item.row.title; is SeeAll -> "Vedi tutto"; else -> (hero as? Title)?.name ?: (hero as? Channel)?.name }
        if (active && !away && said != null) Box(Modifier.size(1.dp).semantics { contentDescription = listOfNotNull(shelf?.title, said).joinToString(": "); liveRegion = LiveRegionMode.Polite })
    }
}

@Composable
private fun TvHero(vm: AppViewModel, o: Any?, away: Boolean, info: Boolean, tags: (Title) -> List<String>) {
    val shape = RoundedCornerShape(12.dp)
    val line by animateFloatAsState(if (away) 0f else 1f, tween(200), label = "hero")
    Box(Modifier.padding(horizontal = 27.dp).fillMaxWidth().height(405.dp).clip(shape).background(Color(0x66000000)).border(1.5.dp, C.Text.copy(alpha = 0.75f * line), shape)) {
        if (o == null) return@Box
        val t = o as? Title
        val ch = o as? Channel
        val tm = t?.let { rememberTmdb(vm, it.kind, it.name, it.year, it.tmdb) }
        val (art, _) = rememberArt(vm, tm)
        @Suppress("UNUSED_VARIABLE") val tick = vm.epgVersion
        val now = ch?.let { vm.epg.nowNext(it).first }
        if (ch != null) { LaunchedEffect(ch) { vm.ensureShortEpg(ch) }; ChannelArt(ch, Modifier.fillMaxSize().padding(start = 330.dp), 44) }
        else Crossfade(Tmdb.img(tm?.backdrop, "w1280") ?: t!!.poster, animationSpec = tween(400), label = "art") { AsyncImage(it, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop, alignment = Alignment.TopCenter) }
        Box(Modifier.fillMaxSize().background(if (ch != null) Brush.horizontalGradient(0.36f to Color(0xFF14110B), 0.62f to Color.Transparent) else Brush.horizontalGradient(0f to Color(0xD9050505), 0.55f to Color.Transparent)))
        Column(Modifier.align(Alignment.BottomStart).padding(start = 20.dp, bottom = 17.dp).width(400.dp)) {
            if (art?.logo != null) AsyncImage(Tmdb.img(art.logo, "w500"), t?.name, Modifier.widthIn(max = 290.dp).height(104.dp), contentScale = ContentScale.Fit, alignment = Alignment.BottomStart)
            else NxText(now?.title ?: tm?.title?.ifEmpty { null } ?: t?.name ?: ch!!.name, 36, 900, lines = 2, lineHeight = 1.05f)
            NxText(metaOf(vm, o, art), 12, 600, modifier = Modifier.padding(top = 12.dp))
            AnimatedVisibility(!away, enter = fadeIn(tween(220, 80)) + expandVertically(tween(260)), exit = fadeOut(tween(120)) + shrinkVertically(tween(260))) {
                Column {
                    val plot = if (ch != null) now?.description?.ifBlank { null } else tm?.overview?.ifBlank { null }
                    if (plot != null) NxText(plot, 14, 500, lines = 3, modifier = Modifier.padding(top = 9.dp), lineHeight = 1.36f)
                    Row(Modifier.padding(top = 18.dp), Arrangement.spacedBy(8.dp)) {
                        TvPill(if (ch != null) "Guarda" else if (vm.startedAt(t!!) > 0f) "Riprendi" else "Riproduci", Icons.Default.PlayArrow, !info)
                        TvPill(if (ch != null) "Guida TV" else "Altre info", null, info)
                    }
                }
            }
        }
        if (t != null) Tags(tags(t), Modifier.align(Alignment.BottomEnd).padding(18.dp))
    }
}

@Composable
internal fun TvPill(text: String, icon: ImageVector?, on: Boolean) {
    val k by animateFloatAsState(if (on) 1f else 0f, tween(140), label = "pill")
    val tint = if (on) Color.Black else C.Text
    Row(Modifier.height(43.dp).clip(CircleShape).background(Color(0xCC6B6350)).drawBehind { drawRect(C.Text, alpha = k) }.padding(horizontal = 18.dp), verticalAlignment = Alignment.CenterVertically) {
        if (icon != null) { Icon(icon, null, tint = tint, modifier = Modifier.size(24.dp)); HSpace(8.dp) }
        NxText(text, 14, 600, tint)
    }
}

@Composable
private fun Tags(l: List<String>, modifier: Modifier) = Row(modifier, Arrangement.spacedBy(6.dp)) {
    l.forEach { s ->
        Row(Modifier.height(25.dp).clip(RoundedCornerShape(4.dp)).background(Color(0xCC0B0A08)).padding(horizontal = 7.dp), verticalAlignment = Alignment.CenterVertically) {
            if (s.startsWith("Oggi")) { Box(Modifier.size(12.dp, 14.dp)) { TopBadge(Modifier.graphicsLayer { scaleX = 0.7f; scaleY = 0.7f; transformOrigin = androidx.compose.ui.graphics.TransformOrigin(0f, 0f) }) }; HSpace(5.dp) }
            NxText(s, 11, 700)
        }
    }
}

internal fun metaOf(vm: AppViewModel, o: Any, art: Tmdb.Art?): String = when (o) {
    is Title -> listOfNotNull(if (o.isMovie) "Film" else "Serie", art?.genres?.firstOrNull(), (o.year ?: o.tmdb?.year)?.take(4)?.ifBlank { null }, (o.movie?.item?.rating ?: o.show!!.item.rating).takeIf { it > 0 }?.let { "★ %.1f".format(it) }).joinToString("  •  ")
    is Channel -> listOfNotNull("In diretta", o.name.takeIf { vm.epg.nowNext(o).first != null }, vm.epg.nowNext(o).first?.timeRange).joinToString("  •  ")
    is Saga -> "Collezione  •  ${o.count} titoli"
    else -> ""
}

/** Una riga: tutte le locandine uguali; in quella attiva la prima si apre in orizzontale. */
@Composable
private fun ShelfRow(vm: AppViewModel, s: Shelf, col: Int, on: Boolean, framed: Boolean, tags: (Title) -> List<String>) {
    val pos = remember { Animatable(col.toFloat()) }
    LaunchedEffect(col) { pos.animateTo(col.toFloat(), Tv.move()) }
    val open by animateFloatAsState(if (on) 1f else 0f, Tv.move(), label = "open")
    val frame by animateFloatAsState(if (framed) 1f else 0f, tween(160), label = "frame")
    NxText(s.title, 16, 600, modifier = Modifier.padding(start = Tv.Edge + 1.dp, top = 14.dp))
    Box(Modifier.padding(top = 41.dp).fillMaxWidth().height(Tv.CardH)) {
        for (i in (col - 2).coerceAtLeast(0)..(col + 6).coerceAtMost(s.items.lastIndex)) {
            val o = s.items[i]
            key(keyOf(o)) {
                Box(
                    Modifier.layout { m, _ ->
                        val p = pos.value
                        fun wide(k: Int) = (1f - abs(k - p)).coerceIn(0f, 1f) * open
                        val extra = (Tv.Wide - Tv.Poster).toPx()
                        val before = (maxOf(0, p.toInt() - 1) until i).sumOf { wide(it).toDouble() }.toFloat()
                        val c = m.measure(Constraints.fixed((Tv.Poster.toPx() + extra * wide(i)).roundToInt(), Tv.CardH.roundToPx()))
                        layout(c.width, c.height) { c.place((Tv.Edge.toPx() + (i - p) * (Tv.Poster + Tv.Gap).toPx() + extra * before).roundToInt(), 0) }
                    }.clip(RoundedCornerShape(5.dp)),
                ) {
                    PosterFace(vm, o)
                    if (on && abs(i - col) <= 1 && o !is SeeAll) Box(Modifier.fillMaxHeight().requiredWidth(Tv.Wide).graphicsLayer { alpha = ((1f - abs(i - pos.value)) * open * 1.6f).coerceIn(0f, 1f) }) { WideFace(vm, o, tags) }
                }
            }
        }
        if (frame > 0f) Box(Modifier.offset(Tv.Edge, 0.dp).size(Tv.Wide, Tv.CardH).graphicsLayer { alpha = frame }.border(2.dp, C.Text, RoundedCornerShape(6.dp)))
    }
    val o = s.items.getOrNull(col)
    // La riga che esce non porta via i testi di colpo.
    AnimatedVisibility(on, Modifier.padding(start = Tv.Edge + 1.dp, top = 41.dp + Tv.CardH + 10.dp), enter = fadeIn(tween(220, 120)), exit = fadeOut(tween(90))) {
        AnimatedContent(o, transitionSpec = { fadeIn(tween(200, 60)) togetherWith fadeOut(tween(60)) }, contentKey = { it?.let(::keyOf) }, label = "about") { if (it != null) About(vm, it, s.id == "cont") }
    }
}

@Composable
internal fun PosterFace(vm: AppViewModel, o: Any, named: Boolean = false) {
    when (o) {
        is Title -> { val tm = rememberTmdb(vm, o.kind, o.name, o.year, o.tmdb, enabled = o.poster == null); Artwork(o.poster ?: Tmdb.img(tm?.poster), o.name, Modifier.fillMaxSize(), fontSize = 14) }
        is Channel -> ChannelArt(o, Modifier.fillMaxSize(), 16, named)
        is Saga -> SagaFace(o)
        else -> Column(Modifier.fillMaxSize().background(Nx.Bar), Arrangement.Center, Alignment.CenterHorizontally) { Icon(Icons.AutoMirrored.Filled.ArrowForward, null, tint = C.Text, modifier = Modifier.size(30.dp)); VSpace(10.dp); NxText("Vedi tutto", 14, 600) }
    }
}

@Composable
private fun BoxScope.WideFace(vm: AppViewModel, o: Any, tags: (Title) -> List<String>) {
    if (o is Channel) {
        @Suppress("UNUSED_VARIABLE") val tick = vm.epgVersion
        LaunchedEffect(o) { delay(400); vm.ensureShortEpg(o) }
        ChannelArt(o, Modifier.fillMaxSize(), 30)
        vm.epg.nowNext(o).first?.let { ProgressLine(it.progressAt(System.currentTimeMillis() / 1000), Modifier.align(Alignment.BottomCenter).fillMaxWidth(), height = 4.dp) }
        return
    }
    if (o is Saga) {
        Artwork(o.backdrop ?: o.poster, "", Modifier.fillMaxSize())
        Box(Modifier.fillMaxSize().background(Brush.verticalGradient(0.4f to Color.Transparent, 1f to Color(0xCC000000))))
        NxText(o.row.title, 20, 900, lines = 2, lineHeight = 1.1f, modifier = Modifier.align(Alignment.BottomStart).padding(12.dp).width(240.dp))
        return
    }
    val t = o as? Title ?: return
    val tm = rememberTmdb(vm, t.kind, t.name, t.year, t.tmdb)
    val (art, ready) = rememberArt(vm, tm)
    Artwork(Tmdb.img(tm?.backdrop, "w780") ?: t.poster, "", Modifier.fillMaxSize())
    Box(Modifier.fillMaxSize().background(Brush.verticalGradient(0.55f to Color.Transparent, 1f to Color(0x99000000))))
    Box(Modifier.align(Alignment.BottomStart).padding(start = 12.dp, bottom = 12.dp).width(200.dp)) {
        if (art?.logo != null) AsyncImage(Tmdb.img(art.logo, "w300"), null, Modifier.widthIn(max = 150.dp).height(56.dp), contentScale = ContentScale.Fit, alignment = Alignment.BottomStart)
        else if (ready || tm == null) NxText(tm?.title?.ifEmpty { null } ?: t.name, 20, 900, lines = 2, lineHeight = 1.1f)
    }
    Tags(tags(t).take(1), Modifier.align(Alignment.BottomEnd).padding(9.dp))
    val p = vm.startedAt(t)
    if (p > 0f) ProgressLine(p, Modifier.align(Alignment.BottomCenter).fillMaxWidth(), height = 4.dp)
}

/** Le righe sotto il riquadro aperto. */
@Composable
private fun About(vm: AppViewModel, o: Any, started: Boolean) {
    if (o is SeeAll) return
    @Suppress("UNUSED_VARIABLE") val tick = vm.epgVersion
    val tm = (o as? Title)?.let { rememberTmdb(vm, it.kind, it.name, it.year, it.tmdb) }
    val (art, _) = rememberArt(vm, tm)
    val now = (o as? Channel)?.let { vm.epg.nowNext(it).first }
    Column(Modifier.width(510.dp)) {
        NxText(metaOf(vm, o, art), 12, 600)
        if (o is Channel) NxText(now?.title ?: o.name, 14, 600, modifier = Modifier.padding(top = 4.dp))
        val m = (o as? Title)?.movie
        val text = when {
            started && m != null -> m.variants.maxOf { vm.positions.resumeMs(it.key) }.let { at -> vm.progressOf(m).let { p -> if (p > 0f) "Ancora " + minutesText(((at / p - at) / 60000).toInt()) else null } }
            o is Channel -> now?.description?.ifBlank { null }
            o is Saga -> o.row.overview.ifBlank { null }
            else -> tm?.overview?.ifBlank { null }
        }
        if (text != null) NxText(text, 14, 500, Color(0xFFD9D0BD), lines = if (o is Channel) 2 else 3, modifier = Modifier.padding(top = 4.dp), lineHeight = 1.36f)
    }
}

internal fun minutesText(min: Int) = min.coerceAtLeast(1).let { if (it >= 60) "${it / 60}h ${it % 60}m" else "${it}m" }

// ---------- Griglie: una categoria intera, i risultati della ricerca ----------

/** Riquadri tutti uguali; la riga scelta sta sempre in alto. */
@Composable
internal fun BoxScope.TvGrid(items: List<Any>, at: Int, on: Boolean, cols: Int, x: Dp, y: Dp, w: Dp, h: Dp, step: Dp = h + 5.dp, cell: @Composable (Any) -> Unit) {
    val row = at / cols
    val pos = remember { Animatable(row.toFloat()) }
    LaunchedEffect(row) { pos.animateTo(row.toFloat(), Tv.move()) }
    val fx by animateFloatAsState((at % cols).toFloat(), Tv.move(), label = "x")
    val frame by animateFloatAsState(if (on) 1f else 0f, tween(140), label = "frame")
    Box(Modifier.padding(top = y - 6.dp).fillMaxSize().clipToBounds()) {
        for (r in (row - 2).coerceAtLeast(0)..row + 4) for (c in 0 until cols) {
            val i = r * cols + c
            val o = items.getOrNull(i) ?: continue
            key(keyOf(o)) {
                Box(Modifier.offset { IntOffset((x + (w + 5.dp) * c).roundToPx(), (6.dp + step * (r - pos.value)).roundToPx()) }.width(w)) { cell(o) }
            }
        }
        if (frame > 0f && items.isNotEmpty()) Box(Modifier.offset { IntOffset((x + (w + 5.dp) * fx).roundToPx(), 6.dp.roundToPx()) }.size(w, h).graphicsLayer { alpha = frame }.border(2.dp, C.Text, RoundedCornerShape(6.dp)))
    }
}

/** I tasti di una griglia; null = non è cosa sua. */
internal fun gridStep(k: Key, at: Int, cols: Int, count: Int): Int? = when (k) {
    Key.DirectionRight -> if (at % cols < cols - 1 && at < count - 1) at + 1 else at
    Key.DirectionLeft -> if (at % cols > 0) at - 1 else null
    Key.DirectionDown -> if (at / cols < (count - 1) / cols) (at + cols).coerceAtMost(count - 1) else at
    Key.DirectionUp -> if (at >= cols) at - cols else null
    else -> null
}

@Composable
private fun TopPill(text: String, on: Boolean, picked: Boolean = false) =
    Row(Modifier.height(27.dp).clip(CircleShape).background(if (on) C.Text else Color(0x40FFFAF0)).padding(horizontal = 14.dp), verticalAlignment = Alignment.CenterVertically) {
        val ink = if (on) Color.Black else C.Text
        if (picked) { Icon(Icons.Default.Check, "Scelto", tint = ink, modifier = Modifier.size(15.dp)); HSpace(5.dp) }
        NxText(text, 12, 600, ink)
    }

/** Pagina con titolo, ordinamento e griglia. */
@Composable
internal fun <T : Any> GridPage(vm: AppViewModel, front: Front, page: String, section: Section, title: String, list: List<T>, active: Boolean, away: Boolean, cols: Int, h: Dp, step: Dp, onOk: (T) -> Unit, onHold: ((T) -> Unit)? = null, onCategories: (() -> Unit)? = null, sorts: Boolean = true, cell: @Composable (Any) -> Unit) {
    var version by remember { mutableIntStateOf(0) }
    @Suppress("UNUSED_EXPRESSION") version
    val at = (TvMemory.col[page] ?: 0).coerceIn(0, (list.size - 1).coerceAtLeast(0))
    var sorting by remember { mutableStateOf(false) }
    var cats by remember { mutableStateOf(false) } // in alto: "Categorie" invece di "Ordine"
    SideEffect {
        if (active) front.pad = Pad(
            key = { k ->
                if (sorting) when (k) { Key.DirectionDown -> { sorting = false; true }; Key.DirectionUp, Key.Back -> { sorting = false; false }; else -> { cats = k == Key.DirectionLeft && onCategories != null; true } }
                else if (k == Key.DirectionUp && at < cols) { sorting = sorts; sorts }
                else if (k == Key.Back) { TvMemory.col.remove(page); false }
                else { gridStep(k, at, cols, list.size)?.let { TvMemory.col[page] = it; version++ }; true }
            },
            ok = {
                if (sorting && cats) onCategories?.invoke()
                else if (sorting) { val o = com.carellice.iptvision.ListSort.optionsFor(section); vm.setSort(section, o[(o.indexOf(vm.sortOf(section)) + 1) % o.size]); TvMemory.col.remove(page) }
                else list.getOrNull(at)?.let(onOk)
            },
            hold = onHold?.let { f -> { if (!sorting) list.getOrNull(at)?.let(f) } },
        )
    }
    Box(Modifier.fillMaxSize()) {
        Row(Modifier.padding(start = Tv.Edge + 1.dp, end = Tv.Edge, top = 58.dp).fillMaxWidth().height(28.dp), Arrangement.SpaceBetween, Alignment.CenterVertically) {
            NxText(title, 18, 600)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                if (onCategories != null) TopPill("Categorie", sorting && cats)
                if (sorts) TopPill("Ordine: ${vm.sortOf(section).label}", sorting && !cats)
            }
        }
        if (list.isEmpty()) Empty("Nessun contenuto.")
        else TvGrid(list, at, !away && !sorting, cols, Tv.Edge, 94.dp, (960.dp - Tv.Edge * 2 - 5.dp * (cols - 1)) / cols, h, step, cell)
    }
}

/** I titoli di una collezione, dal primo uscito; oppure tutte le collezioni. */
@Composable
private fun TvSagaGrid(vm: AppViewModel, front: Front, section: Section, open: String, active: Boolean, away: Boolean) {
    val matched = rememberMatched(vm, vm.movies, vm.series)
    val one = matched?.firstOrNull { it.first.id == open.substringAfter('/') }
    if (one == null) TvSagas(vm, front, section, remember(matched) { sagasOf(matched, kindOf(section)) }, active, away)
    else GridPage(vm, front, "grid|$open", section, one.first.title, one.second, active, away, 6, 200.dp, 205.dp, { vm.openTitle(it) }, sorts = false) { Box(Modifier.fillMaxWidth().height(200.dp).clip(RoundedCornerShape(5.dp))) { PosterFace(vm, it) } }
}

/** Tutte le collezioni, dalla A alla Z. */
@Composable
internal fun TvSagas(vm: AppViewModel, front: Front, section: Section, sagas: List<Saga>, active: Boolean, away: Boolean) =
    GridPage(vm, front, "grid|$section|${Tmdb.SAGAS}", section, "Collezioni", remember(sagas) { sagas.sortedBy { it.row.title.lowercase() } }, active, away, 6, 200.dp, 205.dp, { vm.openCategory(section, "${Tmdb.SAGAS}/${it.row.id}") }, sorts = false) {
        Box(Modifier.fillMaxWidth().height(200.dp).clip(RoundedCornerShape(5.dp))) { PosterFace(vm, it) }
    }

@Composable
private fun TvTitleGrid(vm: AppViewModel, front: Front, film: Boolean, id: String, active: Boolean, away: Boolean) {
    val section = if (film) Section.Movies else Section.Series
    val lib = if (film) vm.movies else vm.series
    val name = if (id == ALL_ID) (if (film) "Tutti i film" else "Tutte le serie") else lib?.categories?.firstOrNull { it.id == id }?.name ?: ""
    val list = remember(lib, id, vm.positionsVersion, vm.sortOf(section)) { if (film) vm.moviesFor(id).map { it.title() } else vm.seriesFor(id).map { it.title() } }
    if (lib == null) { SideEffect { if (active) front.pad = Pad({ false }, {}) }; DownloadProgress("Caricamento…", if (film) vm.moviesProgress else vm.seriesProgress); return }
    GridPage(vm, front, "grid|$film|$id", section, name, list, active, away, 6, 200.dp, 205.dp, { vm.openTitle(it) }) { Box(Modifier.fillMaxWidth().height(200.dp).clip(RoundedCornerShape(5.dp))) { PosterFace(vm, it) } }
}

@Composable
private fun TvChannelGrid(vm: AppViewModel, front: Front, id: String, active: Boolean, away: Boolean) {
    val lib = vm.live
    val list = remember(lib, id, vm.favorites, vm.positionsVersion, vm.sortOf(Section.Live)) { if (lib == null) emptyList() else vm.channelsFor(id) }
    val name = vm.channelListName(id)
    if (lib == null) { SideEffect { if (active) front.pad = Pad({ false }, {}) }; if (vm.error != null) Empty(vm.error!!) else Loading("Caricamento canali…"); return }
    GridPage(vm, front, "grid|live|$id", Section.Live, name, list, active, away, 4, 126.dp, 176.dp, { vm.playChannel(it, list) }, { vm.push(Screen.ChannelDetail(it, list)) },
        onCategories = if (vm.section == Section.Live) ({ vm.categoryKind = Section.Live; vm.closeCategory(Section.Categories); TvMemory.forget(Section.Categories.name); vm.section = Section.Categories }) else null) { ChannelCell(vm, it as Channel, 126.dp) }
}

/** Categorie: in alto film, serie o canali, sotto le loro categorie. */
@Composable
private fun TvCategories(vm: AppViewModel, front: Front, active: Boolean, away: Boolean) {
    val kind = vm.categoryKind
    val lib = when (kind) { Section.Live -> vm.live; Section.Movies -> vm.movies; else -> vm.series }
    val tiles = remember(lib, kind, vm.positionsVersion) { if (lib == null) emptyList() else categoryTiles(vm, kind) }
    val page = "${Section.Categories.name}|$kind"
    var version by remember { mutableIntStateOf(0) }
    @Suppress("UNUSED_EXPRESSION") version
    val at = (TvMemory.col[page] ?: 0).coerceIn(0, (tiles.size - 1).coerceAtLeast(0))
    // Tornando da una categoria si riparte dal suo riquadro.
    var choosing by remember { mutableStateOf(TvMemory.col[page] == null) }
    val here = categoryKinds.indexOfFirst { it.first == kind }
    SideEffect {
        if (active) front.pad = Pad(
            key = { k ->
                if (choosing) when (k) {
                    Key.DirectionLeft, Key.DirectionRight -> { vm.categoryKind = categoryKinds[(here + if (k == Key.DirectionRight) 1 else -1).coerceIn(0, categoryKinds.lastIndex)].first; true }
                    Key.DirectionDown -> { if (tiles.isNotEmpty()) choosing = false; true }
                    else -> false
                }
                else if (k == Key.Back || k == Key.DirectionUp && at < 4) { choosing = true; true }
                else { gridStep(k, at, 4, tiles.size)?.let { TvMemory.col[page] = it; version++ }; true }
            },
            ok = {
                if (choosing) { if (tiles.isNotEmpty()) choosing = false }
                else tiles.getOrNull(at)?.let { TvMemory.col[page] = at; vm.openFromCategories(kind, it.first) }
            },
        )
    }
    Box(Modifier.fillMaxSize()) {
        Row(Modifier.padding(start = Tv.Edge, top = 58.dp), Arrangement.spacedBy(8.dp)) {
            categoryKinds.forEach { (s, name) ->
                val on = choosing && !away && s == kind
                Box(
                    Modifier.height(29.dp).clip(CircleShape).background(if (on) C.Text else if (s == kind) Color(0x40FFFAF0) else Color.Transparent).padding(horizontal = 16.dp),
                    Alignment.Center,
                ) { NxText(name, 13, 600, if (on) Color.Black else C.Text) }
            }
        }
        if (lib == null) { if (vm.error != null) Empty(vm.error!!) else Loading("Caricamento categorie…") }
        else key(kind) { TvGrid(tiles, at, !away && !choosing, 4, Tv.Edge, 100.dp, (960.dp - Tv.Edge * 2 - 15.dp) / 4, 76.dp, 81.dp) { CategoryTile((it as Pair<*, *>).second as String, Modifier.fillMaxWidth().height(76.dp)) } }
        val said = if (choosing) categoryKinds[here].second else tiles.getOrNull(at)?.second
        if (active && !away && said != null) Box(Modifier.size(1.dp).semantics { contentDescription = said; liveRegion = LiveRegionMode.Polite })
    }
}

@Composable
private fun ChannelCell(vm: AppViewModel, ch: Channel, h: Dp) {
    @Suppress("UNUSED_VARIABLE") val tick = vm.epgVersion
    val now = vm.epg.nowNext(ch).first
    Column {
        ChannelArt(ch, Modifier.fillMaxWidth().height(h).clip(RoundedCornerShape(5.dp))) { if (now != null) ProgressLine(now.progressAt(System.currentTimeMillis() / 1000), Modifier.align(Alignment.BottomCenter).fillMaxWidth()) }
        NxText(now?.title ?: ch.name, 13, 600, modifier = Modifier.padding(top = 6.dp))
        NxText(listOfNotNull(ch.num.takeIf { it > 0 }?.toString(), if (now != null) ch.name else "In diretta").joinToString("  "), 11, color = C.Text2)
    }
}

// ---------- Cerca ----------

private const val Keys = "abcdefghijklmnopqrstuvwxyz1234567890"

@Composable
private fun TvSearch(vm: AppViewModel, front: Front, active: Boolean, away: Boolean, onVoiceSearch: () -> Unit) {
    val q = vm.searchQuery
    val cat = rememberCatalog(vm, null)
    // Una lettera alla volta: si cerca quando ci si ferma.
    var asked by remember { mutableStateOf(q) }
    LaunchedEffect(q) { if (q.isNotBlank()) delay(300); asked = q }
    val scope = vm.searchScope
    val results = remember(asked, scope, vm.live, vm.movies, vm.series) { vm.search(asked, scope) }
    val jellyfin = rememberJellyfin(vm, q, scope)
    val sagas = rememberFoundSagas(vm, asked, scope)
    val list: List<Any> = remember(results, jellyfin, sagas, asked, scope, cat.charts, cat.recent, vm.live, vm.positionsVersion) {
        if (scope == SearchScope.Seen) vm.seenTitles().matching(asked).sortedBy { it.name }.map { it.title }
        else if (asked.isBlank()) when (scope) {
            SearchScope.Channels -> vm.channelsFor(ALL_ID).take(40)
            else -> (cat.charts.flatMap { it.second } + cat.recent).distinctBy { it.key }.filter { scope == SearchScope.All || (it.kind == Tmdb.Kind.Movie) == (scope == SearchScope.Movies) }.take(40)
        }
        else sagas.take(4) + results.channels.take(4) + jellyfin.take(4) + results.movies.map { it.title() } + results.series.map { it.title() } + jellyfin.drop(4) + results.channels.drop(4) + sagas.drop(4)
    }
    val tips: List<Pair<String, () -> Unit>> = remember(results, asked, cat.cats, vm.live) {
        if (asked.isBlank()) listOf("Cosa guardo?" to { vm.openQuiz() }, "Mi sento fortunato" to { vm.openQuiz(lucky = true) }, "Tutti i canali" to { vm.section = Section.Live; vm.openCategory(Section.Live, ALL_ID) }) +
            cat.cats.map { c -> c.name to { vm.section = Section.Discover; vm.openCategory(Section.Discover, "${if (c.film) "m" else "s"}:${c.id}") } }
        else results.categories.map { c -> c.name to { vm.openCategoryHit(c) } } + results.channels.take(12).map { c -> c.name to { vm.setQuery(c.name) } }
    }
    val channels = remember(list) { list.filterIsInstance<Channel>() }
    // zona 0: tasti (0..2 la fila in alto: spazio, cancella, voce), 1: suggerimenti, 2: risultati, 3: cosa cercare
    // Tornando da una collezione si è ancora sui risultati.
    var zone by remember { mutableIntStateOf(TvMemory.col.remove("${Section.Search.name}|zone") ?: 0) }
    var kr by remember { mutableIntStateOf(1) }
    var kc by remember { mutableIntStateOf(0) }
    var sc by remember { mutableIntStateOf(scope.ordinal) }
    var tip by remember(asked, scope) { mutableIntStateOf(0) }
    var at by remember(asked, scope) { mutableIntStateOf(TvMemory.col["search|$scope|$asked"] ?: 0) }
    LaunchedEffect(at) { TvMemory.col["search|$scope|$asked"] = at }
    if (zone == 2 && list.isEmpty() || zone == 1 && tips.isEmpty()) zone = 0
    SideEffect {
        if (active) front.pad = Pad(
            key = { k ->
                when (zone) {
                    0 -> when (k) {
                        Key.DirectionUp -> if (kr == 0) false else { if (kr == 1) kc /= 2; kr--; true }
                        Key.DirectionDown -> { if (kr == 6) { if (tips.isNotEmpty()) zone = 1 } else { if (kr == 0) kc *= 2; kr++ }; true }
                        Key.DirectionLeft -> { if (kc > 0) kc--; true }
                        Key.DirectionRight -> { if (kc < (if (kr == 0) 2 else 5)) kc++ else zone = if (list.isNotEmpty()) 2 else 3; true }
                        Key.Back -> if (q.isNotEmpty()) { vm.setQuery(""); true } else false
                        else -> false
                    }
                    1 -> when (k) {
                        Key.DirectionUp -> { if (tip > 0) tip-- else zone = 0; true }
                        Key.DirectionDown -> { if (tip < tips.lastIndex) tip++; true }
                        Key.DirectionRight -> { if (list.isNotEmpty()) zone = 2; true }
                        Key.Back -> { zone = 0; true }
                        else -> true
                    }
                    3 -> when (k) {
                        Key.DirectionLeft -> { if (sc > 0) sc-- else zone = 0; true }
                        Key.DirectionRight -> { if (sc < SearchScope.entries.lastIndex) sc++; true }
                        Key.DirectionDown -> { if (list.isNotEmpty()) zone = 2; true }
                        Key.Back -> { zone = 0; true }
                        else -> false
                    }
                    else -> when (k) {
                        Key.Back -> { zone = 0; true }
                        else -> { val n = gridStep(k, at, 4, list.size); if (n != null) { at = n; true } else if (k == Key.DirectionLeft) { zone = 0; true } else if (k == Key.DirectionUp) { sc = scope.ordinal; zone = 3; true } else false }
                    }
                }
            },
            ok = {
                when (zone) {
                    0 -> if (kr == 0) when (kc) { 0 -> if (q.isNotEmpty() && !q.endsWith(" ")) vm.setQuery("$q "); 1 -> vm.setQuery(q.dropLast(1)); else -> onVoiceSearch() } else vm.setQuery(q + Keys[(kr - 1) * 6 + kc])
                    1 -> tips.getOrNull(tip)?.second?.invoke()
                    3 -> vm.changeScope(SearchScope.entries[sc])
                    else -> when (val o = list.getOrNull(at)) {
                        is Title -> vm.openTitle(o)
                        is Channel -> vm.playChannel(o, channels)
                        is Saga -> { TvMemory.col["${Section.Search.name}|zone"] = 2; vm.openCategory(Section.Search, o.open) }
                    }
                }
            },
            // OK tenuto premuto: su cancella svuota la ricerca, su un canale apre la sua scheda.
            hold = if (zone == 0 && kr == 0 && kc == 1) ({ vm.setQuery("") }) else if (zone == 2) (list.getOrNull(at) as? Channel)?.let { c -> { vm.push(Screen.ChannelDetail(c, channels)) } } else null,
        )
    }
    Box(Modifier.fillMaxSize()) {
        val here = zone == 0 && !away
        Column(Modifier.offset(Tv.Edge - 1.dp, 58.dp).width(216.dp), Arrangement.spacedBy(2.5.dp)) {
            Row(horizontalArrangement = Arrangement.spacedBy(2.5.dp)) {
                listOf(Icons.Outlined.SpaceBar to "Spazio", Icons.AutoMirrored.Outlined.Backspace to "Cancella", Icons.Outlined.Mic to "Ricerca vocale").forEachIndexed { i, (icon, d) ->
                    KeyCap(here && kr == 0 && kc == i, Modifier.weight(1f)) { Icon(icon, d, tint = C.Text, modifier = Modifier.size(18.dp)) }
                }
            }
            repeat(6) { r -> Row(horizontalArrangement = Arrangement.spacedBy(2.5.dp)) { repeat(6) { c -> KeyCap(here && kr == r + 1 && kc == c, Modifier.weight(1f)) { NxText("${Keys[r * 6 + c]}", 16, 500) } } } }
        }
        // I suggerimenti scorrono sotto la tastiera.
        val tp by animateFloatAsState((tip - 3).coerceAtLeast(0).toFloat(), Tv.move(), label = "tips")
        Box(Modifier.offset(Tv.Edge - 1.dp, 308.dp).width(216.dp).height(232.dp).clipToBounds()) {
            for (i in (tip - 8).coerceAtLeast(0)..(tip + 8).coerceAtMost(tips.lastIndex)) {
                val on = zone == 1 && i == tip && !away
                Box(Modifier.offset { IntOffset(0, (36.dp * (i - tp)).roundToPx()) }.fillMaxWidth().height(34.dp).clip(CircleShape).background(if (on) C.Text else Color.Transparent).padding(horizontal = 18.dp), Alignment.CenterStart) { NxText(tips[i].first, 14, 600, if (on) Color.Black else Nx.Soft) }
            }
        }
        Row(Modifier.offset(286.dp, 58.dp).width(330.dp).height(26.dp), verticalAlignment = Alignment.CenterVertically) {
            if (q.isEmpty()) NxText(if (scope == SearchScope.Seen) "I tuoi titoli visti" else "Ricerche suggerite", 18, 500) else { Icon(Icons.Outlined.Search, null, tint = C.Text, modifier = Modifier.size(17.dp)); HSpace(9.dp); NxText(q, 18, 500) }
        }
        Row(Modifier.align(Alignment.TopEnd).padding(top = 57.dp, end = Tv.Edge), Arrangement.spacedBy(6.dp)) { SearchScope.entries.forEachIndexed { i, s -> TopPill(s.label, zone == 3 && i == sc && !away, s == scope) } }
        if (q != asked || vm.moviesLoading || vm.seriesLoading) CircularProgressIndicator(Modifier.offset(590.dp, 270.dp).size(30.dp), color = C.Accent, strokeWidth = 3.dp)
        else if (list.isEmpty()) NxText(if (q.isBlank()) "Nessun titolo." else "Nessun risultato per \"$q\".", 15, color = C.Text2, modifier = Modifier.offset(286.dp, 100.dp))
        if (q == asked) key(asked, scope) {
            TvGrid(list, at.coerceIn(0, (list.size - 1).coerceAtLeast(0)), zone == 2 && !away, 4, 286.dp, 94.dp, 153.dp, 207.dp) { Box(Modifier.fillMaxWidth().height(207.dp).clip(RoundedCornerShape(5.dp))) {
                if (it is Saga) SagaFound(it, RoundedCornerShape(5.dp)) else PosterFace(vm, it, named = true)
                // I titoli di Jellyfin stanno insieme agli altri: si riconoscono dal nome in alto.
                if (it is Title && isJellyfin(it.key)) Tags(listOf("Jellyfin"), Modifier.align(Alignment.TopEnd).padding(6.dp))
            } }
        }
        val said = when (zone) { 0 -> if (kr == 0) listOf("Spazio", "Cancella", "Ricerca vocale")[kc] else "${Keys[(kr - 1) * 6 + kc]}"; 1 -> tips.getOrNull(tip)?.first; 3 -> SearchScope.entries[sc].label; else -> when (val o = list.getOrNull(at)) { is Title -> o.name; is Channel -> o.name; is Saga -> "Collezione ${o.row.title}"; else -> null } }
        if (active && !away && said != null) Box(Modifier.size(1.dp).semantics { contentDescription = said; liveRegion = LiveRegionMode.Polite })
    }
}

@Composable
internal fun KeyCap(on: Boolean, modifier: Modifier, h: Dp = 32.dp, content: @Composable () -> Unit) =
    Box(modifier.height(h).clip(RoundedCornerShape(3.dp)).background(if (on) Color(0xFF8A7F66) else Color(0xFF3A3527)).then(if (on) Modifier.border(2.dp, C.Text, RoundedCornerShape(3.dp)) else Modifier), Alignment.Center) { content() }

// ---------- Impostazioni ----------

@Composable
private fun TvSettings(vm: AppViewModel, front: Front, active: Boolean, away: Boolean) {
    val inside = remember { FocusRequester() }
    SideEffect { if (active) front.pad = Pad({ false }, {}, native = true) }
    LaunchedEffect(active, away) { if (active && !away) { delay(150); runCatching { inside.requestFocus() } } }
    Box(Modifier.fillMaxSize().padding(top = 58.dp), Alignment.TopCenter) { Box(Modifier.width(680.dp).focusRequester(inside).focusGroup()) { SettingsSection(vm) } }
}
