package com.carellice.iptvision.ui

import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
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
import com.carellice.iptvision.data.Entry
import com.carellice.iptvision.data.Movie
import com.carellice.iptvision.data.Series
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

/** Un titolo del catalogo con la sua scheda TMDB, se trovata. */
internal class Title(val movie: Entry<Movie>?, val show: Entry<Series>?, val tmdb: Tmdb.Card?) {
    val isMovie get() = movie != null
    val key: String get() = movie?.item?.key ?: show!!.item.key
    val name: String get() = movie?.item?.name ?: show!!.item.name
    val year: String? get() = movie?.item?.year ?: show?.item?.year
    val initials: String get() = movie?.item?.initials ?: show!!.item.initials
    /** La locandina della lista, se c'è: vince su quella di TMDB, che cercando per nome a volte prende il titolo sbagliato. */
    val poster: String? get() = (movie?.item?.poster ?: show?.item?.cover)?.takeIf { it.isNotBlank() }
    val kind get() = if (isMovie) Tmdb.Kind.Movie else Tmdb.Kind.Tv
}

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

/** Cosa si sta caricando, sempre in vista in alto: una linea che scorre sul bordo e un'etichetta. Niente se non carica nulla. */
@Composable
internal fun BoxScope.LoadingBadge(vm: AppViewModel, extra: String?) {
    val text = when {
        vm.moviesLoading && vm.movies == null -> "Carico i film" + pct(vm.moviesProgress)
        vm.seriesLoading && vm.series == null -> "Carico le serie" + pct(vm.seriesProgress)
        vm.catalogUpdating > 0 || vm.moviesLoading || vm.seriesLoading -> "Cerco titoli nuovi…"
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
