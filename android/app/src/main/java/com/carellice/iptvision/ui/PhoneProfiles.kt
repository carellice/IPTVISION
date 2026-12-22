package com.carellice.iptvision.ui

import androidx.activity.compose.BackHandler
import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Close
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
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import coil.compose.AsyncImage
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.data.Profile
import com.carellice.iptvision.data.Tmdb
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

// "Scegli il tuo profilo" di telefono e tablet: la locandina di un titolo, la collina di luce e i profili sopra;
// quello toccato vola al centro mentre il resto si spegne, poi si apre la home.

/** Un colore della palette per ogni profilo, come nella PWA. */
private val tiles = listOf(
    listOf(Color(0xFFFFD84D), Color(0xFFFFB800)), listOf(Color(0xFFFF9B85), Color(0xFFFF7A5C)), listOf(Color(0xFFFFFAF0), Color(0xFFD8C9A4)),
    listOf(Color(0xFFB8AA8D), Color(0xFF7E7461)), listOf(Color(0xFFFFB800), Color(0xFFC97A1A)),
)

@Composable
internal fun ProfileTile(vm: AppViewModel, id: Int, size: Dp, radius: Dp, modifier: Modifier = Modifier, letter: Boolean = false) {
    val i = vm.profiles.indexOfFirst { it.id == id }.coerceAtLeast(0)
    val p = vm.profiles.firstOrNull { it.id == id }
    Box(modifier.size(size).clip(RoundedCornerShape(radius)).background(Brush.linearGradient(tiles[i % tiles.size])), Alignment.Center) {
        NxText((p?.name ?: "D").take(1).uppercase(), (size.value * 0.5f).toInt(), 800, C.OnAccent)
        if (p?.avatar != null && !letter) AsyncImage(vm.avatarUrl(p.avatar), null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop)
    }
}

