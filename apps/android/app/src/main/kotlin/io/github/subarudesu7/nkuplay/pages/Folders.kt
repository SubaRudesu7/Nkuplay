package io.github.subarudesu7.nkuplay.pages

import android.os.Environment
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.subarudesu7.nkuplay.ui.GlassPage
import io.github.subarudesu7.nkuplay.ui.Icon
import io.github.subarudesu7.nkuplay.ui.Nk
import io.github.subarudesu7.nkuplay.ui.NkIcons
import io.github.subarudesu7.nkuplay.ui.Txt
import io.github.subarudesu7.nkuplay.ui.Weight
import io.github.subarudesu7.nkuplay.ui.floatingBottom
import io.github.subarudesu7.nkuplay.ui.glass
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File

/** 算视频的文件。 */
val VIDEO_TYPES = setOf("mkv", "mp4", "m4v", "avi", "mov", "webm", "ts", "m2ts", "flv", "wmv", "rmvb")

/** 数视频时往下最多看几层。 */
private const val COUNT_DEPTH = 4

/**
 * 选文件夹（效果图 android-folder.png）：自己画的，不用各家不一样的系统选择器。从“内部存储”开始一层层点进去，
 * 顶上是路径，底下“选这个文件夹”。[files] 为真时是“打开文件…”：视频文件也列出来，点一个就播，没有底下的按钮。
 */
@Composable
fun FolderPage(files: Boolean, onPickFolder: (String) -> Unit, onPlayFile: (String) -> Unit, onClose: () -> Unit) {
    val root = remember { Environment.getExternalStorageDirectory().path }
    var path by rememberSaveable { mutableStateOf(root) }
    val back = {
        if (path == root) onClose() else path = File(path).parent ?: root
    }
    BackHandler(onBack = back)
    val entries by produceState(emptyList<File>(), path, files) {
        value = withContext(Dispatchers.IO) { listEntries(File(path), files) }
    }
    // 各文件夹里有几个视频：在后台一个个数，数好了填上。
    val counts = remember(path) { mutableStateMapOf<String, Int>() }
    val scroll = rememberScrollState()
    GlassPage(
        overlay = {
            TopFade(scroll.value > 0)
            PageHeader(if (files) "打开文件" else "添加文件夹", back)
            if (!files) PickBar { onPickFolder(path) }
        },
    ) {
        Column(
            Modifier
                .fillMaxSize()
                .verticalScroll(scroll)
                .padding(start = 16.dp, end = 16.dp, top = statusTop() + 64.dp, bottom = 130.dp),
        ) {
            Crumbs(root, path)
            if (entries.isNotEmpty()) {
                Column(Modifier.fillMaxWidth().glass(RoundedCornerShape(16.dp))) {
                    entries.forEachIndexed { index, file ->
                        // 按路径认行：换了一层时别把上一层同一位置那行数好的数带过来。
                        key(file.path) {
                            if (index > 0) Box(Modifier.fillMaxWidth().height(1.dp).background(Nk.colors.line))
                            if (file.isDirectory) {
                                FolderRow(file, counts) { path = file.path }
                            } else {
                                FileRow(file) { onPlayFile(file.path) }
                            }
                        }
                    }
                }
            }
        }
    }
}

/** 这一层的子文件夹（不列隐藏的），“打开文件”时再加上视频文件；按名字排，文件夹在前。 */
private fun listEntries(dir: File, files: Boolean): List<File> {
    val all = dir.listFiles()?.filter { !it.name.startsWith(".") }.orEmpty()
    val folders = all.filter { it.isDirectory }.sortedBy { it.name.lowercase() }
    val videos = if (files) all.filter { it.isFile && it.extension.lowercase() in VIDEO_TYPES }.sortedBy { it.name.lowercase() } else emptyList()
    return folders + videos
}

