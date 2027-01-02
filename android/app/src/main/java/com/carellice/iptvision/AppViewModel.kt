package com.carellice.iptvision

import android.app.Application
import android.app.UiModeManager
import android.content.Context
import android.content.res.Configuration
import android.content.pm.PackageManager
import android.net.Uri
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.carellice.iptvision.data.Category
import com.carellice.iptvision.data.Channel
import com.carellice.iptvision.data.Downloads
import com.carellice.iptvision.data.EpgService
import com.carellice.iptvision.data.Entry
import com.carellice.iptvision.data.groupChannels
import com.carellice.iptvision.data.joinedCategories
import com.carellice.iptvision.data.groupVariants
import com.carellice.iptvision.data.Episode
import com.carellice.iptvision.data.Jellyfin
import com.carellice.iptvision.data.JellyfinAccount
import com.carellice.iptvision.data.JellyfinApi
import com.carellice.iptvision.data.JellyfinException
import com.carellice.iptvision.data.isJellyfin
import com.carellice.iptvision.data.Log
import com.carellice.iptvision.data.Movie
import com.carellice.iptvision.data.Playlist
import com.carellice.iptvision.data.PositionStore
import com.carellice.iptvision.data.AvatarGroup
import com.carellice.iptvision.data.Profile
import com.carellice.iptvision.data.Profiles
import com.carellice.iptvision.data.SavedList
import com.carellice.iptvision.data.Quiz
import com.carellice.iptvision.data.Series
import com.carellice.iptvision.data.SeriesInfo
import com.carellice.iptvision.data.ServerApi
import com.carellice.iptvision.data.ServerException
import com.carellice.iptvision.data.ServerLogin
import com.carellice.iptvision.data.Settings
import com.carellice.iptvision.data.SetupSender
import com.carellice.iptvision.data.applySetupOptions
import com.carellice.iptvision.data.setupLists
import com.carellice.iptvision.data.toSetup
import com.carellice.iptvision.data.SpeedTest
import com.carellice.iptvision.data.TextHelpers
import com.carellice.iptvision.data.Tmdb
import com.carellice.iptvision.data.UpdateInfo
import com.carellice.iptvision.data.UpdateService
import com.carellice.iptvision.data.VodInfo
import com.carellice.iptvision.data.VpnGate
import com.carellice.iptvision.data.XtreamAccount
import com.carellice.iptvision.data.XtreamClient
import com.carellice.iptvision.data.XtreamException
import com.carellice.iptvision.data.Seen
import com.carellice.iptvision.data.Title
import com.carellice.iptvision.player.PlayerController
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.withTimeoutOrNull
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.File

enum class Section(val title: String) { Live("TV in diretta"), Movies("Film"), Series("Serie TV"), Discover("Film e serie"), Categories("Categorie"), Seen("Visti"), MyList("La mia lista"), Jellyfin("Jellyfin"), Search("Cerca"), Downloads("Download"), Settings("Impostazioni") }

enum class ListSort(val label: String) {
    Default("Predefinito"), Number("Numero"), NameAsc("Nome (A-Z)"), NameDesc("Nome (Z-A)"),
    Recent("Aggiunti di recente"), Year("Anno (più recenti)"), Rating("Voto");

    companion object {
        fun optionsFor(section: Section) = when (section) {
            Section.Live -> listOf(Default, Number, NameAsc, NameDesc)
            Section.Movies, Section.Jellyfin -> listOf(Default, Recent, NameAsc, NameDesc, Year, Rating)
            else -> listOf(Default, NameAsc, NameDesc, Year, Rating)
        }
    }
}

enum class SearchScope(val label: String) { All("Tutto"), Channels("Canali"), Movies("Film"), Series("Serie"), /** Solo sulla TV: il telefono cerca nella pagina "Visti". */ Seen("Visti") }

sealed interface Screen {
    data object Login : Screen
    data object Home : Screen
    data class MovieDetail(val movie: Movie) : Screen
    data class SeriesDetail(val series: Series) : Screen
    /** Solo telefono: la scheda di un canale con la sua guida. */
    data class ChannelDetail(val channel: Channel, val playlist: List<Channel>) : Screen
    data object Player : Screen
}

sealed interface Playing {
    data class Live(val channel: Channel, val playlist: List<Channel>) : Playing
    data class Film(val movie: Movie) : Playing
    data class Ep(val series: Series, val episode: Episode, val episodes: List<Episode>) : Playing

    val onJellyfin get() = (this as? Film)?.movie?.jellyfin != null || (this as? Ep)?.series?.jellyfin != null
}

data class Library<T>(val categories: List<Category>, val items: List<T>, val byCategory: Map<String?, List<T>>)

const val ALL_ID = "__all"
const val FAVORITES_ID = "__fav"
const val CONTINUE_ID = "__continue"
const val MYLIST_ID = "__mylist"
/** Una playlist di canali si sfoglia come una categoria: questo e il suo id. */
const val PLAYLIST_ID = "pl:"
/** Al posto di un qualityRank in [AppViewModel.chooseQuality]: la sceglie la velocità della connessione. */
const val AUTO_QUALITY = -1

/** Film e serie salvati da più di così si riscaricano, in sottofondo, quando si entra nell'app. */
private const val LIST_MAX_AGE = 3600_000L

class AppViewModel(app: Application) : AndroidViewModel(app) {
    private val ctx: Context get() = getApplication()
    private val cacheDir = File(app.filesDir, "cache").apply { mkdirs() }

    /** TV o box Android: interfaccia pensata per il telecomando e avvio diretto dell'ultimo canale. */
    val isTv: Boolean = run {
        val ui = app.getSystemService(Context.UI_MODE_SERVICE) as UiModeManager
        ui.currentModeType == Configuration.UI_MODE_TYPE_TELEVISION ||
            app.packageManager.hasSystemFeature(PackageManager.FEATURE_LEANBACK) ||
            !app.packageManager.hasSystemFeature(PackageManager.FEATURE_TOUCHSCREEN)
    }

    /** Telefono e tablet: pagine, schede e player come l'app di Netflix (ui/Phone*.kt). */
    val isTouch get() = !isTv

    /** La sezione da cui si parte e a cui torna Indietro. */
    private val homeSection get() = Section.Discover

    val settings = Settings(app, defaultAutoPlay = isTv)
    private val jellyfinPositions = PositionStore(null)
    val positions = PositionStore(File(app.filesDir, "positions.json"), jellyfinPositions)
    val epg = EpgService(cacheDir)
    val player = PlayerController(app)
    val downloads = Downloads.get(app)

    /** All'apertura il server di casa non ha risposto: finché non torna si possono guardare solo i download. */
    var serverDown by mutableStateOf(false); private set
    /** Il Jellyfin collegato, qui o sul server di casa: solo allora c'è la sua pagina. */
    var jellyfin by mutableStateOf<Jellyfin?>(null); private set
    // Qui in alto perché servono già a start(), chiamata da init.
    private var serverCheck: Job? = null
    private var foreground = true
    private var started = false
    /** La VPN è tornata mentre l'app era in sottofondo. */
    private var vpnBack = false

    /** Sezioni del menu: i download ci sono solo su telefoni e tablet; con la chiave TMDB film e serie sono una sezione sola. */
    val sections: List<Section>
        get() = Section.entries.filter {
            (it != Section.Downloads || !isTv) && (it != Section.Jellyfin || jellyfin != null) &&
                if (hasTmdb) it != Section.Movies && it != Section.Series else it != Section.Discover && it != Section.MyList
        }

    // ---------- TMDB ----------
    /** La chiave scelta da chi usa l'app, altrimenti quella integrata nella build. */
    var tmdbKey by mutableStateOf(settings.tmdbKey.ifEmpty { BuildConfig.TMDB_KEY }); private set
    /** C'è una chiave messa a mano (non quella integrata). */
    val ownTmdb get() = settings.tmdbKey.isNotEmpty()
    val builtinTmdb get() = BuildConfig.TMDB_KEY.isNotEmpty()
    val hasTmdb get() = tmdbKey.isNotEmpty()
    var tmdbRows by mutableStateOf<List<Tmdb.Row>?>(null); private set
    var tmdbError by mutableStateOf<String?>(null); private set
    private var tmdbJob: Job? = null

    /** Con il server di casa la chiave è dell'account: la ricevono tutti i dispositivi collegati. */
    fun setTmdb(key: String, fromServer: Boolean = false) {
        val own = key.trim()
        if (fromServer && own == settings.tmdbKey) return
        // Stessa chiave di adesso (per esempio quella integrata ricevuta dal server): niente da ricaricare,
        // altrimenti "Film e serie" ricaricava le righe e il titolo col focus spariva.
        if (fromServer && own.ifEmpty { BuildConfig.TMDB_KEY } == tmdbKey) { settings.tmdbKey = own; return }
        tmdbKey = own.ifEmpty { BuildConfig.TMDB_KEY }
        // Al server va solo la chiave messa a mano: quella integrata resta nell'app.
        if (!fromServer) queueServerOp(JSONObject().put("op", "tmdbKey").put("key", own), now = true)
        settings.tmdbKey = own
        Tmdb.clearCache()
        tmdbRows = null
        tmdbJob?.cancel(); tmdbJob = null
        discoverOpen = null
    }

    /** Le righe di TMDB, chieste una volta per chiave. */
    fun ensureTmdb() {
        ensureMovies(); ensureSeries()
        if (!hasTmdb || tmdbJob != null) return
        val key = tmdbKey
        tmdbError = null
        tmdbJob = viewModelScope.launch {
            launch { try { Tmdb.check(key) } catch (e: CancellationException) { throw e } catch (e: Exception) { tmdbError = e.message } }
            // Solo se TMDB ha risposto: righe vuote (rete assente) non devono restare per tutto il giorno.
            val day = java.text.SimpleDateFormat("yyyy-MM-dd", java.util.Locale.ROOT).format(java.util.Date())
            val rows = savedRows("tmdb_rows.json", key, day) { Tmdb.loadRows(key).let { l -> l to l.any { it.items.isNotEmpty() } } }
            tmdbRows = rows
            // Le collezioni arrivano dopo, a pagina già pronta, e cambiano di rado: una volta a settimana.
            val week = "settimana ${System.currentTimeMillis() / (7 * 86_400_000L)}"
            tmdbRows = rows + savedRows("tmdb_sagas.json", key, week) { Tmdb.loadSagas(key) }
        }
    }

    /** Le righe di TMDB salvate nel file, se sono di questo periodo ([day]); altrimenti si scaricano, e si salvano se ci sono tutte. */
    private suspend fun savedRows(name: String, key: String, day: String, load: suspend () -> Pair<List<Tmdb.Row>, Boolean>): List<Tmdb.Row> {
        val f = File(cacheDir, name)
        withContext(Dispatchers.IO) {
            try { if (f.exists()) Tmdb.rowsFromJson(f.readText(), key, day) else null } catch (e: Exception) { null }
        }?.let { return it }
        val (rows, whole) = load()
        if (whole) withContext(Dispatchers.IO) {
            try { f.writeText(Tmdb.rowsToJson(rows, key, day)) } catch (e: Exception) { Log.w("Righe TMDB non salvate", e) }
        }
        return rows
    }

    /** "Film e serie": la categoria aperta, "m:<id>" per i film e "s:<id>" per le serie; null = schermata principale. */
    var discoverOpen by mutableStateOf<String?>(null)

    var client: XtreamClient? = null; private set

    // ---------- Navigazione ----------
    val stack = mutableStateListOf<Screen>(if (settings.account != null) Screen.Home else Screen.Login)
    val screen: Screen get() = stack.last()
    private var sectionState by mutableStateOf(homeSection)
    /** Sezione aperta. */
    var section: Section
        get() = sectionState
        set(v) {
            if (v != sectionState) {
                enteredSection = v
                sectionVisit++
                if (v == Section.Movies || v == Section.Series || v == Section.Discover || v == Section.MyList || v == Section.Seen) refreshContinue()
                if (v == Section.Search && searchScope == SearchScope.Seen) searchScope = SearchScope.All
                if (v == Section.Search) searchOpen = null
                if (v == Section.Jellyfin) jellyfin?.refresh()
            }
            sectionState = v
        }
    /** Sezione appena aperta arrivando da un'altra pagina: la sua lista parte dall'inizio, non dal canale in onda. */
    var enteredSection: Section? = null
    private var sectionVisit by mutableIntStateOf(0)
    private var categoryVisit by mutableIntStateOf(0)
    /** La pagina a schermo, diversa a ogni apertura: una pagina nuova parte dall'alto, tornando da una categoria si ritrova il punto. */
    val pageKey: String get() = "$section:$sectionVisit" + (openCategory(section)?.let { ":$it:$categoryVisit" } ?: "")

    /** Dalla barra in basso: sempre la radice della sezione, dall'inizio. */
    fun openRoot(s: Section) {
        val inside = section == s && openCategory(s) != null && !categoryLocked(s)
        backToHome()
        if (!categoryLocked(s)) closeCategory(s)
        if (inside) sectionVisit++ else selectSection(s)
    }

    fun push(s: Screen) { stack.add(s) }

    /** Chiude le schermate di dettaglio e torna all'elenco principale. */
    fun backToHome() { while (stack.size > 1 && stack.last() != Screen.Player) stack.removeAt(stack.lastIndex) }

    /** Restituisce false se non c'è niente da chiudere (l'activity può uscire). */
    fun back(): Boolean {
        if (stack.size > 1) {
            val top = stack.removeAt(stack.lastIndex)
            if (top == Screen.Player) leavePlayer()
            // Da un titolo simile si torna alla scheda di prima: i suoi dati si rileggono.
            else when (val s = stack.last()) {
                is Screen.MovieDetail -> loadMovieInfo(s.movie)
                is Screen.SeriesDetail -> loadSeriesInfo(s.series)
                else -> {}
            }
            // Dal titolo aperto dai consigli si torna all'elenco dei consigli, non da capo.
            if (top === quizReturn) { quizReturn = null; quizOpen = true }
            return true
        }
        if (screen == Screen.Home && openCategory(section) != null && !categoryLocked(section)) { leaveCategory(section); return true }
        if (screen == Screen.Home && section != homeSection) {
            section = if (section == Section.Settings || section == Section.Downloads || section == Section.Seen) Section.MyList else homeSection
            return true
        }
        return false
    }

