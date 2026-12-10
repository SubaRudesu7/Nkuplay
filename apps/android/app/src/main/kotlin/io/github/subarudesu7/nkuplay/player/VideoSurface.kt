package io.github.subarudesu7.nkuplay.player

import android.content.Context
import android.view.Choreographer
import android.view.SurfaceHolder
import android.view.SurfaceView
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.viewinterop.AndroidView
import uniffi.nkuplay_ffi.detachVideo
import uniffi.nkuplay_ffi.frame
import uniffi.nkuplay_ffi.resizeVideo

/**
 * 显示视频的 SurfaceView：Surface 建好就交给内核，尺寸变了告诉它，销毁前放开；
 * 挂着期间每次屏幕刷新（Choreographer）调一次 `frame()`，内核按播放位置更新弹幕、有新画面就画。
 */
private class VideoView(context: Context) : SurfaceView(context), SurfaceHolder.Callback, Choreographer.FrameCallback {
    private var attached = false

    init {
        holder.addCallback(this)
    }

    override fun surfaceCreated(holder: SurfaceHolder) {
        val size = holder.surfaceFrame
        NativeVideo.attach(holder.surface, size.width(), size.height())
        attached = true
        Choreographer.getInstance().postFrameCallback(this)
    }

    override fun surfaceChanged(holder: SurfaceHolder, format: Int, width: Int, height: Int) {
        resizeVideo(width.toUInt(), height.toUInt(), 1.0)
    }

    override fun surfaceDestroyed(holder: SurfaceHolder) {
        attached = false
        Choreographer.getInstance().removeFrameCallback(this)
        // 等内核放开 Surface 才返回，之后系统才能销毁它。
        detachVideo()
    }

    override fun doFrame(frameTimeNanos: Long) {
        if (!attached) return
        frame()
        Choreographer.getInstance().postFrameCallback(this)
    }
}

/** 视频画面；整个应用同时只有一个。 */
@Composable
fun VideoSurface(modifier: Modifier = Modifier) {
    AndroidView(factory = ::VideoView, modifier = modifier)
}
