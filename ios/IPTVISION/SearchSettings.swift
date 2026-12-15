import SwiftUI

struct SearchView: View {
    @EnvironmentObject var model: AppModel
    @State var query = ""

    var body: some View {
        let r = model.search(query)
        List {
            if query.count < 2 {
                Text("Cerca tra canali, film e serie.").foregroundStyle(.secondary)
                if model.moviesLoading || model.seriesLoading { ProgressView("Carico film e serie…") }
            }
            if !r.channels.isEmpty {
                Section("Canali") {
                    ForEach(r.channels) { ch in ChannelRow(channel: ch) { model.play(.live(ch, playlist: r.channels)) } }
                }
            }
            if !r.movies.isEmpty {
                Section("Film") {
                    ForEach(r.movies) { e in
                        NavigationLink(value: e) { ResultRow(image: e.item.poster, title: e.item.name, meta: e.item.meta) }
                    }
                }
            }
            if !r.series.isEmpty {
                Section("Serie TV") {
                    ForEach(r.series) { e in
                        NavigationLink(value: e) { ResultRow(image: e.item.cover, title: e.item.name, meta: e.item.meta) }
                    }
                }
            }
        }
        .searchable(text: $query, placement: .navigationBarDrawer(displayMode: .always), prompt: "Titolo o canale")
        .navigationTitle("Cerca")
        .navigationDestination(for: TitleEntry<Movie>.self) { MovieDetail(entry: $0) }
        .navigationDestination(for: TitleEntry<Series>.self) { SeriesDetail(entry: $0) }
        .task {
            // La ricerca copre tutto: carica anche film e serie (dalla cache se già scaricati).
            await model.ensureMovies()
            await model.ensureSeries()
        }
    }
}

private struct ResultRow: View {
    let image: String?
    let title: String
    let meta: String
    var body: some View {
        HStack(spacing: 12) {
            RemoteImage(url: image, placeholder: TextHelpers.initials(title))
                .frame(width: 44, height: 66).clipShape(RoundedRectangle(cornerRadius: Theme.corner(6)))
            VStack(alignment: .leading) {
                Text(title).lineLimit(2)
                if !meta.isEmpty { Text(meta).font(.caption).foregroundStyle(.secondary) }
            }
        }
    }
}

struct SettingsView: View {
    @EnvironmentObject var model: AppModel
    @State var adding = false

    private static let dateFormat: DateFormatter = {
        let f = DateFormatter()
        f.locale = Locale(identifier: "it_IT")
        f.dateStyle = .medium
        return f
    }()

    var body: some View {
        Form {
            SettingsGroup("Account · liste IPTV") {
                ForEach(model.shownLists) { l in
                    let active = model.homeServer == nil ? (model.account.map(l.isSame) ?? false) : l.active == true
                    Button { if !active { model.use(l) } } label: {
                        HStack {
                            VStack(alignment: .leading) {
                                Text(l.alias).foregroundStyle(.primary)
                                Text(l.expiresAt.map { "Scade il " + Self.dateFormat.string(from: Date(timeIntervalSince1970: TimeInterval($0))) } ?? "Nessuna scadenza indicata")
                                    .font(.caption).foregroundStyle(.secondary)
                            }
                            Spacer()
                            if active { Image(systemName: "checkmark").foregroundStyle(Theme.accent) }
                        }
                    }
                }
                .onDelete { $0.map { model.shownLists[$0] }.forEach(model.removeList) }
                Button { adding = true } label: { Label("Aggiungi lista", systemImage: "plus") }
                Button(role: .destructive) { model.logout() } label: { Label("Esci dall'account", systemImage: "rectangle.portrait.and.arrow.right") }
                GroupNote("Tocca una lista per usarla, scorri a sinistra per rimuoverla.")
            }
            ServerSettingsSection()
            TmdbSection()
            // Tutti gli interruttori in un elenco solo, in ordine alfabetico.
            SettingsGroup("Opzioni") {
                OptionToggle("Elenco unico dei canali", "Come il digitale terrestre: niente categorie, ogni canale una volta sola.", isOn: $model.singleChannelList)
                OptionToggle("Formato HLS per la TV in diretta", "Prova a cambiarlo solo se un canale non parte: di solito MPEG-TS è più stabile.",
                             isOn: Binding(get: { model.outputFormat == "m3u8" }, set: { model.outputFormat = $0 ? "m3u8" : "ts" }))
                OptionToggle("Nascondi XXX", "Toglie canali, film e serie delle categorie con \"XXX\" nel nome, anche da Tutti e dalla ricerca.", isOn: $model.hideAdult)
                OptionToggle("Qualità automatica", "Misura la connessione e sceglie la qualità che regge: canali, film ed episodi.", isOn: $model.speedTest)
                OptionToggle("Solo con la VPN", "Senza VPN l'app non si collega né alla lista né al server e si aprono solo le Impostazioni. Conta la VPN di questo iPhone, da cui arrivano canali, film e serie.", isOn: $model.requireVpn)
                OptionToggle("Un canale per tutte le qualità", "\"Rai 1 FHD\" e \"Rai 1 HD\" diventano \"Rai 1\"; la qualità si sceglie nel player.", isOn: $model.groupQualities)
            }
            SettingsGroup("App") {
                LabeledContent("Versione", value: Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "")
                Button { Task { await model.refreshAll() } } label: { Label("Aggiorna liste e guida", systemImage: "arrow.clockwise") }
                Button { model.clearCache() } label: { Label("Svuota cache", systemImage: "trash") }
            }
            Section {} footer: {
                Text("IPTVISION è solo un lettore e non contiene canali. Va usato con un servizio IPTV a cui si ha diritto di accedere.")
            }
        }
        .navigationTitle("Impostazioni")
        .task { await model.loadServerLists() }
        .sheet(isPresented: $adding) { LoginView(isSheet: true).environmentObject(model) }
    }
}

