import Foundation
import SwiftUI

enum AppSection: String, CaseIterable, Identifiable {
    case live, movies, series, discover, mylist, search, settings
    var id: String { rawValue }
    var title: String {
        switch self {
        case .live: "TV in diretta"
        case .movies: "Film"
        case .series: "Serie TV"
        case .discover: "Film e serie"
        case .mylist: "La mia lista"
        case .search: "Cerca"
        case .settings: "Impostazioni"
        }
    }
    var icon: String {
        switch self {
        case .live: "tv"
        case .movies: "film"
        case .series: "square.stack"
        case .discover: "film.stack"
        case .mylist: "bookmark"
        case .search: "magnifyingglass"
        case .settings: "gearshape"
        }
    }
}

enum ListSort: String, CaseIterable, Identifiable {
    case `default`, number, nameAsc, nameDesc, year, rating, recent
    var id: String { rawValue }
    var label: String {
        switch self {
        case .default: "Ordine del provider"
        case .number: "Numero"
        case .nameAsc: "Nome A-Z"
        case .nameDesc: "Nome Z-A"
        case .year: "Anno"
        case .rating: "Voto"
        case .recent: "Aggiunti di recente"
        }
    }
    static func options(_ s: AppSection) -> [ListSort] {
        switch s {
        case .live: [.default, .number, .nameAsc, .nameDesc]
        case .movies: [.default, .recent, .nameAsc, .nameDesc, .year, .rating]
        default: [.default, .nameAsc, .nameDesc, .year, .rating]
        }
    }
}

let allId = "__all", favoritesId = "__fav", continueId = "__continue", myListId = "__mylist"

struct Library<T> {
    let categories: [Category]
    let items: [T]
    let byCategory: [String: [T]]
}

enum Playing: Equatable {
    case live(Channel, playlist: [Channel])
    case film(Movie)
    case episode(Series, Episode, episodes: [Episode])

    var key: String? {
        switch self {
        case .live: nil
        case .film(let m): m.key
        case .episode(_, let e, _): e.key
        }
    }
    var title: String {
        switch self {
        case .live(let c, _): c.name
        case .film(let m): m.name
        case .episode(let s, let e, _): "\(s.name) · \(e.label) \(e.displayTitle)"
        }
    }
}

@MainActor
final class AppModel: ObservableObject {
    @Published var account: Account? = AppSettings.account
    @Published var loginBusy = false
    @Published var loginError: String?
    @Published var error: String?

    @Published var live: Library<Channel>?
    @Published var movies: Library<Movie>?
    @Published var series: Library<Series>?
    @Published var liveLoading = false
    @Published var moviesLoading = false
    @Published var seriesLoading = false
    /// Film o serie che si aggiornano in sottofondo: la lista salvata resta a schermo.
    @Published var catalogUpdating = 0
    /// Messaggio breve da mostrare una volta (es. "12 film nuovi").
    @Published var notice: String?

    @Published var favorites = AppSettings.favorites
    @Published var lists = AppSettings.lists
    @Published var hideAdult = AppSettings.hideAdult {
        didSet {
            guard hideAdult != oldValue else { return }
            AppSettings.hideAdult = hideAdult
            queueServerOp(["op": "hideAdult", "on": hideAdult], now: true)
            reloadFromCache()
        }
    }
    /// TV in diretta come il digitale terrestre: un elenco unico, senza categorie.
    @Published var singleChannelList = AppSettings.singleChannelList {
        didSet {
            guard singleChannelList != oldValue else { return }
            AppSettings.singleChannelList = singleChannelList
            reloadFromCache()
        }
    }
    /// Lo stesso canale in più qualità compare una volta sola; nel player si sceglie la qualità.
    @Published var groupQualities = AppSettings.groupQualities {
        didSet {
            guard groupQualities != oldValue else { return }
            AppSettings.groupQualities = groupQualities
            reloadFromCache()
        }
    }
    /// Sezione aperta nel menu, e quante volte è stata toccata di nuovo: a ogni tocco le sue liste tornano in cima.
    @Published var tab: AppSection = .live
    @Published var scrollTopTick: [AppSection: Int] = [:]

    /// Dal menu: apre la sezione, oppure fa tornare in cima le sue liste se è già quella aperta.
    func selectTab(_ s: AppSection) {
        if s == tab { scrollTopTick[s, default: 0] += 1 } else { tab = s }
    }

    /// Speedtest prima di ogni canale in diretta, per scegliere la qualità.
    @Published var speedTest = AppSettings.speedTest { didSet { AppSettings.speedTest = speedTest } }
    @Published var outputFormat = AppSettings.outputFormat { didSet { AppSettings.outputFormat = outputFormat } }
    @Published var sorts: [AppSection: ListSort] = Dictionary(uniqueKeysWithValues: [AppSection.live, .movies, .series].map { ($0, AppSettings.sort($0)) })
    /// Cambia quando cambiano posizioni o "La mia lista": le viste che ne dipendono si ridisegnano.
    @Published var positionsVersion = 0

    @Published var playing: Playing?
    @Published var epg: [Int: [Programme]] = [:]

    // Server di casa
    @Published var homeServer = AppSettings.homeServer
    @Published var serverLists: [SavedList] = []
    @Published var serverBusy = false
    @Published var serverError: String?
    @Published var serverSyncedAt: Date?
    /// Da dove arrivano i flussi e come escono su Internet: per esempio "Flusso dal server · VPN attiva · Svizzera · 185.1.2.3".
    @Published var serverNetwork: String?
    private var pendingOps: [[String: Any]] = []
    /// Il player registra qui come salvare il punto raggiunto, così la sincronizzazione lo include.
    var savePlayingPosition: (() -> Void)?

