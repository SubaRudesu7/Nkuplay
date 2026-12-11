package io.github.subarudesu7.nkuplay.pages

import androidx.compose.animation.core.animate
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.draw.scale
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.nestedscroll.NestedScrollConnection
import androidx.compose.ui.input.nestedscroll.NestedScrollSource
import androidx.compose.ui.input.nestedscroll.nestedScroll
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.Velocity
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.subarudesu7.nkuplay.ui.Icon
import io.github.subarudesu7.nkuplay.ui.MenuDivider
import io.github.subarudesu7.nkuplay.ui.MenuHeader
import io.github.subarudesu7.nkuplay.ui.MenuItem
import io.github.subarudesu7.nkuplay.ui.Nk
import io.github.subarudesu7.nkuplay.ui.NkIcons
import io.github.subarudesu7.nkuplay.ui.NkMenu
import io.github.subarudesu7.nkuplay.ui.Picture
import io.github.subarudesu7.nkuplay.ui.Segment
import io.github.subarudesu7.nkuplay.ui.SegmentStyle
import io.github.subarudesu7.nkuplay.ui.Segmented
import io.github.subarudesu7.nkuplay.ui.Txt
import io.github.subarudesu7.nkuplay.ui.Weight
import io.github.subarudesu7.nkuplay.ui.cardShadow
import io.github.subarudesu7.nkuplay.ui.glass
import io.github.subarudesu7.nkuplay.ui.softShadow
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import uniffi.nkuplay_protocol.Command
import uniffi.nkuplay_protocol.LibraryFilter
import uniffi.nkuplay_protocol.LibrarySort
import uniffi.nkuplay_protocol.Series
import uniffi.nkuplay_protocol.State
import kotlin.math.roundToInt

/** 筛选的顺序：全部、在看、没看、看完。 */
private val FILTERS = listOf(LibraryFilter.ALL, LibraryFilter.WATCHING, LibraryFilter.UNWATCHED, LibraryFilter.FINISHED)

/**
 * 媒体库（效果图 library*.png）：顶上筛选胶囊、已隐藏（有隐藏的番才有）、⋯、添加；下面海报墙三列。
 * 下拉刷新重新扫描文件夹；点海报进详情页，长按弹菜单。还没有文件夹时只放“添加文件夹”。
 */
@Composable
fun LibraryPage(
    state: State,
    send: (Command) -> Unit,
    onAddFolder: () -> Unit,
    onOpenFile: () -> Unit,
    onScrolled: (Boolean) -> Unit,
) {
    val grid = rememberLazyGridState()
    val scrolled by remember { derivedStateOf { grid.firstVisibleItemIndex > 0 || grid.firstVisibleItemScrollOffset > 0 } }
    LaunchedEffect(scrolled) { onScrolled(scrolled) }
    val empty = state.folderCount == 0L && state.seriesCount == 0L
    PullToRefresh(refreshing = state.libraryScanning, onRefresh = { send(Command.RefreshLibrary) }, enabled = !empty) {
        LazyVerticalGrid(
            GridCells.Fixed(3),
            Modifier.fillMaxSize(),
            state = grid,
            contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = statusTop() + 64.dp, bottom = NAV_CLEARANCE),
            horizontalArrangement = Arrangement.spacedBy(16.dp),
            verticalArrangement = Arrangement.spacedBy(18.dp),
        ) {
            item(key = "bar", span = { GridItemSpan(maxLineSpan) }) {
                Toolbar(state, send, onAddFolder, onOpenFile)
            }
            if (state.seriesCount == 0L && state.libraryScanning) {
                // 第一次扫描时先摆几格空的。
                items(6) { SkeletonCard() }
            } else {
                items(state.libraryShown, key = { it.id }) { series -> SeriesCard(series, send) }
            }
        }
    }
    if (empty) {
        Box(Modifier.fillMaxSize().padding(top = statusTop() + 364.dp), contentAlignment = Alignment.TopCenter) {
            AddFolderButton(onAddFolder)
        }
    }
}

