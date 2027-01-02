package com.carellice.iptvision.ui

import androidx.activity.compose.BackHandler
import android.os.Build
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.clickable
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.EnterTransition
import androidx.compose.animation.ExitTransition
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.CubicBezierEasing
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.animation.slideOutVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items as gridItems
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.KeyboardArrowRight
import androidx.compose.material.icons.automirrored.outlined.Logout
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Home
import androidx.compose.material.icons.filled.LiveTv
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Category
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.outlined.Casino
import androidx.compose.material.icons.outlined.DeleteOutline
import androidx.compose.material.icons.outlined.Edit
import androidx.compose.material.icons.outlined.FileDownload
import androidx.compose.material.icons.outlined.Home
import androidx.compose.material.icons.outlined.Info
import androidx.compose.material.icons.outlined.Lightbulb
import androidx.compose.material.icons.outlined.LiveTv
import androidx.compose.material.icons.outlined.Mic
import androidx.compose.material.icons.outlined.Search
import androidx.compose.material.icons.outlined.Category
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.composed
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.nestedscroll.NestedScrollConnection
import androidx.compose.ui.input.nestedscroll.NestedScrollSource
import androidx.compose.ui.input.nestedscroll.nestedScroll
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.layout.layout
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntRect
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Popup
import androidx.compose.ui.window.PopupPositionProvider
import androidx.compose.ui.window.PopupProperties
import coil.compose.AsyncImage
import com.carellice.iptvision.ALL_ID
import com.carellice.iptvision.AppViewModel
import com.carellice.iptvision.CONTINUE_ID
import com.carellice.iptvision.FAVORITES_ID
import com.carellice.iptvision.Library
import com.carellice.iptvision.MYLIST_ID
import com.carellice.iptvision.PLAYLIST_ID
import com.carellice.iptvision.Screen
import com.carellice.iptvision.Section
import com.carellice.iptvision.data.Channel
import com.carellice.iptvision.data.Playlist
import com.carellice.iptvision.data.Title
import com.carellice.iptvision.data.Tmdb
import com.carellice.iptvision.data.groupVariants
import com.carellice.iptvision.data.matching
import com.carellice.iptvision.data.seenGroups
import kotlin.math.roundToInt

// L'app sul telefono: pagine, misure e movimenti presi dall'app di Netflix per Android (Pixel 9a, 411 dp di
// larghezza), con i colori della palette Dueffe. Sul tablet (`wide`) le misure vengono dalle schermate ufficiali per
// tablet dell'app 26.10 di dicembre 2026. La TV sta in Tv*.kt.

/** Superfici di Netflix nei toni caldi della palette. */
internal object Nx {
    val Bar = Color(0xFF242016)
    val BarOn = Color(0xFF342E20)
    val Sheet = Color(0xFF1A1711)
    val Glass = Color(0x33FFFAF0)
    val Soft = Color(0xB3FFFAF0)
    val Line = Color(0x26FFFAF0)
    /** La luce dietro le pagine e la scelta dei profili. */
    val Glow = Color(0xFF6F5518)
    val Ease = CubicBezierEasing(0.2f, 0f, 0f, 1f)
    const val Move = 380
    /** Spazio in fondo alle pagine: la barra che galleggia le copre. */
    val BarSpace = 88.dp
}

/** Schermo grande: tablet, pieghevole aperto. */
internal val wide: Boolean @Composable get() = LocalConfiguration.current.smallestScreenWidthDp >= 600
/** Margine laterale delle righe e larghezza delle locandine. */
internal val edge: Dp @Composable get() = if (wide) 16.dp else 12.dp
private val posterW: Dp @Composable get() = if (wide) 155.dp else 116.dp
/** Quante locandine affiancate in una pagina intera. */
internal val columns: Int @Composable get() = if (wide) (LocalConfiguration.current.screenWidthDp / 162).coerceAtLeast(3) else 3

@Composable
internal fun NxText(text: String, size: Int = 14, weight: Int = 400, color: Color = C.Text, lines: Int = 1, modifier: Modifier = Modifier, align: TextAlign? = null, lineHeight: Float = 1.3f) =
    Text(text, modifier, color = color, fontSize = size.sp, lineHeight = (size * lineHeight).sp, fontWeight = FontWeight(weight), maxLines = lines, overflow = TextOverflow.Ellipsis, textAlign = align)

/** Un testo che si ferma a [lines] righe; se è più lungo, "Altro" lo apre tutto. */
@Composable
internal fun LongText(text: String, size: Int, lines: Int, modifier: Modifier = Modifier, lineHeight: Float = 1.3f) {
    var open by rememberSaveable(text) { mutableStateOf(false) }
    var cut by remember(text) { mutableStateOf(open) }
    Column(modifier) {
        Text(text, color = C.Text2, fontSize = size.sp, lineHeight = (size * lineHeight).sp, maxLines = if (open) Int.MAX_VALUE else lines, overflow = TextOverflow.Ellipsis, onTextLayout = { if (!open) cut = it.hasVisualOverflow })
        if (cut) NxText(if (open) "Meno" else "Altro", size, 600, modifier = Modifier.tap { open = !open }.padding(top = 4.dp, end = 16.dp, bottom = 4.dp))
    }
}

/** Tocco senza onda: l'elemento si attenua e si stringe finché è premuto, con una vibrazione leggera. [plain]: gli sfondi che si toccano per chiudere. */
@OptIn(ExperimentalFoundationApi::class)
internal fun Modifier.tap(onLong: (() -> Unit)? = null, haptic: HapticFeedbackType = HapticFeedbackType.ContextClick, plain: Boolean = false, onClick: () -> Unit): Modifier = composed {
    if (plain) return@composed clickable(remember { MutableInteractionSource() }, null, onClick = onClick)
    val feedback = LocalHapticFeedback.current
    val source = remember { MutableInteractionSource() }
    val pressed by source.collectIsPressedAsState()
    val a by animateFloatAsState(if (pressed) 0.6f else 1f, tween(if (pressed) 60 else 180), label = "tap")
    val k by animateFloatAsState(if (pressed) 0.96f else 1f, spring(0.6f, if (pressed) 1500f else 500f), label = "press")
    graphicsLayer { alpha = a; scaleX = k; scaleY = k }.combinedClickable(source, null, onLongClick = onLong) { feedback.performHapticFeedback(haptic); onClick() }
}

/** La vibrazione più decisa di quando qualcosa si aggiunge o si toglie. */
internal val FirmHaptic = if (Build.VERSION.SDK_INT >= 30) HapticFeedbackType.Confirm else HapticFeedbackType.LongPress

/** Entra salendo e apparendo ([zoom]: rimpicciolendosi al suo posto), una volta sola: tornando indietro è già lì. */
internal fun Modifier.rise(delay: Int = 0, zoom: Boolean = false): Modifier = composed {
    var done by rememberSaveable { mutableStateOf(false) }
    val k = remember { Animatable(if (done) 1f else 0f) }
    LaunchedEffect(Unit) { done = true; k.animateTo(1f, tween(if (zoom) 700 else 420, delay, Nx.Ease)) }
    graphicsLayer {
        alpha = k.value
        if (zoom) { scaleX = 1.08f - 0.08f * k.value; scaleY = scaleX } else translationY = (1f - k.value) * 26.dp.toPx()
    }
}

/** Il + che diventa spunta, come su Netflix: i due tratti ruotano e si allungano al loro posto. */
@Composable
internal fun ListMark(on: Boolean, size: Dp, tint: Color = C.Text) {
    val p by animateFloatAsState(if (on) 1f else 0f, spring(0.55f, 320f), label = "mark")
    Canvas(Modifier.size(size)) {
        val u = this.size.width / 24f
        fun at(x: Float, y: Float, x1: Float, y1: Float) = Offset((x + (x1 - x) * p) * u, (y + (y1 - y) * p) * u)
        drawLine(tint, at(5f, 12f, 4.2f, 12.8f), at(19f, 12f, 9f, 17.6f), 2f * u, StrokeCap.Round)
        drawLine(tint, at(12f, 19f, 9f, 17.6f), at(12f, 5f, 20f, 6.6f), 2f * u, StrokeCap.Round)
    }
}

@Composable
internal fun NxIcon(icon: ImageVector, desc: String, size: Dp = 26.dp, tint: Color = C.Text, onClick: () -> Unit) =
    Box(Modifier.size(44.dp).tap(onClick = onClick), contentAlignment = Alignment.Center) { Icon(icon, desc, tint = tint, modifier = Modifier.size(size)) }

/** Pulsante a tutta larghezza: avorio il principale, vetro o grigio caldo gli altri. */
@Composable
internal fun NxButton(text: String, icon: ImageVector?, white: Boolean, modifier: Modifier = Modifier, fill: Color = Nx.Glass, mark: Boolean? = null, onLong: (() -> Unit)? = null, onClick: () -> Unit) {
    val on = if (white) Color.Black else C.Text
    Row(
        modifier.height(if (wide) 40.dp else 48.dp).clip(RoundedCornerShape(4.dp)).tap(onLong, if (mark != null) FirmHaptic else HapticFeedbackType.ContextClick, onClick = onClick).background(if (white) C.Text else fill).padding(horizontal = 14.dp),
        horizontalArrangement = Arrangement.Center, verticalAlignment = Alignment.CenterVertically,
    ) {
        if (mark != null) { ListMark(mark, 26.dp, on); HSpace(6.dp) }
        if (icon != null) { Icon(icon, null, tint = on, modifier = Modifier.size(if (white && !wide) 32.dp else 26.dp)); HSpace(6.dp) }
        NxText(text, 16, 600, on)
    }
}

/** Il segno dell'app in testata, al posto della N. */
@Composable
internal fun Mark(size: Int = 34) = Text("D", color = C.Accent, fontSize = size.sp, lineHeight = size.sp, fontWeight = FontWeight.Black)

// ---------- Guscio: pagine, schede che entrano da destra, barra in basso ----------

