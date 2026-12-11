package io.github.subarudesu7.nkuplay.pages

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectVerticalDragGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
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
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.subarudesu7.nkuplay.ui.Dropdown
import io.github.subarudesu7.nkuplay.ui.GlassPage
import io.github.subarudesu7.nkuplay.ui.Icon
import io.github.subarudesu7.nkuplay.ui.MenuItem
import io.github.subarudesu7.nkuplay.ui.Nk
import io.github.subarudesu7.nkuplay.ui.NkIcons
import io.github.subarudesu7.nkuplay.ui.NkMenu
import io.github.subarudesu7.nkuplay.ui.NkSlider
import io.github.subarudesu7.nkuplay.ui.NkSwitch
import io.github.subarudesu7.nkuplay.ui.Segment
import io.github.subarudesu7.nkuplay.ui.SegmentStyle
import io.github.subarudesu7.nkuplay.ui.Segmented
import io.github.subarudesu7.nkuplay.ui.Txt
import io.github.subarudesu7.nkuplay.ui.Weight
import io.github.subarudesu7.nkuplay.ui.glass
import io.github.subarudesu7.nkuplay.ui.uiFont
import uniffi.nkuplay_protocol.AfterEnd
import uniffi.nkuplay_protocol.Amount
import uniffi.nkuplay_protocol.Appearance
import uniffi.nkuplay_protocol.Aspect
import uniffi.nkuplay_protocol.BarStay
import uniffi.nkuplay_protocol.Command
import uniffi.nkuplay_protocol.Fill
import uniffi.nkuplay_protocol.FontColor
import uniffi.nkuplay_protocol.HoldRate
import uniffi.nkuplay_protocol.Link
import uniffi.nkuplay_protocol.Page
import uniffi.nkuplay_protocol.Section
import uniffi.nkuplay_protocol.SkipMode
import uniffi.nkuplay_protocol.State
import uniffi.nkuplay_protocol.Toggle
import kotlin.math.roundToInt

/** 设置里的一类：名字和图标。 */
enum class SettingsSection(val title: String, val icon: ImageVector) {
    Look("外观", NkIcons.Palette),
    Play("播放", NkIcons.Play),
    Picture("画面", NkIcons.Desktop),
    Danmaku("弹幕", NkIcons.Chat),
    About("关于", NkIcons.Info),
}

/**
 * 设置（效果图 settings*.png）：首页列五类，点进去是那一类的一组组卡片。快捷键一类手机上不放。
 * [section] 为空时是首页。
 */
