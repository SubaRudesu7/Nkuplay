package io.github.subarudesu7.nkuplay.ui

import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.MutableTransitionState
import androidx.compose.animation.core.animate
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutVertically
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.Orientation
import androidx.compose.foundation.gestures.draggable
import androidx.compose.foundation.gestures.rememberDraggableState
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import kotlin.math.roundToInt

/** 弹出层后面的暗处。 */
private val VEIL = Color(0x52000000)
/** 往下拖过这么多就关掉。 */
private val DISMISS_DRAG = 120.dp
/** 往下甩得够快也关掉（像素 / 秒）。 */
private const val DISMISS_VELOCITY = 1500f

/**
 * 底部弹出层：替代 Windows 的小窗口和对话框（选择版本、资料）。背后盖一层暗色，弹出层是玻璃
 * （模糊页面）、上面两个角圆 26，顶上一条拖动条。点暗处、按返回、往下拖都会关掉。
 * 放在 [GlassPage] 的浮层里。
 * [top] 不为空时弹出层从离屏幕顶 [top] 处一直铺到底（资料那样内容多、自己滚动的），底下不留空，
 * 内容自己让出导航栏。
 */
@Composable
fun BoxScope.BottomSheet(
    visible: Boolean,
    onDismiss: () -> Unit,
    top: Dp? = null,
    content: @Composable ColumnScope.() -> Unit,
) {
    // 暗处和弹出层各一个过渡状态（一个状态只能给一个动画用）。
    val veil = remember { MutableTransitionState(false) }
    val shown = remember { MutableTransitionState(false) }
    veil.targetState = visible
    shown.targetState = visible
    if (!visible && !veil.currentState && !shown.currentState) return
    BackHandler(enabled = visible, onBack = onDismiss)
    val colors = Nk.colors
    val density = LocalDensity.current
    var drag by remember { mutableFloatStateOf(0f) }
    LaunchedEffect(visible) { if (visible) drag = 0f }
    AnimatedVisibility(veil, Modifier.matchParentSize(), enter = fadeIn(), exit = fadeOut()) {
        Box(
            Modifier
                .fillMaxSize()
                .background(VEIL)
                .clickable(interactionSource = null, indication = null, onClick = onDismiss),
        )
    }
    AnimatedVisibility(
        shown,
        Modifier.align(Alignment.BottomCenter),
        enter = slideInVertically { it },
        exit = slideOutVertically { it },
    ) {
        // 底下留 40，手势条高的手机上至少留出手势条再加 12。
        val navigation = WindowInsets.navigationBars.asPaddingValues().calculateBottomPadding()
        Column(
            Modifier
                .then(if (top != null) Modifier.padding(top = top).fillMaxHeight() else Modifier)
                .fillMaxWidth()
                .offset { IntOffset(0, drag.roundToInt()) }
                .glass(RoundedCornerShape(topStart = 26.dp, topEnd = 26.dp), tint = colors.sheet, shadow = false, behind = VEIL)
                // 吃掉点在弹出层上的点击，不让它落到暗处关掉自己。
                .clickable(interactionSource = null, indication = null) {}
                .draggable(
                    state = rememberDraggableState { delta -> drag = (drag + delta).coerceAtLeast(0f) },
                    orientation = Orientation.Vertical,
                    onDragStopped = { velocity ->
                        if (drag > with(density) { DISMISS_DRAG.toPx() } || velocity > DISMISS_VELOCITY) {
                            onDismiss()
                        } else {
                            animate(drag, 0f) { value, _ -> drag = value }
                        }
                    },
                )
                .padding(start = 20.dp, end = 20.dp, top = 10.dp, bottom = if (top != null) 0.dp else maxOf(40.dp, navigation + 12.dp)),
        ) {
            Box(
                Modifier
                    .align(Alignment.CenterHorizontally)
                    .padding(bottom = 14.dp)
                    .size(36.dp, 4.dp)
                    .clip(RoundedCornerShape(2.dp))
                    .background(colors.text2.copy(alpha = colors.text2.alpha * .5f)),
            )
            content()
        }
    }
}
