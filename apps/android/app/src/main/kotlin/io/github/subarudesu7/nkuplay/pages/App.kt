package io.github.subarudesu7.nkuplay.pages

import androidx.compose.foundation.background
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.subarudesu7.nkuplay.ui.BottomSheet
import io.github.subarudesu7.nkuplay.ui.GlassPage
import io.github.subarudesu7.nkuplay.ui.Nk
import io.github.subarudesu7.nkuplay.ui.NkButton
import io.github.subarudesu7.nkuplay.ui.NkTheme
import io.github.subarudesu7.nkuplay.ui.Picture
import io.github.subarudesu7.nkuplay.ui.Txt
import io.github.subarudesu7.nkuplay.ui.Weight
import io.github.subarudesu7.nkuplay.ui.floatingBottom
import uniffi.nkuplay_ffi.fileSource
import uniffi.nkuplay_protocol.Appearance
import uniffi.nkuplay_protocol.Command
import uniffi.nkuplay_protocol.MediaSource
import uniffi.nkuplay_protocol.Page
import uniffi.nkuplay_protocol.State

/** 平台要替页面做的事（MainActivity 实现）。 */
interface Platform {
    /** 有没有“所有文件访问权限”（从系统设置回来会变）。 */
    val filesAllowed: Boolean

    /** 打开系统设置里本应用的“所有文件访问权限”。 */
    fun askForFiles()

    /** 用系统的照片选择器选一张图当背景。 */
    fun pickBackground()
}

/** 不归引擎管的“现在在哪一页”：首页三页之外的单独一页。 */
private object Screen {
    const val MAIN = "main"
    const val SETTINGS = "settings"
    const val ACCOUNT = "account"
    const val FOLDERS = "folders"
    const val FILES = "files"
}

/** 整个应用的界面：按设置的深色模式套主题，再按现在在哪一页画。 */
@Composable
fun App(state: State?, send: (Command) -> Unit, platform: Platform) {
    val dark = when (state?.appearance) {
        Appearance.LIGHT -> false
        Appearance.DARK -> true
        else -> isSystemInDarkTheme()
    }
    NkTheme(dark) {
        if (state == null) {
            // 引擎还没交第一次状态：先铺页面底色。
            Box(Modifier.fillMaxSize().background(Nk.colors.background))
        } else {
            Screens(state, send, platform)
        }
    }
}

@Composable
private fun Screens(state: State, send: (Command) -> Unit, platform: Platform) {
    var screen by rememberSaveable { mutableStateOf(Screen.MAIN) }
    var section by rememberSaveable { mutableStateOf<String?>(null) }
    var page by rememberSaveable { mutableStateOf<String?>(null) }
    // 要权限才能做的事（选文件夹、打开文件）：从系统设置开了权限回来接着做。
    var asking by remember { mutableStateOf(false) }
    var pending by rememberSaveable { mutableStateOf<String?>(null) }
    LaunchedEffect(Unit) { send(Command.LoadShin) }
    LaunchedEffect(platform.filesAllowed) {
        if (platform.filesAllowed && pending != null) {
            screen = pending!!
            pending = null
        }
    }
    fun needFiles(target: String) {
        if (platform.filesAllowed) {
            screen = target
        } else {
            pending = target
            asking = true
        }
    }
    when {
        screen == Screen.SETTINGS -> SettingsPage(
            state,
            send,
            section?.let { name -> SettingsSection.entries.firstOrNull { it.name == name } },
            onSection = { section = it?.name },
            onClose = { screen = Screen.MAIN },
            onPickBackground = platform::pickBackground,
        )
        screen == Screen.ACCOUNT -> AccountPage(state, send) { screen = Screen.MAIN }
        screen == Screen.FOLDERS || screen == Screen.FILES -> FolderPage(
            files = screen == Screen.FILES,
            onPickFolder = { path ->
                send(Command.AddFolder(fileSource(path)))
                page = Page.LIBRARY.name
                screen = Screen.MAIN
            },
            onPlayFile = { path ->
                screen = Screen.MAIN
                send(Command.OpenFile(fileSource(path)))
            },
            onClose = { screen = Screen.MAIN },
        )
        state.detailOpen -> DetailsPage(state, send, send)
        else -> Main(
            state,
            send,
            current = page,
            onPage = { page = it.name },
            onAccount = { screen = Screen.ACCOUNT },
            onSettings = {
                section = null
                screen = Screen.SETTINGS
            },
            onAddFolder = { needFiles(Screen.FOLDERS) },
            onOpenFile = { needFiles(Screen.FILES) },
            asking = asking,
            onAsked = { allow ->
                asking = false
                if (allow) platform.askForFiles() else pending = null
            },
        )
    }
}

/** 首页、媒体库、新番时间表：顶栏、底部的页面胶囊，共用的底（白底或背景图）。 */
@Composable
private fun Main(
    state: State,
    send: (Command) -> Unit,
    current: String?,
    onPage: (Page) -> Unit,
    onAccount: () -> Unit,
    onSettings: () -> Unit,
    onAddFolder: () -> Unit,
    onOpenFile: () -> Unit,
    asking: Boolean,
    onAsked: (Boolean) -> Unit,
) {
    val pages = state.navShown.map { it.page }
    val wanted = current?.let { name -> Page.entries.firstOrNull { it.name == name } } ?: state.startPage
    val shown = wanted.takeIf { it in pages } ?: pages.firstOrNull() ?: Page.HOME
    var scrolled by remember(shown) { mutableStateOf(false) }
    val hasBackground = state.background.isNotEmpty()
    CompositionLocalProvider(LocalInk provides inkFor(state.fontColor, hasBackground)) {
        GlassPage(
            background = {
                Box(Modifier.fillMaxSize().background(Nk.colors.background))
                if (hasBackground) Picture(MediaSource(state.background), Modifier.fillMaxSize())
            },
            overlay = {
                if (!hasBackground) TopFade(scrolled)
                TopBar(state, onAccount, onSettings)
                if (pages.size > 1) {
                    PageNav(pages, shown, onPage, Modifier.align(Alignment.BottomCenter).floatingBottom())
                }
                BottomSheet(asking, { onAsked(false) }) { PermissionSheet(onAsked) }
            },
        ) {
            when (shown) {
                Page.HOME -> HomePage(state, send, send) { scrolled = it }
                Page.LIBRARY -> LibraryPage(state, send, onAddFolder, onOpenFile) { scrolled = it }
                Page.SCHEDULE -> SchedulePage(state, send) { scrolled = it }
            }
        }
    }
}

/** 第一次添加文件夹：要“所有文件访问权限”。 */
@Composable
private fun PermissionSheet(onAnswer: (Boolean) -> Unit) {
    Txt("允许访问所有文件", 17.sp, weight = Weight.Bold)
    Row(Modifier.padding(top = 20.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        NkButton("取消", { onAnswer(false) }, Modifier.weight(1f), primary = false)
        NkButton("去开启", { onAnswer(true) }, Modifier.weight(1f))
    }
}
