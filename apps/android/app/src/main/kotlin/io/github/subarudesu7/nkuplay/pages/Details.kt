package io.github.subarudesu7.nkuplay.pages

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.PathEffect
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.layout.FirstBaseline
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.subarudesu7.nkuplay.ui.BottomSheet
import io.github.subarudesu7.nkuplay.ui.GlassPage
import io.github.subarudesu7.nkuplay.ui.Icon
import io.github.subarudesu7.nkuplay.ui.Nk
import io.github.subarudesu7.nkuplay.ui.NkIcons
import io.github.subarudesu7.nkuplay.ui.Picture
import io.github.subarudesu7.nkuplay.ui.Segment
import io.github.subarudesu7.nkuplay.ui.SegmentStyle
import io.github.subarudesu7.nkuplay.ui.Segmented
import io.github.subarudesu7.nkuplay.ui.Txt
import io.github.subarudesu7.nkuplay.ui.Weight
import io.github.subarudesu7.nkuplay.ui.cardShadow
import io.github.subarudesu7.nkuplay.ui.softShadow
import uniffi.nkuplay_protocol.Command
import uniffi.nkuplay_protocol.DetailEpisode
import uniffi.nkuplay_protocol.DetailGroup
import uniffi.nkuplay_protocol.DetailVersions
import uniffi.nkuplay_protocol.State

/** 评分的橙红色。 */
private val SCORE = Color(0xFFD4532B)

/**
 * 番剧详情（效果图 details*.png）：不用剧照。海报在左上，名字和资料在右边；下面标签、简介、按钮，
 * 再下面分组和选集（一格一格的数字）。资料和选择版本是底部弹出层。
 */
@Composable
fun DetailsPage(state: State, send: (Command) -> Unit, play: (Command) -> Unit) {
    BackHandler { send(Command.CloseDetails) }
    var info by remember { mutableStateOf(false) }
    var versions by remember { mutableStateOf<DetailVersions?>(null) }
    GlassPage(
        overlay = {
            GlassCircle(
                NkIcons.ArrowLeft,
                40.dp,
                16.dp,
                { send(Command.CloseDetails) },
                Modifier.padding(start = 14.dp, top = statusTop() + 8.dp),
            )
            BottomSheet(info, { info = false }, top = statusTop() + 92.dp) { InfoSheet(state) }
            // 收起时还画着刚才那一集（动画里内容不变空）。
            val last = remember { mutableStateOf<DetailVersions?>(null) }
            versions?.let { last.value = it }
            BottomSheet(versions != null, { versions = null }) {
                last.value?.let { shown ->
                    VersionSheet(shown) {
                        versions = null
                        play(Command.OpenFile(it))
                    }
                }
            }
        },
    ) {
        Column(
            Modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState())
                .padding(start = 20.dp, end = 20.dp, top = statusTop() + 64.dp, bottom = 40.dp),
        ) {
            Hero(state)
            Body(state, send, play, onInfo = { info = true }, onVersions = { versions = it })
        }
    }
}

/** 左上海报，右边番名、日文名，底下两行资料：“2026 · TV动画 · 24 分钟”“12 话 · ★ 6.9 已完结”。 */
@Composable
private fun Hero(state: State) {
    val colors = Nk.colors
    Row(Modifier.height(188.dp), horizontalArrangement = Arrangement.spacedBy(16.dp)) {
        val shape = RoundedCornerShape(10.dp)
        Box(
            Modifier
                .size(132.dp, 188.dp)
                .cardShadow(shape)
                .softShadow(shape, Color(0x29000000), y = 10.dp, blur = 24.dp)
                .clip(shape)
                .background(Color(0xFFDDDDDD)),
        ) {
            if (state.detailHasPoster) Picture(state.detailPoster, Modifier.fillMaxSize())
        }
        Column(Modifier.fillMaxHeight().padding(vertical = 2.dp)) {
            Txt(state.detailTitle, 27.sp, weight = Weight.Heavy, maxLines = 3, lineHeight = 34.sp, letterSpacing = (-.4).sp)
            if (state.detailNativeTitle.isNotEmpty()) {
                Txt(state.detailNativeTitle, 12.5.sp, Modifier.padding(top = 4.dp), color = colors.text2, maxLines = 1, letterSpacing = 3.sp)
            }
            Spacer(Modifier.weight(1f))
            val first = listOfNotNull(
                state.detailYear.takeIf { state.detailHasPremiere && it.isNotEmpty() },
                state.detailKind.ifEmpty { null },
                if (state.detailMinutes > 0) "${state.detailMinutes} 分钟" else null,
            )
            if (first.isNotEmpty()) MetaLine(first)
            Row(Modifier.height(25.dp), verticalAlignment = Alignment.CenterVertically) {
                var any = false
                if (state.detailEpisodeCount > 0) {
                    Txt("${state.detailEpisodeCount} 话", 13.sp, color = colors.text3)
                    any = true
                }
                if (state.detailRating > 0) {
                    if (any) Dot()
                    Txt("★ ${state.detailRatingText}", 13.sp, weight = Weight.Semibold, color = SCORE)
                    any = true
                }
                if (state.detailKnown && !state.detailOnAir) {
                    Txt(
                        "已完结",
                        11.5.sp,
                        Modifier
                            .padding(start = if (any) 6.dp else 0.dp)
                            .border(1.dp, Color(0x66808080), RoundedCornerShape(4.dp))
                            .padding(horizontal = 5.dp),
                        color = colors.text3,
                    )
                }
            }
        }
    }
}

