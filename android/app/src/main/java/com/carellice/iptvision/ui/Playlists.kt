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
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.CheckCircle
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
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.data.Playlist

private const val MaxName = 40

/** Si aprono tenendo premuto il + di "La mia lista": in quali playlist va il titolo o il canale, e quella da rinominare o eliminare. */
@Composable
fun PlaylistDialogs(vm: AppViewModel) {
    vm.playlistPick?.let { t -> FormDialog("Aggiungi a una playlist", { vm.playlistPick = null }) { Choose(vm, t) } }
    // Eliminata nel frattempo da un altro dispositivo: la finestra si chiude da sé.
    vm.playlistEdit?.let { id -> vm.playlists().firstOrNull { it.id == id } }?.let { p -> FormDialog("Modifica playlist", { vm.playlistEdit = null }) { Edit(vm, p) } }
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