    /** C'è qualcosa da chiudere con Indietro prima di uscire dall'app. */
    val canGoBack: Boolean
        get() = stack.size > 1 ||
            (screen == Screen.Home && ((openCategory(section) != null && !categoryLocked(section)) || section != homeSection))

    // ---------- Stato ----------
    var status by mutableStateOf<String?>(null); private set
    var error by mutableStateOf<String?>(null)
    var loginBusy by mutableStateOf(false); private set
    var loginError by mutableStateOf<String?>(null)

    var live by mutableStateOf<Library<Channel>?>(null); private set
    var movies by mutableStateOf<Library<Movie>?>(null); private set
    var series by mutableStateOf<Library<Series>?>(null); private set
    var moviesLoading by mutableStateOf(false); private set
    var seriesLoading by mutableStateOf(false); private set
    /** Il primo download di film e serie: byte arrivati e totale (-1 se ignoto); null quando non si scarica. */
    var moviesProgress by mutableStateOf<Pair<Long, Long>?>(null); private set
    var seriesProgress by mutableStateOf<Pair<Long, Long>?>(null); private set
    /** File delle liste di film e serie che si aggiornano in sottofondo, senza che si veda: quella salvata resta a schermo. */
    private val updating = mutableSetOf<String>()
    /** Messaggio breve da mostrare una volta (es. "12 film nuovi"). */
    var notice by mutableStateOf<String?>(null)
    /** Liste da riscaricare anche se la copia salvata è recente ("Aggiorna"). */
    private val staleKinds = mutableSetOf<String>()

    var favorites by mutableStateOf(settings.favorites); private set
    // Prima si sceglie la categoria, poi si vede l'elenco: null = elenco delle categorie.
    private var liveOpen by mutableStateOf<String?>(null)
    private var moviesOpen by mutableStateOf<String?>(null)
    private var seriesOpen by mutableStateOf<String?>(null)

    /** Pagina "Categorie": cosa si sfoglia (film, serie o canali) e la categoria aperta, "m:<id>", "s:<id>" o "l:<id>". */
    var categoryKind by mutableStateOf(Section.Movies)
    private var categoriesOpen by mutableStateOf<String?>(null)
    /** Pagina di Jellyfin: la libreria o il genere aperto. */
    private var jellyfinOpen by mutableStateOf<String?>(null)
    /** Ricerca: la collezione aperta dai risultati, così Indietro torna lì. */
    private var searchOpen by mutableStateOf<String?>(null)

    /** Le categorie di film, serie o canali con almeno un contenuto. */
    fun categoriesOf(s: Section): List<CategoryHit> {
        val l: Library<*>? = when (s) { Section.Live -> live; Section.Movies -> movies; else -> series }
        return l?.categories.orEmpty().mapNotNull { c -> l?.byCategory?.get(c.id)?.size?.takeIf { it > 0 }?.let { CategoryHit(s, c.id, c.name, it) } }
    }

    /** Apre una categoria dalla pagina "Categorie": Indietro torna lì. */
    fun openFromCategories(s: Section, id: String) =
        openCategory(Section.Categories, when (s) { Section.Live -> "l:"; Section.Movies -> "m:"; else -> "s:" } + id)

    /** TV in diretta con l'elenco unico: su "Tutti" non c'è dove tornare. */
    fun categoryLocked(s: Section) = s == Section.Live && settings.singleChannelList && openCategory(s) == ALL_ID

    fun openCategory(s: Section): String? = when (s) {
        Section.Live -> liveOpen ?: if (settings.singleChannelList) ALL_ID else null
        Section.Movies -> moviesOpen
        Section.Series -> seriesOpen
        Section.Discover -> discoverOpen
        Section.Categories -> categoriesOpen
        Section.Jellyfin -> jellyfinOpen
        Section.Search -> searchOpen
        else -> null
    }

    fun openCategory(s: Section, id: String) {
        categoryVisit++
        when (s) {
            Section.Live -> { liveOpen = id; settings.lastCategoryId = id }
            Section.Movies -> moviesOpen = id
            Section.Series -> seriesOpen = id
            Section.Discover -> discoverOpen = id
            Section.Categories -> categoriesOpen = id
            Section.Jellyfin -> jellyfinOpen = id
            Section.Search -> searchOpen = id
            else -> {}
        }
    }

    /** Indietro: da una collezione aperta dall'elenco si torna all'elenco. */
    fun leaveCategory(s: Section) = if (openCategory(s)?.startsWith("${Tmdb.SAGAS}/") == true) openCategory(s, Tmdb.SAGAS) else closeCategory(s)

    fun closeCategory(s: Section) {
        when (s) {
            Section.Live -> liveOpen = null
            Section.Movies -> moviesOpen = null
            Section.Series -> seriesOpen = null
            Section.Discover -> discoverOpen = null
            Section.Categories -> categoriesOpen = null
            Section.Jellyfin -> jellyfinOpen = null
            Section.Search -> searchOpen = null
            else -> {}
        }
    }

    // ---------- Ordinamento, ricordato per sezione ----------
    private var sorts by mutableStateOf(Section.entries.associateWith { s ->
        settings.sort(s.name)?.let { v -> ListSort.entries.firstOrNull { it.name == v } } ?: ListSort.Default
    })

    fun sortOf(s: Section): ListSort = sorts[s] ?: ListSort.Default
    fun setSort(s: Section, value: ListSort) {
        sorts = sorts + (s to value)
        settings.setSort(s.name, value.name)
    }

    /** Titolo in più versioni (FHD, 4K…): si apre la qualità migliore, la versione da guardare si sceglie al Play. */
    fun openMovieEntry(e: Entry<Movie>) = openMovie(e.variants.maxBy { TextHelpers.qualityRank(it.name) })

    fun openSeriesEntry(e: Entry<Series>) = openSeries(e.variants.maxBy { TextHelpers.qualityRank(it.name) })

    /** Cambia quando la guida TV o le posizioni si aggiornano: le liste si ridisegnano. */
    var epgVersion by mutableIntStateOf(0); private set
    var positionsVersion by mutableIntStateOf(0); private set
    var settingsVersion by mutableIntStateOf(0); private set
    /** Cresce a ogni tocco nel menu sulla sezione già aperta: le liste tornano in cima. */
    var scrollTop by mutableIntStateOf(0); private set

    /** Dal menu: apre la sezione, oppure torna in cima se è già quella aperta. */
    fun selectSection(s: Section) {
        if (section == s && screen == Screen.Home) scrollTop++ else section = s
    }

    fun refreshUi() { settingsVersion++ }

    private var playingNow by mutableStateOf<Playing?>(null)
    var playing: Playing?
        get() = playingNow
        private set(v) {
            // Un titolo di Jellyfin che finisce, comunque succeda, si dice a Jellyfin.
            if (v !== playingNow) jellyfin?.stopped()
            playingNow = v
        }
    var playError by mutableStateOf<String?>(null)
    var vodInfo by mutableStateOf<VodInfo?>(null); private set
    var seriesInfo by mutableStateOf<SeriesInfo?>(null); private set
    var seriesInfoLoading by mutableStateOf(false); private set
    var nextEpisodeCountdown by mutableStateOf<Int?>(null); private set

    var searchQuery by mutableStateOf("")
        private set

    var update by mutableStateOf<UpdateInfo?>(null); private set
    var updateProgress by mutableStateOf<Float?>(null); private set
    var updateMessage by mutableStateOf<String?>(null); private set

    private var refreshJob: Job? = null
    private var countdownJob: Job? = null

    init {
        positions.onChange = { op -> queueServerOp(op) }
        jellyfinPositions.onChange = { op -> jellyfin?.onChange(op) { notice = it } }
        applyJellyfin()
        player.onEnded = { onPlaybackEnded() }
        player.onFailed = { playError = "Impossibile riprodurre il contenuto."; back() }
        VpnGate.onChange = ::vpnChanged
        start()
        viewModelScope.launch {
            // Avanzamento dei programmi in onda e salvataggio periodico delle posizioni.
            while (isActive) {
                delay(30_000)
                epgVersion++
                savePosition()
                // Server di casa: le modifiche fatte qui partono, quelle degli altri dispositivi arrivano.
                if (VpnGate.blocked) continue
                flushServerOps()
                syncContinue()
                pullJellyfin()
            }
        }
    }

    /** Apre la lista, il server di casa e i download all'avvio; con "Solo con VPN" e la VPN spenta aspetta [vpnChanged]. */
    private fun start() {
        if (VpnGate.blocked) return
        started = true
        settings.account?.let { openAccount(it, autoPlay = settings.autoPlayLastChannel) }
        checkServer(atStart = true)
        if (settings.autoCheckUpdates) checkUpdates(silent = true)
        // Download rimasti in coda o interrotti alla chiusura: ripartono.
        downloads.pump()
    }

    // ---------- Account ----------
    fun login(serverInput: String, user: String, pass: String, alias: String = "") {
        val (server, u, p) = XtreamClient.parseServerInput(serverInput)
        val username = user.trim().ifEmpty { u ?: "" }
        val password = pass.ifEmpty { p ?: "" }
        if (server.isEmpty() || username.isEmpty()) { loginError = "Inserisci server e nome utente, oppure il link M3U completo."; return }
        val account = XtreamAccount(server, username, password)
        loginBusy = true
        loginError = null
        val home = settings.homeServer
        viewModelScope.launch {
            if (home != null) {
                // Col server di casa la lista nuova va sul server, che la usa per tutti i dispositivi.
                try {
                    ServerApi.sendXtream(home, settings.password ?: "", account, alias.trim())
                    reloadFromServer(null)
                } catch (e: ServerException) {
                    loginError = e.message
                } finally {
                    loginBusy = false
                }
                return@launch
            }
            try {
                val info = XtreamClient(account).authenticate()
                settings.saveList(SavedList(alias.trim(), server, username, password, info.expiresAt))
                settings.server = server
                settings.username = username
                settings.password = password
                stack.clear(); stack.add(Screen.Home)
                section = homeSection
                openAccount(account, autoPlay = false)
            } catch (e: XtreamException) {
                loginError = e.message
            } catch (e: Exception) {
                loginError = "Impossibile contattare il server. Controlla la connessione."
            } finally {
                loginBusy = false
            }
        }
    }

    fun logout() {
        settings.homeServer?.let { url ->
            val token = settings.password ?: ""
            viewModelScope.launch { ServerApi.logout(url, token) }
            settings.restoreOwnAccount()
            profiles = emptyList()
        }
        player.stop()
        playing = null
        refreshJob?.cancel()
        settings.clearAccount()
        applyJellyfin()
        client = null
        live = null; movies = null; series = null
        stack.clear(); stack.add(Screen.Login)
    }

    /** Passa a un'altra lista salvata: liste, guida e lettore ripartono da quell'account. */
    fun useList(l: SavedList) {
        settings.homeServer?.let { url ->
            viewModelScope.launch {
                try { reloadFromServer(ServerApi.useList(url, settings.password ?: "", l.index)) } catch (e: ServerException) { serverError = e.message }
            }
            return
        }
        player.stop()
        playing = null
        settings.server = l.server
        settings.username = l.username
        settings.password = l.password
        settings.lastStreamId = null
        settings.lastCategoryId = null
        loginError = null
        reopen()
    }

    /** Le liste del server di casa, uguali su ogni dispositivo. */
    var serverLists by mutableStateOf<List<SavedList>>(emptyList()); private set

    fun loadServerLists() {
        val url = settings.homeServer ?: return
        viewModelScope.launch {
            try { serverLists = ServerApi.lists(url, settings.password ?: "") } catch (e: ServerException) { serverError = e.message }
        }
    }

    /** Col server di casa: liste e guida ripartono da zero, il gettone del server resta. */
    private fun reloadFromServer(state: JSONObject?) {
        player.stop()
        playing = null
        settings.lastStreamId = null
        settings.lastCategoryId = null
        cacheDir.listFiles()?.forEach { it.delete() }
        state?.let(::applyServerState)
        serverLists = emptyList()
        reopen()
    }

    fun removeList(l: SavedList) {
        settings.homeServer?.let { url ->
            // Senza lista in uso il server non avrebbe niente da mostrare a nessun dispositivo.
            if (l.active) { serverError = "Prima passa a un'altra lista."; return }
            viewModelScope.launch {
                try { ServerApi.removeList(url, settings.password ?: "", l.index) } catch (e: ServerException) { serverError = e.message }
                loadServerLists()
            }
            return
        }
        val active = settings.activeList?.isSame(l.server, l.username) == true
        settings.removeList(l)
        if (active) logout() else refreshUi()
    }

    /** Schermata di accesso sopra l'app, per una lista in più (Indietro torna a quella di prima). */
    fun addList() {
        loginError = null
        push(Screen.Login)
    }

    private fun openAccount(account: XtreamAccount, autoPlay: Boolean) {
        val c = XtreamClient(account)
        client = c
        refreshJob?.cancel()
        refreshJob = viewModelScope.launch {
            // Prima la lista salvata: l'app è pronta subito, anche se il server è lento.
            val cached = withContext(Dispatchers.IO) { loadLive(c.account.key) }
            if (cached != null) {
                live = cached
                if (autoPlay) autoPlayLast()
                launch { loadEpg(c, force = false) }
            }
            // Film e serie già scaricati: si leggono subito in sottofondo, così la sezione è pronta quando la apri.
            if (file("vod", c.account.key).exists()) ensureMovies()
            if (file("series", c.account.key).exists()) ensureSeries()
            status = if (cached == null) "Caricamento canali…" else null
            try {
                val info = c.authenticate()
                settings.activeList?.let { if (it.expiresAt != info.expiresAt) { settings.saveList(it.copy(expiresAt = info.expiresAt)); refreshUi() } }
                downloadList(c, "get_live_categories", "live_cats")
                downloadList(c, "get_live_streams", "live", 90)
                val fresh = withContext(Dispatchers.IO) { loadLive(c.account.key) }
                if (fresh != null) live = fresh
                if (cached == null) {
                    if (autoPlay) autoPlayLast()
                    loadEpg(c, force = false)
                }
                status = null
            } catch (e: CancellationException) {
                throw e
            } catch (e: XtreamException) {
                status = null
                if (cached == null || e.isAuthError) error = e.message
            } catch (e: Exception) {
                status = null
                Log.w("Aggiornamento canali fallito", e)
                if (cached == null) error = "Impossibile caricare i canali."
            }
        }
    }

