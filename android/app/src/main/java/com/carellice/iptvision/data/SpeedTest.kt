package com.carellice.iptvision.data

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.withContext
import okhttp3.Request
import java.util.concurrent.TimeUnit
import kotlin.math.roundToInt

/** Speedtest veloce prima di un canale in diretta, per scegliere la qualità che la connessione regge. */
object SpeedTest {
    /** Senza server di casa si misura Internet di questo dispositivo. */
    private const val INTERNET_URL = "https://speed.cloudflare.com/__down?bytes=50000000"
    private const val TEST_MS = 1500L

    private val http by lazy { XtreamClient.http.newBuilder().callTimeout(6, TimeUnit.SECONDS).build() }

    /** Mb/s di un download, contati dal primo byte e per al massimo 1,5 secondi; null se non riesce. */
    suspend fun download(url: String, token: String? = null): Double? = withContext(Dispatchers.IO) {
        val req = Request.Builder().url(url).apply { if (token != null) header("Authorization", "Bearer $token") }.build()
        val call = http.newCall(req)
        try {
            call.execute().use { resp ->
                if (!resp.isSuccessful) return@withContext null
                val input = resp.body?.byteStream() ?: return@withContext null
                val buf = ByteArray(64 * 1024)
                if (input.read(buf) < 0) return@withContext null
                val start = System.nanoTime()
                var bytes = 0L
                while (System.nanoTime() - start < TEST_MS * 1_000_000) {
                    val n = input.read(buf)
                    if (n < 0) break
                    bytes += n
                }
                val seconds = (System.nanoTime() - start) / 1e9
                if (seconds > 0.05) bytes * 8 / seconds / 1e6 else null
            }
        } catch (_: Exception) {
            null
        } finally {
            call.cancel()
        }
    }

    /** Una misura vale per qualche minuto: canali e film dopo il primo partono senza aspettare lo speedtest. */
    private const val KEEP_MS = 5 * 60_000L
    private var last: Triple<String?, Long, Double>? = null

    /** L'ultima misura da mostrare: con il server di casa entrambe le velocità, "Server 80 · qui 45 Mb/s". */
    var label = ""; private set

    /** C'è una misura recente per [homeServer]: [live] risponde subito. */
    fun fresh(homeServer: String?) = last?.let { it.first == homeServer && System.currentTimeMillis() - it.second < KEEP_MS } == true

    /** La velocità che avrà un canale: con il server di casa la più lenta tra Internet del server e la strada dal server a qui. */
    suspend fun live(homeServer: String?, token: String?): Double? {
        if (fresh(homeServer)) return last!!.third
        val mbps = if (homeServer == null || token == null) download(INTERNET_URL)?.also { label = "${it.roundToInt()} Mb/s" }
        else coroutineScope {
            val server = async { try { ServerApi.speed(homeServer, token) } catch (_: Exception) { null } }
            val here = async { download("$homeServer/api/speedtest/down?bytes=50000000", token) }
            val s = server.await(); val h = here.await()
            label = listOfNotNull(s?.let { "Server ${it.roundToInt()}" }, h?.let { "qui ${it.roundToInt()}" }).joinToString(" · ") + " Mb/s"
            listOfNotNull(s, h).minOrNull()
        }
        last = mbps?.let { Triple(homeServer, System.currentTimeMillis(), it) }
        return mbps
    }
}
