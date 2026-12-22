package com.carellice.iptvision.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.automirrored.filled.Sort
import androidx.compose.material.icons.automirrored.filled.ViewList
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.GridView
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.MenuDefaults
import androidx.compose.ui.graphics.Color
import com.carellice.iptvision.ListSort
import com.carellice.iptvision.Section
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Star
import androidx.compose.material.icons.filled.StarBorder
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.data.Channel
import kotlinx.coroutines.delay

/** Il riquadro da cui riprendere il focus col telecomando (categoria appena chiusa, canale in onda…). */
@Composable
internal fun Modifier.initialFocus(enabled: Boolean, tv: Boolean): Modifier {
    if (!enabled || !tv) return this
    val fr = remember { FocusRequester() }
    LaunchedEffect(Unit) { delay(80); runCatching { fr.requestFocus() } }
    return focusRequester(fr)
}

@Composable
fun ChannelRow(vm: AppViewModel, ch: Channel, playlist: List<Channel>, current: Boolean, modifier: Modifier = Modifier) {
    @Suppress("UNUSED_VARIABLE") val tick = vm.epgVersion
    val (now, next) = vm.epg.nowNext(ch)
    val fav = ch.streamId in vm.favorites
    var menu by remember { mutableStateOf(false) }
    if (menu) ChannelMenuDialog(vm, ch) { menu = false }
    Row(
        modifier.fillMaxWidth()
            .tvClickable(focusScale = 1.02f, onLongClick = { menu = true }) { vm.playChannel(ch, playlist) }
            .padding(10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Artwork(ch.logo, ch.initials, Modifier.size(width = 72.dp, height = 48.dp).clip(skinCorners(8.dp)), ContentScale.Fit, 15)
        HSpace(12.dp)
        Column(Modifier.weight(1f)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                if (ch.num > 0) { Text("${ch.num}", color = C.Text3, fontSize = 13.sp); HSpace(8.dp) }
                Text(ch.name, color = if (current) C.Accent2 else C.Text, fontWeight = FontWeight.SemiBold, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            if (now != null) {
                Text(now.title, color = C.Text2, fontSize = 13.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                VSpace(4.dp)
                ProgressLine(now.progressAt(System.currentTimeMillis() / 1000), Modifier.fillMaxWidth(0.6f))
            } else if (next != null) {
                Text("Alle ${next.timeRange.substringBefore(' ')}: ${next.title}", color = C.Text3, fontSize = 13.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
        if (vm.isTv) {
            if (fav) Icon(Icons.Default.Star, null, tint = C.Star, modifier = Modifier.size(20.dp))
        } else {
            IconButton(onClick = { vm.toggleFavorite(ch) }) {
                Icon(if (fav) Icons.Default.Star else Icons.Default.StarBorder, "Preferito", tint = if (fav) C.Star else C.Text3)
            }
        }
    }
}

/** Tenendo premuto un canale: la sua categoria nella lista e il preferito. */
@Composable
private fun ChannelMenuDialog(vm: AppViewModel, ch: Channel, onDismiss: () -> Unit) {
    val fav = ch.streamId in vm.favorites
    AlertDialog(
        onDismissRequest = onDismiss,
        modifier = Modifier.ignoreStrayOk(),
        containerColor = C.Panel,
        title = { Text(ch.name, color = C.Text) },
        text = { Text("Categoria: " + vm.categoryOf(ch), color = C.Text2) },
        confirmButton = {
            TextButton(onClick = { vm.toggleFavorite(ch); onDismiss() }) {
                Text(if (fav) "Togli dai preferiti" else "Aggiungi ai preferiti", color = C.Accent2)
            }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Chiudi", color = C.Text2) } },
    )
}

@Composable
internal fun SortButton(vm: AppViewModel, section: Section, compact: Boolean) {
    var open by remember { mutableStateOf(false) }
    val current = vm.sortOf(section)
    Box {
        Row(
            Modifier.tvClickable(shape = RoundedCornerShape(10.dp)) { open = true }.padding(horizontal = 12.dp, vertical = 9.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Icon(Icons.AutoMirrored.Filled.Sort, "Ordina", tint = C.Text2, modifier = Modifier.size(18.dp))
            if (!compact) { HSpace(8.dp); Text(current.label, color = C.Text, fontSize = 13.sp, maxLines = 1) }
        }
        DropdownMenu(expanded = open, onDismissRequest = { open = false }, containerColor = C.Panel) {
            Text("Ordina per", color = C.Text3, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp))
            ListSort.optionsFor(section).forEach { s ->
                DropdownMenuItem(
                    text = { Text(s.label, color = if (s == current) C.Accent2 else C.Text) },
                    leadingIcon = { if (s == current) Icon(Icons.Default.Check, null, tint = C.Accent2) else Box(Modifier.size(24.dp)) },
                    onClick = { vm.setSort(section, s); open = false },
                    colors = MenuDefaults.itemColors(),
                )
            }
        }
    }
}

@Composable
internal fun ViewToggle(vm: AppViewModel, section: Section) {
    val grid = vm.isGrid(section)
    Row(Modifier.clip(skinCorners(10.dp)).padding(1.dp), horizontalArrangement = Arrangement.spacedBy(4.dp)) {
        listOf(false to Icons.AutoMirrored.Filled.ViewList, true to Icons.Default.GridView).forEach { (g, icon) ->
            val sel = g == grid
            Box(
                Modifier.tvClickable(shape = RoundedCornerShape(10.dp), background = if (sel) C.AccentSoft else C.Surface) { vm.setGrid(section, g) }
                    .padding(9.dp),
            ) { Icon(icon, if (g) "Griglia" else "Elenco", tint = if (sel) (if (Skin.metro) Color.White else C.Accent) else C.Text2, modifier = Modifier.size(20.dp)) }
        }
    }
}