@Composable
fun PhoneShell(vm: AppViewModel, onVoiceSearch: () -> Unit) {
    LaunchedEffect(vm.tmdbKey, vm.live == null) { vm.ensureTmdb() }
    val pages = rememberSaveableStateHolder()
    val cards = rememberSaveableStateHolder()
    Box(Modifier.fillMaxSize().background(C.Bg)) {
        AnimatedContent(
            Triple(vm.section, vm.openCategory(vm.section), vm.pageKey),
            transitionSpec = { (fadeIn(tween(260)) + scaleIn(tween(Nx.Move, easing = Nx.Ease), 0.96f)) togetherWith fadeOut(tween(120)) }, label = "page",
        ) { (section, open, key) ->
            pages.SaveableStateProvider(key) { Page(vm, section, open, onVoiceSearch) }
        }

        // La pagina sotto resta ferma e si scurisce mentre la scheda la copre: da destra sul telefono, dal basso sul tablet.
        val big = wide
        val depth = vm.stack.size
        val dim by animateFloatAsState(if (depth > 1) 0.6f else 0f, tween(Nx.Move, easing = Nx.Ease), label = "dim")
        if (dim > 0f) Box(Modifier.fillMaxSize().drawBehind { drawRect(Color.Black, alpha = dim) })
        AnimatedContent(
            depth to vm.screen, contentKey = { it.first },
            transitionSpec = {
                if (big) {
                    if (targetState.first > initialState.first) (fadeIn(tween(200)) + slideInVertically(tween(Nx.Move, easing = Nx.Ease)) { it / 4 }) togetherWith ExitTransition.KeepUntilTransitionsFinished
                    else (EnterTransition.None togetherWith (fadeOut(tween(220)) + slideOutVertically(tween(Nx.Move, easing = Nx.Ease)) { it / 4 })).apply { targetContentZIndex = -targetState.first.toFloat() - 1f }
                } else if (targetState.first > initialState.first) slideInHorizontally(tween(Nx.Move, easing = Nx.Ease)) { it } togetherWith ExitTransition.KeepUntilTransitionsFinished
                else (EnterTransition.None togetherWith slideOutHorizontally(tween(Nx.Move, easing = Nx.Ease)) { it }).apply { targetContentZIndex = -targetState.first.toFloat() - 1f }
            },
            label = "card",
        ) { (n, s) ->
            if (n < 2) Box(Modifier.fillMaxSize())
            // Per istanza e non per titolo: riaprendo lo stesso titolo la scheda parte dall'alto, non da dov'era l'ultima volta.
            else cards.SaveableStateProvider("$n:${System.identityHashCode(s)}") {
                Box(Modifier.fillMaxSize().background(Color.Black).pointerInput(Unit) {}) {
                    when (s) {
                        is Screen.MovieDetail -> PhoneMovie(vm, s.movie)
                        is Screen.SeriesDetail -> PhoneSeries(vm, s.series)
                        is Screen.ChannelDetail -> PhoneChannel(vm, s.channel, s.playlist)
                        Screen.Login -> LoginScreen(vm)
                        else -> {}
                    }
                }
            }
        }
        // Sul tablet la scheda è un pannello con la sua X e copre anche la barra.
        if (vm.screen != Screen.Login && !(big && depth > 1)) BottomBar(vm)
    }
}

@Composable
private fun Page(vm: AppViewModel, section: Section, open: String?, onVoiceSearch: () -> Unit) = when (section) {
    Section.Discover -> when {
        open == null -> TitlesPage(vm, null)
        open == NEW_ID -> NewPage(vm)
        Tmdb.isSaga(open) -> SagaGrid(vm, section, open)
        else -> TitleGrid(vm, open.startsWith("m:"), open.drop(2)) { vm.closeCategory(section) }
    }
    Section.Movies, Section.Series -> {
        val film = section == Section.Movies
        if (open == null) TitlesPage(vm, if (film) Tmdb.Kind.Movie else Tmdb.Kind.Tv)
        else if (Tmdb.isSaga(open)) SagaGrid(vm, section, open)
        else TitleGrid(vm, film, open) { vm.closeCategory(section) }
    }
    Section.Live -> if (open == null) LivePage(vm) else ChannelsPage(vm, section, open)
    Section.Categories -> when {
        open == null -> CategoriesPage(vm)
        open.startsWith("l:") -> ChannelsPage(vm, section, open.drop(2))
        else -> TitleGrid(vm, open.startsWith("m:"), open.drop(2)) { vm.closeCategory(section) }
    }
    Section.Seen -> SeenPage(vm)
    Section.MyList -> MyPage(vm)
    Section.Jellyfin -> JellyfinSection(vm, open)
    Section.Search -> if (open == null) SearchPage(vm, onVoiceSearch) else if (open.startsWith(Tmdb.SAGA_JELLYFIN)) JellyfinSection(vm, open) else SagaGrid(vm, section, open)
    Section.Downloads -> SubPage(vm, "Download") { DownloadsSection(vm) }
    Section.Settings -> SubPage(vm, "Impostazioni app") { SettingsSection(vm) }
}

/** "Novità e popolari" si apre dalla home come una categoria. */
private const val NEW_ID = "new"

@Composable
private fun BoxScope.BottomBar(vm: AppViewModel) {
    Box(
        Modifier.align(Alignment.BottomCenter).fillMaxWidth()
            .background(Brush.verticalGradient(listOf(Color.Transparent, Color(0xD9000000)))).navigationBarsPadding().padding(top = 28.dp, bottom = 8.dp),
        contentAlignment = Alignment.Center,
    ) {
        Row(
            Modifier.padding(horizontal = 8.dp).widthIn(max = 380.dp).fillMaxWidth().height(63.dp).clip(CircleShape).background(Nx.Bar).border(1.dp, Nx.Line, CircleShape).padding(horizontal = 8.dp),
            horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically,
        ) {
            BarItem(vm, Section.Discover, "Home", setOf(Section.Discover, Section.Movies, Section.Series, Section.Jellyfin)) { on, tint -> Icon(if (on) Icons.Filled.Home else Icons.Outlined.Home, null, tint = tint, modifier = Modifier.size(24.dp)) }
            BarItem(vm, Section.Live, "Canali", setOf(Section.Live)) { on, tint -> Icon(if (on) Icons.Filled.LiveTv else Icons.Outlined.LiveTv, null, tint = tint, modifier = Modifier.size(24.dp)) }
            BarItem(vm, Section.Categories, "Categorie", setOf(Section.Categories)) { on, tint -> Icon(if (on) Icons.Filled.Category else Icons.Outlined.Category, null, tint = tint, modifier = Modifier.size(24.dp)) }
            BarItem(vm, Section.Search, "Cerca", setOf(Section.Search)) { _, tint -> Icon(Icons.Outlined.Search, null, tint = tint, modifier = Modifier.size(24.dp)) }
            BarItem(vm, Section.MyList, "Il mio D Vision", setOf(Section.MyList, Section.Seen, Section.Downloads, Section.Settings)) { on, _ ->
                Box(if (on) Modifier.border(1.5.dp, C.Text, RoundedCornerShape(6.dp)) else Modifier) { ProfileTile(vm, vm.currentProfile, 24.dp, 6.dp) }
            }
        }
    }
}

@Composable
private fun RowScope.BarItem(vm: AppViewModel, s: Section, label: String, own: Set<Section>, icon: @Composable (Boolean, Color) -> Unit) {
    val on = vm.section in own
    val a by animateFloatAsState(if (on) 1f else 0f, tween(260, easing = Nx.Ease), label = "bar")
    val pop by animateFloatAsState(if (on) 1.08f else 0.94f, spring(0.4f, 450f), label = "pop")
    val tint = if (on) C.Text else C.Text2
    Column(
        Modifier.weight(if (s == Section.MyList) 1.25f else 1f).height(48.dp).tap { vm.openRoot(s) }.drawBehind {
            // La pastiglia si allarga dal centro.
            val w = size.width * (0.5f + 0.5f * a)
            drawRoundRect(Nx.BarOn, Offset((size.width - w) / 2, 0f), Size(w, size.height), CornerRadius(size.height / 2), alpha = a)
        },
        horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center,
    ) { Box(Modifier.graphicsLayer { scaleX = pop; scaleY = pop }) { icon(on, tint) }; VSpace(3.dp); NxText(label, 10, 500, tint) }
}

// ---------- Pagina: testata fissa, filtri che scorrono via, luce calda in alto ----------

@Composable
internal fun NxPage(
    vm: AppViewModel, title: @Composable RowScope.() -> Unit, actions: @Composable RowScope.() -> Unit = {},
    chips: (@Composable RowScope.() -> Unit)? = null, glow: Boolean = true, content: LazyListScope.() -> Unit,
) {
    val state = rememberLazyListState()
    ScrollTopEffect(vm) { state.animateScrollToItem(0) }
    val top = WindowInsets.statusBars.asPaddingValues().calculateTopPadding()
    val chipsH = if (chips == null) 0.dp else 76.dp
    val chipsPx = with(LocalDensity.current) { chipsH.toPx() }
    var up by remember { mutableFloatStateOf(0f) }
    val hide = remember(chipsPx) {
        object : NestedScrollConnection {
            override fun onPostScroll(consumed: Offset, available: Offset, source: NestedScrollSource): Offset {
                up = (up + consumed.y).coerceIn(-chipsPx, 0f); return Offset.Zero
            }
        }
    }
    val scrolled by remember { derivedStateOf { state.firstVisibleItemIndex > 0 || state.firstVisibleItemScrollOffset > 4 } }
    LaunchedEffect(scrolled) { if (!scrolled) up = 0f }
    val solid by animateFloatAsState(if (scrolled) 1f else 0f, tween(250), label = "head")
    Box(Modifier.fillMaxSize().nestedScroll(hide)) {
        if (glow) Box(Modifier.fillMaxSize().drawBehind {
            // La luce sale con la pagina.
            val y = if (state.firstVisibleItemIndex == 0) state.firstVisibleItemScrollOffset * 0.6f else size.height
            drawRect(Brush.radialGradient(listOf(Nx.Glow, Nx.Glow.copy(alpha = 0.35f), Color.Transparent), Offset(size.width, -y), size.width * 1.7f))
        })
        LazyColumn(state = state, modifier = Modifier.fillMaxSize(), contentPadding = PaddingValues(top = top + 48.dp + chipsH, bottom = navSpace()), content = content)
        Column(Modifier.fillMaxWidth()) {
            Row(
                Modifier.fillMaxWidth().drawBehind { drawRect(Color.Black, alpha = solid) }.padding(top = top).height(48.dp).padding(start = 16.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) { Row(Modifier.weight(1f), verticalAlignment = Alignment.CenterVertically) { title() }; actions() }
            if (chips != null) Box(Modifier.fillMaxWidth().height(chipsH).clipToBounds()) {
                LazyRow(
                    Modifier.offset { IntOffset(0, up.roundToInt()) }.fillMaxWidth().height(chipsH).drawBehind { drawRect(Color.Black, alpha = solid * (1f + up / chipsPx)) },
                    horizontalArrangement = Arrangement.spacedBy(6.dp), contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 12.dp), verticalAlignment = Alignment.Top) { item { Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) { chips() } } }
            }
        }
    }
}

@Composable
internal fun navSpace() = WindowInsets.navigationBars.asPaddingValues().calculateBottomPadding() + Nx.BarSpace

@Composable
internal fun RowScope.HeadTitle(text: String, back: (() -> Unit)? = null) {
    if (back != null) { Box(Modifier.offset(x = (-12).dp)) { NxIcon(Icons.AutoMirrored.Filled.ArrowBack, "Indietro", 24.dp, onClick = back) } } else { Mark(); HSpace(12.dp) }
    NxText(text, 23, 600)
}

@Composable
private fun Chip(text: String, arrow: Boolean = false, first: Boolean = false, on: Boolean = false, onClick: () -> Unit) {
    // Sul tablet il primo e l'ultimo filtro (quello con la freccia) chiudono la fila con un lato tondo.
    val l = if (wide && first) 24.dp else 12.dp
    val r = if (wide && arrow) 24.dp else 12.dp
    val shape = RoundedCornerShape(l, r, r, l)
    Row(Modifier.height(48.dp).clip(shape).tap(onClick = onClick).background(if (on) Nx.Glass else Color(0x14FFFAF0)).border(1.dp, if (on) Nx.Soft else Nx.Line, shape).padding(start = 16.dp, end = if (arrow) 10.dp else 16.dp), verticalAlignment = Alignment.CenterVertically) {
        NxText(text, 15, 600, if (on) C.Text else Nx.Soft)
        if (arrow) Icon(Icons.Default.ArrowDropDown, null, tint = Nx.Soft)
    }
}

