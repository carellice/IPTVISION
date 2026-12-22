package com.carellice.iptvision.ui

import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.focusable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.outlined.Backspace
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.outlined.Edit
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.nativeKeyCode
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import coil.compose.AsyncImage
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.data.Profile
import com.carellice.iptvision.data.Tmdb
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/** "Scegli un profilo" sulla TV: colonna a sinistra, quello scelto è grande col nome accanto; a destra la scena di un titolo. */
@Composable
internal fun TvGate(vm: AppViewModel) {
    val mode = vm.profilePicker
    var leaving by remember { mutableStateOf(false) }
    if (mode == null && !leaving) return
    val scope = rememberCoroutineScope()
    val focus = remember { FocusRequester() }
    val out = remember { Animatable(1f) }
    var at by remember { mutableIntStateOf(vm.profiles.indexOfFirst { it.id == vm.currentProfile }.coerceAtLeast(0)) }
    var pencil by remember { mutableStateOf(false) }
    var locked by remember { mutableStateOf<Profile?>(null) }
    var pin by remember { mutableStateOf("") }
    var cap by remember { mutableIntStateOf(0) }
    var editing by remember { mutableStateOf<Profile?>(null) }
    var adding by remember { mutableStateOf(false) }
    var face by remember { mutableStateOf<Profile?>(null) }
    val i = at.coerceIn(0, vm.profiles.size)
    val who = vm.profiles.getOrNull(i)
    LaunchedEffect(editing, adding, face) { if (editing == null && !adding && face == null) { delay(60); runCatching { focus.requestFocus() } } }

    fun enter(p: Profile, code: String) {
        vm.switchProfile(p, code) {
            leaving = true
            locked = null
            scope.launch { delay(350); out.animateTo(0f, tween(450)); leaving = false; out.snapTo(1f) }
        }
    }
    fun digit(d: String) {
        val p = locked ?: return
        if (vm.profileBusy) return
        val len = p.pinLength.takeIf { it > 0 } ?: 4
        pin = digits(pin + d, len)
        if (pin.length == len) { enter(p, pin); pin = "" }
    }
    val pad = Pad(
        key = { k ->
            val code = k.nativeKeyCode
            when {
                vm.profileBusy || leaving -> {}
                locked != null -> when {
                    k == Key.Back -> { locked = null; vm.profileError = null }
                    k == Key.DirectionRight -> cap = (cap + 1).coerceAtMost(10)
                    k == Key.DirectionLeft -> cap = (cap - 1).coerceAtLeast(0)
                    code in android.view.KeyEvent.KEYCODE_0..android.view.KeyEvent.KEYCODE_9 -> digit("${code - android.view.KeyEvent.KEYCODE_0}")
                }
                k == Key.DirectionDown -> { at = (i + 1).coerceAtMost(vm.profiles.size); pencil = false }
                k == Key.DirectionUp -> { at = (i - 1).coerceAtLeast(0); pencil = false }
                k == Key.DirectionLeft -> pencil = who != null
                k == Key.DirectionRight -> pencil = false
                k == Key.Back -> if (mode == "switch") vm.openProfilePicker(false)
            }
            true
        },
        ok = {
            when {
                vm.profileBusy || leaving -> {}
                locked != null -> if (cap == 10) pin = pin.dropLast(1) else digit("${(cap + 1) % 10}")
                who == null -> { vm.profileError = null; adding = true }
                // Si modifica solo il profilo in uso; degli altri, senza PIN, l'immagine.
                pencil && who.id == vm.currentProfile -> { vm.profileError = null; editing = who }
                pencil && !who.hasPin -> face = who
                pencil -> vm.notice = "Per modificare ${who.name} entra prima nel suo profilo."
                who.hasPin -> { vm.profileError = null; pin = ""; cap = 0; locked = who }
                else -> { vm.profileError = null; enter(who, "") }
            }
        },
    )

    Box(Modifier.fillMaxSize().graphicsLayer { alpha = out.value }.background(Color.Black).remote { pad }.focusRequester(focus).focusable()) {
        Scenes(vm, i)
        Row(Modifier.padding(start = 82.dp, top = 24.dp), verticalAlignment = Alignment.CenterVertically) { Mark(28); HSpace(9.dp); NxText("D Vision", 20, 800) }
        NxText("Scegli un profilo", 12, 500, Nx.Soft, modifier = Modifier.offset(87.dp, 62.dp))
        val p0 by animateFloatAsState(i.toFloat(), Tv.move(), label = "gate")
        val all: List<Profile?> = vm.profiles + null
        // Tutti in colonna; se sono tanti scorre.
        val shift by animateFloatAsState((i - 3).coerceAtLeast(0) * 80f, Tv.move(), label = "scroll")
        Box(Modifier.fillMaxSize().graphicsLayer { translationY = -shift.dp.toPx(); alpha = if (locked != null) 0.25f else 1f }) {
            all.forEachIndexed { n, p ->
                val on = n == i
                val size by animateDpAsState(if (on) 98.dp else 65.dp, Tv.move(), label = "tile")
                // Quello scelto occupa più posto: gli altri si scostano attorno.
                val y = 92f + n * 80f + when { n < p0 -> 0f; n > p0 -> (n - p0).coerceAtMost(1f) * 33f; else -> 0f }
                Row(Modifier.offset(0.dp, y.dp).height(size), verticalAlignment = Alignment.CenterVertically) {
                    Box(Modifier.width(87.dp).padding(end = 14.dp), Alignment.CenterEnd) {
                        if (on && p != null) Box(Modifier.size(28.dp).clip(RoundedCornerShape(50)).background(if (pencil) C.Text else Color.Transparent), Alignment.Center) { Icon(Icons.Outlined.Edit, "Modifica", tint = if (pencil) Color.Black else Nx.Soft, modifier = Modifier.size(16.dp)) }
                    }
                    Box(Modifier.width(98.dp), Alignment.Center) {
                        Box(Modifier.size(size), Alignment.Center) {
                            if (p != null) ProfileTile(vm, p.id, size, 8.dp)
                            else Box(Modifier.fillMaxSize().clip(RoundedCornerShape(8.dp)).background(Color(0x66000000)).border(1.5.dp, Nx.Soft, RoundedCornerShape(8.dp)), Alignment.Center) { Icon(Icons.Default.Add, null, tint = C.Text, modifier = Modifier.size(28.dp)) }
                            if (on) Box(Modifier.fillMaxSize().border(if (pencil) 1.dp else 2.5.dp, C.Text, RoundedCornerShape(8.dp)))
                            if (on && vm.profileBusy) Box(Modifier.fillMaxSize().clip(RoundedCornerShape(8.dp)).background(Color(0x99000000)), Alignment.Center) { CircularProgressIndicator(Modifier.size(32.dp), color = C.Accent, strokeWidth = 3.dp) }
                        }
                    }
                    if (on) Column(Modifier.padding(start = 17.dp).semantics { contentDescription = (p?.name ?: "Aggiungi profilo") + if (pencil) ", modifica" else ""; liveRegion = LiveRegionMode.Polite }) {
                        Row(verticalAlignment = Alignment.CenterVertically) { NxText(p?.name ?: "Aggiungi profilo", 20, 700); if (p?.hasPin == true) { HSpace(8.dp); Icon(Icons.Default.Lock, "Con PIN", tint = Nx.Soft, modifier = Modifier.size(15.dp)) } }
                        if (locked == null) vm.profileError?.let { NxText(it, 13, color = C.Danger, lines = 2, modifier = Modifier.width(320.dp)) }
                    }
                }
            }
        }
        locked?.let { p ->
            Column(Modifier.align(Alignment.Center).clip(RoundedCornerShape(12.dp)).background(Nx.Sheet).padding(34.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                ProfileTile(vm, p.id, 64.dp, 8.dp)
                NxText("Inserisci il PIN per accedere a questo profilo", 17, 600, modifier = Modifier.padding(top = 16.dp, bottom = 20.dp))
                val len = p.pinLength.takeIf { it > 0 } ?: 4
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) { repeat(len) { n -> Box(Modifier.size(46.dp).border(if (n == pin.length) 2.dp else 1.dp, if (n == pin.length) C.Text else C.Text3, RoundedCornerShape(4.dp)), Alignment.Center) { if (n < pin.length) NxText("•", 26, 700) } } }
                VSpace(20.dp)
                Row(horizontalArrangement = Arrangement.spacedBy(3.dp)) {
                    repeat(11) { n -> KeyCap(cap == n, Modifier.width(36.dp)) { if (n == 10) Icon(Icons.AutoMirrored.Outlined.Backspace, "Cancella", tint = C.Text, modifier = Modifier.size(17.dp)) else NxText("${(n + 1) % 10}", 16, 500) } }
                }
                Box(Modifier.height(30.dp).padding(top = 10.dp)) { vm.profileError?.let { NxText(it, 13, color = C.Danger) } }
            }
        }
    }
    editing?.let { p -> EditDialog(vm, p) { editing = null } }
    if (adding) EditDialog(vm, null) { adding = false }
    face?.let { p -> AvatarPicker(vm, p) { face = null } }
}

