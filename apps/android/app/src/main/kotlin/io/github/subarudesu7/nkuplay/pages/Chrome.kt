package io.github.subarudesu7.nkuplay.pages

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.subarudesu7.nkuplay.ui.Icon
import io.github.subarudesu7.nkuplay.ui.Nk
import io.github.subarudesu7.nkuplay.ui.NkIcons
import io.github.subarudesu7.nkuplay.ui.Picture
import io.github.subarudesu7.nkuplay.ui.SegmentStyle
import io.github.subarudesu7.nkuplay.ui.Segment
import io.github.subarudesu7.nkuplay.ui.Segmented
import io.github.subarudesu7.nkuplay.ui.Txt
import io.github.subarudesu7.nkuplay.ui.Weight
import io.github.subarudesu7.nkuplay.ui.glass
import uniffi.nkuplay_protocol.AccountPhase
import uniffi.nkuplay_protocol.FontColor
import uniffi.nkuplay_protocol.Page
import uniffi.nkuplay_protocol.State

/**
 * 直接压在页面底（白底或背景图）上的字用的颜色：设置里的“字体颜色”。黑字垫一圈淡白光，白字垫深色阴影；
 * 默认跟着主题，有背景图时也垫光或阴影（效果图 home-bg）。玻璃胶囊里的字不归它管。
 */
@Immutable
data class Ink(val main: Color, val sub: Color, val icon: Color, val shadow: Shadow?)

val LocalInk = staticCompositionLocalOf { Ink(Color.Black, Color.Gray, Color.DarkGray, null) }

@Composable
fun inkFor(color: FontColor, hasBackground: Boolean): Ink {
    val colors = Nk.colors
    val density = LocalDensity.current
    val glow = with(density) { Shadow(Color.White.copy(alpha = .95f), Offset.Zero, 6.dp.toPx()) }
    val shade = with(density) { Shadow(Color.Black.copy(alpha = .55f), Offset(0f, 1.dp.toPx()), 6.dp.toPx()) }
    val black = Ink(Color(0xFF1D1D1F), Color(0xFF424245), Color(0xFF424245), glow)
    val white = Ink(Color.White, Color.White.copy(alpha = .8f), Color.White, shade)
    return when (color) {
        FontColor.BLACK -> black
        FontColor.WHITE -> white
        FontColor.AUTO -> when {
            !hasBackground -> Ink(colors.text, colors.text2, colors.text3, null)
            colors.dark -> white
            else -> black
        }
    }
}

/** 状态栏的高度：页面的东西从它下面开始排（效果图里是 36）。 */
@Composable
fun statusTop(): Dp = WindowInsets.statusBars.asPaddingValues().calculateTopPadding()

