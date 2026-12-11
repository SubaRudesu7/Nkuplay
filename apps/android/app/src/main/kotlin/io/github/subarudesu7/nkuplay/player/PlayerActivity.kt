package io.github.subarudesu7.nkuplay.player

import android.app.Activity
import android.content.Intent
import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import io.github.subarudesu7.nkuplay.EngineHost
import io.github.subarudesu7.nkuplay.NkuplayApp
import uniffi.nkuplay_ffi.fileSource
import uniffi.nkuplay_protocol.Command
import uniffi.nkuplay_protocol.DanmakuStatus

/**
 * 播放页：横屏、沉浸式，画面铺满屏幕。第 1 步只打通画面和弹幕：单击暂停 / 继续，
 * 左上角一行小字显示弹幕状态；控制栏、手势、面板以后照效果图做。
 */
class PlayerActivity : ComponentActivity() {
    private val engine: EngineHost get() = (application as NkuplayApp).engine

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        immerse()
        // 播放时不熄屏。
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        // 给了路径就打开它（以后“用 Nkuplay 打开”用）；没给时视频已经由主界面打开了。
        if (savedInstanceState == null) {
            intent.getStringExtra(EXTRA_PATH)?.let { engine.send(Command.OpenFile(fileSource(it))) }
        }
        setContent { Player(engine) }
    }

    /** 藏起状态栏和导航栏，画面伸进刘海；从边上划一下临时出来。 */
    private fun immerse() {
        WindowCompat.setDecorFitsSystemWindows(window, false)
        window.attributes.layoutInDisplayCutoutMode =
            WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS
        WindowInsetsControllerCompat(window, window.decorView).apply {
            hide(WindowInsetsCompat.Type.systemBars())
            systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        }
    }

    override fun onStop() {
        super.onStop()
        // 切到后台先暂停（后台播放以后再做）。
        if (!isFinishing) engine.send(Command.Pause)
    }

    override fun onDestroy() {
        super.onDestroy()
        // 离开播放页：记下看到哪里，关掉视频。
        if (isFinishing) engine.send(Command.Close)
    }

    companion object {
        private const val EXTRA_PATH = "path"

        /** 进播放页，放引擎已经打开的视频。 */
        fun open(activity: Activity) {
            activity.startActivity(Intent(activity, PlayerActivity::class.java))
        }

        /** 进播放页，打开 [path] 这个文件。 */
        fun open(activity: Activity, path: String) {
            activity.startActivity(Intent(activity, PlayerActivity::class.java).putExtra(EXTRA_PATH, path))
        }
    }
}

@Composable
private fun Player(engine: EngineHost) {
    val state by engine.state.collectAsStateWithLifecycle()
    // 播放页里换集也算一次打开：记下来，回到主界面时不再进一次播放页。
    LaunchedEffect(state?.opened) {
        state?.let { engine.shownOpened = maxOf(engine.shownOpened, it.opened) }
    }
    Box(
        Modifier
            .fillMaxSize()
            .background(Color.Black)
            .pointerInput(Unit) { detectTapGestures(onTap = { engine.send(Command.TogglePlay) }) },
    ) {
        VideoSurface(Modifier.fillMaxSize())
        val danmaku = state?.let { danmakuLine(it) }.orEmpty()
        BasicText(
            danmaku,
            modifier = Modifier.align(Alignment.TopStart).padding(16.dp),
            style = TextStyle(color = Color.White.copy(alpha = 0.7f), fontSize = 12.sp),
        )
    }
}

/** 左上角那行：弹幕到了哪一步。 */
private fun danmakuLine(state: uniffi.nkuplay_protocol.State): String = when (state.danmaku) {
    DanmakuStatus.LOADED -> "${state.danmakuAnime} ${state.danmakuEpisode} · ${state.danmakuCount} 条弹幕"
    DanmakuStatus.MATCHING -> "正在识别…"
    DanmakuStatus.NO_MATCH -> "未识别"
    DanmakuStatus.UNAVAILABLE -> "弹幕未配置"
    DanmakuStatus.FAILED -> "弹幕：${state.danmakuError}"
    DanmakuStatus.OFF -> ""
}
