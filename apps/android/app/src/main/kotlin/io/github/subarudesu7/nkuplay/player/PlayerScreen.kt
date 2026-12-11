package io.github.subarudesu7.nkuplay.player

import android.os.SystemClock
import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableDoubleStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameMillis
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.subarudesu7.nkuplay.EngineHost
import io.github.subarudesu7.nkuplay.pages.LANG
import io.github.subarudesu7.nkuplay.ui.Icon
import io.github.subarudesu7.nkuplay.ui.MenuItem
import io.github.subarudesu7.nkuplay.ui.NkIcons
import io.github.subarudesu7.nkuplay.ui.NkMenu
import io.github.subarudesu7.nkuplay.ui.Txt
import io.github.subarudesu7.nkuplay.ui.Weight
import io.github.subarudesu7.nkuplay.ui.softShadow
import kotlinx.coroutines.delay
import uniffi.nkuplay_protocol.Command
import uniffi.nkuplay_protocol.PlayPhase
import uniffi.nkuplay_protocol.Playback
import uniffi.nkuplay_protocol.State
import kotlin.math.abs

/** 进度条播过的那段、弹幕开关的蓝。 */
val PLAYER_BLUE = Color(0xFF4AA3FF)
/** 左右滑动时，划过整个屏幕宽是多少秒。 */
private const val SEEK_SPAN = 120.0
/** 倍速菜单里的几档。 */
private val SPEEDS = listOf(3.0, 2.0, 1.5, 1.25, 1.0, 0.75, 0.5)

/** 现在播到哪、一共多长（秒）：两次引擎报告之间按倍速自己往前推，进度条才走得平滑。 */
@Stable
private class Clock {
    var position by mutableDoubleStateOf(0.0)
    var duration by mutableDoubleStateOf(0.0)
}

/** 画面中间浮着的提示块：拖动跳转、音量、亮度、双击快进快退。[sticky] 时手指还按着，不自动消失。 */
private sealed interface Osd {
    val sticky: Boolean

    data class Seek(val target: Double, val delta: Double, override val sticky: Boolean = true) : Osd
    data class Volume(val level: Float, override val sticky: Boolean = true) : Osd
    data class Brightness(val level: Float, override val sticky: Boolean = true) : Osd
    data class Step(val forward: Boolean, val seconds: Long, override val sticky: Boolean = false) : Osd
}

/**
 * 播放页（效果图 player*.png）：画面铺满，上下栏一会儿不动就收起。单击显示 / 收起控制栏；双击中间暂停，
 * 双击左边快退、右边快进；按住左右滑动跳到任意位置；右边上下滑调音量、左边调亮度；长按倍速。
 */