/** 一行资料，中间隔着灰点。 */
@Composable
private fun MetaLine(parts: List<String>) {
    val colors = Nk.colors
    Row(Modifier.height(25.dp), verticalAlignment = Alignment.CenterVertically) {
        parts.forEachIndexed { index, part ->
            if (index > 0) Dot()
            Txt(part, 13.sp, color = colors.text3, maxLines = 1)
        }
    }
}

@Composable
private fun Dot() = Txt("·", 13.sp, Modifier.padding(horizontal = 5.dp), color = Nk.colors.text2)

/** 标签、简介、按钮、分组、选集。 */
@Composable
private fun Body(
    state: State,
    send: (Command) -> Unit,
    play: (Command) -> Unit,
    onInfo: () -> Unit,
    onVersions: (DetailVersions) -> Unit,
) {
    val colors = Nk.colors
    Column(Modifier.padding(top = 26.dp)) {
        if (state.detailTags.isNotEmpty()) {
            Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                for (tag in state.detailTags) {
                    Txt(
                        tag.name,
                        13.sp,
                        Modifier
                            .padding(vertical = 4.dp)
                            .whiteChip(CircleShape)
                            .padding(horizontal = 14.dp, vertical = 4.dp),
                        maxLines = 1,
                    )
                }
            }
        }
        if (state.detailSummary.isNotEmpty()) {
            // 四行的预览里不分段（效果图是连着的）；全文在“资料”里。
            Txt(
                state.detailSummary.replace(Regex("\\s*\\n\\s*"), ""),
                13.5.sp,
                Modifier.padding(top = 8.dp).clickable(interactionSource = null, indication = null, onClick = onInfo),
                color = colors.text3,
                maxLines = 4,
                lineHeight = 23.6.sp,
            )
        } else if (state.detailLoading) {
            Box(Modifier.fillMaxWidth().padding(top = 16.dp), contentAlignment = Alignment.Center) { Spinner(24.dp) }
        }
        Row(Modifier.padding(top = 16.dp), horizontalArrangement = Arrangement.spacedBy(10.dp), verticalAlignment = Alignment.CenterVertically) {
            PlayButton(state, Modifier.weight(1f)) { play(Command.OpenFile(state.detailResume)) }
            RoundAction(NkIcons.Checkmark) { send(Command.MarkWatched) }
            RoundAction(NkIcons.ArrowClockwise) { send(Command.RefreshDetails) }
            RoundAction(NkIcons.Info, onInfo)
        }
        Groups(state, send)
        val episodes = state.detailEpisodes
        EpisodeGrid(episodes.map { it.cell(state.detailResumeFraction) }, columns = 6, cell = 54.dp, gap = 10.dp, fontSize = 16) { index ->
            val episode = episodes[index]
            val shown = state.detailVersions.firstOrNull { versions -> versions.options.any { it.source == episode.source } }
            if (shown != null) onVersions(shown) else play(Command.OpenFile(episode.source))
        }
    }
}

/** 白底细边带一点投影的小块：标签、圆钮、分组。 */
@Composable
private fun Modifier.whiteChip(shape: androidx.compose.ui.graphics.Shape): Modifier {
    val colors = Nk.colors
    return softShadow(shape, Color(0x0D000000), y = 2.dp, blur = 6.dp)
        .clip(shape)
        .background(colors.surface)
        .border(1.dp, colors.menuLine, shape)
}

