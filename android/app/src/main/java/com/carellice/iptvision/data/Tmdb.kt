package com.carellice.iptvision.data

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withContext
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.Request
import org.json.JSONObject
import java.io.IOException

/** Un titolo del catalogo, o di Jellyfin, con la sua scheda TMDB, se trovata. */
class Title(val movie: Entry<Movie>?, val show: Entry<Series>?, val tmdb: Tmdb.Card?) {
    val isMovie get() = movie != null
    val key: String get() = movie?.item?.key ?: show!!.item.key
    val name: String get() = movie?.item?.name ?: show!!.item.name
    val year: String? get() = movie?.item?.year ?: show?.item?.year
    val initials: String get() = movie?.item?.initials ?: show!!.item.initials
    /** La locandina della lista, se c'è: vince su quella di TMDB, che cercando per nome a volte prende il titolo sbagliato. */
    val poster: String? get() = (movie?.item?.poster ?: show?.item?.cover)?.takeIf { it.isNotBlank() }
    val kind get() = if (isMovie) Tmdb.Kind.Movie else Tmdb.Kind.Tv
}

/**
 * TMDB (themoviedb.org): copertine, tendenze e generi per la schermata "Film e serie".
 * Il catalogo resta quello del provider: TMDB sceglie e veste solo i titoli che ci sono.
 * Stessa logica di PWA/web/src/lib/tmdb.ts.
 */
object Tmdb {
    enum class Kind { Movie, Tv }

    data class Card(
        val id: Int, val kind: Kind, val title: String, val year: String?, val overview: String,
        val poster: String?, val backdrop: String?, val vote: Double, val keys: List<String>,
        /** Già qui per i titoli di Jellyfin, che hanno le loro immagini: a TMDB non si chiede niente. */
        val art: Art? = null,
    )

    /** Una classifica, oppure una collezione ([saga]), che ha anche una sua locandina, una scena e una trama. */
    data class Row(
        val id: String, val title: String, val items: List<Card>, val top: Boolean = false,
        val poster: String? = null, val backdrop: String? = null, val overview: String = "",
    ) {
        val saga get() = id.startsWith(SAGA)
    }

    const val SAGA = "saga:"
    /** L'elenco di tutte le collezioni; una aperta da lì è "sagas/" e il suo codice, e Indietro torna all'elenco. */
    const val SAGAS = "sagas"
    fun isSaga(open: String?) = open != null && (open.startsWith(SAGA) || open.startsWith(SAGAS))
    /** Davanti al codice di una collezione aperta dalla ricerca coi titoli di Jellyfin. */
    const val SAGA_JELLYFIN = "${SAGA}jellyfin/"

    class TmdbException(message: String) : IOException(message)

    // shortcut: risposte tenute solo in memoria (a ogni avvio ~60 richieste), usare un file se TMDB inizia a limitare.
    private val cache = HashMap<String, JSONObject>()
    // Al massimo 6 richieste insieme: la schermata ne chiede ~60 e TMDB risponde 429 alle raffiche.
    private val slots = Semaphore(6)

    fun clearCache() = synchronized(cache) { cache.clear() }

    /** [keep] falso per le risposte che si leggono una volta sola: non restano in memoria. */
    private suspend fun get(key: String, path: String, params: Map<String, Any> = emptyMap(), keep: Boolean = true): JSONObject {
        // I token v4 sono JWT ("eyJ..."), le chiavi v3 sono 32 caratteri esadecimali.
        val bearer = key.startsWith("eyJ")
        val url = "https://api.themoviedb.org/3/$path".toHttpUrl().newBuilder().apply {
            addQueryParameter("language", "it-IT")
            params.forEach { (k, v) -> addQueryParameter(k, v.toString()) }
            if (!bearer) addQueryParameter("api_key", key)
        }.build()
        val id = url.toString()
        synchronized(cache) { cache[id] }?.let { return it }
        val req = Request.Builder().url(url).apply { if (bearer) header("Authorization", "Bearer $key") }.build()
        val json = slots.withPermit { fetch(req) }
        if (keep) synchronized(cache) { cache[id] = json }
        return json
    }

