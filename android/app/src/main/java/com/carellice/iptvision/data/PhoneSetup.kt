package com.carellice.iptvision.data

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.InputStream
import java.net.HttpURLConnection
import java.net.Inet4Address
import java.net.InetAddress
import java.net.NetworkInterface
import java.net.ServerSocket
import java.net.Socket
import java.net.URI
import java.net.URL
import java.net.URLEncoder
import java.security.SecureRandom
import kotlin.concurrent.thread

/**
 * "Copia dal telefono", come in D Net: la TV (o il PC, SetupReceiver.cs) apre una pagina sulla rete di casa e ne mostra
 * l'indirizzo in un codice QR. Il telefono la apre, la pagina apre D Vision, che chiede conferma e manda qui la sua
 * configurazione. Resta aperta solo finché si vede il codice; il percorso a caso fa da password.
 */
class SetupReceiver(private val onSetup: (JSONObject) -> Unit) {
    private val server = ServerSocket(0)
    private val token = ByteArray(9).also { SecureRandom().nextBytes(it) }.joinToString("") { "%02x".format(it) }
    /** Null senza una rete di casa. */
    val url: String? = lanAddress()?.let { "http://$it:${server.localPort}/$token" }

    init {
        thread(isDaemon = true) {
            while (!server.isClosed) {
                val socket = runCatching { server.accept() }.getOrNull() ?: break
                thread(isDaemon = true) { runCatching { socket.use(::handle) } }
            }
        }
    }

    fun close() = server.close()

    private fun handle(socket: Socket) {
        socket.soTimeout = 15_000
        val input = socket.getInputStream().buffered()
        val head = generateSequence { readLine(input) }.takeWhile { it.isNotEmpty() }.take(100).toList()
        val request = head.firstOrNull()?.split(" ") ?: return
        val length = head.firstNotNullOfOrNull { l -> l.takeIf { it.startsWith("content-length:", ignoreCase = true) }?.substringAfter(':')?.trim()?.toIntOrNull() } ?: 0
        val (status, body) = when {
            request.getOrNull(1) != "/$token" -> "404 Not Found" to "Non trovato"
            request[0] == "POST" -> {
                val setup = if (length in 1..MAX) runCatching { JSONObject(String(readBytes(input, length))) }.getOrNull() else null
                if (setup != null) { onSetup(setup); "200 OK" to SENT } else "400 Bad Request" to "Configurazione non valida"
            }
            else -> "200 OK" to page(url.orEmpty())
        }
        val bytes = body.toByteArray()
        socket.getOutputStream().apply {
            write("HTTP/1.1 $status\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: ${bytes.size}\r\nConnection: close\r\n\r\n".toByteArray())
            write(bytes)
            flush()
        }
    }

    private fun readBytes(input: InputStream, length: Int) = ByteArray(length).also {
        var read = 0
        while (read < length) { val n = input.read(it, read, length - read); if (n < 0) error("interrotto"); read += n }
    }

    private fun readLine(input: InputStream): String? {
        val sb = StringBuilder()
        while (true) {
            val c = input.read()
            if (c < 0) return if (sb.isEmpty()) null else sb.toString()
            if (c == '\n'.code) return sb.toString().trimEnd('\r')
            if (sb.length > 8192) return null
            sb.append(c.toChar())
        }
    }

