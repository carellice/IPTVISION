package com.carellice.iptvision.data

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject
import java.io.File

/** Impostazioni nelle SharedPreferences private dell'app (nessun'altra app può leggerle). */
class Settings(context: Context, private val defaultAutoPlay: Boolean) {
    private val p = context.getSharedPreferences("settings", Context.MODE_PRIVATE)

    var server: String?
        get() = p.getString("server", null)
        set(v) = p.edit().putString("server", v).apply()
    var username: String?
        get() = p.getString("username", null)
        set(v) = p.edit().putString("username", v).apply()
    var password: String?
        get() = p.getString("password", null)
        set(v) = p.edit().putString("password", v).apply()

    val account: XtreamAccount?
        get() {
            val s = server ?: return null
            val u = username ?: return null
            val pw = password ?: return null
            if (s.isBlank() || u.isBlank()) return null
            return XtreamAccount(s, u, pw)
        }

    var favorites: Set<Int>
        get() = p.getStringSet("favorites", emptySet())!!.mapNotNull { it.toIntOrNull() }.toSet()
        set(v) = p.edit().putStringSet("favorites", v.map { it.toString() }.toSet()).apply()

    var lastStreamId: Int?
        get() = p.getInt("lastStreamId", -1).takeIf { it >= 0 }
        set(v) = p.edit().putInt("lastStreamId", v ?: -1).apply()

    var lastCategoryId: String?
        get() = p.getString("lastCategoryId", null)
        set(v) = p.edit().putString("lastCategoryId", v).apply()

    /** "ts" (MPEG-TS) oppure "m3u8" (HLS). */
    var outputFormat: String
        get() = p.getString("outputFormat", "ts")!!
        set(v) = p.edit().putString("outputFormat", v).apply()

    var autoPlayLastChannel: Boolean
        get() = p.getBoolean("autoPlayLast", defaultAutoPlay)
        set(v) = p.edit().putBoolean("autoPlayLast", v).apply()

    var autoCheckUpdates: Boolean
        get() = p.getBoolean("autoCheckUpdates", true)
        set(v) = p.edit().putBoolean("autoCheckUpdates", v).apply()

    /** Chiave API o token di TMDB, solo su questo dispositivo: con questa film e serie diventano "Film e serie". */
    var tmdbKey: String
        get() = p.getString("tmdbKey", "") ?: ""
        set(v) = p.edit().putString("tmdbKey", v).apply()

    /** Nasconde le categorie con "XXX" nel nome (canali, film e serie). */
    /** TV in diretta come il digitale terrestre: un elenco unico, senza categorie. */
    var singleChannelList: Boolean
        get() = p.getBoolean("singleChannelList", false)
        set(v) = p.edit().putBoolean("singleChannelList", v).apply()

    /** Le qualità dello stesso canale ("Rai 1 HD", "Rai 1 FHD") diventano un canale solo, con la scelta della qualità nel player. */
    var groupQualities: Boolean
        get() = p.getBoolean("groupQualities", true)
        set(v) = p.edit().putBoolean("groupQualities", v).apply()

    /** Telefono: trascinando in verticale sul player si cambiano volume e luminosità; spento, ci sono i pulsanti con gli slider. */
    var playerGestures: Boolean
        get() = p.getBoolean("playerGestures", true)
        set(v) = p.edit().putBoolean("playerGestures", v).apply()

    /** Speedtest prima di ogni canale in diretta, per scegliere la qualità che la connessione regge. */
    var speedTest: Boolean
        get() = p.getBoolean("speedTest", false)
        set(v) = p.edit().putBoolean("speedTest", v).apply()


    var hideAdult: Boolean
        get() = p.getBoolean("hideAdult", true)
        set(v) = p.edit().putBoolean("hideAdult", v).apply()

    /** Ordinamento scelto per una sezione ("Live", "Movies", "Series"). */
    fun sort(section: String): String? = p.getString("sort_$section", null)
    fun setSort(section: String, value: String) = p.edit().putString("sort_$section", value).apply()

    // ---------- Server di casa (IPTVISION su CasaOS) ----------

