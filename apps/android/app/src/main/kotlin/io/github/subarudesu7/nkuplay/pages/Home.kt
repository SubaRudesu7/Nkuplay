package io.github.subarudesu7.nkuplay.pages

import androidx.compose.animation.Crossfade
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.BlurredEdgeTreatment
import androidx.compose.ui.draw.blur
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.scale
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.subarudesu7.nkuplay.ui.Icon
import io.github.subarudesu7.nkuplay.ui.MenuDivider
import io.github.subarudesu7.nkuplay.ui.MenuItem
import io.github.subarudesu7.nkuplay.ui.NkMenu
import io.github.subarudesu7.nkuplay.ui.Nk
import io.github.subarudesu7.nkuplay.ui.NkIcons
import io.github.subarudesu7.nkuplay.ui.Picture
import io.github.subarudesu7.nkuplay.ui.Txt
import io.github.subarudesu7.nkuplay.ui.Weight
import io.github.subarudesu7.nkuplay.ui.cardShadow
import io.github.subarudesu7.nkuplay.ui.glass
import io.github.subarudesu7.nkuplay.ui.softShadow
import kotlinx.coroutines.delay
import uniffi.nkuplay_protocol.Command
import uniffi.nkuplay_protocol.HomeShow
import uniffi.nkuplay_protocol.MediaSource
import uniffi.nkuplay_protocol.Recent
import uniffi.nkuplay_protocol.State
import kotlin.math.abs
import kotlin.math.roundToInt

/** 大卡几秒换下一部。 */
private const val ROTATE_MS = 8_000L

/** 没看过东西但有推荐时，观看历史放几行占位。 */
private const val PLACEHOLDER_ROWS = 3

/**
 * 首页（效果图 home*.png，推荐照 Windows 的 home-rec-*.png 的规矩套用）：大卡轮播本季新番的推荐（不写推荐理由），
 * 下面两张卡是最近看的两部，不够两部时空着的放推荐，再下面“观看历史”排成一列。
 * 没有内容的卡是一块空玻璃；没看过东西时，有推荐就在观看历史下放几行占位，没有推荐（离线、没凭证）就不显示观看历史。
 */