/** Filtro con l'elenco delle categorie: un pannello scuro sopra la pagina, che scorre. Una voce senza id è il titolo di un gruppo. */
@Composable
internal fun DropChip(label: String, items: List<Pair<String, String>>, onPick: (String) -> Unit) {
    var open by remember { mutableStateOf(false) }
    val panel = @Composable { modifier: Modifier ->
        LazyColumn(modifier.width(260.dp).clip(RoundedCornerShape(16.dp)).background(Color(0xF7242016)), contentPadding = PaddingValues(vertical = 8.dp)) {
            items(items) { (id, name) ->
                if (id.isEmpty()) NxText(name, 13, 700, C.Accent, modifier = Modifier.padding(start = 12.dp, top = 14.dp, bottom = 4.dp))
                else Box(Modifier.fillMaxWidth().height(56.dp).tap { open = false; onPick(id) }.padding(horizontal = 12.dp), contentAlignment = Alignment.CenterStart) { NxText(name, 15) }
            }
        }
    }
    val gap = with(LocalDensity.current) { 6.dp.roundToPx() }
    Box {
        Chip(label, arrow = true) { open = true }
        if (open) Popup(remember(gap) { UnderAnchor(gap) }, { open = false }, PopupProperties(focusable = true)) { panel(Modifier.heightIn(max = 460.dp)) }
    }
}

/** L'elenco si apre sotto il suo pulsante; se lì non ci sta, sopra. Resta sempre dentro lo schermo. */
private class UnderAnchor(private val gap: Int) : PopupPositionProvider {
    override fun calculatePosition(anchorBounds: IntRect, windowSize: IntSize, layoutDirection: LayoutDirection, popupContentSize: IntSize): IntOffset {
        val under = anchorBounds.bottom + gap
        val over = anchorBounds.top - gap - popupContentSize.height
        val y = if (under + popupContentSize.height <= windowSize.height || over < 0) under else over
        return IntOffset(
            anchorBounds.left.coerceIn(0, (windowSize.width - popupContentSize.width).coerceAtLeast(0)),
            y.coerceIn(0, (windowSize.height - popupContentSize.height).coerceAtLeast(0)),
        )
    }
}

// ---------- Righe e riquadri ----------

@Composable
internal fun NxRow(title: String, onAll: (() -> Unit)? = null, onEdit: (() -> Unit)? = null, content: LazyListScope.() -> Unit) {
    Column(Modifier.padding(top = 16.dp)) {
        RowTitle(title, onAll, onEdit)
        LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp), contentPadding = PaddingValues(horizontal = edge), content = content)
    }
}

@Composable
private fun RowTitle(title: String, onAll: (() -> Unit)? = null, onEdit: (() -> Unit)? = null) {
    Row(Modifier.fillMaxWidth().padding(start = edge, end = 6.dp, bottom = 5.dp), verticalAlignment = Alignment.CenterVertically) {
        NxText(title, 18, 600, modifier = Modifier.weight(1f), lineHeight = 1.5f)
        if (onEdit != null) NxIcon(Icons.Outlined.Edit, "Modifica playlist $title", 20.dp, onClick = onEdit)
        if (onAll != null) Row(Modifier.tap(onClick = onAll).padding(start = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            NxText("Vedi tutto", 16, 600)
            Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, null, tint = C.Text, modifier = Modifier.size(28.dp))
        }
    }
}

private val PosterShape = RoundedCornerShape(5.dp)
private const val PosterRatio = 305f / 427f

@Composable
internal fun PosterCard(vm: AppViewModel, t: Title, modifier: Modifier = Modifier.width(posterW), top: Boolean = false, fresh: Boolean = false, onLong: (() -> Unit)? = null, onClick: () -> Unit = { vm.openTitle(t) }) {
    val tm = rememberTmdb(vm, t.kind, t.name, t.year, t.tmdb, enabled = t.poster == null)
    Box(modifier.aspectRatio(PosterRatio).clip(PosterShape).tap(onLong, onClick = onClick)) {
        Artwork(t.poster ?: Tmdb.img(tm?.poster), t.name, Modifier.fillMaxSize(), fontSize = 13)
        if (top) TopBadge(Modifier.align(Alignment.TopStart))
        if (fresh) Ribbon("Aggiunto di recente", Modifier.align(Alignment.BottomCenter))
    }
}

@Composable
internal fun SagaRow(vm: AppViewModel, sagas: List<Saga>) = NxRow("Collezioni", { vm.openCategory(vm.section, Tmdb.SAGAS) }) {
    items(sagas.take(40), key = { it.row.id }) { s -> Box(Modifier.width(posterW).aspectRatio(PosterRatio).clip(PosterShape).tap { vm.openCategory(vm.section, s.row.id) }) { SagaFace(s) } }
}

/** Tutte le collezioni, dalla A alla Z. */
@Composable
internal fun SagasPage(vm: AppViewModel, section: Section, sagas: List<Saga>) = Column(Modifier.fillMaxSize().statusBarsPadding()) {
    SubHead("Collezioni", { vm.leaveCategory(section) })
    PosterGrid(vm, remember(sagas) { sagas.sortedBy { it.row.title.lowercase() } }, { it.row.id }) { s ->
        Box(Modifier.fillMaxWidth().aspectRatio(PosterRatio).clip(PosterShape).tap { vm.openCategory(section, "${Tmdb.SAGAS}/${s.row.id}") }) { SagaFace(s) }
    }
}

@Composable
internal fun TopBadge(modifier: Modifier = Modifier) = Column(
    modifier.width(17.dp).height(20.dp).background(C.Accent, RoundedCornerShape(bottomStart = 3.dp)), Arrangement.Center, Alignment.CenterHorizontally,
) { NxText("TOP", 6, 900, C.OnAccent, lineHeight = 1.1f); NxText("10", 9, 900, C.OnAccent, lineHeight = 1f) }

@Composable
private fun Ribbon(text: String, modifier: Modifier) = Box(modifier.fillMaxWidth().padding(horizontal = 1.dp).height(18.dp).background(C.Accent, RoundedCornerShape(topStart = 3.dp, topEnd = 3.dp)), Alignment.Center) {
    NxText(text, 10, 700, C.OnAccent)
}

/** Titolo iniziato: la locandina riprende la visione, sotto l'avanzamento, le informazioni e il menu. */
@Composable
internal fun ContinueCard(vm: AppViewModel, t: Title, onMenu: () -> Unit) {
    val p = vm.startedAt(t)
    Column(Modifier.width(posterW).clip(PosterShape).background(Nx.Sheet)) {
        Box(contentAlignment = Alignment.Center) {
            PosterCard(vm, t, onLong = onMenu) { vm.playNow(t) }
            PlayRing(38.dp)
        }
        ProgressLine(p, Modifier.fillMaxWidth().padding(horizontal = 6.dp, vertical = 5.dp), height = 4.dp)
        Row(Modifier.fillMaxWidth().height(40.dp), verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.weight(1f).fillMaxHeight().tap { vm.openTitle(t) }, Alignment.Center) { Icon(Icons.Outlined.Info, "Informazioni", tint = C.Text, modifier = Modifier.size(32.dp)) }
            Box(Modifier.width(1.dp).height(24.dp).background(C.Text3))
            Box(Modifier.weight(1f).fillMaxHeight().tap(onClick = onMenu), Alignment.Center) { Icon(Icons.Default.MoreVert, "Altro", tint = C.Text) }
        }
    }
}

@Composable
internal fun PlayRing(size: Dp) = Box(Modifier.size(size).clip(CircleShape).background(Color(0x73000000)).border(1.5.dp, C.Text, CircleShape), Alignment.Center) {
    Icon(Icons.Default.PlayArrow, null, tint = C.Text, modifier = Modifier.size(size * 0.65f))
}

/** Top 10: il numero col solo contorno, mezzo coperto dalla locandina. */
@Composable
private fun RankCard(vm: AppViewModel, t: Title, n: Int) {
    Row(Modifier.height(posterW / PosterRatio).tap { vm.openTitle(t) }, verticalAlignment = Alignment.Bottom) {
        RankNumber(n, posterW * 0.9f, Modifier.offset(x = 14.dp))
        PosterCard(vm, t)
    }
}

internal fun AppViewModel.startedAt(t: Title): Float =
    t.movie?.let { progressOf(it) } ?: positions.lastEpisode(t.show!!.item.seriesId)?.let { positions.progress("e:${it.first}") } ?: 0f

/** Subito nel player, da dove si era rimasti. */
internal fun AppViewModel.playNow(t: Title) {
    if (t.movie != null) playMovie(t.movie.variants.maxBy { positions.resumeMs(it.key) }) else playSeries(t.show!!.item)
}

internal fun AppViewModel.inMyList(t: Title) = if (t.movie != null) inMyList(t.movie.item) else inMyList(t.show!!.item)
internal fun AppViewModel.toggleMyList(t: Title) = if (t.movie != null) toggleMyList(t.movie.item) else toggleMyList(t.show!!.item)
internal fun AppViewModel.choosePlaylists(t: Title) = if (t.movie != null) choosePlaylists(t.movie.item) else choosePlaylists(t.show!!.item)

internal fun AppViewModel.continueTitles(): List<Title> {
    val m = moviesFor(CONTINUE_ID).map { e -> e.title() to e.variants.maxOf { positions.updatedAt(it.key) ?: 0L } }
    val s = seriesFor(CONTINUE_ID).map { e -> e.title() to (positions.lastEpisode(e.item.seriesId)?.second ?: 0L) }
    return (m + s).sortedByDescending { it.second }.map { it.first }
}

internal fun AppViewModel.listTitles(): List<Title> {
    val order = positions.myList().withIndex().associate { it.value to it.index }
    return (moviesFor(MYLIST_ID).map { it.title() } + seriesFor(MYLIST_ID).map { it.title() }).sortedBy { order[it.key] ?: Int.MAX_VALUE }
}

/** Film e serie della playlist, dall'ultimo aggiunto: una volta sola anche se ci sono più versioni. */
internal fun AppViewModel.titlesIn(p: Playlist): List<Title> =
    (groupVariants(movies?.items.orEmpty().filter { it.key in p.items }) { it.variantKey }.map { it.title() } +
        groupVariants(series?.items.orEmpty().filter { it.key in p.items }) { it.variantKey }.map { it.title() }).sortedByDescending { p.items[it.key] }

/** I titoli che non stanno in nessuna di queste playlist, qualunque versione ci sia finita. */
internal fun List<Title>.outside(playlists: List<Pair<Playlist, List<Title>>>): List<Title> {
    fun key(t: Title) = t.kind to (t.movie?.item?.variantKey ?: t.show!!.item.variantKey)
    val taken = playlists.flatMap { it.second }.mapTo(HashSet(), ::key)
    return filter { key(it) !in taken }
}

@Composable
private fun rememberRecent(movies: Library<com.carellice.iptvision.data.Movie>?): List<Title> = remember(movies) {
    movies?.let { l -> groupVariants(l.items.sortedByDescending { it.added }.take(120)) { it.variantKey }.take(40).map { it.title() } }.orEmpty()
}