    private suspend fun fetch(req: Request, tries: Int = 3): JSONObject {
        val (code, retry, body) = withContext(Dispatchers.IO) {
            try {
                XtreamClient.http.newCall(req).execute().use { Triple(it.code, it.header("Retry-After"), if (it.isSuccessful) it.body!!.string() else null) }
            } catch (e: IOException) { throw TmdbException("TMDB non raggiungibile.") }
        }
        // Troppe richieste insieme: si aspetta quanto dice TMDB (o un secondo) e si riprova.
        if (code == 429 && tries > 0) { delay((retry?.toLongOrNull() ?: 1) * 1000); return fetch(req, tries - 1) }
        if (code == 401) throw TmdbException("Chiave TMDB non valida.")
        if (body == null) throw TmdbException("TMDB: errore $code")
        return try { JSONObject(body) } catch (e: org.json.JSONException) { throw TmdbException("TMDB: risposta non valida") }
    }

    /** Lancia l'eccezione col motivo se la chiave non funziona. */
    suspend fun check(key: String) { get(key.trim(), "configuration") }

    /** Le immagini di Jellyfin hanno già il loro indirizzo: gli si dice solo quanto grandi. */
    fun img(path: String?, size: String = "w342"): String? =
        path?.let { if (it.startsWith("http")) "$it&maxWidth=${size.drop(1)}" else "https://image.tmdb.org/t/p/$size$it" }

    private val years = Regex("""\b(19|20)\d\d\b""")

    /** Lo stesso titolo, qualunque cosa abbia aggiunto il pannello: prefisso di lingua, sigle di qualità, anno. */
    fun matchKey(name: String) = TextHelpers.variantKey(name).replace(years, " ").replace(Regex("\\s+"), " ").trim()

    private fun card(o: JSONObject, kind: Kind?): Card? {
        val k = kind ?: when (o.optString("media_type")) { "movie" -> Kind.Movie; "tv" -> Kind.Tv; else -> return null }
        val title = o.optString("title").ifEmpty { o.optString("name") }
        val original = o.optString("original_title").ifEmpty { o.optString("original_name") }
        val date = o.optString("release_date").ifEmpty { o.optString("first_air_date") }
        fun str(n: String) = if (o.isNull(n)) null else o.optString(n).ifEmpty { null }
        return Card(
            o.getInt("id"), k, title, date.take(4).ifEmpty { null }, o.optString("overview"),
            str("poster_path"), str("backdrop_path"), o.optDouble("vote_average", 0.0),
            listOf(matchKey(title), matchKey(original)).filter { it.isNotEmpty() }.distinct(),
        )
    }

    private fun objects(o: JSONObject, name: String) = o.optJSONArray(name)?.let { a -> List(a.length()) { a.getJSONObject(it) } }.orEmpty()

    private fun cards(o: JSONObject, kind: Kind?): List<Card> = objects(o, "results").mapNotNull { card(it, kind) }

    // ---------- Il catalogo del provider, ritrovabile per titolo ----------

    class Index(val movies: Map<String, Entry<Movie>>, val series: Map<String, Entry<Series>>)

    fun index(movies: List<Movie>, series: List<Series>): Index {
        fun <T> byKey(entries: List<Entry<T>>, name: (T) -> String): Map<String, Entry<T>> {
            val m = HashMap<String, Entry<T>>()
            for (e in entries) { val k = matchKey(name(e.item)); if (k.isNotEmpty() && k !in m) m[k] = e }
            return m
        }
        return Index(byKey(groupVariants(movies) { it.variantKey }) { it.name }, byKey(groupVariants(series) { it.variantKey }) { it.name })
    }

    /** I remake hanno lo stesso titolo: gli anni devono coincidere (±1) quando ci sono entrambi. */
    private fun yearsClose(a: String?, b: String?): Boolean {
        val x = a?.take(4)?.toIntOrNull() ?: return true
        val y = b?.toIntOrNull() ?: return true
        return kotlin.math.abs(x - y) <= 1
    }

    /** Il titolo del catalogo per la scheda TMDB: Entry<Movie> o Entry<Series>, oppure null. */
    fun find(c: Card, index: Index): Entry<*>? {
        for (k in c.keys) {
            if (c.kind == Kind.Movie) index.movies[k]?.let { if (yearsClose(it.item.year, c.year)) return it }
            else index.series[k]?.let { if (yearsClose(it.item.year, c.year)) return it }
        }
        return null
    }

