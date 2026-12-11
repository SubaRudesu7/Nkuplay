package io.github.subarudesu7.nkuplay.player

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.subarudesu7.nkuplay.pages.BlockedWords
import io.github.subarudesu7.nkuplay.pages.Chip
import io.github.subarudesu7.nkuplay.pages.EpisodeCell
import io.github.subarudesu7.nkuplay.pages.EpisodeGrid
import io.github.subarudesu7.nkuplay.pages.LANG
import io.github.subarudesu7.nkuplay.pages.PHONE_SEEK_STEPS
import io.github.subarudesu7.nkuplay.pages.Radio
import io.github.subarudesu7.nkuplay.pages.fraction
import io.github.subarudesu7.nkuplay.pages.phoneLabel
import io.github.subarudesu7.nkuplay.pages.snap
import io.github.subarudesu7.nkuplay.pages.text
import io.github.subarudesu7.nkuplay.ui.Icon
import io.github.subarudesu7.nkuplay.ui.Nk
import io.github.subarudesu7.nkuplay.ui.NkIcons
import io.github.subarudesu7.nkuplay.ui.NkSlider
import io.github.subarudesu7.nkuplay.ui.NkSwitch
import io.github.subarudesu7.nkuplay.ui.Txt
import io.github.subarudesu7.nkuplay.ui.Weight
import io.github.subarudesu7.nkuplay.ui.softShadow
import io.github.subarudesu7.nkuplay.ui.uiFont
import kotlinx.coroutines.delay
import uniffi.nkuplay_ffi.fileSource
import uniffi.nkuplay_protocol.Amount
import uniffi.nkuplay_protocol.Aspect
import uniffi.nkuplay_protocol.Command
import uniffi.nkuplay_protocol.HoldRate
import uniffi.nkuplay_protocol.PlayEpisode
import uniffi.nkuplay_protocol.State
import uniffi.nkuplay_protocol.Toggle
import java.text.NumberFormat

/** 面板的一页。下面三页（弹幕列表、来源、屏蔽词）从“弹幕”点进去，顶上是返回。 */
enum class PanelPage(val title: String, val parent: PanelPage?) {
    Danmaku("弹幕", null),
    Subtitles("字幕", null),
    Picture("画面", null),
    Play("播放", null),
    Episodes("选集", null),
    Info("信息", null),
    DanmakuList("弹幕列表", Danmaku),
    Source("来源", Danmaku),
    Blocked("屏蔽词", Danmaku),
}

private val TABS = listOf(PanelPage.Danmaku, PanelPage.Subtitles, PanelPage.Picture, PanelPage.Play, PanelPage.Episodes, PanelPage.Info)

/** 面板上的灰字。 */
private val GRAY = Color(0xFF86868B)
private val DARK = Color(0xFF1D1D1F)

/**
 * 播放页面板（效果图 panel-*.png）：贴右边、和屏幕一样高，半透明不模糊（画面在 SurfaceView 上，模糊取不到）。
 * 顶上一排分页和 ×；下层页顶上是返回和页名。内容在一块白底圆角卡片里滚动。
 */
@Composable
fun Panel(state: State, page: PanelPage, onPage: (PanelPage?) -> Unit, send: (Command) -> Unit, host: PlayerHost) {
    val shape = RoundedCornerShape(18.dp)
    Column(
        Modifier
            .padding(12.dp)
            .fillMaxHeight()
            .width(PANEL_WIDTH)
            .softShadow(shape, Color(0x40000000), y = 10.dp, blur = 30.dp)
            .clip(shape)
            .background(Color(0xADF3F3F3))
            .border(1.dp, Color(0x8CFFFFFF), shape)
            // 点在面板上的不落到画面上（那会关掉面板）。
            .clickable(interactionSource = null, indication = null) {},
    ) {
        Header(state, page, onPage)
        Box(
            Modifier
                .weight(1f)
                .padding(start = 10.dp, end = 10.dp, bottom = 10.dp)
                .fillMaxWidth()
                .clip(RoundedCornerShape(12.dp))
                .background(Color(0x9EFFFFFF)),
        ) {
            Column(
                Modifier
                    .fillMaxSize()
                    .verticalScroll(rememberScrollState())
                    .padding(horizontal = 14.dp, vertical = 2.dp),
            ) {
                when (page) {
                    PanelPage.Danmaku -> DanmakuPage(state, send, onPage)
                    PanelPage.DanmakuList -> DanmakuListPage(state, send)
                    PanelPage.Source -> SourcePage(state, send, host)
                    PanelPage.Blocked -> BlockedWords(state, send, Modifier.padding(top = 10.dp, bottom = 10.dp))
                    PanelPage.Subtitles -> SubtitlesPage(state, send, host)
                    PanelPage.Picture -> PicturePage(state, send)
                    PanelPage.Play -> PlayPage(state, send)
                    PanelPage.Episodes -> EpisodesPage(state, send)
                    PanelPage.Info -> InfoPage(state, send)
                }
            }
        }
    }
}

