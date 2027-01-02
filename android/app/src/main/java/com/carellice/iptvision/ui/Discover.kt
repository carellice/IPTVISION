package com.carellice.iptvision.ui

import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.material.icons.filled.Movie
import androidx.compose.material.icons.filled.Tv
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asComposePath
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.SearchScope
import com.carellice.iptvision.Section
import com.carellice.iptvision.data.Entry
import com.carellice.iptvision.data.Movie
import com.carellice.iptvision.data.Series
import com.carellice.iptvision.data.Title
import com.carellice.iptvision.data.Tmdb
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.unit.Dp
import com.carellice.iptvision.Library

// "Film e serie" con la chiave TMDB: film e serie in una sola schermata, come le app di streaming.
// In alto un titolo di tendenza che cambia da solo, poi le righe: continua a guardare, la mia lista,
// tendenze, generi e in fondo le categorie della lista. Come PWA/web/src/screens/Discover.tsx.

internal fun Entry<Movie>.title(t: Tmdb.Card? = null) = Title(this, null, t)
@JvmName("seriesTitle") internal fun Entry<Series>.title(t: Tmdb.Card? = null) = Title(null, this, t)

internal fun AppViewModel.openTitle(t: Title) {
    if (t.movie != null) openMovieEntry(t.movie) else openSeriesEntry(t.show!!)
}

/** La scheda TMDB già nota (dalle righe), altrimenti chiesta a TMDB; nulla se [enabled] è falso. */
@Composable
internal fun rememberTmdb(vm: AppViewModel, kind: Tmdb.Kind, name: String, year: String?, known: Tmdb.Card? = null, enabled: Boolean = true): Tmdb.Card? {
    val key = vm.tmdbKey
    val v by produceState(known, kind, name, year, known, enabled, key) {
        value = known ?: if (enabled && key.isNotEmpty()) Tmdb.lookup(key, kind, name, year) else null
    }
    return v
}

/** Righe TMDB già confrontate col catalogo: tornando alla pagina non si rifà il lavoro (e la pagina non salta). */
private object Saved {
    var matchKey: List<Any?>? = null
    var match: List<Pair<Tmdb.Row, List<Title>>>? = null
}

@Composable
internal fun rememberMatched(vm: AppViewModel, movies: Library<Movie>?, series: Library<Series>?): List<Pair<Tmdb.Row, List<Title>>>? {
    // Le liste di TMDB diventano titoli del catalogo, ognuno una volta per riga (lavoro pesante: fuori dal thread della UI).
    val rows = vm.tmdbRows
    val matchKey = listOf(System.identityHashCode(movies), System.identityHashCode(series), System.identityHashCode(rows))
    val known0 = Saved.match.takeIf { Saved.matchKey == matchKey && rows != null }
    val matched by produceState(known0, movies, series, rows) {
        if (rows == null) { value = null; return@produceState }
        if (known0 != null) { value = known0; return@produceState }
        value = withContext(Dispatchers.Default) {
            val index = Tmdb.index(movies?.items.orEmpty(), series?.items.orEmpty())
            rows.map { r ->
                val seen = HashSet<String>()
                r to r.items.mapNotNull { c ->
                    @Suppress("UNCHECKED_CAST")
                    val t = when (val e = Tmdb.find(c, index)) {
                        null -> null
                        else -> if (c.kind == Tmdb.Kind.Movie) (e as Entry<Movie>).title(c) else (e as Entry<Series>).title(c)
                    }
                    t?.takeIf { seen.add(it.key) }
                }
            }
        }
        Saved.matchKey = matchKey; Saved.match = value
    }
    return matched
}