    // ---------- Le righe della schermata ----------

    private data class Source(val kind: Kind, val path: String, val params: Map<String, Any> = emptyMap())

    private fun pages(s: Source, n: Int) = (1..n).map { s.copy(params = s.params + ("page" to it)) }

    private fun discover(kind: Kind, genre: Int) = Source(kind, "discover/${if (kind == Kind.Movie) "movie" else "tv"}",
        mapOf("with_genres" to genre, "sort_by" to "popularity.desc", "vote_count.gte" to if (kind == Kind.Movie) 150 else 60))

    /** Titolo, genere dei film, genere delle serie (TMDB ha due elenchi di generi diversi). */
    private val genres = listOf<Triple<String, Int?, Int?>>(
        Triple("Azione e avventura", 28, 10759), Triple("Commedie", 35, 35), Triple("Fantascienza e fantasy", 878, 10765),
        Triple("Crime", 80, 80), Triple("Thriller e mistero", 53, 9648), Triple("Drammi", 18, 18), Triple("Animazione", 16, 16),
        Triple("Horror", 27, null), Triple("Romantici", 10749, null), Triple("Per tutta la famiglia", 10751, 10751), Triple("Documentari", 99, 99),
    )

    private data class Def(val id: String, val title: String, val sources: List<Source>, val top: Boolean = false)

    private val defs = listOf(
        Def("top", "Top 10 di oggi", pages(Source(Kind.Movie, "trending/all/day"), 3), top = true),
        Def("trend", "Di tendenza questa settimana", pages(Source(Kind.Movie, "trending/all/week"), 3)),
        Def("popm", "Film popolari", pages(Source(Kind.Movie, "movie/popular"), 3)),
        Def("popt", "Serie TV popolari", pages(Source(Kind.Tv, "tv/popular"), 3)),
        Def("best", "I più acclamati", pages(Source(Kind.Movie, "movie/top_rated"), 3) + pages(Source(Kind.Tv, "tv/top_rated"), 3)),
    ) + genres.map { (title, m, t) ->
        Def("g:$title", title, (m?.let { pages(discover(Kind.Movie, it), 2) } ?: emptyList()) + (t?.let { pages(discover(Kind.Tv, it), 2) } ?: emptyList()))
    }

    /** Film e serie affiancati: il primo dell'una, il primo dell'altra e così via. */
    private fun <T> interleave(a: List<T>, b: List<T>): List<T> = buildList {
        for (i in 0 until maxOf(a.size, b.size)) { if (i < a.size) add(a[i]); if (i < b.size) add(b[i]) }
    }

    suspend fun loadRows(key: String): List<Row> = coroutineScope {
        defs.map { d ->
            async {
                val answers = d.sources.map { s ->
                    async {
                        // trending/all mescola i due: il tipo arriva con ogni risultato.
                        try { cards(get(key, s.path, s.params), if (s.path.startsWith("trending")) null else s.kind) } catch (e: CancellationException) { throw e } catch (e: Exception) { emptyList() }
                    }
                }.awaitAll()
                val trending = d.sources.any { it.path.startsWith("trending") }
                val items = if (trending) answers.flatten()
                else interleave(answers.filterIndexed { i, _ -> d.sources[i].kind == Kind.Movie }.flatten(), answers.filterIndexed { i, _ -> d.sources[i].kind == Kind.Tv }.flatten())
                Row(d.id, d.title, items, d.top)
            }
        }.awaitAll()
    }

    // ---------- Collezioni: saghe, universi e studi ----------

    /** Quelle che per TMDB non sono una collezione, ma una parola chiave (con film e serie) o gli studi che le hanno fatte. */
    private val worlds = listOf(
        "Marvel Cinematic Universe" to ("with_keywords" to "180547"),
        "Universo DC" to ("with_keywords" to "229266|312528"),
        "Classici Disney" to ("with_companies" to "3166|171656|6125"),
        "Pixar" to ("with_companies" to "3"),
        "DreamWorks Animation" to ("with_companies" to "521"),
    )