/** 顶栏：Nkuplay、登录（登录后是头像和昵称）、设置。浮在页面上，不随内容滚。 */
@Composable
fun TopBar(state: State, onAccount: () -> Unit, onSettings: () -> Unit, modifier: Modifier = Modifier) {
    val ink = LocalInk.current
    Row(
        modifier
            .fillMaxWidth()
            .padding(top = statusTop())
            .height(56.dp)
            .padding(start = 20.dp, end = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Txt("Nkuplay", 21.sp, weight = Weight.Bold, color = ink.main, letterSpacing = (-.2).sp, shadow = ink.shadow)
        Spacer(Modifier.weight(1f))
        AccountPill(state, onAccount)
        Box(
            Modifier
                .size(44.dp)
                .clip(CircleShape)
                .clickable(interactionSource = null, indication = null, role = Role.Button, onClick = onSettings),
            contentAlignment = Alignment.Center,
        ) {
            Icon(NkIcons.Settings, 18.dp, ink.icon)
        }
    }
}

/** 顶栏的账号胶囊：没登录是“登录”，登录后是头像和昵称。 */
@Composable
private fun AccountPill(state: State, onClick: () -> Unit) {
    val colors = Nk.colors
    val signed = state.accountPhase == AccountPhase.SIGNED_IN
    Row(
        Modifier
            .height(34.dp)
            .glass(CircleShape)
            .clickable(interactionSource = null, indication = null, role = Role.Button, onClick = onClick)
            .padding(start = if (signed) 7.dp else 12.dp, end = 14.dp),
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (signed) {
            Avatar(state, 22.dp)
            Txt(state.accountName, 14.sp, maxLines = 1)
        } else {
            Icon(NkIcons.Person, 14.dp, colors.text)
            Txt("登录", 14.sp, maxLines = 1)
        }
    }
}

/** 头像：Bangumi 的头像图，没有时是蓝色渐变底上的人形。 */
@Composable
fun Avatar(state: State, size: Dp) {
    Box(
        Modifier
            .size(size)
            .clip(CircleShape)
            .background(Brush.linearGradient(listOf(Color(0xFF7EA6F0), Color(0xFF4A74C9)))),
        contentAlignment = Alignment.Center,
    ) {
        Icon(NkIcons.Person, size * .55f, Color.White)
        if (state.accountHasAvatar) Picture(state.accountAvatar, Modifier.size(size))
    }
}

/**
 * 内容滚到状态栏和顶栏下面时，顶上一截渐隐成页面底色（效果图的 `.tf`：106 高，上面 64% 是实色）。
 * 用了背景图时不画（盖一块底色反而难看）。
 */
@Composable
fun BoxScope.TopFade(visible: Boolean) {
    val background = Nk.colors.background
    AnimatedVisibility(visible, Modifier.align(Alignment.TopCenter), enter = fadeIn(), exit = fadeOut()) {
        Box(
            Modifier
                .fillMaxWidth()
                .height(statusTop() + 70.dp)
                .background(
                    Brush.verticalGradient(0f to background, .64f to background, 1f to background.copy(alpha = 0f)),
                ),
        )
    }
}

/** 底部的页面胶囊：设置里开着的那几页。 */
@Composable
fun PageNav(pages: List<Page>, current: Page, onSelect: (Page) -> Unit, modifier: Modifier = Modifier) {
    Segmented(
        items = pages.map { Segment(it.label(LANG)) },
        selected = pages.indexOf(current),
        onSelect = { onSelect(pages[it]) },
        modifier = modifier,
        style = SegmentStyle.Nav,
    )
}

/** 玻璃的圆钮：返回（40）、媒体库的 ⋯ 和“已隐藏”（36）。 */
@Composable
fun GlassCircle(icon: ImageVector, size: Dp, iconSize: Dp, onClick: () -> Unit, modifier: Modifier = Modifier, tint: Color? = null) {
    val colors = Nk.colors
    Box(
        modifier
            .size(size)
            .then(if (tint != null) Modifier.glass(CircleShape, tint = tint) else Modifier.glass(CircleShape))
            .clickable(interactionSource = null, indication = null, role = Role.Button, onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        Icon(icon, iconSize, colors.text)
    }
}

/**
 * 设置、账号、选文件夹这些页的页头：玻璃圆钮返回、标题；右边可以有“恢复默认”。
 * 从状态栏下面开始，60 高。
 */
@Composable
fun PageHeader(title: String, onBack: () -> Unit, modifier: Modifier = Modifier, onReset: (() -> Unit)? = null) {
    val colors = Nk.colors
    Row(
        modifier
            .fillMaxWidth()
            .padding(top = statusTop())
            .height(60.dp)
            .padding(horizontal = 12.dp),
        horizontalArrangement = Arrangement.spacedBy(10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        GlassCircle(NkIcons.ArrowLeft, 40.dp, 16.dp, onBack)
        Txt(title, 20.sp, weight = Weight.Bold, maxLines = 1)
        Spacer(Modifier.weight(1f))
        if (onReset != null) {
            Row(
                Modifier
                    .clip(CircleShape)
                    .clickable(interactionSource = null, indication = null, role = Role.Button, onClick = onReset)
                    .padding(horizontal = 10.dp, vertical = 6.dp),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(NkIcons.ArrowCounterclockwise, 13.dp, colors.accent)
                Txt("恢复默认", 14.sp, color = colors.accent)
            }
        }
    }
}

/** 转圈：淡强调色的底圈，上面一段强调色在转。 */
@Composable
fun Spinner(size: Dp, modifier: Modifier = Modifier) {
    val colors = Nk.colors
    val turn by rememberInfiniteTransition(label = "spinner").animateFloat(
        0f,
        360f,
        infiniteRepeatable(tween(900, easing = LinearEasing), RepeatMode.Restart),
        label = "turn",
    )
    Canvas(modifier.size(size).rotate(turn)) {
        val stroke = 3.dp.toPx()
        val inset = stroke / 2
        val arcSize = androidx.compose.ui.geometry.Size(this.size.width - stroke, this.size.height - stroke)
        drawArc(colors.accentSoft, 0f, 360f, false, Offset(inset, inset), arcSize, style = Stroke(stroke))
        drawArc(colors.accent, -90f, 90f, false, Offset(inset, inset), arcSize, style = Stroke(stroke, cap = StrokeCap.Round))
    }
}

/** 一条细进度：槽和填充，[fraction] 是 0 到 1。 */
@Composable
fun ThinBar(fraction: Float, track: Color, fill: Color, modifier: Modifier = Modifier, height: Dp = 3.dp) {
    Box(modifier.height(height).clip(CircleShape).background(track)) {
        Box(
            Modifier
                .fillMaxWidth(fraction.coerceIn(0f, 1f))
                .height(height)
                .background(fill),
        )
    }
}

/** 往右偏的小空隙（Row 里两个东西之间用）。 */
@Composable
fun Gap(width: Dp) = Spacer(Modifier.width(width))

/** 把 [content] 往上提 [y]（负数往上）：效果图里几处 `margin:-5px` 这样的微调。 */
fun Modifier.nudge(x: Dp = 0.dp, y: Dp = 0.dp): Modifier = offset(x, y)