@Composable
fun HomePage(state: State, send: (Command) -> Unit, play: (Command) -> Unit, onScrolled: (Boolean) -> Unit) {
    // 第一次出现时挑推荐、准备推荐和最近播放的剧照：有缓存读缓存，没有才去取。
    LaunchedEffect(Unit) { send(Command.LoadHome) }
    val list = rememberLazyListState()
    val scrolled by remember { derivedStateOf { list.firstVisibleItemIndex > 0 || list.firstVisibleItemScrollOffset > 0 } }
    LaunchedEffect(scrolled) { onScrolled(scrolled) }
    LazyColumn(
        Modifier.fillMaxSize(),
        state = list,
        // 左右留 10：观看历史一条整行的浅底往外伸 6，卡片和海报还是离边 16。
        contentPadding = PaddingValues(start = 10.dp, end = 10.dp, top = statusTop() + 60.dp, bottom = NAV_CLEARANCE),
    ) {
        item(key = "hero") {
            val show = state.hero.firstOrNull()
            Box(Modifier.padding(horizontal = 6.dp)) {
                val modifier = Modifier.fillMaxWidth().height(252.dp)
                // 没有推荐时铺一张虚化的海报（用户 12-19：没抓到东西时不要空白），什么海报都没有才是空玻璃。
                val fallback = if (show == null) fallbackPoster(state, 0) else null
                when {
                    show != null -> Hero(state, show, send)
                    fallback != null -> PosterCard(fallback, modifier, 16, big = true)
                    else -> EmptyCard(modifier, 16)
                }
            }
        }
        item(key = "recents") {
            Row(Modifier.padding(start = 6.dp, end = 6.dp, top = 12.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                for (slot in 0..1) {
                    val recent = state.recents.getOrNull(slot)
                    // 继续播放不够两部时，空着的放推荐（按先后用 sidePicks）。
                    val pick = state.sidePicks.getOrNull(slot - state.recents.size)
                    val modifier = Modifier.weight(1f).height(110.dp)
                    val fallback = if (recent == null && pick == null) fallbackPoster(state, 1 + slot) else null
                    when {
                        recent != null -> RecentCard(recent, modifier) { play(Command.OpenFile(recent.source)) }
                        pick != null -> PickCard(pick, modifier) { send(Command.OpenAnime(pick.animeId)) }
                        fallback != null -> PosterCard(fallback, modifier, 14, big = false)
                        else -> EmptyCard(modifier, 14)
                    }
                }
            }
        }
        if (state.recents.isNotEmpty()) {
            item(key = "history") { HistoryHeading() }
            items(state.recents, key = { it.id }) { recent -> HistoryRow(recent, send, play) }
        } else if (state.hero.isNotEmpty()) {
            item(key = "history") { HistoryHeading() }
            items(PLACEHOLDER_ROWS, key = { "placeholder$it" }) { PlaceholderRow() }
        }
    }
}

@Composable
private fun HistoryHeading() {
    val ink = LocalInk.current
    Txt(
        "观看历史",
        20.sp,
        Modifier.padding(start = 10.dp, top = 22.dp, bottom = 12.dp),
        weight = Weight.Bold,
        color = ink.main,
        shadow = ink.shadow,
    )
}

/** 页面内容底下要让出的高度：页面胶囊（离底 30、高约 46）加一点空。 */
val NAV_CLEARANCE = 110.dp

/** 没有内容的卡：一块空玻璃。 */
@Composable
private fun EmptyCard(modifier: Modifier, radius: Int) {
    Box(modifier.glass(RoundedCornerShape(radius.dp)))
}

/**
 * 没有推荐时（离线、没凭证、新番列表还没有）卡上铺的海报：媒体库、继续播放里有海报的番依次用，第 [at] 张
 * （大卡用 0，下面两张用 1、2），不重复；不够时为空。
 */
private fun fallbackPoster(state: State, at: Int): MediaSource? =
    (state.series.filter { it.hasPoster }.map { it.poster } + state.recents.filter { it.hasPoster }.map { it.poster })
        .distinctBy { it.url }
        .getOrNull(at)

/**
 * 没有推荐时的卡：海报虚化铺满，再放整张海报（[big] 时同大卡右下角的小海报，否则同推荐小卡右边的海报）；不写字，点了没反应。
 */
@Composable
private fun PosterCard(poster: MediaSource, modifier: Modifier, radius: Int, big: Boolean) {
    val shape = RoundedCornerShape(radius.dp)
    Box(
        modifier
            .cardShadow(shape)
            .softShadow(shape, Color(0x24000000), y = 8.dp, blur = 20.dp)
            .clip(shape)
            .background(Color(0xFFCCCCCC)),
    ) {
        BlurredPoster(poster)
        SidePoster(poster, big)
    }
}

/** 虚化的海报铺满（稍微放大，免得边上糊出底色），压暗一点。 */
@Composable
private fun BlurredPoster(poster: MediaSource) {
    Picture(poster, Modifier.fillMaxSize().scale(1.2f).blur(24.dp, BlurredEdgeTreatment.Unbounded))
    Box(Modifier.fillMaxSize().background(Color(0x26000000)))
}

/** 卡上的整张海报：[big] 时在大卡右下角（66×94，白描边），否则在小卡右边（58×82，淡白描边）。 */
@Composable
private fun BoxScope.SidePoster(poster: MediaSource, big: Boolean) {
    val posterShape = RoundedCornerShape(6.dp)
    Picture(
        poster,
        if (big) {
            Modifier
                .align(Alignment.BottomEnd)
                .padding(end = 16.dp, bottom = 28.dp)
                .size(66.dp, 94.dp)
                .softShadow(posterShape, Color(0x59000000), y = 6.dp, blur = 16.dp)
                .clip(posterShape)
                .border(1.5.dp, Color(0xD9FFFFFF), posterShape)
        } else {
            Modifier
                .align(Alignment.CenterEnd)
                .padding(end = 10.dp)
                .size(58.dp, 82.dp)
                .softShadow(posterShape, Color(0x4D000000), y = 4.dp, blur = 12.dp)
                .clip(posterShape)
                .border(1.dp, Color(0x4DFFFFFF), posterShape)
        },
    )
}

/** 卡上压字的暗角：从底边 68% 的黑往上渐隐，到卡高的 64% 处没有。 */
private val SHADE = Brush.verticalGradient(0f to Color.Transparent, .36f to Color.Transparent, 1f to Color(0xAD000000))

/**
 * 大卡：剧照打底（没有剧照是虚化的海报），右下角一张小海报，左下白字是番名、“开播日期 · N 话 · 类别”和两行简介，
 * 底部正中翻页点。左右划换一部，几秒自己换一部；点了进详情页。
 */
@Composable
private fun Hero(state: State, show: HomeShow, send: (Command) -> Unit) {
    val shape = RoundedCornerShape(16.dp)
    val dots = state.heroDots
    // 换了一部就重新计时。
    LaunchedEffect(show.animeId, dots.size) {
        if (dots.size > 1) {
            delay(ROTATE_MS)
            send(Command.StepHero(1))
        }
    }
    val density = LocalDensity.current
    Box(
        Modifier
            .fillMaxWidth()
            .height(252.dp)
            .cardShadow(shape)
            .softShadow(shape, Color(0x24000000), y = 8.dp, blur = 20.dp)
            .clip(shape)
            .background(Color(0xFFCCCCCC))
            .pointerInput(dots.size) {
                var dragged = 0f
                detectHorizontalDragGestures(
                    onDragStart = { dragged = 0f },
                    onDragEnd = {
                        if (dots.size > 1 && abs(dragged) > with(density) { 48.dp.toPx() }) {
                            send(Command.StepHero(if (dragged < 0) 1 else -1))
                        }
                    },
                ) { _, delta -> dragged += delta }
            }
            .clickable(interactionSource = null, indication = null) { send(Command.OpenAnime(show.animeId)) },
    ) {
        Crossfade(show, label = "hero") { shown ->
            Box(Modifier.fillMaxSize()) {
                Backdrop(shown)
                Box(Modifier.fillMaxSize().background(SHADE))
                if (shown.hasPoster) SidePoster(shown.poster, big = true)
                HeroText(shown, Modifier.align(Alignment.BottomStart).padding(start = 18.dp, end = 98.dp, bottom = 30.dp))
            }
        }
        if (dots.size > 1) {
            Row(
                Modifier.align(Alignment.BottomCenter).padding(bottom = 12.dp),
                horizontalArrangement = Arrangement.spacedBy(5.dp),
            ) {
                for (dot in dots) {
                    Box(
                        Modifier
                            .size(if (dot.on) 16.dp else 5.dp, 5.dp)
                            .clip(CircleShape)
                            .background(if (dot.on) Color.White else Color(0x80FFFFFF))
                            .clickable(interactionSource = null, indication = null) { send(Command.ShowHero(dot.id)) },
                    )
                }
            }
        }
    }
}

@Composable
private fun HeroText(show: HomeShow, modifier: Modifier) {
    val density = LocalDensity.current
    Column(modifier) {
        Txt(
            show.title,
            24.sp,
            weight = Weight.Bold,
            color = Color.White,
            maxLines = 2,
            lineHeight = 30.sp,
            letterSpacing = (-.3).sp,
            shadow = with(density) { Shadow(Color(0x4D000000), Offset(0f, 2.dp.toPx()), 12.dp.toPx()) },
        )
        val meta = meta(show)
        if (meta.isNotEmpty()) Txt(meta, 12.sp, Modifier.padding(top = 4.dp), color = Color(0xD1FFFFFF), maxLines = 1)
        if (show.summary.isNotEmpty()) {
            Txt(
                show.summary.replace('\n', ' '),
                12.sp,
                Modifier.padding(top = 5.dp),
                color = Color(0xDBFFFFFF),
                maxLines = 2,
                lineHeight = 18.6.sp,
            )
        }
    }
}

/** 推荐卡的底：有剧照铺剧照；没有时铺虚化的海报。 */
@Composable
private fun Backdrop(show: HomeShow) {
    if (show.hasStill) {
        Picture(show.still, Modifier.fillMaxSize())
    } else if (show.hasPoster) {
        BlurredPoster(show.poster)
    }
}

/** 推荐的“开播日期 · N 话 · 类别”，不知道的不写。 */
private fun meta(show: HomeShow): String =
    listOf(show.premiere, if (show.episodeCount > 0) "${show.episodeCount} 话" else "", show.kind)
        .filter { it.isNotEmpty() }
        .joinToString(" · ")

/**
 * 推荐的一部（下面两张卡空着时放的，和最近看的卡一样大，不写推荐理由）：剧照打底，底下白字是番名和“开播日期 · N 话 · 类别”；
 * 没有剧照时海报虚化当底，右边放整张海报（58×82，淡白描边），字让开海报。点了进详情页。
 */
@Composable
private fun PickCard(show: HomeShow, modifier: Modifier, onClick: () -> Unit) {
    val shape = RoundedCornerShape(14.dp)
    val beside = !show.hasStill && show.hasPoster
    Box(
        modifier
            .cardShadow(shape)
            .softShadow(shape, Color(0x24000000), y = 8.dp, blur = 20.dp)
            .clip(shape)
            .background(Color(0xFFCCCCCC))
            .clickable(interactionSource = null, indication = null, onClick = onClick),
    ) {
        Backdrop(show)
        Box(Modifier.fillMaxSize().background(SHADE))
        if (beside) SidePoster(show.poster, big = false)
        Column(Modifier.align(Alignment.BottomStart).padding(start = 12.dp, end = if (beside) 78.dp else 12.dp, bottom = 11.dp)) {
            Txt(show.title, 15.sp, weight = Weight.Bold, color = Color.White, maxLines = 1)
            val meta = meta(show)
            if (meta.isNotEmpty()) Txt(meta, 11.sp, color = Color(0xD9FFFFFF), maxLines = 1)
        }
    }
}

/** 观看历史的一行占位（还没看过东西、但有推荐时）：和一条观看历史一样大的海报形块，加两道字条，不放字。 */
@Composable
private fun PlaceholderRow() {
    val colors = Nk.colors
    Row(
        Modifier.fillMaxWidth().padding(bottom = 6.dp).padding(6.dp),
        horizontalArrangement = Arrangement.spacedBy(14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(58.dp, 82.dp).clip(RoundedCornerShape(7.dp)).background(colors.chip))
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Box(Modifier.fillMaxWidth(.62f).height(11.dp).clip(CircleShape).background(colors.chip))
            Box(Modifier.fillMaxWidth(.4f).height(11.dp).clip(CircleShape).background(colors.dim))
        }
    }
}