/** 顶上：一排分页和 ×；下层页是“‹ 弹幕列表 · 3,877 条”。 */
@Composable
private fun Header(state: State, page: PanelPage, onPage: (PanelPage?) -> Unit) {
    Row(
        Modifier.fillMaxWidth().padding(start = 10.dp, top = 10.dp, end = 8.dp, bottom = 8.dp),
        horizontalArrangement = Arrangement.spacedBy(1.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        val parent = page.parent
        if (parent != null) {
            Row(
                Modifier
                    .clickable(interactionSource = null, indication = null, role = Role.Button) { onPage(parent) }
                    .padding(horizontal = 6.dp, vertical = 5.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(NkIcons.ChevronLeft, 13.dp, DARK)
                val title = if (page == PanelPage.DanmakuList) "${page.title} · ${count(state.danmakuCount)} 条" else page.title
                Txt(title, 14.5.sp, weight = Weight.Semibold, color = DARK, maxLines = 1)
            }
        } else {
            for (tab in TABS) {
                val on = tab == page
                Txt(
                    tab.title,
                    13.5.sp,
                    Modifier
                        .then(
                            if (on) {
                                Modifier.softShadow(CircleShape, Color(0x14000000), y = 1.dp, blur = 3.dp).clip(CircleShape).background(Color(0xF5FFFFFF))
                            } else {
                                Modifier.clip(CircleShape)
                            },
                        )
                        .clickable(interactionSource = null, indication = null, role = Role.Tab) { onPage(tab) }
                        .padding(horizontal = 10.dp, vertical = 5.dp),
                    weight = if (on) Weight.Semibold else Weight.Normal,
                    color = if (on) DARK else Color(0xFF424245),
                    maxLines = 1,
                )
            }
        }
        Spacer(Modifier.weight(1f))
        Box(
            Modifier
                .size(32.dp)
                .clip(CircleShape)
                .clickable(interactionSource = null, indication = null, role = Role.Button) { onPage(null) },
            contentAlignment = Alignment.Center,
        ) {
            Icon(NkIcons.Dismiss, 11.dp, Color(0xFF555555))
        }
    }
}

/** “3,877”。 */
private fun count(value: Long): String = NumberFormat.getIntegerInstance().format(value)

/** 面板里的一行：左边名字（66 宽），右边控件；行间一条细线。 */
@Composable
private fun PanelRow(label: String, first: Boolean = false, right: @Composable RowScope.() -> Unit) {
    if (!first) Box(Modifier.fillMaxWidth().height(1.dp).background(Nk.colors.line))
    Row(
        Modifier.fillMaxWidth().heightIn(min = 44.dp),
        horizontalArrangement = Arrangement.spacedBy(10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Txt(label, 13.5.sp, Modifier.width(66.dp), color = DARK, maxLines = 1)
        Spacer(Modifier.weight(1f))
        right()
    }
}

/** 面板的滑块一行：150 宽的滑块和右边的数；拖的时候只在这里变，松手才交给引擎。 */
@Composable
private fun PanelSlider(amount: Amount, value: Double, send: (Command) -> Unit, first: Boolean = false) {
    var dragging by remember { mutableStateOf<Double?>(null) }
    val shown = dragging ?: value
    PanelRow(amount.label(LANG), first) {
        NkSlider(
            amount.fraction(shown),
            { dragging = amount.snap(it) },
            Modifier.width(150.dp),
            onValueChangeFinished = {
                dragging?.let { send(Command.SetAmount(amount, it)) }
                dragging = null
            },
        )
        Txt(amount.text(shown), 13.sp, Modifier.width(46.dp), color = GRAY, align = TextAlign.End, maxLines = 1)
    }
}

/** 白底细边的小按钮（“3 个”“换一集”）。 */
@Composable
private fun PanelButton(text: String, icon: ImageVector? = null, modifier: Modifier = Modifier, onClick: () -> Unit) {
    val shape = RoundedCornerShape(8.dp)
    Row(
        modifier
            .height(30.dp)
            .clip(shape)
            .background(Color.White)
            .border(1.dp, Color(0x14000000), shape)
            .clickable(interactionSource = null, indication = null, role = Role.Button, onClick = onClick)
            .padding(horizontal = 12.dp),
        horizontalArrangement = Arrangement.spacedBy(6.dp, Alignment.CenterHorizontally),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (icon != null) Icon(icon, 12.dp, DARK)
        Txt(text, 13.sp, color = DARK, maxLines = 1)
    }
}

/** 一行往下层走的：右边灰字和 ›。 */
@Composable
private fun RowScope.Deeper(text: String) {
    Txt(text, 13.sp, color = GRAY, maxLines = 1)
    Icon(NkIcons.ChevronRight, 10.dp, GRAY)
}

// ——弹幕——

@Composable
private fun ColumnScope.DanmakuPage(state: State, send: (Command) -> Unit, onPage: (PanelPage?) -> Unit) {
    PanelSlider(Amount.OPACITY, state.dOpacity, send, first = true)
    PanelSlider(Amount.SIZE, state.dSize, send)
    PanelSlider(Amount.SCROLL_TIME, state.dSeconds, send)
    PanelSlider(Amount.AREA, state.dArea, send)
    PanelRow("类型") {
        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            for ((toggle, on) in listOf(Toggle.SCROLL to state.dScroll, Toggle.TOP to state.dTop, Toggle.BOTTOM to state.dBottom, Toggle.COLORED to state.dColored)) {
                Chip(toggle.label(LANG), on) { send(Command.SetToggle(toggle, !on)) }
            }
        }
    }
    PanelRow(Toggle.MERGE.label(LANG)) { NkSwitch(state.dMerge, { send(Command.SetToggle(Toggle.MERGE, it)) }) }
    PanelRow("时间偏移") {
        // 提前 / 推后 0.5 秒。
        val shape = CircleShape
        Row(
            Modifier.height(30.dp).clip(shape).background(Color.White).border(1.dp, Color(0x14000000), shape).padding(horizontal = 4.dp),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            StepButton(NkIcons.Subtract) { send(Command.NudgeShift(-.5)) }
            Txt(state.danmakuShiftText, 13.sp, color = DARK, maxLines = 1)
            StepButton(NkIcons.Add) { send(Command.NudgeShift(.5)) }
        }
    }
    PanelRow("屏蔽词") { PanelButton("${state.blockedCount} 个", NkIcons.Edit) { onPage(PanelPage.Blocked) } }
    Box(Modifier.clickable(interactionSource = null, indication = null) { onPage(PanelPage.DanmakuList) }) {
        Column { PanelRow("弹幕列表") { Deeper("${count(state.danmakuCount)} 条") } }
    }
    Box(Modifier.clickable(interactionSource = null, indication = null) { onPage(PanelPage.Source) }) {
        Column { PanelRow("来源") { Deeper(state.danmakuSource.ifEmpty { "弹弹play" }) } }
    }
}

@Composable
private fun StepButton(icon: ImageVector, onClick: () -> Unit) {
    Box(
        Modifier.size(24.dp).clip(CircleShape).clickable(interactionSource = null, indication = null, role = Role.Button, onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        Icon(icon, 10.dp, Color(0xFF555555))
    }
}

/** 弹幕列表：上面搜索，下面一条条（时间、内容）；点一条出“屏蔽这条”。 */
@Composable
private fun ColumnScope.DanmakuListPage(state: State, send: (Command) -> Unit) {
    var query by remember { mutableStateOf("") }
    var chosen by remember { mutableLongStateOf(-1L) }
    // 打开时列现在附近的；搜索时停一下再搜。
    LaunchedEffect(query) {
        if (query.isNotEmpty()) delay(300)
        send(Command.ListDanmaku(query))
    }
    SearchBox(query, "搜索弹幕", Modifier.padding(top = 10.dp, bottom = 6.dp)) { query = it }
    state.danmakuLines.forEachIndexed { index, line ->
        if (index > 0) Box(Modifier.fillMaxWidth().height(1.dp).background(Nk.colors.line))
        val on = line.id == chosen
        Row(
            Modifier
                .fillMaxWidth()
                .then(if (on) Modifier.background(Color(0x0A000000)) else Modifier)
                .clickable(interactionSource = null, indication = null) { chosen = if (on) -1 else line.id }
                .heightIn(min = 40.dp),
            horizontalArrangement = Arrangement.spacedBy(12.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Txt(line.time, 12.sp, Modifier.width(38.dp), color = GRAY, maxLines = 1)
            Txt(line.text, 13.5.sp, Modifier.weight(1f), color = DARK, maxLines = 1)
            if (on) PanelButton("屏蔽这条", NkIcons.Prohibited, Modifier.height(28.dp)) { send(Command.BlockLine(line.id)) }
        }
    }
}

/** 搜索框：白底细边，左边放大镜。 */
@Composable
fun SearchBox(text: String, placeholder: String, modifier: Modifier = Modifier, onChange: (String) -> Unit) {
    val shape = RoundedCornerShape(10.dp)
    BasicTextField(
        text,
        onChange,
        modifier.fillMaxWidth().height(38.dp),
        singleLine = true,
        textStyle = TextStyle(color = DARK, fontSize = 13.5.sp, fontFamily = uiFont(Weight.Normal)),
        cursorBrush = SolidColor(Color(0xFF005FB8)),
        decorationBox = { inner ->
            Row(
                Modifier.fillMaxSize().clip(shape).background(Color.White).border(1.dp, Color(0x14000000), shape).padding(horizontal = 14.dp),
                horizontalArrangement = Arrangement.spacedBy(10.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(NkIcons.Search, 14.dp, GRAY)
                Box(Modifier.weight(1f)) {
                    if (text.isEmpty()) Txt(placeholder, 13.5.sp, color = GRAY, maxLines = 1)
                    inner()
                }
            }
        },
    )
}

/** 来源：本地文件或弹弹play（现在用的圈着）；下面换一集、重新获取、加载文件。 */
@Composable
private fun ColumnScope.SourcePage(state: State, send: (Command) -> Unit, host: PlayerHost) {
    val fromFile = state.danmakuFromFile
    SourceRow("本地文件", if (fromFile) "${state.danmakuSource} · ${count(state.danmakuCount)} 条" else "", fromFile, first = true)
    val online = when {
        !fromFile && state.danmakuMatched -> "${state.danmakuAnime} · ${state.danmakuEpisode} · ${count(state.danmakuCount)} 条"
        fromFile -> ""
        else -> state.danmaku.label(LANG)
    }
    SourceRow("弹弹play", online, !fromFile)
    Box(Modifier.fillMaxWidth().height(1.dp).background(Nk.colors.line))
    Row(
        Modifier.fillMaxWidth().heightIn(min = 56.dp),
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        PanelButton("换一集") { send(Command.OpenMatch) }
        PanelButton("重新获取") { send(Command.RefetchDanmaku) }
        PanelButton("加载文件") { host.pickFile { send(Command.LoadDanmakuFile(fileSource(it))) } }
    }
}

@Composable
private fun SourceRow(name: String, note: String, on: Boolean, first: Boolean = false) {
    if (!first) Box(Modifier.fillMaxWidth().height(1.dp).background(Nk.colors.line))
    Row(
        Modifier.fillMaxWidth().heightIn(min = 58.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Radio(on)
        Column(Modifier.weight(1f)) {
            Txt(name, 13.5.sp, weight = Weight.Semibold, color = DARK)
            if (note.isNotEmpty()) Txt(note, 12.sp, color = GRAY, maxLines = 2)
        }
    }
}

// ——字幕、画面、播放——

/** 字幕：上面“加载字幕”，下面视频里的字幕轨（和导入过的），点一条就换成它。 */
@Composable
private fun ColumnScope.SubtitlesPage(state: State, send: (Command) -> Unit, host: PlayerHost) {
    PanelButton("加载字幕", NkIcons.ClosedCaption, Modifier.padding(top = 10.dp).fillMaxWidth().height(38.dp)) {
        host.pickFile { send(Command.AddSubtitle(fileSource(it))) }
    }
    if (state.subtitles.isNotEmpty()) {
        Txt("内嵌字幕", 13.sp, Modifier.padding(top = 14.dp, bottom = 4.dp), weight = Weight.Semibold, color = DARK)
        for (subtitle in state.subtitles) {
            Row(
                Modifier
                    .fillMaxWidth()
                    .heightIn(min = 38.dp)
                    .clickable(interactionSource = null, indication = null) { send(Command.SelectSubtitle(subtitle.id)) },
                horizontalArrangement = Arrangement.spacedBy(12.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Box(Modifier.width(14.dp)) {
                    if (subtitle.on) Icon(NkIcons.Checkmark, 13.dp, Color(0xFF005FB8))
                }
                Txt(subtitle.name, 13.5.sp, Modifier.weight(1f), color = DARK, maxLines = 1)
                if (subtitle.note.isNotEmpty()) Txt(subtitle.note, 13.sp, color = GRAY, maxLines = 1)
            }
        }
    }
}

/** 一组的小标题（“比例”“长按倍速”）。 */
@Composable
private fun PanelLabel(text: String, top: Int = 10) {
    Txt(text, 12.5.sp, Modifier.padding(top = top.dp, bottom = 6.dp), color = GRAY)
}

/** 画面：只有比例（手机上不放超分）。 */
@Composable
private fun ColumnScope.PicturePage(state: State, send: (Command) -> Unit) {
    PanelLabel("比例")
    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        for (aspect in Aspect.entries) {
            Chip(if (aspect == Aspect.AUTO) "默认" else aspect.phoneLabel(), aspect == state.aspect) { send(Command.SetAspect(aspect)) }
        }
    }
    Spacer(Modifier.height(12.dp))
}

/** 播放：双击快进快退几秒、长按几倍速。 */
@Composable
private fun ColumnScope.PlayPage(state: State, send: (Command) -> Unit) {
    PanelLabel("双击快进快退")
    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        for (step in PHONE_SEEK_STEPS) Chip(step.label(LANG), step == state.seekChoice) { send(Command.SetSeekStep(step)) }
    }
    PanelLabel("长按倍速", top = 16)
    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        // “2.0×”写成“2×”，“1.5×”照写。
        for (rate in HoldRate.entries) Chip(rate.label(LANG).replace(".0×", "×"), rate == state.holdChoice) { send(Command.SetHoldRate(rate)) }
    }
    Spacer(Modifier.height(12.dp))
}

// ——选集、信息——

/** 选集：和详情页一样的数字格子。 */
@Composable
private fun ColumnScope.EpisodesPage(state: State, send: (Command) -> Unit) {
    val episodes = state.episodes
    Box(Modifier.padding(vertical = 12.dp)) {
        EpisodeGrid(episodes.map { it.cell() }, columns = 6, cell = 44.dp, gap = 8.dp, fontSize = 15) { index ->
            send(Command.PlayEpisode(episodes[index].id))
        }
    }
}

/** 播放页的一集换成一格：“第8话”只留数字；看完的、正在放的、本地有没有。 */
private fun PlayEpisode.cell() = EpisodeCell(
    label = Regex("""第\s*(\d+)\s*[话集]""").find(code)?.groupValues?.get(1) ?: code,
    finished = note == "已看完",
    current = current,
    local = local,
    fraction = bar.toFloat(),
)

/** 信息：视频、颜色、解码、音频、字幕、文件、丢帧。打开时读一遍。 */
@Composable
private fun ColumnScope.InfoPage(state: State, send: (Command) -> Unit) {
    LaunchedEffect(Unit) { send(Command.LoadInfo) }
    Column(Modifier.padding(vertical = 8.dp)) {
        for (row in state.info) {
            Row(Modifier.padding(vertical = 7.dp), horizontalArrangement = Arrangement.spacedBy(14.dp)) {
                Txt(row.key, 13.sp, Modifier.width(34.dp), color = GRAY, maxLines = 1)
                Txt(row.value, 13.sp, weight = Weight.Semibold, color = DARK)
            }
        }
    }
}
