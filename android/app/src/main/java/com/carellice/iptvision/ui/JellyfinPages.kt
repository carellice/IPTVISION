package com.carellice.iptvision.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items as gridItems
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.unit.dp
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.SearchScope
import com.carellice.iptvision.Section
import com.carellice.iptvision.data.Jellyfin
import com.carellice.iptvision.data.Title
import com.carellice.iptvision.data.Tmdb
import kotlinx.coroutines.delay

// La pagina del Jellyfin di chi usa l'app, che c'è solo se è collegato in Impostazioni: le stesse righe, locandine e
// griglie della home, sul telefono e sulla TV. Come PWA/web/src/screens/Jellyfin.tsx.

private const val EMPTY = "Qui non c'è ancora nessun film e nessuna serie."

@Composable
private fun rememberFresh(j: Jellyfin): Set<String> = remember(j.recent) {
    val from = System.currentTimeMillis() / 1000 - 14 * 86400
    j.recent.filter { t -> t.movie?.let { it.item.added > from } == true }.mapTo(HashSet()) { it.key }
}

/** Tra cosa scegliere il titolo grande: gli ultimi arrivati, meglio se con la loro scena e la trama. */
@Composable
private fun rememberBest(j: Jellyfin): List<Title> = remember(j.recent) { j.recent.filter { it.tmdb?.backdrop != null && it.tmdb.overview.isNotBlank() }.ifEmpty { j.recent } }

/** Le collezioni di TMDB che ci sono anche qui, cercate quando arrivano e a ogni rilettura della libreria. */
@Composable
internal fun rememberSagas(vm: AppViewModel, j: Jellyfin): List<Saga> {
    // La ricerca non legge le librerie; la pagina di Jellyfin invece le aspetta, per non cercarle due volte.
    LaunchedEffect(vm.tmdbRows, j.shelves) { if (j.shelves != null || vm.section == Section.Search) j.findSagas(vm.tmdbRows.orEmpty()) }
    return remember(j.sagas) { j.sagas.map { (row, _, n) -> Saga(row, n) } }
}

private fun Jellyfin.shelf(open: String?) = shelves?.firstOrNull { it.id == open } ?: sagas.firstOrNull { it.first.id == open?.substringAfter('/') }?.second

/** Le librerie e i generi con abbastanza titoli; di quelli non ancora visti non si sa. */
private fun Jellyfin.filled() = shelves.orEmpty().filter { s -> rows[s.id].let { it == null || it.size >= s.least } }

/** Quello che ha Jellyfin, chiesto quando si smette di scrivere. */
@Composable
internal fun rememberJellyfin(vm: AppViewModel, q: String, scope: SearchScope): List<Title> {
    val j = vm.jellyfin
    val found by produceState(emptyList<Title>(), j, q, scope) {
        val text = q.trim()
        if (j == null || text.length < 2 || scope == SearchScope.Channels || scope == SearchScope.Seen) { value = emptyList(); return@produceState }
        delay(300)
        value = j.search(text, when (scope) { SearchScope.Movies -> "Movie"; SearchScope.Series -> "Series"; else -> "Movie,Series" })
    }
    return found
}

// ---------- Telefono e tablet ----------

@Composable
internal fun JellyfinSection(vm: AppViewModel, open: String?) {
    val j = vm.jellyfin ?: return
    val shelf = j.shelf(open)
    if (shelf != null) JellyfinGrid(vm, j, shelf) else if (open == Tmdb.SAGAS) SagasPage(vm, Section.Jellyfin, rememberSagas(vm, j)) else JellyfinPage(vm, j)
}

@Composable
private fun JellyfinPage(vm: AppViewModel, j: Jellyfin) {
    val shelves = j.shelves
    val best = rememberBest(j)
    val fresh = rememberFresh(j)
    val sagas = rememberSagas(vm, j)
    val rows = j.filled()
    var menu by remember { mutableStateOf<Title?>(null) }
    val groups = remember(shelves) {
        shelves.orEmpty().groupBy { it.filter.first == "genreIds" }.flatMap { (genres, l) -> listOf("" to if (genres) "Generi" else "Librerie") + l.map { it.id to it.title } }
    }
    @Suppress("UNUSED_VARIABLE") val pv = vm.positionsVersion
    NxPage(
        vm, title = { HeadTitle("Jellyfin") { vm.section = Section.Discover } }, actions = { NxIcon(Icons.Default.Refresh, "Aggiorna") { j.refresh(again = true, all = true) } },
        chips = { DropChip("Sfoglia", groups) { vm.openCategory(Section.Jellyfin, it) } },
    ) {
        if (shelves == null) {
            val error = j.error
            if (error == null) { item { HeroFrame { Box(Modifier.fillMaxSize().shimmer()) } }; items(2) { SkeletonRow() } }
            else item {
                Column(Modifier.fillMaxWidth().padding(20.dp), Arrangement.spacedBy(16.dp), Alignment.CenterHorizontally) {
                    NxText(error, 15, color = C.Text2, lines = 4)
                    NxButton("Riprova", Icons.Default.Refresh, false) { j.refresh() }
                }
            }
            return@NxPage
        }
        if (best.isNotEmpty()) item("hero") { TitleHero(vm, null, emptyList(), best, false, page = Section.Jellyfin.name) }
        j.error?.let { e -> item("error") { NxText(e, 13, color = C.Danger, lines = 3, modifier = Modifier.padding(12.dp)) } }
        if (j.resume.isNotEmpty()) item("cont") { NxRow("Continua a guardare") { items(j.resume, key = { it.key }) { t -> Box(Modifier.animateItem()) { ContinueCard(vm, t) { menu = t } } } } }
        if (j.mine.isNotEmpty()) item("mine") { NxRow("La mia lista") { items(j.mine, key = { it.key }) { t -> Box(Modifier.animateItem()) { PosterCard(vm, t) } } } }
        if (j.recent.isNotEmpty()) item("recent") { NxRow("Aggiunti di recente") { items(j.recent, key = { it.key }) { PosterCard(vm, it, fresh = it.key in fresh) } } }
        if (sagas.isNotEmpty()) item("sagas") { SagaRow(vm, sagas) }
        items(rows, key = { it.id }) { s ->
            val titles = j.rows[s.id]
            LaunchedEffect(s.id, titles == null) { j.loadRow(s) }
            if (titles == null) SkeletonRow() else NxRow(s.title, { vm.openCategory(Section.Jellyfin, s.id) }) { items(titles, key = { it.key }) { PosterCard(vm, it) } }
        }
        if (j.recent.isEmpty() && rows.isEmpty()) item { Empty(EMPTY, Modifier.fillMaxWidth().height(240.dp)) }
    }
    menu?.let { TitleSheet(vm, it) { menu = null } }
}