@Composable
fun PlayerScreen(state: State, playback: Playback?, engine: EngineHost, host: PlayerHost) {
    val send: (Command) -> Unit = engine::send
    val current by rememberUpdatedState(state)
    // 看过视频以后引擎关掉了它（播完“返回”这类）：离开播放页。
    var seen by remember { mutableStateOf(false) }
    LaunchedEffect(state.hasVideo) {
        if (state.hasVideo) seen = true else if (seen) host.close()
    }
    // 播放页里换集也算一次打开：记下来，回到主界面时不再进一次播放页。
    LaunchedEffect(state.opened) { engine.shownOpened = maxOf(engine.shownOpened, state.opened) }

    val clock = remember { Clock() }
    var bars by remember { mutableStateOf(true) }
    var lastInput by remember { mutableLongStateOf(SystemClock.elapsedRealtime()) }
    var panel by remember { mutableStateOf<PanelPage?>(null) }
    var speedMenu by remember { mutableStateOf(false) }
    var dragging by remember { mutableStateOf<Float?>(null) }
    var osd by remember { mutableStateOf<Osd?>(null) }
    val playing = playback?.phase == PlayPhase.PLAYING || playback?.phase == PlayPhase.BUFFERING
    fun touch() {
        lastInput = SystemClock.elapsedRealtime()
    }

    // 每一帧：往前推时间；一会儿不动就收起上下栏（拖着进度条、菜单开着时不收）。
    LaunchedEffect(playback) {
        while (true) {
            withFrameMillis { }
            val now = SystemClock.elapsedRealtime()
            val report = playback
            if (report != null) {
                val duration = (report.durationMs ?: 0L) / 1000.0
                var position = report.positionMs / 1000.0
                if (report.phase == PlayPhase.PLAYING) {
                    val speed = if (current.fast) current.holdSpeed / 10.0 else current.speed
                    position += (now - engine.playbackAt) / 1000.0 * speed
                }
                clock.duration = duration
                clock.position = if (duration > 0) position.coerceAtMost(duration) else position
            }
            val stay = maxOf(1L, current.barStay) * 1000
            if (bars && !speedMenu && dragging == null && current.matchOpen.not() && playing && now - lastInput > stay) bars = false
        }
    }
    // 提示块：手指松开以后一会儿就消失。
    LaunchedEffect(osd) {
        val shown = osd
        if (shown != null && !shown.sticky) {
            delay(700)
            osd = null
        }
    }
    BackHandler(enabled = panel != null) {
        panel = panel?.parent
    }
    BackHandler(enabled = state.matchOpen) { send(Command.CloseMatch) }

    Box(Modifier.fillMaxSize().background(Color.Black)) {
        VideoSurface(Modifier.fillMaxSize())
        Gestures(
            panelOpen = panel != null,
            onTap = {
                touch()
                if (panel != null) panel = null else bars = !bars
            },
            onDoubleTap = { forward ->
                touch()
                when (forward) {
                    null -> send(Command.TogglePlay)
                    else -> {
                        send(Command.SeekSteps(if (forward) 1 else -1))
                        osd = Osd.Step(forward, current.seekStep)
                    }
                }
            },
            onHold = { send(Command.SetFast(it)) },
            clock = clock,
            host = host,
            onOsd = { osd = it },
            onSeek = { target ->
                if (clock.duration > 0) send(Command.Seek(target / clock.duration))
            },
        )

        AnimatedVisibility(bars && panel == null, Modifier.fillMaxSize(), enter = fadeIn(), exit = fadeOut()) {
            Box(Modifier.fillMaxSize()) {
                TopBar(state) { host.close() }
                BottomBar(
                    state = state,
                    clock = clock,
                    playing = playing,
                    dragging = dragging,
                    onDrag = { fraction ->
                        touch()
                        dragging = fraction
                    },
                    onDragEnd = {
                        dragging?.let { send(Command.Seek(it.toDouble())) }
                        dragging = null
                        touch()
                    },
                    speedMenu = speedMenu,
                    onSpeedMenu = {
                        touch()
                        speedMenu = it
                    },
                    onPanel = { panel = PanelPage.Danmaku },
                    send = { touch(); send(it) },
                )
            }
        }
        if (state.skipShown) SkipButton(state, Modifier.align(Alignment.BottomStart)) { send(Command.SkipPart) }
        if (state.nextShown) NextCard(state, Modifier.align(Alignment.BottomEnd)) { send(Command.PlayNext) }
        osd?.let { OsdView(it, clock) }
        if (state.fast) HoldToast(state)

        AnimatedVisibility(
            panel != null,
            Modifier.align(Alignment.CenterEnd).fillMaxHeight(),
            enter = slideInHorizontally { it } + fadeIn(),
            exit = slideOutHorizontally { it } + fadeOut(),
        ) {
            // 收起的动画里还画着刚才那一页。
            val last = remember { mutableStateOf(PanelPage.Danmaku) }
            panel?.let { last.value = it }
            Panel(state, last.value, { panel = it }, send, host)
        }
        if (state.matchOpen) MatchDialog(state, send)
    }
}

