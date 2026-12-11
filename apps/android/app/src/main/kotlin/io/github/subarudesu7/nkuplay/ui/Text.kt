package io.github.subarudesu7.nkuplay.ui

import android.graphics.fonts.SystemFonts
import android.util.Log
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.sp
import java.io.File
import android.graphics.Typeface as NativeTypeface
import android.graphics.fonts.Font as NativeFont
import android.graphics.fonts.FontFamily as NativeFontFamily
import androidx.compose.ui.text.font.Typeface as ComposeTypeface

/** 效果图里用到的字重。 */
object Weight {
    val Normal = FontWeight(400)
    val Medium = FontWeight(500)
    val Semibold = FontWeight(600)
    val Bold = FontWeight(700)
    val Heavy = FontWeight(800)
}

/**
 * 界面字体：系统自带的 Noto Sans CJK 的简体那一份（和思源黑体同一套字形，弹幕也用这个文件），
 * 按效果图的字重 400～800 各取一份。国产系统界面默认是自家的字体，但一般还留着它做中文的后备；
 * 找不到时退回系统默认字体。缺的字由系统字体补。
 *
 * Compose 对现成的系统 Typeface 不按字重挑（一直用默认那一档），所以每种字重各给一个字体族。
 */
fun uiFont(weight: FontWeight): FontFamily = uiFonts[weight.weight] ?: FontFamily.Default

private val uiFonts: Map<Int, FontFamily> by lazy { systemNotoSansSc().orEmpty() }

/** 安卓自带的 Noto Sans CJK：一个 ttc 里依次是日、韩、简、繁、港五份。 */
private const val NOTO_CJK = "/system/fonts/NotoSansCJK-Regular.ttc"
private const val NOTO_CJK_SC_INDEX = 2
private val WEIGHTS = listOf(400, 500, 600, 700, 800)

private fun systemNotoSansSc(): Map<Int, FontFamily>? {
    // 先按系统字体配置里登记的简体中文找（文件名、ttc 里第几份以系统为准），没登记就按惯例取。
    val (file, index) = SystemFonts.getAvailableFonts()
        .firstOrNull { font ->
            font.file?.name?.startsWith("NotoSansCJK") == true &&
                (0 until font.localeList.size()).any { font.localeList[it].script == "Hans" }
        }
        ?.let { it.file!! to it.ttcIndex }
        ?: (File(NOTO_CJK) to NOTO_CJK_SC_INDEX).takeIf { it.first.isFile }
        ?: return null
    return try {
        // 同一个文件按字重轴取五份放进一个字体族，再按字重各挑出一个 Typeface。
        val family = NativeFontFamily.Builder(weighted(file, index, WEIGHTS.first()))
        WEIGHTS.drop(1).forEach { family.addFont(weighted(file, index, it)) }
        val typeface = NativeTypeface.CustomFallbackBuilder(family.build())
            .setSystemFallback("sans-serif")
            .build()
        WEIGHTS.associateWith { weight -> FontFamily(ComposeTypeface(NativeTypeface.create(typeface, weight, false))) }
    } catch (error: Exception) {
        Log.w("Nkuplay", "系统的 Noto Sans CJK 用不了：$file", error)
        null
    }
}

private fun weighted(file: File, index: Int, weight: Int): NativeFont =
    NativeFont.Builder(file)
        .setTtcIndex(index)
        .setWeight(weight)
        .setFontVariationSettings("'wght' $weight")
        .build()

/** 一段字：界面字体，颜色默认是正文色。字号按效果图的 px 写成 sp。 */
@Composable
fun Txt(
    text: String,
    size: TextUnit = 15.sp,
    modifier: Modifier = Modifier,
    weight: FontWeight = Weight.Normal,
    color: Color = Nk.colors.text,
    align: TextAlign = TextAlign.Unspecified,
    maxLines: Int = Int.MAX_VALUE,
    lineHeight: TextUnit = TextUnit.Unspecified,
    letterSpacing: TextUnit = TextUnit.Unspecified,
    /** 压在背景图上的字垫的光或阴影（设置里的“字体颜色”）。 */
    shadow: Shadow? = null,
) {
    BasicText(
        text = text,
        modifier = modifier,
        style = TextStyle(
            color = color,
            fontSize = size,
            // 系统没有 Noto Sans CJK 时用默认字体，那时靠这里的字重。
            fontWeight = weight,
            fontFamily = uiFont(weight),
            textAlign = align,
            lineHeight = lineHeight,
            letterSpacing = letterSpacing,
            shadow = shadow,
            // 数字等宽：时间、集数排起来整齐。
            fontFeatureSettings = "tnum",
        ),
        overflow = TextOverflow.Ellipsis,
        maxLines = maxLines,
        softWrap = maxLines != 1,
    )
}
