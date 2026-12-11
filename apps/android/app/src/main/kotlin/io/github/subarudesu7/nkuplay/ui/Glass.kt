package io.github.subarudesu7.nkuplay.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.remember
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.dropShadow
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ColorFilter
import androidx.compose.ui.graphics.ColorMatrix
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.shadow.Shadow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.DpOffset
import androidx.compose.ui.unit.dp
import dev.chrisbanes.haze.HazeInput
import dev.chrisbanes.haze.HazeState
import dev.chrisbanes.haze.blur.HazeBlurStyle
import dev.chrisbanes.haze.blur.HazeColorEffect
import dev.chrisbanes.haze.blur.hazeBlur
import dev.chrisbanes.haze.hazeSource
import dev.chrisbanes.haze.rememberHazeState

/**
 * 玻璃的模糊半径。效果图是 CSS 的 blur(30px)，那是高斯的标准差；安卓的模糊半径换成标准差是
 * 半径 × 0.577 + 0.5，所以这里写 50。
 */
private val GLASS_BLUR = 50.dp
/** 噪点：效果图叠一层 5% 的噪点，免得大块玻璃发“塑料”。 */
private const val GLASS_NOISE = .05f
/** 模糊后的颜色鲜艳一点（CSS 的 saturate(1.3)）。 */
private const val GLASS_SATURATION = 1.3f

/** 这一页的玻璃从哪里取背后的内容；由 [GlassPage] 提供。 */
private val LocalGlassSource = staticCompositionLocalOf<HazeState?> { null }

/**
 * 一页的骨架，分三层：
 * - [background]：页面底（白底或用户的背景图），内容里的玻璃卡片只模糊它；
 * - [content]：页面内容（会滚动的海报、列表）；
 * - [overlay]：浮在内容上的东西（顶栏、底部的页面胶囊、底部弹出层），它们的玻璃连内容一起模糊。
 */
@Composable
fun GlassPage(
    modifier: Modifier = Modifier,
    background: @Composable BoxScope.() -> Unit = { Box(Modifier.fillMaxSize().background(Nk.colors.background)) },
    overlay: @Composable BoxScope.() -> Unit = {},
    content: @Composable BoxScope.() -> Unit,
) {
    val source = rememberHazeState()
    CompositionLocalProvider(LocalGlassSource provides source) {
        Box(modifier.fillMaxSize()) {
            Box(Modifier.fillMaxSize().hazeSource(source, zIndex = 0f), content = background)
            // 内容层的 zIndex 比背景高：内容里的玻璃按“背后”只取背景，浮层没有上级来源，两层都取。
            Box(Modifier.fillMaxSize().hazeSource(source, zIndex = 1f), content = content)
            Box(Modifier.fillMaxSize(), content = overlay)
        }
    }
}

/**
 * 玻璃：调淡亚克力（背后模糊、提一点饱和度、叠半透明浅灰和噪点），外面一圈亮边和淡投影，
 * 照 Windows 版取值。要放在 [GlassPage] 里才模糊得到，不然就是半透明的底色。
 * [behind] 是玻璃和页面之间另外盖着的一层颜色（底部弹出层后面的暗处）：模糊只取得到页面，
 * 这层颜色在这里补上，和效果图（CSS 的背后模糊连暗处一起取）一样。
 */
@Composable
fun Modifier.glass(
    shape: Shape,
    tint: Color = Nk.colors.glass,
    shadow: Boolean = true,
    behind: Color = Color.Transparent,
): Modifier {
    val colors = Nk.colors
    val source = LocalGlassSource.current
    val style = remember(tint, behind) {
        HazeBlurStyle {
            blurRadius(GLASS_BLUR)
            noiseFactor(GLASS_NOISE)
            colorEffects(
                listOfNotNull(
                    HazeColorEffect.colorFilter(
                        ColorFilter.colorMatrix(ColorMatrix().apply { setToSaturation(GLASS_SATURATION) }),
                    ),
                    behind.takeIf { it.alpha > 0f }?.let { HazeColorEffect.tint(it) },
                    HazeColorEffect.tint(tint),
                ),
            )
        }
    }
    return this
        .then(if (shadow) Modifier.softShadow(shape, colors.glassShadow, y = 8.dp, blur = 24.dp) else Modifier)
        .clip(shape)
        .then(if (source != null) Modifier.hazeBlur(HazeInput.Sources(source), style) else Modifier.background(tint))
        .border(1.dp, colors.glassRing, shape)
}

/** 一层往下偏的柔和投影，参数和 CSS 的 box-shadow 一样（偏移、模糊）。 */
fun Modifier.softShadow(shape: Shape, color: Color, y: Dp, blur: Dp): Modifier =
    dropShadow(shape, Shadow(radius = blur, color = color, offset = DpOffset(0.dp, y)))

/** 海报、卡片：一圈细边加往下 6、模糊 16 的投影。 */
@Composable
fun Modifier.cardShadow(shape: Shape): Modifier {
    val colors = Nk.colors
    return softShadow(shape, colors.cardShadow, y = 6.dp, blur = 16.dp)
        .dropShadow(shape, Shadow(radius = 0.dp, color = colors.cardRing, spread = if (colors.dark) 1.dp else .5.dp))
}