/** Il menu di un titolo iniziato, dal basso. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun TitleSheet(vm: AppViewModel, t: Title, onDismiss: () -> Unit) {
    ModalBottomSheet(onDismiss, containerColor = Nx.Sheet, contentColor = C.Text) {
        NxText(t.name, 18, 700, lines = 2, modifier = Modifier.padding(start = 20.dp, end = 20.dp, bottom = 10.dp))
        val row = @Composable { icon: ImageVector, text: String, run: () -> Unit ->
            Row(Modifier.fillMaxWidth().tap { onDismiss(); run() }.padding(horizontal = 20.dp, vertical = 15.dp), verticalAlignment = Alignment.CenterVertically) {
                Icon(icon, null, tint = C.Text); HSpace(18.dp); NxText(text, 16)
            }
        }
        row(Icons.Outlined.Info, if (t.isMovie) "Dettagli" else "Episodi e info") { vm.openTitle(t) }
        val mine = vm.inMyList(t)
        row(if (mine) Icons.Default.Check else Icons.Default.Add, if (mine) "Togli dalla mia lista" else "La mia lista") { vm.toggleMyList(t) }
        row(Icons.Outlined.DeleteOutline, "Rimuovi da Continua a guardare") { vm.removeFromContinue(t) }
        VSpace(12.dp)
    }
}

// ---------- Home, Serie, Film ----------

internal data class Cat(val film: Boolean, val id: String, val name: String)

/** Cosa mostrano Home, Film e Serie, su ogni schermo: le righe pronte e il titolo grande. */
internal class Catalog(
    val pending: Boolean, val charts: List<Pair<Tmdb.Row, List<Title>>>, val cont: List<Title>, val mine: List<Title>, val recent: List<Title>,
    val topKeys: Set<String>, val fresh: Set<String>, val cats: List<Cat>, val sagas: List<Saga>,
)

@Composable
internal fun rememberCatalog(vm: AppViewModel, kind: Tmdb.Kind?): Catalog {
    val movies = vm.movies
    val series = vm.series
    fun pass(t: Title) = kind == null || t.kind == kind
    val matched = rememberMatched(vm, movies, series)
    val pending = matched == null && vm.tmdbError == null && vm.hasTmdb
    val charts = remember(matched, kind) { matched.orEmpty().filter { !it.first.saga }.map { (r, l) -> r to l.filter(::pass) }.filter { (r, l) -> l.size >= if (r.top) 5 else 4 } }
    val sagas = remember(matched, kind) { sagasOf(matched, kind) }
    val cont = remember(movies, series, vm.positionsVersion, kind) { vm.continueTitles().filter(::pass) }
    val mine = remember(movies, series, vm.positionsVersion, kind) { vm.listTitles().filter(::pass) }
    val recent = if (kind == Tmdb.Kind.Tv) emptyList() else rememberRecent(movies)
    val topKeys = remember(charts) { charts.firstOrNull { it.first.top }?.second?.take(10)?.map { it.key }.orEmpty().toSet() }
    val fresh = remember(recent) { val from = System.currentTimeMillis() / 1000 - 14 * 86400; recent.filter { it.movie!!.item.added > from }.map { it.key }.toSet() }
    val cats = remember(movies, series, kind) {
        val m = if (kind == Tmdb.Kind.Tv) emptyList() else movies?.categories.orEmpty().filter { !movies?.byCategory?.get(it.id).isNullOrEmpty() }.map { Cat(true, it.id, it.name) }
        val s = if (kind == Tmdb.Kind.Movie) emptyList() else series?.categories.orEmpty().filter { !series?.byCategory?.get(it.id).isNullOrEmpty() }.map { Cat(false, it.id, it.name) }
        // In home una categoria di film, una di serie e così via.
        (0 until maxOf(m.size, s.size)).flatMap { listOfNotNull(m.getOrNull(it), s.getOrNull(it)) }
    }
    return Catalog(pending, charts, cont, mine, recent, topKeys, fresh, cats, sagas)
}

@Composable
private fun TitlesPage(vm: AppViewModel, kind: Tmdb.Kind?) {
    val movies = vm.movies
    val series = vm.series
    val cat = rememberCatalog(vm, kind)
    val pending = cat.pending; val charts = cat.charts; val cont = cat.cont; val mine = cat.mine; val recent = cat.recent; val cats = cat.cats
    val me = vm.profiles.firstOrNull { it.id == vm.currentProfile }?.name?.takeIf { vm.profiles.size > 1 }
    var menu by remember { mutableStateOf<Title?>(null) }
    val open = { c: Cat -> if (kind == null) vm.openCategory(Section.Discover, "${if (c.film) "m" else "s"}:${c.id}") else vm.openCategory(vm.section, c.id) }
    val card = @Composable { t: Title -> PosterCard(vm, t, top = t.key in cat.topKeys, fresh = t.key in cat.fresh) }

    Box(Modifier.fillMaxSize()) {
        NxPage(
            vm,
            title = { HeadTitle(if (kind == null) "Home" else if (kind == Tmdb.Kind.Movie) "Film" else "Serie", if (kind == null) null else ({ vm.section = Section.Discover })) },
            actions = { if (kind == null) { NxIcon(Icons.Default.Refresh, "Aggiorna") { vm.refreshAll() }; NxIcon(Icons.Outlined.FileDownload, "Download") { vm.section = Section.Downloads } } },
            chips = {
                if (kind == null) {
                    Chip("Serie", first = true) { vm.section = Section.Series }
                    Chip("Film") { vm.section = Section.Movies }
                    if (vm.jellyfin != null) Chip("Jellyfin") { vm.section = Section.Jellyfin }
                    Chip("Novità e popolari") { vm.openCategory(Section.Discover, NEW_ID) }
                }
                val all = listOfNotNull(Cat(true, ALL_ID, "Tutti i film").takeIf { kind != Tmdb.Kind.Tv }, Cat(false, ALL_ID, "Tutte le serie").takeIf { kind != Tmdb.Kind.Movie }) + cats
                // In home prima tutte quelle dei film, poi quelle delle serie.
                val groups = listOf(true to "Film", false to "Serie").flatMap { (film, label) ->
                    val (whole, own) = all.filter { it.film == film }.partition { it.id == ALL_ID }
                    val l = (whole + own.sortedWith(compareBy(byName) { it.name })).map { (if (film) "m:" else "s:") + it.id to it.name }
                    if (l.isEmpty() || kind != null) l else listOf("" to label) + l
                }
                DropChip("Tutte le categorie", groups) { open(Cat(it.startsWith("m:"), it.drop(2), "")) }
            },
        ) {
            if (movies == null && series == null) {
                item { HeroFrame { Box(Modifier.fillMaxSize().shimmer()) } }
                items(2) { SkeletonRow() }
                return@NxPage
            }
            item("hero") { TitleHero(vm, kind, charts, recent.ifEmpty { series?.let { vm.seriesFor(ALL_ID).take(12).map { e -> e.title() } }.orEmpty() }, pending) }
            vm.tmdbError?.let { e -> item("error") { NxText("$e Controlla la chiave in Impostazioni.", 13, color = C.Danger, lines = 3, modifier = Modifier.padding(12.dp)) } }
            if (cont.isNotEmpty()) item("cont") {
                NxRow(if (me != null) "$me, continua a guardare:" else "Continua a guardare") { items(cont, key = { it.key }) { t -> Box(Modifier.animateItem()) { ContinueCard(vm, t) { menu = t } } } }
            }
            if (pending) items(2, key = { "sk$it" }) { SkeletonRow() }
            val extra = {
                if (cat.sagas.isNotEmpty()) item("sagas") { SagaRow(vm, cat.sagas) }
                if (mine.isNotEmpty()) item("mine") { MineRow(vm, mine) }
                if (recent.isNotEmpty()) item("recent") { NxRow("Aggiunti di recente", { open(Cat(true, ALL_ID, "")) }) { items(recent, key = { it.key }) { card(it) } } }
            }
            charts.forEachIndexed { i, (r, l) ->
                item(r.id) {
                    if (r.top) NxRow("Top 10 " + when (kind) { Tmdb.Kind.Movie -> "dei film di oggi"; Tmdb.Kind.Tv -> "delle serie di oggi"; null -> "di oggi" }) { itemsIndexed(l.take(10), key = { _, t -> t.key }) { n, t -> RankCard(vm, t, n + 1) } }
                    else NxRow(r.title) { items(l.take(40), key = { it.key }) { card(it) } }
                }
                if (i == 1) extra()
            }
            if (charts.size < 2 && !pending) extra()
            items(cats, key = { "c:${it.film}:${it.id}" }) { c ->
                val l = remember(c, movies, series) { if (c.film) vm.moviesFor(c.id).take(24).map { it.title() } else vm.seriesFor(c.id).take(24).map { it.title() } }
                NxRow(c.name, { open(c) }) { items(l, key = { it.key }) { card(it) } }
            }
        }
        LoadingBadge(vm, null)
    }
    menu?.let { TitleSheet(vm, it) { menu = null } }
}

@Composable
private fun MineRow(vm: AppViewModel, mine: List<Title>) = NxRow("La mia lista", { vm.section = Section.MyList }) { items(mine, key = { it.key }) { PosterCard(vm, it, Modifier.animateItem().width(posterW)) } }

@Composable
internal fun SkeletonRow() = Column(Modifier.padding(top = 18.dp)) {
    Box(Modifier.padding(start = edge, bottom = 8.dp).width(170.dp).height(18.dp).clip(PosterShape).shimmer())
    Row(Modifier.padding(start = edge), Arrangement.spacedBy(6.dp)) { repeat(columns) { Box(Modifier.width(posterW).aspectRatio(PosterRatio).clip(PosterShape).shimmer()) } }
}

@Composable
internal fun HeroFrame(ratio: Float = 974f / 1407f, onClick: (() -> Unit)? = null, content: @Composable BoxScope.() -> Unit) {
    val shape = RoundedCornerShape(12.dp)
    // Sul tablet è largo quanto la pagina e lascia vedere la prima riga.
    val c = LocalConfiguration.current
    val size = if (wide) Modifier.padding(horizontal = 16.dp).fillMaxWidth().height(minOf(c.screenWidthDp / 1.6f, c.screenHeightDp * 0.6f).dp) else Modifier.padding(horizontal = 20.dp).fillMaxWidth().aspectRatio(ratio)
    Box(
        size.clip(shape).background(Nx.Sheet)
            .then(if (onClick != null) Modifier.tap(onClick = onClick) else Modifier).border(1.dp, Color(0x80FFFAF0), shape),
        content = content,
    )
}

/** Il titolo grande di ogni pagina: scelto una volta, cambia alla prossima apertura dell'app. */
private val heroPick = HashMap<String, String>()

@Composable
internal fun rememberHero(kind: Tmdb.Kind?, charts: List<Pair<Tmdb.Row, List<Title>>>, spare: List<Title>, pending: Boolean, page: String = "$kind"): Title? = remember(charts, spare, pending) {
    if (pending) null else {
        val pool = charts.take(3).flatMap { it.second.take(12) }.filter { it.tmdb?.poster != null }.ifEmpty { spare.take(12) }
        (pool.firstOrNull { it.key == heroPick[page] } ?: pool.randomOrNull())?.also { heroPick[page] = it.key }
    }
}

