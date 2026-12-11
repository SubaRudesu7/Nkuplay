package io.github.subarudesu7.nkuplay.ui

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.MutableTransitionState
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.TransformOrigin
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalDensity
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

/** 弹出窗口四周留给投影的边（菜单的投影往下 10、模糊 30）。 */
private val SHADOW_ROOM = 28.dp
/** 菜单和按钮之间的空隙。 */
private val GAP = 6.dp

/**
 * 弹出菜单：浅色（深色主题时深灰）、贴着内容大小，从按钮下面弹出、和按钮右对齐（[alignEnd] 为假时左对齐）；
 * 下面放不下就弹在按钮上面。放在按钮所在的那个布局里（和按钮同一个父级）。
 */
@Composable
fun NkMenu(
    expanded: Boolean,
    onDismiss: () -> Unit,
    modifier: Modifier = Modifier,
    alignEnd: Boolean = true,
    content: @Composable ColumnScope.() -> Unit,
) {
    val visible = remember { MutableTransitionState(false) }
    visible.targetState = expanded
    if (!visible.currentState && !visible.targetState) return
    val density = LocalDensity.current
    val room = with(density) { SHADOW_ROOM.roundToPx() }
    val gap = with(density) { GAP.roundToPx() }
    val position = remember(alignEnd, room, gap) { MenuPosition(alignEnd, room, gap) }
    val colors = Nk.colors
    val shape = RoundedCornerShape(12.dp)
    Popup(popupPositionProvider = position, onDismissRequest = onDismiss, properties = PopupProperties(focusable = true)) {
        AnimatedVisibility(
            visibleState = visible,
            enter = fadeIn() + scaleIn(initialScale = .96f, transformOrigin = TransformOrigin(if (alignEnd) 1f else 0f, 0f)),
            exit = fadeOut(),
        ) {
            Box(Modifier.padding(SHADOW_ROOM)) {
                Column(
                    modifier
                        .width(IntrinsicSize.Max)
                        .softShadow(shape, Color(0x2E000000), y = 10.dp, blur = 30.dp)
                        .clip(shape)
                        .background(colors.menu)
                        .border(1.dp, colors.menuLine, shape)
                        .padding(6.dp),
                    content = content,
                )
            }
        }
    }
}

/** 菜单放在按钮下面（放不下放上面），左右按对齐方式，不超出窗口。弹出窗口四周多出 [room] 给投影。 */
private class MenuPosition(val alignEnd: Boolean, val room: Int, val gap: Int) : PopupPositionProvider {
    override fun calculatePosition(
        anchorBounds: IntRect,
        windowSize: IntSize,
        layoutDirection: LayoutDirection,
        popupContentSize: IntSize,
    ): IntOffset {
        val x = if (alignEnd) anchorBounds.right - popupContentSize.width + room else anchorBounds.left - room
        val below = anchorBounds.bottom + gap - room
        val above = anchorBounds.top - gap - popupContentSize.height + room
        val y = if (below + popupContentSize.height - room <= windowSize.height || above < -room) below else above
        return IntOffset(
            x.coerceIn(-room, (windowSize.width - popupContentSize.width + room).coerceAtLeast(-room)),
            y,
        )
    }
}

/**
 * 菜单里的一项：44 高，可选的图标在左，[checked] 时右边一个强调色的勾。
 * [compact] 是紧凑的一档（38 高、14.5 号字，播放页的倍速菜单）。
 */
@Composable
fun MenuItem(
    text: String,
    onClick: () -> Unit,
    icon: ImageVector? = null,
    checked: Boolean = false,
    enabled: Boolean = true,
    compact: Boolean = false,
) {
    val colors = Nk.colors
    Row(
        Modifier
            .fillMaxWidth()
            .height(if (compact) 38.dp else 44.dp)
            .pressable(RoundedCornerShape(8.dp), enabled, onClick)
            .padding(horizontal = if (compact) 14.dp else 12.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (icon != null) Icon(icon, 18.dp, colors.text3)
        Txt(text, if (compact) 14.5.sp else 15.sp, color = if (enabled) colors.text else colors.text2, maxLines = 1)
        Spacer(Modifier.weight(1f))
        if (checked) Icon(NkIcons.Checkmark, 16.dp, colors.accent, Modifier.padding(start = 6.dp))
    }
}

/** 菜单里一组的小标题。 */
@Composable
fun MenuHeader(text: String) {
    Txt(text, 12.5.sp, Modifier.padding(start = 12.dp, end = 12.dp, top = 8.dp, bottom = 4.dp), color = Nk.colors.text2)
}

/** 菜单里两组之间的细线。 */
@Composable
fun MenuDivider(inset: Dp = 6.dp) {
    Box(
        Modifier
            .fillMaxWidth()
            .padding(horizontal = inset, vertical = 4.dp)
            .height(1.dp)
            .background(Nk.colors.line),
    )
}