    /// Le liste mostrate nelle impostazioni: col server di casa sono quelle del server.
    var shownLists: [SavedList] { homeServer == nil ? lists : serverLists }

    let positions: PositionStore
    private let cacheDir: URL

    var client: XtreamClient? { account.map { XtreamClient(account: $0) } }

    init() {
        let docs = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        try? FileManager.default.createDirectory(at: docs, withIntermediateDirectories: true)
        positions = PositionStore(url: docs.appendingPathComponent("positions.json"))
        cacheDir = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
        positions.onChange = { [weak self] op in self?.queueServerOp(op) }
        // "Solo con la VPN": niente rete finché la verifica non dice che la VPN c'è.
        VpnGate.closed = AppSettings.requireVpn
        Task { [weak self] in
            // Ogni 30 secondi: la VPN; poi col server di casa le modifiche fatte qui partono e quelle degli altri dispositivi arrivano.
            while !Task.isCancelled {
                guard let self else { return }
                await self.checkVpn()
                if self.homeServer != nil && !self.vpnBlocked { await self.syncServer() }
                try? await Task.sleep(nanoseconds: 30_000_000_000)
            }
        }
    }

    // MARK: - Solo con la VPN

    /// "Solo con la VPN" acceso e VPN non attiva: si aprono solo le Impostazioni e niente usa la rete.
    @Published var vpnBlocked = AppSettings.requireVpn
    @Published var vpnChecking = false
    @Published var requireVpn = AppSettings.requireVpn {
        didSet {
            guard requireVpn != oldValue else { return }
            AppSettings.requireVpn = requireVpn
            Task { await checkVpn() }
        }
    }
    private var started = false

    /// La lista: all'avvio o quando la VPN torna.
    private func start() {
        guard !started else { return }
        started = true
        if account != nil { Task { await loadLive(refresh: false) }; prewarmCatalog() }
    }

    /// La VPN che conta è quella da cui escono i flussi: del server di casa, o di questo iPhone con il flusso
    /// diretto o senza server. Surfshark dice se è una sua VPN; se non lo sa, vale una VPN accesa sull'iPhone.
    func checkVpn() async {
        guard requireVpn else {
            VpnGate.closed = false
            vpnBlocked = false
            start()
            return
        }
        guard !vpnChecking else { return }
        vpnChecking = true
        var vpn: Bool?
        var server: [String: Any]?
        if let home = homeServer, let token = account?.password { server = try? await ServerApi.network(home, token: token) }
        if let server, !(server["direct"] as? Bool ?? false) { vpn = server["vpn"] as? Bool }
        else { vpn = await ServerApi.ownNetwork().vpn }
        vpnChecking = false
        guard requireVpn else { await checkVpn(); return }
        vpnBlocked = !(vpn ?? Self.deviceVpn())
        VpnGate.closed = vpnBlocked
        if vpnBlocked {
            started = false
            savePlayingPosition?()
            playing = nil
        } else {
            start()
        }
    }

    private static func deviceVpn() -> Bool {
        guard let all = CFNetworkCopySystemProxySettings()?.takeRetainedValue() as? [String: Any],
              let scoped = all["__SCOPED__"] as? [String: Any] else { return false }
        return scoped.keys.contains { k in ["utun", "ipsec", "ppp", "tap", "tun"].contains { k.hasPrefix($0) } }
    }

    // MARK: - TMDB

    /// La chiave integrata nella build (segreto TMDB_KEY), usata quando non se ne mette una a mano.
    static let builtinTmdb = (Bundle.main.object(forInfoDictionaryKey: "TMDBKey") as? String ?? "").trimmingCharacters(in: .whitespaces)
    /// La chiave in uso: quella messa a mano, altrimenti quella integrata.
    @Published var tmdbKey = AppSettings.tmdbKey.isEmpty ? AppModel.builtinTmdb : AppSettings.tmdbKey
    @Published var tmdbRows: [Tmdb.Row]?
    @Published var tmdbError: String?
    @Published var tmdbLoading = false
    /// C'è una chiave messa a mano (non quella integrata).
    var ownTmdb: Bool { !AppSettings.tmdbKey.isEmpty }

    /// Le sezioni: con la chiave TMDB film e serie sono una sola, "Film e serie", più "La mia lista".
    var sections: [AppSection] {
        tmdbKey.isEmpty ? [.live, .movies, .series, .search, .settings] : [.live, .discover, .mylist, .search, .settings]
    }

    /// Con il server di casa la chiave è dell'account: la ricevono tutti i dispositivi collegati.
    func setTmdbKey(_ key: String, fromServer: Bool = false) {
        let own = key.trimmingCharacters(in: .whitespaces)
        if fromServer && own == AppSettings.tmdbKey { return }
        tmdbKey = own.isEmpty ? AppModel.builtinTmdb : own
        // Al server va solo la chiave messa a mano: quella integrata resta nell'app.
        if !fromServer { queueServerOp(["op": "tmdbKey", "key": own], now: true) }
        AppSettings.tmdbKey = own
        tmdbRows = nil
        tmdbError = nil
        Task { await Tmdb.clearCache() }
    }