/** 画面上的手势层：单击、双击（左中右三块）、长按、左右滑动跳转、右边上下滑音量、左边上下滑亮度。 */
@Composable
private fun Gestures(
    panelOpen: Boolean,
    onTap: () -> Unit,
    onDoubleTap: (forward: Boolean?) -> Unit,
    onHold: (Boolean) -> Unit,
    clock: Clock,
    host: PlayerHost,
    onOsd: (Osd) -> Unit,
    onSeek: (Double) -> Unit,
) {
    val tap by rememberUpdatedState(onTap)
    val double by rememberUpdatedState(onDoubleTap)
    val hold by rememberUpdatedState(onHold)
    val osd by rememberUpdatedState(onOsd)
    val seek by rememberUpdatedState(onSeek)
    val panel by rememberUpdatedState(panelOpen)
    Box(
        Modifier
            .fillMaxSize()
            .pointerInput(Unit) {
                var holding = false
                detectTapGestures(
                    onTap = { tap() },
                    onDoubleTap = { offset ->
                        if (panel) return@detectTapGestures
                        val third = offset.x / size.width
                        double(
                            when {
                                third < 1 / 3f -> false
                                third > 2 / 3f -> true
                                else -> null
                            },
                        )
                    },
                    onLongPress = {
                        if (!panel) {
                            holding = true
                            hold(true)
                        }
                    },
                    onPress = {
                        tryAwaitRelease()
                        if (holding) {
                            holding = false
                            hold(false)
                        }
                    },
                )
            }
            .pointerInput(Unit) {
                // 0 还没定，1 跳转，2 音量，3 亮度。
                var mode = 0
                var right = false
                var start = 0.0
                var moved = 0f
                var level = 0f
                var shown: Osd? = null
                fun finish() {
                    if (mode == 1) (shown as? Osd.Seek)?.let { seek(it.target) }
                    shown = when (val last = shown) {
                        is Osd.Seek -> last.copy(sticky = false)
                        is Osd.Volume -> last.copy(sticky = false)
                        is Osd.Brightness -> last.copy(sticky = false)
                        else -> last
                    }
                    shown?.let { osd(it) }
                    mode = 0
                }
                detectDragGestures(
                    onDragStart = { offset ->
                        mode = 0
                        right = offset.x > size.width / 2
                        moved = 0f
                    },
                    onDragEnd = { finish() },
                    onDragCancel = { finish() },
                ) { change, drag ->
                    if (panel) return@detectDragGestures
                    change.consume()
                    if (mode == 0) {
                        mode = when {
                            abs(drag.x) > abs(drag.y) -> 1
                            right -> 2
                            else -> 3
                        }
                        start = clock.position
                        level = if (mode == 2) host.volume else host.brightness
                    }
                    when (mode) {
                        1 -> {
                            moved += drag.x
                            val duration = clock.duration
                            val target = (start + moved / size.width * SEEK_SPAN).let { if (duration > 0) it.coerceIn(0.0, duration) else maxOf(0.0, it) }
                            shown = Osd.Seek(target, target - start)
                        }
                        2 -> {
                            level = (level - drag.y / (size.height * .8f)).coerceIn(0f, 1f)
                            host.volume = level
                            shown = Osd.Volume(level)
                        }
                        else -> {
                            level = (level - drag.y / (size.height * .8f)).coerceIn(0f, 1f)
                            host.brightness = level
                            shown = Osd.Brightness(level)
                        }
                    }
                    shown?.let { osd(it) }
                }
            },
    )
}

