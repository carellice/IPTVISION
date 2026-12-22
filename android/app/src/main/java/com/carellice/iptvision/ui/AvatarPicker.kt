package com.carellice.iptvision.ui

import androidx.compose.animation.core.Animatable
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.focusable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import coil.compose.AsyncImage
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.data.Avatar
import com.carellice.iptvision.data.AvatarGroup
import com.carellice.iptvision.data.Profile
import kotlinx.coroutines.delay

/** "Scegli l'immagine": una riga per film, serie o franchise, col nome del personaggio. La scelta vale su tutti i dispositivi. */
@Composable
internal fun AvatarPicker(vm: AppViewModel, p: Profile, onDismiss: () -> Unit) {
    LaunchedEffect(Unit) { vm.profileError = null; vm.loadAvatars() }
    val live = vm.profiles.firstOrNull { it.id == p.id } ?: p
    val choose = { id: String -> if (!vm.profileBusy) vm.setAvatar(p.id, id, onDismiss) }
    Dialog(onDismiss, DialogProperties(usePlatformDefaultWidth = false, decorFitsSystemWindows = false)) {
        Box(Modifier.fillMaxSize().background(Tv.Bg)) {
            val groups = vm.avatars
            when {
                groups == null -> { if (vm.profileError == null) Loading(null) else NxText(vm.profileError!!, 15, color = C.Danger, lines = 3, align = TextAlign.Center, modifier = Modifier.align(Alignment.Center).padding(40.dp)) }
                vm.isTouch -> {}
                else -> TvFaces(vm, live, groups, choose, onDismiss)
            }
            if (vm.isTouch) PhoneFaces(vm, live, groups.orEmpty(), choose, onDismiss)
        }
    }
}

