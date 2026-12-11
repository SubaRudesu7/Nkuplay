package io.github.subarudesu7.nkuplay.player

import android.app.Activity
import android.content.Context
import android.content.Intent
import android.media.AudioManager
import android.net.Uri
import android.os.Bundle
import android.os.Environment
import android.provider.DocumentsContract
import android.provider.MediaStore
import android.provider.OpenableColumns
import android.provider.Settings
import android.util.Log
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.runtime.getValue
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.lifecycleScope
import io.github.subarudesu7.nkuplay.EngineHost
import io.github.subarudesu7.nkuplay.NkuplayApp
import io.github.subarudesu7.nkuplay.ui.NkTheme
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import uniffi.nkuplay_ffi.fileSource
import uniffi.nkuplay_ffi.showVideoTrack
import uniffi.nkuplay_protocol.Command
import java.io.File
import java.io.IOException

/**
 * 播放页：只横屏、沉浸式，画面铺满屏幕。界面在 [PlayerScreen]；这里管窗口、亮度、系统音量和选文件。
 * 引擎关掉视频（播完了“返回”这类）就退出这一页。切到后台、锁屏时接着放声音（[PlaybackService]）。
 * 别的应用（文件管理器）可以用它打开视频。
 */
class PlayerActivity : ComponentActivity(), PlayerHost {
    private val engine: EngineHost get() = (application as NkuplayApp).engine
    private val audio by lazy { getSystemService(Context.AUDIO_SERVICE) as AudioManager }

