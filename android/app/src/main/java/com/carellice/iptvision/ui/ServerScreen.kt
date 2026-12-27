package com.carellice.iptvision.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.ui.Alignment
import androidx.compose.ui.graphics.Color
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Dns
import androidx.compose.material.icons.filled.DownloadDone
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.widthIn
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.VpnKey
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.Icon
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.text.style.TextAlign
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.Section
import com.carellice.iptvision.Screen
import com.carellice.iptvision.data.Downloads
import com.carellice.iptvision.data.VpnGate

/**
 * "Server di casa": collega l'app a IPTVISION installato su CasaOS. Da lì passano liste, guida e
 * flussi, e preferiti e posizioni sono quelli dell'account del server.
 */
@Composable
fun ServerDialog(vm: AppViewModel) {
    if (!vm.serverDialog) return
    var address by rememberSaveable { mutableStateOf(vm.settings.homeServer ?: "") }
    var user by rememberSaveable { mutableStateOf("") }
    var pass by rememberSaveable { mutableStateOf("") }
    var invite by rememberSaveable { mutableStateOf("") }
    var register by rememberSaveable { mutableStateOf(false) }
    val connect = { vm.connectServer(address, user, pass, register, invite) }

    Dialog(onDismissRequest = { if (!vm.serverBusy) { vm.serverDialog = false; vm.serverError = null } }, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Column(
            Modifier.padding(24.dp).fillMaxWidth().clip(skinCorners(18.dp)).material(C.Panel)
                .verticalScroll(rememberScrollState()).padding(20.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text("Server di casa", color = C.Text, fontSize = 20.sp, fontWeight = FontWeight.Bold)
            Text(
                "Collega l'app a D Vision sul tuo server CasaOS: canali, film e serie passeranno da lì, " +
                    "e preferiti e Continua a guardare saranno gli stessi su ogni dispositivo.",
                color = C.Text2, fontSize = 13.sp,
            )
            Field(address, { address = it }, "Indirizzo del server", "http://192.168.1.10:8765", KeyboardType.Uri)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Pill("Ho già un account", !register) { register = false }
                Pill("Creane uno", register) { register = true }
            }
            Field(user, { user = it }, "Nome utente", null, KeyboardType.Text)
            Field(pass, { pass = it }, "Password", null, KeyboardType.Password, password = true, done = if (register) null else connect)
            if (register) Field(invite, { invite = it }, "Codice invito", "se il server lo chiede", KeyboardType.Text, done = connect)
            vm.serverError?.let { Text(it, color = C.Danger, fontSize = 14.sp) }
            if (vm.serverBusy) Loading("Collegamento in corso…", Modifier.fillMaxWidth().padding(8.dp))
            else ActionButton("Collega il server", Icons.Default.Dns, primary = true, modifier = Modifier.fillMaxWidth()) { connect() }
            Text(
                "Dentro casa basta l'indirizzo IP del server con la porta (http://…). Fuori casa usa l'indirizzo Tailscale (https://…ts.net). " +
                    "Lo trovi anche in D Vision nel browser, in Impostazioni → Server di casa.",
                color = C.Text3, fontSize = 12.sp,
            )
        }
    }
}

/** Il server di casa non risponde: non si chiude, sparisce da solo quando torna. Intanto si guardano solo i titoli scaricati. */
@Composable
fun ServerDownDialog(vm: AppViewModel) {
    if (!vm.showServerDown) return
    val offline = vm.isTouch && vm.downloads.items.any { it.state == Downloads.State.Done }
    Dialog(onDismissRequest = {}, properties = DialogProperties(dismissOnBackPress = false, dismissOnClickOutside = false)) {
        Column(
            Modifier.fillMaxWidth().widthIn(max = 420.dp).clip(skinCorners(18.dp)).material(C.Panel).padding(20.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text("Server non raggiungibile", color = C.Text, fontSize = 20.sp, fontWeight = FontWeight.Bold)
            Text(
                "D Vision non riesce a collegarsi al server di casa (${vm.settings.homeServer}). " +
                    "Controlla che sia acceso e che questo dispositivo sia nella stessa rete o su Tailscale.",
                color = C.Text2, fontSize = 14.sp,
            )
            Text(
                "Riprovo da solo ogni pochi secondi: appena il server risponde, questo avviso si chiude." +
                    if (offline) " Intanto puoi guardare i titoli scaricati." else "",
                color = C.Text2, fontSize = 14.sp,
            )
            if (offline) ActionButton("Vai ai download", Icons.Default.DownloadDone, primary = true, modifier = Modifier.fillMaxWidth()) {
                vm.backToHome()
                vm.section = Section.Downloads
            }
        }
    }
}

/** "Solo con VPN" con la VPN di D Net spenta: non si chiude, sparisce da solo quando si accende. Restano solo le impostazioni. */
@Composable
fun VpnBlockDialog(vm: AppViewModel) {
    if (!vm.showVpnBlock) return
    val context = androidx.compose.ui.platform.LocalContext.current
    val first = remember { FocusRequester() }
    val open = VpnGate.openDNet
    Dialog(onDismissRequest = {}, properties = DialogProperties(dismissOnBackPress = false, dismissOnClickOutside = false)) {
        Column(
            Modifier.fillMaxWidth().widthIn(max = 420.dp).clip(skinCorners(18.dp)).material(C.Panel).padding(20.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text("VPN spenta", color = C.Text, fontSize = 20.sp, fontWeight = FontWeight.Bold)
            Text(
                when {
                    open == null -> "«Solo con VPN» è acceso ma D Net non è installata: D Vision non si collega a niente."
                    VpnGate.outdated -> "«Solo con VPN» è acceso ma questa D Net non dice se la VPN è accesa: aggiornala alla versione 0.19.0."
                    else -> "«Solo con VPN» è acceso: D Vision non si collega a niente finché in D Net non accendi Surfshark o Proton VPN."
                },
                color = C.Text2, fontSize = 14.sp,
            )
            Text("Appena la VPN è accesa, questo avviso si chiude. Se adesso non la vuoi, spegni «Solo con VPN» nelle impostazioni.", color = C.Text2, fontSize = 14.sp)
            if (open != null) ActionButton("Apri D Net", Icons.Default.VpnKey, primary = true, modifier = Modifier.fillMaxWidth().focusRequester(first)) { context.startActivity(open) }
            val last = if (open == null) Modifier.fillMaxWidth().focusRequester(first) else Modifier.fillMaxWidth()
            // Dalla schermata di accesso le impostazioni non si raggiungono.
            if (vm.screen == Screen.Login) ActionButton("Spegni «Solo con VPN»", Icons.Default.Settings, modifier = last) { VpnGate.enabled = false }
            else ActionButton("Impostazioni", Icons.Default.Settings, modifier = last) { vm.openVpnSettings() }
        }
        LaunchedEffect(Unit) { if (vm.isTv) runCatching { first.requestFocus() } }
    }
}
