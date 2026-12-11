package io.github.subarudesu7.nkuplay.pages

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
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
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.subarudesu7.nkuplay.ui.GlassPage
import io.github.subarudesu7.nkuplay.ui.Icon
import io.github.subarudesu7.nkuplay.ui.Nk
import io.github.subarudesu7.nkuplay.ui.NkIcons
import io.github.subarudesu7.nkuplay.ui.Picture
import io.github.subarudesu7.nkuplay.ui.Txt
import io.github.subarudesu7.nkuplay.ui.Weight
import io.github.subarudesu7.nkuplay.ui.glass
import io.github.subarudesu7.nkuplay.ui.uiFont
import uniffi.nkuplay_protocol.AccountPhase
import uniffi.nkuplay_protocol.Command
import uniffi.nkuplay_protocol.State
import uniffi.nkuplay_protocol.WatchingShow

/** 出错的红字。 */
private val ERROR = Color(0xFFC42B1C)

/**
 * 账号（效果图 account*.png）：单独一页。没登录时是登录页（Bangumi 登录、令牌登录，在浏览器里授权时转圈）；
 * 登录后这一页是观看记录。
 */
@Composable
fun AccountPage(state: State, send: (Command) -> Unit, onClose: () -> Unit) {
    var token by remember { mutableStateOf(false) }
    val phase = state.accountPhase
    val back = { if (token && phase == AccountPhase.SIGNED_OUT) token = false else onClose() }
    BackHandler(onBack = back)
    val title = when {
        phase == AccountPhase.SIGNED_IN -> "观看记录"
        token -> "令牌登录"
        else -> "登录"
    }
    val scroll = rememberScrollState()
    GlassPage(
        overlay = {
            TopFade(scroll.value > 0)
            PageHeader(title, back)
        },
    ) {
        when (phase) {
            AccountPhase.SIGNED_IN -> Column(
                Modifier
                    .fillMaxSize()
                    .verticalScroll(scroll)
                    .padding(start = 16.dp, end = 16.dp, top = statusTop() + 64.dp, bottom = 40.dp),
            ) {
                Signed(state, send)
            }
            AccountPhase.AUTHORIZING -> Waiting(onCancel = { send(Command.CancelSignIn) })
            AccountPhase.CHECKING -> Waiting(onCancel = null)
            AccountPhase.SIGNED_OUT -> if (token) TokenSignIn(state, send) else SignIn(state, send) { token = true }
        }
    }
}