@Composable
internal fun PhoneGate(vm: AppViewModel) {
    var flying by remember { mutableStateOf<Pair<Profile, Offset>?>(null) }
    val mode = vm.profilePicker
    if (mode == null && flying == null) return
    val fly = remember { Animatable(0f) }
    val out = remember { Animatable(1f) }
    val scope = rememberCoroutineScope()
    var manage by remember { mutableStateOf(vm.managingProfiles) }
    var locked by remember { mutableStateOf<Pair<Profile, Offset>?>(null) }
    var editing by remember { mutableStateOf<Profile?>(null) }
    var adding by remember { mutableStateOf(false) }
    var face by remember { mutableStateOf<Profile?>(null) }
    LaunchedEffect(Unit) { vm.managingProfiles = false }

    suspend fun land(ok: Boolean) {
        if (ok) { delay(500); out.animateTo(0f, tween(350)) }
        flying = null
        fly.snapTo(0f); out.snapTo(1f)
    }
    fun enter(p: Profile, from: Offset, pin: String) {
        // Col PIN si vola solo quando è giusto: se è sbagliato si resta lì con l'errore.
        if (pin.isNotEmpty()) {
            vm.switchProfile(p, pin) { locked = null; flying = p to from; scope.launch { fly.animateTo(1f, tween(480, easing = Nx.Ease)); land(true) } }
            return
        }
        flying = p to from
        scope.launch {
            var ok = false
            vm.switchProfile(p, pin) { ok = true }
            val move = launch { fly.animateTo(1f, tween(480, easing = Nx.Ease)) }
            while (!ok && vm.profileError == null) delay(40)
            if (ok) move.join() else move.cancel()
            land(ok)
        }
    }
    fun pick(p: Profile, from: Offset) {
        vm.profileError = null
        when {
            // Si modifica solo il profilo in uso; degli altri, senza PIN, l'immagine.
            manage && p.id == vm.currentProfile -> editing = p
            manage && !p.hasPin -> face = p
            manage -> vm.notice = "Per modificare ${p.name} entra prima nel suo profilo."
            p.hasPin -> locked = p to from
            else -> enter(p, from, "")
        }
    }

    BackHandler(mode != null) {
        when { flying != null -> {}; locked != null -> locked = null; manage -> manage = false; mode == "switch" -> vm.openProfilePicker(false) }
    }

    BoxWithConstraints(Modifier.fillMaxSize().graphicsLayer { alpha = out.value }.background(Color.Black).pointerInput(Unit) {}) {
        val w = maxWidth
        val h = maxHeight
        val tile = if (wide) 92.dp else 72.dp
        val perRow = if (wide) 6 else 3
        Box(Modifier.fillMaxSize().graphicsLayer { alpha = 1f - (fly.value * 1.6f).coerceAtMost(1f) }) {
            Billboard(vm)
            Canvas(Modifier.fillMaxSize()) {
                // La collina: il bordo alto di un'ellisse molto larga, più chiara verso il basso.
                val top = size.height * 0.711f
                val d = size.width * 4.2f
                drawOval(Brush.verticalGradient(listOf(Color(0xFF2B2416), Color(0xFF8A7440)), top, size.height), Offset(size.width / 2 - d / 2, top), Size(d, d * 0.72f))
            }
            Column(
                Modifier.align(Alignment.BottomCenter).fillMaxWidth().height(h * 0.345f).verticalScroll(rememberScrollState()).navigationBarsPadding(),
                horizontalAlignment = Alignment.CenterHorizontally,
            ) {
                NxText(if (manage) "Scegli il profilo da modificare" else "Scegli il tuo profilo", 16, color = Nx.Soft)
                VSpace(10.dp)
                val cells: List<Profile?> = vm.profiles + listOf(null, null)
                cells.withIndex().chunked(perRow).forEach { row ->
                    Row(Modifier.padding(bottom = 18.dp), Arrangement.spacedBy(11.dp)) {
                        row.forEach { (i, p) ->
                            if (p != null) {
                                var at by remember { mutableStateOf(Offset.Zero) }
                                Tile(p.name, p.hasPin, { pick(p, at) }) {
                                    ProfileTile(vm, p.id, tile, 12.dp, Modifier.onGloballyPositioned { at = it.positionInRoot() }.graphicsLayer { alpha = if (flying?.first?.id == p.id) 0f else 1f })
                                    if (manage) Box(Modifier.size(tile).clip(RoundedCornerShape(12.dp)).background(Color(0x8C000000)), Alignment.Center) { Icon(Icons.Outlined.Edit, null, tint = C.Text) }
                                }
                            } else if (i == vm.profiles.size) Tile("Aggiungi", false, { vm.profileError = null; adding = true }) { Extra(Icons.Default.Add, tile) }
                            else Tile(if (manage) "Fine" else "Modifica", false, { manage = !manage }) { Extra(if (manage) Icons.Default.Close else Icons.Outlined.Edit, tile) }
                        }
                        if (!wide) repeat(3 - row.size) { Box(Modifier.width(101.dp)) }
                    }
                }
                if (locked == null) vm.profileError?.let { NxText(it, 13, color = C.Danger, lines = 2) }
            }
            if (mode == "switch") Box(Modifier.statusBarsPadding().padding(4.dp)) { NxIcon(Icons.Default.Close, "Chiudi") { vm.openProfilePicker(false) } }
        }

        locked?.let { (p, from) -> if (flying == null) PinPage(vm, p, { locked = null }) { enter(p, from, it) } }

        flying?.let { (p, from) ->
            // Da dov'era fino al centro, crescendo un poco; poi la rotella sotto.
            val k = fly.value
            ProfileTile(vm, p.id, tile, 12.dp, Modifier.graphicsLayer {
                translationX = from.x + ((w.toPx() - tile.toPx()) / 2 - from.x) * k
                translationY = from.y + (h.toPx() * 0.42f - tile.toPx() / 2 - from.y) * k
                scaleX = 1f + 0.22f * k; scaleY = scaleX
            })
            if (k == 1f) CircularProgressIndicator(Modifier.align(Alignment.TopCenter).offset(y = h * 0.42f + tile / 2 + 48.dp).size(38.dp), color = C.Accent, strokeWidth = 4.dp)
        }
    }
    editing?.let { p -> EditDialog(vm, p) { editing = null } }
    face?.let { p -> AvatarPicker(vm, p) { face = null } }
    if (adding) EditDialog(vm, null) { adding = false }
}

@Composable
private fun Tile(name: String, pin: Boolean, onClick: () -> Unit, art: @Composable () -> Unit) {
    Column(Modifier.width(if (wide) 124.dp else 101.dp).tap(onClick = onClick), horizontalAlignment = Alignment.CenterHorizontally) {
        Box(Modifier.shadow(6.dp, RoundedCornerShape(12.dp))) { art() }
        Row(Modifier.padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            NxText(name, 14, 600, modifier = Modifier.weight(1f, fill = false))
            if (pin) Icon(Icons.Default.Lock, "Con PIN", tint = Nx.Soft, modifier = Modifier.padding(start = 4.dp).size(13.dp))
        }
    }
}

