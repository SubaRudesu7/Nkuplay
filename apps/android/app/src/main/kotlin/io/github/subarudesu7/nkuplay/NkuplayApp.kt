package io.github.subarudesu7.nkuplay

import android.app.Application
import coil3.ImageLoader
import coil3.PlatformContext
import coil3.SingletonImageLoader
import coil3.request.crossfade
import uniffi.nkuplay_ffi.setPlayerFilesDir
import uniffi.nkuplay_ffi.startPlayer

/** 应用：先加载 Rust 库，再启动播放内核和引擎。整个进程只有一个引擎。 */
class NkuplayApp : Application(), SingletonImageLoader.Factory {
    lateinit var engine: EngineHost
        private set

    override fun onCreate() {
        super.onCreate()
        // 先用 System.loadLibrary 加载：这样 JNI_OnLoad 才会被调用（记下 Java 虚拟机，
        // NativeVideo 的 JNI 函数也才能用）。之后 UniFFI 的绑定（JNA）用的是同一个已加载的库。
        System.loadLibrary("nkuplay_ffi")
        // mpv 的配置和字体放在私有文件夹里，要在启动内核之前给。
        setPlayerFilesDir(filesDir.path)
        try {
            startPlayer()
        } catch (error: Exception) {
            // 内核没起来时应用照常运行，只是播不了。
            android.util.Log.e("Nkuplay", "播放内核没能启动", error)
        }
        engine = EngineHost(cacheDir.path, filesDir.path, this)
    }

    /** 海报、剧照加载出来时淡入。 */
    override fun newImageLoader(context: PlatformContext): ImageLoader =
        ImageLoader.Builder(context).crossfade(true).build()
}