    /** [announce]: chi ha premuto "Aggiorna" vuole sapere quanti titoli nuovi ci sono. */
    fun refreshAll(announce: Boolean = true) {
        val c = client ?: return
        // Film e serie: la lista salvata resta a schermo, quella nuova si scarica in sottofondo.
        val m = movies != null || section == Section.Movies || section == Section.Discover
        val s = series != null || section == Section.Series || section == Section.Discover
        jellyfin?.refresh(again = true, all = true)
        if (m) ensureMovies(refresh = true, announce)
        if (s) ensureSeries(refresh = true, announce)
        openAccount(c.account, autoPlay = false)
        viewModelScope.launch { loadEpg(c, force = true) }
    }

    // ---------- Ricarica completa ----------

    /** Ricarica completa in corso: passo ("Film · 12 MB") e avanzamento 0..1; null quando non c'è. */
    var reload by mutableStateOf<Pair<String, Float>?>(null); private set

    private class ReloadStep(val label: String, val action: String, val kind: String, val weight: Float)

    /**
     * Riscarica dalla playlist canali, film e serie, uno dopo l'altro, senza usare la cache: per quando
     * una sezione resta vuota (su Android TV a volte i film non arrivavano). Timeout lunghi: le liste grandi
     * su un televisore lento ci mettono più del solito.
     */
    fun reloadEverything() {
        val c = client ?: return
        if (reload != null) return
        refreshJob?.cancel()
        reload = "Preparazione…" to 0f
        val key = c.account.key
        val steps = listOf(
            ReloadStep("Categorie dei canali", "get_live_categories", "live_cats", 0.02f),
            ReloadStep("Canali", "get_live_streams", "live", 0.2f),
            ReloadStep("Categorie dei film", "get_vod_categories", "vod_cats", 0.02f),
            ReloadStep("Film", "get_vod_streams", "vod", 0.36f),
            ReloadStep("Categorie delle serie", "get_series_categories", "series_cats", 0.02f),
            ReloadStep("Serie TV", "get_series", "series", 0.36f),
        )
        refreshJob = viewModelScope.launch {
            try {
                var done = 0f
                for (s in steps) {
                    reload = s.label to done
                    downloadList(c, s.action, s.kind, 300) { read, total ->
                        reload = if (total > 0) s.label to done + s.weight * (read.toFloat() / total).coerceIn(0f, 1f)
                        else "${s.label} · ${read / 1_048_576} MB" to done
                    }
                    done += s.weight
                }
                reload = "Preparazione delle liste…" to done
                fun cats(kind: String) = file("${kind}_cats", key).takeIf { it.exists() }?.let(XtreamClient::parseCategories) ?: emptyList()
                val m = withContext(Dispatchers.IO) {
                    XtreamClient.compact(file("vod", key), XtreamClient.MOVIE_FIELDS)
                    library(cats("vod"), XtreamClient.parseMovies(file("vod", key)), Movie::categoryId)
                }
                val s = withContext(Dispatchers.IO) {
                    XtreamClient.compact(file("series", key), XtreamClient.SERIES_FIELDS)
                    library(cats("series"), XtreamClient.parseSeries(file("series", key)), Series::categoryId)
                }
                val l = withContext(Dispatchers.IO) { loadLive(key) }
                if (client !== c) return@launch
                staleKinds -= setOf("vod", "series")
                if (l != null) live = l
                movies = m
                series = s
                reload = "Fatto" to 1f
                notice = "Caricati ${l?.items?.size ?: 0} canali, ${m.items.size} film e ${s.items.size} serie"
                launch { loadEpg(c, force = true) }
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                Log.w("Ricarica completa fallita", e)
                error = (e as? XtreamException)?.message ?: "Ricarica non riuscita: controlla la connessione e riprova."
            } finally { reload = null }
        }
    }

    fun clearCache() {
        cacheDir.listFiles()?.forEach { it.delete() }
        refreshAll()
    }

    private fun file(kind: String, key: String) = File(cacheDir, "${kind}_$key.json")

    private suspend fun downloadList(c: XtreamClient, action: String, kind: String, timeoutSec: Long = 30, extra: String? = null, onProgress: ((Long, Long) -> Unit)? = null) =
        c.download(action, file(kind, c.account.key), timeoutSec, extra, onProgress)

    private fun <T> library(cats: List<Category>, items: List<T>, catOf: (T) -> String?): Library<T> {
        // "Nascondi XXX": via le categorie con XXX nel nome e tutto il loro contenuto, anche da Tutti e dalla ricerca.
        val hidden = if (settings.hideAdult) cats.filter { it.name.contains("xxx", ignoreCase = true) }.map { it.id }.toSet() else emptySet()
        val visible = if (hidden.isEmpty()) items else items.filter { catOf(it) !in hidden }
        val by = visible.groupBy(catOf)
        return Library(cats.filter { it.id !in hidden && by[it.id]?.isNotEmpty() == true }, visible, by)
    }

    fun setGroupQualities(value: Boolean) {
        settings.groupQualities = value
        setSingleChannelList(settings.singleChannelList)
    }

    fun setSingleChannelList(value: Boolean) {
        settings.singleChannelList = value
        liveOpen = null
        refreshUi()
        val c = client ?: return
        viewModelScope.launch { withContext(Dispatchers.IO) { loadLive(c.account.key) }?.let { live = it } }
    }

    fun setHideAdult(value: Boolean) {
        settings.hideAdult = value
        refreshUi()
        val c = client ?: return
        val hadMovies = movies != null
        val hadSeries = series != null
        movies = null; series = null
        liveOpen = null; moviesOpen = null; seriesOpen = null; discoverOpen = null
        viewModelScope.launch {
            withContext(Dispatchers.IO) { loadLive(c.account.key) }?.let { live = it }
            if (hadMovies || section == Section.Movies || section == Section.Discover) ensureMovies()
            if (hadSeries || section == Section.Series || section == Section.Discover) ensureSeries()
        }
    }

    private fun loadLive(key: String): Library<Channel>? {
        val f = file("live", key)
        if (!f.exists()) return null
        return try {
            val cats = file("live_cats", key).takeIf { it.exists() }?.let(XtreamClient::parseCategories) ?: emptyList()
            val all = XtreamClient.parseChannels(f)
            if (!settings.singleChannelList) return library(cats, groupChannels(all, settings.favorites, byQuality = settings.groupQualities), Channel::categoryId)
            // Elenco unico: le categorie restano intere, ogni canale sta in tutte quelle delle sue versioni.
            val raw = library(cats, all, Channel::categoryId)
            val items = groupChannels(raw.items, settings.favorites, true, settings.groupQualities)
            Library(raw.categories, items, joinedCategories(raw.byCategory, items))
        } catch (e: Exception) {
            Log.w("Cache canali illeggibile", e); null
        }
    }

    private suspend fun loadEpg(c: XtreamClient, force: Boolean) {
        val ids = live?.items?.mapNotNull { it.epgId }?.distinct() ?: return
        epg.load(c, ids, force)
        epgVersion++
    }

    fun ensureMovies(refresh: Boolean = false, announce: Boolean = false) {
        val c = client ?: return
        if ((movies != null && !refresh) || moviesLoading || reload != null) return
        if (refresh) staleKinds += "vod"
        moviesLoading = true
        viewModelScope.launch {
            try {
                movies = loadOrDownload(
                    c, "vod", "get_vod_categories", "get_vod_streams", XtreamClient::parseMovies, Movie::categoryId, XtreamClient.MOVIE_FIELDS,
                    onProgress = { moviesProgress = it },
                    onUpdated = { if (client === c) { if (announce) announceNew(movies, it, Movie::streamId, "film nuovo", "film nuovi"); movies = it } },
                )
            } catch (e: CancellationException) { throw e } catch (e: Exception) {
                error = (e as? XtreamException)?.message ?: "Impossibile caricare i film."
            } finally { moviesLoading = false; moviesProgress = null }
        }
    }

    fun ensureSeries(refresh: Boolean = false, announce: Boolean = false) {
        val c = client ?: return
        if ((series != null && !refresh) || seriesLoading || reload != null) return
        if (refresh) staleKinds += "series"
        seriesLoading = true
        viewModelScope.launch {
            try {
                series = loadOrDownload(
                    c, "series", "get_series_categories", "get_series", XtreamClient::parseSeries, Series::categoryId, XtreamClient.SERIES_FIELDS,
                    onProgress = { seriesProgress = it },
                    onUpdated = { if (client === c) { if (announce) announceNew(series, it, Series::seriesId, "serie nuova", "serie nuove"); series = it } },
                )
            } catch (e: CancellationException) { throw e } catch (e: Exception) {
                error = (e as? XtreamException)?.message ?: "Impossibile caricare le serie."
            } finally { seriesLoading = false; seriesProgress = null }
            syncContinue()
        }
    }

    /** Rientrando nell'app: le liste con più di un'ora si aggiornano dietro a quelle a schermo. */
    private fun refreshOldLists() {
        val key = client?.account?.key ?: return
        fun old(kind: String) = file(kind, key).let { it.name !in updating && System.currentTimeMillis() - it.lastModified() > LIST_MAX_AGE }
        if (movies != null && old("vod")) ensureMovies(refresh = true)
        if (series != null && old("series")) ensureSeries(refresh = true)
    }

    /** Dopo un aggiornamento in sottofondo: quanti titoli non c'erano prima, detto una volta. */
    private fun <T> announceNew(old: Library<T>?, new: Library<T>, id: (T) -> Int, one: String, many: String) {
        val seen = old?.items?.mapTo(HashSet(), id) ?: return
        val n = new.items.count { id(it) !in seen }
        if (n > 0) notice = if (n == 1) "1 $one" else "$n $many"
    }

    /**
     * Film e serie: dalla cache se ha meno di un'ora, altrimenti dal server. Una cache più vecchia si
     * mostra subito e si aggiorna in sottofondo, passando la lista nuova a [onUpdated]: si aspetta il
     * download, con [onProgress], solo la prima volta.
     */
    private suspend fun <T> loadOrDownload(
        c: XtreamClient, kind: String, catAction: String, action: String,
        parse: (File) -> List<T>, catOf: (T) -> String?, fields: Set<String>,
        onProgress: (Pair<Long, Long>) -> Unit, onUpdated: (Library<T>) -> Unit,
    ): Library<T> {
        val key = c.account.key
        val f = file(kind, key)
        val forced = staleKinds.remove(kind)
        // Una lista vuota salvata (il provider ha risposto "[]") vale come nessuna: si riscarica aspettando.
        if (f.exists() && XtreamClient.isEmptyList(f)) f.delete()
        val fresh = !forced && f.exists() && System.currentTimeMillis() - f.lastModified() < LIST_MAX_AGE
        suspend fun read() = withContext(Dispatchers.Default) {
            val cats = file("${kind}_cats", key).takeIf { it.exists() }?.let(XtreamClient::parseCategories) ?: emptyList()
            library(cats, parse(f), catOf)
        }
        suspend fun download(progress: Boolean) {
            // Col server di casa, in sottofondo si può aspettare che scarichi la lista nuova invece di avere la sua copia vecchia.
            val extra = if (!progress && settings.homeServer != null) "fresh=1" else null
            downloadList(c, catAction, "${kind}_cats", extra = extra)
            downloadList(c, action, kind, 60, extra, if (progress) { read, total -> onProgress(read to total) } else null)
            withContext(Dispatchers.IO) { XtreamClient.compact(file(kind, key), fields) }
        }
        if (!fresh && f.exists()) {
            val stale = try { read() } catch (e: CancellationException) { throw e } catch (e: Exception) { null }
            if (stale != null) {
                if (updating.add(f.name)) viewModelScope.launch {
                    try {
                        download(progress = false)
                        onUpdated(read())
                    } catch (e: CancellationException) { throw e } catch (e: Exception) {
                        Log.w("Aggiornamento $kind fallito, resta la cache", e)
                    } finally { updating -= f.name }
                }
                return stale
            }
            f.delete()
        }
        if (!f.exists()) download(progress = true)
        return try {
            read()
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            // Copia salvata illeggibile (download interrotto a metà): senza questo restava "recente" per 12 ore
            // e la sezione non si caricava più. Si cancella e si riscarica una volta.
            if (!fresh) throw e
            Log.w("Cache $kind illeggibile, la riscarico", e)
            f.delete()
            loadOrDownload(c, kind, catAction, action, parse, catOf, fields, onProgress, onUpdated)
        }
    }

    // ---------- Liste ----------
    fun channelsFor(categoryId: String): List<Channel> {
        val l = live ?: return emptyList()
        val list = when {
            categoryId == ALL_ID -> l.items
            categoryId == FAVORITES_ID -> l.items.filter { it.streamId in favorites }
            categoryId.startsWith(PLAYLIST_ID) -> channelsIn(positions.playlists().firstOrNull { PLAYLIST_ID + it.id == categoryId })
            else -> l.byCategory[categoryId] ?: emptyList()
        }
        val sorted = when (sortOf(Section.Live)) {
            ListSort.Number -> list.sortedBy { if (it.num <= 0) Int.MAX_VALUE else it.num }
            ListSort.NameAsc -> list.sortedBy { it.searchKey }
            ListSort.NameDesc -> list.sortedByDescending { it.searchKey }
            else -> list
        }
        // Elenco unico: i preferiti restano in cima, nell'ordine scelto.
        if (!settings.singleChannelList || categoryId != ALL_ID) return sorted
        val (pinned, rest) = sorted.partition { c -> c.streamId in favorites || c.alternates.any { it in favorites } }
        return pinned + rest
    }

    /** I canali di una playlist, nell'ordine in cui sono stati aggiunti. */
    private fun channelsIn(p: Playlist?): List<Channel> {
        if (p == null) return emptyList()
        return live?.items.orEmpty().mapNotNull { c -> channelKeys(c).mapNotNull(p.items::get).minOrNull()?.let { c to it } }.sortedBy { it.second }.map { it.first }
    }