/** 上栏：返回，番名和“第7话 集名”。往下渐隐的暗角。 */
@Composable
private fun BoxScope.TopBar(state: State, onBack: () -> Unit) {
    val density = LocalDensity.current
    val shade = with(density) { Shadow(Color(0x66000000), Offset(0f, 1.dp.toPx()), 4.dp.toPx()) }
    Box(
        Modifier
            .align(Alignment.TopCenter)
            .fillMaxWidth()
            .height(96.dp)
            .background(Brush.verticalGradient(listOf(Color(0x8C000000), Color.Transparent))),
    ) {
        Box(
            Modifier
                .padding(start = 30.dp, top = 10.dp)
                .size(38.dp)
                .clip(CircleShape)
                .clickable(interactionSource = null, indication = null, role = Role.Button, onClick = onBack),
            contentAlignment = Alignment.Center,
        ) {
            Icon(NkIcons.ArrowLeft, 18.dp, Color.White)
        }
        Column(Modifier.padding(start = 76.dp, top = 14.dp, end = 40.dp)) {
            Txt(state.playTitle, 15.sp, weight = Weight.Bold, color = Color.White, maxLines = 1, shadow = shade)
            if (state.playSubtitle.isNotEmpty()) {
                Txt(state.playSubtitle, 12.sp, Modifier.padding(top = 1.dp), color = Color(0xD9FFFFFF), maxLines = 1, shadow = shade)
            }
        }
    }
}

/** 下栏：进度条（章节分段、弹幕热度），上一话、播放 / 暂停、下一话、时间，弹幕开关、倍速、面板。 */
@Composable
private fun BoxScope.BottomBar(
    state: State,
    clock: Clock,
    playing: Boolean,
    dragging: Float?,
    onDrag: (Float) -> Unit,
    onDragEnd: () -> Unit,
    speedMenu: Boolean,
    onSpeedMenu: (Boolean) -> Unit,
    onPanel: () -> Unit,
    send: (Command) -> Unit,
) {
    Box(
        Modifier
            .align(Alignment.BottomCenter)
            .fillMaxWidth()
            .height(116.dp)
            .background(Brush.verticalGradient(listOf(Color.Transparent, Color(0x9E000000)))),
    ) {
        val fraction = dragging ?: if (clock.duration > 0) (clock.position / clock.duration).toFloat() else 0f
        Progress(
            fraction,
            state.chapters,
            state.heat,
            onDrag,
            onDragEnd,
            Modifier.align(Alignment.BottomStart).padding(start = 40.dp, end = 40.dp, bottom = 52.dp).fillMaxWidth().height(30.dp),
        )
        Row(
            Modifier.align(Alignment.BottomStart).padding(start = 34.dp, end = 34.dp, bottom = 10.dp).fillMaxWidth().height(40.dp),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            BarButton(NkIcons.Previous, enabled = state.hasPrevious) { send(Command.PlayPrevious) }
            BarButton(if (playing) NkIcons.Pause else NkIcons.Play) { send(Command.TogglePlay) }
            BarButton(NkIcons.Next, enabled = state.hasNext) { send(Command.PlayNext) }
            val shown = if (dragging != null) dragging * clock.duration else clock.position
            val hours = clock.duration >= 3600
            Row(Modifier.padding(start = 8.dp)) {
                Txt(clockText(shown, hours), 13.5.sp, color = Color.White, maxLines = 1)
                Txt(" / ${clockText(clock.duration, hours)}", 13.5.sp, color = Color(0xB3FFFFFF), maxLines = 1)
            }
            Spacer(Modifier.weight(1f))
            DanmakuToggle(state.danmakuVisible) { send(Command.ToggleDanmaku) }
            Box {
                Txt(
                    state.speedText,
                    14.sp,
                    Modifier
                        .clickable(interactionSource = null, indication = null, role = Role.Button) { onSpeedMenu(true) }
                        .padding(horizontal = 10.dp, vertical = 10.dp),
                    weight = Weight.Bold,
                    color = Color.White,
                )
                NkMenu(speedMenu, { onSpeedMenu(false) }) {
                    for (speed in SPEEDS) {
                        MenuItem(
                            speedLabel(speed),
                            { onSpeedMenu(false); send(Command.SetSpeed(speed)) },
                            checked = abs(speed - state.speed) < 1e-6,
                            compact = true,
                        )
                    }
                }
            }
            BarButton(NkIcons.Options, onClick = onPanel)
        }
    }
}

