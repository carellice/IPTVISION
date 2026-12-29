package com.carellice.iptvision.data

import android.app.DownloadManager
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.ConnectivityManager
import android.os.Build
import android.os.Environment
import android.os.IBinder
import android.os.PowerManager
import android.os.StatFs
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import com.carellice.iptvision.MainActivity
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.Call
import okhttp3.Request
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.util.concurrent.TimeUnit

/**
 * Film ed episodi scaricati per guardarli senza connessione (solo telefoni e tablet).
 * Scarica l'app stessa, come su Windows, dentro un servizio in primo piano: continua ad app chiusa e mostra
 * l'avanzamento nelle notifiche. Se la connessione cade il download riprende da dove era arrivato.
 * Prima si usava il DownloadManager di Android, che coi server IPTV restava fermo all'inizio o andava
 * lentissimo (lunghe attese tra un tentativo e l'altro, ripresa non riuscita senza ETag).
 * Si scarica un file alla volta, perché molti servizi IPTV accettano una sola connessione per account;
 * gli altri aspettano in coda. I file stanno nella cartella privata dell'app (Android/data/…/Movies)
 * e si cancellano disinstallando l'app.
 */
class Downloads private constructor(context: Context) {
    enum class State { Queued, Running, Done, Failed }

    data class Item(
        /** Stessa chiave delle posizioni: "m:{id}" film, "e:{id}" episodi. */
        val key: String,
        val title: String,
        val image: String?,
        val url: String,
        val fileName: String,
        val movieId: Int? = null,
        val episodeId: String? = null,
        val seriesId: Int? = null,
        val seriesName: String? = null,
        val seriesCover: String? = null,
        val season: Int = 0,
        val number: Int = 0,
        val episodeTitle: String? = null,
        val extension: String = "mp4",
        val state: State = State.Queued,
        val bytes: Long = 0,
        val total: Long = 0,
        /** Per gli elementi in corso è il motivo dell'attesa ("In attesa del Wi-Fi"…). */
        val error: String? = null,
    ) {
        val isEpisode get() = episodeId != null
        val progress get() = if (total > 0) (bytes.toFloat() / total).coerceIn(0f, 1f) else 0f
    }

    private val app = context.applicationContext
    private val store = File(app.filesDir, "downloads.json")
    private val prefs = app.getSharedPreferences("settings", Context.MODE_PRIVATE)

    /** Cambia a ogni modifica: l'interfaccia si ridisegna. */
    var items by mutableStateOf(load()); private set

    var wifiOnly: Boolean
        get() = prefs.getBoolean("downloadWifiOnly", true)
        set(v) { prefs.edit().putBoolean("downloadWifiOnly", v).apply() }

    val dir: File? get() = app.getExternalFilesDir(Environment.DIRECTORY_MOVIES)

    fun get(key: String): Item? = items.firstOrNull { it.key == key }

    /** Il file scaricato, se è completo e c'è ancora. */
    fun localFile(key: String): File? {
        val it = get(key)?.takeIf { it.state == State.Done } ?: return null
        return File(dir ?: return null, it.fileName).takeIf { f -> f.exists() }
    }

    fun add(item: Item) {
        if (get(item.key) != null) return
        update(items + item)
        pump()
    }

    fun retry(key: String) {
        update(items.map { if (it.key == key) it.copy(state = State.Queued, bytes = 0, error = null) else it })
        pump()
    }

    fun remove(key: String) {
        val it = get(key) ?: return
        update(items.filter { x -> x.key != key })
        if (it.key == runningKey) call?.cancel() // il file parziale si cancella quando il download si ferma
        else dir?.let { d -> File(d, it.fileName).delete(); File(d, it.fileName + ".part").delete() }
        pump()
    }