    /** Le playlist di canali come categorie dei canali: id e nome. */
    fun channelPlaylists(): List<Pair<String, String>> = playlists().filter { it.hasChannels }.map { PLAYLIST_ID + it.id to it.name }

    /** Il nome di una categoria dei canali, dei preferiti o di una playlist. */
    fun channelListName(id: String): String = when (id) {
        FAVORITES_ID -> "Preferiti"
        ALL_ID -> "Tutti i canali"
        else -> channelPlaylists().firstOrNull { it.first == id }?.second ?: live?.categories?.firstOrNull { it.id == id }?.name ?: ""
    }

    private fun yearValue(y: String?) = y?.toIntOrNull() ?: 0

    /**
     * Le liste già ordinate e raggruppate: la lista e il contatore in alto le chiedevano entrambe, e
     * ognuna rifaceva il lavoro su migliaia di titoli. Chiave: libreria, categoria, ordine e, per
     * "Continua a guardare", le posizioni.
     */
    private val listMemo = object : LinkedHashMap<List<Any?>, List<Entry<*>>>(16, 0.75f, true) {
        override fun removeEldestEntry(eldest: MutableMap.MutableEntry<List<Any?>, List<Entry<*>>>?) = size > 12
    }

    @Suppress("UNCHECKED_CAST")
    private fun <T> memo(lib: Any, categoryId: String, sort: Any, build: () -> List<Entry<T>>): List<Entry<T>> {
        val key = listOf(System.identityHashCode(lib), (lib as Library<*>).items.size, categoryId, sort, if (categoryId == CONTINUE_ID || categoryId == MYLIST_ID) positionsVersion else 0)
        return listMemo.getOrPut(key, build) as List<Entry<T>>
    }

    fun moviesFor(categoryId: String): List<Entry<Movie>> {
        val l = movies ?: return emptyList()
        return memo(l, categoryId, sortOf(Section.Movies)) { buildMovies(l, categoryId) }
    }

    private fun buildMovies(l: Library<Movie>, categoryId: String): List<Entry<Movie>> {
        val list = when (categoryId) {
            ALL_ID -> l.items
            CONTINUE_ID -> l.items.filter { positions.resumeMs(it.key) > 0 }.sortedByDescending { positions.updatedAt(it.key) ?: 0 }
            MYLIST_ID -> inListOrder(l.items) { it.key }
            else -> l.byCategory[categoryId] ?: emptyList()
        }
        val sorted = when (sortOf(Section.Movies)) {
            ListSort.Recent -> list.sortedByDescending { it.added }
            ListSort.NameAsc -> list.sortedBy { it.searchKey }
            ListSort.NameDesc -> list.sortedByDescending { it.searchKey }
            ListSort.Year -> list.sortedWith(compareByDescending<Movie> { yearValue(it.year) }.thenBy { it.searchKey })
            ListSort.Rating -> list.sortedWith(compareByDescending<Movie> { it.rating }.thenBy { it.searchKey })
            else -> list
        }
        return groupVariants(sorted) { it.variantKey }
    }

    fun seriesFor(categoryId: String): List<Entry<Series>> {
        val l = series ?: return emptyList()
        return memo(l, categoryId, sortOf(Section.Series)) { buildSeries(l, categoryId) }
    }

    private fun buildSeries(l: Library<Series>, categoryId: String): List<Entry<Series>> {
        val list = when (categoryId) {
            ALL_ID -> l.items
            CONTINUE_ID -> startedSeries(l).let { started ->
                // Tutte le versioni dei titoli con un episodio da vedere: decide quella guardata per ultima.
                val open = started.distinctBy { it.variantKey }.filter(::toContinue).mapTo(HashSet()) { it.variantKey }
                started.filter { it.variantKey in open }
            }
            MYLIST_ID -> inListOrder(l.items) { it.key }
            else -> l.byCategory[categoryId] ?: emptyList()
        }
        val sorted = when (sortOf(Section.Series)) {
            ListSort.NameAsc -> list.sortedBy { it.searchKey }
            ListSort.NameDesc -> list.sortedByDescending { it.searchKey }
            ListSort.Year -> list.sortedWith(compareByDescending<Series> { yearValue(it.year) }.thenBy { it.searchKey })
            ListSort.Rating -> list.sortedWith(compareByDescending<Series> { it.rating }.thenBy { it.searchKey })
            else -> list
        }
        return groupVariants(sorted) { it.variantKey }
    }

    // ---------- Continua a guardare: le serie ----------

    /** Le serie iniziate, dall'ultima guardata. */
    private fun startedSeries(l: Library<Series>): List<Series> =
        l.items.mapNotNull { s -> positions.lastEpisode(s.seriesId)?.let { s to it.second } }.sortedByDescending { it.second }.map { it.first }

    /** Le serie senza più niente da vedere, dall'ultima finita: di ogni titolo decide la versione guardata per ultima. */
    private fun overSeries(l: Library<Series>): List<Series> = startedSeries(l).distinctBy { it.variantKey }.filterNot(::toContinue)

    /** "Visti": i film visti e le serie finite, in una qualsiasi versione, ognuno con quando. Quelli di Jellyfin stanno nella sua pagina. */
    fun seenTitles(): List<Seen<Title>> =
        groupVariants(movies?.items.orEmpty().filter { positions.isWatched(it.key) }) { it.variantKey }.map { e -> Seen(Title(e, null, null), e.item.searchKey, e.item.year, e.variants.maxOf { positions.watchedAt(it.key) }) } +
            series?.let(::overSeries).orEmpty().map { s -> Seen(Title(null, Entry(s, listOf(s)), null), s.searchKey, s.year, positions.lastEpisode(s.seriesId)?.second ?: 0) }

    /** La serie ha un episodio da vedere; finito l'ultimo uscito, aspetta il prossimo fuori da "Continua a guardare". */
    fun toContinue(s: Series): Boolean =
        if (s.jellyfin != null) jellyfin?.resume.orEmpty().any { it.key == s.key }
        else positions.lastEpisode(s.seriesId)?.let { !positions.isWatched("e:${it.first}") } ?: false

    /** "Continua a guardare" segue la serie in riproduzione: l'episodio in corso o, quando è finito, il successivo. */
    private fun followSeries(over: Boolean) {
        val p = playing as? Playing.Ep ?: return
        // Tra i soli episodi scaricati il successivo può mancare: lo trova checkNewEpisodes.
        val next = if (over && localUrl(p.episode.key) == null) nextEpisode() else null
        val ep = next ?: p.episode
        if (positions.lastEpisode(p.series.seriesId)?.first == ep.id) return
        // Si sta riguardando la serie: anche il successivo torna da vedere.
        if (next != null && positions.isWatched(next.key)) positions.restart(next.key, next.durationSecs * 1000L)
        positions.setLastEpisode(p.series.seriesId, ep.id)
    }

    /** Quando cercare di nuovo l'episodio dopo questo (per id): tra un'ora, o tra 5 minuti se il provider non ha risposto. */
    private val nextCheck = HashMap<String, Long>()
    private var episodesJob: Job? = null

    /** Le posizioni degli altri dispositivi, col server di casa, e poi gli episodi nuovi. */
    private fun syncContinue() { if (settings.homeServer != null) pullServer() else checkNewEpisodes() }

    /** Le serie in attesa tornano in "Continua a guardare" quando esce l'episodio successivo. */
    private fun checkNewEpisodes() {
        val c = client ?: return
        val l = series ?: return
        if (!foreground || VpnGate.blocked || episodesJob?.isActive == true) return
        val waiting = overSeries(l)
        episodesJob = viewModelScope.launch {
            for (s in waiting) {
                val (last, at) = positions.lastEpisode(s.seriesId) ?: continue
                if ((nextCheck[last] ?: 0) > System.currentTimeMillis()) continue
                val eps = try { c.seriesInfo(s.seriesId).episodes } catch (e: CancellationException) { throw e } catch (e: Exception) { null }
                if (client !== c) return@launch
                nextCheck[last] = System.currentTimeMillis() + if (eps != null) 3600_000 else 300_000
                val next = eps?.dropWhile { it.id != last }?.drop(1)?.firstOrNull { !positions.isWatched(it.key) } ?: continue
                // Nel frattempo la serie può essere andata avanti, qui o su un altro dispositivo.
                if (positions.lastEpisode(s.seriesId)?.first != last || toContinue(s)) continue
                positions.setLastEpisode(s.seriesId, next.id, at = maxOf(at, next.added * 1000).coerceAtMost(System.currentTimeMillis()))
                positionsVersion++
            }
        }
    }

    // ---------- La mia lista ----------

    /** I titoli della "Mia lista", dall'ultimo aggiunto. */
    private fun <T> inListOrder(items: List<T>, key: (T) -> String): List<T> {
        val order = positions.myList().withIndex().associate { it.value to it.index }
        return items.filter { key(it) in order }.sortedBy { order[key(it)] }
    }

    /** Le chiavi di tutte le versioni dello stesso titolo: in lista ne basta una. Un titolo di Jellyfin è solo se stesso. */
    private fun movieKeys(m: Movie) = if (m.jellyfin != null) listOf(m.key) else ((movies?.items?.filter { it.variantKey == m.variantKey } ?: emptyList()).map { it.key } + m.key).distinct()
    private fun seriesKeys(s: Series) = if (s.jellyfin != null) listOf(s.key) else ((series?.items?.filter { it.variantKey == s.variantKey } ?: emptyList()).map { it.key } + s.key).distinct()

    /** Un canale si riconosce da una qualsiasi delle sue qualità. */
    private fun channelKeys(c: Channel) = (listOf(c.streamId) + c.alternates).map { "c:$it" }

    /** Cambia subito al tocco: ridisegna solo il + e la spunta. Le liste si rifanno dopo, con [positionsVersion]. */
    private var myListVersion by mutableIntStateOf(0)
    private var myListJob: Job? = null

    fun inMyList(m: Movie) = inMyList(movieKeys(m))
    fun inMyList(s: Series) = inMyList(seriesKeys(s))
    private fun inMyList(keys: List<String>): Boolean {
        myListVersion; positionsVersion // letti per ridisegnare chi chiama
        return keys.any(positions::inMyList)
    }

    fun toggleMyList(m: Movie) = setMyList(movieKeys(m), m.key, !inMyList(m))
    fun toggleMyList(s: Series) = setMyList(seriesKeys(s), s.key, !inMyList(s))

    private fun setMyList(keys: List<String>, key: String, on: Boolean) {
        if (on) positions.setMyList(key, true) else keys.forEach { positions.setMyList(it, false) }
        myListChanged()
    }

    private fun myListChanged() {
        myListVersion++
        // Salvare e rifare le righe della pagina sotto pesa: si aspetta che l'animazione del + sia finita.
        myListJob?.cancel()
        myListJob = viewModelScope.launch {
            delay(600)
            withContext(Dispatchers.IO) { positions.save(force = true) }
            positionsVersion++
        }
    }

    // ---------- Playlist: fatte dall'utente, a parte dalla "Mia lista" ----------

    /** Il titolo o il canale da mettere nelle playlist: [keys] di tutte le versioni, [key] quella che si aggiunge. */
    class PlaylistPick(val name: String, val keys: List<String>, val key: String) { val isChannel get() = Playlist.isChannelKey(key) }

    /** Le finestre aperte: in quali playlist va un titolo, e la playlist (id) da rinominare o eliminare. */
    var playlistPick by mutableStateOf<PlaylistPick?>(null)
    var playlistEdit by mutableStateOf<String?>(null)

    fun choosePlaylists(m: Movie) = choosePlaylists(PlaylistPick(m.name, movieKeys(m), m.key))
    fun choosePlaylists(s: Series) = choosePlaylists(PlaylistPick(s.name, seriesKeys(s), s.key))
    fun choosePlaylists(c: Channel) = choosePlaylists(PlaylistPick(c.name, channelKeys(c), "c:${c.streamId}"))
    private fun choosePlaylists(p: PlaylistPick) {
        // I titoli di Jellyfin hanno solo i loro preferiti.
        if (!isJellyfin(p.key) && canUsePlaylists(any = p.isChannel)) playlistPick = p
    }

    /** Un server di casa di prima non le conserverebbe: in quel caso lo dice. [any]: con dentro anche canali o episodi. */
    private fun canUsePlaylists(any: Boolean): Boolean {
        if (settings.homeServer == null || (if (any) settings.homePlaylistAny else settings.homePlaylists)) return true
        notice = "Per le playlist serve la versione nuova del server di casa: si aggiorna da solo di notte."
        pullServer()
        return false
    }

    /** Le playlist da proporre: per un canale quelle di canali, per un titolo le altre, quelle vuote per tutti e due. */
    fun playlistsFor(t: PlaylistPick): List<Playlist> = playlists().filter { if (it.items.isEmpty()) !t.isChannel || it.id != Playlist.AGAIN else if (t.isChannel) it.hasChannels else it.hasTitles }

    fun playlists(): List<Playlist> {
        myListVersion; positionsVersion // letti per ridisegnare chi chiama
        return positions.playlists()
    }

    fun togglePlaylist(p: Playlist, t: PlaylistPick) {
        if (t.keys.any { it in p.items }) t.keys.forEach { positions.setPlaylistItem(p.id, it, false) } else positions.setPlaylistItem(p.id, t.key, true)
        myListChanged()
    }

    private fun playlistNamed(name: String) = positions.playlists().firstOrNull { it.name.equals(name, ignoreCase = true) }

    /** Crea la playlist con dentro il titolo; se ce n'è già una con quel nome, il titolo va lì. */
    fun addToPlaylist(rawName: String, t: PlaylistPick) {
        val name = rawName.trim().ifEmpty { notice = "Scrivi un nome"; return }
        val id = playlistNamed(name)?.id ?: ("p" + java.util.UUID.randomUUID().toString().take(18)).also { positions.setPlaylist(it, name) }
        positions.setPlaylistItem(id, t.key, true)
        myListChanged()
    }

