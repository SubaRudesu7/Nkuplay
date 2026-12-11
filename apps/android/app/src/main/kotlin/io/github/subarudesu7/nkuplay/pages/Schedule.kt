package io.github.subarudesu7.nkuplay.pages

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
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
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.subarudesu7.nkuplay.ui.Icon
import io.github.subarudesu7.nkuplay.ui.Nk
import io.github.subarudesu7.nkuplay.ui.NkIcons
import io.github.subarudesu7.nkuplay.ui.Picture
import io.github.subarudesu7.nkuplay.ui.Segment
import io.github.subarudesu7.nkuplay.ui.SegmentStyle
import io.github.subarudesu7.nkuplay.ui.Segmented
import io.github.subarudesu7.nkuplay.ui.Txt
import io.github.subarudesu7.nkuplay.ui.Weight
import io.github.subarudesu7.nkuplay.ui.glass
import uniffi.nkuplay_protocol.Command
import uniffi.nkuplay_protocol.Schedule
import uniffi.nkuplay_protocol.ScheduleRow
import uniffi.nkuplay_protocol.ShinAnime
import uniffi.nkuplay_protocol.State

/**
 * 新番时间表（效果图 schedule*.png）：只放选中的那一天。标题是日期、“今天”或“周六”、几部；
 * 下面七天胶囊换哪天；再下面一块玻璃里按时间排，今天的画“现在”那条线，最后一行是时间未定的（可以展开）。
 * 点一部进详情页。
 */
@Composable
fun SchedulePage(state: State, send: (Command) -> Unit, onScrolled: (Boolean) -> Unit) {
    val schedule = state.schedule
    val list = rememberLazyListState()
    val scrolled by remember { derivedStateOf { list.firstVisibleItemIndex > 0 || list.firstVisibleItemScrollOffset > 0 } }
    LaunchedEffect(scrolled) { onScrolled(scrolled) }
    // 换一天就收起“未定”。
    var expanded by remember(schedule.day) { mutableStateOf(false) }
    LazyColumn(
        Modifier.fillMaxSize(),
        state = list,
        contentPadding = PaddingValues(top = statusTop() + 64.dp, bottom = NAV_CLEARANCE),
    ) {
        item(key = "head") { Heading(schedule) }
        item(key = "days") {
            Segmented(
                schedule.days.map { Segment(if (it.day == schedule.today) "今天" else it.day.label(LANG)) },
                schedule.days.indexOfFirst { it.on },
                { send(Command.ShowScheduleDay(schedule.days[it].day)) },
                Modifier.padding(start = 14.dp, end = 14.dp, top = 25.dp).fillMaxWidth(),
                style = SegmentStyle.Days,
            )
        }
        if (schedule.rows.isNotEmpty() || schedule.untimed.isNotEmpty()) {
            item(key = "list") {
                Column(
                    Modifier
                        .padding(start = 12.dp, end = 12.dp, top = 12.dp)
                        .fillMaxWidth()
                        .glass(RoundedCornerShape(20.dp))
                        .padding(horizontal = 14.dp, vertical = 2.dp),
                ) {
                    var lineAbove = false
                    schedule.rows.forEachIndexed { index, row ->
                        if (schedule.nowAt == index.toLong()) {
                            NowLine(schedule.now)
                            lineAbove = false
                        }
                        TimedRow(row, divider = lineAbove) { send(Command.OpenAnime(row.id)) }
                        lineAbove = true
                    }
                    if (schedule.nowAt == schedule.rows.size.toLong()) {
                        NowLine(schedule.now)
                        lineAbove = false
                    }
                    if (schedule.untimed.isNotEmpty()) {
                        UntimedRow(schedule.untimed, expanded, divider = lineAbove) { expanded = !expanded }
                        if (expanded) {
                            for (anime in schedule.untimed) UntimedShow(anime) { send(Command.OpenAnime(anime.id)) }
                        }
                    }
                }
            }
        }
    }
}

/** 标题：“12月4日 星期五”、大字“今天”、“14 部 · 3 部未播”。 */
@Composable
private fun Heading(schedule: Schedule) {
    val ink = LocalInk.current
    val today = schedule.day == schedule.today
    Column(Modifier.padding(start = 24.dp)) {
        Txt(
            "${schedule.month}月${schedule.date}日 ${schedule.day.longLabel(LANG)}",
            13.sp,
            weight = Weight.Medium,
            color = ink.icon,
            shadow = ink.shadow,
        )
        Txt(
            if (today) "今天" else schedule.day.label(LANG),
            44.sp,
            weight = Weight.Heavy,
            color = ink.main,
            letterSpacing = (-1).sp,
            lineHeight = 49.sp,
            shadow = ink.shadow,
        )
        val sub = if (today && schedule.upcoming > 0) "${schedule.count} 部 · ${schedule.upcoming} 部未播" else "${schedule.count} 部"
        Txt(sub, 13.sp, Modifier.padding(top = 2.dp), color = ink.sub, shadow = ink.shadow)
    }
}

/** 一行之间的细线。 */
@Composable
private fun Divider() {
    Box(Modifier.fillMaxWidth().height(1.dp).background(Nk.colors.line))
}