    /** Indirizzo del server di casa; null = l'app parla direttamente col provider IPTV. */
    var homeServer: String?
        get() = p.getString("homeServer", null)
        set(v) = p.edit().putString("homeServer", v).apply()

    /** Ultima revisione di preferiti e posizioni avuta dal server. */
    var homeRevision: Int
        get() = p.getInt("homeRevision", -1)
        set(v) = p.edit().putInt("homeRevision", v).apply()

    /** Il server di casa conserva le playlist: falso finché non si aggiorna, di notte da solo. */
    var homePlaylists: Boolean
        get() = p.getBoolean("homePlaylists", false)
        set(v) = p.edit().putBoolean("homePlaylists", v).apply()

    /** Il server di casa accetta nelle playlist anche canali ed episodi (dalla 2.56). */
    var homePlaylistAny: Boolean
        get() = p.getBoolean("homePlaylistAny", false)
        set(v) = p.edit().putBoolean("homePlaylistAny", v).apply()

    // ---------- Jellyfin ----------

    private fun account(name: String) = try { p.getString(name, null)?.let { JellyfinAccount.from(JSONObject(it)) } } catch (_: org.json.JSONException) { null }

    /** Il Jellyfin collegato su questo dispositivo; col server di casa vale quello del profilo ([homeJellyfin]). */
    var jellyfin: JellyfinAccount?
        get() = account("jellyfin")
        set(v) = p.edit().putString("jellyfin", v?.toJson()?.toString()).apply()

    /** Quello del profilo sul server di casa, uguale su tutti i dispositivi: tenuto qui perché la pagina ci sia subito all'apertura. */
    var homeJellyfin: JellyfinAccount?
        get() = account("homeJellyfin")
        set(v) = p.edit().putString("homeJellyfin", v?.toJson()?.toString()).apply()

    /** Come si presenta questo dispositivo a Jellyfin: sempre lo stesso nome. */
    val jellyfinDevice: String
        get() = p.getString("jellyfinDevice", null) ?: "dvision-${java.util.UUID.randomUUID()}".also { p.edit().putString("jellyfinDevice", it).apply() }

    /** Le serie tolte da "Continua a guardare" di Jellyfin che là non sono ancora arrivate ("utente/serie:episodio"). */
    var jellyfinHidden: List<String>
        get() = p.getString("jellyfinHidden", null)?.split(",").orEmpty()
        set(v) = p.edit().putString("jellyfinHidden", v.takeLast(100).joinToString(",").ifEmpty { null }).apply()

    /** L'account IPTV del dispositivo prima di collegare il server: torna quando lo si scollega. */
    fun stashOwnAccount() {
        p.edit().putString("own_server", server).putString("own_username", username).putString("own_password", password).apply()
    }

    fun restoreOwnAccount() {
        p.edit().putString("server", p.getString("own_server", null)).putString("username", p.getString("own_username", null))
            .putString("password", p.getString("own_password", null)).remove("own_server").remove("own_username").remove("own_password")
            .remove("lastStreamId").remove("lastCategoryId").remove("homeServer").remove("homeRevision").remove("homePlaylists").remove("homePlaylistAny").remove("homeJellyfin").apply()
    }

    // ---------- Liste IPTV salvate ----------

    /** Account Xtream salvati, ognuno col suo nome; quello in uso è anche in server/username/password. */
    val lists: List<SavedList>
        get() {
            val out = ArrayList<SavedList>()
            try {
                val a = JSONArray(p.getString("lists", "[]"))
                for (i in 0 until a.length()) out += SavedList.from(a.getJSONObject(i))
            } catch (e: Exception) {
                Log.w("Liste salvate illeggibili", e)
            }
            // Account di prima delle liste: quello in uso diventa la prima lista.
            val a = account
            if (out.isEmpty() && a != null && homeServer == null) out += SavedList(a.username, a.server, a.username, a.password, null)
            return out
        }

    private fun writeLists(lists: List<SavedList>) {
        p.edit().putString("lists", JSONArray(lists.map { it.toJson() }).toString()).apply()
    }