@Composable
fun SettingsPage(
    state: State,
    send: (Command) -> Unit,
    section: SettingsSection?,
    onSection: (SettingsSection?) -> Unit,
    onClose: () -> Unit,
    onPickBackground: () -> Unit,
) {
    val back = { if (section == null) onClose() else onSection(null) }
    BackHandler(onBack = back)
    val scroll = rememberScrollState()
    val reset = when (section) {
        SettingsSection.Play -> Section.PLAY
        SettingsSection.Picture -> Section.PICTURE
        SettingsSection.Danmaku -> Section.DANMAKU
        else -> null
    }
    GlassPage(
        overlay = {
            TopFade(scroll.value > 0)
            PageHeader(section?.title ?: "设置", back, onReset = reset?.let { { send(Command.ResetSection(it)) } })
        },
    ) {
        Column(
            Modifier
                .fillMaxSize()
                .verticalScroll(scroll)
                .padding(start = 16.dp, end = 16.dp, top = statusTop() + 64.dp, bottom = 40.dp),
        ) {
            when (section) {
                null -> Card(
                    SettingsSection.entries.map { entry ->
                        {
                            Row(
                                Modifier
                                    .fillMaxWidth()
                                    .height(54.dp)
                                    .clickable(interactionSource = null, indication = null) { onSection(entry) }
                                    .padding(horizontal = 16.dp),
                                horizontalArrangement = Arrangement.spacedBy(12.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Icon(entry.icon, 17.dp, Nk.colors.text3)
                                Txt(entry.title, 15.sp, Modifier.weight(1f))
                                Icon(NkIcons.ChevronRight, 11.dp, Nk.colors.text2)
                            }
                        }
                    },
                )
                SettingsSection.Look -> Look(state, send, onPickBackground)
                SettingsSection.Play -> PlaySettings(state, send)
                SettingsSection.Picture -> PictureSettings(state, send)
                SettingsSection.Danmaku -> DanmakuSettings(state, send)
                SettingsSection.About -> About(send)
            }
        }
    }
}

// ——零件——

/** 一组的小标题。 */
@Composable
private fun Heading(text: String, first: Boolean = false) {
    Txt(
        text,
        13.sp,
        Modifier.padding(start = 4.dp, end = 4.dp, top = if (first) 4.dp else 20.dp, bottom = 8.dp),
        weight = Weight.Semibold,
        color = Nk.colors.text3,
    )
}

/** 一张玻璃卡片，行与行之间一条细线。 */
@Composable
private fun Card(rows: List<@Composable () -> Unit>) {
    Column(Modifier.fillMaxWidth().glass(RoundedCornerShape(16.dp))) {
        rows.forEachIndexed { index, row ->
            if (index > 0) Box(Modifier.fillMaxWidth().height(1.dp).background(Nk.colors.line))
            row()
        }
    }
}

/** 一行：左边名字，右边控件。 */
@Composable
private fun Item(label: String, off: Boolean = false, right: @Composable RowScope.() -> Unit) {
    val colors = Nk.colors
    Row(
        Modifier
            .fillMaxWidth()
            .heightIn(min = 54.dp)
            .padding(horizontal = 16.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Txt(label, 15.sp, Modifier.weight(1f), color = if (off) colors.text2 else colors.text, maxLines = 1)
        right()
    }
}

/** 名字在上、控件在下单独一行（几选一放不下时）。 */
@Composable
private fun Stacked(label: String, control: @Composable ColumnScope.() -> Unit) {
    Column(
        Modifier.fillMaxWidth().padding(start = 16.dp, end = 16.dp, top = 12.dp, bottom = 14.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Txt(label, 15.sp)
        control()
    }
}

@Composable
private fun SwitchItem(label: String, on: Boolean, onChange: (Boolean) -> Unit) = Item(label) { NkSwitch(on, onChange) }

@Composable
private fun ToggleItem(toggle: Toggle, on: Boolean, send: (Command) -> Unit) =
    SwitchItem(toggle.phoneLabel(), on) { send(Command.SetToggle(toggle, it)) }

/** 滑块一行：名字、130 宽的滑块、右边的数。拖的时候只在这里变，松手才交给引擎（引擎每次都存盘）。 */
@Composable
private fun SliderItem(amount: Amount, value: Double, send: (Command) -> Unit) {
    val range = amount.range()
    var dragging by remember { mutableStateOf<Double?>(null) }
    val shown = dragging ?: value
    fun snap(fraction: Float): Double {
        val raw = range.min + fraction * (range.max - range.min)
        return (range.min + ((raw - range.min) / range.step).roundToInt() * range.step).coerceIn(range.min, range.max)
    }
    Item(amount.label(LANG)) {
        NkSlider(
            ((shown - range.min) / (range.max - range.min)).toFloat(),
            { dragging = snap(it) },
            Modifier.width(130.dp),
            onValueChangeFinished = {
                dragging?.let { send(Command.SetAmount(amount, it)) }
                dragging = null
            },
        )
        Txt(amount.text(shown), 13.sp, Modifier.width(46.dp), color = Nk.colors.text2, align = TextAlign.End, maxLines = 1)
    }
}

/** 下拉一行：按钮写着现在选的，点了弹菜单（和按钮右对齐），选中的打勾。 */
@Composable
private fun <T> ChoiceItem(
    label: String,
    options: List<T>,
    selected: T,
    name: (T) -> String,
    enabled: Boolean = true,
    onPick: (T) -> Unit,
) {
    Item(label, off = !enabled) {
        var open by remember { mutableStateOf(false) }
        Box {
            Dropdown(name(selected), { open = true }, enabled = enabled)
            NkMenu(open, { open = false }) {
                for (option in options) {
                    MenuItem(name(option), { open = false; onPick(option) }, checked = option == selected)
                }
            }
        }
    }
}

/** 几选一的胶囊（和名字同一行，贴内容靠右）。 */
@Composable
private fun <T> SegmentItem(label: String, options: List<T>, selected: T, name: (T) -> String, onPick: (T) -> Unit) {
    Item(label) {
        Segmented(options.map { Segment(name(it)) }, options.indexOf(selected), { onPick(options[it]) }, style = SegmentStyle.Settings)
    }
}

/** 几选一的胶囊，单独一行撑满。 */
@Composable
private fun <T> WideSegments(label: String, options: List<T>, selected: T, name: (T) -> String, onPick: (T) -> Unit) {
    Stacked(label) {
        Segmented(
            options.map { Segment(name(it)) },
            options.indexOf(selected),
            { onPick(options[it]) },
            Modifier.fillMaxWidth(),
            style = SegmentStyle.SettingsWide,
        )
    }
}

// ——五类——

@Composable
private fun Look(state: State, send: (Command) -> Unit, onPickBackground: () -> Unit) {
    Heading("界面", first = true)
    Card(
        listOf(
            {
                SegmentItem("深色模式", Appearance.entries, state.appearance, { it.phoneLabel() }) {
                    send(Command.SetAppearance(it))
                }
            },
            {
                // 以后会在“默认”和“自定义”之间加几张可选的背景。
                val custom = state.background.isNotEmpty()
                ChoiceItem("背景", listOf(false, true), custom, { if (it) "自定义" else "默认" }) {
                    if (it) onPickBackground() else send(Command.ClearBackground)
                }
            },
            {
                ChoiceItem("字体颜色", FontColor.entries, state.fontColor, { it.label(LANG) }) { send(Command.SetFontColor(it)) }
            },
            { ChoiceItem("语言", listOf("简体中文"), "简体中文", { it }, enabled = false) {} },
            {
                ChoiceItem("启动时打开", Page.entries, state.startPage, { it.label(LANG) }) { send(Command.SetStartPage(it)) }
            },
        ),
    )
    Heading("底栏")
    Card(
        listOf<@Composable () -> Unit>(
            {
                Box(Modifier.fillMaxWidth().padding(vertical = 12.dp), contentAlignment = Alignment.Center) {
                    Segmented(
                        state.navShown.map { Segment(it.page.label(LANG)) },
                        0,
                        {},
                        style = SegmentStyle.Nav.copy(itemPadding = PaddingValues(15.dp, 7.dp), fontSize = 14.sp),
                    )
                }
            },
        ) + state.nav.mapIndexed { index, item ->
            { NavRow(index, item.page, item.on, state.nav.size, send) }
        },
    )
}

/** 底栏的一页：左边拖动的把手（上下拖换位置）、名字、开关。 */
@Composable
private fun NavRow(index: Int, page: Page, on: Boolean, count: Int, send: (Command) -> Unit) {
    val colors = Nk.colors
    var dragged by remember { mutableFloatStateOf(0f) }
    Row(
        Modifier.fillMaxWidth().height(54.dp).padding(horizontal = 16.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(
            Modifier
                .size(24.dp)
                .pointerInput(index, count) {
                    // 拖过半行就和上一行或下一行换位置。
                    val half = 27.dp.toPx()
                    detectVerticalDragGestures(onDragStart = { dragged = 0f }) { _, delta ->
                        dragged += delta
                        if (dragged > half && index < count - 1) {
                            send(Command.MovePage(index.toLong(), index + 1L))
                            dragged = 0f
                        } else if (dragged < -half && index > 0) {
                            send(Command.MovePage(index.toLong(), index - 1L))
                            dragged = 0f
                        }
                    }
                },
            contentAlignment = Alignment.Center,
        ) {
            Icon(NkIcons.ReOrderDotsVertical, 14.dp, colors.text2)
        }
        Txt(page.label(LANG), 15.sp, Modifier.weight(1f))
        NkSwitch(on, { send(Command.ShowPage(page, it)) })
    }
}

@Composable
private fun PlaySettings(state: State, send: (Command) -> Unit) {
    Heading("开始", first = true)
    Card(listOf({ ToggleItem(Toggle.RESUME, state.resume, send) }))
    Heading("播完以后")
    Card(
        listOf(
            {
                WideSegments("播完一集", AfterEnd.entries, state.afterEnd, { it.label(LANG) }) { send(Command.SetAfterEnd(it)) }
            },
            { SliderItem(Amount.COUNTDOWN, state.countdown, send) },
        ),
    )
    Heading("片头片尾")
    Card(
        listOf({
            WideSegments("跳过片头片尾", SkipMode.entries, state.skipMode, { it.label(LANG) }) { send(Command.SetSkipMode(it)) }
        }),
    )
    Heading("操作")
    Card(
        listOf(
            {
                ChoiceItem("双击快进快退", PHONE_SEEK_STEPS, state.seekChoice, { it.label(LANG) }) { send(Command.SetSeekStep(it)) }
            },
            { ChoiceItem("长按倍速", HoldRate.entries, state.holdChoice, { it.label(LANG) }) { send(Command.SetHoldRate(it)) } },
            { ToggleItem(Toggle.KEEP_PITCH, state.keepPitch, send) },
        ),
    )
    Heading("控制栏")
    Card(
        listOf(
            { ChoiceItem("自动收起", BarStay.entries, state.stayChoice, { it.phoneLabel() }) { send(Command.SetBarStay(it)) } },
            { ToggleItem(Toggle.CHAPTERS, state.chapterMarks, send) },
            { ToggleItem(Toggle.HEAT, state.heatCurve, send) },
            { ToggleItem(Toggle.PREVIEW, state.hoverPreview, send) },
        ),
    )
    Heading("解码")
    Card(
        listOf(
            { ToggleItem(Toggle.HWDEC, state.hwdec, send) },
            { SliderItem(Amount.CACHE, state.cacheMb, send) },
        ),
    )
}

@Composable
private fun PictureSettings(state: State, send: (Command) -> Unit) {
    Heading("显示", first = true)
    Card(
        listOf(
            { ChoiceItem("画面比例", Aspect.entries, state.aspect, { it.phoneLabel() }) { send(Command.SetAspect(it)) } },
            { SegmentItem("填充方式", Fill.entries, state.fill, { it.phoneLabel() }) { send(Command.SetFill(it)) } },
        ),
    )
}

@Composable
private fun DanmakuSettings(state: State, send: (Command) -> Unit) {
    Heading("样式", first = true)
    Card(
        listOf(
            { SliderItem(Amount.OPACITY, state.dOpacity, send) },
            { SliderItem(Amount.SIZE, state.dSize, send) },
            { SliderItem(Amount.OUTLINE, state.dOutline, send) },
            {
                val font = if (state.dFont in PHONE_FONTS) state.dFont else PHONE_FONTS.first()
                ChoiceItem("字体", PHONE_FONTS, font, { it.phoneLabel() }) { send(Command.SetDanmakuFont(it)) }
            },
        ),
    )
    Heading("排布")
    Card(
        listOf(
            { SliderItem(Amount.AREA, state.dArea, send) },
            { SliderItem(Amount.SCROLL_TIME, state.dSeconds, send) },
            { SliderItem(Amount.GAP, state.dGap, send) },
            { ToggleItem(Toggle.OVERLAP, state.dOverlap, send) },
        ),
    )
    Heading("内容")
    Card(
        listOf(
            {
                Item("显示") {
                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        for ((toggle, on) in listOf(
                            Toggle.SCROLL to state.dScroll,
                            Toggle.TOP to state.dTop,
                            Toggle.BOTTOM to state.dBottom,
                            Toggle.COLORED to state.dColored,
                        )) {
                            Chip(toggle.label(LANG), on) { send(Command.SetToggle(toggle, !on)) }
                        }
                    }
                }
            },
            { ToggleItem(Toggle.MERGE, state.dMerge, send) },
        ),
    )
    Heading("屏蔽词")
    Card(listOf({ BlockedWords(state, send) }))
}

/** 开关式的小胶囊：开着是深色底白字。弹幕“显示”几种用。 */
@Composable
fun Chip(text: String, on: Boolean, onClick: () -> Unit) {
    val colors = Nk.colors
    val background = when {
        !on -> colors.chip
        colors.dark -> Color.White
        else -> Color(0xFF1D1D1F)
    }
    val ink = when {
        !on -> colors.text3
        colors.dark -> Color.Black
        else -> Color.White
    }
    Txt(
        text,
        13.sp,
        Modifier
            .clip(CircleShape)
            .background(background)
            .clickable(interactionSource = null, indication = null, role = Role.Checkbox, onClick = onClick)
            .padding(horizontal = 12.dp, vertical = 4.dp),
        weight = if (on) Weight.Semibold else Weight.Normal,
        color = ink,
        maxLines = 1,
    )
}

/** 屏蔽词：输入框（回车加一个），下面一个个带 × 的小胶囊。 */
@Composable
fun BlockedWords(state: State, send: (Command) -> Unit, modifier: Modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 12.dp, bottom = 14.dp)) {
    val colors = Nk.colors
    Column(modifier) {
        WordInput("添加屏蔽词") { send(Command.AddBlocked(it)) }
        if (state.blocked.isNotEmpty()) {
            FlowRow(
                Modifier.padding(top = 12.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                for (word in state.blocked) {
                    Row(
                        Modifier
                            .clip(CircleShape)
                            .background(colors.chip)
                            .clickable(interactionSource = null, indication = null) { send(Command.RemoveBlocked(word.id)) }
                            .padding(start = 12.dp, end = 8.dp, top = 5.dp, bottom = 5.dp),
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Txt(word.text, 13.sp, maxLines = 1)
                        Icon(NkIcons.Dismiss, 9.dp, colors.text2)
                    }
                }
            }
        }
    }
}

/** 一个输入框：白底细边，聚焦时底边一条强调色；按回车交出去并清空。 */
@Composable
fun WordInput(placeholder: String, height: Int = 40, onDone: (String) -> Unit) {
    val colors = Nk.colors
    var text by remember { mutableStateOf("") }
    var focused by remember { mutableStateOf(false) }
    val shape = RoundedCornerShape(10.dp)
    BasicTextField(
        text,
        { text = it },
        Modifier
            .fillMaxWidth()
            .height(height.dp)
            .onFocusChanged { focused = it.isFocused },
        singleLine = true,
        textStyle = TextStyle(color = colors.text, fontSize = 14.sp, fontFamily = uiFont(Weight.Normal)),
        cursorBrush = SolidColor(colors.accent),
        keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done),
        keyboardActions = KeyboardActions(onDone = {
            if (text.isNotBlank()) onDone(text.trim())
            text = ""
        }),
        decorationBox = { inner ->
            Box(
                Modifier
                    .fillMaxSize()
                    .clip(shape)
                    .background(colors.surface)
                    .border(1.dp, colors.menuLine, shape)
                    .then(if (focused) Modifier.underline(colors.accent) else Modifier)
                    .padding(horizontal = 14.dp),
                contentAlignment = Alignment.CenterStart,
            ) {
                if (text.isEmpty()) Txt(placeholder, 14.sp, color = colors.text2, maxLines = 1)
                inner()
            }
        },
    )
}

/** 底边一条 2 宽的线（输入框聚焦时）。 */
fun Modifier.underline(color: Color): Modifier = drawWithContent {
    drawContent()
    val line = 2.dp.toPx()
    drawRect(color, topLeft = Offset(0f, size.height - line), size = Size(size.width, line))
}

@Composable
private fun About(send: (Command) -> Unit) {
    Heading("源代码", first = true)
    Card(listOf({ LinkItem("GitHub", "github.com/SubaRudesu7/Nkuplay") { send(Command.OpenLink(Link.SOURCE)) } }))
    Heading("数据来源")
    Card(
        listOf(
            { LinkItem("弹弹play", "") { send(Command.OpenLink(Link.DANDANPLAY)) } },
            { LinkItem("TMDB", "") { send(Command.OpenLink(Link.TMDB)) } },
            { LinkItem("bangumi-data", "CC BY 4.0") { send(Command.OpenLink(Link.BANGUMI_DATA)) } },
        ),
    )
}

/** 关于页的一行链接：点了用浏览器打开。 */
@Composable
private fun LinkItem(label: String, note: String, onClick: () -> Unit) {
    val colors = Nk.colors
    Box(Modifier.clickable(interactionSource = null, indication = null, onClick = onClick)) {
        Item(label) {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                if (note.isNotEmpty()) Txt(note, 13.5.sp, color = colors.text2, maxLines = 1)
                Icon(NkIcons.Open, 11.dp, colors.text2)
            }
        }
    }
}
