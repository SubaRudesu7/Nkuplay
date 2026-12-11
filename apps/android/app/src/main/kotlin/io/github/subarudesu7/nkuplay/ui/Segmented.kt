package io.github.subarudesu7.nkuplay.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.Immutable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** 分段控件的一种样子。 */
@Immutable
data class SegmentStyle(
    /** 底是玻璃（浮在页面上）还是浅灰小块（卡片、弹出层里）。 */
    val glass: Boolean,
    val padding: Dp,
    val gap: Dp,
    val itemPadding: PaddingValues,
    val fontSize: TextUnit,
    /** 撑满给的宽度、每段一样宽。 */
    val fill: Boolean,
    /** 选中那一段的投影模糊（往下 1）。 */
    val pillBlur: Dp,
) {
    companion object {
        /** 底部的页面胶囊：首页 / 媒体库 / 新番时间表。 */
        val Nav = SegmentStyle(true, 4.dp, 2.dp, PaddingValues(18.dp, 9.dp), 15.sp, false, 4.dp)
        /** 媒体库顶上的筛选（带数量）。 */
        val Filter = SegmentStyle(true, 3.dp, 2.dp, PaddingValues(10.dp, 6.dp), 14.sp, false, 4.dp)
        /** 新番时间表标题下面的七天。 */
        val Days = SegmentStyle(true, 4.dp, 0.dp, PaddingValues(0.dp, 7.dp), 14.sp, true, 4.dp)
        /** 设置里和名字同一行的几选一，贴着内容、靠右（“深色模式”那样）。 */
        val Settings = SegmentStyle(false, 3.dp, 0.dp, PaddingValues(10.dp, 5.dp), 13.5.sp, false, 3.dp)
        /** 设置里名字下面单独一行的几选一，撑满。 */
        val SettingsWide = Settings.copy(fill = true)
        /** 底部弹出层里的分页。 */
        val Tabs = SegmentStyle(false, 3.dp, 0.dp, PaddingValues(16.dp, 6.dp), 14.sp, false, 3.dp)
    }
}

/** 一段：名字，和可选的灰色小数字（媒体库筛选的数量）。 */
@Immutable
data class Segment(val label: String, val count: String? = null)

/** 几选一的一排胶囊。选中的一段是亮白的小胶囊、字加粗。 */
@Composable
fun Segmented(
    items: List<Segment>,
    selected: Int,
    onSelect: (Int) -> Unit,
    modifier: Modifier = Modifier,
    style: SegmentStyle = SegmentStyle.Nav,
) {
    val colors = Nk.colors
    val container = if (style.glass) {
        Modifier.glass(CircleShape)
    } else {
        Modifier.clip(CircleShape).background(colors.chip)
    }
    Row(
        modifier.then(container).padding(style.padding),
        horizontalArrangement = Arrangement.spacedBy(style.gap),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        items.forEachIndexed { index, item ->
            val on = index == selected
            Box(
                Modifier
                    .then(if (style.fill) Modifier.weight(1f) else Modifier)
                    .then(
                        if (on) {
                            Modifier
                                .softShadow(CircleShape, Color(0x14000000), y = 1.dp, blur = style.pillBlur)
                                .clip(CircleShape)
                                .background(colors.pill)
                        } else {
                            Modifier.clip(CircleShape)
                        },
                    )
                    .clickable(interactionSource = null, indication = null, role = Role.Tab) { onSelect(index) }
                    .padding(style.itemPadding),
                contentAlignment = Alignment.Center,
            ) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Txt(
                        item.label,
                        style.fontSize,
                        weight = if (on) Weight.Semibold else Weight.Normal,
                        color = if (on) colors.text else colors.text3,
                        maxLines = 1,
                    )
                    if (item.count != null) {
                        Txt(item.count, 11.sp, Modifier.padding(start = 4.dp), color = colors.text2, maxLines = 1)
                    }
                }
            }
        }
    }
}