@Composable
private fun PhoneFaces(vm: AppViewModel, p: Profile, groups: List<AvatarGroup>, choose: (String) -> Unit, onDismiss: () -> Unit) {
    val side = if (wide) 124.dp else 96.dp
    Column(Modifier.fillMaxSize().safeDrawingPadding()) {
        Row(Modifier.fillMaxWidth().padding(start = 4.dp, end = 16.dp, top = 6.dp, bottom = 6.dp), verticalAlignment = Alignment.CenterVertically) {
            NxIcon(Icons.AutoMirrored.Filled.ArrowBack, "Indietro", onClick = onDismiss)
            Column(Modifier.weight(1f).padding(horizontal = 8.dp)) { NxText("Scegli l'immagine", 20, 700); NxText(p.name, 14, color = Nx.Soft) }
            ProfileTile(vm, p.id, 44.dp, 8.dp)
        }
        if (groups.isNotEmpty()) vm.profileError?.let { NxText(it, 14, color = C.Danger, lines = 2, modifier = Modifier.padding(horizontal = 16.dp)) }
        LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(bottom = 32.dp)) {
            if (p.avatar != null) item { NxText("Torna alla lettera", 14, 600, C.Accent, modifier = Modifier.tap { choose("") }.padding(horizontal = 16.dp, vertical = 12.dp)) }
            items(groups, key = { it.name }) { g ->
                NxText(g.name, 18, 600, modifier = Modifier.padding(start = 16.dp, top = 18.dp, bottom = 10.dp))
                LazyRow(contentPadding = PaddingValues(horizontal = 16.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    items(g.avatars, key = { it.id }) { a ->
                        Column(Modifier.width(side).tap { choose(a.id) }, horizontalAlignment = Alignment.CenterHorizontally) {
                            Face(vm, a, Modifier.size(side), a.id == p.avatar)
                            NxText(a.name, 12, 500, Nx.Soft, lines = 2, align = TextAlign.Center, modifier = Modifier.padding(top = 6.dp))
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun Face(vm: AppViewModel, a: Avatar, modifier: Modifier, on: Boolean) {
    val shape = RoundedCornerShape(8.dp)
    AsyncImage(vm.avatarUrl(a.id), a.name, modifier.clip(shape).background(C.Surface).then(if (on) Modifier.border(3.dp, C.Accent, shape) else Modifier), contentScale = ContentScale.Crop)
}

/** Sulla TV le righe scorrono sotto un riquadro fermo, come le altre pagine. */
@Composable
private fun TvFaces(vm: AppViewModel, p: Profile, all: List<AvatarGroup>, choose: (String) -> Unit, onDismiss: () -> Unit) {
    val groups = remember(all, p.avatar == null) { if (p.avatar == null) all else listOf(AvatarGroup("In uso", listOf(Avatar(p.avatar, "Tieni questa"), Avatar("", "Torna alla lettera")))) + all }
    val focus = remember { FocusRequester() }
    var row by remember { mutableIntStateOf(0) }
    val cols = remember { mutableStateMapOf<Int, Int>() }
    LaunchedEffect(Unit) { delay(60); runCatching { focus.requestFocus() } }
    val col = cols[row] ?: 0
    val here = groups[row].avatars[col]
    val pad = Pad(key = { k ->
        when (k) {
            Key.DirectionDown -> row = (row + 1).coerceAtMost(groups.lastIndex)
            Key.DirectionUp -> row = (row - 1).coerceAtLeast(0)
            Key.DirectionRight -> cols[row] = (col + 1).coerceAtMost(groups[row].avatars.lastIndex)
            Key.DirectionLeft -> cols[row] = (col - 1).coerceAtLeast(0)
            Key.Back -> onDismiss()
        }
        true
    }, ok = { if (here.id == p.avatar) onDismiss() else choose(here.id) })
    val pos = remember { Animatable(0f) }
    LaunchedEffect(row) { pos.animateTo(row.toFloat(), Tv.move()) }
    Box(Modifier.fillMaxSize().remote { pad }.focusRequester(focus).focusable().clipToBounds()) {
        for (r in (row - 1).coerceAtLeast(0)..(row + 3).coerceAtMost(groups.lastIndex)) key(groups[r].name) {
            val g = groups[r]
            val x = remember { Animatable((cols[r] ?: 0).toFloat()) }
            LaunchedEffect(cols[r]) { x.animateTo((cols[r] ?: 0).toFloat(), Tv.move()) }
            Box(Modifier.offset { IntOffset(0, (84.dp + 206.dp * (r - pos.value)).roundToPx()) }.fillMaxWidth().graphicsLayer { val d = r - pos.value; alpha = if (d < 0) (1f + d * 2.2f).coerceIn(0f, 1f) else 1f - 0.4f * d.coerceAtMost(1f) }) {
                NxText(g.name, 16, 600, modifier = Modifier.padding(start = Tv.Edge + 1.dp))
                val c = cols[r] ?: 0
                for (i in (c - 2).coerceAtLeast(0)..(c + 8).coerceAtMost(g.avatars.lastIndex)) key(g.avatars[i].id) {
                    val a = g.avatars[i]
                    Column(Modifier.padding(top = 30.dp).offset { IntOffset((Tv.Edge + 138.dp * (i - x.value)).roundToPx(), 0) }.width(130.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                        if (a.id.isEmpty()) ProfileTile(vm, p.id, 130.dp, 8.dp, letter = true) else Face(vm, a, Modifier.size(130.dp), a.id == p.avatar)
                        NxText(a.name, 12, 600, if (r == row && i == c) C.Text else Nx.Soft, align = TextAlign.Center, modifier = Modifier.padding(top = 7.dp))
                    }
                }
            }
        }
        Box(Modifier.offset(Tv.Edge - 3.dp, 111.dp).size(136.dp).border(2.5.dp, C.Text, RoundedCornerShape(10.dp)))
        Row(Modifier.fillMaxWidth().background(Tv.Bg).padding(start = Tv.Edge, end = 26.dp, top = 18.dp, bottom = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            ProfileTile(vm, p.id, 38.dp, 6.dp)
            Column(Modifier.weight(1f).padding(start = 12.dp)) { NxText("Scegli l'immagine del profilo", 17, 700); NxText(vm.profileError ?: p.name, 12, color = if (vm.profileError != null) C.Danger else Nx.Soft) }
            Mark(28)
        }
        Box(Modifier.size(1.dp).semantics { contentDescription = "${groups[row].name}: ${here.name}"; liveRegion = LiveRegionMode.Polite })
    }
}
