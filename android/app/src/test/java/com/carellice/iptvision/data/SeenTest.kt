package com.carellice.iptvision.data

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.text.SimpleDateFormat
import java.util.Locale

class SeenTest {
    private fun seen(name: String, at: String? = null, year: String? = null) =
        Seen(name, TextHelpers.normalize(name), year, at?.let { SimpleDateFormat("yyyy-MM-dd", Locale.ROOT).parse(it)!!.time } ?: 0L)

    @Test
    fun monthsFromTheLastThenDecades() {
        val g = seenGroups(listOf(seen("Zeta", year = "1999"), seen("Alfa", "2026-11-03"), seen("Beta", "2026-12-02"), seen("Senza"), seen("Gamma", "2026-12-30"), seen("Eco", year = "1994-05-01"), seen("Iota", year = "2015")))
        assertEquals(
            listOf("Dicembre 2026" to listOf("Gamma", "Beta"), "Novembre 2026" to listOf("Alfa"), "Visti in passato · Anni 2010" to listOf("Iota"), "Visti in passato · Anni 1990" to listOf("Eco", "Zeta"), "Visti in passato · Senza anno" to listOf("Senza")),
            g,
        )
    }

    @Test
    fun findsByPiecesOfTheName() {
        val l = listOf(seen("La città incantata"), seen("Il Signore degli Anelli"))
        assertEquals(listOf("La città incantata"), l.matching("citta inc").map { it.title })
        assertEquals(2, l.matching("  ").size)
    }
}
