package com.carellice.iptvision.data

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.carellice.iptvision.ListSort
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.IOException
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.TimeZone
import java.util.concurrent.TimeUnit

// Il Jellyfin di chi usa l'app: i suoi film e le sue serie diventano titoli dell'app, così locandine, schede e player
// sono quelli di sempre. Le chiavi iniziano con "j:" (gli episodi "e:j:"). D Vision è solo un client: posizioni,
// titoli visti e preferiti stanno in Jellyfin e qui ce n'è una copia in memoria. Come PWA/web/src/lib/jellyfin.ts.

class JellyfinException(message: String) : Exception(message)

data class JellyfinAccount(
    val url: String, val userId: String, val username: String, val serverName: String,
    /** L'accesso; vuoto col server di casa, che lo tiene per sé e fa da tramite. */
    val token: String = "",
    /** Avuto dal telefono, che lo usa ancora: scollegandosi non si chiude. */
    val shared: Boolean = false,
) {
    fun toJson(): JSONObject = JSONObject().put("url", url).put("userId", userId).put("username", username)
        .put("serverName", serverName).put("token", token).put("shared", shared)

    companion object {
        fun from(o: JSONObject?): JellyfinAccount? = o?.takeIf { it.optString("url").isNotEmpty() && it.optString("userId").isNotEmpty() }?.let {
            JellyfinAccount(it.getString("url"), it.getString("userId"), it.optString("username"), it.optString("serverName").ifEmpty { "Jellyfin" }, it.optString("token"), it.optBoolean("shared"))
        }
    }
}

/** Un titolo o un episodio di Jellyfin, dalla sua chiave. */
fun isJellyfin(key: String) = key.startsWith("j:") || key.startsWith("e:j:")

private fun JSONObject.str(name: String): String? = if (isNull(name)) null else optString(name).ifEmpty { null }
private fun JSONArray?.objects(): List<JSONObject> = this?.let { a -> List(a.length()) { a.getJSONObject(it) } }.orEmpty()

/** Accesso e richieste, uguali direttamente o attraverso il server di casa. */
object JellyfinApi {
    private const val EXPIRED = "Accesso a Jellyfin scaduto: ricollegalo dalle impostazioni."
    private val json = "application/json; charset=utf-8".toMediaType()
    private val http by lazy { XtreamClient.http.newBuilder().callTimeout(30, TimeUnit.SECONDS).build() }

    private fun authorization(device: String, token: String) =
        "MediaBrowser Client=\"D Vision\", Device=\"D Vision\", DeviceId=\"$device\", Version=\"${UpdateService.currentVersion}\"" + if (token.isEmpty()) "" else ", Token=\"$token\""

    /** Cosa può aver voluto dire chi scrive: "192.168.1.10", "casa.example.com/jellyfin", l'indirizzo della pagina web. */
    fun candidates(input: String): List<String> {
        val text = input.trim().replace(Regex("[?#].*$"), "").replace(Regex("/web(/.*)?$", RegexOption.IGNORE_CASE), "").trimEnd('/')
        if (text.isEmpty()) return emptyList()
        val scheme = Regex("^https?://", RegexOption.IGNORE_CASE).find(text)?.value?.lowercase()
        val rest = text.drop(scheme?.length ?: 0)
        val host = rest.substringBefore('/')
        val tail = rest.drop(host.length)
        val port = Regex(":\\d+$").containsMatchIn(host)
        val list = when {
            scheme != null -> listOf("$scheme$rest") + if (port || scheme == "https://") emptyList() else listOf("http://$host:8096$tail")
            port -> listOf("http://$rest", "https://$rest")
            else -> listOf("http://$host:8096$tail", "https://$rest", "http://$rest")
        }
        return list.filter { it.toHttpUrlOrNull() != null }
    }

