package io.github.subarudesu7.nkuplay.player

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.subarudesu7.nkuplay.pages.Spinner
import io.github.subarudesu7.nkuplay.ui.Icon
import io.github.subarudesu7.nkuplay.ui.NkIcons
import io.github.subarudesu7.nkuplay.ui.Txt
import io.github.subarudesu7.nkuplay.ui.Weight
import io.github.subarudesu7.nkuplay.ui.softShadow
import io.github.subarudesu7.nkuplay.ui.uiFont
import uniffi.nkuplay_protocol.Command
import uniffi.nkuplay_protocol.MatchEpisode
import uniffi.nkuplay_protocol.State

private val INK = Color(0xFF1D1D1F)
private val GRAY = Color(0xFF86868B)
private val ACCENT = Color(0xFF005FB8)
private val LINE = Color(0x12000000)

/**
 * 手动匹配（效果图 player-match.png）：横屏播放页上居中的对话框。顶上“这是哪一集”和文件名，搜索框；
 * 左边搜到的作品，右边选中作品的各集；底下“同文件夹的都按这部”、“不加载弹幕”、“确定”。
 */
@Composable
fun MatchDialog(state: State, send: (Command) -> Unit) {
    Box(
        Modifier
            .fillMaxSize()
            .background(Color(0x52000000))
            .clickable(interactionSource = null, indication = null) { send(Command.CloseMatch) },
        contentAlignment = Alignment.Center,
    ) {
        BoxWithConstraints {
            val shape = RoundedCornerShape(18.dp)
            Column(
                Modifier
                    .width(minOf(660.dp, maxWidth - 40.dp))
                    .height(minOf(372.dp, maxHeight - 24.dp))
                    .softShadow(shape, Color(0x59000000), y = 20.dp, blur = 50.dp)
                    .clip(shape)
                    .background(Color(0xE6F3F3F3))
                    .border(1.dp, Color(0x8CFFFFFF), shape)
                    .clickable(interactionSource = null, indication = null) {},
            ) {
                Row(
                    Modifier.fillMaxWidth().height(52.dp).padding(start = 20.dp, end = 10.dp),
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Txt("这是哪一集", 16.sp, weight = Weight.Bold, color = INK)
                    Txt(state.matchFile, 12.5.sp, Modifier.weight(1f), color = GRAY, maxLines = 1)
                    Box(
                        Modifier.size(32.dp).clip(CircleShape).clickable(interactionSource = null, indication = null, role = Role.Button) {
                            send(Command.CloseMatch)
                        },
                        contentAlignment = Alignment.Center,
                    ) {
                        Icon(NkIcons.Dismiss, 11.dp, INK)
                    }
                }
                Query(state.playTitle) { send(Command.SearchMatch(it)) }
                Box(Modifier.fillMaxWidth().height(1.dp).background(LINE))
                Row(Modifier.weight(1f).fillMaxWidth()) {
                    Column(Modifier.width(260.dp).fillMaxHeight().verticalScroll(rememberScrollState()).padding(horizontal = 8.dp, vertical = 4.dp)) {
                        if (state.matchBusy && state.matchAnimes.isEmpty()) {
                            Box(Modifier.fillMaxWidth().padding(top = 24.dp), contentAlignment = Alignment.Center) { Spinner(24.dp) }
                        }
                        for (anime in state.matchAnimes) {
                            Column(
                                Modifier
                                    .fillMaxWidth()
                                    .clip(RoundedCornerShape(8.dp))
                                    .background(if (anime.chosen) Color(0x0F000000) else Color.Transparent)
                                    .clickable(interactionSource = null, indication = null) { send(Command.ChooseAnime(anime.id)) }
                                    .padding(horizontal = 8.dp, vertical = 7.dp),
                            ) {
                                Txt(anime.title, 13.5.sp, weight = Weight.Semibold, color = INK, maxLines = 2)
                                if (anime.note.isNotEmpty()) Txt(anime.note, 12.sp, color = GRAY, maxLines = 1)
                            }
                        }
                    }
                    Box(Modifier.width(1.dp).fillMaxHeight().background(LINE))
                    Column(Modifier.weight(1f).fillMaxHeight().verticalScroll(rememberScrollState()).padding(horizontal = 8.dp, vertical = 4.dp)) {
                        for (episode in state.matchEpisodes) EpisodeLine(episode) { send(Command.ChooseEpisode(episode.id)) }
                    }
                }
                Box(Modifier.fillMaxWidth().height(1.dp).background(LINE))
                Row(
                    Modifier.fillMaxWidth().height(58.dp).padding(start = 20.dp, end = 16.dp),
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Row(
                        Modifier.clickable(interactionSource = null, indication = null, role = Role.Checkbox) {
                            send(Command.SetMatchFolder(!state.matchFolder))
                        },
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        CheckBox(state.matchFolder)
                        Txt("同文件夹的都按这部", 13.5.sp, color = INK)
                    }
                    Spacer(Modifier.weight(1f))
                    DialogButton("不加载弹幕", primary = false) { send(Command.SkipDanmaku) }
                    DialogButton("确定", primary = true, enabled = state.matchReady) { send(Command.ConfirmMatch) }
                }
            }
        }
    }
}

