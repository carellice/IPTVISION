package com.carellice.iptvision.data

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class FullPlotTest {
    @Test
    fun aCutPlotLeavesThePlaceToAWholeOne() {
        assertEquals("Un uomo perde tutto e riparte.", TextHelpers.fullPlot("Un uomo perde…", "Un uomo perde tutto e riparte."))
        assertEquals("Un uomo perde [...]", TextHelpers.fullPlot("Un uomo perde [...]", "", null, "Un uomo..."))
        assertEquals("Tutto intero.", TextHelpers.fullPlot(null, " Tutto intero. ", "Altro."))
        assertNull(TextHelpers.fullPlot("", null))
    }
}