    companion object {
        const val SENT = "Inviato"
        private const val MAX = 262_144

        private fun lanAddress(): String? = NetworkInterface.getNetworkInterfaces()?.toList().orEmpty()
            .filter { it.isUp && !it.isLoopback && !it.name.startsWith("tun") }
            .flatMap { it.inetAddresses.toList() }
            .firstOrNull { it is Inet4Address && it.isSiteLocalAddress }?.hostAddress

        /** Il browser apre D Vision sul telefono; se non c'è (o è di prima della 1.66.0) apre la pagina per scaricarla. */
        private fun page(url: String): String {
            val link = "intent://send?to=${URLEncoder.encode(url, "UTF-8")}#Intent;scheme=dvision;package=com.carellice.iptvision;" +
                "S.browser_fallback_url=${URLEncoder.encode("https://github.com/carellice/IPTVISION/releases/latest", "UTF-8")};end"
            return """<!doctype html><html lang="it"><head><meta name="viewport" content="width=device-width,initial-scale=1"><title>D Vision</title>
<style>:root{color-scheme:dark}body{font:16px/24px Inter,system-ui,sans-serif;background:radial-gradient(90% 420px at 15% 0,#ffb80033,transparent) no-repeat #050505;color:#fffaf0;max-width:560px;min-height:100vh;box-sizing:border-box;margin:auto;padding:26px 20px}
h1{font-size:30px;line-height:34px;margin:0}p{color:#b8aa8d}a{display:block;text-align:center;text-decoration:none;margin-top:24px;padding:16px 18px;border-radius:18px;background:linear-gradient(135deg,#ffd84d,#ffb800);color:#161006;font-weight:600}a:focus-visible{outline:2px solid #fffaf0;outline-offset:3px}</style>
</head><body><h1>D Vision</h1><p>La TV prende la configurazione di D Vision da questo telefono: server di casa o liste IPTV, e le opzioni dei canali.</p>
<a href="$link">Copia da questo telefono</a><p>Serve D Vision 1.66.0 o successiva, già configurata su questo telefono.</p></body></html>"""
        }
    }
}

/** Il telefono: manda la sua configurazione alla pagina di [SetupReceiver]. */
object SetupSender {
    /** L'indirizzo dentro dvision://send?to=…, solo se è una pagina della rete di casa: qualsiasi sito può aprire quel link. */
    fun homePage(to: String?): String? = runCatching {
        val u = URI(to!!)
        val home = u.scheme == "http" && u.port > 0 && Regex("""\d{1,3}(\.\d{1,3}){3}""").matches(u.host) && InetAddress.getByName(u.host).isSiteLocalAddress
        if (home && Regex("/[0-9a-f]+").matches(u.path)) "http://${u.host}:${u.port}${u.path}" else null
    }.getOrNull()

    suspend fun send(url: String, setup: JSONObject): Boolean = withContext(Dispatchers.IO) {
        runCatching {
            val c = URL(url).openConnection() as HttpURLConnection
            c.connectTimeout = 10_000
            c.readTimeout = 15_000
            c.instanceFollowRedirects = false
            c.doOutput = true
            c.setRequestProperty("Content-Type", "application/json")
            c.outputStream.use { it.write(setup.toString().toByteArray()) }
            c.inputStream.bufferedReader().use { it.readText() } == SetupReceiver.SENT
        }.onFailure { Log.w("Configurazione non inviata", it) }.getOrDefault(false)
    }
}

/**
 * La configurazione che passa dal telefono: {"home": {"url", "token"}} col server di casa (chi riceve chiede un gettone suo),
 * altrimenti {"lists": [...], "tmdbKey", "jellyfin"}; e "options", le opzioni dell'elenco dei canali.
 */
fun Settings.toSetup(): JSONObject = JSONObject().apply {
    val home = homeServer
    if (home != null) put("home", JSONObject().put("url", home).put("token", password))
    else {
        val active = activeList
        put("lists", JSONArray(lists.map { l -> l.toJson().put("active", active?.isSame(l.server, l.username) == true) }))
        if (tmdbKey.isNotEmpty()) put("tmdbKey", tmdbKey)
        // Lo stesso accesso a Jellyfin, che resta del telefono: di là non si potrà chiudere.
        jellyfin?.let { put("jellyfin", it.copy(shared = true).toJson()) }
    }
    put("options", JSONObject().put("hideAdult", hideAdult).put("groupQualities", groupQualities).put("singleChannelList", singleChannelList))
}

/** Le liste di [toSetup]. */
fun setupLists(o: JSONObject): List<SavedList> {
    val a = o.optJSONArray("lists") ?: return emptyList()
    return (0 until a.length()).map { i -> a.getJSONObject(i).let { SavedList.from(it).copy(active = it.optBoolean("active")) } }
        .filter { it.server.isNotBlank() && it.username.isNotBlank() }
}

fun Settings.applySetupOptions(o: JSONObject) {
    val opt = o.optJSONObject("options") ?: return
    hideAdult = opt.optBoolean("hideAdult", hideAdult)
    groupQualities = opt.optBoolean("groupQualities", groupQualities)
    singleChannelList = opt.optBoolean("singleChannelList", singleChannelList)
}