/** Una collezione di TMDB con i titoli che ci sono davvero: si apre come una categoria, col suo codice. Con [jellyfin] è tra i risultati della ricerca, coi titoli di lì. */
internal class Saga(val row: Tmdb.Row, val count: Int, val jellyfin: Boolean = false) {
    val open get() = if (jellyfin) Tmdb.SAGA_JELLYFIN + row.id else row.id
    val poster get() = Tmdb.img(row.poster ?: row.items.firstNotNullOfOrNull { it.poster })
    val backdrop get() = Tmdb.img(row.backdrop ?: row.items.firstNotNullOfOrNull { it.backdrop }, "w780")
}

/** Quelle con più di un titolo del tipo [kind]: tra le serie ne restano poche, quasi tutte sono di film. */
internal fun sagasOf(matched: List<Pair<Tmdb.Row, List<Title>>>?, kind: Tmdb.Kind?): List<Saga> =
    matched.orEmpty().filter { (r, l) -> r.saga && l.count { kind == null || it.kind == kind } > 1 }.map { (r, l) -> Saga(r, l.size) }

internal fun kindOf(section: Section) = when (section) { Section.Movies -> Tmdb.Kind.Movie; Section.Series -> Tmdb.Kind.Tv; else -> null }

/** Le collezioni che rispondono alla ricerca: quelle della lista, poi quelle di Jellyfin. */
@Composable
internal fun rememberFoundSagas(vm: AppViewModel, q: String, scope: SearchScope): List<Saga> {
    val asking = q.trim().length > 1 && scope != SearchScope.Channels && scope != SearchScope.Seen
    val matched = rememberMatched(vm, vm.movies, vm.series)
    val own = vm.jellyfin?.takeIf { asking }?.let { rememberSagas(vm, it) }.orEmpty()
    return remember(matched, own, q, scope) {
        if (!asking) return@remember emptyList()
        val kind = when (scope) { SearchScope.Movies -> Tmdb.Kind.Movie; SearchScope.Series -> Tmdb.Kind.Tv; else -> null }
        Tmdb.searchSagas(sagasOf(matched, kind) + own.filter { s -> kind == null || s.row.items.count { it.kind == kind } > 1 }.map { Saga(it.row, it.count, jellyfin = true) }, q) { it.row.title }
    }
}

/** Una collezione tra i risultati della ricerca: bordo acceso ed etichetta, così non si confonde con un film. */
@Composable
internal fun SagaFound(s: Saga, shape: androidx.compose.ui.graphics.Shape) = androidx.compose.foundation.layout.Box(Modifier.fillMaxSize()) {
    SagaFace(s)
    androidx.compose.foundation.layout.Box(Modifier.fillMaxSize().border(7.dp, C.Accent.copy(alpha = 0.3f), shape).border(2.5.dp, C.Accent, shape))
    NxText("COLLEZIONE", 9, 900, C.OnAccent, modifier = Modifier.align(Alignment.TopStart).background(C.Accent, androidx.compose.foundation.shape.RoundedCornerShape(bottomEnd = 6.dp)).padding(horizontal = 7.dp, vertical = 4.dp))
}

/** La locandina di una collezione, col nome sopra e quanti titoli ha. */
@Composable
internal fun SagaFace(s: Saga) = androidx.compose.foundation.layout.Box(Modifier.fillMaxSize()) {
    Artwork(s.poster, "", Modifier.fillMaxSize())
    Column(
        Modifier.align(Alignment.BottomCenter).fillMaxWidth().background(Brush.verticalGradient(0f to Color.Transparent, 0.45f to Color(0xB3000000), 1f to Color(0xF2000000)))
            .padding(start = 7.dp, end = 7.dp, top = 34.dp, bottom = 7.dp),
    ) {
        NxText(s.row.title, 13, 700, lines = 3, lineHeight = 1.15f)
        NxText("${s.count} titoli" + if (s.jellyfin) " su Jellyfin" else "", 11, color = Nx.Soft, modifier = Modifier.padding(top = 2.dp))
    }
}

/**
 * Cifre della classifica come su Windows: il disegno del numero pieno del colore di fondo, con un contorno sottile.
 * Disegnate come sagoma e non come testo, così il 10 non si accavalla e niente viene tagliato sopra o sotto.
 */