    /** 选文件（字幕、弹幕文件）回来以后做的事。 */
    private var picked: ((String) -> Unit)? = null
    private val pickFile = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        val then = picked
        picked = null
        if (uri != null && then != null) copyPicked(uri, then)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        immerse()
        // 播放时不熄屏。
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        // 给了路径（或别的应用让我们打开一个视频）就打开它；没给时视频已经由主界面打开了。
        if (savedInstanceState == null && !openFrom(intent)) return finish()
        PlaybackService.start(this)
        setContent {
            val state by engine.state.collectAsStateWithLifecycle()
            val playback by engine.playback.collectAsStateWithLifecycle()
            // 播放页的弹出层、面板都是浅色的，不跟深色模式。
            NkTheme(dark = false) {
                state?.let { PlayerScreen(it, playback, engine, this) }
            }
        }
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

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        openFrom(intent)
    }

    /** 切到后台时关掉的视频轨，回来要打开。 */
    private var videoHidden = false

    override fun onStart() {
        super.onStart()
        if (videoHidden) {
            videoHidden = false
            showVideoTrack(true)
        }
    }

    override fun onStop() {
        super.onStop()
        // 切到后台、锁屏：接着放声音。没有显示画面的表面时 mpv 会一直等着画，先关掉视频轨。
        if (!isFinishing && !isChangingConfigurations) {
            videoHidden = true
            showVideoTrack(false)
        }
    }

    override fun onDestroy() {
        super.onDestroy()
        // 离开播放页：记下看到哪里，关掉视频；后台播放的服务也停。
        if (isFinishing) {
            engine.send(Command.Close)
            stopService(Intent(this, PlaybackService::class.java))
        }
    }

    /**
     * 按 [intent] 打开视频：带路径的（主界面以外打开某个文件）、别的应用的“打开方式”（VIEW）。
     * 什么都没带时视频已经由主界面打开了，也算成功；地址换不成能读的路径时返回假。
     */
    private fun openFrom(intent: Intent): Boolean {
        val path = intent.getStringExtra(EXTRA_PATH)
            ?: if (intent.action == Intent.ACTION_VIEW) intent.data?.let(::pathOf) ?: return false else return true
        engine.send(Command.OpenFile(fileSource(path)))
        return true
    }

    /**
     * 别的应用给的地址换成文件路径（引擎按路径认番、取弹幕，mpv 也按路径读）：`file://` 直接用；
     * `content://` 先问媒体库，再认系统“文件”的文档编号，最后看地址里有没有 /storage/ 开头的真实路径。
     * 读文件靠“所有文件访问权限”。
     */
    private fun pathOf(uri: Uri): String? {
        fun readable(path: String?) = path?.takeIf { File(it).isFile }
        if (uri.scheme == "file") return readable(uri.path)
        if (uri.scheme != "content") return null
        runCatching {
            contentResolver.query(uri, arrayOf(MediaStore.MediaColumns.DATA), null, null, null)?.use { cursor ->
                if (cursor.moveToFirst()) cursor.getString(0) else null
            }
        }.getOrNull()?.let(::readable)?.let { return it }
        if (DocumentsContract.isDocumentUri(this, uri)) {
            val id = DocumentsContract.getDocumentId(uri)
            when {
                // 下载内容：“raw:/storage/emulated/0/Download/…”。
                id.startsWith("raw:") -> readable(id.removePrefix("raw:"))?.let { return it }
                // 系统“文件”的内部存储：“primary:Download/…”。
                uri.authority == "com.android.externalstorage.documents" && id.startsWith("primary:") ->
                    readable(File(Environment.getExternalStorageDirectory(), id.removePrefix("primary:")).path)?.let { return it }
            }
        }
        // 不少文件管理器把真实路径放在地址里：“content://…/root/storage/emulated/0/…”。
        val raw = Uri.decode(uri.path.orEmpty())
        val at = raw.indexOf("/storage/")
        return if (at >= 0) readable(raw.substring(at)) else null
    }

    // ——PlayerHost——

    override fun close() = finish()

    override var brightness: Float
        get() {
            val own = window.attributes.screenBrightness
            if (own >= 0f) return own
            // 没调过时跟着系统的亮度。
            return Settings.System.getInt(contentResolver, Settings.System.SCREEN_BRIGHTNESS, 128) / 255f
        }
        set(value) {
            window.attributes = window.attributes.apply { screenBrightness = value.coerceIn(.01f, 1f) }
        }

    override var volume: Float
        get() = audio.getStreamVolume(AudioManager.STREAM_MUSIC).toFloat() / audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC)
        set(value) {
            val max = audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC)
            // 不弹系统的音量条：播放页自己画。
            audio.setStreamVolume(AudioManager.STREAM_MUSIC, Math.round(value.coerceIn(0f, 1f) * max), 0)
        }

    override fun pickFile(then: (String) -> Unit) {
        picked = then
        pickFile.launch(arrayOf("*/*"))
    }

    /** 系统选择器给的是 content:// 地址，引擎读不了：按原来的文件名拷到缓存里再交出去。 */
    private fun copyPicked(uri: Uri, then: (String) -> Unit) {
        lifecycleScope.launch {
            val path = withContext(Dispatchers.IO) {
                val name = contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { cursor ->
                    if (cursor.moveToFirst()) cursor.getString(0) else null
                } ?: "picked"
                val folder = File(cacheDir, "picked").apply { mkdirs() }
                val copy = File(folder, name.replace('/', '_'))
                try {
                    contentResolver.openInputStream(uri)?.use { input -> copy.outputStream().use { input.copyTo(it) } }
                    copy.path
                } catch (error: IOException) {
                    Log.w("Nkuplay", "选的文件没能读出来：$uri", error)
                    null
                }
            }
            if (path != null) then(path)
        }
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

/** 播放页要平台替它做的事。 */
interface PlayerHost {
    /** 离开播放页。 */
    fun close()

    /** 这一页的屏幕亮度，0 到 1。 */
    var brightness: Float

    /** 系统的媒体音量，0 到 1（和手机音量键是同一个）。 */
    var volume: Float

    /** 用系统的文件选择器选一个文件（字幕、弹幕文件），拷到本地以后交出路径。 */
    fun pickFile(then: (String) -> Unit)
}