@Composable
internal fun TitleHero(vm: AppViewModel, kind: Tmdb.Kind?, charts: List<Pair<Tmdb.Row, List<Title>>>, spare: List<Title>, pending: Boolean, page: String = "$kind") {
    val t = rememberHero(kind, charts, spare, pending, page)
    if (t == null) { HeroFrame { Box(Modifier.fillMaxSize().shimmer()) }; return }
    val tm = rememberTmdb(vm, t.kind, t.name, t.year, t.tmdb)
    val (art, ready) = rememberArt(vm, tm)
    val rank = (charts.firstOrNull { it.first.top }?.second?.indexOfFirst { it.key == t.key } ?: -1) + 1
    @Suppress("UNUSED_VARIABLE") val v = vm.positionsVersion
    val mine = vm.inMyList(t)
    if (wide) {
        HeroFrame(onClick = { vm.openTitle(t) }) {
            if (ready || tm == null) WideHero(t, tm, art, rank, mine, { vm.playNow(t) }, { vm.choosePlaylists(t) }) { vm.toggleMyList(t) }
        }
        return
    }
    HeroFrame(onClick = { vm.openTitle(t) }) {
        if (ready || tm == null) HeroPicture(t, tm, art)
        Column(Modifier.align(Alignment.BottomCenter).padding(start = 16.dp, end = 16.dp, bottom = 12.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            HeroMark(t, tm, art)
            VSpace(14.dp)
            if (rank in 1..10) Row(verticalAlignment = Alignment.CenterVertically) { TopBadge(); HSpace(6.dp); NxText("Oggi al n° $rank" + if (kind == null) "" else if (kind == Tmdb.Kind.Movie) " tra i film" else " tra le serie", 14, 600) }
            else NxText((listOf(if (t.isMovie) "Film" else "Serie") + art?.genres.orEmpty().take(3) + listOfNotNull(t.year?.take(4))).joinToString("  •  "), 13, color = Nx.Soft)
            VSpace(12.dp)
            NxButton(if (t.isMovie) "Riproduci film" else "Riproduci serie", Icons.Default.PlayArrow, true, Modifier.fillMaxWidth()) { vm.playNow(t) }
            VSpace(8.dp)
            NxButton("La mia lista", null, false, Modifier.fillMaxWidth(), mark = mine, onLong = { vm.choosePlaylists(t) }) { vm.toggleMyList(t) }
        }
    }
}

/** Il titolo grande del tablet: scena in orizzontale, a sinistra logo, trama e pulsanti. */
@Composable
private fun BoxScope.WideHero(t: Title, tm: Tmdb.Card?, art: Tmdb.Art?, rank: Int, mine: Boolean, onPlay: () -> Unit, onPlaylists: () -> Unit, onList: () -> Unit) {
    Artwork(Tmdb.img(tm?.backdrop, "w1280") ?: t.poster, "", Modifier.fillMaxSize())
    Box(Modifier.fillMaxSize().background(Brush.horizontalGradient(0f to Color(0xCC050505), 0.55f to Color.Transparent)))
    Box(Modifier.fillMaxSize().background(Brush.verticalGradient(0.5f to Color.Transparent, 1f to Color(0x99050505))))
    Column(Modifier.align(Alignment.BottomStart).padding(22.dp).width(383.dp)) {
        if (art?.logo != null) AsyncImage(Tmdb.img(art.logo, "w500"), t.name, Modifier.widthIn(max = 383.dp).height(100.dp), contentScale = ContentScale.Fit, alignment = Alignment.BottomStart)
        else NxText(tm?.title?.ifEmpty { null } ?: t.name, 40, 900, lines = 3, lineHeight = 1.05f)
        VSpace(12.dp)
        if (rank in 1..10) { Row(verticalAlignment = Alignment.CenterVertically) { TopBadge(); HSpace(6.dp); NxText("Oggi al n° $rank", 14, 600) }; VSpace(8.dp) }
        val plot = tm?.overview?.ifBlank { null }
        NxText(plot ?: (listOf(if (t.isMovie) "Film" else "Serie") + art?.genres.orEmpty().take(3)).joinToString("  •  "), 14, lines = 3, lineHeight = 1.42f)
        VSpace(14.dp)
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            NxButton("Riproduci", Icons.Default.PlayArrow, true, Modifier.width(150.dp), onClick = onPlay)
            NxButton("La mia lista", null, false, Modifier.width(150.dp), mark = mine, onLong = onPlaylists, onClick = onList)
        }
    }
}

/** Locandina senza scritte, se TMDB l'ha; il secondo valore dice se la risposta è arrivata. */
@Composable
internal fun rememberArt(vm: AppViewModel, tm: Tmdb.Card?): Pair<Tmdb.Art?, Boolean> {
    if (tm?.art != null) return tm.art to true
    val v by produceState<Pair<Tmdb.Art?, Boolean>>(null to false, tm?.id, tm?.kind, vm.tmdbKey) { value = null to false; if (tm != null) value = Tmdb.art(vm.tmdbKey, tm) to true }
    return v
}

@Composable
internal fun HeroPicture(t: Title, tm: Tmdb.Card?, art: Tmdb.Art?) {
    val url = Tmdb.img(art?.bare, "w780") ?: Tmdb.img(tm?.poster, "w780") ?: t.poster
    AsyncImage(url, null, Modifier.fillMaxSize().rise(zoom = true), contentScale = ContentScale.Crop, alignment = Alignment.TopCenter)
    Box(Modifier.fillMaxSize().background(Brush.verticalGradient(0.45f to Color.Transparent, 0.8f to Color(0xB3050505), 1f to Color(0xF2050505))))
}

/** Il logo del titolo sopra l'immagine; se la locandina ha già il titolo stampato non si ripete. */
@Composable
internal fun HeroMark(t: Title, tm: Tmdb.Card?, art: Tmdb.Art?) {
    if (art?.bare == null && (tm?.poster != null || t.poster != null)) return
    if (art?.logo != null) AsyncImage(Tmdb.img(art.logo, "w500"), t.name, Modifier.fillMaxWidth(0.75f).heightIn(max = 110.dp), contentScale = ContentScale.Fit)
    else NxText(tm?.title?.ifEmpty { null } ?: t.name, 32, 900, lines = 3, align = TextAlign.Center, lineHeight = 1.05f)
}

// ---------- Novità, griglia di una categoria ----------

@Composable
private fun NewPage(vm: AppViewModel) {
    val matched = rememberMatched(vm, vm.movies, vm.series)
    val recent = rememberRecent(vm.movies)
    val tops = remember(matched) {
        Tmdb.Kind.entries.map { k ->
            val ids = listOf("top", "trend", if (k == Tmdb.Kind.Movie) "popm" else "popt")
            k to matched.orEmpty().filter { it.first.id in ids }.flatMap { it.second }.filter { it.kind == k }.distinctBy { it.key }.take(10)
        }
    }
    NxPage(vm, title = { HeadTitle("Novità e popolari") { vm.closeCategory(Section.Discover) } }) {
        if (recent.isNotEmpty()) item { NxRow("Aggiunti di recente") { items(recent, key = { it.key }) { PosterCard(vm, it, fresh = true) } } }
        if (matched == null && vm.hasTmdb && vm.tmdbError == null) items(2) { SkeletonRow() }
        tops.filter { it.second.size >= 5 }.forEach { (k, l) ->
            item { NxRow(if (k == Tmdb.Kind.Movie) "Top 10 dei film di oggi" else "Top 10 delle serie di oggi") { itemsIndexed(l, key = { _, t -> t.key }) { i, t -> RankCard(vm, t, i + 1) } } }
        }
        matched.orEmpty().filter { it.first.id in listOf("trend", "popm", "popt", "best") && it.second.size > 3 }.forEach { (r, l) ->
            item(r.id) { NxRow(r.title) { items(l.take(40), key = { it.key }) { PosterCard(vm, it) } } }
        }
    }
}

/** I titoli di una collezione, dal primo uscito; oppure tutte le collezioni. */
@Composable
private fun SagaGrid(vm: AppViewModel, section: Section, open: String) {
    val matched = rememberMatched(vm, vm.movies, vm.series)
    val one = matched?.firstOrNull { it.first.id == open.substringAfter('/') }
    if (one == null) { SagasPage(vm, section, remember(matched) { sagasOf(matched, kindOf(section)) }); return }
    Column(Modifier.fillMaxSize().statusBarsPadding()) {
        SubHead(one.first.title, { vm.leaveCategory(section) })
        PosterGrid(vm, one.second)
    }
}

@Composable
internal fun PosterGrid(vm: AppViewModel, list: List<Title>) = PosterGrid(vm, list, { it.key }) { PosterCard(vm, it, Modifier.fillMaxWidth()) }

@Composable
private fun <T> PosterGrid(vm: AppViewModel, list: List<T>, key: (T) -> Any, card: @Composable (T) -> Unit) {
    val state = rememberLazyGridState()
    ScrollTopEffect(vm) { state.scrollToItem(0) }
    LazyVerticalGrid(GridCells.Fixed(columns), state = state, contentPadding = PaddingValues(start = edge, end = edge, top = 6.dp, bottom = navSpace()), horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        gridItems(list, key = key) { card(it) }
    }
}

@Composable
private fun TitleGrid(vm: AppViewModel, film: Boolean, id: String, close: () -> Unit) {
    val section = if (film) Section.Movies else Section.Series
    val lib = if (film) vm.movies else vm.series
    val name = if (id == ALL_ID) (if (film) "Tutti i film" else "Tutte le serie") else lib?.categories?.firstOrNull { it.id == id }?.name ?: ""
    val list = remember(lib, id, vm.positionsVersion, vm.sortOf(section)) { if (film) vm.moviesFor(id).map { it.title() } else vm.seriesFor(id).map { it.title() } }
    Column(Modifier.fillMaxSize().statusBarsPadding()) {
        SubHead(name, close) { SortButton(vm, section, compact = true) }
        if (lib == null) DownloadProgress(if (film) "Caricamento film…" else "Caricamento serie…", if (film) vm.moviesProgress else vm.seriesProgress)
        else if (list.isEmpty()) Empty("Nessun contenuto.")
        else PosterGrid(vm, list)
    }
}