/**
 * 最近看的一部：剧照打底，底下白字是时间、番名、“第N话 · 集名”或“第N话 · 看到 32%”；看了一部分的底边一条进度。
 * 剧照和离开时的画面都没有（只有海报）时，和推荐的小卡一样：海报虚化当底，右边放整张海报，字让开海报。
 */
@Composable
private fun RecentCard(recent: Recent, modifier: Modifier, onClick: () -> Unit) {
    val shape = RoundedCornerShape(14.dp)
    val partial = recent.percent > 0 && !recent.finished
    val blurred = recent.hasBackdrop && !recent.sharp && recent.hasPoster
    Box(
        modifier
            .cardShadow(shape)
            .softShadow(shape, Color(0x24000000), y = 8.dp, blur = 20.dp)
            .clip(shape)
            .background(Color(0xFFCCCCCC))
            .clickable(interactionSource = null, indication = null, onClick = onClick),
    ) {
        if (blurred) BlurredPoster(recent.poster) else if (recent.hasBackdrop) Picture(recent.backdrop, Modifier.fillMaxSize())
        Box(Modifier.fillMaxSize().background(SHADE))
        if (blurred) SidePoster(recent.poster, big = false)
        Column(Modifier.align(Alignment.BottomStart).padding(start = 12.dp, end = if (blurred) 78.dp else 12.dp, bottom = 11.dp)) {
            if (recent.`when`.isNotEmpty()) {
                Row(horizontalArrangement = Arrangement.spacedBy(4.dp), verticalAlignment = Alignment.CenterVertically) {
                    Icon(NkIcons.History, 11.dp, Color(0xD9FFFFFF))
                    Txt(recent.`when`, 11.sp, color = Color(0xD9FFFFFF), maxLines = 1)
                }
            }
            Txt(recent.title, 15.sp, Modifier.padding(top = 1.dp), weight = Weight.Bold, color = Color.White, maxLines = 1)
            val note = if (partial) "${note(recent, false)} · 看到 ${recent.percent}%" else note(recent, true)
            Txt(note, 11.sp, color = Color(0xD9FFFFFF), maxLines = 1)
        }
        if (partial) {
            ThinBar(
                recent.percent / 100f,
                Color(0x4DFFFFFF),
                Color.White,
                Modifier.align(Alignment.BottomCenter).fillMaxWidth(),
                height = 3.dp,
            )
        }
    }
}