    /// Le righe di TMDB, chieste una volta per chiave.
    func loadTmdb() async {
        let key = tmdbKey
        guard !key.isEmpty, tmdbRows == nil, !tmdbLoading else { return }
        // Le classifiche cambiano una volta al giorno: rilette dal file se sono di oggi.
        tmdbLoading = true
        defer { tmdbLoading = false }
        tmdbError = nil
        do { try await Tmdb.check(key) } catch { tmdbError = error.localizedDescription }
        let rows = await Tmdb.loadRows(key)
        if key == tmdbKey { tmdbRows = rows }
    }

    // MARK: - Account

    func login(serverInput: String, user: String, pass: String, alias: String) async {
        let parsed = XtreamClient.parseServerInput(serverInput)
        let username = user.trimmingCharacters(in: .whitespaces).isEmpty ? (parsed.user ?? "") : user.trimmingCharacters(in: .whitespaces)
        let password = pass.isEmpty ? (parsed.pass ?? "") : pass
        guard !parsed.server.isEmpty, !username.isEmpty else { loginError = "Inserisci server e nome utente."; return }
        let acc = Account(server: parsed.server, username: username, password: password)
        let name = alias.trimmingCharacters(in: .whitespaces)
        loginBusy = true
        loginError = nil
        defer { loginBusy = false }
        do {
            if let home = homeServer, let token = account?.password {
                // Col server di casa la lista nuova va sul server, che la usa per tutti i dispositivi.
                try await ServerApi.sendXtream(home, token: token, account: acc, alias: name)
                reloadFromServer(nil)
                return
            }
            let info = try await XtreamClient(account: acc).authenticate()
            var l = lists.filter { !$0.isSame(acc) }
            l.append(SavedList(alias: name.isEmpty ? (URL(string: acc.server)?.host ?? acc.server) : name,
                               server: acc.server, username: acc.username, password: acc.password, expiresAt: info.expiresAt))
            lists = l
            AppSettings.lists = l
            use(acc)
        } catch {
            loginError = error.localizedDescription
        }
    }

    func use(_ l: SavedList) {
        if let home = homeServer, let token = account?.password, let index = l.index {
            Task {
                do { reloadFromServer(try await ServerApi.useList(home, token: token, index: index)) }
                catch { serverError = error.localizedDescription }
            }
            return
        }
        use(Account(server: l.server, username: l.username, password: l.password))
    }

    private func use(_ acc: Account) {
        playing = nil
        account = acc
        AppSettings.account = acc
        live = nil; movies = nil; series = nil; epg = [:]
        Task { await loadLive(refresh: false) }
    }

    func removeList(_ l: SavedList) {
        if let home = homeServer, let token = account?.password, let index = l.index {
            // Senza lista in uso il server non avrebbe niente da mostrare a nessun dispositivo.
            if l.active == true { serverError = "Prima passa a un'altra lista."; return }
            Task {
                do { try await ServerApi.removeList(home, token: token, index: index) } catch { serverError = error.localizedDescription }
                await loadServerLists()
            }
            return
        }
        lists.removeAll { $0.id == l.id }
        AppSettings.lists = lists
    }

    func logout() {
        if let home = homeServer, let token = account?.password {
            Task { await ServerApi.logout(home, token: token) }
            forgetServer()
        }
        playing = nil
        account = nil
        AppSettings.account = nil
        live = nil; movies = nil; series = nil
    }

    // MARK: - Server di casa

    /// Collega il server di casa: accede (o crea l'account), porta sul server l'account IPTV di questo
    /// dispositivo se lì manca, unisce preferiti e posizioni di qui a quelli del server, poi usa il server
    /// come server Xtream. Se qualcosa va storto l'app resta com'era. Restituisce true se è collegato.
    func connectServer(address: String, user: String, pass: String, register: Bool, invite: String) async -> Bool {
        let url = ServerApi.normalizeUrl(address)
        let user = user.trimmingCharacters(in: .whitespaces)
        guard !url.isEmpty, !user.isEmpty, !pass.isEmpty else {
            serverError = "Inserisci indirizzo del server, nome utente e password."
            return false
        }
        serverBusy = true
        serverError = nil
        defer { serverBusy = false }
        var token: String?
        do {
            let login = try await ServerApi.login(url, username: user, password: pass, register: register, invite: invite)
            token = login.token
            let own = homeServer == nil ? account : nil
            if !login.hasXtream {
                guard let own else {
                    throw ServerError(message: "Questo account non ha ancora un account IPTV: aggiungilo da IPTVISION nel browser, poi riprova.")
                }
                try await ServerApi.sendXtream(url, token: login.token, account: own)
            }
            var mine = positions.toJson()
            mine["favorites"] = Array(favorites)
            // Le liste salvate qui si aggiungono a quelle del server.
            if own != nil {
                mine["lists"] = lists.map { l -> [String: Any] in
                    ["alias": l.alias, "server": l.server, "username": l.username, "password": l.password,
                     "expiresAt": l.expiresAt.map { $0 as Any } ?? NSNull()]
                }
            }
            let state = try await ServerApi.importNative(url, token: login.token, data: mine)
            if let old = homeServer, let oldToken = account?.password {
                await ServerApi.logout(old, token: oldToken)
            } else {
                AppSettings.ownAccount = account
            }
            pendingOps.removeAll()
            homeServer = url
            AppSettings.homeServer = url
            AppSettings.homeRevision = nil
            applyServerState(state)
            use(Account(server: url, username: login.username, password: login.token))
            clearListCache()
            await loadServerLists()
            await loadServerNetwork()
            return true
        } catch {
            if let token, account?.password != token { await ServerApi.logout(url, token: token) }
            serverError = error.localizedDescription
            return false
        }
    }