/** 还没有文件夹时正中的“添加文件夹”。 */
@Composable
private fun AddFolderButton(onClick: () -> Unit) {
    val colors = Nk.colors
    Row(
        Modifier
            .height(44.dp)
            .clip(CircleShape)
            .background(colors.accent)
            .clickable(interactionSource = null, indication = null, role = Role.Button, onClick = onClick)
            .padding(horizontal = 24.dp),
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(NkIcons.Add, 15.dp, colors.onAccent)
        Txt("添加文件夹", 15.sp, weight = Weight.Semibold, color = colors.onAccent)
    }
}

/** 顶上一行：筛选胶囊，右边已隐藏、⋯、添加三颗圆钮（各 36，间隔 8）。下面离海报墙 20。 */
@Composable
private fun Toolbar(state: State, send: (Command) -> Unit, onAddFolder: () -> Unit, onOpenFile: () -> Unit) {
    val colors = Nk.colors
    val counts = listOf(state.countAll, state.countWatching, state.countUnwatched, state.countFinished)
    Row(Modifier.padding(bottom = 2.dp), verticalAlignment = Alignment.CenterVertically) {
        Segmented(
            FILTERS.mapIndexed { index, filter -> Segment(filter.label(LANG), counts[index].toString()) },
            FILTERS.indexOf(state.libraryFilter),
            { send(Command.SetLibraryFilter(FILTERS[it])) },
            style = SegmentStyle.Filter,
        )
        Spacer(Modifier.weight(1f))
        if (state.hiddenCount > 0) {
            var open by remember { mutableStateOf(false) }
            Box {
                GlassCircle(
                    NkIcons.EyeOff,
                    36.dp,
                    15.dp,
                    { open = true },
                    tint = if (open) Color(0xE6E4E4E4) else null,
                )
                NkMenu(open, { open = false }, Modifier.width(280.dp)) { HiddenMenu(state, send) }
            }
            Gap(8.dp)
        }
        var more by remember { mutableStateOf(false) }
        // ⋯ 菜单和右边的“添加”右对齐（效果图里贴着页面右边）：两颗钮放在一起当菜单的锚。
        Box {
            Row {
                GlassCircle(NkIcons.MoreHorizontal, 36.dp, 15.dp, { more = true })
                Gap(8.dp)
                Box(
                    Modifier
                        .size(36.dp)
                        .softShadow(CircleShape, Color(0x4D005FB8), y = 4.dp, blur = 12.dp)
                        .clip(CircleShape)
                        .background(colors.accent)
                        .clickable(interactionSource = null, indication = null, role = Role.Button, onClick = onAddFolder),
                    contentAlignment = Alignment.Center,
                ) {
                    Icon(NkIcons.Add, 15.dp, colors.onAccent)
                }
            }
            NkMenu(more, { more = false }, Modifier.width(300.dp)) {
                MoreMenu(state, send, onOpenFile = { more = false; onOpenFile() })
            }
        }
    }
}