@Composable
internal fun SubHead(title: String, back: (() -> Unit)?, actions: @Composable RowScope.() -> Unit = {}) {
    Row(Modifier.fillMaxWidth().height(48.dp).padding(start = 4.dp, end = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        if (back != null) NxIcon(Icons.AutoMirrored.Filled.ArrowBack, "Indietro", 24.dp, onClick = back) else HSpace(12.dp)
        NxText(title, 21, 600, modifier = Modifier.weight(1f).padding(horizontal = 8.dp))
        actions()
    }
}

@Composable
private fun SubPage(vm: AppViewModel, title: String, content: @Composable () -> Unit) {
    Column(Modifier.fillMaxSize().statusBarsPadding()) {
        SubHead(title, { vm.back() })
        Column(Modifier.weight(1f).align(Alignment.CenterHorizontally).widthIn(max = 720.dp).padding(horizontal = 16.dp).padding(bottom = navSpace() - 16.dp)) { content() }
    }
}

// ---------- Canali live ----------

@Composable
private fun LivePage(vm: AppViewModel) {
    val lib = vm.live
    val favs = remember(lib, vm.favorites, vm.sortOf(Section.Live)) { if (lib == null) emptyList() else vm.channelsFor(FAVORITES_ID) }
    val lists = rememberChannelLists(vm)
    val cats = remember(lib) { lib?.categories.orEmpty().filter { !lib?.byCategory?.get(it.id).isNullOrEmpty() } }
    val top = remember(lib, favs) { lib?.items?.firstOrNull { it.streamId == vm.settings.lastStreamId } ?: favs.firstOrNull() ?: lib?.items?.firstOrNull { vm.epg.nowNext(it).first != null } ?: lib?.items?.firstOrNull() }
    NxPage(
        vm, title = { HeadTitle("Canali live") }, actions = { NxIcon(Icons.Default.Refresh, "Aggiorna la playlist") { vm.refreshAll() } },
        chips = {
            Chip("Preferiti", first = true) { vm.openCategory(Section.Live, FAVORITES_ID) }
            Chip("Tutti i canali") { vm.openCategory(Section.Live, ALL_ID) }
            DropChip("Tutte le categorie", cats.map { it.id to it.name }) { vm.openCategory(Section.Live, it) }
        },
    ) {
        if (lib == null) { if (vm.error != null) item { Empty(vm.error!!) } else items(3) { SkeletonRow() }; return@NxPage }
        if (top != null) item("hero") { ChannelHero(vm, top, if (top in favs) favs else vm.channelsFor(top.categoryId ?: ALL_ID)) }
        if (favs.isNotEmpty()) item("fav") { ChannelsRow(vm, "I tuoi canali preferiti", favs, FAVORITES_ID) }
        lists.forEach { (id, name, l) -> item(id) { ChannelsRow(vm, name, l, id) } }
        items(cats, key = { it.id }) { c -> ChannelsRow(vm, c.name, remember(lib, c.id, vm.sortOf(Section.Live), vm.favorites) { vm.channelsFor(c.id) }, c.id) }
    }
}

/** Le playlist con dei canali: id come categoria, nome e canali. */
@Composable
internal fun rememberChannelLists(vm: AppViewModel): List<Triple<String, String, List<Channel>>> = remember(vm.live, vm.positionsVersion, vm.sortOf(Section.Live)) {
    vm.channelPlaylists().map { (id, name) -> Triple(id, name, vm.channelsFor(id)) }.filter { it.third.isNotEmpty() }
}

@Composable
private fun ChannelsRow(vm: AppViewModel, title: String, list: List<Channel>, id: String) =
    NxRow(title, { vm.section = Section.Live; vm.openCategory(Section.Live, id) }, if (id.startsWith(PLAYLIST_ID)) ({ vm.playlistEdit = id.removePrefix(PLAYLIST_ID) }) else null) { items(list.take(40), key = { it.streamId }) { ChannelCard(vm, it, list) } }

private fun now() = System.currentTimeMillis() / 1000

@Composable
internal fun ChannelCard(vm: AppViewModel, ch: Channel, playlist: List<Channel>, modifier: Modifier = Modifier.width(if (wide) 225.dp else 168.dp), nameFirst: Boolean = false) {
    @Suppress("UNUSED_VARIABLE") val tick = vm.epgVersion
    val now = vm.epg.nowNext(ch).first
    // Toccando parte il canale, tenendo premuto si apre la sua scheda.
    Column(modifier.tap({ vm.push(Screen.ChannelDetail(ch, playlist)) }) { vm.playChannel(ch, playlist) }) {
        ChannelArt(ch, Modifier.fillMaxWidth().aspectRatio(16f / 9f).clip(PosterShape)) { if (now != null) ProgressLine(now.progressAt(now()), Modifier.align(Alignment.BottomCenter).fillMaxWidth()) }
        val (a, b) = if (nameFirst || now == null) ch.name to (now?.title ?: "In diretta") else now.title to ch.name
        NxText(a, 13, 600, modifier = Modifier.padding(top = 6.dp))
        NxText(b, 12, color = C.Text2)
    }
}

@Composable
internal fun ChannelArt(ch: Channel, modifier: Modifier, size: Int = 18, named: Boolean = false, over: @Composable BoxScope.() -> Unit = {}) {
    Box(modifier.background(Brush.linearGradient(listOf(Color(0xFF2E281A), Color(0xFF14110B)))), Alignment.Center) {
        var ok by remember(ch.logo) { mutableStateOf(!ch.logo.isNullOrBlank()) }
        if (ok) AsyncImage(ch.logo, null, Modifier.fillMaxSize(0.6f), contentScale = ContentScale.Fit, onError = { ok = false })
        // Dal solo logo non sempre si capisce che canale è.
        if (ok && named) NxText(ch.name, 12, 600, lines = 2, align = TextAlign.Center, modifier = Modifier.align(Alignment.BottomCenter).fillMaxWidth().background(Color(0x99000000)).padding(horizontal = 8.dp, vertical = 7.dp))
        if (!ok) NxText(ch.name, size, 700, lines = 2, align = TextAlign.Center, modifier = Modifier.padding(10.dp))
        over()
    }
}

@Composable
private fun ChannelHero(vm: AppViewModel, ch: Channel, playlist: List<Channel>) {
    LaunchedEffect(ch) { vm.ensureShortEpg(ch) }
    @Suppress("UNUSED_VARIABLE") val tick = vm.epgVersion
    val now = vm.epg.nowNext(ch).first
    if (wide) {
        HeroFrame(onClick = { vm.push(Screen.ChannelDetail(ch, playlist)) }) {
            ChannelArt(ch, Modifier.align(Alignment.CenterEnd).fillMaxHeight().fillMaxWidth(0.55f), 48)
            Box(Modifier.fillMaxSize().background(Brush.horizontalGradient(0.4f to Nx.Sheet, 0.75f to Color.Transparent)))
            Column(Modifier.align(Alignment.BottomStart).padding(22.dp).width(383.dp)) {
                NxText(now?.title ?: ch.name, 36, 800, lines = 3, lineHeight = 1.1f)
                VSpace(12.dp)
                Row(verticalAlignment = Alignment.CenterVertically) { LiveDot(); NxText("  •  ${ch.name}" + (now?.let { "  •  ${it.timeRange}" } ?: ""), 14, color = Nx.Soft) }
                now?.description?.ifBlank { null }?.let { NxText(it, 14, lines = 3, modifier = Modifier.padding(top = 10.dp), lineHeight = 1.42f) }
                if (now != null) ProgressLine(now.progressAt(now()), Modifier.padding(top = 14.dp).width(308.dp))
                VSpace(14.dp)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    NxButton("Guarda", Icons.Default.PlayArrow, true, Modifier.width(150.dp)) { vm.playChannel(ch, playlist) }
                    NxButton("Guida TV", Icons.Outlined.Info, false, Modifier.width(150.dp)) { vm.push(Screen.ChannelDetail(ch, playlist)) }
                }
            }
        }
        return
    }
    HeroFrame(0.86f, { vm.push(Screen.ChannelDetail(ch, playlist)) }) {
        ChannelArt(ch, Modifier.fillMaxWidth().fillMaxHeight(0.52f))
        Column(Modifier.align(Alignment.BottomCenter).padding(start = 16.dp, end = 16.dp, bottom = 12.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            NxText(now?.title ?: ch.name, 24, 800, lines = 2, align = TextAlign.Center, lineHeight = 1.15f)
            VSpace(8.dp)
            Row(verticalAlignment = Alignment.CenterVertically) { LiveDot(); NxText("  •  ${ch.name}" + (now?.let { "  •  ${it.timeRange}" } ?: ""), 13, color = Nx.Soft) }
            if (now != null) ProgressLine(now.progressAt(now()), Modifier.padding(top = 10.dp).fillMaxWidth())
            VSpace(12.dp)
            NxButton("Guarda", Icons.Default.PlayArrow, true, Modifier.fillMaxWidth()) { vm.playChannel(ch, playlist) }
            VSpace(8.dp)
            NxButton("Guida TV", Icons.Outlined.Info, false, Modifier.fillMaxWidth()) { vm.push(Screen.ChannelDetail(ch, playlist)) }
        }
    }
}

@Composable
internal fun LiveDot() = Row(verticalAlignment = Alignment.CenterVertically) { Box(Modifier.size(7.dp).background(C.Live, CircleShape)); HSpace(6.dp); NxText("In diretta", 13, 600) }

@Composable
private fun ChannelsPage(vm: AppViewModel, section: Section, id: String) {
    val lib = vm.live
    if (lib == null) { if (vm.error != null) Empty(vm.error!!) else Loading("Caricamento canali…"); return }
    val locked = section == Section.Live && vm.settings.singleChannelList && id == ALL_ID
    val list = remember(lib, id, vm.favorites, vm.positionsVersion, vm.sortOf(Section.Live)) { vm.channelsFor(id) }
    val name = if (locked) "Canali live" else vm.channelListName(id)
    Column(Modifier.fillMaxSize().statusBarsPadding()) {
        SubHead(name, if (locked) null else ({ vm.closeCategory(section) })) {
            if (locked) NxIcon(Icons.Default.Refresh, "Aggiorna la playlist", 22.dp) { vm.refreshAll() }
            SortButton(vm, Section.Live, compact = true)
        }
        val cats = remember(lib, vm.positionsVersion) { listOf(FAVORITES_ID to "Preferiti") + vm.channelPlaylists() + (ALL_ID to "Tutti i canali") + vm.categoriesOf(Section.Live).map { it.id to it.name } }
        Box(Modifier.padding(start = edge, top = 4.dp, bottom = 8.dp)) {
            DropChip("Tutte le categorie", cats) { if (section == Section.Categories) vm.openFromCategories(Section.Live, it) else vm.openCategory(section, it) }
        }
        if (list.isEmpty()) { Empty(if (id == FAVORITES_ID) "Nessun preferito. Tieni premuto un canale e aggiungilo dalla sua scheda." else "Nessun canale."); return }
        val state = rememberLazyGridState()
        ScrollTopEffect(vm) { state.scrollToItem(0) }
        LazyVerticalGrid(if (wide) GridCells.Adaptive(225.dp) else GridCells.Fixed(2), state = state, contentPadding = PaddingValues(start = edge, end = edge, top = 6.dp, bottom = navSpace()), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
            gridItems(list, key = { it.streamId }) { ChannelCard(vm, it, list, Modifier.fillMaxWidth()) }
        }
    }
}

// ---------- Categorie ----------

/** Le voci della pagina "Categorie", su ogni schermo. */
internal fun categoryTiles(vm: AppViewModel, kind: Section): List<Pair<String, String>> =
    (if (kind == Section.Live) listOf(FAVORITES_ID to "Preferiti") + vm.channelPlaylists() else emptyList()) +
        (ALL_ID to when (kind) { Section.Live -> "Tutti i canali"; Section.Movies -> "Tutti i film"; else -> "Tutte le serie" }) +
        // I canali restano nell'ordine della lista, che di solito mette prima quelli del proprio Paese.
        vm.categoriesOf(kind).let { l -> if (kind == Section.Live) l else l.sortedWith(compareBy(byName) { it.name }) }.map { it.id to it.name }

/** Ordine alfabetico senza badare a maiuscole e accenti. */
private val byName: java.util.Comparator<String> = java.text.Collator.getInstance().let { c -> java.util.Comparator { a, b -> c.compare(a, b) } }

internal val categoryKinds = listOf(Section.Movies to "Film", Section.Series to "Serie", Section.Live to "Canali")

/** Film, serie o canali, e sotto le loro categorie. */
@Composable
private fun CategoriesPage(vm: AppViewModel) {
    val kind = vm.categoryKind
    val lib = when (kind) { Section.Live -> vm.live; Section.Movies -> vm.movies; else -> vm.series }
    val tiles = remember(lib, vm.positionsVersion) { if (lib == null) emptyList() else categoryTiles(vm, kind) }
    val cols = if (wide) (LocalConfiguration.current.screenWidthDp / 230).coerceAtLeast(3) else 2
    key(kind) {
        NxPage(vm, title = { HeadTitle("Categorie") }, chips = {
            categoryKinds.forEachIndexed { i, (s, name) -> Chip(name, first = i == 0, on = s == kind) { vm.categoryKind = s } }
        }) {
            if (lib == null) {
                item { if (vm.error != null) Empty(vm.error!!) else Box(Modifier.fillMaxWidth().padding(top = 80.dp), Alignment.Center) { Loading("Caricamento categorie…") } }
                return@NxPage
            }
            items(tiles.chunked(cols), key = { it.first().first }) { row ->
                Row(Modifier.padding(horizontal = edge).padding(top = 8.dp), Arrangement.spacedBy(8.dp)) {
                    row.forEach { (id, name) -> CategoryTile(name, Modifier.weight(1f).height(76.dp).tap { vm.openFromCategories(kind, id) }) }
                    repeat(cols - row.size) { Spacer(Modifier.weight(1f)) }
                }
            }
        }
    }
}

@Composable
internal fun CategoryTile(name: String, modifier: Modifier) = Box(
    modifier.clip(RoundedCornerShape(8.dp)).background(Brush.linearGradient(listOf(Color(0xFF3A3220), Color(0xFF14110B)))).border(1.dp, Nx.Line, RoundedCornerShape(8.dp)).padding(horizontal = 14.dp),
    Alignment.CenterStart,
) { NxText(name, 15, 600, lines = 2) }

// ---------- Cerca ----------

@Composable
private fun SearchPage(vm: AppViewModel, onVoiceSearch: () -> Unit) {
    val q = vm.searchQuery
    val scope = vm.searchScope
    val results = remember(q, scope, vm.live, vm.movies, vm.series) { vm.search(q, scope) }
    val jellyfin = rememberJellyfin(vm, q, scope)
    val sagas = rememberFoundSagas(vm, q, scope)
    val matched = rememberMatched(vm, vm.movies, vm.series)
    val recent = rememberRecent(vm.movies)
    val tips = remember(matched, recent) { matched?.firstOrNull { it.first.id == "trend" }?.second.orEmpty().let { l -> l + recent.filter { r -> l.none { it.key == r.key } } }.take(25) }
    val focus = remember { FocusRequester() }
    val fm = LocalFocusManager.current
    LaunchedEffect(Unit) { if (vm.enteredSection == Section.Search) { vm.enteredSection = null; if (q.isEmpty()) runCatching { focus.requestFocus() } } }
    Column(Modifier.fillMaxSize().statusBarsPadding().imePadding()) {
        Row(Modifier.fillMaxWidth().height(48.dp).background(Nx.Bar).padding(horizontal = 14.dp), verticalAlignment = Alignment.CenterVertically) {
            NxIcon(Icons.AutoMirrored.Filled.ArrowBack, "Indietro", 24.dp, Nx.Soft) { fm.clearFocus(); vm.back() }
            BasicTextField(
                q, vm::setQuery, Modifier.weight(1f).padding(horizontal = 6.dp).focusRequester(focus), singleLine = true, cursorBrush = SolidColor(C.Text),
                textStyle = TextStyle(color = C.Text, fontSize = 17.sp, fontFamily = Dueffe.Body),
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search), keyboardActions = KeyboardActions(onSearch = { fm.clearFocus() }),
                decorationBox = { inner -> if (q.isEmpty()) NxText("Cerca canali, film e serie…", 17, color = C.Text2); inner() },
            )
            if (q.isEmpty()) NxIcon(Icons.Outlined.Mic, "Ricerca vocale", 26.dp, Nx.Soft, onVoiceSearch) else NxIcon(Icons.Default.Close, "Cancella ricerca", 26.dp, Nx.Soft) { vm.setQuery("") }
        }
        LazyRow(Modifier.padding(top = 10.dp), horizontalArrangement = Arrangement.spacedBy(6.dp), contentPadding = PaddingValues(horizontal = 12.dp)) {
            items(com.carellice.iptvision.SearchScope.entries - com.carellice.iptvision.SearchScope.Seen) { s -> Pill(s.label, s == scope) { vm.changeScope(s) } }
        }
        if (q.isBlank()) {
            LazyVerticalGrid(GridCells.Fixed(if (wide) 2 else 1), contentPadding = PaddingValues(top = 14.dp, bottom = navSpace())) {
                item(span = { GridItemSpan(maxLineSpan) }) { Column {
                    Row(Modifier.padding(horizontal = edge).padding(bottom = 14.dp), Arrangement.spacedBy(8.dp)) {
                        NxButton("Cosa guardo?", Icons.Outlined.Lightbulb, false, Modifier.weight(1f), Nx.Bar) { vm.openQuiz() }
                        NxButton("Fortunato", Icons.Outlined.Casino, false, Modifier.weight(1f), Nx.Bar) { vm.openQuiz(lucky = true) }
                    }
                    RowTitle("Serie TV e film consigliati")
                } }
                gridItems(tips, key = { it.key }) { TipRow(vm, it) }
            }
            return@Column
        }
        val titles = remember(results) { results.movies.map { it.title() } + results.series.map { it.title() } }
        LazyVerticalGrid(GridCells.Fixed(columns), contentPadding = PaddingValues(start = edge, end = edge, bottom = navSpace()), horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            fun full(content: @Composable () -> Unit) = item(span = { GridItemSpan(maxLineSpan) }) { content() }
            if (results.categories.isNotEmpty()) full {
                LazyRow(Modifier.padding(top = 10.dp).bleed(), horizontalArrangement = Arrangement.spacedBy(6.dp), contentPadding = PaddingValues(horizontal = 12.dp)) {
                    items(results.categories) { c -> Chip(c.name) { vm.openCategoryHit(c) } }
                }
            }
            if (sagas.isNotEmpty()) full { Box(Modifier.bleed().padding(top = 14.dp)) { RowTitle("Collezioni") } }
            gridItems(sagas, key = { it.open }) { s -> Box(Modifier.fillMaxWidth().aspectRatio(PosterRatio).clip(PosterShape).tap { fm.clearFocus(); vm.openCategory(Section.Search, s.open) }) { SagaFound(s, PosterShape) } }
            if (results.channels.isNotEmpty()) full { Box(Modifier.bleed()) { NxRow("Canali live") { items(results.channels, key = { it.streamId }) { ChannelCard(vm, it, results.channels, nameFirst = true) } } } }
            if (jellyfin.isNotEmpty()) full { Box(Modifier.bleed().padding(top = 14.dp)) { RowTitle("Su Jellyfin") } }
            gridItems(jellyfin, key = { it.key }) { PosterCard(vm, it, Modifier.fillMaxWidth()) }
            if (titles.isNotEmpty()) full { Box(Modifier.bleed().padding(top = 14.dp)) { RowTitle("Film e TV") } }
            gridItems(titles, key = { it.key }) { PosterCard(vm, it, Modifier.fillMaxWidth()) }
            full {
                if (vm.moviesLoading || vm.seriesLoading) NxText("Carico anche film e serie…", 13, color = C.Text2, modifier = Modifier.padding(top = 14.dp))
                else if (results.total == 0 && jellyfin.isEmpty() && sagas.isEmpty()) Empty("Nessun risultato per \"$q\".", Modifier.fillMaxWidth().height(200.dp))
            }
        }
    }
}

