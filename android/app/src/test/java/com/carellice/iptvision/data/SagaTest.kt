package com.carellice.iptvision.data

import org.junit.Assert.assertEquals
import org.junit.Test

class SagaTest {
    @Test fun nomeSenzaCollezione() {
        assertEquals("Harry Potter", Tmdb.sagaName("Harry Potter - Collezione"))
        assertEquals("Hunger Games", Tmdb.sagaName("Hunger Games – Collezione"))
        assertEquals("The Conjuring", Tmdb.sagaName("The Conjuring Collection"))
        assertEquals("Il collezionista di ossa", Tmdb.sagaName("Il collezionista di ossa"))
        assertEquals("Collection", Tmdb.sagaName("Collection"))
    }

    @Test fun ricerca() {
        val all = listOf("Marvel Cinematic Universe", "Harry Potter", "Spider-Man (MCU)", "Twilight")
        fun found(q: String) = Tmdb.searchSagas(all, q) { it }
        assertEquals(listOf("Marvel Cinematic Universe", "Spider-Man (MCU)"), found("mcu"))
        assertEquals(listOf("Harry Potter"), found("Saga di harry pot"))
        assertEquals(listOf("Twilight"), found("twilight saga"))
        assertEquals(all, found("Collezioni"))
        assertEquals(emptyList<String>(), found("a"))
        assertEquals(emptyList<String>(), found("rocky"))
    }
}
