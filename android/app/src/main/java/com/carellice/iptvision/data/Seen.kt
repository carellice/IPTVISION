package com.carellice.iptvision.data

import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/** Un titolo visto fino in fondo. [name] è normalizzato, per cercarlo e ordinarlo; [at] in ms (0 = prima che le app lo ricordassero). */
class Seen<T>(val title: T, val name: String, val year: String?, val at: Long)

private fun decade(year: String?) = year?.take(4)?.toIntOrNull()?.takeIf { it >= 1900 }?.let { it / 10 * 10 } ?: 0

/**
 * "Visti" come un album di ricordi: mese per mese, dall'ultimo. In fondo quelli senza data, per decennio di uscita e dalla A alla Z.
 * Le stesse regole di PWA/shared/seen.ts.
 */
fun <T> seenGroups(list: List<Seen<T>>): List<Pair<String, List<T>>> {
    val month = SimpleDateFormat("LLLL yyyy", Locale.ITALIAN)
    return list.sortedWith(compareByDescending<Seen<T>> { it.at }.thenByDescending { decade(it.year) }.thenBy { it.name })
        .groupBy({ s -> if (s.at > 0) month.format(Date(s.at)).replaceFirstChar { it.uppercase() } else "Visti in passato · " + (decade(s.year).takeIf { it > 0 }?.let { "Anni $it" } ?: "Senza anno") }, { it.title })
        .toList()
}

/** Quelli con tutte le parole di [q] nel nome, anche a metà parola. */
fun <T> List<Seen<T>>.matching(q: String): List<Seen<T>> {
    val words = TextHelpers.normalize(q).split(' ').filter { it.isNotEmpty() }
    return filter { s -> words.all { it in s.name } }
}