/** Le scene dei titoli del momento: cambiano da sole e a ogni profilo. */
@Composable
private fun Scenes(vm: AppViewModel, turn: Int) {
    val list = remember(vm.tmdbRows) { vm.tmdbRows?.firstOrNull { it.top }?.items.orEmpty().take(10).withIndex().filter { it.value.backdrop != null }.shuffled() }
    var n by remember(list) { mutableIntStateOf(0) }
    LaunchedEffect(list, turn) { while (list.size > 1) { delay(9000); n++ } }
    Crossfade(if (list.isEmpty()) null else list[(n + turn) % list.size], animationSpec = tween(700), label = "scene") { pick ->
        Box(Modifier.fillMaxSize()) {
            if (pick == null) { Box(Modifier.align(Alignment.CenterEnd).padding(end = 210.dp).graphicsLayer { alpha = 0.5f }) { Mark(110) }; return@Box }
            val (art, _) = rememberArt(vm, pick.value)
            AsyncImage(Tmdb.img(pick.value.backdrop, "w1280"), null, Modifier.align(Alignment.CenterEnd).fillMaxWidth(0.88f).fillMaxHeight(), contentScale = ContentScale.Crop)
            Box(Modifier.fillMaxSize().background(Brush.horizontalGradient(0.12f to Color.Black, 0.28f to Color(0xD9000000), 0.62f to Color.Transparent)))
            Box(Modifier.fillMaxSize().background(Brush.verticalGradient(0.6f to Color.Transparent, 1f to Color(0xB3000000))))
            Column(Modifier.align(Alignment.BottomEnd).padding(end = 40.dp, bottom = 30.dp), horizontalAlignment = Alignment.End) {
                if (art?.logo != null) AsyncImage(Tmdb.img(art.logo, "w500"), pick.value.title, Modifier.widthIn(max = 220.dp).height(80.dp), contentScale = ContentScale.Fit, alignment = Alignment.BottomEnd)
                else NxText(pick.value.title, 24, 900)
                NxText("Oggi al n° ${pick.index + 1}", 13, 600, modifier = Modifier.padding(top = 10.dp))
            }
        }
    }
}
