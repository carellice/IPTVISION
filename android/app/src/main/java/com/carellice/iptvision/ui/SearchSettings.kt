package com.carellice.iptvision.ui

import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.horizontalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Casino
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Dns
import androidx.compose.material.icons.filled.LinkOff
import androidx.compose.material.icons.filled.Logout
import androidx.compose.material.icons.filled.Lightbulb
import androidx.compose.material.icons.filled.List
import androidx.compose.material.icons.filled.Mic
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.SystemUpdate
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.runtime.getValue
import androidx.compose.runtime.setValue
import kotlinx.coroutines.launch
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInParent
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.sp
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.SearchScope
import com.carellice.iptvision.Section
import com.carellice.iptvision.data.TextHelpers
import com.carellice.iptvision.data.UpdateService

// ---------- Ricerca unica: canali, film e serie insieme ----------

@Composable
private fun SearchAction(icon: androidx.compose.ui.graphics.vector.ImageVector, label: String, modifier: Modifier, onClick: () -> Unit) {
    val tint = if (Skin.metro) Color.White else C.Accent
    Row(
        modifier.height(48.dp).tvClickable(shape = skinCorners(14.dp), background = C.AccentSoft, onClick = onClick).padding(horizontal = 12.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.Center,
    ) {
        Icon(icon, null, tint = tint, modifier = Modifier.size(20.dp))
        HSpace(8.dp)
        Text(label, color = tint, fontSize = 14.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

@Composable
fun SearchSection(vm: AppViewModel, onVoiceSearch: () -> Unit) {
    val q = vm.searchQuery
    val scope = vm.searchScope
    val results = remember(q, scope, vm.live, vm.movies, vm.series) { vm.search(q, scope) }
    Column(Modifier.fillMaxSize()) {
        SectionTitle("Cerca", if (q.isBlank()) "Canali, film e serie insieme" else "${results.total} risultati")
        VSpace(12.dp)
        Row(verticalAlignment = Alignment.CenterVertically) {
            val typing = rememberTvTyping()
            val keyboard = LocalSoftwareKeyboardController.current
            OutlinedTextField(
                value = q,
                onValueChange = vm::setQuery,
                singleLine = true,
                readOnly = !typing.editing,
                leadingIcon = { Icon(Icons.Default.Search, null, tint = C.Text2) },
                trailingIcon = if (q.isNotEmpty()) { { IconButton(onClick = { vm.setQuery("") }) { Icon(Icons.Default.Close, "Cancella", tint = C.Text2) } } } else null,
                placeholder = {
                    Text(
                        when (scope) {
                            SearchScope.Channels -> "Nome del canale"
                            SearchScope.Movies -> "Titolo del film"
                            SearchScope.Series -> "Titolo della serie"
                            SearchScope.All -> "Canale, film o serie"
                        },
                        color = C.Text3, maxLines = 1, overflow = TextOverflow.Ellipsis,
                    )
                },
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
                // Premuto Cerca, la tastiera si chiude e col telecomando si scende subito ai risultati.
                keyboardActions = KeyboardActions(onSearch = { keyboard?.hide(); if (typing.tv) typing.editing = false }),
                colors = OutlinedTextFieldDefaults.colors(
                    focusedBorderColor = C.Accent, unfocusedBorderColor = C.StrokeStrong,
                    focusedContainerColor = C.Panel, unfocusedContainerColor = C.Panel,
                ),
                shape = skinCorners(14.dp),
                modifier = Modifier.weight(1f).tvTyping(typing).dpadLeavable(),
            )
            HSpace(10.dp)
            // Stessa altezza del campo (56 dp): un quadrato accanto alla barra.
            Box(
                Modifier.size(56.dp).tvClickable(shape = skinCorners(14.dp), background = C.AccentSoft, onClick = onVoiceSearch),
                contentAlignment = Alignment.Center,
            ) { Icon(Icons.Default.Mic, "Ricerca vocale", tint = if (Skin.metro) Color.White else C.Accent) }
        }
        VSpace(10.dp)
        // "Cosa guardo?" e "Mi sento fortunato": due pulsanti uguali sotto la barra, con il nome scritto.
        Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            SearchAction(Icons.Default.Lightbulb, "Cosa guardo?", Modifier.weight(1f)) { vm.openQuiz() }
            SearchAction(Icons.Default.Casino, "Mi sento fortunato", Modifier.weight(1f)) { vm.openQuiz(lucky = true) }
        }
        VSpace(10.dp)
        // Dove cercare: tutto insieme oppure solo canali, film o serie.
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            SearchScope.entries.forEach { s -> Pill(s.label, s == scope) { vm.changeScope(s) } }
        }
        VSpace(8.dp)
        if ((vm.moviesLoading || vm.seriesLoading) && scope != SearchScope.Channels) Text("Carico anche film e serie…", color = C.Text3, fontSize = 12.sp)
        val listState = androidx.compose.foundation.lazy.rememberLazyListState()
        ScrollTopEffect(vm) { listState.scrollToItem(0) }
        LazyColumn(state = listState, verticalArrangement = Arrangement.spacedBy(6.dp), contentPadding = PaddingValues(vertical = 6.dp, horizontal = 4.dp)) {
            if (results.categories.isNotEmpty()) {
                item { Header("Categorie", results.categories.size) }
                items(results.categories, key = { "k${it.section}${it.id}" }) { c ->
                    val where = when (c.section) {
                        Section.Movies -> "Film · ${c.count} titoli"
                        Section.Series -> "Serie TV · ${c.count} serie"
                        else -> "TV in diretta · ${c.count} canali"
                    }
                    Hit(c.name, where, "Categoria", null, TextHelpers.initials(c.name)) { vm.openCategoryHit(c) }
                }
            }
            if (results.channels.isNotEmpty()) {
                item { Header("Canali", results.channels.size) }
                items(results.channels, key = { "c${it.streamId}" }) { ch -> ChannelRow(vm, ch, results.channels, false) }
            }
            if (results.movies.isNotEmpty()) {
                item { Header("Film", results.movies.size) }
                items(results.movies, key = { "m${it.item.streamId}" }) { e ->
                    val m = e.item
                    Hit(m.name, if (e.hasVariants) TextHelpers.joinMeta(m.meta, e.variantsText) else m.meta, "Film", m.poster, m.initials) { vm.openMovieEntry(e) }
                }
            }
            if (results.series.isNotEmpty()) {
                item { Header("Serie TV", results.series.size) }
                items(results.series, key = { "s${it.item.seriesId}" }) { e ->
                    val s = e.item
                    Hit(s.name, if (e.hasVariants) TextHelpers.joinMeta(s.meta, e.variantsText) else s.meta, "Serie", s.cover, s.initials) { vm.openSeriesEntry(e) }
                }
            }
            if (q.isNotBlank() && results.total == 0 && !vm.moviesLoading && !vm.seriesLoading) item { Empty("Nessun risultato per \"$q\".") }
        }
    }
}

@Composable
private fun Header(title: String, count: Int) {
    Text("$title · $count", color = C.Text2, fontWeight = FontWeight.SemiBold, fontSize = 13.sp, modifier = Modifier.padding(top = 10.dp, bottom = 2.dp))
}

@Composable
private fun Hit(title: String, meta: String, kind: String, url: String?, initials: String, onClick: () -> Unit) {
    Row(Modifier.fillMaxWidth().tvClickable(focusScale = 1.02f, onClick = onClick).padding(10.dp), verticalAlignment = Alignment.CenterVertically) {
        Artwork(url, initials, Modifier.size(width = 48.dp, height = 72.dp).clip(skinCorners(6.dp)), ContentScale.Crop, 14)
        HSpace(12.dp)
        Column(Modifier.weight(1f)) {
            Text(title, color = C.Text, fontWeight = FontWeight.SemiBold, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
            VSpace(4.dp)
            Row(verticalAlignment = Alignment.CenterVertically) {
                Badge(kind)
                if (meta.isNotEmpty()) { HSpace(8.dp); Text(meta, color = C.Text2, fontSize = 12.sp, maxLines = 1) }
            }
        }
    }
}

// ---------- Impostazioni ----------

/** Le sezioni delle impostazioni, nell'ordine della pagina: i pulsanti in alto portano a ognuna. */
private val settingsGroups = listOf("Account", "Server di casa", "TV in diretta", "Riproduzione", "Film e serie", "Contenuti", "Aspetto", "App")

@Composable
fun SettingsSection(vm: AppViewModel) {
    @Suppress("UNUSED_VARIABLE") val sv = vm.settingsVersion // le preferenze non sono osservabili: si ridisegna a ogni modifica
    val scroll = rememberScrollState()
    ScrollTopEffect(vm) { scroll.scrollTo(0) }
    // Dove inizia ogni sezione nella pagina, per arrivarci con un tocco.
    val marks = remember { androidx.compose.runtime.mutableStateMapOf<String, Int>() }
    val scope = androidx.compose.runtime.rememberCoroutineScope()
    val group: @Composable (String) -> Unit = { title ->
        Group(title, Modifier.onGloballyPositioned { marks[title] = it.positionInParent().y.toInt() })
    }
    Column(Modifier.fillMaxSize().verticalScroll(scroll).widthIn(max = 760.dp)) {
        SectionTitle("Impostazioni")
        Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(top = 12.dp, bottom = 4.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            settingsGroups.forEach { g -> Pill(g, false) { marks[g]?.let { y -> scope.launch { scroll.animateScrollTo(y) } } } }
        }

        group("Account")
        Info("Server", vm.settings.server ?: "")
        Info("Utente", vm.settings.username ?: "")
        vm.settings.activeList?.let { Info("Scadenza", expiryText(it.expiresAt)) }
        ListsGroup(vm)
        ActionButton("Esci dall'account", Icons.Default.Logout, modifier = Modifier.padding(vertical = 6.dp)) { vm.logout() }

        group("Server di casa")
        ServerGroup(vm)
        // Da dove arrivano i flussi (server o questo dispositivo) e se escono con la VPN o no.
        ServerNetworkLine(vm, Modifier.padding(vertical = 6.dp))
        ProfilesGroup(vm) { Sub(it) }

        Toggle(
            "Solo con la VPN",
            "Senza VPN si aprono solo le Impostazioni. Conta la VPN da cui arrivano i flussi: del server di casa, o di questo dispositivo con il flusso diretto.",
            vm.settings.requireVpn,
        ) { vm.setRequireVpn(it) }

        group("TV in diretta")
        Toggle("Riparti dall'ultimo canale", "All'apertura riprende il canale che stavi guardando.", vm.settings.autoPlayLastChannel) {
            vm.settings.autoPlayLastChannel = it
            vm.refreshUi()
        }
        Toggle("Elenco unico dei canali", "Come il digitale terrestre: niente categorie, ogni canale una volta sola.", vm.settings.singleChannelList) {
            vm.setSingleChannelList(it)
        }
        Toggle("Un canale per tutte le qualità", "\"Rai 1 FHD\" e \"Rai 1 HD\" diventano \"Rai 1\"; la qualità si sceglie nel player.", vm.settings.groupQualities) {
            vm.setGroupQualities(it)
        }

        group("Riproduzione")
        Toggle("Qualità automatica", "Misura la connessione (con il server di casa, anche la sua) e sceglie la qualità che regge: canali, film ed episodi.", vm.settings.speedTest) {
            vm.settings.speedTest = it
            vm.refreshUi()
        }
        if (!vm.isTv) Toggle("Gesti per volume e luminosità", "Nel player trascina in verticale: a destra il volume, a sinistra la luminosità.", vm.settings.playerGestures) {
            vm.settings.playerGestures = it
            vm.refreshUi()
        }
        Toggle("Formato HLS per la TV in diretta", "Prova a cambiarlo solo se un canale non parte: di solito MPEG-TS è più stabile.", vm.settings.outputFormat == "m3u8") {
            vm.settings.outputFormat = if (it) "m3u8" else "ts"
            vm.refreshUi()
        }

        group("Film e serie")
        TmdbGroup(vm)
        if (!vm.isTv) {
            Toggle("Scarica solo con il Wi-Fi", "Con la rete mobile i download aspettano il Wi-Fi.", vm.downloads.wifiOnly) {
                vm.downloads.wifiOnly = it
                vm.refreshUi()
            }
        }

        group("Contenuti")
        Toggle("Nascondi XXX", "Toglie canali, film e serie delle categorie con XXX nel nome, anche da Tutti e dalla ricerca.", vm.settings.hideAdult) {
            vm.setHideAdult(it)
        }

        group("Aspetto")
        val skin = vm.settings.skin
        Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(vertical = 6.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            listOf("classic" to "Moderno", "skeuo" to "Skeuomorfico", "metro" to "Modern UI", "dueffe" to "Dueffe", "nothing" to "Nothing").forEach { (key, label) ->
                Pill(label, selected = skin == key || (key == "classic" && skin !in listOf("skeuo", "metro", "dueffe", "nothing"))) {
                    vm.settings.skin = key
                    Skin.set(key)
                }
            }
        }
        Text(
            when {
                Skin.nothing -> "Nero OLED, bianco e un solo rosso, titoli a matrice di punti e monospazio, linee sottili al posto delle ombre."
                Skin.dueffe -> "Superfici calde, avorio e oro, angoli morbidi e pulsanti che rimbalzano, chiaro o scuro."
                Skin.metro -> "Lo stile di Windows Phone: nero, piatto, angoli vivi, titoli grandi e sezioni da scorrere in alto."
                Skin.skeuo -> "Pelle, lino, metallo spazzolato e pulsanti lucidi."
                else -> "Lo stile di sempre: scuro, arrotondato, menu in basso o di lato."
            },
            color = C.Text3, fontSize = 12.sp, modifier = Modifier.padding(bottom = 6.dp),
        )
        if (Skin.dueffe) Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(vertical = 6.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            listOf("auto" to "Automatico", "light" to "Chiaro", "dark" to "Scuro").forEach { (key, label) ->
                Pill(label, selected = Skin.theme == key) {
                    vm.settings.dueffeTheme = key
                    Skin.theme = key
                }
            }
        }

        group("App")
        Info("Versione", UpdateService.currentVersion)
        Toggle("Cerca aggiornamenti all'avvio", null, vm.settings.autoCheckUpdates) {
            vm.settings.autoCheckUpdates = it
            vm.refreshUi()
        }
        val u = vm.update
        if (u != null) {
            Text("Disponibile IPTVISION ${u.version}", color = C.Accent2, fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(top = 8.dp))
            if (u.notes.isNotBlank()) Text(u.notes.substringBefore("\n---").take(800), color = C.Text2, fontSize = 13.sp, modifier = Modifier.padding(vertical = 6.dp))
        }
        vm.updateProgress?.let { p ->
            LinearProgressIndicator(progress = { p }, color = C.Accent, trackColor = C.StrokeStrong, modifier = Modifier.fillMaxWidth().padding(vertical = 8.dp))
            Text("Download ${(p * 100).toInt()}%", color = C.Text2, fontSize = 12.sp)
        }
        vm.updateMessage?.let { Text(it, color = C.Text2, fontSize = 13.sp, modifier = Modifier.padding(vertical = 6.dp)) }
        Row(Modifier.horizontalScroll(rememberScrollState()).padding(vertical = 6.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            if (u != null) ActionButton("Aggiorna a ${u.version}", Icons.Default.SystemUpdate, primary = true) { vm.installUpdate() }
            else ActionButton("Cerca aggiornamenti", Icons.Default.SystemUpdate) { vm.checkUpdates(silent = false) }
            ActionButton("Aggiorna liste e guida", Icons.Default.Refresh) { vm.refreshAll() }
            ActionButton("Svuota cache", Icons.Default.Delete) { vm.clearCache() }
        }
        VSpace(8.dp)
        Text(
            "IPTVISION è solo un lettore e non contiene canali. Va usato con un servizio IPTV a cui si ha diritto di accedere.",
            color = C.Text3, fontSize = 12.sp,
        )
        VSpace(24.dp)
    }
}

/** La chiave TMDB di questo dispositivo: con questa film e serie diventano una sola schermata con copertine, tendenze e generi. */
@Composable
private fun TmdbGroup(vm: AppViewModel) {
    Sub("Copertine e tendenze (TMDB)")
    Text(
        "Con una chiave di themoviedb.org (\"Chiave API\" o \"Token di accesso in lettura\", nel tuo profilo TMDB alla voce API) " +
            "film e serie diventano una sola schermata, con copertine, tendenze e generi. Con il server di casa vale per tutti i dispositivi.",
        color = C.Text3, fontSize = 13.sp, modifier = Modifier.padding(vertical = 4.dp),
    )
    if (!vm.ownTmdb && vm.builtinTmdb) Info("Chiave", "Integrata nell'app (puoi usare la tua)")
    if (vm.ownTmdb) {
        Info("Chiave", "Inserita")
        ActionButton("Rimuovi chiave", Icons.Default.Delete, modifier = Modifier.padding(vertical = 6.dp)) { vm.setTmdb("") }
        return
    }
    var value by androidx.compose.runtime.saveable.rememberSaveable { androidx.compose.runtime.mutableStateOf("") }
    var busy by remember { androidx.compose.runtime.mutableStateOf(false) }
    var error by remember { androidx.compose.runtime.mutableStateOf<String?>(null) }
    val scope = androidx.compose.runtime.rememberCoroutineScope()
    val context = androidx.compose.ui.platform.LocalContext.current
    val save = {
        if (value.isNotBlank() && !busy) {
            busy = true; error = null
            scope.launch {
                try {
                    com.carellice.iptvision.data.Tmdb.check(value)
                    vm.setTmdb(value)
                    value = ""
                    android.widget.Toast.makeText(context, "Chiave TMDB salvata: trovi tutto in \"Film e serie\"", android.widget.Toast.LENGTH_SHORT).show()
                } catch (e: kotlinx.coroutines.CancellationException) { throw e } catch (e: Exception) { error = e.message } finally { busy = false }
            }
        }
    }
    Column(Modifier.widthIn(max = 520.dp).padding(top = 6.dp)) {
        Field(value, { value = it }, "Chiave API o token TMDB", null, androidx.compose.ui.text.input.KeyboardType.Password, password = true, done = { save() })
    }
    error?.let { Text(it, color = C.Danger, fontSize = 14.sp, modifier = Modifier.padding(top = 6.dp)) }
    ActionButton(if (busy) "Controllo…" else "Salva chiave", Icons.Default.Check, primary = true, modifier = Modifier.padding(vertical = 6.dp)) { save() }
}

/** Server di casa: acceso, l'app passa da IPTVISION su CasaOS; spento, parla direttamente col provider. */
@Composable
private fun ServerGroup(vm: AppViewModel) {
    val url = vm.settings.homeServer
    if (url == null) {
        Text("Spento: l'app si collega direttamente al provider IPTV.", color = C.Text3, fontSize = 13.sp, modifier = Modifier.padding(vertical = 4.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(10.dp), modifier = Modifier.padding(vertical = 6.dp)) {
            ActionButton("Collega il server", Icons.Default.Dns) { vm.serverError = null; vm.serverDialog = true }
        }
        return
    }
    Info("Indirizzo", url)
    val synced = vm.serverSyncedAt
    Text(
        vm.serverError ?: if (synced != null) "Canali, film e serie passano dal server. Aggiornato alle ${TextHelpers.clock(synced / 1000)}."
        else "Canali, film e serie passano dal server.",
        color = if (vm.serverError != null) C.Danger else C.Text3, fontSize = 13.sp, modifier = Modifier.padding(vertical = 4.dp),
    )
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp), modifier = Modifier.padding(vertical = 6.dp)) {
        ActionButton("Aggiorna ora", Icons.Default.Refresh) { vm.pullServer(force = true) }
        ActionButton("Scollega il server", Icons.Default.LinkOff) { vm.disconnectServer() }
    }
    vm.serverNetwork?.let { n ->
        Toggle("Flusso diretto", "Canali, film e serie arrivano dal provider direttamente su questo dispositivo, più veloci e con la sua VPN. Il server resta per liste, preferiti e Continua a guardare.", n.optBoolean("direct")) {
            vm.setServerDirect(it)
        }
    }
}

private val expiryFormat = java.text.SimpleDateFormat("dd/MM/yyyy", java.util.Locale.ITALY)

private fun expiryText(expiresAt: Long?) = if (expiresAt == null) "Nessuna" else expiryFormat.format(java.util.Date(expiresAt * 1000))

/** Le liste IPTV salvate: si passa dall'una all'altra senza riscrivere la password. */
@Composable
private fun ListsGroup(vm: AppViewModel) {
    Sub("Liste IPTV")
    val home = vm.settings.homeServer != null
    LaunchedEffect(home) { vm.loadServerLists() }
    val active = vm.settings.activeList
    (if (home) vm.serverLists else vm.settings.lists).forEach { l ->
        val inUse = if (home) l.active else active?.isSame(l.server, l.username) == true
        Row(
            Modifier.fillMaxWidth().padding(vertical = 3.dp).background(C.Surface, RoundedCornerShape(12.dp)).padding(horizontal = 14.dp, vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Column(Modifier.weight(1f)) {
                Text(l.alias + if (inUse) " · in uso" else "", color = C.Text, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text("${l.username} · scadenza: ${expiryText(l.expiresAt).lowercase()}", color = C.Text3, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            if (!inUse) { HSpace(8.dp); ActionButton("Usa", null) { vm.useList(l) } }
            HSpace(8.dp)
            ActionButton("Rimuovi", null) { vm.removeList(l) }
        }
    }
    ActionButton("Aggiungi lista", Icons.Default.List, modifier = Modifier.padding(vertical = 6.dp)) { vm.addList() }
}

/** Inizio di una sezione: titolo grande con una linea sopra, così le sezioni si distinguono a colpo d'occhio. */
@Composable
private fun Group(title: String, modifier: Modifier = Modifier) {
    Column(modifier.fillMaxWidth().padding(top = 26.dp, bottom = 8.dp)) {
        androidx.compose.foundation.layout.Box(Modifier.padding(bottom = 14.dp).fillMaxWidth().height(1.dp).background(C.StrokeStrong))
        if (Skin.nothing) Text(title.uppercase(), color = C.Text, fontSize = 14.sp, fontFamily = Nothing.Mono, letterSpacing = 0.9.sp)
        else Text(title, color = C.Text, fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
    }
}

/** Titoletto dentro una sezione (Liste IPTV, Profili, TMDB). */
@Composable
private fun Sub(title: String) {
    VSpace(12.dp)
    if (Skin.nothing) Text(title.uppercase(), color = C.Text2, fontSize = 11.sp, fontFamily = Nothing.Mono, letterSpacing = 0.9.sp)
    else Text(title.uppercase(), color = C.Text3, fontSize = 12.sp, fontWeight = FontWeight.Bold, letterSpacing = 1.sp)
    VSpace(6.dp)
}

@Composable
private fun Info(label: String, value: String) {
    Row(Modifier.fillMaxWidth().padding(vertical = 6.dp)) {
        Text(label, color = C.Text2, modifier = Modifier.widthIn(min = 160.dp))
        Text(value, color = C.Text, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

@Composable
private fun Toggle(title: String, subtitle: String?, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(
        Modifier.fillMaxWidth().padding(vertical = 3.dp).tvClickable(focusScale = 1.01f) { onChange(!checked) }.padding(horizontal = 14.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Column(Modifier.weight(1f)) {
            Text(title, color = C.Text, fontSize = 15.sp)
            if (subtitle != null) Text(subtitle, color = C.Text3, fontSize = 12.sp)
        }
        HSpace(10.dp)
        Switch(
            checked = checked, onCheckedChange = null,
            colors = SwitchDefaults.colors(checkedTrackColor = C.Accent, uncheckedTrackColor = C.SurfaceHover),
        )
    }
}