    /** Falso, e lo dice, se il nome manca o è già di un'altra. */
    fun renamePlaylist(id: String, rawName: String): Boolean {
        val name = rawName.trim()
        val taken = playlistNamed(name)?.let { it.id != id } == true
        if (name.isEmpty() || taken) { notice = if (taken) "Hai già una playlist con questo nome" else "Scrivi un nome"; return false }
        positions.setPlaylist(id, name)
        myListChanged()
        return true
    }

    fun deletePlaylist(id: String) { positions.deletePlaylist(id); myListChanged() }

    // ---------- Segnati a mano: visto, da vedere, da rivedere ----------

    enum class Mark { Seen, ToSee, Again }

    /** Quello da segnare: un film, una serie, o un suo episodio. */
    class MarkPick private constructor(val movie: Movie?, val series: Series?, val episode: Episode?) {
        constructor(m: Movie) : this(m, null, null)
        constructor(s: Series, ep: Episode? = null) : this(null, s, ep)
        val name get() = movie?.name ?: series!!.name
        val onJellyfin get() = (movie?.jellyfin ?: series?.jellyfin) != null
    }

    /** La finestra "Segna come" è aperta per questo. */
    var markPick by mutableStateOf<MarkPick?>(null)

    /** Gli episodi della serie aperta nella scheda: nessuno finché non arrivano. */
    private fun cardEpisodes(s: Series) = seriesInfo?.episodes.orEmpty().filter { it.seriesId == s.seriesId }
    /** Le sue chiavi in "Da rivedere". */
    private fun againKeys(t: MarkPick) = t.episode?.let { listOf(it.key) } ?: t.movie?.let(::movieKeys) ?: seriesKeys(t.series!!)
    /** Quello che si vede con questo: il film in tutte le versioni, o gli episodi. */
    private fun watchKeys(t: MarkPick) = t.episode?.let { listOf(it.key) } ?: t.movie?.let(::movieKeys) ?: cardEpisodes(t.series!!).map { it.key }
    private fun inMyList(t: MarkPick) = t.movie?.let(::inMyList) ?: inMyList(t.series!!)

    private fun isSeen(t: MarkPick): Boolean {
        if (t.movie != null || t.episode != null) return watchKeys(t).any(positions::isWatched)
        val all = cardEpisodes(t.series!!)
        return all.isNotEmpty() && all.filter { it.season != 0 }.ifEmpty { all }.all { positions.isWatched(it.key) }
    }

    fun isAgain(key: String): Boolean = playlists().firstOrNull { it.id == Playlist.AGAIN }?.items?.containsKey(key) == true

    /** Un episodio è da vedere quando la sua serie è nella "Mia lista". */
    fun markOf(t: MarkPick): Mark? {
        val (seen, listed) = isSeen(t) to inMyList(t) // legge anche le versioni, per ridisegnare chi chiama
        return when {
            againKeys(t).any(::isAgain) -> Mark.Again
            // Un preferito di Jellyfin lo resta anche dopo averlo visto.
            seen && (t.episode != null || t.onJellyfin) -> Mark.Seen
            listed -> Mark.ToSee
            seen -> Mark.Seen
            else -> null
        }
    }

    private fun setAgain(t: MarkPick, on: Boolean) {
        if (!on) { againKeys(t).forEach { positions.setPlaylistItem(Playlist.AGAIN, it, false) }; return }
        if (positions.playlists().none { it.id == Playlist.AGAIN }) positions.setPlaylist(Playlist.AGAIN, "Da rivedere")
        positions.setPlaylistItem(Playlist.AGAIN, t.episode?.key ?: t.movie?.key ?: t.series!!.key, true)
    }

    private fun setSeen(t: MarkPick, on: Boolean) {
        val keys = watchKeys(t)
        val s = t.series
        if (s == null || t.episode != null) keys.forEach { if (!on) positions.unwatch(it) else if (!positions.isWatched(it)) positions.markWatched(it) }
        else positions.setWatched(s.key, keys, on)
        if (s == null) return
        // "Continua a guardare" va dietro: all'episodio successivo, fuori se non ce ne sono, e torna quando ne esce uno.
        val all = cardEpisodes(s)
        val last = positions.lastEpisode(s.seriesId)
        if (t.episode == null) {
            if (!on) { if (last != null) positions.forgetSeries(s.seriesId) }
            else (all.lastOrNull { it.season != 0 } ?: all.lastOrNull())?.let { positions.setLastEpisode(s.seriesId, it.id) }
        } else if (on && last?.first == t.episode.id)
            all.dropWhile { it.id != last.first }.drop(1).firstOrNull { !positions.isWatched(it.key) }?.let { positions.setLastEpisode(s.seriesId, it.id, at = last.second) }
    }

    /** Segna il titolo o l'episodio, o toglie il segno se ce l'ha già. Un titolo iniziato e messo "Da vedere" tiene il punto. */
    fun toggleMark(t: MarkPick, to: Mark) {
        val was = markOf(t)
        val on = was != to
        if (to == Mark.Seen && watchKeys(t).isEmpty()) { notice = if (seriesInfoLoading) "Carico gli episodi: riprova tra un attimo." else "Episodi non disponibili."; return }
        if (to == Mark.Again && on && !canUsePlaylists(any = true)) return
        if (was == Mark.Again || to == Mark.Again) setAgain(t, on && to == Mark.Again)
        if (to == Mark.Seen) setSeen(t, on)
        else if (to == Mark.ToSee && on && (t.episode != null || isSeen(t))) setSeen(t, false)
        // Finito o da rivedere esce dalla "Mia lista"; la serie di un episodio e un preferito di Jellyfin ci restano.
        val listed = if (to == Mark.ToSee) on else inMyList(t) && (!on || t.episode != null || t.onJellyfin)
        if (listed != inMyList(t)) t.movie?.let(::toggleMyList) ?: toggleMyList(t.series!!)
        if (t.onJellyfin) jellyfin?.refresh(again = true)
        positionsVersion++
        myListChanged()
    }

    /** Finito un film, o l'ultimo episodio di una serie, il titolo esce dalla "Mia lista" e da "Da rivedere". */
    private fun leaveMyListIfFinished(p: Playing?) {
        // Un preferito di Jellyfin lo resta.
        if (p?.onJellyfin == true) return
        when (p) {
            is Playing.Film -> { movieKeys(p.movie).forEach { positions.setMyList(it, false) }; setAgain(MarkPick(p.movie), false) }
            is Playing.Ep -> {
                setAgain(MarkPick(p.series, p.episode), false)
                // Solo con tutti gli episodi della serie: dai download arrivano solo quelli scaricati.
                val last = seriesInfo?.episodes?.maxWithOrNull(compareBy({ it.season }, { it.number }))
                if (last?.id == p.episode.id && nextEpisode() == null) { seriesKeys(p.series).forEach { positions.setMyList(it, false) }; setAgain(MarkPick(p.series), false) }
            }
            else -> {}
        }
    }

    fun removeFromContinue(t: Title) = if (t.movie != null) removeMovieFromContinue(t.movie) else removeSeriesFromContinue(t.show!!)

    /** Toglie un film da "Continua a guardare" (tutte le versioni dello stesso titolo). */
    fun removeMovieFromContinue(e: Entry<Movie>) {
        if (e.item.jellyfin != null) { positions.forgetPosition(e.item.key); positionsVersion++; return }
        e.variants.forEach { positions.forgetPosition(it.key) }
        positions.save(force = true)
        positionsVersion++
    }

    /** Toglie una serie da "Continua a guardare" (tutte le versioni dello stesso titolo). */
    fun removeSeriesFromContinue(e: Entry<Series>) {
        if (e.item.jellyfin != null) { jellyfin?.dropSeries(e.item.key) { notice = it }; positionsVersion++; return }
        e.variants.forEach { positions.forgetSeries(it.seriesId) }
        positions.save(force = true)
        positionsVersion++
    }

    // ---------- Cosa guardo? ----------
    var quizOpen by mutableStateOf(false)
    /** Il dialogo è "Mi sento fortunato": due domande e un titolo a caso. */
    var quizLucky by mutableStateOf(false)

    /** Risposte e consigli restano qui: chiudendo il dettaglio di un consiglio il dialogo riappare com'era. */
    var quizStep by mutableIntStateOf(0)
    var quizRound by mutableIntStateOf(0) // "Altri consigli": nuova estrazione
    val quizAnswers = mutableStateMapOf<String, String>()
    private var quizCache: Pair<Int, Quiz.Result>? = null
    /** Il dettaglio aperto da un consiglio: con Indietro da lì si riapre il dialogo. */
    private var quizReturn: Screen? = null

    fun openQuiz(lucky: Boolean = false) {
        quizLucky = lucky
        restartQuiz()
        quizOpen = true
        // Il catalogo serve alla fine: si carica mentre si risponde.
        ensureMovies()
        ensureSeries()
    }

    fun restartQuiz() { quizAnswers.clear(); quizStep = 0; quizCache = null }

    /** I consigli dell'estrazione in corso: gli stessi finché non si chiede un'altra estrazione. */
    fun quizResult(): Quiz.Result =
        quizCache?.takeIf { it.first == quizRound }?.second ?: recommend(quizAnswers.toMap()).also { quizCache = quizRound to it }

    /** Consigli per le risposte date; solo titoli nuovi (film non iniziati, serie mai aperte). */
    fun recommend(answers: Map<String, String>): Quiz.Result =
        if (quizLucky) Quiz.lucky(answers, movies?.items.orEmpty(), series?.items.orEmpty(), ::isNewPick)
        else Quiz.recommend(
            answers,
            movies?.items.orEmpty(), movies?.categories.orEmpty(),
            series?.items.orEmpty(), series?.categories.orEmpty(),
            isNew = ::isNewPick,
        )

    private fun isNewPick(p: Quiz.Pick) = when (p) {
        is Quiz.Pick.Film -> positions.progress(p.movie.key) == 0f
        is Quiz.Pick.Show -> positions.lastEpisode(p.series.seriesId) == null
    }

    fun openPick(p: Quiz.Pick) {
        quizOpen = false
        when (p) {
            is Quiz.Pick.Film -> openMovie(p.movie)
            is Quiz.Pick.Show -> openSeries(p.series)
        }
        quizReturn = screen
    }

    /** Avanzamento di un titolo raggruppato: il più avanti tra le sue versioni. */
    fun progressOf(e: Entry<Movie>): Float = e.variants.maxOf { positions.progress(it.key) }

    /** In quale categoria della lista sta il canale. */
    fun categoryOf(ch: Channel): String = categoryNames(live, listOf(ch.categoryId))

    /** In quali categorie della lista sta il film: tutte quelle delle sue versioni. */
    fun categoryOf(m: Movie): String =
        if (m.jellyfin != null) "" else categoryNames(movies, listOf(m.categoryId) + movies?.items.orEmpty().filter { it.variantKey == m.variantKey }.map { it.categoryId })

    fun categoryOf(s: Series): String =
        if (s.jellyfin != null) "" else categoryNames(series, listOf(s.categoryId) + series?.items.orEmpty().filter { it.variantKey == s.variantKey }.map { it.categoryId })

    private fun categoryNames(l: Library<*>?, ids: List<String?>): String {
        val names = ids.distinct().mapNotNull { id -> l?.categories?.firstOrNull { it.id == id }?.name }
        return if (names.isEmpty()) "Nessuna categoria" else names.joinToString(", ")
    }

    fun toggleFavorite(ch: Channel) {
        val on = ch.streamId !in favorites
        favorites = if (on) favorites + ch.streamId else favorites - ch.streamId
        settings.favorites = favorites
        queueServerOp(JSONObject().put("op", "favorite").put("streamId", ch.streamId).put("on", on), now = true)
    }

    // ---------- Server di casa (IPTVISION su CasaOS) ----------
    var serverBusy by mutableStateOf(false); private set
    var serverError by mutableStateOf<String?>(null)
    var serverDialog by mutableStateOf(false)
    var serverSyncedAt by mutableStateOf<Long?>(null); private set
    private val pendingOps = ArrayList<JSONObject>()

    private fun queueServerOp(op: JSONObject, now: Boolean = false) {
        if (settings.homeServer == null) return
        synchronized(pendingOps) { pendingOps += op }
        if (now) flushServerOps()
    }

    /** Manda al server le modifiche fatte qui; se non risponde restano in coda e ripartono dopo. */
    private fun flushServerOps() {
        val url = settings.homeServer ?: return
        val token = settings.password ?: return
        val ops = synchronized(pendingOps) { pendingOps.toList().also { pendingOps.clear() } }
        if (ops.isEmpty()) return
        viewModelScope.launch {
            try {
                applyServerState(ServerApi.ops(url, token, JSONArray(ops)))
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                synchronized(pendingOps) { pendingOps.addAll(0, ops) }
                Log.w("Server di casa non raggiungibile, riprovo più tardi", e)
            }
        }
    }

    /** Entrando in film e serie "Continua a guardare" si rifà: col server di casa arrivano anche le posizioni degli altri dispositivi. */
    private fun refreshContinue() {
        savePosition()
        positionsVersion++
        if (settings.homeServer != null) { flushServerOps(); pullServer() }
    }

    // ---------- Jellyfin (data/Jellyfin.kt) ----------

    var jellyfinBusy by mutableStateOf(false); private set
    var jellyfinError by mutableStateOf<String?>(null)
    /** Un server di casa di prima di Jellyfin: si aggiorna da solo di notte. */
    private var jellyfinUnknown = false
    /** Quello di questo dispositivo è già stato proposto al server di casa. */
    private var jellyfinOffered = false

    /** Collegato, cambiato o tolto, qui o da un altro dispositivo: la sua pagina compare e scompare. */
    private fun applyJellyfin() {
        val home = settings.homeServer
        val account = if (home != null) settings.homeJellyfin else settings.jellyfin
        val base = account?.let { if (home != null) "$home/jellyfin/${settings.password}" else it.url }
        if (account == jellyfin?.account && base == jellyfin?.base) return
        jellyfin?.stopped()
        jellyfinPositions.clear()
        jellyfin = account?.let { Jellyfin(it, base!!, settings.jellyfinDevice, jellyfinPositions, viewModelScope) { positionsVersion++ } }
        jellyfinOpen = null
        // Le schede aperte erano dell'altro server.
        stack.removeAll { it is Screen.MovieDetail && it.movie.jellyfin != null || it is Screen.SeriesDetail && it.series.jellyfin != null }
        if (section == Section.Jellyfin) { if (jellyfin == null) section = homeSection else jellyfin?.refresh() }
    }