/**
 * 观看历史的一条：竖海报（看了一部分底边有进度，看完的右下角有勾）、番名（最多两行）、“第N话 · 今天 19:40”。
 * 点了接着播；长按弹菜单：标记为看完、删除（只从首页拿掉）。
 */
@Composable
private fun HistoryRow(recent: Recent, send: (Command) -> Unit, play: (Command) -> Unit) {
    val colors = Nk.colors
    val ink = LocalInk.current
    var menuAt by remember { mutableStateOf<Offset?>(null) }
    Box(
        Modifier
            .fillMaxWidth()
            .padding(bottom = 6.dp)
            .clip(RoundedCornerShape(12.dp))
            .background(if (menuAt != null) colors.dim else Color.Transparent)
            .longPressMenu(onTap = { play(Command.OpenFile(recent.source)) }, onLongPress = { menuAt = it })
            .padding(6.dp),
    ) {
        Row(horizontalArrangement = Arrangement.spacedBy(14.dp), verticalAlignment = Alignment.CenterVertically) {
            SmallPoster(recent)
            Column(verticalArrangement = Arrangement.spacedBy(3.dp)) {
                Txt(
                    recent.title,
                    15.sp,
                    weight = Weight.Semibold,
                    color = ink.main,
                    maxLines = 2,
                    lineHeight = 20.sp,
                    shadow = ink.shadow,
                )
                val note = note(recent, false) + if (recent.`when`.isNotEmpty()) " · ${recent.`when`}" else ""
                Txt(note, 12.5.sp, color = ink.sub, maxLines = 1, shadow = ink.shadow)
            }
        }
        PressMenu(menuAt, onDismiss = { menuAt = null }) {
            MenuItem("标记为看完", { menuAt = null; send(Command.FinishRecent(recent.id)) }, NkIcons.Checkmark, enabled = !recent.finished)
            MenuDivider()
            MenuItem("删除", { menuAt = null; send(Command.HideRecent(recent.id)) }, NkIcons.Dismiss)
        }
    }
}

