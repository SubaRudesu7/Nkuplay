package io.github.subarudesu7.nkuplay.player

import android.view.Surface

/** 把 Surface 交给播放内核：UniFFI 传不了 Java 对象，这一处走 JNI（`nkuplay-ffi` 的 android.rs）。 */
object NativeVideo {
    /** 以后画面画进 [surface]，[width] × [height] 是它的像素尺寸。放开用 `detachVideo()`。 */
    external fun attach(surface: Surface, width: Int, height: Int)
}