    /** Aggiunge la lista o aggiorna quella con stesso server e utente (il nome resta se non se ne dà uno nuovo). */
    fun saveList(l: SavedList) {
        val all = lists.toMutableList()
        val i = all.indexOfFirst { it.isSame(l.server, l.username) }
        if (i >= 0) all[i] = l.copy(alias = l.alias.ifBlank { all[i].alias }) else all += l.copy(alias = l.alias.ifBlank { l.username })
        writeLists(all)
    }

    fun removeList(l: SavedList) = writeLists(lists.filterNot { it.isSame(l.server, l.username) })

    /** La lista in uso, se l'app parla direttamente col provider. */
    val activeList: SavedList?
        get() = if (homeServer != null) null else lists.firstOrNull { it.isSame(server, username) }

    fun clearAccount() {
        p.edit().remove("server").remove("username").remove("password").remove("lastStreamId").remove("lastCategoryId").apply()
    }
}

/** Una playlist fatta dall'utente. [at]: quando è nata, l'ordine in cui si mostrano; [items]: come la "Mia lista". */
data class Playlist(val id: String, val name: String, val at: Long, val items: Map<String, Long>) {
    /** Ci sono dei canali ("c:{id}"), che si sfogliano dai canali come una categoria. */
    val hasChannels get() = items.keys.any(::isChannelKey)
    val hasTitles get() = items.keys.any { !isChannelKey(it) }

    companion object {
        /** "Da rivedere": film, serie ed episodi segnati a mano. Lo stesso id in ogni app, anche se le si cambia nome. */
        const val AGAIN = "p-rivedere"
        fun isChannelKey(key: String) = key.startsWith("c:")
    }
}

/**
 * Ricorda dove si è arrivati in film ed episodi, quali sono stati visti, l'ultimo episodio
 * aperto di ogni serie, la "Mia lista" e le playlist. Chiavi: "m:{id}" film, "e:{id}" episodi, "s:{id}" serie.
 * I titoli di Jellyfin ([isJellyfin], serie con numero negativo) stanno in [jellyfin], a parte e solo in memoria:
 * il loro posto è su Jellyfin, e qui non si salvano né vanno al server di casa.
 */
class PositionStore(private val file: File?, private val jellyfin: PositionStore? = null) {
    data class Entry(val positionMs: Long, val durationMs: Long, val updatedAt: Long)

    /** Ogni modifica, nel formato delle operazioni del server di casa (POST /api/ops). */
    var onChange: ((JSONObject) -> Unit)? = null

    private val positions = HashMap<String, Entry>()
    private val watched = HashSet<String>()
    /** Quando si è visto un film: per le serie c'è [lastEpisode]. Chi era già visto prima di questo non ce l'ha. */
    private val watchedAt = HashMap<String, Long>()
    private val lastEpisode = HashMap<Int, Pair<String, Long>>()
    /** La "Mia lista": film ("m:") e serie ("s:") con il momento in cui sono stati aggiunti. */
    private val myList = HashMap<String, Long>()
    private val playlists = HashMap<String, Playlist>()
    private var dirty = false
    private var lastSave = 0L

    private fun other(key: String) = jellyfin?.takeIf { isJellyfin(key) }
    private fun other(seriesId: Int) = jellyfin?.takeIf { seriesId < 0 }

    /** Solo per [jellyfin]: a che punto è un titolo là. */
    @Synchronized
    fun remember(key: String, positionMs: Long, durationMs: Long, at: Long, seen: Boolean, favorite: Boolean) {
        if (positionMs > 0) positions[key] = Entry(positionMs, durationMs, at) else positions.remove(key)
        if (seen) watched += key else watched -= key
        if (favorite) myList[key] = at else myList -= key
    }

    /** Solo per [jellyfin]: un altro server, o nessuno. */
    @Synchronized
    fun clear() { positions.clear(); watched.clear(); watchedAt.clear(); lastEpisode.clear(); myList.clear() }

