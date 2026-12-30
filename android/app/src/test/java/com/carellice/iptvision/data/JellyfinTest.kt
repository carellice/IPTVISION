package com.carellice.iptvision.data

import org.junit.Assert.assertEquals
import org.junit.Test

class JellyfinTest {
    @Test
    fun candidates() {
        // Solo l'indirizzo: la porta di Jellyfin, poi un dominio dietro un proxy.
        assertEquals(listOf("http://192.168.1.10:8096", "https://192.168.1.10", "http://192.168.1.10"), JellyfinApi.candidates(" 192.168.1.10/ "))
        assertEquals(listOf("http://192.168.1.10:8096", "https://192.168.1.10:8096"), JellyfinApi.candidates("192.168.1.10:8096"))
        assertEquals(listOf("https://casa.example.com/jellyfin"), JellyfinApi.candidates("https://casa.example.com/jellyfin/web/index.html#!/home"))
        assertEquals(listOf("http://nas", "http://nas:8096"), JellyfinApi.candidates("HTTP://nas"))
        assertEquals(emptyList<String>(), JellyfinApi.candidates("non è un indirizzo"))
        assertEquals(emptyList<String>(), JellyfinApi.candidates("  "))
    }

    @Test
    fun keys() {
        assertEquals(true, isJellyfin("j:abc"))
        assertEquals(true, isJellyfin("e:j:abc"))
        assertEquals(false, isJellyfin("e:12"))
        assertEquals("m:7", Movie(7, "Film", null, null, null, null, 0.0, 0).key)
        assertEquals("j:abc", Movie(-1, "Film", null, null, null, null, 0.0, 0, "abc").key)
    }

    /** I titoli di Jellyfin stanno a parte, e sul dispositivo non si salvano. */
    @Test
    fun positionsApart() {
        val apart = PositionStore(null)
        val file = java.io.File.createTempFile("positions", ".json").apply { delete() }
        val all = PositionStore(file, apart)
        apart.remember("j:abc", 600_000, 6_000_000, 5, seen = false, favorite = true)
        assertEquals(600_000L, all.resumeMs("j:abc"))
        assertEquals(true, all.inMyList("j:abc"))
        all.setLastEpisode(-3, "j:ep", 9)
        assertEquals("j:ep" to 9L, all.lastEpisode(-3))
        assertEquals(null, all.lastEpisode(3))
        apart.clear()
        assertEquals(0L, all.resumeMs("j:abc"))
        assertEquals(false, file.exists())
    }
}