    /** I film da cui si risale alle collezioni, che TMDB non elenca: i seguiti più votati e quelli del momento, e i film italiani. */
    private val seeds = run {
        fun films(pages: Int, vararg params: Pair<String, Any>) = pages(Source(Kind.Movie, "discover/movie", mapOf(*params)), pages)
        // 9663 è la parola chiave "sequel".
        films(25, "with_keywords" to 9663, "sort_by" to "vote_count.desc") +
            films(3, "with_keywords" to 9663, "sort_by" to "popularity.desc", "vote_count.gte" to 50) +
            films(20, "with_original_language" to "it", "sort_by" to "vote_count.desc")
    }

    /** "Harry Potter - Collezione" si chiama Harry Potter. */
    fun sagaName(name: String) = name.replace(Regex("""\s*[-–:]?\s*\b(collezione|collection)$""", RegexOption.IGNORE_CASE), "").ifBlank { name }

    private val sagaWord = Regex("""\b(collezion[ei]|saga)( di)?\b""")

    /**
     * Le collezioni che rispondono alla ricerca, per nome o per iniziali ("mcu"). "Saga di Harry Potter" cerca Harry Potter, "collezioni" le dà tutte;
     * se no al massimo 12: stanno prima dei film e delle serie.
     */
    fun <T> searchSagas(all: List<T>, q: String, title: (T) -> String): List<T> {
        val asked = TextHelpers.normalize(q)
        if (asked.length < 2) return emptyList()
        val words = asked.replace(sagaWord, " ").split(' ').filter { it.isNotEmpty() }
        if (words.isEmpty()) return all
        return all.filter { s ->
            val name = TextHelpers.normalize(title(s))
            val key = name + " " + name.split(' ').joinToString("") { it.take(1) }
            words.all { it in key }
        }.take(12)
    }

    /** Dal primo uscito; quelli ancora senza data in fondo. */
    private fun inOrder(films: List<Pair<JSONObject, Kind>>) =
        films.sortedBy { (o, _) -> o.optString("release_date").ifEmpty { o.optString("first_air_date") }.ifEmpty { "null" } }.mapNotNull { (o, k) -> card(o, k) }

    /**
     * Le collezioni di TMDB, le più conosciute per prime, con tutti i loro titoli; false se qualche risposta è mancata.
     * shortcut: circa 800 richieste, una volta a settimana; una saga che non ha seguiti tra i più votati non c'è, aggiungere pagine a [seeds] se ne mancano.
     */
    suspend fun loadSagas(key: String): Pair<List<Row>, Boolean> = coroutineScope {
        var missed = false
        suspend fun ask(path: String, params: Map<String, Any> = emptyMap()): JSONObject? =
            try { get(key, path, params, keep = false) } catch (e: CancellationException) { throw e } catch (_: Exception) { missed = true; null }
        suspend fun all(sources: List<Source>) = sources.map { s -> async { ask(s.path, s.params)?.let { o -> objects(o, "results").map { it to s.kind } }.orEmpty() } }.awaitAll().flatten()

        val made = worlds.map { (name, filter) ->
            val studio = filter.first == "with_companies"
            val films = mapOf(filter, "sort_by" to "vote_count.desc", "with_runtime.gte" to 40) + if (studio) mapOf("with_genres" to 16) else emptyMap()
            val series = if (studio) emptyList() else pages(Source(Kind.Tv, "discover/tv", mapOf(filter, "sort_by" to "vote_count.desc")), 2)
            Row(SAGA + name, name, inOrder(all(pages(Source(Kind.Movie, "discover/movie", films), 4) + series).distinctBy { (o, k) -> k to o.getInt("id") }))
        }
        val queue = ArrayDeque(all(seeds).map { it.first.getInt("id") }.distinct())
        val known = HashSet<Int>()
        val found = LinkedHashMap<Int, Row>()
        // Quattro alla volta, così le locandine delle pagine non aspettano; i film delle collezioni già trovate non si chiedono.
        while (queue.isNotEmpty()) {
            val some = ArrayList<Int>()
            while (some.size < 4 && queue.isNotEmpty()) queue.removeFirst().let { if (it !in known) some += it }
            val ids = some.map { async { ask("movie/$it")?.optJSONObject("belongs_to_collection")?.getInt("id") } }.awaitAll().filterNotNull().distinct().filter { it !in found }
            ids.map { async { ask("collection/$it") } }.awaitAll().filterNotNull().forEach { o ->
                val parts = objects(o, "parts")
                parts.mapTo(known) { it.getInt("id") }
                fun str(n: String) = if (o.isNull(n)) null else o.optString(n).ifEmpty { null }
                found[o.getInt("id")] = Row("$SAGA${o.getInt("id")}", sagaName(o.optString("name")), inOrder(parts.map { it to Kind.Movie }), false, str("poster_path"), str("backdrop_path"), str("overview").orEmpty())
            }
        }
        (made + found.values).filter { it.items.size > 1 } to !missed
    }

