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
}