/** ⋯ 菜单：打开文件…；文件夹（每个可以移除）；排序。 */
@Composable
private fun MoreMenu(state: State, send: (Command) -> Unit, onOpenFile: () -> Unit) {
    val colors = Nk.colors
    MenuItem("打开文件…", onOpenFile, NkIcons.Document)
    MenuDivider()
    MenuHeader("文件夹")
    for (folder in state.folders) {
        Row(
            Modifier
                .fillMaxWidth()
                .heightIn(min = 50.dp)
                .padding(start = 12.dp, top = 4.dp, end = 4.dp, bottom = 4.dp),
            horizontalArrangement = Arrangement.spacedBy(10.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Icon(NkIcons.Folder, 16.dp, colors.text3)
            Column(Modifier.weight(1f)) {
                Txt(folder.name, 14.sp, maxLines = 1)
                Txt(if (folder.scanning) "正在扫描…" else "${folder.videos} 个视频", 12.sp, color = colors.text2, maxLines = 1)
            }
            Box(
                Modifier
                    .size(34.dp)
                    .clip(CircleShape)
                    .clickable(interactionSource = null, indication = null, role = Role.Button) {
                        send(Command.RemoveFolder(folder.id))
                    },
                contentAlignment = Alignment.Center,
            ) {
                Icon(NkIcons.Dismiss, 11.dp, colors.text2)
            }
        }
    }
    MenuDivider()
    MenuHeader("排序")
    for (sort in listOf(LibrarySort.ADDED, LibrarySort.NAME, LibrarySort.WATCHED)) {
        MenuItem(sort.label(LANG), { send(Command.SetLibrarySort(sort)) }, checked = sort == state.librarySort)
    }
}

/** 已隐藏：每行小海报、番名、集数、右边“恢复”；最多五行半，多的在菜单里滚。 */
@Composable
private fun HiddenMenu(state: State, send: (Command) -> Unit) {
    val colors = Nk.colors
    MenuHeader("已隐藏")
    Column(Modifier.heightIn(max = 275.dp).verticalScroll(rememberScrollState())) {
        for (series in state.hiddenSeries) {
            Row(
                Modifier
                    .fillMaxWidth()
                    .height(50.dp)
                    .padding(horizontal = 10.dp),
                horizontalArrangement = Arrangement.spacedBy(10.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                val shape = RoundedCornerShape(3.dp)
                Box(Modifier.size(26.dp, 37.dp).clip(shape).background(Color(0xFFDDDDDD)).border(.5.dp, colors.cardRing, shape)) {
                    if (series.hasPoster) Picture(series.poster, Modifier.fillMaxSize())
                }
                Column(Modifier.weight(1f)) {
                    Txt(series.title, 14.5.sp, maxLines = 1)
                    Txt("${series.episodes} 集", 12.sp, color = colors.text2, maxLines = 1)
                }
                Txt(
                    "恢复",
                    14.sp,
                    Modifier
                        .clip(CircleShape)
                        .clickable(interactionSource = null, indication = null, role = Role.Button) {
                            send(Command.RestoreSeries(series.id))
                        }
                        .padding(horizontal = 8.dp, vertical = 4.dp),
                    color = colors.accent,
                )
            }
        }
    }
}

/** 海报墙的一格：海报（宽高比同效果图 116×172）、番名两行、“N 集 · 看到第 N 话”。 */
@Composable
private fun SeriesCard(series: Series, send: (Command) -> Unit) {
    val colors = Nk.colors
    val ink = LocalInk.current
    var menuAt by remember { mutableStateOf<Offset?>(null) }
    val pressed by animateFloatAsState(if (menuAt != null) .96f else 1f, label = "press")
    Box {
        Column(Modifier.longPressMenu(onTap = { send(Command.OpenSeries(series.id)) }, onLongPress = { menuAt = it })) {
            val shape = RoundedCornerShape(10.dp)
            Box(
                Modifier
                    .fillMaxWidth()
                    .aspectRatio(116f / 172f)
                    .scale(pressed)
                    .then(if (menuAt != null) Modifier.border(2.dp, colors.accent, shape) else Modifier)
                    .cardShadow(shape)
                    .clip(shape)
                    .background(Color(0xFFDDDDDD)),
            ) {
                if (series.hasPoster) Picture(series.poster, Modifier.fillMaxSize())
            }
            Txt(
                series.title,
                13.5.sp,
                Modifier.padding(top = 8.dp),
                weight = Weight.Semibold,
                color = ink.main,
                maxLines = 2,
                lineHeight = 19.sp,
                shadow = ink.shadow,
            )
            val note = when {
                series.finished -> "${series.episodes} 集 · 看完了"
                series.watchedUpTo > 0 -> "${series.episodes} 集 · 看到第 ${series.watchedUpTo} 话"
                else -> "${series.episodes} 集"
            }
            Txt(note, 12.sp, Modifier.padding(top = 1.dp), color = ink.sub, maxLines = 1, shadow = ink.shadow)
        }
        PressMenu(menuAt, onDismiss = { menuAt = null }) {
            fun pick(command: Command) {
                menuAt = null
                send(command)
            }
            MenuItem("详情", { pick(Command.OpenSeries(series.id)) }, NkIcons.Info)
            MenuItem("标记为看完", { pick(Command.FinishSeries(series.id)) }, NkIcons.Checkmark, enabled = !series.finished)
            MenuItem("重新识别…", { pick(Command.ReidentifySeries(series.id)) }, NkIcons.Search)
            MenuItem("从媒体库隐藏", { pick(Command.HideSeries(series.id)) }, NkIcons.EyeOff)
        }
    }
}

/** 第一次扫描时的空格子。 */
@Composable
private fun SkeletonCard() {
    val colors = Nk.colors
    Column {
        Box(Modifier.fillMaxWidth().aspectRatio(116f / 172f).clip(RoundedCornerShape(10.dp)).background(colors.chip))
        Box(Modifier.padding(top = 10.dp).fillMaxWidth(.8f).height(12.dp).clip(CircleShape).background(colors.chip))
    }
}

/** 下拉多少算数（松手刷新）。 */
private val PULL_TRIGGER = 72.dp
/** 最多拉下来多少。 */
private val PULL_MAX = 110.dp

/**
 * 下拉刷新：内容滚到顶以后再往下拉，顶栏下面出来一颗玻璃圆钮，箭头跟着转；拉够了松手就刷新，
 * 刷新时圆钮里转圈，[refreshing] 变回假才收起。
 */
@Composable
private fun PullToRefresh(refreshing: Boolean, onRefresh: () -> Unit, enabled: Boolean, content: @Composable BoxScope.() -> Unit) {
    val density = LocalDensity.current
    val trigger = with(density) { PULL_TRIGGER.toPx() }
    val max = with(density) { PULL_MAX.toPx() }
    val scope = rememberCoroutineScope()
    var pull by remember { mutableFloatStateOf(0f) }
    // 松手刷新以后，等到真的开始扫描再结束时才收起。
    var waiting by remember { mutableStateOf(false) }
    var started by remember { mutableStateOf(false) }
    LaunchedEffect(refreshing) {
        if (refreshing) started = true
        if (!refreshing && started) {
            started = false
            waiting = false
            animate(pull, 0f) { value, _ -> pull = value }
        }
    }
    val connection = remember(enabled) {
        object : NestedScrollConnection {
            override fun onPreScroll(available: Offset, source: NestedScrollSource): Offset {
                // 拉下来以后往回推：先把圆钮收回去。
                if (available.y < 0 && pull > 0 && !waiting) {
                    val used = maxOf(available.y, -pull)
                    pull += used
                    return Offset(0f, used)
                }
                return Offset.Zero
            }

            override fun onPostScroll(consumed: Offset, available: Offset, source: NestedScrollSource): Offset {
                if (!enabled || waiting || source != NestedScrollSource.UserInput || available.y <= 0) return Offset.Zero
                pull = (pull + available.y / 2).coerceAtMost(max)
                return Offset(0f, available.y)
            }

            override suspend fun onPreFling(available: Velocity): Velocity {
                if (pull <= 0 || waiting) return Velocity.Zero
                if (pull >= trigger) {
                    waiting = true
                    onRefresh()
                    animate(pull, trigger) { value, _ -> pull = value }
                    // 引擎没开始扫描（没有文件夹）就直接收起。
                    scope.launch {
                        delay(1500)
                        if (waiting && !started) {
                            waiting = false
                            animate(pull, 0f) { value, _ -> pull = value }
                        }
                    }
                } else {
                    animate(pull, 0f) { value, _ -> pull = value }
                }
                return Velocity.Zero
            }
        }
    }
    Box(Modifier.fillMaxSize().nestedScroll(connection)) {
        content()
        if (pull > 0f) {
            PullIndicator(pull / trigger, waiting, with(density) { pull.toDp() })
        }
    }
}

@Composable
private fun BoxScope.PullIndicator(progress: Float, busy: Boolean, distance: Dp) {
    val colors = Nk.colors
    // 从顶栏底下（状态栏 + 56）往下出来。
    val top = statusTop() + 56.dp - 36.dp + distance
    Box(
        Modifier
            .align(Alignment.TopCenter)
            .offset { IntOffset(0, top.roundToPx()) }
            .size(36.dp)
            .glass(CircleShape),
        contentAlignment = Alignment.Center,
    ) {
        if (busy) {
            Spinner(18.dp)
        } else {
            Icon(NkIcons.ArrowClockwise, 16.dp, colors.text3.copy(alpha = progress.coerceIn(0f, 1f)), Modifier.rotate(progress * 270f))
        }
    }
}