    /** Sulla pagina di Jellyfin: quello che intanto si è guardato sugli altri dispositivi. */
    private fun pullJellyfin() {
        if (foreground && section == Section.Jellyfin && screen == Screen.Home && !VpnGate.blocked) jellyfin?.refresh()
    }

    /** Col server di casa Jellyfin è del profilo: lo ritrova su tutti i dispositivi collegati. */
    fun connectJellyfin(address: String, user: String, pass: String, onDone: () -> Unit) = jellyfinCall(onDone) {
        val home = settings.homeServer
        if (home == null) settings.jellyfin = JellyfinApi.login(address, user, pass, settings.jellyfinDevice)
        else {
            if (jellyfinUnknown) throw JellyfinException("Per Jellyfin serve la versione nuova del server di casa: si aggiorna da solo di notte.")
            applyServerJellyfin(ServerApi.setJellyfin(home, settings.password ?: "", JSONObject().put("url", address).put("username", user).put("password", pass)))
        }
    }

    fun disconnectJellyfin() = jellyfinCall({ notice = "Jellyfin scollegato" }) {
        val home = settings.homeServer
        if (home != null) applyServerJellyfin(ServerApi.removeJellyfin(home, settings.password ?: ""))
        else settings.jellyfin?.let { settings.jellyfin = null; JellyfinApi.logout(it, settings.jellyfinDevice) }
    }

    private fun jellyfinCall(onDone: () -> Unit, work: suspend () -> Unit) {
        if (jellyfinBusy) return
        jellyfinBusy = true
        jellyfinError = null
        viewModelScope.launch {
            try {
                work()
                applyJellyfin()
                onDone()
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                jellyfinError = (e as? JellyfinException)?.message ?: (e as? ServerException)?.message ?: "Collegamento non riuscito."
            } finally {
                jellyfinBusy = false
            }
        }
    }

    /** "jellyfin" nello stato del server di casa: i suoi dati, null se nel profilo principale non si è mai collegato, false se non c'è. */
    private fun applyServerJellyfin(o: JSONObject) {
        jellyfinUnknown = !o.has("jellyfin")
        settings.homeJellyfin = JellyfinAccount.from(o.optJSONObject("jellyfin"))
        applyJellyfin()
        // Era collegato solo su questo dispositivo: diventa del profilo principale.
        val mine = settings.jellyfin ?: return
        if (jellyfinUnknown || !o.isNull("jellyfin") || jellyfinOffered) return
        jellyfinOffered = true
        val home = settings.homeServer ?: return
        val token = settings.password ?: return
        viewModelScope.launch {
            try { applyServerJellyfin(ServerApi.setJellyfin(home, token, JSONObject().put("url", mine.url).put("token", mine.token))) }
            catch (e: ServerException) { notice = "Jellyfin non passato al server di casa. ${e.message}" }
        }
    }

    /** Preferiti e posizioni cambiati da un altro dispositivo dello stesso account. */
    fun pullServer(force: Boolean = false) {
        val url = settings.homeServer ?: return
        val token = settings.password ?: return
        viewModelScope.launch {
            try {
                ServerApi.state(url, token, if (force || !settings.homePlaylists || !settings.homePlaylistAny) null else settings.homeRevision)?.let(::applyServerState)
                serverSyncedAt = System.currentTimeMillis()
                serverError = null
                checkNewEpisodes()
            } catch (e: CancellationException) {
                throw e
            } catch (e: ServerException) {
                serverError = e.message
            }
        }
    }

    private fun applyServerState(o: JSONObject) {
        serverSyncedAt = System.currentTimeMillis()
        if (synchronized(pendingOps) { pendingOps.isNotEmpty() }) return // prima partono le nostre
        settings.homeRevision = o.optInt("revision", -1)
        settings.homePlaylists = o.has("playlists")
        settings.homePlaylistAny = o.optBoolean("playlistAny")
        // Nomi e immagini cambiati da un altro dispositivo.
        if (o.has("profiles")) profiles = Profiles.from(o).list
        val favs = o.optJSONArray("favorites")
        favorites = (0 until (favs?.length() ?: 0)).map { favs!!.getInt(it) }.toSet()
        settings.favorites = favorites
        positions.replaceWith(o)
        positionsVersion++
        // Chiave TMDB dell'account: se il server non l'ha mai avuta, diventa quella di questo dispositivo.
        if (o.has("tmdbKey")) o.optString("tmdbKey").let { if (it != settings.tmdbKey) setTmdb(it, fromServer = true) }
        // Al server va solo una chiave messa a mano, mai quella integrata.
        else if (ownTmdb) queueServerOp(JSONObject().put("op", "tmdbKey").put("key", settings.tmdbKey), now = true)
        applyServerJellyfin(o)
    }

    // ---------- Profili del server di casa ----------
    var profiles by mutableStateOf<List<Profile>>(emptyList()); private set
    var currentProfile by mutableStateOf(0); private set
    /** "Chi guarda?": "start" all'apertura (si deve scegliere), "switch" dalle impostazioni (si può annullare). */
    var profilePicker by mutableStateOf<String?>(null); private set
    var profileError by mutableStateOf<String?>(null)
    /** Telefono: "Gestisci i profili" apre la scelta con le matite. */
    var managingProfiles = false
    var profileBusy by mutableStateOf(false); private set
    /** All'apertura, finché non si sa se ci sono più profili: blocca la ripresa automatica del canale. */
    // Dichiarata dopo init (che chiama loadProfiles): il valore iniziale si calcola qui, non in loadProfiles.
    private var profilesPending = settings.homeServer != null && settings.password != null

    private fun showProfiles(p: Profiles) {
        profiles = p.list
        currentProfile = p.current
    }

    fun loadProfiles(atStart: Boolean = false) {
        val url = settings.homeServer ?: return
        val token = settings.password ?: return
        viewModelScope.launch {
            try {
                val p = ServerApi.profiles(url, token)
                showProfiles(p)
                if (atStart && p.list.size > 1) profilePicker = "start"
            } catch (e: CancellationException) {
                throw e
            } catch (_: Exception) {
                // Server più vecchio o non raggiungibile: si resta sul profilo di sempre.
            } finally {
                if (atStart) {
                    profilesPending = false
                    if (profilePicker == null && settings.autoPlayLastChannel) autoPlayLast()
                }
            }
        }
    }

    fun openProfilePicker(open: Boolean) {
        profileError = null
        profilePicker = if (open) "switch" else null
    }

    /** Passa a un altro profilo: prima partono le modifiche fatte qui, poi arrivano preferiti e posizioni del nuovo. */
    fun switchProfile(p: Profile, pin: String, onDone: () -> Unit = {}) {
        val url = settings.homeServer ?: return
        val token = settings.password ?: return
        profileBusy = true
        profileError = null
        viewModelScope.launch {
            try {
                val ops = synchronized(pendingOps) { pendingOps.toList().also { pendingOps.clear() } }
                if (ops.isNotEmpty()) ServerApi.ops(url, token, JSONArray(ops))
                val o = ServerApi.useProfile(url, token, p.id, pin)
                val start = profilePicker == "start"
                if (playing != null) { savePosition(); player.stop(); playing = null }
                showProfiles(Profiles.from(o))
                settings.homeRevision = -1
                applyServerState(o.getJSONObject("state"))
                profilePicker = null
                checkNewEpisodes()
                onDone()
                if (start && settings.autoPlayLastChannel) autoPlayLast()
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                profileError = (e as? ServerException)?.message ?: "Cambio di profilo non riuscito."
            } finally {
                profileBusy = false
            }
        }
    }

    /** Nuovo profilo ([id] null) oppure nome e PIN di quello in uso ([pin] null: resta quello di prima). */
    fun saveProfile(id: Int?, name: String, pin: String?, onDone: () -> Unit) = profileCall(onDone) { url, token ->
        if (id == null) ServerApi.addProfile(url, token, name, pin ?: "") else ServerApi.editProfile(url, token, id, name, pin)
    }

    fun removeProfile(p: Profile, pin: String, onDone: () -> Unit) = profileCall(onDone) { url, token -> ServerApi.removeProfile(url, token, p.id, pin) }

    var avatars by mutableStateOf<List<AvatarGroup>?>(null); private set
    fun avatarUrl(id: String) = "${settings.homeServer}/avatars/$id.jpg"

    fun loadAvatars() {
        if (avatars != null) return
        val url = settings.homeServer ?: return
        viewModelScope.launch {
            try { avatars = ServerApi.avatars(url, settings.password ?: "") } catch (e: CancellationException) { throw e } catch (e: Exception) {
                profileError = (e as? ServerException)?.message ?: "Immagini non disponibili."
            }
        }
    }

    fun setAvatar(id: Int, avatar: String, onDone: () -> Unit) = profileCall(onDone) { url, token -> ServerApi.setAvatar(url, token, id, avatar) }

    private fun profileCall(onDone: () -> Unit, work: suspend (String, String) -> Profiles) {
        val url = settings.homeServer ?: return
        val token = settings.password ?: return
        profileBusy = true
        profileError = null
        viewModelScope.launch {
            try {
                showProfiles(work(url, token))
                onDone()
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                profileError = (e as? ServerException)?.message ?: "Operazione non riuscita."
            } finally {
                profileBusy = false
            }
        }
    }

    /**
     * Collega il server di casa: accede (o crea l'account), porta sul server l'account IPTV di questo
     * dispositivo se lì manca, unisce preferiti e posizioni di qui a quelli del server, poi usa il server
     * come server Xtream. Se qualcosa va storto l'app resta com'era.
     */
    fun connectServer(address: String, user: String, pass: String, register: Boolean, invite: String) {
        val url = ServerApi.normalizeUrl(address)
        if (url.isEmpty() || user.isBlank() || pass.isEmpty()) {
            serverError = "Inserisci indirizzo del server, nome utente e password."
            return
        }
        connect(url) { ServerApi.login(url, user.trim(), pass, register, invite) }
    }

    /** [onDone] prima che liste e guida ripartano dal server. */
    private fun connect(url: String, onDone: () -> Unit = {}, access: suspend () -> ServerLogin) {
        serverBusy = true
        serverError = null
        viewModelScope.launch {
            var token: String? = null
            try {
                val login = access()
                token = login.token
                val old = settings.homeServer
                val own = if (old == null) settings.account else null
                if (!login.hasXtream) {
                    if (own == null) throw ServerException("Questo account non ha ancora un account IPTV: aggiungilo da D Vision nel browser, poi riprova.")
                    ServerApi.sendXtream(url, login.token, own)
                }
                val mine = positions.toJson().put("favorites", JSONArray(favorites.toList()))
                // Le liste salvate qui si aggiungono a quelle del server.
                if (own != null) mine.put("lists", JSONArray(settings.lists.map { it.toJson() }))
                // Già collegati a un server: preferiti e posizioni di qui sono di quell'account, non vanno in un altro.
                val state = (if (old == null) ServerApi.importNative(url, login.token, mine) else ServerApi.state(url, login.token, null)) ?: JSONObject()
                if (old != null) ServerApi.logout(old, settings.password ?: "") else settings.stashOwnAccount()
                player.stop()
                playing = null
                synchronized(pendingOps) { pendingOps.clear() }
                settings.server = url
                settings.username = login.username
                settings.password = login.token
                settings.homeServer = url
                jellyfinOffered = false
                settings.lastStreamId = null
                settings.lastCategoryId = null
                applyServerState(state)
                serverDialog = false
                onDone()
                reopen()
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                if (token != null && settings.password != token) ServerApi.logout(url, token)
                serverError = (e as? ServerException)?.message ?: (e as? XtreamException)?.message ?: "Collegamento non riuscito."
            } finally {
                serverBusy = false
            }
        }
    }

    // ---------- Copia dal telefono (data/PhoneSetup.kt) ----------
    /** TV: si vede il codice QR da inquadrare. */
    var setupDialog by mutableStateOf(false)
    /** Telefono: la pagina della TV o del PC che chiede la configurazione, dal codice inquadrato. */
    var setupTo by mutableStateOf<String?>(null)
    var setupBusy by mutableStateOf(false); private set

    /** Il link della pagina aperta col codice: dvision://send?to=… */
    fun askSetup(to: String?) {
        setupTo = SetupSender.homePage(to)
        notice = when {
            setupTo == null -> "Codice non valido: deve venire da D Vision sulla TV o sul PC, nella stessa rete."
            settings.account == null -> { setupTo = null; "Prima accedi a D Vision su questo telefono, poi inquadra di nuovo il codice." }
            else -> return
        }
    }

    fun sendSetup() {
        val to = setupTo ?: return
        setupBusy = true
        viewModelScope.launch {
            val ok = SetupSender.send(to, settings.toSetup())
            setupBusy = false
            if (ok) setupTo = null
            notice = if (ok) "Configurazione inviata: guarda l'altro schermo." else "Invio non riuscito: il codice deve essere ancora sullo schermo, sulla stessa rete Wi-Fi."
        }
    }

    /** La configurazione arrivata dal telefono prende il posto di quella di qui; se non funziona resta tutto com'era. */
    fun receiveSetup(o: JSONObject) {
        if (serverBusy) return
        fun done() {
            settings.applySetupOptions(o)
            setupDialog = false
            notice = "Configurazione copiata dal telefono"
        }
        val home = o.optJSONObject("home")
        if (home != null) {
            val url = home.optString("url")
            connect(url, ::done) { ServerApi.pair(url, home.optString("token")) }
            return
        }
        val lists = setupLists(o)
        val list = lists.firstOrNull { it.active } ?: lists.firstOrNull()
        if (list == null) { serverError = "Il telefono non ha mandato nessuna lista."; return }
        serverBusy = true
        serverError = null
        viewModelScope.launch {
            try {
                XtreamClient(XtreamAccount(list.server, list.username, list.password)).authenticate()
                if (settings.homeServer != null) disconnectServer()
                lists.forEach(settings::saveList)
                o.optString("tmdbKey").let { if (it.isNotEmpty()) setTmdb(it) }
                JellyfinAccount.from(o.optJSONObject("jellyfin"))?.let { settings.jellyfin = it }
                applyJellyfin()
                done()
                useList(list)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                serverError = (e as? XtreamException)?.message ?: "Impossibile contattare il server. Controlla la connessione."
            } finally {
                serverBusy = false
            }
        }
    }