    /** Il server a quell'indirizzo, con l'indirizzo che risponde davvero (dopo i rimandi), e il suo nome. */
    private suspend fun find(input: String): Pair<String, String> = coroutineScope {
        val quick = http.newBuilder().callTimeout(6, TimeUnit.SECONDS).build()
        // Tutti insieme, e vince il primo della lista che risponde.
        val tries = candidates(input).map { base ->
            async(Dispatchers.IO) {
                try {
                    quick.newCall(Request.Builder().url("$base/System/Info/Public").build()).execute().use { r ->
                        JSONObject(r.body!!.string()).takeIf { it.optString("ProductName") == "Jellyfin Server" }
                            ?.let { it to r.request.url.toString().replace(Regex("/System/Info/Public.*$", RegexOption.IGNORE_CASE), "") }
                    }
                } catch (_: IOException) { null } catch (_: JSONException) { null }
            }
        }
        val (info, url) = tries.firstNotNullOfOrNull { it.await() } ?: throw JellyfinException(
            if (Regex("^(https?://)?(localhost|127\\.)", RegexOption.IGNORE_CASE).containsMatchIn(input.trim())) "Jellyfin non trovato: serve l'indirizzo IP del computer dove gira, non \"localhost\"."
            else "Jellyfin non trovato a questo indirizzo: controlla che sia acceso e che la porta sia giusta (di solito 8096).",
        )
        tries.forEach { it.cancel() }
        val version = info.optString("Version")
        val (major, minor) = (version.split('.').map { it.toIntOrNull() ?: 0 } + listOf(0, 0)).take(2)
        if (major < 10 || (major == 10 && minor < 9)) throw JellyfinException("Aggiorna Jellyfin: serve la versione 10.9 o successiva, lì c'è la $version.")
        url to (info.str("ServerName") ?: "Jellyfin")
    }

    /** Entra con nome utente e password, che non si salva: resta solo l'accesso che dà Jellyfin. */
    suspend fun login(address: String, username: String, password: String, device: String): JellyfinAccount {
        if (address.isBlank() || username.isBlank()) throw JellyfinException("Inserisci indirizzo e nome utente di Jellyfin.")
        val (url, name) = find(address)
        val o = try {
            call("POST", "$url/Users/AuthenticateByName".toHttpUrl(), device, "", JSONObject().put("Username", username.trim()).put("Pw", password))
        } catch (e: JellyfinException) { throw if (e.message == EXPIRED) JellyfinException("Nome utente o password di Jellyfin sbagliati.") else e }
        val user = o.getJSONObject("User")
        return JellyfinAccount(url, user.getString("Id"), user.optString("Name"), name, o.getString("AccessToken"))
    }

    /** Chiude l'accesso anche su Jellyfin; se è spento pazienza, resta tra i suoi dispositivi. */
    suspend fun logout(a: JellyfinAccount, device: String) {
        if (a.shared || a.token.isEmpty()) return
        try { call("POST", "${a.url}/Sessions/Logout".toHttpUrl(), device, a.token, JSONObject()) } catch (_: JellyfinException) {}
    }

    /** Una richiesta; col server di casa [token] è vuoto e gli errori li spiega lui. */
    suspend fun call(method: String, url: HttpUrl, device: String, token: String, body: JSONObject? = null): JSONObject = withContext(Dispatchers.IO) {
        val req = Request.Builder().url(url).header("Authorization", authorization(device, token))
            .method(method, if (method == "POST") (body?.toString() ?: "").toRequestBody(json) else null).build()
        try {
            http.newCall(req).execute().use { r ->
                val text = r.body?.string().orEmpty()
                if (r.isSuccessful) return@withContext if (text.isBlank()) JSONObject() else JSONObject(text)
                if (r.code == 401) throw JellyfinException(EXPIRED)
                throw JellyfinException(try { JSONObject(text).str("error") } catch (_: JSONException) { null } ?: "Jellyfin: errore ${r.code}.")
            }
        } catch (_: IOException) {
            throw JellyfinException("Jellyfin non raggiungibile: controlla che sia acceso.")
        } catch (_: JSONException) {
            throw JellyfinException("Jellyfin: risposta non valida.")
        }
    }
}

/**
 * La libreria di un Jellyfin collegato. [base]: il suo indirizzo, oppure "/jellyfin/<gettone>" del server di casa.
 * [positions] è la parte di [PositionStore] che ricorda i suoi titoli; [changed] quando cambia quella.
 */