@Composable
internal fun RankNumber(n: Int, height: androidx.compose.ui.unit.Dp, modifier: Modifier = Modifier) {
    val fill = C.Bg
    val line = C.Text3
    val (glyphs, bounds) = remember(n) {
        val path = android.graphics.Path()
        android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG).apply {
            typeface = android.graphics.Typeface.create("sans-serif-black", android.graphics.Typeface.NORMAL)
            textSize = 190f
        }.getTextPath("$n", 0, "$n".length, 0f, 0f, path)
        path to android.graphics.RectF().also { path.computeBounds(it, true) }
    }
    if (bounds.height() <= 0f) return
    androidx.compose.foundation.Canvas(modifier.size(height * (bounds.width() / bounds.height()), height)) {
        val stroke = size.height * 2.5f / 150f
        val k = (size.height - stroke) / bounds.height()
        val p = android.graphics.Path(glyphs).apply {
            transform(android.graphics.Matrix().apply { setTranslate(-bounds.left, -bounds.top); postScale(k, k); postTranslate(stroke / 2, stroke / 2) })
        }.asComposePath()
        drawPath(p, fill)
        drawPath(p, line, style = Stroke(width = stroke, join = androidx.compose.ui.graphics.StrokeJoin.Round))
    }
}

/** Riquadro che pulsa al posto di un contenuto in arrivo. */
@Composable
internal fun Modifier.shimmer(): Modifier {
    val x by rememberInfiniteTransition(label = "shimmer").animateFloat(-1f, 2f, infiniteRepeatable(tween(1300, easing = LinearEasing)), label = "x")
    val base = C.Text.copy(alpha = 0.07f)
    val shine = C.Text.copy(alpha = 0.16f)
    return drawBehind {
        val w = size.width.coerceAtLeast(1f)
        drawRect(Brush.linearGradient(listOf(base, shine, base), start = Offset(w * x - w * 0.6f, 0f), end = Offset(w * x, size.height)))
    }
}

private fun pct(p: Pair<Long, Long>?): String {
    val (read, total) = p ?: return "…"
    return if (total > 0) " · ${(read * 100 / total).coerceIn(0, 100)}%" else String.format(java.util.Locale.ITALY, " · %.1f MB", read / 1_048_576.0)
}

/** Il primo download di film e serie, sempre in vista in alto: una linea che scorre sul bordo e un'etichetta. Gli aggiornamenti dopo non si vedono. */
@Composable
internal fun BoxScope.LoadingBadge(vm: AppViewModel, extra: String?) {
    val text = when {
        vm.moviesProgress != null -> "Carico i film" + pct(vm.moviesProgress)
        vm.seriesProgress != null -> "Carico le serie" + pct(vm.seriesProgress)
        else -> extra
    }
    // L'ultima etichetta resta mentre il riquadro sparisce.
    var shown by remember { mutableStateOf("") }
    androidx.compose.runtime.SideEffect { if (text != null) shown = text }
    AnimatedVisibility(text != null, Modifier.align(Alignment.TopCenter), enter = fadeIn(), exit = fadeOut()) {
        // In alto a destra: non copre i titoli delle righe.
        Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.End) {
            LinearProgressIndicator(Modifier.fillMaxWidth().height(3.dp), color = C.Accent, trackColor = Color.Transparent)
            Row(
                Modifier.padding(top = 10.dp, end = 20.dp).clip(RoundedCornerShape(50)).background(Color(0xD9000000)).padding(horizontal = 14.dp, vertical = 8.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                CircularProgressIndicator(Modifier.size(16.dp), color = Color.White, strokeWidth = 2.dp)
                Text(text ?: shown, color = Color.White, fontSize = 13.sp, fontWeight = FontWeight.SemiBold, maxLines = 1)
            }
        }
    }
}

// ---------- La mia lista ----------
