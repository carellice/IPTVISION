package com.carellice.iptvision.data

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/** Qualsiasi sito può aprire dvision://send?to=…: la configurazione, con le password, va solo a una pagina della rete di casa. */
class SetupPageTest {
    @Test
    fun onlyPagesOnTheHomeNetwork() {
        for (ok in listOf("http://192.168.1.20:40123/a1b2c3", "http://10.0.0.5:5000/ff", "http://172.16.4.1:80/0a")) assertEquals(ok, SetupSender.homePage(ok))
        for (bad in listOf(
            null, "", "x", "https://192.168.1.20:40123/a1", "http://example.com:80/a1", "http://8.8.8.8:80/a1", "http://192.168.1.20/a1",
            "http://192.168.1.20:80/", "http://192.168.1.20:80/a1/../x", "http://192.168.1.20.example.com:80/a1", "http://999.1.1.1:80/a1", "http://100.64.0.1:80/a1",
        )) assertNull(bad, SetupSender.homePage(bad))
        assertNull(SetupSender.homePage("http://192.168.1.20@example.com:80/a1"))
        // Quello che non serve si perde: utente, parametri.
        assertEquals("http://192.168.1.20:80/a1", SetupSender.homePage("http://u:p@192.168.1.20:80/a1?x=1#y"))
    }
}
