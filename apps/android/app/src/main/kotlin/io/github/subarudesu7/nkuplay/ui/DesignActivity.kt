package io.github.subarudesu7.nkuplay.ui

import android.app.Activity
import android.content.Intent
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.background
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsTopHeight
import androidx.compose.foundation.layout.windowInsetsBottomHeight
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/**
 * 零件页：把设计系统的零件摆在一起，和效果图对样子（开发计划第 3 步）。
 * 从临时首页进来；做完真正的页面就删掉。
 */
class DesignActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent { DesignPage() }
    }

    companion object {
        fun open(activity: Activity) = activity.startActivity(Intent(activity, DesignActivity::class.java))
    }
}

@Composable
private fun DesignPage() {
    val systemDark = isSystemInDarkTheme()
    var dark by remember { mutableStateOf(systemDark) }
    // 换成彩色背景，看玻璃的模糊。
    var picture by remember { mutableStateOf(false) }
    var page by remember { mutableIntStateOf(0) }
    var sheet by remember { mutableStateOf(false) }
    NkTheme(dark) {
        val colors = Nk.colors
        GlassPage(
            background = {
                Box(
                    Modifier
                        .fillMaxSize()
                        .background(
                            if (picture) {
                                Brush.linearGradient(listOf(Color(0xFFF3A6C0), Color(0xFF8EC5FC), Color(0xFFFFD27A)))
                            } else {
                                Brush.linearGradient(listOf(colors.background, colors.background))
                            },
                        ),
                )
            },
            overlay = {
                // 底部的页面胶囊。
                Segmented(
                    listOf(Segment("首页"), Segment("媒体库"), Segment("新番时间表")),
                    page,
                    { page = it },
                    Modifier
                        .align(Alignment.BottomCenter)
                        .floatingBottom(),
                )
                BottomSheet(sheet, { sheet = false }) { SheetSample() }
            },
        ) {
            Column(
                Modifier
                    .fillMaxSize()
                    .verticalScroll(rememberScrollState())
                    .padding(horizontal = 16.dp),
            ) {
                Spacer(Modifier.windowInsetsTopHeight(WindowInsets.statusBars))
                Row(Modifier.height(56.dp).padding(start = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                    Txt("零件", 21.sp, weight = Weight.Bold)
                    Spacer(Modifier.weight(1f))
                    Txt("背景", 14.sp, color = colors.text3)
                    NkSwitch(picture, { picture = it }, Modifier.padding(start = 8.dp, end = 16.dp))
                    Txt("深色", 14.sp, color = colors.text3)
                    NkSwitch(dark, { dark = it }, Modifier.padding(start = 8.dp))
                }
                Swatches()
                Fonts()
                SettingsCard()
                Section("分段")
                Segmented(
                    listOf(Segment("全部", "9"), Segment("在看", "1"), Segment("没看", "8"), Segment("看完", "0")),
                    0,
                    {},
                    style = SegmentStyle.Filter,
                )
                Spacer(Modifier.height(12.dp))
                var day by remember { mutableIntStateOf(4) }
                Segmented(
                    listOf("一", "二", "三", "四", "五", "六", "日").map { Segment(it) },
                    day,
                    { day = it },
                    Modifier.fillMaxWidth(),
                    style = SegmentStyle.Days,
                )
                Section("按钮")
                Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    NkButton("打开弹出层", { sheet = true })
                    NkButton("添加文件夹", {}, primary = false)
                }
                Section("海报投影")
                Row(horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                    listOf(Color(0xFF6F8FBF), Color(0xFFC58B7A), Color(0xFF7DAE8E)).forEach { tone ->
                        val shape = RoundedCornerShape(10.dp)
                        Box(Modifier.weight(1f).height(172.dp).cardShadow(shape).clip(shape).background(tone))
                    }
                }
                // 几块颜色，滚到底部胶囊下面看模糊。
                Section("滚到胶囊下面")
                listOf(Color(0xFFE85D75), Color(0xFF4A90D9), Color(0xFFF5B841), Color(0xFF48B884)).forEach { tone ->
                    Box(Modifier.fillMaxWidth().padding(vertical = 6.dp).height(90.dp).clip(RoundedCornerShape(14.dp)).background(tone))
                }
                Spacer(Modifier.height(100.dp))
                Spacer(Modifier.windowInsetsBottomHeight(WindowInsets.navigationBars))
            }
        }
    }
}

@Composable
private fun Section(title: String) {
    Txt(title, 13.sp, Modifier.padding(start = 4.dp, top = 20.dp, bottom = 8.dp), weight = Weight.Semibold, color = Nk.colors.text3)
}