/** 文件夹里（往下几层）有几个视频。 */
private fun countVideos(dir: File, depth: Int = COUNT_DEPTH): Int {
    val children = dir.listFiles() ?: return 0
    return children.sumOf { child ->
        when {
            child.name.startsWith(".") -> 0
            child.isDirectory -> if (depth > 0) countVideos(child, depth - 1) else 0
            child.extension.lowercase() in VIDEO_TYPES -> 1
            else -> 0
        }
    }
}

/** 路径：“内部存储 › Download › kuake”，最后一段加粗。 */
@Composable
private fun Crumbs(root: String, path: String) {
    val colors = Nk.colors
    val parts = listOf("内部存储") + path.removePrefix(root).split('/').filter { it.isNotEmpty() }
    Row(
        Modifier.padding(start = 4.dp, end = 4.dp, bottom = 12.dp),
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        parts.forEachIndexed { index, part ->
            if (index > 0) Icon(NkIcons.ChevronRight, 9.dp, colors.text2)
            val last = index == parts.lastIndex
            Txt(
                part,
                13.5.sp,
                Modifier.weight(1f, fill = false),
                weight = if (last) Weight.Semibold else Weight.Normal,
                color = if (last) colors.text else colors.text2,
                maxLines = 1,
            )
        }
    }
}

@Composable
private fun FolderRow(folder: File, counts: MutableMap<String, Int>, onOpen: () -> Unit) {
    val colors = Nk.colors
    val count by produceState(counts[folder.path], folder.path) {
        if (value == null) {
            val counted = withContext(Dispatchers.IO) { countVideos(folder) }
            counts[folder.path] = counted
            value = counted
        }
    }
    Row(
        Modifier
            .fillMaxWidth()
            .heightIn(min = 60.dp)
            .clickable(interactionSource = null, indication = null, onClick = onOpen)
            .padding(horizontal = 16.dp, vertical = 8.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(NkIcons.Folder, 17.dp, colors.text3)
        Column(Modifier.weight(1f)) {
            Txt(folder.name, 14.5.sp, maxLines = 1)
            count?.let { Txt("$it 个视频", 12.sp, color = colors.text2, maxLines = 1) }
        }
        Icon(NkIcons.ChevronRight, 11.dp, colors.text2)
    }
}

@Composable
private fun FileRow(file: File, onPlay: () -> Unit) {
    val colors = Nk.colors
    Row(
        Modifier
            .fillMaxWidth()
            .heightIn(min = 60.dp)
            .clickable(interactionSource = null, indication = null, onClick = onPlay)
            .padding(horizontal = 16.dp, vertical = 8.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(NkIcons.Document, 17.dp, colors.text3)
        Column(Modifier.weight(1f)) {
            Txt(file.name, 14.5.sp, maxLines = 2)
            Txt(size(file.length()), 12.sp, color = colors.text2, maxLines = 1)
        }
    }
}

/** 文件大小：“182 MB”“1.4 GB”。 */
private fun size(bytes: Long): String {
    val mb = bytes / 1024.0 / 1024.0
    return if (mb >= 1024) "%.1f GB".format(mb / 1024) else "${mb.toInt()} MB"
}

/** 底下的“选这个文件夹”：上面一截渐隐成页面底色，免得压着列表。 */
@Composable
private fun androidx.compose.foundation.layout.BoxScope.PickBar(onPick: () -> Unit) {
    val colors = Nk.colors
    Box(
        Modifier
            .align(Alignment.BottomCenter)
            .fillMaxWidth()
            .background(Brush.verticalGradient(0f to colors.background.copy(alpha = 0f), .4f to colors.background))
            .padding(top = 40.dp),
    ) {
        Box(
            Modifier
                .floatingBottom(34.dp)
                .padding(horizontal = 16.dp)
                .fillMaxWidth()
                .height(44.dp)
                .clip(CircleShape)
                .background(colors.accent)
                .clickable(interactionSource = null, indication = null, role = Role.Button, onClick = onPick),
            contentAlignment = Alignment.Center,
        ) {
            Txt("选这个文件夹", 15.sp, weight = Weight.Semibold, color = colors.onAccent)
        }
    }
}
