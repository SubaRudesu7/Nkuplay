package io.github.subarudesu7.nkuplay

import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.os.Environment
import android.provider.Settings
import android.util.Log
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import io.github.subarudesu7.nkuplay.pages.App
import io.github.subarudesu7.nkuplay.pages.Platform
import io.github.subarudesu7.nkuplay.player.PlayerActivity
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import uniffi.nkuplay_ffi.fileSource
import uniffi.nkuplay_protocol.Command
import java.io.File
import java.io.IOException

/**
 * 主界面：首页、媒体库、新番时间表，详情、设置、账号、选文件夹这些页（[App]）。
 * 引擎打开了一个视频（不管是从哪一页点的）就进播放页。
 */
class MainActivity : ComponentActivity(), Platform {
    private val engine: EngineHost get() = (application as NkuplayApp).engine

    override var filesAllowed by mutableStateOf(false)
        private set

    private val pickImage = registerForActivityResult(ActivityResultContracts.PickVisualMedia()) { uri ->
        if (uri != null) useBackground(uri)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent {
            val state by engine.state.collectAsStateWithLifecycle()
            App(state, engine::send, this)
        }
        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.STARTED) {
                engine.state.collect { state ->
                    // 每打开一次视频 opened 加一；播放页自己也记着看到的，回到这里时不会再进一次。
                    if (state != null && state.hasVideo && state.opened > engine.shownOpened) {
                        engine.shownOpened = state.opened
                        PlayerActivity.open(this@MainActivity)
                    }
                }
            }
        }
    }

    override fun onResume() {
        super.onResume()
        // 从系统设置开了权限回来，重新看一遍。
        filesAllowed = Environment.isExternalStorageManager()
    }

    override fun askForFiles() {
        startActivity(Intent(Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION, Uri.parse("package:$packageName")))
    }

    override fun pickBackground() {
        pickImage.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly))
    }

    /** 照片选择器给的是 content:// 地址，引擎读不了：先拷到缓存里（带上扩展名，引擎按它认图片），再交给引擎存一份。 */
    private fun useBackground(uri: Uri) {
        val extension = when (contentResolver.getType(uri)) {
            "image/png" -> "png"
            "image/webp" -> "webp"
            "image/bmp" -> "bmp"
            else -> "jpg"
        }
        lifecycleScope.launch(Dispatchers.IO) {
            val copy = File(cacheDir, "background-pick.$extension")
            try {
                contentResolver.openInputStream(uri)?.use { input -> copy.outputStream().use { input.copyTo(it) } }
                engine.send(Command.SetBackground(fileSource(copy.path)))
            } catch (error: IOException) {
                Log.w("Nkuplay", "背景图没能读出来：$uri", error)
            }
        }
    }
}