/** 登录前：大头像、“Bangumi 登录”、“令牌登录”。 */
@Composable
private fun SignIn(state: State, send: (Command) -> Unit, onToken: () -> Unit) {
    val colors = Nk.colors
    Column(
        Modifier.fillMaxWidth().padding(start = 28.dp, end = 28.dp, top = statusTop() + 214.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Box(Modifier.size(96.dp).clip(CircleShape).background(colors.accentSoft), contentAlignment = Alignment.Center) {
            Icon(NkIcons.Person, 38.dp, colors.accent)
        }
        // 这个构建没有 Bangumi 应用的凭证时只能用令牌。
        WideButton("Bangumi 登录", Modifier.padding(top = 44.dp), enabled = state.accountOauth) { send(Command.SignIn) }
        Txt(
            "令牌登录",
            15.sp,
            Modifier
                .padding(top = 20.dp)
                .clickable(interactionSource = null, indication = null, role = Role.Button, onClick = onToken),
            color = colors.accent,
        )
        if (state.accountProblem.isNotEmpty()) {
            Txt(state.accountProblem, 13.5.sp, Modifier.padding(top = 16.dp), color = ERROR)
        }
    }
}

/** 在浏览器里授权时（或用令牌登录时）：转圈、“正在登录”、“取消”。 */
@Composable
private fun Waiting(onCancel: (() -> Unit)?) {
    Column(
        Modifier.fillMaxWidth().padding(start = 28.dp, end = 28.dp, top = statusTop() + 264.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        Spinner(44.dp)
        Txt("正在登录", 17.sp, weight = Weight.Bold)
        if (onCancel != null) WideButton("取消", Modifier.padding(top = 30.dp), primary = false, onClick = onCancel)
    }
}

/** 令牌登录：输入框“粘贴令牌”，不对时下面一行红字；右边“获取令牌 ↗”；“登录”。 */
@Composable
private fun TokenSignIn(state: State, send: (Command) -> Unit) {
    val colors = Nk.colors
    var text by remember { mutableStateOf("") }
    var focused by remember { mutableStateOf(false) }
    val problem = state.accountProblem
    // 进来就聚焦输入框，直接粘贴。
    val focus = remember { FocusRequester() }
    LaunchedEffect(Unit) { focus.requestFocus() }
    fun submit() {
        if (text.isNotBlank()) send(Command.SignInWithToken(text.trim()))
    }
    Column(Modifier.fillMaxWidth().padding(start = 16.dp, end = 16.dp, top = statusTop() + 80.dp)) {
        val shape = RoundedCornerShape(10.dp)
        BasicTextField(
            text,
            { text = it },
            Modifier
                .fillMaxWidth()
                .height(50.dp)
                .focusRequester(focus)
                .onFocusChanged { focused = it.isFocused },
            singleLine = true,
            textStyle = TextStyle(color = colors.text, fontSize = 15.sp, fontFamily = uiFont(Weight.Normal)),
            cursorBrush = SolidColor(colors.accent),
            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done),
            keyboardActions = KeyboardActions(onDone = { submit() }),
            decorationBox = { inner ->
                Box(
                    Modifier
                        .fillMaxSize()
                        .clip(shape)
                        .background(colors.surface)
                        .border(1.dp, colors.menuLine, shape)
                        .then(
                            when {
                                problem.isNotEmpty() -> Modifier.underline(ERROR)
                                focused -> Modifier.underline(colors.accent)
                                else -> Modifier
                            },
                        )
                        .padding(horizontal = 14.dp),
                    contentAlignment = Alignment.CenterStart,
                ) {
                    if (text.isEmpty()) Txt("粘贴令牌", 15.sp, color = colors.text2, maxLines = 1)
                    inner()
                }
            },
        )
        if (problem.isNotEmpty()) Txt(problem, 13.5.sp, Modifier.padding(top = 10.dp), color = ERROR)
        Row(
            Modifier
                .align(Alignment.End)
                .padding(top = 12.dp)
                .clickable(interactionSource = null, indication = null, role = Role.Button) { send(Command.OpenTokenPage) },
            horizontalArrangement = Arrangement.spacedBy(5.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Txt("获取令牌", 14.sp, color = colors.accent)
            Icon(NkIcons.Open, 11.dp, colors.accent)
        }
        WideButton("登录", Modifier.padding(top = 28.dp), onClick = ::submit)
    }
}

/** 登录后：头像、昵称、上次同步，“立即同步”“退出”；下面 Bangumi 上在看的番。 */
@Composable
private fun Signed(state: State, send: (Command) -> Unit) {
    val colors = Nk.colors
    Column(Modifier.fillMaxWidth().glass(RoundedCornerShape(16.dp))) {
        Row(Modifier.padding(16.dp), horizontalArrangement = Arrangement.spacedBy(14.dp), verticalAlignment = Alignment.CenterVertically) {
            Avatar(state, 56.dp)
            Column {
                Txt(state.accountName, 18.sp, weight = Weight.Bold, maxLines = 1)
                Row(Modifier.padding(top = 2.dp), horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                    if (state.accountSyncing) {
                        Icon(NkIcons.ArrowSync, 12.dp, colors.text2)
                        Txt("正在同步", 13.sp, color = colors.text2)
                    } else if (state.accountSynced.isNotEmpty()) {
                        Txt("上次同步 ${state.accountSynced}", 13.sp, color = colors.text2)
                    }
                }
            }
        }
        if (state.accountProblem.isNotEmpty()) {
            Txt(state.accountProblem, 13.5.sp, Modifier.padding(start = 16.dp, end = 16.dp, bottom = 12.dp), color = ERROR)
        }
        Row(Modifier.padding(start = 16.dp, end = 16.dp, bottom = 16.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            SmallButton("立即同步", NkIcons.ArrowSync, Modifier.weight(1f), enabled = !state.accountSyncing) { send(Command.SyncAccount) }
            SmallButton("退出", null, Modifier.weight(1f)) { send(Command.SignOut) }
        }
    }
    if (state.accountWatching.isNotEmpty()) {
        Column(
            Modifier
                .padding(top = 16.dp)
                .fillMaxWidth()
                .glass(RoundedCornerShape(16.dp))
                .padding(horizontal = 16.dp, vertical = 2.dp),
        ) {
            state.accountWatching.forEachIndexed { index, show ->
                if (index > 0) Box(Modifier.fillMaxWidth().height(1.dp).background(colors.line))
                WatchingRow(show)
            }
        }
    }
}

/** 在看的一部：海报、番名和改动时间，下面“7 / 12”和进度。 */
@Composable
private fun WatchingRow(show: WatchingShow) {
    val colors = Nk.colors
    Row(Modifier.padding(vertical = 12.dp), horizontalArrangement = Arrangement.spacedBy(12.dp), verticalAlignment = Alignment.CenterVertically) {
        SmallCover(show.poster, show.hasPoster, 44, 62, 6)
        Column(Modifier.weight(1f)) {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                Txt(show.title, 15.sp, Modifier.weight(1f), weight = Weight.Semibold, maxLines = 1)
                Txt(show.`when`, 12.sp, color = colors.text2, maxLines = 1)
            }
            Row(Modifier.padding(top = 6.dp), horizontalArrangement = Arrangement.spacedBy(10.dp), verticalAlignment = Alignment.CenterVertically) {
                val total = if (show.total > 0) show.total.toString() else "?"
                Txt("${show.watched} / $total", 12.sp, Modifier.width(40.dp), color = colors.text2, maxLines = 1)
                ThinBar(show.bar.toFloat(), Color(0x38808080), colors.accent, Modifier.weight(1f), height = 4.dp)
            }
        }
    }
}

/** 账号页的大按钮：50 高的胶囊，主要的是强调色，次要的白底细边。 */
@Composable
private fun WideButton(text: String, modifier: Modifier = Modifier, primary: Boolean = true, enabled: Boolean = true, onClick: () -> Unit) {
    val colors = Nk.colors
    Box(
        modifier
            .fillMaxWidth()
            .height(50.dp)
            .alpha(if (enabled) 1f else .45f)
            .clip(CircleShape)
            .then(if (primary) Modifier.background(colors.accent) else Modifier.background(colors.surface).border(1.dp, colors.menuLine, CircleShape))
            .clickable(interactionSource = null, indication = null, enabled = enabled, role = Role.Button, onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        Txt(text, 16.sp, weight = if (primary) Weight.Semibold else Weight.Medium, color = if (primary) colors.onAccent else colors.text)
    }
}

/** 观看记录里的按钮：40 高，白底细边，可以带图标；同步中变淡。 */
@Composable
private fun SmallButton(
    text: String,
    icon: androidx.compose.ui.graphics.vector.ImageVector?,
    modifier: Modifier,
    enabled: Boolean = true,
    onClick: () -> Unit,
) {
    val colors = Nk.colors
    Row(
        modifier
            .height(40.dp)
            .alpha(if (enabled) 1f else .45f)
            .clip(CircleShape)
            .background(colors.surface)
            .border(1.dp, colors.menuLine, CircleShape)
            .clickable(interactionSource = null, indication = null, enabled = enabled, role = Role.Button, onClick = onClick),
        horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterHorizontally),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (icon != null) Icon(icon, 14.dp, colors.text)
        Txt(text, 14.5.sp, weight = Weight.Medium)
    }
}