    /** Torna a usare l'account IPTV di prima direttamente dal provider. Preferiti e posizioni restano quelli di adesso. */
    fun disconnectServer() {
        val url = settings.homeServer ?: return
        val token = settings.password ?: ""
        viewModelScope.launch { ServerApi.logout(url, token) }
        player.stop()
        playing = null
        synchronized(pendingOps) { pendingOps.clear() }
        settings.restoreOwnAccount()
        applyJellyfin()
        profiles = emptyList()
        serverSyncedAt = null
        reopen()
    }

    private fun reopen() {
        refreshJob?.cancel()
        live = null; movies = null; series = null
        liveOpen = null; moviesOpen = null; seriesOpen = null; discoverOpen = null
        error = null
        stack.clear()
        val account = settings.account
        if (account == null) {
            client = null
            stack.add(Screen.Login)
            return
        }
        stack.add(Screen.Home)
        section = homeSection
        openAccount(account, autoPlay = false)
    }


    fun ensureShortEpg(ch: Channel) {
        val c = client ?: return
        viewModelScope.launch { if (epg.ensureShort(c, ch)) epgVersion++ }
    }

    // ---------- Ricerca ----------
    /** Una categoria trovata dalla ricerca: aprendola si va alla sezione con quella categoria. */
    data class CategoryHit(val section: Section, val id: String, val name: String, val count: Int)

    data class SearchResults(
        val channels: List<Channel>, val movies: List<Entry<Movie>>, val series: List<Entry<Series>>,
        val categories: List<CategoryHit> = emptyList(),
    ) {
        val total get() = channels.size + movies.size + series.size + categories.size
    }

    fun openCategoryHit(c: CategoryHit) {
        if (hasTmdb && c.section != Section.Live) {
            section = Section.Discover
            openCategory(Section.Discover, "${if (c.section == Section.Movies) "m" else "s"}:${c.id}")
            return
        }
        section = c.section
        openCategory(c.section, c.id)
    }

    var searchScope by mutableStateOf(SearchScope.All)

    fun setQuery(q: String) {
        searchQuery = q
        searchOpen = null
        if (q.isNotBlank() && searchScope != SearchScope.Channels) { ensureMovies(); ensureSeries() }
    }

    fun changeScope(s: SearchScope) {
        searchScope = s
        setQuery(searchQuery)
    }

    fun search(q: String, scope: SearchScope): SearchResults {
        val tokens = TextHelpers.normalize(q).split(' ').filter { it.isNotEmpty() }
        if (tokens.isEmpty()) return SearchResults(emptyList(), emptyList(), emptyList())
        fun ok(key: String) = tokens.all { key.contains(it) }
        fun wants(s: SearchScope) = scope == SearchScope.All || scope == s
        // Anche le categorie con almeno un contenuto: "azione", "sport", "bambini"...
        fun <T> cats(sec: Section, l: Library<T>?) = l?.categories?.mapNotNull { c ->
            val n = l.byCategory[c.id]?.size ?: 0
            if (n > 0 && ok(TextHelpers.normalize(c.name))) CategoryHit(sec, c.id, c.name, n) else null
        } ?: emptyList()
        val categories = buildList {
            if (wants(SearchScope.Channels)) addAll(cats(Section.Live, live))
            if (wants(SearchScope.Movies)) addAll(cats(Section.Movies, movies))
            if (wants(SearchScope.Series)) addAll(cats(Section.Series, series))
        }.take(60)
        // Le copie dello stesso titolo diventano un solo risultato.
        return SearchResults(
            // Lo stesso canale in qualità o categorie diverse è un solo risultato.
            if (wants(SearchScope.Channels)) live?.items?.filter { ok(it.searchKey) }?.distinctBy { TextHelpers.channelKey(it.name) }?.take(60) ?: emptyList() else emptyList(),
            if (wants(SearchScope.Movies)) groupVariants(movies?.items?.filter { ok(it.searchKey) } ?: emptyList()) { it.variantKey }.take(60) else emptyList(),
            if (wants(SearchScope.Series)) groupVariants(series?.items?.filter { ok(it.searchKey) } ?: emptyList()) { it.variantKey }.take(60) else emptyList(),
            categories,
        )
    }

    // ---------- Riproduzione ----------
    private fun autoPlayLast() {
        val id = settings.lastStreamId ?: return
        // Con il server di casa si aspetta "Chi guarda?": niente canale che parte dietro.
        if (playing != null || profilesPending || profilePicker != null) return
        val ch = live?.items?.firstOrNull { it.streamId == id || id in it.alternates } ?: return
        val cat = settings.lastCategoryId ?: ALL_ID
        playChannel(ch, channelsFor(cat).takeIf { l -> l.any { it.streamId == ch.streamId } } ?: live!!.items)
    }

    /** Speedtest del canale che sta partendo: un altro canale lo annulla. */
    private var speedJob: Job? = null

    /** La qualità da chiedere prima che parta [start]: le scelte sono qualityRank col nome, dalla migliore. */
    class QualityAsk(val name: String, val choices: List<Pair<Int, String>>, val start: () -> Unit)
    var qualityAsk by mutableStateOf<QualityAsk?>(null)

    /** La qualità scelta per ciò che suona (qualityRank o [AUTO_QUALITY]): cambiando canale o episodio dal player resta quella, senza richiederla. */
    private var wanted: Int? = null

    /** Con "Qualità automatica" spenta, ciò che esiste in più qualità chiede quale prima di partire. */
    private fun askQuality(name: String, ranks: List<Int>, start: () -> Unit) {
        val choices = TextHelpers.qualityChoices(ranks)
        if (settings.speedTest || choices.size < 2) { wanted = null; start(); return }
        qualityAsk = QualityAsk(name, choices.map { (i, label) -> ranks[i] to label }, start)
    }

    fun chooseQuality(q: Int) {
        val ask = qualityAsk ?: return
        qualityAsk = null
        wanted = q
        ask.start()
    }

    /** La versione da cui partire: quella che la connessione regge, o la qualità scelta. Null: intanto è partito altro. */
    private suspend fun firstVersion(p: Playing, ranks: List<Int>): Int? {
        if (ranks.distinct().size < 2) return 0
        val w = wanted
        if (!settings.speedTest && w != AUTO_QUALITY) return if (w == null) 0 else TextHelpers.pickByRank(ranks, w)
        if (!SpeedTest.fresh(settings.homeServer)) notice = "Misuro la velocità…"
        val mbps = SpeedTest.live(settings.homeServer, settings.password)
        if (playing !== p) return null
        if (mbps == null) return 0
        return TextHelpers.pickBySpeed(ranks, mbps).also { notice = "${SpeedTest.label} · ${TextHelpers.qualityLabels[ranks[it]]}" }
    }

    fun playChannel(ch: Channel, playlist: List<Channel>, ask: Boolean = true) {
        val c = client ?: return
        if (ask) { askQuality(ch.name, ch.ranks) { playChannel(ch, playlist, ask = false) }; return }
        savePosition()
        cancelCountdown()
        val p = Playing.Live(ch, playlist)
        playing = p
        settings.lastStreamId = ch.streamId
        val ids = listOf(ch.streamId) + ch.alternates
        speedJob?.cancel()
        speedJob = viewModelScope.launch {
            val i = firstVersion(p, ch.ranks) ?: return@launch
            player.play(c.liveUrl(ids[i], settings.outputFormat), live = true,
                alternates = ids.filterIndexed { j, _ -> j != i }.map { c.liveUrl(it, settings.outputFormat) })
        }
        ensureShortEpg(ch)
        if (screen != Screen.Player) push(Screen.Player)
    }

    /** Qualità del canale in diretta tra cui scegliere a mano (indice della versione e nome); vuota se ce n'è una sola. */
    fun liveQualities(): List<Pair<Int, String>> {
        val ch = (playing as? Playing.Live)?.channel ?: return emptyList()
        if (!settings.groupQualities || ch.ranks.size != ch.alternates.size + 1) return emptyList()
        return TextHelpers.qualityChoices(ch.ranks).takeIf { it.size > 1 } ?: emptyList()
    }

    /** La versione del canale in diretta che sta suonando, per segnarla nell'elenco delle qualità. */
    fun liveQualityIndex(): Int {
        val ch = (playing as? Playing.Live)?.channel ?: return -1
        val c = client ?: return -1
        return (listOf(ch.streamId) + ch.alternates).indexOfFirst { c.liveUrl(it, settings.outputFormat) == player.currentUrl }
    }

    /** Passa a mano alla versione [i] del canale in diretta; le altre restano di riserva se il flusso si blocca. */
    fun setLiveQuality(i: Int) {
        val ch = (playing as? Playing.Live)?.channel ?: return
        val c = client ?: return
        val ids = listOf(ch.streamId) + ch.alternates
        speedJob?.cancel()
        wanted = ch.ranks[i]
        player.play(c.liveUrl(ids[i], settings.outputFormat), live = true,
            alternates = ids.filterIndexed { j, _ -> j != i }.map { c.liveUrl(it, settings.outputFormat) })
        notice = TextHelpers.qualityLabels[ch.ranks[i]].replaceFirstChar(Char::uppercase)
    }

    /** Canale successivo (+1) o precedente (-1) nella lista da cui è stato aperto. */
    fun zap(delta: Int) {
        val p = playing as? Playing.Live ?: return
        val list = p.playlist.ifEmpty { return }
        val i = list.indexOfFirst { it.streamId == p.channel.streamId }
        val next = list[((if (i < 0) 0 else i) + delta).mod(list.size)]
        playChannel(next, list, ask = wanted == null)
    }

    fun playChannelNumber(num: Int): Boolean {
        val ch = live?.items?.firstOrNull { it.num == num } ?: return false
        playChannel(ch, (playing as? Playing.Live)?.playlist ?: live!!.items, ask = wanted == null)
        return true
    }

    fun openMovie(m: Movie) {
        push(Screen.MovieDetail(m))
        loadMovieInfo(m)
    }

    /** Una scheda alla volta: aprendone un'altra la richiesta di prima si annulla. */
    private var infoJob: Job? = null

    private fun loadMovieInfo(m: Movie) {
        infoJob?.cancel()
        vodInfo = null
        if (m.jellyfin != null) {
            val j = jellyfin ?: return
            infoJob = viewModelScope.launch { vodInfo = try { j.movieInfo(m) } catch (_: JellyfinException) { null } }
            return
        }
        val c = client ?: return
        infoJob = viewModelScope.launch {
            vodInfo = try { c.vodInfo(m.streamId) } catch (e: CancellationException) { throw e } catch (e: Exception) { null }
        }
    }

    /** Il file scaricato se c'è, altrimenti il flusso dal server. */
    private fun localUrl(key: String): String? = downloads.localFile(key)?.let { Uri.fromFile(it).toString() }

    /** Un film o un episodio di Jellyfin: solo quel file, con l'audio e i sottotitoli preferiti lì. */
    private fun playJellyfin(p: Playing, key: String, resumeMs: Long) {
        val j = jellyfin ?: return
        savePosition()
        cancelCountdown()
        playing = p
        speedJob?.cancel()
        player.stop()
        speedJob = viewModelScope.launch {
            try {
                val source = j.source(key)
                if (playing !== p) return@launch
                j.started(key, source.session, resumeMs)
                player.play(source, resumeMs)
            } catch (e: JellyfinException) {
                if (playing === p) { playError = e.message; back() }
            }
        }
        if (screen != Screen.Player) push(Screen.Player)
    }

    fun playMovie(m: Movie, fromStart: Boolean = false, ask: Boolean = true) {
        if (m.jellyfin != null) { playJellyfin(Playing.Film(m), m.key, if (fromStart) 0 else positions.resumeMs(m.key)); return }
        val local = localUrl(m.key)
        val c = client
        if (local == null && c == null) return
        // Le altre versioni dello stesso film: la posizione è la più avanti tra tutte.
        val versions = if (local != null) listOf(m) else listOf(m) + movies?.items.orEmpty().filter { it.variantKey == m.variantKey && it.streamId != m.streamId }
        if (ask) { askQuality(TextHelpers.withoutQuality(m.name), versions.map { TextHelpers.qualityRank(it.name) }) { playMovie(m, fromStart, ask = false) }; return }
        savePosition()
        cancelCountdown()
        val p = Playing.Film(m)
        playing = p
        val resume = if (fromStart) 0L else versions.maxOf { positions.resumeMs(it.key) }
        playVersions(p, resume) { versions.map { (local ?: c!!.movieUrl(it.streamId, it.ext)) to TextHelpers.qualityRank(it.name) } }
        if (screen != Screen.Player) push(Screen.Player)
    }

    /** Info delle altre versioni di una serie, per trovarci lo stesso episodio. */
    private val versionInfo = HashMap<Int, SeriesInfo>()

    /**
     * Film o episodio in più versioni (FHD, 4K…): parte dalla qualità che la connessione regge o da quella scelta,
     * altrimenti dalla migliore; le altre restano di riserva e il player ci passa da solo se il flusso si blocca.
     */
    private fun playVersions(p: Playing, resumeMs: Long, versions: suspend () -> List<Pair<String, Int>>) {
        speedJob?.cancel()
        // Durante l'attesa non suona il contenuto di prima (la sua posizione finirebbe su questo).
        player.stop()
        speedJob = viewModelScope.launch {
            val list = versions().sortedByDescending { it.second }
            if (playing !== p || list.isEmpty()) return@launch
            val i = firstVersion(p, list.map { it.second }) ?: return@launch
            player.play(list[i].first, live = false, resumeMs = resumeMs, alternates = list.filterIndexed { j, _ -> j != i }.map { it.first })
        }
    }

    fun openSeries(s: Series) {
        push(Screen.SeriesDetail(s))
        loadSeriesInfo(s)
    }