/** “继续” / “播放”：浅蓝渐变的大胶囊；本地没有能播的集时变淡、点不了。 */
@Composable
private fun PlayButton(state: State, modifier: Modifier, onClick: () -> Unit) {
    val colors = Nk.colors
    val shape = CircleShape
    val fill = if (colors.dark) listOf(Color(0xFF2F3A47), Color(0xFF283340)) else listOf(Color(0xFFE9F1FB), Color(0xFFDBE7F6))
    Row(
        modifier
            .height(46.dp)
            .alpha(if (state.detailCanResume) 1f else .5f)
            .softShadow(shape, Color(0x14000000), y = 4.dp, blur = 12.dp)
            .clip(shape)
            .background(Brush.verticalGradient(fill))
            .border(1.dp, if (colors.dark) Color(0x14FFFFFF) else Color(0x0D000000), shape)
            .clickable(interactionSource = null, indication = null, enabled = state.detailCanResume, role = Role.Button, onClick = onClick),
        horizontalArrangement = Arrangement.spacedBy(10.dp, Alignment.CenterHorizontally),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(NkIcons.Play, 13.dp, colors.accent)
        Txt(if (state.detailStarted) "继续" else "播放", 15.sp, weight = Weight.Bold)
    }
}

/** 按钮右边的圆钮：标记为看完、刷新资料、资料。 */
@Composable
private fun RoundAction(icon: androidx.compose.ui.graphics.vector.ImageVector, onClick: () -> Unit) {
    Box(
        Modifier
            .size(46.dp)
            .whiteChip(CircleShape)
            .clickable(interactionSource = null, indication = null, role = Role.Button, onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        Icon(icon, 15.dp, Nk.colors.text)
    }
}

/** 分组：正片、特别篇、OP / ED（带集数），选中的是深色底白字。只列有集的组。 */
@Composable
private fun Groups(state: State, send: (Command) -> Unit) {
    val colors = Nk.colors
    val groups = listOf(
        DetailGroup.MAIN to state.detailMainCount,
        DetailGroup.SPECIAL to state.detailSpecialCount,
        DetailGroup.EXTRA to state.detailExtraCount,
    ).filter { it.second > 0 }
    if (groups.isEmpty()) return
    Row(
        Modifier
            .padding(top = 26.dp, bottom = 14.dp)
            .whiteChip(CircleShape)
            .padding(3.dp),
    ) {
        for ((group, count) in groups) {
            val on = group == state.detailGroup
            val ink = when {
                !on -> colors.text
                colors.dark -> Color.Black
                else -> Color.White
            }
            Row(
                Modifier
                    .clip(CircleShape)
                    .background(if (!on) Color.Transparent else if (colors.dark) Color.White else Color(0xFF1D1D1F))
                    .clickable(interactionSource = null, indication = null, role = Role.Tab) { send(Command.ShowGroup(group)) }
                    .padding(horizontal = 14.dp, vertical = 5.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Txt(group.label(LANG), 13.5.sp, weight = if (on) Weight.Semibold else Weight.Normal, color = ink, maxLines = 1)
                Txt(count.toString(), 11.sp, Modifier.padding(start = 4.dp).alpha(.6f), color = ink)
            }
        }
    }
}

/** 选集里的一格：写的字（集数或“S1”），看完了、是不是“继续”那一集、本地有没有，和“继续”那一集看到哪。 */
data class EpisodeCell(val label: String, val finished: Boolean, val current: Boolean, val local: Boolean, val fraction: Float)

/** 详情页的一集换成一格。 */
private fun DetailEpisode.cell(resumeFraction: Double) = EpisodeCell(
    label = when {
        number > 0 -> number.toString()
        code.isNotEmpty() -> code
        else -> title
    },
    finished = finished,
    current = current,
    local = local,
    fraction = if (percent > 0) percent / 100f else resumeFraction.toFloat(),
)

/**
 * 选集：一格一格的数字。看完的灰底带勾，“继续”那一集蓝框带进度，本地有的白底，没找到的虚线框（点不了）。
 * 详情页和播放页面板的“选集”都用它；点了回调第几格。
 */
@Composable
fun EpisodeGrid(cells: List<EpisodeCell>, columns: Int, cell: Dp, gap: Dp, fontSize: Int, onPlay: (Int) -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(gap)) {
        cells.withIndex().chunked(columns).forEach { row ->
            Row(horizontalArrangement = Arrangement.spacedBy(gap)) {
                for ((index, episode) in row) {
                    EpisodeCellView(episode, Modifier.weight(1f).height(cell), fontSize) { onPlay(index) }
                }
                repeat(columns - row.size) { Spacer(Modifier.weight(1f)) }
            }
        }
    }
}

@Composable
private fun EpisodeCellView(episode: EpisodeCell, modifier: Modifier, fontSize: Int, onPlay: () -> Unit) {
    val colors = Nk.colors
    val shape = RoundedCornerShape(12.dp)
    val current = episode.current && episode.local
    val small = episode.label.length > 3
    val look = when {
        current -> Modifier.whiteChip(shape).border(2.dp, colors.accent, shape)
        episode.finished -> Modifier.clip(shape).background(colors.chip)
        episode.local -> Modifier.whiteChip(shape)
        else -> Modifier.alpha(.7f).drawBehind {
            // 没找到的：虚线框。
            val stroke = 1.dp.toPx()
            drawRoundRect(
                Color(0x73808080),
                topLeft = Offset(stroke / 2, stroke / 2),
                size = Size(size.width - stroke, size.height - stroke),
                cornerRadius = CornerRadius(12.dp.toPx()),
                style = Stroke(stroke, pathEffect = PathEffect.dashPathEffect(floatArrayOf(4.dp.toPx(), 3.dp.toPx()))),
            )
        }
    }
    Box(
        modifier
            .then(look)
            .clickable(interactionSource = null, indication = null, enabled = episode.local, onClick = onPlay),
        contentAlignment = Alignment.Center,
    ) {
        val color = when {
            current -> colors.accent
            episode.finished || !episode.local -> colors.text2
            else -> colors.text
        }
        val weight = when {
            current -> Weight.Bold
            episode.finished || !episode.local -> if (episode.local) Weight.Medium else Weight.Normal
            else -> Weight.Semibold
        }
        Txt(
            episode.label,
            if (small) 11.sp else fontSize.sp,
            Modifier.padding(horizontal = 4.dp),
            weight = weight,
            color = color,
            maxLines = 1,
            align = TextAlign.Center,
        )
        if (episode.finished && !current) {
            Icon(NkIcons.Checkmark, 9.dp, colors.text2, Modifier.align(Alignment.TopEnd).padding(top = 5.dp, end = 6.dp))
        }
        if (current) {
            ThinBar(
                episode.fraction,
                colors.accentSoft,
                colors.accent,
                Modifier.align(Alignment.BottomCenter).padding(start = 10.dp, end = 10.dp, bottom = 6.dp).fillMaxWidth(),
            )
        }
    }
}

/** 资料：简介、评论、评分三页，内容在弹出层里滚动。 */
@Composable
private fun ColumnScope.InfoSheet(state: State) {
    var tab by remember { mutableIntStateOf(0) }
    Segmented(
        listOf(
            Segment("简介"),
            Segment("评论", state.detailCommentCount.takeIf { it > 0 }?.toString()),
            Segment("评分"),
        ),
        tab,
        { tab = it },
        style = SegmentStyle.Tabs,
    )
    val navigation = WindowInsets.navigationBars.asPaddingValues().calculateBottomPadding()
    Column(
        Modifier
            .weight(1f)
            .padding(top = 14.dp)
            .verticalScroll(rememberScrollState())
            .padding(bottom = navigation + 20.dp),
    ) {
        when (tab) {
            0 -> Intro(state)
            1 -> Comments(state)
            else -> Scores(state)
        }
    }
}

@Composable
private fun Intro(state: State) {
    val colors = Nk.colors
    Row(horizontalArrangement = Arrangement.spacedBy(14.dp)) {
        val shape = RoundedCornerShape(8.dp)
        Box(Modifier.size(92.dp, 132.dp).cardShadow(shape).clip(shape).background(Color(0xFFDDDDDD))) {
            if (state.detailHasPoster) Picture(state.detailPoster, Modifier.fillMaxSize())
        }
        Column {
            Txt(state.detailTitle, 19.sp, weight = Weight.Bold, maxLines = 3)
            if (state.detailNativeTitle.isNotEmpty()) {
                Txt(state.detailNativeTitle, 13.sp, Modifier.padding(top = 2.dp), color = colors.text2, letterSpacing = 3.sp)
            }
            val meta = listOfNotNull(
                state.detailYear.takeIf { state.detailHasPremiere && it.isNotEmpty() },
                state.detailKind.ifEmpty { null },
                if (state.detailEpisodeCount > 0) "${state.detailEpisodeCount} 话" else null,
            )
            if (meta.isNotEmpty()) Box(Modifier.padding(top = 8.dp)) { MetaLine(meta) }
        }
    }
    if (state.detailSummary.isNotEmpty()) {
        Txt(
            state.detailSummary,
            13.5.sp,
            Modifier.padding(top = 14.dp, bottom = 10.dp),
            color = colors.text3,
            lineHeight = 23.6.sp,
        )
    }
    for (fact in state.detailFacts) {
        Line()
        Row(Modifier.padding(vertical = 9.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Txt(fact.key, 13.5.sp, Modifier.width(64.dp), weight = Weight.Semibold, lineHeight = 21.sp)
            Txt(fact.value, 13.5.sp, color = colors.text3, lineHeight = 21.sp)
        }
    }
}

@Composable
private fun Comments(state: State) {
    val colors = Nk.colors
    val head = listOf(state.detailCommentSource, "${state.detailCommentCount} 条").filter { it.isNotEmpty() }.joinToString(" · ")
    Txt(head, 12.5.sp, Modifier.padding(bottom = 4.dp), color = colors.text2)
    state.detailComments.forEachIndexed { index, comment ->
        if (index > 0) Line()
        Column(Modifier.padding(vertical = 12.dp)) {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Txt(comment.user, 14.sp, Modifier.alignBy(FirstBaseline).weight(1f), weight = Weight.Semibold, maxLines = 1)
                if (comment.score > 0) {
                    Txt(comment.score.toString(), 16.sp, Modifier.alignBy(FirstBaseline), weight = Weight.Bold, color = SCORE)
                    Txt("/ 10", 11.sp, Modifier.alignBy(FirstBaseline), color = colors.text2)
                }
            }
            Txt(comment.text, 13.5.sp, Modifier.padding(top = 4.dp), color = colors.text3, lineHeight = 23.sp)
        }
    }
}

@Composable
private fun Scores(state: State) {
    val colors = Nk.colors
    Row(Modifier.padding(top = 4.dp, bottom = 14.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Txt(state.detailRatingText, 48.sp, Modifier.alignBy(FirstBaseline), weight = Weight.Heavy, letterSpacing = (-1).sp)
        Txt("综合", 13.sp, Modifier.alignBy(FirstBaseline), color = colors.text2)
    }
    for (site in state.detailScores) {
        Line()
        Column(Modifier.padding(top = 12.dp, bottom = 6.dp)) {
            Txt(site.site, 14.sp, Modifier.padding(bottom = 4.dp), weight = Weight.Semibold)
            for (row in site.rows) {
                Row(Modifier.height(32.dp), horizontalArrangement = Arrangement.spacedBy(12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Txt(row.label, 13.5.sp, Modifier.width(50.dp), color = colors.text3, maxLines = 1)
                    ThinBar((row.value / 10).toFloat(), Color(0x38808080), SCORE, Modifier.weight(1f), height = 4.dp)
                    Txt(row.text, 13.5.sp, Modifier.width(28.dp), weight = Weight.Bold, align = TextAlign.End)
                }
            }
        }
    }
}

/** 一条细线。 */
@Composable
private fun Line() {
    Box(Modifier.fillMaxWidth().height(1.dp).background(Nk.colors.line))
}

/** 选择版本：这一集的几个字幕组，点一个就放它；现在用的那个圈着。 */
@Composable
private fun VersionSheet(versions: DetailVersions, onPick: (uniffi.nkuplay_protocol.MediaSource) -> Unit) {
    val colors = Nk.colors
    Txt("选择版本", 17.sp, weight = Weight.Bold)
    Txt("第 ${versions.number} 话", 13.sp, Modifier.padding(top = 2.dp), color = colors.text2)
    for (option in versions.options) {
        val shape = RoundedCornerShape(14.dp)
        Row(
            Modifier
                .padding(top = 10.dp)
                .fillMaxWidth()
                .clip(shape)
                .background(colors.surface)
                .border(if (option.chosen) 2.dp else 1.dp, if (option.chosen) colors.accent else colors.menuLine, shape)
                .clickable(interactionSource = null, indication = null) { onPick(option.source) }
                .padding(horizontal = 16.dp, vertical = 14.dp),
            horizontalArrangement = Arrangement.spacedBy(14.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Radio(option.chosen)
            Column(Modifier.weight(1f)) {
                Txt(option.group, 15.sp, weight = Weight.Semibold, maxLines = 1)
                Txt(option.note, 12.5.sp, color = colors.text2, maxLines = 1)
            }
        }
    }
}

/** 单选圈：没选是 1.5 的灰圈，选中是强调色的粗圈。 */
@Composable
fun Radio(on: Boolean) {
    val colors = Nk.colors
    Box(
        Modifier
            .size(20.dp)
            .drawBehind {
                val width = if (on) 6.dp.toPx() else 1.5.dp.toPx()
                drawCircle(if (on) colors.accent else colors.text2, radius = size.minDimension / 2 - width / 2, style = Stroke(width))
            },
    )
}