    /** Righe salvate in [json] se sono di [day] e della stessa chiave; altrimenti null. */
    fun rowsFromJson(json: String, key: String, day: String): List<Row>? {
        val o = JSONObject(json)
        if (o.optString("day") != day || o.optInt("key") != key.hashCode()) return null
        val rs = o.getJSONArray("rows")
        return (0 until rs.length()).map { i ->
            val r = rs.getJSONObject(i)
            val cs = r.getJSONArray("items")
            Row(r.getString("id"), r.getString("title"), (0 until cs.length()).map { j ->
                val c = cs.getJSONObject(j)
                val ks = c.getJSONArray("keys")
                Card(
                    c.getInt("id"), Kind.valueOf(c.getString("kind")), c.getString("title"), c.optString("year").ifEmpty { null },
                    c.optString("overview"), c.optString("poster").ifEmpty { null }, c.optString("backdrop").ifEmpty { null },
                    c.optDouble("vote", 0.0), (0 until ks.length()).map { ks.getString(it) },
                )
            }, r.optBoolean("top"), r.optString("poster").ifEmpty { null }, r.optString("backdrop").ifEmpty { null }, r.optString("overview"))
        }
    }

    fun rowsToJson(rows: List<Row>, key: String, day: String): String = JSONObject()
        .put("day", day).put("key", key.hashCode())
        .put("rows", org.json.JSONArray(rows.map { r ->
            JSONObject().put("id", r.id).put("title", r.title).put("top", r.top).put("poster", r.poster ?: "").put("backdrop", r.backdrop ?: "").put("overview", r.overview).put("items", org.json.JSONArray(r.items.map { c ->
                JSONObject().put("id", c.id).put("kind", c.kind.name).put("title", c.title).put("year", c.year ?: "")
                    .put("overview", c.overview).put("poster", c.poster ?: "").put("backdrop", c.backdrop ?: "")
                    .put("vote", c.vote).put("keys", org.json.JSONArray(c.keys))
            }))
        })).toString()

    /** Per la grande scheda in cima alle pagine: locandina senza scritte, logo del titolo e generi. */
    data class Art(val bare: String?, val logo: String?, val genres: List<String>)

    suspend fun art(key: String, c: Card): Art? = try {
        val o = get(key, "${if (c.kind == Kind.Movie) "movie" else "tv"}/${c.id}", mapOf("append_to_response" to "images", "include_image_language" to "it,en,null"))
        fun all(o: JSONObject?, n: String) = o?.let { objects(it, n) }.orEmpty()
        val images = o.optJSONObject("images")
        val logos = all(images, "logos").filter { !it.optString("file_path").endsWith(".svg") }
        Art(
            all(images, "posters").firstOrNull { it.isNull("iso_639_1") }?.optString("file_path"),
            (logos.firstOrNull { it.optString("iso_639_1") == "it" } ?: logos.firstOrNull { it.optString("iso_639_1") == "en" })?.optString("file_path"),
            all(o, "genres").map { it.optString("name") },
        )
    } catch (e: CancellationException) { throw e } catch (e: Exception) { null }

    /** La scheda TMDB di un titolo del catalogo (continua a guardare, schede di dettaglio). */
    suspend fun lookup(key: String, kind: Kind, name: String, year: String?): Card? {
        val query = matchKey(name)
        if (query.isEmpty() || key.isEmpty()) return null
        return try {
            val list = cards(get(key, "search/${if (kind == Kind.Movie) "movie" else "tv"}", mapOf("query" to query)), kind).filter { query in it.keys }
            list.firstOrNull { year != null && it.year == year.take(4) } ?: list.firstOrNull()
        } catch (e: CancellationException) { throw e } catch (e: Exception) { null }
    }
}