/** 观看历史的竖海报：58×82，没认出的用离开时的画面。 */
@Composable
private fun SmallPoster(recent: Recent) {
    val shape = RoundedCornerShape(7.dp)
    Box(
        Modifier
            .size(58.dp, 82.dp)
            .cardShadow(shape)
            .clip(shape)
            .background(Color(0xFFDDDDDD)),
    ) {
        Picture(if (recent.hasPoster) recent.poster else if (recent.hasShot) recent.shot else null, Modifier.fillMaxSize())
        if (recent.finished) {
            Box(
                Modifier
                    .align(Alignment.BottomEnd)
                    .padding(4.dp)
                    .size(18.dp)
                    .clip(CircleShape)
                    .background(Color(0x8C000000)),
                contentAlignment = Alignment.Center,
            ) {
                Icon(NkIcons.Checkmark, 10.dp, Color.White)
            }
        } else if (recent.percent > 0) {
            ThinBar(
                recent.percent / 100f,
                Color(0x8CFFFFFF),
                Color(0xFF005FB8),
                Modifier.align(Alignment.BottomCenter).padding(5.dp).fillMaxWidth(),
            )
        }
    }
}

/** “第N话 · 集名”（集名只在 [withName] 时加），没认出的是“本地文件”。 */
private fun note(recent: Recent, withName: Boolean): String {
    if (recent.part.isEmpty()) return recent.episode.ifEmpty { "本地文件" }
    val name = if (recent.episode.startsWith(recent.part)) recent.episode.substring(recent.part.length).trim() else ""
    return if (withName && name.isNotEmpty()) "${recent.part} · $name" else recent.part
}

/** 在 [BoxScope] 里留一个看不见的点：菜单从那里往下弹（长按的位置）。 */
@Composable
fun BoxScope.PressMenu(at: Offset?, onDismiss: () -> Unit, content: @Composable ColumnScope.() -> Unit) {
    if (at == null) return
    Box(
        Modifier
            .offset { IntOffset(at.x.roundToInt(), at.y.roundToInt()) }
            .size(0.dp),
    ) {
        NkMenu(expanded = true, onDismiss = onDismiss, alignEnd = false, content = content)
    }
}

/** 点一下和长按（长按给出按下的位置，菜单从那里弹）。 */
fun Modifier.longPressMenu(onTap: () -> Unit, onLongPress: (Offset) -> Unit): Modifier = pointerInput(onTap, onLongPress) {
    detectTapGestures(onTap = { onTap() }, onLongPress = onLongPress)
}
