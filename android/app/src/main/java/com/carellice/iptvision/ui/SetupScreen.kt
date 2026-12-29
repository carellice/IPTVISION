package com.carellice.iptvision.ui

import android.graphics.Bitmap
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowBack
import androidx.compose.material.icons.filled.Send
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.data.SetupReceiver
import com.google.zxing.BarcodeFormat
import com.google.zxing.EncodeHintType
import com.google.zxing.qrcode.QRCodeWriter
import java.net.URI

/** "Copia dal telefono": sulla TV il codice da inquadrare, sul telefono la conferma prima di mandare la configurazione. */
@Composable
fun SetupDialogs(vm: AppViewModel) {
    if (vm.setupDialog) ReceiveDialog(vm)
    vm.setupTo?.let { SendDialog(vm, it) }
}

@Composable
private fun ReceiveDialog(vm: AppViewModel) {
    val view = LocalView.current
    val receiver = remember { runCatching { SetupReceiver { o -> view.post { vm.receiveSetup(o) } } }.getOrNull() }
    DisposableEffect(Unit) { onDispose { receiver?.close() } }
    val url = receiver?.url
    Panel("Copia dal telefono", { vm.setupDialog = false; vm.serverError = null }) {
        Text(
            if (url == null) "Collega la TV alla rete di casa e riprova."
            else "Inquadra il codice con la fotocamera del telefono o del tablet Android dove D Vision è già configurata, sulla stessa rete Wi-Fi, e tocca «Copia da questo telefono».",
            color = C.Text2, fontSize = 14.sp,
        )
        if (url != null) {
            val code = remember(url) { qr(url).asImageBitmap() }
            Image(code, "Codice QR da inquadrare", Modifier.align(Alignment.CenterHorizontally).clip(skinCorners(12.dp)).background(Color.White).padding(6.dp).size(180.dp))
            Text(url, color = C.Text3, fontSize = 12.sp, textAlign = TextAlign.Center, modifier = Modifier.fillMaxWidth())
        }
        vm.serverError?.let { Text(it, color = C.Danger, fontSize = 14.sp) }
        if (vm.serverBusy) Loading("Copio la configurazione…", Modifier.fillMaxWidth().padding(8.dp))
        else FirstButton { ActionButton("Annulla", Icons.Default.ArrowBack, modifier = it) { vm.setupDialog = false; vm.serverError = null } }
    }
}

@Composable
private fun SendDialog(vm: AppViewModel, to: String) = Panel("Copia la configurazione", { if (!vm.setupBusy) vm.setupTo = null }) {
    Text(
        "Il dispositivo che mostra il codice (${URI(to).host}) prende da questo telefono " +
            (if (vm.settings.homeServer != null) "il collegamento al server di casa" else "le liste IPTV, con le password,") +
            " e le opzioni dei canali, al posto di quelle che ha.",
        color = C.Text2, fontSize = 14.sp,
    )
    Text("Continua solo se hai appena inquadrato il codice sulla tua TV o sul tuo PC.", color = C.Text2, fontSize = 14.sp)
    if (vm.setupBusy) Loading("Invio…", Modifier.fillMaxWidth().padding(8.dp))
    else {
        ActionButton("Invia", Icons.Default.Send, primary = true, modifier = Modifier.fillMaxWidth()) { vm.sendSetup() }
        ActionButton("Annulla", Icons.Default.ArrowBack, modifier = Modifier.fillMaxWidth()) { vm.setupTo = null }
    }
}

@Composable
private fun Panel(title: String, close: () -> Unit, content: @Composable ColumnScope.() -> Unit) = Dialog(onDismissRequest = close) {
    Column(
        Modifier.fillMaxWidth().widthIn(max = 420.dp).clip(skinCorners(18.dp)).material(C.Panel).verticalScroll(rememberScrollState()).padding(20.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Text(title, color = C.Text, fontSize = 20.sp, fontWeight = FontWeight.Bold)
        content()
    }
}

/** Col telecomando il fuoco parte dal pulsante, anche quando torna dopo un'attesa. */
@Composable
private fun FirstButton(button: @Composable (Modifier) -> Unit) {
    val first = remember { FocusRequester() }
    button(Modifier.fillMaxWidth().focusRequester(first))
    LaunchedEffect(Unit) { runCatching { first.requestFocus() } }
}

private fun qr(text: String): Bitmap {
    val m = QRCodeWriter().encode(text, BarcodeFormat.QR_CODE, 512, 512, mapOf(EncodeHintType.MARGIN to 1))
    return Bitmap.createBitmap(IntArray(m.width * m.height) { if (m[it % m.width, it / m.width]) 0xFF050505.toInt() else -1 }, m.width, m.height, Bitmap.Config.ARGB_8888)
}