@Composable
private fun Swatches() {
    val colors = Nk.colors
    Section("颜色")
    val swatches = listOf(
        "页面底" to colors.background, "正文" to colors.text, "次要" to colors.text2, "图标" to colors.text3,
        "强调" to colors.accent, "淡强调" to colors.accentSoft, "胶囊" to colors.pill, "浅灰块" to colors.chip,
        "菜单" to colors.menu, "白卡片" to colors.surface, "细线" to colors.line, "按下" to colors.dim,
    )
    swatches.chunked(4).forEach { row ->
        Row(Modifier.padding(bottom = 10.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            row.forEach { (name, color) ->
                Column(Modifier.weight(1f), horizontalAlignment = Alignment.CenterHorizontally) {
                    // 半透明的颜色先垫一层页面底，不然透出投影。
                    Box(
                        Modifier
                            .fillMaxWidth()
                            .height(36.dp)
                            .cardShadow(RoundedCornerShape(8.dp))
                            .clip(RoundedCornerShape(8.dp))
                            .background(colors.background)
                            .background(color),
                    )
                    Txt(name, 12.sp, Modifier.padding(top = 4.dp), color = colors.text2, maxLines = 1)
                }
            }
        }
    }
}

@Composable
private fun Fonts() {
    val colors = Nk.colors
    Section("字体")
    Row(verticalAlignment = Alignment.Bottom) {
        Txt("21:40", 44.sp, weight = Weight.Heavy)
        Txt("Nkuplay", 21.sp, Modifier.padding(start = 16.dp, bottom = 8.dp), weight = Weight.Bold)
    }
    listOf(Weight.Normal to "400", Weight.Medium to "500", Weight.Semibold to "600", Weight.Bold to "700", Weight.Heavy to "800")
        .forEach { (weight, name) ->
            Txt("$name 再见，拉拉 第11话 にじよん ABC 123", 15.sp, weight = weight, maxLines = 1)
        }
    Txt("第6话 · 今天 19:40", 12.5.sp, Modifier.padding(top = 4.dp), color = colors.text2)
}

/** 设置页那样的玻璃卡片：一行一个控件。 */
@Composable
private fun SettingsCard() {
    val colors = Nk.colors
    Section("玻璃卡片")
    var hwdec by remember { mutableStateOf(true) }
    var resume by remember { mutableStateOf(false) }
    var opacity by remember { mutableFloatStateOf(.8f) }
    var mode by remember { mutableIntStateOf(0) }
    var menu by remember { mutableStateOf(false) }
    var after by remember { mutableStateOf("下一话") }
    Column(Modifier.fillMaxWidth().glass(RoundedCornerShape(16.dp))) {
        CardRow("深色模式") {
            Segmented(
                listOf(Segment("跟随系统"), Segment("关"), Segment("开")),
                mode,
                { mode = it },
                style = SegmentStyle.Settings,
            )
        }
        CardRow("硬件解码") { NkSwitch(hwdec, { hwdec = it }) }
        CardRow("从上次的位置继续") { NkSwitch(resume, { resume = it }) }
        CardRow("不透明度") {
            NkSlider(opacity, { opacity = it }, Modifier.width(140.dp))
            Txt("${(opacity * 100).toInt()}%", 13.sp, Modifier.width(46.dp), color = colors.text2, align = TextAlign.End)
        }
        CardRow("播完一集", last = true) {
            Box {
                Dropdown(after, { menu = true })
                NkMenu(menu, { menu = false }) {
                    listOf("下一话", "循环", "暂停", "返回").forEach { option ->
                        MenuItem(option, { after = option; menu = false }, checked = option == after)
                    }
                    MenuDivider()
                    MenuItem("恢复默认", { after = "暂停"; menu = false }, icon = NkIcons.Dismiss)
                }
            }
        }
    }
}

@Composable
private fun CardRow(label: String, last: Boolean = false, control: @Composable () -> Unit) {
    val colors = Nk.colors
    Column {
        Row(
            Modifier.fillMaxWidth().height(54.dp).padding(horizontal = 16.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Txt(label, 15.sp, Modifier.weight(1f), maxLines = 1)
            control()
        }
        if (!last) Box(Modifier.fillMaxWidth().height(1.dp).background(colors.line))
    }
}

@Composable
private fun ColumnScope.SheetSample() {
    val colors = Nk.colors
    var tab by remember { mutableIntStateOf(0) }
    Txt("选择版本", 17.sp, weight = Weight.Bold)
    Txt("第 1 话", 13.sp, Modifier.padding(top = 2.dp), color = colors.text2)
    Segmented(
        listOf(Segment("简介"), Segment("评论", "20"), Segment("评分")),
        tab,
        { tab = it },
        Modifier.padding(top = 14.dp),
        style = SegmentStyle.Tabs,
    )
    listOf("Skymoon" to "简体 · MP4 · 182 MB", "Studio GreenTea&LoliHouse" to "简体 · MKV · 435 MB").forEachIndexed { index, (group, note) ->
        val shape = RoundedCornerShape(14.dp)
        Row(
            Modifier
                .padding(top = 10.dp)
                .fillMaxWidth()
                .clip(shape)
                .background(colors.surface)
                .padding(horizontal = 16.dp, vertical = 14.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Box(Modifier.size(20.dp).clip(CircleShape).background(if (index == 0) colors.accent else colors.chip))
            Column(Modifier.padding(start = 14.dp)) {
                Txt(group, 15.sp, weight = Weight.Semibold, maxLines = 1)
                Txt(note, 12.5.sp, color = colors.text2, maxLines = 1)
            }
        }
    }
}