/// Una sezione delle impostazioni a fisarmonica, chiusa all'inizio: un tocco sul titolo la apre o la chiude.
struct SettingsGroup<Content: View>: View {
    let title: String
    @ViewBuilder let content: Content
    @State private var open = false

    init(_ title: String, @ViewBuilder content: () -> Content) {
        self.title = title
        self.content = content()
    }

    var body: some View {
        Section {
            DisclosureGroup(isExpanded: $open) { content } label: { Text(title).font(.headline) }
        }
    }
}

/// Spiegazione in fondo a una sezione a fisarmonica (al posto del piè di sezione, che resterebbe visibile da chiusa).
struct GroupNote: View {
    let text: String
    init(_ text: String) { self.text = text }
    var body: some View { Text(text).font(.caption).foregroundStyle(.secondary) }
}

/// Un interruttore delle impostazioni con la sua spiegazione sotto.
struct OptionToggle: View {
    let title: String
    let detail: String
    @Binding var isOn: Bool

    init(_ title: String, _ detail: String, isOn: Binding<Bool>) {
        self.title = title
        self.detail = detail
        _isOn = isOn
    }

    var body: some View {
        Toggle(isOn: $isOn) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                Text(detail).font(.caption).foregroundStyle(.secondary)
            }
        }
    }
}

/// La chiave TMDB: con il server di casa è dell'account e la ricevono tutti i dispositivi collegati.
struct TmdbSection: View {
    @EnvironmentObject var model: AppModel
    @State private var value = ""
    @State private var busy = false
    @State private var error: String?

    var body: some View {
        Section {
            if !model.ownTmdb && !AppModel.builtinTmdb.isEmpty {
                LabeledContent("Chiave", value: "Integrata nell'app")
            }
            if !model.ownTmdb {
                SecureField("Chiave API o token TMDB", text: $value)
                    .textInputAutocapitalization(.never).autocorrectionDisabled()
                if let error { Text(error).foregroundStyle(.red).font(.footnote) }
                Button(busy ? "Controllo…" : "Salva chiave") {
                    let k = value.trimmingCharacters(in: .whitespaces)
                    guard !k.isEmpty else { return }
                    busy = true; error = nil
                    Task {
                        do { try await Tmdb.check(k); model.setTmdbKey(k); value = "" } catch { self.error = error.localizedDescription }
                        busy = false
                    }
                }
                .disabled(busy)
            } else {
                LabeledContent("Chiave", value: "Inserita")
                Button("Rimuovi chiave", role: .destructive) { model.setTmdbKey("") }
            }
        } header: {
            Text("Film e serie · copertine (TMDB)")
        } footer: {
            Text("Con una chiave di themoviedb.org (\"Chiave API\" o \"Token di accesso in lettura\", nel tuo profilo TMDB alla voce API) film e serie diventano una sola schermata, con copertine, tendenze e generi. Con il server di casa vale per tutti i dispositivi.")
        }
    }
}
