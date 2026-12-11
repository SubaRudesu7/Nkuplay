package io.github.subarudesu7.nkuplay

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.util.Log
import androidx.browser.customtabs.CustomTabsIntent
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import uniffi.nkuplay_ffi.Engine
import uniffi.nkuplay_ffi.Listener
import uniffi.nkuplay_protocol.Command
import uniffi.nkuplay_protocol.CommandError
import uniffi.nkuplay_protocol.Effect
import uniffi.nkuplay_protocol.Playback
import uniffi.nkuplay_protocol.State

/**
 * 界面这一头的引擎：Rust 引擎在它自己的线程上回调，这里转成 [StateFlow] 给 Compose 读；
 * 界面要做什么就 [send] 一条命令。
 */
class EngineHost(cacheDir: String, dataDir: String, private val context: Context) : Listener {
    private val main = Handler(Looper.getMainLooper())

    private val _state = MutableStateFlow<State?>(null)
    /** 最新的状态；引擎交第一次之前为空。 */
    val state: StateFlow<State?> = _state.asStateFlow()

    private val _playback = MutableStateFlow<Playback?>(null)
    /** 播放器最后报的状态。 */
    val playback: StateFlow<Playback?> = _playback.asStateFlow()

    /** 最后一次报播放状态的时候（`SystemClock.elapsedRealtime`）：两次之间界面按倍速自己往前推。 */
    @Volatile
    var playbackAt: Long = 0
        private set

    // 放在上面几个后面：引擎一创建就在自己的线程上回调，那时它们得已经建好。
    // Bangumi 的令牌用 Keystore 加密后存。
    private val engine = Engine(cacheDir, dataDir, this, KeystoreVault(context))

    /**
     * 已经进过播放页的那次打开（`State.opened`）。主界面看到比它新的打开就进播放页；
     * 播放页里换集也会加，播放页自己跟着记，回到主界面时不会再进一次。
     */
    @Volatile
    var shownOpened: Long = 0

    /** 排进一条命令，不等它执行。 */
    fun send(command: Command) = engine.send(command)

    // ——下面四个在引擎线程上调用——

    override fun state(state: State) {
        _state.value = state
    }

    override fun playback(playback: Playback) {
        playbackAt = SystemClock.elapsedRealtime()
        _playback.value = playback
    }

    override fun effect(effect: Effect) {
        main.post {
            when (effect) {
                is Effect.OpenUrl -> openUrl(effect.url)
                // 不支持在文件管理器里打开文件夹；全屏就是播放页的横屏沉浸，播放页自己管。
                is Effect.RevealFolder, is Effect.Fullscreen -> Unit
            }
        }
    }

    /** 用 Custom Tabs 打开网页；没有支持它的浏览器时 Custom Tabs 自己退回普通浏览器。 */
    private fun openUrl(url: String) {
        val tab = CustomTabsIntent.Builder().setShowTitle(true).build()
        // 从 Application 打开，要新开任务。
        tab.intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        try {
            tab.launchUrl(context, Uri.parse(url))
        } catch (error: ActivityNotFoundException) {
            Log.w("Nkuplay", "没有能打开网页的应用：$url", error)
        }
    }

    override fun failed(command: Command, error: CommandError) {
        Log.w("Nkuplay", "命令没执行成功：$command：${error.code} ${error.message}")
    }
}