/** “1.25×”“2.0×”：整数和一位小数都写一位，两位的照写。 */
private fun speedLabel(speed: Double): String =
    if (abs(speed * 10 - Math.round(speed * 10)) < 1e-6) "%.1f×".format(speed) else "%.2f×".format(speed)

/** 时间：“7:00”，一小时以上“1:07:00”。 */
fun clockText(seconds: Double, hours: Boolean): String {
    val total = maxOf(0.0, seconds).toLong()
    val h = total / 3600
    val m = total % 3600 / 60
    val s = total % 60
    return if (hours) "%d:%02d:%02d".format(h, m, s) else "%d:%02d".format(h * 60 + m, s)
}

/** 下栏的图标按钮：40×40，图标 17 白色；不能点时变淡。 */
@Composable
private fun BarButton(icon: androidx.compose.ui.graphics.vector.ImageVector, enabled: Boolean = true, onClick: () -> Unit) {
    Box(
        Modifier
            .size(40.dp)
            .alpha(if (enabled) 1f else .4f)
            .clip(CircleShape)
            .clickable(interactionSource = null, indication = null, enabled = enabled, role = Role.Button, onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        Icon(icon, 17.dp, Color.White)
    }
}

/** 弹幕开关：带框的“弹”字和一个小开关。 */
@Composable
private fun DanmakuToggle(on: Boolean, onClick: () -> Unit) {
    Row(
        Modifier
            .padding(end = 6.dp)
            .clickable(interactionSource = null, indication = null, role = Role.Switch, onClick = onClick),
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(
            Modifier
                .border(1.5.dp, Color.White, RoundedCornerShape(4.dp))
                .padding(horizontal = 3.dp),
        ) {
            Txt("弹", 12.sp, weight = Weight.Bold, color = Color.White, lineHeight = 17.sp)
        }
        Box(
            Modifier
                .size(36.dp, 20.dp)
                .clip(CircleShape)
                .then(if (on) Modifier.background(PLAYER_BLUE) else Modifier.border(1.5.dp, Color(0xCCFFFFFF), CircleShape)),
        ) {
            Box(
                Modifier
                    .align(if (on) Alignment.CenterEnd else Alignment.CenterStart)
                    .padding(horizontal = 3.dp)
                    .size(14.dp)
                    .clip(CircleShape)
                    .background(Color.White),
            )
        }
    }
}

/**
 * 进度条：4 高的轨道按章节分成几段（段间隔 3），播过的部分是亮蓝；上面一层淡淡的弹幕热度；14 的白圆钮。
 * 点一下跳到那里，拖动时只在界面上走，松手才跳。
 */
@Composable
private fun Progress(
    fraction: Float,
    chapters: List<Double>,
    heat: List<Double>,
    onDrag: (Float) -> Unit,
    onDragEnd: () -> Unit,
    modifier: Modifier,
) {
    val drag by rememberUpdatedState(onDrag)
    val end by rememberUpdatedState(onDragEnd)
    Canvas(
        modifier
            .pointerInput(Unit) {
                detectTapGestures { offset ->
                    drag((offset.x / size.width).coerceIn(0f, 1f))
                    end()
                }
            }
            .pointerInput(Unit) {
                detectHorizontalDragGestures(
                    onDragStart = { offset -> drag((offset.x / size.width).coerceIn(0f, 1f)) },
                    onDragEnd = { end() },
                    onDragCancel = { end() },
                ) { change, _ ->
                    change.consume()
                    drag((change.position.x / size.width).coerceIn(0f, 1f))
                }
            },
    ) {
        val track = 4.dp.toPx()
        val bottom = size.height
        // 弹幕热度：轨道上面 28 高的一片淡白。
        if (heat.size > 1) {
            val most = heat.max().takeIf { it > 0 } ?: 1.0
            val top = bottom - 2.dp.toPx() - 28.dp.toPx()
            val path = Path().apply {
                moveTo(0f, bottom - 2.dp.toPx())
                heat.forEachIndexed { index, value ->
                    val x = index.toFloat() / (heat.size - 1) * size.width
                    val y = top + (28.dp.toPx() - (value / most).toFloat() * 24.dp.toPx())
                    lineTo(x, y)
                }
                lineTo(size.width, bottom - 2.dp.toPx())
                close()
            }
            drawPath(path, Color(0x38FFFFFF))
        }
        // 轨道：按章节分段。
        val gap = 3.dp.toPx()
        val bounds = listOf(0.0) + chapters.filter { it > 0 && it < 1 } + listOf(1.0)
        for ((a, b) in bounds.zipWithNext()) {
            val left = (a * size.width).toFloat() + if (a > 0) gap / 2 else 0f
            val right = (b * size.width).toFloat() - if (b < 1) gap / 2 else 0f
            if (right <= left) continue
            val radius = CornerRadius(1.dp.toPx())
            drawRoundRect(Color(0x61FFFFFF), Offset(left, bottom - track), Size(right - left, track), radius)
            val filled = (fraction * size.width).coerceIn(left, right)
            if (filled > left) drawRoundRect(PLAYER_BLUE, Offset(left, bottom - track), Size(filled - left, track), radius)
        }
        // 圆钮：中心在轨道中线上，带一点投影。
        val center = Offset(fraction.coerceIn(0f, 1f) * size.width, bottom - track / 2)
        drawCircle(Color(0x40000000), 8.dp.toPx(), center + Offset(0f, 1.dp.toPx()))
        drawCircle(Color.White, 7.dp.toPx(), center)
    }
}

/** 片头片尾的“跳过”：深色半透明胶囊，在下栏上面。 */
@Composable
private fun SkipButton(state: State, modifier: Modifier, onClick: () -> Unit) {
    Row(
        modifier
            .padding(start = 40.dp, bottom = 112.dp)
            .height(40.dp)
            .clip(CircleShape)
            .background(Color(0x9E1E1E1E))
            .border(1.dp, Color(0x1FFFFFFF), CircleShape)
            .clickable(interactionSource = null, indication = null, role = Role.Button, onClick = onClick)
            .padding(horizontal = 18.dp),
        horizontalArrangement = Arrangement.spacedBy(10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(NkIcons.Next, 14.dp, Color.White)
        Txt(if (state.skipOutro) "跳过片尾" else "跳过片头", 14.sp, weight = Weight.Semibold, color = Color.White)
    }
}

/** 下一话倒计时：一行浅色小胶囊，“8 秒后播放 第8话 决赛之夜”，右边“马上播放”。 */
@Composable
private fun NextCard(state: State, modifier: Modifier, onNow: () -> Unit) {
    val shape = CircleShape
    Row(
        modifier
            .padding(end = 40.dp, bottom = 112.dp)
            .height(40.dp)
            .softShadow(shape, Color(0x40000000), y = 8.dp, blur = 24.dp)
            .clip(shape)
            .background(Color(0xB3F3F3F3))
            .border(1.dp, Color(0x80FFFFFF), shape)
            .padding(start = 16.dp, end = 5.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Txt("${state.nextLeft} 秒后播放", 13.5.sp, color = Color(0xFF424245), maxLines = 1)
            Txt(state.nextCode, 13.5.sp, Modifier.padding(horizontal = 4.dp), weight = Weight.Bold, color = Color(0xFF1D1D1F), maxLines = 1)
            if (state.nextTitle.isNotEmpty()) Txt(state.nextTitle, 13.5.sp, color = Color(0xFF424245), maxLines = 1)
        }
        Box(
            Modifier
                .height(30.dp)
                .clip(CircleShape)
                .background(Color(0xFF005FB8))
                .clickable(interactionSource = null, indication = null, role = Role.Button, onClick = onNow)
                .padding(horizontal = 14.dp),
            contentAlignment = Alignment.Center,
        ) {
            Txt("马上播放", 13.sp, weight = Weight.Semibold, color = Color.White)
        }
    }
}

/** 提示块的底：浅色半透明，一圈亮边和投影。 */
@Composable
private fun Modifier.osd(shape: androidx.compose.ui.graphics.Shape): Modifier =
    softShadow(shape, Color(0x40000000), y = 8.dp, blur = 24.dp)
        .clip(shape)
        .background(Color(0xADF3F3F3))
        .border(1.dp, Color(0x80FFFFFF), shape)

@Composable
private fun BoxScope.OsdView(osd: Osd, clock: Clock) {
    when (osd) {
        is Osd.Seek -> {
            // 跳到哪、一共多长，下面一行跳了多少。
            val hours = clock.duration >= 3600
            Column(
                Modifier.align(Alignment.Center).width(200.dp).osd(RoundedCornerShape(16.dp)).padding(vertical = 14.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
            ) {
                Row(verticalAlignment = Alignment.Bottom) {
                    Txt(clockText(osd.target, hours), 26.sp, weight = Weight.Bold, color = Color(0xFF1D1D1F))
                    Txt(" / ${clockText(clock.duration, hours)}", 15.sp, Modifier.padding(bottom = 3.dp), weight = Weight.Medium, color = Color(0xFF666666))
                }
                val sign = if (osd.delta < 0) "−" else "+"
                Txt(sign + clockText(abs(osd.delta), false), 13.sp, Modifier.padding(top = 2.dp), weight = Weight.Semibold, color = Color(0xFF005FB8))
            }
        }
        is Osd.Volume -> Level(osd.level, NkIcons.Speaker2, Modifier.align(Alignment.CenterEnd).padding(end = 56.dp))
        is Osd.Brightness -> Level(osd.level, NkIcons.BrightnessHigh, Modifier.align(Alignment.CenterStart).padding(start = 56.dp))
        is Osd.Step -> Row(
            Modifier
                .align(if (osd.forward) Alignment.CenterEnd else Alignment.CenterStart)
                .padding(start = 64.dp, end = 64.dp)
                .height(52.dp)
                .osd(CircleShape)
                .padding(horizontal = 20.dp),
            horizontalArrangement = Arrangement.spacedBy(10.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Icon(if (osd.forward) NkIcons.FastForward else NkIcons.Rewind, 16.dp, Color(0xFF1D1D1F))
            Txt("${osd.seconds} 秒", 15.sp, weight = Weight.Bold, color = Color(0xFF1D1D1F))
        }
    }
}

/** 音量、亮度：竖的胶囊，从下往上填白，底下一个图标。 */
@Composable
private fun Level(level: Float, icon: androidx.compose.ui.graphics.vector.ImageVector, modifier: Modifier) {
    Box(modifier.size(48.dp, 176.dp).osd(RoundedCornerShape(24.dp))) {
        Box(
            Modifier
                .align(Alignment.BottomCenter)
                .fillMaxWidth()
                .fillMaxHeight(level.coerceIn(0f, 1f))
                .background(Color(0xF2FFFFFF)),
        )
        Icon(icon, 17.dp, Color(0xFF1D1D1F), Modifier.align(Alignment.BottomCenter).padding(bottom = 14.dp))
    }
}

/** 长按倍速：顶上正中“⏩ 2.0×”。 */
@Composable
private fun BoxScope.HoldToast(state: State) {
    Row(
        Modifier
            .align(Alignment.TopCenter)
            .padding(top = 22.dp)
            .height(36.dp)
            .osd(CircleShape)
            .padding(horizontal = 16.dp),
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(NkIcons.FastForward, 14.dp, Color(0xFF1D1D1F))
        Txt(state.holdChoice.label(LANG), 14.sp, weight = Weight.Bold, color = Color(0xFF1D1D1F))
    }
}

/** 面板、对话框里用的几个尺寸。 */
internal val PANEL_WIDTH: Dp = 376.dp