    fun usedBytes(): Long = items.filter { it.state == State.Done }.sumOf { it.total }
    fun freeBytes(): Long = dir?.let { runCatching { StatFs(it.path).availableBytes }.getOrNull() } ?: 0

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val http = XtreamClient.http.newBuilder().readTimeout(30, TimeUnit.SECONDS).build()
    private var job: Job? = null
    @Volatile private var call: Call? = null
    @Volatile private var runningKey: String? = null
    /** Android ha fermato il servizio (limite di tempo): si riprende alla prossima apertura dell'app. */
    @Volatile private var timedOut = false
    /** Il server ha già dato un pezzo di questo file (206): un rifiuto dopo è passeggero, e il file non si ricomincia da capo. */
    @Volatile private var ranges = false
    /** Se la velocità crolla si chiede il resto con una connessione nuova, vedi [SpeedDrop]. */
    @Volatile private var renew = true
    /** A schermo spento il processore si addormenterebbe e il download andrebbe a singhiozzo. */
    private val wake by lazy { app.getSystemService(PowerManager::class.java).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "dvision:download") }

    /** Avvia i download in coda, uno dopo l'altro, se non stanno già andando. */
    fun pump() {
        timedOut = false
        if (job?.isActive == true || items.none { it.state == State.Queued }) return
        try {
            ContextCompat.startForegroundService(app, Intent(app, DownloadService::class.java))
        } catch (e: Exception) {
            // Da sfondo Android non lascia partire il servizio: si scarica finché il processo resta vivo.
            Log.w("Servizio download non avviato", e)
        }
        job = scope.launch {
            try {
                while (!timedOut) run(items.firstOrNull { it.state == State.Queued } ?: break)
            } finally {
                // Lo ferma il servizio stesso: fermarlo prima di startForeground manda in crash l'app.
                DownloadService.instance?.stopSelf()
            }
        }
    }

    /** Il servizio ha superato il tempo che Android concede: si ferma, il download torna in coda col file parziale. */
    internal val active get() = job?.isActive == true

    internal fun pause() {
        timedOut = true
        call?.cancel()
    }

    private suspend fun run(next: Item) {
        val d = dir ?: run { set(next.key) { it.copy(state = State.Failed, error = "Memoria non disponibile") }; return }
        val part = File(d, next.fileName + ".part")
        val target = File(d, next.fileName)
        runningKey = next.key
        ranges = false
        renew = true
        set(next.key) { it.copy(state = State.Running, error = null) }
        try {
            d.mkdirs()
            var attempt = 0
            while (true) {
                waitForNetwork(next.key)
                val before = if (part.exists()) part.length() else 0
                try {
                    wake.acquire()
                    val done = try { withContext(Dispatchers.IO) { downloadOnce(next, part) } } finally { wake.release() }
                    if (done) break
                    attempt = 0
                } catch (e: IOException) {
                    if (stopped(next.key) || (e is HttpError && !ranges) || isDiskFull(e)) throw e
                    // Terzo rifiuto di fila di una connessione nuova: da qui in poi meglio lenti che fermi.
                    if (e is HttpError && attempt >= 2) renew = false
                    // Connessione caduta: si riprende dal punto in cui era arrivato. Se era andato avanti i tentativi ripartono da zero.
                    if (part.exists() && part.length() > before) attempt = 0
                    if (++attempt >= 8) throw e
                    Log.w("Download interrotto (${next.title}), tentativo $attempt", e)
                    progress(next.key, error = "Connessione persa, riprovo…")
                    delay(2000L * attempt)
                }
            }
            if (!part.renameTo(target)) throw IOException("File non salvato")
            set(next.key) { it.copy(state = State.Done, bytes = target.length(), total = maxOf(it.total, target.length()), error = null) }
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            when {
                get(next.key) == null -> part.delete() // annullato dall'utente
                timedOut -> set(next.key) { it.copy(state = State.Queued, error = null) }
                else -> {
                    Log.w("Download non riuscito (${next.title})", e)
                    set(next.key) {
                        it.copy(state = State.Failed, error = when {
                            isDiskFull(e) -> "Spazio esaurito"
                            e is HttpError && e.code >= 400 -> "Il server ha risposto con errore ${e.code}"
                            e is IOException -> "Connessione non riuscita"
                            else -> "Download non riuscito"
                        })
                    }
                }
            }
        } finally {
            runningKey = null
            call = null
        }
    }

    private fun stopped(key: String) = timedOut || get(key) == null

    /** Con "Scarica solo con il Wi-Fi" sulla rete mobile, con "Solo con VPN" a VPN spenta, o senza rete, si aspetta. */
    private suspend fun waitForNetwork(key: String) {
        val cm = app.getSystemService(ConnectivityManager::class.java)
        while (true) {
            val why = when {
                VpnGate.blocked -> "In attesa della VPN di D Net"
                cm.activeNetwork == null -> "In attesa della connessione"
                wifiOnly && cm.isActiveNetworkMetered -> "In attesa del Wi-Fi"
                else -> return
            }
            progress(key, error = why)
            delay(5000)
            if (stopped(key)) throw IOException("Fermato")
        }
    }

    private class HttpError(val code: Int) : IOException("HTTP $code")

    private fun isDiskFull(e: Throwable) = e.message?.contains("ENOSPC") == true

    /** Scarica da dove era arrivato; false se la velocità è crollata e conviene riprendere con una connessione nuova. */
    private suspend fun downloadOnce(item: Item, part: File): Boolean {
        var have = if (part.exists()) part.length() else 0L
        // Range anche dall'inizio: un 206 dice che il server sa riprendere.
        val req = Request.Builder().url(item.url).header("Range", "bytes=$have-").build()
        val c = http.newCall(req).also { call = it }
        if (stopped(item.key)) throw IOException("Fermato") // annullato prima che la chiamata fosse registrata
        c.execute().use { resp ->
            if (resp.code == 416 && have > 0) return true // era già completo
            val resumed = resp.code == 206
            if (!resp.isSuccessful || (ranges && !resumed)) throw HttpError(resp.code)
            if (!resumed) have = 0 // il server non riprende: si ricomincia
            val body = resp.body ?: throw IOException("Risposta vuota")
            // Certi pannelli rifiutano con un 200 senza niente: non deve svuotare il file parziale né valere come finito.
            if (body.source().exhausted()) throw IOException("Risposta vuota")
            if (resumed) ranges = true
            val length = body.contentLength()
            val total = if (length > 0) have + length else 0
            var done = have
            var last = 0L
            val drop = SpeedDrop(System.nanoTime() / 1_000_000)
            progress(item.key, done, total)
            body.byteStream().use { input ->
                FileOutputStream(part, resumed).use { out ->
                    val buf = ByteArray(1 shl 16)
                    while (true) {
                        val n = input.read(buf)
                        if (n < 0) break
                        out.write(buf, 0, n)
                        done += n
                        val now = System.nanoTime() / 1_000_000
                        if (now - last > 500) { last = now; progress(item.key, done, total) }
                        if (drop.add(n, now) && renew && resumed && done < total) {
                            Log.i("Download rallentato al ${done * 100 / total}% (${item.title}): connessione nuova")
                            c.cancel()
                            return false
                        }
                    }
                }
            }
            if (total > 0 && done < total) throw IOException("Download incompleto")
            progress(item.key, done, maxOf(total, done))
        }
        return true
    }

    /** Avanzamento: solo in memoria, il file si riscrive quando cambia lo stato. */
    private suspend fun progress(key: String, bytes: Long? = null, total: Long? = null, error: String? = null) = withContext(Dispatchers.Main) {
        items = items.map { if (it.key == key) it.copy(bytes = bytes ?: it.bytes, total = total ?: it.total, error = error) else it }
        notifyProgress()
    }

    private val nm get() = app.getSystemService(NotificationManager::class.java)
    private var lastNotify = 0L

    private fun notifyProgress() {
        val now = System.currentTimeMillis()
        if (now - lastNotify < 1000 || job?.isActive != true) return
        lastNotify = now
        runCatching { nm.notify(NOTIFICATION_ID, notification()) }
    }

    internal fun notification(): Notification {
        if (Build.VERSION.SDK_INT >= 26) nm.createNotificationChannel(NotificationChannel(CHANNEL, "Download", NotificationManager.IMPORTANCE_LOW))
        val item = items.firstOrNull { it.state == State.Running }
        val queued = items.count { it.state == State.Queued }
        val open = PendingIntent.getActivity(app, 0, Intent(app, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val percent = if (item != null && item.total > 0) "${(item.progress * 100).toInt()}%" else null
        val text = item?.error ?: listOfNotNull(percent, if (queued > 0) "$queued in coda" else null).joinToString(" · ").ifEmpty { "D Vision" }
        return NotificationCompat.Builder(app, CHANNEL)
            .setSmallIcon(com.carellice.iptvision.R.drawable.ic_notify)
            .setContentTitle(item?.title ?: "Download")
            .setContentText(text)
            .setSubText(percent) // con la barra, a notifica chiusa Android nasconde il testo
            .setProgress(100, ((item?.progress ?: 0f) * 100).toInt(), item == null || item.total <= 0)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .setContentIntent(open)
            .build()
    }

    private fun set(key: String, change: (Item) -> Item) = update(items.map { if (it.key == key) change(it) else it })

    private fun update(list: List<Item>) {
        items = list
        save(list)
    }

    private fun save(list: List<Item>) {
        val arr = JSONArray()
        list.forEach { i ->
            arr.put(JSONObject().apply {
                put("key", i.key); put("title", i.title); put("image", i.image); put("url", i.url); put("fileName", i.fileName)
                put("movieId", i.movieId); put("episodeId", i.episodeId); put("seriesId", i.seriesId)
                put("seriesName", i.seriesName); put("seriesCover", i.seriesCover); put("season", i.season); put("number", i.number)
                put("episodeTitle", i.episodeTitle); put("extension", i.extension); put("state", i.state.name)
                put("bytes", i.bytes); put("total", i.total); put("error", i.error)
            })
        }
        try {
            val tmp = File(store.path + ".tmp")
            tmp.writeText(arr.toString())
            tmp.renameTo(store)
        } catch (e: Exception) { Log.w("Salvataggio download fallito", e) }
    }

    private fun load(): List<Item> = try {
        if (!store.exists()) emptyList() else {
            val arr = JSONArray(store.readText())
            (0 until arr.length()).map { n ->
                val o = arr.getJSONObject(n)
                fun s(k: String) = if (o.isNull(k)) null else o.optString(k)
                // Download avviato col DownloadManager delle versioni precedenti: si ferma e riparte con il nuovo sistema.
                val old = o.optLong("downloadId", -1)
                if (old >= 0) runCatching { (app.getSystemService(Context.DOWNLOAD_SERVICE) as DownloadManager).remove(old) }
                val state = runCatching { State.valueOf(o.getString("state")) }.getOrDefault(State.Queued)
                Item(
                    key = o.getString("key"), title = o.getString("title"), image = s("image"), url = o.getString("url"), fileName = o.getString("fileName"),
                    movieId = if (o.isNull("movieId")) null else o.optInt("movieId"), episodeId = s("episodeId"),
                    seriesId = if (o.isNull("seriesId")) null else o.optInt("seriesId"), seriesName = s("seriesName"), seriesCover = s("seriesCover"),
                    season = o.optInt("season"), number = o.optInt("number"), episodeTitle = s("episodeTitle"), extension = o.optString("extension", "mp4"),
                    // Interrotto alla chiusura dell'app: torna in coda e riparte dal file parziale.
                    state = if (state == State.Running) State.Queued else state,
                    bytes = o.optLong("bytes"), total = o.optLong("total"), error = if (state == State.Failed) s("error") else null,
                )
            }
        }
    } catch (e: Exception) {
        Log.w("Elenco download illeggibile", e); emptyList()
    }

    companion object {
        private const val CHANNEL = "downloads"
        internal const val NOTIFICATION_ID = 7001

        @Volatile private var instance: Downloads? = null
        fun get(context: Context): Downloads = instance ?: synchronized(this) { instance ?: Downloads(context).also { instance = it } }

        /** Nome del file: titolo leggibile più la chiave, così due versioni dello stesso film non si sovrascrivono. */
        fun fileNameFor(title: String, key: String, ext: String): String {
            val safe = title.replace(Regex("[^A-Za-z0-9 ._()\\-]"), "").trim().take(80).ifEmpty { "video" }
            return "$safe [${key.replace(':', '-')}].$ext"
        }
    }
}

/**
 * Molti pannelli IPTV mandano veloce solo la prima parte di ogni richiesta (per esempio il 20%) e il resto alla velocità
 * del video. Qui ci si accorge del crollo: chiedendo il resto con una connessione nuova si riparte veloci.
 * Il confronto è col massimo della stessa connessione: se anche la nuova è lenta è la rete, e si resta su quella.
 */
internal class SpeedDrop(private var start: Long) {
    private var bytes = 0L
    private var best = 0.0
    private var slowMs = 0L

    /** A ogni pezzo arrivato, col tempo in millisecondi; true quando da 3 secondi si va a meno di un terzo del massimo. */
    fun add(n: Int, now: Long): Boolean {
        bytes += n
        val ms = now - start
        if (ms < 1000) return false
        val speed = bytes.toDouble() / ms
        best = maxOf(best, speed)
        slowMs = if (speed < best / 3) slowMs + ms else 0
        start = now
        bytes = 0
        return slowMs >= 3000
    }
}

/** Tiene vivo il processo mentre si scarica, anche ad app chiusa; il lavoro lo fa [Downloads]. */
class DownloadService : Service() {
    companion object { internal var instance: DownloadService? = null }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() { super.onCreate(); instance = this }
    override fun onDestroy() { instance = null; super.onDestroy() }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val type = if (Build.VERSION.SDK_INT >= 29) ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC else 0
        val downloads = Downloads.get(this)
        ServiceCompat.startForeground(this, Downloads.NOTIFICATION_ID, downloads.notification(), type)
        if (!downloads.active) stopSelf() // la coda è già finita
        return START_NOT_STICKY
    }

    // Android 15: i servizi "dataSync" hanno un limite di tempo al giorno; il download riprende alla prossima apertura.
    override fun onTimeout(startId: Int, fgsType: Int) {
        Downloads.get(this).pause()
        stopSelf()
    }
}
