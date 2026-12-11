package io.github.subarudesu7.nkuplay.pages

import uniffi.nkuplay_protocol.Amount
import uniffi.nkuplay_protocol.Appearance
import uniffi.nkuplay_protocol.Aspect
import uniffi.nkuplay_protocol.BarStay
import uniffi.nkuplay_protocol.DanmakuFont
import uniffi.nkuplay_protocol.Fill
import uniffi.nkuplay_protocol.Lang
import uniffi.nkuplay_protocol.SeekStep
import uniffi.nkuplay_protocol.Toggle
import kotlin.math.abs

/** 界面文字的语言：现在只有简体中文。 */
val LANG = Lang.ZH_HANS

// ——设置里安卓改了名字或做法的选项（开发计划第一节），别的照引擎给的名字——

/** “主题”在手机上叫“深色模式”：跟随系统 / 关 / 开。 */
fun Appearance.phoneLabel(): String = when (this) {
    Appearance.SYSTEM -> label(LANG)
    Appearance.LIGHT -> "关"
    Appearance.DARK -> "开"
}

/** 画面比例的“填满”叫“拉伸”。 */
fun Aspect.phoneLabel(): String = if (this == Aspect.STRETCH) "拉伸" else label(LANG)

/** 填充方式的“裁掉黑边”叫“铺满屏幕”。 */
fun Fill.phoneLabel(): String = if (this == Fill.CROP) "铺满屏幕" else label(LANG)

/** 弹幕字体只有思源黑体和思源宋体两种（用系统自带的）。 */
val PHONE_FONTS = listOf(DanmakuFont.YA_HEI, DanmakuFont.SONG)

fun DanmakuFont.phoneLabel(): String = if (this == DanmakuFont.SONG) "思源宋体" else "思源黑体"

/** 双击快进快退：5 / 10 / 15 / 30 秒（1 秒只适合键盘）。 */
val PHONE_SEEK_STEPS = listOf(SeekStep.FIVE, SeekStep.TEN, SeekStep.FIFTEEN, SeekStep.THIRTY)

/** “停留”叫“自动收起”，写成“1 秒后”。 */
fun BarStay.phoneLabel(): String = label(LANG) + "后"

/** “悬停预览图”叫“拖动预览图”。 */
fun Toggle.phoneLabel(): String = if (this == Toggle.PREVIEW) "拖动预览图" else label(LANG)

/** 设置里滑块的范围、步长和单位，和引擎（settings.rs）、Windows 版一致。 */
data class AmountRange(val min: Double, val max: Double, val step: Double, val unit: String)

fun Amount.range(): AmountRange = when (this) {
    Amount.COUNTDOWN -> AmountRange(3.0, 30.0, 1.0, " 秒")
    Amount.SKIP_SECONDS -> AmountRange(10.0, 300.0, 5.0, " 秒")
    Amount.SEEK_STEP -> AmountRange(1.0, 30.0, 1.0, " 秒")
    Amount.HOLD_SPEED -> AmountRange(15.0, 40.0, 5.0, "")
    Amount.BAR_STAY -> AmountRange(1.0, 10.0, 1.0, " 秒")
    Amount.CACHE -> AmountRange(32.0, 1024.0, 2.0, " MB")
    Amount.OPACITY -> AmountRange(10.0, 100.0, 1.0, "%")
    Amount.SIZE -> AmountRange(18.0, 64.0, 1.0, "")
    Amount.OUTLINE -> AmountRange(0.0, 4.0, 0.5, "")
    Amount.AREA -> AmountRange(25.0, 100.0, 5.0, "%")
    Amount.SCROLL_TIME -> AmountRange(4.0, 16.0, 0.5, " 秒")
    Amount.GAP -> AmountRange(0.0, 50.0, 1.0, "%")
}

/** 滑块右边的数：整数不带小数点，“8 秒”“8.5 秒”“70%”。 */
fun Amount.text(value: Double): String {
    val number = if (abs(value - Math.round(value)) < 1e-6) Math.round(value).toString() else "%.1f".format(value)
    return number + range().unit
}

/** 滑块位置（0 到 1）换成这一项的值，按步长取整。 */
fun Amount.snap(fraction: Float): Double {
    val range = range()
    val raw = range.min + fraction * (range.max - range.min)
    return (range.min + Math.round((raw - range.min) / range.step) * range.step).coerceIn(range.min, range.max)
}

/** 这一项的值在滑块上的位置（0 到 1）。 */
fun Amount.fraction(value: Double): Float {
    val range = range()
    return ((value - range.min) / (range.max - range.min)).toFloat().coerceIn(0f, 1f)
}