    init {
        try {
            if (file != null && file.exists()) {
                val o = JSONObject(file.readText())
                o.optJSONObject("positions")?.let { ps ->
                    ps.keys().forEach { k ->
                        val e = ps.getJSONObject(k)
                        positions[k] = Entry(e.getLong("p"), e.getLong("d"), e.getLong("u"))
                    }
                }
                o.optJSONArray("watched")?.let { for (i in 0 until it.length()) watched += it.getString(i) }
                readWatchedAt(o)
                o.optJSONObject("lastEpisode")?.let { le ->
                    le.keys().forEach { k ->
                        val e = le.getJSONObject(k)
                        k.toIntOrNull()?.let { id -> lastEpisode[id] = e.getString("id") to e.getLong("u") }
                    }
                }
                readLists(o)
            }
        } catch (e: Exception) {
            Log.w("Posizioni di ripresa illeggibili", e)
        }
    }

    /** Da dove riprendere (0 = dall'inizio). Non riprende i primi 30 s né gli ultimi 90 s. */
    @Synchronized
    fun resumeMs(key: String): Long {
        other(key)?.let { return it.resumeMs(key) }
        val e = positions[key] ?: return 0
        return if (e.positionMs > 30_000 && (e.durationMs <= 0 || e.durationMs - e.positionMs > 90_000)) e.positionMs else 0
    }

    @Synchronized
    fun progress(key: String): Float {
        other(key)?.let { return it.progress(key) }
        if (key in watched) return 1f
        val e = positions[key] ?: return 0f
        return if (e.durationMs > 0) (e.positionMs.toFloat() / e.durationMs).coerceIn(0f, 0.99f) else 0f
    }

    @Synchronized
    fun isWatched(key: String): Boolean = other(key)?.isWatched(key) ?: (key in watched)

    /** Quando si è visto il film, in ms (0 = non si sa). */
    @Synchronized
    fun watchedAt(key: String): Long = if (key in watched) watchedAt[key] ?: 0 else 0

    @Synchronized
    fun updatedAt(key: String): Long? {
        other(key)?.let { return it.updatedAt(key) }
        return positions[key]?.updatedAt
    }

    /** Aggiorna la posizione. Restituisce true se il contenuto risulta finito: dai titoli di coda in poi. */
    @Synchronized
    fun update(key: String, positionMs: Long, durationMs: Long): Boolean {
        other(key)?.let { return it.update(key, positionMs, durationMs) }
        if (durationMs <= 0 || positionMs <= 0) return false
        if (positionMs >= durationMs * 0.95 || durationMs - positionMs < maxOf(90_000L, TextHelpers.creditsMs(durationMs))) {
            markWatched(key)
            return true
        }
        if (positionMs < 30_000) return false
        positions[key] = Entry(positionMs, durationMs, System.currentTimeMillis())
        watched.remove(key)
        dirty = true
        onChange?.invoke(JSONObject().put("op", "position").put("key", key).put("p", positionMs).put("d", durationMs))
        return false
    }

    @Synchronized
    fun markWatched(key: String) {
        other(key)?.let { it.markWatched(key); return }
        positions.remove(key)
        // Jellyfin segna una visione ogni volta che glielo si dice: una basta.
        if (watched.add(key)) { dirty = true; if (key.startsWith("m:")) watchedAt[key] = System.currentTimeMillis() } else if (file == null) return
        onChange?.invoke(JSONObject().put("op", "watched").put("key", key))
    }

    /** Non più visto, e da capo. Al server di casa vanno due operazioni che conoscono anche quelli di prima. */
    @Synchronized
    fun unwatch(key: String) {
        other(key)?.let { it.unwatch(key); return }
        val seen = watched.remove(key)
        if (positions.remove(key) == null && !seen) return
        dirty = true
        onChange?.invoke(JSONObject().put("op", "position").put("key", key).put("p", 0).put("d", 0))
        onChange?.invoke(JSONObject().put("op", "forgetPosition").put("key", key))
    }

    /** Tutti gli episodi [keys] di una serie, visti o da vedere: a Jellyfin basta dirlo della serie. */
    @Synchronized
    fun setWatched(series: String, keys: List<String>, on: Boolean) {
        other(series)?.let { it.setWatched(series, keys, on); return }
        if (file != null) { keys.forEach { if (!on) unwatch(it) else if (it !in watched) markWatched(it) }; return }
        positions -= keys.toSet()
        if (on) watched += keys else watched -= keys.toSet()
        onChange?.invoke(JSONObject().put("op", if (on) "watched" else "forgetPosition").put("key", series))
    }

