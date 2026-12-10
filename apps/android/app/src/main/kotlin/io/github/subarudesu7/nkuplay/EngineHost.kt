package io.github.subarudesu7.nkuplay

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.util.Log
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
    // Bangumi 的令牌用 Keystore 加密后存。
    private val engine = Engine(cacheDir, dataDir, this, KeystoreVault(context))

    private val _state = MutableStateFlow<State?>(null)
    /** 最新的状态；引擎交第一次之前为空。 */
    val state: StateFlow<State?> = _state.asStateFlow()

    private val _playback = MutableStateFlow<Playback?>(null)
    /** 播放器最后报的状态。 */
    val playback: StateFlow<Playback?> = _playback.asStateFlow()

    /** 排进一条命令，不等它执行。 */
    fun send(command: Command) = engine.send(command)

    // ——下面四个在引擎线程上调用——

    override fun state(state: State) {
        _state.value = state
    }

    override fun playback(playback: Playback) {
        _playback.value = playback
    }

    override fun effect(effect: Effect) {
        main.post {
            when (effect) {
                is Effect.OpenUrl -> context.startActivity(
                    Intent(Intent.ACTION_VIEW, Uri.parse(effect.url)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK),
                )
                // 安卓没有文件管理器可开；播放页本来就全屏。
                is Effect.RevealFolder, is Effect.Fullscreen -> Unit
            }
        }
    }

    override fun failed(command: Command, error: CommandError) {
        Log.w("Nkuplay", "命令没执行成功：$command：${error.code} ${error.message}")
    }
}