/** Una riga che esce dal margine della griglia, da bordo a bordo. */
@Composable
private fun Modifier.bleed(): Modifier {
    val side = edge
    return layout { m, c ->
        val e = side.roundToPx()
        val p = m.measure(c.copy(minWidth = c.maxWidth + e * 2, maxWidth = c.maxWidth + e * 2))
        layout(c.maxWidth, p.height) { p.place(-e, 0) }
    }
}

@Composable
private fun TipRow(vm: AppViewModel, t: Title) {
    val tm = rememberTmdb(vm, t.kind, t.name, t.year, t.tmdb)
    Row(Modifier.fillMaxWidth().padding(start = edge, end = 4.dp, bottom = 8.dp).tap { vm.openTitle(t) }, verticalAlignment = Alignment.CenterVertically) {
        Artwork(Tmdb.img(tm?.backdrop, "w300") ?: t.poster, t.initials, Modifier.width(136.dp).aspectRatio(16f / 9f).clip(PosterShape))
        NxText(tm?.title?.ifEmpty { null } ?: t.name, 15, 600, lines = 2, modifier = Modifier.weight(1f).padding(horizontal = 10.dp))
        Box(Modifier.size(48.dp).tap { vm.playNow(t) }, Alignment.Center) { PlayRing(32.dp) }
    }
}

// ---------- Il mio D Vision ----------

