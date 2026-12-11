package io.github.subarudesu7.nkuplay.ui

import android.net.Uri
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.layout.ContentScale
import coil3.compose.AsyncImage
import uniffi.nkuplay_protocol.MediaSource
import java.io.File

/**
 * 一张图：海报、剧照、背景图。引擎给的地址是网址或 `file://` 本地文件（缓存里的剧照、用户的背景图），
 * 本地的按路径读（地址里的百分号编码先解开）。默认裁成铺满。
 */
@Composable
fun Picture(source: MediaSource?, modifier: Modifier = Modifier, scale: ContentScale = ContentScale.Crop) {
    val model = source?.model() ?: return
    AsyncImage(model = model, contentDescription = null, modifier = modifier, contentScale = scale)
}

/** 交给 Coil 的东西：本地文件是 [File]，网址照原样；空的为空。 */
fun MediaSource.model(): Any? = when {
    url.isEmpty() -> null
    url.startsWith("file:") -> Uri.parse(url).path?.let(::File)
    else -> url
}
