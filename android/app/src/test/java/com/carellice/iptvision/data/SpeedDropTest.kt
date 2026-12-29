package com.carellice.iptvision.data

import org.junit.Assert.assertEquals
import org.junit.Test

class SpeedDropTest {
    /** Un pezzo ogni 100 ms alle velocità date (KB/s, una per secondo): il secondo in cui scatta, o null. */
    private fun firesAt(vararg speeds: Int): Int? {
        val drop = SpeedDrop(0)
        for ((s, speed) in speeds.withIndex()) for (i in 1..10) if (drop.add(speed * 100, s * 1000L + i * 100)) return s + 1
        return null
    }

    @Test
    fun firesAfterThreeSlowSeconds() = assertEquals(8, firesAt(9000, 9000, 9000, 9000, 9000, 700, 700, 700, 700))

    @Test
    fun ignoresShortDips() = assertEquals(null, firesAt(9000, 700, 700, 9000, 700, 700, 9000))

    @Test
    fun ignoresAConnectionThatIsAlwaysSlow() = assertEquals(null, firesAt(700, 700, 600, 700, 500, 700, 700, 700))

    @Test
    fun firesAfterAStall() {
        val drop = SpeedDrop(0)
        drop.add(9_000_000, 1000)
        assertEquals(true, drop.add(1000, 5000))
    }
}