/** 搜索框：一开始填着番名，回车搜。 */
@Composable
private fun Query(initial: String, onSearch: (String) -> Unit) {
    var text by remember { mutableStateOf(initial) }
    val shape = RoundedCornerShape(10.dp)
    BasicTextField(
        text,
        { text = it },
        Modifier.padding(start = 20.dp, end = 20.dp, bottom = 8.dp).fillMaxWidth().height(38.dp),
        singleLine = true,
        textStyle = TextStyle(color = INK, fontSize = 14.sp, fontFamily = uiFont(Weight.Normal)),
        cursorBrush = SolidColor(ACCENT),
        keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
        keyboardActions = KeyboardActions(onSearch = { if (text.isNotBlank()) onSearch(text.trim()) }),
        decorationBox = { inner ->
            Row(
                Modifier.fillMaxSize().clip(shape).background(Color.White).border(1.dp, Color(0x14000000), shape).padding(horizontal = 14.dp),
                horizontalArrangement = Arrangement.spacedBy(10.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(NkIcons.Search, 14.dp, GRAY)
                Box(Modifier.weight(1f)) { inner() }
            }
        },
    )
}

/** 右边的一集：“第7话”和集名，选中的淡蓝底蓝字。 */
@Composable
private fun EpisodeLine(episode: MatchEpisode, onClick: () -> Unit) {
    val found = Regex("""^(第\S+?[话集])\s*(.*)$""").find(episode.title)
    val code = found?.groupValues?.get(1).orEmpty()
    val name = found?.groupValues?.get(2) ?: episode.title
    val color = if (episode.chosen) ACCENT else INK
    Row(
        Modifier
            .fillMaxWidth()
            .height(34.dp)
            .clip(RoundedCornerShape(8.dp))
            .background(if (episode.chosen) Color(0x1A005FB8) else Color.Transparent)
            .clickable(interactionSource = null, indication = null, onClick = onClick)
            .padding(horizontal = 10.dp),
        horizontalArrangement = Arrangement.spacedBy(10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (code.isNotEmpty()) Txt(code, 13.5.sp, Modifier.width(44.dp), color = if (episode.chosen) ACCENT else GRAY, maxLines = 1)
        Txt(name, 13.5.sp, Modifier.weight(1f), weight = if (episode.chosen) Weight.Semibold else Weight.Normal, color = color, maxLines = 1)
    }
}

/** 勾选框：选中是蓝底白勾，没选是灰框。 */
@Composable
private fun CheckBox(on: Boolean) {
    val shape = RoundedCornerShape(4.dp)
    Box(
        Modifier
            .size(18.dp)
            .clip(shape)
            .then(if (on) Modifier.background(ACCENT) else Modifier.border(1.5.dp, GRAY, shape)),
        contentAlignment = Alignment.Center,
    ) {
        if (on) Icon(NkIcons.Checkmark, 11.dp, Color.White)
    }
}

/** 对话框底下的按钮：36 高的胶囊。 */
@Composable
private fun DialogButton(text: String, primary: Boolean, enabled: Boolean = true, onClick: () -> Unit) {
    Box(
        Modifier
            .height(36.dp)
            .alpha(if (enabled) 1f else .45f)
            .clip(CircleShape)
            .then(if (primary) Modifier.background(ACCENT) else Modifier.background(Color.White).border(1.dp, Color(0x14000000), CircleShape))
            .clickable(interactionSource = null, indication = null, enabled = enabled, role = Role.Button, onClick = onClick)
            .padding(horizontal = if (primary) 22.dp else 16.dp),
        contentAlignment = Alignment.Center,
    ) {
        Txt(text, 14.sp, weight = if (primary) Weight.Semibold else Weight.Medium, color = if (primary) Color.White else INK)
    }
}