    /// Torna a usare l'account IPTV di prima direttamente dal provider. Preferiti e posizioni restano quelli di adesso.
    func disconnectServer() {
        guard let home = homeServer, let token = account?.password else { return }
        Task { await ServerApi.logout(home, token: token) }
        let own = AppSettings.ownAccount
        forgetServer()
        if let own { use(own) } else { logout() }
    }

    private func forgetServer() {
        pendingOps.removeAll()
        homeServer = nil
        AppSettings.homeServer = nil
        AppSettings.homeRevision = nil
        AppSettings.ownAccount = nil
        serverLists = []
        serverSyncedAt = nil
        serverNetwork = nil
    }

    func loadServerLists() async {
        guard let home = homeServer, let token = account?.password else { return }
        do { serverLists = try await ServerApi.lists(home, token: token) } catch { serverError = error.localizedDescription }
    }

    /// Da dove arrivano i flussi: dal server di casa o, con il flusso diretto, su questo dispositivo, che allora
    /// mostra la sua rete (la VPN che conta è la sua).
    func loadServerNetwork() async {
        guard let home = homeServer, let token = account?.password else { serverNetwork = nil; return }
        guard let n = try? await ServerApi.network(home, token: token) else { serverNetwork = nil; return }
        let direct = n["direct"] as? Bool ?? false
        if direct != serverDirect { serverDirect = direct }
        if direct {
            let own = await ServerApi.ownNetwork()
            serverNetwork = "Flusso diretto · " + own.label
        } else {
            serverNetwork = "Flusso dal server · " + (n["label"] as? String ?? "")
        }
    }

    /// Flusso diretto: canali, film e serie arrivano dal provider su questo dispositivo, più veloci e con la sua
    /// VPN; il server resta per liste, preferiti e Continua a guardare.
    @Published var serverDirect = false

    func setServerDirect(_ on: Bool) async {
        guard let home = homeServer, let token = account?.password else { return }
        serverDirect = on
        do { try await ServerApi.setDirect(home, token: token, on: on) } catch { serverError = error.localizedDescription }
        await loadServerNetwork()
    }

    /// Col server di casa la lista in uso è cambiata: liste e guida ripartono da zero, il gettone resta.
    private func reloadFromServer(_ state: [String: Any]?) {
        if let state { applyServerState(state) }
        clearListCache()
        serverLists = []
        if let acc = account { use(acc) }
        Task { await loadServerLists() }
    }

    func queueServerOp(_ op: [String: Any], now: Bool = false) {
        guard homeServer != nil else { return }
        pendingOps.append(op)
        if now { Task { await flushServerOps() } }
    }

    /// Manda al server le modifiche fatte qui; se non risponde restano in coda e ripartono dopo.
    private func flushServerOps() async {
        guard let home = homeServer, let token = account?.password, !pendingOps.isEmpty else { return }
        let ops = pendingOps
        pendingOps.removeAll()
        do {
            let state = try await ServerApi.ops(home, token: token, ops: ops)
            applyServerState(state)
        } catch {
            pendingOps.insert(contentsOf: ops, at: 0)
        }
    }

    /// Le modifiche fatte qui partono, quelle degli altri dispositivi dello stesso account arrivano.
    func syncServer(force: Bool = false) async {
        guard let home = homeServer, let token = account?.password else { return }
        savePlayingPosition?()
        await flushServerOps()
        do {
            if let state = try await ServerApi.state(home, token: token, since: force ? nil : AppSettings.homeRevision) {
                applyServerState(state)
            }
            serverSyncedAt = Date()
            serverError = nil
        } catch {
            serverError = error.localizedDescription
        }
        await loadServerNetwork()
    }

    private func applyServerState(_ o: [String: Any]) {
        serverSyncedAt = Date()
        guard pendingOps.isEmpty else { return } // prima partono le nostre
        AppSettings.homeRevision = XtreamClient.int(o["revision"])
        favorites = Set((o["favorites"] as? [Any] ?? []).compactMap { XtreamClient.int($0) })
        AppSettings.favorites = favorites
        positions.replace(with: o)
        positionsVersion += 1
        if let h = o["hideAdult"] as? Bool, h != hideAdult { hideAdult = h }
        // Chiave TMDB dell'account: se il server non l'ha mai avuta, diventa quella di questo dispositivo.
        if let k = o["tmdbKey"] as? String { if k != AppSettings.tmdbKey { setTmdbKey(k, fromServer: true) } }
        else if ownTmdb { queueServerOp(["op": "tmdbKey", "key": AppSettings.tmdbKey], now: true) }
    }

    // MARK: - Liste

    private func file(_ kind: String) -> URL { cacheDir.appendingPathComponent("\(kind)_\(account?.key ?? "none").json") }