@Composable
private fun MyPage(vm: AppViewModel) {
    val cont = remember(vm.movies, vm.series, vm.positionsVersion) { vm.continueTitles() }
    val mine = remember(vm.movies, vm.series, vm.positionsVersion) { vm.listTitles() }
    val seen = remember(vm.movies, vm.series, vm.positionsVersion) { seenGroups(vm.seenTitles()).flatMap { it.second }.take(20) }
    // "Da rivedere" senza titoli, o coi soli episodi (si vedono nella loro serie), non ha niente da mostrare.
    val playlists = remember(vm.movies, vm.series, vm.positionsVersion) { vm.playlists().map { it to vm.titlesIn(it) }.filter { (p, l) -> p.id != Playlist.AGAIN || l.isNotEmpty() || p.hasChannels } }
    val channels = rememberChannelLists(vm)
    val rest = remember(mine, playlists) { mine.outside(playlists) }
    val favs = remember(vm.live, vm.favorites) { if (vm.live == null) emptyList() else vm.channelsFor(FAVORITES_ID) }
    var menu by remember { mutableStateOf<Title?>(null) }
    var sheet by remember { mutableStateOf(false) }
    val cols = columns
    val name = vm.profiles.firstOrNull { it.id == vm.currentProfile }?.name ?: "Il mio D Vision"
    NxPage(
        vm, glow = false,
        title = {
            Row(Modifier.tap { sheet = true }, verticalAlignment = Alignment.CenterVertically) {
                ProfileTile(vm, vm.currentProfile, 32.dp, 6.dp); HSpace(10.dp); NxText(name, 25, 700)
                Icon(Icons.Default.ArrowDropDown, "Profilo e impostazioni", tint = C.Text, modifier = Modifier.size(28.dp))
            }
        },
        actions = { NxIcon(Icons.Outlined.FileDownload, "Download") { vm.section = Section.Downloads }; NxIcon(Icons.Outlined.Settings, "Impostazioni", 24.dp) { vm.section = Section.Settings } },
    ) {
        item("dl") {
            val shape = RoundedCornerShape(8.dp)
            Row(Modifier.padding(start = edge, end = edge, top = 16.dp).fillMaxWidth().clip(shape).tap { vm.section = Section.Downloads }.background(Color(0xFF14110B)).border(1.dp, Nx.Line, shape).padding(14.dp, 12.dp), verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Outlined.FileDownload, null, tint = C.Text)
                Column(Modifier.weight(1f).padding(start = 16.dp)) {
                    NxText("Download", 17, 600)
                    val n = vm.downloads.items.size
                    NxText(if (n == 0) "Qui trovi i film e le serie che hai scaricato." else if (n == 1) "1 titolo" else "$n titoli", 13, color = C.Text2, lines = 2, modifier = Modifier.padding(top = 8.dp))
                }
                Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, null, tint = C.Text, modifier = Modifier.size(28.dp))
            }
        }
        if (vm.movies == null && vm.series == null) { items(2) { SkeletonRow() }; return@NxPage }
        if (cont.isNotEmpty()) item("cont") { NxRow("Continua a guardare") { items(cont, key = { it.key }) { t -> Box(Modifier.animateItem()) { ContinueCard(vm, t) { menu = t } } } } }
        if (seen.isNotEmpty()) item("seen") { NxRow("Visti", { vm.section = Section.Seen }) { items(seen, key = { it.key }) { PosterCard(vm, it, Modifier.animateItem().width(posterW)) } } }
        if (favs.isNotEmpty()) item("fav") { ChannelsRow(vm, "I tuoi canali preferiti", favs, FAVORITES_ID) }
        // Con le playlist "La mia lista" è il titolo sopra di loro, e in fondo restano i titoli che non stanno in nessuna.
        if (playlists.isNotEmpty()) item("group") { NxText("La mia lista", 25, 700, modifier = Modifier.padding(start = edge, end = edge, top = 28.dp)) }
        channels.forEach { (id, name, l) -> item("ch$id") { ChannelsRow(vm, name, l, id) } }
        playlists.forEach { (p, l) ->
            if (l.isNotEmpty() || !p.hasChannels) item("pl:" + p.id) {
                NxRow(p.name, onEdit = { vm.playlistEdit = p.id }) {
                    if (l.isEmpty()) item { NxText("Ancora vuota: tieni premuto + su un film o una serie, o usa il pulsante playlist di un canale.", 14, color = C.Text2, lines = 2) }
                    items(l, key = { it.key }) { t -> PosterCard(vm, t, Modifier.animateItem().width(posterW), onLong = { vm.choosePlaylists(t) }) }
                }
            }
        }
        if (rest.isNotEmpty() || playlists.isEmpty()) item("mine") { Box(Modifier.padding(top = 16.dp)) { RowTitle(if (playlists.isEmpty()) "La mia lista" else "Altri titoli") } }
        if (mine.isEmpty() && playlists.isEmpty()) item { NxText("Aggiungi film e serie con + dalla loro scheda. Tieni premuto + per dividerli in playlist.", 14, color = C.Text2, lines = 2, modifier = Modifier.padding(horizontal = edge)) }
        items(rest.chunked(cols), key = { it.first().key }) { Box(Modifier.animateItem()) { PosterLine(vm, it, cols) } }
    }
    menu?.let { TitleSheet(vm, it) { menu = null } }
    if (sheet) ProfileSheet(vm) { sheet = false }
}

// ---------- Visti ----------

private fun countText(n: Int) = if (n == 1) "1 titolo" else "$n titoli"

/** Film e serie visti fino in fondo, mese per mese; il campo in alto trova un titolo a ogni lettera. */
@Composable
private fun SeenPage(vm: AppViewModel) {
    var q by rememberSaveable { mutableStateOf("") }
    var kind by rememberSaveable { mutableStateOf<Tmdb.Kind?>(null) }
    val fm = LocalFocusManager.current
    val all = remember(vm.movies, vm.series, vm.positionsVersion) { vm.seenTitles() }
    val groups = remember(all, q, kind) { seenGroups(all.matching(q).filter { kind == null || it.title.kind == kind }) }
    Column(Modifier.fillMaxSize().statusBarsPadding().imePadding()) {
        SubHead("Visti", { fm.clearFocus(); vm.back() })
        if (vm.movies == null && vm.series == null) { Loading("Caricamento…"); return@Column }
        if (all.isEmpty()) { Empty("Qui restano i film e le serie che hai finito di guardare, mese per mese."); return@Column }
        Row(Modifier.padding(horizontal = edge).padding(top = 6.dp).fillMaxWidth().height(48.dp).clip(CircleShape).background(Nx.Bar).padding(start = 16.dp, end = 4.dp), verticalAlignment = Alignment.CenterVertically) {
            Icon(Icons.Outlined.Search, null, tint = C.Text2)
            BasicTextField(
                q, { q = it }, Modifier.weight(1f).padding(horizontal = 10.dp), singleLine = true, cursorBrush = SolidColor(C.Text),
                textStyle = TextStyle(color = C.Text, fontSize = 16.sp, fontFamily = Dueffe.Body),
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search), keyboardActions = KeyboardActions(onSearch = { fm.clearFocus() }),
                decorationBox = { inner -> if (q.isEmpty()) NxText("Cerca tra ${countText(all.size)}", 16, color = C.Text2); inner() },
            )
            if (q.isNotEmpty()) NxIcon(Icons.Default.Close, "Cancella ricerca", 24.dp, Nx.Soft) { q = "" }
        }
        Row(Modifier.padding(horizontal = edge, vertical = 10.dp), Arrangement.spacedBy(6.dp)) {
            listOf(null to "Tutti", Tmdb.Kind.Movie to "Film", Tmdb.Kind.Tv to "Serie").forEach { (k, name) -> Pill(name, k == kind) { kind = k } }
        }
        val state = rememberLazyGridState()
        ScrollTopEffect(vm) { state.scrollToItem(0) }
        LaunchedEffect(q, kind) { state.scrollToItem(0) }
        LazyVerticalGrid(GridCells.Fixed(columns), state = state, contentPadding = PaddingValues(start = edge, end = edge, bottom = navSpace()), horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            groups.forEach { (name, l) ->
                item(key = name, span = { GridItemSpan(maxLineSpan) }) {
                    Row(Modifier.padding(top = 12.dp), verticalAlignment = Alignment.CenterVertically) { NxText(name, 18, 600, modifier = Modifier.weight(1f), lineHeight = 1.5f); NxText(countText(l.size), 13, color = C.Text2) }
                }
                gridItems(l, key = { it.key }) { PosterCard(vm, it, Modifier.fillMaxWidth()) }
            }
            if (groups.isEmpty()) item(span = { GridItemSpan(maxLineSpan) }) { Empty(if (q.isNotBlank()) "Tra i titoli visti non c'è \"$q\"." else if (kind == Tmdb.Kind.Tv) "Nessuna serie finita." else "Nessun film visto.", Modifier.fillMaxWidth().height(200.dp)) }
        }
    }
}

/** Locandine affiancate, per le griglie dentro una pagina che scorre. */
@Composable
internal fun PosterLine(vm: AppViewModel, l: List<Title>, n: Int = 3, side: Dp = edge) = Row(Modifier.padding(horizontal = side).padding(bottom = 6.dp), Arrangement.spacedBy(6.dp)) {
    l.forEach { PosterCard(vm, it, Modifier.weight(1f)) }
    repeat(n - l.size) { Box(Modifier.weight(1f)) }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ProfileSheet(vm: AppViewModel, onDismiss: () -> Unit) {
    val me = vm.profiles.firstOrNull { it.id == vm.currentProfile }
    ModalBottomSheet(onDismiss, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true), containerColor = Nx.Sheet, contentColor = C.Text) {
        Box(Modifier.fillMaxWidth().padding(horizontal = 16.dp), Alignment.Center) {
            NxText("Profilo", 23, 600)
            Box(Modifier.align(Alignment.CenterEnd).size(32.dp).clip(CircleShape).tap(onClick = onDismiss).background(Nx.BarOn), Alignment.Center) { Icon(Icons.Default.Close, "Chiudi", tint = C.Text, modifier = Modifier.size(20.dp)) }
        }
        Column(Modifier.padding(16.dp).fillMaxWidth().clip(RoundedCornerShape(24.dp)).background(Nx.Bar).padding(16.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            ProfileTile(vm, vm.currentProfile, 100.dp, 14.dp); VSpace(8.dp); NxText(me?.name ?: "D Vision", 15, 600)
        }
        Row(Modifier.fillMaxWidth().padding(vertical = 8.dp), Arrangement.spacedBy(16.dp, Alignment.CenterHorizontally)) {
            vm.profiles.filter { it.id != vm.currentProfile }.take(4).forEach { p ->
                Column(Modifier.width(64.dp).tap { onDismiss(); if (p.hasPin) vm.openProfilePicker(true) else vm.switchProfile(p, "") }, horizontalAlignment = Alignment.CenterHorizontally) {
                    ProfileTile(vm, p.id, 64.dp, 12.dp); VSpace(4.dp); NxText(p.name, 13, 600)
                }
            }
        }
        if (vm.profiles.isNotEmpty()) Box(Modifier.fillMaxWidth().padding(vertical = 16.dp), Alignment.Center) {
            Row(Modifier.height(40.dp).clip(CircleShape).tap { onDismiss(); vm.managingProfiles = true; vm.openProfilePicker(true) }.background(Nx.Bar).padding(horizontal = 16.dp), verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Outlined.Edit, null, tint = C.Text, modifier = Modifier.size(18.dp)); HSpace(8.dp); NxText("Gestisci i profili", 15, 600)
            }
        }
        SheetRow(Icons.Outlined.Settings, "Impostazioni app") { onDismiss(); vm.section = Section.Settings }
        // Uscendo si perdono i dati d'accesso: ci vuole un secondo tocco.
        var sure by remember { mutableStateOf(false) }
        SheetRow(Icons.AutoMirrored.Outlined.Logout, if (sure) "Tocca ancora per uscire dall'account" else "Esci") { if (sure) { onDismiss(); vm.logout() } else sure = true }
        VSpace(20.dp)
    }
}

@Composable
private fun SheetRow(icon: ImageVector, text: String, onClick: () -> Unit) {
    Row(Modifier.padding(horizontal = 16.dp, vertical = 6.dp).fillMaxWidth().height(48.dp).clip(RoundedCornerShape(6.dp)).tap(onClick = onClick).background(Nx.Bar).padding(horizontal = 12.dp), verticalAlignment = Alignment.CenterVertically) {
        Icon(icon, null, tint = C.Text); HSpace(12.dp); NxText(text, 15, 600, modifier = Modifier.weight(1f)); Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, null, tint = C.Text)
    }
}