    private fun loadSeriesInfo(s: Series) {
        infoJob?.cancel()
        seriesInfo = null
        if (s.jellyfin != null) {
            val j = jellyfin ?: return
            seriesInfoLoading = true
            infoJob = viewModelScope.launch {
                try { seriesInfo = j.seriesInfo(s) } catch (e: JellyfinException) { notice = e.message }
                seriesInfoLoading = false
            }
            return
        }
        val c = client ?: return
        seriesInfoLoading = true
        // Le altre versioni della serie si leggono adesso, così l'episodio parte subito senza aspettarle.
        series?.items.orEmpty().filter { it.variantKey == s.variantKey && it.seriesId != s.seriesId && it.seriesId !in versionInfo }.forEach { o ->
            viewModelScope.launch { runCatching { c.seriesInfo(o.seriesId) }.getOrNull()?.let { versionInfo[o.seriesId] = it } }
        }
        infoJob = viewModelScope.launch {
            try {
                seriesInfo = c.seriesInfo(s.seriesId)
                seriesInfoLoading = false
            } catch (e: CancellationException) { throw e } catch (e: Exception) {
                error = "Impossibile caricare gli episodi."
                seriesInfoLoading = false
            }
        }
    }

    /** Riproduce subito la serie, dall'episodio a cui si era rimasti. */
    fun playSeries(s: Series) {
        val c = client
        val j = jellyfin
        viewModelScope.launch {
            val eps = try { (if (s.jellyfin != null) j?.seriesInfo(s) else c?.seriesInfo(s.seriesId))?.episodes ?: return@launch } catch (e: CancellationException) { throw e } catch (e: Exception) { emptyList() }
            val ep = resumeEpisode(eps, s.seriesId)
            if (ep != null) playEpisode(s, ep, eps) else notice = "Episodi non disponibili."
        }
    }

    /**
     * L'episodio da cui riprendere: l'ultimo aperto se non finito, altrimenti il primo da vedere dopo, o il successivo.
     * Se non se n'è aperto nessuno, il primo da vedere: qualcuno può essere segnato come visto a mano.
     */
    fun resumeEpisode(eps: List<Episode>, seriesId: Int): Episode? {
        val last = positions.lastEpisode(seriesId)?.first
        val i = eps.indexOfFirst { it.id == last }
        if (i >= 0 && !positions.isWatched(eps[i].key)) return eps[i]
        return eps.drop(i + 1).firstOrNull { !positions.isWatched(it.key) } ?: eps.getOrNull(i + 1) ?: eps.getOrNull(i)
    }

    /** Lo stesso episodio (stagione e numero) in ogni versione della serie, prima questa ([url]); le altre se si trovano in fretta. */
    private suspend fun episodeVersions(s: Series, ep: Episode, url: String): List<Pair<String, Int>> {
        val c = client
        val others = if (c == null || localUrl(ep.key) != null) emptyList() else series?.items.orEmpty().filter { it.variantKey == s.variantKey && it.seriesId != s.seriesId }
        val more = coroutineScope {
            others.map { o ->
                async {
                    val info = versionInfo[o.seriesId] ?: withTimeoutOrNull(1500) { runCatching { c!!.seriesInfo(o.seriesId) }.getOrNull() }?.also { versionInfo[o.seriesId] = it }
                    info?.episodes?.firstOrNull { it.season == ep.season && it.number == ep.number }?.let { c!!.episodeUrl(it.id, it.extension) to TextHelpers.qualityRank(o.name) }
                }
            }.awaitAll().filterNotNull()
        }
        return listOf(url to TextHelpers.qualityRank(s.name)) + more
    }

    fun playEpisode(s: Series, ep: Episode, episodes: List<Episode>, fromStart: Boolean = false, ask: Boolean = true) {
        if (s.jellyfin != null) {
            playJellyfin(Playing.Ep(s, ep, episodes), ep.key, if (fromStart) 0 else positions.resumeMs(ep.key))
            positions.setLastEpisode(s.seriesId, ep.id)
            return
        }
        val url = localUrl(ep.key) ?: client?.episodeUrl(ep.id, ep.extension) ?: return
        if (ask && !settings.speedTest) {
            val at = screen
            viewModelScope.launch {
                val ranks = episodeVersions(s, ep, url).map { it.second }
                if (screen === at) askQuality("${TextHelpers.withoutQuality(s.name)} · ${ep.label}", ranks) { playEpisode(s, ep, episodes, fromStart, ask = false) }
            }
            return
        }
        savePosition()
        cancelCountdown()
        val p = Playing.Ep(s, ep, episodes)
        playing = p
        positions.setLastEpisode(s.seriesId, ep.id)
        playVersions(p, if (fromStart) 0 else positions.resumeMs(ep.key)) { episodeVersions(s, ep, url) }
        if (screen != Screen.Player) push(Screen.Player)
    }

    fun nextEpisode(): Episode? {
        val p = playing as? Playing.Ep ?: return null
        val i = p.episodes.indexOfFirst { it.id == p.episode.id }
        // Finita la serie non partono gli speciali, che stanno in fondo all'elenco.
        return p.episodes.getOrNull(i + 1)?.takeIf { it.season != 0 || p.episode.season == 0 }
    }

    fun previousEpisode(): Episode? {
        val p = playing as? Playing.Ep ?: return null
        return p.episodes.getOrNull(p.episodes.indexOfFirst { it.id == p.episode.id } - 1)
    }

    /** Ai titoli di coda di un episodio che ne ha un altro dopo: è il momento di proporlo. */
    val nextEpisodeSoon: Boolean get() = playing is Playing.Ep && player.durationMs > 0 &&
        player.durationMs - player.positionMs in 1..TextHelpers.creditsMs(player.durationMs) && nextEpisode() != null

    fun playNextEpisode() = playEpisodeOffset(+1)

    /** Episodio successivo (+1) o precedente (-1) della serie in riproduzione. */
    fun playEpisodeOffset(delta: Int) {
        val p = playing as? Playing.Ep ?: return
        val i = p.episodes.indexOfFirst { it.id == p.episode.id }
        val ep = p.episodes.getOrNull(i + delta) ?: return
        val finished = delta > 0 && nextEpisodeSoon
        playEpisode(p.series, ep, p.episodes, fromStart = delta > 0, ask = false)
        // Chi salta i titoli di coda ha visto l'episodio; dopo playEpisode, che ne salva la posizione.
        if (finished) { positions.markWatched(p.episode.key); setAgain(MarkPick(p.series, p.episode), false); positionsVersion++ }
    }

    private fun onPlaybackEnded() {
        when (val p = playing) {
            is Playing.Film -> { positions.markWatched(p.movie.key); leaveMyListIfFinished(p); positionsVersion++; back() }
            is Playing.Ep -> {
                positions.markWatched(p.episode.key)
                leaveMyListIfFinished(p)
                followSeries(over = true)
                positionsVersion++
                if (nextEpisode() == null) { back(); return }
                // Alla fine di un episodio parte il successivo dopo 10 secondi, annullabile.
                countdownJob = viewModelScope.launch {
                    for (s in 10 downTo 1) { nextEpisodeCountdown = s; delay(1000) }
                    nextEpisodeCountdown = null
                    playNextEpisode()
                }
            }
            else -> {}
        }
    }

    fun cancelCountdown() {
        countdownJob?.cancel()
        countdownJob = null
        nextEpisodeCountdown = null
    }

    fun savePosition(force: Boolean = false) {
        val key = when (val p = playing) {
            is Playing.Film -> p.movie.key
            is Playing.Ep -> p.episode.key
            else -> null
        }
        if (key != null && player.isActive) {
            val over = positions.update(key, player.currentPosition(), player.currentDuration())
            if (isJellyfin(key)) jellyfin?.progressed(key, player.currentPosition(), player.currentDuration(), !player.player.playWhenReady, player.converted)
            if (over) { leaveMyListIfFinished(playing); positionsVersion++ }
            followSeries(over)
        }
        positions.save(force)
        if (force) flushServerOps()
    }

    private fun leavePlayer() {
        savePosition(force = true)
        positionsVersion++
        cancelCountdown()
        player.stop()
        playing = null
    }

    /** "Solo con VPN": la VPN di D Net si è spenta e si ferma tutto, o si è accesa e si riparte da soli. */
    private fun vpnChanged(blocked: Boolean) {
        vpnBack = false
        if (blocked) {
            refreshJob?.cancel()
            if (screen == Screen.Player) back() else leavePlayer()
            XtreamClient.http.dispatcher.cancelAll()
            viewModelScope.launch(Dispatchers.IO) { XtreamClient.http.connectionPool.evictAll() }
            return
        }
        // Di solito la si accende da D Net, con D Vision in sottofondo, dove Android le nega la rete: si riparte quando torna davanti.
        if (foreground) restart() else vpnBack = true
    }

    private fun restart() {
        error = null
        if (!started) start() else { checkServer(atStart = false); refreshAll(announce = false) }
    }

    /** L'avviso "VPN spenta" copre tutto tranne le impostazioni, dove si può spegnere "Solo con VPN". */
    val showVpnBlock get() = VpnGate.blocked && !(screen == Screen.Home && section == Section.Settings)

    fun openVpnSettings() {
        profilePicker = null
        serverDialog = false
        quizOpen = false
        backToHome()
        section = Section.Settings
    }

    fun onStart() {
        foreground = true
        VpnGate.refresh()
        if (vpnBack) { vpnBack = false; restart() }
        checkServer(atStart = false)
        if (started && !VpnGate.blocked) { refreshOldLists(); syncContinue(); pullJellyfin() }
    }

    /** L'avviso copre tutto tranne la pagina dei download e il video che si sta guardando. */
    val showServerDown get() = serverDown && !VpnGate.blocked && screen != Screen.Player && screen != Screen.Login && (isTv || section != Section.Downloads)

    /** Aprendo l'app il server di casa deve rispondere: finché non lo fa si riprova. */
    private fun checkServer(atStart: Boolean) {
        val url = settings.homeServer?.takeIf { !VpnGate.blocked } ?: return
        if (serverCheck?.isActive == true || (!atStart && screen == Screen.Player)) return
        serverCheck = viewModelScope.launch {
            if (!ServerApi.reachable(url)) {
                serverDown = true
                // Un download in corso di visione non si interrompe con "Chi guarda?".
                do delay(3_000) while (settings.homeServer == url && (!foreground || screen == Screen.Player || !ServerApi.reachable(url)))
                serverDown = false
                if (settings.homeServer != url) { profilesPending = false; return@launch }
                refreshAll(announce = false)
                if (!atStart) pullServer()
            }
            if (atStart) loadProfiles(atStart = true)
        }
    }

    fun onStop() {
        foreground = false
        savePosition(force = true)
    }

    // ---------- Download ----------
    fun downloadMovie(m: Movie) {
        val c = client ?: return
        downloads.add(Downloads.Item(
            key = m.key, title = m.name, image = m.poster, url = c.movieUrl(m.streamId, m.ext),
            fileName = Downloads.fileNameFor(m.name, m.key, m.ext), movieId = m.streamId, extension = m.ext,
        ))
    }

    fun downloadEpisode(s: Series, ep: Episode) {
        val c = client ?: return
        downloads.add(Downloads.Item(
            key = ep.key, title = "${s.name} · ${ep.label}", image = ep.image ?: s.cover, url = c.episodeUrl(ep.id, ep.extension),
            fileName = Downloads.fileNameFor("${s.name} ${ep.label}", ep.key, ep.extension),
            episodeId = ep.id, seriesId = s.seriesId, seriesName = s.name, seriesCover = s.cover,
            season = ep.season, number = ep.number, episodeTitle = ep.displayTitle, extension = ep.extension,
        ))
    }

    /** Apre un contenuto scaricato; funziona anche senza connessione. */
    fun playDownload(d: Downloads.Item) {
        if (d.state != Downloads.State.Done) return
        if (!d.isEpisode) {
            playMovie(Movie(d.movieId ?: 0, d.title, d.image, null, d.extension, null, 0.0, 0))
            return
        }
        val s = Series(d.seriesId ?: 0, d.seriesName ?: d.title, d.seriesCover, null, null, 0.0, null, null)
        // Episodio successivo e precedente: quelli della stessa serie già scaricati.
        val eps = downloads.items.filter { it.isEpisode && it.seriesId == d.seriesId && it.state == Downloads.State.Done }
            .sortedWith(compareBy({ it.season }, { it.number }))
            .map { Episode(it.episodeId!!, s.seriesId, it.season, it.number, it.episodeTitle ?: "", it.extension, 0, null, it.image) }
        val ep = eps.firstOrNull { it.id == d.episodeId } ?: return
        playEpisode(s, ep, eps)
    }

    // ---------- Aggiornamenti ----------
    fun checkUpdates(silent: Boolean) {
        viewModelScope.launch {
            if (!silent) updateMessage = "Controllo in corso…"
            try {
                update = UpdateService.check()
                updateMessage = if (update == null) "Hai già l'ultima versione (${UpdateService.currentVersion})." else null
            } catch (e: CancellationException) { throw e } catch (e: Exception) {
                Log.w("Controllo aggiornamenti fallito", e)
                updateMessage = if (silent) null else "Impossibile controllare gli aggiornamenti."
            }
        }
    }

    fun installUpdate() {
        val u = update ?: return
        if (updateProgress != null) return
        if (!UpdateService.canInstall(ctx)) {
            updateMessage = "Consenti a D Vision di installare app, poi premi di nuovo Aggiorna."
            UpdateService.openInstallPermission(ctx)
            return
        }
        updateProgress = 0f
        updateMessage = null
        viewModelScope.launch {
            try {
                val apk = UpdateService.download(ctx, u) { p -> viewModelScope.launch(Dispatchers.Main) { updateProgress = p } }
                updateProgress = null
                UpdateService.install(ctx, apk)
            } catch (e: CancellationException) { throw e } catch (e: Exception) {
                Log.w("Download aggiornamento fallito", e)
                updateProgress = null
                updateMessage = "Download non riuscito. Riprova."
            }
        }
    }

    override fun onCleared() {
        savePosition(force = true)
        player.release()
    }
}