    /** Un episodio già visto torna da vedere, dall'inizio. */
    @Synchronized
    fun restart(key: String, durationMs: Long) {
        other(key)?.let { it.restart(key, durationMs); return }
        positions[key] = Entry(0, durationMs, System.currentTimeMillis())
        watched.remove(key)
        dirty = true
        onChange?.invoke(JSONObject().put("op", "position").put("key", key).put("p", 0).put("d", durationMs))
    }

    /** [at] solo se l'episodio non si apre adesso: la serie torna al momento in cui è uscito. */
    @Synchronized
    fun setLastEpisode(seriesId: Int, episodeId: String, at: Long? = null) {
        other(seriesId)?.let { it.setLastEpisode(seriesId, episodeId, at); return }
        lastEpisode[seriesId] = episodeId to (at ?: System.currentTimeMillis())
        dirty = true
        onChange?.invoke(JSONObject().put("op", "lastEpisode").put("seriesId", seriesId).put("id", episodeId).apply { if (at != null) put("u", at) })
    }

    @Synchronized
    fun lastEpisode(seriesId: Int): Pair<String, Long>? {
        other(seriesId)?.let { return it.lastEpisode(seriesId) }
        return lastEpisode[seriesId]
    }

    /** Toglie un film da "Continua a guardare": dimentica il punto raggiunto. */
    @Synchronized
    fun forgetPosition(key: String) {
        other(key)?.let { it.forgetPosition(key); return }
        if (positions.remove(key) != null) dirty = true
        onChange?.invoke(JSONObject().put("op", "forgetPosition").put("key", key))
    }

    /** Toglie una serie da "Continua a guardare". Gli episodi restano segnati come visti. */
    @Synchronized
    fun forgetSeries(seriesId: Int) {
        other(seriesId)?.let { it.forgetSeries(seriesId); return }
        if (lastEpisode.remove(seriesId) != null) dirty = true
        onChange?.invoke(JSONObject().put("op", "forgetSeries").put("seriesId", seriesId))
    }

    @Synchronized
    fun inMyList(key: String): Boolean = other(key)?.inMyList(key) ?: (key in myList)

    /** Le chiavi della "Mia lista", dall'ultima aggiunta. */
    @Synchronized
    fun myList(): List<String> = myList.entries.sortedByDescending { it.value }.map { it.key }

    @Synchronized
    fun setMyList(key: String, on: Boolean) {
        other(key)?.let { it.setMyList(key, on); return }
        val changed = if (on) myList.put(key, System.currentTimeMillis()) == null else myList.remove(key) != null
        if (!changed) return
        dirty = true
        onChange?.invoke(JSONObject().put("op", "myList").put("key", key).put("on", on))
    }

    /** Le playlist, nell'ordine in cui sono state fatte. */
    @Synchronized
    fun playlists(): List<Playlist> = playlists.values.sortedBy { it.at }

    /** Crea la playlist, o le cambia nome. */
    @Synchronized
    fun setPlaylist(id: String, name: String) {
        playlists[id] = playlists[id]?.copy(name = name) ?: Playlist(id, name, System.currentTimeMillis(), emptyMap())
        dirty = true
        onChange?.invoke(JSONObject().put("op", "playlist").put("id", id).put("name", name))
    }

    @Synchronized
    fun deletePlaylist(id: String) {
        if (playlists.remove(id) == null) return
        dirty = true
        onChange?.invoke(JSONObject().put("op", "playlistDelete").put("id", id))
    }

    @Synchronized
    fun setPlaylistItem(id: String, key: String, on: Boolean) {
        val p = playlists[id] ?: return
        if (on == key in p.items) return
        playlists[id] = p.copy(items = if (on) p.items + (key to System.currentTimeMillis()) else p.items - key)
        dirty = true
        onChange?.invoke(JSONObject().put("op", "playlistItem").put("id", id).put("key", key).put("on", on))
    }

    /** Un server di casa di prima non lo manda: restano le date che ci sono. */
    private fun readWatchedAt(o: JSONObject) {
        val at = o.optJSONObject("watchedAt") ?: return
        watchedAt.clear()
        at.keys().forEach { watchedAt[it] = at.getLong(it) }
    }