    /// Scarica [kinds] se il file manca, è vecchio di oltre 12 ore o [refresh] è true.
    private func fetch(_ kinds: [(action: String, kind: String)], refresh: Bool) async throws {
        guard let c = client else { return }
        for k in kinds {
            let f = file(k.kind)
            let date = (try? f.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate
            let fresh = date.map { Date().timeIntervalSince($0) < 12 * 3600 } ?? false
            if refresh || !fresh {
                do { try await c.download(k.action, to: f) }
                catch { if !FileManager.default.fileExists(atPath: f.path) { throw error } } // la copia vecchia va bene lo stesso
            }
        }
    }

    private func library<T>(_ cats: [Category], _ items: [T], cat: (T) -> String?) -> Library<T> {
        let hidden = hideAdult ? Set(cats.filter { $0.name.lowercased().contains("xxx") }.map(\.id)) : []
        let visible = hidden.isEmpty ? items : items.filter { !hidden.contains(cat($0) ?? "") }
        return Library(categories: cats.filter { !hidden.contains($0.id) }, items: visible,
                       byCategory: Dictionary(grouping: visible) { cat($0) ?? "" })
    }

    func loadLive(refresh: Bool) async {
        liveLoading = true
        defer { liveLoading = false }
        do {
            try await fetch([("get_live_categories", "live_cats"), ("get_live_streams", "live")], refresh: refresh)
            let (cf, sf) = (file("live_cats"), file("live"))
            let (cats, items) = try await Task.detached { (try XtreamClient.parseCategories(cf), try XtreamClient.parseChannels(sf)) }.value
            live = library(cats, groupChannels(items, favorites: favorites, single: singleChannelList, byQuality: groupQualities)) { $0.categoryId }
        } catch is CancellationError {
        } catch {
            if let e = error as? XtreamError, e.isAuthError { self.error = e.message } else { self.error = error.localizedDescription }
        }
    }

    /// Il file c'è ma ha più di 12 ore.
    private func isOld(_ kind: String) -> Bool {
        let date = (try? file(kind).resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate
        return date.map { Date().timeIntervalSince($0) >= 12 * 3600 } ?? true
    }

    /**
     Film e serie: la copia salvata si mostra subito, anche se vecchia. Se è scaduta (o con "Aggiorna") quella
     nuova si scarica mentre la lista resta a schermo e si annunciano solo i titoli nuovi: si aspetta il download
     solo la prima volta.
     */
    func ensureMovies(refresh: Bool = false) async {
        guard (movies == nil || refresh), !moviesLoading else { return }
        moviesLoading = true
        defer { moviesLoading = false }
        let (cf, sf) = (file("vod_cats"), file("vod"))
        let read = { () async throws -> ([Category], [Movie]) in
            try await Task.detached { (try XtreamClient.parseCategories(cf), try XtreamClient.parseMovies(sf)) }.value
        }
        do {
            if movies == nil, FileManager.default.fileExists(atPath: sf.path), let saved = try? await read() {
                movies = library(saved.0, saved.1) { $0.categoryId }
            }
            guard refresh || movies == nil || isOld("vod") else { return }
            let old = movies.map { Set($0.items.map(\.streamId)) }
            if old != nil { catalogUpdating += 1 }
            defer { if old != nil { catalogUpdating -= 1 } }
            try await fetch([("get_vod_categories", "vod_cats"), ("get_vod_streams", "vod")], refresh: true)
            let (cats, items) = try await read()
            if let old {
                let n = Set(items.map(\.streamId)).subtracting(old).count
                if n > 0 { notice = n == 1 ? "1 film nuovo" : "\(n) film nuovi" }
            }
            movies = library(cats, items) { $0.categoryId }
        } catch { if movies == nil { self.error = error.localizedDescription } }
    }

    func ensureSeries(refresh: Bool = false) async {
        guard (series == nil || refresh), !seriesLoading else { return }
        seriesLoading = true
        defer { seriesLoading = false }
        let (cf, sf) = (file("series_cats"), file("series"))
        let read = { () async throws -> ([Category], [Series]) in
            try await Task.detached { (try XtreamClient.parseCategories(cf), try XtreamClient.parseSeries(sf)) }.value
        }
        do {
            if series == nil, FileManager.default.fileExists(atPath: sf.path), let saved = try? await read() {
                series = library(saved.0, saved.1) { $0.categoryId }
            }
            guard refresh || series == nil || isOld("series") else { return }
            let old = series.map { Set($0.items.map(\.seriesId)) }
            if old != nil { catalogUpdating += 1 }
            defer { if old != nil { catalogUpdating -= 1 } }
            try await fetch([("get_series_categories", "series_cats"), ("get_series", "series")], refresh: true)
            let (cats, items) = try await read()
            if let old {
                let n = Set(items.map(\.seriesId)).subtracting(old).count
                if n > 0 { notice = n == 1 ? "1 serie nuova" : "\(n) serie nuove" }
            }
            series = library(cats, items) { $0.categoryId }
        } catch { if series == nil { self.error = error.localizedDescription } }
    }

    /// Film e serie già scaricati: si leggono subito in sottofondo, così la sezione è pronta quando la apri.
    func prewarmCatalog() {
        if FileManager.default.fileExists(atPath: file("vod").path) { Task { await ensureMovies() } }
        if FileManager.default.fileExists(atPath: file("series").path) { Task { await ensureSeries() } }
    }

    func refreshAll() async {
        let hadMovies = movies != nil, hadSeries = series != nil
        await loadLive(refresh: true)
        if hadMovies { await ensureMovies(refresh: true) }
        if hadSeries { await ensureSeries(refresh: true) }
    }

    /// Dopo "Nascondi XXX": rilegge le liste già scaricate.
    private func reloadFromCache() {
        let hadMovies = movies != nil, hadSeries = series != nil
        movies = nil; series = nil
        Task {
            await loadLive(refresh: false)
            if hadMovies { await ensureMovies() }
            if hadSeries { await ensureSeries() }
        }
    }

    func clearCache() {
        clearListCache()
        Task { await refreshAll() }
    }

    private func clearListCache() {
        for k in ["live", "live_cats", "vod", "vod_cats", "series", "series_cats"] { try? FileManager.default.removeItem(at: file(k)) }
    }

    // MARK: - Ordinamento e filtri

    func sort(_ s: AppSection) -> ListSort { sorts[s] ?? .default }
    func setSort(_ s: AppSection, _ v: ListSort) { sorts[s] = v; AppSettings.setSort(s, v) }

    func channels(_ categoryId: String) -> [Channel] {
        guard let l = live else { return [] }
        let list: [Channel] = switch categoryId {
        case allId: l.items
        case favoritesId: l.items.filter { favorites.contains($0.streamId) }
        default: l.byCategory[categoryId] ?? []
        }
        let sorted: [Channel] = switch sort(.live) {
        case .number: list.sorted { ($0.num <= 0 ? Int.max : $0.num) < ($1.num <= 0 ? Int.max : $1.num) }
        case .nameAsc: list.sorted { $0.searchKey < $1.searchKey }
        case .nameDesc: list.sorted { $0.searchKey > $1.searchKey }
        default: list
        }
        guard categoryId == allId, singleChannelList else { return sorted }
        // Elenco unico: i preferiti restano in cima, nell'ordine scelto.
        let fav = { (c: Channel) in self.favorites.contains(c.streamId) || c.alternates.contains { self.favorites.contains($0) } }
        return sorted.filter(fav) + sorted.filter { !fav($0) }
    }

    func movieEntries(_ categoryId: String) -> [TitleEntry<Movie>] {
        guard let l = movies else { return [] }
        let list: [Movie] = switch categoryId {
        case allId: l.items
        case continueId: l.items.filter { positions.resume($0.key) > 0 }.sorted { positions.updatedAt($0.key) > positions.updatedAt($1.key) }
        case myListId: inListOrder(l.items, key: \.key)
        default: l.byCategory[categoryId] ?? []
        }
        let sorted: [Movie] = switch sort(.movies) {
        case .recent: list.sorted { $0.added > $1.added }
        case .nameAsc: list.sorted { $0.searchKey < $1.searchKey }
        case .nameDesc: list.sorted { $0.searchKey > $1.searchKey }
        case .year: list.sorted { (Int($0.year ?? "") ?? 0, $1.searchKey) > (Int($1.year ?? "") ?? 0, $0.searchKey) }
        case .rating: list.sorted { ($0.rating, $1.searchKey) > ($1.rating, $0.searchKey) }
        default: list
        }
        return groupVariants(sorted) { $0.variantKey }
    }

    func seriesEntries(_ categoryId: String) -> [TitleEntry<Series>] {
        guard let l = series else { return [] }
        let list: [Series] = switch categoryId {
        case allId: l.items
        case continueId: l.items.compactMap { s in positions.lastEpisode(s.seriesId).map { (s, $0.at) } }.sorted { $0.1 > $1.1 }.map(\.0)
        case myListId: inListOrder(l.items, key: \.key)
        default: l.byCategory[categoryId] ?? []
        }
        let sorted: [Series] = switch sort(.series) {
        case .nameAsc: list.sorted { $0.searchKey < $1.searchKey }
        case .nameDesc: list.sorted { $0.searchKey > $1.searchKey }
        case .year: list.sorted { (Int($0.year ?? "") ?? 0, $1.searchKey) > (Int($1.year ?? "") ?? 0, $0.searchKey) }
        case .rating: list.sorted { ($0.rating, $1.searchKey) > ($1.rating, $0.searchKey) }
        default: list
        }
        return groupVariants(sorted) { $0.variantKey }
    }

    private func inListOrder<T>(_ items: [T], key: (T) -> String) -> [T] {
        let order = Dictionary(uniqueKeysWithValues: positions.myList().enumerated().map { ($1, $0) })
        return items.filter { order[key($0)] != nil }.sorted { order[key($0)]! < order[key($1)]! }
    }

    // MARK: - Preferiti e "La mia lista"

    func toggleFavorite(_ c: Channel) {
        let on = !favorites.contains(c.streamId)
        if on { favorites.insert(c.streamId) } else { favorites.remove(c.streamId) }
        AppSettings.favorites = favorites
        queueServerOp(["op": "favorite", "streamId": c.streamId, "on": on], now: true)
    }

    /// In lista basta una delle versioni dello stesso titolo.
    private func movieKeys(_ m: Movie) -> [String] { ((movies?.items.filter { $0.variantKey == m.variantKey } ?? []).map(\.key) + [m.key]) }
    private func seriesKeys(_ s: Series) -> [String] { ((series?.items.filter { $0.variantKey == s.variantKey } ?? []).map(\.key) + [s.key]) }

    func inMyList(_ m: Movie) -> Bool { movieKeys(m).contains(where: positions.inMyList) }
    func inMyList(_ s: Series) -> Bool { seriesKeys(s).contains(where: positions.inMyList) }

    /// In quali categorie della lista sta il canale, il film o la serie: per un titolo, quelle di tutte le sue versioni.
    func categoryText(_ c: Channel) -> String { categoryText(live?.categories, [c.categoryId]) }
    func categoryText(_ m: Movie) -> String {
        categoryText(movies?.categories, [m.categoryId] + (movies?.items ?? []).filter { $0.variantKey == m.variantKey }.map(\.categoryId))
    }
    func categoryText(_ s: Series) -> String {
        categoryText(series?.categories, [s.categoryId] + (series?.items ?? []).filter { $0.variantKey == s.variantKey }.map(\.categoryId))
    }
    private func categoryText(_ cats: [Category]?, _ ids: [String?]) -> String {
        var names: [String] = []
        for id in ids { if let n = cats?.first(where: { $0.id == id })?.name, !names.contains(n) { names.append(n) } }
        return "Categoria: " + (names.isEmpty ? "Nessuna categoria" : names.joined(separator: ", "))
    }

    func toggleMyList(_ m: Movie) { setMyList(movieKeys(m), m.key, !inMyList(m)) }
    func toggleMyList(_ s: Series) { setMyList(seriesKeys(s), s.key, !inMyList(s)) }

    private func setMyList(_ keys: [String], _ key: String, _ on: Bool) {
        if on { positions.setMyList(key, true) } else { keys.forEach { positions.setMyList($0, false) } }
        positions.save()
        positionsVersion += 1
    }

    func removeFromContinue(_ m: Movie) { movieKeys(m).forEach(positions.forget); positions.save(); positionsVersion += 1 }
    func removeFromContinue(_ s: Series) { positions.forgetSeries(s.seriesId); positions.save(); positionsVersion += 1 }

    // MARK: - Ricerca

    func search(_ query: String) -> (channels: [Channel], movies: [TitleEntry<Movie>], series: [TitleEntry<Series>]) {
        let q = TextHelpers.normalize(query)
        guard q.count >= 2 else { return ([], [], []) }
        // Lo stesso canale in qualità o categorie diverse è un solo risultato.
        var seen = Set<String>()
        let ch = Array((live?.items ?? []).filter { $0.searchKey.contains(q) && seen.insert(TextHelpers.channelKey($0.name)).inserted }.prefix(100))
        let mv = Array(groupVariants((movies?.items ?? []).filter { $0.searchKey.contains(q) }) { $0.variantKey }.prefix(100))
        let se = Array(groupVariants((series?.items ?? []).filter { $0.searchKey.contains(q) }) { $0.variantKey }.prefix(100))
        return (ch, mv, se)
    }

    // MARK: - Guida TV

    func loadEpg(_ c: Channel) async {
        guard epg[c.streamId] == nil, let client else { return }
        epg[c.streamId] = []
        epg[c.streamId] = (try? await client.shortEpg(c.streamId)) ?? []
    }

    func nowNext(_ c: Channel) -> (now: Programme?, next: Programme?) {
        let now = Int(Date().timeIntervalSince1970)
        let list = epg[c.streamId] ?? []
        let i = list.firstIndex { $0.start <= now && now < $0.stop }
        return (i.map { list[$0] }, i.flatMap { $0 + 1 < list.count ? list[$0 + 1] : nil })
    }

    // MARK: - Riproduzione

    func play(_ p: Playing) { if !vpnBlocked { playing = p } }

    func url(for p: Playing) -> URL? {
        guard let c = client else { return nil }
        switch p {
        case .live(let ch, _): return c.liveUrl(ch.streamId, ext: outputFormat)
        case .film(let m): return c.movieUrl(m)
        case .episode(_, let e, _): return c.episodeUrl(e)
        }
    }

    /// Gli indirizzi del canale in diretta: prima la versione [first], poi le altre da provare se il flusso si interrompe.
    func liveUrls(_ ch: Channel, first: Int) -> [URL] {
        guard let c = client else { return [] }
        let ids = [ch.streamId] + ch.alternates
        return ([ids[first]] + ids.enumerated().filter { $0.offset != first }.map(\.element)).map { c.liveUrl($0, ext: outputFormat) }
    }

    /// La versione da cui partire: con lo speedtest la qualità migliore che la connessione regge, se no la prima.
    func liveStartIndex(_ ch: Channel) async -> Int {
        guard speedTest, !ch.alternates.isEmpty, ch.ranks.count == ch.alternates.count + 1 else { return 0 }
        if !speedFresh { notice = "Misuro la velocità…" }
        guard let mbps = await measureSpeed() else { return 0 }
        let i = TextHelpers.pickBySpeed(ch.ranks, mbps: mbps)
        notice = "\(speedLabel) · \(TextHelpers.qualityLabels[ch.ranks[i]])"
        return i
    }

    /// Una misura vale per qualche minuto: canali e film dopo il primo partono senza aspettare lo speedtest.
    private var speedLast: (server: String?, at: Date, mbps: Double)?
    private var speedLabel = ""
    private var speedFresh: Bool {
        guard let l = speedLast else { return false }
        return l.server == homeServer && Date().timeIntervalSince(l.at) < 300
    }

    private func measureSpeed() async -> Double? {
        if speedFresh, let l = speedLast { return l.mbps }
        let server = homeServer
        let r = await SpeedTest.live(homeServer: server, token: server == nil ? nil : account?.password)
        speedLabel = r.label
        speedLast = r.mbps.map { (server, Date(), $0) }
        return r.mbps
    }

    /// Le altre versioni della serie si leggono subito, così l'episodio parte senza aspettarle.
    func prefetchVersions(_ s: Series) {
        guard let c = client else { return }
        for o in series?.items.filter({ $0.variantKey == s.variantKey && $0.seriesId != s.seriesId && versionInfo[$0.seriesId] == nil }) ?? [] {
            Task { if let info = try? await c.seriesInfo(o.seriesId) { versionInfo[o.seriesId] = info } }
        }
    }

    /// Qualità del canale in diretta tra cui scegliere a mano; vuota se ce n'è una sola.
    func liveQualities(_ ch: Channel) -> [(index: Int, label: String)] {
        guard groupQualities, ch.ranks.count == ch.alternates.count + 1 else { return [] }
        let q = TextHelpers.qualityChoices(ch.ranks)
        return q.count > 1 ? q : []
    }

    func resumePoint(for p: Playing, fromStart: Bool) -> Double {
        guard !fromStart, let k = p.key else { return 0 }
        // Film in più versioni: la posizione è la più avanti tra tutte.
        if case .film(let m) = p { return movieKeys(m).map { positions.resume($0) }.max() ?? 0 }
        return positions.resume(k)
    }

    /// Info delle altre versioni di una serie, per trovarci lo stesso episodio.
    private var versionInfo: [Int: SeriesInfo] = [:]

    /**
     * Film o episodio in più versioni (FHD, 4K…): gli indirizzi a partire dalla versione da guardare. Con lo speedtest
     * acceso è la qualità che la connessione regge, altrimenti la migliore; le altre restano di riserva se il flusso si blocca.
     */
    func vodUrls(for p: Playing) async -> [URL] {
        guard let c = client else { return [] }
        var list: [(url: URL, rank: Int)]
        switch p {
        case .live: return []
        case .film(let m):
            let others = movies?.items.filter { $0.variantKey == m.variantKey && $0.streamId != m.streamId } ?? []
            list = ([m] + others).map { (c.movieUrl($0), TextHelpers.qualityRank($0.name)) }
        case .episode(let s, let e, _):
            list = [(c.episodeUrl(e), TextHelpers.qualityRank(s.name))]
            // Lo stesso episodio (stagione e numero) nelle altre versioni della serie, se si trovano in fretta.
            for o in series?.items.filter({ $0.variantKey == s.variantKey && $0.seriesId != s.seriesId }) ?? [] {
                var info = versionInfo[o.seriesId]
                if info == nil {
                    info = await withTaskGroup(of: SeriesInfo?.self) { g in
                        g.addTask { try? await c.seriesInfo(o.seriesId) }
                        g.addTask { try? await Task.sleep(nanoseconds: 1_500_000_000); return nil }
                        let first = await g.next() ?? nil
                        g.cancelAll()
                        return first
                    }
                    versionInfo[o.seriesId] = info
                }
                if let same = info?.episodes.first(where: { $0.season == e.season && $0.number == e.number }) {
                    list.append((c.episodeUrl(same), TextHelpers.qualityRank(o.name)))
                }
            }
        }
        list = list.enumerated().sorted { ($0.element.rank, -$0.offset) > ($1.element.rank, -$1.offset) }.map(\.element)
        var i = 0
        if speedTest && list.count > 1 {
            if !speedFresh { notice = "Misuro la velocità…" }
            if let mbps = await measureSpeed() {
                let ranks = list.map(\.rank)
                i = TextHelpers.pickBySpeed(ranks, mbps: mbps)
                notice = "\(speedLabel) · \(TextHelpers.qualityLabels[ranks[i]])"
            }
        }
        return [list[i].url] + list.enumerated().filter { $0.offset != i }.map(\.element.url)
    }

    /// Canale successivo (+1) o precedente (-1) nella lista da cui è stato aperto.
    func zap(_ delta: Int) {
        guard case .live(let ch, let list)? = playing, !list.isEmpty else { return }
        let i = list.firstIndex { $0.streamId == ch.streamId } ?? 0
        let n = ((i + delta) % list.count + list.count) % list.count
        playing = .live(list[n], playlist: list)
    }

    /// L'episodio da cui riprendere: l'ultimo aperto se non finito, altrimenti il successivo.
    func resumeEpisode(_ eps: [Episode], series: Int) -> Episode? {
        guard let first = eps.first else { return nil }
        guard let last = positions.lastEpisode(series)?.id, let i = eps.firstIndex(where: { $0.id == last }) else { return first }
        return positions.isWatched(eps[i].key) && i + 1 < eps.count ? eps[i + 1] : eps[i]
    }

    func playEpisode(_ s: Series, _ e: Episode, _ eps: [Episode]) {
        guard !vpnBlocked else { return }
        positions.setLastEpisode(series: s.seriesId, episode: e.id)
        positions.save()
        playing = .episode(s, e, episodes: eps)
    }

    func nextEpisode() -> Episode? {
        guard case .episode(_, let e, let eps)? = playing, let i = eps.firstIndex(where: { $0.id == e.id }), i + 1 < eps.count else { return nil }
        return eps[i + 1]
    }

    func playNextEpisode() {
        guard case .episode(let s, _, let eps)? = playing, let n = nextEpisode() else { return }
        playEpisode(s, n, eps)
    }

    /// Salva il punto raggiunto; true se il contenuto è finito.
    @discardableResult
    func savePosition(_ p: Playing, position: Double, duration: Double) -> Bool {
        guard let k = p.key else { return false }
        let done = positions.update(k, position: position, duration: duration)
        if done, case .film(let m) = p { movieKeys(m).forEach { positions.setMyList($0, false) } }
        positions.save()
        positionsVersion += 1
        return done
    }

    func markWatched(_ p: Playing) {
        guard let k = p.key else { return }
        positions.markWatched(k)
        if case .film(let m) = p { movieKeys(m).forEach { positions.setMyList($0, false) } }
        positions.save()
        positionsVersion += 1
    }
}