/** Tutti i titoli di una libreria o di un genere. */
@Composable
private fun JellyfinGrid(vm: AppViewModel, j: Jellyfin, shelf: Jellyfin.Shelf) {
    val g = rememberGrid(vm, j, shelf)
    Column(Modifier.fillMaxSize().statusBarsPadding()) {
        SubHead(shelf.title, { vm.leaveCategory(vm.section) }) { if (!shelf.saga) SortButton(vm, Section.Jellyfin, compact = true) }
        if (g == null || g.titles.isEmpty()) {
            val error = j.error
            if (error != null) Empty(error) else if (g?.loading == false) Empty(EMPTY) else Loading("Caricamento…")
            return@Column
        }
        PosterGrid(vm, g.titles)
    }
}

@Composable
private fun rememberGrid(vm: AppViewModel, j: Jellyfin, shelf: Jellyfin.Shelf): Jellyfin.Grid? {
    val sort = vm.sortOf(Section.Jellyfin)
    LaunchedEffect(shelf.id, sort) { j.loadGrid(shelf, sort) }
    return j.grid?.takeIf { it.id == shelf.id && it.sort == sort }
}

// ---------- TV ----------

@Composable
internal fun TvJellyfin(vm: AppViewModel, front: Front, open: String?, active: Boolean, away: Boolean) {
    val j = vm.jellyfin ?: return
    j.shelf(open)?.let { TvJellyfinGrid(vm, front, j, it, active, away); return }
    if (open == Tmdb.SAGAS) { TvSagas(vm, front, Section.Jellyfin, rememberSagas(vm, j), active, away); return }
    val best = rememberBest(j)
    val hero = rememberHero(null, emptyList(), best, false, page = Section.Jellyfin.name)
    val fresh = rememberFresh(j)
    val loaded = j.rows.toMap()
    val sagas = rememberSagas(vm, j)
    val shelves = remember(j.resume, j.mine, j.recent, j.shelves, loaded, sagas) {
        listOfNotNull(
            Shelf("cont", "Continua a guardare") { j.resume }.takeIf { j.resume.isNotEmpty() },
            Shelf("mine", "La mia lista") { j.mine }.takeIf { j.mine.isNotEmpty() },
            Shelf("recent", "Aggiunti di recente") { j.recent }.takeIf { j.recent.isNotEmpty() },
            sagaShelf(vm, sagas),
        ) + j.filled().map { s ->
            // Una riga si chiede quando ci si avvicina; "Vedi tutto" arriva insieme ai titoli.
            Shelf(s.id, s.title, { vm.openCategory(Section.Jellyfin, s.id) }.takeIf { s.id in loaded }) { loaded[s.id] ?: emptyList<Title>().also { j.loadRow(s) } }
        }
    }
    val problem = if (j.shelves == null) j.error else EMPTY.takeIf { shelves.isEmpty() }
    if (problem != null) {
        SideEffect { if (active) front.pad = Pad({ false }, { j.refresh(again = true, all = true) }) }
        Empty("$problem Premi OK per riprovare.")
    } else TvShelves(vm, front, Section.Jellyfin.name, best.isNotEmpty() || j.shelves == null, hero, shelves, active, away, loading = j.shelves == null) { t ->
        listOfNotNull("Aggiunto di recente".takeIf { t.key in fresh })
    }
}

@Composable
private fun TvJellyfinGrid(vm: AppViewModel, front: Front, j: Jellyfin, shelf: Jellyfin.Shelf, active: Boolean, away: Boolean) {
    val g = rememberGrid(vm, j, shelf)
    if (g == null || g.loading && g.titles.isEmpty()) {
        SideEffect { if (active) front.pad = Pad({ false }, {}) }
        val error = j.error
        if (error != null) Empty(error) else Loading("Caricamento…")
        return
    }
    GridPage(vm, front, "grid|jellyfin|${shelf.id}", Section.Jellyfin, shelf.title, g.titles, active, away, 6, 200.dp, 205.dp, { vm.openTitle(it) }, sorts = !shelf.saga) {
        Box(Modifier.fillMaxWidth().height(200.dp).clip(RoundedCornerShape(5.dp))) { PosterFace(vm, it) }
    }
}