@Composable
private fun Extra(icon: androidx.compose.ui.graphics.vector.ImageVector, size: Dp) =
    Box(Modifier.size(size).clip(RoundedCornerShape(12.dp)).background(Color(0xFF8C7D58)), Alignment.Center) { Icon(icon, null, tint = C.Text, modifier = Modifier.size(28.dp)) }

/** Un titolo del momento a tutta altezza; cambia da solo. */
@Composable
private fun Billboard(vm: AppViewModel) {
    val list = remember(vm.tmdbRows) { vm.tmdbRows?.firstOrNull { it.top }?.items.orEmpty().filter { it.poster != null }.take(10).withIndex().shuffled() }
    var i by remember(list) { mutableIntStateOf(0) }
    LaunchedEffect(list) { while (list.size > 1) { delay(7000); i = (i + 1) % list.size } }
    Crossfade(list.getOrNull(i), animationSpec = tween(900), label = "billboard") { pick ->
        Box(Modifier.fillMaxSize()) {
            if (pick == null) { Box(Modifier.align(Alignment.Center)) { Mark(90) }; return@Box }
            val (art, ready) = rememberArt(vm, pick.value)
            if (!ready) return@Box
            // Schermo in orizzontale: la scena al posto della locandina.
            val c = LocalConfiguration.current
            val scene = pick.value.backdrop.takeIf { c.screenWidthDp > c.screenHeightDp }
            AsyncImage(if (scene != null) Tmdb.img(scene, "w1280") else Tmdb.img(art?.bare ?: pick.value.poster, "w780"), null, Modifier.fillMaxWidth().fillMaxHeight(0.68f), contentScale = ContentScale.Crop, alignment = Alignment.TopCenter)
            Box(Modifier.fillMaxSize().background(Brush.verticalGradient(0f to Color(0x66000000), 0.12f to Color.Transparent, 0.42f to Color.Transparent, 0.66f to Color(0xFF0B0905))))
            Column(Modifier.align(Alignment.TopCenter).fillMaxHeight(0.625f), Arrangement.Bottom, Alignment.CenterHorizontally) {
                if (art?.logo != null) AsyncImage(Tmdb.img(art.logo, "w500"), pick.value.title, Modifier.width(210.dp).height(90.dp), contentScale = ContentScale.Fit)
                else NxText(pick.value.title, 28, 900, lines = 2, align = TextAlign.Center, modifier = Modifier.padding(horizontal = 30.dp))
                VSpace(16.dp)
                NxText("Oggi al n° ${pick.index + 1}", 15, 700)
            }
        }
    }
}

/** Il PIN: una casella per cifra, si conferma da solo all'ultima. */
@Composable
private fun PinPage(vm: AppViewModel, p: Profile, onClose: () -> Unit, onPin: (String) -> Unit) {
    val len = p.pinLength.takeIf { it > 0 } ?: 4
    var pin by remember { mutableStateOf("") }
    val focus = remember { FocusRequester() }
    LaunchedEffect(Unit) { delay(150); runCatching { focus.requestFocus() } }
    Column(Modifier.fillMaxSize().background(Color(0xF2050505)).pointerInput(Unit) {}.statusBarsPadding().imePadding(), horizontalAlignment = Alignment.CenterHorizontally) {
        Row(Modifier.fillMaxWidth().padding(4.dp), Arrangement.End) { NxIcon(Icons.Default.Close, "Chiudi", onClick = onClose) }
        VSpace(50.dp)
        ProfileTile(vm, p.id, 72.dp, 12.dp)
        VSpace(20.dp)
        NxText("Inserisci il PIN per accedere a questo profilo", 18, 600, lines = 2, align = TextAlign.Center, modifier = Modifier.padding(horizontal = 40.dp))
        VSpace(24.dp)
        BasicTextField(
            pin, { v -> pin = digits(v, len); if (pin.length == len && !vm.profileBusy) { onPin(pin); pin = "" } }, Modifier.focusRequester(focus),
            singleLine = true, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.NumberPassword), cursorBrush = SolidColor(Color.Transparent),
            decorationBox = {
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    repeat(len) { i -> Box(Modifier.size(52.dp).border(if (i == pin.length) 2.dp else 1.dp, if (i == pin.length) C.Text else C.Text3, RoundedCornerShape(4.dp)), Alignment.Center) { if (i < pin.length) NxText("•", 28, 700) } }
                }
            },
        )
        VSpace(16.dp)
        vm.profileError?.let { NxText(it, 14, color = C.Danger, lines = 2) }
    }
}