class Jellyfin(
    val account: JellyfinAccount, val base: String, private val settings: Settings,
    private val positions: PositionStore, private val scope: CoroutineScope, private val changed: () -> Unit,
) {
    /** Una riga della pagina: una libreria di Jellyfin o un genere. */
    data class Shelf(val id: String, val title: String, val filter: Pair<String, String>) {
        /** Un genere con tre titoli non merita una riga: resta in "Sfoglia". */
        val least get() = if (filter.first == "genreIds") 4 else 1
        /** Una collezione di TMDB: i suoi titoli stanno dal primo uscito. */
        val saga get() = filter.first == "ids"
    }

    class Grid(val id: String, val sort: ListSort) {
        var titles by mutableStateOf<List<Title>>(emptyList())
        var loading by mutableStateOf(true)
    }

    /** Quello che cambia guardando, su qualsiasi dispositivo: si richiede a ogni apertura della pagina. */
    var resume by mutableStateOf<List<Title>>(emptyList()); private set
    var mine by mutableStateOf<List<Title>>(emptyList()); private set
    var recent by mutableStateOf<List<Title>>(emptyList()); private set
    var shelves by mutableStateOf<List<Shelf>?>(null); private set
    /** I titoli delle righe già viste. */
    val rows = mutableStateMapOf<String, List<Title>>()
    var grid by mutableStateOf<Grid?>(null); private set
    var error by mutableStateOf<String?>(null); private set
    private var similar by mutableStateOf("" to emptyList<Title>())
    fun similarTo(key: String): List<Title> = similar.let { (k, l) -> if (k == key) l else emptyList() }

    private suspend fun call(method: String, path: String, params: Map<String, Any>, body: JSONObject? = null) =
        JellyfinApi.call(method, "$base$path".toHttpUrl().newBuilder().apply { params.forEach { (k, v) -> addQueryParameter(k, "$v") } }.build(), settings.jellyfinDevice, account.token, body)

    private suspend fun get(path: String, params: Map<String, Any> = emptyMap()): JSONObject {
        writes?.join()
        return call("GET", path, mapOf<String, Any>("userId" to account.userId) + params)
    }

    private var writes: Job? = null

    /**
     * Le modifiche partono una dopo l'altra, e chi legge le aspetta: un avanzamento arrivato dopo la fine lascerebbe il titolo
     * in riproduzione su Jellyfin, e una lettura arrivata prima riporterebbe il punto vecchio.
     */
    private fun write(failed: (String) -> Unit = {}, work: suspend () -> Unit) {
        val before = writes
        writes = scope.launch { before?.join(); try { work() } catch (e: JellyfinException) { failed(e.message!!) } }
    }

    /** L'elenco di una risposta trasformato fuori dal thread della UI: può essere lungo. */
    private suspend fun <T> list(path: String, params: Map<String, Any>, map: (JSONObject) -> T): List<T> {
        val o = get(path, params)
        return withContext(Dispatchers.Default) { try { o.optJSONArray("Items").objects().map(map) } catch (_: JSONException) { throw JellyfinException("Jellyfin: risposta non valida.") } }
    }

    // ---------- Dai titoli di Jellyfin a quelli dell'app ----------

    /** Film e serie dell'app hanno un numero: qui è negativo, e vale finché l'app resta aperta. */
    private val numbers = HashMap<String, Int>()
    private fun numberOf(id: String) = synchronized(numbers) { numbers.getOrPut(id) { -1 - numbers.size } }

    /** La scheda di ogni titolo incontrato, con le immagini di Jellyfin al posto di quelle di TMDB. */
    private val cards = java.util.concurrent.ConcurrentHashMap<String, Tmdb.Card>()
    fun cardOf(key: String): Tmdb.Card? = cards[key]

    private fun guid(key: String) = key.substringAfterLast(':')
    private fun image(id: String, kind: String, tag: String?) = tag?.let { "$base/Items/$id/Images/$kind?tag=$it&quality=90" }
    private fun ms(o: JSONObject?, name: String) = (o?.optLong(name) ?: 0L) / 10_000

    /** A che punto è, se è visto e se è tra i preferiti: com'è su Jellyfin. */
    private fun remember(key: String, i: JSONObject) {
        val u = i.optJSONObject("UserData") ?: return
        val at = ms(u, "PlaybackPositionTicks")
        // Visto e poi ricominciato: è a metà.
        positions.remember(key, at, ms(i, "RunTimeTicks"), millis(u.str("LastPlayedDate")), u.optBoolean("Played") && at == 0L, u.optBoolean("IsFavorite"))
    }

    private fun title(i: JSONObject): Title {
        val id = i.getString("Id")
        val tv = i.optString("Type") == "Series"
        val name = i.optString("Name")
        val year = i.optInt("ProductionYear").takeIf { it > 0 }?.toString()
        val rating = i.optDouble("CommunityRating", 0.0)
        val overview = i.str("Overview")
        val genres = i.optJSONArray("Genres")?.let { a -> List(a.length()) { a.optString(it) } }.orEmpty()
        val tags = i.optJSONObject("ImageTags")
        val poster = image(id, "Primary", tags?.str("Primary"))
        val card = Tmdb.Card(
            numberOf(id), if (tv) Tmdb.Kind.Tv else Tmdb.Kind.Movie, name, year, overview.orEmpty(), poster,
            image(id, "Backdrop/0", i.optJSONArray("BackdropImageTags")?.optString(0)?.ifEmpty { null }) ?: image(id, "Thumb", tags?.str("Thumb")),
            rating, emptyList(), Tmdb.Art(null, image(id, "Logo", tags?.str("Logo")), genres),
        )
        cards["j:$id"] = card
        remember("j:$id", i)
        return if (tv) Series(numberOf(id), name, Tmdb.img(poster, "w400"), null, year, rating, overview, genres.joinToString(", ").ifEmpty { null }, id).let { Title(null, Entry(it, listOf(it)), card) }
        else Movie(numberOf(id), name, Tmdb.img(poster, "w400"), null, null, year, rating, millis(i.str("DateCreated")) / 1000, id).let { Title(Entry(it, listOf(it)), null, card) }
    }

    private fun episode(i: JSONObject, seriesId: Int): Episode {
        val id = i.getString("Id")
        remember("e:j:$id", i)
        return Episode(
            "j:$id", seriesId, i.optInt("ParentIndexNumber", 1), i.optInt("IndexNumber"), i.optString("Name"), "", (ms(i, "RunTimeTicks") / 1000).toInt(), i.str("Overview"),
            Tmdb.img(image(id, "Primary", i.optJSONObject("ImageTags")?.str("Primary")), "w400"), millis(i.str("DateCreated")) / 1000,
        )
    }

    // ---------- La pagina ----------

    /** L'episodio per cui ogni serie sta in "Continua a guardare": quello iniziato (true), anche da un attimo, o il prossimo consigliato da Jellyfin. */
    private val upNext = HashMap<String, Pair<String, Boolean>>()

    /** I prossimi episodi tolti da "Continua a guardare" ("serie:episodio"): nelle preferenze dell'utente su Jellyfin, così valgono su ogni dispositivo. */
    private fun hidden(o: JSONObject) = o.optJSONObject("CustomPrefs")?.str("hidden")?.split(",").orEmpty()

    /** Quelli che là non sono ancora arrivati, perché il server di casa è spento o non ancora aggiornato: intanto valgono su questo dispositivo. */
    private fun waiting() = settings.jellyfinHidden.filter { it.startsWith("${account.userId}/") }

    private suspend fun sendHidden() {
        val new = waiting().ifEmpty { return }
        val mine = mapOf("userId" to account.userId, "client" to "dvision")
        val all = (hidden(call("GET", PREFS, mine)) + new.map { it.substringAfter('/') }).distinct().takeLast(100).joinToString(",")
        call("POST", PREFS, mine, JSONObject().put("CustomPrefs", JSONObject().put("hidden", all)))
        settings.jellyfinHidden -= new.toSet()
    }

    /** Toglie una serie da "Continua a guardare": l'episodio a metà non è più iniziato, e non torna finché la serie non va avanti. */
    fun dropSeries(key: String) {
        val (ep, started) = upNext[key] ?: return
        resume = resume.filter { it.key != key }
        settings.jellyfinHidden += "${account.userId}/${guid(key)}:$ep"
        write { sendHidden() }
        if (started) positions.forgetPosition("e:j:$ep") else refresh(again = true)
    }

    /** Film iniziati, episodi iniziati e i prossimi delle serie che si seguono, ogni serie una volta. */
    private suspend fun loadResume(): List<Title> = coroutineScope {
        val started = async { list("/UserItems/Resume", CARD + mapOf("mediaTypes" to "Video", "limit" to 40)) { it } }
        // Come la pagina di Jellyfin: una serie lasciata da più di un anno non torna su.
        val year = isoDate(System.currentTimeMillis() - 365 * 86_400_000L)
        val next = async { list("/Shows/NextUp", mapOf("limit" to 40, "enableResumable" to false, "enableTotalRecordCount" to false, "nextUpDateCutoff" to year)) { it } }
        // Un server di casa non ancora aggiornato non le fa passare: la pagina si vede lo stesso, e quando passano si mandano.
        val here = waiting().map { it.substringAfter('/') }
        val off = async { try { hidden(get(PREFS, mapOf("client" to "dvision"))).also { write { sendHidden() } } + here } catch (_: JellyfinException) { here } }
        val gone = off.await()
        val all = started.await() + next.await().filter { "${it.str("SeriesId")}:${it.str("Id")}" !in gone }
        val ids = all.mapNotNull { it.str("SeriesId") }.distinct()
        val series = if (ids.isEmpty()) emptyMap() else list("/Items", CARD + ("ids" to ids.joinToString(","))) { it.getString("Id") to title(it) }.toMap()
        val seen = HashSet<String>()
        all.mapNotNull { i ->
            val t = i.str("SeriesId")?.let { series[it] } ?: if (i.optString("Type") == "Episode") null else title(i)
            if (t == null || !seen.add(t.key)) return@mapNotNull null
            t.show?.let { s ->
                upNext[t.key] = i.getString("Id") to ((i.optJSONObject("UserData")?.optLong("PlaybackPositionTicks") ?: 0) > 0)
                positions.setLastEpisode(s.item.seriesId, episode(i, s.item.seriesId).id, at = millis(i.optJSONObject("UserData")?.str("LastPlayedDate")))
            }
            t
        }
    }

    /** I film da quando sono arrivati, le serie dal loro ultimo episodio. */
    private suspend fun loadRecent(): List<Title> = coroutineScope {
        suspend fun of(type: String, sortBy: String) = list("/Items", CARD + mapOf("recursive" to true, "includeItemTypes" to type, "sortBy" to sortBy, "sortOrder" to "Descending", "limit" to 30)) {
            title(it) to maxOf(millis(it.str("DateCreated")), millis(it.str("DateLastMediaAdded")))
        }
        val films = async { of("Movie", "DateCreated") }
        val series = async { of("Series", "DateLastContentAdded,DateCreated") }
        (films.await() + series.await()).sortedByDescending { it.second }.take(40).map { it.first }
    }

    private suspend fun loadShelves(): List<Shelf> = coroutineScope {
        val genres = async { list("/Genres", mapOf("recursive" to true, "includeItemTypes" to "Movie,Series", "sortBy" to "SortName", "enableTotalRecordCount" to false)) { it } }
        val views = list("/UserViews", emptyMap()) { it }.filter { it.str("CollectionType") in VIDEO }
        views.map { Shelf(it.getString("Id"), it.optString("Name"), "parentId" to it.getString("Id")) } + genres.await().map { Shelf(it.getString("Id"), it.optString("Name"), "genreIds" to it.getString("Id")) }
    }

    private var loading: Job? = null
    private var shelvesAt = 0L

    /**
     * Tutta la pagina tranne le righe lunghe, che arrivano quando ci si avvicina. [again] se qualcosa è appena cambiato,
     * [all] per rileggere anche librerie, generi e righe; lo fa da sé ogni ora.
     */
    fun refresh(again: Boolean = false, all: Boolean = false) {
        val before = loading?.takeIf { it.isActive }
        if (before != null && !again) return
        val old = all || System.currentTimeMillis() - shelvesAt > 3600_000
        loading = scope.launch {
            before?.join()
            try {
                coroutineScope {
                    val r = async { loadResume() }
                    val m = async { list("/Items", CARD + mapOf("recursive" to true, "isFavorite" to true, "includeItemTypes" to TYPES, "sortBy" to "SortName", "limit" to 200), ::title) }
                    val n = async { loadRecent() }
                    val s = async { shelves?.takeIf { !old } ?: loadShelves().also { shelvesAt = System.currentTimeMillis() } }
                    val fresh = r.await(); val favorites = m.await(); val added = n.await(); val all = s.await()
                    resume = fresh; mine = favorites; recent = added
                    if (shelves !== all) { shelves = all; rows.clear(); asked.clear(); grid = null }
                    error = null
                }
            } catch (e: JellyfinException) { error = e.message }
            changed()
        }
    }

    /** Le collezioni di TMDB con più di un titolo in questo Jellyfin, che di ogni titolo conosce il codice TMDB, e quanti ne hanno. */
    var sagas by mutableStateOf<List<Triple<Tmdb.Row, Shelf, Int>>>(emptyList()); private set

    /** Per quali righe di TMDB e quale libreria sono state cercate. */
    private var sagasFor: Pair<Any, Any>? = null

    suspend fun findSagas(all: List<Tmdb.Row>) {
        val from = all to (shelves ?: Unit)
        if (sagasFor.let { it != null && it.first === from.first && it.second === from.second }) return
        val rows = all.filter { it.saga }.ifEmpty { return }
        val own = try {
            list("/Items", mapOf("recursive" to true, "includeItemTypes" to "Movie,Series", "fields" to "ProviderIds", "enableImages" to false, "enableUserData" to false, "enableTotalRecordCount" to false)) {
                (if (it.optString("Type") == "Series") Tmdb.Kind.Tv else Tmdb.Kind.Movie) to it.optJSONObject("ProviderIds")?.str("Tmdb")?.toIntOrNull() to it.getString("Id")
            }.toMap()
        } catch (_: JellyfinException) { return }
        sagas = rows.mapNotNull { r ->
            val ids = r.items.mapNotNull { own[it.kind to it.id] }
            if (ids.size > 1) Triple(r, Shelf(r.id, r.title, "ids" to ids.joinToString(",")), ids.size) else null
        }
        sagasFor = from
    }

    private val asked = HashSet<String>()

    /** I titoli di una riga: alcuni a caso, diversi a ogni apertura dell'app. */
    fun loadRow(s: Shelf) {
        if (s.id in rows || !asked.add(s.id)) return
        scope.launch {
            rows[s.id] = try { list("/Items", CARD + mapOf(s.filter, "recursive" to true, "includeItemTypes" to TYPES, "sortBy" to "Random", "limit" to 36), ::title) } catch (_: JellyfinException) { emptyList() }
        }
    }

    private var gridJob: Job? = null

    /** Tutti i titoli di una libreria o di un genere, una pagina dopo l'altra: i primi si vedono subito. */
    fun loadGrid(s: Shelf, sort: ListSort) {
        if (grid?.let { it.id == s.id && it.sort == sort } == true) return
        val g = Grid(s.id, sort).also { grid = it }
        gridJob?.cancel()
        gridJob = scope.launch {
            val (by, order) = if (s.saga) "PremiereDate,SortName" to "Ascending" else when (sort) {
                ListSort.Recent -> "DateCreated,SortName" to "Descending"
                ListSort.NameDesc -> "SortName" to "Descending"
                ListSort.Year -> "ProductionYear,SortName" to "Descending"
                ListSort.Rating -> "CommunityRating,SortName" to "Descending"
                else -> "SortName" to "Ascending"
            }
            try {
                while (true) {
                    val page = list("/Items", CARD + mapOf(s.filter, "recursive" to true, "includeItemTypes" to TYPES, "sortBy" to by, "sortOrder" to order, "startIndex" to g.titles.size, "limit" to PAGE), ::title)
                    g.titles += page
                    if (page.size < PAGE) break
                }
            } catch (e: JellyfinException) { error = e.message; if (g.titles.isEmpty()) grid = null }
            g.loading = false
        }
    }

    suspend fun search(q: String, types: String = "Movie,Series"): List<Title> =
        try { list("/Items", CARD + mapOf("recursive" to true, "searchTerm" to q, "includeItemTypes" to types, "limit" to 40), ::title) } catch (_: JellyfinException) { emptyList() }

    // ---------- Un titolo ----------

    private fun people(i: JSONObject, type: String) =
        i.optJSONArray("People").objects().filter { it.optString("Type") == type }.take(12).joinToString(", ") { it.optString("Name") }.ifEmpty { null }

    private fun genres(i: JSONObject) = i.optJSONArray("Genres")?.let { a -> List(a.length()) { a.optString(it) } }?.joinToString(", ")?.ifEmpty { null }

    private fun loadSimilar(key: String) {
        if (similar.first == key) return
        similar = key to emptyList()
        scope.launch {
            val l = try { list("/Items/${guid(key)}/Similar", CARD + ("limit" to 24), ::title) } catch (_: JellyfinException) { return@launch }
            if (similar.first == key) similar = key to l
        }
    }

    suspend fun movieInfo(m: Movie): VodInfo {
        loadSimilar(m.key)
        val i = get("/Items/${guid(m.key)}")
        title(i)
        val min = Math.round(ms(i, "RunTimeTicks") / 60_000.0).toInt()
        val source = i.optJSONArray("MediaSources")?.optJSONObject(0)
        val streams = source?.optJSONArray("MediaStreams").objects()
        val video = streams.firstOrNull { it.optString("Type") == "Video" }
        val audio = streams.filter { it.optString("Type") == "Audio" }.let { l -> l.firstOrNull { it.optInt("Index") == source?.optInt("DefaultAudioStreamIndex", -1) } ?: l.firstOrNull() }
        return VodInfo(
            i.str("Overview"), genres(i), m.year, when { min <= 0 -> null; min >= 60 -> "${min / 60} h ${min % 60} min"; else -> "$min min" }, people(i, "Director"), people(i, "Actor"),
            video?.let { VodTech(it.optInt("Width"), it.optInt("Height"), it.str("Codec"), audio?.str("Codec"), audio?.optInt("Channels") ?: 0, audio?.str("Language"), (source?.optInt("Bitrate") ?: 0) / 1000, source?.str("Container")) },
        )
    }

    suspend fun seriesInfo(s: Series): SeriesInfo = coroutineScope {
        loadSimilar(s.key)
        val details = async { get("/Items/${guid(s.key)}") }
        // Senza quelli che devono ancora uscire; gli speciali (stagione 0) dopo tutto il resto.
        val items = list("/Shows/${guid(s.key)}/Episodes", mapOf("fields" to "Overview,DateCreated", "enableImageTypes" to "Primary", "imageTypeLimit" to 1)) { it }.filter { it.optString("LocationType") != "Virtual" }
        val i = details.await()
        title(i)
        val episodes = items.map { episode(it, s.seriesId) }.sortedWith(compareBy({ TextHelpers.seasonOrder(it.season) }, { it.number }))
        // A che punto è la serie: l'ultimo episodio aperto, qui o su un altro dispositivo.
        items.mapNotNull { e -> e.optJSONObject("UserData")?.takeIf { it.optBoolean("Played") || it.optLong("PlaybackPositionTicks") > 0 }?.let { e to millis(it.str("LastPlayedDate")) } }
            .asReversed().maxByOrNull { it.second }?.let { (e, at) -> positions.setLastEpisode(s.seriesId, "j:${e.getString("Id")}", at) }
        changed()
        SeriesInfo(i.str("Overview"), genres(i), s.year, people(i, "Actor"), episodes)
    }

    /** Sottotitoli in testo: [external] se stanno in un file a parte, altrimenti il player li trova già nel video. */
    class Subtitle(val index: Int, val label: String, val language: String?, val url: String, val external: Boolean)

    /**
     * Un film o un episodio da riprodurre. [url] è il file com'è; [converted] lo stesso convertito da Jellyfin in H.264 e AAC,
     * per i dispositivi che non sanno leggerlo. [audio] e [text] sono la traccia da cui partire, contata tra quelle dentro
     * il file, e [subtitle] il numero dei sottotitoli per Jellyfin (-1 = nessuno): li sceglie dalle preferenze dell'utente.
     */
    class Source(val url: String, val converted: String?, val session: String?, val audio: Int, val text: Int, val subtitle: Int, val subtitles: List<Subtitle>)

    suspend fun source(key: String): Source {
        val id = guid(key)
        val o = call("POST", "/Items/$id/PlaybackInfo", mapOf("userId" to account.userId), JSONObject(CONVERT).put("UserId", account.userId))
        val m = o.optJSONArray("MediaSources")?.optJSONObject(0) ?: throw JellyfinException("Jellyfin non trova il file di questo titolo.")
        val source = m.optString("Id").ifEmpty { id }
        val access = if (account.token.isEmpty()) "" else "ApiKey=${account.token}"
        val streams = m.optJSONArray("MediaStreams").objects()
        fun inside(type: String) = streams.filter { it.optString("Type") == type && !it.optBoolean("IsExternal") }
        val subtitle = if (m.isNull("DefaultSubtitleStreamIndex")) -1 else m.optInt("DefaultSubtitleStreamIndex", -1)
        return Source(
            "$base/Videos/$id/stream?static=true&mediaSourceId=$source&$access", m.str("TranscodingUrl")?.let { base + it }, o.str("PlaySessionId"),
            if (m.isNull("DefaultAudioStreamIndex")) -1 else inside("Audio").indexOfFirst { it.optInt("Index") == m.optInt("DefaultAudioStreamIndex") },
            inside("Subtitle").indexOfFirst { it.optInt("Index") == subtitle }, subtitle,
            streams.filter { it.optString("Type") == "Subtitle" && it.optBoolean("IsTextSubtitleStream") }.map {
                val n = it.optInt("Index")
                Subtitle(n, it.str("DisplayTitle") ?: it.str("Title") ?: it.str("Language") ?: "Sottotitoli", it.str("Language"), "$base/Videos/$id/$source/Subtitles/$n/0/Stream.vtt?$access", it.optBoolean("IsExternal"))
            },
        )
    }

    // ---------- Quello che fa chi guarda ----------

    /** Le modifiche ai titoli di Jellyfin, nel formato di [PositionStore.onChange]: qui partono verso Jellyfin. */
    fun onChange(op: JSONObject, failed: (String) -> Unit) {
        val key = op.optString("key")
        val user = mapOf("userId" to account.userId)
        when (op.getString("op")) {
            // Va bene anche se non arriva: lo dice pure la fine della riproduzione.
            "watched" -> { now?.takeIf { it.key == key }?.over = true; write { call("POST", "/UserPlayedItems/${guid(key)}", user) } }
            "myList" -> { write(failed) { call(if (op.getBoolean("on")) "POST" else "DELETE", "/UserFavoriteItems/${guid(key)}", user) }; refresh(again = true) }
            // Fuori da "Continua a guardare": per Jellyfin non è più iniziato.
            "forgetPosition" -> {
                resume = resume.filter { it.key != key && it.show?.let { s -> "e:" + positions.lastEpisode(s.item.seriesId)?.first } != key }
                write(failed) { call("DELETE", "/UserPlayedItems/${guid(key)}", user) }
                refresh(again = true)
            }
        }
    }

    /** Quello che Jellyfin sa in riproduzione qui: lo mostra ai suoi utenti e ne tiene la posizione. */
    private class Now(val key: String, val session: String?, var ms: Long) { var duration = 0L; var over = false; var converted = false }
    private var now: Now? = null

    private fun report(event: String, n: Now, paused: Boolean = false) {
        val at = if (event == "/Stopped" && n.over && n.duration > 0) n.duration else n.ms
        val body = JSONObject().put("ItemId", guid(n.key)).put("PositionTicks", at * 10_000).put("CanSeek", true).put("IsPaused", paused)
            .put("PlayMethod", if (n.converted) "Transcode" else "DirectPlay").put("PlaySessionId", n.session ?: JSONObject.NULL)
        write { call("POST", "/Sessions/Playing$event", emptyMap(), body) }
    }

    fun started(key: String, session: String?, ms: Long) { now = Now(key, session, ms).also { report("", it) } }

    fun progressed(key: String, ms: Long, duration: Long, paused: Boolean, converted: Boolean) {
        // Finché il video non è pronto la posizione è zero: cancellerebbe quella da cui si riprende.
        val n = now?.takeIf { it.key == key && duration > 0 } ?: return
        n.ms = ms; n.duration = duration; n.converted = converted
        report("/Progress", n, paused)
    }

    fun stopped() {
        val n = now ?: return
        now = null
        report("/Stopped", n)
        refresh(again = true)
    }

    private companion object {
        const val PAGE = 200
        const val PREFS = "/DisplayPreferences/dvision"
        const val TYPES = "Movie,Series,Video,MusicVideo"
        /** Le librerie con dei video; senza tipo sono quelle miste. */
        val VIDEO = setOf(null, "mixed", "movies", "tvshows", "homevideos", "musicvideos")
        val CARD = mapOf<String, Any>(
            "fields" to "Overview,Genres,DateCreated,DateLastMediaAdded", "enableImageTypes" to "Primary,Backdrop,Logo,Thumb", "imageTypeLimit" to 1, "enableTotalRecordCount" to false,
        )

        /** La conversione da chiedere se il file non si legge qui: la capiscono tutti i dispositivi. Non parte finché non serve. */
        const val CONVERT = """{"EnableDirectPlay":false,"EnableDirectStream":false,"MaxStreamingBitrate":20000000,"DeviceProfile":{"MaxStreamingBitrate":20000000,"DirectPlayProfiles":[],
            "TranscodingProfiles":[{"Type":"Video","Context":"Streaming","Protocol":"hls","Container":"ts","VideoCodec":"h264","AudioCodec":"aac","MaxAudioChannels":"6"}],
            "CodecProfiles":[{"Type":"Video","Codec":"h264","Conditions":[{"Condition":"LessThanEqual","Property":"Width","Value":"1920","IsRequired":false},
            {"Condition":"LessThanEqual","Property":"VideoBitDepth","Value":"8","IsRequired":false},{"Condition":"EqualsAny","Property":"VideoProfile","Value":"high|main|baseline|constrained baseline","IsRequired":false}]}],
            "SubtitleProfiles":[{"Format":"vtt","Method":"External"}]}}"""

        private fun iso() = SimpleDateFormat("yyyy-MM-dd'T'HH:mm:ss", Locale.ROOT).apply { timeZone = TimeZone.getTimeZone("UTC") }
        fun isoDate(ms: Long): String = iso().format(Date(ms)) + "Z"
        /** Da "2024-05-01T20:15:00.1234567Z" a millisecondi; 0 se manca. */
        fun millis(date: String?): Long = try { if (date == null) 0 else iso().parse(date.take(19))?.time ?: 0 } catch (_: java.text.ParseException) { 0 }
    }
}
