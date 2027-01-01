package com.carellice.iptvision.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.PlaylistAdd
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Bookmark
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.Checklist
import androidx.compose.material.icons.filled.EventRepeat
import androidx.compose.material.icons.outlined.Edit
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.carellice.iptvision.AUTO_QUALITY
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.data.Playlist

private const val MaxName = 40

/** In quali playlist va il titolo o il canale, quella da rinominare o eliminare, "Segna come" e la qualità con cui partire. */
@Composable
fun PlaylistDialogs(vm: AppViewModel) {
    vm.qualityAsk?.let { q -> FormDialog("Scegli la qualità", { vm.qualityAsk = null }) { ChooseQuality(vm, q) } }
    vm.markPick?.let { t -> FormDialog("Segna come", { vm.markPick = null }) { ChooseMark(vm, t) } }
    vm.playlistPick?.let { t -> FormDialog("Aggiungi a una playlist", { vm.playlistPick = null }) { Choose(vm, t) } }
    // Eliminata nel frattempo da un altro dispositivo: la finestra si chiude da sé.
    vm.playlistEdit?.let { id -> vm.playlists().firstOrNull { it.id == id } }?.let { p -> FormDialog("Modifica playlist", { vm.playlistEdit = null }) { Edit(vm, p) } }
}

@Composable
private fun ChooseQuality(vm: AppViewModel, q: AppViewModel.QualityAsk) {
    Column(Modifier.ignoreStrayOk(), Arrangement.spacedBy(8.dp)) {
        Text(q.name, color = C.Text2, fontSize = 14.sp, maxLines = 2, overflow = TextOverflow.Ellipsis)
        (listOf(AUTO_QUALITY to "Automatica") + q.choices).forEachIndexed { i, (quality, label) ->
            Column(Modifier.fillMaxWidth().initialFocus(i == 0, vm.isTv).tvClickable(focusScale = 1.02f) { vm.chooseQuality(quality) }.padding(horizontal = 14.dp, vertical = 11.dp)) {
                Text(label, color = C.Text, fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
                if (quality == AUTO_QUALITY) Text("La sceglie dalla velocità della connessione", color = C.Text2, fontSize = 12.sp)
            }
        }
        ActionButton("Annulla", null, modifier = Modifier.fillMaxWidth()) { vm.qualityAsk = null }
    }
}

/** L'icona dello stato di un titolo; "Da vedere" si vede già dalla spunta di "La mia lista". */
internal fun markIcon(m: AppViewModel.Mark?) = when (m) {
    AppViewModel.Mark.Seen -> Icons.Default.CheckCircle
    AppViewModel.Mark.Again -> Icons.Default.EventRepeat
    else -> Icons.Default.Checklist
}

@Composable
private fun ChooseMark(vm: AppViewModel, t: AppViewModel.MarkPick) {
    val now = vm.markOf(t)
    val ep = t.episode
    Column(Modifier.ignoreStrayOk(), Arrangement.spacedBy(8.dp)) {
        Text(if (ep == null) t.name else "${t.name} · ${ep.label} ${ep.displayTitle}", color = C.Text2, fontSize = 14.sp, maxLines = 2, overflow = TextOverflow.Ellipsis)
        AppViewModel.Mark.entries.forEachIndexed { i, m ->
            // Jellyfin non ha "Da rivedere".
            if (m == AppViewModel.Mark.Again && t.onJellyfin) return@forEachIndexed
            val on = now == m
            val (label, about) = when (m) {
                AppViewModel.Mark.Seen -> "Visto" to if (ep != null) "Come se lo avessi guardato fino alla fine" else if (t.movie != null) "Esce da La mia lista e da Continua a guardare" else "Tutti gli episodi, fino all'ultimo uscito"
                AppViewModel.Mark.ToSee -> "Da vedere" to if (ep != null) "Da capo, con la serie in La mia lista" else "Va in La mia lista"
                AppViewModel.Mark.Again -> "Da rivedere" to if (ep != null) "Resta segnato nell'elenco degli episodi" else "Ha la sua riga in Il mio D Vision"
            }
            Row(
                Modifier.fillMaxWidth().initialFocus(i == 0, vm.isTv).tvClickable(focusScale = 1.02f) { vm.toggleMark(t, m) }
                    .semantics { stateDescription = if (on) "Attivo" else "Non attivo" }.padding(horizontal = 14.dp, vertical = 11.dp),
                Arrangement.spacedBy(14.dp), Alignment.CenterVertically,
            ) {
                Icon(if (m == AppViewModel.Mark.ToSee) Icons.Default.Bookmark else markIcon(m), null, tint = if (on) C.Accent else C.Text2, modifier = Modifier.size(24.dp))
                Column {
                    Text(label, color = if (on) C.Accent else C.Text, fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
                    Text(about, color = C.Text2, fontSize = 12.sp)
                }
            }
        }
        if (ep == null && !t.onJellyfin) ActionButton("Scegli una playlist", Icons.AutoMirrored.Filled.PlaylistAdd, modifier = Modifier.fillMaxWidth()) { vm.markPick = null; t.movie?.let(vm::choosePlaylists) ?: vm.choosePlaylists(t.series!!) }
        ActionButton("Fatto", null, primary = true, modifier = Modifier.fillMaxWidth()) { vm.markPick = null }
    }
}

@Composable
private fun Choose(vm: AppViewModel, t: AppViewModel.PlaylistPick) {
    var name by remember { mutableStateOf("") }
    val lists = vm.playlistsFor(t)
    val none = remember { lists.isEmpty() }
    val make = { vm.addToPlaylist(name, t); name = "" }
    Column(Modifier.ignoreStrayOk(), Arrangement.spacedBy(12.dp)) {
        Text(t.name, color = C.Text2, fontSize = 14.sp, maxLines = 2, overflow = TextOverflow.Ellipsis)
        lists.forEachIndexed { i, p ->
            val on = t.keys.any { it in p.items }
            Row(verticalAlignment = Alignment.CenterVertically) {
                Row(
                    Modifier.weight(1f).initialFocus(i == 0 && !none, vm.isTv).tvClickable(focusScale = 1.02f) { vm.togglePlaylist(p, t) }
                        .semantics { stateDescription = if (on) "Aggiunto" else "Non aggiunto" }.padding(horizontal = 14.dp, vertical = 12.dp),
                    Arrangement.spacedBy(12.dp), Alignment.CenterVertically,
                ) {
                    Icon(if (on) Icons.Default.CheckCircle else Icons.Default.Add, null, tint = if (on) C.Accent else C.Text2, modifier = Modifier.size(22.dp))
                    Text(p.name, color = C.Text, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
                Box(Modifier.padding(start = 4.dp).size(44.dp).tvClickable(CircleShape, background = Color.Transparent) { vm.playlistEdit = p.id }, Alignment.Center) {
                    Icon(Icons.Outlined.Edit, "Modifica playlist ${p.name}", tint = C.Text2, modifier = Modifier.size(20.dp))
                }
            }
        }
        Field(name, { name = it.take(MaxName) }, "Nuova playlist", if (t.isChannel) "Per esempio: Calcio, Notizie…" else "Per esempio: Marvel, Horror…", KeyboardType.Text, done = make, autoFocus = none)
        ActionButton("Crea e aggiungi", Icons.Default.Add, primary = true, modifier = Modifier.fillMaxWidth()) { make() }
        ActionButton("Fatto", null, modifier = Modifier.fillMaxWidth()) { vm.playlistPick = null }
    }
}

@Composable
private fun Edit(vm: AppViewModel, p: Playlist) {
    var name by remember { mutableStateOf(p.name) }
    var removing by remember { mutableStateOf(false) }
    val close = { vm.playlistEdit = null }
    val save = { if (vm.renamePlaylist(p.id, name)) close() }
    Field(name, { name = it.take(MaxName) }, "Nome", null, KeyboardType.Text, done = save)
    ActionButton("Salva", null, primary = true, modifier = Modifier.fillMaxWidth().initialFocus(true, vm.isTv)) { save() }
    ActionButton("Elimina playlist", null, modifier = Modifier.fillMaxWidth()) { removing = true }
    if (removing) FormDialog("Eliminare ${p.name}?", { removing = false }) {
        Text("Canali, film e serie restano al loro posto: va via solo la playlist.", color = C.Text2, fontSize = 14.sp)
        ActionButton("Elimina", null, primary = true, modifier = Modifier.fillMaxWidth()) { close(); vm.deletePlaylist(p.id) }
        ActionButton("Annulla", null, modifier = Modifier.fillMaxWidth().initialFocus(true, vm.isTv)) { removing = false }
    }
}
