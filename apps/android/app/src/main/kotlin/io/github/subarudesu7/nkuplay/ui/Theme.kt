package io.github.subarudesu7.nkuplay.ui

import android.app.Activity
import android.content.Context
import android.content.ContextWrapper
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.unit.Density
import androidx.core.view.WindowCompat

/**
 * 一套颜色。取值照安卓效果图（design/android/make_android.py 里的 APP），和 Windows 版一致；
 * 不用 Material You 的动态取色，强调色固定是 Windows 的蓝。
 */
@Immutable
data class NkColors(
    val dark: Boolean,
    /** 页面底。 */
    val background: Color,
    val text: Color,
    /** 次要的字：集数、时间、说明。 */
    val text2: Color,
    /** 没选中的胶囊、图标。 */
    val text3: Color,
    /** 玻璃叠在模糊上的底色。 */
    val glass: Color,
    /** 玻璃外面一圈 1 像素的亮边。 */
    val glassRing: Color,
    /** 玻璃的投影（往下 8、模糊 24）。 */
    val glassShadow: Color,
    val accent: Color,
    /** 强调色上的字。 */
    val onAccent: Color,
    /** 列表行之间的细线。 */
    val line: Color,
    /** 选中的胶囊。 */
    val pill: Color,
    /** 弹出菜单的底。 */
    val menu: Color,
    /** 菜单、下拉按钮、白卡片外面一圈描边。 */
    val menuLine: Color,
    /** 浅灰小块：分段控件的底、标签。 */
    val chip: Color,
    /** 按下、选中一行的浅底。 */
    val dim: Color,
    /** 淡强调色底：菜单里选中的一项、转圈的底圈。 */
    val accentSoft: Color,
    /** 白卡片、下拉按钮的底（深色时是深灰）。 */
    val surface: Color,
    /** 海报、卡片外面一圈细边。 */
    val cardRing: Color,
    /** 海报、卡片的投影（往下 6、模糊 16）。 */
    val cardShadow: Color,
    /** 底部弹出层叠在模糊上的底色。 */
    val sheet: Color,
)

/** 不透明度写成 0～1，和效果图里的 rgba 一样。 */
private fun rgba(red: Int, green: Int, blue: Int, alpha: Float) = Color(red, green, blue, (alpha * 255).toInt())

val LightColors = NkColors(
    dark = false,
    background = Color(0xFFFBFBFD),
    text = Color(0xFF1D1D1F),
    text2 = Color(0xFF86868B),
    text3 = Color(0xFF424245),
    glass = rgba(243, 243, 243, .6f),
    glassRing = rgba(255, 255, 255, .55f),
    glassShadow = rgba(0, 0, 0, .08f),
    accent = Color(0xFF005FB8),
    onAccent = Color.White,
    line = rgba(0, 0, 0, .07f),
    pill = rgba(255, 255, 255, .92f),
    menu = Color(0xFFFBFBFB),
    menuLine = rgba(0, 0, 0, .08f),
    chip = rgba(0, 0, 0, .05f),
    dim = rgba(0, 0, 0, .045f),
    accentSoft = rgba(0, 95, 184, .1f),
    surface = Color.White,
    cardRing = rgba(0, 0, 0, .08f),
    cardShadow = rgba(0, 0, 0, .13f),
    sheet = rgba(243, 243, 243, .8f),
)

val DarkColors = NkColors(
    dark = true,
    background = Color(0xFF202020),
    text = Color.White,
    text2 = rgba(255, 255, 255, .55f),
    text3 = rgba(255, 255, 255, .8f),
    glass = rgba(50, 50, 50, .55f),
    glassRing = rgba(255, 255, 255, .09f),
    glassShadow = rgba(0, 0, 0, .35f),
    accent = Color(0xFF60CDFF),
    onAccent = Color.Black,
    line = rgba(255, 255, 255, .08f),
    pill = rgba(255, 255, 255, .16f),
    menu = Color(0xFF2C2C2C),
    menuLine = rgba(255, 255, 255, .1f),
    chip = rgba(255, 255, 255, .08f),
    dim = rgba(255, 255, 255, .06f),
    accentSoft = rgba(96, 205, 255, .15f),
    surface = Color(0xFF2D2D2D),
    cardRing = rgba(255, 255, 255, .06f),
    cardShadow = rgba(0, 0, 0, .4f),
    sheet = rgba(40, 40, 40, .82f),
)

private val LocalNkColors = staticCompositionLocalOf { LightColors }

/** 在 [NkTheme] 里取当前这套颜色：`Nk.colors.text`。 */
object Nk {
    val colors: NkColors
        @Composable get() = LocalNkColors.current
}

/** 字号最多放大到 1.3 倍：再大排版就乱了。 */
private const val MAX_FONT_SCALE = 1.3f

/**
 * Nkuplay 的主题：深浅两套颜色、字号倍数上限，状态栏和导航栏的图标跟着深浅变（字体见 [uiFont]）。
 * `dark` 由设置里的“深色模式”（跟随系统 / 关 / 开）决定。
 */
@Composable
fun NkTheme(dark: Boolean = isSystemInDarkTheme(), content: @Composable () -> Unit) {
    val density = LocalDensity.current
    val view = LocalView.current
    if (!view.isInEditMode) {
        SideEffect {
            val window = view.context.findActivity()?.window ?: return@SideEffect
            // 浅色页面上用深色的系统栏图标，深色页面上用浅色的。
            WindowCompat.getInsetsController(window, view).apply {
                isAppearanceLightStatusBars = !dark
                isAppearanceLightNavigationBars = !dark
            }
        }
    }
    CompositionLocalProvider(
        LocalNkColors provides if (dark) DarkColors else LightColors,
        LocalDensity provides Density(density.density, density.fontScale.coerceAtMost(MAX_FONT_SCALE)),
        content = content,
    )
}

private tailrec fun Context.findActivity(): Activity? = when (this) {
    is Activity -> this
    is ContextWrapper -> baseContext.findActivity()
    else -> null
}