/** 知道时间的一部：时间、小海报、番名和“第 N 话”，右边“已更新”或还有多久。播了的字变灰。 */
@Composable
private fun TimedRow(row: ScheduleRow, divider: Boolean, onClick: () -> Unit) {
    val colors = Nk.colors
    if (divider) Divider()
    Row(
        Modifier
            .fillMaxWidth()
            .height(58.dp)
            .clickable(interactionSource = null, indication = null, onClick = onClick),
        horizontalArrangement = Arrangement.spacedBy(11.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Txt(
            row.time,
            14.sp,
            Modifier.width(42.dp),
            weight = Weight.Medium,
            color = if (row.aired) colors.text2 else colors.text,
            maxLines = 1,
        )
        SmallCover(row.poster, row.hasPoster, 32, 44, 5)
        Column(Modifier.weight(1f)) {
            Txt(
                row.title,
                14.sp,
                weight = if (row.aired) Weight.Medium else Weight.Semibold,
                color = if (row.aired) colors.text2 else colors.text,
                maxLines = 1,
            )
            if (row.episode > 0) Txt("第 ${row.episode} 话", 12.sp, color = colors.text2, maxLines = 1)
        }
        Countdown(row)
    }
}

/** 右边的小胶囊：播了的“✓ 已更新”；一小时以内蓝底“N 分钟后”；一天以内浅蓝“N 小时 M 分后”。 */
@Composable
private fun Countdown(row: ScheduleRow) {
    val colors = Nk.colors
    val minutes = row.minutesLeft
    val (text, background, color) = when {
        row.aired -> Triple("已更新", colors.chip, colors.text2)
        minutes in 0 until 60 -> Triple("$minutes 分钟后", colors.accent, colors.onAccent)
        minutes in 60..24 * 60 -> {
            val hours = minutes / 60
            val rest = minutes % 60
            Triple("$hours 小时${if (rest > 0) " $rest 分" else ""}后", colors.accentSoft, colors.accent)
        }
        else -> return
    }
    Row(
        Modifier
            .height(26.dp)
            .clip(CircleShape)
            .background(background)
            .padding(horizontal = 10.dp),
        horizontalArrangement = Arrangement.spacedBy(4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (row.aired) Icon(NkIcons.Checkmark, 10.dp, color)
        Txt(text, 12.sp, weight = if (row.aired) Weight.Normal else Weight.Semibold, color = color, maxLines = 1)
    }
}

/** “现在”那条线：强调色的细线，左边一个写着时间的小胶囊。 */
@Composable
private fun NowLine(now: String) {
    val colors = Nk.colors
    Box(Modifier.fillMaxWidth().padding(vertical = 1.dp).height(16.dp)) {
        Box(Modifier.align(Alignment.CenterStart).fillMaxWidth().height(2.dp).background(colors.accent))
        Box(
            Modifier
                .offset(x = 47.dp)
                .height(16.dp)
                .clip(CircleShape)
                .background(colors.accent)
                .padding(horizontal = 6.dp),
            contentAlignment = Alignment.Center,
        ) {
            Txt(now, 11.sp, weight = Weight.Semibold, color = colors.onAccent, maxLines = 1)
        }
    }
}

/** 最后一行“未定”：叠放的小圆海报、“6 部”、“展开 ⌄”。 */
@Composable
private fun UntimedRow(untimed: List<ShinAnime>, expanded: Boolean, divider: Boolean, onToggle: () -> Unit) {
    val colors = Nk.colors
    if (divider) Divider()
    Row(
        Modifier
            .fillMaxWidth()
            .height(58.dp)
            .clickable(interactionSource = null, indication = null, onClick = onToggle),
        horizontalArrangement = Arrangement.spacedBy(11.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Txt("未定", 14.sp, Modifier.width(42.dp), weight = Weight.Medium, color = colors.text2, maxLines = 1)
        // 叠在一起的小圆海报：每张往左压 8。
        val stack = untimed.take(6)
        Box(Modifier.width((28 + 20 * (stack.size - 1)).dp).height(28.dp)) {
            stack.forEachIndexed { index, anime ->
                Box(
                    Modifier
                        .offset(x = (20 * index).dp)
                        .size(28.dp)
                        .clip(CircleShape)
                        .background(Color(0xFFDDDDDD))
                        .border(2.dp, Color(0xE6F3F3F3), CircleShape),
                ) {
                    if (anime.hasPoster) Picture(anime.poster, Modifier.fillMaxSize().padding(2.dp).clip(CircleShape))
                }
            }
        }
        Txt("${untimed.size} 部", 13.sp, color = colors.text2, maxLines = 1)
        Spacer(Modifier.weight(1f))
        Row(horizontalArrangement = Arrangement.spacedBy(4.dp), verticalAlignment = Alignment.CenterVertically) {
            Txt(if (expanded) "收起" else "展开", 13.sp, weight = Weight.Medium, color = colors.accent)
            Icon(NkIcons.ChevronDown, 10.dp, colors.accent, Modifier.rotate(if (expanded) 180f else 0f))
        }
    }
}

/** 展开以后时间未定的一部：没有时间和集数。 */
@Composable
private fun UntimedShow(anime: ShinAnime, onClick: () -> Unit) {
    Divider()
    Row(
        Modifier
            .fillMaxWidth()
            .height(58.dp)
            .clickable(interactionSource = null, indication = null, onClick = onClick),
        horizontalArrangement = Arrangement.spacedBy(11.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Spacer(Modifier.width(42.dp))
        SmallCover(anime.poster, anime.hasPoster, 32, 44, 5)
        Txt(anime.title, 14.sp, Modifier.weight(1f), weight = Weight.Semibold, maxLines = 1)
    }
}

/** 小海报（时间表的行、已隐藏的菜单）。 */
@Composable
fun SmallCover(source: uniffi.nkuplay_protocol.MediaSource, has: Boolean, width: Int, height: Int, radius: Int) {
    val shape = RoundedCornerShape(radius.dp)
    Box(
        Modifier
            .size(width.dp, height.dp)
            .clip(shape)
            .background(Color(0xFFDDDDDD))
            .border(.5.dp, Nk.colors.cardRing, shape),
    ) {
        if (has) Picture(source, Modifier.fillMaxSize())
    }
}
