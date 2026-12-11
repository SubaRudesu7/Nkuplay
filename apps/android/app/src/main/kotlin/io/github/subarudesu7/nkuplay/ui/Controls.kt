package io.github.subarudesu7.nkuplay.ui

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.Orientation
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.gestures.draggable
import androidx.compose.foundation.gestures.rememberDraggableState
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.util.lerp

/** 按下时叠一层浅底（菜单项、列表行用）。 */
@Composable
fun Modifier.pressable(shape: Shape, enabled: Boolean = true, onClick: () -> Unit): Modifier {
    val interaction = remember { MutableInteractionSource() }
    val pressed by interaction.collectIsPressedAsState()
    val dim = Nk.colors.dim
    return clip(shape)
        .then(if (pressed) Modifier.background(dim) else Modifier)
        .clickable(interactionSource = interaction, indication = null, enabled = enabled, onClick = onClick)
}

/** 开关：开是强调色底、右边白点；关是灰圈、左边深灰点。44 × 24。 */
@Composable
fun NkSwitch(checked: Boolean, onCheckedChange: (Boolean) -> Unit, modifier: Modifier = Modifier) {
    val colors = Nk.colors
    val on by animateFloatAsState(if (checked) 1f else 0f, label = "switch")
    Box(
        modifier
            .size(44.dp, 24.dp)
            .toggleable(
                value = checked,
                interactionSource = null,
                indication = null,
                role = Role.Switch,
                onValueChange = onCheckedChange,
            )
            .drawBehind {
                val radius = CornerRadius(size.height / 2)
                // 关时的灰圈（1.5 宽，画在里面）。
                if (on < 1f) {
                    val inset = 0.75.dp.toPx()
                    drawRoundRect(
                        color = colors.text2.copy(alpha = colors.text2.alpha * (1 - on)),
                        topLeft = Offset(inset, inset),
                        size = Size(size.width - inset * 2, size.height - inset * 2),
                        cornerRadius = CornerRadius(size.height / 2 - inset),
                        style = Stroke(1.5.dp.toPx()),
                    )
                }
                drawRoundRect(color = colors.accent.copy(alpha = on), cornerRadius = radius)
                // 点：关时 14、离左边 5；开时 16、离右边 4。
                val dot = lerp(14.dp.toPx(), 16.dp.toPx(), on)
                val x = lerp(5.dp.toPx() + 7.dp.toPx(), size.width - 4.dp.toPx() - 8.dp.toPx(), on)
                drawCircle(lerp(colors.text3, colors.onAccent, on), dot / 2, Offset(x, size.height / 2))
            },
    )
}

/**
 * 滑块：4 高的灰轨道，左边一段强调色；20 的白圆钮，中间一个 10 的强调色点。
 * [value] 是 0～1；拖动时一直回调 [onValueChange]，松手时回调 [onValueChangeFinished]。
 */
@Composable
fun NkSlider(
    value: Float,
    onValueChange: (Float) -> Unit,
    modifier: Modifier = Modifier,
    onValueChangeFinished: () -> Unit = {},
) {
    val colors = Nk.colors
    val change by rememberUpdatedState(onValueChange)
    val finished by rememberUpdatedState(onValueChangeFinished)
    val current by rememberUpdatedState(value)
    var width by remember { mutableIntStateOf(0) }
    // 拖动时手指所在的位置（像素），从按下的那一点开始累加。
    var dragX by remember { mutableFloatStateOf(0f) }
    fun at(x: Float) = if (width > 0) (x / width).coerceIn(0f, 1f) else 0f
    Box(
        modifier
            .height(28.dp)
            .onSizeChanged { width = it.width }
            .pointerInput(Unit) {
                detectTapGestures { offset ->
                    change(at(offset.x))
                    finished()
                }
            }
            .draggable(
                state = rememberDraggableState { delta ->
                    dragX += delta
                    change(at(dragX))
                },
                orientation = Orientation.Horizontal,
                onDragStarted = { offset ->
                    dragX = offset.x
                    change(at(dragX))
                },
                onDragStopped = { finished() },
            )
            .drawBehind {
                val track = 4.dp.toPx()
                val top = (size.height - track) / 2
                val x = size.width * current.coerceIn(0f, 1f)
                val round = CornerRadius(track / 2)
                drawRoundRect(Color(128, 128, 128, 89), Offset(0f, top), Size(size.width, track), round)
                drawRoundRect(colors.accent, Offset(0f, top), Size(x, track), round)
                val center = Offset(x, size.height / 2)
                // 圆钮的投影和细边（效果图：0 1 4 rgba(0,0,0,.22)，0 0 0 1 rgba(0,0,0,.08)）。
                drawCircle(Color(0, 0, 0, 30), 11.5.dp.toPx(), center + Offset(0f, 1.dp.toPx()))
                drawCircle(Color(0, 0, 0, 20), 11.dp.toPx(), center)
                drawCircle(Color.White, 10.dp.toPx(), center)
                drawCircle(colors.accent, 5.dp.toPx(), center)
            },
    )
}

/** 下拉按钮：白底细边、字和一个小箭头，点了弹出 [NkMenu]。32 高。 */
@Composable
fun Dropdown(text: String, onClick: () -> Unit, modifier: Modifier = Modifier, enabled: Boolean = true) {
    val colors = Nk.colors
    val shape = RoundedCornerShape(8.dp)
    Row(
        modifier
            .height(32.dp)
            .clip(shape)
            .background(colors.surface)
            .border(1.dp, colors.menuLine, shape)
            .clickable(interactionSource = null, indication = null, enabled = enabled, onClick = onClick)
            .padding(start = 12.dp, end = 10.dp),
        horizontalArrangement = Arrangement.spacedBy(10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Txt(text, 14.sp, color = if (enabled) colors.text else colors.text2, maxLines = 1)
        Icon(NkIcons.ChevronDown, 12.dp, colors.text2)
    }
}

/** 按钮：强调色实心（主要的），或白底细边（次要的）。44 高的胶囊。 */
@Composable
fun NkButton(text: String, onClick: () -> Unit, modifier: Modifier = Modifier, primary: Boolean = true) {
    val colors = Nk.colors
    val shape = CircleShape
    Box(
        modifier
            .height(44.dp)
            .clip(shape)
            .then(
                if (primary) {
                    Modifier.background(colors.accent)
                } else {
                    Modifier.background(colors.surface).border(1.dp, colors.menuLine, shape)
                },
            )
            .clickable(interactionSource = null, indication = null, role = Role.Button, onClick = onClick)
            .padding(horizontal = 24.dp),
        contentAlignment = Alignment.Center,
    ) {
        Txt(
            text,
            15.sp,
            weight = if (primary) Weight.Semibold else Weight.Medium,
            color = if (primary) colors.onAccent else colors.text,
            maxLines = 1,
        )
    }
}
