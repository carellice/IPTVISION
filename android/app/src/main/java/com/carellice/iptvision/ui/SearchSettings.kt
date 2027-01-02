package com.carellice.iptvision.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.horizontalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Dns
import androidx.compose.material.icons.filled.LinkOff
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Logout
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.material.icons.filled.KeyboardArrowUp
import androidx.compose.material.icons.filled.List
import androidx.compose.material.icons.filled.QrCode2
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.SystemUpdate
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import kotlinx.coroutines.launch
import androidx.compose.runtime.getValue
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.data.TextHelpers
import com.carellice.iptvision.data.UpdateService
import com.carellice.iptvision.data.VpnGate

// ---------- Ricerca unica: canali, film e serie insieme ----------

@Composable
fun SettingsSection(vm: AppViewModel) {
    @Suppress("UNUSED_VARIABLE") val sv = vm.settingsVersion // le preferenze non sono osservabili: si ridisegna a ogni modifica
    val scroll = rememberScrollState()
    ScrollTopEffect(vm) { scroll.scrollTo(0) }
    Column(Modifier.fillMaxSize().verticalScroll(scroll).widthIn(max = 760.dp)) {
        SectionTitle("Impostazioni")
        VSpace(8.dp)

        Group("Account e server") {
        Sub("Account IPTV")
        Info("Server", vm.settings.server ?: "")
        Info("Utente", vm.settings.username ?: "")
        vm.settings.activeList?.let { Info("Scadenza", expiryText(it.expiresAt)) }
        ListsGroup(vm)
        if (vm.isTv) ActionButton("Copia dal telefono", Icons.Default.QrCode2, modifier = Modifier.padding(vertical = 6.dp)) { vm.serverError = null; vm.setupDialog = true }
        ActionButton("Esci dall'account", Icons.Default.Logout, modifier = Modifier.padding(vertical = 6.dp)) { vm.logout() }
        Sub("Server di casa")
        ServerGroup(vm)
        ProfilesGroup(vm) { Sub(it) }
        TmdbGroup(vm)
        JellyfinGroup(vm)
        }

        // Tutti gli interruttori in un elenco solo, in ordine alfabetico.
        Group("Opzioni") {
        Toggle("Cerca aggiornamenti all'avvio", null, vm.settings.autoCheckUpdates) {
            vm.settings.autoCheckUpdates = it
            vm.refreshUi()
        }
        Toggle("Elenco unico dei canali", "Come il digitale terrestre: niente categorie, ogni canale una volta sola.", vm.settings.singleChannelList) {
            vm.setSingleChannelList(it)
        }
        Toggle("Formato HLS per la TV in diretta", "Prova a cambiarlo solo se un canale non parte: di solito MPEG-TS è più stabile.", vm.settings.outputFormat == "m3u8") {
            vm.settings.outputFormat = if (it) "m3u8" else "ts"
            vm.refreshUi()
        }
        if (!vm.isTv) Toggle("Gesti per volume e luminosità", "Nel player trascina in verticale: a destra il volume, a sinistra la luminosità.", vm.settings.playerGestures) {
            vm.settings.playerGestures = it
            vm.refreshUi()
        }
        Toggle("Nascondi XXX", "Toglie canali, film e serie delle categorie con XXX nel nome, anche da Tutti e dalla ricerca.", vm.settings.hideAdult) {
            vm.setHideAdult(it)
        }
        Toggle("Qualità automatica", "Misura la connessione e sceglie la qualità che regge: canali, film ed episodi. Spenta, la qualità si chiede prima di ogni riproduzione.", vm.settings.speedTest) {
            vm.settings.speedTest = it
            vm.refreshUi()
        }
        Toggle("Riparti dall'ultimo canale", "All'apertura riprende il canale che stavi guardando.", vm.settings.autoPlayLastChannel) {
            vm.settings.autoPlayLastChannel = it
            vm.refreshUi()
        }
        if (!vm.isTv) Toggle("Scarica solo con il Wi-Fi", "Con la rete mobile i download aspettano il Wi-Fi.", vm.downloads.wifiOnly) {
            vm.downloads.wifiOnly = it
            vm.refreshUi()
        }
        if (VpnGate.installed || VpnGate.enabled) Toggle(
            "Solo con VPN",
            if (VpnGate.outdated) "Aggiorna D Net alla versione 0.19.0 per usarlo." else "D Vision si collega solo mentre D Net ha accesa Surfshark o Proton VPN. Se si spegne, si ferma tutto.",
            VpnGate.enabled,
        ) {
            VpnGate.enabled = it
            vm.refreshUi()
        }
        Toggle("Un canale per tutte le qualità", "\"Rai 1 FHD\" e \"Rai 1 HD\" diventano \"Rai 1\"; la qualità si sceglie nel player.", vm.settings.groupQualities) {
            vm.setGroupQualities(it)
        }
        }

        Group("App") {
        Info("Versione", UpdateService.currentVersion)
        val u = vm.update
        if (u != null) {
            Text("Disponibile D Vision ${u.version}", color = C.Accent2, fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(top = 8.dp))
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
        if (vm.client != null) {
            ActionButton("Ricarica tutto dalla playlist", Icons.Default.Refresh, modifier = Modifier.padding(vertical = 6.dp)) { vm.reloadEverything() }
            Text("Riscarica film, serie e canali live, senza la copia salvata. Utile se una sezione resta vuota.", color = C.Text3, fontSize = 12.sp)
        }
        vm.reload?.let { (step, p) -> ReloadDialog(step, p) }
        }
        VSpace(8.dp)
        Text(
            "D Vision è solo un lettore e non contiene canali. Va usato con un servizio IPTV a cui si ha diritto di accedere.",
            color = C.Text3, fontSize = 12.sp,
        )
        VSpace(24.dp)
    }
}

/** La chiave TMDB: con il server di casa è dell'account, e la ricevono tutti i dispositivi collegati. */
@Composable
private fun TmdbGroup(vm: AppViewModel) {
    Sub("Copertine e tendenze (TMDB)")
    Text(
        "Con una chiave di themoviedb.org (\"Chiave API\" o \"Token di accesso in lettura\", nel tuo profilo TMDB alla voce API) " +
            "film e serie hanno copertine, tendenze e generi. Con il server di casa vale per tutti i dispositivi.",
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
                    com.carellice.iptvision.data.Tmdb.check(value.trim())
                    vm.setTmdb(value.trim())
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

/** Il Jellyfin di chi usa l'app: collegato, compare la sua pagina; col server di casa ogni profilo ha il suo. */
@Composable
private fun JellyfinGroup(vm: AppViewModel) {
    Sub("Jellyfin")
    val home = vm.settings.homeServer != null
    val account = vm.jellyfin?.account
    val context = androidx.compose.ui.platform.LocalContext.current
    if (account != null) {
        Info("Server", account.serverName)
        Info("Indirizzo", account.url)
        Info("Utente", account.username)
        vm.jellyfinError?.let { Text(it, color = C.Danger, fontSize = 14.sp, modifier = Modifier.padding(top = 6.dp)) }
        Row(horizontalArrangement = Arrangement.spacedBy(10.dp), modifier = Modifier.padding(vertical = 6.dp)) {
            ActionButton("Apri Jellyfin", Icons.Default.PlayArrow) { vm.section = com.carellice.iptvision.Section.Jellyfin }
            ActionButton("Scollega", Icons.Default.LinkOff) { vm.disconnectJellyfin() }
        }
        return
    }
    Text(
        "Hai già un server Jellyfin? Collegalo e i suoi film e le sue serie avranno una pagina tutta loro" +
            (if (home) ", su tutti i dispositivi dove usi questo profilo. Ogni profilo collega la sua utenza: gli altri non la vedono. " else ". ") +
            "La password serve solo per entrare e non viene salvata; quello che guardi e i preferiti restano in Jellyfin.",
        color = C.Text3, fontSize = 13.sp, modifier = Modifier.padding(vertical = 4.dp),
    )
    var url by androidx.compose.runtime.saveable.rememberSaveable { androidx.compose.runtime.mutableStateOf("") }
    var user by androidx.compose.runtime.saveable.rememberSaveable { androidx.compose.runtime.mutableStateOf("") }
    var pass by remember { androidx.compose.runtime.mutableStateOf("") }
    val connect = {
        vm.connectJellyfin(url, user, pass) {
            android.widget.Toast.makeText(context, "Jellyfin collegato: ha una pagina tutta sua", android.widget.Toast.LENGTH_SHORT).show()
        }
    }
    Column(Modifier.widthIn(max = 520.dp).padding(top = 6.dp), Arrangement.spacedBy(6.dp)) {
        Field(url, { url = it }, "Indirizzo", "192.168.1.10:8096", androidx.compose.ui.text.input.KeyboardType.Uri)
        Field(user, { user = it }, "Nome utente di Jellyfin", null, androidx.compose.ui.text.input.KeyboardType.Text)
        Field(pass, { pass = it }, "Password di Jellyfin", null, androidx.compose.ui.text.input.KeyboardType.Password, password = true, done = connect)
    }
    vm.jellyfinError?.let { Text(it, color = C.Danger, fontSize = 14.sp, modifier = Modifier.padding(top = 6.dp)) }
    ActionButton(if (vm.jellyfinBusy) "Collego…" else "Collega", Icons.Default.Check, primary = true, modifier = Modifier.padding(vertical = 6.dp)) { connect() }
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
        vm.serverError ?: if (synced != null) "Liste, preferiti e Continua a guardare passano dal server; canali, film e serie arrivano dal provider su questo dispositivo. Aggiornato alle ${TextHelpers.clock(synced / 1000)}."
        else "Liste, preferiti e Continua a guardare passano dal server; canali, film e serie arrivano dal provider su questo dispositivo.",
        color = if (vm.serverError != null) C.Danger else C.Text3, fontSize = 13.sp, modifier = Modifier.padding(vertical = 4.dp),
    )
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp), modifier = Modifier.padding(vertical = 6.dp)) {
        ActionButton("Aggiorna ora", Icons.Default.Refresh) { vm.pullServer(force = true) }
        ActionButton("Scollega il server", Icons.Default.LinkOff) { vm.disconnectServer() }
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

/** Una sezione a fisarmonica, chiusa all'inizio: un tocco sul titolo la apre o la chiude. */
@Composable
private fun Group(title: String, content: @Composable androidx.compose.foundation.layout.ColumnScope.() -> Unit) {
    var open by androidx.compose.runtime.saveable.rememberSaveable { androidx.compose.runtime.mutableStateOf(false) }
    Row(
        Modifier.fillMaxWidth().padding(top = 10.dp).tvClickable(focusScale = 1.01f) { open = !open }.padding(horizontal = 16.dp, vertical = 14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (Skin.nothing) Text(title.uppercase(), color = C.Text, fontSize = 14.sp, fontFamily = Nothing.Mono, letterSpacing = 0.9.sp, modifier = Modifier.weight(1f))
        else Text(title, color = C.Text, fontSize = 19.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f))
        Icon(if (open) Icons.Default.KeyboardArrowUp else Icons.Default.KeyboardArrowDown, null, tint = C.Text2)
    }
    if (open) Column(Modifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 4.dp), content = content)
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

/** Ricarica completa: non si chiude (né col tasto Indietro né toccando fuori) finché non ha finito. */
@Composable
private fun ReloadDialog(step: String, progress: Float) {
    androidx.compose.ui.window.Dialog(
        onDismissRequest = {},
        properties = androidx.compose.ui.window.DialogProperties(dismissOnBackPress = false, dismissOnClickOutside = false),
    ) {
        Column(
            Modifier.widthIn(max = 420.dp).fillMaxWidth().clip(RoundedCornerShape(16.dp)).background(C.Panel).padding(24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text("Ricarico tutto dalla playlist", color = C.Text, fontSize = 18.sp, fontWeight = FontWeight.SemiBold)
            Text(step, color = C.Text2, fontSize = 14.sp)
            LinearProgressIndicator(progress = { progress }, color = C.Accent, trackColor = C.StrokeStrong, modifier = Modifier.fillMaxWidth())
            Text("${(progress * 100).toInt()}% · aspetta la fine, non chiudere l'app", color = C.Text3, fontSize = 12.sp)
        }
    }
}