    private fun JSONObject.putWatched() {
        put("watched", JSONArray(watched.toList()))
        put("watchedAt", JSONObject().apply { watchedAt.forEach { (k, u) -> if (k in watched) put(k, u) } })
    }

    /** "Mia lista" e playlist. Un server di casa di prima delle playlist non le manda: restano quelle che ci sono. */
    private fun readLists(o: JSONObject) {
        o.optJSONObject("myList")?.let { ml -> ml.keys().forEach { k -> myList[k] = ml.getLong(k) } }
        val ps = o.optJSONObject("playlists") ?: return
        playlists.clear()
        ps.keys().forEach { id ->
            val p = ps.getJSONObject(id)
            val items = p.getJSONObject("items")
            playlists[id] = Playlist(id, p.getString("name"), p.getLong("u"), items.keys().asSequence().associateWith { items.getLong(it) })
        }
    }

    private fun JSONObject.putLists() {
        put("myList", JSONObject().apply { myList.forEach { (k, u) -> put(k, u) } })
        put("playlists", JSONObject().apply {
            playlists.values.forEach { p -> put(p.id, JSONObject().put("name", p.name).put("u", p.at).put("items", JSONObject().apply { p.items.forEach { (k, u) -> put(k, u) } })) }
        })
    }

    /** Tutto il contenuto, nel formato di positions.json (e di GET /api/state del server di casa). */
    @Synchronized
    fun toJson(): JSONObject = JSONObject().apply {
        put("positions", JSONObject().apply {
            positions.forEach { (k, e) -> put(k, JSONObject().put("p", e.positionMs).put("d", e.durationMs).put("u", e.updatedAt)) }
        })
        putWatched()
        put("lastEpisode", JSONObject().apply {
            lastEpisode.forEach { (k, v) -> put(k.toString(), JSONObject().put("id", v.first).put("u", v.second)) }
        })
        putLists()
    }

    /** Sostituisce tutto con i dati del server di casa (stesso formato di positions.json). */
    @Synchronized
    fun replaceWith(o: JSONObject) {
        positions.clear(); watched.clear(); lastEpisode.clear(); myList.clear()
        o.optJSONObject("positions")?.let { ps ->
            ps.keys().forEach { k -> val e = ps.getJSONObject(k); positions[k] = Entry(e.getLong("p"), e.getLong("d"), e.getLong("u")) }
        }
        o.optJSONArray("watched")?.let { for (i in 0 until it.length()) watched += it.getString(i) }
        readWatchedAt(o)
        o.optJSONObject("lastEpisode")?.let { le ->
            le.keys().forEach { k -> val e = le.getJSONObject(k); k.toIntOrNull()?.let { id -> lastEpisode[id] = e.getString("id") to e.getLong("u") } }
        }
        readLists(o)
        dirty = true
        save(force = true)
    }

    @Synchronized
    fun save(force: Boolean = false) {
        if (!dirty || file == null) return
        if (!force && System.currentTimeMillis() - lastSave < 15_000) return
        try {
            if (positions.size > 600) {
                positions.entries.sortedBy { it.value.updatedAt }.take(positions.size - 600).map { it.key }.forEach(positions::remove)
            }
            val o = JSONObject()
            o.put("positions", JSONObject().apply {
                positions.forEach { (k, e) -> put(k, JSONObject().put("p", e.positionMs).put("d", e.durationMs).put("u", e.updatedAt)) }
            })
            o.putWatched()
            o.put("lastEpisode", JSONObject().apply {
                lastEpisode.forEach { (k, v) -> put(k.toString(), JSONObject().put("id", v.first).put("u", v.second)) }
            })
            o.putLists()
            writeAtomic(file, o.toString())
            dirty = false
            lastSave = System.currentTimeMillis()
        } catch (e: Exception) {
            Log.w("Salvataggio posizioni fallito", e)
        }
    }
}

fun writeAtomic(file: File, text: String) {
    val tmp = File(file.path + ".tmp")
    tmp.writeText(text)
    if (!tmp.renameTo(file)) {
        file.delete()
        tmp.renameTo(file)
    }
}
